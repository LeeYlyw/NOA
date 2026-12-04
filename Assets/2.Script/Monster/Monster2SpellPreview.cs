using System.Collections;
using UnityEngine;
using UnityEngine.AI;

// Only placed in Monster2_SpellPreview. No gameplay damage or network messages.
public sealed class Monster2SpellPreview : MonoBehaviour
{
    public GameObject monsterPrefab;
    public GameObject chargePrefab;
    public GameObject[] impactPrefabs;

    static readonly Color[] Colors = { new Color(0.17f, 0.5f, 0.65f), new Color(0.44f, 0.27f, 0.57f), new Color(0.65f, 0.24f, 0.09f) };
    static readonly string[] Names = { "1  Cold pulse", "2  Hollow spark", "3  Ember shot" };
    GameObject monster;
    Animator animator;
    Transform hand;
    Transform target;
    int selected;
    float nextShot;
    bool firing;

    void Start()
    {
        BuildStage();
        if (monsterPrefab == null) { Debug.LogError("[Spell Preview] Monster 2 prefab is missing."); enabled = false; return; }
        monster = Instantiate(monsterPrefab, new Vector3(0, 0, -3), Quaternion.identity);
        monster.name = "Monster 2 - preview only";
        foreach (MonsterNetworkSetup component in monster.GetComponentsInChildren<MonsterNetworkSetup>(true)) component.enabled = false;
        foreach (SoundMonsterAI component in monster.GetComponentsInChildren<SoundMonsterAI>(true)) component.enabled = false;
        foreach (RemoteMonster component in monster.GetComponentsInChildren<RemoteMonster>(true)) component.enabled = false;
        foreach (MonsterPresentation component in monster.GetComponentsInChildren<MonsterPresentation>(true)) component.enabled = false;
        foreach (NavMeshAgent component in monster.GetComponentsInChildren<NavMeshAgent>(true)) component.enabled = false;
        animator = monster.GetComponentInChildren<Animator>();
        if (animator != null) animator.applyRootMotion = false;
        foreach (Transform bone in monster.GetComponentsInChildren<Transform>(true))
            if (bone.name.ToLowerInvariant().Contains("righthand") || bone.name.ToLowerInvariant().Contains("right_hand")) { hand = bone; break; }
        nextShot = Time.time + 0.5f;
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Alpha1)) selected = 0;
        if (Input.GetKeyDown(KeyCode.Alpha2)) selected = 1;
        if (Input.GetKeyDown(KeyCode.Alpha3)) selected = 2;
        if (Input.GetKeyDown(KeyCode.Space) && !firing) nextShot = Time.time;
        if (firing || Time.time < nextShot || monster == null) return;
        nextShot = Time.time + 3f;
        StartCoroutine(Fire(selected));
    }

    IEnumerator Fire(int variant)
    {
        firing = true;
        float startedAt = Time.time;
        if (animator != null)
        {
            animator.speed = 1.75f; // Same speed as online monster 2.
            animator.SetBool("isWalk", false);
            animator.SetBool("isAttack", true);
            int state = Animator.StringToHash("Base Layer.MonsterAttack");
            if (animator.HasState(0, state)) animator.Play(state, 0, 0f);
        }
        Vector3 origin = hand != null ? hand.position : monster.transform.position + Vector3.up * 1.5f;
        GameObject charge = SpawnParticle(chargePrefab, origin, 0.65f);
        if (charge != null)
        {
            charge.transform.localScale *= 0.3f;
            if (hand != null) charge.transform.SetParent(hand, true);
        }
        GameObject orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        orb.name = Names[variant] + " projectile";
        Destroy(orb.GetComponent<Collider>());
        float size = variant == 1 ? 0.17f : variant == 2 ? 0.13f : 0.15f;
        orb.transform.localScale = Vector3.zero;
        orb.transform.position = origin;
        if (hand != null) orb.transform.SetParent(hand, true);
        var renderer = orb.GetComponent<Renderer>();
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        Material projectileMaterial = new Material(shader != null ? shader : Shader.Find("Standard"));
        projectileMaterial.color = Colors[variant];
        projectileMaterial.EnableKeyword("_EMISSION");
        projectileMaterial.SetColor("_EmissionColor", Colors[variant] * 1.3f);
        renderer.material = projectileMaterial;
        float chargeTime = 0f;
        while (chargeTime < 0.32f)
        {
            chargeTime += Time.deltaTime;
            orb.transform.localScale = Vector3.one * (size * Mathf.Clamp01(chargeTime / 0.32f));
            if (hand == null) orb.transform.position = monster.transform.position + Vector3.up * 1.5f;
            yield return null;
        }
        if (charge != null) Destroy(charge);
        origin = orb.transform.position;
        orb.transform.SetParent(null, true);
        TrailRenderer trail = orb.AddComponent<TrailRenderer>();
        trail.time = variant == 1 ? 0.12f : 0.18f;
        trail.startWidth = size * 0.7f;
        trail.endWidth = 0;
        trail.material = projectileMaterial;
        trail.startColor = Colors[variant];
        trail.endColor = new Color(Colors[variant].r, Colors[variant].g, Colors[variant].b, 0);
        Vector3 destination = target.position + Vector3.up * 1.15f;
        float travel = variant == 1 ? 0.23f : variant == 2 ? 0.19f : 0.28f;
        float elapsed = 0;
        while (elapsed < travel)
        {
            elapsed += Time.deltaTime;
            orb.transform.position = Vector3.Lerp(origin, destination, Mathf.Clamp01(elapsed / travel));
            yield return null;
        }
        Destroy(orb);
        if (impactPrefabs != null && variant < impactPrefabs.Length)
            SpawnParticle(impactPrefabs[variant], destination, 3f);
        yield return new WaitForSeconds(0.5f);
        if (projectileMaterial != null) Destroy(projectileMaterial);
        // The controller exits MonsterAttack as soon as isAttack is false.
        // Keep it true until the full 2.3 s clip has played at 1.75x speed.
        yield return new WaitForSeconds(Mathf.Max(0f, 2.3f / 1.75f - (Time.time - startedAt) + 0.05f));
        if (animator != null)
        {
            animator.SetBool("isAttack", false);
            animator.speed = 1f;
        }
        firing = false;
    }

    static GameObject SpawnParticle(GameObject prefab, Vector3 position, float lifetime)
    {
        if (prefab == null || prefab.GetComponentInChildren<ParticleSystem>(true) == null) return null;
        GameObject fx = Instantiate(prefab, position, Quaternion.identity);
        foreach (Collider component in fx.GetComponentsInChildren<Collider>(true)) Destroy(component);
        foreach (Rigidbody component in fx.GetComponentsInChildren<Rigidbody>(true)) Destroy(component);
        Destroy(fx, lifetime);
        return fx;
    }

    void BuildStage()
    {
        Camera camera = new GameObject("Preview camera").AddComponent<Camera>();
        camera.transform.position = new Vector3(6, 3.2f, 1.5f);
        camera.transform.LookAt(new Vector3(0, 1.2f, 0));
        camera.fieldOfView = 48f;
        camera.tag = "MainCamera";
        Light light = new GameObject("Preview light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.4f;
        light.transform.rotation = Quaternion.Euler(45, -35, 0);
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "Preview floor";
        floor.transform.localScale = new Vector3(0.9f, 1, 0.9f);
        GameObject dummy = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        dummy.name = "Target dummy (no damage)";
        dummy.transform.position = new Vector3(0, 1, 2);
        target = dummy.transform;
    }

    void OnGUI()
    {
        GUI.Box(new Rect(12, 12, 270, 92), "Monster 2 spell preview");
        GUI.Label(new Rect(24, 38, 250, 24), Names[selected]);
        GUI.Label(new Rect(24, 63, 250, 24), "1/2/3: variant    Space: fire");
    }
}
