using System;
using UnityEngine;

namespace Tarsiege
{
    public enum JetpackPosture
    {
        Stowed,
        Armed,
        Thrust,
        Ski,
        Airbrake
    }

    /// <summary>
    /// Samples PlayerMotor once per frame and exposes filtered, presentation-only
    /// motion signals to every jetpack visual system.
    /// </summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerMotor))]
    public sealed class JetpackMotionState : MonoBehaviour
    {
        /// <summary>
        /// Where "low tank while thrusting" begins for the shared feel effects
        /// (vignette throb, camera sputter). The pack's own emission flicker
        /// deliberately onsets later (0.22, in EnergyGauge01) so the glow is
        /// the last of the three signals to break up.
        /// </summary>
        public const float LowTankThreshold = 0.25f;

        /// <summary>0 at/above the threshold, ramping to 1 as the tank empties.</summary>
        public static float LowTankStrain01(float energy01, float threshold)
            => 1f - Mathf.InverseLerp(0.03f, threshold, energy01);

        [Serializable]
        public struct Snapshot
        {
            public Vector3 worldPosition;
            public Vector3 worldVelocity;
            public Vector3 frameDisplacement;
            public float speed;
            public Vector3 localVelocity;
            public Vector3 localAccel;
            public Vector3 jerk;
            [Range(0f, 1f)] public float speed01;
            public float carve;
            public float verticalLoad;
            public bool grounded;
            public bool diveActive;
            public bool driftActive;
            public bool flyActive;
            public bool isAlive;
            public bool inVehicle;
            public bool keyCarrier;
            public Team team;
            [Range(0f, 1f)] public float energy01;
            [Range(0f, 1f)] public float health01;
            public bool driftSurfaceValid;
            public Vector3 driftSurfacePoint;
            public Vector3 driftSurfaceNormal;
            public Transform driftSurfaceTransform;
            public JetpackPosture posture;
            [Range(0f, 1f)] public float postureBlend;
            public float[] nozzleGroundProx;
            public Vector3[] nozzleGroundPoints;
            public Vector3[] nozzleGroundNormals;
            public bool[] nozzleGroundHits;
            [Range(0f, 1f)] public float landingImpulse;
        }

        [Header("Signal frame")]
        [SerializeField] Transform jetpackRoot;
        [SerializeField] Transform[] nozzleTransforms = new Transform[0];

        [Header("Ground effect")]
        [SerializeField, Min(0.1f)] float groundEffectDistance = 4f;
        [SerializeField, Min(0f)] float groundProbeLift = 0.08f;

        [Header("Filtering")]
        [SerializeField, Range(1f, 60f)] float accelerationCutoffHz = 25f;
        [SerializeField, Min(0.1f)] float postureBlendResponse = 7f;
        [SerializeField, Min(0f)] float thrustAccelThreshold = 6f;

        [Header("Live state (read only)")]
        [SerializeField] Snapshot state;

        PlayerMotor _motor;
        Vector3 _previousFilteredAccel;
        Vector3 _filteredAccel;
        Vector3 _filteredJerk;
        bool _initialized;
        bool _postureInitialized;
        bool _wasGrounded;
        GroundProbe _groundProbe;
        CharacterController _characterController;
        PlayerAvatar _avatar;
        Vector3 _previousWorldPosition;
        Vector3 _previousWorldVelocity;
        bool _hasPreviousWorldPosition;

        public Snapshot Current => state;
        public float AccelerationCutoffHz => accelerationCutoffHz;
        public float GroundEffectDistance => groundEffectDistance;

        public void Configure(Transform root)
        {
            jetpackRoot = root;
        }

        public void Configure(Transform root, Transform[] nozzles)
        {
            jetpackRoot = root;
            ConfigureNozzles(nozzles);
        }

        public void ConfigureNozzles(Transform[] nozzles)
        {
            int count = nozzles != null ? nozzles.Length : 0;
            if (nozzleTransforms == null || nozzleTransforms.Length != count)
                nozzleTransforms = new Transform[count];
            for (int i = 0; i < nozzleTransforms.Length; i++)
                nozzleTransforms[i] = nozzles[i];
        }

        void Awake()
        {
            _motor = GetComponent<PlayerMotor>();
            if (jetpackRoot == null)
                jetpackRoot = FindDeep(transform, "Jetpack_X");
            EnsureGroundProximityBuffer();
        }

        void OnEnable()
        {
            if (_motor == null) _motor = GetComponent<PlayerMotor>();
            _initialized = false;
            _postureInitialized = false;
            _hasPreviousWorldPosition = false;
            _previousWorldVelocity = Vector3.zero;
            _wasGrounded = _motor != null && _motor.Grounded;
            EnsureGroundProximityBuffer();
        }

        void Update()
        {
            Sample(Time.deltaTime);
        }

