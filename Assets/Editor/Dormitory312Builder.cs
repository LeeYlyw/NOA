using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class Dormitory312Builder
{
    const string RoomPath = "Assets/5. Prefab/Room/Room312 3.prefab";
    const string BasePath = "Assets/5. Prefab/Room/Room312 2.prefab";
    const string RecoveryPath = "Assets/5. Prefab/Room/IncidentRecovery/Room_IncidentRecovery_2x1.prefab";
    const string Lab = "Assets/Map/Sci-Fi Bio Laboratory/Prefabs/SkeletalMeshes/StaticMeshes/";

    [MenuItem("NOA/Build Room 312 Dormitory")]
    public static void Build()
    {
        GameObject room = PrefabUtility.LoadPrefabContents(BasePath);
        GameObject recovery = PrefabUtility.LoadPrefabContents(RecoveryPath);
        try
        {
            room.name = "Room312 3";
            // Preserve the 3x2 shell, floor, ceiling and south entrance.
            for (int i = room.transform.childCount - 1; i >= 0; i--)
            {
                string name = room.transform.GetChild(i).name;
                if (name.StartsWith("SM_LabCapsule", StringComparison.Ordinal) ||
                    name.StartsWith("SM_LabBarrels", StringComparison.Ordinal))
                    UnityEngine.Object.DestroyImmediate(room.transform.GetChild(i).gameObject);
            }

            Transform floor = Group(room.transform, "Dormitory floor");
            for (int x = -10; x <= 10; x += 10)
                for (int z = -5; z <= 5; z += 10)
                    FloorPanel(floor, x, z);
            var floorCollision = new GameObject("Continuous floor collision");
            floorCollision.transform.SetParent(floor, false);
            floorCollision.transform.localPosition = new Vector3(0, -0.15f, 0);
            var floorCollider = floorCollision.AddComponent<BoxCollider>();
            floorCollider.size = new Vector3(30, 0.3f, 20);

            Transform sleeping = Group(room.transform, "Sleeping bays");
            GameObject bedSource = Find(recovery.transform, "Cama");
            // Keep the middle aisle and the doorway clear for navigation.
            Bed(bedSource, sleeping, -10.7f, 5.8f, 90);
            Bed(bedSource, sleeping, -10.7f, -5.5f, 90);
            Bed(bedSource, sleeping, 10.5f, 5.8f, -90);
            Bed(bedSource, sleeping, 10.5f, -5.5f, -90);

            Transform storage = Group(room.transform, "Personal lockers and luggage");
            GameObject wardrobeSource = Find(recovery.transform, "wardrobe");
            CopyAt(wardrobeSource, storage, new Vector3(-13.0f, 0, 1.8f), 90);
            CopyAt(wardrobeSource, storage, new Vector3(-13.0f, 0, -2.1f), 90);
            CopyAt(wardrobeSource, storage, new Vector3(12.8f, 0, 1.8f), -90);
            CopyAt(wardrobeSource, storage, new Vector3(12.8f, 0, -2.1f), -90);
            Put(Lab + "Misc/Boxes/SM_Box_1_Sealed_Old.prefab", storage, new Vector3(-7.1f, 0, 8.1f), 16, 0.8f);
            Put(Lab + "Misc/Boxes/SM_Box_2_Open_Old.prefab", storage, new Vector3(7.6f, 0, -8.1f), -24, 0.8f);
            Put(Lab + "Misc/Decorative/SM_Craft_Paper_Bag_1.prefab", storage, new Vector3(-7.2f, 0, -7.8f), 18, 0.55f);

            Transform common = Group(room.transform, "Shared living corner");
            GameObject deskSource = Find(recovery.transform, "SM_des_embedded");
            CopyAt(deskSource, common, new Vector3(-1.9f, 0, 5.8f), 180);
            Put(Lab + "Interior/SM_Chair.prefab", common, new Vector3(-2.0f, 0, 3.5f), 180, 0.75f);
            Put(Lab + "Misc/Decorative/SM_Mug.prefab", common, new Vector3(-2.5f, 1.0f, 5.5f), 20, 0.23f);
            Put(Lab + "Misc/Decorative/SM_Folder_Open.prefab", common, new Vector3(-1.3f, 1.0f, 5.6f), -17, 0.6f);
            Put(Lab + "Misc/Decorative/SM_Paper_Sheets_Stack.prefab", common, new Vector3(-0.7f, 1.0f, 5.4f), 13, 0.5f);
            Put(Lab + "Interior/SM_Chair.prefab", common, new Vector3(-0.1f, 0, 3.5f), 180, 0.75f);
            CopyAt(deskSource, common, new Vector3(-1.4f, 0, -1.2f), 90);
            Put(Lab + "Interior/SM_Chair.prefab", common, new Vector3(-3.7f, 0, -1.2f), 90, 0.75f);
            Put(Lab + "Interior/SM_Chair.prefab", common, new Vector3(0.9f, 0, -1.2f), -90, 0.75f);
            Put(Lab + "Misc/Decorative/SM_Mug.prefab", common, new Vector3(-2.0f, 1.0f, -1.4f), -16, 0.23f);
            Put(Lab + "Misc/Decorative/SM_Mug.prefab", common, new Vector3(-0.8f, 1.0f, -0.9f), 24, 0.23f);
            Put(Lab + "Misc/Decorative/SM_Craft_Paper_Bag_1.prefab", common, new Vector3(-4.6f, 0, 0.9f), 16, 0.55f);
            GameObject boombox = Find(recovery.transform, "boombox");
            CopyAt(boombox, common, new Vector3(2.0f, 0, 7.2f), -12);
            Put(Lab + "Misc/Decorative/SM_Pot.prefab", common, new Vector3(7.8f, 0, 7.9f), 0, 0.5f);
            Put(Lab + "Plants/SM_Plant_1.prefab", common, new Vector3(7.8f, 0.36f, 7.9f), 20, 0.7f);

            Transform traces = Group(room.transform, "Abandoned personal effects");
            Put(Lab + "Misc/Decorative/SM_Folder_01.prefab", traces, new Vector3(-5.0f, 0.02f, -3.4f), 30, 0.45f);
            Put(Lab + "Misc/Decorative/SM_Paper_Sheets.prefab", traces, new Vector3(-4.6f, 0.02f, -3.1f), -38, 0.65f);
            Put(Lab + "Misc/Decorative/SM_Craft_Paper_Bag_2.prefab", traces, new Vector3(7.2f, 0, 2.2f), -34, 0.55f);

            Transform lights = Group(room.transform, "Warm bedside lights");
            LightAt(lights, new Vector3(-8.5f, 3.3f, 0), new Color(1f, 0.72f, 0.43f));
            LightAt(lights, new Vector3(8.5f, 3.3f, 0), new Color(1f, 0.72f, 0.43f));
            LightAt(lights, new Vector3(0, 3.3f, 5), new Color(0.75f, 0.88f, 1f));

            PrefabUtility.SaveAsPrefabAsset(room, RoomPath);
            CreatePreview();
            AssetDatabase.SaveAssets();
            Debug.Log("[Dormitory312Builder] Built Room312 3 and preview scene.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(recovery);
            PrefabUtility.UnloadPrefabContents(room);
        }
    }

    static Transform Group(Transform parent, string name)
    {
        var group = new GameObject(name).transform;
        group.SetParent(parent, false);
        return group;
    }

    static GameObject Find(Transform root, string prefix)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            if (child.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return child.gameObject;
        throw new InvalidOperationException("Missing furnishing: " + prefix);
    }

    static Bounds VisualBounds(GameObject obj)
    {
        Renderer[] renderers = obj.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) throw new InvalidOperationException("No renderer: " + obj.name);
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        return bounds;
    }

    static GameObject CopyAt(GameObject source, Transform parent, Vector3 floorCenter, float yaw)
    {
        GameObject obj = UnityEngine.Object.Instantiate(source, parent);
        obj.name = source.name;
        obj.transform.rotation = Quaternion.AngleAxis(
            yaw - source.transform.eulerAngles.y, Vector3.up) * source.transform.rotation;
        Bounds bounds = VisualBounds(obj);
        obj.transform.position += floorCenter - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        return obj;
    }

    static void Bed(GameObject source, Transform parent, float x, float z, float yaw)
    {
        GameObject obj = CopyAt(source, parent, new Vector3(x, 0, z), yaw);
        obj.name = "Cama dormitory bed";
        // The FBX bounds include hidden geometry below the visible bed frame.
        obj.transform.position -= Vector3.up * 0.85f;
    }

    static GameObject Put(string path, Transform parent, Vector3 floorCenter, float yaw, float width)
    {
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) throw new FileNotFoundException(path);
        GameObject obj = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
        Bounds bounds = VisualBounds(obj);
        obj.transform.localScale *= width / Mathf.Max(bounds.size.x, bounds.size.z, 0.01f);
        obj.transform.rotation = Quaternion.Euler(0, yaw, 0);
        bounds = VisualBounds(obj);
        obj.transform.position += floorCenter - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        return obj;
    }

    static void FloorPanel(Transform parent, float x, float z)
    {
        const string path = Lab + "Constructions/SM_Floor.prefab";
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) throw new FileNotFoundException(path);
        GameObject obj = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
        Bounds bounds = VisualBounds(obj);
        obj.transform.localScale = Vector3.Scale(obj.transform.localScale,
            new Vector3(10f / bounds.size.x, 1, 10f / bounds.size.z));
        bounds = VisualBounds(obj);
        obj.transform.position += new Vector3(x - bounds.center.x, -bounds.max.y, z - bounds.center.z);
        obj.name = "Floor panel " + x + " " + z;
    }

    static void LightAt(Transform parent, Vector3 position, Color color)
    {
        Light light = new GameObject("Bedside light").AddComponent<Light>();
        light.transform.SetParent(parent, false);
        light.transform.localPosition = position;
        light.type = LightType.Point;
        light.color = color;
        light.range = 12;
        light.intensity = 2.2f;
    }

    static void CreatePreview()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        GameObject preview = (GameObject)PrefabUtility.InstantiatePrefab(
            AssetDatabase.LoadAssetAtPath<GameObject>(RoomPath));
        preview.transform.position = Vector3.zero;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.24f, 0.28f, 0.32f);
        var light = new GameObject("Dormitory preview light").AddComponent<Light>();
        light.type = LightType.Point;
        light.range = 35;
        light.intensity = 6;
        light.transform.position = new Vector3(0, 5, 0);
        var camera = new GameObject("Preview camera").AddComponent<Camera>();
        camera.transform.position = new Vector3(4.5f, 1.8f, -7.7f);
        camera.transform.LookAt(new Vector3(-2, 1, 1));
        camera.fieldOfView = 75;
        camera.tag = "MainCamera";
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.025f, 0.035f, 0.045f);
        EditorSceneManager.SaveScene(camera.gameObject.scene, "Assets/1.Scenes/Room312_Dormitory_Preview.unity");
        Directory.CreateDirectory("Artifacts/Room312Dormitory");
        Render(camera, "Entry");
        foreach (Transform child in preview.transform)
            if (child.name.StartsWith("SM_MCeiling", StringComparison.Ordinal)) child.gameObject.SetActive(false);
        camera.orthographic = true;
        camera.orthographicSize = 15.5f;
        camera.transform.position = new Vector3(0, 30, 0);
        camera.transform.LookAt(Vector3.zero);
        Render(camera, "Overview");
    }

    static void Render(Camera camera, string name)
    {
        var target = new RenderTexture(1280, 720, 24);
        camera.targetTexture = target;
        camera.Render();
        RenderTexture.active = target;
        var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        image.Apply();
        File.WriteAllBytes("Artifacts/Room312Dormitory/" + name + ".png", image.EncodeToPNG());
        camera.targetTexture = null;
        RenderTexture.active = null;
        UnityEngine.Object.DestroyImmediate(image);
        UnityEngine.Object.DestroyImmediate(target);
    }
}
