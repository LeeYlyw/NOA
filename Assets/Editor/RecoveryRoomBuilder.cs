using System;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.AI;
using Unity.AI.Navigation;

public static class RecoveryRoomBuilder
{
    const string Output = "Assets/5. Prefab/Room/IncidentRecovery";
    const string Lab = "Assets/Map/Sci-Fi Bio Laboratory/Prefabs/SkeletalMeshes/StaticMeshes/";
    static Transform root;
    static readonly Dictionary<Material, Material> converted = new Dictionary<Material, Material>();

    [MenuItem("NOA/Build Incident Recovery Room")]
    public static void Build()
    {
        Directory.CreateDirectory(Output + "/Materials");
        Directory.CreateDirectory("Artifacts/IncidentRecovery");
        AssetDatabase.Refresh();
        converted.Clear();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        root = new GameObject("Room_IncidentRecovery_2x1").transform;
        var shell = Group("Architecture");
        Fit(Lab + "Constructions/SM_Floor.prefab", shell, new Vector3(0, -.12f, 0), new Vector3(20, .24f, 10));
        Fit(Lab + "Constructions/SM_Wall.prefab", shell, new Vector3(0, 2, 5), new Vector3(20, 4, .25f));
        Fit(Lab + "Constructions/SM_Wall.prefab", shell, new Vector3(-10, 2, 0), new Vector3(.25f, 4, 10));
        Fit(Lab + "Constructions/SM_Wall.prefab", shell, new Vector3(10, 2, 0), new Vector3(.25f, 4, 10));
        Fit(Lab + "Constructions/SM_Wall.prefab", shell, new Vector3(-3.25f, 2, -5), new Vector3(13.5f, 4, .25f));
        Fit(Lab + "Constructions/SM_Wall.prefab", shell, new Vector3(8.25f, 2, -5), new Vector3(3.5f, 4, .25f));
        Fit(Lab + "Constructions/SM_Wall.prefab", shell, new Vector3(5, 3.6f, -5), new Vector3(3, .8f, .25f));

        var beds = Group("Evacuated observation bays");
        Place("Assets/Map/Cama/Cama.fbx", beds, new Vector3(-6.2f, 0, 2.1f), 90, 3.1f);
        Place("Assets/Map/Cama/Cama.fbx", beds, new Vector3(-5.5f, 0, -1.8f), 78, 3.1f);
        var bedMonitor = Place("Assets/Map/hanging_monitor/hanging_monitor.fbx", beds, new Vector3(-6.1f, 2.15f, 2.5f), 180, 1.1f);
        Atlas(bedMonitor, "BedMonitor", "Assets/Map/hanging_monitor/textures/hanging_monitor_", Color.white, false, "Albedo");
        var brokenMonitor = Place("Assets/Map/hanging_monitor/hanging_monitor.fbx", beds, new Vector3(-3.8f, 0, -2.4f), 23, 1.1f);
        LayFlat(brokenMonitor);
        Atlas(brokenMonitor, "BedMonitor", "Assets/Map/hanging_monitor/textures/hanging_monitor_", Color.white, false, "Albedo");
        Place("Assets/Map/Sci-Fi Bio Laboratory/Prefabs/SkeletalMeshes/SK_Cart_02.prefab", beds,
            new Vector3(-3.2f, 0, .1f), 15, 1.3f);
        Place(Lab + "Misc/Decorative/SM_Screen_Stand.prefab", beds, new Vector3(-8.7f, 0, .2f), 90, 1.0f);
        Place(Lab + "Misc/Decorative/SM_Screen.prefab", beds, new Vector3(-8.7f, 1.4f, .2f), 90, .9f);

        var lockers = Group("Central patient lockers");
        Place("Assets/Map/wardrobe/source/wardrobe.fbx", lockers, new Vector3(-.3f, 0, .9f), 90, 1.85f);
        Place("Assets/Map/wardrobe/source/wardrobe.fbx", lockers, new Vector3(-.3f, 0, -1.1f), 90, 1.85f);
        var fallenLocker = Place("Assets/Map/wardrobe/source/wardrobe.fbx", lockers, new Vector3(-7.6f, 0, -3.5f), 16, 1.65f);
        LayFlat(fallenLocker);

        var control = Group("Observation console and abandoned instruments");
        var console = Place("Assets/Map/scifi-desk/source/SM_des_embedded.fbx", control, new Vector3(3.4f, 0, 3.6f), 90, 3.3f);
        Atlas(console, "Console", "Assets/Map/scifi-desk/textures/SM_desk_T_desk_", new Color(.7f, .7f, .7f));
        float consoleTop = BoundsOf(console).max.y;
        Place("Assets/Map/Keyboard/Team2_Herry_Keyboard.fbx", control, new Vector3(3.6f, consoleTop + .01f, 3.4f), 176, .65f);
        Place("Assets/Map/pc-mouse-type-r/source/R_Mouse.fbx", control, new Vector3(4.2f, consoleTop + .01f, 3.4f), 150, .14f);
        Place("Assets/Map/laptop/source/macbookcopy.fbx", control, new Vector3(2.5f, consoleTop + .01f, 3.6f), 170, .72f);
        var wallMonitor = Place("Assets/Map/high-definition-televisioncomputer-monitor/source/HDTV_SM.fbx", control, new Vector3(3.6f, 1.7f, 4.5f), 180, 1.4f);
        Atlas(wallMonitor, "ControlMonitor", "Assets/Map/high-definition-televisioncomputer-monitor/textures/Material_", Color.white, false, "Base_Color");
        Place("Assets/Map/design/cctv/cctv.prefab", control, new Vector3(-8.6f, 2.8f, 4.4f), 130, .65f);

        var utilities = Group("Failed life support equipment");
        var generator = Place("Assets/Map/sci-fi_generator/sci-fi_generator.fbx", utilities, new Vector3(7.3f, 0, 1), -90, 3.2f);
        Atlas(generator, "Generator", "Assets/Map/sci-fi_generator/textures/sci-fi_generator_generator_", Color.white);
        var servers = Place("Assets/Map/sci-fi-servers/source/Servers.fbx", utilities, new Vector3(8.1f, 0, 3.6f), 180, 2.8f);
        Atlas(servers, "Servers", "Assets/Map/sci-fi-servers/textures/Servers_", Color.white, false);
        Place("Assets/Map/boombox-dirty-low-poly/source/boombox.fbx", utilities, new Vector3(8.1f, .02f, -3.4f), 24, .8f);
        Place("Assets/Map/design/cassett/cassette_recorder.fbx", utilities, new Vector3(7.2f, .02f, -3.9f), -8, .42f);
        Place(Lab + "Misc/Cables/SM_Tube.prefab", utilities, new Vector3(7.1f, .03f, -1.4f), 48, 2.7f);
        for (int i = 0; i < 6; i++)
            Place(Lab + "Misc/Cables/SM_Clamp.prefab", utilities,
                new Vector3(6.2f + i % 3 * .5f, .02f, -2 + i / 3 * .55f), i * 53, .17f);

        var effects = Group("Personal effects and spilled supplies");
        Place(Lab + "Misc/Decorative/SM_Pot.prefab", effects, new Vector3(-8.5f, 0, 3.6f), 0, .55f);
        Place(Lab + "Plants/SM_Plant_1.prefab", effects, new Vector3(-8.5f, .4f, 3.6f), 12, .75f);
        var pot = Place(Lab + "Misc/Decorative/SM_Pot.prefab", effects, new Vector3(-3.1f, 0, -3.7f), 20, .44f);
        LayFlat(pot);
        Place(Lab + "Plants/SM_Pendula_Small.prefab", effects, new Vector3(-2.6f, .02f, -3.4f), 35, .8f);
        for (int i = 0; i < 11; i++)
            Place(Lab + "Misc/Decorative/SM_Pen.prefab", effects,
                new Vector3(-6.8f + i % 4 * .26f, .02f, -3.9f + i / 4 * .19f), i * 41, .15f);
        Place(Lab + "Misc/Decorative/SM_Screen_Bracket.prefab", effects, new Vector3(-4, .02f, -2.7f), 50, .55f);
        var warning = Place("Assets/Map/design/MonsterDangerWall_Unity/MonsterDangerWall_Quad.obj", effects,
            new Vector3(9.83f, 1.25f, -2.6f), 90, 1.2f);
        warning.GetComponentInChildren<Renderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(
            "Assets/Map/design/MonsterDangerWall_Unity/MonsterDangerWall.mat");
        Place(Lab + "Misc/Cables/SM_Cable_Socket.prefab", utilities, new Vector3(9.7f, .35f, 1.8f), -90, .7f);
        Place(Lab + "Misc/Cables/SM_Clamp.prefab", utilities, new Vector3(9.7f, 1.25f, 1.8f), -90, .3f);

        var lights = Group("Emergency lighting");
        LightAt(lights, new Vector3(-5, 3.4f, .8f), new Color(.38f, .82f, .76f), 3, 12);
        LightAt(lights, new Vector3(3, 3.5f, 2.8f), new Color(.52f, .73f, .9f), 3, 11);
        LightAt(lights, new Vector3(8, 2.9f, -.5f), new Color(1, .48f, .13f), 5, 8);
        LightAt(lights, new Vector3(5, 2.6f, -4), new Color(.55f, .7f, .8f), 2, 7);
        Place("Assets/Map/design/ceiling/TealCeilingStrip_2m.obj", lights, new Vector3(-5, 3.65f, .8f), 0, 2);
        Place("Assets/Map/design/ceiling/TealCeilingStrip_2m.obj", lights, new Vector3(3, 3.65f, 2.8f), 0, 2);
        var ceiling = Group("Ceiling - hide for top view");
        Fit(Lab + "Constructions/SM_Floor.prefab", ceiling, new Vector3(0, 4.1f, 0), new Vector3(20, .2f, 10));
        ceiling.GetChild(0).Rotate(0, 0, 180, Space.World);
        ceiling.GetChild(0).position += new Vector3(0, 4.1f, 0) - BoundsOf(ceiling.GetChild(0).gameObject).center;

        RoomWallDressing.Add(root, "Recovery", 5);
        Validate();
        PrefabUtility.SaveAsPrefabAsset(root.gameObject, Output + "/Room_IncidentRecovery_2x1.prefab");
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(.19f, .25f, .25f);
        var camera = new GameObject("Preview camera").AddComponent<Camera>();
        camera.nearClipPlane = .1f;
        camera.farClipPlane = 100;
        camera.fieldOfView = 78;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.02f, .03f, .035f);
        camera.transform.position = new Vector3(4.9f, 1.7f, -3.8f);
        camera.transform.LookAt(new Vector3(-4, 1.1f, .5f));
        EditorSceneManager.SaveScene(camera.gameObject.scene, "Assets/1.Scenes/IncidentRecovery_Preview.unity");
        AssetDatabase.SaveAssets();
        Render(camera, "Entry");
        camera.transform.position = new Vector3(-2.7f, 1.7f, -3.5f);
        camera.transform.LookAt(new Vector3(5.5f, 1.2f, 1));
        Render(camera, "Equipment");
        camera.transform.position = new Vector3(-8.6f, 1.7f, -.3f);
        camera.transform.LookAt(new Vector3(-4.5f, .9f, .9f));
        Render(camera, "Beds");
        ceiling.gameObject.SetActive(false);
        camera.orthographic = true;
        camera.orthographicSize = 8;
        camera.transform.position = new Vector3(0, 25, -9);
        camera.transform.LookAt(Vector3.zero);
        Render(camera, "Overview");
        Debug.Log("[RecoveryRoom] Built new room, preview scene and four renders.");
    }

    static Transform Group(string name)
    {
        var obj = new GameObject(name).transform;
        obj.SetParent(root, false);
        return obj;
    }

    static Bounds BoundsOf(GameObject obj)
    {
        var all = obj.GetComponentsInChildren<Renderer>();
        if (all.Length == 0) throw new InvalidOperationException("No mesh in " + obj.name);
        var bounds = new Bounds();
        bool first = true;
        foreach (var renderer in all)
        {
            if (renderer is SkinnedMeshRenderer skin)
            {
                var mesh = new Mesh();
                skin.BakeMesh(mesh);
                foreach (var vertex in mesh.vertices)
                {
                    var point = skin.transform.TransformPoint(vertex);
                    if (first) { bounds = new Bounds(point, Vector3.zero); first = false; }
                    else bounds.Encapsulate(point);
                }
                UnityEngine.Object.DestroyImmediate(mesh);
            }
            else if (first) { bounds = renderer.bounds; first = false; }
            else bounds.Encapsulate(renderer.bounds);
        }
        return bounds;
    }

    static GameObject Place(string path, Transform parent, Vector3 position, float yaw, float width)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) throw new FileNotFoundException(path);
        var obj = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
        var bounds = BoundsOf(obj);
        obj.transform.localScale *= width / Mathf.Max(bounds.size.x, bounds.size.z, .01f);
        obj.transform.Rotate(Vector3.up, yaw, Space.World);
        bounds = BoundsOf(obj);
        obj.transform.position += position - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        // Per-model foot contact correction, checked in the rendered preview
        // at the selected 3.1m bed size.
        if (path.EndsWith("Cama.fbx")) obj.transform.position -= Vector3.up * .85f;
        if (!path.StartsWith(Lab)) ConvertMaterials(obj);
        if (width >= 1.3f)
            foreach (var mesh in obj.GetComponentsInChildren<MeshFilter>())
                if (mesh.sharedMesh != null && mesh.GetComponent<Collider>() == null)
                    mesh.gameObject.AddComponent<MeshCollider>().sharedMesh = mesh.sharedMesh;
        return obj;
    }

    static void ConvertMaterials(GameObject obj)
    {
        foreach (var renderer in obj.GetComponentsInChildren<Renderer>())
        {
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                var source = materials[i];
                if (source == null || source.shader.name.StartsWith("Universal Render Pipeline/") ||
                    source.GetTag("RenderPipeline", false) == "UniversalPipeline") continue;
                if (!converted.TryGetValue(source, out var material))
                {
                    material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                    material.name = source.name + " Recovery URP";
                    material.SetColor("_BaseColor", source.HasProperty("_Color") ? source.GetColor("_Color") : Color.white);
                    var texture = source.HasProperty("_BaseMap") ? source.GetTexture("_BaseMap") : null;
                    if (texture == null && source.HasProperty("_MainTex")) texture = source.GetTexture("_MainTex");
                    material.SetTexture("_BaseMap", texture);
                    material.SetFloat("_Smoothness", .22f);
                    if (source.HasProperty("_BumpMap") && source.GetTexture("_BumpMap") != null)
                    {
                        material.SetTexture("_BumpMap", source.GetTexture("_BumpMap"));
                        material.EnableKeyword("_NORMALMAP");
                    }
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long localId);
                    string name = guid + "_" + localId;
                    string path = Output + "/Materials/" + name + ".mat";
                    // Keep stable references across rebuilds.
                    var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (existing != null) { EditorUtility.CopySerialized(material, existing); UnityEngine.Object.DestroyImmediate(material); material = existing; }
                    else AssetDatabase.CreateAsset(material, path);
                    converted.Add(source, material);
                }
                materials[i] = material;
            }
            renderer.sharedMaterials = materials;
        }
    }

    static void Atlas(GameObject obj, string name, string prefix, Color color, bool udim = true, string baseName = "BaseColor")
    {
        string path = Output + "/Materials/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, path);
        }
        string suffix = udim ? ".1001.png" : ".png";
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(prefix + baseName + suffix);
        if (texture == null) throw new FileNotFoundException(prefix + baseName + suffix);
        material.SetTexture("_BaseMap", texture);
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", .2f);
        material.SetFloat("_Metallic", .35f);
        material.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(prefix + "Normal" + suffix));
        material.EnableKeyword("_NORMALMAP");
        foreach (var renderer in obj.GetComponentsInChildren<Renderer>())
        {
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++) materials[i] = material;
            renderer.sharedMaterials = materials;
        }
        EditorUtility.SetDirty(material);
    }

    static void Fit(string path, Transform parent, Vector3 center, Vector3 size)
    {
        var obj = Place(path, parent, Vector3.zero, 0, 1);
        var bounds = BoundsOf(obj);
        obj.transform.localScale = Vector3.Scale(obj.transform.localScale,
            new Vector3(size.x / bounds.size.x, size.y / bounds.size.y, size.z / bounds.size.z));
        obj.transform.position += center - BoundsOf(obj).center;
        foreach (var collider in obj.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(collider);
        var box = obj.AddComponent<BoxCollider>();
        bounds = BoundsOf(obj);
        box.center = obj.transform.InverseTransformPoint(bounds.center);
        box.size = new Vector3(bounds.size.x / obj.transform.lossyScale.x, bounds.size.y / obj.transform.lossyScale.y, bounds.size.z / obj.transform.lossyScale.z);
    }

    static void LayFlat(GameObject obj)
    {
        var center = BoundsOf(obj).center;
        var rotation = obj.transform.rotation;
        var selected = rotation;
        float height = float.MaxValue;
        foreach (var fall in new[] { Quaternion.Euler(90, 0, 0), Quaternion.Euler(0, 0, 90) })
        {
            obj.transform.rotation = rotation * fall;
            if (BoundsOf(obj).size.y >= height) continue;
            height = BoundsOf(obj).size.y;
            selected = obj.transform.rotation;
        }
        obj.transform.rotation = selected;
        var bounds = BoundsOf(obj);
        obj.transform.position += new Vector3(center.x - bounds.center.x, -bounds.min.y, center.z - bounds.center.z);
    }

    static void LightAt(Transform parent, Vector3 position, Color color, float intensity, float range)
    {
        var light = new GameObject("Room light").AddComponent<Light>();
        light.transform.SetParent(parent, false);
        light.transform.position = position;
        light.type = LightType.Point;
        light.color = color;
        light.intensity = intensity;
        light.range = range;
        light.shadows = LightShadows.Soft;
    }

    static void Validate()
    {
        Physics.SyncTransforms();
        var surface = root.gameObject.AddComponent<NavMeshSurface>();
        surface.collectObjects = CollectObjects.Children;
        surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
        surface.BuildNavMesh();
        var points = new[] { new Vector3(5, 0, -3.4f), new Vector3(2, 0, -3), new Vector3(-2.5f, 0, -3),
            new Vector3(-2.5f, 0, 3), new Vector3(2, 0, 3), new Vector3(2, 0, -3) };
        var path = new NavMeshPath();
        for (int i = 1; i < points.Length; i++)
            if (!NavMesh.SamplePosition(points[i - 1], out var from, 1, NavMesh.AllAreas) ||
                !NavMesh.SamplePosition(points[i], out var to, 1, NavMesh.AllAreas) ||
                !NavMesh.CalculatePath(from.position, to.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
                throw new InvalidOperationException("Recovery room navigation failed at " + i);
        if (!Physics.Linecast(new Vector3(-2, 1.5f, .9f), new Vector3(2, 1.5f, .9f)))
            throw new InvalidOperationException("Lockers do not block eye-height visibility.");
        surface.RemoveData();
        UnityEngine.Object.DestroyImmediate(surface);
        Debug.Log("[RecoveryRoom] PASS five navigation segments and eye-height locker occlusion. Monster gameplay unverified.");
    }

    static void Render(Camera camera, string name)
    {
        var rt = new RenderTexture(1600, 1000, 24);
        camera.targetTexture = rt;
        camera.Render();
        RenderTexture.active = rt;
        var image = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        image.Apply();
        byte[] png = image.EncodeToPNG();
        try { File.WriteAllBytes("Artifacts/IncidentRecovery/" + name + ".png", png); }
        catch (IOException) { File.WriteAllBytes("Artifacts/IncidentRecovery/" + name + "-" + DateTime.UtcNow.Ticks + ".png", png); }
        camera.targetTexture = null;
        RenderTexture.active = null;
        UnityEngine.Object.DestroyImmediate(image);
        UnityEngine.Object.DestroyImmediate(rt);
    }
}
