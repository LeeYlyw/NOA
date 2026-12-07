using System.Collections;
using UnityEngine;

public class FlickeringLight : MonoBehaviour
{
    [SerializeField] private Light targetLight;
    [SerializeField] private float interval = 3f;
    [SerializeField] private bool steadyLight;
    [SerializeField] private float shadowDistance = 16f;
    private LightShadows originalShadows;

    private void Awake()
    {
        if (targetLight == null)
            targetLight = GetComponentInChildren<Light>();
        if (targetLight != null)
            originalShadows = targetLight.shadows;
    }

    private void OnEnable()
    {
        if (targetLight == null)
            return;

        if (originalShadows != LightShadows.None && shadowDistance > 0f)
            InvokeRepeating(nameof(UpdateShadowCasting), Random.Range(0f, 0.5f), 0.5f);

        if (steadyLight)
        {
            targetLight.enabled = true;
            return;
        }

        StartCoroutine(FlickerRoutine());
    }

    private IEnumerator FlickerRoutine()
    {
        targetLight.enabled = false;

        // 여러 전등이 동시에 깜빡이지 않도록 시작 시점만 다르게 한다.
        yield return new WaitForSeconds(Random.Range(0f, interval));

        while (true)
        {
            targetLight.enabled = true;
            yield return new WaitForSeconds(0.08f);

            targetLight.enabled = false;
            yield return new WaitForSeconds(0.10f);

            targetLight.enabled = true;
            yield return new WaitForSeconds(0.18f);

            targetLight.enabled = false;
            yield return new WaitForSeconds(Mathf.Max(0.1f, interval - 0.36f));
        }
    }

    private void UpdateShadowCasting()
    {
        Camera view = Camera.main;
        if (view == null || targetLight == null) return;
        float distance = Vector3.Distance(view.transform.position, targetLight.transform.position);
        // Hysteresis avoids shadow flicker while walking near the cutoff.
        float limit = targetLight.shadows == LightShadows.None
            ? shadowDistance - 2f : shadowDistance + 2f;
        LightShadows desired = distance <= limit ? originalShadows : LightShadows.None;
        if (targetLight.shadows != desired) targetLight.shadows = desired;
    }

    private void OnDisable()
    {
        CancelInvoke(nameof(UpdateShadowCasting));
        if (targetLight != null)
            targetLight.enabled = false;
    }
}