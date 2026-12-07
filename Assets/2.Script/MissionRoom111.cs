using System.Collections.Generic;
using UnityEngine;

// Visual dressing for the existing Room111 prefab. It does not own puzzle state.
public static class MissionRoom111
{
    static readonly Color Steel = new Color(.14f, .18f, .19f);
    static readonly Color Panel = new Color(.29f, .33f, .32f);
    static readonly Color Recess = new Color(.045f, .065f, .07f);
    static readonly Color Paper = new Color(.7f, .68f, .54f);
    static readonly Color Warning = new Color(.34f, .25f, .16f);
    static readonly Color ColdLight = new Color(.19f, .32f, .35f);
    static readonly Dictionary<Color, Material> Materials = new Dictionary<Color, Material>();

    public static void Dress(GameObject room, float tileSize, bool puzzleRoom)
    {
        Transform root = new GameObject(puzzleRoom ? "111 cooperative laboratory dressing" : "111 electrical laboratory dressing").transform;
        root.SetParent(room.transform, false);

        // Shallow industrial fittings match the archive, recovery and botany rooms.
        // They are decorative, so the existing shell, doorway and NavMesh stay intact.
        // Room111's source shell spans roughly -10..10 on each axis (door at +X).
        float edge = tileSize - .24f;
        foreach (float x in new[] { -edge + .6f, edge - .6f })
        {
            Box(root, "Structural rib", new Vector3(x, 1.85f, edge), new Vector3(.13f, 3.7f, .14f), Steel);
            Box(root, "Structural rib", new Vector3(x, 1.85f, -edge), new Vector3(.13f, 3.7f, .14f), Steel);
        }
        foreach (float z in new[] { -edge + .6f, edge - .6f })
            Box(root, "Side structural rib", new Vector3(-edge, 1.85f, z), new Vector3(.14f, 3.7f, .13f), Steel);
        Box(root, "Rear protection band", new Vector3(-edge, .8f, 0), new Vector3(.07f, .24f, tileSize * 2 - .65f), Warning);
        Box(root, "North protection band", new Vector3(0, .8f, edge), new Vector3(tileSize * 2 - .65f, .24f, .07f), Warning);
        Box(root, "South protection band", new Vector3(0, .8f, -edge), new Vector3(tileSize * 2 - .65f, .24f, .07f), Warning);
        Box(root, "Rear skirting", new Vector3(-edge, .16f, 0), new Vector3(.11f, .2f, tileSize * 2 - .65f), Steel);
        Box(root, "North skirting", new Vector3(0, .16f, edge), new Vector3(tileSize * 2 - .65f, .2f, .11f), Steel);
        Box(root, "South skirting", new Vector3(0, .16f, -edge), new Vector3(tileSize * 2 - .65f, .2f, .11f), Steel);

        Pipe(root, new Vector3(-edge + .12f, 3.25f, -edge + .5f), new Vector3(-edge + .12f, 3.25f, edge - .5f), .065f);
        Pipe(root, new Vector3(-edge + .12f, 3.25f, edge - .5f), new Vector3(edge - .7f, 3.25f, edge - .5f), .065f);
        WallPanel(root, new Vector3(-edge + .06f, 1.75f, -2.45f), Quaternion.Euler(0, 90, 0), puzzleRoom);
        WallPanel(root, new Vector3(-2.5f, 1.75f, edge - .06f), Quaternion.Euler(0, 180, 0), false);
        NoticeBoard(root, new Vector3(-2.5f, 2.05f, -edge + .06f), puzzleRoom);

        Box(root, "Ceiling light housing", new Vector3(-1.4f, 3.67f, .2f), new Vector3(2.3f, .12f, .68f), Steel);
        Box(root, "Frosted luminaire", new Vector3(-1.4f, 3.57f, .2f), new Vector3(1.92f, .025f, .42f), Paper);
        Light light = new GameObject("Dim laboratory light").AddComponent<Light>();
        light.transform.SetParent(root, false);
        light.transform.localPosition = new Vector3(-1.4f, 3.42f, .2f);
        light.type = LightType.Point;
        light.color = puzzleRoom ? new Color(.65f, .78f, .76f) : new Color(.78f, .67f, .53f);
        light.range = 6f;
        light.intensity = .55f;

        if (puzzleRoom)
        {
            // Keep the centre clue reachable, without the former glowing pedestal.
            Box(root, "Evidence inspection plate", new Vector3(0, .045f, 0), new Vector3(1.7f, .08f, 1.7f), Steel);
            Box(root, "Evidence inset", new Vector3(0, .092f, 0), new Vector3(1.48f, .015f, 1.48f), Panel);
            Box(root, "Observation strip", new Vector3(-.7f, .103f, 0), new Vector3(.045f, .012f, 1.25f), ColdLight);
        }
    }

