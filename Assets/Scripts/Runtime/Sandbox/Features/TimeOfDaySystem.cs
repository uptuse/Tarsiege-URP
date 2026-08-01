using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Settings-driven time-of-day speed. When a SkyDirector is registered on
    /// SkyHook it owns the sky and this system only forwards the todSpeed setting;
    /// otherwise this rotates the forge-wired sun light about its local X axis at
    /// todSpeed degrees/min (0 = frozen, preserving the forged look) with a mild
    /// intensity fade near the horizon.
    /// </summary>
    public class TimeOfDaySystem : MonoBehaviour
    {
        [Tooltip("Scene sun directional light (forge-wired; falls back to the brightest directional).")]
        public Light sun;

        float _speedDegPerMin;
        float _baseIntensity = -1f;
        ISkyDirector _forwardedTo;

        void OnEnable()
        {
            SettingsStore.Changed += OnSettingsChanged;
            OnSettingsChanged(SettingsStore.Current);
        }

        void OnDisable() => SettingsStore.Changed -= OnSettingsChanged;

        void OnSettingsChanged(SettingsData data)
        {
            _speedDegPerMin = data.todSpeed;
            _forwardedTo = null; // re-forward on next Update
        }

        void Update()
        {
            var director = SkyHook.Director;
            if (director != null)
            {
                if (!ReferenceEquals(_forwardedTo, director))
                {
                    director.SetTimeOfDaySpeed(_speedDegPerMin);
                    _forwardedTo = director;
                }
                return;
            }
            _forwardedTo = null;

            if (_speedDegPerMin <= 0f) return;
            if (sun == null)
            {
                sun = FindSun();
                if (sun == null) return;
            }
            if (_baseIntensity < 0f) _baseIntensity = sun.intensity;

            sun.transform.Rotate(_speedDegPerMin / 60f * Time.deltaTime, 0f, 0f, Space.Self);

            // Fade the sun out near/below the horizon so night doesn't glow from underground.
            float elevation = 90f - Vector3.Angle(sun.transform.forward, Vector3.down);
            float t = Mathf.Clamp01(elevation / 10f); // 1 above 10° elevation, 0 at horizon
            sun.intensity = _baseIntensity * Mathf.Max(0.02f, t);
        }

        static Light FindSun()
        {
            Light best = null;
            foreach (var light in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (light.type != LightType.Directional) continue;
                if (best == null || light.intensity > best.intensity) best = light;
            }
            return best;
        }
    }
}
