using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege
{
    /// <summary>
    /// Drives the four integrated X-jet vanes from the real movement state.
    ///
    /// The parked pose is authored by PrefabForge. During thrust each vane gimbals
    /// toward the requested exhaust vector with a small per-corner differential, so
    /// strafes, forward acceleration and braking remain readable from third person.
    /// World-space particles and trails deliberately stop emitting without clearing:
    /// the team-coloured smoke is allowed to hang in the air and decay naturally.
    /// </summary>
    [DefaultExecutionOrder(150)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerMotor))]
    public sealed class JetpackVisualController : MonoBehaviour
    {
        [Header("Authored rig")]
        [SerializeField] Transform jetpackRoot;
        [SerializeField] Transform[] podPivots = new Transform[4];
        [SerializeField] ParticleSystem[] smokeParticles = new ParticleSystem[4];
        [SerializeField] ParticleSystem[] heatParticles = new ParticleSystem[4];
        [SerializeField] TrailRenderer[] smokeRibbons = new TrailRenderer[4];
        [SerializeField] TrailRenderer[] heatRibbons = new TrailRenderer[4];
        [SerializeField] Renderer[] teamPaint = new Renderer[0];
        [SerializeField] Renderer[] teamAccents = new Renderer[4];

        [Header("Armor fit")]
        [SerializeField, Range(0.5f, 0.9f)] float shoulderBladeHeight = 0.74f;
        [SerializeField] Vector3 lightFit = new Vector3(0.232f, 0.80f, 1.18f);
        [SerializeField] Vector3 mediumFit = new Vector3(0.294f, 0.88f, 1.00f);
        [SerializeField] Vector3 heavyFit = new Vector3(0.435f, 0.96f, 0.82f);

        [Header("Motion")]
        [SerializeField] JetpackPostureSet postureSet;
        [SerializeField] JetpackMotionState motionState;

        [Header("Beauty smoke")]
        [SerializeField, Min(0.1f)] float smokeLifetime = 4.2f;
        [SerializeField, Range(0.05f, 1f)] float smokeOpacity = 0.72f;
        [SerializeField, Min(0f)] float smokeRate = 42f;

        PlayerMotor _motor;
        PlayerAvatar _avatar;
        Transform _torsoChest;
        Transform _torsoNeck;
        Transform _torsoLeftArm;
        Transform _torsoRightArm;
        Vector3[] _authoredDormantPositions;
        Vector3[] _dormantPositions;
        float _deployment;
        string _armorTier = "Medium";
        float _armorDepth;
        float _armorScale;
        float _motionCharacter;
        Team _appliedTeam = (Team)(-1);
        MaterialPropertyBlock _propertyBlock;
        JetpackPoleSolver _solver;

        public int PodCount => podPivots != null ? podPivots.Length : 0;
        public float SmokeLifetime => smokeLifetime;
        public float Deployment => _deployment;
        public JetpackPosture CurrentPosture =>
            motionState != null ? motionState.Current.posture : JetpackPosture.Stowed;
        public string ArmorTier => _armorTier;
        public Transform JetpackRoot => jetpackRoot;
        public int PaintedPanelCount => teamPaint != null ? teamPaint.Length : 0;

        /// <summary>Immediate refresh hook for team swaps and loadout previews.</summary>
        public void RefreshTeamMaterials()
        {
            if (_avatar == null) _avatar = GetComponent<PlayerAvatar>();
            if (_propertyBlock == null) _propertyBlock = new MaterialPropertyBlock();
            ApplyTeamColor(true);
        }

        public void Configure(
            Transform root,
            Transform[] pivots,
            ParticleSystem[] smoke,
            ParticleSystem[] heat,
            TrailRenderer[] ribbons,
            TrailRenderer[] cores,
            Renderer[] paint,
            Renderer[] accents,
            JetpackMotionState state,
            JetpackPostureSet postures)
        {
            jetpackRoot = root;
            podPivots = pivots;
            smokeParticles = smoke;
            heatParticles = heat;
            smokeRibbons = ribbons;
            heatRibbons = cores;
            teamPaint = paint;
            teamAccents = accents;
            motionState = state;
            postureSet = postures;
            CacheRestPose();
        }

        void Awake()
        {
            _motor = GetComponent<PlayerMotor>();
            _avatar = GetComponent<PlayerAvatar>();
            _propertyBlock = new MaterialPropertyBlock();
            CacheRestPose();
            EnsureSolver();
        }

        void OnEnable()
        {
            Subscribe();
            SetEmission(false, true);
            ApplyTeamColor(true);
        }

        void Start()
        {
            Subscribe();
            ApplyArmorProfile(_motor != null ? _motor.armor : null);
        }

        void OnDisable()
        {
            if (_motor != null) _motor.ArmorChanged -= ApplyArmorProfile;
            SetEmission(false, false);
        }

        void Subscribe()
        {
            if (_motor == null) return;
            _motor.ArmorChanged -= ApplyArmorProfile;
            _motor.ArmorChanged += ApplyArmorProfile;
        }

        void CacheRestPose()
        {
            if (podPivots == null) return;
            _authoredDormantPositions = new Vector3[podPivots.Length];
            _dormantPositions = new Vector3[podPivots.Length];
            for (int i = 0; i < podPivots.Length; i++)
            {
                if (podPivots[i] == null) continue;
                _authoredDormantPositions[i] = podPivots[i].localPosition;
                _dormantPositions[i] = _authoredDormantPositions[i];
            }

            if (_solver != null)
                _solver.SetSocketRestPositions(_dormantPositions);
        }

        void EnsureSolver()
        {
            if (motionState == null)
                motionState = GetComponent<JetpackMotionState>();
            if (postureSet == null)
                postureSet = Resources.Load<JetpackPostureSet>(
                    "Data/Presentation/JetpackPostures");
            if (motionState != null)
                motionState.Configure(jetpackRoot);
            if (jetpackRoot == null || podPivots == null ||
                postureSet == null)
                return;

            if (_solver == null)
                _solver = new JetpackPoleSolver();
            _solver.Configure(
                jetpackRoot, podPivots, postureSet, _dormantPositions);
        }


        /// <summary>
        /// Applies the class-specific mount, model and motion character. Public so
        /// loadout previews can show the exact fit without running a CharacterController.
        /// Runtime armor swaps call the same path through PlayerMotor.ArmorChanged.
        /// </summary>
        public void ApplyArmorProfile(ArmorDefinition armor)
        {
            _armorTier = armor != null && !string.IsNullOrEmpty(armor.name)
                ? armor.name
                : "Medium";

            Vector3 fit;
            if (_armorTier.Equals("Light", System.StringComparison.OrdinalIgnoreCase))
                fit = lightFit;
            else if (_armorTier.Equals("Heavy", System.StringComparison.OrdinalIgnoreCase))
                fit = heavyFit;
            else
            {
                _armorTier = "Medium";
                fit = mediumFit;
            }

            _armorDepth = fit.x;
            _armorScale = fit.y;
            _motionCharacter = fit.z;
            ResolveUpperBackBones();
            SetArmorModelVisibility();
            ApplyProfileGeometry();
            BindUpperBackMount();
        }

        void ResolveUpperBackBones()
        {
            _torsoChest = _torsoNeck = _torsoLeftArm = _torsoRightArm = null;
            Transform tierRoot = null;
            Transform body = FindDeep(transform, "ThirdPersonBody");
            if (body != null)
            {
                string want = "TIER_" + _armorTier;
                foreach (Transform child in body)
                    if (child.name == want) { tierRoot = child; break; }
            }

            Animator animator = tierRoot != null
                ? tierRoot.GetComponentInChildren<Animator>(true)
                : null;
            if (animator == null || !animator.isHuman) return;

            _torsoChest = animator.GetBoneTransform(HumanBodyBones.UpperChest) ??
                          animator.GetBoneTransform(HumanBodyBones.Chest);
            _torsoNeck = animator.GetBoneTransform(HumanBodyBones.Neck);
            _torsoLeftArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            _torsoRightArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        }

        void SetArmorModelVisibility()
        {
            if (jetpackRoot == null) return;
            string activePrefix = "JetVisual_" + _armorTier + "_";
            foreach (Transform child in jetpackRoot.GetComponentsInChildren<Transform>(true))
            {
                if (!child.name.StartsWith("JetVisual_", System.StringComparison.Ordinal))
                    continue;
                bool active = child.name.StartsWith(
                    activePrefix, System.StringComparison.Ordinal);
                child.gameObject.SetActive(active);
            }
        }

        void ApplyProfileGeometry()
        {
            if (jetpackRoot != null)
                jetpackRoot.localScale = Vector3.one * _armorScale;
            if (_authoredDormantPositions == null || _dormantPositions == null)
                return;

            float spread = _armorTier == "Light" ? 0.86f :
                           _armorTier == "Heavy" ? 1.18f : 1f;
            float emitterLength = _armorTier == "Light" ? -0.42f :
                                  _armorTier == "Heavy" ? -0.53f : -0.47f;
            for (int i = 0; i < _dormantPositions.Length; i++)
            {
                Vector3 authored = _authoredDormantPositions[i];
                _dormantPositions[i] = new Vector3(
                    authored.x * spread, authored.y, authored.z);
                if (podPivots != null && i < podPivots.Length &&
                    podPivots[i] != null)
                    podPivots[i].localPosition = _dormantPositions[i];
                if (smokeParticles == null || i >= smokeParticles.Length ||
                    smokeParticles[i] == null)
                    continue;
                Transform emitter = smokeParticles[i].transform.parent;
                if (emitter != null)
                    emitter.localPosition = new Vector3(0f, emitterLength, 0f);
            }

            if (_solver != null)
                _solver.SetSocketRestPositions(_dormantPositions);
        }

        /// <summary>
        /// Makes the pack a real child of the active armor skeleton. This binding is
        /// performed once per armor swap; locomotion never chases a bone with world-
        /// space corrections. Consequently every socket, gimbal, pole and live emitter
        /// inherits exactly the same upper-chest transform during strafes and turns.
        /// </summary>
        void BindUpperBackMount()
        {
            if (jetpackRoot == null) return;
            if (_torsoChest == null || _torsoNeck == null ||
                _torsoLeftArm == null || _torsoRightArm == null)
            {
                Transform body = FindDeep(transform, "ThirdPersonBody");
                if (body != null && jetpackRoot.parent != body)
                    jetpackRoot.SetParent(body, false);
                // Measured rest-pose fallbacks: 74% from upper chest to neck and
                // just outside each armor shell's rearmost vertices.
                float y = _armorTier == "Light" ? 1.313f :
                          _armorTier == "Heavy" ? 1.691f : 1.442f;
                jetpackRoot.localPosition = new Vector3(0f, y, -_armorDepth);
                jetpackRoot.localRotation = Quaternion.identity;
                return;
            }

            Vector3 up = (_torsoNeck.position - _torsoChest.position).normalized;
            Vector3 right = (_torsoRightArm.position - _torsoLeftArm.position).normalized;
            Vector3 forward = Vector3.Cross(right, up).normalized;
            if (Vector3.Dot(forward, transform.forward) < 0f) forward = -forward;
            if (up.sqrMagnitude < 0.5f || forward.sqrMagnitude < 0.5f) return;

            Vector3 shoulderBlades = Vector3.Lerp(
                _torsoChest.position, _torsoNeck.position, shoulderBladeHeight);
            Vector3 mountPosition = shoulderBlades - forward * _armorDepth;
            Quaternion mountRotation = Quaternion.LookRotation(forward, up);
            if (jetpackRoot.parent != _torsoChest)
                jetpackRoot.SetParent(_torsoChest, true);
            jetpackRoot.SetPositionAndRotation(
                mountPosition, mountRotation);
        }

        void LateUpdate()
        {
            if (_motor == null || jetpackRoot == null || podPivots == null)
                return;
            if (_solver == null)
                EnsureSolver();
            if (_solver == null || motionState == null)
                return;

            ApplyTeamColor(false);
            _solver.Step(
                motionState.Current,
                _motionCharacter,
                Time.time,
                Time.deltaTime);
            _deployment = _solver.Deployment;

            bool thrusting = _motor.Jetting;
            bool airBraking = !thrusting && _motor.Diving;
            SetEmission(thrusting || airBraking, false);
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        void SetEmission(bool emitting, bool clear)
        {
            float intensity = Mathf.Lerp(0.65f, 1f,
                Mathf.Clamp01(_motor != null ? _motor.Speed / 35f : 0f));

            DriveParticles(smokeParticles, emitting, clear, smokeRate * intensity);
            DriveParticles(heatParticles, emitting, clear, 52f * intensity);
            DriveTrails(smokeRibbons, emitting);
            DriveTrails(heatRibbons, emitting);
        }

        static void DriveParticles(
            ParticleSystem[] systems, bool emitting, bool clear, float rate)
        {
            if (systems == null) return;
            foreach (ParticleSystem ps in systems)
            {
                if (ps == null) continue;
                var emission = ps.emission;
                emission.rateOverTime = rate;
                if (emitting)
                {
                    if (!ps.isPlaying) ps.Play(false);
                }
                else
                {
                    ps.Stop(false, clear
                        ? ParticleSystemStopBehavior.StopEmittingAndClear
                        : ParticleSystemStopBehavior.StopEmitting);
                }
            }
        }

        static void DriveTrails(TrailRenderer[] trails, bool emitting)
        {
            if (trails == null) return;
            foreach (TrailRenderer trail in trails)
                if (trail != null) trail.emitting = emitting;
        }

        void ApplyTeamColor(bool force)
        {
            Team team = _avatar != null ? _avatar.team : Team.Alpha;
            if (!force && team == _appliedTeam) return;
            _appliedTeam = team;

            Color paint = team == Team.Alpha
                ? new Color(0.075f, 0.32f, 0.90f)
                : team == Team.Beta
                    ? new Color(0.76f, 0.055f, 0.035f)
                    : new Color(0.82f, 0.86f, 0.90f);
            Color accent = team == Team.Alpha
                ? new Color(0.08f, 0.48f, 1f)
                : team == Team.Beta
                    ? new Color(1f, 0.08f, 0.035f)
                    : Color.white;
            Color hot = Color.Lerp(accent, Color.white, 0.46f);
            Color smoke = Color.Lerp(accent, Color.white, 0.20f);

            if (teamPaint != null)
            {
                foreach (Renderer renderer in teamPaint)
                {
                    if (renderer == null) continue;
                    renderer.GetPropertyBlock(_propertyBlock);
                    _propertyBlock.SetColor("_BaseColor", paint);
                    _propertyBlock.SetColor("_Color", paint);
                    renderer.SetPropertyBlock(_propertyBlock);
                }
            }

            if (teamAccents != null)
            {
                foreach (Renderer renderer in teamAccents)
                {
                    if (renderer == null) continue;
                    renderer.GetPropertyBlock(_propertyBlock);
                    _propertyBlock.SetColor("_BaseColor", accent);
                    _propertyBlock.SetColor("_EmissionColor", accent * 3.5f);
                    renderer.SetPropertyBlock(_propertyBlock);
                }
            }

            TintParticles(smokeParticles, smoke, smokeOpacity, smokeLifetime);
            TintParticles(heatParticles, hot, 1f, 0f);
            TintSmokeTrails(smokeRibbons, smoke, smokeOpacity * 0.50f, smokeLifetime);
            TintHeatTrails(heatRibbons, hot);
        }

        static void TintParticles(
            ParticleSystem[] systems, Color color, float opacity, float lifetime)
        {
            if (systems == null) return;
            foreach (ParticleSystem ps in systems)
            {
                if (ps == null) continue;
                var main = ps.main;
                if (lifetime > 0f)
                    main.startLifetime = new ParticleSystem.MinMaxCurve(
                        lifetime * 0.72f, lifetime);
                main.startColor = new ParticleSystem.MinMaxGradient(
                    WithAlpha(Color.Lerp(color, Color.white, 0.18f), opacity),
                    WithAlpha(color, opacity * 0.72f));

                var overLife = ps.colorOverLifetime;
                overLife.enabled = true;
                overLife.color = new ParticleSystem.MinMaxGradient(
                    TeamSmokeGradient(color, opacity));
            }
        }

        static void TintSmokeTrails(
            TrailRenderer[] trails, Color color, float opacity, float lifetime)
        {
            if (trails == null) return;
            foreach (TrailRenderer trail in trails)
            {
                if (trail == null) continue;
                trail.time = lifetime;
                trail.colorGradient = TeamSmokeGradient(color, opacity);
            }
        }

        static void TintHeatTrails(TrailRenderer[] trails, Color color)
        {
            if (trails == null) return;
            Gradient gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(color, 0.18f),
                    new GradientColorKey(color, 1f),
                },
                new[]
                {
                    new GradientAlphaKey(0.96f, 0f),
                    new GradientAlphaKey(0.58f, 0.4f),
                    new GradientAlphaKey(0f, 1f),
                });
            foreach (TrailRenderer trail in trails)
                if (trail != null) trail.colorGradient = gradient;
        }

        static Gradient TeamSmokeGradient(Color color, float opacity)
        {
            Gradient gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.Lerp(color, Color.white, 0.34f), 0f),
                    new GradientColorKey(color, 0.28f),
                    new GradientColorKey(Color.Lerp(color, Color.gray, 0.42f), 1f),
                },
                new[]
                {
                    new GradientAlphaKey(opacity, 0f),
                    new GradientAlphaKey(opacity * 0.68f, 0.28f),
                    new GradientAlphaKey(opacity * 0.26f, 0.72f),
                    new GradientAlphaKey(0f, 1f),
                });
            return gradient;
        }

        static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }
    }
}
