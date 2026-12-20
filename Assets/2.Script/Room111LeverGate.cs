using UnityEngine;
using UnityEngine.AI;
using Unity.AI.Navigation;

// The long Room111 variant uses two players: one holds the exterior lever while
// the other crosses the raised wall and collects the clue.
public sealed class Room111LeverGate : MonoBehaviour
{
    public int NetworkId { get; private set; } = 1;
    public Vector3 LeverPosition => lever.position;
    // Align the passage with the original moving entrance on the south side.
    private const float PassageZ = -2.9f;
    private const float PassageClearHeight = 3.3f;
    public Vector3 EmergencyPosition => transform.TransformPoint(new Vector3(-15.4f, 0f, PassageZ));

    private Transform lever;
    private Transform emergencyLever;
    private Transform wall;
    private Vector3 closedPosition;
    private bool raised;
    private bool wasHolding;
    private float nextHeartbeat;
    private Transform emergencyDoor;
    private Transform entrancePanel;
    private Vector3 entranceClosedPosition;
    private Transform entranceBacking;
    private Vector3 backingClosedPosition;
    private bool emergencyOpen;
    private float emergencyUntil;
    private AudioSource wallAudio;
    private AudioClip raiseClip;
    private AudioClip lowerClip;

    public void ApplyEmergencyState(bool open) { emergencyOpen = open; }

    public void Initialize(int id)
    {
        NetworkId = id;
    }

    private void Awake()
    {
        lever = transform.Find("Lever");
        emergencyLever = transform.Find("Lever (1)");
        if (emergencyLever == null)
            Debug.LogWarning("[Room111LeverGate] Interior emergency lever is missing.", this);
        wall = transform.Find("Lift wall 1");
        entrancePanel = wall.Find("Lift entrance panel");
        entranceClosedPosition = entrancePanel.localPosition;
        entranceBacking = wall.Find("SM_Wall (19)");
        backingClosedPosition = entranceBacking.localPosition;
        entranceBacking.gameObject.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
        // The imported wall model has no collider. Give its moving mesh a
        // physical barrier and exclude it from the static navigation bake.
        entrancePanel.gameObject.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
        foreach (MeshFilter mesh in entrancePanel.GetComponentsInChildren<MeshFilter>())
        {
            if (mesh.sharedMesh == null || mesh.GetComponent<Collider>() != null) continue;
            BoxCollider collider = mesh.gameObject.AddComponent<BoxCollider>();
            collider.center = mesh.sharedMesh.bounds.center;
            collider.size = mesh.sharedMesh.bounds.size;
        }
        closedPosition = wall.localPosition;
        wallAudio = wall.gameObject.AddComponent<AudioSource>();
        wallAudio.playOnAwake = false;
        wallAudio.spatialBlend = 1f;
        wallAudio.rolloffMode = AudioRolloffMode.Logarithmic;
        wallAudio.minDistance = 12f;
        wallAudio.maxDistance = 36f;
        wallAudio.dopplerLevel = 0f;
        raiseClip = Resources.Load<AudioClip>("Audio/Props/LeverWallRaiseThump");
        lowerClip = Resources.Load<AudioClip>("Audio/Props/LeverWallLowerCreak");
        if (raiseClip == null || lowerClip == null)
            Debug.LogWarning("[Room111LeverGate] Wall movement sounds are missing from Resources.", this);
        wall.gameObject.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
        var obstacle = wall.gameObject.AddComponent<NavMeshObstacle>();
        obstacle.shape = NavMeshObstacleShape.Box;
        obstacle.size = new Vector3(20f, 6.67f, 9.5f);
        obstacle.center = Vector3.up * 3.335f;
        obstacle.carving = true;
        obstacle.carveOnlyStationary = false;
        // Cut a separate, straight escape passage through the thick lifting core.
        obstacle.enabled = false;
        Transform core = wall.Find("Solid lift core");
        if (core != null)
        {
            core.gameObject.SetActive(false);
            Material material = core.GetComponent<Renderer>().sharedMaterial;
            CreateBlock("Escape passage left", wall, new Vector3(-0.2f, 3.32f, -4.31f),
                new Vector3(19.6f, 6.64f, 0.62f), material, true);
            CreateBlock("Escape passage right", wall, new Vector3(-0.2f, 3.32f, 1.41f),
                new Vector3(19.6f, 6.64f, 6.42f), material, true);
            CreateBlock("Escape passage ceiling", wall,
                new Vector3(-0.2f, (6.64f + PassageClearHeight) * 0.5f, PassageZ),
                new Vector3(19.6f, 6.64f - PassageClearHeight, 2.2f), material, true);
            // Keep the support collider below the room's grate floor so the
            // two coplanar surfaces do not flicker when the passage opens.
            CreateBlock("Escape passage floor", transform, new Vector3(-5.2f, -0.15f, PassageZ),
                new Vector3(20.4f, 0.2f, 2.2f), material, false);
            emergencyDoor = CreateBlock("Emergency exit", transform,
                new Vector3(-15.1f, PassageClearHeight * 0.5f, PassageZ),
                new Vector3(0.2f, PassageClearHeight, 2.2f), material, true);
        }
    }

