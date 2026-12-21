using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Unity.AI.Navigation;

[System.Serializable]
public class RoomData
{
    public GameObject prefab;
    public int sizeX = 1;
    public int sizeZ = 1;
}

public class MapGenerator : MonoBehaviour
{
    [Header("맵 규격 세팅")]
    public int mapSize = 20;
    public float tileSize = 10f;

    [Header("복도 모듈 프리팹 (1:1 매칭용)")]
    public GameObject prefabI;
    public GameObject prefabL;
    public GameObject prefabU;
    public GameObject prefabO;

    [Header("배치할 방 목록")]
    public List<RoomData> roomsToSpawn;
    public GameObject room111LeverPrefab;

    [Header("스폰할 프리팹 설정")]
    public GameObject player1Prefab;
    public GameObject player2Prefab;
    public GameObject player3Prefab;
    public GameObject player4Prefab;
    public GameObject monsterPrefab;
    public GameObject monster2Prefab;
    public GameObject monster3Prefab;
    public GameObject[] itemPrefabs;

    [Header("스폰 설정")]
    public float minMonsterDistance = 30f;

    [Header("Map ambience")]
    [Range(0f, 1f)] public float ambienceVolume = 0.24f;

    [Header("Spawn Clearance")]
    [Min(0.1f)] public float spawnRadius = 0.45f;
    [Min(0.5f)] public float spawnHeight = 1.8f;
    [Range(1, 50)] public int maxGenerationAttempts = 12;

    [Header("복도 랜덤 소품")]
    [Min(0)] public int corridorPropCount = 88;
    public GameObject[] corridorPropPrefabs;
    [Min(0.5f)] public float corridorPropMinSize = 1.6f;
    [Min(0f)] public float corridorPropWallClearance = 0.5f;

    [Header("Runtime Navigation")]
    public NavMeshSurface navMeshSurface;

    // 맵 상태: 0 = 벽/빈공간, 1 = 복도, 2 = 방 내부, 3 = 방 문
    private int[,] map;
    private List<Vector2Int> roomDoors = new List<Vector2Int>();
    private readonly HashSet<long> roomEntranceEdges = new HashSet<long>();
    private readonly List<RoomEntrance> roomEntrances = new List<RoomEntrance>();
    private struct RoomEntrance
    {
        public DoorInteraction Door;
        public Vector3 Center;
        public Vector3 Normal;
        public float Width;
    }
    private List<Vector3> validSpawnPoints = new List<Vector3>();
    private readonly List<Vector3> walkableCenters = new List<Vector3>();
    private readonly List<Vector3> corridorMonsterSpawns = new List<Vector3>();
    private readonly HashSet<Vector2Int> oneByOneRoomCells = new HashSet<Vector2Int>();
    private readonly HashSet<long> openEmptyEdges = new HashSet<long>();
    private readonly List<List<long>> emptyRegionCandidates = new List<List<long>>();
    private readonly List<GameObject> spawnedWalls = new List<GameObject>();
    private readonly List<Bounds> bedVisualBounds = new List<Bounds>();
    private readonly List<GameObject> spawnedEntities = new List<GameObject>();
    private readonly List<DoorInteraction> spawnedDoors = new List<DoorInteraction>();
    // 실제 배치된 방의 상호작용 물체와 숨겨진 아이템을 같은 시드로 고른다.
    private readonly List<ChairInteraction> spawnedChairs = new List<ChairInteraction>();
    private readonly List<CassetteInteraction> spawnedCassettes = new List<CassetteInteraction>();
    // 각 방의 드럼통을 따로 보관해 방마다 보상 하나만 배치한다.
    private readonly List<BarrelInteraction[]> barrelRooms = new List<BarrelInteraction[]>();
    private readonly List<BedInteraction[]> bedRooms = new List<BedInteraction[]>();
    // 방별 캐비닛을 묶어 두고, 보상은 각 방에서 하나에만 넣는다.
    private readonly List<CabinetInteraction[]> cabinetRooms = new List<CabinetInteraction[]>();
    private readonly List<Vector3> room212ItemSpawns = new List<Vector3>();
    private readonly List<Vector3> room212CornerInteractionSpawns = new List<Vector3>();
    private readonly HashSet<int> room212BoxSpawnIndices = new HashSet<int>();
    private readonly List<Transform> room312LowerShelves = new List<Transform>();
    private readonly List<MeshCollider> room312Capsules = new List<MeshCollider>();
    private readonly List<MeshCollider> room313Bookshelves = new List<MeshCollider>();
    private Transform roomsRoot;
    private Transform wallsRoot;
    private Transform gameplayRoot;
    private Transform playersRoot;
    private Transform monstersRoot;
    private Transform puzzleRoot;
    private Transform cluesRoot;
    private Transform itemsRoot;
    private Vector3 puzzleRoomCenter;
    private bool hasPuzzleRoom;
    private readonly Vector3[] powerRoomCenters = new Vector3[3];
    private readonly Vector3[] powerRoomBreakerPositions = new Vector3[3];
    private readonly float[] powerRoomDoorOuterX = new float[3];
    private int powerRoomCount;
    private AudioSource mapAmbience;

    void Start()
    {
        if (NetworkClient.Instance != null && NetworkClient.Instance.offlineMode)
        {
            int seed = NetworkClient.Instance.offlineMapSeed;
            GenerateMap(seed == 0 ? Random.Range(1, 999999) : seed);
        }
    }

    void Update()
    {
        // The result screen pauses gameplay time, but audio would otherwise keep looping.
        if (mapAmbience != null && mapAmbience.isPlaying &&
            ClueManager.instance != null && ClueManager.instance.IsEnding)
            mapAmbience.Stop();
    }

    [ContextMenu("Generate Map")]
    public void GenerateMap(int seed)
    {
        if (!SlidingDoorInteraction.EnsureForScene(gameObject.scene))
        {
            ReportGenerationFailure("Exit door missing");
            return;
        }
        if (ClueManager.instance != null) ClueManager.instance.SetCodeSeed(seed);
        if (mapAmbience != null) mapAmbience.Stop();
        if (mapSize < 5 || tileSize <= 0f || roomsToSpawn == null || roomsToSpawn.Count == 0)
        {
            Debug.LogError("[MapGenerator] Map size, tile size, and room prefabs must be configured.");
            ReportGenerationFailure("Invalid map configuration");
            return;
        }
        for (int i = 0; i < roomsToSpawn.Count; i++)
        {
            if (roomsToSpawn[i] == null || roomsToSpawn[i].prefab == null)
            {
                Debug.LogError($"[MapGenerator] Room entry {i} has a missing prefab; map generation cancelled.");
                ReportGenerationFailure("Missing room prefab");
                return;
            }
        }

        foreach (GameObject entity in spawnedEntities)
            DisposeGeneratedObject(entity);
        spawnedEntities.Clear();

        bool generated = false;
        int selectedSeed = seed;
        int roomFailures = 0, topologyFailures = 0, emptyFailures = 0;
        int openingFailures = 0, spawnFailures = 0, navigationFailures = 0, entityFailures = 0;
        bool retryWithoutProps = false;
        NetworkClient network = NetworkClient.Instance;
        string navigationMask = null;
        for (int attempt = 0; attempt < maxGenerationAttempts; attempt++)
        {
            bool omitProps = retryWithoutProps;
            retryWithoutProps = false;
            foreach (GameObject entity in spawnedEntities)
                DisposeGeneratedObject(entity);
            spawnedEntities.Clear();
            ClearMapChildren();
            roomsRoot = CreateGroup("Rooms", transform);
            wallsRoot = CreateGroup("Corridor Walls", transform);
            selectedSeed = seed + attempt;
            Random.InitState(selectedSeed);
            map = new int[mapSize, mapSize];
            roomDoors.Clear();
            roomEntranceEdges.Clear();
            roomEntrances.Clear();
            oneByOneRoomCells.Clear();
            validSpawnPoints.Clear();
            walkableCenters.Clear();
            corridorMonsterSpawns.Clear();
            openEmptyEdges.Clear();
            emptyRegionCandidates.Clear();
            spawnedWalls.Clear();
            bedVisualBounds.Clear();
            spawnedDoors.Clear();
            // 맵 생성 재시도 시 이전 배치의 의자 목록을 버린다.
            spawnedChairs.Clear();
            spawnedCassettes.Clear();
            barrelRooms.Clear();
            bedRooms.Clear();
            // 맵 생성에 실패해 재시도할 때 이전 방의 캐비닛 참조가 남지 않게 한다.
            cabinetRooms.Clear();
            room212ItemSpawns.Clear();
            room212CornerInteractionSpawns.Clear();
            room212BoxSpawnIndices.Clear();
            room312LowerShelves.Clear();
            room312Capsules.Clear();
            room313Bookshelves.Clear();
            hasPuzzleRoom = false;
            powerRoomCount = 0;

            if (!PlaceRooms()) { roomFailures++; continue; }
            Physics.SyncTransforms();
            BuildFullMaze();
            EnsureGlobalConnectivity();
            LoopDeadEnds();
            if (FindConnectedAreas().Count != 1) { topologyFailures++; continue; }
            if (!OpenEmptyAreasToCorridors()) { emptyFailures++; continue; }

            SpawnPrefabsSafely();
            Physics.SyncTransforms();
            if (!RepairBlockedEmptyOpenings()) { openingFailures++; continue; }
            if (!CollectReachableSpawnPoints() || validSpawnPoints.Count < 12)
            { spawnFailures++; continue; }
            RebuildNavMesh();
            if (!ValidateNavMeshConnectivity() || !ValidatePuzzleRoomAccess() ||
                !ValidatePowerBreakerAccess() || !ValidateRoomDoorAccess()) { navigationFailures++; continue; }
            if (!HasRequiredMonsterSpawns()) { spawnFailures++; continue; }
            // First accept the unchanged layout. Decorative props must never
            // turn a valid map into a failed generation attempt.
            Random.State beforeDecoration = Random.state;
            Transform corridorProps = omitProps ? null : SpawnCorridorProps();
            if (corridorProps != null && corridorProps.childCount > 0)
            {
                if (!ValidateCorridorDecoration(corridorProps))
                {
                    navigationFailures++;
                    continue;
                }
            }
            if (corridorProps == null || corridorProps.childCount == 0)
                Random.state = beforeDecoration;
            Dictionary<string, int> corridorModelCounts = new Dictionary<string, int>();
            if (corridorProps != null)
                foreach (Transform prop in corridorProps)
                {
                    corridorModelCounts.TryGetValue(prop.name, out int count);
                    corridorModelCounts[prop.name] = count + 1;
                }
            Debug.Log($"[MapGenerator] Corridor props: {corridorProps?.childCount ?? 0}/{corridorPropCount} active after navigation checks (seed {selectedSeed}), {corridorModelCounts.Count} distinct models.");
            foreach (KeyValuePair<string, int> entry in corridorModelCounts)
                Debug.Log($"[MapGenerator] Corridor model {entry.Key}: {entry.Value}");
            bool hasDecorations = corridorProps != null && corridorProps.childCount > 0;
            if (network != null) network.RegisterDoors(spawnedDoors.ToArray());
            bool online = network != null && !network.offlineMode && network.IsConnected;
            navigationMask = online ? BuildServerNavigationMask() : null;
            int navigationWidth = Mathf.CeilToInt(mapSize * tileSize);
            if (online && (string.IsNullOrEmpty(navigationMask) ||
                navigationMask.Length != navigationWidth * navigationWidth))
            {
                navigationFailures++;
                if (hasDecorations) { retryWithoutProps = true; attempt--; }
                continue;
            }
            // Entity creation can still fail after the geometry has passed.
            // Retry the same seed without optional props before abandoning it.
            Debug.Log($"[MapGenerator] Seed {selectedSeed}: {roomDoors.Count} rooms, {validSpawnPoints.Count} safe spawn points, {bedVisualBounds.Count} bed visual blockers.");
            if (!SpawnEntities(selectedSeed))
            {
                entityFailures++;
                if (hasDecorations)
                {
                    retryWithoutProps = true;
                    attempt--;
                    Debug.LogWarning($"[MapGenerator] Seed {selectedSeed}: retrying without corridor props after entity spawn failure.");
                }
                continue;
            }

            generated = true;
            break;
        }

        if (!generated)
        {
            ClearMapChildren();
            if (navMeshSurface != null) navMeshSurface.RemoveData();
            Debug.LogError($"[MapGenerator] Seed {seed}: all {maxGenerationAttempts} layout attempts failed " +
                           $"(rooms {roomFailures}, topology {topologyFailures}, empty regions {emptyFailures}, " +
                           $"blocked openings {openingFailures}, spawn points {spawnFailures}, " +
                           $"navigation {navigationFailures}, entities {entityFailures}).");
            ReportGenerationFailure("All map layout attempts failed");
            return;
        }

        AddInteractionMarkers();
        MapMinimap minimap = GetComponent<MapMinimap>();
        if (minimap == null) minimap = gameObject.AddComponent<MapMinimap>();
        int[,] minimapCells = (int[,])map.Clone();
        float minimapOrigin = -(mapSize * tileSize) / 2f + tileSize / 2f;
        foreach (Vector3 center in walkableCenters)
        {
            int x = Mathf.RoundToInt((center.x - minimapOrigin) / tileSize);
            int z = Mathf.RoundToInt((center.z - minimapOrigin) / tileSize);
            if (x >= 0 && z >= 0 && x < mapSize && z < mapSize && minimapCells[x, z] == 0)
                minimapCells[x, z] = 1;
        }
        byte[,] minimapEdges = new byte[mapSize, mapSize];
        Vector2Int[] directions = { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left };
        for (int x = 0; x < mapSize; x++)
        for (int z = 0; z < mapSize; z++)
        {
            if (minimapCells[x, z] == 0) continue;
            Vector2Int cell = new Vector2Int(x, z);
            for (int direction = 0; direction < directions.Length; direction++)
            {
                Vector2Int next = cell + directions[direction];
                if (next.x < 0 || next.y < 0 || next.x >= mapSize || next.y >= mapSize ||
                    minimapCells[next.x, next.y] == 0 || !IsWalkableEdge(cell, next)) continue;
                minimapEdges[x, z] |= (byte)(1 << direction);
            }
        }
        minimap.SetLayout(minimapCells, minimapEdges, tileSize);
        // Every spawned role uses the same movement sound, including remote players.
        foreach (PlayerController player in playersRoot.GetComponentsInChildren<PlayerController>(true))
            if (player.GetComponent<PlayerFootsteps>() == null)
                player.gameObject.AddComponent<PlayerFootsteps>();
        SendServerNavigationMap(selectedSeed, navigationMask);
        StartMapAmbience();
    }

    void StartMapAmbience()
    {
        if (mapAmbience == null)
        {
            GameObject ambienceObject = new GameObject("Map ambience");
            ambienceObject.transform.SetParent(transform, false);
            mapAmbience = ambienceObject.AddComponent<AudioSource>();
            mapAmbience.playOnAwake = false;
            mapAmbience.loop = true;
            mapAmbience.spatialBlend = 0f; // The same background is heard across the whole map.
            mapAmbience.clip = Resources.Load<AudioClip>(
                "Audio/xtremefreddy-scary-ambience-4-traullis-213057");
        }
        if (mapAmbience.clip == null)
        {
            Debug.LogWarning("[MapGenerator] Map ambience clip is missing from Resources/Audio.", this);
            return;
        }
        mapAmbience.volume = ambienceVolume;
        mapAmbience.Play();
    }

    void ReportGenerationFailure(string reason)
    {
        MapMinimap minimap = GetComponent<MapMinimap>();
        if (minimap != null) minimap.ClearLayout();
        foreach (GameObject entity in spawnedEntities)
            DisposeGeneratedObject(entity);
        spawnedEntities.Clear();
        if (gameplayRoot != null) DisposeGeneratedObject(gameplayRoot.gameObject);
        gameplayRoot = null;
        NetworkClient network = NetworkClient.Instance;
        if (network != null) network.ReportMapPreparationFailure(reason);
    }

    // Send the actual baked walkable geometry, rather than asking the C++ server to
    // guess Unity prefab collision from the random seed. Each hex digit describes
    // the four traversable edges of one metre navigation cell.
    void SendServerNavigationMap(int seed, string edgeMask)
    {
        NetworkClient network = NetworkClient.Instance;
        if (network == null || network.offlineMode || !network.IsConnected ||
            !network.HasAssignedPlayerId) return;

        int monsterCount = monster3Prefab != null ? 6 : 2;
        Vector3[] monsterPositions = new Vector3[monsterCount];
        bool[] foundMonster = new bool[monsterCount];
        foreach (GameObject entity in spawnedEntities)
        {
            if (entity == null) continue;
            MonsterNetworkSetup setup = entity.GetComponent<MonsterNetworkSetup>();
            if (setup == null || setup.monsterId < 1 || setup.monsterId > monsterCount) continue;
            monsterPositions[setup.monsterId - 1] = entity.transform.position;
            foundMonster[setup.monsterId - 1] = true;
        }
        bool missingMonster = false;
        for (int i = 0; i < foundMonster.Length; i++) missingMonster |= !foundMonster[i];
        if (missingMonster)
        {
            Debug.LogError("[MapGenerator] Cannot send navigation map without all monster spawns.");
            ReportGenerationFailure("Monster spawn missing from navigation map");
            return;
        }

        const float step = 1f;
        float worldSize = mapSize * tileSize;
        int width = Mathf.CeilToInt(worldSize / step);
        int height = width;
        float origin = -worldSize * 0.5f + step * 0.5f;
        if (string.IsNullOrEmpty(edgeMask) || edgeMask.Length != width * height)
        {
            ReportGenerationFailure("Navigation map could not be built");
            return;
        }
        Vector3 gate = Vector3.zero;
        network.SendNavigationMap(seed, width, height, origin, origin, step,
                                  gate.x, gate.z, 0f,
                                  monsterPositions, edgeMask, spawnedDoors.ToArray());
    }

