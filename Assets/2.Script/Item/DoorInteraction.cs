using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class DoorInteraction : MonoBehaviour
{
    [Header("UI & References")]
    public GameObject interactionUI;
    public Transform doorHinge;
    public Transform rightLeaf;

    [Header("Door Settings")]
    public float openAngle = 90f;
    public float rotateSpeed = 2f;
    public bool useSlidingDoor;
    [Min(0.1f)] public float slideDistance = 1.5f;
    public bool swingHingeAtLeafEdge;
    public bool swingHingeAtOppositeEdge;

    [Header("Door Sounds")]
    public AudioClip openSound;
    public AudioClip closeSound;

    public int NetworkId { get; private set; }
    public int RequiredBreakerIndex { get; set; } = -1;
    private bool IsPowerLocked => RequiredBreakerIndex >= 0 &&
        (PowerRestoration.Instance == null || !PowerRestoration.Instance.IsBreakerRepaired(RequiredBreakerIndex));
    public bool RequiresPuzzleCompletion { get; set; }
    private bool IsPuzzleLocked => RequiresPuzzleCompletion &&
        (CoopShapePuzzle.Instance == null || !CoopShapePuzzle.Instance.IsSolved);
    public bool IsMissionLocked => IsPowerLocked || IsPuzzleLocked;
    public void SetNetworkId(int id) { NetworkId = id; }
    public Vector3 GetNetworkAnchor() => swingHingeAtLeafEdge ? transform.position :
        rightLeaf != null ? (doorHinge.position + rightLeaf.position) * 0.5f :
        doorHinge != null ? doorHinge.position : transform.position;

    private AudioSource audioSource;
    private bool isNear;
    private bool isOpen;
    private Coroutine doorCoroutine;
    private Quaternion closedRotation;
    private Transform nearbyPlayer;
    private Vector3 leafCenterOffsetWorld;
    private Vector3 closedUpWorld;
    private Vector3 leftClosedPosition;
    private Vector3 rightClosedPosition;
    private Vector3 slideAxis;

    private void Start()
    {
        if (interactionUI != null)
            interactionUI.SetActive(false);

        if (doorHinge == null)
        {
            Debug.LogError("DoorInteraction: Door Hinge를 연결해 주세요.", this);
            enabled = false;
            return;
        }

        if (swingHingeAtLeafEdge && !useSlidingDoor && rightLeaf == null)
            MoveHingeToLeafEdge();

        closedRotation = doorHinge.localRotation;
        closedUpWorld = doorHinge.up;
        leftClosedPosition = doorHinge.position;
        if (useSlidingDoor)
        {
            if (rightLeaf != null)
            {
                rightClosedPosition = rightLeaf.position;
                Renderer leftRenderer = doorHinge.GetComponentInChildren<Renderer>();
                Renderer rightRenderer = rightLeaf.GetComponentInChildren<Renderer>();
                slideAxis = leftRenderer != null && rightRenderer != null
                    ? rightRenderer.bounds.center - leftRenderer.bounds.center
                    : rightLeaf.position - doorHinge.position;
            }
            else
            {
                Renderer singleLeaf = doorHinge.GetComponentInChildren<Renderer>();
                Vector3 widthAxis = singleLeaf != null && singleLeaf.bounds.size.x >= singleLeaf.bounds.size.z
                    ? Vector3.right : Vector3.forward;
                slideAxis = Vector3.Dot(widthAxis, doorHinge.right) >= 0f ? widthAxis : -widthAxis;
            }
            slideAxis.y = 0f;
            if (slideAxis.sqrMagnitude < 0.001f) slideAxis = transform.right;
            slideAxis.Normalize();
        }

        Renderer leafRenderer = doorHinge.GetComponentInChildren<Renderer>();
        if (leafRenderer != null)
            leafCenterOffsetWorld = leafRenderer.bounds.center - doorHinge.position;
        else
            Debug.LogWarning("DoorInteraction: Door Hinge 아래에 문짝 Renderer가 없습니다.", this);

        audioSource = GetComponent<AudioSource>();
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.spatialBlend = 1f;
        }
        audioSource.playOnAwake = false;

        BuildPrompt();
    }

    private void MoveHingeToLeafEdge()
    {
        Renderer leaf = doorHinge.GetComponentInChildren<Renderer>(true);
        if (leaf == null) return;
        Bounds bounds = leaf.bounds;
        Vector3 widthAxis = bounds.size.z >= bounds.size.x ? Vector3.forward : Vector3.right;
        float width = Mathf.Max(bounds.size.x, bounds.size.z);
        if (width < 0.2f) return;
        Vector3 pivot = new Vector3(bounds.center.x, doorHinge.position.y, bounds.center.z) -
            widthAxis * (width * 0.5f - 0.04f) * (swingHingeAtOppositeEdge ? -1f : 1f);
        Transform[] children = new Transform[doorHinge.childCount];
        Vector3[] positions = new Vector3[children.Length];
        for (int i = 0; i < children.Length; i++)
        {
            children[i] = doorHinge.GetChild(i);
            positions[i] = children[i].position;
        }
        doorHinge.position = pivot;
        for (int i = 0; i < children.Length; i++) children[i].position = positions[i];
    }

    private void Update()
    {
        if (SlidingDoorInteraction.BlocksOtherInteraction) return;
        // Item pickup and chair movement take priority over the door on the F key.
        if (!isNear || !Input.GetKeyDown(KeyCode.F) || ItemPickupInteraction.BlocksDoorInteraction || CassetteInteraction.BlocksOtherInteraction || BarrelInteraction.BlocksOtherInteraction || BedInteraction.BlocksOtherInteraction || ChairInteraction.BlocksDoorInteraction || CabinetInteraction.BlocksOtherInteraction)
            return;
        if (IsMissionLocked) return;

        int direction = 1;
        if (!isOpen && !useSlidingDoor)
        {
            Quaternion positive = closedRotation * Quaternion.Euler(0f, Mathf.Abs(openAngle), 0f);
            direction = Quaternion.Angle(GetAwayRotation(), positive) < 1f ? 1 : -1;
        }
        NetworkClient network = NetworkClient.Instance;
        if (network != null && !network.offlineMode)
        {
            network.SendDoorToggle(NetworkId, direction);
            return;
        }
        ApplyServerState(!isOpen, direction);
    }

    public bool WaitForOfflineDoor()
    {
        NetworkClient network = NetworkClient.Instance;
        if (network == null || !network.offlineMode || doorHinge == null || IsMissionLocked) return false;
        if (doorCoroutine != null) return true;
        if (isOpen) return false;
        ApplyServerState(true, 1, 0.5f);
        return true;
    }

    public void ApplyServerState(bool open, int direction, float animationSpeed = -1f)
    {
        NetworkClient network = NetworkClient.Instance;
        if (doorHinge == null || isOpen == open ||
            (open && IsMissionLocked && (network == null || network.offlineMode))) return;
        isOpen = open;
        if (doorCoroutine != null) StopCoroutine(doorCoroutine);
        if (isOpen && openSound != null && audioSource != null)
            audioSource.PlayOneShot(openSound);
        float speed = animationSpeed > 0f ? animationSpeed : rotateSpeed;
        if (useSlidingDoor)
            doorCoroutine = StartCoroutine(SlideDoor(isOpen, speed));
        else
        {
            Quaternion targetRotation = isOpen
                ? closedRotation * Quaternion.Euler(0f, Mathf.Abs(openAngle) * (direction >= 0 ? 1 : -1), 0f)
                : closedRotation;
            doorCoroutine = StartCoroutine(RotateDoor(targetRotation, isOpen, speed));
        }
    }

    public Collider[] GetLeafColliders()
    {
        if (doorHinge == null) return System.Array.Empty<Collider>();
        if (rightLeaf == null) return doorHinge.GetComponentsInChildren<Collider>(true);
        var leaves = new System.Collections.Generic.List<Collider>(doorHinge.GetComponentsInChildren<Collider>(true));
        leaves.AddRange(rightLeaf.GetComponentsInChildren<Collider>(true));
        return leaves.ToArray();
    }

    private Quaternion GetAwayRotation()
    {
        float angle = Mathf.Abs(openAngle);
        Quaternion positive = closedRotation * Quaternion.Euler(0f, angle, 0f);
        Quaternion negative = closedRotation * Quaternion.Euler(0f, -angle, 0f);

        if (nearbyPlayer == null || leafCenterOffsetWorld.sqrMagnitude < 0.001f)
            return positive;

        Vector3 positiveCenter = doorHinge.position +
            Quaternion.AngleAxis(angle, closedUpWorld) * leafCenterOffsetWorld;

        Vector3 negativeCenter = doorHinge.position +
            Quaternion.AngleAxis(-angle, closedUpWorld) * leafCenterOffsetWorld;

        Vector3 playerPosition = nearbyPlayer.position;
        playerPosition.y = positiveCenter.y;
        positiveCenter.y = playerPosition.y;
        negativeCenter.y = playerPosition.y;

        float positiveDistance = (positiveCenter - playerPosition).sqrMagnitude;
        float negativeDistance = (negativeCenter - playerPosition).sqrMagnitude;

        return positiveDistance >= negativeDistance ? positive : negative;
    }

    private void OnGUI()
    {
        if (SlidingDoorInteraction.BlocksOtherInteraction) return;
        if (!isNear || ItemPickupInteraction.BlocksDoorInteraction ||
            CassetteInteraction.BlocksOtherInteraction || BarrelInteraction.BlocksOtherInteraction ||
            BedInteraction.BlocksOtherInteraction || ChairInteraction.BlocksDoorInteraction || CabinetInteraction.BlocksOtherInteraction) return;
        InteractionPrompt.Draw("F", IsPuzzleLocked ? "\uD611\uB3D9 \uD37C\uC990\uC744 \uBA3C\uC800 \uD478\uC138\uC694" : IsPowerLocked ? "\uD4E8\uC988\uB85C \uCC28\uB2E8\uAE30 \uBCF5\uAD6C \uD544\uC694" : isOpen ? "\uBB38 \uB2EB\uAE30" : "\uBB38 \uC5F4\uAE30");
    }
    private void OnTriggerEnter(Collider other)
    {
        if (!other.CompareTag("Player"))
            return;
        PlayerController player = other.GetComponentInParent<PlayerController>();
        if (player == null || !player.isLocalPlayer)
            return;

        isNear = true;
        nearbyPlayer = player.transform;

        if (interactionUI != null)
            interactionUI.SetActive(false);
    }

    private void OnTriggerExit(Collider other)
    {
        if (!other.CompareTag("Player"))
            return;
        PlayerController player = other.GetComponentInParent<PlayerController>();
        if (player == null || !player.isLocalPlayer || nearbyPlayer != player.transform)
            return;

        isNear = false;
        nearbyPlayer = null;

        if (interactionUI != null)
            interactionUI.SetActive(false);
    }

    private IEnumerator RotateDoor(Quaternion targetRotation, bool opening, float speed)
    {
        Quaternion startRotation = doorHinge.localRotation;
        float progress = 0f;

        while (progress < 1f)
        {
            progress += Time.deltaTime * speed;
            doorHinge.localRotation =
                Quaternion.Slerp(startRotation, targetRotation, progress);
            yield return null;
        }

        doorHinge.localRotation = targetRotation;
        doorCoroutine = null;

        if (!opening && closeSound != null)
            audioSource.PlayOneShot(closeSound);
    }

    private IEnumerator SlideDoor(bool opening, float speed)
    {
        Vector3 leftStart = doorHinge.position;
        Vector3 rightStart = rightLeaf != null ? rightLeaf.position : Vector3.zero;
        Vector3 leftTarget = leftClosedPosition - slideAxis * (opening ? slideDistance : 0f);
        Vector3 rightTarget = rightClosedPosition + slideAxis * (opening ? slideDistance : 0f);
        float progress = 0f;
        while (progress < 1f)
        {
            progress = Mathf.Min(1f, progress + Time.deltaTime * speed);
            float t = Mathf.SmoothStep(0f, 1f, progress);
            doorHinge.position = Vector3.LerpUnclamped(leftStart, leftTarget, t);
            if (rightLeaf != null) rightLeaf.position = Vector3.LerpUnclamped(rightStart, rightTarget, t);
            yield return null;
        }
        doorHinge.position = leftTarget;
        if (rightLeaf != null) rightLeaf.position = rightTarget;
        doorCoroutine = null;
        if (!opening && closeSound != null) audioSource.PlayOneShot(closeSound);
    }

    private void BuildPrompt()
    {
        if (interactionUI == null)
            return;

        TMP_Text keyLabel = interactionUI.GetComponent<TMP_Text>();
        if (keyLabel == null)
        {
            Debug.LogWarning(
                "DoorInteraction: Interaction UI에 TMP 텍스트를 연결해 주세요.",
                this
            );
            return;
        }

        Transform canvas = interactionUI.transform.parent;
        if (canvas == null)
            return;

        GameObject oldKeyObject = interactionUI;

        GameObject border = NewImage(
            "F Key Prompt",
            canvas,
            new Color(0.72f, 0.76f, 0.79f, 0.9f)
        );

        RectTransform borderRect = border.GetComponent<RectTransform>();
        borderRect.anchorMin = borderRect.anchorMax = new Vector2(0.5f, 0.5f);
        borderRect.anchoredPosition = new Vector2(0f, -82f);
        borderRect.sizeDelta = new Vector2(34f, 34f);

        GameObject keyBackground = NewImage(
            "Key Background",
            border.transform,
            new Color(0.12f, 0.14f, 0.17f, 1f)
        );

        RectTransform backgroundRect =
            keyBackground.GetComponent<RectTransform>();

        backgroundRect.anchorMin = Vector2.zero;
        backgroundRect.anchorMax = Vector2.one;
        backgroundRect.offsetMin = new Vector2(1.5f, 1.5f);
        backgroundRect.offsetMax = new Vector2(-1.5f, -1.5f);

        oldKeyObject.transform.SetParent(keyBackground.transform, false);
        oldKeyObject.SetActive(true);

        RectTransform keyRect = oldKeyObject.GetComponent<RectTransform>();
        keyRect.anchorMin = Vector2.zero;
        keyRect.anchorMax = Vector2.one;
        keyRect.offsetMin = Vector2.zero;
        keyRect.offsetMax = Vector2.zero;

        keyLabel.text = "F";
        keyLabel.fontSize = 21f;
        keyLabel.color = Color.white;
        keyLabel.alignment = TextAlignmentOptions.Center;
        keyLabel.raycastTarget = false;

        interactionUI = border;
        border.SetActive(false);
    }

    private static GameObject NewImage(
        string objectName,
        Transform parent,
        Color color
    )
    {
        GameObject go = new GameObject(
            objectName,
            typeof(RectTransform),
            typeof(Image)
        );

        go.transform.SetParent(parent, false);

        Image image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;

        return go;
    }
}