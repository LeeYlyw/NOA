using UnityEngine;

public class PotionItem : MonoBehaviour
{
    [Header("Network")]
    public int itemId = 1;
    private bool isPicked = false;
    // 캐비닛을 다시 열 때 이미 획득한 아이템이 나타나지 않도록 상태만 공개한다.
    public bool IsPicked => isPicked;
    // Locked mission clues remain in the world for role-based detection.
    public bool PickupUnlocked { get; private set; } = true;
    private bool isRequestingPickup = false;
    private InventoryManager requestingInventory;
    private float nextPickupAttemptAt;
    private float pickupRequestSentAt;
    private PlayerController nearbyLocalPlayer;
    private float lastContactAt = -100f;
    private bool hasInteractionPosition;
    private Vector3 interactionPosition;
    private float proximityInteractionRadius;

    [Header("Item Data")]
    public ItemData itemData;
    public PlayerController NearbyLocalPlayer => nearbyLocalPlayer;
    public Vector3 ServerPickupPosition => hasInteractionPosition ? interactionPosition : transform.position;

    public void SetPickupUnlocked(bool unlocked)
    {
        PickupUnlocked = unlocked;
        if (!unlocked)
        {
            nearbyLocalPlayer = null;
            ItemPickupInteraction.Unregister(this);
        }
    }

    public void SetInteractionPosition(Vector3 position)
    {
        interactionPosition = position;
        hasInteractionPosition = true;
    }

    public void SetProximityInteraction(float radius)
    {
        proximityInteractionRadius = Mathf.Max(0f, radius);
    }

