using UnityEngine;

[DisallowMultipleComponent]
public sealed class StartupCinematicCamera : MonoBehaviour
{
    [SerializeField, Min(1f)] private float cycleSeconds = 22f;
    [SerializeField, Min(0f)] private float horizontalDrift = 0.035f;
    [SerializeField, Min(0f)] private float verticalDrift = 0.018f;
    [SerializeField, Min(0f)] private float yawDrift = 0.16f;
    [SerializeField, Min(0f)] private float pitchDrift = 0.07f;

    private Vector3 restLocalPosition;
    private Quaternion restLocalRotation;

    private void OnEnable()
    {
        restLocalPosition = transform.localPosition;
        restLocalRotation = transform.localRotation;
    }

    private void LateUpdate()
    {
        float phase = Time.unscaledTime * Mathf.PI * 2f / cycleSeconds;
        Vector3 offset = new Vector3(
            Mathf.Sin(phase) * horizontalDrift,
            Mathf.Sin(phase * 0.73f + 1.2f) * verticalDrift,
            0f);
        Quaternion drift = Quaternion.Euler(
            Mathf.Sin(phase * 0.61f) * pitchDrift,
            Mathf.Sin(phase * 0.83f + 0.4f) * yawDrift,
            0f);
        transform.SetLocalPositionAndRotation(restLocalPosition + offset, restLocalRotation * drift);
    }
}
