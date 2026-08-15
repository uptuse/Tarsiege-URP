using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Settings-driven access to night. The shipped scene freezes the clock at the forged
    /// afternoon sun, so stars, aurora and moons self-fade to nothing and none of the night
    /// content is reachable in normal play; this glides the time of day to midnight instead of
    /// snapping, which reads as an eclipse timelapse rather than a lighting bug.
    ///
    /// The glide always runs FORWARD through the clock (wrapping if it must) — running the sun
    /// backwards up over noon on the way to midnight is what a naive lerp between the two
    /// values does, and it looks exactly as wrong as it sounds.
    ///
    /// Presentation only: SkyDirector.ApplyState re-derives every dependent value per frame, so
    /// writing TimeOfDay01 is the whole mechanism. Deliberately inert while the time-of-day
    /// speed slider is above zero — a running clock owns the time of day.
    /// </summary>
    public class NightModeController : MonoBehaviour
    {
        [Tooltip("Seconds for the glide between day and midnight.")]
        public float glideSeconds = 8f;
        [Tooltip("Delay from night landing to the first meteor shower.")]
        public float firstShowerDelay = 20f;
        [Tooltip("Duration passed to SkyDirector.TriggerMeteorShower.")]
        public float showerDuration = 45f;
        [Tooltip("Randomised gap between later showers while night holds.")]
        public float showerIntervalMin = 120f;
        public float showerIntervalMax = 240f;

        bool _nightMode;
        bool _gliding;
        // SkyDirector.Instance is not guaranteed to exist yet when the settings event lands
        // (component wake order), so a glide that could not start is retried, not dropped.
        bool _glidePending;
        float _glide01;
        float _from;
        float _to;
        float _nextShowerAt = -1f;

        void OnEnable()
        {
            SettingsStore.Changed += OnSettingsChanged;
            OnSettingsChanged(SettingsStore.Current);
        }

        void OnDisable() => SettingsStore.Changed -= OnSettingsChanged;

        void OnSettingsChanged(SettingsData data)
        {
            if (data == null) return;
            if (data.nightMode == _nightMode) return;
            _nightMode = data.nightMode;
            _nextShowerAt = -1f;
            _glidePending = true;
            BeginGlide();
        }

        void BeginGlide()
        {
            SkyDirector sky = SkyDirector.Instance;
            if (sky == null) return;
            _glidePending = false;
            float destination = _nightMode ? 0f : sky.bootTimeOfDay01;
            _from = sky.TimeOfDay01;
            // Forward-only: the shortest path backwards would climb back over noon.
            float delta = Mathf.Repeat(destination - _from, 1f);
            if (delta < 0.0005f) { _gliding = false; ArmFirstShower(); return; }
            _to = _from + delta;
            _glide01 = 0f;
            _gliding = true;
        }

        void Update()
        {
            SkyDirector sky = SkyDirector.Instance;
            if (sky == null) return;

            // A running clock owns the time of day; do not fight the slider. The
            // PENDING flag survives on purpose: the user's night-mode intent takes
            // effect the moment the clock stops, rather than silently evaporating
            // (playtest read that as "the toggle is broken").
            if (SettingsStore.Current.todSpeed > 0.05f)
            {
                _gliding = false;
                return;
            }

            if (_glidePending) BeginGlide();

            if (_gliding)
            {
                _glide01 = Mathf.Min(1f,
                    _glide01 + Time.deltaTime / Mathf.Max(0.1f, glideSeconds));
                sky.TimeOfDay01 = Mathf.Lerp(_from, _to, Mathf.SmoothStep(0f, 1f, _glide01));
                if (_glide01 >= 1f)
                {
                    _gliding = false;
                    ArmFirstShower();
                }
                return;
            }

            if (!_nightMode) return;

            // Night has landed: hold the clock there (nothing else advances it) and let the sky
            // put on a show.
            if (_nextShowerAt > 0f && Time.time >= _nextShowerAt)
            {
                sky.TriggerMeteorShower(showerDuration);
                _nextShowerAt = Time.time +
                    Random.Range(Mathf.Max(1f, showerIntervalMin),
                                 Mathf.Max(showerIntervalMin + 1f, showerIntervalMax));
            }
        }

        void ArmFirstShower()
        {
            _nextShowerAt = _nightMode ? Time.time + Mathf.Max(0f, firstShowerDelay) : -1f;
        }
    }
}
