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
    Text roleHint;
    GUIStyle timerStyle;
    Font font;
    bool visibilityLogged;
    InventoryUI inventoryUI;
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

        RectTransform panel = Rect(root.transform, "Objective panel", 28, 28, 350, 454);
        objectivePanel = panel;
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(1, 1);
        panel.anchoredPosition = new Vector2(-28, -28);
        panel.gameObject.AddComponent<Image>().color = new Color(0.025f, 0.045f, 0.065f, 0.9f);
        panel.GetComponent<Image>().raycastTarget = false;
        Bar(panel, "Accent", 0, 0, 3, 454, accent);
        Label(panel, "임무 목록  ·  [J] 수집 기록", 20, 16, 310, 23, 14, accent);
        objective = Label(panel, "", 20, 43, 310, 54, 21, Color.white);
        instruction = Label(panel, "", 20, 99, 310, 54, 15, muted);
        power = Label(panel, "", 20, 166, 310, 25, 17, Color.white);
        powerMarks = Marks(panel, "Power", 197);
        puzzle = Label(panel, "", 20, 212, 310, 25, 17, Color.white);
        roundMarks = Marks(panel, "Round", 243);
        bluePad = Label(panel, "", 20, 254, 150, 24, 14, muted);
        orangePad = Label(panel, "", 175, 254, 155, 24, 14, muted);
        clues = Label(panel, "", 20, 289, 310, 25, 17, Color.white);
        clueMarks = Marks(panel, "Clue", 320, 4);
        teammateStatus = Label(panel, "", 20, 338, 310, 70, 14, Color.white);
        roleHint = Label(panel, "", 20, 414, 310, 36, 14, muted);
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

        CoopShapePuzzle lockPuzzle = CoopShapePuzzle.Instance;
        int count = Mathf.Clamp(manager.clueCount, 0, manager.needClueCount);
        bool solved = lockPuzzle != null && lockPuzzle.IsSolved;
        PowerRestoration restoration = PowerRestoration.Instance;
        bool powered = restoration == null || restoration.IsComplete;
        int powerCount = restoration != null ? restoration.RepairedCount : 3;
        int heldFuses = restoration != null ? restoration.LocalHeldFuses : 0;
        power.text = restoration == null ? "1 · 전력실 차단기    확인 중" :
            $"1 · 전력실 차단기 수리   {powerCount}/3";
        int completed = lockPuzzle == null ? 0 : lockPuzzle.CompletedRounds;
        int rounds = lockPuzzle == null ? 3 : lockPuzzle.TotalRounds;
        clues.text = "3 · 단서 모으기    " + count + " / " + manager.needClueCount;
        puzzle.text = solved ? "2 · 협동 퀴즈    완료" : "2 · 협동 퀴즈    " + completed + " / " + rounds;
        for (int i = 0; i < 3; i++)
        {
            roundMarks[i].color = i < completed ? accent : new Color(0.17f, 0.22f, 0.27f);
            powerMarks[i].color = i < powerCount ? accent : new Color(0.17f, 0.22f, 0.27f);
        }
        for (int i = 0; i < clueMarks.Length; i++)
            clueMarks[i].color = i < count ? accent : new Color(0.17f, 0.22f, 0.27f);
        bool blue = lockPuzzle != null && lockPuzzle.BluePadOccupied;
        bool orange = lockPuzzle != null && lockPuzzle.OrangePadOccupied;
        bluePad.text = solved ? "퀴즈방 단서 확인" : "파란 발판 · " + (blue ? "준비" : "대기");
        orangePad.text = solved ? "" : "주황 발판 · " + (orange ? "준비" : "대기");
        bluePad.color = blue || solved ? new Color(0.3f, 0.75f, 1f) : muted;
        orangePad.color = orange ? new Color(1f, 0.66f, 0.3f) : muted;

        if (manager.IsEnding)
        {
            objective.text = "임무 완료";
            instruction.text = "모든 단서를 모았습니다.";
        }
        else if (count >= manager.needClueCount)
        {
            objective.text = "4 · 단서 완료, 탈출문으로";
            instruction.text = network.offlineMode || FindObjectOfType<SlidingDoorInteraction>() != null ? "탈출문으로 가서 문을 여세요." :
                "임무 완료를 확인하고 있습니다.";
        }
        else if (solved)
        {
            objective.text = "남은 전력실 단서를 찾으세요";
            instruction.text = powered ? "열린 방의 단서를 확인하세요." :
                heldFuses > 0 ? "퓨즈로 문 앞 차단기를 수리하세요.\n방 안 단서를 챙기세요." :
                "퓨즈를 찾아 문 앞 차단기를 수리하세요.";
        }
        else if (blue && orange)
        {
            objective.text = "동료와 도형을 맞추세요";
            int activeRound = Mathf.Clamp(completed + 1, 1, 3);
            string detail = activeRound == 1 ? "외곽 모양을" :
                activeRound == 2 ? "모양과 색을" : "모양·색·중앙 표시를";
            instruction.text = network.playerId == lockPuzzle.BluePadOwner
                ? detail + "\n동료에게 설명하세요."
                : network.playerId == lockPuzzle.OrangePadOwner
                    ? detail + " 듣고\n숫자 1~4로 선택하세요."
                    : "발판 위 동료들이 잠금 장치를 풉니다.\n주변을 지키고 단서를 찾으세요.";
        }
        else
        {
            objective.text = "전력실과 협동 퀴즈를 진행하세요";
            if (network.offlineMode)
                instruction.text = "파란 발판에서 문양을 확인한 뒤\n주황 발판에서 숫자 1~4로 선택하세요.";
            else if (lockPuzzle != null && network.localPlayerTransform != null)
            {
                int targetPad = blue ? 2 : orange ? 1 :
                    Vector3.Distance(network.localPlayerTransform.position, lockPuzzle.GetAssignedPad(1)) <=
                    Vector3.Distance(network.localPlayerTransform.position, lockPuzzle.GetAssignedPad(2)) ? 1 : 2;
                float distance = Vector3.Distance(network.localPlayerTransform.position,
                    lockPuzzle.GetAssignedPad(targetPad));
                instruction.text = (targetPad == 1 ? "파란" : "주황") + " 발판까지 " + distance.ToString("F0") +
                    "m\n둘이 올라 잠긴 방을 여세요.";
            }
            else instruction.text = "전력실 3곳의 단서와 퀴즈방 단서를 찾으세요.";
        }

        UpdateTeamStatus(network);
        if (!solved && !powered && !(blue && orange))
        {
            objective.text = "전력실 3곳과 퀴즈방 조사";
            instruction.text = heldFuses > 0 ? "문 앞 차단기를 수리해 방의 단서를 찾으세요.\n동료와 발판 퀴즈도 완료하세요." :
                "퓨즈를 찾아 문 앞 차단기를 수리하세요.\n동료와 발판 퀴즈도 완료하세요.";
        }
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
        Rect timerRect = new Rect((Screen.width - 174f) * 0.5f, 28f, 174f, 54f);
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
