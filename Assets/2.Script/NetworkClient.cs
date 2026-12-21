using System;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

public class NetworkClient : MonoBehaviour
{
    public static NetworkClient Instance;

    // [추가된 부분] 에디터에서 혼자 테스트할 때 체크하세요.
    [Header("Testing Option")]
    [Tooltip("체크 시 C++ 서버 연결 없이 유니티 에디터에서 바로 싱글 테스트를 수행합니다.")]
    public bool offlineMode = false;
    [Tooltip("오프라인 테스트에서 조작할 직업")]
    public PlayerRole offlineRole = PlayerRole.Detector;
    [Tooltip("0은 무작위, 다른 값은 같은 맵을 반복 테스트합니다.")]
    public int offlineMapSeed;

    [Header("Network")]
    public string serverIP = "127.0.0.1";
    public int serverPort = 7777;
    public string joinCode = "";
    // Increment whenever the deterministic map or its networked contents change.
    public const int ProtocolVersion = 15;
    private static string rememberedJoinCode = "";
    private bool headlessMapProbe;
    // 대기실 간이 로그인에 사용할 닉네임. 접속 후 서버에 C_NAME 으로 전달한다.
    public string nickname = "";
    // Assigned by the server after connecting; never configured per build.
    public int playerId { get; private set; }
    public bool HasAssignedPlayerId => playerId >= 1 && playerId <= 4;
    public int PlayerCount { get; private set; } = 2;
    readonly GameObject[] playerObjects = new GameObject[5];
    readonly PlayerRole[] matchPlayerRoles = new PlayerRole[5];
    public GameObject GetPlayerObject(int id) => id >= 1 && id <= PlayerCount ? playerObjects[id] : null;
    public Transform GetPlayerTransform(int id) => GetPlayerObject(id)?.transform;
    public PlayerRole GetRole(int id) => id >= 1 && id <= PlayerCount ? matchPlayerRoles[id] : PlayerRole.Detector;

    [Header("Players")]
    public Transform localPlayerTransform;
    public Transform remotePlayerTransform;

    [Header("Auto Setup")]
    public bool autoSetupPlayers = true;
    public GameObject player1Object;
    public GameObject player2Object;

    [Header("Sync")]
    public float sendInterval = 0.05f;

    [Header("Item Sync")]
    public PotionItem[] potionItems;
    private DoorInteraction[] networkDoors = Array.Empty<DoorInteraction>();
    private ChairInteraction[] networkChairs = Array.Empty<ChairInteraction>();
    private CassetteInteraction[] networkCassettes = Array.Empty<CassetteInteraction>();
    private BarrelInteraction[] networkBarrels = Array.Empty<BarrelInteraction>();
    private BedInteraction[] networkBeds = Array.Empty<BedInteraction>();

    private MonsterNetworkSetup[] monsterSetups;
    private TcpClient client;
    private Socket socket;
    private readonly Queue<byte[]> outgoingPackets = new Queue<byte[]>();
    private int outgoingOffset, pendingBytes;
    private const int MaxPendingBytes = 256 * 1024;
    private readonly byte[] receiveBytes = new byte[8192];
    private readonly char[] receiveCharacters = new char[8192];
    private bool isConnected = false;
    private bool compatibleHandshake;
    private bool isReloading;
    private bool restoringSession;
    private bool receivingSnapshot;
    private bool snapshotApplied;
    private float lastPacketAt;
    private float nextHeartbeatAt;
    private int pingSequence;
    private float pingSentAt;
    public int RoundTripMs { get; private set; } = -1;
    private string serverMetrics = "서버 지표 수신 대기 중";
    private bool showNetworkMetrics;
    private float resumeRetryDeadline;
    private int authorityEpoch = 1;
    private float connectionNoticeUntil;
    private GUIStyle connectionNoticeStyle;
    public int AuthorityPlayerId { get; private set; } = 1;
    public bool IsRestoringSession => restoringSession;
    private string SessionKey => "NOA.Resume." + serverIP + "." + serverPort;
    private string ResumeToken => PlayerPrefs.GetString(SessionKey, "");
    private void ForgetSession() { PlayerPrefs.DeleteKey(SessionKey); PlayerPrefs.Save(); }
    private Coroutine connectionRoutine;

    private float sendTimer = 0f;
    private int nextMimicShotId = 100000;
    private string receiveBuffer = "";
    private readonly Decoder receiveDecoder = Encoding.UTF8.GetDecoder();
    private PlayerController localPlayerController;

    private readonly Vector3[] targetRemotePositions = new Vector3[5];
    private readonly Quaternion[] targetRemoteRotations = new Quaternion[5];
    private readonly bool[] hasRemoteStates = new bool[5];
    private readonly float[] targetRemoteSpeeds = new float[5];
    private readonly bool[] targetRemoteRunning = new bool[5];
    private readonly bool[] targetRemoteCrouching = new bool[5];
    private readonly bool[] targetRemoteGrounded = new bool[5];
    private readonly int[] targetRemoteJumpSequences = new int[5];
    private readonly float[] targetRemotePitches = new float[5];
    private readonly float[] remoteStamina = new float[5];
    private readonly bool[] hasRemoteStamina = new bool[5];
    public bool TryGetTeammateStamina(int id, out float stamina)
    {
        stamina = id >= 1 && id < remoteStamina.Length ? remoteStamina[id] : 0f;
        return id >= 1 && id < hasRemoteStamina.Length && hasRemoteStamina[id];
    }

