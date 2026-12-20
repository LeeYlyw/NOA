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
    Vector2 loginScroll;
    Vector2 guideScroll;
    int activePage;
    public bool HasCompatibleServerState { get; private set; }
    int host;
    string serverAddress;
    string serverJoinCode;
    string inviteInput = "";
    bool directConnection;
    bool roomAddressSettings;
    string copiedNotice = "";
    Font uiFont;
    GUIStyle labelStyle;
    GUIStyle buttonStyle;
    GUIStyle windowStyle;
    GUIStyle sectionStyle;
    GUIStyle keyStyle;
    AudioSource lobbyAmbience;
    static readonly string[] names = { "감지자", "탐색자", "치유자", "러너" };
    static readonly string[] tabs = { "대기실", "조작키", "게임 설명" };
    static readonly string[] descriptions = {
        "감지자 · 단서 탐지 신호음을 이용해 동료에게 방향을 알려주세요.",
        "탐색자 · Q로 퓨즈 위치를 탐지하고 팀의 수색을 돕습니다.",
        "치유자 · Q로 주변 동료의 체력을 회복해 생존을 돕습니다.",
        "러너 · 빠른 이동과 높은 지구력으로 몬스터를 유인합니다. Q로 도발할 수 있습니다."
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
    public string DisplayName(int id) => id >= 1 && id < nicknames.Length &&
        !string.IsNullOrEmpty(nicknames[id]) ? nicknames[id] : "플레이어 " + id;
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
            sectionStyle = new GUIStyle(labelStyle) { fontStyle = FontStyle.Bold, fontSize = 17 };
            sectionStyle.normal.textColor = new Color(0.65f, 0.95f, 0.89f);
            keyStyle = new GUIStyle(labelStyle) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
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
        GUILayout.Space(6);
        GUILayout.BeginHorizontal();
        for (int page = 0; page < tabs.Length; page++)
        {
            Color previous = GUI.backgroundColor;
            if (activePage == page) GUI.backgroundColor = new Color(0.45f, 0.85f, 0.78f);
            if (GUILayout.Button(tabs[page], buttonStyle, GUILayout.Height(32)) && activePage != page)
            {
                activePage = page;
                guideScroll = Vector2.zero;
            }
            GUI.backgroundColor = previous;
        }
        GUILayout.EndHorizontal();
        if (activePage != 0)
        {
            guideScroll = GUILayout.BeginScrollView(guideScroll);
            if (activePage == 1) DrawControls();
            else DrawGameGuide();
            GUILayout.EndScrollView();
            return;
        }

        // 1단계 — 로그인/접속: 닉네임을 입력하고 대기실에 입장한다.
        if (!net.IsConnected)
        {
            loginScroll = GUILayout.BeginScrollView(loginScroll);
            if (serverAddress == null) serverAddress = net.serverIP;
            if (serverJoinCode == null) serverJoinCode = net.joinCode;
            if (nicknameInput == null) nicknameInput = net.nickname;
            RoomHost room = RoomHost.Instance;
            if (room != null && room.HasRoom)
            {
                DrawOwnedRoom(net, room);
                if (room.IsReady && !net.IsConnecting && GUILayout.Button("내 방 접속", buttonStyle, GUILayout.Height(36)))
                    room.ConnectOwner(net);
                GUILayout.EndScrollView();
                return;
            }
            if (room != null && !string.IsNullOrEmpty(room.Status))
                GUILayout.Label(room.Status, labelStyle);
            GUILayout.Space(6);
            GUILayout.Label("닉네임", labelStyle);
            GUI.enabled = !net.IsConnecting;
            nicknameInput = GUILayout.TextField(nicknameInput, 16);
            if (GUILayout.Button("방 만들기", buttonStyle, GUILayout.Height(42)))
            {
                ApplyNickname(net);
                RoomHost.Ensure().StartRoom(net);
            }
            GUILayout.Space(12);
            GUILayout.Label("초대 코드로 참가", sectionStyle);
            inviteInput = GUILayout.TextField(inviteInput, 110);
            GUI.enabled = !net.IsConnecting && !string.IsNullOrWhiteSpace(inviteInput);
            if (GUILayout.Button(net.IsConnecting ? "접속 중..." : "방 참가", buttonStyle, GUILayout.Height(40)))
            {
                ApplyNickname(net);
                net.ConnectUsingInvite(inviteInput);
            }
            GUI.enabled = !net.IsConnecting;
            if (GUILayout.Button(directConnection ? "직접 접속 접기" : "직접 접속 (고급)", buttonStyle))
                directConnection = !directConnection;
            if (directConnection)
            {
                GUILayout.Label("서버 PC 주소", labelStyle);
                serverAddress = GUILayout.TextField(serverAddress);
                GUILayout.Label("서버 접속 코드", labelStyle);
                serverJoinCode = GUILayout.PasswordField(serverJoinCode, '*', 64);
                if (GUILayout.Button("직접 접속", buttonStyle, GUILayout.Height(34)))
                {
                    ApplyNickname(net);
                    net.serverPort = 7777;
                    net.joinCode = serverJoinCode;
                    net.ConnectToServer(serverAddress);
                }
            }
            GUI.enabled = true;
            if (net.IsConnecting && GUILayout.Button("접속 취소", buttonStyle, GUILayout.Height(36)))
                net.CancelConnection();
            GUILayout.EndScrollView();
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
        RoomHost owned = RoomHost.Instance;
        if (owned != null && owned.HasRoom)
        {
            if (DrawOwnedRoom(net, owned))
            {
                GUILayout.EndScrollView();
                return;
            }
        }
        else if (GUILayout.Button("방 나가기", buttonStyle, GUILayout.Height(30)))
        {
            net.LeaveLobby();
            GUILayout.EndScrollView();
            return;
        }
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
                GUILayout.BeginVertical(GUI.skin.box, GUILayout.ExpandWidth(true), GUILayout.Height(72f));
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

    void ApplyNickname(NetworkClient network)
    {
        network.nickname = string.IsNullOrWhiteSpace(nicknameInput) ? "플레이어" : nicknameInput.Trim();
    }

    // Returns true when the room was closed during this GUI event.
    bool DrawOwnedRoom(NetworkClient network, RoomHost room)
    {
        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.Label(room.Status, sectionStyle);
        if (room.IsReady)
        {
            GUILayout.Label("초대 코드", labelStyle);
            string invite = room.InviteCode;
            GUILayout.BeginHorizontal();
            GUILayout.TextField(invite);
            GUI.enabled = invite.Length > 0;
            if (GUILayout.Button("복사", buttonStyle, GUILayout.Width(70)))
            {
                GUIUtility.systemCopyBuffer = invite;
                copiedNotice = "초대 코드를 복사했습니다.";
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(copiedNotice)) GUILayout.Label(copiedNotice, labelStyle);
            GUILayout.Label(RoomHost.IsPrivateAddress(room.AdvertisedAddress)
                ? "이 주소는 같은 네트워크용입니다. 외부 접속은 공인 주소와 포트 연결이 필요합니다."
                : "초대 코드를 팀원에게 전달하세요.", labelStyle);
            if (GUILayout.Button(roomAddressSettings ? "주소 설정 접기" : "초대 주소 설정", buttonStyle))
                roomAddressSettings = !roomAddressSettings;
            if (roomAddressSettings)
            {
                GUILayout.Label("초대에 사용할 IPv4 (포트 " + room.Port + ")", labelStyle);
                string address = GUILayout.TextField(room.AdvertisedAddress ?? "");
                if (address != room.AdvertisedAddress) { room.AdvertisedAddress = address; copiedNotice = ""; }
                foreach (string available in room.Addresses)
                    if (GUILayout.Button(available, buttonStyle))
                    { room.AdvertisedAddress = available; copiedNotice = ""; }
            }
        }
        bool close = GUILayout.Button("방 닫기", buttonStyle, GUILayout.Height(34));
        GUILayout.EndVertical();
        if (close)
        {
            copiedNotice = "";
            room.CloseRoom(network);
        }
        return close;
    }

    void DrawControls()
    {
        GUILayout.Label("이동 · 시야", sectionStyle);
        ControlRow("W A S D", "이동");
        ControlRow("마우스", "시점 이동");
        ControlRow("왼쪽 Shift", "달리기 (스태미나 소모)");
        ControlRow("C", "앉기 / 일어서기");
        ControlRow("Space", "점프");
        ControlRow("U", "손전등 켜기 / 끄기");
        GUILayout.Space(8);
        GUILayout.Label("상호작용 · 협동", sectionStyle);
        ControlRow("F", "문 열기, 가구 조사, 비상 통로 조작");
        ControlRow("F 길게", "아이템·단서 획득, 협동 레버 유지");
        ControlRow("E", "퓨즈 획득 / 차단기 수리 시작");
        ControlRow("Space", "수리 중 초록 구간에서 타이밍 입력");
        ControlRow("Q", "직업 능력 (탐색자·치유자·러너)");
        ControlRow("G 길게", "마우스로 협동 핑 선택 · G를 놓아 전송 (2초 쿨타임)");
        ControlRow("Tab", "인벤토리 열기 / 닫기 · 아이템 클릭으로 사용");
        ControlRow("J", "확보한 단서와 탈출 코드 확인");
        ControlRow("1~4", "완전 사망 후 팀원 시점 전환");
        ControlRow("F8", "네트워크 상태 보기");
    }

    void ControlRow(string key, string action)
    {
        GUILayout.BeginHorizontal(GUI.skin.box);
        GUILayout.Label(key, keyStyle, GUILayout.Width(106f));
        GUILayout.Label(action, labelStyle, GUILayout.ExpandWidth(true));
        GUILayout.EndHorizontal();
    }

    void DrawGameGuide()
    {
        GUILayout.Label("연구소 탈출", sectionStyle);
        GUILayout.Label("버려진 연구소에 갇힌 플레이어가 서로 다른 능력으로 협동해 제한 시간 10분 안에 탈출하는 게임입니다.", labelStyle);
        GuideStep("1. 퓨즈 수색", "복도와 방을 조사해 퓨즈 및 생존 아이템을 확보하세요. 퓨즈는 인벤토리 6번째 칸에 따로 표시됩니다.");
        GuideStep("2. 전원 복구", "퓨즈를 가지고 111호 전력실의 차단기 앞에서 E를 누르세요. 초록 구간에 Space를 맞혀 3회 성공하면 방의 단서를 획득할 수 있습니다.");
        GuideStep("3. 협동 레버", "특수 전력실에서는 한 명이 F를 누른 채 레버를 유지하고, 다른 한 명이 내부로 들어갑니다. 안쪽에는 비상 통로 레버가 있습니다.");
        GuideStep("4. 단서와 탈출", "전력실 3곳에서 단서를 확보하고 J로 기록을 확인하세요. 빨강·초록·파랑 숫자를 순서대로 입력해 탈출문을 열고 전원이 안으로 들어간 뒤 문을 닫으면 승리합니다.");
        GuideStep("5. 생존", "몬스터를 피해 스태미나를 관리하고, 회복·은신·텔레포트·부활·소리 유인탄을 활용하세요. 시간이 끝나거나 팀 전체가 쓰러지면 실패합니다.");
        GUILayout.Space(8);
        GUILayout.Label("직업별 역할", sectionStyle);
        foreach (string description in descriptions)
            GUILayout.Label(description, labelStyle);
        GUILayout.Space(8);
        GUILayout.Label("생존 아이템", sectionStyle);
        ControlRow("회복", "자신의 체력을 회복합니다.");
        ControlRow("은신", "잠시 몬스터의 감지를 피할 수 있습니다.");
        ControlRow("텔레포트", "살아 있는 동료 근처로 이동합니다.");
        ControlRow("부활", "가까이 쓰러진 동료를 살립니다.");
        ControlRow("소리 유인탄", "시선 방향으로 던져 주변 몬스터를 10초 동안 유인합니다.");
        GUILayout.Space(8);
        GUILayout.Label("팀원과 미니맵·상태창을 확인하고, 한 명이 몬스터를 유인하는 동안 다른 한 명이 임무를 진행하세요.", labelStyle);
    }

    void GuideStep(string heading, string description)
    {
        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.Label(heading, sectionStyle);
        GUILayout.Label(description, labelStyle);
        GUILayout.EndVertical();
    }
}
