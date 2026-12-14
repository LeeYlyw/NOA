using UnityEngine;

// Server chooses the nearest available fuse online. The marker is screen space, so walls cannot hide it.
public class ExplorerFuseVision : MonoBehaviour
{
    const int MaxUses = 2;
    const float UnlockSeconds = 120f;
    const float RevealSeconds = 8f;
    PlayerRoleSetup role;
    PlayerController controller;
    int used;
    int revealedFuse = -1;
    Vector3 revealedPosition;
    float revealUntil;
    float pendingUntil;
    string feedback;
    float feedbackUntil;
    Texture2D eyeIcon;
    GUIStyle labelStyle;

    void Awake()
    {
        role = GetComponent<PlayerRoleSetup>();
        controller = GetComponent<PlayerController>();
    }

    float UnlockRemaining(NetworkClient network)
    {
        if (network.offlineMode)
            return ClueManager.instance == null ? UnlockSeconds :
                Mathf.Max(0f, ClueManager.instance.OfflineSecondsLeft - 480f);
        return network.DisplaySecondsLeft < 0 ? UnlockSeconds :
            Mathf.Max(0f, network.DisplaySecondsLeft - 480f);
    }

    void Update()
    {
        NetworkClient network = NetworkClient.Instance;
        if (role == null || role.role != PlayerRole.Explorer || !role.IsLocalOwner ||
            controller == null || controller.IsDeadState || network == null || !network.GameStarted ||
            (ClueManager.instance != null && ClueManager.instance.IsEnding) ||
            !Input.GetKeyDown(KeyCode.Q) || Time.unscaledTime < pendingUntil) return;
        if (used >= MaxUses) { Show("탐지 사용 횟수를 모두 썼습니다"); return; }
        float remaining = UnlockRemaining(network);
        if (remaining > 0f) { Show("퓨즈 탐지까지 " + Mathf.CeilToInt(remaining) + "초"); return; }
        if (!network.offlineMode)
        {
            if (network.SendFuseVisionRequest()) pendingUntil = Time.unscaledTime + 3f;
            return;
        }
        PowerRestoration power = PowerRestoration.Instance;
        int nearest = -1;
        float best = float.PositiveInfinity;
        if (power != null)
            for (int i = 0; i < 3; i++)
            {
                if (!power.IsFuseAvailable(i)) continue;
                float distance = Vector3.Distance(transform.position, power.Position(i));
                if (distance >= best) continue;
                best = distance;
                nearest = i;
            }
        if (nearest < 0) { Show("남은 퓨즈가 없습니다"); return; }
        used++;
        revealedFuse = nearest;
        revealedPosition = power.Position(nearest);
        revealUntil = Time.unscaledTime + RevealSeconds;
        Show("가장 가까운 퓨즈를 찾았습니다");
    }

    public void RestoreUses(int count) { used = Mathf.Clamp(count, 0, MaxUses); }

    public void ApplyResult(int result, int count, float wait, Vector3 position)
    {
        pendingUntil = 0f;
        RestoreUses(count);
        if (result == 1)
        {
            revealedPosition = position;
            revealedFuse = -1;
            PowerRestoration power = PowerRestoration.Instance;
            if (power != null)
                for (int i = 0; i < 3; i++)
                    if (Vector3.Distance(power.Position(i), position) < 0.25f)
                    { revealedFuse = i; break; }
            revealUntil = Time.unscaledTime + RevealSeconds;
            Show("가장 가까운 퓨즈를 찾았습니다");
        }
        else Show(wait > 0f ? "퓨즈 탐지까지 " + Mathf.CeilToInt(wait) + "초" :
            result == 2 ? "남은 퓨즈가 없습니다" : "지금은 사용할 수 없습니다");
    }

    void Show(string message) { feedback = message; feedbackUntil = Time.unscaledTime + 2f; }

    void CreateIcon()
    {
        eyeIcon = new Texture2D(96, 96, TextureFormat.RGBA32, false);
        for (int y = 0; y < 96; y++)
        for (int x = 0; x < 96; x++)
        {
            float dx = x - 47.5f, dy = y - 47.5f;
            float normalized = Mathf.Sqrt(dx * dx / (38f * 38f) + dy * dy / (23f * 23f));
            bool eyeLine = normalized >= 0.77f && normalized <= 1f;
            bool pupil = dx * dx + dy * dy <= 12f * 12f;
            bool rounded = Mathf.Abs(dx) < 46f && Mathf.Abs(dy) < 46f;
            eyeIcon.SetPixel(x, y, rounded ? eyeLine || pupil ?
                new Color(0.15f, 0.17f, 0.18f) : new Color(0.91f, 0.91f, 0.91f) : Color.clear);
        }
        eyeIcon.Apply();
        labelStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter,
            fontSize = 20, fontStyle = FontStyle.Bold, normal = { textColor = Color.white } };
    }

    void OnGUI()
    {
        NetworkClient network = NetworkClient.Instance;
        if (role == null || role.role != PlayerRole.Explorer || !role.IsLocalOwner ||
            network == null || !network.GameStarted) return;
        if (eyeIcon == null) CreateIcon();
        Rect icon = new Rect(30f, Screen.height - 134f, 82f, 82f);
        GUI.DrawTexture(icon, eyeIcon);
        GUI.Label(new Rect(30f, Screen.height - 52f, 82f, 28f), "Q", labelStyle);
        string status = used >= MaxUses ? "0 / 2" :
            UnlockRemaining(network) > 0f ? Mathf.CeilToInt(UnlockRemaining(network)) + "초" :
            (MaxUses - used) + " / 2";
        GUI.Label(new Rect(34f, Screen.height - 111f, 74f, 28f), status, labelStyle);
        if (Time.unscaledTime < feedbackUntil)
            GUI.Label(new Rect(120f, Screen.height - 82f, 360f, 28f), feedback, labelStyle);

        if (Time.unscaledTime >= revealUntil) return;
        PowerRestoration power = PowerRestoration.Instance;
        if (revealedFuse >= 0 && (power == null || !power.IsFuseAvailable(revealedFuse))) return;
        Camera camera = network.localPlayerTransform != null ?
            network.localPlayerTransform.GetComponentInChildren<Camera>() : Camera.main;
        if (camera == null) return;
        Vector3 screen = camera.WorldToScreenPoint(revealedPosition + Vector3.up * 0.5f);
        if (screen.z <= 0f) screen = new Vector3(Screen.width - screen.x, Screen.height - screen.y, 1f);
        float px = Mathf.Clamp(screen.x, 35f, Screen.width - 35f);
        float py = Mathf.Clamp(Screen.height - screen.y, 35f, Screen.height - 35f);
        GUI.Label(new Rect(px - 55f, py - 18f, 110f, 36f), "◎ 퓨즈", labelStyle);
    }

    void OnDestroy() { if (eyeIcon != null) Destroy(eyeIcon); }
}
