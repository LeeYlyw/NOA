using UnityEngine;
using UnityEngine.UI;

// Reads the same server-confirmed state used by gameplay. It never awards progress.
public class ObjectiveHUD : MonoBehaviour
{
    Canvas canvas;
    RectTransform objectivePanel;
    Text objective;
    Text clues;
    Text puzzle;
    Text power;
    Image[] powerMarks;
    Text instruction;
    Image[] clueMarks;
    Image[] roundMarks;
    Text bluePad;
    Text orangePad;
    Text teammateStatus;
    RectTransform teamPanel;
    Text[] teamRows = new Text[4];
    Text roleHint;
    GUIStyle timerStyle;
    Font font;
    bool visibilityLogged;
    InventoryUI inventoryUI;
    SlidingDoorInteraction exitDoor;
    readonly Color accent = new Color(0.32f, 0.88f, 0.81f);
    readonly Color muted = new Color(0.53f, 0.59f, 0.65f);

    void Awake()
    {
        font = Font.CreateDynamicFontFromOSFont(
            new[] { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Arial" }, 20);
        GameObject root = new GameObject("Mission HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, gameObject.scene);
        canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 20;
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1440, 810);
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform panel = Rect(root.transform, "Objective panel", 28, 28, 350, 385);
        objectivePanel = panel;
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(1, 1);
        panel.anchoredPosition = new Vector2(-28, -28);
        panel.gameObject.AddComponent<Image>().color = new Color(0.025f, 0.045f, 0.065f, 0.9f);
        panel.GetComponent<Image>().raycastTarget = false;
        Bar(panel, "Accent", 0, 0, 3, 385, accent);
        Label(panel, "임무 목록  ·  [J] 수집 기록", 20, 16, 310, 23, 14, accent);
        objective = Label(panel, "", 20, 43, 310, 54, 21, Color.white);
        instruction = Label(panel, "", 20, 99, 310, 54, 15, muted);
        power = Label(panel, "", 20, 166, 310, 25, 17, Color.white);
        powerMarks = Marks(panel, "Power", 197);
        puzzle = Label(panel, "", 20, 212, 310, 25, 17, Color.white);
        roundMarks = Marks(panel, "Round", 243);
        bluePad = Label(panel, "", 20, 254, 150, 24, 14, muted);
        orangePad = Label(panel, "", 175, 254, 155, 24, 14, muted);
        clues = Label(panel, "", 20, 217, 310, 25, 17, Color.white);
        clueMarks = Marks(panel, "Clue", 248, 3);
        teammateStatus = Label(panel, "", 20, 273, 310, 70, 14, Color.white);
        roleHint = Label(panel, "", 20, 345, 310, 36, 14, muted);
        teamPanel = Rect(root.transform, "Teammate status panel", 20, 158, 206, 154);
        teamPanel.anchorMin = teamPanel.anchorMax = teamPanel.pivot = new Vector2(0, 1);
        teamPanel.anchoredPosition = new Vector2(20, -158);
        Image teamBackground = teamPanel.gameObject.AddComponent<Image>();
        teamBackground.color = new Color(0.025f, 0.045f, 0.065f, 0.9f);
        teamBackground.raycastTarget = false;
        Label(teamPanel, "동료 상태", 10, 8, 186, 22, 15, accent);
        for (int i = 0; i < teamRows.Length; i++)
            teamRows[i] = Label(teamPanel, "", 10, 31 + i * 39, 186, 38, 13, Color.white);
        canvas.enabled = false;
        Debug.Log("[ObjectiveHUD] Created mission panel; timer renders independently.");
    }

    void Update()
    {
        ClueManager manager = GetComponent<ClueManager>();
        NetworkClient network = NetworkClient.Instance;
        bool playing = manager != null && network != null &&
            (network.offlineMode || network.GameStarted);
        canvas.enabled = playing && !manager.IsEnding;
        if (!canvas.enabled) return;
        if (!visibilityLogged)
        {
            visibilityLogged = true;
            Debug.Log("[ObjectiveHUD] Visible; offline=" + network.offlineMode +
                ", gameStarted=" + network.GameStarted + ", initialSeconds=" + network.SecondsLeft);
        }
        if (inventoryUI == null) inventoryUI = FindFirstObjectByType<InventoryUI>();
        RefreshInventoryVisibility(inventoryUI != null && inventoryUI.IsOpen);
        UpdateTeamPanel(network);

        int count = Mathf.Clamp(manager.clueCount, 0, manager.needClueCount);
        PowerRestoration restoration = PowerRestoration.Instance;
        int powerCount = restoration != null ? restoration.RepairedCount : 3;
        int heldFuses = restoration != null ? restoration.LocalHeldFuses : 0;
        power.text = restoration == null ? "1 · 전력실 차단기    확인 중" :
            $"1 · 전력실 차단기 수리   {powerCount}/3";
        clues.text = "2 · 단서 모으기    " + count + " / " + manager.needClueCount;
        puzzle.gameObject.SetActive(false);
        bluePad.gameObject.SetActive(false);
        orangePad.gameObject.SetActive(false);
        foreach (Image mark in roundMarks) mark.gameObject.SetActive(false);
        for (int i = 0; i < powerMarks.Length; i++)
            powerMarks[i].color = i < powerCount ? accent : new Color(0.17f, 0.22f, 0.27f);
        for (int i = 0; i < clueMarks.Length; i++)
            clueMarks[i].color = i < count ? accent : new Color(0.17f, 0.22f, 0.27f);
        if (count >= manager.needClueCount)
        {
            objective.text = "단서 완료 · 탈출문으로";
            if (exitDoor == null) exitDoor = FindFirstObjectByType<SlidingDoorInteraction>();
            instruction.text = exitDoor != null && exitDoor.IsOpen
                ? "전원이 문 안으로 들어가 탈출문을 닫으세요."
                : "탈출문을 열고 전원이 문 안으로 들어가세요.";
        }
        else
        {
            objective.text = "전력실 3곳의 단서를 찾으세요";
            instruction.text = heldFuses > 0 ? "문 앞 차단기를 수리하고\n방 안 단서를 챙기세요." :
                "퓨즈를 찾아 문 앞 차단기를 수리하세요.";
        }
        UpdateTeamStatus(network);
    }

    void OnGUI()
    {
        NetworkClient network = NetworkClient.Instance;
        ClueManager manager = GetComponent<ClueManager>();
        if (network == null || manager == null || manager.IsEnding ||
            (!network.offlineMode && !network.GameStarted)) return;

        int secondsLeft = network.offlineMode ? manager.OfflineSecondsLeft :
            network.SecondsLeft < 0 ? 600 : network.DisplaySecondsLeft;
        if (timerStyle == null)
        {
            timerStyle = new GUIStyle(GUI.skin.label)
            {
                font = font,
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
        }
        timerStyle.normal.textColor = secondsLeft <= 60 ?
            new Color(1f, 0.45f, 0.38f) : Color.white;
        Rect timerRect = new Rect((Screen.width - 174f) * 0.5f, 12f, 174f, 54f);
        Color previousColor = GUI.color;
        GUI.color = new Color(0.025f, 0.045f, 0.065f, 0.9f);
        GUI.DrawTexture(timerRect, Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUI.Label(timerRect, "남은 시간  " + (secondsLeft / 60).ToString("00") + ":" +
            (secondsLeft % 60).ToString("00"), timerStyle);
        GUI.color = previousColor;
    }

    public void RefreshInventoryVisibility(bool isOpen)
    {
        if (objectivePanel == null || canvas == null) return;
        bool show = isOpen && (ClueManager.instance == null || !ClueManager.instance.JournalOpen);
        if (objectivePanel.gameObject.activeSelf == show) return;
        objectivePanel.gameObject.SetActive(show);
        RedrawCanvas();
    }

    void RedrawCanvas()
    {
        if (canvas == null || !canvas.enabled) return;
        canvas.enabled = false;
        canvas.enabled = true;
        Canvas.ForceUpdateCanvases();
    }

    void UpdateTeamStatus(NetworkClient network)
    {
        if (network.offlineMode)
            teammateStatus.text = "오프라인 테스트";
        else
        {
            System.Text.StringBuilder team = new System.Text.StringBuilder();
            for (int id = 1; id <= network.PlayerCount; id++)
            {
                if (id == network.playerId) continue;
                GameObject teammate = network.GetPlayerObject(id);
                PlayerController controller = teammate != null ? teammate.GetComponent<PlayerController>() : null;
                if (team.Length > 0) team.Append('\n');
                team.Append("동료 ").Append(id).Append(" · ");
                team.Append(controller == null ? "연결 대기" :
                    controller.IsDeadState ? "쓰러짐" :
                    controller.CurrentHp + " / " + controller.maxHealth + " HP");
            }
            teammateStatus.text = team.ToString();
        }
        teammateStatus.color = Color.white;

        PlayerRole role = network.GetRole(network.playerId);
        switch (role)
        {
            case PlayerRole.Detector: roleHint.text = "감지자 · 단서를 소리로 탐지"; break;
            case PlayerRole.Explorer: roleHint.text = "탐색자 · 단서를 눈으로 확인"; break;
            case PlayerRole.Healer:
                HealerSkill healer = network.localPlayerTransform != null
                    ? network.localPlayerTransform.GetComponent<HealerSkill>() : null;
                roleHint.text = healer != null && healer.RemainingCooldown > 0f
                    ? "치유자 · E 회복 " + healer.RemainingCooldown.ToString("F0") + "초 후"
                    : "치유자 · E 회복 (5m)";
                break;
            case PlayerRole.Runner: roleHint.text = "러너 · 빠른 이동과 높은 지구력"; break;
        }
    }

    void UpdateTeamPanel(NetworkClient network)
    {
        teamPanel.gameObject.SetActive(!network.offlineMode);
        if (network.offlineMode) return;
        int row = 0;
        for (int id = 1; id <= network.PlayerCount && row < teamRows.Length; id++)
        {
            if (id == network.playerId) continue;
            GameObject teammate = network.GetPlayerObject(id);
            PlayerController controller = teammate != null ? teammate.GetComponent<PlayerController>() : null;
            Text label = teamRows[row++];
            if (teammate == null || !teammate.activeInHierarchy || controller == null)
            {
                label.text = "동료 " + id + " · 연결 대기";
                label.color = muted;
                continue;
            }
            float distance = network.localPlayerTransform != null
                ? Vector3.Distance(network.localPlayerTransform.position, teammate.transform.position)
                : float.PositiveInfinity;
            string range = distance < 10f ? "10m 이내" : distance < 25f ? "25m 이내" :
                distance < 50f ? "50m 이내" : "50m 밖";
            bool knownStamina = network.TryGetTeammateStamina(id, out float stamina);
            string staminaText = knownStamina
                ? Mathf.RoundToInt(stamina) + "/" + Mathf.RoundToInt(controller.maxStamina)
                : "확인 중";
            label.text = "동료 " + id + " · " + range +
                (controller.IsDeadState ? " · 쓰러짐" : "") + "\nHP " +
                controller.CurrentHp + "/" + controller.maxHealth + "   ST " + staminaText;
            label.color = controller.IsDeadState ? new Color(1f, 0.48f, 0.43f) : Color.white;
        }
        for (; row < teamRows.Length; row++) teamRows[row].text = "";
    }

    Image[] Marks(Transform parent, string name, float y, int count = 3)
    {
        Image[] result = new Image[count];
        for (int i = 0; i < count; i++) result[i] = Bar(parent, name + i, 20 + i * (310f / count), y, 310f / count - 7f, 5, muted);
        return result;
    }

    static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
    {
        RectTransform rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(w, h);
        return rect;
    }

    static Image Bar(Transform parent, string name, float x, float y, float w, float h, Color color)
    {
        Image image = Rect(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    Text Label(Transform parent, string value, float x, float y, float w, float h, int size, Color color)
    {
        Text label = Rect(parent, "Label", x, y, w, h).gameObject.AddComponent<Text>();
        label.font = font;
        label.fontSize = size;
        label.color = color;
        label.text = value;
        label.raycastTarget = false;
        label.supportRichText = false;
        return label;
    }

    void OnDestroy()
    {
        if (canvas != null) Destroy(canvas.gameObject);
        if (font != null) Destroy(font);
    }
}
