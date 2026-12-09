using UnityEngine;

[CreateAssetMenu(menuName = "NOA/Gameplay Item Visuals")]
public class GameplayItemVisuals : ScriptableObject
{
    public GameObject heal;
    public GameObject stealth;
    public GameObject teleport;
    public GameObject resurrection;
    public GameObject flashlight;
    public GameObject fuse;
    public GameObject breaker;

    static GameplayItemVisuals instance;
    public static GameplayItemVisuals Instance => instance != null ? instance :
        instance = Resources.Load<GameplayItemVisuals>("GameplayItemVisuals");

    public GameObject ForItem(ItemData.ItemType type)
    {
        switch (type)
        {
            case ItemData.ItemType.Heal: return heal;
            case ItemData.ItemType.Stealth: return stealth;
            case ItemData.ItemType.Teleport: return teleport;
            case ItemData.ItemType.Resurrection: return resurrection;
            case ItemData.ItemType.Flashlight: return flashlight;
            default: return null;
        }
    }
}

public static class GameplayItemVisualBuilder
{
    public static GameObject Attach(GameObject prefab, Transform parent, float longestSide)
    {
        if (prefab == null) return null;
        GameObject visual = Object.Instantiate(prefab, parent);
        visual.name = "Item visual";
        foreach (Collider collider in visual.GetComponentsInChildren<Collider>(true))
            Object.Destroy(collider);
        foreach (Rigidbody body in visual.GetComponentsInChildren<Rigidbody>(true))
            Object.Destroy(body);
        foreach (MonoBehaviour behaviour in visual.GetComponentsInChildren<MonoBehaviour>(true))
            behaviour.enabled = false;

        Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return visual;
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        float size = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
        if (size > 0.001f) visual.transform.localScale *= longestSide / size;
        bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        visual.transform.position += parent.position - bounds.center;

        // The imported pack uses legacy materials. Give its models URP materials
        // without modifying the package files or affecting other imported props.
        Shader urp = Shader.Find("Universal Render Pipeline/Lit");
        if (urp != null)
            foreach (Renderer renderer in renderers)
            {
                Material[] source = renderer.sharedMaterials;
                Material[] converted = new Material[source.Length];
                for (int i = 0; i < source.Length; i++)
                {
                    if (source[i] != null && source[i].shader == urp)
                    {
                        converted[i] = source[i];
                        continue;
                    }
                    Material material = new Material(urp);
                    if (source[i] != null)
                    {
                        if (source[i].HasProperty("_Color"))
                            material.SetColor("_BaseColor", source[i].color);
                        if (source[i].mainTexture != null)
                            material.SetTexture("_BaseMap", source[i].mainTexture);
                    }
                    converted[i] = material;
                }
                renderer.materials = converted;
            }
        return visual;
    }
}

// Keeps pickup surfaces visible in low light without adding realtime lights.
public static class InteractionGlow
{
    public static void AddPickupRing(Transform parent, Renderer[] modelRenderers, Color color)
    {
        if (modelRenderers == null || modelRenderers.Length == 0) return;
        Bounds bounds = modelRenderers[0].bounds;
        for (int i = 1; i < modelRenderers.Length; i++)
            if (modelRenderers[i] != null) bounds.Encapsulate(modelRenderers[i].bounds);

        GameObject marker = new GameObject("Pickup edge marker");
        marker.transform.SetParent(parent, false);
        LineRenderer ring = marker.AddComponent<LineRenderer>();
        ring.useWorldSpace = false;
        ring.loop = true;
        ring.positionCount = 32;
        ring.widthMultiplier = 0.045f;
        ring.numCornerVertices = 2;
        ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ring.receiveShadows = false;
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Unlit/Color");
        if (shader == null && modelRenderers[0].sharedMaterial != null)
            shader = modelRenderers[0].sharedMaterial.shader;
        if (shader == null) return;
        Material material = new Material(shader);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        else material.color = color;
        ring.material = material;
        float radius = Mathf.Clamp(Mathf.Max(bounds.extents.x, bounds.extents.z) + 0.055f, 0.22f, 0.44f);
        for (int i = 0; i < ring.positionCount; i++)
        {
            float angle = i * Mathf.PI * 2f / ring.positionCount;
            Vector3 worldPoint = bounds.center + new Vector3(Mathf.Cos(angle) * radius,
                bounds.min.y + 0.035f - bounds.center.y, Mathf.Sin(angle) * radius);
            ring.SetPosition(i, parent.InverseTransformPoint(worldPoint));
        }
    }

    public static void AddObjectMarker(Transform target, Color color, Vector3 doorOutward = default)
    {
        if (target == null || target.Find("Interaction marker") != null) return;
        Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);
        Bounds bounds = new Bounds();
        bool found = false;
        foreach (Renderer renderer in renderers)
        {
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                renderer is LineRenderer) continue;
            if (!found) { bounds = renderer.bounds; found = true; }
            else bounds.Encapsulate(renderer.bounds);
        }
        if (!found) return;
        GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        marker.name = "Interaction marker";
        marker.transform.SetParent(target, false);
        Vector3 position = new Vector3(bounds.center.x, bounds.max.y + 0.12f, bounds.center.z);
        if (doorOutward.sqrMagnitude > 0.5f)
        {
            position.y = bounds.min.y + 1.5f;
            if (Mathf.Abs(doorOutward.x) > Mathf.Abs(doorOutward.z))
                position.x = doorOutward.x > 0f ? bounds.max.x + 0.08f : bounds.min.x - 0.08f;
            else position.z = doorOutward.z > 0f ? bounds.max.z + 0.08f : bounds.min.z - 0.08f;
        }
        marker.transform.position = position;
        // The target may be a heavily scaled imported prop. Keep the marker
        // 15 cm in world space instead of inheriting that scale.
        Vector3 parentScale = target.lossyScale;
        marker.transform.localScale = new Vector3(
            0.15f / Mathf.Max(0.0001f, Mathf.Abs(parentScale.x)),
            0.15f / Mathf.Max(0.0001f, Mathf.Abs(parentScale.y)),
            0.15f / Mathf.Max(0.0001f, Mathf.Abs(parentScale.z)));
        Object.Destroy(marker.GetComponent<Collider>());
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Unlit/Color");
        Renderer markerRenderer = marker.GetComponent<Renderer>();
        if (shader == null && markerRenderer.sharedMaterial != null)
            shader = markerRenderer.sharedMaterial.shader;
        Material material = shader != null ? new Material(shader) : markerRenderer.material;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        else material.color = color;
        markerRenderer.material = material;
    }

    public static void Apply(Renderer[] renderers, Color tint, float strength)
    {
        foreach (Renderer renderer in renderers)
        {
            if (renderer == null) continue;
            foreach (Material material in renderer.materials)
            {
                if (material == null || !material.HasProperty("_EmissionColor")) continue;
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", tint * strength);
            }
        }
    }
}
