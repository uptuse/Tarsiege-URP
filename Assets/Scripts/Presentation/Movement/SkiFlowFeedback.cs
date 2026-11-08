using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege
{
    /// <summary>
    /// Speed feel: a 2D wind loop whose volume/pitch track player speed, plus a
    /// vignette pulse above 45 m/s driven through the scene Volume's Vignette
    /// override. Kick() lets world events (meteor impacts) add a brief vignette
    /// punch. Wind clip is forge-wired (windLoop); silently inactive if absent.
    /// </summary>
    public class SkiFlowFeedback : MonoBehaviour
    {
        public static SkiFlowFeedback Instance { get; private set; }

        [Tooltip("Forge-wired wind loop clip (AudioForge 'wind_loop').")]
        public AudioClip windLoop;
        public float windSpeedMin = 20f;
        public float windSpeedMax = 60f;
        public float vignetteSpeed = 45f;

        AudioSource _wind;
        PlayerAvatar _boundAvatar;
        JetpackMotionState _boundMotion;
        Vignette _vignette;
        float _baseVignette = -1f;
        float _kick;

        void Awake()
        {
            Instance = this;
            PresentationFeedbackEvents.SkiFlowKick = Kick;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (PresentationFeedbackEvents.SkiFlowKick == Kick)
                PresentationFeedbackEvents.SkiFlowKick = null;
            RestoreVignette();
        }

        /// <summary>Adds a brief vignette punch (0..~0.3) that decays over ~0.5 s.</summary>
        public void Kick(float amount) => _kick = Mathf.Clamp01(_kick + amount);

        void Update()
        {
            var avatar = LocalPlayerContext.Avatar;
            if (!ReferenceEquals(avatar, _boundAvatar))
                Bind(avatar);

            float speed = _boundAvatar != null && !_boundAvatar.InVehicle &&
                          _boundAvatar.motor != null
                ? _boundAvatar.motor.Speed : 0f;

            UpdateWind(speed);
            UpdateVignette(speed);
        }

        void Bind(PlayerAvatar avatar)
        {
            if (_wind != null)
            {
                Destroy(_wind.gameObject);
                _wind = null;
            }
            _boundAvatar = avatar;
            _boundMotion = avatar != null
                ? avatar.GetComponent<JetpackMotionState>()
                : null;
            if (avatar == null || windLoop == null) return;

            var go = new GameObject("WindLoop");
            go.transform.SetParent(avatar.transform, false);
            _wind = go.AddComponent<AudioSource>();
            _wind.clip = windLoop;
            _wind.loop = true;
            _wind.spatialBlend = 0f;
            _wind.volume = 0f;
            _wind.Play();
            // Deliberately NOT SoundMixer-registered: volume is speed-driven every
            // frame, so we fold sfxVolume in locally (master rides AudioListener).
        }

        void UpdateWind(float speed)
        {
            if (_wind == null) return;
            float t = Mathf.Clamp01((speed - windSpeedMin) / (windSpeedMax - windSpeedMin));
            float target = t * t; // quiet onset, roaring at top speed
            _wind.volume = Mathf.Lerp(_wind.volume, target * CurrentSfxVolume(),
                MathsUtil.ExpDamp(6f, Time.deltaTime));
            _wind.pitch = 0.8f + 0.6f * Mathf.Clamp01((speed - windSpeedMin) / 50f);
        }

        static float CurrentSfxVolume() => SettingsStore.Current.sfxVolume;

        void UpdateVignette(float speed)
        {
            if (_vignette == null && !TryFindVignette()) return;

            if (_baseVignette < 0f) _baseVignette = _vignette.intensity.value;

            _kick = Mathf.MoveTowards(_kick, 0f, 2f * Time.deltaTime);
            float speedT = Mathf.Clamp01((speed - vignetteSpeed) / 25f);
            float pulse = speedT > 0f
                ? speedT * (0.5f + 0.5f * Mathf.Sin(Time.time * 9f)) * 0.17f
                : 0f;
            // Low-tank strain: a distinct slow throb (deliberately off-beat from
            // the 9 Hz speed shimmer) while thrusting on a near-empty tank, so
            // the player feels the gauge without reading it.
            float strainPulse = 0f;
            if (_boundMotion != null)
            {
                JetpackMotionState.Snapshot snap = _boundMotion.Current;
                if (snap.flyActive &&
                    snap.energy01 < JetpackMotionState.LowTankThreshold)
                {
                    float strain = JetpackMotionState.LowTankStrain01(
                        snap.energy01, JetpackMotionState.LowTankThreshold);
                    strainPulse = strain *
                        Mathf.Max(0f, Mathf.Sin(Time.time * 5.2f)) * 0.14f;
                }
            }
            float target = Mathf.Clamp01(
                _baseVignette + speedT * 0.12f + pulse + strainPulse + _kick * 0.3f);
            _vignette.intensity.value = target;
        }

        bool TryFindVignette()
        {
            foreach (var volume in FindObjectsByType<Volume>())
            {
                if (!volume.isGlobal || volume.profile == null) continue;
                if (volume.profile.TryGet(out Vignette v))
                {
                    _vignette = v;
                    return true;
                }
            }
            return false;
        }

        void RestoreVignette()
        {
            if (_vignette != null && _baseVignette >= 0f)
                _vignette.intensity.value = _baseVignette;
        }
    }
}
