using UnityEngine;
using UnityEngine.AI;

// G is held while relative mouse movement selects a sector. The camera stays
// locked; releasing G submits one request to the room's authoritative server.
[DefaultExecutionOrder(-100)]
public sealed class TeamPingUI : MonoBehaviour
{
    public static TeamPingUI Instance { get; private set; }
    public static bool IsSelecting => Instance != null && Instance.selecting;
    public const float Cooldown = 2f;
    public const int PingCount = 6;
    static readonly string[] Labels = { "모여", "유인해줘", "퓨즈 찾았어", "살려줘", "도망가", "탈출하자" };
    static readonly Color[] Colors = {
        new Color(.35f,.67f,1f), new Color(1f,.55f,.18f), new Color(1f,.86f,.22f),
        new Color(1f,.42f,.72f), new Color(1f,.28f,.27f), new Color(.35f,1f,.55f)
    };
    struct Ping
    {
        public int kind;
        public Vector3 position;
        public float expiresAt;
    }
    readonly Ping[] pings = new Ping[5];
    bool selecting;
    Vector2 selection;
    int selected = -1;
    float nextSendAt;
    float feedbackUntil;
    string feedback = "";
    Font font;
    GUIStyle label, key, box;
    AudioSource speaker;

    public static string LabelFor(int kind) => Labels[kind];
    public static Color ColorFor(int kind) => Colors[kind];
    public static TeamPingUI Ensure()
    {
        if (Instance != null) return Instance;
        return new GameObject("Team communication pings").AddComponent<TeamPingUI>();
    }
    void Awake()
    {
        Instance = this;
        speaker = gameObject.AddComponent<AudioSource>();
        speaker.playOnAwake = false;
        speaker.spatialBlend = 0f;
    }
    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (font != null) Destroy(font);
    }
    public void ResetForMatch()
    {
        System.Array.Clear(pings, 0, pings.Length);
        selecting = false;
        nextSendAt = 0f;
        feedbackUntil = 0f;
    }
    bool Ready(NetworkClient network)
    {
        return network != null && network.localPlayerTransform != null &&
            (network.offlineMode || network.GameStarted && network.IsConnected && !network.IsRestoringSession) &&
            (ClueManager.instance == null || !ClueManager.instance.IsEnding);
    }
    void Update()
    {
        NetworkClient network = NetworkClient.Instance;
        if (!Ready(network)) { selecting = false; return; }
        PlayerController player = network.localPlayerTransform.GetComponent<PlayerController>();
        if (player == null || player.IsFullyDeadState || Cursor.lockState != CursorLockMode.Locked ||
            (PowerRestoration.Instance != null && PowerRestoration.Instance.BlocksJump))
        { selecting = false; return; }
        if (Input.GetKeyDown(KeyCode.G))
        {
            if (Time.unscaledTime < nextSendAt)
            { Feedback("핑 재사용까지 " + (nextSendAt - Time.unscaledTime).ToString("F1") + "초"); return; }
            selecting = true;
            selection = Vector2.zero;
            selected = -1;
        }
        if (!selecting) return;
        if (Input.GetKey(KeyCode.Escape)) { selecting = false; return; }
        selection += new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 18f;
        selection = Vector2.ClampMagnitude(selection, 100f);
        selected = selection.magnitude < 12f ? -1 :
            Mathf.RoundToInt(Mathf.Atan2(selection.x, selection.y) * Mathf.Rad2Deg / 60f + 6f) % PingCount;
        if (Input.GetKeyUp(KeyCode.G))
        {
            selecting = false;
            if (selected >= 0 && (!player.IsDownedState || selected == 3))
                Send(network, selected);
        }
    }

    void Send(NetworkClient network, int kind)
    {
        Vector3 position = network.localPlayerTransform.position;
        if (kind == 1 || kind == 4)
        {
            Camera camera = network.localPlayerTransform.GetComponentInChildren<Camera>(true);
            if (camera != null)
            {
                Vector3 end = camera.transform.position + camera.transform.forward * 18f;
                if (Physics.Raycast(camera.transform.position + camera.transform.forward * .35f,
                    camera.transform.forward, out RaycastHit hit, 18f, ~0, QueryTriggerInteraction.Ignore))
                    end = hit.point - camera.transform.forward * .5f;
                if (NavMesh.SamplePosition(end, out NavMeshHit floor, 3f, NavMesh.AllAreas))
                    position = floor.position;
            }
        }
        nextSendAt = Time.unscaledTime + Cooldown;
        if (!network.offlineMode)
        {
            network.SendTeamPing(kind, position);
            return;
        }
        if (kind == 2)
        {
            PowerRestoration power = PowerRestoration.Instance;
            float best = 12f;
            bool found = power != null && power.LocalHeldFuses > 0;
            Vector3 origin = position;
            if (power != null && !found)
                for (int i = 0; i < 3; i++)
                {
                    if (!power.IsFuseAvailable(i)) continue;
                    float distance = Vector3.Distance(origin, power.Position(i));
                    if (distance >= best) continue;
                    best = distance; found = true;
                    position = power.Position(i);
                }
            if (!found) { Feedback("근처에 확인할 퓨즈가 없습니다."); return; }
        }
        if (kind == 5 && ClueManager.instance != null &&
            ClueManager.instance.clueCount >= ClueManager.instance.needClueCount)
        {
            SlidingDoorInteraction exit = FindFirstObjectByType<SlidingDoorInteraction>();
            if (exit != null) position = exit.NetworkAnchor;
        }
        Receive(network.playerId, kind, position, kind == 3 ? 10f : 5f);
    }
    public void Receive(int sender, int kind, Vector3 position, float seconds, bool silent = false)
    {
        if (sender < 1 || sender >= pings.Length || kind < 0 || kind >= PingCount ||
            seconds <= 0 || seconds > 10.1f || float.IsNaN(seconds) ||
            float.IsNaN(position.x) || float.IsNaN(position.y) || float.IsNaN(position.z) ||
            float.IsInfinity(position.x) || float.IsInfinity(position.y) || float.IsInfinity(position.z)) return;
        pings[sender] = new Ping { kind = kind, position = position, expiresAt = Time.unscaledTime + seconds };
        if (!silent) speaker.PlayOneShot(GamePresentation.Ensure().Tone("teamPing"), .55f);
    }
    public bool TryGetActive(int sender, out int kind, out Vector3 position)
    {
        kind = 0; position = Vector3.zero;
        if (sender < 1 || sender >= pings.Length || pings[sender].expiresAt <= Time.unscaledTime) return false;
        kind = pings[sender].kind;
        position = pings[sender].position;
        return true;
    }
    public void Feedback(string message)
    {
        feedback = message;
        feedbackUntil = Time.unscaledTime + 2f;
    }

    void OnGUI()
    {
        NetworkClient network = NetworkClient.Instance;
        if (!Ready(network) || Cursor.lockState != CursorLockMode.Locked) return;
        if (font == null)
        {
            font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Arial" }, 20);
            label = new GUIStyle(GUI.skin.label) { font = font, fontSize = 15, alignment = TextAnchor.MiddleCenter };
            key = new GUIStyle(label) { fontSize = 19, fontStyle = FontStyle.Bold };
            box = new GUIStyle(GUI.skin.box) { font = font };
        }
        float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1440f, Screen.height / 810f), .65f, 1.5f);
        Matrix4x4 old = GUI.matrix;
        Color oldColor = GUI.color;
        Color oldBackground = GUI.backgroundColor;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale,scale,1));
        float w = Screen.width / scale, h = Screen.height / scale;
        Camera camera = Camera.main;
        if (camera == null) camera = network.localPlayerTransform.GetComponentInChildren<Camera>(true);
        int row = 0;
        for (int id = 1; id < pings.Length; id++)
        {
            if (!TryGetActive(id, out int kind, out Vector3 position)) continue;
            string sender = LobbyManager.Instance != null ? LobbyManager.Instance.DisplayName(id) : "플레이어 " + id;
            string text = sender + " · " + Labels[kind] + "  " +
                Mathf.RoundToInt(Vector3.Distance(network.localPlayerTransform.position, position)) + "m";
            float width = Mathf.Min(340f, w - 24f);
            GUI.backgroundColor = new Color(.06f,.11f,.14f,.95f);
            GUI.Box(new Rect(w / 2f - width / 2f, 104 + row * 32, width, 29), "", box);
            GUI.color = Colors[kind];
            GUI.Label(new Rect(w / 2f - width / 2f, 104 + row * 32, width, 29), text, label);
            GUI.color = oldColor;
            row++;
            if (camera == null || selecting) continue;
            Vector3 projected = camera.WorldToScreenPoint(position + Vector3.up * 1.3f);
            Vector2 direction = new Vector2(projected.x - Screen.width * .5f, projected.y - Screen.height * .5f);
            if (projected.z < 0) direction = -direction;
            bool outside = projected.z < 0 || projected.x < 0 || projected.x > Screen.width ||
                projected.y < 0 || projected.y > Screen.height;
            Vector2 marker = outside ? new Vector2(w/2f + direction.normalized.x * (w/2f-95),
                h/2f - direction.normalized.y * (h/2f-70)) :
                new Vector2(projected.x / scale, h - projected.y / scale);
            marker.x = Mathf.Clamp(marker.x, 90, w-90);
            marker.y = Mathf.Clamp(marker.y, 70, h-95);
            GUI.backgroundColor = new Color(.06f,.11f,.14f,.88f);
            GUI.Box(new Rect(marker.x-68, marker.y-15,136,30),"",box);
            GUI.color = Colors[kind];
            string arrow = outside ? Mathf.Abs(direction.x) > Mathf.Abs(direction.y) ?
                (direction.x >= 0 ? "→ " : "← ") : (direction.y >= 0 ? "↑ " : "↓ ") : "";
            GUI.Label(new Rect(marker.x-68,marker.y-15,136,30), arrow + Labels[kind] + "  " +
                Mathf.RoundToInt(Vector3.Distance(network.localPlayerTransform.position, position))+"m",label);
            GUI.color = oldColor;
        }
        if (selecting)
        {
            float cx = w/2, cy = h/2;
            GUI.backgroundColor = new Color(.02f,.06f,.08f,.95f);
            GUI.Box(new Rect(cx-68,cy-32,136,64),"",box);
            GUI.Label(new Rect(cx-68,cy-30,136,30),"G · 협동 핑",key);
            GUI.Label(new Rect(cx-68,cy,136,30),selected<0 ? "취소" : "놓아서 전송",label);
            PlayerController player = network.localPlayerTransform.GetComponent<PlayerController>();
            for (int i = 0; i < PingCount; i++)
            {
                float angle = i * Mathf.PI / 3;
                Vector2 center = new Vector2(cx+Mathf.Sin(angle)*164,cy-Mathf.Cos(angle)*112);
                bool allowed = player == null || !player.IsDownedState || i == 3;
                GUI.backgroundColor = i == selected && allowed ? Colors[i] : new Color(.06f,.12f,.15f,.95f);
                GUI.Box(new Rect(center.x-65,center.y-24,130,48),"",box);
                GUI.color = allowed ? (i == selected ? Color.black : Colors[i]) : Color.gray;
                GUI.Label(new Rect(center.x-65,center.y-24,130,48),Labels[i],key);
            }
        }
        GUI.color = oldColor;
        if (Time.unscaledTime < feedbackUntil)
            GUI.Label(new Rect(w/2-180,h/2+185,360,30),feedback,label);
        GUI.backgroundColor = oldBackground;
        GUI.matrix = old;
    }
}
