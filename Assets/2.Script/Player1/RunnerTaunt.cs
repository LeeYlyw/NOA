using UnityEngine;
using UnityEngine.UI;

// The server owns multiplayer target priority; this component only sends Q and displays its result.
public class RunnerTaunt : MonoBehaviour
{
    const float Range = 12f;
    const float Duration = 5f;
    const float Cooldown = 20f;
    PlayerRoleSetup role;
    PlayerController controller;
    float activeUntil;
    float readyAt;
    float pendingUntil;
    string feedback;
    float feedbackUntil;
    GameObject skillHud;
    Image cooldownMask;
    Image frame;
    Text cooldownText;
    Texture2D iconTexture;
    Sprite iconSprite;
    Font hudFont;

    public bool IsActive => Time.time < activeUntil && role != null && role.role == PlayerRole.Runner &&
                            controller != null && !controller.IsDeadState;

    void Awake()
    {
        role = GetComponent<PlayerRoleSetup>();
        controller = GetComponent<PlayerController>();
    }

    void Update()
    {
        NetworkClient network = NetworkClient.Instance;
        bool showHud = role != null && role.role == PlayerRole.Runner && role.IsLocalOwner &&
            network != null && network.GameStarted;
        if (showHud && skillHud == null) CreateSkillHud();
        if (skillHud != null)
        {
            skillHud.SetActive(showHud);
            if (showHud) RefreshSkillHud();
        }
        if (role == null || role.role != PlayerRole.Runner || !role.IsLocalOwner ||
            controller == null || controller.IsDeadState || network == null || !network.GameStarted ||
            (ClueManager.instance != null && ClueManager.instance.IsEnding) ||
            !Input.GetKeyDown(KeyCode.Q) || Time.time < readyAt || Time.time < pendingUntil) return;

        if (network.offlineMode)
        {
            bool nearby = false;
            foreach (MonsterNetworkSetup monster in FindObjectsByType<MonsterNetworkSetup>(FindObjectsSortMode.None))
            {
                if (monster == null || Vector3.Distance(monster.transform.position, transform.position) > Range) continue;
                nearby = true;
                break;
            }
            if (!nearby) { Show("근처에 도발할 몬스터가 없습니다"); return; }
            activeUntil = Time.time + Duration;
            readyAt = Time.time + Cooldown;
            GamePresentation.Ensure().PlaySkillSound("skillTaunt");
            Show("도발! 몬스터의 주의를 끌었습니다");
        }
        else if (network.SendRunnerTauntRequest()) pendingUntil = Time.time + 3f;
    }

    public void ApplyServerResult(int result, float cooldown, float duration)
    {
        pendingUntil = 0f;
        readyAt = Time.time + Mathf.Max(0f, cooldown);
        activeUntil = Time.time + Mathf.Max(0f, duration);
        if (result == 1) GamePresentation.Ensure().PlaySkillSound("skillTaunt");
        if (result != 2)
            Show(result == 1 ? "도발! 몬스터의 주의를 끌었습니다" :
                "도발할 몬스터가 없거나 사용할 수 없습니다");
    }

    void Show(string message)
    {
        feedback = message;
        feedbackUntil = Time.time + 2f;
    }

    void OnGUI()
    {
        if (role == null || !role.IsLocalOwner || role.role != PlayerRole.Runner ||
            NetworkClient.Instance == null || !NetworkClient.Instance.GameStarted) return;
        if (Time.time < feedbackUntil) GUI.Label(new Rect(120, Screen.height - 82, 340, 28), feedback);
    }

