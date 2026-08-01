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
            public JetpackPosture posture;
            [Range(0f, 1f)] public float postureBlend;
            public float[] nozzleGroundProx;
            [Range(0f, 1f)] public float landingImpulse;
        }

        [Header("Signal frame")]
        [SerializeField] Transform jetpackRoot;

        [Header("Filtering")]
        [SerializeField, Range(1f, 60f)] float accelerationCutoffHz = 25f;
        [SerializeField, Min(0.1f)] float postureBlendResponse = 7f;
        [SerializeField, Min(0f)] float thrustAccelThreshold = 6f;

        [Header("Live state (read only)")]
        [SerializeField] Snapshot state;

        PlayerMotor _motor;
        Vector3 _previousWorldVelocity;
        Vector3 _previousFilteredAccel;
        Vector3 _filteredAccel;
        Vector3 _filteredJerk;
        bool _initialized;
        bool _postureInitialized;
        bool _wasGrounded;

        public Snapshot Current => state;
        public float AccelerationCutoffHz => accelerationCutoffHz;

        public void Configure(Transform root)
        {
            jetpackRoot = root;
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
                _previousWorldVelocity = worldVelocity;
                _previousFilteredAccel = Vector3.zero;
                _filteredAccel = Vector3.zero;
                _filteredJerk = Vector3.zero;
                _initialized = true;
            }
            else
            {
                Vector3 rawWorldAccel = (worldVelocity - _previousWorldVelocity) / dt;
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
            state.landingImpulse = grounded && !_wasGrounded
                ? Mathf.Clamp01(1f - _motor.LastLandingQuality)
                : 0f;
            _wasGrounded = grounded;
            EnsureGroundProximityBuffer();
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
            if (state.nozzleGroundProx == null ||
                state.nozzleGroundProx.Length != 4)
                state.nozzleGroundProx = new float[4];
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
