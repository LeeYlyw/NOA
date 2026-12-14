using UnityEngine;

// Server chooses the nearest available fuse online. The marker is screen space, so walls cannot hide it.
public class ExplorerFuseVision : MonoBehaviour
{
    const int MaxUses = 1;
    const float UnlockSeconds = 120f;
    PlayerRoleSetup role;
    PlayerController controller;
    int used;
    int revealedFuse = -1;
    Vector3 revealedPosition;
    bool hasReveal;
    float pendingUntil;
    string feedback;
    float feedbackUntil;
    Texture2D eyeIcon;
    Texture2D fuseSilhouette;
    GUIStyle labelStyle;
    GUIStyle smallStyle;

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
        hasReveal = true;
        Show("가장 가까운 퓨즈를 찾았습니다");
    }

    public void RestoreUses(int count) { used = Mathf.Clamp(count, 0, MaxUses); }

    public void ApplyResult(int result, int count, float wait, Vector3 position)
    {
        pendingUntil = 0f;
        RestoreUses(count);
        if (result == 1 || result == 3)
        {
            revealedPosition = position;
            revealedFuse = -1;
            PowerRestoration power = PowerRestoration.Instance;
            if (power != null)
                for (int i = 0; i < 3; i++)
                    // The client lifts fuse roots 0.35 m above the server's spawn position.
                    if (power.IsFuseAvailable(i) &&
                        Vector3.Distance(power.Position(i) - Vector3.up * 0.35f, position) < 0.5f)
                    { revealedFuse = i; break; }
            hasReveal = true;
            if (result == 1) Show("가장 가까운 퓨즈를 찾았습니다");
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
        fuseSilhouette = new Texture2D(48, 64, TextureFormat.RGBA32, false);
        fuseSilhouette.filterMode = FilterMode.Bilinear;
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 48; x++)
        {
            bool cap = y >= 49 && y <= 56 && x >= 8 && x <= 39;
            bool body = y >= 12 && y < 49 && x >= 12 && x <= 35;
            bool baseRing = y >= 8 && y < 13 && x >= 7 && x <= 40;
            bool inner = y >= 18 && y < 43 && x >= 16 && x <= 31;
            fuseSilhouette.SetPixel(x, y, cap || body || baseRing ?
                inner ? new Color(0.72f, 0.85f, 0.89f) : new Color(0.13f, 0.20f, 0.23f) : Color.clear);
        }
        fuseSilhouette.Apply();
        labelStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter,
            fontSize = 20, fontStyle = FontStyle.Bold, normal = { textColor = Color.white } };
        smallStyle = new GUIStyle(labelStyle) { fontSize = 14, fontStyle = FontStyle.Normal };
    }

    void OnGUI()
    {
        NetworkClient network = NetworkClient.Instance;
        if (role == null || role.role != PlayerRole.Explorer || !role.IsLocalOwner ||
            network == null || !network.GameStarted) return;
        if (eyeIcon == null) CreateIcon();
        Rect icon = new Rect(30f, Screen.height - 134f, 82f, 82f);
        Color previousColor = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, 0.62f);
        GUI.DrawTexture(icon, eyeIcon);
        GUI.color = previousColor;
        GUI.Label(new Rect(30f, Screen.height - 52f, 82f, 28f), "Q", labelStyle);
        string status = used >= MaxUses ? "0 / 1" :
            UnlockRemaining(network) > 0f ? Mathf.CeilToInt(UnlockRemaining(network)) + "초" :
            (MaxUses - used) + " / 1";
        GUI.Label(new Rect(34f, Screen.height - 111f, 74f, 28f), status, smallStyle);
        if (Time.unscaledTime < feedbackUntil)
            GUI.Label(new Rect(120f, Screen.height - 82f, 360f, 28f), feedback, labelStyle);

        if (!hasReveal) return;
        PowerRestoration power = PowerRestoration.Instance;
        if (revealedFuse < 0 && power != null)
            for (int i = 0; i < 3; i++)
                if (power.IsFuseAvailable(i) &&
                    Vector3.Distance(power.Position(i) - Vector3.up * 0.35f, revealedPosition) < 0.5f)
                { revealedFuse = i; break; }
        if (revealedFuse >= 0 && (power == null || !power.IsFuseAvailable(revealedFuse)))
        { hasReveal = false; return; }
        Camera camera = network.localPlayerTransform != null ?
            network.localPlayerTransform.GetComponentInChildren<Camera>() : Camera.main;
        if (camera == null) return;
        Vector3 screen = camera.WorldToScreenPoint(revealedPosition + Vector3.up * 0.5f);
        if (screen.z <= 0f) screen = new Vector3(Screen.width - screen.x, Screen.height - screen.y, 1f);
        float px = Mathf.Clamp(screen.x, 35f, Screen.width - 35f);
        float py = Mathf.Clamp(Screen.height - screen.y, 35f, Screen.height - 35f);
        GUI.DrawTexture(new Rect(px - 19f, py - 26f, 38f, 52f), fuseSilhouette);
    }

    void OnDestroy()
    {
        if (eyeIcon != null) Destroy(eyeIcon);
        if (fuseSilhouette != null) Destroy(fuseSilhouette);
    }
}
