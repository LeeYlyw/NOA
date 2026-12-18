using UnityEngine;
using UnityEngine.AI;
using Unity.AI.Navigation;

// The long Room111 variant uses two players: one holds the exterior lever while
// the other crosses the raised wall and collects the clue.
public sealed class Room111LeverGate : MonoBehaviour
{
    public int NetworkId { get; private set; } = 1;
    public Vector3 LeverPosition => lever.position;

    private Transform lever;
    private Transform wall;
    private Vector3 closedPosition;
    private bool raised;
    private bool wasHolding;
    private float nextHeartbeat;

    public void Initialize(int id)
    {
        NetworkId = id;
    }

    private void Awake()
    {
        lever = transform.Find("Lever");
        wall = transform.Find("Lift wall 1");
        closedPosition = wall.localPosition;
        wall.gameObject.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
        var obstacle = wall.gameObject.AddComponent<NavMeshObstacle>();
        obstacle.shape = NavMeshObstacleShape.Box;
        obstacle.size = new Vector3(20f, 6.67f, 9.5f);
        obstacle.center = Vector3.up * 3.335f;
        obstacle.carving = true;
        obstacle.carveOnlyStationary = false;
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
        wall.localPosition = Vector3.MoveTowards(wall.localPosition,
            closedPosition + Vector3.up * lift, Time.deltaTime * 7f);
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
