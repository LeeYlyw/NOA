using System.Collections;
using UnityEngine;

// Optional corridor records are visual rewards for the detector role only.
// Their active GameObjects still exist on both clients for network item IDs.
public class DetectorOnlyClueVisibility : MonoBehaviour
{
    Renderer[] renderers;

    void Awake()
    {
        renderers = GetComponentsInChildren<Renderer>(true);
        SetVisible(false);
    }

    IEnumerator Start()
    {
        NetworkClient network = NetworkClient.Instance;
        while (network == null || network.localPlayerTransform == null)
        {
            yield return null;
            network = NetworkClient.Instance;
        }
        PlayerRoleSetup role = network.localPlayerTransform.GetComponent<PlayerRoleSetup>();
        SetVisible(role != null && role.IsDetector);
    }

    void SetVisible(bool visible)
    {
        if (renderers == null) return;
        foreach (Renderer renderer in renderers)
            if (renderer != null) renderer.enabled = visible;
    }
}
