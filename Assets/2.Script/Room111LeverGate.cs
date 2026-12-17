using UnityEngine;
using UnityEngine.AI;
using Unity.AI.Navigation;

// The long Room111 variant uses two players: one holds the exterior lever while
// the other crosses the raised wall and collects the clue.
public sealed class Room111LeverGate : MonoBehaviour
{
    public int NetworkId { get; private set; } = 1;
    public Vector3 LeverPosition => transform.TransformPoint(new Vector3(7.5f, 1.2f, -5.45f));

    private Transform[] blocks;
    private Vector3[] closedPositions;
    private bool raised;
    private bool wasHolding;
    private float nextHeartbeat;

    public void Initialize(int id)
    {
        NetworkId = id;
    }

    private void Awake()
    {
        // These meshes and colliders are serialized in the prefab, so the room
        // is visibly blocked in prefab mode before the scene is played.
        blocks = new Transform[4];
        closedPositions = new Vector3[blocks.Length];
        for (int i = 0; i < blocks.Length; i++)
        {
            blocks[i] = transform.Find("Lift wall " + (i + 1));
            if (blocks[i] == null) { enabled = false; return; }
            closedPositions[i] = blocks[i].localPosition;
            NavMeshModifier modifier = blocks[i].GetComponent<NavMeshModifier>();
            if (modifier == null) modifier = blocks[i].gameObject.AddComponent<NavMeshModifier>();
            modifier.ignoreFromBuild = true;
            NavMeshObstacle obstacle = blocks[i].GetComponent<NavMeshObstacle>();
            if (obstacle == null) obstacle = blocks[i].gameObject.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.size = new Vector3(5f, 6.67f, 9.2f);
            obstacle.center = new Vector3(0.25f, 3.335f, 0f);
            obstacle.carving = true;
            obstacle.carveOnlyStationary = false;
        }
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
