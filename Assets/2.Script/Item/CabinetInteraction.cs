using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// A reusable two-door cabinet. The map generator may assign one hidden pickup.
[DisallowMultipleComponent]
public class CabinetInteraction : MonoBehaviour
{
    private static readonly HashSet<CabinetInteraction> Cabinets = new HashSet<CabinetInteraction>();
    private static int lastUseFrame = -1;
    private static int closestFrame = -1;
    private static CabinetInteraction closestThisFrame;

    [Min(0.5f)] public float interactionRange = 2.6f;
    [Min(0.05f)] public float openDuration = 0.45f;
    [Range(30f, 150f)] public float openAngle = 105f;
    public Transform leftHinge;
    public Transform rightHinge;
    public Transform rewardPoint;
    public bool IsWardrobe { get; private set; }
    public bool CanReceiveReward => !IsWardrobe;
    public int NetworkId { get; set; }
    public int RewardId => rewardItem != null ? rewardItem.itemId : 0;

    private GameObject reward;
    private PotionItem rewardItem;
    private Coroutine doorMotion;
    private Quaternion leftClosedRotation = Quaternion.identity;
    private Quaternion rightClosedRotation = Quaternion.identity;
    private Transform secondLeftHinge;
    private Transform secondRightHinge;
    private Quaternion secondLeftClosedRotation = Quaternion.identity;
    private Quaternion secondRightClosedRotation = Quaternion.identity;
    private bool isOpen;
    private bool openedOnce;
    private AudioSource wardrobeAudio;
    private AudioClip wardrobeOpenSound;
    private AudioClip wardrobeCloseSound;
    private string feedback;
    private float feedbackUntil;

    public Vector3 RewardPosition => rewardPoint != null ? rewardPoint.position :
        transform.TransformPoint(new Vector3(0f, 1.05f, 0.12f));

    public void ResetRespawnReward(GameObject item)
    {
        openedOnce = false;
        feedbackUntil = 0f;
        ApplyServerState(false, true);
        SetReward(item);
    }

    private void OnEnable()
    {
        Cabinets.Add(this);
        closestFrame = -1;
    }

    private void OnDisable()
    {
        Cabinets.Remove(this);
        closestFrame = -1;
        if (doorMotion != null) StopCoroutine(doorMotion);
        doorMotion = null;
    }

    public void ConfigureWardrobe(Transform[] leftDoors, Transform[] rightDoors,
        Transform[] secondLeftDoors, Transform[] secondRightDoors)
    {
        // The FBX contains one closed cabinet (.003) and one open cabinet (.004).
        // DoorL is on the physical right of each cabinet; DoorR is on the left.
        leftHinge = CreateHinge(leftDoors, false);
        rightHinge = CreateHinge(rightDoors, true);
        secondLeftHinge = CreateHinge(secondLeftDoors, false, true);
        secondRightHinge = CreateHinge(secondRightDoors, true, true);
        if (leftHinge == null || rightHinge == null ||
            secondLeftHinge == null || secondRightHinge == null) return;
        IsWardrobe = true;
        leftClosedRotation = leftHinge.localRotation;
        rightClosedRotation = rightHinge.localRotation;
        // The second pair starts at 90 degrees in the imported model. Close it
        // before play so both cabinets share the same initial closed state.
        secondLeftClosedRotation = Quaternion.Euler(0f, -90f, 0f);
        secondRightClosedRotation = Quaternion.Euler(0f, 90f, 0f);
        secondLeftHinge.localRotation = secondLeftClosedRotation;
        secondRightHinge.localRotation = secondRightClosedRotation;
        // In the 312 room placement, the .003 body is the player's left cabinet.
        rewardPoint = new GameObject("Left wardrobe reward point").transform;
        rewardPoint.SetParent(transform, false);
        rewardPoint.localPosition = new Vector3(
            (leftHinge.localPosition.x + rightHinge.localPosition.x) * 0.5f - 0.15f,
            1.15f, leftHinge.localPosition.z - 0.29f);
        openAngle = 95f;
        wardrobeOpenSound = Resources.Load<AudioClip>("Audio/Props/WardrobeOpen");
        wardrobeCloseSound = Resources.Load<AudioClip>("Audio/Props/WardrobeClose");
        wardrobeAudio = GetComponent<AudioSource>();
        if (wardrobeAudio == null) wardrobeAudio = gameObject.AddComponent<AudioSource>();
        wardrobeAudio.playOnAwake = false;
        wardrobeAudio.spatialBlend = 1f;
        wardrobeAudio.minDistance = 2f;
        wardrobeAudio.maxDistance = 12f;
        wardrobeAudio.dopplerLevel = 0f;
    }

