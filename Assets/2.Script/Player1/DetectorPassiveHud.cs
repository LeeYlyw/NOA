using UnityEngine;
using UnityEngine.UI;

// Display only: clue detection continues to run in ClueDetector without an input key.
public class DetectorPassiveHud : MonoBehaviour
{
    PlayerRoleSetup role;
    GameObject hud;
    Texture2D iconTexture;
    Sprite iconSprite;
    Font hudFont;
    bool iconLoadFailed;

    void Awake() { role = GetComponent<PlayerRoleSetup>(); }

    void Update()
    {
        NetworkClient network = NetworkClient.Instance;
        bool show = role != null && role.IsDetector && role.IsLocalOwner &&
            network != null && network.GameStarted;
        if (show && hud == null && !iconLoadFailed) CreateHud();
        if (hud != null) hud.SetActive(show);
    }

    void CreateHud()
    {
        Texture2D source = Resources.Load<Texture2D>("DetectorPulse");
        if (source == null)
        {
            iconLoadFailed = true;
            Debug.LogError("Detector pulse icon is missing from Resources.");
            return;
        }

        Color32[] pixels = source.GetPixels32();
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = new Color32(225, 228, 232, pixels[i].a);
        iconTexture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
        iconTexture.filterMode = FilterMode.Bilinear;
        iconTexture.SetPixels32(pixels);
        iconTexture.Apply(false, true);
        iconSprite = Sprite.Create(iconTexture,
            new Rect(0f, 0f, iconTexture.width, iconTexture.height), new Vector2(0.5f, 0.5f));
        hudFont = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Arial" }, 24);

        hud = new GameObject("Detector passive HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        Canvas canvas = hud.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 40;
        CanvasScaler scaler = hud.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);

        RectTransform slot = new GameObject("Passive detection", typeof(RectTransform)).GetComponent<RectTransform>();
        slot.SetParent(hud.transform, false);
        slot.anchorMin = slot.anchorMax = Vector2.zero;
        slot.pivot = Vector2.zero;
        slot.anchoredPosition = new Vector2(30f, 52f);
        slot.sizeDelta = new Vector2(82f, 82f);

        Image icon = new GameObject("Pulse icon", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        icon.transform.SetParent(slot, false);
        icon.rectTransform.anchorMin = Vector2.zero;
        icon.rectTransform.anchorMax = Vector2.one;
        icon.rectTransform.offsetMin = icon.rectTransform.offsetMax = Vector2.zero;
        icon.sprite = iconSprite;
        icon.color = new Color(1f, 1f, 1f, 0.7f);
        icon.raycastTarget = false;

        Text passiveMark = new GameObject("Passive symbol", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        passiveMark.transform.SetParent(slot, false);
        passiveMark.rectTransform.anchorMin = passiveMark.rectTransform.anchorMax = new Vector2(0.5f, 0f);
        passiveMark.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        passiveMark.rectTransform.anchoredPosition = new Vector2(0f, -17f);
        passiveMark.rectTransform.sizeDelta = new Vector2(82f, 28f);
        passiveMark.font = hudFont;
        passiveMark.fontSize = 24;
        passiveMark.fontStyle = FontStyle.Bold;
        passiveMark.alignment = TextAnchor.MiddleCenter;
        passiveMark.color = Color.white;
        passiveMark.text = "∞";
        passiveMark.raycastTarget = false;
        passiveMark.gameObject.AddComponent<Outline>().effectColor = Color.black;
    }

    void OnDisable() { if (hud != null) hud.SetActive(false); }

    void OnDestroy()
    {
        if (hud != null) Destroy(hud);
        if (iconSprite != null) Destroy(iconSprite);
        if (iconTexture != null) Destroy(iconTexture);
        if (hudFont != null) Destroy(hudFont);
    }
}
