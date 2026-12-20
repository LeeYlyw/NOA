using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

[InitializeOnLoad]
public static class CorridorVisualSmoke
{
    private const string PendingKey = "NOA.CorridorVisualSmoke.Pending";
    private static readonly int[] Seeds =
    {
        522364, 304992, 1, 2, 3, 42, 7919, 12345, 54321, 98765,
        123456, 234567, 345678, 456789, 567890, 678901, 789012, 890123, 999998, 999999,
        314159, 271828
    };
    private static int index;
    private static int settleFrames;
    private static bool generating;
    private static double deadline;

    static CorridorVisualSmoke() { EditorApplication.update += Tick; }

    public static void Run()
    {
        AudioListener.volume = 0f;
        AudioListener.pause = true;
        EditorSceneManager.OpenScene("Assets/1.Scenes/MapGeneration_Test.unity");
        NetworkClient network = UnityEngine.Object.FindFirstObjectByType<NetworkClient>();
        network.offlineMode = true;
        network.offlineMapSeed = Seeds[0];
        SessionState.SetBool(PendingKey, true);
        EditorApplication.isPlaying = true;
    }

    private static void Tick()
    {
        if (!SessionState.GetBool(PendingKey, false) || !EditorApplication.isPlaying || generating) return;
        AudioListener.volume = 0f;
        AudioListener.pause = true;
        if (deadline == 0) deadline = EditorApplication.timeSinceStartup + 300;
        if (EditorApplication.timeSinceStartup > deadline) { Finish(1, "Timed out"); return; }
        if (++settleFrames < 8) return;
        generating = true;
        try
        {
            MapGenerator generator = UnityEngine.Object.FindFirstObjectByType<MapGenerator>();
            if (generator == null) throw new Exception("Missing MapGenerator");
            CheckLayout(generator, Seeds[index]);
            if (index == 0)
            {
                CaptureViews(generator);
                ExerciseDecorationFallback(generator);
            }
            if (index == Seeds.Length - 1 && (generator.transform.Find("Corridor Props")?.childCount ?? 0) != 0)
                throw new Exception("Expected impossible decoration placement to leave the base map empty");
            if (++index == Seeds.Length)
            {
                Finish(0, "PASS " + Seeds.Length + " seeds and real player camera captures");
                return;
            }
            if (index == Seeds.Length - 2)
                generator.corridorPropCount = 300;
            if (index == Seeds.Length - 1)
                generator.corridorPropWallClearance = generator.tileSize;
            generator.GenerateMap(Seeds[index]);
            settleFrames = 0;
            generating = false;
        }
        catch (Exception error) { Finish(1, error.ToString()); }
    }

    private static void CheckLayout(MapGenerator generator, int seed)
    {
        Transform props = generator.transform.Find("Corridor Props");
        Transform gameplay = generator.transform.Find("Gameplay");
        Transform players = gameplay != null ? gameplay.Find("Players") : null;
        Transform monsters = gameplay != null ? gameplay.Find("Monsters") : null;
        if (players == null || players.childCount < 2 || monsters == null || monsters.childCount < 6)
            throw new Exception("Required gameplay entities missing for seed " + seed);
        int count = props != null ? props.childCount : 0;
        int types = props != null ? props.Cast<Transform>().Select(x => x.name).Distinct().Count() : 0;
        Debug.Log($"[CORRIDOR_VISUAL] seed={seed} props={count} models={types} players={players.childCount} monsters={monsters.childCount}");
    }

