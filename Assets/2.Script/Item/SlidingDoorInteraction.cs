using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

// Connects the two door leaves already placed in MapGeneration_Test.
[DisallowMultipleComponent]
public class SlidingDoorInteraction : MonoBehaviour
{
    [Min(1f)] public float interactionRange = 3f;
    [Min(0.05f)] public float slideDuration = 0.65f;
    [Min(0.1f)] public float slideDistance = 2.5f;
    [Range(0f, 1f)] public float openingVolume = 1f;
    public Transform leftLeaf;
    public Transform rightLeaf;
    public Transform frame;

    private Vector3 leftClosed;
    private Vector3 rightClosed;
    private Vector3 slideAxis;
    private Vector3 interactionPoint;
    private readonly Transform[] keypads = new Transform[2];
    private const float NetworkUseRange = 6.5f;
    private Coroutine motion;
    private AudioSource openingAudio;
    private AudioClip openingClip;
    private bool isOpen;
    private bool isUnlocked;
    private bool codeEntryOpen;
    private string enteredCode = "";
    private float wrongCodeUntil;
    public Vector3 NetworkAnchor => interactionPoint;
    public bool IsOpen => isOpen;
    private static int lastUseFrame = -1;
    private static SlidingDoorInteraction activeDoor;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void ConnectTestSceneDoor()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        EnsureForScene(SceneManager.GetActiveScene());
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => EnsureForScene(scene);

