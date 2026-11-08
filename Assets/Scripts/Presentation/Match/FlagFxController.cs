using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// The objective's presentation: horn stingers on flag events (the announcer
    /// stand-in), a burst effect at the flag on every transition, and a team-tinted
    /// beacon column over the carrier so the most important entity on the field is
    /// readable at range. Pure presentation over GameEvents.FlagStateChanged; capture
    /// vs return is disambiguated by watching the capture tally, because the world
    /// only raises "went home".
    /// </summary>
    public class FlagFxController : MonoBehaviour
    {
        public AudioClip hornTaken;
        public AudioClip hornDropped;
        public AudioClip hornReturned;
        public AudioClip hornCaptured;
        public AudioClip carrierLoop;

        AudioSource _src;
        AudioSource _carrierSrc;
        GameObject _beacon;
        Material _beaconMat;
        int _lastAlphaCaps;
        int _lastBetaCaps;
        float _suppressUntil;

        void Awake()
        {
            _src = gameObject.AddComponent<AudioSource>();
            _src.playOnAwake = false;
            _src.spatialBlend = 0f;
            SoundMixer.Register(_src, SoundBucket.Sfx);
        }

        void OnEnable()
        {
            GameEvents.FlagStateChanged += OnFlagState;
            GameEvents.MatchStageChanged += OnStageChanged;
        }

        void OnDisable()
        {
            GameEvents.FlagStateChanged -= OnFlagState;
            GameEvents.MatchStageChanged -= OnStageChanged;
            HideBeacon();
        }

        void OnDestroy()
        {
            if (_beaconMat != null) Destroy(_beaconMat);
        }

        void OnStageChanged(Team team, RaidStage stage)
        {
            // A match (re)start returns every flag and re-announces the stage; horns
            // over that housekeeping read as noise, so hold them briefly.
            var core = MatchDirector.Instance != null ? MatchDirector.Instance.Core : null;
            if (core != null && core.Elapsed < 1f)
            {
                _suppressUntil = Time.time + 1.5f;
                _lastAlphaCaps = core.Stats(Team.Alpha).captures;
                _lastBetaCaps = core.Stats(Team.Beta).captures;
            }
        }

        void OnFlagState(Team flagTeam, FlagCarryState state)
        {
            var flag = CarryableFlag.For(flagTeam);
            Vector3 fxPos = flag != null
                ? flag.transform.position + Vector3.up * 1.2f
                : Vector3.zero;

            if (state == FlagCarryState.Carried && flag != null &&
                flag.Carrier != null)
                ShowBeacon(flag.Carrier.transform, flagTeam, false);
            else if (state == FlagCarryState.Dropped && flag != null)
                // F0034: a dropped flag is contestable by BOTH sides for
                // CarryableFlag.returnDelay seconds, and the 2026-08-02 playtest
                // reported never seeing a Dropped state at all — a flag lying in
                // long grass 200 m out is invisible, so the window may as well not
                // exist. Same beacon, planted on the flag itself.
                ShowBeacon(flag.transform, flagTeam, true);
            else
                HideBeacon();

            if (Time.time < _suppressUntil) return;

            var director = MatchDirector.Instance;
            MatchCore core = director != null ? director.Core : null;
            Team view = director != null ? director.ViewTeam : Team.Alpha;

            AudioClip clip;
            switch (state)
            {
                case FlagCarryState.Carried:
                    clip = hornTaken;
                    break;
                case FlagCarryState.Dropped:
                    clip = hornDropped;
                    break;
                default:
                    bool captured = false;
                    if (core != null)
                    {
                        int a = core.Stats(Team.Alpha).captures;
                        int b = core.Stats(Team.Beta).captures;
                        captured = a != _lastAlphaCaps || b != _lastBetaCaps;
                        _lastAlphaCaps = a;
                        _lastBetaCaps = b;
                    }
                    clip = captured ? hornCaptured : hornReturned;
                    break;
            }

            if (clip != null && _src != null)
            {
                // Events that favour the player ring true; events against ring low.
                bool good = flagTeam != view
                    ? state == FlagCarryState.Carried || state == FlagCarryState.Dropped
                          || clip == hornCaptured
                    : state == FlagCarryState.AtStand;
                _src.pitch = good ? 1f : 0.82f;
                _src.PlayOneShot(clip);
            }

            if (flag != null)
                FxUtil.Spawn("FX_FlagBurst", fxPos, Quaternion.identity, 2f);
        }

        /// <summary>
        /// Plants the beacon column on <paramref name="anchor"/>. A dropped flag gets
        /// a brighter, taller column than a carried one: nobody is moving it, so it
        /// has to advertise itself across the field to draw a contest.
        /// </summary>
        void ShowBeacon(Transform anchor, Team flagTeam, bool dropped)
        {
            if (_beacon == null)
            {
                _beacon = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                _beacon.name = "FlagCarrierBeacon";
                var col = _beacon.GetComponent<Collider>();
                if (col != null) Destroy(col);
                var r = _beacon.GetComponent<Renderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader != null)
                {
                    _beaconMat = new Material(shader);
                    r.sharedMaterial = _beaconMat;
                }
            }
            Color c = TeamUtil.AccentColor(flagTeam);
            if (_beaconMat != null)
            {
                _beaconMat.SetColor("_BaseColor",
                    new Color(c.r, c.g, c.b, dropped ? 0.55f : 0.30f));
                // URP/Unlit transparent surface: 1 = Transparent.
                _beaconMat.SetFloat("_Surface", 1f);
                _beaconMat.SetOverrideTag("RenderType", "Transparent");
                _beaconMat.renderQueue = 3000;
                _beaconMat.SetInt("_SrcBlend",
                    (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                _beaconMat.SetInt("_DstBlend",
                    (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                _beaconMat.SetInt("_ZWrite", 0);
            }
            _beacon.transform.SetParent(anchor, false);
            _beacon.transform.localPosition = new Vector3(0f, dropped ? 11f : 9f, 0f);
            _beacon.transform.localScale = dropped
                ? new Vector3(0.75f, 10f, 0.75f)
                : new Vector3(0.55f, 7f, 0.55f);
            _beacon.SetActive(true);

            // Audible presence for the beacon: a low heartbeat loop riding the same
            // anchor, so the flag announces itself before it's in view. The source
            // lives on the beacon (rides its reparenting for free).
            if (carrierLoop != null)
            {
                if (_carrierSrc == null)
                {
                    _carrierSrc = _beacon.AddComponent<AudioSource>();
                    _carrierSrc.clip = carrierLoop;
                    _carrierSrc.loop = true;
                    _carrierSrc.playOnAwake = false;
                    _carrierSrc.spatialBlend = 1f;
                    _carrierSrc.maxDistance = 220f;
                    _carrierSrc.rolloffMode = AudioRolloffMode.Logarithmic;
                    _carrierSrc.volume = 0.8f;
                    SoundMixer.Register(_carrierSrc, SoundBucket.Sfx);
                }
                if (!_carrierSrc.isPlaying) _carrierSrc.Play();
            }
        }

        void HideBeacon()
        {
            if (_beacon == null) return;
            if (_carrierSrc != null) _carrierSrc.Stop();
            _beacon.transform.SetParent(null, false);
            _beacon.SetActive(false);
        }
    }
}