        /// <summary>Public for deterministic presentation tests and preview tooling.</summary>
        public void Sample(float dt)
        {
            if (_motor == null) _motor = GetComponent<PlayerMotor>();
            if (_motor == null) return;
            if (_avatar == null) _avatar = GetComponent<PlayerAvatar>();
            if (_groundProbe == null) _groundProbe = GetComponent<GroundProbe>();
            if (_characterController == null)
                _characterController = GetComponent<CharacterController>();
            if (jetpackRoot == null)
                jetpackRoot = FindDeep(transform, "Jetpack_X");

            dt = Mathf.Max(dt, 0.0001f);
            Transform frame = jetpackRoot != null ? jetpackRoot : transform;
            bool replicated = _avatar != null && _avatar.HasReplicatedBodyMotion;
            Vector3 worldVelocity = replicated
                ? _avatar.ReplicatedVelocity
                : _motor.Velocity;
            state.worldPosition = transform.position;
            state.frameDisplacement = _hasPreviousWorldPosition
                ? transform.position - _previousWorldPosition
                : Vector3.zero;
            _previousWorldPosition = transform.position;
            _hasPreviousWorldPosition = true;
            state.worldVelocity = worldVelocity;
            state.speed = worldVelocity.magnitude;
            state.localVelocity = frame.InverseTransformDirection(worldVelocity);
            bool replicatedGrounded = replicated && _avatar.ReplicatedGrounded;
            state.driftActive = replicated
                ? _avatar.ReplicatedSkiing
                : _motor.Skiing;
            state.flyActive = replicated
                ? _avatar.ReplicatedJetting
                : _motor.Jetting;
            state.diveActive = replicated
                ? !replicatedGrounded && !state.flyActive && worldVelocity.y < -4f
                : _motor.Diving;
            state.inVehicle = _avatar != null && _avatar.InVehicle;
            state.isAlive = _avatar == null || _avatar.health == null ||
                _avatar.health.IsAlive;
            state.team = _avatar != null ? _avatar.team : Team.Neutral;
            state.keyCarrier = IsKeyCarrier(
                _avatar != null ? _avatar.targetable : null);
            state.energy01 = _avatar == null || _avatar.energy == null
                ? 1f : Mathf.Clamp01(_avatar.energy.Fraction);
            state.health01 = _avatar == null || _avatar.health == null
                ? 1f : Mathf.Clamp01(_avatar.health.Fraction);

            if (!_initialized)
            {
                _previousFilteredAccel = Vector3.zero;
                _filteredAccel = Vector3.zero;
                _filteredJerk = Vector3.zero;
                _initialized = true;
            }
            else
            {
                // Acceleration comes from the fixed simulation tick. Remote proxies do
                // not step that motor here, so they degrade to a filtered velocity
                // difference solely for presentation.
                Vector3 rawWorldAccel = replicated
                    ? (worldVelocity - _previousWorldVelocity) / dt
                    : _motor.Acceleration;
                Vector3 rawLocalAccel = frame.InverseTransformDirection(rawWorldAccel);
                float alpha = 1f - Mathf.Exp(
                    -2f * Mathf.PI * accelerationCutoffHz * dt);
                _filteredAccel = Vector3.Lerp(_filteredAccel, rawLocalAccel, alpha);

                Vector3 rawJerk = (_filteredAccel - _previousFilteredAccel) / dt;
                _filteredJerk = Vector3.Lerp(_filteredJerk, rawJerk, alpha);
            }

            _previousWorldVelocity = worldVelocity;
            _previousFilteredAccel = _filteredAccel;
            state.localAccel = _filteredAccel;
            state.jerk = _filteredJerk;
            state.carve = _filteredAccel.x;
            state.verticalLoad = _filteredAccel.y;

            float speedCap = _motor.armor != null
                ? _motor.armor.absoluteSpeedCap
                : 0f;
            state.speed01 = speedCap > 0.001f
                ? Mathf.Clamp01(state.speed / speedCap)
                : 0f;

            JetpackPosture nextPosture = SelectPosture();
            if (!_postureInitialized)
            {
                state.posture = nextPosture;
                state.postureBlend = 1f;
                _postureInitialized = true;
            }
            else if (nextPosture != state.posture)
            {
                state.posture = nextPosture;
                state.postureBlend = 0f;
            }
            else
            {
                state.postureBlend = Mathf.Lerp(
                    state.postureBlend, 1f,
                    MathsUtil.ExpDamp(postureBlendResponse, dt));
            }

            bool grounded = replicated ? replicatedGrounded : _motor.Grounded;
            state.grounded = grounded;
            state.landingImpulse = grounded && !_wasGrounded
                ? Mathf.Clamp01(1f - _motor.LastLandingQuality)
                : 0f;
            _wasGrounded = grounded;
            SampleDriftSurface();
            EnsureGroundProximityBuffer();
            SampleGroundEffect();
        }

JetpackPosture SelectPosture()
        {
            if (state.diveActive && !state.flyActive)
                return JetpackPosture.Airbrake;
            if (state.driftActive)
                return JetpackPosture.Ski;
            if (state.flyActive)
            {
                float thrustLoad = Mathf.Max(
                    Mathf.Abs(_filteredAccel.y),
                    _filteredAccel.magnitude * 0.35f);
                return thrustLoad >= thrustAccelThreshold
                    ? JetpackPosture.Thrust
                    : JetpackPosture.Armed;
            }
            return JetpackPosture.Stowed;
        }

