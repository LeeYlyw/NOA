using System.Collections;
using UnityEngine;

// Client-side picture only. The server alone decides if the spell hits.
public sealed class MonsterSpellVisual : MonoBehaviour
{
    static readonly Color SpellColor = new Color(0.17f, 0.5f, 0.65f);
    Transform hand;
    Coroutine activeShot;

    void Awake()
    {
        foreach (Transform bone in GetComponentsInChildren<Transform>(true))
            if (bone.name.Contains("RightHand") || bone.name.Contains("Right_Hand"))
            { hand = bone; break; }
    }

    public void Fire(Vector3 target, float elapsed)
    {
        if (activeShot != null) return;
        activeShot = StartCoroutine(ShowSpell(target, Mathf.Clamp(elapsed, 0f, 0.55f)));
    }

    IEnumerator ShowSpell(Vector3 target, float elapsed)
    {
        GameObject orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        orb.name = "Monster spell visual";
        Destroy(orb.GetComponent<Collider>());
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        Material material = new Material(shader);
        material.color = SpellColor;
        material.EnableKeyword("_EMISSION");
        material.SetColor("_EmissionColor", SpellColor * 1.3f);
        orb.GetComponent<Renderer>().material = material;
        orb.transform.localScale = Vector3.one * (0.17f * Mathf.Clamp01(elapsed / 0.32f));
        orb.transform.position = hand != null ? hand.position : transform.position + Vector3.up * 1.5f;
        if (hand != null) orb.transform.SetParent(hand, true);
        while (elapsed < 0.32f)
        {
            elapsed += Time.deltaTime;
            orb.transform.localScale = Vector3.one * (0.17f * Mathf.Clamp01(elapsed / 0.32f));
            if (hand == null) orb.transform.position = transform.position + Vector3.up * 1.5f;
            yield return null;
        }
        Vector3 start = orb.transform.position;
        orb.transform.SetParent(null, true);
        TrailRenderer trail = orb.AddComponent<TrailRenderer>();
        trail.time = 0.12f;
        trail.startWidth = 0.12f;
        trail.endWidth = 0f;
        trail.material = material;
        trail.startColor = SpellColor;
        trail.endColor = new Color(SpellColor.r, SpellColor.g, SpellColor.b, 0f);
        Vector3 end = target + Vector3.up * 1.15f;
        elapsed = Mathf.Max(0f, elapsed - 0.32f);
        while (elapsed < 0.23f)
        {
            elapsed += Time.deltaTime;
            orb.transform.position = Vector3.Lerp(start, end, Mathf.Clamp01(elapsed / 0.23f));
            yield return null;
        }
        Destroy(orb);
        yield return new WaitForSeconds(0.2f);
        Destroy(material);
        activeShot = null;
    }

    public static void ShowConfirmedHit(Vector3 position)
    {
        ItemEffectCatalog catalog = Resources.Load<ItemEffectCatalog>("ItemEffectCatalog");
        if (catalog != null && catalog.heal != null)
        {
            GameObject impact = Instantiate(catalog.heal, position + Vector3.up * 1.15f, Quaternion.identity);
            impact.transform.localScale *= 0.4f;
            foreach (Collider collider in impact.GetComponentsInChildren<Collider>(true)) Destroy(collider);
            foreach (Rigidbody body in impact.GetComponentsInChildren<Rigidbody>(true)) Destroy(body);
            Destroy(impact, 3f);
        }
    }
}
