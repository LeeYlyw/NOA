using UnityEngine;
using UnityEngine.AI;
using Unity.AI.Navigation;

// The long Room111 variant uses two players: one holds the exterior lever while
// the other crosses the raised wall and collects the clue.
public sealed class Room111LeverGate : MonoBehaviour
{
    public int NetworkId { get; private set; } = 1;
    public Vector3 LeverPosition => transform.TransformPoint(new Vector3(7.5f, 1.2f, -5.45f));

    private readonly Vector3[] blockCenters = {
        new Vector3(-12.5f, 1.8f, 0f),
        new Vector3(-7.5f, 1.8f, 0f),
        new Vector3(-2.5f, 1.8f, 0f),
        new Vector3(2.5f, 1.8f, 0f)
    };
    private Transform[] blocks;
    private Vector3[] closedPositions;
    private bool raised;
    private bool wasHolding;
    private float nextHeartbeat;
    private Material wallMaterial;

    public void Initialize(int id)
    {
        NetworkId = id;
    }

    private void Awake()
    {
        // The old east door is a logical navigation ID only. Its visible leaf,
        // collider and F interaction are removed by disabling its GameObject.
        Transform oldDoor = transform.Find("door (1)");
        if (oldDoor != null) oldDoor.gameObject.SetActive(false);
        Transform lever = transform.Find("Lever");
        if (lever != null)
        {
            Vector3 position = lever.localPosition;
            position.x = 7.5f;
            position.z = -5.45f;
            lever.localPosition = position;
        }

        // Open the south wall next to the lever so both players can enter the
        // first chamber. The removed east opening is sealed by a solid wall.
        foreach (Transform child in transform)
            if (child.name == "SM_Wall (20)" ||
                child.name == "SM_MWall03-350x350-1 (34)" ||
                child.name == "SM_MWall03-350x350-1 (40)")
                child.gameObject.SetActive(false);

        Renderer source = GetComponentInChildren<Renderer>();
        if (source != null) wallMaterial = source.sharedMaterial;
        CreateWall("Sealed east doorway", new Vector3(9.95f, 1.8f, -2.36f),
            new Vector3(0.5f, 3.6f, 3.5f), false);
        CreateWall("South entrance left", new Vector3(2.25f, 1.8f, -5f),
            new Vector3(4.5f, 3.6f, 0.5f), false);
        CreateWall("South entrance right", new Vector3(8.25f, 1.8f, -5f),
            new Vector3(3.5f, 3.6f, 0.5f), false);

        blocks = new Transform[blockCenters.Length];
        closedPositions = new Vector3[blocks.Length];
        for (int i = 0; i < blocks.Length; i++)
        {
            blocks[i] = CreateWall("Lift wall " + (i + 1), blockCenters[i],
                new Vector3(5f, 3.6f, 9.2f), true);
            closedPositions[i] = blocks[i].localPosition;
        }
    }

    private Transform CreateWall(string label, Vector3 position, Vector3 scale, bool moving)
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = label;
        cube.transform.SetParent(transform, false);
        cube.transform.localPosition = position;
        cube.transform.localScale = scale;
        if (wallMaterial != null) cube.GetComponent<Renderer>().sharedMaterial = wallMaterial;
        if (moving)
        {
            // Bake the floor below the gate; the obstacle supplies its live collision.
            NavMeshModifier modifier = cube.AddComponent<NavMeshModifier>();
            modifier.ignoreFromBuild = true;
            NavMeshObstacle obstacle = cube.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.carving = true;
            obstacle.carveOnlyStationary = false;
        }
        return cube.transform;
    }

    private void Update()
    {
        NetworkClient network = NetworkClient.Instance;
        Transform player = network != null ? network.localPlayerTransform : null;
        bool inRange = player != null &&
            Vector2.Distance(new Vector2(player.position.x, player.position.z),
                new Vector2(LeverPosition.x, LeverPosition.z)) <= 2.7f;
        bool holding = inRange && Input.GetKey(KeyCode.F);
        if (network == null || network.offlineMode)
            ApplyServerState(holding);
        else if (holding && (Time.unscaledTime >= nextHeartbeat || !wasHolding))
        {
            network.SendPropUse("Lever", NetworkId, true);
            nextHeartbeat = Time.unscaledTime + 0.15f;
        }
        else if (!holding && wasHolding)
            network.SendPropUse("Lever", NetworkId, false);
        wasHolding = holding;

        float lift = raised ? 5f : 0f;
        for (int i = 0; i < blocks.Length; i++)
        {
            Vector3 target = closedPositions[i] + Vector3.up * lift;
            blocks[i].localPosition = Vector3.MoveTowards(blocks[i].localPosition, target,
                Time.deltaTime * 7f);
        }
    }

    public void ApplyServerState(bool active) { raised = active; }

    private void OnGUI()
    {
        NetworkClient network = NetworkClient.Instance;
        Transform player = network != null ? network.localPlayerTransform : null;
        if (player == null || Vector3.Distance(player.position, LeverPosition) > 2.8f) return;
        GUI.Label(new Rect(Screen.width * 0.5f - 95f, Screen.height * 0.64f, 230f, 28f),
            "F를 누르고 있으면 벽이 올라갑니다");
    }
}
