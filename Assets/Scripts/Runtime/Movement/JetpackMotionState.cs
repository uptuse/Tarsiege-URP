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
        [Serializable]
        public struct Snapshot
        {
            public Vector3 localVelocity;
            public Vector3 localAccel;
            public Vector3 jerk;
            [Range(0f, 1f)] public float speed01;
            public float carve;
            public float verticalLoad;
            public bool grounded;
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
            if (jetpackRoot == null)
                jetpackRoot = FindDeep(transform, "Jetpack_X");

            dt = Mathf.Max(dt, 0.0001f);
            Transform frame = jetpackRoot != null ? jetpackRoot : transform;
            Vector3 worldVelocity = _motor.Velocity;
            state.localVelocity = frame.InverseTransformDirection(worldVelocity);

            if (!_initialized)
            {
                _previousFilteredAccel = Vector3.zero;
                _filteredAccel = Vector3.zero;
                _filteredJerk = Vector3.zero;
                _initialized = true;
            }
            else
            {
                // Take acceleration from the motor's fixed tick rather than differencing
                // velocity here. This samples at render rate, and the motor now runs on a
                // fixed accumulator — a frame that happens to run zero ticks would see no
                // velocity change and report a spurious zero, then a spike on the frame
                // that catches up.
                Vector3 rawWorldAccel = _motor.Acceleration;
                Vector3 rawLocalAccel = frame.InverseTransformDirection(rawWorldAccel);
                float alpha = 1f - Mathf.Exp(
                    -2f * Mathf.PI * accelerationCutoffHz * dt);
                _filteredAccel = Vector3.Lerp(_filteredAccel, rawLocalAccel, alpha);

                Vector3 rawJerk = (_filteredAccel - _previousFilteredAccel) / dt;
                _filteredJerk = Vector3.Lerp(_filteredJerk, rawJerk, alpha);
            }

            _previousFilteredAccel = _filteredAccel;
            state.localAccel = _filteredAccel;
            state.jerk = _filteredJerk;
            state.carve = _filteredAccel.x;
            state.verticalLoad = _filteredAccel.y;

            float speedCap = _motor.armor != null
                ? _motor.armor.absoluteSpeedCap
                : 0f;
            state.speed01 = speedCap > 0.001f
                ? Mathf.Clamp01(_motor.Speed / speedCap)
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

            bool grounded = _motor.Grounded;
            state.grounded = grounded;
            state.landingImpulse = grounded && !_wasGrounded
                ? Mathf.Clamp01(1f - _motor.LastLandingQuality)
                : 0f;
            _wasGrounded = grounded;
            EnsureGroundProximityBuffer();
            SampleGroundEffect();
        }

        JetpackPosture SelectPosture()
        {
            if (_motor.Diving && !_motor.Jetting)
                return JetpackPosture.Airbrake;
            if (_motor.Skiing)
                return JetpackPosture.Ski;
            if (_motor.Jetting)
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

        static Transform FindDeep(Transform root, string objectName)
        {
            if (root == null) return null;
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == objectName) return child;
            return null;
        }
    }
}
