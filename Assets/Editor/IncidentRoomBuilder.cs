using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.AI;
using Unity.AI.Navigation;

// Rebuilds the standalone room and preview scene without changing existing rooms.
public static class IncidentRoomBuilder
{
    const string Output = "Assets/5. Prefab/Room/IncidentArchive";
    const string Source = "Assets/Map/Sci-Fi Bio Laboratory/Prefabs/SkeletalMeshes/StaticMeshes";
    static Transform root;

    [MenuItem("NOA/Build Incident Archive Room")]
    public static void Build()
    {
        Directory.CreateDirectory(Output);
        Directory.CreateDirectory("Artifacts/IncidentArchive");
        AssetDatabase.Refresh();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        root = new GameObject("Room_IncidentArchive_2x2").transform;
        var shell = Group("Architecture");
        Fit("Constructions/SM_Floor", shell, new Vector3(0, -.12f, 0), new Vector3(20, .24f, 20));
        Fit("Constructions/SM_Wall", shell, new Vector3(0, 2, 10), new Vector3(20, 4, .3f));
        Fit("Constructions/SM_Wall", shell, new Vector3(-10, 2, 0), new Vector3(.3f, 4, 20));
        Fit("Constructions/SM_Wall", shell, new Vector3(10, 2, 0), new Vector3(.3f, 4, 20));
        // A 2x2 room's south opening is offset half a tile by MapGenerator.
        Fit("Constructions/SM_Wall", shell, new Vector3(-3.25f, 2, -10), new Vector3(13.5f, 4, .3f));
        Fit("Constructions/SM_Wall", shell, new Vector3(8.25f, 2, -10), new Vector3(3.5f, 4, .3f));
        Fit("Constructions/SM_Wall", shell, new Vector3(5, 3.6f, -10), new Vector3(3, .8f, .3f));

        var office = Group("Abandoned workstations");
        for (int i = 0; i < 3; i++)
        {
            float x = -6.7f + i * 3.1f;
            float z = i == 1 ? 7.45f : 8.3f;
            float yaw = i == 1 ? 166 : 180;
            Place(i == 1 ? "Interior/SM_Research_Desk" : "Interior/SM_Computer_Desk", office, new Vector3(x, 0, z), yaw, 2.7f);
            if (i != 1) Place("Misc/Decorative/SM_Monitor", office, new Vector3(x, 1.05f, z), yaw + i * 8, .85f);
            var seat = Place("Interior/SM_Chair", office, new Vector3(x + .5f, 0, z - (i == 0 ? 2.8f : 1.8f)), 142 + i * 31, .75f);
            if (i == 1) Tip(seat);
            Place("Misc/Decorative/SM_Paper_Sheets_Stack", office, new Vector3(x + .65f, 1.05f, z + .15f), 20 + i * 37, .35f + i * .07f);
            Place("Misc/Decorative/SM_Mug", office, new Vector3(x - .65f, 1.05f, z - .15f), 0, .14f);
        }
        Place("Interior/SM_Bookshelf", office, new Vector3(5.2f, 0, 8.8f), 180, 2.6f);
        Place("Interior/SM_Electrical_Shelf_2", office, new Vector3(8.2f, 0, 8.7f), 180, 1.6f);
        Place("Misc/Decorative/SM_Wall_Monitor", office, new Vector3(-.3f, 2.1f, 9.6f), 180, 1.7f);

        var island = Group("Central preparation island");
        Place("Interior/SM_Research_Desk", island, new Vector3(-1.2f, 0, .7f), 0, 3.2f);
        Place("Interior/SM_Research_Desk", island, new Vector3(-1.45f, 0, -1.35f), 174, 3.2f);
        Place("Misc/Decorative/SM_Microscope", island, new Vector3(-2.1f, 1.15f, .9f), 28, .55f);
        Place("Misc/Decorative/SM_Folder_Open", island, new Vector3(-.6f, 1.15f, .8f), 8, .55f);
        Place("Misc/Decorative/SM_Tablet", island, new Vector3(-.7f, 1.15f, -1.2f), 172, .45f);
        Place("Misc/Decorative/SM_Paper_Sheets_Stack", island, new Vector3(-2.1f, 1.15f, -1.2f), -9, .48f);
        Place("Misc/Boxes/SM_Box_2_Sealed_Old", island, new Vector3(-1.7f, 0, -.2f), 6, .8f);
        Place("Misc/Decorative/SM_Cart_2", island, new Vector3(-3.6f, 0, .6f), -8, 1.2f);
        Place("Misc/Decorative/SM_Folder_03", island, new Vector3(-2.5f, 1.15f, -.9f), 32, .4f);
        // Filled storage at the end of the island supplies an opaque hiding surface.
        Cabinet(island, new Vector3(1.25f, 0, -.25f), 90);
        Cabinet(island, new Vector3(1.25f, 0, 1.2f), 90);

        var archive = Group("West archive and packing");
        for (int i = 0; i < 3; i++)
        {
            float z = -4.7f + i * 3.1f;
            Place("Interior/SM_Storage_Shelf_1", archive, new Vector3(-8.7f, 0, z), 90, 2.5f);
            for (int j = 0; j < 3; j++)
                Place("Misc/Boxes/SM_Box_1_Sealed_Old", archive,
                    new Vector3(-8.6f, .25f + j * .95f, z + (j % 2 == 0 ? -.5f : .5f)), j * 13, .7f);
        }
        Cabinet(archive, new Vector3(-5.2f, 0, -9.25f), 0);
        Cabinet(archive, new Vector3(-3.7f, 0, -9.25f), 0);
        var fallenCabinet = Cabinet(archive, new Vector3(-5.7f, 0, -4.7f), 28);
        Tip(fallenCabinet);
        UnityEngine.Object.DestroyImmediate(fallenCabinet.GetComponent<CabinetInteraction>());
        Place("Misc/Decorative/SM_Cart_1", archive, new Vector3(-6.9f, 0, -7.1f), 12, 1.35f);
        Place("Misc/Boxes/SM_Box_2_Open_Old", archive, new Vector3(-4, 0, -7.8f), -15, 1.1f);
        Place("Misc/Decorative/SM_Craft_Paper_Bag_1", archive, new Vector3(-3, 0, -8.1f), 20, .55f);
        Place("Interior/SM_Computer_Desk", archive, new Vector3(-6.5f, 0, 2.8f), 90, 2.4f);
        Place("Misc/Decorative/SM_Monitor", archive, new Vector3(-6.6f, 1.05f, 2.8f), 90, .7f);
        Place("Interior/SM_Chair", archive, new Vector3(-4.9f, 0, 2.7f), 80, .75f);
        Place("Misc/Decorative/SM_Folder_Open", archive, new Vector3(-6.4f, 1.05f, 2.1f), 12, .5f);
        Place("Misc/Boxes/SM_Box_1_Sealed_Old", archive, new Vector3(-6.5f, 0, -.3f), 12, 1.05f);
        Place("Misc/Boxes/SM_Box_1_Sealed_Old", archive, new Vector3(-6.5f, .9f, -.3f), -5, .9f);
        Place("Misc/Boxes/SM_Box_2_Open_Old", archive, new Vector3(-5.4f, 0, .1f), 35, .8f);

        var incident = Group("East accident area");
        Place("Interior/SM_Electrical_Shelf_1", incident, new Vector3(8.7f, 0, 2.6f), -90, 1.8f);
        Place("Interior/SM_Electrical_Shelf_3", incident, new Vector3(8.7f, 0, .2f), -90, 1.8f);
        Place("Interior/SM_Computer_Desk", incident, new Vector3(8.2f, 0, -3.2f), -90, 2.8f);
        var chair = Place("Interior/SM_Chair", incident, new Vector3(6.6f, 0, -4), -25, .8f);
        Tip(chair);
        var fallen = Place("Interior/SM_Storage_Shelf_2", incident, new Vector3(6.7f, 0, 4.5f), -70, 2.6f);
        Tip(fallen);
        var monitor = Place("Misc/Decorative/SM_Monitor", incident, new Vector3(7.4f, 0, -5.2f), 24, .8f);
        Tip(monitor);
        Place("Misc/Boxes/SM_Box_1_Open_Old", incident, new Vector3(7.1f, 0, 3.3f), 35, .9f);
        Place("Misc/Boxes/SM_Box_2_Sealed_Old", incident, new Vector3(8.1f, 0, 4), -12, .75f);
        Place("Misc/Cables/SM_Cable_1", incident, new Vector3(7.4f, .02f, -2), -10, 2.2f);
        Place("Misc/Decorative/SM_Ladder_1", incident, new Vector3(9.1f, 0, -7.3f), -90, .85f);
        Place("Misc/Decorative/SM_Paper_Sheets_Stack", incident, new Vector3(8.2f, 1.1f, -2.6f), -35, .6f);
        Place("Misc/Decorative/SM_Craft_Paper_Bag_2", incident, new Vector3(8.2f, 0, -6), 18, .5f);
        Place("Misc/Boxes/SM_Box_2_Open_Old", incident, new Vector3(6.9f, 0, 5.4f), 15, .8f);
        var droppedLamp = Place("Interior/SM_Ceiling_Lamp", incident, new Vector3(6.2f, 0, 1.5f), 33, 1.5f);
        Tip(droppedLamp);
        Place("Misc/Cables/SM_Cable_2", incident, new Vector3(7, .02f, .6f), 65, 3.1f);
        var looseScreen = Place("Misc/Decorative/SM_Monitor", office, new Vector3(-3.1f, 0, 5.7f), -12, .85f);
        Tip(looseScreen);

        // Cluster discarded records around their source rather than spreading uniform noise.
        for (int i = 0; i < 9; i++)
        {
            float x = -6.5f + (i % 3) * .62f;
            float z = -4.4f + (i / 3) * .7f;
            Place("Misc/Decorative/SM_Folder_0" + (i % 4 + 1), archive,
                new Vector3(x, .02f + (i % 2) * .04f, z), i * 47, .32f + (i % 3) * .08f);
        }
        for (int i = 0; i < 7; i++)
        {
            Place("Misc/Boxes/SM_Box_" + (i % 2 + 1) + (i % 3 == 0 ? "_Open_Old" : "_Sealed_Old"), incident,
                new Vector3(7.3f + (i % 3) * .7f, (i / 3) * .46f, 6.3f + (i % 2) * .8f), 13 + i * 29, .45f + (i % 3) * .12f);
        }

        var entry = Group("Entry and personal effects");
        Place("Interior/SM_Bench", entry, new Vector3(-.7f, 0, -8.6f), 0, 2.8f);
        Place("Misc/Decorative/SM_Craft_Paper_Bag_2", entry, new Vector3(-1.3f, .7f, -8.6f), -12, .5f);
        Place("Interior/SM_Chair", entry, new Vector3(8.5f, 0, -8.2f), -40, .75f);
        var debris = Group("Spilled records");
        var rng = new System.Random(271);
        for (int i = 0; i < 65; i++)
        {
            float x = i < 25 ? 5.8f + (float)rng.NextDouble() * 2 : -6.5f + (float)rng.NextDouble() * 5;
            float z = i < 25 ? 1.8f + (float)rng.NextDouble() * 4 :
                i < 45 ? 4.6f + (float)rng.NextDouble() * 2.4f : -5.5f + (float)rng.NextDouble() * 3;
            Place("Misc/Decorative/SM_Paper_Sheet", debris, new Vector3(x, .018f + i % 3 * .003f, z), rng.Next(360), .22f + (float)rng.NextDouble() * .16f);
        }
        Puddle(incident, "WaterPuddle", new Vector3(7.3f, .025f, 2.6f), 2.8f);
        Puddle(incident, "BloodPuddle", new Vector3(7.5f, .03f, -4), 1.2f);

        var lighting = Group("Room lighting");
        LightAt(lighting, "Cold work light", new Vector3(-4, 3.4f, 5.5f), new Color(.61f, .79f, 1), 8, 17);
        LightAt(lighting, "Preparation light", new Vector3(-1, 3.4f, -1), new Color(.7f, .84f, .82f), 6, 14);
        LightAt(lighting, "Emergency light", new Vector3(8, 2.8f, 2), new Color(1, .19f, .065f), 9, 10);
        LightAt(lighting, "Entry spill", new Vector3(5, 2.8f, -8), new Color(.65f, .74f, 1), 4, 10);
        Place("Interior/SM_Ceiling_Lamp", lighting, new Vector3(-4, 3.55f, 5.5f), 0, 1.2f);
        Place("Interior/SM_Ceiling_Lamp", lighting, new Vector3(-1, 3.55f, -1), 0, 1.2f);

        var ceiling = Group("Ceiling - hide for top view");
        Fit("Constructions/SM_Floor", ceiling, new Vector3(0, 4.1f, 0), new Vector3(20, .2f, 20));
        ceiling.GetChild(0).Rotate(0, 0, 180, Space.World);
        ceiling.GetChild(0).position += new Vector3(0, 4.1f, 0) - BoundsOf(ceiling.GetChild(0).gameObject).center;

        RoomWallDressing.Add(root, "Archive", 10);
        ValidateLayout();
        PrefabUtility.SaveAsPrefabAsset(root.gameObject, Output + "/Room_IncidentArchive_2x2.prefab");
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(.23f, .27f, .31f);
        RenderSettings.fog = false;
        var camera = new GameObject("Preview camera").AddComponent<Camera>();
        camera.nearClipPlane = .1f;
        camera.farClipPlane = 100;
        camera.backgroundColor = new Color(.025f, .033f, .043f);
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.transform.position = new Vector3(4.5f, 1.7f, -8.8f);
        camera.transform.LookAt(new Vector3(-1, 1.3f, 2));
        camera.fieldOfView = 75;
        EditorSceneManager.SaveScene(camera.gameObject.scene, "Assets/1.Scenes/IncidentArchive_Preview.unity");
        AssetDatabase.SaveAssets();
        Render(camera, "Entry");
        camera.transform.position = new Vector3(-7, 1.7f, 5.2f);
        camera.transform.LookAt(new Vector3(3, 1, -.3f));
        Render(camera, "Workstations");
        ceiling.gameObject.SetActive(false);
        camera.orthographic = true;
        camera.orthographicSize = 13;
        camera.transform.position = new Vector3(0, 28, -13);
        camera.transform.LookAt(Vector3.zero);
        Render(camera, "Overview");
        Debug.Log("[IncidentRoom] Built prefab, preview scene and three rendered views. Objects=" + root.GetComponentsInChildren<Renderer>().Length);
    }

