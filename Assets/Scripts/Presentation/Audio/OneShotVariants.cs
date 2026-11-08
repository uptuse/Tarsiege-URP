using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Spawn-time audio for pooled one-shot FX (explosions): picks a random clip
    /// variant with a small pitch jitter, and crossfades a near/far clip pair by
    /// listener distance so a blast across the map arrives as a lowpassed "whump"
    /// instead of the same crack, only quieter. Unity's 3D rolloff still owns the
    /// overall attenuation — this component owns the TIMBRE.
    ///
    /// Deliberately not SfxSourceTag-registered (PrefabForge skips the tag on these
    /// sources): volumes are recomputed per spawn, so the SFX slider is folded in
    /// locally, the same pattern SkiFlowFeedback uses.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class OneShotVariants : MonoBehaviour
    {
        public AudioClip[] clips;
        public AudioClip farClip;
        public float pitchJitter = 0.05f;
        [Tooltip("Full near timbre inside this listener distance (metres).")]
        public float nearFadeStart = 60f;
        [Tooltip("Full far timbre beyond this listener distance (metres).")]
        public float farFadeEnd = 260f;

        static readonly System.Random Rng = new System.Random(5077);
        static Transform _listener;

        AudioSource _near;
        AudioSource _far;
        float _baseVolume;

        void Awake()
        {
            _near = GetComponent<AudioSource>();
            _baseVolume = _near.volume;
            if (farClip != null)
            {
                _far = gameObject.AddComponent<AudioSource>();
                _far.clip = farClip;
                _far.loop = false;
                _far.playOnAwake = false;
                _far.spatialBlend = _near.spatialBlend;
                _far.rolloffMode = _near.rolloffMode;
                _far.dopplerLevel = _near.dopplerLevel;
                // The far layer must still be audible where the near layer has rolled
                // off, so it carries a longer reach than the near source.
                _far.maxDistance = Mathf.Max(_near.maxDistance, farFadeEnd * 2.5f);
            }
        }

        void OnEnable()
        {
            if (_near == null || clips == null || clips.Length == 0) return;

            float sfx = SettingsStore.Current.sfxVolume;
            float t = FadeT();

            var clip = clips[Rng.Next(clips.Length)];
            if (clip == null) clip = _near.clip;
            _near.clip = clip;
            _near.pitch = 1f + ((float)Rng.NextDouble() * 2f - 1f) * pitchJitter;
            _near.volume = _baseVolume * (1f - 0.85f * t) * sfx;
            if (clip != null) _near.Play();

            if (_far != null)
            {
                _far.pitch = 1f + ((float)Rng.NextDouble() * 2f - 1f) * pitchJitter * 0.5f;
                _far.volume = 0.9f * t * sfx;
                if (t > 0.05f) _far.Play();
            }
        }

        float FadeT()
        {
            Transform listener = ListenerTransform();
            if (listener == null) return 0f;
            float d = Vector3.Distance(listener.position, transform.position);
            return Mathf.Clamp01((d - nearFadeStart) / Mathf.Max(1f, farFadeEnd - nearFadeStart));
        }

        static Transform ListenerTransform()
        {
            if (_listener == null || !_listener.gameObject.activeInHierarchy)
            {
                var l = FindAnyObjectByType<AudioListener>();
                _listener = l != null ? l.transform : null;
            }
            return _listener;
        }
    }
}
