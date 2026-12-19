using UnityEngine;
using System.Globalization;

[DefaultExecutionOrder(-100)]
public class PowerRestoration : MonoBehaviour
{
    public static PowerRestoration Instance { get; private set; }
    readonly GameObject[] objects = new GameObject[6];
    readonly Renderer[] stateLights = new Renderer[3];
    readonly int[] owners = new int[3];
    readonly bool[] repaired = new bool[3];
    readonly GameObject[] lockedClues = new GameObject[3];
    GUIStyle label;
    AudioSource repairAudio;

    int repairObject = -1, repairSequence, repairProgress, inputFrame = -1;
    float repairStart, repairTarget, repairWindow = 0.16f, repairDuration = 2.4f;
    bool waitingForRepair;
    string repairFeedback = "";
    float feedbackUntil;
    bool showSearchGuide;
    PotionItem[] clueItems;
    float nextClueScanAt;
    public bool BlocksJump => repairObject >= 0 || inputFrame == Time.frameCount;
    public bool UsesInteraction
    {
        get
        {
            var network = NetworkClient.Instance;
            return BlocksJump || (network != null && network.localPlayerTransform != null &&
                FindNearbyObject(network.localPlayerTransform.position) >= 0);
        }
    }

    public void ApplyRepairChallenge(string[] parts)
    {
        if (parts.Length != 8 || repairObject < 0) return;
        if (!int.TryParse(parts[1], out int objectId) || objectId != repairObject + 240 ||
            !int.TryParse(parts[2], out repairSequence) || !int.TryParse(parts[3], out repairProgress) ||
            !float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out repairTarget) ||
            !float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out repairWindow) ||
            !float.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out repairDuration)) return;
        repairStart = Time.unscaledTime;
        waitingForRepair = false;
        repairFeedback = parts[7] == "MISS" ? "실패! 진행도 감소 · 소음 발생" :
            parts[7] == "OK" ? "성공!" : "초록 구간에서 Space";
        if (parts[7] == "OK" || parts[7] == "MISS")
            PlayRepairResult(parts[7] == "OK");
    }

    public void EndRepair(string reason)
    {
        inputFrame = Time.frameCount;
        repairObject = -1;
        waitingForRepair = false;
        repairFeedback = reason == "DONE" ? "차단기 복구 완료" :
            reason == "BUSY" ? "차단기를 수리 중입니다" :
            reason == "NO_FUSE" ? "보유한 퓨즈가 없습니다" : "수리 중단 · 퓨즈는 유지됩니다";
        feedbackUntil = Time.unscaledTime + 2f;
    }

    void CancelRepair(NetworkClient network)
    {
        if (!network.offlineMode) network.SendRepairCancel();
        EndRepair("CANCEL");
    }

    void NextOfflineChallenge()
    {
        repairTarget = Random.Range(0.35f, 0.7f);
        repairStart = Time.unscaledTime;
        waitingForRepair = false;
    }

    public bool IsComplete => repaired[0] && repaired[1] && repaired[2];
    public bool IsBreakerRepaired(int index) => index >= 0 && index < repaired.Length && repaired[index];
    public void SetLockedClue(int index, GameObject clue)
    {
        if (index < 0 || index >= lockedClues.Length) return;
        lockedClues[index] = clue;
        RefreshLockedClues();
    }
    void RefreshLockedClues()
    {
        for (int i = 0; i < lockedClues.Length; i++)
        {
            GameObject clue = lockedClues[i];
            if (clue == null) continue;
            PotionItem pickup = clue.GetComponent<PotionItem>();
            if (pickup != null) pickup.SetPickupUnlocked(repaired[i]);
            clue.SetActive(pickup == null || !pickup.IsPicked);
        }
    }
    public int RepairedCount => (repaired[0] ? 1 : 0) + (repaired[1] ? 1 : 0) + (repaired[2] ? 1 : 0);
    public int LocalHeldFuses => NetworkClient.Instance != null ? HeldFuses(NetworkClient.Instance.playerId) : 0;

    void Awake()
    {
        Instance = this;
        repairAudio = gameObject.AddComponent<AudioSource>();
        repairAudio.playOnAwake = false;
        repairAudio.spatialBlend = 0f;
    }
    void OnDestroy() { if (Instance == this) Instance = null; }

    void PlayRepairResult(bool success)
    {
        repairAudio.PlayOneShot(GamePresentation.Ensure().Tone(
            success ? "repairSuccess" : "repairMiss"), 0.55f);
    }

    public void CreateObject(int index, Vector3 position)
    {
        bool isFuse = index < 3;
        GameObject root = new GameObject(isFuse ? "Fuse " + (index + 1) : "Breaker " + (index - 2));
        root.transform.SetParent(transform, false);
        root.transform.position = position + Vector3.up * (isFuse ? 0.35f : 1.5f);
        if (!isFuse) root.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
        GameplayItemVisuals catalog = GameplayItemVisuals.Instance;
        GameObject prefab = catalog == null ? null : isFuse ? catalog.fuse : catalog.breaker;
        GameObject visual = GameplayItemVisualBuilder.Attach(prefab, root.transform, isFuse ? 0.42f : 1.1f);
        if (visual == null)
        {
            GameObject fallback = GameObject.CreatePrimitive(PrimitiveType.Cube);
            fallback.transform.SetParent(root.transform, false);
            fallback.transform.localScale = isFuse ? new Vector3(0.4f, 0.4f, 0.4f) :
                new Vector3(0.8f, 1.2f, 0.35f);
            Destroy(fallback.GetComponent<Collider>());
            fallback.GetComponent<Renderer>().material.color = isFuse ? Color.yellow : Color.red;
        }
        if (isFuse)
        {
            InteractionGlow.Apply(root.GetComponentsInChildren<Renderer>(true),
                new Color(0.95f, 0.68f, 0.2f), 0.34f);
            InteractionGlow.AddPickupRing(root.transform,
                root.GetComponentsInChildren<Renderer>(true), new Color(1f, 0.72f, 0.24f));
        }
        if (!isFuse)
        {
            Renderer[] cabinetRenderers = root.GetComponentsInChildren<Renderer>(true);
            if (cabinetRenderers.Length > 0)
            {
                Bounds cabinetBounds = cabinetRenderers[0].bounds;
                for (int i = 1; i < cabinetRenderers.Length; i++) cabinetBounds.Encapsulate(cabinetRenderers[i].bounds);
                // The given X is the outer wall face. Set the cabinet's rear edge
                // against it, regardless of the imported model's depth.
                root.transform.position += Vector3.right * (position.x + 0.02f - cabinetBounds.min.x);
            }
        }
        if (!isFuse)
        {
            GameObject light = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            light.name = "Repair status light";
            light.transform.SetParent(root.transform, false);
            light.transform.localPosition = new Vector3(0f, 0.3f, 0.18f);
            light.transform.localScale = Vector3.one * 0.18f;
            Destroy(light.GetComponent<Collider>());
            stateLights[index - 3] = light.GetComponent<Renderer>();
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader != null) stateLights[index - 3].material = new Material(shader);
            SetStatusLight(index - 3, false);
        }
        objects[index] = root;
    }

    void SetStatusLight(int breakerIndex, bool isRepaired)
    {
        Renderer light = stateLights[breakerIndex];
        if (light == null) return;
        Color color = isRepaired ? Color.green : Color.red;
        Material material = light.material;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        else material.color = color;
        if (material.HasProperty("_EmissionColor"))
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", color * 1.35f);
        }
    }

    public Vector3 Position(int index) => objects[index].transform.position;
    public bool IsFuseAvailable(int index) => index >= 0 && index < 3 &&
        objects[index] != null && owners[index] == 0;

    public void ApplyState(string[] parts)
    {
        if (parts.Length != 7) return;
        int[] values = new int[6];
        for (int i = 0; i < values.Length; i++)
            if (!int.TryParse(parts[i + 1], out values[i])) return;
        NetworkClient network = NetworkClient.Instance;
        bool localFusePicked = false;
        if (network != null && network.playerId > 0 && !network.IsRestoringSession)
            for (int i = 0; i < owners.Length; i++)
                if (owners[i] == 0 && values[i] == network.playerId)
                    localFusePicked = true;
        for (int i = 0; i < 3; i++)
        {
            owners[i] = values[i];
            repaired[i] = values[i + 3] == 1;
            objects[i].SetActive(owners[i] == 0);
            SetStatusLight(i, repaired[i]);
        }
        if (localFusePicked) GamePresentation.Ensure().PlayPickupSound();
        if (CoopShapePuzzle.Instance != null) CoopShapePuzzle.Instance.RefreshLockedClue();
        RefreshLockedClues();
    }

    int FindNearbyObject(Vector3 position)
    {
        int nearest = -1;
        float nearestDistance = 2f;
        for (int i = 0; i < objects.Length; i++)
        {
            if ((i < 3 && owners[i] != 0) || (i >= 3 && repaired[i - 3])) continue;
            Vector3 target = objects[i].transform.position;
            float distance = Vector2.Distance(new Vector2(position.x, position.z),
                new Vector2(target.x, target.z));
            if (Mathf.Abs(position.y - target.y) <= 2.5f && distance <= nearestDistance)
            { nearest = i; nearestDistance = distance; }
        }
        return nearest;
    }

    int HeldFuses(int playerId)
    {
        int held = 0;
        for (int i = 0; i < owners.Length; i++)
            if (owners[i] == playerId) held++;
        return held;
    }

    void Update()
    {
        NetworkClient network = NetworkClient.Instance;
        if (network == null || network.localPlayerTransform == null || !network.GameStarted) return;
        // F6 is reserved for the offline bright-view test toggle.
        if (Input.GetKeyDown(network.offlineMode ? KeyCode.F7 : KeyCode.F6))
            showSearchGuide = !showSearchGuide;
        if (ClueManager.instance != null && ClueManager.instance.IsEnding)
        {
            if (repairObject >= 0) CancelRepair(network);
            return;
        }
        if (!network.offlineMode && (!network.IsConnected || network.IsRestoringSession))
        {
            if (repairObject >= 0) EndRepair("CANCEL");
            return;
        }
        PlayerController player = network.localPlayerTransform.GetComponent<PlayerController>();
        if (player == null) return;
        if (player.IsDeadState)
        {
            if (repairObject >= 0) CancelRepair(network);
            if (network.offlineMode)
                for (int fuse = 0; fuse < 3; fuse++)
                    if (owners[fuse] == network.playerId) { owners[fuse] = 0; objects[fuse].SetActive(true); }
            return;
        }
        if (repairObject >= 0)
        {
            inputFrame = Time.frameCount;
            Vector3 playerPosition = network.localPlayerTransform.position;
            Vector3 breakerPosition = Position(repairObject);
            if (Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Escape) ||
                Mathf.Abs(Input.GetAxisRaw("Horizontal")) > 0.1f || Mathf.Abs(Input.GetAxisRaw("Vertical")) > 0.1f ||
                Vector2.Distance(new Vector2(playerPosition.x, playerPosition.z),
                    new Vector2(breakerPosition.x, breakerPosition.z)) > 2f ||
                Mathf.Abs(playerPosition.y - breakerPosition.y) > 2.5f)
            { CancelRepair(network); return; }
            float elapsed = Time.unscaledTime - repairStart;
            if (waitingForRepair)
            {
                if (elapsed > 5f) CancelRepair(network);
                return;
            }
            if (!Input.GetKeyDown(KeyCode.Space) && elapsed < repairDuration) return;
            if (!network.offlineMode)
            {
                network.SendRepairHit(repairSequence, elapsed);
                waitingForRepair = true;
                repairStart = Time.unscaledTime;
                return;
            }
            bool success = elapsed <= repairDuration && elapsed / repairDuration >= repairTarget &&
                elapsed / repairDuration <= repairTarget + repairWindow;
            repairProgress = success ? repairProgress + 1 : Mathf.Max(0, repairProgress - 1);
            repairFeedback = success ? "성공!" : "실패! 진행도 감소 · 소음 발생";
            PlayRepairResult(success);
            if (!success) PlayerNoiseEmitter.OnNoiseEmitted?.Invoke(Position(repairObject), 10f, player.gameObject);
            if (repairProgress >= 3)
            {
                for (int fuse = 0; fuse < 3; fuse++)
                    if (owners[fuse] == network.playerId)
                    { owners[fuse] = -1; repaired[repairObject - 3] = true; break; }
                SetStatusLight(repairObject - 3, true);
                if (CoopShapePuzzle.Instance != null) CoopShapePuzzle.Instance.RefreshLockedClue();
                RefreshLockedClues();
                EndRepair("DONE");
            }
            else NextOfflineChallenge();
            return;
        }
        if (!Input.GetKeyDown(KeyCode.E)) return;
        int i = FindNearbyObject(network.localPlayerTransform.position);
        if (i < 0 || (i >= 3 && HeldFuses(network.playerId) == 0)) return;
        inputFrame = Time.frameCount;
        if (i >= 3)
        {
            repairObject = i;
            repairProgress = 0;
            inputFrame = Time.frameCount;
            repairStart = Time.unscaledTime;
            repairFeedback = "수리 시작 중…";
            waitingForRepair = !network.offlineMode;
            if (network.offlineMode) { NextOfflineChallenge(); repairFeedback = "초록 구간에서 Space"; }
            else network.SendPowerRequest(240 + i);
            return;
        }
        if (!network.offlineMode) network.SendPowerRequest(240 + i);
        else
        {
            string[] state = { "S_POWER", owners[0].ToString(), owners[1].ToString(), owners[2].ToString(),
                repaired[0] ? "1" : "0", repaired[1] ? "1" : "0", repaired[2] ? "1" : "0" };
            state[i + 1] = network.playerId.ToString();
            ApplyState(state);
        }
    }

    void OnGUI()
    {
        NetworkClient network = NetworkClient.Instance;
        if (network == null || !network.GameStarted || network.localPlayerTransform == null) return;
        if (ClueManager.instance != null && ClueManager.instance.IsEnding) return;
        if (label == null) label = new GUIStyle(GUI.skin.label) { fontSize = 20, normal = { textColor = Color.white } };
        int held = HeldFuses(network.playerId);
        label.wordWrap = true;
        // Shared objective HUD owns the persistent power progress.
        PlayerController player = network.localPlayerTransform.GetComponent<PlayerController>();
        if (player == null || player.IsDeadState) return;
        if (repairObject >= 0) { DrawRepair(); return; }
        if (Cursor.lockState == CursorLockMode.Locked &&
            (network.offlineMode || (network.IsConnected && !network.IsRestoringSession)))
            DrawSearchGuide(network);
        if (Time.unscaledTime < feedbackUntil)
            InteractionPrompt.Draw("", repairFeedback);
        int nearby = FindNearbyObject(network.localPlayerTransform.position);
        if (nearby >= 0 && Time.unscaledTime >= feedbackUntil)
        {
            string prompt = nearby < 3 ? "E: 퓨즈 획득" :
                held > 0 ? "E: 차단기 수리 시작" : "차단기 복구에 퓨즈가 필요합니다";

            InteractionPrompt.Draw(nearby < 3 || held > 0 ? "E" : "", prompt.Replace("E: ", ""));
        }
    }

    void DrawSearchGuide(NetworkClient network)
    {
        if (!showSearchGuide) return;
        float panelWidth = Mathf.Min(340, Screen.width - 24);
        var guideStyle = new GUIStyle(label) { fontSize = 16, wordWrap = true };
        Camera view = network.localPlayerTransform.GetComponentInChildren<Camera>();
        if (view == null) view = Camera.main;
        if (view == null) return;
        Vector3 position = network.localPlayerTransform.position;
        int nearestFuse = -1, nearestBreaker = -1;
        float fuseDistance = float.PositiveInfinity, breakerDistance = float.PositiveInfinity;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null || (i < 3 ? owners[i] != 0 : repaired[i - 3])) continue;
            float distance = Vector3.Distance(position, Position(i));
            if (i < 3 && distance < fuseDistance) { nearestFuse = i; fuseDistance = distance; }
            if (i >= 3 && distance < breakerDistance) { nearestBreaker = i; breakerDistance = distance; }
        }
        float panelHeight = network.offlineMode ? 110f : 138f;
        float top = Screen.height - panelHeight - 12f;
        GUI.Box(new Rect(12, top, panelWidth, panelHeight), GUIContent.none);
        GUI.Label(new Rect(22, top + 6, panelWidth - 20, 26), "수색 안내 · F6 숨기기", guideStyle);
        GUI.Label(new Rect(22, top + 34, panelWidth - 20, 26), GuideText(nearestFuse, view, position, "남은 퓨즈 없음"), guideStyle);
        GUI.Label(new Rect(22, top + 62, panelWidth - 20, 26), GuideText(nearestBreaker, view, position, "차단기 복구 완료"), guideStyle);
        if (!network.offlineMode)
            GUI.Label(new Rect(22, top + 90, panelWidth - 20, 38), ClueGuideText(view, position), guideStyle);
        int target = HeldFuses(network.playerId) > 0 ? nearestBreaker : nearestFuse;
        if (target < 0) return;
        Vector3 screen = view.WorldToScreenPoint(Position(target) + Vector3.up * 0.8f);
        // Behind-camera objects use the direction guide rather than a mirrored marker.
        if (screen.z <= 0 || screen.x < 0 || screen.x > Screen.width || screen.y < 0 || screen.y > Screen.height) return;
        float markerWidth = Mathf.Min(210, Screen.width - 24);
        Rect marker = new Rect(Mathf.Clamp(screen.x - markerWidth / 2, 12, Screen.width - markerWidth - 12),
            Mathf.Clamp(Screen.height - screen.y, 155, Mathf.Max(155, Screen.height - 165)), markerWidth, 32);
        Color oldColor = GUI.color;
        GUI.color = target < 3 ? Color.yellow : new Color(1f, 0.65f, 0.3f);
        GUI.Box(marker, GUIContent.none);
        var markerStyle = new GUIStyle(guideStyle) { alignment = TextAnchor.MiddleCenter };
        GUI.Label(marker, $"{(target < 3 ? "퓨즈" : "차단기")} {target % 3 + 1} · {Vector3.Distance(position, Position(target)):0}m", markerStyle);
        GUI.color = oldColor;
    }

    string GuideText(int index, Camera view, Vector3 position, string empty)
    {
        if (index < 0) return empty;
        Vector3 direction = Position(index) - position;
        float angle = Vector3.SignedAngle(Vector3.ProjectOnPlane(view.transform.forward, Vector3.up),
            Vector3.ProjectOnPlane(direction, Vector3.up), Vector3.up);
        string side = Mathf.Abs(angle) > 135 ? "뒤쪽" : Mathf.Abs(angle) < 30 ? "정면" : angle > 0 ? "오른쪽" : "왼쪽";
        return $"{(index < 3 ? "퓨즈" : "차단기")} {index % 3 + 1} · {side} · 직선 {direction.magnitude:0}m";
    }

    string ClueGuideText(Camera view, Vector3 position)
    {
        if (clueItems == null || Time.unscaledTime >= nextClueScanAt)
        {
            clueItems = FindObjectsOfType<PotionItem>(true);
            nextClueScanAt = Time.unscaledTime + 1f;
        }
        PotionItem nearest = null;
        float distance = float.PositiveInfinity;
        foreach (PotionItem item in clueItems)
        {
            if (item == null || item.itemId < 1 || item.itemId > 4 ||
                item.IsPicked || !item.PickupUnlocked || !item.gameObject.activeInHierarchy) continue;
            float candidate = Vector3.Distance(position, item.transform.position);
            if (candidate >= distance) continue;
            nearest = item;
            distance = candidate;
        }
        if (nearest == null) return "단서 · 잠긴 방 또는 수집 완료 확인";
        Vector3 direction = Vector3.ProjectOnPlane(nearest.transform.position - position, Vector3.up);
        float angle = Vector3.SignedAngle(Vector3.ProjectOnPlane(view.transform.forward, Vector3.up),
            direction, Vector3.up);
        string side = Mathf.Abs(angle) > 135f ? "뒤쪽" : Mathf.Abs(angle) < 30f ? "정면" :
            angle > 0f ? "오른쪽" : "왼쪽";
        int approximateDistance = Mathf.Max(5, Mathf.RoundToInt(distance / 5f) * 5);
        return $"단서 · {side} · 약 {approximateDistance}m";
    }

    void DrawRepair()
    {
        Matrix4x4 oldMatrix = GUI.matrix;
        Color oldColor = GUI.color;
        float scale = Mathf.Min(1f, Screen.width / 460f, Screen.height / 500f);
        GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 420 * scale) / 2f,
            Screen.height - 260 * scale, 0), Quaternion.identity, new Vector3(scale, scale, 1));
        GUI.color = new Color(0.025f, 0.045f, 0.065f, 0.96f);
        GUI.DrawTexture(new Rect(0, 0, 420, 244), Texture2D.whiteTexture);
        GUI.color = Color.white;
        var centered = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter, fontSize = 18 };
        GUI.Label(new Rect(10, 4, 400, 28), $"차단기 수리 {repairProgress}/3", centered);
        Vector2 center = new Vector2(210, 111);
        Matrix4x4 panelMatrix = GUI.matrix;
        // Compose local dial transforms before the panel's screen translation/scale.
        // RotateAroundPivot mixes the translated GUI coordinates with this local pivot.
        for (int i = 0; i < 180; i++)
        {
            float phase = i / 180f;
            bool successZone = phase >= repairTarget && phase <= repairTarget + repairWindow;
            GUI.color = successZone
                ? new Color(0.3f, 1f, 0.4f) : new Color(0.3f, 0.35f, 0.4f);
            GUI.matrix = panelMatrix * Matrix4x4.TRS(center,
                Quaternion.Euler(0, 0, phase * 360), Vector3.one);
            GUI.DrawTexture(successZone ? new Rect(-2, -66, 4, 20) : new Rect(-2, -62, 4, 12), Texture2D.whiteTexture);
        }
        if (!waitingForRepair)
        {
            float angle = Mathf.Clamp01((Time.unscaledTime - repairStart) / repairDuration) * 360;
            GUI.matrix = panelMatrix * Matrix4x4.TRS(center,
                Quaternion.Euler(0, 0, angle), Vector3.one);
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(-2, -60, 4, 60), Texture2D.whiteTexture);
        }
        GUI.matrix = panelMatrix;
        GUI.color = Color.white;
        GUI.DrawTexture(new Rect(center.x - 4, center.y - 4, 8, 8), Texture2D.whiteTexture);
        GUI.Label(new Rect(10, 178, 400, 30), waitingForRepair ? "서버 확인 중…" : repairFeedback, centered);
        centered.fontSize = 15;
        GUI.Label(new Rect(10, 208, 400, 30), "Space: 타이밍 맞추기 · 이동 / E / Esc: 중단", centered);
        GUI.color = oldColor;
        GUI.matrix = oldMatrix;
    }
}