    void CreateSkillHud()
    {
        const int size = 128;
        iconTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        iconTexture.filterMode = FilterMode.Bilinear;
        Color line = new Color(0.87f, 0.89f, 0.91f, 0.9f);
        Color center = new Color(0.65f, 0.68f, 0.71f, 0.9f);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = x + 0.5f - size * 0.5f;
            float dy = y + 0.5f - size * 0.5f;
            float radius = Mathf.Sqrt(dx * dx + dy * dy);
            bool outerRing = Mathf.Abs(radius - 43f) <= 4f;
            bool cross = (Mathf.Abs(dx) <= 4f && Mathf.Abs(dy) <= 60f) ||
                         (Mathf.Abs(dy) <= 4f && Mathf.Abs(dx) <= 60f);
            bool middleRing = radius <= 24f;
            iconTexture.SetPixel(x, y, radius <= 16f ? center : outerRing || cross || middleRing ? line : Color.clear);
        }
        iconTexture.Apply();
        iconSprite = Sprite.Create(iconTexture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        hudFont = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Arial" }, 20);

        skillHud = new GameObject("Runner taunt HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        Canvas canvas = skillHud.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 40;
        CanvasScaler scaler = skillHud.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        RectTransform slot = new GameObject("Q Taunt", typeof(RectTransform)).GetComponent<RectTransform>();
        slot.SetParent(skillHud.transform, false);
        slot.anchorMin = slot.anchorMax = Vector2.zero;
        slot.pivot = Vector2.zero;
        slot.anchoredPosition = new Vector2(30f, 52f);
        slot.sizeDelta = new Vector2(82f, 82f);

        frame = MakeImage(slot, "Skill icon", Color.white);
        cooldownMask = MakeImage(slot, "Clockwise cooldown", new Color(0.08f, 0.08f, 0.08f, 0.78f));
        cooldownMask.type = Image.Type.Filled;
        cooldownMask.fillMethod = Image.FillMethod.Radial360;
        cooldownMask.fillOrigin = (int)Image.Origin360.Top;
        // As the dark sector shrinks, the revealed portion advances clockwise from the top.
        cooldownMask.fillClockwise = false;

        Text key = MakeText(slot, "Q", 22, Vector2.zero);
        key.rectTransform.anchorMin = key.rectTransform.anchorMax = new Vector2(0.5f, 0f);
        key.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        key.rectTransform.anchoredPosition = new Vector2(0f, -17f);
        key.rectTransform.sizeDelta = new Vector2(82f, 28f);
        key.color = Color.white;
        Outline keyOutline = key.gameObject.AddComponent<Outline>();
        keyOutline.effectColor = new Color(0.02f, 0.02f, 0.02f, 0.95f);
        keyOutline.effectDistance = new Vector2(1f, -1f);
        key.raycastTarget = false;
        cooldownText = MakeText(slot, "", 20, new Vector2(0f, 10f));
        cooldownText.gameObject.AddComponent<Outline>().effectColor = Color.black;
    }

    Image MakeImage(RectTransform parent, string name, Color color)
    {
        Image image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.rectTransform.anchorMin = Vector2.zero;
        image.rectTransform.anchorMax = Vector2.one;
        image.rectTransform.offsetMin = Vector2.zero;
        image.rectTransform.offsetMax = Vector2.zero;
        image.sprite = iconSprite;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    Text MakeText(RectTransform parent, string value, int size, Vector2 offset)
    {
        Text text = new GameObject("Skill text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        text.transform.SetParent(parent, false);
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = offset;
        text.rectTransform.offsetMax = offset;
        text.font = hudFont;
        text.fontSize = size;
        text.fontStyle = FontStyle.Bold;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = Color.white;
        text.raycastTarget = false;
        text.text = value;
        return text;
    }

    void RefreshSkillHud()
    {
        float remaining = Mathf.Max(0f, readyAt - Time.time);
        cooldownMask.fillAmount = Mathf.Clamp01(remaining / Cooldown);
        cooldownText.text = remaining > 0f ? Mathf.CeilToInt(remaining).ToString() : "";
        frame.color = IsActive ? new Color(0.80f, 0.80f, 0.80f) : Color.white;
    }

    void OnDestroy()
    {
        if (skillHud != null) Destroy(skillHud);
        if (iconSprite != null) Destroy(iconSprite);
        if (iconTexture != null) Destroy(iconTexture);
        if (hudFont != null) Destroy(hudFont);
    }
}
