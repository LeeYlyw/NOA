using System.IO;
using UnityEditor;
using UnityEngine;

// Wall fittings stay shallow and use the room's existing solid perimeter.
public static class RoomWallDressing
{
    const string Folder = "Assets/5. Prefab/Room/WallDetails";
    static Material trim, panel, accent, inset, paper;

    public static void BuildAll()
    {
        IncidentRoomBuilder.Build();
        RecoveryRoomBuilder.Build();
        BotanyRoomBuilder.Build();
        Debug.Log("[WallDetails] Rebuilt all three decorated rooms and their previews.");
    }

    public static void Add(Transform room, string style, float halfDepth)
    {
        Directory.CreateDirectory(Folder);
        AssetDatabase.Refresh();
        trim = Material("Worn steel", new Color(.14f, .18f, .19f), .55f);
        panel = Material("Wall access panels", new Color(.29f, .33f, .32f), .2f);
        inset = Material("Vent interiors", new Color(.045f, .065f, .07f), .1f);
        paper = Material("Aged notice paper", new Color(.7f, .68f, .54f), 0);
        accent = Material(style + " wall stripe", style == "Botany" ? new Color(.20f, .32f, .22f) :
            style == "Recovery" ? new Color(.19f, .32f, .35f) : new Color(.34f, .25f, .16f), .1f);
        var group = new GameObject("Wall fittings - " + style).transform;
        group.SetParent(room, false);
        float north = halfDepth - .18f;
        float south = -halfDepth + .18f;

        // Narrow ribs and a low service band divide the long concrete surfaces.
        for (int i = 0; i < 4; i++)
        {
            float x = -8 + i * 5;
            Box(group, "North structural rib", new Vector3(x, 2, north), new Vector3(.16f, 4, .16f), trim);
            if (x < 3 || x > 7)
                Box(group, "South structural rib", new Vector3(x, 2, south), new Vector3(.16f, 4, .16f), trim);
        }
        foreach (float x in new[] { -9.81f, 9.81f })
        {
            Box(group, "Lower protection band", new Vector3(x, .85f, 0), new Vector3(.08f, .32f, halfDepth * 2 - .5f), accent);
            Box(group, "Skirting", new Vector3(x, .17f, 0), new Vector3(.13f, .22f, halfDepth * 2 - .5f), trim);
            foreach (float z in new[] { -halfDepth * .55f, halfDepth * .5f })
                Box(group, "Side structural rib", new Vector3(x, 2, z), new Vector3(.16f, 4, .16f), trim);
        }
        Box(group, "North protection band", new Vector3(0, .85f, north), new Vector3(19.7f, .32f, .08f), accent);
        Box(group, "North skirting", new Vector3(0, .17f, north), new Vector3(19.7f, .22f, .13f), trim);
        Box(group, "South protection band left", new Vector3(-3.2f, .85f, south), new Vector3(13.3f, .32f, .08f), accent);
        Box(group, "South protection band right", new Vector3(8.2f, .85f, south), new Vector3(3.3f, .32f, .08f), accent);

        // A high service trunk connects the side equipment to the rear wall.
        Pipe(group, new Vector3(9.63f, 3.3f, -halfDepth + .6f), new Vector3(9.63f, 3.3f, halfDepth - .5f), .09f);
        Pipe(group, new Vector3(9.63f, 3.3f, halfDepth - .5f), new Vector3(-4, 3.3f, halfDepth - .5f), .09f);
        Pipe(group, new Vector3(9.63f, 3.3f, halfDepth * .55f), new Vector3(9.63f, .65f, halfDepth * .55f), .07f);
        for (int i = 0; i < 5; i++)
            Box(group, "Pipe fixing", new Vector3(9.68f, 3.3f, -halfDepth + 1.3f + i * (halfDepth * 2 - 2.6f) / 4), new Vector3(.15f, .26f, .11f), panel);

        Vent(group, new Vector3(5.2f, 2.65f, north - .03f), 0, new Vector2(2.4f, .8f));
        Vent(group, new Vector3(-9.7f, 2.75f, halfDepth * .2f), -90, new Vector2(1.7f, .65f));
        AccessPanel(group, new Vector3(9.7f, 1.8f, halfDepth * .55f), 90);

        if (style == "Archive")
        {
            NoticeBoard(group, new Vector3(-4.8f, 2.25f, north - .04f), 0, 6);
            AccessPanel(group, new Vector3(-9.7f, 1.9f, -6.2f), -90);
            NoticeBoard(group, new Vector3(-3.1f, 1.9f, south + .03f), 180, 3);
        }
        else if (style == "Recovery")
        {
            // Bedside service panels and an observation board distinguish this room.
            foreach (float x in new[] { -7.2f, -4.8f })
            {
                var station = Mount(group, "Bedside service panel", new Vector3(x, 1.8f, north - .04f), 0);
                Box(station, "Service backplate", Vector3.zero, new Vector3(1.6f, .6f, .08f), panel);
                for (int i = 0; i < 3; i++)
                    Box(station, "Service outlet", new Vector3(-.45f + i * .42f, 0, -.08f), new Vector3(.16f, .19f, .05f), inset);
                Box(station, "Identification strip", new Vector3(0, .2f, -.07f), new Vector3(1.3f, .055f, .02f), accent);
            }
            NoticeBoard(group, new Vector3(-9.7f, 2.2f, 0), -90, 4);
            NoticeBoard(group, new Vector3(-3.2f, 2, south + .03f), 180, 3);
        }
        else
        {
            // Two supply lines lead into the irrigation control manifold.
            Pipe(group, new Vector3(9.55f, 2.5f, -3), new Vector3(9.55f, 2.5f, 8.7f), .055f);
            Pipe(group, new Vector3(9.55f, 2.22f, -3), new Vector3(9.55f, 2.22f, 8.7f), .055f);
            NoticeBoard(group, new Vector3(-5.8f, 2.2f, north - .04f), 0, 5);
            NoticeBoard(group, new Vector3(-9.7f, 2, -6.3f), -90, 3);
            var manifold = Mount(group, "Irrigation manifold", new Vector3(9.6f, 1.65f, -.8f), 90);
            Box(manifold, "Control panel", Vector3.zero, new Vector3(2, .8f, .12f), panel);
            for (int i = 0; i < 3; i++)
            {
                Box(manifold, "Valve housing", new Vector3(-.6f + i * .6f, 0, -.12f), new Vector3(.26f, .26f, .12f), trim);
                Box(manifold, "Valve lever", new Vector3(-.6f + i * .6f, 0, -.22f), new Vector3(.35f, .06f, .06f), accent);
            }
        }
        AssetDatabase.SaveAssets();
    }