    private void Awake()
    {
        if (itemData == null || itemData.type == ItemData.ItemType.Clue) return;
        GameplayItemVisuals catalog = GameplayItemVisuals.Instance;
        GameObject prefab = catalog != null ? catalog.ForItem(itemData.type) : null;
        if (prefab == null) return;
        foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
            renderer.enabled = false;
        GameObject visual = GameplayItemVisualBuilder.Attach(prefab, transform, 0.64f);
        if (visual != null)
            InteractionGlow.Apply(visual.GetComponentsInChildren<Renderer>(true),
                new Color(0.38f, 0.68f, 0.76f), 0.28f);
        if (visual != null && itemData.type == ItemData.ItemType.Resurrection)
            foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>(true))
                foreach (Material material in renderer.materials)
                    if (material.HasProperty("_BaseColor"))
                        material.SetColor("_BaseColor", new Color(0.35f, 0.85f, 1f));
    }

    private void Start()
    {
        if (itemData == null || itemData.type == ItemData.ItemType.Clue) return;
        Transform visual = transform.Find("Item visual");
        if (visual != null)
            InteractionGlow.AddPickupRing(transform, visual.GetComponentsInChildren<Renderer>(true),
                new Color(0.25f, 0.9f, 1f));
    }

    private void OnTriggerEnter(Collider other)
    {
        TrackNearbyPlayer(other);
    }

    private void OnTriggerStay(Collider other)
    {
        TrackNearbyPlayer(other);
    }

    private void OnTriggerExit(Collider other)
    {
        PlayerController player = other.GetComponentInParent<PlayerController>();
        if (player != null && player == nearbyLocalPlayer)
        {
            nearbyLocalPlayer = null;
            ItemPickupInteraction.Unregister(this);
        }
    }

    private void OnDisable()
    {
        nearbyLocalPlayer = null;
        ItemPickupInteraction.Unregister(this);
    }

    private void Update()
    {
        NetworkClient network = NetworkClient.Instance;
        if (isRequestingPickup && (network == null ||
            (!network.offlineMode && !network.IsConnected)))
            DenyPickup();
        else if (isRequestingPickup && Time.unscaledTime - pickupRequestSentAt > 3f)
        {
            Debug.LogWarning("[Item] Pickup response timed out for item " + itemId);
            GamePresentation.Ensure().Notify("획득 응답이 지연되고 있습니다. 다시 시도하세요.", null);
            DenyPickup();
        }
        if (proximityInteractionRadius <= 0f || !hasInteractionPosition) return;
        PlayerController player = network != null && network.localPlayerTransform != null
            ? network.localPlayerTransform.GetComponent<PlayerController>() : null;
        Vector3 delta = player != null ? player.transform.position - interactionPosition : Vector3.zero;
        bool inRange = player != null && player.isLocalPlayer && !player.IsDeadState &&
            itemData != null && !isPicked && PickupUnlocked &&
            delta.x * delta.x + delta.z * delta.z <=
                proximityInteractionRadius * proximityInteractionRadius && Mathf.Abs(delta.y) <= 2f;
        if (inRange)
        {
            nearbyLocalPlayer = player;
            lastContactAt = Time.unscaledTime;
            ItemPickupInteraction.Register(this);
        }
        else if (nearbyLocalPlayer != null)
        {
            nearbyLocalPlayer = null;
            ItemPickupInteraction.Unregister(this);
        }
    }

    private void TrackNearbyPlayer(Collider other)
    {
        PlayerController player = other.GetComponent<PlayerController>();
        if (player == null)
            player = other.GetComponentInParent<PlayerController>();
        // CharacterController belongs to the player root, even when the
        // imported character prefab does not carry the Player tag.
        if (player == null || !player.isLocalPlayer || player.IsDeadState || itemData == null || isPicked || !PickupUnlocked)
            return;

        nearbyLocalPlayer = player;
        lastContactAt = Time.unscaledTime;
        ItemPickupInteraction.Register(this);
    }

    public bool CanInteract(PlayerController player)
    {
        if (player != null && hasInteractionPosition && proximityInteractionRadius > 0f)
        {
            Vector3 delta = player.transform.position - interactionPosition;
            if (delta.x * delta.x + delta.z * delta.z >
                    proximityInteractionRadius * proximityInteractionRadius || Mathf.Abs(delta.y) > 2f)
                return false;
        }
        return player != null && player == nearbyLocalPlayer && player.isLocalPlayer &&
            player.gameObject.activeInHierarchy && !player.IsDeadState && gameObject.activeInHierarchy &&
            itemData != null && !isPicked && PickupUnlocked && !isRequestingPickup &&
            (itemId < 5 || itemId > 7 ||
                (player.GetComponent<PlayerRoleSetup>() != null && player.GetComponent<PlayerRoleSetup>().IsDetector)) &&
            Time.unscaledTime - lastContactAt < 0.2f;
    }

    public bool TryPickup(PlayerController player)
    {
        if (!CanInteract(player) || Time.unscaledTime < nextPickupAttemptAt)
            return false;

        nextPickupAttemptAt = Time.unscaledTime + 0.75f;

        if (itemData.type != ItemData.ItemType.Clue)
        {
            requestingInventory = FindObjectOfType<InventoryManager>();
            if (requestingInventory == null || !requestingInventory.TryReservePickup(itemId, itemData))
            {
                Debug.Log("[Item] Inventory is full; pickup remains in the world.");
                GamePresentation.Ensure().Notify("인벤토리를 확인한 뒤 다시 시도하세요.", null);
                return false;
            }
        }

        // STEP 1: 서버로 아이템 습득 요청 패킷만 전송
        if (NetworkClient.Instance != null)
        {
            if (!NetworkClient.Instance.offlineMode &&
                (!NetworkClient.Instance.IsConnected || !NetworkClient.Instance.HasAssignedPlayerId))
            {
                DenyPickup();
                return false;
            }
            isRequestingPickup = true;
            pickupRequestSentAt = Time.unscaledTime;
            if (!NetworkClient.Instance.SendItemPickupRequest(itemId, itemData))
            {
                DenyPickup();
                return false;
            }
            return true;
        }
        DenyPickup();
        return false;
    }

    public void DenyPickup()
    {
        isRequestingPickup = false;
        nextPickupAttemptAt = Time.unscaledTime + 0.75f;
        if (requestingInventory != null) requestingInventory.ReleasePickup(itemId);
        requestingInventory = null;
    }

    private void OnDestroy() { DenyPickup(); }

    // 서버에서 S_ITEM_PICKUP 방송이 오면 호출됨
    public void ApplyServerPickup(int pickedPlayerId)
    {
        if (isPicked) return;

        InventoryManager inventory = requestingInventory;
        isPicked = true;
        DenyPickup();

        bool isLocal = NetworkClient.Instance != null &&
            pickedPlayerId == NetworkClient.Instance.playerId;
        if (isLocal && itemData != null && itemData.type != ItemData.ItemType.Clue)
        {
            if (inventory == null) inventory = FindObjectOfType<InventoryManager>();
            if (inventory == null || !inventory.AddItem(itemData, itemId))
                Debug.LogError("[Item] Server pickup could not be placed in local inventory.");
        }

        gameObject.SetActive(false);
        if (isLocal && itemData != null && itemData.type != ItemData.ItemType.Clue &&
            NetworkClient.Instance.offlineMode)
            NetworkClient.Instance.ScheduleOfflineRespawn(this);
    }


}