    public static bool EnsureForScene(Scene scene)
    {
        if (scene.name != "MapGeneration_Test") return true;
        if (activeDoor != null && activeDoor.gameObject.scene == scene) return true;
        Transform left = null, right = null, doorFrame = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform part in root.GetComponentsInChildren<Transform>(true))
            {
                if (part.name == "SM_Door_Left") left = part;
                else if (part.name == "SM_Door_Right") right = part;
                else if (part.name == "SM_Door_Frame") doorFrame = part;
            }
        }
        if (left == null || right == null || doorFrame == null)
        {
            Debug.LogWarning("[SlidingDoor] Test scene door leaves or frame are missing.");
            return false;
        }
        GameObject controller = new GameObject("Sliding Door Interaction");
        SlidingDoorInteraction door = controller.AddComponent<SlidingDoorInteraction>();
        door.leftLeaf = left;
        door.rightLeaf = right;
        door.frame = doorFrame;
        door.Initialize();
        activeDoor = door;
        return true;
    }

    private void Initialize()
    {
        leftClosed = leftLeaf.position;
        rightClosed = rightLeaf.position;
        Bounds leftBounds = VisualBounds(leftLeaf);
        Bounds rightBounds = VisualBounds(rightLeaf);
        slideAxis = rightBounds.center - leftBounds.center;
        slideAxis.y = 0f;
        if (slideAxis.sqrMagnitude < 0.01f) slideAxis = frame.right;
        slideAxis.Normalize();
        interactionPoint = (leftBounds.center + rightBounds.center) * 0.5f;
        // 두 문짝의 중앙에 3D 소리의 발음점을 둔다.
        transform.position = interactionPoint;
        openingClip = Resources.Load<AudioClip>("Audio/EscapeDoor_HeavySlide");
        if (openingClip == null)
            Debug.LogWarning("[SlidingDoor] Opening sound is missing from Resources/Audio.", this);
        openingAudio = gameObject.AddComponent<AudioSource>();
        openingAudio.playOnAwake = false;
        openingAudio.spatialBlend = 1f;
        openingAudio.rolloffMode = AudioRolloffMode.Logarithmic;
        openingAudio.minDistance = 3f;
        openingAudio.maxDistance = 18f;
        openingAudio.dopplerLevel = 0f;
        EnsureSolidCollider(leftLeaf, leftBounds);
        EnsureSolidCollider(rightLeaf, rightBounds);
        CreateKeypad(leftBounds, rightBounds);
        Debug.Log($"[SlidingDoor] Exit ready: anchor={interactionPoint}, " +
            $"keypad={keypads[1].position}, leafSize={leftBounds.size}");
    }

    private void CreateKeypad(Bounds leftBounds, Bounds rightBounds)
    {
        // Put a readable panel on both faces of the left door leaf.
        // These are visual only; F opens input.
        Vector3 side = slideAxis;
        Vector3 normal = Vector3.Cross(Vector3.up, side).normalized;
        Vector3 basePoint = leftBounds.center - side * 0.65f;
        basePoint.y = leftBounds.min.y + 1.45f;
        // The door mesh is thicker than a fixed 18 cm offset in some builds.
        // Place the keypad outside the rendered face, including its body depth.
        float halfDepth = Mathf.Abs(normal.x) * leftBounds.extents.x +
            Mathf.Abs(normal.y) * leftBounds.extents.y +
            Mathf.Abs(normal.z) * leftBounds.extents.z;
        for (int face = -1; face <= 1; face += 2)
        {
            GameObject root = new GameObject(face < 0 ? "Exit keypad back" : "Exit keypad front");
            root.transform.SetParent(leftLeaf, true);
            root.transform.position = basePoint + normal * ((halfDepth + 0.08f) * face);
            root.transform.rotation = Quaternion.LookRotation(normal * face, Vector3.up);
            keypads[face < 0 ? 0 : 1] = root.transform;
            KeypadPart(root.transform, "Keypad body", new Vector3(0f, 0f, 0f),
                new Vector3(0.42f, 0.68f, 0.1f), new Color(0.07f, 0.12f, 0.14f));
            KeypadPart(root.transform, "Display", new Vector3(0f, 0.21f, 0.06f),
                new Vector3(0.34f, 0.13f, 0.015f), new Color(0.17f, 0.55f, 0.49f));
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 3; column++)
                    KeypadPart(root.transform, "Key " + row + "-" + column,
                        new Vector3((column - 1) * 0.105f, 0.075f - row * 0.105f, 0.065f),
                        new Vector3(0.075f, 0.075f, 0.025f), new Color(0.25f, 0.32f, 0.34f));
        }
    }

    private static void KeypadPart(Transform parent, string name, Vector3 position, Vector3 scale, Color color)
    {
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.name = name;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        Destroy(part.GetComponent<Collider>());
        Material baseMaterial = Resources.Load<Material>("ExitKeypadBase");
        if (baseMaterial == null)
        {
            Debug.LogError("[SlidingDoor] ExitKeypadBase material is missing from Resources.");
            return;
        }
        Material material = new Material(baseMaterial);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        else material.color = color;
        part.GetComponent<Renderer>().material = material;
    }

    private static Bounds VisualBounds(Transform leaf)
    {
        Renderer[] renderers = leaf.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return new Bounds(leaf.position, Vector3.one);
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        return bounds;
    }

    private static void EnsureSolidCollider(Transform leaf, Bounds bounds)
    {
        if (leaf.GetComponentInChildren<Collider>(true) != null) return;
        BoxCollider collider = leaf.gameObject.AddComponent<BoxCollider>();
        Vector3 min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Vector3 max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        for (int x = 0; x <= 1; x++)
        for (int y = 0; y <= 1; y++)
        for (int z = 0; z <= 1; z++)
        {
            Vector3 corner = new Vector3(x == 0 ? bounds.min.x : bounds.max.x,
                y == 0 ? bounds.min.y : bounds.max.y, z == 0 ? bounds.min.z : bounds.max.z);
            Vector3 local = leaf.InverseTransformPoint(corner);
            min = Vector3.Min(min, local);
            max = Vector3.Max(max, local);
        }
        collider.center = (min + max) * 0.5f;
        collider.size = max - min;
    }

    private bool CanUse()
    {
        NetworkClient network = NetworkClient.Instance;
        // 온라인 개방과 승리는 서버가 확정한다.
        if (network == null || network.localPlayerTransform == null ||
            (!network.offlineMode && (!network.IsConnected || !network.GameStarted)) ||
            (ClueManager.instance != null && ClueManager.instance.IsEnding)) return false;
        PlayerController player = network.localPlayerTransform.GetComponent<PlayerController>();
        if (player == null || player.IsDeadState) return false;
        Vector3 position = network.localPlayerTransform.position;
        if (PlanarDistanceSquared(position, interactionPoint) > NetworkUseRange * NetworkUseRange)
            return false;
        if (PlanarDistanceSquared(position, interactionPoint) <= interactionRange * interactionRange)
            return true;
        foreach (Transform keypad in keypads)
            if (keypad != null && PlanarDistanceSquared(position, keypad.position) <=
                interactionRange * interactionRange) return true;
        return false;
    }

    private static float PlanarDistanceSquared(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x, z = a.z - b.z;
        return x * x + z * z;
    }

    private bool IsLocalPlayerInside()
    {
        NetworkClient network = NetworkClient.Instance;
        if (network == null || network.localPlayerTransform == null) return false;
        Vector3 position = network.localPlayerTransform.position;
        // MapGeneration_Test의 탈출실은 끝 벽의 +X 방향에 있다.
        return position.x > interactionPoint.x + 0.25f &&
            Mathf.Abs(position.z - interactionPoint.z) < 3f;
    }

    private void Update()
    {
        NetworkClient network = NetworkClient.Instance;
        if (isOpen && network != null && network.offlineMode && IsLocalPlayerInside() &&
            ClueManager.instance != null && !ClueManager.instance.IsEnding &&
            ClueManager.instance.clueCount >= ClueManager.instance.needClueCount)
            ClueManager.instance.ShowEnding();
        if (!CanEnterCodeOrOpen() || !Input.GetKeyDown(KeyCode.F) || lastUseFrame == Time.frameCount || codeEntryOpen) return;
        lastUseFrame = Time.frameCount;
        if (isOpen) return;
        if (isUnlocked)
        {
            if (network.offlineMode) ApplyServerOpen();
            else network.SendPropUse("ExitDoor", 1, true);
            return;
        }
        if (ClueManager.instance == null ||
            ClueManager.instance.clueCount < ClueManager.instance.needClueCount) return;
        codeEntryOpen = true;
        enteredCode = "";
    }

    public void ApplyServerOpen(bool restoring = false)
    {
        codeEntryOpen = false;
        if (isOpen) return;
        isOpen = true;
        isUnlocked = true;
        if (restoring)
        {
            leftLeaf.position = leftClosed - slideAxis * slideDistance;
            rightLeaf.position = rightClosed + slideAxis * slideDistance;
            return;
        }
        if (NetworkClient.Instance != null && !NetworkClient.Instance.offlineMode) slideDuration = 0.65f;
        // 열림이 확정된 순간에만 묵직한 미닫이문 소리를 한 번 재생한다.
        if (openingClip != null) openingAudio.PlayOneShot(openingClip, openingVolume);
        if (motion != null) StopCoroutine(motion);
        motion = StartCoroutine(Slide());
    }

    public void ApplyServerClose(bool restoring = false, bool unlocked = false)
    {
        if (unlocked) isUnlocked = true;
        if (!isOpen) return;
        isOpen = false;
        if (restoring)
        {
            leftLeaf.position = leftClosed;
            rightLeaf.position = rightClosed;
            return;
        }
        if (openingClip != null) openingAudio.PlayOneShot(openingClip, openingVolume);
        if (motion != null) StopCoroutine(motion);
        motion = StartCoroutine(Slide());
    }

    private IEnumerator Slide()
    {
        Vector3 leftStart = leftLeaf.position, rightStart = rightLeaf.position;
        Vector3 leftTarget = leftClosed - slideAxis * (isOpen ? slideDistance : 0f);
        Vector3 rightTarget = rightClosed + slideAxis * (isOpen ? slideDistance : 0f);
        float elapsed = 0f;
        while (elapsed < slideDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / slideDuration));
            leftLeaf.position = Vector3.LerpUnclamped(leftStart, leftTarget, t);
            rightLeaf.position = Vector3.LerpUnclamped(rightStart, rightTarget, t);
            yield return null;
        }
        leftLeaf.position = leftTarget;
        rightLeaf.position = rightTarget;
        motion = null;
    }

    private void OnGUI()
    {
        if (codeEntryOpen) { DrawCodeEntry(); return; }
        if (!CanEnterCodeOrOpen()) return;
        InteractionPrompt.Draw("F", isUnlocked ? "탈출문 다시 열기" : "탈출 코드 입력");
    }

    private void DrawCodeEntry()
    {
        if (!codeEntryOpen || isOpen) return;
        if (!CanEnterCodeOrOpen() || isUnlocked) { codeEntryOpen = false; return; }
        Rect box = new Rect(Screen.width * 0.5f - 170f, Screen.height * 0.5f - 95f, 340f, 190f);
        GUI.Box(box, "탈출 코드 · 빨강 → 초록 → 파랑");
        GUI.Label(new Rect(box.x + 25f, box.y + 48f, 290f, 30f), enteredCode.PadRight(3, '_'));
        bool coolingDown = Time.unscaledTime < wrongCodeUntil;
        if (coolingDown)
            GUI.Label(new Rect(box.x + 25f, box.y + 78f, 290f, 25f),
                "오답 · " + Mathf.CeilToInt(wrongCodeUntil - Time.unscaledTime) + "초 후 재입력 가능");
        Event e = Event.current;
        if (e.type == EventType.KeyDown)
        {
            if (e.keyCode == KeyCode.Escape) { codeEntryOpen = false; e.Use(); return; }
            if (coolingDown) { e.Use(); return; }
            if (e.keyCode == KeyCode.Backspace && enteredCode.Length > 0)
            { enteredCode = enteredCode.Substring(0, enteredCode.Length - 1); e.Use(); }
            else if (e.character >= '0' && e.character <= '9' && enteredCode.Length < 3)
            { enteredCode += e.character; e.Use(); }
            else if ((e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) && enteredCode.Length == 3)
            { SubmitCode(); e.Use(); }
        }
        if (GUI.Button(new Rect(box.x + 25f, box.y + 112f, 135f, 42f), "확인") && !coolingDown && enteredCode.Length == 3)
            SubmitCode();
        if (GUI.Button(new Rect(box.x + 180f, box.y + 112f, 135f, 42f), "취소")) codeEntryOpen = false;
    }

    private void SubmitCode()
    {
        NetworkClient network = NetworkClient.Instance;
        if (network == null || !CanUse() || Time.unscaledTime < wrongCodeUntil) return;
        if (network.offlineMode)
        {
            if (ClueManager.instance != null &&
                ClueManager.instance.clueCount >= ClueManager.instance.needClueCount &&
                enteredCode == ClueManager.instance.EscapeCode)
            { codeEntryOpen = false; ApplyServerOpen(); }
            else ApplyWrongCodeCooldown();
        }
        else network.SendEscapeCode(enteredCode);
        enteredCode = "";
    }

    public void ApplyWrongCodeCooldown()
    {
        wrongCodeUntil = Time.unscaledTime + 10f;
        enteredCode = "";
    }

    private bool CanEnterCodeOrOpen() => !isOpen && CanUse() && (isUnlocked ||
        (ClueManager.instance != null && ClueManager.instance.clueCount >= ClueManager.instance.needClueCount));

    public static bool BlocksOtherInteraction => activeDoor != null && activeDoor.CanEnterCodeOrOpen();
}
