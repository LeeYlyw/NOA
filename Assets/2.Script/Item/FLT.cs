using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public class FLT : MonoBehaviour
{
    public GameObject flashlight;
    [Header("Flashlight look")]
    [SerializeField] private float beamRange = 100f;
    [SerializeField] private float beamIntensity = 110f;
    [SerializeField] private float outerAngle = 72f;
    [SerializeField] private float innerAngle = 42f;

    private PlayerController player;
    private Light beam;
    private UniversalAdditionalCameraData cameraData;
    private bool originalPostProcessing;
    private VolumeProfile screenProfile;
    private static Texture2D softCookie;

    void Awake()
    {
        player = GetComponentInParent<PlayerController>();
        if (flashlight == null || flashlight == gameObject)
        {
            foreach (Light light in GetComponentsInChildren<Light>(true))
            {
                if (light.name != "Flashlight") continue;
                flashlight = light.gameObject;
                break;
            }
        }
        if (flashlight == null) return;

        Camera view = player != null ? player.GetComponentInChildren<Camera>(true) : null;
        if (view != null)
        {
            cameraData = view.GetComponent<UniversalAdditionalCameraData>();
            if (cameraData != null) originalPostProcessing = cameraData.renderPostProcessing;
            flashlight.transform.SetParent(view.transform, false);
            flashlight.transform.localPosition = new Vector3(0.18f, -0.14f, 0.24f);
            flashlight.transform.localRotation = Quaternion.Euler(-2f, 4f, 0f);
        }

        beam = flashlight.GetComponent<Light>();
        if (beam == null)
            Debug.LogWarning("[FLT] Assigned flashlight has no Light component: " + flashlight.name, this);
        if (beam != null)
        {
            beam.type = LightType.Spot;
            beam.color = new Color(1f, 0.91f, 0.79f);
            beam.intensity = beamIntensity;
            beam.range = beamRange;
            beam.spotAngle = outerAngle;
            beam.innerSpotAngle = innerAngle;
            // A 100 m spot light spreads its shadow map over the entire corridor,
            // causing jagged bands on the wall panels. Keep the beam without shadows.
            beam.shadows = LightShadows.None;
            beam.cookie = GetSoftCookie();
        }

        GameObject moodObject = new GameObject("Flashlight screen mood");
        moodObject.transform.SetParent(flashlight.transform, false);
        Volume mood = moodObject.AddComponent<Volume>();
        mood.isGlobal = true;
        mood.priority = 30f;
        screenProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        screenProfile.hideFlags = HideFlags.DontSave;
        Vignette vignette = screenProfile.Add<Vignette>(true);
        vignette.color.Override(Color.black);
        vignette.intensity.Override(0.23f);
        vignette.smoothness.Override(0.48f);
        Bloom bloom = screenProfile.Add<Bloom>(true);
        bloom.threshold.Override(0.8f);
        bloom.intensity.Override(0.18f);
        ColorAdjustments color = screenProfile.Add<ColorAdjustments>(true);
        color.saturation.Override(-10f);
        color.contrast.Override(7f);
        mood.sharedProfile = screenProfile;
    }

    void Start()
    {
        if (flashlight != null) flashlight.SetActive(false);
        if (cameraData != null) cameraData.renderPostProcessing = originalPostProcessing;
    }

    void Update()
    {
        if (player != null && !player.isLocalPlayer) return;
        if (beam != null)
        {
            if (!Mathf.Approximately(beam.intensity, beamIntensity)) beam.intensity = beamIntensity;
            if (!Mathf.Approximately(beam.range, beamRange)) beam.range = beamRange;
            if (!Mathf.Approximately(beam.spotAngle, outerAngle)) beam.spotAngle = outerAngle;
            if (!Mathf.Approximately(beam.innerSpotAngle, innerAngle)) beam.innerSpotAngle = innerAngle;
        }
        if (Input.GetKeyDown(KeyCode.U) && flashlight != null)
        {
            bool turnOn = !flashlight.activeSelf;
            flashlight.SetActive(turnOn);
            if (turnOn && beam != null)
                Debug.Log($"[FLT] Active beam: {beam.name}, range={beam.range}, intensity={beam.intensity}, outer={beam.spotAngle}, inner={beam.innerSpotAngle}");
            if (cameraData != null)
                cameraData.renderPostProcessing = turnOn || originalPostProcessing;
        }
    }

    void OnDisable()
    {
        if (cameraData != null) cameraData.renderPostProcessing = originalPostProcessing;
    }

    void OnDestroy()
    {
        if (screenProfile == null) return;
        if (Application.isPlaying) Destroy(screenProfile);
        else DestroyImmediate(screenProfile);
    }

    private static Texture2D GetSoftCookie()
    {
        if (softCookie != null) return softCookie;
        const int size = 128;
        softCookie = new Texture2D(size, size, TextureFormat.RGB24, false, true);
        softCookie.name = "Soft flashlight edge";
        softCookie.wrapMode = TextureWrapMode.Clamp;
        softCookie.filterMode = FilterMode.Bilinear;
        softCookie.hideFlags = HideFlags.HideAndDontSave;
        Color[] pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f - size * 0.5f) / (size * 0.5f);
                float dy = (y + 0.5f - size * 0.5f) / (size * 0.5f);
                float radius = Mathf.Sqrt(dx * dx + dy * dy);
                float fade = Mathf.InverseLerp(0.28f, 1f, radius);
                float brightness = 1f - Mathf.SmoothStep(0f, 1f, fade);
                pixels[y * size + x] = new Color(brightness, brightness, brightness, 1f);
            }
        }
        softCookie.SetPixels(pixels);
        softCookie.Apply(false, true);
        return softCookie;
    }
}