    string BuildServerNavigationMask()
    {
        // The NavMesh was baked with door leaves disabled. Keep the same
        // doorway geometry in the server grid; live door state blocks it later.
        List<Collider> doorLeaves = new List<Collider>();
        foreach (DoorInteraction door in spawnedDoors)
        {
            if (door == null || door.doorHinge == null) continue;
            foreach (Collider leaf in door.GetLeafColliders())
                if (leaf.enabled && !leaf.isTrigger)
                {
                    leaf.enabled = false;
                    doorLeaves.Add(leaf);
                }
        }
        Physics.SyncTransforms();
        try { return BuildServerNavigationMaskWithoutDoorLeaves(); }
        finally
        {
            foreach (Collider leaf in doorLeaves)
                if (leaf != null) leaf.enabled = true;
            Physics.SyncTransforms();
        }
    }

    string BuildServerNavigationMaskWithoutDoorLeaves()
    {
        const float step = 1f;
        float worldSize = mapSize * tileSize;
        int width = Mathf.CeilToInt(worldSize / step);
        int height = width;
        float origin = -worldSize * 0.5f + step * 0.5f;
        if (width > 200 || height > 200)
        {
            Debug.LogError("[MapGenerator] Navigation map exceeds server grid limit.");
            return null;
        }
        bool[] walkable = new bool[width * height];
        Vector3[] points = new Vector3[walkable.Length];
        for (int z = 0; z < height; z++)
        for (int x = 0; x < width; x++)
        {
            int index = z * width + x;
            Vector3 center = new Vector3(origin + x * step, 0f, origin + z * step);
            if (NavMesh.SamplePosition(center, out NavMeshHit hit, 0.4f, NavMesh.AllAreas) &&
                Vector2.Distance(new Vector2(center.x, center.z),
                                 new Vector2(hit.position.x, hit.position.z)) <= 0.4f &&
                IsMonsterBodyClear(hit.position, 0.65f))
            {
                walkable[index] = true;
                points[index] = hit.position;
            }
        }
        byte[] edges = new byte[walkable.Length];
        for (int z = 0; z < height; z++)
        for (int x = 0; x < width; x++)
        {
            int index = z * width + x;
            if (!walkable[index]) continue;
            if (x + 1 < width && walkable[index + 1] &&
                IsMonsterBodyClear((points[index] + points[index + 1]) * 0.5f, 0.65f) &&
                !NavMesh.Raycast(points[index], points[index + 1], out _, NavMesh.AllAreas))
            {
                edges[index] |= 1;
                edges[index + 1] |= 2;
            }
            if (z + 1 < height && walkable[index + width] &&
                IsMonsterBodyClear((points[index] + points[index + width]) * 0.5f, 0.65f) &&
                !NavMesh.Raycast(points[index], points[index + width], out _, NavMesh.AllAreas))
            {
                edges[index] |= 4;
                edges[index + width] |= 8;
            }
        }
        const string hex = "0123456789ABCDEF";
        System.Text.StringBuilder mask = new System.Text.StringBuilder(edges.Length);
        foreach (byte edge in edges) mask.Append(hex[edge]);
        return mask.ToString();
    }

    void RebuildNavMesh()
    {
        if (navMeshSurface == null)
            navMeshSurface = GetComponent<NavMeshSurface>();

        if (navMeshSurface == null)
            navMeshSurface = gameObject.AddComponent<NavMeshSurface>();

        navMeshSurface.collectObjects = CollectObjects.All;
        navMeshSurface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
        // Bake the potential route through each room door. The server applies
        // the live closed/open state to these edges after both maps agree.
        List<Collider> doorLeaves = new List<Collider>();
        foreach (DoorInteraction door in spawnedDoors)
        {
            if (door == null || door.doorHinge == null) continue;
            foreach (Collider leaf in door.GetLeafColliders())
                if (leaf.enabled && !leaf.isTrigger)
                {
                    leaf.enabled = false;
                    doorLeaves.Add(leaf);
                }
        }
        Physics.SyncTransforms();
        try
        {
            navMeshSurface.RemoveData();
            navMeshSurface.BuildNavMesh();
        }
        finally
        {
            foreach (Collider leaf in doorLeaves)
                if (leaf != null) leaf.enabled = true;
            Physics.SyncTransforms();
        }
    }

    bool ValidateDecoratedNavigation()
    {
        corridorMonsterSpawns.Clear();
        return CollectReachableSpawnPoints() && validSpawnPoints.Count >= 12 &&
            ValidateNavMeshConnectivity() && ValidatePuzzleRoomAccess() &&
            ValidatePowerBreakerAccess() && ValidateRoomDoorAccess() && HasRequiredMonsterSpawns();
    }

    bool ValidateCorridorDecoration(Transform props)
    {
        // At most three additional bakes, even if dozens of props are present.
        // A valid undecorated map takes priority over prop density.
        RebuildNavMesh();
        if (ValidateDecoratedNavigation()) return true;
        int keep = props.childCount / 2;
        while (props.childCount > keep)
            DisposeGeneratedObject(props.GetChild(props.childCount - 1).gameObject);
        Debug.LogWarning($"[MapGenerator] Corridor decoration reduced to {keep} to preserve passage and spawn clearance.");
        RebuildNavMesh();
        if (ValidateDecoratedNavigation()) return true;
        while (props.childCount > 0)
            DisposeGeneratedObject(props.GetChild(props.childCount - 1).gameObject);
        Debug.LogWarning("[MapGenerator] Corridor decoration removed to preserve the valid base map.");
        RebuildNavMesh();
        return ValidateDecoratedNavigation();
    }

    bool HasRequiredMonsterSpawns()
    {
        int clear1 = 0, clear2 = 0, clear3 = 0;
        foreach (Vector3 point in corridorMonsterSpawns)
        {
            if (IsMonsterSpawnClear(point, monsterPrefab)) clear1++;
            if (IsMonsterSpawnClear(point, monster2Prefab)) clear2++;
            if (monster3Prefab != null && IsMonsterSpawnClear(point, monster3Prefab)) clear3++;
        }
        int required = monster3Prefab != null ? 6 : 2;
        return clear1 >= required && clear2 >= required &&
            (monster3Prefab == null || clear3 >= required);
    }

    bool ValidateNavMeshConnectivity()
    {
        if (walkableCenters.Count == 0) return false;
        if (!NavMesh.SamplePosition(walkableCenters[0], out NavMeshHit origin, 1f, NavMesh.AllAreas))
        {
            Debug.LogWarning($"[MapGenerator] NavMesh has no surface near origin {walkableCenters[0]}.");
            return false;
        }

        float mapLimit = mapSize * tileSize / 2f - tileSize / 2f;
        NavMeshPath path = new NavMeshPath();
        foreach (Vector3 center in walkableCenters)
        {
            if (!NavMesh.SamplePosition(center, out NavMeshHit destination, 1f, NavMesh.AllAreas))
            {
                Debug.LogWarning($"[MapGenerator] NavMesh has no surface near {center}.");
                return false;
            }
            if (!NavMesh.CalculatePath(origin.position, destination.position, NavMesh.AllAreas, path) ||
                path.status != NavMeshPathStatus.PathComplete)
            {
                Debug.LogWarning($"[MapGenerator] NavMesh path to {center} is {path.status}.");
                return false;
            }

            foreach (Vector3 corner in path.corners)
            {
                if (Mathf.Abs(corner.x) > mapLimit || Mathf.Abs(corner.z) > mapLimit)
                {
                    Debug.LogWarning($"[MapGenerator] NavMesh path to {center} leaves the map at {corner}.");
                    return false;
                }
            }
        }
        return true;
    }

    bool ValidatePuzzleRoomAccess()
    {
        if (!hasPuzzleRoom) return true;
        Vector3 approach = puzzleRoomCenter + Vector3.back * (tileSize * 0.75f);
        if (walkableCenters.Count == 0 ||
            !NavMesh.SamplePosition(walkableCenters[0], out NavMeshHit outside, 1.5f, NavMesh.AllAreas) ||
            !NavMesh.SamplePosition(puzzleRoomCenter, out NavMeshHit inside, 1.5f, NavMesh.AllAreas) ||
            !NavMesh.SamplePosition(approach + Vector3.left * 2f, out NavMeshHit bluePad, 1.5f, NavMesh.AllAreas) ||
            !NavMesh.SamplePosition(approach + Vector3.right * 2f, out NavMeshHit orangePad, 1.5f, NavMesh.AllAreas) ||
            Vector3.Distance(bluePad.position, orangePad.position) < 3f)
            return false;
        NavMeshPath path = new NavMeshPath();
        foreach (Vector3 target in new[] { inside.position, bluePad.position, orangePad.position })
            if (!NavMesh.CalculatePath(outside.position, target, NavMesh.AllAreas, path) ||
                path.status != NavMeshPathStatus.PathComplete) return false;
        return true;
    }

    bool ValidatePowerBreakerAccess()
    {
        if (powerRoomCount != 3 || walkableCenters.Count == 0 ||
            !NavMesh.SamplePosition(walkableCenters[0], out NavMeshHit origin, 1.5f, NavMesh.AllAreas))
            return false;
        NavMeshPath path = new NavMeshPath();
        for (int i = 0; i < powerRoomCount; i++)
        {
            Vector3 wallPosition = powerRoomBreakerPositions[i];
            if (BreakerPositionReachable(wallPosition, powerRoomDoorOuterX[i], origin.position, path)) continue;
            Debug.LogWarning($"[MapGenerator] Breaker {i + 1} is not reachable on the wall beside Room111 door at {wallPosition}.");
            return false;
        }
        return true;
    }

    static bool BreakerPositionReachable(Vector3 position, float doorOuterX, Vector3 origin, NavMeshPath path)
    {
        Vector3 corridorApproach = position + Vector3.right * 0.8f;
        return NavMesh.SamplePosition(corridorApproach, out NavMeshHit access, 1.2f, NavMesh.AllAreas) &&
            Vector3.Distance(corridorApproach, access.position) <= 1.2f &&
            access.position.x > doorOuterX + 0.2f &&
            NavMesh.CalculatePath(origin, access.position, NavMesh.AllAreas, path) &&
            path.status == NavMeshPathStatus.PathComplete;
    }

    void DisposeGeneratedObject(GameObject obj)
    {
        if (obj == null) return;
        if (Application.isPlaying)
        {
            obj.SetActive(false);
            obj.transform.SetParent(null);
            Destroy(obj);
        }
        else
        {
            DestroyImmediate(obj);
        }
    }