    private Transform CreateHinge(Transform[] doors, bool left, bool startsOpen = false)
    {
        if (doors == null || doors.Length == 0) return null;
        Vector3 min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Vector3 max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        foreach (Transform door in doors)
        {
            MeshFilter mesh = door != null ? door.GetComponent<MeshFilter>() : null;
            if (mesh == null || mesh.sharedMesh == null) return null;
            Bounds local = mesh.sharedMesh.bounds;
            for (int x = 0; x < 2; x++)
            for (int y = 0; y < 2; y++)
            for (int z = 0; z < 2; z++)
            {
                Vector3 corner = transform.InverseTransformPoint(door.TransformPoint(new Vector3(
                    x == 0 ? local.min.x : local.max.x,
                    y == 0 ? local.min.y : local.max.y,
                    z == 0 ? local.min.z : local.max.z)));
                min = Vector3.Min(min, corner);
                max = Vector3.Max(max, corner);
            }
        }
        GameObject pivot = new GameObject(left ? "Left wardrobe hinge" : "Right wardrobe hinge");
        pivot.transform.SetParent(transform, false);
        pivot.transform.localPosition = new Vector3(left ? min.x : max.x,
            (min.y + max.y) * 0.5f, startsOpen ? min.z : (min.z + max.z) * 0.5f);
        foreach (Transform door in doors) door.SetParent(pivot.transform, true);
        return pivot.transform;
    }

    public void SetReward(GameObject item)
    {
        reward = item;
        rewardItem = item != null ? item.GetComponent<PotionItem>() : null;
        if (reward == null) return;
        reward.transform.position = RewardPosition;
        if (IsWardrobe)
        {
            // Item prefabs have different pivots and visual offsets. Rest the
            // lowest visible point on the shelf instead of placing the pivot there.
            float visualBottom = float.PositiveInfinity;
            foreach (Renderer renderer in reward.GetComponentsInChildren<Renderer>(true))
                if (renderer.enabled && renderer.gameObject.activeInHierarchy)
                    visualBottom = Mathf.Min(visualBottom, renderer.bounds.min.y);
            if (!float.IsPositiveInfinity(visualBottom))
                reward.transform.position += Vector3.up * (RewardPosition.y + 0.01f - visualBottom);
        }

        // Keep the item on the inner shelf, but allow pickup from in front of the doors.
        SphereCollider reach = reward.AddComponent<SphereCollider>();
        reach.isTrigger = true;
        Vector3 front = IsWardrobe && rewardPoint != null
            ? rewardPoint.localPosition + new Vector3(0f, 0f, 0.7f)
            : new Vector3(0f, 1.05f, 0.75f);
        reach.center = reward.transform.InverseTransformPoint(transform.TransformPoint(front));
        Vector3 scale = reward.transform.lossyScale;
        float maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        reach.radius = 0.8f / Mathf.Max(0.01f, maxScale);
        reward.SetActive(false);
    }

    private void Update()
    {
        if (SlidingDoorInteraction.BlocksOtherInteraction) return;
        if (!Input.GetKeyDown(KeyCode.F) || lastUseFrame == Time.frameCount ||
            ItemPickupInteraction.BlocksDoorInteraction || ClosestCabinet() != this) return;

        lastUseFrame = Time.frameCount;
        if (NetworkClient.Instance != null && !NetworkClient.Instance.offlineMode)
        {
            NetworkClient.Instance.SendPropUse("Cabinet", NetworkId, !isOpen);
            return;
        }
        ApplyServerState(!isOpen);
    }

    public void ApplyServerState(bool opening, bool restoring = false, bool showFeedback = true)
    {
        bool changed = isOpen != opening;
        isOpen = opening;
        closestFrame = -1;
        if (doorMotion != null) StopCoroutine(doorMotion);
        if (!isOpen && reward != null && (rewardItem == null || !rewardItem.IsPicked))
            reward.SetActive(false);
        bool playSound = IsWardrobe && changed && !restoring;
        if (playSound && opening && wardrobeOpenSound != null)
            wardrobeAudio.PlayOneShot(wardrobeOpenSound, 0.75f);
        doorMotion = StartCoroutine(AnimateDoors(isOpen, playSound, showFeedback));
    }

