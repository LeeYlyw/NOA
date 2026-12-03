using UnityEngine;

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
