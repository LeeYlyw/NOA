using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

[InitializeOnLoad]
public static class MapHundredSeedSmoke
{
    private const string Pending = "NOA.MapHundredSeedSmoke";
    private const string Diagnostic = "NOA.MapHundredSeedSmoke.Diagnostic";
    private static readonly int[] Seeds = new[] { 304992, 522364, 1, 999999 }
        .Concat(Enumerable.Range(0, 96).Select(i => 1009 + i * 10007)).ToArray();
    private static int index, failed, pathFailures, stationary, agentsChecked, frame;
    private static float sampleStart;
    private static bool sampling;
    private static MonsterNetworkSetup[] monsters;
    private static Vector3[] positions;
    private static float[] distances;
    private static Vector3[] agentPositions;
    private static float[] agentDistances;
    private static double timeout;

    static MapHundredSeedSmoke() { EditorApplication.update += Tick; }

    public static void Run()
    {
        StartTest(false);
    }

    public static void RunDiagnostic()
    {
        StartTest(true);
    }

    private static void StartTest(bool diagnostic)
    {
        SessionState.SetBool(Diagnostic, diagnostic);
        AudioListener.volume = 0f;
        AudioListener.pause = true;
        EditorSceneManager.OpenScene("Assets/1.Scenes/MapGeneration_Test.unity");
        NetworkClient network = UnityEngine.Object.FindFirstObjectByType<NetworkClient>();
        network.offlineMode = true;
        network.offlineMapSeed = Seeds[0];
        SessionState.SetBool(Pending, true);
        EditorApplication.isPlaying = true;
    }

    private static void Tick()
    {
        if (!SessionState.GetBool(Pending, false) || !EditorApplication.isPlaying) return;
        AudioListener.volume = 0f;
        AudioListener.pause = true;
        bool diagnostic = SessionState.GetBool(Diagnostic, false);
        Time.timeScale = diagnostic ? 1f : 8f;
        if (timeout == 0) timeout = EditorApplication.timeSinceStartup + 900;
        if (EditorApplication.timeSinceStartup > timeout) { Finish(1, "timeout"); return; }
        MapGenerator generator = UnityEngine.Object.FindFirstObjectByType<MapGenerator>();
        if (generator == null) { Finish(1, "missing generator"); return; }
        if (!sampling)
        {
            if (++frame < 8) return;
            Transform gameplay = generator.transform.Find("Gameplay");
            Transform root = gameplay != null ? gameplay.Find("Monsters") : null;
            if (root == null || root.childCount != 6 || gameplay.Find("Players")?.childCount != 2)
            {
                failed++;
                Debug.LogError($"[MAP100] seed={Seeds[index]} map creation failed");
                Next(generator);
                return;
            }
            monsters = root.GetComponentsInChildren<MonsterNetworkSetup>();
            positions = monsters.Select(m => m.transform.position).ToArray();
            distances = new float[monsters.Length];
            agentPositions = monsters.Select(m => m.GetComponent<NavMeshAgent>().nextPosition).ToArray();
            agentDistances = new float[monsters.Length];
            var field = typeof(MapGenerator).GetField("corridorMonsterSpawns",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var candidates = (List<Vector3>)field.GetValue(generator);
            foreach (MonsterNetworkSetup monster in monsters)
            {
                agentsChecked++;
                NavMeshAgent agent = monster.GetComponent<NavMeshAgent>();
                if (agent == null || !agent.enabled || !agent.isOnNavMesh)
                {
                    pathFailures++;
                    Debug.LogError($"[MAP100] seed={Seeds[index]} monster={monster.monsterId} agent unavailable");
                    continue;
                }
                foreach (Vector3 target in candidates.OrderByDescending(p =>
                    (p - monster.transform.position).sqrMagnitude).Take(3))
                {
                    var path = new NavMeshPath();
                    if (!NavMesh.SamplePosition(target, out NavMeshHit hit, 1f, agent.areaMask) ||
                        !agent.CalculatePath(hit.position, path) || path.status != NavMeshPathStatus.PathComplete)
                    {
                        pathFailures++;
                        Debug.LogError($"[MAP100] seed={Seeds[index]} monster={monster.monsterId} incomplete route");
                    }
                }
            }
            sampleStart = Time.time;
            sampling = true;
            return;
        }
        for (int i = 0; i < monsters.Length; i++)
        {
            distances[i] += Vector3.Distance(positions[i], monsters[i].transform.position);
            positions[i] = monsters[i].transform.position;
            NavMeshAgent agent = monsters[i].GetComponent<NavMeshAgent>();
            agentDistances[i] += Vector3.Distance(agentPositions[i], agent.nextPosition);
            agentPositions[i] = agent.nextPosition;
        }
        if (Time.time - sampleStart < (diagnostic ? 12f : 6f)) return;
        if (diagnostic)
            for (int i = 0; i < monsters.Length; i++)
            {
                NavMeshAgent agent = monsters[i].GetComponent<NavMeshAgent>();
                Debug.Log($"[MAP100_DIAG] seed={Seeds[index]} id={monsters[i].monsterId} root={distances[i]:F2}m agent={agentDistances[i]:F2}m speed={agent.speed:F2} stopped={agent.isStopped} path={agent.pathStatus} remaining={agent.remainingDistance:F2} updatePosition={agent.updatePosition}");
            }
        int idle = distances.Count(distance => distance < 0.5f);
        stationary += idle;
        var props = generator.transform.Find("Corridor Props");
        Debug.Log($"[MAP100] {index + 1}/{Seeds.Length} seed={Seeds[index]} props={props?.childCount ?? 0} moved={monsters.Length-idle}/{monsters.Length} minMotion={distances.Min():F2}m");
        Next(generator);
    }

    private static void Next(MapGenerator generator)
    {
        sampling = false;
        frame = 0;
        bool diagnostic = SessionState.GetBool(Diagnostic, false);
        int total = diagnostic ? 3 : Seeds.Length;
        if (++index == total)
        {
            Finish(failed == 0 && pathFailures == 0 ? 0 : 1,
                $"maps={total} failed={failed} agents={agentsChecked} pathFailures={pathFailures} stationary={stationary}");
            return;
        }
        Time.timeScale = diagnostic ? 1f : 8f;
        generator.GenerateMap(Seeds[index]);
    }

    private static void Finish(int code, string message)
    {
        SessionState.SetBool(Pending, false);
        Debug.Log("[MAP100] FINAL " + message);
        EditorApplication.Exit(code);
    }
}