    static Transform Group(string name)
    {
        var group = new GameObject(name).transform;
        group.SetParent(root, false);
        return group;
    }

    static void ValidateLayout()
    {
        Physics.SyncTransforms();
        var surface = root.gameObject.AddComponent<NavMeshSurface>();
        surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
        surface.collectObjects = CollectObjects.Children;
        surface.BuildNavMesh();
        var points = new[] { new Vector3(5, 0, -8), new Vector3(4, 0, -3),
            new Vector3(4, 0, 4), new Vector3(-3.5f, 0, 4), new Vector3(-3.5f, 0, -3), new Vector3(4, 0, -3) };
        var path = new NavMeshPath();
        for (int i = 1; i < points.Length; i++)
        {
            if (!NavMesh.SamplePosition(points[i - 1], out var from, 1, NavMesh.AllAreas) ||
                !NavMesh.SamplePosition(points[i], out var to, 1, NavMesh.AllAreas) ||
                !NavMesh.CalculatePath(from.position, to.position, NavMesh.AllAreas, path) ||
                path.status != NavMeshPathStatus.PathComplete)
                throw new InvalidOperationException("Room navigation failed on segment " + i);
        }
        if (!Physics.Linecast(new Vector3(0, 1.5f, -.25f), new Vector3(3, 1.5f, -.25f)))
            throw new InvalidOperationException("Island cabinet does not block eye-height visibility.");
        surface.RemoveData();
        UnityEngine.Object.DestroyImmediate(surface);
        Debug.Log("[IncidentRoom] PASS five navigation segments around island and eye-height cabinet occlusion. This is not a monster playtest.");
    }