    void Awake()
    {
        Instance = this;
        // The demo map scenes have no serialized clue UI. Keep the server result
        // packets connected to the runtime ending report in those scenes.
        if (ClueManager.instance == null && FindObjectOfType<ClueManager>() == null)
            gameObject.AddComponent<ClueManager>();
        serverIP = PlayerPrefs.GetString("NOA.ServerAddress", serverIP);
        nickname = PlayerPrefs.GetString("NOA.Nickname", nickname);
        joinCode = rememberedJoinCode;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "-serverIP") serverIP = args[++i];
            else if (args[i] == "-joinCode") joinCode = args[++i];
            else if (args[i] == "-serverPort" && int.TryParse(args[i + 1], out int port) &&
                     port > 0 && port <= 65535)
            {
                serverPort = port;
                i++;
            }
        }
        headlessMapProbe = Application.isBatchMode && Array.IndexOf(args, "-mapProbe") >= 0 && serverIP == "127.0.0.1";
        playerId = offlineMode ? 1 : 0;
        if (offlineMode) Role1 = offlineRole;
        if (offlineMode && GetComponent<OfflineTestLighting>() == null)
            gameObject.AddComponent<OfflineTestLighting>();
        matchPlayerRoles[1] = Role1;
        matchPlayerRoles[2] = Role2;
        Application.runInBackground = true;
    }

    public bool IsConnected => isConnected;
    public bool HasRemotePlayerState
    {
        get
        {
            for (int id = 1; id <= PlayerCount; id++)
                if (id != playerId && hasRemoteStates[id]) return true;
            return false;
        }
    }
    public bool GameStarted { get; private set; }
    public int SecondsLeft { get; private set; } = -1;
    private float timeLeftReceivedAt;
    public int DisplaySecondsLeft => SecondsLeft < 0 ? -1 :
        Mathf.Max(0, Mathf.CeilToInt(SecondsLeft - (Time.unscaledTime - timeLeftReceivedAt)));
    public PlayerRole Role1 { get; private set; } = PlayerRole.Healer;
    public PlayerRole Role2 { get; private set; } = PlayerRole.Runner;
    public string ConnectionStatus { get; private set; } = "서버에 연결하는 중...";

    public bool IsConnecting { get; private set; }

    void Start()
    {
        if (!offlineMode)
        {
            ConnectionStatus = "서버 연결 중: " + serverIP + ":" + serverPort;
            if (GetComponent<LobbyManager>() == null) gameObject.AddComponent<LobbyManager>();
            ConnectionStatus = "방을 만들거나 초대 코드로 접속하세요.";
            if (headlessMapProbe)
            {
                AudioListener.volume = 0f;
                AudioListener.pause = true;
                ConnectToServer(serverIP);
            }
            else if (!string.IsNullOrEmpty(ResumeToken))
            {
                resumeRetryDeadline = Time.realtimeSinceStartup + 65f;
                connectionRoutine = StartCoroutine(ConnectAutomatically());
            }
        }
    }

    void Update()
    {
        // 오프라인 모드면 수신/송신 루프 패스
        if (offlineMode) return;
        if (Input.GetKeyDown(KeyCode.F8)) showNetworkMetrics = !showNetworkMetrics;

        if (!isConnected || socket == null) return;

        if (Time.realtimeSinceStartup - lastPacketAt > 15f)
        { HandleConnectionLost(); return; }
        if (HasAssignedPlayerId && Time.realtimeSinceStartup >= nextHeartbeatAt)
        {
            nextHeartbeatAt = Time.realtimeSinceStartup + 2f;
            pingSentAt = Time.realtimeSinceStartup;
            SendMessageToServer("C_PING|" + (++pingSequence) + "\n", "Heartbeat failed");
        }
        if (!isConnected || client == null) return;
        try
        {
            if (client.Client.Poll(0, SelectMode.SelectRead) && client.Client.Available == 0)
            {
                if (receiveBuffer.IndexOf('\n') >= 0) ProcessReceiveBuffer();
                else HandleConnectionLost();
                return;
            }
        }
        catch (SocketException)
        { HandleConnectionLost(); return; }
        ReceivePackets();
        FlushOutgoing();
        if (!isConnected || !HasAssignedPlayerId || !GameStarted || restoringSession) return;
        SendLocalPlayerTransform();
        ApplyRemotePlayerTransform();
    }

    public void ConnectToServer(string address)
    {
        if (isConnected || IsConnecting || GameStarted || isReloading) return;
        address = address?.Trim();
        if (string.IsNullOrEmpty(address) || Uri.CheckHostName(address) == UriHostNameType.Unknown ||
            serverPort < 1 || serverPort > 65535)
        {
            ConnectionStatus = "올바른 서버 주소를 입력하세요. 예: 192.168.0.10";
            return;
        }
        serverIP = address;
        joinCode = joinCode.Trim();
        if (joinCode.Length == 0 || joinCode.Length > 64 ||
            System.Text.RegularExpressions.Regex.IsMatch(joinCode, "[^A-Za-z0-9]"))
        { ConnectionStatus = "서버 접속 코드를 입력하세요."; return; }
        rememberedJoinCode = joinCode;
        resumeRetryDeadline = Time.realtimeSinceStartup + 65f;
        CloseConnection();
        if (LobbyManager.Instance != null) LobbyManager.Instance.ResetState();
        connectionRoutine = StartCoroutine(ConnectAutomatically());
    }

    public bool ConnectUsingInvite(string invite)
    {
        if (isConnected || IsConnecting || GameStarted || isReloading) return false;
        if (!RoomInvite.TryDecode(invite, out string address, out int port, out string code))
        {
            ConnectionStatus = "초대 코드가 올바르지 않거나 게임 버전이 다릅니다.";
            return false;
        }
        serverPort = port;
        joinCode = code;
        ConnectToServer(address);
        return IsConnecting;
    }

    public void LeaveLobby()
    {
        if (GameStarted || isReloading) return;
        if (connectionRoutine != null) StopCoroutine(connectionRoutine);
        connectionRoutine = null;
        resumeRetryDeadline = 0f;
        ForgetSession();
        CloseConnection();
        if (LobbyManager.Instance != null) LobbyManager.Instance.ResetState();
        ConnectionStatus = "대기실에서 나왔습니다. 방을 만들거나 초대 코드로 접속하세요.";
    }

    public void CancelConnection()
    {
        if (!IsConnecting) return;
        if (connectionRoutine != null) StopCoroutine(connectionRoutine);
        connectionRoutine = null;
        CloseConnection();
        ConnectionStatus = "접속을 취소했습니다. 주소를 수정하고 다시 접속할 수 있습니다.";
    }

    private void CloseConnection()
    {
        IsConnecting = false;
        isConnected = false;
        compatibleHandshake = false;
        client?.Close();
        socket = null;
        client = null;
        outgoingPackets.Clear();
        outgoingOffset = pendingBytes = 0;
        RoundTripMs = -1;
        serverMetrics = "서버 지표 수신 대기 중";
        receiveBuffer = "";
        receiveDecoder.Reset();
        if (!GameStarted)
        {
            playerId = 0;
            restoringSession = receivingSnapshot = snapshotApplied = false;
        }
    }

    System.Collections.IEnumerator ConnectAutomatically()
    {
        IsConnecting = true;
        try
        {
            bool resuming = !string.IsNullOrEmpty(ResumeToken);
            float deadlineForAttempts = Time.realtimeSinceStartup + 60f;
            for (int attempt = 0; resuming ? Time.realtimeSinceStartup < deadlineForAttempts : attempt < 3; attempt++)
            {
                ConnectionStatus = "서버 연결 중: " + serverIP + ":" + serverPort + " (" + (attempt + 1) + "회)";
                client = new TcpClient();
                System.Threading.Tasks.Task task = null;
                try { task = client.ConnectAsync(serverIP, serverPort); }
                catch (Exception) { client.Close(); }
                if (task != null)
                {
                    // Observe errors even when a timed-out or cancelled connection finishes later.
                    _ = task.ContinueWith(t => { var ignored = t.Exception; },
                        System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
                    float deadline = Time.realtimeSinceStartup + 2f;
                    while (!task.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
                    if (task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && client.Connected)
                    {
                        socket = client.Client;
                        socket.NoDelay = true;
                        socket.Blocking = false;
                        isConnected = true;
                        lastPacketAt = Time.realtimeSinceStartup;
                        ConnectionStatus = "서버에 연결됐습니다.";
                        if (!headlessMapProbe)
                        {
                            PlayerPrefs.SetString("NOA.ServerAddress", serverIP);
                            PlayerPrefs.Save();
                        }
                        yield break;
                    }
                }
                client.Close();
                yield return new WaitForSecondsRealtime(resuming ? 1f : 0.3f);
            }
            CloseConnection();
            ConnectionStatus = "연결 실패: 서버 주소와 실행 상태를 확인한 뒤 다시 접속하세요.";
        }
        finally { IsConnecting = false; connectionRoutine = null; }
    }

    // 닉네임에서 구분자/개행을 제거하고 16자로 제한한다(서버와 동일 규칙).
    static string SanitizeName(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var sb = new System.Text.StringBuilder();
        foreach (char c in value.Trim())
            if (c != '|' && c != '\n' && c != '\r') sb.Append(c);
        string result = sb.ToString();
        return result.Length > 16 ? result.Substring(0, 16) : result;
    }

    public void SelectRole(int role) => SendMessageToServer("C_ROLE|" + role + "\n", "Role failed");
    public void SendTeamPing(int kind, Vector3 position)
    {
        if (!GameStarted || restoringSession || kind < 0 || kind >= TeamPingUI.PingCount) return;
        SendMessageToServer(string.Format(CultureInfo.InvariantCulture,
            "C_TEAM_PING|{0}|{1:F2}|{2:F2}|{3:F2}\n", kind, position.x, position.y, position.z), "Team ping failed");
    }
    public void SetReady(bool value) => SendMessageToServer("C_READY|" + (value ? 1 : 0) + "\n", "Ready failed");
    public void RequestStart() => SendMessageToServer("C_START\n", "Start failed");
    public void RequestRestart()
    {
        if (offlineMode) { ReturnToLobby(); return; }
        SendMessageToServer("C_RESTART|" + playerId + "\n", "Restart request failed");
    }

    public void ReturnToLobby()
    {
        if (isReloading) return;
        ForgetSession();
        isReloading = true;
        StartCoroutine(ReloadLobby());
    }

    private System.Collections.IEnumerator ReloadLobby()
    {
        isConnected = false;

        if (client != null) client.Close();
        Time.timeScale = 1f;
        yield return new WaitForSecondsRealtime(0.7f);
        // A defeat report opens an additive runtime scene; reload the match scene.
        SceneManager.LoadScene(gameObject.scene.name);
    }

    public void SendPuzzlePad(int padId, bool active)
    {
        // The server validates the pad against its most recent MOVE packet.
        // Send this position first so an entry is not rejected due to the
        // regular movement send interval.
        if (active) SendLocalPlayerTransform(true);
        SendMessageToServer("C_PUZZLE_PAD|" + playerId + "|" + padId + "|" +
            (active ? 1 : 0) + "\n", "Puzzle pad failed");
    }

    public void SendPuzzleChoice(int index) =>
        SendMessageToServer("C_PUZZLE_CHOOSE|" + playerId + "|" + index + "\n", "Puzzle choice failed");

    public void SendMimicState(int mimicId, int state)
    {
        if (offlineMode || playerId != AuthorityPlayerId || mimicId <= 0) return;
        SendMessageToServer($"C_MIMIC_STATE|{playerId}|{mimicId}|{state}\n", "Mimic state failed");
    }

    public int SendMimicFire(int mimicId, int targetId, Vector3 start, Vector3 direction,
                             float speed, int damage)
    {
        if (offlineMode || playerId != AuthorityPlayerId || mimicId <= 0 || !isConnected) return 0;
        int shotId = nextMimicShotId++;
        string message = string.Format(CultureInfo.InvariantCulture,
            "C_MIMIC_FIRE|{0}|{1}|{2}|{3}|{4:F3}|{5:F3}|{6:F3}|{7:F3}|{8:F3}|{9:F3}|{10:F2}|{11}\n",
            playerId, mimicId, shotId, targetId, start.x, start.y, start.z,
            direction.x, direction.y, direction.z, speed, damage);
        SendMessageToServer(message, "Mimic projectile failed");
        return shotId;
    }

    public void SendMimicHit(int shotId)
    {
        if (offlineMode || shotId <= 0) return;
        SendMessageToServer($"C_MIMIC_HIT|{playerId}|{shotId}\n", "Mimic hit failed");
    }

    void SendLocalPlayerTransform(bool force = false)
    {
        if (localPlayerTransform == null) return;
        if (!force)
        {
            sendTimer += Time.deltaTime;
            if (sendTimer < sendInterval) return;
        }
        sendTimer = 0f;

        Vector3 pos = localPlayerTransform.position;
        float rotY = localPlayerTransform.eulerAngles.y;
        float animSpeed = localPlayerController != null ? localPlayerController.CurrentAnimSpeed : 0f;
        bool isRunning = localPlayerController != null && localPlayerController.IsRunningState;
        bool isCrouching = localPlayerController != null && localPlayerController.IsCrouchingState;
        bool isGrounded = localPlayerController != null && localPlayerController.IsGroundedState;
        int jumpSequence = localPlayerController != null ? localPlayerController.JumpSequence : 0;

        string message = string.Format(
            CultureInfo.InvariantCulture,
            "MOVE|{0}|{1:F2}|{2:F2}|{3:F2}|{4:F2}|{5:F2}|{6}|{7}|{8}|{9}|{10:F1}\n",
            playerId, pos.x, pos.y, pos.z, rotY, animSpeed,
            isRunning ? 1 : 0, isCrouching ? 1 : 0, isGrounded ? 1 : 0, jumpSequence,
            localPlayerController != null ? Mathf.Clamp(localPlayerController.currentStamina, 0f,
                localPlayerController.maxStamina) : 0f
        );
        SendMessageToServer(message, "플레이어 위치 전송 실패");
        if (localPlayerController != null && !localPlayerController.IsFullyDeadState)
        {
            Camera view = localPlayerTransform.GetComponentInChildren<Camera>(true);
            if (view != null)
            {
                float pitch = Mathf.DeltaAngle(0f, view.transform.localEulerAngles.x);
                SendMessageToServer(string.Format(CultureInfo.InvariantCulture,
                    "C_VIEW_PITCH|{0}|{1:F2}\n", playerId, pitch), "시점 전송 실패");
            }
        }
    }

    public void SendNoise(Vector3 position, float noiseAmount)
    {
        if (offlineMode) return;
        string message = string.Format(
            CultureInfo.InvariantCulture,
            "C_NOISE|{0}|{1:F2}|{2:F2}|{3:F2}|{4:F2}\n",
            playerId, position.x, position.y, position.z, noiseAmount
        );
        SendMessageToServer(message, "소음 정보 전송 실패");
    }

    public void ReportMapPreparationFailure(string reason)
    {
        ConnectionStatus = "맵 준비 실패: " + DescribeMapFailure(reason);
        if (ClueManager.instance != null)
            ClueManager.instance.ShowConnectionLost("맵 준비 실패");
        if (!offlineMode && isConnected && HasAssignedPlayerId)
            SendMessageToServer("C_NAV_FAIL|" + playerId + "\n", "Map failure report failed");
    }

    static string DescribeMapFailure(string reason)
    {
        switch (reason)
        {
            case "Invalid map configuration": return "맵 설정을 확인하세요.";
            case "Missing room prefab": return "방 프리팹이 누락됐습니다.";
            case "All map layout attempts failed": return "배치 가능한 맵을 만들지 못했습니다. 로비에서 다시 시작하세요.";
            case "Required map entities could not be spawned": return "플레이어·몬스터·단서를 안전한 위치에 배치하지 못했습니다.";
            case "Map or item layout differs between clients": return "두 플레이어의 맵 또는 아이템 배치가 다릅니다. 같은 빌드인지 확인하세요.";
            case "Exit door missing": return "탈출문이 생성되지 않았습니다. 방을 다시 시작하세요.";
            case "Invalid navigation edges": return "맵의 이동 경로 정보를 확인할 수 없습니다.";
            case "Monster spawn is not walkable": return "몬스터 시작 위치가 이동 가능한 바닥에 없습니다.";
            case "Timed out waiting for matching navigation maps": return "동료의 맵 준비가 제한 시간 안에 끝나지 않았습니다.";
        }
        if (!string.IsNullOrEmpty(reason) && reason.StartsWith("Map generation failed on Player ", StringComparison.Ordinal))
            return "플레이어 " + reason.Substring("Map generation failed on Player ".Length) + "의 맵 생성에 실패했습니다.";
        return "맵 생성 또는 동기화에 실패했습니다. 로비에서 다시 시작하세요.";
    }

    static string DescribeLobbyError(string reason)
    {
        switch (reason)
        {
            case "Lobby full": return "로비가 가득 찼습니다.";
            case "Invalid join code": return "서버 접속 코드가 틀렸습니다.";
            case "Protocol version mismatch": return "서버 버전이 맞지 않습니다. 최신 빌드를 사용하세요.";
            case "Role taken": return "동료가 이미 선택한 직업입니다. 다른 직업을 선택하세요.";
            case "Match in progress. Try again after the session ends.": return "게임이 진행 중입니다. 종료 후 다시 접속하세요.";
            default: return "서버 요청이 거절됐습니다. 직업과 준비 상태를 확인하세요.";
        }
    }

    public void SendNavigationMap(int seed, int width, int height, float originX,
                                  float originZ, float step, float gateX, float gateZ,
                                  float gateHalfWidth, Vector3[] monsterPositions,
                                  string edgeMask, DoorInteraction[] doors)
    {
        if (offlineMode || !isConnected || !HasAssignedPlayerId ||
            string.IsNullOrEmpty(edgeMask) || edgeMask.Length != width * height ||
            monsterPositions == null || (monsterPositions.Length != 2 && monsterPositions.Length != 6)) return;

        StringBuilder header = new StringBuilder(string.Format(CultureInfo.InvariantCulture,
            "C_NAV_BEGIN|{0}|{1}|{2}|{3}|{4:F2}|{5:F2}|{6:F2}|{7:F2}|{8:F2}|{9:F2}",
            playerId, seed, width, height, originX, originZ, step, gateX, gateZ,
            gateHalfWidth));
        foreach (Vector3 position in monsterPositions)
            header.AppendFormat(CultureInfo.InvariantCulture, "|{0:F2}|{1:F2}|{2:F2}",
                position.x, position.y, position.z);
        header.Append('\n');
        SendMessageToServer(header.ToString(), "Navigation map header failed");

        if (doors != null)
            foreach (DoorInteraction door in doors)
            {
                if (door == null) continue;
                Vector3 anchor = door.GetNetworkAnchor();
                string doorPacket = string.Format(CultureInfo.InvariantCulture,
                    "C_NAV_DOOR|{0}|{1}|{2:F2}|{3:F2}|{4:F2}|{5}\n",
                    playerId, door.NetworkId, anchor.x, anchor.y, anchor.z,
                    door.RequiresPuzzleCompletion ? 4 :
                    door.RequiredBreakerIndex >= 0 ? door.RequiredBreakerIndex + 1 : 0);
                SendMessageToServer(doorPacket, "Navigation door upload failed");
            }

        if (CoopShapePuzzle.Instance != null)
            for (int padId = 1; padId <= 2; padId++)
            {
                Vector3 pad = CoopShapePuzzle.Instance.GetAssignedPad(padId);
                string padPacket = string.Format(CultureInfo.InvariantCulture,
                    "C_NAV_PAD|{0}|{1}|{2:F2}|{3:F2}|{4:F2}\n",
                    playerId, padId, pad.x, pad.y, pad.z);
                SendMessageToServer(padPacket, "Navigation pad upload failed");
            }

        if (potionItems != null)
            foreach (PotionItem item in potionItems)
            {
                if (item == null || item.itemData == null || item.itemId <= 0) continue;
                Vector3 position = item.ServerPickupPosition;
                string itemPacket = string.Format(CultureInfo.InvariantCulture,
                    "C_NAV_ITEM|{0}|{1}|{2}|{3:F2}|{4:F2}|{5:F2}\n",
                    playerId, item.itemId, item.itemData.type,
                    position.x, position.y, position.z);
                SendMessageToServer(itemPacket, "Navigation item upload failed");
            }

        foreach (ChairInteraction prop in networkChairs)
            if (prop != null) SendNavigationProp("Chair", prop.NetworkId, prop.RewardId, prop.transform.position);
        foreach (CassetteInteraction prop in networkCassettes)
            if (prop != null) SendNavigationProp("Cassette", prop.NetworkId, prop.RewardId, prop.transform.position);
        foreach (BarrelInteraction prop in networkBarrels)
            if (prop != null) SendNavigationProp("Barrel", prop.NetworkId, prop.RewardId, prop.transform.position);
        foreach (BedInteraction prop in networkBeds)
            if (prop != null) SendNavigationProp("Bed", prop.NetworkId, prop.RewardId, prop.InteractionAnchor);

        if (PowerRestoration.Instance != null)
            for (int i = 0; i < 6; i++)
            {
                Vector3 position = PowerRestoration.Instance.Position(i);
                SendMessageToServer(string.Format(CultureInfo.InvariantCulture,
                    "C_NAV_ITEM|{0}|{1}|{2}|{3:F2}|{4:F2}|{5:F2}\n", playerId, 240 + i,
                    i < 3 ? "PowerFuse" : "PowerBreaker", position.x, position.y, position.z),
                    "Power quest upload failed");
            }

        foreach (CabinetInteraction cabinet in FindObjectsOfType<CabinetInteraction>())
            SendNavigationProp("Cabinet", cabinet.NetworkId, cabinet.RewardId, cabinet.transform.position);

        const int chunkSize = 1000;
        SlidingDoorInteraction exitDoor = FindObjectOfType<SlidingDoorInteraction>();
        if (exitDoor != null) SendNavigationProp("ExitDoor", 1, 0, exitDoor.NetworkAnchor);
        Room111LeverGate leverGate = FindObjectOfType<Room111LeverGate>();
        if (leverGate != null)
        {
            SendNavigationProp("Lever", leverGate.NetworkId, 0, leverGate.LeverPosition);
            SendNavigationProp("EmergencyExit", leverGate.NetworkId, 0, leverGate.EmergencyPosition);
        }
        for (int offset = 0, sequence = 0; offset < edgeMask.Length; offset += chunkSize, sequence++)
            SendMessageToServer("C_NAV_CHUNK|" + playerId + "|" + sequence + "|" +
                                edgeMask.Substring(offset, Mathf.Min(chunkSize, edgeMask.Length - offset)) +
                                "\n", "Navigation map chunk failed");
        SendMessageToServer("C_NAV_END|" + playerId + "\n", "Navigation map end failed");
        if (restoringSession) StartCoroutine(RequestSnapshot());
    }

    public void SendRepairHit(int sequence, float elapsed)
    {
        if (!offlineMode && !restoringSession && isConnected)
            SendMessageToServer("C_REPAIR_HIT|" + sequence + "|" + elapsed.ToString("F4", CultureInfo.InvariantCulture) + "\n", "Repair input failed");
    }

    public void SendRepairCancel()
    {
        if (!offlineMode && !restoringSession && isConnected)
            SendMessageToServer("C_REPAIR_CANCEL\n", "Repair cancellation failed");
    }

    public void SendPowerRequest(int objectId)
    {
        if (!offlineMode && !restoringSession && isConnected && HasAssignedPlayerId)
            SendMessageToServer($"C_POWER|{playerId}|{objectId}\n", "Power interaction failed");
    }

    public void RegisterDoors(DoorInteraction[] doors)
    {
        networkDoors = doors ?? Array.Empty<DoorInteraction>();
    }

    public void RegisterProps(ChairInteraction[] chairs, CassetteInteraction[] cassettes,
        BarrelInteraction[] barrels, BedInteraction[] beds)
    {
        networkChairs = chairs ?? Array.Empty<ChairInteraction>();
        networkCassettes = cassettes ?? Array.Empty<CassetteInteraction>();
        networkBarrels = barrels ?? Array.Empty<BarrelInteraction>();
        networkBeds = beds ?? Array.Empty<BedInteraction>();
    }

    private void SendNavigationProp(string kind, int id, int rewardId, Vector3 anchor)
    {
        SendMessageToServer(string.Format(CultureInfo.InvariantCulture,
            "C_NAV_PROP|{0}|{1}|{2}|{3}|{4:F2}|{5:F2}|{6:F2}\n",
            playerId, kind, id, rewardId, anchor.x, anchor.y, anchor.z),
            "Navigation prop upload failed");
    }

    public void SendPropUse(string kind, int id, bool opening = true)
    {
        if (offlineMode || restoringSession || !isConnected || !GameStarted || id <= 0) return;
        SendMessageToServer($"C_PROP_USE|{playerId}|{kind}|{id}|{(opening ? 1 : 0)}\n", "Prop interaction failed");
    }

    public void SendEscapeCode(string code)
    {
        if (offlineMode || restoringSession || !isConnected || !GameStarted ||
            code == null || code.Length != 3) return;
        SendMessageToServer($"C_PROP_USE|{playerId}|ExitDoor|1|1|{code}\n", "Escape code failed");
    }

    public void SendDoorToggle(int doorId, int openingDirection)
    {
        if (offlineMode || doorId <= 0) return;
        SendMessageToServer($"C_DOOR_TOGGLE|{playerId}|{doorId}|{openingDirection}\n",
            "Door toggle failed");
    }

    public bool SendItemPickupRequest(int itemId, ItemData itemData)
    {
        if (offlineMode)
        {
            // 오프라인 모드에서는 서버 응답 없이 로컬에서 즉시 획득 처리
            ApplyOfflineItemPickup(itemId);
            return true;
        }

        string itemType = itemData != null ? itemData.type.ToString() : "Unknown";
        string message = string.Format(
            CultureInfo.InvariantCulture,
            "C_ITEM_PICKUP|{0}|{1}|{2}\n",
            playerId, itemId, itemType
        );
        if (restoringSession || !isConnected || !HasAssignedPlayerId || socket == null) return false;
        Debug.Log("[Item] Sending pickup request: player=" + playerId + " item=" + itemId +
            " type=" + itemType);
        SendMessageToServer(message, "아이템 획득 요청 전송 실패");
        return isConnected;
    }

    public bool SendItemUseRequest(int itemId, ItemData.ItemType itemType,
        int targetPlayerId, Vector3 destination)
    {
        if (offlineMode || restoringSession || !isConnected || !HasAssignedPlayerId || socket == null) return false;
        string message = string.Format(
            CultureInfo.InvariantCulture,
            "C_ITEM_USE|{0}|{1}|{2}|{3}|{4:F2}|{5:F2}|{6:F2}\n",
            playerId, itemId, itemType, targetPlayerId,
            destination.x, destination.y, destination.z
        );
        SendMessageToServer(message, "Item use request failed");
        return isConnected;
    }

    // [추가] 힐러 스킬: 서버로 특정 플레이어의 체력 회복을 요청합니다.
    public bool SendPlayerHealRequest()
    {
        if (offlineMode || restoringSession || !isConnected || !HasAssignedPlayerId || socket == null)
            return false;
        SendMessageToServer("C_PLAYER_HEAL|" + playerId + "\n", "Heal request failed");
        return isConnected;
    }

    public bool SendRunnerTauntRequest()
    {
        if (offlineMode || restoringSession || !isConnected || !GameStarted ||
            !HasAssignedPlayerId || socket == null) return false;
        SendMessageToServer("C_RUNNER_TAUNT|" + playerId + "\n", "Runner taunt failed");
        return isConnected;
    }

    public bool SendFuseVisionRequest()
    {
        if (offlineMode || restoringSession || !isConnected || !GameStarted ||
            !HasAssignedPlayerId || socket == null) return false;
        SendMessageToServer("C_FUSE_VISION|" + playerId + "\n", "Fuse vision request failed");
        return isConnected;
    }

    void ApplyOfflineItemPickup(int itemId)
    {
        if (potionItems == null || potionItems.Length == 0)
            potionItems = FindObjectsOfType<PotionItem>(true);

        foreach (PotionItem item in potionItems)
        {
            if (item != null && item.itemId == itemId)
            {
                if (!item.gameObject.activeInHierarchy || !item.PickupUnlocked) return;
                bool wasPicked = item.IsPicked;
                item.ApplyServerPickup(1);
                // Offline pickup is confirmed immediately; do not replay for an already picked item.
                if (!wasPicked && item.IsPicked) GamePresentation.Ensure().PlayPickupSound();
                if (item.itemData != null && item.itemData.type == ItemData.ItemType.Clue && ClueManager.instance != null)
                {
                    ClueManager.instance.RecordClue(itemId);
                    if (itemId <= 4) ClueManager.instance.AddClue();
                    ClueManager.instance.ShowCluePickupNotice(itemId, 1, ClueManager.instance.clueCount);
                }
                return;
            }
        }
    }

    void SendMessageToServer(string message, string errorMessage)
    {
        if (!isConnected || !HasAssignedPlayerId || socket == null) return;
        if (restoringSession && !message.StartsWith("C_NAV_", StringComparison.Ordinal) &&
            !message.StartsWith("C_RESUME_", StringComparison.Ordinal) && !message.StartsWith("C_PING", StringComparison.Ordinal)) return;
        QueuePacket(message);
    }

    void QueuePacket(string message)
    {
        if (!isConnected || socket == null) return;
        byte[] data = Encoding.UTF8.GetBytes(message);
        if (pendingBytes + data.Length > MaxPendingBytes)
        {
            Debug.LogError("[Network] Outgoing queue limit exceeded.");
            HandleConnectionLost();
            return;
        }
        outgoingPackets.Enqueue(data);
        pendingBytes += data.Length;
    }

    void FlushOutgoing()
    {
        if (!isConnected || socket == null) return;
        int budget = 64 * 1024;
        try
        {
            while (outgoingPackets.Count > 0 && budget > 0)
            {
                byte[] data = outgoingPackets.Peek();
                int length = socket.Send(data, outgoingOffset,
                    Mathf.Min(budget, data.Length - outgoingOffset), SocketFlags.None);
                if (length <= 0) { HandleConnectionLost(); return; }
                outgoingOffset += length;
                pendingBytes -= length;
                budget -= length;
                if (outgoingOffset == data.Length) { outgoingPackets.Dequeue(); outgoingOffset = 0; }
            }
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.WouldBlock) { }
        catch (Exception e)
        {
            Debug.LogError("[Network] 송신 실패: " + e.Message);
            HandleConnectionLost();
        }
    }

    void HandleConnectionLost()
    {
        CloseConnection();
        if (!ConnectionStatus.StartsWith("로비가 가득", StringComparison.Ordinal) &&
            !ConnectionStatus.StartsWith("게임이 진행 중", StringComparison.Ordinal) &&
            !ConnectionStatus.StartsWith("서버 버전", StringComparison.Ordinal))
            ConnectionStatus = "서버 연결이 끊겼습니다.";
        if (GameStarted && !isReloading && !string.IsNullOrEmpty(ResumeToken))
        {
            isReloading = true;
            ConnectionStatus = "연결 복구 중입니다. 서버가 60초 동안 자리를 보관합니다.";
            StartCoroutine(ReloadLobby());
        }
        else if (!GameStarted && !isReloading && !string.IsNullOrEmpty(ResumeToken) &&
                 Time.realtimeSinceStartup < resumeRetryDeadline)
            connectionRoutine = StartCoroutine(RetryResume());
    }

    void ReceivePackets()
    {
        try
        {
            int budget = 64 * 1024;
            while (socket != null && socket.Available > 0 && budget > 0)
            {
                int length;
                try { length = socket.Receive(receiveBytes, 0, Mathf.Min(receiveBytes.Length, budget), SocketFlags.None); }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.WouldBlock) { break; }
                if (length <= 0) { HandleConnectionLost(); return; }
                budget -= length;
                lastPacketAt = Time.realtimeSinceStartup;
                int characterCount = receiveDecoder.GetChars(receiveBytes, 0, length, receiveCharacters, 0, false);
                receiveBuffer += new string(receiveCharacters, 0, characterCount);
                if (receiveBuffer.Length > MaxPendingBytes)
                { Debug.LogError("[Network] Receive queue limit exceeded."); HandleConnectionLost(); return; }
            }
            ProcessReceiveBuffer();
        }
        catch (Exception e)
        {
            Debug.LogError("[Network] 수신 실패: " + e);
            HandleConnectionLost();
        }
    }

    void ProcessReceiveBuffer()
    {
        for (int count = 0; count < 256 && isConnected; count++)
        {
            int newlineIndex = receiveBuffer.IndexOf('\n');
            if (newlineIndex < 0) break;
            string packet = receiveBuffer.Substring(0, newlineIndex).Trim();
            receiveBuffer = receiveBuffer.Substring(newlineIndex + 1);

            if (!string.IsNullOrEmpty(packet)) ProcessPacket(packet);
        }
    }

    void ProcessPacket(string packet)
    {
        string[] parts = packet.Split('|');
        if (parts.Length < 1) return;

        if (restoringSession && !receivingSnapshot && !snapshotApplied &&
            parts[0] != "START" && parts[0] != "S_SNAPSHOT_BEGIN" &&
            parts[0] != "S_PONG" && parts[0] != "S_NET_STATS" && parts[0] != "S_NAV_ERROR" &&
            parts[0] != "S_SESSION_END") return;

        switch (parts[0])
        {
            case "S_HELLO_REQUIRED":
                if (parts.Length != 2 || !int.TryParse(parts[1], out int protocol) || protocol != ProtocolVersion)
                { CloseConnection(); ConnectionStatus = "서버 버전이 맞지 않습니다. 최신 빌드를 사용하세요."; break; }
                compatibleHandshake = true;
                QueuePacket($"C_HELLO|{ProtocolVersion}|{joinCode}\n");
                ConnectionStatus = "접속 코드 확인 중...";
                break;
            case "S_POWER":
                if (PowerRestoration.Instance != null) PowerRestoration.Instance.ApplyState(parts);
                break;
            case "S_REPAIR":
                if (PowerRestoration.Instance != null) PowerRestoration.Instance.ApplyRepairChallenge(parts);
                break;
            case "S_REPAIR_END":
                if (PowerRestoration.Instance != null && parts.Length == 2) PowerRestoration.Instance.EndRepair(parts[1]);
                break;
            case "S_SESSION":
                if (parts.Length == 2) { PlayerPrefs.SetString(SessionKey, parts[1]); PlayerPrefs.Save(); }
                break;
            case "S_RESUME_REQUIRED":
                if (parts.Length != 2 || !int.TryParse(parts[1], out int resumeProtocol) || resumeProtocol != ProtocolVersion)
                { CloseConnection(); ConnectionStatus = "서버 버전이 맞지 않습니다. 최신 빌드를 사용하세요."; break; }
                compatibleHandshake = true;
                if (string.IsNullOrEmpty(ResumeToken))
                {
                    CloseConnection();
                    ConnectionStatus = "게임이 진행 중입니다. 기존 참가자만 재접속할 수 있습니다.";
                }
                else
                {
                    QueuePacket("C_RESUME|" + ResumeToken + "|" + ProtocolVersion + "\n");
                }
                break;
            case "S_RESUME_RETRY":
                CloseConnection();
                if (Time.realtimeSinceStartup < resumeRetryDeadline)
                    connectionRoutine = StartCoroutine(RetryResume());
                else ConnectionStatus = "기존 연결 종료를 확인하지 못했습니다. 잠시 뒤 다시 접속하세요.";
                break;
            case "S_RESUME_REJECTED":
                ForgetSession();
                CloseConnection();
                ConnectionStatus = "재접속 유예가 끝났거나 이미 접속된 참가자입니다.";
                break;
            case "S_RESUME_ACCEPTED":
                restoringSession = true;
                ConnectionStatus = "맵과 게임 상태를 복원하는 중입니다.";
                break;
            case "S_SNAPSHOT_BEGIN":
                receivingSnapshot = true;
                break;
            case "S_SNAPSHOT_PLAYER":
                RestorePlayer(parts);
                break;
            case "S_SNAPSHOT_ITEM":
                ProcessItemPickupPacket(parts);
                break;
            case "S_SNAPSHOT_END":
                receivingSnapshot = false;
                snapshotApplied = true;
                SendMessageToServer("C_RESUME_ACK\n", "Resume confirmation failed");
                break;
            case "S_RESUME_COMPLETE":
                restoringSession = false;
                ConnectionStatus = "기존 경기에 재접속했습니다.";
                connectionNoticeUntil = Time.unscaledTime + 5f;
                SetLocalInputEnabled(true);
                break;
            case "S_AUTHORITY":
                if (parts.Length == 3 && int.TryParse(parts[1], out int authority) &&
                    int.TryParse(parts[2], out int epoch))
                {
                    AuthorityPlayerId = authority;
                    if (authorityEpoch != epoch)
                    {
                        authorityEpoch = epoch;
                        nextMimicShotId = epoch * 100000;
                        foreach (MimicLaptop mimic in FindObjectsByType<MimicLaptop>(FindObjectsSortMode.None))
                            mimic.ResetNetworkAuthority();
                    }
                }
                break;
            case "S_CONNECTION":
                if (parts.Length == 3 && int.TryParse(parts[1], out int connectionId))
                {
                    GameObject peer = GetPlayerObject(connectionId);
                    if (peer != null && connectionId != playerId) peer.SetActive(parts[2] == "1");
                    connectionNoticeUntil = Time.unscaledTime + 5f;
                    ConnectionStatus = "플레이어 " + connectionId + (parts[2] == "1" ? " 복귀" : " 연결 끊김 · 재접속 대기");
                }
                break;
            case "S_PONG":
                if (parts.Length == 2 && int.TryParse(parts[1], out int pong) && pong == pingSequence)
                    RoundTripMs = Mathf.RoundToInt((Time.realtimeSinceStartup - pingSentAt) * 1000f);
                break;
            case "S_NET_STATS":
                if (parts.Length == 10)
                    serverMetrics = $"수신 {parts[1]} B/s · {parts[3]} 패킷/s\n송신 {parts[2]} B/s · {parts[4]} 패킷/s\n서버 평균 처리 {parts[5]} ms · 대기 {parts[6]} B\n끊김 {parts[7]} · 재접속 {parts[8]} · 오류 {parts[9]}";
                break;
            case "ID":
                if (!compatibleHandshake)
                { CloseConnection(); ConnectionStatus = "서버 버전이 맞지 않습니다. 최신 빌드를 사용하세요."; break; }
                if (!GameStarted && parts.Length == 2 &&
                    int.TryParse(parts[1], out int assignedPlayerId) && assignedPlayerId >= 1 && assignedPlayerId <= 4)
                {
                    playerId = assignedPlayerId;
                    ConnectionStatus = "서버 연결 완료 · 플레이어 " + playerId;
                    Debug.Log("[Network] Server assigned Player " + playerId);
                    if (!string.IsNullOrEmpty(nickname))
                    {
                        PlayerPrefs.SetString("NOA.Nickname", nickname);
                        SendMessageToServer("C_NAME|" + SanitizeName(nickname) + "\n", "Name failed");
                    }
                }
                break;
            case "START":
                // 서버로부터 "START|시드번호" 를 받으면 맵 생성기에 전달
                if (parts.Length >= 2 && int.TryParse(parts[1], out int seed))
                {
                    MapGenerator mg = FindObjectOfType<MapGenerator>();
                    if (HasAssignedPlayerId && !GameStarted && mg != null && parts.Length >= 5 &&
                        int.TryParse(parts[2], out int participantCount) && participantCount >= 2 && participantCount <= 4 &&
                        parts.Length == participantCount + 3)
                    {
                        for (int id = 1; id <= participantCount; id++)
                            if (!int.TryParse(parts[id + 2], out int role) || role < 0 || role > 3)
                                return;
                            else matchPlayerRoles[id] = (PlayerRole)role;
                        PlayerCount = participantCount;
                        Role1 = matchPlayerRoles[1]; Role2 = matchPlayerRoles[2];
                        GameStarted = true; mg.GenerateMap(seed);
                        lastPacketAt = Time.realtimeSinceStartup;
                        if (restoringSession) SetLocalInputEnabled(false);
                    }
                }
                break;
            case "LOBBY":
                ForgetSession();
                if (LobbyManager.Instance != null && !LobbyManager.Instance.ApplyState(parts))
                    ConnectionStatus = "서버 버전이 맞지 않습니다. 최신 Release 서버로 다시 빌드하세요.";
                break;
            case "S_NAMES":
                if (LobbyManager.Instance != null) LobbyManager.Instance.ApplyNames(parts);
                break;
            case "ERROR":
                ConnectionStatus = parts.Length > 1 ? DescribeLobbyError(parts[1]) : "서버 오류가 발생했습니다.";
                if (parts.Length > 1 && (parts[1] == "Protocol version mismatch" ||
                    parts[1] == "Invalid join code" || parts[1] == "Lobby full")) CloseConnection();
                break;
            case "S_NAV_READY":
                Debug.Log("[Network] Server navigation map confirmed by both clients; server AI active.");
                break;
            case "S_TIME_LEFT":
                if (parts.Length >= 2 && int.TryParse(parts[1], out int secondsLeft) &&
                    secondsLeft >= 0 && secondsLeft <= 600)
                {
                    SecondsLeft = secondsLeft;
                    timeLeftReceivedAt = Time.unscaledTime;
                }
                break;
            case "S_SESSION_END":
                ForgetSession();
                ConnectionStatus = "경기가 종료됐습니다. 로비로 돌아가 다시 시작할 수 있습니다.";
                break;
            case "S_NAV_ERROR":
                ConnectionStatus = "맵 준비 실패: " + DescribeMapFailure(parts.Length > 1 ? parts[1] : "");
                Debug.LogError("[Network] " + ConnectionStatus);
                if (ClueManager.instance != null)
                    ClueManager.instance.ShowConnectionLost("맵 준비 실패");
                break;
            case "S_PEER_LEFT":
                ConnectionStatus = "동료의 연결이 끊겼습니다.";
                if (ClueManager.instance != null)
                    ClueManager.instance.ShowConnectionLost("동료 연결 종료");
                break;
            case "S_PUZZLE_PADS":
                if (CoopShapePuzzle.Instance != null) CoopShapePuzzle.Instance.SetPads(parts);
                break;
            case "S_PUZZLE_RESET":
                if (CoopShapePuzzle.Instance != null) CoopShapePuzzle.Instance.ResetProgress();
                break;
            case "S_PUZZLE_CLUE":
                if (CoopShapePuzzle.Instance != null) CoopShapePuzzle.Instance.SetClue(parts);
                break;
            case "S_PUZZLE_CHOICES":
                if (CoopShapePuzzle.Instance != null) CoopShapePuzzle.Instance.SetChoices(parts);
                break;
            case "S_PUZZLE_PROGRESS":
                if (CoopShapePuzzle.Instance != null) CoopShapePuzzle.Instance.SetProgress(parts);
                break;
            case "S_PUZZLE_WRONG":
                if (CoopShapePuzzle.Instance != null) CoopShapePuzzle.Instance.SetWrong();
                break;
            case "S_PUZZLE_SOLVED":
                if (CoopShapePuzzle.Instance != null) CoopShapePuzzle.Instance.SetSolved();
                break;
            case "MOVE": ProcessMovePacket(parts); break;
            case "S_MOVE_CORRECT":
                if (localPlayerTransform != null && parts.Length == 4 &&
                    float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float correctedX) &&
                    float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float correctedY) &&
                    float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float correctedZ) &&
                    !float.IsNaN(correctedX) && !float.IsInfinity(correctedX) &&
                    !float.IsNaN(correctedY) && !float.IsInfinity(correctedY) &&
                    !float.IsNaN(correctedZ) && !float.IsInfinity(correctedZ))
                {
                    var character = localPlayerTransform.GetComponent<CharacterController>();
                    bool wasEnabled = character != null && character.enabled;
                    if (wasEnabled) character.enabled = false;
                    localPlayerTransform.position = new Vector3(correctedX, correctedY, correctedZ);
                    if (wasEnabled) character.enabled = true;
                    sendTimer = sendInterval;
                }
                break;
            case "S_VIEW_PITCH": ProcessViewPitchPacket(parts); break;
            case "S_MONSTER_STATE": ProcessMonsterStatePacket(parts); break;
            case "S_MIMIC_STATE": ProcessMimicStatePacket(parts); break;
            case "S_MIMIC_FIRE": ProcessMimicFirePacket(parts); break;
            case "S_NOISE": ProcessNoisePacket(parts); break;
            case "S_PLAYER_DAMAGE": ProcessPlayerDamagePacket(parts); break;
            case "S_PLAYER_HP": ProcessPlayerHpPacket(parts); break;
            case "S_PLAYER_HEAL_RESULT": ProcessPlayerHealResultPacket(parts); break;
            case "S_RUNNER_TAUNT":
                if (parts.Length == 4 && int.TryParse(parts[1], out int tauntAccepted) &&
                    float.TryParse(parts[2], System.Globalization.NumberStyles.Float,
                        CultureInfo.InvariantCulture, out float tauntCooldown) &&
                    float.TryParse(parts[3], System.Globalization.NumberStyles.Float,
                        CultureInfo.InvariantCulture, out float tauntDuration))
                    GetPlayerObject(playerId)?.GetComponent<RunnerTaunt>()?.ApplyServerResult(
                        tauntAccepted, tauntCooldown, tauntDuration);
                break;
            case "S_FUSE_VISION_STATE":
                if (parts.Length == 2 && int.TryParse(parts[1], out int visionUses))
                    GetPlayerObject(playerId)?.GetComponent<ExplorerFuseVision>()?.RestoreUses(visionUses);
                break;
            case "S_FUSE_VISION":
                if (parts.Length == 7 && int.TryParse(parts[1], out int visionResult) &&
                    int.TryParse(parts[2], out int visionCount) &&
                    float.TryParse(parts[3], System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out float visionWait) &&
                    float.TryParse(parts[4], System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out float visionX) &&
                    float.TryParse(parts[5], System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out float visionY) &&
                    float.TryParse(parts[6], System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out float visionZ))
                    GetPlayerObject(playerId)?.GetComponent<ExplorerFuseVision>()?.ApplyResult(
                        visionResult, visionCount, visionWait, new Vector3(visionX, visionY, visionZ));
                break;
            case "S_ITEM_RESPAWN": ProcessItemRespawnPacket(parts); break;
            case "S_ITEM_PICKUP": ProcessItemPickupPacket(parts); break;
            case "S_PROP_STATE": ProcessPropStatePacket(parts); break;
            case "S_PROP_DENIED":
                if (parts.Length > 1 && parts[1] == "CODE")
                {
                    SlidingDoorInteraction exitDoor = FindObjectOfType<SlidingDoorInteraction>();
                    if (exitDoor != null) exitDoor.ApplyWrongCodeCooldown();
                }
                ConnectionStatus = parts.Length > 1 && parts[1] == "CODE"
                    ? "탈출 코드가 틀렸습니다. 10초 후 다시 입력할 수 있습니다."
                    : parts.Length > 1 && parts[1] == "CODE_WAIT"
                    ? "탈출 코드를 다시 입력할 때까지 기다려 주세요."
                    : parts.Length > 1 && parts[1] == "CONDITIONS"
                    ? "단서 3개와 전원 복구 상태를 확인하세요."
                    : parts.Length > 1 && parts[1] == "EXIT_CLUES"
                    ? "단서를 모두 찾은 뒤 탈출문을 여세요."
                    : parts.Length > 1 && parts[1] == "EXIT_WAIT"
                    ? "문이 완전히 움직일 때까지 기다려 주세요."
                    : parts.Length > 1 && parts[1] == "POWER"
                    ? "발전기를 먼저 수리하세요."
                    : "조작할 수 없습니다. 가까이 다가가 다시 시도하세요.";
                connectionNoticeUntil = Time.unscaledTime + 3f;
                break;
            case "S_ITEM_USED": ProcessItemUsedPacket(parts); break;
            case "S_DECOY_ACTIVE": ProcessDecoyActivePacket(parts); break;
            case "S_TEAM_PING":
                if (parts.Length == 7 && int.TryParse(parts[1], out int pingSender) &&
                    int.TryParse(parts[2], out int pingKind) &&
                    float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float pingX) &&
                    float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float pingY) &&
                    float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float pingZ) &&
                    float.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out float pingDuration))
                    TeamPingUI.Ensure().Receive(pingSender, pingKind, new Vector3(pingX, pingY, pingZ),
                        pingDuration, receivingSnapshot);
                break;
            case "S_TEAM_PING_DENIED":
                TeamPingUI.Instance?.Feedback("근처에 확인할 퓨즈가 없습니다.");
                break;
            case "S_ITEM_USE_DENIED": ProcessItemUseDeniedPacket(parts); break;
            case "S_DOOR_STATE": ProcessDoorStatePacket(parts); break;
            case "S_ITEM_PICKUP_DENIED": ProcessItemPickupDeniedPacket(parts); break;
            case "S_CLUE_COUNT": ProcessClueCountPacket(parts); break;
            case "S_PLAYER_DOWNED": ProcessPlayerDownedPacket(parts); break;
            case "S_PLAYER_DEAD": ProcessPlayerDeadPacket(parts); break;
            case "S_PLAYER_REVIVE": ProcessPlayerRevivePacket(parts); break;
            case "S_PLAYER_STEALTH": ProcessPlayerStealthPacket(parts); break;
            case "S_GAME_CLEAR":
                if (ClueManager.instance != null) ClueManager.instance.ShowEnding();
                break;
            case "S_GAME_OVER":
                if (ClueManager.instance != null)
                {
                    string reason = parts.Length > 1 ? parts[1] : "ALL_DOWN";
                    if (reason == "ALL_DOWN" && localPlayerController != null &&
                        localPlayerController.IsDownedState)
                        localPlayerController.CompleteDeath();
                    ClueManager.instance.ShowDefeat(reason);
                }
                break;
            case "S_RESTART":
                ReturnToLobby();
                break;
            case "COUNT":
                if (parts.Length >= 2 && int.TryParse(parts[1], out int count))
                    if (LobbyManager.Instance != null) LobbyManager.Instance.SetPlayerCount(count);
                break;
        }
    }

    System.Collections.IEnumerator RetryResume()
    {
        IsConnecting = true;
        yield return new WaitForSecondsRealtime(1f);
        connectionRoutine = StartCoroutine(ConnectAutomatically());
    }

    void OnGUI()
    {
        if (!offlineMode && isConnected && showNetworkMetrics)
        {
            if (connectionNoticeStyle == null)
                connectionNoticeStyle = new GUIStyle(GUI.skin.box) {
                    font = Font.CreateDynamicFontFromOSFont("Malgun Gothic", 16), fontSize = 16, wordWrap = true
                };
            GUI.Box(new Rect(Screen.width - 362, Screen.height - 145, 350, 133),
                $"네트워크 (F8) · RTT {(RoundTripMs < 0 ? "대기 중" : RoundTripMs + " ms")}\n{serverMetrics}", connectionNoticeStyle);
        }
        if (!GameStarted || (!restoringSession && Time.unscaledTime >= connectionNoticeUntil)) return;
        if (connectionNoticeStyle == null)
            connectionNoticeStyle = new GUIStyle(GUI.skin.box) {
                font = Font.CreateDynamicFontFromOSFont("Malgun Gothic", 16),
                fontSize = 16, wordWrap = true
            };
        GUI.Box(new Rect(20, 164, Mathf.Min(480, Screen.width - 40), 56), ConnectionStatus, connectionNoticeStyle);
    }

    System.Collections.IEnumerator RequestSnapshot()
    {
        yield return null;
        SendMessageToServer("C_RESUME_READY\n", "State restore failed");
    }

    void SetLocalInputEnabled(bool enabled)
    {
        if (localPlayerController != null) localPlayerController.enabled = enabled;
    }

    void RestorePlayer(string[] parts)
    {
        if (parts.Length < 10 || !int.TryParse(parts[1], out int id)) return;
        GameObject target = GetPlayerObject(id);
        if (target == null) return;
        float x = float.Parse(parts[2], CultureInfo.InvariantCulture);
        float y = float.Parse(parts[3], CultureInfo.InvariantCulture);
        float z = float.Parse(parts[4], CultureInfo.InvariantCulture);
        float rotation = float.Parse(parts[5], CultureInfo.InvariantCulture);
        CharacterController character = target.GetComponent<CharacterController>();
        if (character != null) character.enabled = false;
        if (parts[9] == "1")
            target.transform.SetPositionAndRotation(new Vector3(x, y, z), Quaternion.Euler(0, rotation, 0));
        if (character != null) character.enabled = true;
        targetRemotePositions[id] = target.transform.position;
        targetRemoteRotations[id] = target.transform.rotation;
        hasRemoteStates[id] = id != playerId;
        PlayerController controller = target.GetComponent<PlayerController>();
        if (controller != null)
        {
            controller.SetHp(int.Parse(parts[6]));
            if (parts.Length >= 11 && controller.IsDownedState)
            {
                float remaining = float.Parse(parts[10], CultureInfo.InvariantCulture);
                if (remaining > 0f) controller.EnterDowned(remaining);
                else controller.CompleteDeath();
            }
        }
        float stealthSeconds = float.Parse(parts[7], CultureInfo.InvariantCulture);
        PlayerStealth stealth = target.GetComponent<PlayerStealth>();
        if (stealth != null && stealthSeconds > 0f)
        {
            float originalDuration = stealth.stealthDuration;
            bool localOnly = stealth.onlyLocalPlayerCanUse;
            stealth.onlyLocalPlayerCanUse = false;
            stealth.stealthDuration = stealthSeconds;
            stealth.ActivateStealth();
            stealth.stealthDuration = originalDuration;
            stealth.onlyLocalPlayerCanUse = localOnly;
        }
        HealerSkill healer = target.GetComponent<HealerSkill>();
        if (healer != null) healer.RestoreCooldown(float.Parse(parts[8], CultureInfo.InvariantCulture));
    }

    void ProcessMovePacket(string[] parts)
    {
        if (parts.Length < 11) return;
        if (!int.TryParse(parts[1], out int receivedPlayerId) ||
            receivedPlayerId < 1 || receivedPlayerId > PlayerCount || receivedPlayerId == playerId) return;

        if (float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
            float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) &&
            float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) &&
            float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float rotY))
        {
            targetRemotePositions[receivedPlayerId] = new Vector3(x, y, z);
            targetRemoteRotations[receivedPlayerId] = Quaternion.Euler(0f, rotY, 0f);
            float.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture,
                out targetRemoteSpeeds[receivedPlayerId]);
            targetRemoteRunning[receivedPlayerId] = parts[7] == "1";
            targetRemoteCrouching[receivedPlayerId] = parts[8] == "1";
            targetRemoteGrounded[receivedPlayerId] = parts[9] == "1";
            if (!int.TryParse(parts[10], out targetRemoteJumpSequences[receivedPlayerId]) ||
                targetRemoteJumpSequences[receivedPlayerId] < 0) return;
            if (parts.Length >= 12 && float.TryParse(parts[11], NumberStyles.Float,
                    CultureInfo.InvariantCulture, out float stamina) &&
                !float.IsNaN(stamina) && !float.IsInfinity(stamina))
            {
                remoteStamina[receivedPlayerId] = Mathf.Clamp(stamina, 0f, 150f);
                hasRemoteStamina[receivedPlayerId] = true;
            }
            hasRemoteStates[receivedPlayerId] = true;
        }
    }

    void ProcessViewPitchPacket(string[] parts)
    {
        if (parts.Length != 3 || !int.TryParse(parts[1], out int id) ||
            id < 1 || id > PlayerCount || id == playerId ||
            !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float pitch) ||
            float.IsNaN(pitch) || float.IsInfinity(pitch)) return;
        targetRemotePitches[id] = Mathf.Clamp(pitch, -80f, 80f);
    }

    void ProcessMonsterStatePacket(string[] parts)
    {
        if (parts.Length < 12) return;
        if (!int.TryParse(parts[1], out int monsterId)) return;

        if (float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
            float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) &&
            float.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) &&
            float.TryParse(parts[7], NumberStyles.Float, CultureInfo.InvariantCulture, out float rotY) &&
            float.TryParse(parts[8], NumberStyles.Float, CultureInfo.InvariantCulture, out float speed) &&
            int.TryParse(parts[11], out int attackSequence))
        {
            bool isWalk = parts[9] == "1";
            bool isAttack = parts[10] == "1";
            Vector3 spellTarget = Vector3.zero;
            float tx = 0f, ty = 0f, tz = 0f;
            bool hasSpellTarget = parts.Length >= 15 &&
                float.TryParse(parts[12], NumberStyles.Float, CultureInfo.InvariantCulture, out tx) &&
                float.TryParse(parts[13], NumberStyles.Float, CultureInfo.InvariantCulture, out ty) &&
                float.TryParse(parts[14], NumberStyles.Float, CultureInfo.InvariantCulture, out tz);
            if (hasSpellTarget)
                spellTarget = new Vector3(tx, ty, tz);
            float remainingWindup = 0f;
            if (parts.Length >= 16)
                float.TryParse(parts[15], NumberStyles.Float, CultureInfo.InvariantCulture, out remainingWindup);
            ApplyRemoteMonsterTransform(monsterId, new Vector3(x, y, z), Quaternion.Euler(0f, rotY, 0f),
                speed, isWalk, isAttack, attackSequence, parts[3], spellTarget,
                Mathf.Clamp(0.55f - remainingWindup, 0f, 0.55f), hasSpellTarget, receivingSnapshot);
        }
    }

    MimicLaptop FindMimic(int mimicId)
    {
        foreach (MimicLaptop mimic in FindObjectsByType<MimicLaptop>(FindObjectsSortMode.None))
            if (mimic.NetworkId == mimicId) return mimic;
        return null;
    }

    void ProcessMimicStatePacket(string[] parts)
    {
        if (parts.Length != 3 || !int.TryParse(parts[1], out int mimicId) ||
            !int.TryParse(parts[2], out int state)) return;
        MimicLaptop mimic = FindMimic(mimicId);
        if (mimic != null) mimic.ApplyNetworkState(state);
    }

    void ProcessMimicFirePacket(string[] parts)
    {
        if (parts.Length != 12 || !int.TryParse(parts[1], out int mimicId) ||
            !int.TryParse(parts[2], out int shotId) ||
            !int.TryParse(parts[3], out int targetId) ||
            !float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float sx) ||
            !float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float sy) ||
            !float.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out float sz) ||
            !float.TryParse(parts[7], NumberStyles.Float, CultureInfo.InvariantCulture, out float dx) ||
            !float.TryParse(parts[8], NumberStyles.Float, CultureInfo.InvariantCulture, out float dy) ||
            !float.TryParse(parts[9], NumberStyles.Float, CultureInfo.InvariantCulture, out float dz) ||
            !float.TryParse(parts[10], NumberStyles.Float, CultureInfo.InvariantCulture, out float speed) ||
            !int.TryParse(parts[11], out int damage)) return;
        MimicLaptop mimic = FindMimic(mimicId);
        if (mimic != null)
            mimic.SpawnNetworkProjectile(shotId, targetId, new Vector3(sx, sy, sz),
                                         new Vector3(dx, dy, dz), speed, damage);
    }

    void ProcessNoisePacket(string[] parts)
    {
        if (parts.Length < 6 || playerId != AuthorityPlayerId) return;
        if (!int.TryParse(parts[1], out int sourcePlayerId)) return;
        if (!float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
            !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ||
            !float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) ||
            !float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float amount))
            return;

        GameObject source = GetPlayerObject(sourcePlayerId);
        if (source == null) return;
        foreach (SoundMonsterAI soundMonster in FindObjectsOfType<SoundMonsterAI>())
            soundMonster.HearNetworkNoise(new Vector3(x, y, z), amount, source);
    }

    void ProcessPlayerDamagePacket(string[] parts)
    {
        if (parts.Length < 3) return;
        if (int.TryParse(parts[1], out int targetPlayerId) && int.TryParse(parts[2], out int damage))
        {
            Vector3? source = null;
            if (parts.Length >= 4 && int.TryParse(parts[3], out int id))
            {
                var mimic = FindMimic(id);
                MonsterNetworkSetup attacker = monsterSetups == null ? null :
                    Array.Find(monsterSetups, monster => monster != null && monster.monsterId == id);
                // Both ID namespaces start at one. An ambiguous packet has no reliable direction.
                if (attacker != null && mimic == null) source = attacker.transform.position;
                if (attacker == null && mimic != null) source = mimic.transform.position;
            }
            ApplyPlayerDamage(targetPlayerId, damage, source);
            if (parts.Length >= 4 && int.TryParse(parts[3], out int spellMonsterId) &&
                spellMonsterId % 3 == 2 &&
                FindMimic(spellMonsterId) == null &&
                monsterSetups != null &&
                Array.Exists(monsterSetups, monster => monster != null && monster.monsterId == spellMonsterId))
            {
                GameObject targetObject = GetPlayerObject(targetPlayerId);
                if (targetObject != null) MonsterSpellVisual.ShowConfirmedHit(targetObject.transform.position);
            }
        }
    }

    void ProcessPlayerHpPacket(string[] parts)
    {
        if (parts.Length < 3) return;
        if (int.TryParse(parts[1], out int targetPlayerId) && int.TryParse(parts[2], out int hp))
        {
            GameObject targetObject = GetPlayerObject(targetPlayerId);
            if (targetObject != null)
            {
                PlayerController controller = targetObject.GetComponent<PlayerController>();
                if (controller != null) controller.SetHp(hp);
            }
        }
    }

    void ProcessPlayerHealResultPacket(string[] parts)
    {
        if (parts.Length < 3 || !int.TryParse(parts[1], out int healerId) ||
            healerId != playerId || !int.TryParse(parts[2], out int accepted)) return;
        GameObject healer = GetPlayerObject(playerId);
        HealerSkill skill = healer != null ? healer.GetComponent<HealerSkill>() : null;
        if (skill != null) skill.OnServerHealResult(accepted == 1);
    }

    void ApplyPlayerDamage(int targetPlayerId, int damage, Vector3? source)
    {
        GameObject targetObject = GetPlayerObject(targetPlayerId);
        if (targetObject == null) return;

        PlayerController playerController = targetObject.GetComponent<PlayerController>();
        if (playerController == null) return;

        playerController.TakeDamage(damage, source);
    }

    public void ScheduleOfflineRespawn(PotionItem source)
    {
        StartCoroutine(OfflineRespawn(source));
    }

    System.Collections.IEnumerator OfflineRespawn(PotionItem source)
    {
        yield return new WaitForSecondsRealtime(180f);
        if (!offlineMode || source == null ||
            (ClueManager.instance != null && ClueManager.instance.IsEnding)) yield break;
        MapGenerator generator = FindObjectOfType<MapGenerator>();
        if (generator == null || potionItems == null) yield break;
        var types = new List<ItemData.ItemType>();
        foreach (GameObject prefab in generator.itemPrefabs)
        {
            PotionItem candidate = prefab != null ? prefab.GetComponent<PotionItem>() : null;
            if (candidate != null && candidate.itemData != null &&
                candidate.itemData.type != ItemData.ItemType.Clue && !types.Contains(candidate.itemData.type))
                types.Add(candidate.itemData.type);
        }
        if (!types.Contains(ItemData.ItemType.Decoy)) types.Add(ItemData.ItemType.Decoy);
        int id = 6000;
        foreach (PotionItem item in potionItems)
            if (item != null) id = Mathf.Max(id, item.itemId + 1);
        ProcessItemRespawnPacket(new[] { "S_ITEM_RESPAWN", source.itemId.ToString(), id.ToString(),
            types[UnityEngine.Random.Range(0, types.Count)].ToString() });
    }

    void ProcessItemRespawnPacket(string[] parts)
    {
        if (parts.Length != 4 || !int.TryParse(parts[1], out int previousId) ||
            !int.TryParse(parts[2], out int newId) || newId < 6000 ||
            !Enum.TryParse(parts[3], out ItemData.ItemType type) || type == ItemData.ItemType.Clue) return;
        if (potionItems == null) return;
        PotionItem previous = null;
        foreach (PotionItem item in potionItems)
        {
            if (item != null && item.itemId == newId) return; // Idempotent snapshot replay.
            if (item != null && item.itemId == previousId) previous = item;
        }
        MapGenerator generator = FindObjectOfType<MapGenerator>();
        if (previous == null || generator == null) return;
        PotionItem fresh = generator.CreateRespawnPickup(type, previous.transform.position);
        if (fresh == null) { Debug.LogError("[Item] Respawn prefab missing: " + type); return; }
        fresh.itemId = newId;
        fresh.SetInteractionPosition(previous.ServerPickupPosition);
        fresh.SetProximityInteraction(1.6f);
        previous.gameObject.SetActive(false);
        foreach (ChairInteraction prop in FindObjectsOfType<ChairInteraction>(true))
            if (prop.RewardId == previousId) prop.ResetRespawnReward(fresh.gameObject);
        foreach (BarrelInteraction prop in FindObjectsOfType<BarrelInteraction>(true))
            if (prop.RewardId == previousId) prop.ResetRespawnReward(fresh.gameObject);
        foreach (BedInteraction prop in FindObjectsOfType<BedInteraction>(true))
            if (prop.RewardId == previousId) prop.ResetRespawnReward(fresh.gameObject);
        foreach (CabinetInteraction prop in FindObjectsOfType<CabinetInteraction>(true))
            if (prop.RewardId == previousId) prop.ResetRespawnReward(fresh.gameObject);
        foreach (CassetteInteraction prop in FindObjectsOfType<CassetteInteraction>(true))
            if (prop.RewardId == previousId) prop.ResetRespawnReward(fresh.gameObject);
        Array.Resize(ref potionItems, potionItems.Length + 1);
        potionItems[potionItems.Length - 1] = fresh;
    }

    void ProcessItemPickupPacket(string[] parts)
    {
        if (parts.Length < 3) return;
        if (int.TryParse(parts[1], out int itemId) && int.TryParse(parts[2], out int pickedPlayerId))
        {
            Debug.Log("[Item] Server accepted pickup: item=" + itemId + " player=" + pickedPlayerId);
            if (parts.Length >= 4 && parts[3] == "Clue" && ClueManager.instance != null)
            {
                ClueManager.instance.RecordClue(itemId);
                if (parts.Length >= 5 && int.TryParse(parts[4], out int sharedClueCount))
                    ClueManager.instance.ShowCluePickupNotice(itemId, pickedPlayerId, sharedClueCount);
            }
            if (potionItems == null || potionItems.Length == 0)
                potionItems = FindObjectsOfType<PotionItem>(true);

            foreach (PotionItem item in potionItems)
            {
                if (item != null && item.itemId == itemId)
                {
                    bool wasPicked = item.IsPicked;
                    item.ApplyServerPickup(pickedPlayerId);
                    // Snapshot restoration and teammates' pickups must not trigger local feedback.
                    if (!wasPicked && item.IsPicked && parts[0] == "S_ITEM_PICKUP" &&
                        pickedPlayerId == playerId)
                        GamePresentation.Ensure().PlayPickupSound();
                    return;
                }
            }
        }
    }

    void ProcessPropStatePacket(string[] parts)
    {
        if ((parts.Length != 5 && parts.Length != 6) || !int.TryParse(parts[2], out int id) ||
            !int.TryParse(parts[3], out int active) || !int.TryParse(parts[4], out int revealed)) return;
        bool localFeedback = !receivingSnapshot && parts.Length == 6 &&
            int.TryParse(parts[5], out int actorId) && actorId == playerId;
        if (parts[1] == "Chair")
        {
            foreach (ChairInteraction prop in networkChairs)
                if (prop != null && prop.NetworkId == id)
                    { prop.ApplyServerState(active != 0, revealed != 0, receivingSnapshot); break; }
        }
        else if (parts[1] == "Cassette")
        {
            foreach (CassetteInteraction prop in networkCassettes)
                if (prop != null && prop.NetworkId == id)
                    {
                        prop.ApplyServerState(active != 0, revealed != 0);
                        if (receivingSnapshot && parts.Length == 6 && float.TryParse(parts[5],
                            NumberStyles.Float, CultureInfo.InvariantCulture, out float elapsed))
                            prop.RestorePlayback(elapsed);
                        break;
                    }
        }
        else if (parts[1] == "Barrel" && active != 0)
        {
            foreach (BarrelInteraction prop in networkBarrels)
                if (prop != null && prop.NetworkId == id) { prop.ApplyServerState(localFeedback); break; }
        }
        else if (parts[1] == "ExitDoor")
        {
            SlidingDoorInteraction door = FindObjectOfType<SlidingDoorInteraction>();
            if (door != null)
            {
                if (active != 0) door.ApplyServerOpen(receivingSnapshot);
                else door.ApplyServerClose(receivingSnapshot, revealed != 0);
            }
        }
        else if (parts[1] == "Cabinet")
        {
            foreach (CabinetInteraction prop in FindObjectsOfType<CabinetInteraction>())
                if (prop.NetworkId == id) { prop.ApplyServerState(active != 0, receivingSnapshot, localFeedback); break; }
        }
        else if (parts[1] == "EmergencyExit")
        {
            Room111LeverGate gate = FindObjectOfType<Room111LeverGate>();
            if (gate != null && gate.NetworkId == id) gate.ApplyEmergencyState(active != 0);
        }
        else if (parts[1] == "Lever")
        {
            Room111LeverGate gate = FindObjectOfType<Room111LeverGate>();
            if (gate != null && gate.NetworkId == id)
                gate.ApplyServerState(active != 0, revealed != 0, receivingSnapshot);
        }
        else if (parts[1] == "Bed" && active != 0)
        {
            foreach (BedInteraction prop in networkBeds)
                if (prop != null && prop.NetworkId == id) { prop.ApplyServerState(localFeedback); break; }
        }
    }

    void ProcessDoorStatePacket(string[] parts)
    {
        if ((parts.Length != 4 && parts.Length != 5) || !int.TryParse(parts[1], out int doorId) ||
            !int.TryParse(parts[2], out int open) || !int.TryParse(parts[3], out int direction)) return;
        float speed = -1f;
        if (parts.Length == 5 &&
            (!float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out speed) ||
             speed <= 0f)) return;
        foreach (DoorInteraction door in networkDoors)
            if (door != null && door.NetworkId == doorId)
            {
                door.ApplyServerState(open == 1, direction, speed);
                return;
            }
    }

    void ProcessItemUsedPacket(string[] parts)
    {
        if (parts.Length != 8 || !int.TryParse(parts[1], out int ownerId) ||
            !int.TryParse(parts[2], out int itemId) ||
            !int.TryParse(parts[4], out int targetId) ||
            !float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
            !float.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ||
            !float.TryParse(parts[7], NumberStyles.Float, CultureInfo.InvariantCulture, out float z)) return;

        GameObject owner = GetPlayerObject(ownerId);
        if (owner == null) return;
        if (parts[3] == "Teleport")
        {
            Vector3 destination = new Vector3(x, y, z);
            if (ItemEffectManager.Instance != null)
                ItemEffectManager.Instance.PlayTeleportEffect(owner.transform.position);
            CharacterController controller = owner.GetComponent<CharacterController>();
            if (controller != null) controller.enabled = false;
            owner.transform.position = destination;
            if (controller != null) controller.enabled = true;
            if (ownerId != playerId) targetRemotePositions[ownerId] = destination;
            if (ItemEffectManager.Instance != null)
                ItemEffectManager.Instance.PlayTeleportEffect(destination);
        }
        else if (parts[3] == "Heal")
        {
            if (ItemEffectManager.Instance != null)
                ItemEffectManager.Instance.PlayHealEffect(owner.transform.position);
        }
        else if (parts[3] == "Stealth")
        {
            PlayerStealth stealth = owner.GetComponent<PlayerStealth>();
            if (stealth != null)
            {
                stealth.onlyLocalPlayerCanUse = false;
                stealth.ActivateStealth();
            }
            if (ItemEffectManager.Instance != null)
                ItemEffectManager.Instance.PlayStealthEffect(owner.transform.position);
        }
        else if (parts[3] == "Resurrection")
        {
            GameObject target = GetPlayerObject(targetId);
            if (target != null && ItemEffectManager.Instance != null)
                ItemEffectManager.Instance.PlayResurrectionEffect(target.transform.position);
        }
        else if (parts[3] == "Decoy")
        {
            if (ItemEffectManager.Instance != null)
                ItemEffectManager.Instance.PlayDecoyEffect(new Vector3(x, y, z), 10f,
                    owner.transform.position + Vector3.up * 1.4f);
        }
        if (ownerId == playerId)
        {
            InventoryManager inventory = FindObjectOfType<InventoryManager>();
            if (inventory != null) inventory.ApplyItemUse(itemId, true);
        }
    }

    void ProcessItemUseDeniedPacket(string[] parts)
    {
        if (parts.Length != 2 || !int.TryParse(parts[1], out int itemId)) return;
        InventoryManager inventory = FindObjectOfType<InventoryManager>();
        if (inventory != null) inventory.ApplyItemUse(itemId, false);
        Debug.LogWarning("[Item] Server rejected item use " + itemId);
    }

    void ProcessDecoyActivePacket(string[] parts)
    {
        if (parts.Length != 5 ||
            !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
            !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ||
            !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) ||
            !float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float remaining) ||
            remaining <= 0f) return;
        if (ItemEffectManager.Instance != null)
            ItemEffectManager.Instance.PlayDecoyEffect(new Vector3(x, y, z), remaining);
    }

    void ProcessPlayerStealthPacket(string[] parts)
    {
        if (parts.Length != 3 || !int.TryParse(parts[1], out int targetId) || parts[2] != "0") return;
        GameObject target = GetPlayerObject(targetId);
        PlayerStealth stealth = target != null ? target.GetComponent<PlayerStealth>() : null;
        if (stealth != null) stealth.EndStealth();
    }

    void ProcessItemPickupDeniedPacket(string[] parts)
    {
        if (parts.Length < 2 || !int.TryParse(parts[1], out int itemId)) return;
        Debug.LogWarning("[Item] Server denied pickup: item=" + itemId);
        string reason = parts.Length >= 3 ? parts[2] : "UNAVAILABLE";
        GamePresentation.Ensure().Notify(reason == "INVENTORY_FULL"
            ? "인벤토리가 가득 찼습니다. 아이템을 사용한 뒤 다시 시도하세요."
            : reason == "ALREADY_PICKED" ? "이미 다른 플레이어가 획득한 아이템입니다."
            : "아이템을 획득하지 못했습니다. 가까이에서 다시 시도하세요.", null);
        if (potionItems == null || potionItems.Length == 0)
            potionItems = FindObjectsOfType<PotionItem>(true);
        foreach (PotionItem item in potionItems)
            if (item != null && item.itemId == itemId) { item.DenyPickup(); return; }
    }

    void ProcessClueCountPacket(string[] parts)
    {
        if (parts.Length < 3) return;
        if (int.TryParse(parts[1], out int clueCount) && int.TryParse(parts[2], out int needCount))
        {
            if (ClueManager.instance != null)
            {
                ClueManager.instance.SetClueCount(clueCount, needCount);
            }
        }
    }

    void ProcessPlayerDownedPacket(string[] parts)
    {
        if (parts.Length < 3 || !int.TryParse(parts[1], out int id) ||
            !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float seconds)) return;
        GameObject target = GetPlayerObject(id);
        if (target != null) target.GetComponent<PlayerController>()?.EnterDowned(seconds);
    }

    void ProcessPlayerDeadPacket(string[] parts)
    {
        if (parts.Length < 2 || !int.TryParse(parts[1], out int id)) return;
        GameObject target = GetPlayerObject(id);
        if (target != null) target.GetComponent<PlayerController>()?.CompleteDeath();
    }

    void ProcessPlayerRevivePacket(string[] parts)
    {
        if (parts.Length < 2) return;
        if (int.TryParse(parts[1], out int targetPlayerId))
        {
            GameObject targetObj = GetPlayerObject(targetPlayerId);
            if (targetObj != null)
            {
                PlayerController controller = targetObj.GetComponent<PlayerController>();
                if (controller != null) controller.Revive();
            }
        }
    }

    void ApplyRemotePlayerTransform()
    {
        for (int id = 1; id <= PlayerCount; id++)
        {
            if (id == playerId || !hasRemoteStates[id] || playerObjects[id] == null) continue;
            RemotePlayer remotePlayer = playerObjects[id].GetComponent<RemotePlayer>();
            if (remotePlayer == null) continue;
            remotePlayer.SetState(targetRemotePositions[id], targetRemoteRotations[id]);
            remotePlayer.SetAnimationState(targetRemoteSpeeds[id], targetRemoteRunning[id],
                targetRemoteCrouching[id], targetRemoteGrounded[id], targetRemoteJumpSequences[id]);
            remotePlayer.SetLookPitch(targetRemotePitches[id]);
        }
    }

    void ApplyRemoteMonsterTransform(int monsterId, Vector3 pos, Quaternion rot, float speed,
                                     bool isWalk, bool isAttack, int attackSequence, string aiState, Vector3 spellTarget,
                                     float attackElapsed, bool hasSpellTarget, bool snapshot)
    {
        if (monsterSetups == null || monsterSetups.Length == 0)
            monsterSetups = FindObjectsOfType<MonsterNetworkSetup>();

        foreach (MonsterNetworkSetup monster in monsterSetups)
        {
            if (monster != null && monster.monsterId == monsterId)
            {
                if (monster.IsAuthority)
                    return;

                RemoteMonster remoteMonster = monster.GetComponent<RemoteMonster>();
                if (remoteMonster != null)
                {
                    remoteMonster.PresentationState = aiState;
                    remoteMonster.SetState(pos, rot);
                    remoteMonster.SetAnimationState(speed, isWalk, isAttack, attackSequence, spellTarget,
                        attackElapsed, hasSpellTarget, snapshot);
                }
                return;
            }
        }
        if (monsterId < 7 || monsterId > 12) return;
        MapGenerator generator = FindObjectOfType<MapGenerator>();
        MonsterNetworkSetup spawned = generator != null ? generator.SpawnServerMonster(monsterId, pos) : null;
        if (spawned == null) return;
        Array.Resize(ref monsterSetups, monsterSetups.Length + 1);
        monsterSetups[monsterSetups.Length - 1] = spawned;
        RemoteMonster remote = spawned.GetComponent<RemoteMonster>();
        if (remote != null)
        {
            remote.PresentationState = aiState;
            remote.SetState(pos, rot);
            remote.SetAnimationState(speed, isWalk, isAttack, attackSequence, spellTarget,
                attackElapsed, hasSpellTarget, snapshot);
        }
    }

    private void OnApplicationQuit()
    {

        if (client != null) client.Close();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;

        if (client != null) client.Close();
    }

    public void SetupNetworkEntities(GameObject[] players, GameObject[] spawnedMonsters, PotionItem[] spawnedItems)
    {
        TeamPingUI.Ensure().ResetForMatch();
        for (int id = 1; id <= PlayerCount; id++) playerObjects[id] = players[id - 1];
        player1Object = playerObjects[1];
        player2Object = playerObjects[2];
        potionItems = spawnedItems;

        if (spawnedMonsters != null && spawnedMonsters.Length > 0)
        {
            monsterSetups = new MonsterNetworkSetup[spawnedMonsters.Length];
            for (int i = 0; i < spawnedMonsters.Length; i++)
            {
                monsterSetups[i] = spawnedMonsters[i].GetComponent<MonsterNetworkSetup>();
                if (monsterSetups[i] != null)
                    monsterSetups[i].SetupMonster(offlineMode);
            }
        }

        AssignPlayerRolesAndAuthority();
        if (offlineMode) GameStarted = localPlayerTransform != null;
    }

    private void AssignPlayerRolesAndAuthority()
    {
        if (playerObjects[playerId] == null) return;
        localPlayerTransform = playerObjects[playerId].transform;
        int firstOther = playerId == 1 ? 2 : 1;
        remotePlayerTransform = playerObjects[firstOther]?.transform;
        for (int id = 1; id <= PlayerCount; id++)
        {
            if (id == playerId || playerObjects[id] == null) continue;
            targetRemotePositions[id] = playerObjects[id].transform.position;
            targetRemoteRotations[id] = playerObjects[id].transform.rotation;
        }

        localPlayerController = localPlayerTransform.GetComponent<PlayerController>();

        // Hide only the local first-person body's pixels; keep its shadows and
        // the remote character's full mesh visible to the other client.
        foreach (SkinnedMeshRenderer body in localPlayerTransform.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            body.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;

        for (int id = 1; id <= PlayerCount; id++)
        {
            RemotePlayer remote = playerObjects[id].GetComponent<RemotePlayer>();
            if (remote != null) remote.SetupPlayer(id == playerId);
            if (offlineMode && id != playerId) playerObjects[id].SetActive(false);
        }

        // [수정] 동적으로 역할 셋업
        MapGenerator map = FindObjectOfType<MapGenerator>();
        ClueDetector detectorTemplate = map != null && map.player1Prefab != null
            ? map.player1Prefab.GetComponent<ClueDetector>() : null;
        for (int id = 1; id <= PlayerCount; id++)
        {
            GameObject player = playerObjects[id];
            PlayerRoleSetup setup = player.GetComponent<PlayerRoleSetup>();
            if (setup == null) setup = player.AddComponent<PlayerRoleSetup>();
            setup.Setup(id, playerId, GetRole(id));
            EnsureRoleComponents(player, GetRole(id), detectorTemplate);
            PlayerController controller = player.GetComponent<PlayerController>();
            if (controller != null) controller.InitializeStatsByRole(GetRole(id));
        }

        // Prefer the local player's camera. The scene camera otherwise leaves a
        // second AudioListener active after the player prefab is spawned.
        Camera localCamera = localPlayerTransform.GetComponentInChildren<Camera>(true);
        if (localCamera != null)
        {
            // Role 4's prefab excludes the Player layer to hide its own mesh.
            // Restore that layer here so this camera can still see its teammate;
            // the local mesh is hidden separately with ShadowsOnly above.
            int playerLayer = LayerMask.NameToLayer("Player");
            if (playerLayer >= 0) localCamera.cullingMask |= 1 << playerLayer;
            localCamera.enabled = true;
            AudioListener localListener = localCamera.GetComponent<AudioListener>();
            if (localListener != null) localListener.enabled = true;
            foreach (Camera camera in FindObjectsOfType<Camera>(true))
            {
                if (camera == localCamera || !camera.CompareTag("MainCamera")) continue;
                camera.enabled = false;
                AudioListener listener = camera.GetComponent<AudioListener>();
                if (listener != null) listener.enabled = false;
            }
        }
        else if (Camera.main != null)
        {
            Camera.main.transform.position = localPlayerTransform.position + new Vector3(0, 3f, -4f);
            Camera.main.transform.rotation = Quaternion.Euler(20f, 0f, 0f);
            Camera.main.transform.SetParent(localPlayerTransform);
        }

        // UI 바인딩
        if (localPlayerTransform != null)
        {
            PlayerController localController = localPlayerTransform.GetComponent<PlayerController>();
            if (localController != null)
            {
                Slider hpSl = GameObject.Find("HPBar")?.GetComponent<Slider>();
                Slider stSl = GameObject.Find("StaminaBar")?.GetComponent<Slider>();
                localController.BindUI(hpSl, stSl);
                if (hpSl != null && stSl != null)
                {
                    VitalsHUDStyle style = localController.GetComponent<VitalsHUDStyle>();
                    if (style == null) style = localController.gameObject.AddComponent<VitalsHUDStyle>();
                    style.Bind(hpSl, stSl);
                }
            }
        }
    }

    static void EnsureRoleComponents(GameObject player, PlayerRole role, ClueDetector detectorTemplate)
    {
        if (player == null) return;
        if (role == PlayerRole.Healer && player.GetComponent<HealerSkill>() == null)
            player.AddComponent<HealerSkill>();
        if (role == PlayerRole.Runner && player.GetComponent<RunnerTaunt>() == null)
            player.AddComponent<RunnerTaunt>();
        if (role == PlayerRole.Explorer && player.GetComponent<ExplorerFuseVision>() == null)
            player.AddComponent<ExplorerFuseVision>();
        if (role == PlayerRole.Detector && player.GetComponent<DetectorPassiveHud>() == null)
            player.AddComponent<DetectorPassiveHud>();
        if (role != PlayerRole.Detector || player.GetComponent<ClueDetector>() != null) return;

        ClueDetector detector = player.AddComponent<ClueDetector>();
        AudioSource source = player.AddComponent<AudioSource>();
        source.clip = detectorTemplate != null && detectorTemplate.beepSound != null
            ? detectorTemplate.beepSound.clip : null;
        detector.beepSound = source;
        detector.maxDetectionDist = detectorTemplate != null ? detectorTemplate.maxDetectionDist : 40f;
    }
}
