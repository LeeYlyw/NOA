using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Local visual aid for inspecting the generated map in offline play.</summary>
public sealed class OfflineTestLighting : MonoBehaviour
{
    AmbientMode originalMode;
    Color originalAmbient;
    float originalIntensity;
    bool bright;
    public bool IsActive => bright;

    void Awake()
    {
        originalMode = RenderSettings.ambientMode;
        originalAmbient = RenderSettings.ambientLight;
        originalIntensity = RenderSettings.ambientIntensity;
    }

    void Update()
    {
        NetworkClient network = NetworkClient.Instance;
        if (network == null || !network.offlineMode || !network.GameStarted ||
            network.localPlayerTransform == null || !Input.GetKeyDown(KeyCode.F6)) return;

        bright = !bright;
        if (bright)
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.8f, 0.8f, 0.8f);
            RenderSettings.ambientIntensity = 1f;
        }
        else Restore();
    }

    void OnDestroy() { if (bright) Restore(); }

    void Restore()
    {
        RenderSettings.ambientMode = originalMode;
        RenderSettings.ambientLight = originalAmbient;
        RenderSettings.ambientIntensity = originalIntensity;
    }
}
