using UnityEngine;
using UnityEngine.UI;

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
    Texture2D maskTexture;
    Sprite eyeSprite;
    Sprite maskSprite;
    Font hudFont;
    GameObject skillHud;
    Image cooldownMask;
    Image skillIcon;
    Text cooldownText;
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
        bool showHud = role != null && role.role == PlayerRole.Explorer && role.IsLocalOwner &&
            network != null && network.GameStarted;
        if (showHud && skillHud == null) CreateSkillHud();
        if (skillHud != null)
        {
            skillHud.SetActive(showHud);
            if (showHud) RefreshSkillHud(network);
        }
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
        GamePresentation.Ensure().PlaySkillSound("skillVision");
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
            if (result == 1)
            {
                GamePresentation.Ensure().PlaySkillSound("skillVision");
                Show("가장 가까운 퓨즈를 찾았습니다");
            }
        }
        else Show(wait > 0f ? "퓨즈 탐지까지 " + Mathf.CeilToInt(wait) + "초" :
            result == 2 ? "남은 퓨즈가 없습니다" : "지금은 사용할 수 없습니다");
    }

    void Show(string message) { feedback = message; feedbackUntil = Time.unscaledTime + 2f; }

    void CreateIcon()
    {
        eyeIcon = new Texture2D(96, 96, TextureFormat.RGBA32, false);
        eyeIcon.filterMode = FilterMode.Bilinear;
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
                inner ? new Color(1f, 0.32f, 0.28f) : new Color(0.82f, 0.08f, 0.07f) : Color.clear);
        }
        fuseSilhouette.Apply();
    }

    void CreateSkillHud()
    {
        if (eyeIcon == null) CreateIcon();
        maskTexture = new Texture2D(96, 96, TextureFormat.RGBA32, false);
        maskTexture.filterMode = FilterMode.Bilinear;
        for (int y = 0; y < 96; y++)
        for (int x = 0; x < 96; x++)
        {
            float dx = x + 0.5f - 48f, dy = y + 0.5f - 48f;
            float radius = Mathf.Sqrt(dx * dx + dy * dy);
            maskTexture.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(46f - radius)));
        }
        maskTexture.Apply();
        eyeSprite = Sprite.Create(eyeIcon, new Rect(0f, 0f, 96f, 96f), new Vector2(0.5f, 0.5f));
        maskSprite = Sprite.Create(maskTexture, new Rect(0f, 0f, 96f, 96f), new Vector2(0.5f, 0.5f));
        hudFont = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Arial" }, 20);

        skillHud = new GameObject("Explorer fuse vision HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        Canvas canvas = skillHud.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 40;
        CanvasScaler scaler = skillHud.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);

        RectTransform slot = new GameObject("Q Fuse vision", typeof(RectTransform)).GetComponent<RectTransform>();
        slot.SetParent(skillHud.transform, false);
        slot.anchorMin = slot.anchorMax = Vector2.zero;
        slot.pivot = Vector2.zero;
        slot.anchoredPosition = new Vector2(30f, 52f);
        slot.sizeDelta = new Vector2(82f, 82f);

        skillIcon = CreateImage(slot, "Eye icon", eyeSprite, new Color(1f, 1f, 1f, 0.62f));
        cooldownMask = CreateImage(slot, "Clockwise cooldown", maskSprite, new Color(0.08f, 0.08f, 0.08f, 0.78f));
        cooldownMask.type = Image.Type.Filled;
        cooldownMask.fillMethod = Image.FillMethod.Radial360;
        cooldownMask.fillOrigin = (int)Image.Origin360.Top;
        cooldownMask.fillClockwise = false;

        Text key = CreateText(slot, "Q", 22);
        key.rectTransform.anchorMin = key.rectTransform.anchorMax = new Vector2(0.5f, 0f);
        key.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        key.rectTransform.anchoredPosition = new Vector2(0f, -17f);
        key.rectTransform.sizeDelta = new Vector2(82f, 28f);
        key.fontStyle = FontStyle.Bold;
        key.gameObject.AddComponent<Outline>().effectColor = Color.black;

        cooldownText = CreateText(slot, "", 18);
        cooldownText.rectTransform.anchorMin = Vector2.zero;
        cooldownText.rectTransform.anchorMax = Vector2.one;
        cooldownText.rectTransform.offsetMin = cooldownText.rectTransform.offsetMax = Vector2.zero;
    }

    Image CreateImage(RectTransform parent, string name, Sprite sprite, Color color)
    {
        Image result = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        result.transform.SetParent(parent, false);
        result.rectTransform.anchorMin = Vector2.zero;
        result.rectTransform.anchorMax = Vector2.one;
        result.rectTransform.offsetMin = result.rectTransform.offsetMax = Vector2.zero;
        result.sprite = sprite;
        result.color = color;
        result.raycastTarget = false;
        return result;
    }

    Text CreateText(RectTransform parent, string value, int size)
    {
        Text result = new GameObject("Skill text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        result.transform.SetParent(parent, false);
        result.font = hudFont;
        result.fontSize = size;
        result.alignment = TextAnchor.MiddleCenter;
        result.color = Color.white;
        result.raycastTarget = false;
        result.text = value;
        return result;
    }

    void RefreshSkillHud(NetworkClient network)
    {
        float remaining = UnlockRemaining(network);
        cooldownMask.fillAmount = used >= MaxUses ? 1f : Mathf.Clamp01(remaining / UnlockSeconds);
        cooldownText.text = used >= MaxUses ? "0" : remaining > 0f ? Mathf.CeilToInt(remaining).ToString() : "";
        skillIcon.color = used >= MaxUses ? new Color(0.65f, 0.65f, 0.65f, 0.45f) :
            new Color(1f, 1f, 1f, 0.62f);
    }

    void OnGUI()
    {
        NetworkClient network = NetworkClient.Instance;
        if (role == null || role.role != PlayerRole.Explorer || !role.IsLocalOwner ||
            network == null || !network.GameStarted) return;
        if (labelStyle == null)
            labelStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter,
                fontSize = 20, fontStyle = FontStyle.Bold, normal = { textColor = Color.white } };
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
        if (skillHud != null) Destroy(skillHud);
        if (eyeSprite != null) Destroy(eyeSprite);
        if (maskSprite != null) Destroy(maskSprite);
        if (maskTexture != null) Destroy(maskTexture);
        if (hudFont != null) Destroy(hudFont);
        if (eyeIcon != null) Destroy(eyeIcon);
        if (fuseSilhouette != null) Destroy(fuseSilhouette);
    }
}
