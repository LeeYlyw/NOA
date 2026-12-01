using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Unity.AI.Navigation;

public static class BotanyRoomBuilder
{
    const string Lab = "Assets/Map/Sci-Fi Bio Laboratory/Prefabs/SkeletalMeshes/StaticMeshes/";
    const string Output = "Assets/5. Prefab/Room/IncidentBotany";
    static Transform root;

    [MenuItem("NOA/Build Incident Botany Room")]
    public static void Build()
    {
        Directory.CreateDirectory(Output + "/Materials");
        Directory.CreateDirectory("Artifacts/IncidentBotany");
        AssetDatabase.Refresh();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        root = new GameObject("Room_IncidentBotany_2x2").transform;
        var shell = Group("Architecture");
        Fit("Constructions/SM_Floor", shell, new Vector3(0, -.12f, 0), new Vector3(20, .24f, 20));
        Fit("Constructions/SM_Wall", shell, new Vector3(0, 2, 10), new Vector3(20, 4, .25f));
        Fit("Constructions/SM_Wall", shell, new Vector3(-10, 2, 0), new Vector3(.25f, 4, 20));
        Fit("Constructions/SM_Wall", shell, new Vector3(10, 2, 0), new Vector3(.25f, 4, 20));
        Fit("Constructions/SM_Wall", shell, new Vector3(-3.25f, 2, -10), new Vector3(13.5f, 4, .25f));
        Fit("Constructions/SM_Wall", shell, new Vector3(8.25f, 2, -10), new Vector3(3.5f, 4, .25f));
        Fit("Constructions/SM_Wall", shell, new Vector3(5, 3.6f, -10), new Vector3(3, .8f, .25f));

        var growing = Group("Raised cultivation beds");
        Bed(growing, new Vector3(-4.9f, 0, -.8f), new Vector2(2.7f, 6.1f));
        Bed(growing, new Vector3(.5f, 0, 2.3f), new Vector2(3.2f, 5.3f));
        // Mature plants screen the back half; low seedlings expose the damaged bed.
        for (int i = 0; i < 10; i++)
        {
            float x = -5.65f + i % 2 * 1.25f;
            float z = -3.1f + i / 2 * 1.1f;
            Place("Plants/SM_Bamboo_" + (i % 5 + 1), growing, new Vector3(x, 1.25f, z), i * 57, .85f + i % 3 * .17f);
        }
        for (int i = 0; i < 12; i++)
            Place("Plants/SM_Plant_3_" + (i % 4 + 1), growing,
                new Vector3(-.35f + i % 3 * .83f, 1.25f, .45f + i / 3 * 1.15f), i * 43, .85f + i % 2 * .2f);

        var seedlings = Group("Propagation and seedling work");
        Bed(seedlings, new Vector3(-5.9f, 0, 7.3f), new Vector2(5.3f, 1.9f));
        for (int i = 0; i < 10; i++)
            Place("Plants/SM_Arugula_" + (i % 3 + 1), seedlings,
                new Vector3(-8 + i % 5 * .95f, 1.25f, 6.9f + i / 5 * .8f), i * 33, .5f);
        Place("Interior/SM_Plants_Holder_1", seedlings, new Vector3(-8.2f, 0, 3.7f), 0, 1.1f, true);
        Place("Plants/SM_Lirat_1", seedlings, new Vector3(-8.2f, .8f, 3.7f), 20, 1.3f);
        Place("Misc/Decorative/SM_Cart_2", seedlings, new Vector3(-3.1f, 0, 6.6f), 22, 1.3f, true);
        Place("Misc/Decorative/SM_Pot", seedlings, new Vector3(-3.1f, .95f, 6.6f), 0, .4f);
        Place("Misc/Cables/SM_Clamp", seedlings, new Vector3(-2.7f, .95f, 6.5f), 16, .2f);

        var failure = Group("Irrigation failure and overgrowth");
        Place("Interior/Broken/URP/SM_Water_Tank_Broken", failure, new Vector3(7.4f, 0, 7), -20, 2.5f, true);
        Place("Misc/Cables/SM_Tube", failure, new Vector3(7.2f, .03f, 4.8f), 35, 3.2f);
        Puddle(failure, new Vector3(6.6f, .02f, 5.7f), 4.2f);
        Place("Plants/SM_Ivy_1", failure, new Vector3(8.7f, 0, 7.5f), -65, 2.1f);
        Place("Plants/SM_Ivy_3", failure, new Vector3(7.7f, 0, 8.7f), 12, 2.5f);
        Bed(failure, new Vector3(6.3f, 0, .2f), new Vector2(2.9f, 3.8f));
        var displaced = Place("Interior/SM_Plants_Holder_2", failure, new Vector3(6.8f, 0, -3.5f), 23, 2.0f, true);
        LayFlat(displaced);
        var rng = new System.Random(715);
        for (int i = 0; i < 7; i++)
        {
            float x = 5.4f + (float)rng.NextDouble() * 2.3f;
            float z = -2.5f + (float)rng.NextDouble() * 3.8f;
            if (i < 3)
                Place("Plants/SM_Arugula_" + (i + 1), failure, new Vector3(x, 1.25f, z + 1), i * 61, .65f);
            else
            {
                var pot = Place("Misc/Decorative/SM_Pot", failure, new Vector3(x, 0, z - 1.5f), i * 27, .45f);
                LayFlat(pot);
                Place("Plants/SM_Plant_2", failure, new Vector3(x + .4f, .02f, z - 1.5f), i * 43, .65f);
            }
        }

        var supplies = Group("Potting and irrigation supplies");
        Place("Interior/SM_Plants_Holder_1", supplies, new Vector3(-7.7f, 0, -7.5f), 12, 1.15f, true);
        Place("Plants/SM_Lirat_3", supplies, new Vector3(-7.7f, .8f, -7.5f), -10, 1.4f);
        Place("Misc/Decorative/SM_Pot", supplies, new Vector3(-4, 0, -7.5f), 0, .7f);
        Place("Misc/Decorative/SM_Pot", supplies, new Vector3(-3.15f, 0, -7.1f), 13, .55f);
        Place("Misc/Decorative/SM_Pot", supplies, new Vector3(-4.4f, 0, -6.7f), -8, .42f);
        Place("Misc/Boxes/SM_Box_2_Open_Old", supplies, new Vector3(-5.2f, 0, -8.3f), -15, 1);
        Place("Misc/Decorative/SM_Craft_Paper_Bag_1", supplies, new Vector3(-6.3f, 0, -8.1f), 6, .7f);
        Place("Misc/Decorative/SM_Ladder_2", supplies, new Vector3(-9.1f, 0, -.2f), 90, .8f, true);
        Place("Misc/Cables/SM_Cable_Socket", supplies, new Vector3(9.7f, .7f, 5), -90, .5f);

        var lighting = Group("Grow lights and failing utility light");
        LightAt(lighting, new Vector3(-5, 3.3f, -.3f), new Color(.74f, .86f, .57f), 5, 12);
        LightAt(lighting, new Vector3(.5f, 3.4f, 3), new Color(.72f, .52f, .85f), 4, 11);
        LightAt(lighting, new Vector3(-6, 3.2f, 7), new Color(.55f, .78f, .68f), 4, 10);
        LightAt(lighting, new Vector3(7, 2.6f, 6.5f), new Color(.9f, .47f, .17f), 5, 9);
        LightAt(lighting, new Vector3(5, 2.8f, -8), new Color(.58f, .69f, .73f), 3, 12);
        Place("Interior/SM_Ceiling_Lamp", lighting, new Vector3(-5, 3.6f, -.3f), 0, 1.5f);
        Place("Interior/SM_Ceiling_Lamp", lighting, new Vector3(.5f, 3.6f, 3), 90, 1.5f);
        var ceiling = Group("Ceiling - hide for top view");
        Fit("Constructions/SM_Floor", ceiling, new Vector3(0, 4.1f, 0), new Vector3(20, .2f, 20));
        ceiling.GetChild(0).Rotate(0, 0, 180, Space.World);
        ceiling.GetChild(0).position += new Vector3(0, 4.1f, 0) - BoundsOf(ceiling.GetChild(0).gameObject).center;

        RoomWallDressing.Add(root, "Botany", 10);
        Validate();
        PrefabUtility.SaveAsPrefabAsset(root.gameObject, Output + "/Room_IncidentBotany_2x2.prefab");
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(.18f, .23f, .18f);
        var camera = new GameObject("Preview camera").AddComponent<Camera>();
        camera.nearClipPlane = .1f;
        camera.farClipPlane = 100;
        camera.fieldOfView = 76;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.02f, .03f, .02f);
        camera.transform.position = new Vector3(4.8f, 1.7f, -8.3f);
        camera.transform.LookAt(new Vector3(-1, 1.3f, 2));
        EditorSceneManager.SaveScene(camera.gameObject.scene, "Assets/1.Scenes/IncidentBotany_Preview.unity");
        AssetDatabase.SaveAssets();
        Render(camera, "Entry");
        camera.transform.position = new Vector3(-2.5f, 1.7f, 6.1f);
        camera.transform.LookAt(new Vector3(5.7f, 1, 2));
        Render(camera, "Irrigation");
        ceiling.gameObject.SetActive(false);
        camera.orthographic = true;
        camera.orthographicSize = 13;
        camera.transform.position = new Vector3(0, 28, -13);
        camera.transform.LookAt(Vector3.zero);
        Render(camera, "Overview");
        Debug.Log("[BotanyRoom] Built prefab, preview scene and three renders.");
    }

    static Transform Group(string name)
    {
        var group = new GameObject(name).transform;
        group.SetParent(root, false);
        return group;
    }

    static Bounds BoundsOf(GameObject obj)
    {
        var renderers = obj.GetComponentsInChildren<Renderer>();
        var bounds = renderers[0].bounds;
        foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
        return bounds;
    }

    static GameObject Place(string path, Transform parent, Vector3 position, float yaw, float width, bool solid = false)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Lab + path + ".prefab");
        if (asset == null) throw new FileNotFoundException(path);
        var obj = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
        var bounds = BoundsOf(obj);
        obj.transform.localScale *= width / Mathf.Max(bounds.size.x, bounds.size.z, .01f);
        obj.transform.Rotate(Vector3.up, yaw, Space.World);
        bounds = BoundsOf(obj);
        obj.transform.position += position - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        if (path.StartsWith("Plants/")) Foliage(obj);
        if (solid && obj.GetComponentsInChildren<Collider>().Length == 0)
            foreach (var mesh in obj.GetComponentsInChildren<MeshFilter>())
                if (mesh.sharedMesh != null) mesh.gameObject.AddComponent<MeshCollider>().sharedMesh = mesh.sharedMesh;
        return obj;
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

    static void Bed(Transform parent, Vector3 position, Vector2 size)
    {
        var metal = AssetDatabase.LoadAssetAtPath<Material>("Assets/Map/Sci-Fi Bio Laboratory/Materials/BasicSurfaces/MV_Painted_Metal_Dark_1.mat");
        var soil = AssetDatabase.LoadAssetAtPath<Material>("Assets/Map/Sci-Fi Bio Laboratory/Materials/Objects/MV_Soil.mat");
        Block(parent, "Soil", position + Vector3.up * .65f, new Vector3(size.x - .15f, 1.1f, size.y - .15f), soil);
        Block(parent, "West rim", position + new Vector3(-size.x / 2, .6f, 0), new Vector3(.12f, 1.2f, size.y), metal);
        Block(parent, "East rim", position + new Vector3(size.x / 2, .6f, 0), new Vector3(.12f, 1.2f, size.y), metal);
        Block(parent, "North rim", position + new Vector3(0, .6f, size.y / 2), new Vector3(size.x, 1.2f, .12f), metal);
        Block(parent, "South rim", position + new Vector3(0, .6f, -size.y / 2), new Vector3(size.x, 1.2f, .12f), metal);
    }

    static void Block(Transform parent, string name, Vector3 position, Vector3 size, Material material)
    {
        var obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
        obj.name = name;
        obj.transform.SetParent(parent, false);
        obj.transform.position = position;
        obj.transform.localScale = size;
        obj.GetComponent<Renderer>().sharedMaterial = material;
    }

    static void Foliage(GameObject obj)
    {
        foreach (var renderer in obj.GetComponentsInChildren<Renderer>())
        {
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                var source = materials[i];
                if (source == null || !source.HasProperty("_T_Base")) continue;
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long id);
                string path = Output + "/Materials/" + guid + "_" + id + ".mat";
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null)
                {
                    material = new Material(Shader.Find("NOA/Botany Foliage"));
                    material.SetTexture("_BaseMap", source.GetTexture("_T_Base"));
                    if (source.HasProperty("_T_Mask")) material.SetTexture("_MaskMap", source.GetTexture("_T_Mask"));
                    AssetDatabase.CreateAsset(material, path);
                }
                materials[i] = material;
            }
            renderer.sharedMaterials = materials;
        }
    }

    static void LayFlat(GameObject obj)
    {
        var center = BoundsOf(obj).center;
        var original = obj.transform.rotation;
        var best = original;
        float height = float.MaxValue;
        foreach (var fall in new[] { Quaternion.Euler(90, 0, 0), Quaternion.Euler(0, 0, 90) })
        {
            obj.transform.rotation = original * fall;
            if (BoundsOf(obj).size.y >= height) continue;
            best = obj.transform.rotation;
            height = BoundsOf(obj).size.y;
        }
        obj.transform.rotation = best;
        var bounds = BoundsOf(obj);
        obj.transform.position += new Vector3(center.x - bounds.center.x, -bounds.min.y, center.z - bounds.center.z);
    }

    static void Puddle(Transform parent, Vector3 position, float width)
    {
        const string folder = "Assets/Map/design/WaterPuddle_Unity/";
        var obj = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(folder + "WaterPuddle_Quad.obj"), parent);
        obj.GetComponentInChildren<Renderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(folder + "WaterPuddle.mat");
        obj.transform.localScale *= width / BoundsOf(obj).size.x;
        var bounds = BoundsOf(obj);
        obj.transform.position += position - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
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
        var points = new[] { new Vector3(5, 0, -8), new Vector3(-2.4f, 0, -5.3f), new Vector3(-2.4f, 0, 4.4f),
            new Vector3(3.4f, 0, 5.3f), new Vector3(3.4f, 0, -3.5f), new Vector3(-2.4f, 0, -5.3f) };
        var path = new NavMeshPath();
        for (int i = 1; i < points.Length; i++)
            if (!NavMesh.SamplePosition(points[i - 1], out var from, 1, NavMesh.AllAreas) ||
                !NavMesh.SamplePosition(points[i], out var to, 1, NavMesh.AllAreas) ||
                !NavMesh.CalculatePath(from.position, to.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
                throw new InvalidOperationException("Botany navigation failed at " + i);
        if (!Physics.Linecast(new Vector3(-2, 1, 2), new Vector3(3, 1, 2)))
            throw new InvalidOperationException("Raised bed does not block crouched sight line.");
        surface.RemoveData();
        UnityEngine.Object.DestroyImmediate(surface);
        Debug.Log("[BotanyRoom] PASS five navigation segments and raised-bed crouch-height occlusion. Monster gameplay unverified.");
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
        try { File.WriteAllBytes("Artifacts/IncidentBotany/" + name + ".png", png); }
        catch (IOException) { File.WriteAllBytes("Artifacts/IncidentBotany/" + name + "-" + DateTime.UtcNow.Ticks + ".png", png); }
        camera.targetTexture = null;
        RenderTexture.active = null;
        UnityEngine.Object.DestroyImmediate(image);
        UnityEngine.Object.DestroyImmediate(rt);
    }
}