    static GameObject Asset(string path, Transform parent)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Source + "/" + path + ".prefab");
        if (asset == null) throw new FileNotFoundException(path);
        return (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
    }

    static Bounds BoundsOf(GameObject obj)
    {
        var renderers = obj.GetComponentsInChildren<Renderer>();
        var bounds = renderers[0].bounds;
        foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
        return bounds;
    }

    static GameObject Place(string path, Transform parent, Vector3 position, float yaw, float width)
    {
        var obj = Asset(path, parent);
        var bounds = BoundsOf(obj);
        obj.transform.localScale *= width / Mathf.Max(bounds.size.x, bounds.size.z, .01f);
        obj.transform.rotation = Quaternion.Euler(0, yaw, 0);
        bounds = BoundsOf(obj);
        obj.transform.position += position - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        if (width >= 1.3f && obj.GetComponentsInChildren<Collider>().Length == 0)
            foreach (var mesh in obj.GetComponentsInChildren<MeshFilter>())
                if (mesh.sharedMesh != null) mesh.gameObject.AddComponent<MeshCollider>().sharedMesh = mesh.sharedMesh;
        return obj;
    }

    static void Fit(string path, Transform parent, Vector3 center, Vector3 size)
    {
        var obj = Asset(path, parent);
        var b = BoundsOf(obj);
        obj.transform.localScale = Vector3.Scale(obj.transform.localScale,
            new Vector3(size.x / b.size.x, size.y / b.size.y, size.z / b.size.z));
        obj.transform.position += center - BoundsOf(obj).center;
        foreach (var collider in obj.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(collider);
        var box = obj.AddComponent<BoxCollider>();
        b = BoundsOf(obj);
        box.center = obj.transform.InverseTransformPoint(b.center);
        box.size = new Vector3(b.size.x / obj.transform.lossyScale.x, b.size.y / obj.transform.lossyScale.y, b.size.z / obj.transform.lossyScale.z);
    }

    static GameObject Cabinet(Transform parent, Vector3 position, float yaw)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Map/Props/SearchCabinet.prefab");
        if (prefab == null) throw new FileNotFoundException("SearchCabinet.prefab");
        var obj = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        obj.transform.SetPositionAndRotation(position, Quaternion.Euler(0, yaw, 0));
        return obj;
    }

    static void Tip(GameObject obj)
    {
        // Imported assets have different local axes. Pick the world-axis fall
        // that places the widest face on the floor instead of balancing an edge.
        var center = BoundsOf(obj).center;
        var original = obj.transform.rotation;
        float lowestHeight = float.MaxValue;
        var flat = original;
        foreach (var fall in new[] { Quaternion.Euler(90, 0, 0), Quaternion.Euler(0, 0, 90) })
        {
            obj.transform.rotation = original * fall;
            if (BoundsOf(obj).size.y >= lowestHeight) continue;
            lowestHeight = BoundsOf(obj).size.y;
            flat = obj.transform.rotation;
        }
        obj.transform.rotation = flat;
        var bounds = BoundsOf(obj);
        obj.transform.position += new Vector3(center.x - bounds.center.x, -bounds.min.y, center.z - bounds.center.z);
    }

    static void Puddle(Transform parent, string name, Vector3 position, float width)
    {
        string folder = "Assets/Map/design/" + name + "_Unity/";
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(folder + name + "_Quad.obj");
        var obj = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
        obj.GetComponentInChildren<Renderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(folder + name + ".mat");
        var bounds = BoundsOf(obj);
        obj.transform.localScale *= width / bounds.size.x;
        bounds = BoundsOf(obj);
        obj.transform.position += position - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
    }

    static void LightAt(Transform parent, string name, Vector3 position, Color color, float intensity, float range)
    {
        var light = new GameObject(name).AddComponent<Light>();
        light.transform.SetParent(parent, false);
        light.transform.position = position;
        light.type = LightType.Point;
        light.color = color;
        light.intensity = intensity;
        light.range = range;
        light.shadows = LightShadows.Soft;
    }

    static void Render(Camera camera, string name)
    {
        var rt = new RenderTexture(1600, 1100, 24);
        camera.targetTexture = rt;
        camera.Render();
        RenderTexture.active = rt;
        var image = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        image.Apply();
        byte[] png = image.EncodeToPNG();
        try { File.WriteAllBytes("Artifacts/IncidentArchive/" + name + ".png", png); }
        catch (IOException) { File.WriteAllBytes("Artifacts/IncidentArchive/" + name + "-" + DateTime.UtcNow.Ticks + ".png", png); }
        camera.targetTexture = null;
        RenderTexture.active = null;
        UnityEngine.Object.DestroyImmediate(image);
        UnityEngine.Object.DestroyImmediate(rt);
    }
}
