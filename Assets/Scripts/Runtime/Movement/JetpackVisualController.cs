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
    /// World-space particles and custom ribbons deliberately stop emitting without
    /// clearing: the team-coloured exhaust hangs in the air and advects naturally.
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
        [SerializeField] ParticleSystem[] groundWashParticles = new ParticleSystem[4];
        [SerializeField] ParticleSystem vaporSnap;
        [SerializeField] VaporRing vaporRing;
        [SerializeField] RibbonTrail[] ribbons = new RibbonTrail[4];
        [SerializeField] RibbonTrail[] wingtipVortices = new RibbonTrail[4];
        [SerializeField] Renderer[] teamPaint = new Renderer[0];
        [SerializeField] Renderer[] teamAccents = new Renderer[4];
        [SerializeField] Renderer[] nozzleGlows = new Renderer[0];
        [SerializeField] ArtDirectionProfile artDirection;
        [SerializeField] Transform[] actuatorAnchors = new Transform[0];
        [SerializeField] Transform[] actuatorAttaches = new Transform[0];
        [SerializeField] Transform[] actuatorBarrels = new Transform[0];
        [SerializeField] Transform[] actuatorPistons = new Transform[0];

        [Header("Armor fit")]
        [SerializeField, Range(0.5f, 0.9f)] float shoulderBladeHeight = 0.74f;
        [SerializeField] Vector3 lightFit = new Vector3(0.232f, 0.80f, 1.18f);
        [SerializeField] Vector3 mediumFit = new Vector3(0.294f, 0.88f, 1.00f);
        [SerializeField] Vector3 heavyFit = new Vector3(0.435f, 0.96f, 0.82f);

        [Header("Motion")]
        [SerializeField] JetpackPostureSet postureSet;
        [SerializeField] JetpackMotionState motionState;

        [Header("Beauty smoke")]
        [SerializeField, Min(0.1f)] float smokeLifetime = 5f;
        [SerializeField, Range(0.05f, 1f)] float smokeOpacity = 0.88f;
        [SerializeField, Min(0f)] float smokeRate = 42f;

        [Header("Ribbon performance")]
        [SerializeField, Min(10f)] float maxRibbonDistance = 90f;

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
        Camera _viewCamera;
        JetpackPoleSolver _solver;
        int[] _nozzleGlowPodIndices;
        Color _accentHdr = new Color(0.04f, 0.75f, 1f, 1f);
        Color _displayAccent = new Color(0.04f, 0.75f, 1f, 1f);
        float _vaporSnapCooldown;
        bool _wasAboveSnapThreshold;
        float _afterburnerBlend;

        public int PodCount => podPivots != null ? podPivots.Length : 0;
        public float SmokeLifetime => smokeLifetime;
        public float Deployment => _deployment;
        public JetpackPosture CurrentPosture =>
            motionState != null ? motionState.Current.posture : JetpackPosture.Stowed;
        public string ArmorTier => _armorTier;
        public Transform JetpackRoot => jetpackRoot;
        public int PaintedPanelCount => teamPaint != null ? teamPaint.Length : 0;
        public int ActuatorCount => actuatorAnchors != null ? actuatorAnchors.Length : 0;
        public int GroundWashCount => groundWashParticles != null
            ? groundWashParticles.Length : 0;
        public int WingtipVortexCount => wingtipVortices != null
            ? wingtipVortices.Length : 0;
        public int NozzleGlowCount => nozzleGlows != null ? nozzleGlows.Length : 0;
        public float MaxRibbonDistance => maxRibbonDistance;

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
            ParticleSystem[] groundWash,
            RibbonTrail[] ribbonTrails,
            RibbonTrail[] vortices,
            Renderer[] paint,
            Renderer[] accents,
            Renderer[] glowRenderers,
            JetpackMotionState state,
            JetpackPostureSet postures,
            ArtDirectionProfile profile,
            Transform[] anchors,
            Transform[] attaches,
            Transform[] barrels,
            Transform[] pistons)
        {
            jetpackRoot = root;
            podPivots = pivots;
            smokeParticles = smoke;
            heatParticles = heat;
            groundWashParticles = groundWash;
            ribbons = ribbonTrails;
            wingtipVortices = vortices;
            teamPaint = paint;
            teamAccents = accents;
            nozzleGlows = glowRenderers;
            motionState = state;
            postureSet = postures;
            artDirection = profile;
            actuatorAnchors = anchors;
            actuatorAttaches = attaches;
            actuatorBarrels = barrels;
            actuatorPistons = pistons;
            CacheRestPose();
            CacheGroundEffectBindings();
        }

        public void SetVaporSnap(ParticleSystem ps) => vaporSnap = ps;
        public void SetVaporRing(VaporRing ring) => vaporRing = ring;

        void Awake()
        {
            _motor = GetComponent<PlayerMotor>();
            _avatar = GetComponent<PlayerAvatar>();
            _propertyBlock = new MaterialPropertyBlock();
            if (artDirection == null)
                artDirection = Resources.Load<ArtDirectionProfile>(
                    "Data/Presentation/ArtDirection");
            CacheRestPose();
            CacheGroundEffectBindings();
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
            {
                Transform[] nozzles = new Transform[4];
                for (int i = 0; i < nozzles.Length; i++)
                    nozzles[i] = ribbons != null && i < ribbons.Length &&
                        ribbons[i] != null ? ribbons[i].transform.parent : null;
                motionState.Configure(jetpackRoot, nozzles);
            }
            if (jetpackRoot == null || podPivots == null ||
                postureSet == null)
                return;

            if (_solver == null)
                _solver = new JetpackPoleSolver();
            _solver.Configure(
                jetpackRoot, podPivots, postureSet, _dormantPositions);
            _solver.ConfigureActuators(
                actuatorAnchors, actuatorAttaches,
                actuatorBarrels, actuatorPistons);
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
            if (_solver != null && jetpackRoot != null)
                _solver.SetRootRestRotation(jetpackRoot.localRotation);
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
            DriveGroundEffect(thrusting || _motor.Skiing || airBraking);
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
            if (ribbons == null) return;
            float speed01 = motionState != null ? motionState.Current.speed01 : 0f;
            Vector3 velocity = _motor != null ? _motor.Velocity : Vector3.zero;
            float jerkMag = motionState != null ? motionState.Current.jerk.magnitude : 0f;

            // Vapor snap: expanding smoke-ring shockwave on threshold crossing
            const float snapThreshold = 0.42f;
            bool aboveThreshold = speed01 >= snapThreshold;
            if (aboveThreshold && !_wasAboveSnapThreshold && _vaporSnapCooldown <= 0f)
            {
                Vector3 travel = velocity.sqrMagnitude > 0.01f
                    ? velocity.normalized : transform.forward;
                // VaporRing (the procedural cone) is retired in favour of the Vefects
                // shockwave below: at peakAlpha 0.85 the hard-edged 4.8 m shell read as
                // solid plastic rather than condensation. Component and SetVaporRing
                // are left in place so this is a one-line revert.
                if (vaporSnap != null)
                {
                    vaporSnap.transform.position = transform.position;
                    vaporSnap.transform.rotation = Quaternion.LookRotation(travel);
                    vaporSnap.Play(true);
                }
                FxUtil.Spawn("FX_SonicBoom", transform.position,
                    Quaternion.LookRotation(travel), 1f);
                for (int i = 0; i < ribbons.Length; i++)
                    if (ribbons[i] != null) ribbons[i].SetJerk(200f);
                _vaporSnapCooldown = 3f;
            }
            _wasAboveSnapThreshold = aboveThreshold;
            _vaporSnapCooldown = Mathf.Max(0f, _vaporSnapCooldown - Time.deltaTime);

            // Afterburner: continuous ramp at high speed
            float afterburnerTarget = Smoothstep01(0.32f, 0.62f, speed01);
            _afterburnerBlend = Mathf.MoveTowards(
                _afterburnerBlend, afterburnerTarget, Time.deltaTime * 4f);

            bool ribbonsInRange = RibbonsInRange();
            bool ribbonEmission = ribbonsInRange &&
                (emitting || (_motor != null && _motor.Skiing));
            for (int i = 0; i < ribbons.Length; i++)
            {
                RibbonTrail ribbon = ribbons[i];
                if (ribbon == null) continue;
                ribbon.SetMotion(speed01, velocity, PodExhaustDirection(i));
                ribbon.SetJerk(jerkMag);
                ribbon.SetAfterburner(_afterburnerBlend);
                ribbon.SetEmitting(ribbonEmission, clear || !ribbonsInRange);
            }

            if (wingtipVortices == null) return;
            bool vortexEmission = motionState != null &&
                motionState.Current.posture == JetpackPosture.Ski &&
                speed01 >= 0.40f && ribbonsInRange;
            Vector3 wake = -velocity;
            if (wake.sqrMagnitude < 0.01f) wake = -transform.forward;
            wake.Normalize();
            for (int i = 0; i < wingtipVortices.Length; i++)
            {
                RibbonTrail vortex = wingtipVortices[i];
                if (vortex == null) continue;
                vortex.SetMotion(speed01, velocity, wake);
                vortex.SetRollPhaseOffset(i * 90f);
                vortex.SetEmitting(vortexEmission, clear);
            }
        }

        static float Smoothstep01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// World exhaust axis of one gimballed pod. Pods thrust along their local
        /// -Y (see JetpackPoleSolver.CounterVectorLayer), and PrefabForge mounts the
        /// emitter to match, so the stream leaves where the flame is drawn.
        /// </summary>
        Vector3 PodExhaustDirection(int pod)
        {
            Transform pivot = podPivots != null && pod < podPivots.Length
                ? podPivots[pod] : null;
            Vector3 direction = pivot != null ? -pivot.up : -transform.up;
            return direction.sqrMagnitude > 0.000001f
                ? direction.normalized
                : Vector3.down;
        }

        bool RibbonsInRange()
        {
            if (_viewCamera == null) _viewCamera = Camera.main;
            if (_viewCamera == null) return true;
            return (_viewCamera.transform.position - transform.position).sqrMagnitude <=
                maxRibbonDistance * maxRibbonDistance;
        }

        void CacheGroundEffectBindings()
        {
            int count = nozzleGlows != null ? nozzleGlows.Length : 0;
            _nozzleGlowPodIndices = new int[count];
            for (int glowIndex = 0; glowIndex < count; glowIndex++)
            {
                _nozzleGlowPodIndices[glowIndex] = -1;
                Renderer glow = nozzleGlows[glowIndex];
                if (glow == null || podPivots == null) continue;
                for (int pod = 0; pod < podPivots.Length; pod++)
                {
                    if (podPivots[pod] != null &&
                        glow.transform.IsChildOf(podPivots[pod]))
                    {
                        _nozzleGlowPodIndices[glowIndex] = pod;
                        break;
                    }
                }
            }
        }

        void DriveGroundEffect(bool active)
        {
            if (motionState == null) return;
            JetpackMotionState.Snapshot motion = motionState.Current;
            float[] proximity = motion.nozzleGroundProx;
            if (proximity == null || proximity.Length < 4) return;

            if (ribbons != null)
                for (int i = 0; i < ribbons.Length; i++)
                    if (ribbons[i] != null)
                        ribbons[i].SetGroundEffect(i < proximity.Length
                            ? proximity[i] : 0f);

            if (groundWashParticles != null)
            {
                for (int i = 0; i < groundWashParticles.Length; i++)
                {
                    ParticleSystem wash = groundWashParticles[i];
                    if (wash == null) continue;
                    float ground = i < proximity.Length ? proximity[i] : 0f;
                    bool hit = motion.nozzleGroundHits != null &&
                        i < motion.nozzleGroundHits.Length &&
                        motion.nozzleGroundHits[i];
                    if (hit && motion.nozzleGroundPoints != null &&
                        motion.nozzleGroundNormals != null)
                    {
                        Vector3 normal = motion.nozzleGroundNormals[i].normalized;
                        wash.transform.position = motion.nozzleGroundPoints[i] +
                            normal * 0.025f;
                        Vector3 up = Mathf.Abs(Vector3.Dot(normal, Vector3.forward)) > 0.95f
                            ? Vector3.right : Vector3.forward;
                        wash.transform.rotation = Quaternion.LookRotation(normal, up);
                    }

                    var emission = wash.emission;
                    emission.rateOverTime = active && hit
                        ? 72f * ground * ground * Mathf.Lerp(0.55f, 1.25f, motion.speed01)
                        : 0f;
                    if (active && hit && ground > 0.02f)
                    {
                        if (!wash.isPlaying) wash.Play(false);
                    }
                    else if (wash.isPlaying)
                        wash.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                }
            }

            if (nozzleGlows == null || _nozzleGlowPodIndices == null) return;
            float carve01 = motion.posture == JetpackPosture.Ski
                ? Mathf.Clamp(motion.carve / 40f, -1f, 1f)
                : 0f;
            for (int i = 0; i < nozzleGlows.Length; i++)
            {
                Renderer glow = nozzleGlows[i];
                int pod = i < _nozzleGlowPodIndices.Length
                    ? _nozzleGlowPodIndices[i] : -1;
                if (glow == null || pod < 0 || pod >= proximity.Length) continue;
                float multiplier = GroundGlowMultiplier(
                    proximity[pod], carve01, pod);
                multiplier += _afterburnerBlend * 8f;
                glow.GetPropertyBlock(_propertyBlock);
                _propertyBlock.SetColor("_BaseColor", _displayAccent);
                _propertyBlock.SetColor("_EmissionColor", _accentHdr * multiplier);
                glow.SetPropertyBlock(_propertyBlock);
            }
        }

        public static float GroundGlowMultiplier(
            float proximity, float normalizedCarve, int podIndex)
        {
            float side = podIndex == 0 || podIndex == 2 ? -1f : 1f;
            float inboard = Mathf.Max(0f,
                side * Mathf.Clamp(normalizedCarve, -1f, 1f));
            return 3.5f + Mathf.Clamp01(proximity) * 5f + inboard * 1.8f;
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

        void ApplyTeamColor(bool force)
        {
            Team team = _avatar != null ? _avatar.team : Team.Alpha;
            if (!force && team == _appliedTeam) return;
            _appliedTeam = team;

            Color paint = artDirection != null
                ? artDirection.ArmorPrimary(team)
                : TeamUtil.BodyPaintColor(team);
            Color accent = team == Team.Neutral
                ? TeamUtil.AccentColor(team)
                : artDirection != null
                    ? artDirection.TeamAccent(team)
                    : TeamUtil.AccentColor(team);
            Color displayAccent = NormalizeHdrColor(accent);
            _accentHdr = accent;
            _displayAccent = displayAccent;
            Color hot = Color.Lerp(displayAccent, Color.white, 0.46f);
            Color smoke = Color.Lerp(displayAccent, Color.white, 0.20f);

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
                    _propertyBlock.SetColor("_BaseColor", displayAccent);
                    _propertyBlock.SetColor("_EmissionColor", accent * 3.5f);
                    renderer.SetPropertyBlock(_propertyBlock);
                }
            }

            TintParticles(smokeParticles, smoke, smokeOpacity, smokeLifetime);
            TintParticles(heatParticles, hot, 1f, 0f);
            TintParticles(groundWashParticles, displayAccent, 0.58f, 0f);
            if (ribbons != null)
                foreach (RibbonTrail ribbon in ribbons)
                    if (ribbon != null) ribbon.SetTeamColor(accent);
            if (wingtipVortices != null)
                foreach (RibbonTrail vortex in wingtipVortices)
                    if (vortex != null) vortex.SetTeamColor(accent);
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
                    new GradientAlphaKey(opacity * 0.62f, 0.18f),
                    new GradientAlphaKey(opacity * 0.18f, 0.52f),
                    new GradientAlphaKey(0f, 0.82f),
                });
            return gradient;
        }

        static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        static Color NormalizeHdrColor(Color color)
        {
            float max = Mathf.Max(color.r, Mathf.Max(color.g, color.b));
            if (max > 1f) color /= max;
            color.a = 1f;
            return color;
        }
    }
}
