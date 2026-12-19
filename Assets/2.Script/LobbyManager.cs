using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The lobby overlays the configured map scene; nothing spawns until START arrives.
public class LobbyManager : MonoBehaviour
{
    public static LobbyManager Instance;
    public TMP_Text statusText;
    public Button startButton;
    public string gameSceneName = "MapGeneration_Test";
    readonly bool[] connected = new bool[5];
    readonly bool[] ready = new bool[5];
    readonly int[] roles = { -1, -1, -1, -1, -1 };
    readonly string[] nicknames = new string[5];
    string nicknameInput;
    Vector2 hubScroll;
    public bool HasCompatibleServerState { get; private set; }
    int host;
    string serverAddress;
    string serverJoinCode;
    Font uiFont;
    GUIStyle labelStyle;
    GUIStyle buttonStyle;
    GUIStyle windowStyle;
    AudioSource lobbyAmbience;
    static readonly string[] names = { "감지자", "탐색자", "치유자", "러너" };
    static readonly string[] descriptions = {
        "감지자: 단서에 가까워질수록 신호음이 강해집니다. 누구나 획득할 수 있습니다.",
        "탐색자: 단서를 눈으로 확인할 수 있습니다. 누구나 단서를 획득할 수 있습니다.",
        "치유자: E로 가까운 동료를 회복합니다. 단서 탐지는 할 수 없습니다.",
        "러너: 더 빠르고 지구력이 높습니다. 단서 탐지는 할 수 없습니다."
    };
    static readonly string gameIntro =
        "버려진 연구소에 갇힌 2~4명이 서로 다른 능력으로 협동해 단서를 모으고 탈출하는 공포 협동 게임입니다.";
    static readonly string[] gameInfoLines = {
        "목표: 2~4명이 협동해 맵의 단서를 모으고 탈출합니다.",
        "협동: 발판 도형 퍼즐(한 명 설명·한 명 선택), 직업별 단서 탐지, 전원 복구를 함께 수행합니다.",
        "진행: 대기실에서 닉네임·직업을 정하고 준비하면, 방장이 게임을 생성해 함께 입장합니다."
    };
    void Awake() { Instance = this; }
    void Start()
    {
        if (startButton != null) startButton.onClick.AddListener(StartGame);
        GameObject ambienceObject = new GameObject("Lobby ambience");
        ambienceObject.transform.SetParent(transform, false);
        lobbyAmbience = ambienceObject.AddComponent<AudioSource>();
        lobbyAmbience.playOnAwake = false;
        lobbyAmbience.loop = true;
        lobbyAmbience.spatialBlend = 0f;
        lobbyAmbience.volume = 0.24f;
        lobbyAmbience.clip = Resources.Load<AudioClip>(
            "Audio/universfield-horror-background-atmosphere-06-199279");
        if (lobbyAmbience.clip == null)
            Debug.LogWarning("[LobbyManager] Lobby ambience clip is missing from Resources/Audio.", this);
    }
    void Update()
    {
        if (lobbyAmbience == null || lobbyAmbience.clip == null) return;
        NetworkClient network = NetworkClient.Instance;
        bool inLobby = network != null && !network.offlineMode && !network.GameStarted;
        if (inLobby && !lobbyAmbience.isPlaying) lobbyAmbience.Play();
        else if (!inLobby && lobbyAmbience.isPlaying) lobbyAmbience.Stop();
    }
    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (lobbyAmbience != null) lobbyAmbience.Stop();
        if (uiFont != null) Destroy(uiFont);
    }
    public void SetPlayerCount(int count) { if (statusText != null) statusText.text = count + " / 4"; }
    public void ResetState()
    {
        host = 0;
        HasCompatibleServerState = false;
        for (int i = 0; i < connected.Length; i++)
        {
            connected[i] = false;
            ready[i] = false;
            roles[i] = -1;
            nicknames[i] = "";
        }
        SetPlayerCount(0);
    }
    // S_NAMES|n1|n2|n3|n4 — 대기실 참가자 닉네임을 반영한다.
    public void ApplyNames(string[] parts)
    {
        for (int i = 1; i <= 4; i++)
            nicknames[i] = (parts != null && parts.Length > i) ? parts[i] : "";
    }
    public bool ApplyState(string[] parts)
    {
        if (parts.Length != 14 || !int.TryParse(parts[1], out int h)) return false;
        int[] values = new int[12];
        for (int i = 0; i < 12; i++) if (!int.TryParse(parts[i + 2], out values[i])) return false;
        host = h;
        for (int i = 1; i <= 4; i++)
        { connected[i] = values[(i-1)*3] == 1; roles[i] = values[(i-1)*3+1]; ready[i] = values[(i-1)*3+2] == 1; }
        int count = 0;
        for (int i = 1; i <= 4; i++) if (connected[i]) count++;
        SetPlayerCount(count);
        HasCompatibleServerState = true;
        return true;
    }
    public void StartGame() { if (NetworkClient.Instance != null) NetworkClient.Instance.RequestStart(); }
    void OnGUI()
    {
        var net = NetworkClient.Instance;
        if (net == null || net.offlineMode || net.GameStarted) return;
        if (labelStyle == null)
        {
            uiFont = Font.CreateDynamicFontFromOSFont(
                new[] { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Arial" }, 18);
            labelStyle = new GUIStyle(GUI.skin.label) { font = uiFont, wordWrap = true };
            buttonStyle = new GUIStyle(GUI.skin.button) { font = uiFont };
            windowStyle = new GUIStyle(GUI.skin.window) { font = uiFont };
        }
        float scale = Mathf.Clamp(Mathf.Min(Screen.width / 800f, Screen.height / 600f), 0.7f, 1.5f);
        Matrix4x4 previousMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        float width = Screen.width / scale;
        float height = Screen.height / scale;
        float panelWidth = Mathf.Min(560f, width - 24f);
        float panelHeight = Mathf.Min(510f, height - 24f);
        GUI.ModalWindow(GetInstanceID(), new Rect((width - panelWidth) / 2f, (height - panelHeight) / 2f, panelWidth, panelHeight), DrawLobby, "NOA - 대기실", windowStyle);
        GUI.matrix = previousMatrix;
    }
    void DrawLobby(int id)
    {
        var net = NetworkClient.Instance;
        GUILayout.Space(16);
        GUILayout.Label(net.ConnectionStatus, labelStyle);

        // 1단계 — 로그인/접속: 닉네임을 입력하고 대기실에 입장한다.
        if (!net.IsConnected)
        {
            if (serverAddress == null) serverAddress = net.serverIP;
            if (serverJoinCode == null) serverJoinCode = net.joinCode;
            if (nicknameInput == null) nicknameInput = net.nickname;
            GUILayout.Space(6);
            GUILayout.Label("닉네임", labelStyle);
            GUI.enabled = !net.IsConnecting;
            nicknameInput = GUILayout.TextField(nicknameInput, 16);
            GUILayout.Label("서버 PC 주소 (같은 PC: 127.0.0.1)", labelStyle);
            serverAddress = GUILayout.TextField(serverAddress);
            GUILayout.Label("서버 접속 코드", labelStyle);
            serverJoinCode = GUILayout.PasswordField(serverJoinCode, '*', 64);
            if (GUILayout.Button(net.IsConnecting ? "접속 중..." : "대기실 입장", buttonStyle, GUILayout.Height(40)))
            {
                net.nickname = string.IsNullOrWhiteSpace(nicknameInput) ? "플레이어" : nicknameInput.Trim();
                net.joinCode = serverJoinCode;
                net.ConnectToServer(serverAddress);
            }
            GUI.enabled = true;
            if (net.IsConnecting && GUILayout.Button("접속 취소", buttonStyle, GUILayout.Height(36)))
                net.CancelConnection();
            return;
        }

        // 2단계 — 대기실(Hub): 참가자·게임 정보를 보고, 직업/준비 후 방장이 게임을 생성해 입장한다.
        // Handle wheel input at the window level so a disabled action button
        // cannot prevent guests from scrolling the lobby information.
        if (Event.current.type == EventType.ScrollWheel)
        {
            hubScroll.y = Mathf.Max(0f, hubScroll.y + Event.current.delta.y * 20f);
            Event.current.Use();
        }
        hubScroll = GUILayout.BeginScrollView(hubScroll);
        int participantCount = 0;
        for (int i = 1; i <= 4; i++) if (connected[i]) participantCount++;
        GUILayout.Label("대기실 · 참가자  " + participantCount + " / 4", labelStyle);
        GUILayout.Label("상태: 대기 중 (게임 생성 전)", labelStyle);
        GUILayout.Label(net.RoundTripMs < 0 ? "핑 측정 중 · F8 서버 지표" : $"핑 {net.RoundTripMs} ms · F8 서버 지표", labelStyle);
        for (int row = 0; row < 2; row++)
        {
            GUILayout.BeginHorizontal();
            for (int column = 0; column < 2; column++)
            {
                int slot = row * 2 + column + 1;
                GUILayout.BeginVertical(GUI.skin.box, GUILayout.Width(255f), GUILayout.Height(72f));
                string who = (connected[slot] && !string.IsNullOrEmpty(nicknames[slot]))
                    ? nicknames[slot] : "플레이어 " + slot;
                GUILayout.Label(who + (host == slot ? "  [방장]" : "") +
                    (net.playerId == slot ? "  [나]" : ""), labelStyle);
                GUILayout.Label(!connected[slot] ? "접속 대기" :
                    (roles[slot] >= 0 && roles[slot] < names.Length ? names[roles[slot]] : "직업 선택 대기") +
                    (ready[slot] ? "  ·  준비 완료" : "  ·  준비 전"), labelStyle);
                GUILayout.EndVertical();
            }
            GUILayout.EndHorizontal();
        }
        GUILayout.Space(8);
        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.Label("게임 소개", labelStyle);
        GUILayout.Label(gameIntro, labelStyle);
        for (int i = 0; i < gameInfoLines.Length; i++) GUILayout.Label("· " + gameInfoLines[i], labelStyle);
        GUILayout.EndVertical();
        GUILayout.Space(8);
        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.Label("직업 소개", labelStyle);
        for (int i = 0; i < names.Length; i++)
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(descriptions[i], labelStyle);
            GUILayout.EndVertical();
        }
        GUILayout.EndVertical();
        GUILayout.Space(12);
        bool localReady = ready[Mathf.Clamp(net.playerId, 1, 4)];
        GUI.enabled = net.IsConnected && net.HasAssignedPlayerId && HasCompatibleServerState && !net.GameStarted;
        GUILayout.Label("직업을 선택하세요. 동료와 같은 직업은 선택할 수 없습니다.", labelStyle);
        GUILayout.BeginHorizontal();
        for (int i = 0; i < names.Length; i++)
        {
            bool taken = false;
            for (int slot = 1; slot <= 4; slot++)
                if (slot != net.playerId && connected[slot] && roles[slot] == i) taken = true;
            GUI.enabled = net.IsConnected && net.HasAssignedPlayerId && HasCompatibleServerState && !net.GameStarted &&
                !taken;
            if (GUILayout.Button(names[i], buttonStyle, GUILayout.Height(40))) net.SelectRole(i);
        }
        GUILayout.EndHorizontal();
        GUI.enabled = true;
        int selectedRole = roles[Mathf.Clamp(net.playerId, 1, 4)];
        if (selectedRole >= 0 && selectedRole < descriptions.Length)
            GUILayout.Label(descriptions[selectedRole], labelStyle);
        GUI.enabled = net.IsConnected && net.HasAssignedPlayerId && HasCompatibleServerState && !net.GameStarted && roles[Mathf.Clamp(net.playerId,1,4)] >= 0;
        if (GUILayout.Button(localReady ? "준비 취소" : "준비", buttonStyle, GUILayout.Height(40))) net.SetReady(!localReady);
        GUI.enabled = true;
        int connectedCount = 0;
        int readyCount = 0;
        bool allReady = true;
        for (int slot = 1; slot <= 4; slot++) if (connected[slot])
        {
            connectedCount++;
            if (ready[slot] && roles[slot] >= 0) readyCount++;
            else allReady = false;
        }
        GUILayout.Space(6);
        GUILayout.Label("준비 완료  " + readyCount + " / " + connectedCount, labelStyle);
        bool canStart = connectedCount >= 2 && allReady;
        bool isHost = net.playerId == host;
        if (isHost)
        {
            if (!canStart)
                GUILayout.Label(connectedCount < 2
                    ? "2명 이상 접속해야 게임을 생성할 수 있습니다."
                    : "모든 참가자가 직업을 선택하고 준비해야 게임을 생성할 수 있습니다.", labelStyle);
            GUI.enabled = net.IsConnected && net.HasAssignedPlayerId && HasCompatibleServerState && !net.GameStarted && canStart;
            if (GUILayout.Button("게임 생성 및 입장 (방장)", buttonStyle, GUILayout.Height(40))) StartGame();
            GUI.enabled = true;
        }
        else
        {
            GUILayout.Label(canStart
                ? "방장이 게임을 생성하기를 기다리는 중입니다."
                : "모두 준비되면 방장이 게임을 생성해 함께 입장합니다.", labelStyle);
        }
        GUI.enabled = true;
        GUILayout.EndScrollView();
    }
}
