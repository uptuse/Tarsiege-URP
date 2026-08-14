using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege
{
    [Serializable]
    public sealed class JetpackRigBinding
    {
        public JetpackArmorTier tier;
        public Transform rigRoot;
        public Transform[] podPivots = new Transform[0];
        public Transform[] nozzleTransforms = new Transform[0];
        public Transform[] telescopingStages = new Transform[0];
        public Transform[] skiElements = new Transform[0];
        public Transform[] retractableTips = new Transform[0];
        public ParticleSystem[] smokeParticles = new ParticleSystem[0];
        public ParticleSystem[] heatParticles = new ParticleSystem[0];
        public ParticleSystem[] groundWashParticles = new ParticleSystem[0];
        public RibbonTrail[] ribbons = new RibbonTrail[0];
        public RibbonTrail[] wingtipVortices = new RibbonTrail[0];
        public Renderer[] teamPaint = new Renderer[0];
        public Renderer[] teamAccents = new Renderer[0];
        public Renderer[] nozzleGlows = new Renderer[0];
        public Transform[] actuatorAnchors = new Transform[0];
        public Transform[] actuatorAttaches = new Transform[0];
        public Transform[] actuatorBarrels = new Transform[0];
        public Transform[] actuatorPistons = new Transform[0];
    }

    /// <summary>
    /// Drives the selected armor tier's articulated movement rig from real motion state.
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
        static readonly Vector2[] SkiProbeOffsets =
        {
            Vector2.zero,
            Vector2.right,
            Vector2.left,
            Vector2.up,
            Vector2.down
        };

        [Header("Authored rig")]
        [SerializeField] Transform jetpackRoot;
        [SerializeField] JetpackRigBinding[] armorRigs = new JetpackRigBinding[0];
        Transform[] podPivots = new Transform[0];
        ParticleSystem[] smokeParticles = new ParticleSystem[0];
        ParticleSystem[] heatParticles = new ParticleSystem[0];
        ParticleSystem[] groundWashParticles = new ParticleSystem[0];
        [SerializeField] ParticleSystem vaporSnap;
        [SerializeField] VaporRing vaporRing;
        RibbonTrail[] ribbons = new RibbonTrail[0];
        RibbonTrail[] wingtipVortices = new RibbonTrail[0];
        Renderer[] teamPaint = new Renderer[0];
        Renderer[] teamAccents = new Renderer[0];
        Renderer[] nozzleGlows = new Renderer[0];
        [SerializeField] ArtDirectionProfile artDirection;
        Transform[] actuatorAnchors = new Transform[0];
        Transform[] actuatorAttaches = new Transform[0];
        Transform[] actuatorBarrels = new Transform[0];
        Transform[] actuatorPistons = new Transform[0];

        [Header("Armor fit")]
        [SerializeField, Range(0.5f, 0.9f)] float shoulderBladeHeight = 0.70f;
        // (absolute rear depth, absolute root scale, motion character). These are
        // the locked production-viewer fits, including its 0.88 base scale.
        [SerializeField] Vector3 lightFit = new Vector3(0.252f, 0.8888f, 1.18f);
        [SerializeField] Vector3 mediumFit = new Vector3(0.212f, 0.88f, 1.00f);
        [SerializeField] Vector3 heavyFit = new Vector3(0.322f, 1.452f, 0.82f);
        [SerializeField] float lightVerticalOffset = -0.20f;
        [SerializeField] float mediumVerticalOffset = -0.09f;
        [SerializeField] float heavyVerticalOffset = 0.25f;
        [SerializeField, Min(0f)] float heavySkiUpperLift = 0.13f;
        // Ski board radius, per tier. This used to be one dead branch —
        // `elements.Length >= 4 ? 0.36f : 0.22f` — but every tier ships exactly two
        // ski rotors (Light 4 pods/2 rotors, Medium 4/2, Heavy 2/2), so the 0.36
        // arm never ran and all three classes skied on the same 0.22 m bar. Sized
        // off the class capsule radius (Light 0.40 / Medium 0.45 / Heavy 0.55) so
        // the board reads as something the character stands ON rather than a disc
        // buried inside the collider.
        [SerializeField, Min(0.1f)] float lightSkiBoardRadius = 0.46f;
        [SerializeField, Min(0.1f)] float mediumSkiBoardRadius = 0.52f;
        [SerializeField, Min(0.1f)] float heavySkiBoardRadius = 0.63f;

        [Header("Motion")]
        [SerializeField] JetpackPostureSet postureSet;
        [SerializeField] JetpackMotionState motionState;

        [Header("Ski terrain suspension")]
        // The rotor's thickest deployed rail is ~5 cm. Four centimetres keeps its
        // underside clear while leaving the CharacterController root visibly above
        // the electrical board instead of embedding the ankles in it.
        [SerializeField, Min(0.01f)] float skiSurfaceClearance = 0.04f;
        [SerializeField, Min(0.1f)] float skiProbeRadius = 0.52f;
        [SerializeField, Min(0.1f)] float skiProbeUp = 0.85f;
        [SerializeField, Min(0.2f)] float skiProbeDown = 2.25f;
        [SerializeField, Range(0f, 55f)] float skiMaxTerrainTilt = 34f;
        // 18 -> 55. Playtest: "I moved to the left and the board was still to the right."
        // This is the SmoothDamp rate for the board centre, so a low value lets the board
        // trail the player laterally during a strafe or carve. The board is bolted to the
        // character, not towed by it — it should track hard and only smooth terrain.
        [SerializeField, Min(0.1f)] float skiTerrainFollow = 55f;
        [SerializeField, Min(0.05f)] float skiFallbackBelowFeet = 0.34f;

        [Header("Ski magnetic recovery")]
        [SerializeField, Min(0.1f)] float skiReturnDuration = 0.88f;
        [SerializeField, Min(0.1f)] float skiReturnTrailDistance = 0.72f;
        [SerializeField, Min(0.1f)] float skiReturnTrailHeight = 0.88f;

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
        float _armorVerticalOffset;
        float _motionCharacter;
        Team _appliedTeam = (Team)(-1);
        MaterialPropertyBlock _propertyBlock;
        Camera _viewCamera;
        JetpackPoleSolver _solver;
        JetpackRigBinding _activeRig;
        JetpackArmorTier _activeTier = JetpackArmorTier.Medium;
        float _skiBoardRadius = 0.52f;
        Vector3[] _skiRestLocalPositions = new Vector3[0];
        Quaternion[] _skiRestLocalRotations = new Quaternion[0];
        Vector3[] _skiReturnWorldPositions = new Vector3[0];
        Quaternion[] _skiReturnWorldRotations = new Quaternion[0];
        Vector3[] _tipRestScales = new Vector3[0];
        Vector3[] _telescopingStageRestLocalPositions = new Vector3[0];
        Vector3[] _telescopingNozzleRestLocalPositions = new Vector3[0];
        float[] _telescopingCollapseDistances = new float[0];
        float _skiBlend;
        float _skiSpinAngle;
        float _skiReturnElapsed;
        float _skiReturnStartBlend;
        Vector3 _skiBoardCenter;
        Vector3 _skiBoardCenterVelocity;
        Vector3 _skiBoardNormal = Vector3.up;
        bool _skiBoardInitialized;
        bool _skiSurfaceContact;
        readonly Vector3[] _skiContactPoints = new Vector3[5];
        bool _wasSkiTarget;
        bool _releaseNotified;
        bool _returnPending;
        int[] _nozzleGlowPodIndices;
        Color _accentHdr = new Color(0.04f, 0.75f, 1f, 1f);
        Color _armorEmissive = new Color(0.04f, 0.75f, 1f, 1f);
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
        public float ArmorDepth => _armorDepth;
        public float ArmorScale => _armorScale;
        public float ArmorVerticalOffset => _armorVerticalOffset;
        public float SkiUpperLift => _solver != null ? _solver.SkiUpperLift : 0f;
        public int SkiRotorCount => _activeRig != null &&
            _activeRig.skiElements != null ? _activeRig.skiElements.Length : 0;
        public int TelescopingStageCount => _activeRig != null &&
            _activeRig.telescopingStages != null
                ? _activeRig.telescopingStages.Length : 0;
        public float SkiDeployment01 => _skiBlend;
        public bool SkiDeployed => _skiBlend >= 0.999f;
        public Vector3 SkiBoardCenter => _skiBoardCenter;
        public Vector3 SkiBoardNormal => _skiBoardNormal;
        /// <summary>
        /// Deployed board radius for the ACTIVE armor tier. Anything drawing on the
        /// board (the electric rim) must read this rather than carry its own constant —
        /// a fixed radius put the rim inside Heavy's own 0.55 m capsule.
        /// </summary>
        public float SkiBoardRadius => _skiBoardRadius;
        public bool SkiSurfaceContact => _skiSurfaceContact;
        public Transform ThirdPersonJetpackRoot => jetpackRoot;

        public event Action SkiLaunchStarted;
        public event Action SkiReleased;
        public event Action SkiReturnStarted;
        public event Action SkiReseated;

        /// <summary>Immediate refresh hook for team swaps and loadout previews.</summary>
        public void RefreshTeamMaterials()
        {
            if (_avatar == null) _avatar = GetComponent<PlayerAvatar>();
            if (_propertyBlock == null) _propertyBlock = new MaterialPropertyBlock();
            ApplyTeamColor(true);
        }

        public void Configure(
            Transform root,
            JetpackRigBinding[] rigs,
            JetpackMotionState state,
            JetpackPostureSet postures,
            ArtDirectionProfile profile)
        {
            jetpackRoot = root;
            armorRigs = rigs;
            motionState = state;
            postureSet = postures;
            artDirection = profile;
            BindRig(JetpackArmorTier.Medium);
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
            BindRig(_activeTier);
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

        void BindRig(JetpackArmorTier tier)
        {
            ResetTelescopingPose();
            _activeTier = tier;
            _activeRig = null;
            if (armorRigs != null)
            {
                for (int i = 0; i < armorRigs.Length; i++)
                {
                    if (armorRigs[i] == null || armorRigs[i].tier != tier) continue;
                    _activeRig = armorRigs[i];
                    break;
                }
            }

            podPivots = _activeRig != null ? _activeRig.podPivots : new Transform[0];
            smokeParticles = _activeRig != null
                ? _activeRig.smokeParticles : new ParticleSystem[0];
            heatParticles = _activeRig != null
                ? _activeRig.heatParticles : new ParticleSystem[0];
            groundWashParticles = _activeRig != null
                ? _activeRig.groundWashParticles : new ParticleSystem[0];
            ribbons = _activeRig != null ? _activeRig.ribbons : new RibbonTrail[0];
            wingtipVortices = _activeRig != null
                ? _activeRig.wingtipVortices : new RibbonTrail[0];
            teamPaint = _activeRig != null ? _activeRig.teamPaint : new Renderer[0];
            teamAccents = _activeRig != null ? _activeRig.teamAccents : new Renderer[0];
            nozzleGlows = _activeRig != null ? _activeRig.nozzleGlows : new Renderer[0];
            actuatorAnchors = _activeRig != null
                ? _activeRig.actuatorAnchors : new Transform[0];
            actuatorAttaches = _activeRig != null
                ? _activeRig.actuatorAttaches : new Transform[0];
            actuatorBarrels = _activeRig != null
                ? _activeRig.actuatorBarrels : new Transform[0];
            actuatorPistons = _activeRig != null
                ? _activeRig.actuatorPistons : new Transform[0];

            CacheRestPose();
            CacheSkiBindings();
            CacheTelescopingBindings();
            CacheGroundEffectBindings();
            _appliedTeam = (Team)(-1);
            EnsureSolver();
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

        void CacheSkiBindings()
        {
            Transform[] elements = _activeRig != null && _activeRig.skiElements != null
                ? _activeRig.skiElements
                : new Transform[0];
            _skiRestLocalPositions = new Vector3[elements.Length];
            _skiRestLocalRotations = new Quaternion[elements.Length];
            _skiReturnWorldPositions = new Vector3[elements.Length];
            _skiReturnWorldRotations = new Quaternion[elements.Length];
            for (int i = 0; i < elements.Length; i++)
            {
                if (elements[i] == null) continue;
                _skiRestLocalPositions[i] = elements[i].localPosition;
                _skiRestLocalRotations[i] = elements[i].localRotation;
            }

            Transform[] tips = _activeRig != null && _activeRig.retractableTips != null
                ? _activeRig.retractableTips
                : new Transform[0];
            _tipRestScales = new Vector3[tips.Length];
            for (int i = 0; i < tips.Length; i++)
                if (tips[i] != null) _tipRestScales[i] = tips[i].localScale;
            _skiBlend = 0f;
            _skiSpinAngle = 0f;
            _skiBoardInitialized = false;
            _skiSurfaceContact = false;
            _skiBoardCenterVelocity = Vector3.zero;
        }


        void CacheTelescopingBindings()
        {
            Transform[] stages = _activeRig != null &&
                _activeRig.telescopingStages != null
                ? _activeRig.telescopingStages
                : new Transform[0];
            Transform[] nozzles = _activeRig != null &&
                _activeRig.nozzleTransforms != null
                ? _activeRig.nozzleTransforms
                : new Transform[0];

            _telescopingStageRestLocalPositions = new Vector3[stages.Length];
            _telescopingNozzleRestLocalPositions = new Vector3[stages.Length];
            _telescopingCollapseDistances = new float[stages.Length];
            for (int i = 0; i < stages.Length; i++)
            {
                if (stages[i] != null)
                    _telescopingStageRestLocalPositions[i] = stages[i].localPosition;
                if (i >= nozzles.Length || nozzles[i] == null) continue;

                _telescopingNozzleRestLocalPositions[i] = nozzles[i].localPosition;
                // The nozzle is the authored end of the lower rail. Moving it inward
                // by half that extension makes the parked silhouette half as long,
                // while leaving the fixed receiver and joint hardware untouched.
                _telescopingCollapseDistances[i] =
                    Mathf.Abs(nozzles[i].localPosition.y) * 0.5f;
            }
        }

        void ResetTelescopingPose()
        {
            if (_activeRig == null) return;
            Transform[] stages = _activeRig.telescopingStages;
            Transform[] nozzles = _activeRig.nozzleTransforms;
            if (stages == null) return;

            for (int i = 0; i < stages.Length; i++)
            {
                if (stages[i] != null &&
                    i < _telescopingStageRestLocalPositions.Length)
                    stages[i].localPosition =
                        _telescopingStageRestLocalPositions[i];
                if (nozzles != null && i < nozzles.Length &&
                    nozzles[i] != null &&
                    i < _telescopingNozzleRestLocalPositions.Length)
                    nozzles[i].localPosition =
                        _telescopingNozzleRestLocalPositions[i];
            }
        }

        void DriveTelescopingDeployment()
        {
            if (_activeRig == null ||
                _activeRig.telescopingStages == null)
                return;

            Transform[] stages = _activeRig.telescopingStages;
            Transform[] nozzles = _activeRig.nozzleTransforms;
            float deploy01 = Mathf.SmoothStep(
                0f, 1f, Mathf.Clamp01(_deployment));

            for (int i = 0; i < stages.Length; i++)
            {
                if (i >= _telescopingCollapseDistances.Length) break;
                float inward = _telescopingCollapseDistances[i] *
                    (1f - deploy01);

                if (stages[i] != null &&
                    i < _telescopingStageRestLocalPositions.Length)
                {
                    Vector3 stagePosition =
                        _telescopingStageRestLocalPositions[i];
                    stagePosition.y += inward;
                    stages[i].localPosition = stagePosition;
                }

                if (nozzles != null && i < nozzles.Length &&
                    nozzles[i] != null &&
                    i < _telescopingNozzleRestLocalPositions.Length)
                {
                    Vector3 nozzlePosition =
                        _telescopingNozzleRestLocalPositions[i];
                    nozzlePosition.y += inward;
                    nozzles[i].localPosition = nozzlePosition;
                }
            }
        }


        void DriveSkiDeployment(float dt)
        {
            bool skiing = motionState != null &&
                           motionState.Current.posture == JetpackPosture.Ski;
            if (skiing && !_wasSkiTarget)
            {
                _releaseNotified = false;
                _returnPending = false;
                _skiReturnElapsed = 0f;
                SkiLaunchStarted?.Invoke();
            }
            else if (!skiing && _wasSkiTarget)
            {
                _returnPending = true;
                _skiReturnElapsed = 0f;
                _skiReturnStartBlend = _skiBlend;
                CaptureSkiReturnPose();
                SkiReturnStarted?.Invoke();
            }
            _wasSkiTarget = skiing;
            float return01 = 0f;
            if (skiing)
            {
                _skiBlend = Mathf.MoveTowards(_skiBlend, 1f, dt / 0.65f);
            }
            else if (_returnPending)
            {
                _skiReturnElapsed += Mathf.Max(0f, dt);
                return01 = Mathf.Clamp01(
                    _skiReturnElapsed / Mathf.Max(0.01f, skiReturnDuration));
                float easedReturn = return01 * return01 * (3f - 2f * return01);
                _skiBlend = Mathf.Lerp(_skiReturnStartBlend, 0f, easedReturn);
            }
            else
            {
                _skiBlend = 0f;
            }

            Transform[] tips = _activeRig != null ? _activeRig.retractableTips : null;
            float retract = Smoothstep01(0f, 0.24f, _skiBlend);
            if (tips != null)
            {
                for (int i = 0; i < tips.Length; i++)
                {
                    if (tips[i] == null || i >= _tipRestScales.Length) continue;
                    Vector3 scale = _tipRestScales[i];
                    scale.y *= 1f - retract * 0.94f;
                    tips[i].localScale = scale;
                }
            }

            Transform[] elements = _activeRig != null ? _activeRig.skiElements : null;
            if (elements == null || elements.Length == 0) return;
            float release = Smoothstep01(0.24f, 0.68f, _skiBlend);
            float spin = Smoothstep01(0.58f, 1f, _skiBlend);
            if (spin > 0f)
            {
                // Fast enough to read as a SURFACE rather than two visible arms — the
                // rails are supposed to spin up into a platform the character stands on.
                // Playtest at 2880: "I can still see the wing / spindles."
                //
                // The ceiling is an ALIAS limit, not a taste one, and it is frame-rate
                // dependent: two rails 180 degrees apart repeat their silhouette every
                // half turn, so once per-frame rotation approaches 90 degrees the spin
                // starts reading slow or reversed. That bound is now computed from the
                // actual frame time rather than assumed at 60 fps — at 30 fps a fixed
                // 4320 would alias, at 120 fps it leaves speed unused.
                float aliasCeiling = dt > 0.0001f ? 75f / dt : 4500f;
                _skiSpinAngle = Mathf.Repeat(
                    _skiSpinAngle +
                    dt * Mathf.Min(Mathf.Lerp(2160f, 4320f, spin), aliasCeiling), 360f);
            }

            UpdateSkiSurface(dt);
            Vector3 up = _skiBoardNormal;
            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, up).normalized;
            if (forward.sqrMagnitude < 0.5f) forward = Vector3.forward;
            Vector3 center = _skiBoardCenter;

            float radius = _skiBoardRadius;
            for (int i = 0; i < elements.Length; i++)
            {
                Transform element = elements[i];
                if (element == null || element.parent == null ||
                    i >= _skiRestLocalPositions.Length) continue;
                Vector3 restPosition = element.parent.TransformPoint(
                    _skiRestLocalPositions[i]);
                Quaternion restRotation = element.parent.rotation *
                    _skiRestLocalRotations[i];

                if (_returnPending)
                {
                    float returnSide = (i & 1) == 0 ? -1f : 1f;
                    Vector3 trail = transform.position - transform.forward *
                        skiReturnTrailDistance + Vector3.up * skiReturnTrailHeight +
                        transform.right * returnSide * 0.18f;
                    Vector3 start = i < _skiReturnWorldPositions.Length
                        ? _skiReturnWorldPositions[i] : element.position;
                    Quaternion startRotation = i < _skiReturnWorldRotations.Length
                        ? _skiReturnWorldRotations[i] : element.rotation;
                    Vector3 position = EvaluateSkiRecoveryPosition(
                        start, trail, restPosition, return01);
                    Quaternion trailRotation = Quaternion.LookRotation(
                        -transform.forward, Vector3.up);
                    Quaternion rotation = return01 < 0.65f
                        ? Quaternion.Slerp(startRotation, trailRotation,
                            Smoothstep01(0f, 0.65f, return01))
                        : Quaternion.Slerp(trailRotation, restRotation,
                            Smoothstep01(0.65f, 1f, return01));
                    element.SetPositionAndRotation(position, rotation);
                    continue;
                }

                if (release <= 0f)
                {
                    element.localPosition = _skiRestLocalPositions[i];
                    element.localRotation = _skiRestLocalRotations[i];
                    continue;
                }

                // One rigid board: every rail carries the SAME spin angle and sits in
                // the SAME plane, so the deployed rotor holds its 180 degree spacing
                // and reads as one disc under the feet.
                //
                // This used to be `spinDirection = (i & 1) == 0 ? 1f : -1f` plus a
                // `up * ((i & 1) * 0.018f)` stagger. With exactly two rails on every
                // tier that made them counter-rotate and scissor past each other twice
                // per revolution, 1.8 cm out of plane — the board visibly came apart
                // and flapped. Do not reintroduce a per-element spin sign here.
                float baseAngle = 45f + i * (360f / elements.Length);
                Vector3 direction = Quaternion.AngleAxis(
                    baseAngle + _skiSpinAngle, up) * forward;

                // Pivots sit on the RIM at _skiBoardRadius and the rails point INWARD,
                // spanning rim-to-centre. Two rails 180 degrees apart sweeping that span
                // at speed is what makes the platform: the swept area is the whole disc,
                // not an annulus, so there is a surface to stand on rather than a
                // propeller with a hole in the middle.
                //
                // Rail geometry hangs along the deploy node's local -Y. LookRotation's
                // first argument is +Z and its second is +Y, so LookRotation(up, direction)
                // maps local +Y to `direction` and therefore local -Y to -direction:
                // inward. The previous LookRotation(up, -direction) pointed every rail
                // radially outward, which put the mass outside the disc and left the
                // middle empty.
                //
                // DESIGN RULING (2026-08-10): the board does NOT hover, and the player
                // does NOT ride higher on it. The fiction is that the spin generates an
                // anti-friction cushion, but that is sold by the EFFECT — the electric
                // rim and ground contact — never by moving the character. Ride height
                // during ski is a server-authoritative movement property and changing it
                // is a feel change, not a presentation one. Do not add a hover gap here.
                Vector3 targetPosition = center + direction * radius;
                Quaternion targetRotation = Quaternion.LookRotation(up, direction);

                // The release travels down the clear space behind the avatar before
                // moving under the feet. It never cuts through the torso or legs.
                float side = (i & 1) == 0 ? -1f : 1f;
                Vector3 launchTrail = transform.position - transform.forward *
                    skiReturnTrailDistance + Vector3.up * 0.62f +
                    transform.right * side * 0.18f;
                Vector3 launchPosition = release < 0.48f
                    ? Vector3.Lerp(restPosition, launchTrail,
                        Smoothstep01(0f, 0.48f, release))
                    : Vector3.Lerp(launchTrail, targetPosition,
                        Smoothstep01(0.48f, 1f, release));
                Quaternion launchRotation = Quaternion.Slerp(
                    restRotation, targetRotation, release);
                element.SetPositionAndRotation(
                    launchPosition, launchRotation);
            }
            if (skiing && !_releaseNotified && _skiBlend >= 0.68f)
            {
                _releaseNotified = true;
                SkiReleased?.Invoke();
            }
            if (!skiing && _returnPending && return01 >= 1f)
            {
                _returnPending = false;
                _skiBlend = 0f;
                RestoreSkiRestPose();
                SkiReseated?.Invoke();
            }
        }

        void CaptureSkiReturnPose()
        {
            Transform[] elements = _activeRig != null ? _activeRig.skiElements : null;
            if (elements == null) return;
            if (_skiReturnWorldPositions == null ||
                _skiReturnWorldPositions.Length != elements.Length)
            {
                _skiReturnWorldPositions = new Vector3[elements.Length];
                _skiReturnWorldRotations = new Quaternion[elements.Length];
            }
            for (int i = 0; i < elements.Length; i++)
            {
                if (elements[i] == null) continue;
                _skiReturnWorldPositions[i] = elements[i].position;
                _skiReturnWorldRotations[i] = elements[i].rotation;
            }
        }

        void RestoreSkiRestPose()
        {
            Transform[] elements = _activeRig != null ? _activeRig.skiElements : null;
            if (elements == null) return;
            for (int i = 0; i < elements.Length; i++)
            {
                if (elements[i] == null || i >= _skiRestLocalPositions.Length) continue;
                elements[i].localPosition = _skiRestLocalPositions[i];
                elements[i].localRotation = _skiRestLocalRotations[i];
            }
        }

        void UpdateSkiSurface(float dt)
        {
            Vector3 worldUp = Vector3.up;
            Vector3 planarForward = Vector3.ProjectOnPlane(
                transform.forward, worldUp).normalized;
            if (planarForward.sqrMagnitude < 0.5f) planarForward = Vector3.forward;
            Vector3 planarRight = Vector3.Cross(worldUp, planarForward).normalized;
            Vector3 baseCenter = transform.position -
                worldUp * skiFallbackBelowFeet;

            Vector3 normalSum = Vector3.zero;
            int hitCount = 0;
            for (int i = 0; i < SkiProbeOffsets.Length; i++)
            {
                Vector2 sample = SkiProbeOffsets[i];
                Vector3 offset = (planarRight * sample.x +
                                  planarForward * sample.y) * skiProbeRadius;
                Vector3 origin = transform.position + offset +
                    worldUp * skiProbeUp;
                if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit,
                        skiProbeUp + skiProbeDown, GameLayers.GroundMask,
                        QueryTriggerInteraction.Ignore))
                    continue;
                _skiContactPoints[hitCount++] = hit.point;
                normalSum += hit.normal;
            }

            _skiSurfaceContact = hitCount > 0;
            Vector3 targetNormal = hitCount > 0
                ? normalSum.normalized : Vector3.up;
            targetNormal = ConstrainSurfaceNormal(
                targetNormal, skiMaxTerrainTilt);
            Vector3 targetCenter = hitCount > 0
                ? FitSkiBoardCenter(
                    baseCenter, targetNormal, _skiContactPoints,
                    hitCount, skiSurfaceClearance)
                : baseCenter;

            if (!_skiBoardInitialized)
            {
                _skiBoardCenter = targetCenter;
                _skiBoardNormal = targetNormal;
                _skiBoardCenterVelocity = Vector3.zero;
                _skiBoardInitialized = true;
                return;
            }

            float smoothTime = 1f / Mathf.Max(0.1f, skiTerrainFollow);
            _skiBoardCenter = Vector3.SmoothDamp(
                _skiBoardCenter, targetCenter, ref _skiBoardCenterVelocity,
                smoothTime, Mathf.Infinity, Mathf.Max(0f, dt));
            _skiBoardNormal = Vector3.Slerp(
                _skiBoardNormal, targetNormal,
                MathsUtil.ExpDamp(skiTerrainFollow, Mathf.Max(0f, dt))).normalized;
            if (hitCount > 0)
                _skiBoardCenter = EnsureSkiBoardClearance(
                    _skiBoardCenter, _skiBoardNormal, _skiContactPoints,
                    hitCount, skiSurfaceClearance);
        }

        public static Vector3 ConstrainSurfaceNormal(
            Vector3 normal, float maxTiltDegrees)
        {
            if (normal.sqrMagnitude < 0.000001f) return Vector3.up;
            normal.Normalize();
            float angle = Vector3.Angle(Vector3.up, normal);
            if (angle <= Mathf.Max(0f, maxTiltDegrees)) return normal;
            return Vector3.Slerp(
                Vector3.up, normal,
                Mathf.Max(0f, maxTiltDegrees) / Mathf.Max(0.001f, angle)).normalized;
        }

        public static Vector3 FitSkiBoardCenter(
            Vector3 baseCenter,
            Vector3 surfaceNormal,
            Vector3[] contactPoints,
            int contactCount,
            float clearance)
        {
            if (contactPoints == null || contactCount <= 0)
                return baseCenter;
            Vector3 normal = surfaceNormal.sqrMagnitude > 0.000001f
                ? surfaceNormal.normalized : Vector3.up;
            int count = Mathf.Min(contactCount, contactPoints.Length);
            float highestPlane = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
                highestPlane = Mathf.Max(
                    highestPlane, Vector3.Dot(contactPoints[i], normal));
            float denominator = Mathf.Max(0.15f, Vector3.Dot(Vector3.up, normal));
            float lift = (highestPlane + Mathf.Max(0f, clearance) -
                          Vector3.Dot(baseCenter, normal)) / denominator;
            return baseCenter + Vector3.up * lift;
        }

        public static Vector3 EnsureSkiBoardClearance(
            Vector3 center,
            Vector3 surfaceNormal,
            Vector3[] contactPoints,
            int contactCount,
            float clearance)
        {
            Vector3 fitted = FitSkiBoardCenter(
                center, surfaceNormal, contactPoints, contactCount, clearance);
            return fitted.y > center.y ? fitted : center;
        }

        public static Vector3 EvaluateSkiRecoveryPosition(
            Vector3 releasePosition,
            Vector3 behindBodyWaypoint,
            Vector3 latchPosition,
            float normalizedTime)
        {
            float t = Mathf.Clamp01(normalizedTime);
            Vector3 lowBehind = new Vector3(
                behindBodyWaypoint.x,
                releasePosition.y,
                behindBodyWaypoint.z);
            if (t < 0.30f)
            {
                float retreat = Mathf.SmoothStep(0f, 1f, t / 0.30f);
                return Vector3.Lerp(releasePosition, lowBehind, retreat);
            }
            if (t < 0.65f)
            {
                float rise = Mathf.SmoothStep(0f, 1f, (t - 0.30f) / 0.35f);
                return Vector3.Lerp(lowBehind, behindBodyWaypoint, rise);
            }
            float latch = Mathf.SmoothStep(0f, 1f, (t - 0.65f) / 0.35f);
            return Vector3.Lerp(behindBodyWaypoint, latchPosition, latch);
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
                Transform[] nozzles = _activeRig != null &&
                    _activeRig.nozzleTransforms != null
                    ? _activeRig.nozzleTransforms
                    : new Transform[0];
                motionState.Configure(jetpackRoot, nozzles);
            }
            if (jetpackRoot == null || podPivots == null ||
                postureSet == null)
                return;

            if (_solver == null)
                _solver = new JetpackPoleSolver();
            _solver.Configure(
                jetpackRoot, podPivots, postureSet, _dormantPositions, _activeTier);
            _solver.ConfigureActuators(
                actuatorAnchors, actuatorAttaches,
                actuatorBarrels, actuatorPistons);
            _solver.SetSkiUpperLift(
                _armorTier == "Heavy" ? heavySkiUpperLift : 0f);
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
            {
                fit = lightFit;
                _skiBoardRadius = lightSkiBoardRadius;
                BindRig(JetpackArmorTier.Light);
            }
            else if (_armorTier.Equals("Heavy", System.StringComparison.OrdinalIgnoreCase))
            {
                fit = heavyFit;
                _skiBoardRadius = heavySkiBoardRadius;
                BindRig(JetpackArmorTier.Heavy);
            }
            else
            {
                _armorTier = "Medium";
                fit = mediumFit;
                _skiBoardRadius = mediumSkiBoardRadius;
                BindRig(JetpackArmorTier.Medium);
            }

            _armorDepth = fit.x;
            _armorScale = fit.y;
            _armorVerticalOffset = _armorTier == "Light"
                ? lightVerticalOffset
                : _armorTier == "Heavy"
                    ? heavyVerticalOffset
                    : mediumVerticalOffset;
            _motionCharacter = fit.z;
            if (_solver == null) EnsureSolver();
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
            if (armorRigs == null) return;
            for (int i = 0; i < armorRigs.Length; i++)
            {
                JetpackRigBinding rig = armorRigs[i];
                if (rig == null || rig.rigRoot == null) continue;
                rig.rigRoot.gameObject.SetActive(rig == _activeRig);
            }
        }

        void ApplyProfileGeometry()
        {
            if (jetpackRoot != null)
                jetpackRoot.localScale = Vector3.one * _armorScale;
            if (_solver != null)
                _solver.SetSkiUpperLift(
                    _armorTier == "Heavy" ? heavySkiUpperLift : 0f);
            if (_authoredDormantPositions == null || _dormantPositions == null)
                return;

            for (int i = 0; i < _dormantPositions.Length; i++)
            {
                Vector3 authored = _authoredDormantPositions[i];
                _dormantPositions[i] = authored;
                if (podPivots != null && i < podPivots.Length &&
                    podPivots[i] != null)
                    podPivots[i].localPosition = _dormantPositions[i];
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
                // Viewer-calibrated fallback shared by all three armor imports.
                float y = 1.442f + _armorVerticalOffset;
                jetpackRoot.localPosition = new Vector3(0f, y, -_armorDepth);
                jetpackRoot.localRotation = Quaternion.identity;
                return;
            }

            Vector3 up = (_torsoNeck.position - _torsoChest.position).normalized;
            Vector3 right = (_torsoRightArm.position - _torsoLeftArm.position).normalized;
            Vector3 forward = Vector3.Cross(right, up).normalized;
            if (Vector3.Dot(forward, transform.forward) < 0f) forward = -forward;
            if (up.sqrMagnitude < 0.5f || forward.sqrMagnitude < 0.5f) return;

            // Calibrate in the ThirdPersonBody frame so the reviewed centimetre
            // offsets remain exact across FBXs with very different humanoid bone
            // proportions. Reparenting this world point to UpperChest afterwards
            // makes it inherit every locomotion/fly animation without frame chasing.
            Transform bodyFrame = FindDeep(transform, "ThirdPersonBody");
            Vector3 mountPosition = bodyFrame != null
                ? bodyFrame.TransformPoint(new Vector3(
                    0f, 1.442f + _armorVerticalOffset, -_armorDepth))
                : Vector3.Lerp(_torsoChest.position, _torsoNeck.position,
                    shoulderBladeHeight) + up * _armorVerticalOffset -
                  forward * _armorDepth;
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
            DriveTelescopingDeployment();
            DriveSkiDeployment(Time.deltaTime);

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
            // Wingtip vortices are OFF. They only ever emitted in Ski posture above
            // speed01 0.40, and that is exactly the "strings coming out of the wings"
            // in the playtest report: two trails per pod (Light 4, Medium 4, Heavy 2)
            // streaming off rails that are supposed to be a solid board under the feet.
            // Plumbing and the authored RibbonTrail children stay so this is a one-line
            // revert, matching how VaporRing was retired above.
            const bool vortexEmission = false;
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
            if (proximity == null || proximity.Length == 0) return;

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
            Color displayAccent = AdultJetpackAccent(accent);
            _accentHdr = displayAccent * 0.68f;
            _accentHdr.a = 1f;
            _displayAccent = displayAccent;

            // Armour emissive takes its HUE from the muted display accent and its MAGNITUDE from
            // art direction. Deriving both from displayAccent is what made the armour accent
            // unable to bloom: the authored HDR accents peak at 6.0, NormalizeHdrColor divides
            // that away, and x0.42 x0.68 x1.35 landed the result at 0.33 against a 1.2 bloom
            // threshold. The nozzle glows hid the bug — they multiply _accentHdr by 3.5-16.5 and
            // always crossed — so the one channel with enough area to read at 200 m was the only
            // one that never haloed. Scaled separately here rather than by raising _accentHdr,
            // because that field also feeds the nozzles and they are already correct.
            _armorEmissive = ScaleToPeak(_accentHdr, artDirection != null
                ? artDirection.armorAccentEmissive
                : ArtDirectionProfile.DefaultArmorAccentEmissive);
            Color hot = Color.Lerp(displayAccent, new Color(.72f, .78f, .76f), 0.34f);
            Color smoke = Color.Lerp(displayAccent, new Color(.30f, .34f, .34f), 0.28f);

            // Broad wing armor was pinned to the midnight-navy field coating with team paint
            // lerped in at 3.5%, on the principle that identity belongs to the sparse
            // marking/signal channels. That holds for a hero shot and fails for a shooter:
            // the two teams came out 0.012 apart in linear RGB — indistinguishable — and at
            // 200 m a player is a 7x3 pixel smudge, so the large faces are the only channel
            // with the AREA to carry team identity at all. Coverage is now art-directable;
            // set teamPaintCoverage back to 0.035 to restore the original look exactly.
            float coverage = artDirection != null
                ? artDirection.teamPaintCoverage
                : 0.60f;
            Color normalizedPaint = NormalizeHdrColor(paint);
            Color armorNavy = Color.Lerp(
                new Color(.045f, .060f, .105f, 1f), normalizedPaint, coverage);
            armorNavy.a = 1f;
            // The marking channel scales with coverage too, staying ahead of the field so
            // the trim still reads as trim rather than disappearing into the new paint.
            Color teamMark = Color.Lerp(
                new Color(.18f, .24f, .34f, 1f), normalizedPaint,
                Mathf.Clamp01(0.16f + coverage * 0.55f));
            teamMark.a = 1f;

            if (teamPaint != null)
            {
                foreach (Renderer renderer in teamPaint)
                {
                    if (renderer == null) continue;
                    renderer.GetPropertyBlock(_propertyBlock);
                    _propertyBlock.SetColor("_BaseColor", armorNavy);
                    _propertyBlock.SetColor("_Color", armorNavy);
                    _propertyBlock.SetColor("_PaintColor", armorNavy);
                    _propertyBlock.SetColor("_SecondaryPaintColor",
                        new Color(.028f, .032f, .038f, 1f));
                    _propertyBlock.SetColor("_MarkingColor", teamMark);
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
                    // Both spellings: the jetpack set is mixed. M_JetpackArmor is on
                    // SG_TarsiegeRobotArmor ("_EmissiveColor"); M_JetpackLightArmor /
                    // HeavyArmor / Signal are URP/Lit ("_EmissionColor"). Writing only the
                    // Lit name left every robot-shader accent unlit. A property block write
                    // to a name the material lacks is ignored, so setting both is safe.
                    _propertyBlock.SetColor("_EmissionColor", _armorEmissive);
                    _propertyBlock.SetColor("_EmissiveColor", _armorEmissive);
                    renderer.SetPropertyBlock(_propertyBlock);
                }
            }

            TintParticles(smokeParticles, smoke, smokeOpacity, smokeLifetime);
            TintParticles(heatParticles, hot, 1f, 0f);
            TintParticles(groundWashParticles, displayAccent, 0.58f, 0f);
            if (ribbons != null)
                foreach (RibbonTrail ribbon in ribbons)
                    if (ribbon != null) ribbon.SetTeamColor(displayAccent * 1.35f);
            if (wingtipVortices != null)
                foreach (RibbonTrail vortex in wingtipVortices)
                    if (vortex != null) vortex.SetTeamColor(displayAccent * 1.35f);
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

        /// <summary>
        /// Rescale so the largest channel equals <paramref name="peak"/>, preserving hue. Used to
        /// set emissive MAGNITUDE from art direction without disturbing the colour the art
        /// direction chose. A black accent stays black rather than dividing by zero.
        /// </summary>
        static Color ScaleToPeak(Color color, float peak)
        {
            float max = Mathf.Max(color.r, Mathf.Max(color.g, color.b));
            if (max <= 1e-5f) return new Color(0f, 0f, 0f, 1f);
            Color scaled = color * (peak / max);
            scaled.a = 1f;
            return scaled;
        }

        static Color NormalizeHdrColor(Color color)
        {
            float max = Mathf.Max(color.r, Mathf.Max(color.g, color.b));
            if (max > 1f) color /= max;
            color.a = 1f;
            return color;
        }

        static Color AdultJetpackAccent(Color color)
        {
            Color normalized = NormalizeHdrColor(color);
            float luminance = normalized.r * .2126f +
                normalized.g * .7152f + normalized.b * .0722f;
            Color neutral = new Color(luminance, luminance, luminance, 1f);
            Color muted = Color.Lerp(neutral, normalized, .64f) * .42f;
            muted.a = 1f;
            return muted;
        }
    }
}