    private IEnumerator AnimateDoors(bool opening, bool playSound, bool showFeedback)
    {
        Quaternion leftStart = leftHinge != null ? leftHinge.localRotation : Quaternion.identity;
        Quaternion rightStart = rightHinge != null ? rightHinge.localRotation : Quaternion.identity;
        Quaternion secondLeftStart = secondLeftHinge != null ? secondLeftHinge.localRotation : Quaternion.identity;
        Quaternion secondRightStart = secondRightHinge != null ? secondRightHinge.localRotation : Quaternion.identity;
        Quaternion leftTarget = leftClosedRotation * Quaternion.Euler(0f,
            opening ? (IsWardrobe ? openAngle : -openAngle) : 0f, 0f);
        Quaternion rightTarget = rightClosedRotation * Quaternion.Euler(0f,
            opening ? (IsWardrobe ? -openAngle : openAngle) : 0f, 0f);
        Quaternion secondLeftTarget = opening ? Quaternion.identity : secondLeftClosedRotation;
        Quaternion secondRightTarget = opening ? Quaternion.identity : secondRightClosedRotation;
        float elapsed = 0f;
        while (elapsed < openDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / openDuration));
            if (leftHinge != null) leftHinge.localRotation = Quaternion.Slerp(leftStart, leftTarget, t);
            if (rightHinge != null) rightHinge.localRotation = Quaternion.Slerp(rightStart, rightTarget, t);
            if (secondLeftHinge != null) secondLeftHinge.localRotation =
                Quaternion.Slerp(secondLeftStart, secondLeftTarget, t);
            if (secondRightHinge != null) secondRightHinge.localRotation =
                Quaternion.Slerp(secondRightStart, secondRightTarget, t);
            yield return null;
        }
        if (leftHinge != null) leftHinge.localRotation = leftTarget;
        if (rightHinge != null) rightHinge.localRotation = rightTarget;
        if (secondLeftHinge != null) secondLeftHinge.localRotation = secondLeftTarget;
        if (secondRightHinge != null) secondRightHinge.localRotation = secondRightTarget;
        doorMotion = null;
        if (!opening)
        {
            if (playSound && wardrobeCloseSound != null)
                wardrobeAudio.PlayOneShot(wardrobeCloseSound, 0.75f);
            yield break;
        }

        if (reward != null && (rewardItem == null || !rewardItem.IsPicked))
            reward.SetActive(true);
        if (!openedOnce)
        {
            openedOnce = true;
            feedback = reward != null ? "아이템 발견" : "비어 있음";
            if (showFeedback) feedbackUntil = Time.time + 1.5f;
        }
    }

    private void OnGUI()
    {
        if (SlidingDoorInteraction.BlocksOtherInteraction) return;
        if (ItemPickupInteraction.BlocksDoorInteraction) return;
        if (ClosestCabinet() == this)
            InteractionPrompt.Draw("F", IsWardrobe ? (isOpen ? "옷장 닫기" : "옷장 열기") :
                (isOpen ? "캐비닛 닫기" : "캐비닛 열기"));
        else if (Time.time < feedbackUntil)
            InteractionPrompt.Draw(feedback);
    }

    public static bool BlocksOtherInteraction => lastUseFrame == Time.frameCount ||
        (ClosestCabinet() != null && !ItemPickupInteraction.BlocksDoorInteraction);

    private static CabinetInteraction ClosestCabinet()
    {
        if (closestFrame == Time.frameCount) return closestThisFrame;
        closestFrame = Time.frameCount;
        closestThisFrame = null;
        NetworkClient network = NetworkClient.Instance;
        if (network == null || network.localPlayerTransform == null ||
            (!network.offlineMode && (!network.GameStarted || !network.IsConnected)) ||
            Cursor.lockState != CursorLockMode.Locked ||
            (ClueManager.instance != null && ClueManager.instance.IsEnding)) return null;
        Transform player = network.localPlayerTransform;
        PlayerController controller = player.GetComponent<PlayerController>();
        if (controller == null || !controller.isLocalPlayer || controller.IsDeadState) return null;

        float nearest = float.PositiveInfinity;
        foreach (CabinetInteraction cabinet in Cabinets)
        {
            if (cabinet == null || !cabinet.isActiveAndEnabled) continue;
            Vector3 front = cabinet.transform.TransformPoint(new Vector3(0f, 1f, 0.4f));
            float distance = (front - player.position).sqrMagnitude;
            if (distance > cabinet.interactionRange * cabinet.interactionRange || distance >= nearest) continue;
            nearest = distance;
            closestThisFrame = cabinet;
        }
        return closestThisFrame;
    }
}
