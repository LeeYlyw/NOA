using System.Collections.Generic;
using UnityEngine;

// Visual dressing for the existing Room111 prefab. It does not own puzzle state.
public static class MissionRoom111
{
    static readonly Color Cyan = new Color(0.1f, 0.55f, 0.62f);
    static readonly Dictionary<Color, Material> Materials = new Dictionary<Color, Material>();

    public static void Dress(GameObject room, float tileSize)
    {
        Transform root = new GameObject("Room 111 mission markers").transform;
        root.SetParent(room.transform, false);

        // The locked clue is placed at the room centre by MapGenerator.
        Part(root, PrimitiveType.Cylinder, "Clue dais", new Vector3(0f, 0.12f, 0f),
            new Vector3(1.4f, 0.12f, 1.4f), new Color(0.08f, 0.12f, 0.15f));
        Part(root, PrimitiveType.Cylinder, "Clue signal ring", new Vector3(0f, 0.26f, 0f),
            new Vector3(1.05f, 0.015f, 1.05f), Cyan);

        float back = tileSize * 0.37f;
        Part(root, PrimitiveType.Cube, "Mission board", new Vector3(0f, 1.8f, back),
            new Vector3(4.5f, 1.35f, 0.08f), new Color(0.055f, 0.09f, 0.11f));
        for (int i = 0; i < 3; i++)
            Part(root, PrimitiveType.Cube, "Mission stage " + (i + 1),
                new Vector3((i - 1) * 1.25f, 1.8f, back - 0.055f),
                new Vector3(0.82f, 0.55f, 0.035f), i == 2 ? new Color(0.45f, 0.2f, 0.13f) : Cyan);

        GameObject title = new GameObject("Room 111 mission sign");
        title.transform.SetParent(root, false);
        title.transform.localPosition = new Vector3(0f, 2.18f, back - 0.12f);
        title.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        TextMesh label = title.AddComponent<TextMesh>();
        label.text = "111  /  MISSION";
        label.fontSize = 48;
        label.characterSize = 0.055f;
        label.anchor = TextAnchor.MiddleCenter;
        label.alignment = TextAlignment.Center;
        label.color = new Color(0.58f, 0.88f, 0.85f);

        Light light = new GameObject("Mission clue light").AddComponent<Light>();
        light.transform.SetParent(root, false);
        light.transform.localPosition = new Vector3(0f, 2.5f, 0f);
        light.type = LightType.Point;
        light.color = Cyan;
        light.range = 4f;
        light.intensity = 0.65f;
    }

    static void Part(Transform parent, PrimitiveType type, string name, Vector3 position,
                     Vector3 scale, Color color)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        part.name = name;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        Collider collider = part.GetComponent<Collider>();
        collider.enabled = false;
        Object.Destroy(collider);
        Renderer renderer = part.GetComponent<Renderer>();
        if (!Materials.TryGetValue(color, out Material material))
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            material = new Material(shader) { color = color };
            Materials[color] = material;
        }
        renderer.sharedMaterial = material;
    }
}