        void EnsureGroundProximityBuffer()
        {
            int count = nozzleTransforms != null ? nozzleTransforms.Length : 0;
            if (state.nozzleGroundProx == null ||
                state.nozzleGroundProx.Length != count)
                state.nozzleGroundProx = new float[count];
            if (state.nozzleGroundPoints == null ||
                state.nozzleGroundPoints.Length != count)
                state.nozzleGroundPoints = new Vector3[count];
            if (state.nozzleGroundNormals == null ||
                state.nozzleGroundNormals.Length != count)
                state.nozzleGroundNormals = new Vector3[count];
            if (state.nozzleGroundHits == null ||
                state.nozzleGroundHits.Length != count)
                state.nozzleGroundHits = new bool[count];
        }

        /// <summary>
        /// Samples the active tier's presentation nozzles once. The shared results prevent
        /// glow, wash, and ribbon systems from each issuing their own raycasts.
        /// </summary>
        public void SampleGroundEffect()
        {
            EnsureGroundProximityBuffer();
            int count = nozzleTransforms != null ? nozzleTransforms.Length : 0;
            for (int i = 0; i < count; i++)
            {
                Transform nozzle = nozzleTransforms != null &&
                    i < nozzleTransforms.Length ? nozzleTransforms[i] : null;
                Vector3 origin = nozzle != null ? nozzle.position : transform.position;
                origin += Vector3.up * groundProbeLift;
                if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit,
                        groundEffectDistance + groundProbeLift,
                        GameLayers.GroundMask, QueryTriggerInteraction.Ignore))
                {
                    float distance = Mathf.Max(0f, hit.distance - groundProbeLift);
                    state.nozzleGroundProx[i] =
                        1f - Mathf.Clamp01(distance / groundEffectDistance);
                    state.nozzleGroundPoints[i] = hit.point;
                    state.nozzleGroundNormals[i] = hit.normal;
                    state.nozzleGroundHits[i] = true;
                }
                else
                {
                    state.nozzleGroundProx[i] = 0f;
                    state.nozzleGroundPoints[i] = origin -
                        Vector3.up * groundEffectDistance;
                    state.nozzleGroundNormals[i] = Vector3.up;
                    state.nozzleGroundHits[i] = false;
                }
            }
        }

        void SampleDriftSurface()
        {
            state.driftSurfaceValid = false;
            state.driftSurfacePoint = transform.position;
            state.driftSurfaceNormal = Vector3.up;
            state.driftSurfaceTransform = null;
            if (!state.driftActive || _motor == null) return;

            Vector3 normal;
            bool hasExactSurfacePoint = false;
            if (_motor.GlueActive)
            {
                normal = _motor.GlueVisualUp;
                Vector3 point = _motor.GlueSurfacePoint;
                if (float.IsFinite(point.x) && float.IsFinite(point.y) &&
                    float.IsFinite(point.z))
                {
                    state.driftSurfacePoint = point;
                    hasExactSurfacePoint = true;
                }

                SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
                var registry = host != null ? host.ColliderRegistryOrNull : null;
                if (registry != null &&
                    registry.TryResolveCollider(
                        _motor.GlueSurfaceColliderId, out Collider collider))
                    state.driftSurfaceTransform = collider.transform;
            }
            else if (_groundProbe != null && state.grounded)
            {
                normal = _groundProbe.VisualNormal;
                SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
                var registry = host != null ? host.ColliderRegistryOrNull : null;
                if (registry != null &&
                    registry.TryResolveCollider(
                        _groundProbe.GroundColliderId, out Collider collider))
                    state.driftSurfaceTransform = collider.transform;
            }
            else
            {
                return;
            }

            if (!IsFiniteNormal(normal)) return;
            normal.Normalize();
            if (!hasExactSurfacePoint)
            {
                Vector3 center = transform.position;
                float support = 0.5f;
                if (_characterController != null)
                {
                    center += _characterController.center;
                    float radius = Mathf.Max(0f, _characterController.radius);
                    float halfHeight = Mathf.Max(
                        _characterController.height * 0.5f, radius);
                    support = (halfHeight - radius) * Mathf.Abs(normal.y) +
                        radius + _characterController.skinWidth;
                }

                state.driftSurfacePoint = center - normal * support;
            }

            state.driftSurfaceNormal = normal;
            state.driftSurfaceValid = true;
        }

        static bool IsKeyCarrier(TargetableEntity target)
        {
            if (target == null) return false;
            var flags = RegistryOf<CarryableFlag>.Items;
            for (int i = 0; i < flags.Count; i++)
                if (flags[i] != null &&
                    flags[i].State == FlagCarryState.Carried &&
                    ReferenceEquals(flags[i].Carrier, target))
                    return true;
            return false;
        }

        static bool IsFiniteNormal(Vector3 value)
        {
            return value.sqrMagnitude > 0.000001f &&
                !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }


        static Transform FindDeep(Transform root, string objectName)
        {
            if (root == null) return null;
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == objectName) return child;
            return null;
        }
    }
}
