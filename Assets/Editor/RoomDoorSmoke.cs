using System;
using System.Linq;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class RoomDoorSmoke
{
    const string Pending = "NOA.RoomDoorSmoke";
    const string Hundreds = "NOA.RoomDoorSmoke.Hundreds";
    const string Visual = "NOA.RoomDoorSmoke.Visual";
    static readonly int[] Seeds = new[] { 144274, 304992, 522364, 1 }
        .Concat(Enumerable.Range(0, 96).Select(i => 1009 + i * 10007)).ToArray();
    static int frames;
    static bool running;
    static int index, failed, totalDoors, blockedDoors;
    static DoorInteraction visualDoor;
    static Vector3 visualCenter;
    static RoomDoorSmoke() { EditorApplication.update += Tick; }

    public static void Run()
    {
        StartTest(false);
    }

    public static void RunHundred()
    {
        StartTest(true);
    }

    public static void RunVisual()
    {
        StartTest(false);
        SessionState.SetBool(Visual, true);
    }

    static void StartTest(bool hundred)
    {
        SessionState.SetBool(Hundreds, hundred);
        SessionState.SetBool(Visual, false);
        AudioListener.volume = 0f;
        AudioListener.pause = true;
        EditorSceneManager.OpenScene("Assets/1.Scenes/MapGeneration_Test.unity");
        NetworkClient network = UnityEngine.Object.FindFirstObjectByType<NetworkClient>();
        network.offlineMode = true;
        network.offlineMapSeed = Seeds[0];
        SessionState.SetBool(Pending, true);
        EditorApplication.isPlaying = true;
    }

    static void Tick()
    {
        if (!SessionState.GetBool(Pending, false) || !EditorApplication.isPlaying || running) return;
        AudioListener.volume = 0f;
        AudioListener.pause = true;
        if (++frames < 8) return;
        if (SessionState.GetBool(Visual, false))
        {
            VisualTick();
            return;
        }
        running = true;
        try
        {
            MapGenerator generator = UnityEngine.Object.FindFirstObjectByType<MapGenerator>();
            Transform rooms = generator.transform.Find("Rooms");
            Transform gameplay = generator.transform.Find("Gameplay");
            if (rooms == null || gameplay == null)
            {
                failed++;
                Debug.LogError($"[ROOM_DOOR] seed={Seeds[index]} map generation failed");
                Next(generator);
                return;
            }
            int doors = 0, blocked = 0;
            foreach (Transform room in rooms)
            foreach (DoorInteraction door in room.GetComponentsInChildren<DoorInteraction>(true))
            {
                if (!door.gameObject.activeInHierarchy || door.doorHinge == null) continue;
                Collider[] leaves = door.GetLeafColliders().Where(c => c.enabled && !c.isTrigger).ToArray();
                if (leaves.Length == 0) continue;
                Bounds bounds = leaves[0].bounds;
                foreach (Collider leaf in leaves) bounds.Encapsulate(leaf.bounds);
                Vector3 normal = bounds.size.x < bounds.size.z ? Vector3.right : Vector3.forward;
                Vector3 tangent = Vector3.Cross(Vector3.up, normal);
                Vector3 center = new Vector3(bounds.center.x, .06f, bounds.center.z);
                foreach (Collider leaf in leaves) leaf.enabled = false;
                Physics.SyncTransforms();
                bool clear = false;
                string blocker = "";
                float width = Mathf.Abs(tangent.x) * bounds.size.x + Mathf.Abs(tangent.z) * bounds.size.z;
                foreach (float offset in new[] { 0f, -width * .2f, width * .2f })
                {
                    Vector3 from = center + tangent * offset - normal * 2.5f;
                    Vector3 bottom = from + Vector3.up * .4f;
                    Vector3 top = from + Vector3.up * 1.4f;
                    if (!Physics.CapsuleCast(bottom, top, .4f, normal, out RaycastHit hit, 5f,
                        ~0, QueryTriggerInteraction.Ignore)) { clear = true; break; }
                    blocker = hit.collider.name + " / " + hit.collider.transform.parent?.name;
                }
                foreach (Collider leaf in leaves) leaf.enabled = true;
                Physics.SyncTransforms();
                doors++;
                if (!clear) blocked++;
                if (!clear || !SessionState.GetBool(Hundreds, false))
                    Debug.Log($"[ROOM_DOOR] room={room.name} id={door.NetworkId} roomPos={room.position:F2} anchor={door.GetNetworkAnchor():F2} leafCenter={center:F2} normal={normal} clear={clear} blocker={blocker}");
            }
            totalDoors += doors;
            blockedDoors += blocked;
            Debug.Log($"[ROOM_DOOR] seed={Seeds[index]} doors={doors} blocked={blocked}");
            Next(generator);
        }
        catch (Exception error) { Debug.LogError("[ROOM_DOOR] " + error); Finish(1); }
    }

    static void VisualTick()
    {
        try
        {
            if (visualDoor == null)
            {
                Transform rooms = UnityEngine.Object.FindFirstObjectByType<MapGenerator>().transform.Find("Rooms");
                Transform room = rooms.Cast<Transform>().First(r => r.name.StartsWith("Room313 1"));
                visualDoor = room.GetComponentInChildren<DoorInteraction>();
                visualCenter = visualDoor.GetNetworkAnchor();
                visualCenter.y = .06f;
                visualDoor.ApplyServerState(true, 1, 20f);
                frames = 0;
                return;
            }
            if (frames < 60) return;
            running = true;
            Physics.SyncTransforms();
            Vector3 start = visualCenter + Vector3.right * 2.5f;
            // Sweep an actual player-sized capsule through the now-open door,
            // with door leaf collisions enabled.
            Vector3 bottom = start + Vector3.up * .4f;
            Vector3 top = start + Vector3.up * 1.4f;
            if (Physics.CapsuleCast(bottom, top, .4f, Vector3.left, out RaycastHit hit, 5f,
                ~0, QueryTriggerInteraction.Ignore))
                throw new Exception("Animated open door is blocked by " + hit.collider.name);
            NetworkClient network = NetworkClient.Instance;
            Camera camera = network.localPlayerTransform.GetComponentInChildren<Camera>(true);
            foreach (FLT flashlight in network.localPlayerTransform.GetComponentsInChildren<FLT>(true))
                if (flashlight.flashlight != null) flashlight.flashlight.SetActive(true);
            camera.transform.SetPositionAndRotation(visualCenter + Vector3.right * 5.5f + Vector3.up * 1.65f,
                Quaternion.LookRotation(Vector3.left));
            RenderTexture target = new RenderTexture(1280, 720, 24);
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            Texture2D image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            image.Apply();
            File.WriteAllBytes(Path.GetFullPath("Library/RoomDoor/After.png"), image.EncodeToPNG());
            RenderTexture.active = null;
            camera.targetTexture = null;
            UnityEngine.Object.Destroy(target);
            UnityEngine.Object.Destroy(image);
            Debug.Log("[ROOM_DOOR] PASS Room313 actual open animation, capsule crossing and camera capture");
            Finish(0);
        }
        catch (Exception error) { Debug.LogError("[ROOM_DOOR] " + error); Finish(1); }
    }

    static void Next(MapGenerator generator)
    {
        int total = SessionState.GetBool(Hundreds, false) ? Seeds.Length : 1;
        if (++index == total)
        {
            Debug.Log($"[ROOM_DOOR] FINAL maps={total} generationFailures={failed} doors={totalDoors} blocked={blockedDoors}");
            Finish(failed == 0 && blockedDoors == 0 ? 0 : 1);
            return;
        }
        generator.GenerateMap(Seeds[index]);
        frames = 0;
        running = false;
    }

    static void Finish(int code)
    {
        SessionState.SetBool(Pending, false);
        EditorApplication.Exit(code);
    }
}
