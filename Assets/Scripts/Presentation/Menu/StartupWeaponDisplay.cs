using UnityEngine;

[DisallowMultipleComponent]
public sealed class StartupWeaponDisplay : MonoBehaviour
{
    [Range(0f, 1f)] public float phase;
    [SerializeField, Min(1f)] private float cycleSeconds = 7f;
    [SerializeField, Min(0f)] private float bobHeight = 0.035f;
    [SerializeField, Min(0f)] private float yawDegrees = 3.5f;

    private Vector3 restLocalPosition;
    private Quaternion restLocalRotation;

    private void OnEnable()
    {
        restLocalPosition = transform.localPosition;
        restLocalRotation = transform.localRotation;
    }

    private void LateUpdate()
    {
        float t = Time.unscaledTime * Mathf.PI * 2f / cycleSeconds + phase * Mathf.PI * 2f;
        transform.localPosition = restLocalPosition + Vector3.up * (Mathf.Sin(t) * bobHeight);
        transform.localRotation = restLocalRotation * Quaternion.Euler(0f, Mathf.Sin(t * 0.73f) * yawDegrees, 0f);
    }
}