    static Material Material(string name, Color color, float metallic)
    {
        string path = Folder + "/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Metallic", metallic);
        material.SetFloat("_Smoothness", .2f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Transform Mount(Transform parent, string name, Vector3 position, float yaw)
    {
        var transform = new GameObject(name).transform;
        transform.SetParent(parent, false);
        transform.localPosition = position;
        transform.localRotation = Quaternion.Euler(0, yaw, 0);
        return transform;
    }

    static void Box(Transform parent, string name, Vector3 center, Vector3 size, Material material)
    {
        var obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
        obj.name = name;
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = center;
        obj.transform.localScale = size;
        obj.GetComponent<Renderer>().sharedMaterial = material;
        UnityEngine.Object.DestroyImmediate(obj.GetComponent<Collider>());
    }

    static void Pipe(Transform parent, Vector3 from, Vector3 to, float radius)
    {
        var obj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        obj.name = "Service pipe";
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = (from + to) * .5f;
        obj.transform.localRotation = Quaternion.FromToRotation(Vector3.up, (to - from).normalized);
        obj.transform.localScale = new Vector3(radius * 2, Vector3.Distance(from, to) * .5f, radius * 2);
        obj.GetComponent<Renderer>().sharedMaterial = trim;
        UnityEngine.Object.DestroyImmediate(obj.GetComponent<Collider>());
    }

    static void Vent(Transform parent, Vector3 position, float yaw, Vector2 size)
    {
        var mount = Mount(parent, "Vent grille", position, yaw);
        Box(mount, "Frame", Vector3.zero, new Vector3(size.x, size.y, .14f), panel);
        Box(mount, "Recess", new Vector3(0, 0, -.08f), new Vector3(size.x - .15f, size.y - .15f, .025f), inset);
        for (int i = 0; i < 5; i++)
            Box(mount, "Vent slat", new Vector3(0, -size.y * .32f + i * size.y * .16f, -.11f), new Vector3(size.x - .22f, .045f, .07f), trim);
    }

    static void AccessPanel(Transform parent, Vector3 position, float yaw)
    {
        var mount = Mount(parent, "Electrical access", position, yaw);
        Box(mount, "Enclosure", Vector3.zero, new Vector3(1.1f, 1.4f, .18f), trim);
        Box(mount, "Door", new Vector3(0, 0, -.11f), new Vector3(.93f, 1.23f, .05f), panel);
        Box(mount, "Handle", new Vector3(.3f, 0, -.17f), new Vector3(.07f, .28f, .06f), inset);
        Box(mount, "Warning stripe", new Vector3(0, .4f, -.15f), new Vector3(.65f, .12f, .025f), accent);
    }

    static void NoticeBoard(Transform parent, Vector3 position, float yaw, int pages)
    {
        var mount = Mount(parent, "Station records board", position, yaw);
        Box(mount, "Frame", Vector3.zero, new Vector3(2.4f, 1.25f, .1f), trim);
        Box(mount, "Board", new Vector3(0, 0, -.07f), new Vector3(2.2f, 1.07f, .025f), inset);
        for (int i = 0; i < pages; i++)
        {
            var page = Mount(mount, "Pinned record", new Vector3(-.82f + i % 4 * .53f, .22f - i / 4 * .5f, -.095f), 0);
            page.localRotation = Quaternion.Euler(0, 0, i % 2 == 0 ? -5 : 7);
            Box(page, "Paper", Vector3.zero, new Vector3(.38f, .43f, .012f), paper);
            for (int line = 0; line < 4; line++)
                Box(page, "Printed record", new Vector3(-.015f, .11f - line * .065f, -.009f), new Vector3(.25f - line % 2 * .05f, .014f, .003f), panel);
        }
    }
}
