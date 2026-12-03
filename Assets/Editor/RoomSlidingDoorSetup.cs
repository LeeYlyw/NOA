using System;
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

    [MenuItem("NOA/Configure Room Sliding Doors")]
    public static void Configure()
    {
        AudioClip openClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Map/design/door/Door_Open_Tuk.wav");
        AudioClip closeClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Map/design/door/Door_Close_Teok.wav");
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
                door.slideDistance = 2f * Mathf.Max(0.8f, (1.8f - closedGap) * 0.5f + 0.15f);
                door.openSound = openClip;
                door.closeSound = closeClip;
                EditorUtility.SetDirty(door);

                PrefabUtility.SaveAsPrefabAsset(root, path);
                Debug.Log($"[RoomSlidingDoor] {path}: distance={door.slideDistance:F2}m");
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
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            DoorInteraction door = root.GetComponentInChildren<DoorInteraction>(true);
            if (door == null || door.doorHinge == null)
                throw new InvalidOperationException("Room111 is missing its door interaction or leaf");
            Renderer renderer = door.doorHinge.GetComponentInChildren<Renderer>(true);
            if (renderer == null) throw new InvalidOperationException("Room111 door renderer is missing");
            EnsureCollider(door.doorHinge, renderer);
            door.useSlidingDoor = true;
            door.rightLeaf = null;
            door.rotateSpeed = 1.6f;
            door.slideDistance = 2f * (Mathf.Max(renderer.bounds.size.x, renderer.bounds.size.z) + 0.1f);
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
