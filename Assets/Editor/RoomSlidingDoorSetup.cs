using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class RoomSlidingDoorSetup
{
    private static readonly string[] RoomPaths =
    {
        "Assets/5. Prefab/Room/Room212.prefab",
        "Assets/5. Prefab/Room/Room212 2.prefab",
        "Assets/5. Prefab/Room/Room312 2.prefab",
        "Assets/5. Prefab/Room/Room312 3.prefab",
        "Assets/5. Prefab/Room/Room313 1.prefab",
        "Assets/5. Prefab/Room/Room313 2.prefab"
    };

    private const string MaterialPath = "Assets/5. Prefab/Room/Materials/RoomDoor_MutedSteel.mat";
    private const string BodyMaterialGuid = "626b4888687a9bb468e133cdfd9e4d85";
    private const string DefaultMaterialGuid = "58c78d418802ada4a9bee0662c9d825e";

    [MenuItem("NOA/Configure Room Sliding Doors")]
    public static void Configure()
    {
        Material doorMaterial = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        Material sourceBody = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(BodyMaterialGuid));
        Material sourceDefault = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(DefaultMaterialGuid));
        AudioClip openClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Map/design/door/Door_Open_Tuk.wav");
        AudioClip closeClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Map/design/door/Door_Close_Teok.wav");
        if (sourceBody == null || sourceDefault == null)
            throw new InvalidOperationException("Door source materials are missing");
        int configured = 0;
        foreach (string path in RoomPaths)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Transform left = Find(root.transform, "SM_Door_Left");
                Transform right = Find(root.transform, "SM_Door_Right");
                if (left == null || right == null)
                    throw new InvalidOperationException($"Missing paired leaves in {path}");

                Renderer leftRenderer = left.GetComponentInChildren<Renderer>(true);
                Renderer rightRenderer = right.GetComponentInChildren<Renderer>(true);
                if (leftRenderer == null || rightRenderer == null)
                    throw new InvalidOperationException($"Missing door renderer in {path}");

                if (doorMaterial == null)
                {
                    doorMaterial = new Material(sourceBody);
                    doorMaterial.name = "RoomDoor_MutedSteel";
                    AssetDatabase.CreateAsset(doorMaterial, MaterialPath);
                }
                if (!sourceBody.HasProperty("_Color") || !doorMaterial.HasProperty("_Color"))
                    throw new InvalidOperationException("Door body shader has no tint color");
                Color originalColor = sourceBody.GetColor("_Color");
                doorMaterial.SetColor("_Color", Color.Lerp(originalColor,
                    new Color(0.25f, 0.34f, 0.38f, originalColor.a), 0.4f));
                EditorUtility.SetDirty(doorMaterial);

                Material[] rightSlots = rightRenderer.sharedMaterials;
                Material[] leftSlots = leftRenderer.sharedMaterials;
                if (leftSlots.Length != 1 || rightSlots.Length != 3)
                    throw new InvalidOperationException($"Unexpected door material slots in {path}");
                leftSlots[0] = doorMaterial;
                rightSlots[0] = sourceDefault;
                rightSlots[1] = doorMaterial;
                leftRenderer.sharedMaterials = leftSlots;
                rightRenderer.sharedMaterials = rightSlots;
                EnsureCollider(left, leftRenderer);
                EnsureCollider(right, rightRenderer);

                Transform controller = Find(root.transform, "Room Sliding Door");
                if (controller == null)
                {
                    GameObject go = new GameObject("Room Sliding Door");
                    go.transform.SetParent(root.transform, false);
                    controller = go.transform;
                }
                Vector3 center = (leftRenderer.bounds.center + rightRenderer.bounds.center) * 0.5f;
                center.y = Mathf.Min(leftRenderer.bounds.min.y, rightRenderer.bounds.min.y) + 1.2f;
                controller.position = center;
                SphereCollider trigger = controller.GetComponent<SphereCollider>();
                if (trigger == null) trigger = controller.gameObject.AddComponent<SphereCollider>();
                trigger.isTrigger = true;
                trigger.radius = 2.4f;

                DoorInteraction door = controller.GetComponent<DoorInteraction>();
                if (door == null) door = controller.gameObject.AddComponent<DoorInteraction>();
                door.doorHinge = left;
                door.rightLeaf = right;
                door.useSlidingDoor = true;
                door.rotateSpeed = 1.6f;
                Vector3 axis = (rightRenderer.bounds.center - leftRenderer.bounds.center).normalized;
                float leftWidth = Mathf.Abs(axis.x) * leftRenderer.bounds.size.x +
                                  Mathf.Abs(axis.z) * leftRenderer.bounds.size.z;
                float rightWidth = Mathf.Abs(axis.x) * rightRenderer.bounds.size.x +
                                   Mathf.Abs(axis.z) * rightRenderer.bounds.size.z;
                float closedGap = Vector3.Distance(leftRenderer.bounds.center, rightRenderer.bounds.center) -
                                  (leftWidth + rightWidth) * 0.5f;
                door.slideDistance = Mathf.Max(0.8f, (1.8f - closedGap) * 0.5f + 0.15f);
                door.openSound = openClip;
                door.closeSound = closeClip;
                EditorUtility.SetDirty(door);

                PrefabUtility.SaveAsPrefabAsset(root, path);
                Debug.Log($"[RoomSlidingDoor] {path}: distance={door.slideDistance:F2}m, " +
                    $"left materials={leftRenderer.sharedMaterials.Length}, right materials={rightRenderer.sharedMaterials.Length}");
                configured++;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        ConfigureSingleLeafRoom();
        AssetDatabase.SaveAssets();
        Debug.Log($"[RoomSlidingDoor] Configured {configured + 1} room prefabs. Escape door prefab was not modified.");
    }

    private static void ConfigureSingleLeafRoom()
    {
        const string path = "Assets/5. Prefab/Room/Room111.prefab";
        const string materialPath = "Assets/5. Prefab/Room/Materials/Room111Door_MutedSteel.mat";
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            DoorInteraction door = root.GetComponentInChildren<DoorInteraction>(true);
            if (door == null || door.doorHinge == null)
                throw new InvalidOperationException("Room111 is missing its door interaction or leaf");
            Renderer renderer = door.doorHinge.GetComponentInChildren<Renderer>(true);
            if (renderer == null) throw new InvalidOperationException("Room111 door renderer is missing");
            Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                material = new Material(renderer.sharedMaterial);
                material.name = "Room111Door_MutedSteel";
                if (material.HasProperty("_BaseColor"))
                {
                    Color original = material.GetColor("_BaseColor");
                    material.SetColor("_BaseColor",
                        Color.Lerp(original, new Color(0.25f, 0.34f, 0.38f, original.a), 0.4f));
                }
                AssetDatabase.CreateAsset(material, materialPath);
            }
            Material[] slots = renderer.sharedMaterials;
            slots[0] = material;
            renderer.sharedMaterials = slots;
            EnsureCollider(door.doorHinge, renderer);
            door.useSlidingDoor = true;
            door.rightLeaf = null;
            door.rotateSpeed = 1.6f;
            door.slideDistance = Mathf.Max(renderer.bounds.size.x, renderer.bounds.size.z) + 0.1f;
            EditorUtility.SetDirty(door);
            PrefabUtility.SaveAsPrefabAsset(root, path);
            Debug.Log($"[RoomSlidingDoor] {path}: distance={door.slideDistance:F2}m");
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    private static Transform Find(Transform root, string name)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            if (child.name == name) return child;
        return null;
    }

    private static void EnsureCollider(Transform leaf, Renderer renderer)
    {
        if (leaf.GetComponentInChildren<Collider>(true) != null) return;
        Bounds bounds = renderer.bounds;
        Vector3 min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Vector3 max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        for (int x = 0; x < 2; x++)
        for (int y = 0; y < 2; y++)
        for (int z = 0; z < 2; z++)
        {
            Vector3 corner = new Vector3(x == 0 ? bounds.min.x : bounds.max.x,
                y == 0 ? bounds.min.y : bounds.max.y, z == 0 ? bounds.min.z : bounds.max.z);
            Vector3 local = leaf.InverseTransformPoint(corner);
            min = Vector3.Min(min, local);
            max = Vector3.Max(max, local);
        }
        BoxCollider collider = leaf.gameObject.AddComponent<BoxCollider>();
        collider.center = (min + max) * 0.5f;
        collider.size = max - min;
    }
}
