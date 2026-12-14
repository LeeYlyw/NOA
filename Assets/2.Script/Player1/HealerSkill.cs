using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class HealerSkill : MonoBehaviour
{
    [Header("Skill Settings")]
    public float healRadius = 5f;
    public int healAmount = 30;
    public float skillCooldown = 60f;

    private float currentCooldown;
    private bool awaitingServerResult;
    private float requestTimeout;
    private string feedback;
    private float feedbackUntil;
    public float RemainingCooldown => currentCooldown;
    private PlayerRoleSetup roleSetup;
    private PlayerController playerController;
    private GameObject skillHud;
    private Image cooldownMask;
    private Text cooldownText;
    private Texture2D iconTexture;
    private Sprite iconSprite;
    private Font hudFont;

    void Awake()
    {
        roleSetup = GetComponent<PlayerRoleSetup>();
        playerController = GetComponent<PlayerController>();
        skillCooldown = 60f;
    }

    void Update()
    {
        NetworkClient network = NetworkClient.Instance;
        bool showHud = roleSetup != null && roleSetup.role == PlayerRole.Healer &&
            roleSetup.IsLocalOwner && network != null && network.GameStarted;
        if (showHud && skillHud == null) CreateSkillHud();
        if (skillHud != null)
        {
            skillHud.SetActive(showHud);
            if (showHud) RefreshSkillHud();
        }
        if (awaitingServerResult && Time.unscaledTime >= requestTimeout)
            awaitingServerResult = false;

        if (roleSetup == null || roleSetup.role != PlayerRole.Healer ||
            !roleSetup.IsLocalOwner || playerController == null || playerController.IsDeadState)
            return;

        if (currentCooldown > 0f)
        {
            currentCooldown = Mathf.Max(0f, currentCooldown - Time.deltaTime);
            return;
        }

        if (!awaitingServerResult && Input.GetKeyDown(KeyCode.Q))
            UseHealSkill();
    }

    void UseHealSkill()
    {
        if (healRadius <= 0f || healAmount <= 0)
            return;

        NetworkClient networkClient = NetworkClient.Instance;
        bool teammateNearby = false;
        if (networkClient != null)
            for (int id = 1; id <= networkClient.PlayerCount; id++)
            {
                if (id == networkClient.playerId) continue;
                GameObject teammate = networkClient.GetPlayerObject(id);
                PlayerController other = teammate != null ? teammate.GetComponent<PlayerController>() : null;
                if (other != null && !other.IsDeadState &&
                    Vector3.Distance(transform.position, teammate.transform.position) <= healRadius)
                { teammateNearby = true; break; }
            }
        if (!teammateNearby)
        {
            ShowFeedback("주위에 플레이어가 없습니다");
            return;
        }
        if (networkClient != null && !networkClient.offlineMode)
        {
            if (networkClient.SendPlayerHealRequest())
            {
                awaitingServerResult = true;
                requestTimeout = Time.unscaledTime + 3f;
            }
            return;
        }

        HashSet<PlayerController> targets = new HashSet<PlayerController>();
        bool healedAnyone = false;

        foreach (Collider hit in Physics.OverlapSphere(transform.position, healRadius))
        {
            PlayerController target = hit.GetComponentInParent<PlayerController>();
            if (target == null || target == playerController || target.IsDeadState)
                continue;
            targets.Add(target);
        }

        foreach (PlayerController target in targets)
        {
            if (target.IsDeadState) continue;
            int previousHp = target.CurrentHp;
            target.SetHp(previousHp + healAmount);
            healedAnyone |= target.CurrentHp > previousHp;
        }

        if (healedAnyone)
        {
            currentCooldown = skillCooldown;
            GamePresentation.Ensure().PlaySkillSound("skillHeal");
        }
        else ShowFeedback("회복할 플레이어가 없습니다");
    }

    public void RestoreCooldown(float seconds)
    {
        awaitingServerResult = false;
        currentCooldown = Mathf.Max(0f, seconds);
    }

    public void OnServerHealResult(bool accepted)
    {
        awaitingServerResult = false;
        if (accepted)
        {
            currentCooldown = skillCooldown;
            GamePresentation.Ensure().PlaySkillSound("skillHeal");
        }
        else ShowFeedback("회복할 플레이어가 없습니다");
    }

    void ShowFeedback(string message)
    {
        feedback = message;
        feedbackUntil = Time.time + 2f;
    }

    void OnGUI()
    {
        if (roleSetup == null || !roleSetup.IsLocalOwner || roleSetup.role != PlayerRole.Healer ||
            Time.time >= feedbackUntil) return;
        GUI.Label(new Rect(120, Screen.height - 82, 340, 28), feedback);
    }

    void CreateSkillHud()
    {
        const int size = 128;
        iconTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = x + 0.5f - 64f;
            float dy = y + 0.5f - 64f;
            float cornerX = Mathf.Max(Mathf.Abs(dx) - 53f, 0f);
            float cornerY = Mathf.Max(Mathf.Abs(dy) - 53f, 0f);
            float alpha = Mathf.Clamp01(11f - Mathf.Sqrt(cornerX * cornerX + cornerY * cornerY));
            bool cross = (Mathf.Abs(dx) <= 10f && Mathf.Abs(dy) <= 43f) ||
                         (Mathf.Abs(dy) <= 10f && Mathf.Abs(dx) <= 43f);
            Color pixel = cross ? new Color(0.16f, 0.18f, 0.19f) : new Color(0.91f, 0.91f, 0.91f);
            pixel.a = alpha;
            iconTexture.SetPixel(x, y, pixel);
        }
        iconTexture.Apply();
        iconSprite = Sprite.Create(iconTexture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        hudFont = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Arial" }, 22);

        skillHud = new GameObject("Healer skill HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        Canvas canvas = skillHud.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 40;
        CanvasScaler scaler = skillHud.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        RectTransform slot = new GameObject("Q Heal", typeof(RectTransform)).GetComponent<RectTransform>();
        slot.SetParent(skillHud.transform, false);
        slot.anchorMin = slot.anchorMax = Vector2.zero;
        slot.pivot = Vector2.zero;
        slot.anchoredPosition = new Vector2(30f, 52f);
        slot.sizeDelta = new Vector2(82f, 82f);

        Image icon = new GameObject("Heal icon", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        icon.transform.SetParent(slot, false);
        icon.rectTransform.anchorMin = Vector2.zero;
        icon.rectTransform.anchorMax = Vector2.one;
        icon.rectTransform.offsetMin = icon.rectTransform.offsetMax = Vector2.zero;
        icon.sprite = iconSprite;
        icon.raycastTarget = false;

        cooldownMask = new GameObject("Clockwise cooldown", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        cooldownMask.transform.SetParent(slot, false);
        cooldownMask.rectTransform.anchorMin = Vector2.zero;
        cooldownMask.rectTransform.anchorMax = Vector2.one;
        cooldownMask.rectTransform.offsetMin = cooldownMask.rectTransform.offsetMax = Vector2.zero;
        cooldownMask.sprite = iconSprite;
        cooldownMask.color = new Color(0.08f, 0.08f, 0.08f, 0.78f);
        cooldownMask.type = Image.Type.Filled;
        cooldownMask.fillMethod = Image.FillMethod.Radial360;
        cooldownMask.fillOrigin = (int)Image.Origin360.Top;
        cooldownMask.fillClockwise = false;
        cooldownMask.raycastTarget = false;

        Text key = CreateText(slot, "Q", 22);
        key.rectTransform.anchorMin = key.rectTransform.anchorMax = new Vector2(0.5f, 0f);
        key.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        key.rectTransform.anchoredPosition = new Vector2(0f, -17f);
        key.rectTransform.sizeDelta = new Vector2(82f, 28f);
        key.gameObject.AddComponent<Outline>().effectColor = Color.black;
        cooldownText = CreateText(slot, "", 20);
        cooldownText.rectTransform.anchorMin = Vector2.zero;
        cooldownText.rectTransform.anchorMax = Vector2.one;
        cooldownText.rectTransform.offsetMin = cooldownText.rectTransform.offsetMax = Vector2.zero;
    }

    Text CreateText(RectTransform parent, string value, int size)
    {
        Text text = new GameObject("Skill text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        text.transform.SetParent(parent, false);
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
        cooldownMask.fillAmount = Mathf.Clamp01(currentCooldown / skillCooldown);
        cooldownText.text = currentCooldown > 0f ? Mathf.CeilToInt(currentCooldown).ToString() : "";
    }

    void OnDestroy()
    {
        if (skillHud != null) Destroy(skillHud);
        if (iconSprite != null) Destroy(iconSprite);
        if (iconTexture != null) Destroy(iconTexture);
        if (hudFont != null) Destroy(hudFont);
    }
}
