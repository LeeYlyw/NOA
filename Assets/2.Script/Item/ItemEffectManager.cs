using UnityEngine;
using System.Collections.Generic;
using UnityEngine.AI;

// Visuals are spawned only after an item use is accepted. They never carry
// PotionItem, inventory state, or world pickup colliders.
public class ItemEffectManager : MonoBehaviour
{
    public static ItemEffectManager Instance { get; private set; }

    public GameObject healEffectPrefab;
    public GameObject stealthEffectPrefab;
    public GameObject teleportEffectPrefab;
    public GameObject resurrectionEffectPrefab;

    public static void Ensure()
    {
        if (Instance == null)
            new GameObject("ItemEffectManager").AddComponent<ItemEffectManager>();
        ItemEffectCatalog catalog = Resources.Load<ItemEffectCatalog>("ItemEffectCatalog");
        if (catalog == null) return;
        Instance.healEffectPrefab = catalog.heal;
        Instance.stealthEffectPrefab = catalog.stealth;
        Instance.teleportEffectPrefab = catalog.teleport;
        Instance.resurrectionEffectPrefab = catalog.resurrection;
    }

    void Awake() { Instance = this; }
    void OnDestroy() { if (Instance == this) Instance = null; }

    public void PlayHealEffect(Vector3 position) => Play(healEffectPrefab, position);
    public void PlayStealthEffect(Vector3 position) => Play(stealthEffectPrefab, position);
    public void PlayTeleportEffect(Vector3 position) => Play(teleportEffectPrefab, position);
    public void PlayResurrectionEffect(Vector3 position) => Play(resurrectionEffectPrefab, position);

    public void PlayDecoyEffect(Vector3 position, float seconds, Vector3? throwOrigin = null)
    {
        GameObject signal = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        signal.name = "소리 유인탄 효과";
        signal.transform.position = throwOrigin ?? position + Vector3.up * 0.3f;
        Collider collider = signal.GetComponent<Collider>();
        if (collider != null) Destroy(collider);
        Renderer renderer = signal.GetComponent<Renderer>();
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Unlit/Color");
        if (shader == null && renderer.sharedMaterial != null)
            shader = renderer.sharedMaterial.shader;
        if (shader != null)
        {
            Material material = new Material(shader);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", new Color(0.2f, 0.9f, 1f));
            else material.color = new Color(0.2f, 0.9f, 1f);
            renderer.material = material;
        }
        signal.AddComponent<DecoyEffectVisual>().Initialize(position, seconds, throwOrigin);
    }

    static void Play(GameObject prefab, Vector3 position)
    {
        if (prefab == null) return;
        if (prefab.GetComponentInChildren<PotionItem>(true) != null)
        {
            Debug.LogError("[Item VFX] A pickup prefab cannot be used as an effect.");
            return;
        }
        if (prefab.GetComponentInChildren<ParticleSystem>(true) == null)
        {
            Debug.LogError("[Item VFX] An effect prefab needs a particle system.");
            return;
        }

        GameObject effect = Instantiate(prefab, position, Quaternion.identity);
        foreach (Collider collider in effect.GetComponentsInChildren<Collider>(true))
            Destroy(collider);
        foreach (Rigidbody body in effect.GetComponentsInChildren<Rigidbody>(true))
            Destroy(body);

        float lifetime = 0f;
        foreach (ParticleSystem particle in effect.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule main = particle.main;
            float emissionEnd = main.loop ? 2f : main.duration;
            lifetime = Mathf.Max(lifetime, emissionEnd + main.startLifetime.constantMax);
            if (main.loop) particle.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
        Destroy(effect, Mathf.Clamp(lifetime + 0.4f, 1f, 6f));
    }
}

public class DecoyEffectVisual : MonoBehaviour
{
    static readonly List<DecoyEffectVisual> active = new List<DecoyEffectVisual>();
    Vector3 attractionPosition;
    Vector3 throwOrigin;
    float launchedAt;
    bool flying;
    float expiresAt;

    public void Initialize(Vector3 position, float seconds, Vector3? origin)
    {
        attractionPosition = position;
        throwOrigin = origin ?? position;
        flying = origin.HasValue;
        launchedAt = Time.time;
        expiresAt = Time.time + seconds;
        active.Add(this);
        Destroy(gameObject, seconds);
    }

    public static bool TryGetTarget(NavMeshAgent agent, DoorInteraction[] doors, out Vector3 target)
    {
        target = Vector3.zero;
        float nearest = 18f;
        foreach (DecoyEffectVisual signal in active)
        {
            if (signal == null || Time.time >= signal.expiresAt) continue;
            float distance = Vector3.Distance(agent.transform.position, signal.attractionPosition);
            if (distance >= nearest) continue;
            var path = new NavMeshPath();
            if (!agent.CalculatePath(signal.attractionPosition, path) ||
                path.status != NavMeshPathStatus.PathComplete ||
                CrossesLockedDoor(path, doors)) continue;
            nearest = distance;
            target = signal.attractionPosition;
        }
        return nearest < 18f;
    }

    private static bool CrossesLockedDoor(NavMeshPath path, DoorInteraction[] doors)
    {
        if (doors == null) return false;
        Vector3[] corners = path.corners;
        foreach (DoorInteraction door in doors)
        {
            if (door == null || !door.IsMissionLocked) continue;
            Vector3 anchor = door.GetNetworkAnchor();
            Vector2 position = new Vector2(anchor.x, anchor.z);
            for (int i = 1; i < corners.Length; i++)
            {
                Vector2 from = new Vector2(corners[i - 1].x, corners[i - 1].z);
                Vector2 to = new Vector2(corners[i].x, corners[i].z);
                Vector2 segment = to - from;
                if (segment.sqrMagnitude < 0.001f) continue;
                float t = Mathf.Clamp01(Vector2.Dot(position - from, segment) / segment.sqrMagnitude);
                if ((from + t * segment - position).sqrMagnitude < 2.25f) return true;
            }
        }
        return false;
    }

    void Update()
    {
        if (flying)
        {
            float progress = Mathf.Clamp01((Time.time - launchedAt) / 0.4f);
            transform.position = Vector3.Lerp(throwOrigin, attractionPosition + Vector3.up * 0.3f,
                progress) + Vector3.up * (Mathf.Sin(progress * Mathf.PI) * 1.1f);
            if (progress >= 1f) flying = false;
        }
        float pulse = 0.42f + 0.08f * Mathf.Sin(Time.time * 9f);
        transform.localScale = Vector3.one * pulse;
    }

    void OnDestroy()
    {
        active.Remove(this);
        Renderer renderer = GetComponent<Renderer>();
        if (renderer != null && renderer.material != null) Destroy(renderer.material);
    }
}