    void ClearMapChildren()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
            DisposeGeneratedObject(transform.GetChild(i).gameObject);
        roomsRoot = wallsRoot = gameplayRoot = null;
        playersRoot = monstersRoot = puzzleRoot = cluesRoot = itemsRoot = null;
    }

    static Transform CreateGroup(string label, Transform parent)
    {
        GameObject group = new GameObject(label);
        group.transform.SetParent(parent, false);
        return group.transform;
    }

    Transform SpawnCorridorProps()
    {
        if (corridorPropCount <= 0 || corridorPropPrefabs == null || corridorPropPrefabs.Length == 0) return null;
        Transform root = CreateGroup("Corridor Props", transform);
        if (corridorPropWallClearance >= tileSize * 0.5f - 0.2f)
        {
            Debug.LogWarning("[MapGenerator] Corridor decoration skipped: wall clearance leaves no room for props.");
            return root;
        }
        float offset = -(mapSize * tileSize) / 2f + tileSize / 2f;
        List<Vector2Int> cells = new List<Vector2Int>();
        Vector2Int[] directions = { Vector2Int.right, Vector2Int.up, Vector2Int.left, Vector2Int.down };
        for (int x = 0; x < mapSize; x++)
            for (int z = 0; z < mapSize; z++)
                if (map[x, z] == 1) cells.Add(new Vector2Int(x, z));
        for (int i = cells.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            Vector2Int temp = cells[i]; cells[i] = cells[j]; cells[j] = temp;
        }

        int placed = 0;
        int placementBudget = Mathf.Min(cells.Count * 12, Mathf.Max(300, corridorPropCount * 8));
        int attemptsMade = 0;
        Dictionary<GameObject, int> modelCounts = new Dictionary<GameObject, int>();
        Dictionary<Vector2Int, GameObject> firstByCell = new Dictionary<Vector2Int, GameObject>();
        // Spread furniture throughout the corridor network before allowing a second
        // prop in a cell. Intersections remain open unless they have a solid wall.
        for (int pass = 0; pass < 2 && placed < corridorPropCount && attemptsMade < placementBudget; pass++)
        foreach (Vector2Int cell in cells)
        {
            if (placed >= corridorPropCount || attemptsMade >= placementBudget) break;
            Vector3 center = new Vector3(offset + cell.x * tileSize, 0f, offset + cell.y * tileSize);
            List<Vector2Int> walls = new List<Vector2Int>();
            foreach (Vector2Int direction in directions)
                if (NeedsCorridorWall(cell.x, cell.y, cell.x + direction.x, cell.y + direction.y))
                    walls.Add(direction);
            if (walls.Count == 0) continue;

            bool nearPower = false, nearRoom = false;
            for (int i = 0; i < powerRoomCount; i++)
                if (PlanarDistance(center, powerRoomBreakerPositions[i]) < 16f) nearPower = true;
            foreach (DoorInteraction door in spawnedDoors)
                if (door != null && PlanarDistance(center, door.GetNetworkAnchor()) < 12f) nearRoom = true;

            int wallStart = Random.Range(0, walls.Count);
            int modelStart = Random.Range(0, corridorPropPrefabs.Length);
            HashSet<GameObject> attemptedModels = new HashSet<GameObject>();
            for (int attempt = 0; attempt < 18 && attemptsMade < placementBudget; attempt++)
            {
                Vector2Int wall = walls[(wallStart + attempt) % walls.Count];
                Vector3 outward = new Vector3(wall.x, 0f, wall.y);
                GameObject prefab = null;
                int bestScore = int.MaxValue;
                // Prefer the equipment expected in this area, with a diversity
                // penalty so one small model cannot dominate every corridor.
                for (int i = 0; i < corridorPropPrefabs.Length; i++)
                {
                    GameObject candidate = corridorPropPrefabs[(modelStart + attempt + i) % corridorPropPrefabs.Length];
                    if (candidate == null || attemptedModels.Contains(candidate) || (firstByCell.TryGetValue(cell, out GameObject first) && candidate == first)) continue;
                    string name = candidate.name;
                    bool utility = name.Contains("Electrical") || name.Contains("Barrel");
                    bool waiting = name.Contains("Bench") || name.Contains("Cart");
                    bool preferred = nearPower ? utility : nearRoom ? waiting : !utility && !waiting;
                    modelCounts.TryGetValue(candidate, out int count);
                    int score = count * 2 + (preferred ? 0 : 4) + Random.Range(0, 4);
                    if (score >= bestScore) continue;
                    bestScore = score;
                    prefab = candidate;
                }
                if (prefab == null) { attemptedModels.Clear(); continue; }
                attemptedModels.Add(prefab);
                // A long wall can hold adjacent equipment without putting it
                // across a doorway. First try the center of that wall; later try
                // its two ends, where a second object can share the same area.
                int slot = pass == 0 ? attempt % 3 : (attempt % 2 == 0 ? 1 : 2);
                attemptsMade++;
                if (!TryPlaceCorridorProp(prefab, cell, center, outward, slot, root)) continue;
                placed++;
                modelCounts.TryGetValue(prefab, out int previousCount);
                modelCounts[prefab] = previousCount + 1;
                if (!firstByCell.ContainsKey(cell)) firstByCell.Add(cell, prefab);
                break;
            }
        }
        Debug.Log($"[MapGenerator] Corridor props placed against walls: {placed}/{corridorPropCount}, models={modelCounts.Count}, attempts={attemptsMade}/{placementBudget}.");
        return root;
    }

    bool TryPlaceCorridorProp(GameObject prefab, Vector2Int cell, Vector3 center, Vector3 outward, int slot, Transform root)
    {
        GameObject prop = Instantiate(prefab, center, Quaternion.LookRotation(-outward), root);
        Renderer[] renderers = prop.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) { DisposeGeneratedObject(prop); return false; }
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        float largestSize = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
        if (largestSize < 0.01f) { DisposeGeneratedObject(prop); return false; }
        if (largestSize < corridorPropMinSize)
        {
            prop.transform.localScale *= corridorPropMinSize / largestSize;
            Physics.SyncTransforms();
            bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        }
        // Measure both graphics and solid collision bounds, which may differ.
        Physics.SyncTransforms();
        foreach (Collider collider in prop.GetComponentsInChildren<Collider>())
            if (collider.enabled && !collider.isTrigger) bounds.Encapsulate(collider.bounds);
        Vector3 tangent = new Vector3(outward.z, 0f, -outward.x);
        float depth = Mathf.Abs(outward.x) * bounds.extents.x + Mathf.Abs(outward.z) * bounds.extents.z;
        float width = Mathf.Abs(tangent.x) * bounds.extents.x + Mathf.Abs(tangent.z) * bounds.extents.z;
        float maxAlong = tileSize * 0.5f - width - corridorPropWallClearance - 0.2f;
        if (maxAlong < 0f) { DisposeGeneratedObject(prop); return false; }
        float along = slot == 0 ? 0f : Mathf.Min(2.8f, maxAlong) * (slot == 1 ? -1f : 1f);
        float wallDistance = float.PositiveInfinity;
        Vector3 rayStart = center + tangent * along + Vector3.up * 1.2f;
        foreach (RaycastHit hit in Physics.RaycastAll(rayStart, outward, tileSize * 0.6f, ~0, QueryTriggerInteraction.Ignore))
            if (hit.collider.transform.IsChildOf(wallsRoot) && hit.distance >= tileSize * 0.3f)
                wallDistance = Mathf.Min(wallDistance, hit.distance);
        if (float.IsPositiveInfinity(wallDistance)) { DisposeGeneratedObject(prop); return false; }
        float radial = Mathf.Min(wallDistance, tileSize * 0.5f) - depth - corridorPropWallClearance;
        if (radial - depth < spawnRadius + 0.8f) { DisposeGeneratedObject(prop); return false; }
        Vector3 target = center + outward * radial + tangent * along;
        Vector3 shift = new Vector3(target.x - bounds.center.x, -bounds.min.y, target.z - bounds.center.z);
        prop.transform.position += shift;
        bounds.center += shift;
        Physics.SyncTransforms();

        // Keep mission entrances, breakers and the middle of open passages clear.
        foreach (DoorInteraction door in spawnedDoors)
            if (door != null && PlanarDistance(bounds.ClosestPoint(door.GetNetworkAnchor()), door.GetNetworkAnchor()) < 2.25f)
            { DisposeGeneratedObject(prop); return false; }
        for (int i = 0; i < powerRoomCount; i++)
            if (PlanarDistance(bounds.ClosestPoint(powerRoomBreakerPositions[i]), powerRoomBreakerPositions[i]) < 2.5f)
            { DisposeGeneratedObject(prop); return false; }
        float bottom = Mathf.Max(0.22f, bounds.min.y + 0.05f);
        float top = Mathf.Max(bottom + 0.05f, bounds.max.y);
        Vector3 checkCenter = new Vector3(bounds.center.x, (bottom + top) * 0.5f, bounds.center.z);
        // The wall is intentionally close behind the furniture; keep a smaller
        // tolerance there while reserving room between neighboring props.
        Vector3 checkHalf = new Vector3(bounds.extents.x + 0.25f, (top - bottom) * 0.5f, bounds.extents.z + 0.25f);
        foreach (Collider hit in Physics.OverlapBox(checkCenter, checkHalf, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.transform.IsChildOf(prop.transform) || hit.bounds.max.y <= 0.22f) continue;
            DisposeGeneratedObject(prop);
            return false;
        }
        // The same capsule checks used by map generation prevent a prop from
        // breaking a center-to-center corridor edge even before NavMesh baking.
        foreach (Vector3 direction in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
        {
            if (Vector3.Dot(direction, outward) > 0.5f) continue;
            Vector3 neighbor = center + direction * tileSize;
            Vector2Int next = cell + new Vector2Int(Mathf.RoundToInt(direction.x), Mathf.RoundToInt(direction.z));
            if (next.x < 0 || next.y < 0 || next.x >= mapSize || next.y >= mapSize) continue;
            if (IsWalkableEdge(cell, next) && !IsPassageClear(center + Vector3.up * 0.06f, neighbor + Vector3.up * 0.06f))
            { DisposeGeneratedObject(prop); return false; }
        }
        return true;
    }

    static float PlanarDistance(Vector3 a, Vector3 b)
    {
        return Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
    }

    void CreateGameplayGroups()
    {
        gameplayRoot = CreateGroup("Gameplay", transform);
        ItemEffectManager.Ensure();
        playersRoot = CreateGroup("Players", gameplayRoot);
        monstersRoot = CreateGroup("Monsters", gameplayRoot);
        puzzleRoot = CreateGroup("Puzzle", gameplayRoot);
        cluesRoot = CreateGroup("Clues", gameplayRoot);
        itemsRoot = CreateGroup("Items", gameplayRoot);
    }

    bool PlaceRooms()
    {
        float startOffset = -(mapSize * tileSize) / 2f + (tileSize / 2f);
        bool centralRoomPlaced = false;
        int nextMimicId = 1;
        int nextDoorId = 1;

        List<RoomData> layoutRooms = new List<RoomData>(roomsToSpawn);
        RoomData room111 = roomsToSpawn.Find(room => room != null && room.prefab != null && room.prefab.name == "Room111");
        if (room111 != null)
        {
            int count = roomsToSpawn.FindAll(room => room != null && room.prefab != null && room.prefab.name == "Room111").Count;
            while (count < 2) { layoutRooms.Add(room111); count++; }
            layoutRooms.Add(room111LeverPrefab != null
                ? new RoomData { prefab = room111LeverPrefab, sizeX = 4, sizeZ = 1 }
                : room111);
        }
        for (int i = 0; i < layoutRooms.Count; i++)
        {
            var room = layoutRooms[i];
            if (room.sizeX < 1 || room.sizeZ < 1 ||
                mapSize - room.sizeX - 1 <= 1 || mapSize - room.sizeZ - 1 <= 2)
            {
                Debug.LogError($"[MapGenerator] Room entry {i} ({room.prefab.name}) does not fit the map.");
                return false;
            }

            bool placed = false;
            int attempts = 0;

            int maxX = mapSize - room.sizeX - 1;
            int maxZ = mapSize - room.sizeZ - 1;

            while (!placed && attempts < 500)
            {
                int rx = !centralRoomPlaced
                    ? Mathf.Clamp((mapSize - room.sizeX) / 2 + Random.Range(-2, 3), 1, maxX - 1)
                    : Random.Range(1, maxX);
                int rz = !centralRoomPlaced
                    ? Mathf.Clamp((mapSize - room.sizeZ) / 2 + Random.Range(-2, 3), 2, maxZ - 1)
                    : Random.Range(2, maxZ);

                if (IsAreaClear(rx, rz, room.sizeX, room.sizeZ))
                {
                    for (int x = rx; x < rx + room.sizeX; x++)
                    {
                        for (int z = rz; z < rz + room.sizeZ; z++)
                        {
                            map[x, z] = 2;
                        }
                    }

                    bool isRoom212 = room.prefab.name == "Room212 1" || room.prefab.name == "Room212 2";
                    bool isLeverRoom = room.prefab.name == "Room111 1";
                    if (room.sizeX == 1 && room.sizeZ == 1)
                        oneByOneRoomCells.Add(new Vector2Int(rx, rz));

                    float posX = startOffset + (rx * tileSize) + ((room.sizeX - 1) * tileSize / 2f);
                    float posZ = startOffset + (rz * tileSize) + ((room.sizeZ - 1) * tileSize / 2f);
                    int assignedPowerIndex = -1;
                    if (powerRoomCount < 3 && (room.prefab.name == "Room111" || isLeverRoom))
                    {
                        assignedPowerIndex = powerRoomCount;
                        powerRoomCenters[powerRoomCount] = isLeverRoom
                            ? new Vector3(posX - 14.93f, 0f, posZ)
                            : new Vector3(posX, 0f, posZ);
                        powerRoomCount++;
                    }
                    // The first three cells contain the room. The eastern cell is the lever landing.
                    GameObject roomInstance = Instantiate(room.prefab, new Vector3(posX + (isLeverRoom ? 5f : 0f), 0, posZ),
                                                          isRoom212 ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity,
                                                          roomsRoot);
                    if (isLeverRoom)
                    {
                        // The special lever room uses the south approach to its
                        // eastern landing, rather than an ordinary hinged door.
                        RegisterEntranceEdge(new Vector2Int(rx + room.sizeX - 1, rz - 1),
                                             new Vector2Int(rx + room.sizeX - 1, rz));
                    }
                    else if (!RegisterPhysicalRoomEntrances(roomInstance, rx, rz, room.sizeX, room.sizeZ, startOffset))
                    {
                        Debug.LogWarning($"[MapGenerator] {room.prefab.name} has no usable boundary entrance.");
                        return false;
                    }
                    if (isLeverRoom)
                    {
                        Room111LeverGate gate = roomInstance.GetComponent<Room111LeverGate>();
                        if (gate == null) gate = roomInstance.AddComponent<Room111LeverGate>();
                        gate.Initialize(1, assignedPowerIndex);
                    }
                    Transform room212ItemSpawn = roomInstance.transform.Find("Random Item Spawn - Broken Grower");
                    if (room212ItemSpawn != null)
                    {
                        room212ItemSpawns.Add(room212ItemSpawn.position);
                        Vector3 inward = roomInstance.transform.position - room212ItemSpawn.position;
                        inward.y = 0f;
                        room212CornerInteractionSpawns.Add(room212ItemSpawn.position + inward.normalized * 1.6f);
                        Transform openBox = roomInstance.transform.Find("SM_Box_2_Open (1)");
                        if (openBox != null)
                        {
                            room212BoxSpawnIndices.Add(room212ItemSpawns.Count);
                            room212ItemSpawns.Add(openBox.TransformPoint(new Vector3(0f, 0.003f, 0f)));
                            room212CornerInteractionSpawns.Add(Vector3.zero);
                        }
                    }
                    if (room.prefab.name == "Room312 1")
                    {
                        Transform lowerShelf = roomInstance.transform.Find("SM_LabBarrels01_4");
                        if (lowerShelf != null) room312LowerShelves.Add(lowerShelf);
                        Transform capsule = roomInstance.transform.Find("SM_LabCapsule11_1_Capsule");
                        if (capsule != null)
                        {
                            MeshCollider body = PrepareRoom312CapsuleCollision(capsule);
                            if (body != null) room312Capsules.Add(body);
                        }
                    }
                    if (room.prefab.name == "Room313 1")
                    {
                        Transform bookshelf = roomInstance.transform.Find("SM_Bookshelf");
                        if (bookshelf != null)
                        {
                            MeshCollider body = bookshelf.GetComponentInChildren<MeshCollider>();
                            if (body != null) room313Bookshelves.Add(body);
                        }
                    }
                    PrepareWardrobes(roomInstance);
                    BedInteraction[] roomBeds = CollectBedVisualBounds(roomInstance);
                    if (roomBeds.Length > 0) bedRooms.Add(roomBeds);
                    EnsureBarrelCollision(roomInstance);
                    BarrelInteraction[] roomBarrels = CollectRoomBarrels(roomInstance);
                    if (roomBarrels.Length > 0) barrelRooms.Add(roomBarrels);
                    // 실제로 배치된 방의 캐비닛만 모아 아이템 배치 대상으로 사용한다.
                    CabinetInteraction[] roomCabinets = roomInstance.GetComponentsInChildren<CabinetInteraction>(true);
                    if (roomCabinets.Length > 0) cabinetRooms.Add(roomCabinets);
                    foreach (MimicLaptop mimic in roomInstance.GetComponentsInChildren<MimicLaptop>(true))
                        mimic.SetNetworkId(nextMimicId++);
                    foreach (DoorInteraction door in roomInstance.GetComponentsInChildren<DoorInteraction>(true))
                    {
                        door.SetNetworkId(nextDoorId++);
                        if (room.prefab.name == "Room111" && door.useSlidingDoor && door.rightLeaf == null &&
                            door.doorHinge != null)
                        {
                            Renderer leafVisual = door.doorHinge.GetComponentInChildren<Renderer>(true);
                            if (leafVisual != null)
                                door.slideDistance = Mathf.Min(door.slideDistance,
                                    Mathf.Max(leafVisual.bounds.size.x, leafVisual.bounds.size.z) + 0.1f);
                        }
                        for (int powerIndex = 0; powerIndex < powerRoomCount; powerIndex++)
                            if (powerIndex == assignedPowerIndex)
                            {
                                door.RequiredBreakerIndex = powerIndex;
                                powerRoomBreakerPositions[powerIndex] = isLeverRoom
                                    ? new Vector3(roomInstance.transform.position.x + 5.13f, 0f,
                                        roomInstance.transform.position.z + 3.6f)
                                    : BreakerBesideRoom111Door(door, roomInstance.transform.position.x + tileSize * 0.5f);
                                powerRoomDoorOuterX[powerIndex] = isLeverRoom
                                    ? roomInstance.transform.position.x + 5.13f
                                    : roomInstance.transform.position.x + tileSize * 0.5f;
                            }
                        spawnedDoors.Add(door);
                    }
                    // 공용 의자 프리팹에 붙은 상호작용 컴포넌트를 방마다 수집한다.
                    spawnedChairs.AddRange(roomInstance.GetComponentsInChildren<ChairInteraction>(true));
                    spawnedCassettes.AddRange(roomInstance.GetComponentsInChildren<CassetteInteraction>(true));

                    placed = true;
                    centralRoomPlaced = true;
                }
                attempts++;
            }
            if (!placed)
            {
                Debug.LogWarning($"[MapGenerator] Could not place room {i} ({room.prefab.name}) in this layout.");
                return false;
            }
        }
        return roomDoors.Count > 0;
    }

    void RegisterEntranceEdge(Vector2Int outside, Vector2Int inside)
    {
        map[outside.x, outside.y] = 3;
        if (!roomDoors.Contains(outside)) roomDoors.Add(outside);
        roomEntranceEdges.Add(EmptyEdgeKey(outside.x, outside.y, inside.x, inside.y));
    }

    bool RegisterPhysicalRoomEntrances(GameObject room, int rx, int rz, int sizeX, int sizeZ, float offset)
    {
        float minX = offset + rx * tileSize - tileSize * 0.5f;
        float maxX = minX + sizeX * tileSize;
        float minZ = offset + rz * tileSize - tileSize * 0.5f;
        float maxZ = minZ + sizeZ * tileSize;
        bool registered = false;
        foreach (DoorInteraction door in room.GetComponentsInChildren<DoorInteraction>(true))
        {
            if (!door.gameObject.activeInHierarchy || door.doorHinge == null) continue;
            Vector3 anchor = door.GetNetworkAnchor();
            Collider[] leaves = door.GetLeafColliders();
            Bounds leafBounds = new Bounds(anchor, Vector3.zero);
            bool hasBounds = false;
            foreach (Collider leaf in leaves)
                if (leaf.enabled && !leaf.isTrigger)
                {
                    if (!hasBounds) leafBounds = leaf.bounds;
                    else leafBounds.Encapsulate(leaf.bounds);
                    hasBounds = true;
                }
            // Sliding doors can have a hinge/pivot outside the room footprint.
            // The closed leaf center is the actual physical aperture.
            Vector3 aperture = hasBounds ? leafBounds.center : anchor;
            float[] distances = { Mathf.Abs(aperture.x - minX), Mathf.Abs(aperture.x - maxX),
                                  Mathf.Abs(aperture.z - minZ), Mathf.Abs(aperture.z - maxZ) };
            int side = 0;
            for (int i = 1; i < distances.Length; i++)
                if (distances[i] < distances[side]) side = i;
            if (distances[side] > tileSize * 0.3f) continue;
            bool xSide = side < 2;
            Vector3 normal = side == 0 ? Vector3.left : side == 1 ? Vector3.right :
                side == 2 ? Vector3.back : Vector3.forward;
            float tangentCenter = xSide ? aperture.z : aperture.x;
            // Reserve every adjacent cell that overlaps the actual aperture,
            // including centered double doors that straddle two grid cells.
            float width = Mathf.Clamp(xSide ? leafBounds.size.z : leafBounds.size.x, 2f, tileSize);
            int first = xSide ? rz : rx;
            int count = xSide ? sizeZ : sizeX;
            bool doorRegistered = false;
            for (int t = first; t < first + count; t++)
            {
                float cellCenter = offset + t * tileSize;
                if (Mathf.Abs(cellCenter - tangentCenter) > tileSize * 0.5f + width * 0.5f - 0.2f) continue;
                Vector2Int inside = xSide ? new Vector2Int(side == 0 ? rx : rx + sizeX - 1, t) :
                    new Vector2Int(t, side == 2 ? rz : rz + sizeZ - 1);
                Vector2Int outside = inside + new Vector2Int((int)normal.x, (int)normal.z);
                if (map[outside.x, outside.y] != 0 && map[outside.x, outside.y] != 3) return false;
                RegisterEntranceEdge(outside, inside);
                doorRegistered = true;
            }
            if (!doorRegistered) return false;
            Vector3 center = aperture;
            center.y = 0.06f;
            if (xSide) center.x = side == 0 ? minX : maxX;
            else center.z = side == 2 ? minZ : maxZ;
            roomEntrances.Add(new RoomEntrance { Door = door, Center = center, Normal = normal, Width = width });
            registered = true;
        }
        return registered;
    }

    bool ValidateRoomDoorAccess()
    {
        // The door leaf itself is allowed to be closed during generation.
        // Check the physical aperture with only that door's leaves removed.
        foreach (RoomEntrance entrance in roomEntrances)
        {
            List<Collider> disabled = new List<Collider>();
            foreach (Collider leaf in entrance.Door.GetLeafColliders())
                if (leaf.enabled && !leaf.isTrigger)
                {
                    leaf.enabled = false;
                    disabled.Add(leaf);
                }
            Physics.SyncTransforms();
            bool clear = false;
            Vector3 tangent = Vector3.Cross(Vector3.up, entrance.Normal);
            float radius = Mathf.Max(0.35f, spawnRadius);
            foreach (float offset in new[] { 0f, -entrance.Width * 0.2f, entrance.Width * 0.2f })
            {
                Vector3 from = entrance.Center + tangent * offset - entrance.Normal * 2.5f;
                Vector3 bottom = from + Vector3.up * radius;
                Vector3 top = from + Vector3.up * Mathf.Max(radius, spawnHeight - radius);
                Vector3 distance = entrance.Normal * 5f;
                if (!Physics.CheckCapsule(bottom, top, radius, ~0, QueryTriggerInteraction.Ignore) &&
                    !Physics.CapsuleCast(bottom, top, radius, entrance.Normal, 5f, ~0, QueryTriggerInteraction.Ignore) &&
                    !Physics.CheckCapsule(bottom + distance, top + distance, radius, ~0, QueryTriggerInteraction.Ignore))
                { clear = true; break; }
            }
            foreach (Collider leaf in disabled) leaf.enabled = true;
            Physics.SyncTransforms();
            if (!clear)
            {
                Debug.LogWarning($"[MapGenerator] Door {entrance.Door.name} at {entrance.Center} is physically blocked.");
                return false;
            }
        }
        return true;
    }

    static Vector3 BreakerBesideRoom111Door(DoorInteraction door, float wallFaceX)
    {
        // Room111's door is on the +X wall. The solid wall beside its upper Z edge
        // is the cabinet location marked next to the door in the room prefab.
        Renderer leaf = door.doorHinge != null ? door.doorHinge.GetComponentInChildren<Renderer>(true) : null;
        Vector3 anchor = door.GetNetworkAnchor();
        return leaf != null
            ? new Vector3(wallFaceX, 0f, leaf.bounds.max.z + 1.35f)
            : new Vector3(wallFaceX, 0f, anchor.z + 2.5f);
    }

    bool IsAreaClear(int startX, int startZ, int sizeX, int sizeZ)
    {
        for (int x = startX - 1; x <= startX + sizeX; x++)
        {
            for (int z = startZ - 1; z <= startZ + sizeZ; z++)
            {
                if (x < 0 || x >= mapSize || z < 0 || z >= mapSize) return false;
                if (map[x, z] != 0) return false;
            }
        }
        return true;
    }

    // 맵 전체를 빈틈없이 채우는 완전 미로 생성
    void BuildFullMaze()
    {
        // 방 문에서 출발하여 미로 확장
        foreach (var door in roomDoors)
        {
            CarveMaze(door.x, door.y);
        }

        // 미로가 도달하지 못한 빈 공간들도 남김없이 채움
        for (int x = 1; x < mapSize - 1; x++)
        {
            for (int z = 1; z < mapSize - 1; z++)
            {
                if (map[x, z] == 0 && GetAdjacentPathCount(x, z) == 0)
                {
                    CarveMaze(x, z);
                }
            }
        }
    }

    void CarveMaze(int startX, int startZ)
    {
        Stack<Vector2Int> stack = new Stack<Vector2Int>();
        stack.Push(new Vector2Int(startX, startZ));

        if (map[startX, startZ] == 0) map[startX, startZ] = 1;

        Vector2Int[] dirs = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };

        while (stack.Count > 0)
        {
            Vector2Int curr = stack.Peek();

            // 방향 셔플
            for (int i = 0; i < dirs.Length; i++)
            {
                Vector2Int temp = dirs[i];
                int randomIndex = Random.Range(i, dirs.Length);
                dirs[i] = dirs[randomIndex];
                dirs[randomIndex] = temp;
            }

            bool moved = false;
            foreach (var dir in dirs)
            {
                int nx = curr.x + dir.x;
                int nz = curr.y + dir.y;

                // 외곽 테두리(0, mapSize-1)는 벽으로 보존
                if (nx > 0 && nx < mapSize - 1 && nz > 0 && nz < mapSize - 1)
                {
                    if (map[nx, nz] == 0)
                    {
                        // 인접한 길이 1개 이하일 때만 파서 자연스러운 미로 형성
                        if (GetAdjacentPathCount(nx, nz) <= 1)
                        {
                            map[nx, nz] = 1;
                            stack.Push(new Vector2Int(nx, nz));
                            moved = true;
                            break;
                        }
                    }
                }
            }

            if (!moved) stack.Pop();
        }
    }

    int GetAdjacentPathCount(int x, int z)
    {
        int count = 0;
        Vector2Int[] dirs = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };
        foreach (var dir in dirs)
        {
            int nx = x + dir.x;
            int nz = z + dir.y;
            if (nx >= 0 && nx < mapSize && nz >= 0 && nz < mapSize)
            {
                if (map[nx, nz] != 0) count++;
            }
        }
        return count;
    }

    // [개선] 1자 도로 없이 최소 거리로만 자연스럽게 섬 연결
    // Rooms connect only through their actual registered entrance cells.
    bool IsConnectedEdge(Vector2Int from, Vector2Int to)
    {
        if (to.x < 0 || to.x >= mapSize || to.y < 0 || to.y >= mapSize)
            return false;

        int current = map[from.x, from.y];
        int neighbor = map[to.x, to.y];
        if (current == 0 || neighbor == 0) return false;
        if (current == 2 || neighbor == 2)
        {
            if (current == 2 && neighbor == 2) return true;
            return current == 3 && neighbor == 2 && roomEntranceEdges.Contains(EmptyEdgeKey(from.x, from.y, to.x, to.y)) ||
                   current == 2 && neighbor == 3 && roomEntranceEdges.Contains(EmptyEdgeKey(to.x, to.y, from.x, from.y));
        }
        return true;
    }

    List<List<Vector2Int>> FindConnectedAreas()
    {
        bool[,] visited = new bool[mapSize, mapSize];
        List<List<Vector2Int>> areas = new List<List<Vector2Int>>();
        Vector2Int[] dirs = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };

        for (int x = 0; x < mapSize; x++)
        {
            for (int z = 0; z < mapSize; z++)
            {
                if (map[x, z] == 0 || visited[x, z]) continue;
                List<Vector2Int> area = new List<Vector2Int>();
                Queue<Vector2Int> queue = new Queue<Vector2Int>();
                queue.Enqueue(new Vector2Int(x, z));
                visited[x, z] = true;
                while (queue.Count > 0)
                {
                    Vector2Int current = queue.Dequeue();
                    area.Add(current);
                    foreach (var dir in dirs)
                    {
                        Vector2Int next = current + dir;
                        if (!IsConnectedEdge(current, next) || visited[next.x, next.y]) continue;
                        visited[next.x, next.y] = true;
                        queue.Enqueue(next);
                    }
                }
                areas.Add(area);
            }
        }
        return areas;
    }

    // Connect maze components without tunnelling through room prefabs.
    void EnsureGlobalConnectivity()
    {
        for (int attempt = 0; attempt < mapSize * mapSize; attempt++)
        {
            List<List<Vector2Int>> areas = FindConnectedAreas();
            if (areas.Count <= 1) return;
            areas.Sort((a, b) => b.Count.CompareTo(a.Count));
            if (!ConnectAreasThroughCorridor(areas[0], areas[1])) return;
        }
    }

    bool ConnectAreasThroughCorridor(List<Vector2Int> mainArea, List<Vector2Int> otherArea)
    {
        HashSet<Vector2Int> targets = new HashSet<Vector2Int>();
        foreach (var cell in mainArea)
            if (map[cell.x, cell.y] == 1 || map[cell.x, cell.y] == 3) targets.Add(cell);

        Queue<Vector2Int> queue = new Queue<Vector2Int>();
        Dictionary<Vector2Int, Vector2Int> parent = new Dictionary<Vector2Int, Vector2Int>();
        foreach (var cell in otherArea)
        {
            if (map[cell.x, cell.y] != 1 && map[cell.x, cell.y] != 3) continue;
            queue.Enqueue(cell);
            parent[cell] = cell;
        }

        Vector2Int[] dirs = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };
        while (queue.Count > 0)
        {
            Vector2Int current = queue.Dequeue();
            if (targets.Contains(current))
            {
                while (parent[current] != current)
                {
                    if (map[current.x, current.y] == 0) map[current.x, current.y] = 1;
                    current = parent[current];
                }
                return true;
            }

            foreach (var dir in dirs)
            {
                Vector2Int next = current + dir;
                if (next.x <= 0 || next.x >= mapSize - 1 || next.y <= 0 || next.y >= mapSize - 1) continue;
                if (map[next.x, next.y] == 2 || parent.ContainsKey(next)) continue;
                parent[next] = current;
                queue.Enqueue(next);
            }
        }
        return false;
    }

    void LoopDeadEnds()
    {
        Vector2Int[] dirs = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };

        for (int x = 1; x < mapSize - 1; x++)
        {
            for (int z = 1; z < mapSize - 1; z++)
            {
                if (map[x, z] == 1)
                {
                    int pathCount = 0;
                    foreach (var dir in dirs)
                    {
                        int nx = x + dir.x;
                        int nz = z + dir.y;
                        if (map[nx, nz] == 1 || map[nx, nz] == 2 || map[nx, nz] == 3) pathCount++;
                    }

                    if (pathCount == 1)
                    {
                        List<Vector2Int> possibleSmashes = new List<Vector2Int>();

                        foreach (var dir in dirs)
                        {
                            int nx = x + dir.x;
                            int nz = z + dir.y;

                            if (nx > 0 && nx < mapSize - 1 && nz > 0 && nz < mapSize - 1 && map[nx, nz] == 0)
                            {
                                int farX = nx + dir.x;
                                int farZ = nz + dir.y;

                                if (farX > 0 && farX < mapSize - 1 && farZ > 0 && farZ < mapSize - 1)
                                {
                                    if (map[farX, farZ] == 1 || map[farX, farZ] == 3)
                                    {
                                        possibleSmashes.Add(new Vector2Int(nx, nz));
                                    }
                                }
                            }
                        }

                        if (possibleSmashes.Count > 0)
                        {
                            Vector2Int smashTarget = possibleSmashes[Random.Range(0, possibleSmashes.Count)];
                            map[smashTarget.x, smashTarget.y] = 1;
                        }
                    }
                }
            }
        }
    }

    // Start each unused floor region with one entrance. Add another only if
    // the placed wall geometry blocks it; never turn the region into open floor.
    bool OpenEmptyAreasToCorridors()
    {
        bool[,] visited = new bool[mapSize, mapSize];
        Vector2Int[] dirs = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };

        for (int x = 1; x < mapSize - 1; x++)
        {
            for (int z = 1; z < mapSize - 1; z++)
            {
                if (map[x, z] != 0 || visited[x, z]) continue;

                List<long> possibleOpenings = new List<long>();
                Queue<Vector2Int> queue = new Queue<Vector2Int>();
                queue.Enqueue(new Vector2Int(x, z));
                visited[x, z] = true;
                while (queue.Count > 0)
                {
                    Vector2Int current = queue.Dequeue();
                    foreach (var dir in dirs)
                    {
                        Vector2Int next = current + dir;
                        // The outer ring is outside the maze. Never merge it with
                        // interior floor or create a doorway through the perimeter.
                        if (next.x <= 0 || next.x >= mapSize - 1 ||
                            next.y <= 0 || next.y >= mapSize - 1)
                            continue;

                        if (map[next.x, next.y] == 1 || map[next.x, next.y] == 3)
                        {
                            if (IsOpeningClear(next, current))
                                possibleOpenings.Add(EmptyEdgeKey(next.x, next.y, current.x, current.y));
                        }
                        else if (map[next.x, next.y] == 0 && !visited[next.x, next.y])
                        {
                            visited[next.x, next.y] = true;
                            queue.Enqueue(next);
                        }
                    }
                }

                if (possibleOpenings.Count == 0) return false;
                emptyRegionCandidates.Add(possibleOpenings);
                openEmptyEdges.Add(possibleOpenings[Random.Range(0, possibleOpenings.Count)]);
            }
        }
        return true;
    }

    bool IsOpeningClear(Vector2Int corridor, Vector2Int empty)
    {
        float startOffset = -(mapSize * tileSize) / 2f + tileSize / 2f;
        Vector3 corridorPos = new Vector3(startOffset + corridor.x * tileSize, 1f,
                                          startOffset + corridor.y * tileSize);
        Vector3 emptyPos = new Vector3(startOffset + empty.x * tileSize, 1f,
                                       startOffset + empty.y * tileSize);
        return IsSpawnClear(corridorPos) && IsSpawnClear(emptyPos) &&
               IsPassageClear(corridorPos, emptyPos);
    }

    bool IsOpeningClear(long edge)
    {
        int corridorIndex = (int)(edge >> 32);
        int emptyIndex = (int)(edge & 0xffffffffL);
        return IsOpeningClear(new Vector2Int(corridorIndex / mapSize, corridorIndex % mapSize),
                              new Vector2Int(emptyIndex / mapSize, emptyIndex % mapSize));
    }

    // Replace only generated wall pieces when a doorway is obstructed by their
    // colliders. Keep the rooms and maze cells unchanged, and stop at the first
    // physically usable opening for each interior empty region.
    bool RepairBlockedEmptyOpenings()
    {
        int extraOpenings = 0;
        while (true)
        {
            bool addedOpening = false;
            foreach (List<long> candidates in emptyRegionCandidates)
            {
                bool passable = false;
                foreach (long edge in candidates)
                {
                    if (openEmptyEdges.Contains(edge) && IsOpeningClear(edge))
                    {
                        passable = true;
                        break;
                    }
                }
                if (passable) continue;

                List<long> unused = new List<long>();
                foreach (long edge in candidates)
                    if (!openEmptyEdges.Contains(edge)) unused.Add(edge);
                if (unused.Count == 0) return false;

                openEmptyEdges.Add(unused[Random.Range(0, unused.Count)]);
                extraOpenings++;
                addedOpening = true;
            }

            if (!addedOpening)
            {
                if (extraOpenings > 0)
                    Debug.Log($"[MapGenerator] Opened {extraOpenings} additional maze edges to make enclosed regions passable.");
                return true;
            }

            foreach (GameObject wall in spawnedWalls)
                DisposeGeneratedObject(wall);
            spawnedWalls.Clear();
            SpawnPrefabsSafely();
            Physics.SyncTransforms();
        }
    }

    long EmptyEdgeKey(int corridorX, int corridorZ, int emptyX, int emptyZ)
    {
        long corridorIndex = corridorX * mapSize + corridorZ;
        long emptyIndex = emptyX * mapSize + emptyZ;
        return (corridorIndex << 32) | emptyIndex;
    }

    void SpawnPrefabsSafely()
    {
        float startOffset = -(mapSize * tileSize) / 2f + (tileSize / 2f);

        for (int x = 0; x < mapSize; x++)
        {
            for (int z = 0; z < mapSize; z++)
            {
                if (map[x, z] == 1 || map[x, z] == 3)
                {
                    bool wallTop = NeedsCorridorWall(x, z, x, z + 1);
                    bool wallRight = NeedsCorridorWall(x, z, x + 1, z);
                    bool wallBottom = NeedsCorridorWall(x, z, x, z - 1);
                    bool wallLeft = NeedsCorridorWall(x, z, x - 1, z);

                    int mask = 0;
                    if (wallTop) mask += 1;
                    if (wallRight) mask += 2;
                    if (wallBottom) mask += 4;
                    if (wallLeft) mask += 8;

                    Vector3 pos = new Vector3(startOffset + (x * tileSize), 0, startOffset + (z * tileSize));

                    switch (mask)
                    {
                        case 0: break;
                        case 1: SpawnWall(prefabI, pos, Quaternion.Euler(0, 180, 0)); break;
                        case 2: SpawnWall(prefabI, pos, Quaternion.Euler(0, 270, 0)); break;
                        case 4: SpawnWall(prefabI, pos, Quaternion.Euler(0, 0, 0)); break;
                        case 8: SpawnWall(prefabI, pos, Quaternion.Euler(0, 90, 0)); break;

                        case 5:
                            SpawnWall(prefabI, pos, Quaternion.Euler(0, 0, 0));
                            SpawnWall(prefabI, pos, Quaternion.Euler(0, 180, 0));
                            break;
                        case 10:
                            SpawnWall(prefabI, pos, Quaternion.Euler(0, 90, 0));
                            SpawnWall(prefabI, pos, Quaternion.Euler(0, 270, 0));
                            break;

                        case 3: SpawnWall(prefabL, pos, Quaternion.Euler(0, 0, 0)); break;
                        case 6: SpawnWall(prefabL, pos, Quaternion.Euler(0, 90, 0)); break;
                        case 12: SpawnWall(prefabL, pos, Quaternion.Euler(0, 180, 0)); break;
                        case 9: SpawnWall(prefabL, pos, Quaternion.Euler(0, 270, 0)); break;

                        case 7: SpawnWall(prefabU, pos, Quaternion.Euler(0, 90, 0)); break;
                        case 14: SpawnWall(prefabU, pos, Quaternion.Euler(0, 180, 0)); break;
                        case 13: SpawnWall(prefabU, pos, Quaternion.Euler(0, 270, 0)); break;
                        case 11: SpawnWall(prefabU, pos, Quaternion.Euler(0, 0, 0)); break;

                        case 15:
                            // Wall O's source pivot is at a corner, unlike the other wall modules.
                            SpawnWall(prefabO, pos + new Vector3(-tileSize / 2f, 0f, tileSize / 2f), Quaternion.identity);
                            break;
                    }
                }
            }
        }
    }

    GameObject SpawnWall(GameObject prefab, Vector3 pos, Quaternion rot)
    {
        if (prefab != null)
        {
            GameObject instance = Instantiate(prefab, pos, rot, wallsRoot);
            spawnedWalls.Add(instance);
            return instance;
        }
        return null;
    }

    void AddInteractionMarkers()
    {
        Color fixtureColor = new Color(0.25f, 0.95f, 1f);
        foreach (DoorInteraction door in spawnedDoors)
        {
            if (door == null) continue;
            Transform room = door.transform;
            while (room.parent != null && room.parent != roomsRoot) room = room.parent;
            Vector3 outward = door.GetNetworkAnchor() - room.position;
            InteractionGlow.AddObjectMarker(door.transform, fixtureColor, outward);
        }
        foreach (CabinetInteraction[] room in cabinetRooms)
            foreach (CabinetInteraction cabinet in room)
                if (cabinet != null) InteractionGlow.AddObjectMarker(cabinet.transform, fixtureColor);
        foreach (BarrelInteraction[] room in barrelRooms)
            foreach (BarrelInteraction barrel in room)
                if (barrel != null) InteractionGlow.AddObjectMarker(barrel.transform, fixtureColor);
        foreach (ChairInteraction chair in spawnedChairs)
            if (chair != null) InteractionGlow.AddObjectMarker(chair.transform, fixtureColor);
        foreach (CassetteInteraction cassette in spawnedCassettes)
            if (cassette != null) InteractionGlow.AddObjectMarker(cassette.transform, fixtureColor);
        foreach (BedInteraction bed in roomsRoot.GetComponentsInChildren<BedInteraction>(true))
            if (bed != null) InteractionGlow.AddObjectMarker(bed.transform, fixtureColor);
    }

    private static void EnsureBarrelCollision(GameObject room)
    {
        foreach (MeshFilter mesh in room.GetComponentsInChildren<MeshFilter>())
        {
            if (mesh.sharedMesh == null) continue;
            bool isBarrel = mesh.sharedMesh.name.ToLowerInvariant().Contains("barrel");
            bool hasSolidCollider = false;
            for (Transform node = mesh.transform; node != null && node != room.transform; node = node.parent)
            {
                isBarrel |= node.name.ToLowerInvariant().Contains("barrel");
                foreach (Collider collider in node.GetComponents<Collider>())
                    hasSolidCollider |= collider.enabled && !collider.isTrigger;
            }
            if (!isBarrel || hasSolidCollider) continue;
            // Static imported barrels may have only a mesh. Local bounds avoid
            // runtime mesh cooking and are included in the subsequent NavMesh bake.
            BoxCollider body = mesh.gameObject.AddComponent<BoxCollider>();
            body.center = mesh.sharedMesh.bounds.center;
            body.size = mesh.sharedMesh.bounds.size;
        }
    }

    private static MeshCollider PrepareRoom312CapsuleCollision(Transform capsule)
    {
        MeshCollider visibleBody = null;
        foreach (MeshFilter mesh in capsule.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mesh.name.StartsWith("UCX_", System.StringComparison.OrdinalIgnoreCase))
            {
                // The imported collision proxy fills the hollow capsule like a solid box.
                foreach (Collider proxy in mesh.GetComponents<Collider>()) proxy.enabled = false;
                continue;
            }
            Renderer renderer = mesh.GetComponent<Renderer>();
            if (mesh.sharedMesh == null || renderer == null || !renderer.enabled) continue;
            MeshCollider body = mesh.GetComponent<MeshCollider>();
            if (body == null) body = mesh.gameObject.AddComponent<MeshCollider>();
            body.sharedMesh = mesh.sharedMesh;
            body.convex = false;
            visibleBody = body;
        }
        return visibleBody;
    }

    // The Modern_Closet3 import has separate door meshes but no colliders or hinges.
    private static void PrepareWardrobes(GameObject room)
    {
        foreach (Transform node in room.GetComponentsInChildren<Transform>(true))
        {
            if (!node.name.StartsWith("Modern_Closet3", System.StringComparison.OrdinalIgnoreCase) ||
                node.GetComponent<CabinetInteraction>() != null) continue;

            // Each half of this model needs its own pair of hinges.
            Transform[] left = FindWardrobeParts(node, "DoorL.003");
            Transform[] right = FindWardrobeParts(node, "DoorR.003");
            Transform[] secondLeft = FindWardrobeParts(node, "DoorL.004");
            Transform[] secondRight = FindWardrobeParts(node, "DoorR.004");
            if (left.Length == 0 || right.Length == 0 ||
                secondLeft.Length == 0 || secondRight.Length == 0) continue;

            foreach (MeshFilter mesh in node.GetComponentsInChildren<MeshFilter>(true))
            {
                Renderer renderer = mesh.GetComponent<Renderer>();
                if (mesh.sharedMesh == null || renderer == null || !renderer.enabled ||
                    !renderer.gameObject.activeInHierarchy || mesh.GetComponent<Collider>() != null) continue;
                BoxCollider collider = mesh.gameObject.AddComponent<BoxCollider>();
                collider.center = mesh.sharedMesh.bounds.center;
                collider.size = mesh.sharedMesh.bounds.size;
            }
            CabinetInteraction interaction = node.gameObject.AddComponent<CabinetInteraction>();
            interaction.ConfigureWardrobe(left, right, secondLeft, secondRight);
        }
    }

    private static Transform[] FindWardrobeParts(Transform wardrobe, string prefix)
    {
        List<Transform> parts = new List<Transform>();
        foreach (Renderer renderer in wardrobe.GetComponentsInChildren<Renderer>(true))
        {
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                !renderer.name.Equals(prefix, System.StringComparison.OrdinalIgnoreCase) ||
                renderer.GetComponent<MeshFilter>() == null) continue;
            parts.Add(renderer.transform);
        }
        return parts.ToArray();
    }

    private static BarrelInteraction[] CollectRoomBarrels(GameObject room)
    {
        List<BarrelInteraction> barrels = new List<BarrelInteraction>();
        foreach (Transform node in room.GetComponentsInChildren<Transform>(true))
        {
            // LabBarrels01 is a static shelf/canister set, not a searchable drum.
            if (!node.name.StartsWith("rusted_red_barrel", System.StringComparison.OrdinalIgnoreCase) ||
                (node.parent != null &&
                 node.parent.name.IndexOf("barrel", System.StringComparison.OrdinalIgnoreCase) >= 0) ||
                !node.gameObject.activeInHierarchy ||
                node.GetComponentInChildren<MeshFilter>(true) == null) continue;

            BarrelInteraction interaction = node.GetComponent<BarrelInteraction>();
            if (interaction == null) interaction = node.gameObject.AddComponent<BarrelInteraction>();
            barrels.Add(interaction);
        }
        return barrels.ToArray();
    }

    // 생성된 방에서 침대의 실제 외형 범위를 찾고 상호작용과 몬스터 길찾기 영역을 설정한다.
    private BedInteraction[] CollectBedVisualBounds(GameObject room)
    {
        List<BedInteraction> beds = new List<BedInteraction>();
        foreach (Transform child in room.GetComponentsInChildren<Transform>(true))
        {
            if (!child.name.StartsWith("Cama", System.StringComparison.OrdinalIgnoreCase)) continue;
            Renderer[] renderers = child.GetComponentsInChildren<Renderer>(true);
            bool found = false;
            Bounds visual = default;
            foreach (Renderer renderer in renderers)
            {
                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                if (!found) { visual = renderer.bounds; found = true; }
                else visual.Encapsulate(renderer.bounds);
            }
            if (!found) continue;
            // 메시 외형 범위는 몬스터 스폰 위치가 침대와 겹치는지 검사할 때도 사용한다.
            bedVisualBounds.Add(visual);
            BedInteraction interaction = child.GetComponent<BedInteraction>();
            if (interaction == null) interaction = child.gameObject.AddComponent<BedInteraction>();
            interaction.Configure(visual);
            beds.Add(interaction);
            // 침대 위에 보이지 않는 BoxCollider를 씌우면 플레이어가 매트리스로 점프할 수 없다.
            // 충돌은 침대 원본 콜라이더에 맡기고, 이 영역만 NavMesh에서 걸을 수 없게 만든다.
            float floorY = Mathf.Min(room.transform.position.y, visual.min.y);
            // 침대 외형의 바닥부터 윗면까지 덮는 길찾기 전용 영역이다. 물리 충돌은 없다.
            GameObject footprint = new GameObject("Runtime Bed Footprint");
            footprint.transform.SetParent(room.transform);
            footprint.transform.position = new Vector3(
                visual.center.x, (floorY + visual.max.y) * 0.5f, visual.center.z);
            NavMeshModifierVolume obstacle = footprint.AddComponent<NavMeshModifierVolume>();
            obstacle.center = Vector3.zero;
            obstacle.size = new Vector3(visual.size.x,
                Mathf.Max(0.2f, visual.max.y - floorY), visual.size.z);
            obstacle.area = NavMesh.GetAreaFromName("Not Walkable");
        }
        return beds.ToArray();
    }

    bool NeedsCorridorWall(int cx, int cz, int nx, int nz)
    {
        // A 1x1 room prefab supplies its own perimeter walls. Do not spawn a
        // second corridor wall on that shared edge.
        if (oneByOneRoomCells.Contains(new Vector2Int(nx, nz)))
            return false;

        return !IsPath(cx, cz, nx, nz);
    }

    bool IsPath(int cx, int cz, int nx, int nz)
    {
        if (nx >= 0 && nx < mapSize && nz >= 0 && nz < mapSize && map[nx, nz] == 0 &&
            openEmptyEdges.Contains(EmptyEdgeKey(cx, cz, nx, nz)))
            return true;
        return IsConnectedEdge(new Vector2Int(cx, cz), new Vector2Int(nx, nz));
    }

    bool IsWalkableEdge(Vector2Int from, Vector2Int to)
    {
        if (to.x <= 0 || to.x >= mapSize - 1 || to.y <= 0 || to.y >= mapSize - 1)
            return false;

        int current = map[from.x, from.y];
        int neighbor = map[to.x, to.y];
        if (current == 0 && neighbor == 0) return true;
        if (current == 0 && (neighbor == 1 || neighbor == 3))
            return openEmptyEdges.Contains(EmptyEdgeKey(to.x, to.y, from.x, from.y));
        if (neighbor == 0 && (current == 1 || current == 3))
            return openEmptyEdges.Contains(EmptyEdgeKey(from.x, from.y, to.x, to.y));
        return IsConnectedEdge(from, to);
    }

    // Collider walls can divide a logically connected map into separate spaces.
    bool CollectReachableSpawnPoints()
    {
        validSpawnPoints.Clear();
        walkableCenters.Clear();
        float startOffset = -(mapSize * tileSize) / 2f + (tileSize / 2f);
        bool[,] clear = new bool[mapSize, mapSize];
        bool[,] visited = new bool[mapSize, mapSize];
        Vector2Int[] dirs = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };
        for (int x = 0; x < mapSize; x++)
        {
            for (int z = 0; z < mapSize; z++)
            {
                if (x > 0 && x < mapSize - 1 && z > 0 && z < mapSize - 1)
                    clear[x, z] = IsSpawnClear(new Vector3(startOffset + x * tileSize, 1f,
                                                         startOffset + z * tileSize));
            }
        }

        List<Vector3> largestArea = new List<Vector3>();
        int corridorAreas = 0;
        for (int x = 0; x < mapSize; x++)
        {
            for (int z = 0; z < mapSize; z++)
            {
                if (!clear[x, z] || visited[x, z]) continue;
                List<Vector3> area = new List<Vector3>();
                List<Vector3> areaCenters = new List<Vector3>();
                Queue<Vector2Int> queue = new Queue<Vector2Int>();
                queue.Enqueue(new Vector2Int(x, z));
                visited[x, z] = true;
                bool containsCorridor = false;

                while (queue.Count > 0)
                {
                    Vector2Int curr = queue.Dequeue();
                    Vector3 worldPos = new Vector3(startOffset + curr.x * tileSize, 1f,
                                                   startOffset + curr.y * tileSize);
                    areaCenters.Add(worldPos);
                    if (map[curr.x, curr.y] == 1 || map[curr.x, curr.y] == 3)
                        containsCorridor = true;
                    if (map[curr.x, curr.y] != 0 && map[curr.x, curr.y] != 3)
                        area.Add(worldPos);

                    foreach (var dir in dirs)
                    {
                        Vector2Int next = curr + dir;
                        if (next.x < 0 || next.x >= mapSize || next.y < 0 || next.y >= mapSize ||
                            visited[next.x, next.y] || !clear[next.x, next.y] ||
                            !IsWalkableEdge(curr, next)) continue;

                        Vector3 nextPos = new Vector3(startOffset + next.x * tileSize, 1f,
                                                      startOffset + next.y * tileSize);
                        if (!IsPassageClear(worldPos, nextPos)) continue;
                        visited[next.x, next.y] = true;
                        queue.Enqueue(next);
                    }
                }
                if (containsCorridor)
                {
                    corridorAreas++;
                    if (area.Count > largestArea.Count)
                    {
                        largestArea = area;
                        walkableCenters.Clear();
                        walkableCenters.AddRange(areaCenters);
                    }
                }
            }
        }
        validSpawnPoints.AddRange(largestArea);
        // The general pool mixes corridors (1) and furnished rooms (2).
        // Reserve corridor cells for monsters so a bed cannot be their start.
        foreach (Vector3 point in walkableCenters)
        {
            int x = Mathf.RoundToInt((point.x - startOffset) / tileSize);
            int z = Mathf.RoundToInt((point.z - startOffset) / tileSize);
            if (x >= 0 && x < mapSize && z >= 0 && z < mapSize && map[x, z] == 1)
                corridorMonsterSpawns.Add(point);
        }
        // The locked room has its own fixed clue. No player, monster, field
        // clue, or random supply may start behind its closed gate.
        if (hasPuzzleRoom)
            validSpawnPoints.RemoveAll(point =>
                new Vector2(point.x - puzzleRoomCenter.x, point.z - puzzleRoomCenter.z).sqrMagnitude <
                tileSize * tileSize * 0.16f);
        for (int powerIndex = 0; powerIndex < powerRoomCount; powerIndex++)
        {
            Vector3 center = powerRoomCenters[powerIndex];
            validSpawnPoints.RemoveAll(point =>
                new Vector2(point.x - center.x, point.z - center.z).sqrMagnitude <
                tileSize * tileSize * 0.16f);
        }
        if (corridorAreas != 1)
            Debug.LogWarning($"[MapGenerator] Found {corridorAreas} separate corridor areas; retrying this layout.");
        return corridorAreas == 1;
    }

    bool IsPassageClear(Vector3 from, Vector3 to)
    {
        float radius = Mathf.Max(0.1f, spawnRadius);
        float height = Mathf.Max(spawnHeight, radius * 2f);
        Vector3 direction = to - from;
        Vector3 bottom = from + Vector3.up * radius;
        Vector3 top = from + Vector3.up * (height - radius);
        return !Physics.CapsuleCast(bottom, top, radius, direction.normalized,
                                    direction.magnitude, ~0, QueryTriggerInteraction.Ignore);
    }

    bool IsSpawnClear(Vector3 position)
    {
        float radius = Mathf.Max(0.1f, spawnRadius);
        float height = Mathf.Max(spawnHeight, radius * 2f);
        Vector3 bottom = position + Vector3.up * radius;
        Vector3 top = position + Vector3.up * (height - radius);
        return !Physics.CheckCapsule(bottom, top, radius, ~0, QueryTriggerInteraction.Ignore);
    }

    bool SpawnEntities(int generationSeed)
    {
        if (validSpawnPoints.Count < 4)
        {
            Debug.LogError("[MapGenerator] 유효한 스폰 포인트가 부족합니다.");
            return false;
        }

        Vector3 p1Pos = GetRandomSpawnPoint(removePoint: true);
        NetworkClient network = NetworkClient.Instance;
        GameObject firstPrefab = PlayerPrefabForRole(network != null ? network.Role1 : PlayerRole.Detector,
            player1Prefab);
        GameObject secondPrefab = PlayerPrefabForRole(network != null ? network.Role2 : PlayerRole.Explorer,
            player2Prefab);
        if (firstPrefab == null || secondPrefab == null || monsterPrefab == null || monster2Prefab == null)
        {
            Debug.LogError("[MapGenerator] A required player or monster prefab is missing.");
            return false;
        }
        CreateGameplayGroups();
        GameObject p1 = Instantiate(firstPrefab, p1Pos, Quaternion.identity, playersRoot);
        p1.name = "Player1";
        AlignPlayerToFloor(p1, p1Pos);
        spawnedEntities.Add(p1);

        // Keep both players close enough to find the cooperative puzzle during a demo.
        Vector3 p2Pos = GetNearbySpawnPoint(p1Pos);
        GameObject p2 = Instantiate(secondPrefab, p2Pos, Quaternion.identity, playersRoot);
        p2.name = "Player2";
        AlignPlayerToFloor(p2, p2Pos);
        spawnedEntities.Add(p2);
        List<GameObject> spawnedPlayers = new List<GameObject> { p1, p2 };
        int participantCount = network != null ? network.PlayerCount : 2;
        for (int id = 3; id <= participantCount; id++)
        {
            GameObject prefab = PlayerPrefabForRole(network.GetRole(id), null);
            if (prefab == null || validSpawnPoints.Count == 0) return false;
            Vector3 position = GetNearbySpawnPoint(p1Pos);
            GameObject player = Instantiate(prefab, position, Quaternion.identity, playersRoot);
            player.name = "Player" + id;
            AlignPlayerToFloor(player, position);
            spawnedEntities.Add(player);
            spawnedPlayers.Add(player);
        }

        Vector3 monsterPos = GetEarlyMonsterSpawnPoint(monsterPrefab, p1Pos, 30f, spawnedPlayers.ConvertAll(player => player.transform.position).ToArray());
        if (float.IsInfinity(monsterPos.x)) monsterPos = GetFarthestSpawnPoint(p1Pos, minMonsterDistance);
        if (float.IsInfinity(monsterPos.x)) return false;
        if (NavMesh.SamplePosition(monsterPos, out NavMeshHit monsterHit, 2f, NavMesh.AllAreas) &&
            Vector2.Distance(new Vector2(monsterPos.x, monsterPos.z),
                             new Vector2(monsterHit.position.x, monsterHit.position.z)) <= 0.5f)
            monsterPos = monsterHit.position;
        else
        {
            Debug.LogError($"[MapGenerator] Monster spawn moved off its validated floor: {monsterPos}.");
            return false;
        }
        GameObject monster = Instantiate(monsterPrefab, monsterPos, Quaternion.identity, monstersRoot);
        monster.name = "Monster1";
        spawnedEntities.Add(monster);

        List<Vector3> occupiedPositions = new List<Vector3>();
        foreach (GameObject player in spawnedPlayers) occupiedPositions.Add(player.transform.position);
        occupiedPositions.Add(monsterPos);
        Vector3 monster2Pos = GetFarthestSpawnPointFromAll(occupiedPositions.ToArray());
        if (float.IsInfinity(monster2Pos.x)) return false;
        if (NavMesh.SamplePosition(monster2Pos, out NavMeshHit monster2Hit, 2f, NavMesh.AllAreas) &&
            Vector2.Distance(new Vector2(monster2Pos.x, monster2Pos.z),
                             new Vector2(monster2Hit.position.x, monster2Hit.position.z)) <= 0.5f)
            monster2Pos = monster2Hit.position;
        else
        {
            Debug.LogError($"[MapGenerator] Monster 2 spawn moved off its validated floor: {monster2Pos}.");
            return false;
        }
        GameObject monster2 = Instantiate(monster2Prefab, monster2Pos, Quaternion.identity, monstersRoot);
        monster2.name = "Monster2";
        spawnedEntities.Add(monster2);
        Debug.Log($"[MapGenerator] Monster roots: 1={monster.transform.position}, 2={monster2.transform.position}, separation={Vector3.Distance(monster.transform.position, monster2.transform.position):F1}m.");
        LogMonsterVisualOffset(monster);
        LogMonsterVisualOffset(monster2);
        if (NavMesh.FindClosestEdge(monster2Pos, out NavMeshHit monster2Edge, NavMesh.AllAreas))
            Debug.Log($"[MapGenerator] Monster 2 spawn {monster2Pos}, NavMesh edge clearance {monster2Edge.distance:F2}m, bed blockers {bedVisualBounds.Count}.");
        var monsterList = new List<GameObject> { monster, monster2 };
        if (monster3Prefab != null)
        {
            occupiedPositions.Add(monster2Pos);
            Vector3 monster3Pos = GetEarlyMonsterSpawnPoint(monster3Prefab, p1Pos, 42f, occupiedPositions.ToArray());
            if (float.IsInfinity(monster3Pos.x)) monster3Pos = GetFarthestSpawnPointForPrefab(monster3Prefab, occupiedPositions.ToArray());
            if (float.IsInfinity(monster3Pos.x)) return false;
            if (!NavMesh.SamplePosition(monster3Pos, out NavMeshHit monster3Hit, 2f, NavMesh.AllAreas) ||
                Vector2.Distance(new Vector2(monster3Pos.x, monster3Pos.z),
                    new Vector2(monster3Hit.position.x, monster3Hit.position.z)) > 0.5f) return false;
            GameObject monster3 = Instantiate(monster3Prefab, monster3Hit.position, Quaternion.identity, monstersRoot);
            monster3.name = "Monster3";
            spawnedEntities.Add(monster3);
            monsterList.Add(monster3);
            LogMonsterVisualOffset(monster3);
            occupiedPositions.Add(monster3Hit.position);
            GameObject[] additionalPrefabs = { monsterPrefab, monster2Prefab, monster3Prefab };
            for (int i = 0; i < additionalPrefabs.Length; i++)
            {
                int monsterId = i + 4;
                Vector3 spawn = GetFarthestSpawnPointForPrefab(additionalPrefabs[i], occupiedPositions.ToArray());
                if (float.IsInfinity(spawn.x) ||
                    !NavMesh.SamplePosition(spawn, out NavMeshHit hit, 2f, NavMesh.AllAreas) ||
                    Vector2.Distance(new Vector2(spawn.x, spawn.z),
                        new Vector2(hit.position.x, hit.position.z)) > 0.5f) return false;
                GameObject additional = Instantiate(additionalPrefabs[i], hit.position,
                    Quaternion.identity, monstersRoot);
                MonsterNetworkSetup setup = additional.GetComponent<MonsterNetworkSetup>();
                if (setup == null) { DisposeGeneratedObject(additional); return false; }
                setup.monsterId = monsterId;
                additional.name = "Monster" + monsterId;
                spawnedEntities.Add(additional);
                monsterList.Add(additional);
                occupiedPositions.Add(hit.position);
                LogMonsterVisualOffset(additional);
            }
        }
        GameObject[] spawnedMonsters = monsterList.ToArray();

        ItemData clueData = null;
        List<GameObject> ordinaryItemPrefabs = new List<GameObject>();
        if (itemPrefabs != null)
            foreach (GameObject itemPrefab in itemPrefabs)
            {
                if (itemPrefab == null) continue;
                PotionItem item = itemPrefab.GetComponent<PotionItem>();
                if (item != null && item.itemData != null && item.itemData.type == ItemData.ItemType.Clue)
                    clueData = item.itemData;
                else
                    ordinaryItemPrefabs.Add(itemPrefab);
            }
        // Runtime-only marker keeps the decoy in the same random candidate pool.
        // SpawnRandomItem handles this marker without instantiating it.
        GameObject decoyCandidate = new GameObject("Sound decoy random candidate");
        decoyCandidate.transform.SetParent(gameplayRoot, false);
        decoyCandidate.SetActive(false);
        PotionItem decoyMarker = decoyCandidate.AddComponent<PotionItem>();
        decoyMarker.itemId = 0; // Candidate only; never registered as a pickup.
        decoyMarker.itemData = GetDecoyItemData();
        ordinaryItemPrefabs.Add(decoyCandidate);
        if (clueData == null || powerRoomCount != 3 || validSpawnPoints.Count < 2)
        {
            Debug.LogError("[MapGenerator] Three clues require a clue prefab, three Room111 missions, and free spawn points.");
            return false;
        }

        List<PotionItem> spawnedPotions = new List<PotionItem>();
        PotionItem[] powerClues = new PotionItem[3];
        for (int powerIndex = 0; powerIndex < 3; powerIndex++)
        {
            // The three Room111 clues are the only collectible evidence for progress.
            powerClues[powerIndex] = CreateCluePickup(powerRoomCenters[powerIndex], clueData, powerIndex + 1);
            spawnedEntities.Add(powerClues[powerIndex].gameObject);
            spawnedPotions.Add(powerClues[powerIndex]);
        }

        GameObject powerRoot = new GameObject("Power restoration quest");
        powerRoot.transform.SetParent(gameplayRoot, false);
        PowerRestoration power = powerRoot.AddComponent<PowerRestoration>();
        for (int powerIndex = 0; powerIndex < 3; powerIndex++)
            power.SetLockedClue(powerIndex, powerClues[powerIndex].gameObject);
        for (int i = 0; i < 6; i++)
            power.CreateObject(i, i >= 3 ? powerRoomBreakerPositions[i - 3] : GetFuseSpawnAwayFromPowerRooms(i));

        // Room 212 has visible pickups beside the broken grower and inside the open box.
        if (room212ItemSpawns.Count > 0)
        {
            List<GameObject> floorItemPrefabs = ordinaryItemPrefabs.FindAll(prefab =>
            {
                PotionItem item = prefab != null ? prefab.GetComponent<PotionItem>() : null;
                return item != null && item.itemData != null &&
                    item.itemData.type != ItemData.ItemType.Clue;
            });
            if (floorItemPrefabs.Count > 0)
            {
                System.Random floorRandom = new System.Random(generationSeed ^ 0x212200);
                for (int i = 0; i < room212ItemSpawns.Count; i++)
                {
                    Vector3 floor = room212ItemSpawns[i];
                    GameObject itemObject = SpawnRandomItem(
                        floorItemPrefabs[floorRandom.Next(floorItemPrefabs.Count)], floor);
                    PotionItem pickup = itemObject.GetComponent<PotionItem>();
                    if (pickup == null) { DisposeGeneratedObject(itemObject); continue; }
                    pickup.itemId = 100 + i; // Field IDs are separate from hidden rewards and power parts.
                    float visualBottom = float.PositiveInfinity;
                    foreach (Renderer renderer in itemObject.GetComponentsInChildren<Renderer>(true))
                        if (renderer.enabled && renderer.gameObject.activeInHierarchy)
                            visualBottom = Mathf.Min(visualBottom, renderer.bounds.min.y);
                    if (!float.IsPositiveInfinity(visualBottom))
                        itemObject.transform.position += Vector3.up * (floor.y + 0.02f - visualBottom);
                    if (room212BoxSpawnIndices.Contains(i))
                    {
                        // The box walls block the player from touching the item's small prefab trigger.
                        SphereCollider reach = itemObject.AddComponent<SphereCollider>();
                        reach.isTrigger = true;
                        reach.center = itemObject.transform.InverseTransformPoint(floor + Vector3.up * 0.75f);
                        Vector3 scale = itemObject.transform.lossyScale;
                        float maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
                        reach.radius = 1.45f / Mathf.Max(0.01f, maxScale);
                    }
                    else
                    {
                        Vector3 approach = room212CornerInteractionSpawns[i];
                        if (NavMesh.SamplePosition(approach, out NavMeshHit reachable, 1.5f, NavMesh.AllAreas))
                            approach = reachable.position;
                        pickup.SetInteractionPosition(approach);
                        pickup.SetProximityInteraction(1.1f);
                    }
                    spawnedEntities.Add(itemObject);
                    spawnedPotions.Add(pickup);
                }
            }
            else Debug.LogWarning("[MapGenerator] No eligible item prefab for Room 212 floor pickup.");
        }

        // A separate seed preserves the existing Room 212 item choices.
        if (room312LowerShelves.Count > 0)
        {
            List<GameObject> shelfItemPrefabs = ordinaryItemPrefabs.FindAll(prefab =>
            {
                PotionItem item = prefab != null ? prefab.GetComponent<PotionItem>() : null;
                return item != null && item.itemData != null &&
                    item.itemData.type != ItemData.ItemType.Clue;
            });
            if (shelfItemPrefabs.Count > 0)
            {
                System.Random shelfRandom = new System.Random(generationSeed ^ 0x312101);
                for (int i = 0; i < room312LowerShelves.Count; i++)
                {
                    Transform shelf = room312LowerShelves[i];
                    float surfaceY = float.NegativeInfinity;
                    foreach (Renderer renderer in shelf.GetComponentsInChildren<Renderer>(true))
                        if (renderer.enabled && renderer.gameObject.activeInHierarchy)
                            surfaceY = Mathf.Max(surfaceY, renderer.bounds.max.y);
                    if (float.IsNegativeInfinity(surfaceY)) continue;

                    Vector3 surface = new Vector3(shelf.position.x, surfaceY, shelf.position.z);
                    GameObject itemObject = SpawnRandomItem(
                        shelfItemPrefabs[shelfRandom.Next(shelfItemPrefabs.Count)], surface);
                    PotionItem pickup = itemObject.GetComponent<PotionItem>();
                    if (pickup == null) { DisposeGeneratedObject(itemObject); continue; }
                    pickup.itemId = 120 + i;
                    float visualBottom = float.PositiveInfinity;
                    foreach (Renderer renderer in itemObject.GetComponentsInChildren<Renderer>(true))
                        if (renderer.enabled && renderer.gameObject.activeInHierarchy)
                            visualBottom = Mathf.Min(visualBottom, renderer.bounds.min.y);
                    if (!float.IsPositiveInfinity(visualBottom))
                        itemObject.transform.position += Vector3.up * (surfaceY + 0.01f - visualBottom);

                    SphereCollider reach = itemObject.AddComponent<SphereCollider>();
                    reach.isTrigger = true;
                    reach.center = itemObject.transform.InverseTransformPoint(
                        surface + Vector3.up * 0.45f + Vector3.back * 0.35f);
                    Vector3 scale = itemObject.transform.lossyScale;
                    float maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
                    reach.radius = 1.2f / Mathf.Max(0.01f, maxScale);
                    spawnedEntities.Add(itemObject);
                    spawnedPotions.Add(pickup);
                }
            }
            else Debug.LogWarning("[MapGenerator] No eligible item prefab for Room 312 lower shelf.");
        }

        if (room312Capsules.Count > 0)
        {
            List<GameObject> capsuleItems = ordinaryItemPrefabs.FindAll(prefab =>
            {
                PotionItem item = prefab != null ? prefab.GetComponent<PotionItem>() : null;
                return item != null && item.itemData != null &&
                    item.itemData.type != ItemData.ItemType.Clue;
            });
            if (capsuleItems.Count > 0)
            {
                System.Random capsuleRandom = new System.Random(generationSeed ^ 0x312C11);
                for (int i = 0; i < room312Capsules.Count; i++)
                {
                    MeshCollider body = room312Capsules[i];
                    Renderer shell = body.GetComponent<Renderer>();
                    Bounds bounds = shell.bounds;
                    Vector3 towardRoom = body.transform.parent.TransformDirection(Vector3.left);
                    Vector3 inside = bounds.center + towardRoom * (bounds.extents.x * 0.64f);
                    Ray floorRay = new Ray(new Vector3(inside.x, bounds.min.y + 2f, inside.z),
                        Vector3.down);
                    if (!body.Raycast(floorRay, out RaycastHit floorHit, 3f))
                    {
                        Debug.LogWarning("[MapGenerator] Room 312 capsule has no reachable inner floor.");
                        continue;
                    }
                    Vector3 floor = floorHit.point;
                    GameObject itemObject = SpawnRandomItem(
                        capsuleItems[capsuleRandom.Next(capsuleItems.Count)], floor);
                    PotionItem pickup = itemObject.GetComponent<PotionItem>();
                    if (pickup == null) { DisposeGeneratedObject(itemObject); continue; }
                    pickup.itemId = 130 + i;
                    float visualBottom = float.PositiveInfinity;
                    foreach (Renderer renderer in itemObject.GetComponentsInChildren<Renderer>(true))
                        if (renderer.enabled && renderer.gameObject.activeInHierarchy)
                            visualBottom = Mathf.Min(visualBottom, renderer.bounds.min.y);
                    if (!float.IsPositiveInfinity(visualBottom))
                        itemObject.transform.position += Vector3.up * (floor.y + 0.02f - visualBottom);

                    Vector3 interactionPoint = floor + towardRoom * 0.6f + Vector3.up * 0.8f;
                    pickup.SetInteractionPosition(interactionPoint);
                    pickup.SetProximityInteraction(1.15f);
                    SphereCollider reach = itemObject.AddComponent<SphereCollider>();
                    reach.isTrigger = true;
                    reach.center = itemObject.transform.InverseTransformPoint(interactionPoint);
                    Vector3 scale = itemObject.transform.lossyScale;
                    float maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
                    reach.radius = 1.15f / Mathf.Max(0.01f, maxScale);
                    spawnedEntities.Add(itemObject);
                    spawnedPotions.Add(pickup);
                }
            }
            else Debug.LogWarning("[MapGenerator] No eligible item prefab for Room 312 capsule.");
        }

        // Place the Room 313 pickup on the top shelf above the chair.
        if (room313Bookshelves.Count > 0)
        {
            List<GameObject> bookshelfItems = ordinaryItemPrefabs.FindAll(prefab =>
            {
                PotionItem item = prefab != null ? prefab.GetComponent<PotionItem>() : null;
                return item != null && item.itemData != null &&
                    item.itemData.type != ItemData.ItemType.Clue;
            });
            if (bookshelfItems.Count > 0)
            {
                System.Random bookshelfRandom = new System.Random(generationSeed ^ 0x313101);
                for (int i = 0; i < room313Bookshelves.Count; i++)
                {
                    MeshCollider body = room313Bookshelves[i];
                    Transform bookshelf = body.transform;
                    // Raycast onto the upper shelf, just behind its front lip.
                    Vector3 inside = bookshelf.TransformPoint(new Vector3(-0.10f, 2.2f, -0.11f));
                    if (!body.Raycast(new Ray(inside, Vector3.down), out RaycastHit shelfHit, 1.5f))
                    {
                        Debug.LogWarning("[MapGenerator] Room 313 bookshelf shelf surface was not found.");
                        continue;
                    }
                    Vector3 surface = shelfHit.point;
                    GameObject itemObject = SpawnRandomItem(
                        bookshelfItems[bookshelfRandom.Next(bookshelfItems.Count)], surface);
                    PotionItem pickup = itemObject.GetComponent<PotionItem>();
                    if (pickup == null) { DisposeGeneratedObject(itemObject); continue; }
                    pickup.itemId = 140 + i;
                    Bounds visualBounds = default;
                    bool hasVisual = false;
                    foreach (Renderer renderer in itemObject.GetComponentsInChildren<Renderer>(true))
                        if (renderer.enabled && renderer.gameObject.activeInHierarchy)
                        {
                            if (!hasVisual) { visualBounds = renderer.bounds; hasVisual = true; }
                            else visualBounds.Encapsulate(renderer.bounds);
                        }
                    if (!hasVisual)
                    {
                        Debug.LogWarning("[MapGenerator] Room 313 bookshelf item has no visible model.");
                        DisposeGeneratedObject(itemObject);
                        continue;
                    }
                    float longestSide = Mathf.Max(visualBounds.size.x,
                        visualBounds.size.y, visualBounds.size.z);
                    if (longestSide > 0.001f)
                        itemObject.transform.localScale *= 0.9f / longestSide;

                    hasVisual = false;
                    foreach (Renderer renderer in itemObject.GetComponentsInChildren<Renderer>(true))
                        if (renderer.enabled && renderer.gameObject.activeInHierarchy)
                        {
                            if (!hasVisual) { visualBounds = renderer.bounds; hasVisual = true; }
                            else visualBounds.Encapsulate(renderer.bounds);
                        }
                    itemObject.transform.position += new Vector3(
                        surface.x - visualBounds.center.x,
                        surface.y + 0.015f - visualBounds.min.y,
                        surface.z - visualBounds.center.z);

                    // The item is high above the player. Use a reachable point
                    // on the floor side of the shelf for both prompt and server range.
                    Vector3 interactionPosition = new Vector3(
                        surface.x, bookshelf.position.y + 1.1f, surface.z) -
                        bookshelf.forward * 0.9f;
                    pickup.SetInteractionPosition(interactionPosition);
                    pickup.SetProximityInteraction(1.6f);
                    spawnedEntities.Add(itemObject);
                    spawnedPotions.Add(pickup);
                }
            }
            else Debug.LogWarning("[MapGenerator] No eligible item prefab for Room 313 bookshelf.");
        }

        // Other ordinary items remain in the searchable furniture below.

        for (int i = 0; i < spawnedChairs.Count; i++) spawnedChairs[i].NetworkId = i + 1;
        for (int i = 0; i < spawnedCassettes.Count; i++) spawnedCassettes[i].NetworkId = i + 1;
        List<BarrelInteraction> allBarrels = new List<BarrelInteraction>();
        foreach (BarrelInteraction[] roomBarrels in barrelRooms) allBarrels.AddRange(roomBarrels);
        for (int i = 0; i < allBarrels.Count; i++) allBarrels[i].NetworkId = i + 1;
        List<BedInteraction> allBeds = new List<BedInteraction>();
        foreach (BedInteraction[] roomBeds in bedRooms) allBeds.AddRange(roomBeds);
        for (int i = 0; i < allBeds.Count; i++) allBeds[i].NetworkId = i + 1;
        if (NetworkClient.Instance != null)
            NetworkClient.Instance.RegisterProps(spawnedChairs.ToArray(), spawnedCassettes.ToArray(),
                allBarrels.ToArray(), allBeds.ToArray());

        NetworkClient currentNetwork = NetworkClient.Instance;
        if (currentNetwork != null && spawnedChairs.Count > 0)
        {
            // 단서 4개는 고정 퀘스트 아이템으로 유지한다.
            List<GameObject> hiddenItemPrefabs = ordinaryItemPrefabs.FindAll(prefab =>
            {
                PotionItem item = prefab != null ? prefab.GetComponent<PotionItem>() : null;
                return item != null && item.itemData != null &&
                    item.itemData.type != ItemData.ItemType.Clue;
            });
            if (hiddenItemPrefabs.Count > 0)
            {
                List<ChairInteraction> candidates = new List<ChairInteraction>(spawnedChairs);
                // 별도 시드 난수로 섞어 기존 일반 아이템 드롭 순서를 바꾸지 않는다.
                System.Random chairRandom = new System.Random(generationSeed ^ 0x4A17B);
                for (int i = candidates.Count - 1; i > 0; i--)
                {
                    int swap = chairRandom.Next(i + 1);
                    ChairInteraction other = candidates[i];
                    candidates[i] = candidates[swap];
                    candidates[swap] = other;
                }
                for (int i = hiddenItemPrefabs.Count - 1; i > 0; i--)
                {
                    int swap = chairRandom.Next(i + 1);
                    GameObject other = hiddenItemPrefabs[i];
                    hiddenItemPrefabs[i] = hiddenItemPrefabs[swap];
                    hiddenItemPrefabs[swap] = other;
                }
                GameObject healReward = hiddenItemPrefabs.Find(prefab =>
                    prefab.GetComponent<PotionItem>().itemData.type == ItemData.ItemType.Heal);
                // 의자 약 3분의 1을 고른다. 복도 보급품 대신 첫 두 보상은 회복 아이템으로 보장한다.
                int hiddenCount = (candidates.Count + 1) / 3;
                for (int i = 0; i < hiddenCount; i++)
                {
                    ChairInteraction chair = candidates[i];
                    GameObject selectedPrefab = i < 2 && healReward != null
                        ? healReward : hiddenItemPrefabs[i % hiddenItemPrefabs.Count];
                    GameObject itemObject = SpawnRandomItem(selectedPrefab,
                        chair.HiddenItemPosition);
                    PotionItem pickup = itemObject.GetComponent<PotionItem>();
                    if (pickup == null) { DisposeGeneratedObject(itemObject); continue; }
                    // 일반 아이템 및 전원 퀘스트 ID와 겹치지 않도록 1000부터 부여한다.
                    pickup.itemId = 1000 + i;
                    chair.SetHiddenItem(itemObject);
                    spawnedEntities.Add(itemObject);
                    spawnedPotions.Add(pickup);
                }
            }
            else Debug.LogWarning("[MapGenerator] No eligible item prefab for chair discoveries.");
        }

        if (currentNetwork != null && spawnedCassettes.Count > 0)
        {
            List<GameObject> cassetteItemPrefabs = ordinaryItemPrefabs.FindAll(prefab =>
            {
                PotionItem item = prefab != null ? prefab.GetComponent<PotionItem>() : null;
                return item != null && item.itemData != null &&
                    item.itemData.type != ItemData.ItemType.Clue;
            });
            if (cassetteItemPrefabs.Count > 0)
            {
                System.Random cassetteRandom = new System.Random(generationSeed ^ 0xCA55E);
                for (int i = 0; i < spawnedCassettes.Count; i++)
                {
                    CassetteInteraction cassette = spawnedCassettes[i];
                    GameObject reward = SpawnRandomItem(
                        cassetteItemPrefabs[cassetteRandom.Next(cassetteItemPrefabs.Count)],
                        cassette.transform.position);
                    PotionItem pickup = reward.GetComponent<PotionItem>();
                    if (pickup == null) { DisposeGeneratedObject(reward); continue; }
                    pickup.itemId = 2000 + i; // 일반 아이템과 의자 보상 ID를 피한다.
                    cassette.SetReward(reward);
                    spawnedEntities.Add(reward);
                    spawnedPotions.Add(pickup);
                }
            }
            else Debug.LogWarning("[MapGenerator] No eligible item prefab for cassette rewards.");
        }

        // 드럼통 세 개가 있는 방도 보상은 방마다 하나만 준다. 나머지 드럼통은 비어 있다.
        if (currentNetwork != null && barrelRooms.Count > 0)
        {
            List<GameObject> barrelItemPrefabs = ordinaryItemPrefabs.FindAll(prefab =>
            {
                PotionItem item = prefab != null ? prefab.GetComponent<PotionItem>() : null;
                return item != null && item.itemData != null &&
                    item.itemData.type != ItemData.ItemType.Clue;
            });
            if (barrelItemPrefabs.Count > 0)
            {
                System.Random barrelRandom = new System.Random(generationSeed ^ 0x7B493);
                for (int i = barrelItemPrefabs.Count - 1; i > 0; i--)
                {
                    int swap = barrelRandom.Next(i + 1);
                    GameObject other = barrelItemPrefabs[i];
                    barrelItemPrefabs[i] = barrelItemPrefabs[swap];
                    barrelItemPrefabs[swap] = other;
                }
                for (int i = 0; i < barrelRooms.Count; i++)
                {
                    BarrelInteraction[] barrels = barrelRooms[i];
                    BarrelInteraction selected = barrels[barrelRandom.Next(barrels.Length)];
                    GameObject reward = SpawnRandomItem(barrelItemPrefabs[i % barrelItemPrefabs.Count],
                        selected.transform.position);
                    PotionItem pickup = reward.GetComponent<PotionItem>();
                    if (pickup == null) { DisposeGeneratedObject(reward); continue; }
                    pickup.itemId = 3000 + i; // 일반·의자·카세트 아이템 ID와 구분한다.
                    selected.SetReward(reward);
                    spawnedEntities.Add(reward);
                    spawnedPotions.Add(pickup);
                }
            }
            else Debug.LogWarning("[MapGenerator] No eligible item prefab for barrel rewards.");
        }

        // 드럼통과 동일하게 침대가 있는 방마다 침대 하나에만 일반 아이템을 숨긴다.
        if (currentNetwork != null && bedRooms.Count > 0)
        {
            List<GameObject> bedItemPrefabs = ordinaryItemPrefabs.FindAll(prefab =>
            {
                PotionItem item = prefab != null ? prefab.GetComponent<PotionItem>() : null;
                return item != null && item.itemData != null &&
                    item.itemData.type != ItemData.ItemType.Clue;
            });
            if (bedItemPrefabs.Count > 0)
            {
                System.Random bedRandom = new System.Random(generationSeed ^ 0xBED49);
                for (int i = bedItemPrefabs.Count - 1; i > 0; i--)
                {
                    int swap = bedRandom.Next(i + 1);
                    GameObject other = bedItemPrefabs[i];
                    bedItemPrefabs[i] = bedItemPrefabs[swap];
                    bedItemPrefabs[swap] = other;
                }
                for (int i = 0; i < bedRooms.Count; i++)
                {
                    BedInteraction[] beds = bedRooms[i];
                    BedInteraction selected = beds[bedRandom.Next(beds.Length)];
                    GameObject reward = SpawnRandomItem(bedItemPrefabs[i % bedItemPrefabs.Count],
                        selected.transform.position);
                    PotionItem pickup = reward.GetComponent<PotionItem>();
                    if (pickup == null) { DisposeGeneratedObject(reward); continue; }
                    pickup.itemId = 4000 + i; // 다른 보상 아이템 ID와 구분한다.
                    selected.SetReward(reward);
                    spawnedEntities.Add(reward);
                    spawnedPotions.Add(pickup);
                }
            }
            else Debug.LogWarning("[MapGenerator] No eligible item prefab for bed rewards.");
        }

        // 서버에 캐비닛 보상 ID가 아직 등록되지 않아 오프라인에서만 생성한다.
        int cabinetId = 0;
        foreach (CabinetInteraction[] roomCabinets in cabinetRooms)
            foreach (CabinetInteraction cabinet in roomCabinets) cabinet.NetworkId = ++cabinetId;
        if (currentNetwork != null && cabinetRooms.Count > 0)
        {
            // 진행에 필요한 단서는 캐비닛의 랜덤 보상에서 제외한다.
            List<GameObject> cabinetItems = ordinaryItemPrefabs.FindAll(prefab =>
            {
                PotionItem item = prefab != null ? prefab.GetComponent<PotionItem>() : null;
                return item != null && item.itemData != null &&
                    item.itemData.type != ItemData.ItemType.Clue;
            });
            if (cabinetItems.Count > 0)
            {
                // 별도 시드를 사용해 기존 필드 아이템의 랜덤 배치 순서를 바꾸지 않는다.
                System.Random cabinetRandom = new System.Random(generationSeed ^ 0x5CAB17);
                for (int i = cabinetItems.Count - 1; i > 0; i--)
                {
                    int swap = cabinetRandom.Next(i + 1);
                    GameObject other = cabinetItems[i];
                    cabinetItems[i] = cabinetItems[swap];
                    cabinetItems[swap] = other;
                }
                int rewardRoomIndex = 0;
                for (int i = 0; i < cabinetRooms.Count; i++)
                {
                    // 캐비닛이 여러 개여도 이 방에서는 하나만 보상을 갖는다.
                    CabinetInteraction[] cabinets = System.Array.FindAll(cabinetRooms[i],
                        cabinet => cabinet.CanReceiveReward);
                    if (cabinets.Length == 0) continue;
                    CabinetInteraction selected = cabinets[cabinetRandom.Next(cabinets.Length)];
                    GameObject reward = SpawnRandomItem(cabinetItems[rewardRoomIndex % cabinetItems.Count],
                        selected.RewardPosition);
                    PotionItem pickup = reward.GetComponent<PotionItem>();
                    if (pickup == null) { DisposeGeneratedObject(reward); continue; }
                    // 다른 아이템과 겹치지 않는 ID를 붙이고 닫힌 캐비닛 안에 숨긴다.
                    pickup.itemId = 5000 + rewardRoomIndex;
                    rewardRoomIndex++;
                    selected.SetReward(reward);
                    // 맵 재생성과 아이템 획득 처리를 위해 일반 아이템 목록에도 보관한다.
                    spawnedEntities.Add(reward);
                    spawnedPotions.Add(pickup);
                }
                // Each Modern_Closet3 set has a separate reward in its left compartment.
                // Use a separate seed so existing cabinet rewards remain unchanged.
                System.Random wardrobeRandom = new System.Random(generationSeed ^ 0x5C10E7);
                foreach (CabinetInteraction[] roomCabinets in cabinetRooms)
                foreach (CabinetInteraction wardrobe in roomCabinets)
                {
                    if (!wardrobe.IsWardrobe) continue;
                    GameObject reward = SpawnRandomItem(
                        cabinetItems[wardrobeRandom.Next(cabinetItems.Count)], wardrobe.RewardPosition);
                    PotionItem pickup = reward.GetComponent<PotionItem>();
                    if (pickup == null) { DisposeGeneratedObject(reward); continue; }
                    pickup.itemId = 5000 + rewardRoomIndex++;
                    wardrobe.SetReward(reward);
                    // The visual pivot can move when its bottom is aligned to the shelf.
                    // Validate pickup against the reachable shelf point instead.
                    pickup.SetInteractionPosition(wardrobe.RewardPosition);
                    spawnedEntities.Add(reward);
                    spawnedPotions.Add(pickup);
                }
            }
            else Debug.LogWarning("[MapGenerator] No eligible item prefab for cabinet rewards.");
        }

        HashSet<int> itemIds = new HashSet<int>();
        foreach (PotionItem item in spawnedPotions)
            if (item != null && !itemIds.Add(item.itemId))
            {
                Debug.LogError("[MapGenerator] Duplicate item ID " + item.itemId +
                    " prevents reliable online pickups.");
                return false;
            }

        if (NetworkClient.Instance != null)
        {
            NetworkClient.Instance.SetupNetworkEntities(spawnedPlayers.ToArray(), spawnedMonsters, spawnedPotions.ToArray());
            Debug.Log("[MapGenerator] 맵 생성 완료 및 네트워크 연동 완료");
        }
        return true;
    }

    public MonsterNetworkSetup SpawnServerMonster(int monsterId, Vector3 position)
    {
        if (monsterId < 7 || monsterId > 12 || monstersRoot == null) return null;
        int kind = (monsterId - 1) % 3;
        GameObject prefab = kind == 0 ? monsterPrefab : kind == 1 ? monster2Prefab : monster3Prefab;
        if (prefab == null) return null;
        GameObject monster = Instantiate(prefab, position, Quaternion.identity, monstersRoot);
        MonsterNetworkSetup setup = monster.GetComponent<MonsterNetworkSetup>();
        if (setup == null) { DisposeGeneratedObject(monster); return null; }
        setup.monsterId = monsterId;
        monster.name = "Monster" + monsterId;
        spawnedEntities.Add(monster);
        setup.SetupMonster(false);
        return setup;
    }

    GameObject PlayerPrefabForRole(PlayerRole role, GameObject fallback)
    {
        // The serialized player3 prefab uses runner.fbx; player4 uses medic.fbx.
        GameObject selected = role == PlayerRole.Detector ? player1Prefab :
            role == PlayerRole.Explorer ? player2Prefab :
            role == PlayerRole.Healer ? player4Prefab : player3Prefab;
        if (selected != null) return selected;
        Debug.LogError("[MapGenerator] Missing character prefab for role " + role + "; using slot fallback.");
        return fallback;
    }

    void AlignPlayerToFloor(GameObject player, Vector3 spawnPoint)
    {
        CharacterController capsule = player.GetComponent<CharacterController>();
        if (capsule == null) return;

        // Match the imported 3m+ characters to the room scale while keeping
        // their visible body inside the collision capsule.
        const float targetVisualHeight = 3.2f;
        const float targetCapsuleHeight = 3.25f;
        float visualBottom = float.PositiveInfinity;
        float visualTop = float.NegativeInfinity;
        foreach (Renderer renderer in player.GetComponentsInChildren<Renderer>(true))
        {
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
            visualBottom = Mathf.Min(visualBottom, renderer.bounds.min.y);
            visualTop = Mathf.Max(visualTop, renderer.bounds.max.y);
        }
        float visualHeight = visualTop - visualBottom;
        bool oversizedVisual = visualHeight > targetVisualHeight + 0.05f &&
            !float.IsInfinity(visualHeight);
        if (oversizedVisual)
            player.transform.localScale *= targetVisualHeight / visualHeight;

        // A centered capsule starts below the floor. Keep the physical body
        // close to the resized visible body for every imported variant.
        bool centeredAtOrigin = Mathf.Abs(capsule.center.y) < 0.1f;
        Vector3 scale = player.transform.lossyScale;
        float heightScale = Mathf.Max(0.01f, Mathf.Abs(scale.y));
        float widthScale = Mathf.Max(0.01f, Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z)));
        bool oversizedCapsule = capsule.height * heightScale > targetCapsuleHeight + 0.05f;
        if (centeredAtOrigin || oversizedCapsule || oversizedVisual)
        {
            capsule.height = targetCapsuleHeight / heightScale;
            capsule.radius = Mathf.Min(0.5f / widthScale, capsule.height * 0.45f);
            capsule.center = Vector3.up * (capsule.height * 0.5f);
        }

        if (NavMesh.SamplePosition(spawnPoint, out NavMeshHit floor, 2f, NavMesh.AllAreas))
            player.transform.position = floor.position;
        if (centeredAtOrigin || oversizedVisual)
        {
            Camera view = player.GetComponentInChildren<Camera>(true);
            if (view != null)
            {
                Vector3 cameraPosition = view.transform.position;
                cameraPosition.y = player.transform.position.y + 2.8f;
                view.transform.position = cameraPosition;
            }
        }
    }

    static ItemData decoyItemData;

    static ItemData GetDecoyItemData()
    {
        if (decoyItemData != null) return decoyItemData;
        Sprite icon = Resources.Load<Sprite>("DecoyIcon");
        if (icon == null) Debug.LogError("[MapGenerator] DecoyIcon sprite is missing from Resources.");
        decoyItemData = ScriptableObject.CreateInstance<ItemData>();
        decoyItemData.itemName = "소리 유인탄";
        decoyItemData.type = ItemData.ItemType.Decoy;
        decoyItemData.icon = icon;
        return decoyItemData;
    }

    public PotionItem CreateRespawnPickup(ItemData.ItemType type, Vector3 position)
    {
        if (type == ItemData.ItemType.Clue) return null;
        if (type == ItemData.ItemType.Decoy) return CreateDecoyPickup(position);
        foreach (GameObject prefab in itemPrefabs)
        {
            PotionItem item = prefab != null ? prefab.GetComponent<PotionItem>() : null;
            if (item != null && item.itemData != null && item.itemData.type == type)
                return SpawnRandomItem(prefab, position).GetComponent<PotionItem>();
        }
        return null;
    }

    GameObject SpawnRandomItem(GameObject candidate, Vector3 position)
    {
        PotionItem pickup = candidate != null ? candidate.GetComponent<PotionItem>() : null;
        if (pickup != null && pickup.itemData != null &&
            pickup.itemData.type == ItemData.ItemType.Decoy)
            return CreateDecoyPickup(position).gameObject;
        return Instantiate(candidate, position, Quaternion.identity, itemsRoot);
    }

    PotionItem CreateDecoyPickup(Vector3 position)
    {
        GameObject item = new GameObject("소리 유인탄");
        item.transform.SetParent(itemsRoot, false);
        item.transform.position = position;
        SphereCollider trigger = item.AddComponent<SphereCollider>();
        trigger.isTrigger = true;
        trigger.center = new Vector3(0f, 0.35f, 0f);
        trigger.radius = 0.8f;
        Rigidbody body = item.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;
        PotionItem pickup = item.AddComponent<PotionItem>();
        pickup.itemData = GetDecoyItemData();
        AddCluePart(item.transform, PrimitiveType.Sphere, "Item visual",
            new Vector3(0f, 0.35f, 0f), new Vector3(0.55f, 0.55f, 0.55f),
            new Color(0.2f, 0.8f, 0.95f));
        return pickup;
    }

    PotionItem CreateCluePickup(Vector3 floorPosition, ItemData clueData, int id)
    {
        GameObject clue = new GameObject();
        clue.name = id >= 5 ? "Detector corridor record " + (id - 4) :
            id == 4 ? "Puzzle room clue" : "Power room clue " + id;
        clue.tag = "Clue";
        clue.transform.SetParent(cluesRoot, false);
        clue.transform.position = floorPosition + Vector3.up * 0.85f;
        AddCluePart(clue.transform, PrimitiveType.Cylinder, "Signal base",
            new Vector3(0f, -0.29f, 0f), new Vector3(0.48f, 0.025f, 0.48f),
            new Color(0.95f, 0.72f, 0.13f));
        if (id == 1)
        {
            AddCluePart(clue.transform, PrimitiveType.Cube, "Field document",
                Vector3.zero, new Vector3(0.45f, 0.055f, 0.57f), new Color(0.86f, 0.83f, 0.69f));
            AddCluePart(clue.transform, PrimitiveType.Cube, "Document spine",
                new Vector3(-0.2f, 0.035f, 0f), new Vector3(0.05f, 0.11f, 0.57f),
                new Color(0.08f, 0.4f, 0.55f));
        }
        else if (id == 2)
        {
            AddCluePart(clue.transform, PrimitiveType.Cube, "Voice recorder",
                Vector3.zero, new Vector3(0.5f, 0.17f, 0.32f), new Color(0.11f, 0.22f, 0.31f));
            AddCluePart(clue.transform, PrimitiveType.Cylinder, "Recorder reel left",
                new Vector3(-0.13f, 0.105f, 0f), new Vector3(0.1f, 0.025f, 0.1f), Color.gray);
            AddCluePart(clue.transform, PrimitiveType.Cylinder, "Recorder reel right",
                new Vector3(0.13f, 0.105f, 0f), new Vector3(0.1f, 0.025f, 0.1f), Color.gray);
        }
        else
        {
            AddCluePart(clue.transform, PrimitiveType.Cube, "Sealed evidence box",
                Vector3.zero, new Vector3(0.48f, 0.31f, 0.48f), new Color(0.58f, 0.39f, 0.13f));
            AddCluePart(clue.transform, PrimitiveType.Cube, "Evidence seal",
                new Vector3(0f, 0.165f, 0f), new Vector3(0.31f, 0.025f, 0.31f),
                new Color(0.76f, 0.15f, 0.13f));
        }
        InteractionGlow.AddPickupRing(clue.transform, clue.GetComponentsInChildren<Renderer>(true),
            new Color(1f, 0.72f, 0.22f));
        if ((id >= 1 && id <= 3 || id >= 5 && id <= 7) && ClueManager.instance != null)
        {
            GameObject number = new GameObject("Escape code digit");
            number.transform.SetParent(clue.transform, false);
            number.transform.localPosition = new Vector3(0f, 0.55f, 0f);
            TextMesh label = number.AddComponent<TextMesh>();
            int digitId = id >= 5 ? id - 4 : id;
            label.text = (digitId == 1 ? "빨강 " : digitId == 2 ? "초록 " : "파랑 ") + ClueManager.instance.CodeDigit(digitId);
            label.fontSize = 80;
            label.characterSize = 0.025f;
            label.anchor = TextAnchor.MiddleCenter;
            label.color = digitId == 1 ? Color.red : digitId == 2 ? Color.green : Color.cyan;
            Shader textShader = Resources.Load<Shader>("ClueWorldText");
            if (textShader != null && label.font != null)
            {
                Material textMaterial = new Material(textShader);
                textMaterial.mainTexture = label.font.material.mainTexture;
                number.GetComponent<Renderer>().material = textMaterial;
            }
            else Debug.LogError("[MapGenerator] Clue text depth shader or font missing.");
        }
        SphereCollider collider = clue.AddComponent<SphereCollider>();
        collider.radius = 0.65f;
        collider.isTrigger = true;
        Rigidbody body = clue.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;
        PotionItem pickup = clue.AddComponent<PotionItem>();
        pickup.itemId = id;
        pickup.itemData = clueData;
        if (id >= 5) clue.AddComponent<DetectorOnlyClueVisibility>();
        else clue.AddComponent<ClueVisibilityByRole>();
        return pickup;
    }

    static void AddCluePart(Transform parent, PrimitiveType shape, string label,
        Vector3 localPosition, Vector3 scale, Color color)
    {
        GameObject part = GameObject.CreatePrimitive(shape);
        part.name = label;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = localPosition;
        part.transform.localScale = scale;
        Collider collider = part.GetComponent<Collider>();
        if (collider != null) { collider.enabled = false; Destroy(collider); }
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        Renderer partRenderer = part.GetComponent<Renderer>();
        if (shader == null && partRenderer.sharedMaterial != null)
            shader = partRenderer.sharedMaterial.shader;
        Material material = shader != null ? new Material(shader) : partRenderer.material;
        material.color = color;
        if ((label == "Signal base" || label == "Evidence seal") &&
            material.HasProperty("_EmissionColor"))
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", color * 0.85f);
        }
        partRenderer.material = material;
    }

    Vector3 GetNearbySpawnPoint(Vector3 origin)
    {
        int best = -1;
        float bestDistance = float.MaxValue;
        NavMeshPath path = new NavMeshPath();
        if (!NavMesh.SamplePosition(origin, out NavMeshHit start, tileSize, NavMesh.AllAreas))
            return GetRandomSpawnPoint(removePoint: true);
        for (int i = 0; i < validSpawnPoints.Count; i++)
        {
            float distance = Vector3.Distance(origin, validSpawnPoints[i]);
            if (distance < tileSize * 0.75f || distance > tileSize * 3f || distance >= bestDistance) continue;
            if (!NavMesh.SamplePosition(validSpawnPoints[i], out NavMeshHit destination, tileSize, NavMesh.AllAreas) ||
                !NavMesh.CalculatePath(start.position, destination.position, NavMesh.AllAreas, path) ||
                path.status != NavMeshPathStatus.PathComplete) continue;
            best = i;
            bestDistance = distance;
        }
        if (best < 0) return GetRandomSpawnPoint(removePoint: true);
        Vector3 result = validSpawnPoints[best];
        validSpawnPoints.RemoveAt(best);
        return result;
    }

    Vector3 GetFuseSpawnAwayFromPowerRooms(int roomIndex)
    {
        Vector3 room = powerRoomCenters[roomIndex];
        float startOffset = -(mapSize * tileSize) / 2f + tileSize / 2f;
        int bestIndex = -1;
        float bestScore = float.PositiveInfinity;
        int fallbackIndex = -1;
        float farthestFromAnyRoom = float.NegativeInfinity;
        for (int i = 0; i < validSpawnPoints.Count; i++)
        {
            Vector3 point = validSpawnPoints[i];
            int x = Mathf.RoundToInt((point.x - startOffset) / tileSize);
            int z = Mathf.RoundToInt((point.z - startOffset) / tileSize);
            if (x < 0 || z < 0 || x >= mapSize || z >= mapSize || map[x, z] != 1) continue;
            float distance = Vector2.Distance(new Vector2(point.x, point.z), new Vector2(room.x, room.z));
            float nearestRoomDistance = float.PositiveInfinity;
            for (int powerIndex = 0; powerIndex < powerRoomCount; powerIndex++)
            {
                Vector3 otherRoom = powerRoomCenters[powerIndex];
                nearestRoomDistance = Mathf.Min(nearestRoomDistance,
                    Vector2.Distance(new Vector2(point.x, point.z), new Vector2(otherRoom.x, otherRoom.z)));
            }
            if (nearestRoomDistance > farthestFromAnyRoom)
            {
                farthestFromAnyRoom = nearestRoomDistance;
                fallbackIndex = i;
            }
            // Keep the fuse a few corridors from its room and away from every breaker.
            if (nearestRoomDistance < tileSize * 2.5f || distance > tileSize * 6f) continue;
            float score = Mathf.Abs(distance - tileSize * 4f) + Random.Range(0f, tileSize * 0.3f);
            if (score >= bestScore) continue;
            bestScore = score;
            bestIndex = i;
        }
        if (bestIndex < 0)
        {
            bestIndex = fallbackIndex;
            if (bestIndex < 0) return GetRandomSpawnPoint(removePoint: true);
            Debug.LogWarning($"[MapGenerator] No mid-distance corridor spawn for fuse {roomIndex + 1}; using the corridor farthest from all power rooms.");
        }
        Vector3 result = validSpawnPoints[bestIndex];
        validSpawnPoints.RemoveAt(bestIndex);
        Debug.Log($"[MapGenerator] Fuse {roomIndex + 1} placed {Vector2.Distance(new Vector2(result.x, result.z), new Vector2(room.x, room.z)):F1}m from its power room.");
        return result;
    }

    Vector3 GetRandomSpawnPoint(bool removePoint)
    {
        int index = Random.Range(0, validSpawnPoints.Count);
        Vector3 pos = validSpawnPoints[index];
        if (removePoint) validSpawnPoints.RemoveAt(index);
        return pos;
    }

    Vector3 GetFieldClueSpawnPoint(int clueId, Vector3 player1, Vector3 player2)
    {
        Vector3 start = (player1 + player2) * 0.5f;
        Vector3 roomApproach = puzzleRoomCenter + Vector3.back * tileSize;
        int bestIndex = -1;
        float bestScore = float.MaxValue;
        float minimumStartDistance = tileSize * (clueId == 1 ? 1.25f : 2f);
        for (int i = 0; i < validSpawnPoints.Count; i++)
        {
            Vector3 candidate = validSpawnPoints[i];
            float fromStart = Vector3.Distance(start, candidate);
            if (fromStart < minimumStartDistance) continue;
            float toRoom = Vector3.Distance(candidate, roomApproach);
            float score = clueId == 1
                ? fromStart + toRoom * 0.15f
                : toRoom - fromStart * 0.2f;
            if (score >= bestScore) continue;
            bestIndex = i;
            bestScore = score;
        }
        if (bestIndex < 0) return GetRandomSpawnPoint(removePoint: true);
        Vector3 result = validSpawnPoints[bestIndex];
        validSpawnPoints.RemoveAt(bestIndex);
        return result;
    }

    Vector3 GetEarlyMonsterSpawnPoint(GameObject prefab, Vector3 playerPosition, float desiredPathLength, Vector3[] occupied)
    {
        if (!NavMesh.SamplePosition(playerPosition, out NavMeshHit playerFloor, 3f, NavMesh.AllAreas))
            return Vector3.positiveInfinity;
        int bestIndex = -1;
        float bestScore = float.PositiveInfinity;
        NavMeshPath path = new NavMeshPath();
        for (int i = 0; i < corridorMonsterSpawns.Count; i++)
        {
            Vector3 candidate = corridorMonsterSpawns[i];
            if (Vector3.Distance(candidate, playerPosition) > desiredPathLength + 8f) continue;
            bool tooClose = false;
            foreach (Vector3 position in occupied)
                if (Vector3.Distance(candidate, position) < 18f) { tooClose = true; break; }
            if (tooClose || !IsMonsterSpawnClear(candidate, prefab)) continue;
            if (!NavMesh.CalculatePath(playerFloor.position, candidate, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
            float length = 0f;
            Vector3[] corners = path.corners;
            for (int c = 1; c < corners.Length; c++) length += Vector3.Distance(corners[c - 1], corners[c]);
            if (length < 22f || length > desiredPathLength + 15f) continue;
            // Prefer a nearby connected corridor around a corner rather than an immediate sightline.
            float score = Mathf.Abs(length - desiredPathLength) + (NavMesh.Raycast(playerFloor.position, candidate, out _, NavMesh.AllAreas) ? 0f : 8f);
            if (score < bestScore) { bestScore = score; bestIndex = i; }
        }
        if (bestIndex < 0) return Vector3.positiveInfinity;
        Vector3 result = corridorMonsterSpawns[bestIndex];
        corridorMonsterSpawns.RemoveAt(bestIndex);
        Debug.Log($"[MapGenerator] Early monster spawn {Vector3.Distance(playerPosition, result):F1}m from player, preferred route {desiredPathLength:F0}m.");
        return result;
    }

    Vector3 GetFarthestSpawnPoint(Vector3 fromPosition, float minRequiredDistance)
    {
        Vector3 bestPos = Vector3.positiveInfinity;
        float maxDist = -1f;
        int bestIndex = -1;

        for (int i = 0; i < corridorMonsterSpawns.Count; i++)
        {
            if (!IsMonsterSpawnClear(corridorMonsterSpawns[i], monsterPrefab)) continue;
            float dist = Vector3.Distance(fromPosition, corridorMonsterSpawns[i]);
            if (dist > maxDist)
            {
                maxDist = dist;
                bestPos = corridorMonsterSpawns[i];
                bestIndex = i;
            }
        }

        if (bestIndex < 0) { Debug.LogError("[MapGenerator] No clear corridor monster spawn remains."); return Vector3.positiveInfinity; }
        if (maxDist < minRequiredDistance)
        {
            Debug.LogWarning($"최소 스폰 거리({minRequiredDistance}) 불만족. 가장 먼 곳에 스폰.");
        }

        corridorMonsterSpawns.RemoveAt(bestIndex);
        return bestPos;
    }

    Vector3 GetFarthestSpawnPointFromAll(params Vector3[] positions)
    {
        return GetFarthestSpawnPointForPrefab(monster2Prefab, positions);
    }

    Vector3 GetFarthestSpawnPointForPrefab(GameObject prefab, params Vector3[] positions)
    {
        int bestIndex = -1;
        float bestMinimumDistance = -1f;
        for (int i = 0; i < corridorMonsterSpawns.Count; i++)
        {
            if (!IsMonsterSpawnClear(corridorMonsterSpawns[i], prefab)) continue;
            float minimumDistance = float.MaxValue;
            foreach (Vector3 position in positions)
                minimumDistance = Mathf.Min(minimumDistance, Vector3.Distance(position, corridorMonsterSpawns[i]));

            if (minimumDistance > bestMinimumDistance)
            {
                bestMinimumDistance = minimumDistance;
                bestIndex = i;
            }
        }

        if (bestIndex < 0) { Debug.LogError("[MapGenerator] No clear second corridor monster spawn remains."); return Vector3.positiveInfinity; }
        Vector3 result = corridorMonsterSpawns[bestIndex];
        corridorMonsterSpawns.RemoveAt(bestIndex);
        return result;
    }

    bool IsMonsterSpawnClear(Vector3 candidate, GameObject prefab)
    {
        CapsuleCollider body = prefab != null ? prefab.GetComponent<CapsuleCollider>() : null;
        float bodyRadius = body != null
            ? body.radius * Mathf.Max(Mathf.Abs(prefab.transform.localScale.x), Mathf.Abs(prefab.transform.localScale.z))
            : 0.6f;
        float clearance = Mathf.Max(1.25f, bodyRadius + 0.1f);
        if (!NavMesh.SamplePosition(candidate, out NavMeshHit floor, 2f, NavMesh.AllAreas))
            return false;
        if (new Vector2(candidate.x - floor.position.x, candidate.z - floor.position.z).magnitude > 0.5f)
            return false;
        // A valid NavMesh center can still put the monster's body or visual
        // mesh across the edge. Check footprint clearance, not just the pivot.
        if (!NavMesh.FindClosestEdge(floor.position, out NavMeshHit edge, NavMesh.AllAreas) ||
            edge.distance < clearance)
            return false;
        return IsMonsterBodyClear(floor.position, clearance, bodyRadius);
    }

    // Server waypoints also need body clearance. NavMesh point/edge checks
    // alone can put a server-driven monster inside a bed or wall.
    bool IsMonsterBodyClear(Vector3 position, float bedClearance, float bodyRadius = 0.6f)
    {
        // Imported concave beds can leave walkable NavMesh under the visible
        // mattress, so exclude their full visual footprint as well.
        foreach (Bounds bed in bedVisualBounds)
        {
            if (position.y > bed.max.y + 0.1f ||
                position.y + 1.7f < bed.min.y) continue;
            float closestX = Mathf.Clamp(position.x, bed.min.x, bed.max.x);
            float closestZ = Mathf.Clamp(position.z, bed.min.z, bed.max.z);
            float dx = position.x - closestX;
            float dz = position.z - closestZ;
            if (dx * dx + dz * dz < bedClearance * bedClearance) return false;
        }
        Vector3 bottom = position + Vector3.up * (bodyRadius + 0.1f);
        Vector3 top = position + Vector3.up * Mathf.Max(1.5f, bodyRadius + 0.1f);
        return !Physics.CheckCapsule(bottom, top, bodyRadius, ~0, QueryTriggerInteraction.Ignore);
    }

    static void LogMonsterVisualOffset(GameObject monster)
    {
        foreach (SkinnedMeshRenderer visual in monster.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            float offset = Vector3.Distance(visual.bounds.center, monster.transform.position);
            if (offset > 5f)
                Debug.LogWarning($"[MapGenerator] {monster.name} mesh '{visual.name}' is {offset:F1}m from its root at spawn; mesh center={visual.bounds.center}.");
        }
    }

}