    static void WallPanel(Transform root, Vector3 position, Quaternion rotation, bool active)
    {
        Transform mount = new GameObject("Electrical access panel").transform;
        mount.SetParent(root, false);
        mount.localPosition = position;
        mount.localRotation = rotation;
        Box(mount, "Worn enclosure", Vector3.zero, new Vector3(1.25f, 1.35f, .12f), Steel);
        Box(mount, "Access door", new Vector3(0, 0, -.075f), new Vector3(1.06f, 1.12f, .025f), Panel);
        Box(mount, "Handle", new Vector3(.4f, 0, -.11f), new Vector3(.055f, .22f, .035f), Recess);
        for (int i = 0; i < 3; i++)
            Box(mount, "Status aperture", new Vector3(-.34f + i * .25f, .36f, -.105f),
                new Vector3(.13f, .085f, .012f), i == 2 && active ? ColdLight : Warning);
    }

    static void NoticeBoard(Transform root, Vector3 position, bool puzzleRoom)
    {
        Transform mount = new GameObject("Abandoned laboratory records").transform;
        mount.SetParent(root, false);
        mount.localPosition = position;
        Box(mount, "Frame", Vector3.zero, new Vector3(2.35f, 1.2f, .09f), Steel);
        Box(mount, "Board", new Vector3(0, 0, -.06f), new Vector3(2.18f, 1.02f, .018f), Recess);
        for (int i = 0; i < 4; i++)
        {
            float x = -.73f + (i % 2) * .86f;
            float y = .23f - (i / 2) * .48f;
            Box(mount, "Pinned record", new Vector3(x, y, -.079f), new Vector3(.63f, .36f, .01f), Paper);
            for (int line = 0; line < 3; line++)
                Box(mount, "Printed line", new Vector3(x, y + .09f - line * .075f, -.087f),
                    new Vector3(.46f - line * .07f, .012f, .003f), Panel);
        }
        Box(mount, "Department label", new Vector3(0, -.46f, -.08f), new Vector3(1.75f, .07f, .012f),
            puzzleRoom ? ColdLight : Warning);
    }

    static void Pipe(Transform parent, Vector3 from, Vector3 to, float radius)
    {
        GameObject pipe = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        pipe.name = "Service conduit";
        pipe.transform.SetParent(parent, false);
        pipe.transform.localPosition = (from + to) * .5f;
        pipe.transform.localRotation = Quaternion.FromToRotation(Vector3.up, (to - from).normalized);
        pipe.transform.localScale = new Vector3(radius * 2, Vector3.Distance(from, to) * .5f, radius * 2);
        pipe.GetComponent<Renderer>().sharedMaterial = Material(Steel);
        Object.Destroy(pipe.GetComponent<Collider>());
    }

    static void Box(Transform parent, string name, Vector3 position, Vector3 scale, Color color)
    {
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.name = name;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        Collider collider = part.GetComponent<Collider>();
        collider.enabled = false;
        Object.Destroy(collider);
        part.GetComponent<Renderer>().sharedMaterial = Material(color);
    }

    static Material Material(Color color)
    {
        if (!Materials.TryGetValue(color, out Material material))
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            material = new Material(shader) { color = color };
            material.SetFloat("_Metallic", .25f);
            material.SetFloat("_Smoothness", .18f);
            Materials[color] = material;
        }
        return material;
    }
}