    private static Transform CreateBlock(string name, Transform parent, Vector3 position,
        Vector3 size, Material material, bool carve)
    {
        GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
        block.name = name;
        block.transform.SetParent(parent, false);
        block.transform.localPosition = position;
        block.transform.localScale = size;
        block.GetComponent<Renderer>().sharedMaterial = material;
        if (carve)
        {
            block.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
            NavMeshObstacle blocker = block.AddComponent<NavMeshObstacle>();
            blocker.shape = NavMeshObstacleShape.Box;
            blocker.size = Vector3.one;
            blocker.carving = true;
            blocker.carveOnlyStationary = false;
        }
        return block.transform;
    }

    private void Update()
    {
        NetworkClient network = NetworkClient.Instance;
        Transform player = network != null ? network.localPlayerTransform : null;
        PlayerController controller = player != null ? player.GetComponent<PlayerController>() : null;
        bool alive = controller != null && !controller.IsDeadState;
        Vector3 local = player != null ? transform.InverseTransformPoint(player.position) : Vector3.zero;
        bool insideExit = alive && IsNearEmergencyLever(player);
        if (insideExit && Cursor.lockState == CursorLockMode.Locked && Input.GetKeyDown(KeyCode.F))
        {
            if (network.offlineMode) { emergencyOpen = true; emergencyUntil = Time.unscaledTime + 10f; }
            else network.SendPropUse("EmergencyExit", NetworkId, true);
        }
        if (network != null && network.offlineMode && emergencyOpen && Time.unscaledTime >= emergencyUntil)
        {
            if (alive && local.x > -16.5f && local.x < 6f && Mathf.Abs(local.z - PassageZ) < 1.6f)
                emergencyUntil = Time.unscaledTime + 1f;
            else emergencyOpen = false;
        }
        if (emergencyDoor != null)
            emergencyDoor.localPosition = Vector3.MoveTowards(emergencyDoor.localPosition,
                new Vector3(-15.1f, PassageClearHeight * 0.5f +
                    (emergencyOpen || raised ? PassageClearHeight + 0.2f : 0f), PassageZ),
                Time.deltaTime * 7f);
        // The front panel is part of the main lift. Raise it independently
        // when the interior emergency exit is in use.
        entrancePanel.localPosition = Vector3.MoveTowards(entrancePanel.localPosition,
            entranceClosedPosition + Vector3.up * (emergencyOpen ? PassageClearHeight + 0.2f : 0f),
            Time.deltaTime * 7f);
        entranceBacking.localPosition = Vector3.MoveTowards(entranceBacking.localPosition,
            backingClosedPosition + Vector3.up * (emergencyOpen ? PassageClearHeight + 0.2f : 0f),
            Time.deltaTime * 7f);
        bool inRange = player != null &&
            Vector2.Distance(new Vector2(player.position.x, player.position.z),
                new Vector2(LeverPosition.x, LeverPosition.z)) <= 2.7f;
        bool holding = alive && inRange && Cursor.lockState == CursorLockMode.Locked && Input.GetKey(KeyCode.F);
        if (network == null || network.offlineMode)
        {
            bool insideX = local.x < 5f || (local.x < 5.55f && Mathf.Abs(local.z - PassageZ) < 2.4f);
            bool occupied = controller != null && !controller.IsFullyDeadState &&
                local.x > -15.9f && insideX && Mathf.Abs(local.z) < 5.05f && Mathf.Abs(local.y) < 3f;
            ApplyServerState(holding || (raised && occupied));
        }
        else if (holding && (Time.unscaledTime >= nextHeartbeat || !wasHolding))
        {
            network.SendPropUse("Lever", NetworkId, true);
            nextHeartbeat = Time.unscaledTime + 0.15f;
        }
        else if (!holding && wasHolding)
            network.SendPropUse("Lever", NetworkId, false);
        wasHolding = holding;

        float lift = raised ? 5f : 0f;
        wall.localPosition = Vector3.MoveTowards(wall.localPosition,
            closedPosition + Vector3.up * lift, Time.deltaTime * 7f);
    }

    public void ApplyServerState(bool active, bool restoring = false)
    {
        if (raised == active) return;
        raised = active;
        AudioClip clip = active ? raiseClip : lowerClip;
        if (!restoring && clip != null)
        {
            wallAudio.Stop();
            wallAudio.PlayOneShot(clip, 1f);
        }
    }

    private bool IsNearEmergencyLever(Transform player)
    {
        if (player == null || emergencyLever == null ||
            transform.InverseTransformPoint(player.position).x > -15.2f) return false;
        Vector3 target = emergencyLever.position;
        return Vector2.Distance(new Vector2(player.position.x, player.position.z),
            new Vector2(target.x, target.z)) <= 2.7f;
    }

    private void OnGUI()
    {
        NetworkClient network = NetworkClient.Instance;
        Transform player = network != null ? network.localPlayerTransform : null;
        if (IsNearEmergencyLever(player))
            InteractionPrompt.Draw(emergencyOpen ? "" : "F",
                emergencyOpen ? "비상 통로 열림" : "비상 통로 열기 (10초)");
        if (player == null || Vector3.Distance(player.position, LeverPosition) > 2.8f) return;
        InteractionPrompt.Draw("F", "누르고 있으면 벽이 올라갑니다");
    }
}
