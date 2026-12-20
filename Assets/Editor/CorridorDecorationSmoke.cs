using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class CorridorDecorationSmoke
{
    private const string PendingKey = "NOA.CorridorDecorationSmoke.Pending";
    private static bool running;

    static CorridorDecorationSmoke()
    {
        EditorApplication.update += Tick;
    }

    public static void Run()
    {
        AudioListener.volume = 0f;
        AudioListener.pause = true;
        EditorSceneManager.OpenScene("Assets/1.Scenes/MapGeneration_Test.unity");
        NetworkClient network = UnityEngine.Object.FindFirstObjectByType<NetworkClient>();
        network.offlineMode = true;
        network.offlineMapSeed = 12345;
        SessionState.SetBool(PendingKey, true);
        EditorApplication.isPlaying = true;
    }

    private static void Tick()
    {
        if (!SessionState.GetBool(PendingKey, false) || !EditorApplication.isPlaying || running)
            return;
        AudioListener.volume = 0f;
        AudioListener.pause = true;
        MapGenerator generator = UnityEngine.Object.FindFirstObjectByType<MapGenerator>();
        if (generator == null || generator.transform.Find("Gameplay") == null) return;
        running = true;
        try
        {
            CheckLayout(generator, 12345);
            generator.GenerateMap(98765);
            CheckLayout(generator, 98765);
            Debug.Log("[CORRIDOR_SMOKE] PASS two additional layouts");
            Finish(0);
        }
        catch (Exception error)
        {
            Debug.LogError("[CORRIDOR_SMOKE] FAIL " + error);
            Finish(1);
        }
    }

    private static void CheckLayout(MapGenerator generator, int seed)
    {
        Transform root = generator.transform.Find("Corridor Props");
        if (root == null) throw new Exception("Missing corridor props for seed " + seed);
        int models = root.Cast<Transform>().Select(prop => prop.name).Distinct().Count();
        if (root.childCount < 60 || models < 8)
            throw new Exception($"Seed {seed}: sparse decorations ({root.childCount}, {models} models)");
        Debug.Log($"[CORRIDOR_SMOKE] seed={seed} props={root.childCount} models={models}");
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(PendingKey, false);
        EditorApplication.Exit(exitCode);
    }
}
