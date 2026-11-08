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
        public Transform[] wingRolls = new Transform[0];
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
    /// clearing: the class-coloured Wake hangs in the air and advects naturally.
    /// Particle techniques and particle colors are universal across teams and classes.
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
        Transform[] wingRolls = new Transform[0];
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
        [SerializeField] WakePresentationProfile wakeProfile;

        [SerializeField] ArtDirectionProfile artDirection;
        Transform[] actuatorAnchors = new Transform[0];
        Transform[] actuatorAttaches = new Transform[0];
        Transform[] actuatorBarrels = new Transform[0];
        Transform[] actuatorPistons = new Transform[0];

        [Header("Armor fit")]
        [SerializeField, Range(0.5f, 0.9f)] float shoulderBladeHeight = 0.70f;
        // (absolute rear depth, absolute root scale, motion character). These are
        // Rear depth re-measured in the live game (2026-09-01): the shared third-
        // person shell's backplate reaches ~0.31 m behind the body axis, and the
        // V2 proof-board depths (0.16-0.24) parked the whole stowed pack INSIDE
        // it — invisible while running and skiing, only the deployed wingtips
        // ever surfaced. Depth must clear the backplate plus the stowed pack's
        // half-thickness per tier; tuned against live ski-crouch captures
        // (Artifacts/jp-probe/tune*).
        // Scale and raise are set for THIRD-PERSON prominence (owner call,
        // 2026-09-01): from the chase cam the torso occludes anything that stays
        // inside the silhouette, so the pack is sized and lifted until its pods
        // crest the shoulder line in static idle and its booms break the torso
        // outline in run/ski/jet. Validated through the real 3P chase camera
        // (Artifacts/jp-probe/3p/**), not authoring-side viewers.
        [SerializeField] Vector3 lightFit = new Vector3(0.330f, 1.75f, 1.18f);
        [SerializeField] Vector3 mediumFit = new Vector3(0.360f, 1.75f, 1.00f);
        [SerializeField] Vector3 heavyFit = new Vector3(0.440f, 1.65f, 0.82f);
        [SerializeField] float lightVerticalOffset = 0.120f;
        [SerializeField] float mediumVerticalOffset = 0.140f;
        [SerializeField] float heavyVerticalOffset = 0.170f;
        // Pitch the enlarged backplate into the sloped shoulder shell while the
        // humanoid chest frame continues to provide yaw/roll in locomotion.
        [SerializeField] Vector3 mountEulerOffset = new Vector3(6f, 0f, 0f);
        // 3P prominence: how strongly the pack's rotation is pulled from
        // chest-rigid toward body-upright each frame. Fully chest-rigid (0) makes
        // the pack pitch flat with the running/skiing lean and vanish behind the
        // torso from the chase cam; fully upright (1) detaches it from dives.
        // Position always stays glued to the chest mount point.
        [SerializeField, Range(0f, 1f)] float uprightFollow = 0.65f;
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
        // Visual bank of the board plane into a carve, like a leaned snowboard
        // edge. Presentation only: the clearance fit runs on the tilted plane so
        // the board never enters terrain, and ride height stays untouched.
        [SerializeField, Range(0f, 20f)] float skiCarveTilt = 11f;
        [SerializeField, Min(0.1f)] float skiProbeRadius = 0.52f;
        [SerializeField, Min(0.1f)] float skiProbeUp = 0.85f;
        [SerializeField, Min(0.2f)] float skiProbeDown = 2.25f;
        [SerializeField, Range(0f, 55f)] float skiMaxTerrainTilt = 34f;
        // 18 -> 55. Playtest: "I moved to the left and the board was still to the right."
        // This is the SmoothDamp rate for the board centre, so a low value lets the board
        // trail the player laterally during a strafe or carve. The board is bolted to the
        // character, not towed by it — it should track hard and only smooth terrain.
        [SerializeField, Min(0.1f)] float skiTerrainFollow = 55f;
        [SerializeField, Min(0.05f)] float skiFallbackBelowFeet = 0.20f;
        // Measured 2026-08-26: the clearance fit parks the board plane 4 cm ABOVE
        // the character root while the visual feet sit 14 cm below it — an 18 cm
        // gap that read as a board at the knees. The fiction is boots ON the
        // runners ON the ground, so the fitted plane sinks by this much; the
        // additive energy film may kiss terrain, ankles may not be sliced.
        [SerializeField, Range(0f, 0.3f)] float skiBoardSink = 0.17f;

        [Header("Ski magnetic recovery")]
        [SerializeField, Min(0.1f)] float skiReturnDuration = 0.88f;
        [SerializeField, Min(0.1f)] float skiReturnTrailDistance = 0.72f;
        [SerializeField, Min(0.1f)] float skiReturnTrailHeight = 0.88f;

        [Header("Beauty smoke")]
        [SerializeField, Min(0.1f)] float smokeLifetime = 5f;
        [SerializeField, Range(0.05f, 1f)] float smokeOpacity = 0.88f;

        [Header("Ribbon performance")]
        [SerializeField, Min(10f)] float maxRibbonDistance = 180f;

        PlayerMotor _motor;
        PlayerAvatar _avatar;
        Animator _torsoAnimator;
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
        Vector3 _skiTravelPlanar = Vector3.forward;
        float _energyGaugeFlash;
        float _lastEnergy01 = 1f;
        float _energyGaugeLevel = 1f;
        float _appliedGaugeLevel = -1f;
        bool _wakeProfileLoadTried;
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
        bool _wakeEmitting;
        bool _wasDrifting;
        WakeMovementState _wakeState = WakeMovementState.Idle;
        WakeQualityTier _wakeQuality = WakeQualityTier.Culled;

        float _afterburnerBlend;
        float _launchPulse;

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
        public WakeMovementState CurrentWakeState => _wakeState;
        public WakeQualityTier CurrentWakeQuality => _wakeQuality;
        public bool WakeEmitting => _wakeEmitting;
        public WakePresentationProfile WakeProfile => wakeProfile;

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
        /// <summary>Planar direction the ski runners are aligned to.</summary>
        public Vector3 SkiTravelPlanar => _skiTravelPlanar;
        public float SkiSpeed01 => motionState != null
            ? motionState.Current.speed01 : 0f;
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
            ArtDirectionProfile profile,
            WakePresentationProfile wake = null)
        {
            jetpackRoot = root;
            armorRigs = rigs;
            motionState = state;
            postureSet = postures;
            artDirection = profile;
            wakeProfile = wake;
            BindRig(JetpackArmorTier.Medium);
        }

        public void SetVaporSnap(ParticleSystem ps) => vaporSnap = ps;
        public void SetVaporRing(VaporRing ring) => vaporRing = ring;

        void Awake()
        {
            _motor = GetComponent<PlayerMotor>();
            _avatar = GetComponent<PlayerAvatar>();
            _propertyBlock = new MaterialPropertyBlock();
            CacheChestRestFrames();
            if (artDirection == null)
                artDirection = Resources.Load<ArtDirectionProfile>(
                    "Data/Presentation/ArtDirection");
            if (wakeProfile == null)
                wakeProfile = Resources.Load<WakePresentationProfile>(
                    "Data/Presentation/WakePresentation");
            BindRig(_activeTier);
            CacheRestPose();
            CacheGroundEffectBindings();
            EnsureSolver();
        }

        void OnEnable()
        {
            Subscribe();
            _wakeEmitting = false;
            _wakeState = WakeMovementState.Idle;
            _wakeQuality = WakeQualityTier.Culled;
            _wasDrifting = false;
            _launchPulse = 0f;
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
            StopWakePresentation(false);
        }

        void StopWakePresentation(bool clear)
        {
            _wakeEmitting = false;
            _wakeState = WakeMovementState.Idle;
            _launchPulse = 0f;
            if (ribbons != null)
                for (int i = 0; i < ribbons.Length; i++)
                    if (ribbons[i] != null)
                        ribbons[i].SetEmitting(false, clear);
            if (wingtipVortices != null)
                for (int i = 0; i < wingtipVortices.Length; i++)
                    if (wingtipVortices[i] != null)
                        wingtipVortices[i].SetEmitting(false, clear);
            // Smoke/heat/wash are normally driven from LateUpdate; when the
            // component is disabled mid-burn that drive stops, so they must be
            // stopped here or they pour forever on a still-active GameObject.
            StopParticleSet(smokeParticles, clear);
            StopParticleSet(heatParticles, clear);
            StopParticleSet(groundWashParticles, clear);
        }

        static void StopParticleSet(ParticleSystem[] set, bool clear)
        {
            if (set == null) return;
            for (int i = 0; i < set.Length; i++)
            {
                ParticleSystem ps = set[i];
                if (ps == null) continue;
                var emission = ps.emission;
                emission.rateOverTime = 0f;
                if (ps.isPlaying)
                    ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                if (clear) ps.Clear(false);
            }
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
            wingRolls = _activeRig != null ? _activeRig.wingRolls : new Transform[0];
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

            BindExhaustStreamsToNozzles();
            CacheRestPose();
            CacheSkiBindings();
            CacheTelescopingBindings();
            CacheGroundEffectBindings();
            _appliedTeam = (Team)(-1);
            EnsureSolver();
        }

        /// <summary>
        /// Keeps every visible stream rooted at the physical exhaust that owns it.
        /// Rig swaps and prefab overrides can otherwise preserve a stream in world
        /// space, leaving a beautiful wake disconnected from its articulated nozzle.
        /// </summary>
        void BindExhaustStreamsToNozzles()
        {
            if (_activeRig == null || _activeRig.nozzleTransforms == null) return;
            BindStreamSetToNozzles(_activeRig.ribbons, _activeRig.nozzleTransforms);
            BindStreamSetToNozzles(
                _activeRig.wingtipVortices, _activeRig.nozzleTransforms);
        }

        static void BindStreamSetToNozzles(
            RibbonTrail[] streams, Transform[] nozzles)
        {
            if (streams == null || nozzles == null) return;
            int count = Mathf.Min(streams.Length, nozzles.Length);
            for (int i = 0; i < count; i++)
            {
                RibbonTrail stream = streams[i];
                Transform nozzle = nozzles[i];
                if (stream == null || nozzle == null) continue;
                if (stream.transform.parent != nozzle)
                    stream.transform.SetParent(nozzle, false);
                stream.transform.localPosition = Vector3.zero;
                stream.transform.localRotation = Quaternion.identity;
                stream.transform.localScale = Vector3.one;
            }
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
            _skiTravelPlanar = Vector3.forward;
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
                // The accepted hardware stows by a short rootward telescope plus
                // spar roll. Preserve most of each physical wing; it must never
                // collapse into the disconnected half-slabs of the failed V2 export.
                float collapseRatio = _activeTier == JetpackArmorTier.Heavy
                    ? 0.20f
                    : 0.27f;
                _telescopingCollapseDistances[i] =
                    Mathf.Abs(nozzles[i].localPosition.y) * collapseRatio;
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

        /// <summary>
        /// Compound approved deployment rolls each authored lifting surface around its
        /// physical spar. This is deliberately independent of the pole solver's
        /// vectoring rotation: the pivot aims the exhaust, while this child transform
        /// changes projected area and lets the surface stow edge-on.
        /// </summary>
        void DriveWingRoll()
        {
            if (wingRolls == null || wingRolls.Length == 0) return;
            float deployed = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_deployment));
            for (int i = 0; i < wingRolls.Length; i++)
            {
                Transform roll = wingRolls[i];
                if (roll == null) continue;
                float stowed;
                float flight;
                if (_activeTier == JetpackArmorTier.Light)
                {
                    stowed = 76f;
                    flight = 12f;
                }
                else if (_activeTier == JetpackArmorTier.Medium)
                {
                    stowed = i < 2 ? 18f : 68f;
                    flight = 9f;
                }
                else
                {
                    stowed = 48f;
                    flight = 7f;
                }
                float side = (i & 1) == 0 ? -1f : 1f;
                roll.localRotation = Quaternion.Euler(
                    0f, Mathf.Lerp(stowed, flight, deployed) * side, 0f);
            }
        }


        /// <summary>
        /// Procedural ski stance: the chest crouches forward and leans into the
        /// carve, the neck counter-rotates so the head stays level. Applied after
        /// the animator (LateUpdate) as a bone-space additive — no controller or
        /// clip changes, so it composes with whatever locomotion is playing.
        /// </summary>
        void DriveSkiStance(float dt)
        {
            if (_skiBlend <= 0.001f || _torsoChest == null) return;
            // Additive Rotate assumes the Animator rewrote these bones this
            // frame; if it stopped evaluating (disabled, culled) the rotation
            // would integrate and corkscrew the torso — so skip instead.
            if (_torsoAnimator == null || !_torsoAnimator.isActiveAndEnabled)
                return;
            float carve01 = motionState != null
                ? Mathf.Clamp(motionState.Current.carve / 40f, -1f, 1f)
                : 0f;
            float crouch = 11f * _skiBlend;
            float lean = -carve01 * 13f * _skiBlend;
            Vector3 planarForward = Vector3.ProjectOnPlane(
                transform.forward, Vector3.up);
            if (planarForward.sqrMagnitude < 0.0001f) return;
            planarForward.Normalize();
            Vector3 planarRight = Vector3.Cross(Vector3.up, planarForward);
            _torsoChest.Rotate(planarRight, crouch, Space.World);
            _torsoChest.Rotate(planarForward, lean, Space.World);
            if (_torsoNeck != null)
            {
                _torsoNeck.Rotate(planarRight, -crouch * 0.65f, Space.World);
                _torsoNeck.Rotate(planarForward, -lean * 0.55f, Space.World);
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

            UpdateSkiSurface(dt);
            Vector3 up = _skiBoardNormal;
            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, up).normalized;
            if (forward.sqrMagnitude < 0.5f) forward = Vector3.forward;
            Vector3 center = _skiBoardCenter;

            // OWNER RULING (2026-08-26): the spin-rotor board is retired — at any
            // frame rate two rails half-repeat their silhouette and the spin never
            // read as a surface ("the spinning just isn't working for me"). The
            // rails now lock as TWIN RUNNER BLADES under the feet, long axis
            // aligned to planar travel, and the energy film + rim crackle carry
            // the anti-friction fiction instead of rotation.
            Vector3 travel = motionState != null
                ? Vector3.ProjectOnPlane(motionState.Current.worldVelocity, up)
                : Vector3.zero;
            travel = travel.sqrMagnitude > 4f ? travel.normalized : forward;
            // Antiparallel Slerp picks an arbitrary rotation plane and swings the
            // runners sideways; on a hard reversal snap through instead.
            if (Vector3.Dot(_skiTravelPlanar, travel) < -0.98f)
                _skiTravelPlanar = travel;
            _skiTravelPlanar = Vector3.Slerp(
                _skiTravelPlanar, travel,
                MathsUtil.ExpDamp(9f, Mathf.Max(0f, dt))).normalized;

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

                // Twin runner blades: one rail under each boot, long axis along
                // travel, like sled runners. Rail geometry hangs along the deploy
                // node's local -Y, and LookRotation(up, travel) maps local +Y to
                // `travel`, so each blade extends rearward from a lead point —
                // centred under the foot with a slight nose lead.
                //
                // DESIGN RULING (2026-08-10, still binding): the board does NOT
                // hover and the player does NOT ride higher on it. Ride height
                // during ski is a server-authoritative movement property. The
                // runners and film are presentation only.
                float stanceSide = (i & 1) == 0 ? -1f : 1f;
                Vector3 stanceRight = Vector3.Cross(up, _skiTravelPlanar).normalized;
                Vector3 targetPosition = center +
                    stanceRight * (stanceSide * radius * 0.40f) +
                    _skiTravelPlanar * (radius * 0.55f);
                Quaternion targetRotation =
                    Quaternion.LookRotation(up, _skiTravelPlanar);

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
                // The pods corkscrew through the throw and ease into the lock —
                // a released mechanism tumbling into place, not an interpolation.
                float tumble = (1f - release) * (1f - release) * 300f *
                    ((i & 1) == 0 ? 1f : -1f);
                Quaternion launchRotation = Quaternion.Slerp(
                    restRotation, targetRotation, release) *
                    Quaternion.AngleAxis(tumble, Vector3.up);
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
            // Carve bank: lean the board plane into the turn (same signal and
            // sign convention as the solver's root roll), then fit clearance
            // against the tilted plane so the leaned edge never clips terrain.
            float carve01 = motionState != null
                ? Mathf.Clamp(motionState.Current.carve / 40f, -1f, 1f)
                : 0f;
            if (Mathf.Abs(carve01) > 0.001f)
                targetNormal = Quaternion.AngleAxis(
                    -carve01 * skiCarveTilt, planarForward) * targetNormal;
            // The sink rides inside the clearance contract (a negative effective
            // clearance lets the plane sit below the contact points): subtracting
            // it after the fit was undone every frame by the post-smooth
            // clearance guard, which pushes the plane back above the contacts.
            float effectiveClearance = skiSurfaceClearance - skiBoardSink;
            Vector3 targetCenter = hitCount > 0
                ? FitSkiBoardCenter(
                    baseCenter, targetNormal, _skiContactPoints,
                    hitCount, effectiveClearance)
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
                    hitCount, effectiveClearance);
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
            // Clearance is signed: the visual board sink passes a negative value
            // so the energy film can sit below the contact plane at the boots.
            float lift = (highestPlane + clearance -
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
                // Canonicalize: everything downstream (TIER_ lookup, class
                // palette branches) compares case-sensitively.
                _armorTier = "Light";
                fit = lightFit;
                _skiBoardRadius = lightSkiBoardRadius;
                BindRig(JetpackArmorTier.Light);
            }
            else if (_armorTier.Equals("Heavy", System.StringComparison.OrdinalIgnoreCase))
            {
                _armorTier = "Heavy";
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

        // Chest-bone rest frames in ThirdPersonBody space, captured at Awake while
        // the skeleton still holds the authored bind pose (the Animator has not
        // evaluated yet). BindUpperBackMount converts the calibrated body-frame
        // mount through THESE frames rather than the live animated pose: armor is
        // assigned a few frames into a match, so a live-pose conversion baked that
        // frame's animation error into the rigid chest mount — every avatar wore
        // the pack skewed differently (through a shoulder, into the helmet).
        readonly System.Collections.Generic.Dictionary<Transform, Matrix4x4>
            _chestRestInBody =
                new System.Collections.Generic.Dictionary<Transform, Matrix4x4>();

        void CacheChestRestFrames()
        {
            _chestRestInBody.Clear();
            Transform body = FindDeep(transform, "ThirdPersonBody");
            if (body == null) return;
            foreach (Transform child in body)
            {
                if (!child.name.StartsWith(
                        "TIER_", System.StringComparison.Ordinal))
                    continue;
                Animator animator = child.GetComponentInChildren<Animator>(true);
                if (animator == null || !animator.isHuman) continue;
                Transform chest =
                    animator.GetBoneTransform(HumanBodyBones.UpperChest) ??
                    animator.GetBoneTransform(HumanBodyBones.Chest);
                if (chest == null) continue;
                _chestRestInBody[chest] =
                    body.worldToLocalMatrix * chest.localToWorldMatrix;
            }
        }

        void ResolveUpperBackBones()
        {
            _torsoAnimator = null;
            _torsoChest = _torsoNeck = _torsoLeftArm = _torsoRightArm = null;
            Transform tierRoot = null;
            Transform requestedTierRoot = null;
            Transform body = FindDeep(transform, "ThirdPersonBody");
            if (body != null)
            {
                string want = "TIER_" + _armorTier;
                foreach (Transform child in body)
                {
                    if (!child.name.StartsWith(
                            "TIER_", System.StringComparison.Ordinal))
                        continue;
                    if (child.name == want)
                        requestedTierRoot = child;
                    if (child.gameObject.activeSelf)
                        tierRoot = child;
                }

                // Presentation may deliberately share one visible body across several
                // gameplay armor definitions. Mount to what is actually on screen;
                // otherwise the pack becomes a child of an inactive gameplay-tier
                // skeleton and disappears with it.
                if (tierRoot == null)
                    tierRoot = requestedTierRoot;
            }

            Animator animator = tierRoot != null
                ? tierRoot.GetComponentInChildren<Animator>(true)
                : null;
            if (animator == null || !animator.isHuman) return;

            _torsoAnimator = animator;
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
            ApplyRootWorldScale();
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
                _mountStabilized = false;   // already body-mounted: never leans
                ApplyRootWorldScale();
                return;
            }

            // Calibrated body-frame mount: the reviewed centimetre offsets, on the
            // body's own axes. This must land on the chest bone as if the skeleton
            // were in its bind pose, whatever animation frame is playing right now.
            Vector3 mountBodyPos =
                new Vector3(0f, 1.442f + _armorVerticalOffset, -_armorDepth);
            Quaternion mountBodyRot = Quaternion.Euler(mountEulerOffset);

            Matrix4x4 chestRest;
            if (_chestRestInBody.TryGetValue(_torsoChest, out chestRest))
            {
                // Convert through the chest's CAPTURED rest frame, never the live
                // pose: armor arrives a few frames into a match, mid-animation,
                // and a live-pose conversion baked that frame's error into the
                // rigid mount (packs slung over a shoulder / into the helmet).
                Matrix4x4 restInverse = chestRest.inverse;
                if (jetpackRoot.parent != _torsoChest)
                    jetpackRoot.SetParent(_torsoChest, false);
                jetpackRoot.localPosition =
                    restInverse.MultiplyPoint3x4(mountBodyPos);
                jetpackRoot.localRotation =
                    Quaternion.Inverse(chestRest.rotation) * mountBodyRot;
                _mountLocalRot = jetpackRoot.localRotation;
                _mountBodyRot = mountBodyRot;
                _mountBodyFrame = FindDeep(transform, "ThirdPersonBody");
                _mountStabilized = _mountBodyFrame != null;
                ApplyRootWorldScale();
                return;
            }

            // No captured rest frame (editor tooling instantiates without Awake):
            // fall back to converting through the live pose, correct there because
            // the skeleton still holds the authored bind pose.
            Vector3 up = (_torsoNeck.position - _torsoChest.position).normalized;
            Vector3 right = (_torsoRightArm.position - _torsoLeftArm.position).normalized;
            Vector3 forward = Vector3.Cross(right, up).normalized;
            if (Vector3.Dot(forward, transform.forward) < 0f) forward = -forward;
            if (up.sqrMagnitude < 0.5f || forward.sqrMagnitude < 0.5f) return;

            Transform bodyFrame = FindDeep(transform, "ThirdPersonBody");
            Vector3 mountPosition = bodyFrame != null
                ? bodyFrame.TransformPoint(mountBodyPos)
                : Vector3.Lerp(_torsoChest.position, _torsoNeck.position,
                    shoulderBladeHeight) + up * _armorVerticalOffset -
                  forward * _armorDepth;
            Quaternion mountRotation = Quaternion.LookRotation(forward, up) *
                Quaternion.Euler(mountEulerOffset);
            if (jetpackRoot.parent != _torsoChest)
                jetpackRoot.SetParent(_torsoChest, true);
            jetpackRoot.SetPositionAndRotation(
                mountPosition, mountRotation);
            _mountLocalRot = jetpackRoot.localRotation;
            _mountBodyRot = bodyFrame != null
                ? Quaternion.Inverse(bodyFrame.rotation) * mountRotation
                : Quaternion.Euler(mountEulerOffset);
            _mountBodyFrame = bodyFrame;
            _mountStabilized = bodyFrame != null;
            ApplyRootWorldScale();
        }

        // Rotation stabilization state, captured at bind time. LateUpdate blends
        // the pack from chest-rigid toward this body-upright frame so it stays
        // readable over the shoulders while the torso leans into locomotion.
        Quaternion _mountLocalRot = Quaternion.identity;
        Quaternion _mountBodyRot = Quaternion.identity;
        Transform _mountBodyFrame;
        bool _mountStabilized;

        void StabilizeMountRotation()
        {
            if (!_mountStabilized || uprightFollow <= 0f || jetpackRoot == null ||
                jetpackRoot.parent == null || _mountBodyFrame == null)
                return;
            // Both ends recomputed fresh each frame from bind-time constants —
            // never from last frame's blended result, which would drift.
            Quaternion chestRigid = jetpackRoot.parent.rotation * _mountLocalRot;
            Quaternion bodyUpright = _mountBodyFrame.rotation * _mountBodyRot;
            jetpackRoot.rotation =
                Quaternion.Slerp(chestRigid, bodyUpright, uprightFollow);
        }

        /// <summary>
        /// Express the armor scale in avatar-world terms against whatever parent
        /// the pack currently has. The pack lives under skeleton bones whose FBX
        /// import scale is 0.01; a raw local write left it at 1% world scale after
        /// tier swaps, so the world target is always divided back through the
        /// parent's lossy scale. Runs after every reparent.
        /// </summary>
        void ApplyRootWorldScale()
        {
            if (jetpackRoot == null) return;
            Vector3 parentLossy = jetpackRoot.parent != null
                ? jetpackRoot.parent.lossyScale
                : Vector3.one;
            float target = _armorScale * Mathf.Max(0.0001f,
                transform.lossyScale.y);
            jetpackRoot.localScale = new Vector3(
                target / Mathf.Max(0.0001f, Mathf.Abs(parentLossy.x)),
                target / Mathf.Max(0.0001f, Mathf.Abs(parentLossy.y)),
                target / Mathf.Max(0.0001f, Mathf.Abs(parentLossy.z)));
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
            StabilizeMountRotation();
            DriveSkiStance(Time.deltaTime);
            _solver.Step(
                motionState.Current,
                _motionCharacter,
                Time.time,
                Time.deltaTime);
            _deployment = _solver.Deployment;
            DriveTelescopingDeployment();
            DriveWingRoll();
            DriveSkiDeployment(Time.deltaTime);

            bool thrusting = _motor.Jetting;
            bool airBraking = !thrusting && _motor.Diving;
            SetEmission(thrusting || airBraking, false);
            DriveEnergyGauge();
            DriveGroundEffect(thrusting || _motor.Skiing || airBraking);
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        void SetEmission(bool hardwareEmitting, bool clear)
        {
            // One retry only: on a fresh clone the asset legitimately doesn't
            // exist yet, and a per-frame failing Resources.Load per avatar is a
            // frame-time sinkhole. The null-profile fallbacks below carry it.
            if (wakeProfile == null && !_wakeProfileLoadTried)
            {
                _wakeProfileLoadTried = true;
                wakeProfile = Resources.Load<WakePresentationProfile>(
                    "Data/Presentation/WakePresentation");
            }

            JetpackMotionState.Snapshot motion = motionState != null
                ? motionState.Current
                : default;
            float speed01 = motionState != null ? motion.speed01 : 0f;
            Vector3 velocity = motionState != null
                ? motion.worldVelocity
                : _motor != null ? _motor.Velocity : Vector3.zero;
            float speed = motionState != null ? motion.speed : velocity.magnitude;
            float jerkMag = motionState != null ? motion.jerk.magnitude : 0f;

            WakeMovementState movement = wakeProfile != null
                ? wakeProfile.ResolveState(
                    motion.diveActive, motion.driftActive, motion.flyActive)
                : hardwareEmitting ? WakeMovementState.Fly : WakeMovementState.Coast;
            bool keyCarrier = motionState != null && motion.keyCarrier &&
                motion.isAlive && !motion.inVehicle;
            bool localRider = _avatar != null &&
                ReferenceEquals(_avatar, LocalPlayerContext.Avatar);
            if (_viewCamera == null) _viewCamera = Camera.main;
            float distance = _viewCamera != null
                ? Vector3.Distance(_viewCamera.transform.position, transform.position)
                : 0f;
            WakeQualityTier qualityTier = wakeProfile != null
                ? wakeProfile.ResolveQuality(localRider, keyCarrier, distance)
                : distance <= maxRibbonDistance
                    ? WakeQualityTier.Near
                    : WakeQualityTier.Culled;

            bool discontinuity = wakeProfile != null && motionState != null &&
                wakeProfile.IsDiscontinuity(
                    motion.frameDisplacement.magnitude, speed, Time.deltaTime);
            bool presentationEligible = motionState == null ||
                (motion.isAlive && !motion.inVehicle);
            bool atmosphericWake = wakeProfile != null &&
                wakeProfile.ResolveEmission(_wakeEmitting, speed, movement);
            // A firing nozzle always owns a visible stream, even before the Rider
            // crosses the atmospheric-wake speed threshold. This keeps hover and
            // launch thrust readable from the player's third-person camera.
            bool wantsWake = hardwareEmitting || atmosphericWake ||
                (wakeProfile == null && _motor != null && _motor.Skiing);
            bool wasWakeEmitting = _wakeEmitting;
            _wakeEmitting = presentationEligible &&
                qualityTier != WakeQualityTier.Culled && wantsWake;
            if (_wakeEmitting && !wasWakeEmitting)
                _launchPulse = 1f;
            else if (!_wakeEmitting)
                _launchPulse = 0f;
            else
                _launchPulse = Mathf.MoveTowards(
                    _launchPulse, 0f, Time.deltaTime /
                    Mathf.Max(0.05f, wakeProfile != null
                        ? wakeProfile.launchPulseDuration : 0.72f));
            _wakeState = _wakeEmitting ? movement : WakeMovementState.Idle;
            _wakeQuality = qualityTier;

            WakeStateStyle style = wakeProfile != null
                ? wakeProfile.GetStateStyle(_wakeState)
                : default;
            WakeQualitySettings quality = wakeProfile != null
                ? wakeProfile.GetQuality(qualityTier)
                : default;
            float frameWidth = wakeProfile != null
                ? wakeProfile.WidthFor(_activeTier)
                : 1f;
            float keyPulse = keyCarrier && wakeProfile != null
                ? wakeProfile.KeyPulse(Time.time) * wakeProfile.keyCoreBlend
                : 0f;
            Color keyColor = wakeProfile != null
                ? wakeProfile.keyCoreColor
                : new Color(0.82f, 0.74f, 1f, 1f);

            bool particlesAllowed = quality.particles &&
                qualityTier != WakeQualityTier.Culled;
            float intensity = Mathf.Lerp(0.65f, 1f, speed01);
            // Exhaust smoke rides the burn: idling engines wisp, the afterburner
            // pours. The systems eject fast and drag-brake into a billowing cone
            // (owner: "real smoke cone", not a geometric one).
            DriveParticles(
                smokeParticles,
                hardwareEmitting && particlesAllowed,
                clear || discontinuity,
                (10f + 36f * _afterburnerBlend) * intensity *
                Mathf.Max(0.25f, style.heat));
            DriveParticles(
                heatParticles,
                hardwareEmitting && particlesAllowed,
                clear || discontinuity,
                52f * intensity * Mathf.Max(0.25f, style.heat));

            // Landing beat: impact flares the wings against the springs, fires
            // the vapour ring at the boots, and kicks a dust burst.
            if (motion.landingImpulse > 0.22f && _solver != null)
            {
                _solver.NotifyLanding(motion.landingImpulse);
                Vector3 planar = Vector3.ProjectOnPlane(velocity, Vector3.up);
                Vector3 travelDir = planar.sqrMagnitude > 0.25f
                    ? planar.normalized : transform.forward;
                if (vaporRing != null && motion.landingImpulse > 0.45f)
                    vaporRing.Trigger(
                        transform.position + Vector3.up * 0.12f, travelDir);
                if (particlesAllowed && groundWashParticles != null)
                {
                    int burst = Mathf.RoundToInt(
                        Mathf.Lerp(4f, 14f, motion.landingImpulse));
                    for (int i = 0; i < groundWashParticles.Length; i++)
                        if (groundWashParticles[i] != null)
                            groundWashParticles[i].Emit(burst);
                }
            }

            const float snapThreshold = 0.42f;
            bool aboveThreshold = speed01 >= snapThreshold;
            if (particlesAllowed && aboveThreshold && !_wasAboveSnapThreshold &&
                _vaporSnapCooldown <= 0f)
            {
                Vector3 travel = velocity.sqrMagnitude > 0.01f
                    ? velocity.normalized : transform.forward;
                if (vaporSnap != null)
                {
                    vaporSnap.transform.position = transform.position;
                    vaporSnap.transform.rotation = Quaternion.LookRotation(travel);
                    vaporSnap.Play(true);
                }
                FxUtil.Spawn("FX_SonicBoom", transform.position,
                    Quaternion.LookRotation(travel), 0.72f);
                for (int i = 0; i < ribbons.Length; i++)
                    if (ribbons[i] != null) ribbons[i].SetJerk(160f);
                _vaporSnapCooldown = 3f;
            }
            _wasAboveSnapThreshold = aboveThreshold;
            _vaporSnapCooldown = Mathf.Max(0f, _vaporSnapCooldown - Time.deltaTime);

            bool driftToFly = _wasDrifting && movement == WakeMovementState.Fly;
            _wasDrifting = movement == WakeMovementState.Drift;
            if (driftToFly)
            {
                _launchPulse = Mathf.Max(_launchPulse, 0.72f);
                for (int i = 0; i < ribbons.Length; i++)
                    if (ribbons[i] != null) ribbons[i].SetJerk(180f);
                if (particlesAllowed && groundWashParticles != null)
                    for (int i = 0; i < groundWashParticles.Length; i++)
                        if (groundWashParticles[i] != null)
                            groundWashParticles[i].Emit(2);
            }

            float afterburnerTarget = Smoothstep01(0.32f, 0.62f, speed01) *
                Mathf.Clamp01(style.heat);
            _afterburnerBlend = Mathf.MoveTowards(
                _afterburnerBlend, afterburnerTarget, Time.deltaTime * 4f);

            Vector3 wakeDirection = velocity.sqrMagnitude > 0.01f
                ? -velocity.normalized
                : -transform.forward;
            WakeClassStyle classStyle = wakeProfile != null
                ? wakeProfile.GetClassStyle(_activeTier)
                : default;
            float signedTurn = wakeProfile != null
                ? Mathf.Clamp(motion.localAccel.x /
                    Mathf.Max(0.1f, wakeProfile.fullTurnLoad), -1f, 1f)
                : 0f;
            float brakingLoad = motion.localVelocity.sqrMagnitude > 0.01f
                ? Mathf.Max(0f, -Vector3.Dot(
                    motion.localAccel, motion.localVelocity.normalized))
                : 0f;
            float braking = wakeProfile != null
                ? Mathf.Clamp01(brakingLoad /
                    Mathf.Max(0.1f, wakeProfile.fullBrakingLoad))
                : 0f;
            if (movement == WakeMovementState.Dive && !hardwareEmitting)
                braking = Mathf.Max(braking, 0.38f);
            float energy01 = motionState != null
                ? Mathf.Clamp01(motion.energy01) : 1f;
            float health01 = motionState != null
                ? Mathf.Clamp01(motion.health01) : 1f;
            float damage = wakeProfile != null
                ? 1f - Smoothstep01(0f,
                    Mathf.Max(0.01f, wakeProfile.criticalHealthThreshold), health01)
                : 0f;
            WakeExpression expression = new WakeExpression
            {
                signedTurn = signedTurn,
                braking = braking,
                launch = _launchPulse,
                energy = energy01,
                damage = damage,
                interference = 0f
            };
            int strandBudget = wakeProfile != null
                ? wakeProfile.StrandBudgetFor(
                    _activeTier, qualityTier, ribbons != null ? ribbons.Length : 0)
                : ribbons != null ? ribbons.Length : 0;
            if (ribbons != null)
            {
                for (int i = 0; i < ribbons.Length; i++)
                {
                    RibbonTrail ribbon = ribbons[i];
                    if (ribbon == null) continue;
                    Vector3 direction = Vector3.Slerp(
                        PodExhaustDirection(i), wakeDirection,
                        Mathf.Lerp(0.72f, 0.96f, speed01));
                    ribbon.SetMotion(speed01, velocity, direction);
                    ribbon.SetJerk(jerkMag);
                    ribbon.SetAfterburner(_afterburnerBlend);
                    ribbon.SetFrameCharacter(classStyle);
                    float lateralSign = 0f;
                    if (jetpackRoot != null)
                    {
                        float lateral = jetpackRoot.InverseTransformPoint(
                            ribbon.transform.position).x;
                        if (Mathf.Abs(lateral) > 0.001f)
                            lateralSign = Mathf.Sign(lateral);
                    }
                    ribbon.SetEmitterSignature(i, ribbons.Length, lateralSign);
                    ribbon.SetExpression(
                        expression,
                        wakeProfile != null ? wakeProfile.interactionRadius : 1.35f,
                        wakeProfile != null ? wakeProfile.interactionStrength : 0.72f);
                    ribbon.SetPresentation(
                        style, quality, frameWidth,
                        keyCarrier, keyColor, keyPulse);
                    bool surface = movement == WakeMovementState.Drift &&
                        motion.driftSurfaceValid && quality.surfaceResponse;
                    Vector3 surfacePoint = motion.driftSurfacePoint;
                    Vector3 surfaceNormal = motion.driftSurfaceNormal;
                    Transform surfaceTransform = motion.driftSurfaceTransform;
                    bool lowPass = !surface && quality.surfaceResponse &&
                        motion.nozzleGroundHits != null &&
                        motion.nozzleGroundProx != null &&
                        motion.nozzleGroundPoints != null &&
                        motion.nozzleGroundNormals != null &&
                        i < motion.nozzleGroundHits.Length &&
                        i < motion.nozzleGroundProx.Length &&
                        i < motion.nozzleGroundPoints.Length &&
                        i < motion.nozzleGroundNormals.Length &&
                        motion.nozzleGroundHits[i] &&
                        motion.nozzleGroundProx[i] >= (wakeProfile != null
                            ? wakeProfile.lowPassSurfaceThreshold : 0.58f);
                    if (lowPass)
                    {
                        surface = true;
                        surfacePoint = motion.nozzleGroundPoints[i];
                        surfaceNormal = motion.nozzleGroundNormals[i];
                        surfaceTransform = null;
                    }
                    ribbon.SetSurfaceContact(
                        surface, surfacePoint, surfaceNormal, surfaceTransform);
                    bool strandEmitting = _wakeEmitting &&
                        PhysicalStrandSelected(i, ribbons.Length, strandBudget);
                    ribbon.SetEmitting(
                        strandEmitting,
                        clear || discontinuity ||
                        qualityTier == WakeQualityTier.Culled);
                }
            }

            if (wingtipVortices == null) return;
            for (int i = 0; i < wingtipVortices.Length; i++)
            {
                RibbonTrail vortex = wingtipVortices[i];
                if (vortex == null) continue;
                vortex.SetMotion(speed01, velocity, wakeDirection);
                vortex.SetRollPhaseOffset(i * 90f);
                vortex.SetEmitting(false, clear || discontinuity);
            }
        }

        static float Smoothstep01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        static bool PhysicalStrandSelected(int index, int available, int budget)
        {
            if (budget <= 0 || index < 0 || index >= available) return false;
            if (budget >= available) return true;
            // The forged Light/Medium order is UL, UR, LL, LR. The first two are a
            // symmetric real pair; Heavy has only L/R and therefore never fabricates
            // a center strand. Far keeps UL/L as one genuine emitter origin.
            return index < budget;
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

            bool driftPlane = motion.driftActive && motion.driftSurfaceValid &&
                motion.driftSurfaceNormal.sqrMagnitude > 0.000001f;
            bool particlesAllowed = wakeProfile == null ||
                wakeProfile.GetQuality(_wakeQuality).particles;

            if (ribbons != null)
                for (int i = 0; i < ribbons.Length; i++)
                    if (ribbons[i] != null)
                        ribbons[i].SetGroundEffect(driftPlane
                            ? 1f
                            : i < proximity.Length ? proximity[i] : 0f);

            if (groundWashParticles != null)
            {
                for (int i = 0; i < groundWashParticles.Length; i++)
                {
                    ParticleSystem wash = groundWashParticles[i];
                    if (wash == null) continue;
                    float ground = driftPlane
                        ? 1f
                        : i < proximity.Length ? proximity[i] : 0f;
                    bool hit = driftPlane ||
                        (motion.nozzleGroundHits != null &&
                         i < motion.nozzleGroundHits.Length &&
                         motion.nozzleGroundHits[i]);
                    if (hit)
                    {
                        Vector3 normal;
                        Vector3 point;
                        if (driftPlane)
                        {
                            normal = motion.driftSurfaceNormal.normalized;
                            Vector3 origin = wash.transform.parent != null
                                ? wash.transform.parent.position
                                : wash.transform.position;
                            point = origin - normal * Vector3.Dot(
                                origin - motion.driftSurfacePoint, normal);
                        }
                        else if (motion.nozzleGroundPoints != null &&
                                 motion.nozzleGroundNormals != null &&
                                 i < motion.nozzleGroundPoints.Length &&
                                 i < motion.nozzleGroundNormals.Length)
                        {
                            normal = motion.nozzleGroundNormals[i].normalized;
                            point = motion.nozzleGroundPoints[i];
                        }
                        else
                        {
                            normal = Vector3.up;
                            point = wash.transform.position;
                        }

                        wash.transform.position = point + normal * 0.025f;
                        // Roost: a hard carve throws the spray off the outside
                        // edge like a snowboard cut instead of straight down.
                        Vector3 sprayNormal = normal;
                        float washCarve = motion.posture == JetpackPosture.Ski
                            ? Mathf.Clamp(motion.carve / 40f, -1f, 1f)
                            : 0f;
                        if (Mathf.Abs(washCarve) > 0.05f)
                        {
                            Vector3 planarTravel = Vector3.ProjectOnPlane(
                                motion.worldVelocity, normal);
                            if (planarTravel.sqrMagnitude > 0.25f)
                                sprayNormal = Quaternion.AngleAxis(
                                    -washCarve * 48f,
                                    planarTravel.normalized) * normal;
                        }
                        Vector3 up = Mathf.Abs(
                            Vector3.Dot(sprayNormal, Vector3.forward)) > 0.95f
                                ? Vector3.right : Vector3.forward;
                        wash.transform.rotation =
                            Quaternion.LookRotation(sprayNormal, up);
                    }

                    var emission = wash.emission;
                    float roost = motion.posture == JetpackPosture.Ski
                        ? 1f + Mathf.Abs(Mathf.Clamp(motion.carve / 40f, -1f, 1f)) * 2.2f
                        : 1f;
                    emission.rateOverTime = active && hit && particlesAllowed
                        ? 48f * ground * ground * roost *
                          Mathf.Lerp(0.55f, 1.15f, motion.speed01)
                        : 0f;
                    if (active && hit && particlesAllowed && ground > 0.02f)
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
                    driftPlane ? 1f : proximity[pod], carve01, pod);
                multiplier += _afterburnerBlend * 8f;
                multiplier *= Mathf.Lerp(0.4f, 1f, _energyGaugeLevel);
                glow.GetPropertyBlock(_propertyBlock);
                _propertyBlock.SetColor("_BaseColor", _displayAccent);
                _propertyBlock.SetColor("_EmissionColor", _accentHdr * multiplier);
                glow.SetPropertyBlock(_propertyBlock);
            }
        }

        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int EmissiveColorId = Shader.PropertyToID("_EmissiveColor");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        /// <summary>
        /// The pack IS the energy gauge (for the wearer: it rides the local 1P
        /// periphery and the death cam): full jet energy holds the authored
        /// glow, a draining tank dims it, near-empty flickers, and recovering
        /// past the ignition threshold fires a brief re-light flash. Runs
        /// unconditionally from LateUpdate — it must not depend on the
        /// ground-proximity feed, which remote rigs may not populate.
        /// </summary>
        void DriveEnergyGauge()
        {
            if (motionState == null) return;
            JetpackMotionState.Snapshot motion = motionState.Current;
            float gauge = EnergyGauge01(motion.energy01, Time.time);
            if (motion.energy01 >= 0.35f && _lastEnergy01 < 0.35f)
                _energyGaugeFlash = 0.45f;
            _energyGaugeFlash = Mathf.MoveTowards(
                _energyGaugeFlash, 0f, Time.deltaTime);
            gauge += Mathf.Clamp01(_energyGaugeFlash / 0.45f) * 0.9f;
            _lastEnergy01 = motion.energy01;

            _energyGaugeLevel = gauge;
            if (Mathf.Abs(gauge - _appliedGaugeLevel) < 0.004f) return;
            _appliedGaugeLevel = gauge;

            if (teamAccents != null)
                for (int i = 0; i < teamAccents.Length; i++)
                {
                    Renderer accent = teamAccents[i];
                    if (accent == null || !accent.gameObject.activeInHierarchy)
                        continue;
                    accent.GetPropertyBlock(_propertyBlock);
                    _propertyBlock.SetColor(EmissionColorId, _armorEmissive * gauge);
                    _propertyBlock.SetColor(EmissiveColorId, _armorEmissive * gauge);
                    accent.SetPropertyBlock(_propertyBlock);
                }
        }

        /// <summary>
        /// Emission scale for the pack's signal channels from jet energy: 1 at
        /// full, dimming below half, flickering near empty.
        /// </summary>
        public static float EnergyGauge01(float energy01, float time)
        {
            float level = Mathf.Lerp(0.30f, 1f,
                Mathf.InverseLerp(0.08f, 0.55f, energy01));
            if (energy01 < 0.22f)
            {
                float strain = 1f - Mathf.InverseLerp(0.02f, 0.22f, energy01);
                float flicker = Mathf.PerlinNoise(time * 9f, 0.37f);
                level *= Mathf.Lerp(1f, 0.35f + 0.65f * flicker, strain);
            }
            return level;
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
            // A repaint stomps the accents' emission; make the gauge rewrite it.
            _appliedGaugeLevel = -1f;

            Color paint = artDirection != null
                ? artDirection.ArmorPrimary(team)
                : TeamUtil.BodyPaintColor(team);
            Color secondary = artDirection != null
                ? artDirection.ArmorSecondary(team)
                : TeamUtil.BodySecondaryPaintColor(team);
            Color marking = artDirection != null
                ? artDirection.ArmorMarking(team)
                : secondary;
            Color accent = team == Team.Neutral
                ? TeamUtil.AccentColor(team)
                : artDirection != null
                    ? artDirection.ArmorEmissive(team)
                    : TeamUtil.AccentColor(team);
            Color displayAccent = AdultJetpackAccent(accent);
            Color classAccent = _armorTier == "Light"
                ? new Color(.16f, .78f, 1f, 1f)
                : _armorTier == "Heavy"
                    ? new Color(.82f, .24f, 1f, 1f)
                    : new Color(1f, .58f, .14f, 1f);
            displayAccent = Color.Lerp(displayAccent, classAccent, .24f);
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
            Color fieldPaint = Color.Lerp(
                new Color(.045f, .060f, .105f, 1f), normalizedPaint, coverage);
            Color classField = _armorTier == "Light"
                ? new Color(.095f, .125f, .115f, 1f)
                : _armorTier == "Heavy"
                    ? new Color(.155f, .065f, .185f, 1f)
                    : new Color(.175f, .125f, .055f, 1f);
            fieldPaint = Color.Lerp(fieldPaint, classField, .18f);
            fieldPaint.a = 1f;
            // The projected WeaponFamily skins are literal extensions of the
            // protective armor shell, so they inherit its broad ceramic color rather
            // than the old midnight-biased jetpack field coating. The restrained
            // class blend differentiates silhouettes without breaking faction read.
            Color armorShell = Color.Lerp(normalizedPaint, secondary, .50f);
            Color armorFamilyPaint = Color.Lerp(armorShell, classField, .08f);
            if (_armorTier == "Light")
            {
                // Match the shipped Kite helmet shell families (Gale pale sage /
                // Forge graphite-bronze, per the light-original-head-reference-
                // palette handoff) — the generic jade/umber blend reads a full
                // saturation step hotter than the approved atlases.
                armorFamilyPaint = team == Team.Beta
                    ? new Color(.085f, .065f, .045f, 1f)
                    : new Color(.105f, .150f, .120f, 1f);
            }
            else if (_armorTier == "Medium")
            {
                // Match the approved Roamer's dominant plate category exactly.
                armorFamilyPaint = team == Team.Beta
                    ? new Color(.40f, .075f, .020f, 1f)
                    : new Color(.055f, .22f, .10f, 1f);
            }
            else if (_armorTier == "Heavy")
            {
                // Breaker uses faction-baked shell atlases rather than the generic
                // palette. These are the broad shell values seen beside the pack.
                armorFamilyPaint = team == Team.Beta
                    ? new Color(.67f, .20f, .055f, 1f)
                    : new Color(.36f, .61f, .30f, 1f);
            }
            armorFamilyPaint.a = 1f;
            // The jet hardware uses the same masked PBR shader contract as its host
            // armour, but its tileable authored albedo is deliberately UV-agnostic.
            // Leaving that pale alloy at a white multiplier made the pack read as a
            // separate chrome prop.  A class-biased substrate keeps the normal,
            // roughness, wear, dirt, and mask response intact while bringing the
            // unpainted surface into the value family of the body it mounts to.
            // Light's substrate follows the Kite faction shells (cool sage for
            // Gale, warm graphite for Forge) — a single cool steel-blue clashed
            // against Forge's warm bronze the moment the approved body shipped.
            Color maskedSubstrate = _armorTier == "Light"
                ? (team == Team.Beta
                    ? new Color(.42f, .37f, .31f, 1f)
                    : new Color(.36f, .40f, .37f, 1f))
                : _armorTier == "Heavy"
                    ? new Color(.29f, .24f, .34f, 1f)
                    : new Color(.36f, .32f, .24f, 1f);

            if (teamPaint != null)
            {
                foreach (Renderer renderer in teamPaint)
                {
                    if (renderer == null) continue;
                    renderer.GetPropertyBlock(_propertyBlock);
                    Material material = renderer.sharedMaterial;
                    bool maskedArmor = material != null &&
                        material.HasProperty("_PaintColor");
                    bool armorFamily = material != null &&
                        material.shader != null &&
                        material.shader.name == "Tarsiege/WeaponFamily";
                    Color surfaceColor = maskedArmor ? maskedSubstrate :
                        armorFamily ? armorFamilyPaint : fieldPaint;
                    _propertyBlock.SetColor("_BaseColor",
                        surfaceColor);
                    _propertyBlock.SetColor("_Color",
                        surfaceColor);
                    _propertyBlock.SetColor("_PaintColor", fieldPaint);
                    _propertyBlock.SetColor("_SecondaryPaintColor", secondary);
                    _propertyBlock.SetColor("_MarkingColor", marking);
                    if (maskedArmor && artDirection != null)
                    {
                        _propertyBlock.SetFloat("_WearAmount",
                            artDirection.ArmorWear(team));
                        _propertyBlock.SetFloat("_DirtAmount",
                            artDirection.ArmorDirt(team));
                        _propertyBlock.SetFloat("_PaintRoughness",
                            artDirection.ArmorPaintRoughness(team));
                    }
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

            // Particles describe physical response, not faction identity. All teams and
            // all armor classes use the same neutral field palette and the same systems.
            Color particleSmoke = wakeProfile != null
                ? wakeProfile.particleSmoke : new Color32(0x7B, 0x83, 0x91, 0xFF);
            Color particleHeat = wakeProfile != null
                ? wakeProfile.particleHeat : new Color32(0xE8, 0xE2, 0xFF, 0xFF);
            Color particleWash = wakeProfile != null
                ? wakeProfile.particleSurfaceWash :
                new Color32(0xB8, 0xD8, 0xE8, 0xFF);
            TintParticles(smokeParticles, particleSmoke, smokeOpacity, smokeLifetime);
            TintParticles(heatParticles, particleHeat, 1f, 0f);
            TintParticles(groundWashParticles, particleWash, 0.58f, 0f);

            Color wakeColor = wakeProfile != null
                ? wakeProfile.ColorFor(team, _activeTier)
                : TeamUtil.AccentColor(team);
            Color wakeAccent = wakeProfile != null
                ? wakeProfile.AccentFor(team, _activeTier)
                : Color.Lerp(wakeColor, Color.white, 0.56f);
            if (ribbons != null)
                foreach (RibbonTrail ribbon in ribbons)
                    if (ribbon != null)
                        ribbon.SetWakePalette(wakeColor, wakeAccent);
            if (wingtipVortices != null)
                foreach (RibbonTrail vortex in wingtipVortices)
                    if (vortex != null)
                        vortex.SetWakePalette(wakeColor, wakeAccent);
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