    private static void ExerciseDecorationFallback(MapGenerator generator)
    {
        Transform root = generator.transform.Find("Corridor Props");
        Transform gameplay = generator.transform.Find("Gameplay");
        if (root == null || gameplay == null) throw new Exception("Fallback fixture is missing");
        // Reproduce the pre-entity navigation state and force invalid decoration
        // that survives the first reduction, then verify complete removal.
        gameplay.gameObject.SetActive(false);
        GameObject blocker = GameObject.CreatePrimitive(PrimitiveType.Cube);
        blocker.name = "Smoke only: blocked entire map";
        blocker.transform.SetParent(root, false);
        blocker.transform.SetSiblingIndex(0);
        blocker.transform.position = Vector3.up * 2.5f;
        float size = generator.mapSize * generator.tileSize;
        blocker.transform.localScale = new Vector3(size, 5f, size);
        MethodInfo validate = typeof(MapGenerator).GetMethod("ValidateCorridorDecoration",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (validate == null || !(bool)validate.Invoke(generator, new object[] { root }) || root.childCount != 0)
            throw new Exception("Decorative geometry did not fall back to the valid undecorated map");
        Debug.Log("[CORRIDOR_VISUAL] PASS forced blocked map reduces then removes decoration and restores navigation");
    }

    private static void CaptureViews(MapGenerator generator)
    {
        NetworkClient network = NetworkClient.Instance;
        Camera camera = network.localPlayerTransform.GetComponentInChildren<Camera>(true);
        if (camera == null) throw new Exception("Missing local game camera");
        foreach (FLT flashlight in network.localPlayerTransform.GetComponentsInChildren<FLT>(true))
            if (flashlight.flashlight != null) flashlight.flashlight.SetActive(true);
        Transform props = generator.transform.Find("Corridor Props");
        if (props == null) return;
        string directory = Path.GetFullPath("Library/CorridorVisual");
        Directory.CreateDirectory(directory);
        string[] subjects = { "Bench", "Electrical", "Cart_1", "Box_2_Open", "LabBarrels", "Storage_Shelf" };
        Vector3 oldPosition = camera.transform.position;
        Quaternion oldRotation = camera.transform.rotation;
        RenderTexture oldTarget = camera.targetTexture;
        RenderTexture target = new RenderTexture(1280, 720, 24);
        Texture2D image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        float offset = -(generator.mapSize * generator.tileSize) * 0.5f + generator.tileSize * 0.5f;
        try
        {
            camera.targetTexture = target;
            void SaveView(string name, Vector3 position, Vector3 direction)
            {
                camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction));
                Physics.SyncTransforms();
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                File.WriteAllBytes(Path.Combine(directory, name + ".png"), image.EncodeToPNG());
            }
            Vector3 CellCenter(Vector3 position)
            {
                return new Vector3(
                    offset + Mathf.Round((position.x - offset) / generator.tileSize) * generator.tileSize,
                    0, offset + Mathf.Round((position.z - offset) / generator.tileSize) * generator.tileSize);
            }
            foreach (string subject in subjects)
            {
                Transform prop = props.Cast<Transform>().FirstOrDefault(value => value.name.Contains(subject));
                if (prop == null) continue;
                Renderer[] renderers = prop.GetComponentsInChildren<Renderer>();
                Bounds bounds = renderers[0].bounds;
                foreach (Renderer renderer in renderers) bounds.Encapsulate(renderer.bounds);
                Vector3 center = CellCenter(bounds.center);
                Vector3 tangent = Vector3.Cross(Vector3.up, prop.forward);
                Vector3 viewpoint = center + tangent * 2.4f;
                if (!NavMesh.SamplePosition(viewpoint, out NavMeshHit hit, 1.5f, NavMesh.AllAreas))
                    NavMesh.SamplePosition(center, out hit, 1.5f, NavMesh.AllAreas);
                Vector3 eye = hit.position + Vector3.up * 1.65f;
                SaveView(subject, eye, bounds.center - eye);
            }
            int corridorViews = 0;
            foreach (var group in props.Cast<Transform>().GroupBy(prop => CellCenter(prop.position))
                .OrderByDescending(group => group.Count()))
            {
                if (!NavMesh.SamplePosition(group.Key, out NavMeshHit destination, 1f, NavMesh.AllAreas)) continue;
                foreach (Vector3 direction in new[] { Vector3.right, Vector3.forward, Vector3.left, Vector3.back })
                {
                    Vector3 approach = group.Key - direction * 8f;
                    if (!NavMesh.SamplePosition(approach, out NavMeshHit start, 0.75f, NavMesh.AllAreas) ||
                        NavMesh.Raycast(start.position, destination.position, out _, NavMesh.AllAreas)) continue;
                    SaveView("Corridor_" + (++corridorViews), start.position + Vector3.up * 1.65f,
                        direction + Vector3.down * 0.035f);
                    break;
                }
                if (corridorViews >= 3) break;
            }
        }
        finally
        {
            RenderTexture.active = null;
            camera.targetTexture = oldTarget;
            camera.transform.SetPositionAndRotation(oldPosition, oldRotation);
            UnityEngine.Object.Destroy(image);
            UnityEngine.Object.Destroy(target);
        }
    }

    private static void Finish(int code, string result)
    {
        SessionState.SetBool(PendingKey, false);
        Debug.Log("[CORRIDOR_VISUAL] " + result);
        EditorApplication.Exit(code);
    }
}
