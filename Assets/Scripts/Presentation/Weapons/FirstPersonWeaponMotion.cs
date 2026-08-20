using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Camera-space handling for the first-person weapon-only presentation.
    /// It never moves the ballistic muzzle or gameplay camera: the active visual
    /// ViewmodelSocket is offset after authored weapon placement and arm presentation
    /// have evaluated.
    /// </summary>
    [DefaultExecutionOrder(850)]
    public sealed class FirstPersonWeaponMotion : MonoBehaviour
    {
        [Header("Look inertia")]
        [Min(0f)] public float lookLagSeconds = 0.018f;
        public Vector2 lookPositionScale = new Vector2(0.00010f, 0.00007f);
        public Vector3 maxLookPosition = new Vector3(0.030f, 0.020f, 0f);
        public Vector3 maxLookEuler = new Vector3(4.5f, 6.5f, 3.0f);
        [Min(0.01f)] public float lookSmoothTime = 0.055f;

        [Header("Movement response")]
        [Min(1f)] public float movementReferenceSpeed = 40f;
        public float strafePosition = 0.022f;
        public float strafeRoll = 4.0f;
        public float skiRoll = 7.0f;
        public float skiLower = 0.025f;
        public float airborneLift = 0.018f;
        public float jetLower = 0.020f;
        public float walkBobPosition = 0.009f;
        public float walkBobRoll = 0.65f;
        [Min(0.01f)] public float movementSmoothTime = 0.11f;

        [Header("Landing")]
        public float landingDrop = 0.055f;
        public float landingPitch = 4.5f;
        [Min(0.01f)] public float landingRecovery = 0.16f;

        [Header("Layered visual recoil")]
        public float recoilPositionMultiplier = 1f;
        public float recoilPitchMultiplier = 1f;
        [Min(0.01f)] public float recoilRecovery = 0.10f;

        [Header("Equip / holster-style change")]
        [Min(0.05f)] public float equipDuration = 0.34f;
        public Vector3 equipOffset = new Vector3(0.045f, -0.28f, -0.08f);
        public Vector3 equipEuler = new Vector3(15f, -8f, 10f);

        [Header("Wall avoidance")]
        public LayerMask obstacleMask;
        [Min(0.01f)] public float castRadius = 0.11f;
        [Min(0.1f)] public float castDistance = 1.05f;
        [Min(0f)] public float safeDistance = 0.33f;
        [Min(0.01f)] public float avoidanceSmoothTime = 0.075f;
        public Vector3 avoidanceOffset = new Vector3(-0.035f, -0.22f, -0.14f);
        public Vector3 avoidanceEuler = new Vector3(27f, -11f, 8f);

        public Vector3 CurrentLocalOffset { get; private set; }
        public Vector3 CurrentLocalEuler { get; private set; }
        public float Obstruction { get; private set; }

        ViewmodelController _viewmodels;
        WeaponController _weapons;
        PlayerMotor _motor;
        Transform _socket;
        Quaternion _previousRigRotation;
        bool _rotationReady;
        bool _wasGrounded;
        float _lastAirborneVerticalSpeed;
        float _bobPhase;

        Vector3 _lookPosition;
        Vector3 _lookPositionVelocity;
        Vector3 _lookEuler;
        Vector3 _lookEulerVelocity;
        Vector3 _movementPosition;
        Vector3 _movementPositionVelocity;
        Vector3 _movementEuler;
        Vector3 _movementEulerVelocity;
        float _landing;
        float _landingVelocity;
        float _recoil;
        float _recoilVelocity;
        float _recoilPitch;
        float _recoilPitchVelocity;
        float _avoidanceVelocity;
        float _equipElapsed;

        bool _hasAppliedPose;
        Vector3 _lastBaselinePosition;
        Quaternion _lastBaselineRotation;
        Vector3 _lastAppliedPosition;
        Quaternion _lastAppliedRotation;

        void Awake()
        {
            Resolve();
            if (obstacleMask.value == 0)
                obstacleMask = GameLayers.GroundMask | (1 << GameLayers.ForceField);
        }

        void OnEnable()
        {
            Resolve();
            Subscribe();
            _previousRigRotation = transform.rotation;
            _rotationReady = true;
            _wasGrounded = _motor != null && _motor.Grounded;
            _equipElapsed = 0f;
        }

        void OnDisable()
        {
            Unsubscribe();
            RestoreBaseline();
            _rotationReady = false;
        }

        void Resolve()
        {
            _viewmodels = GetComponentInParent<ViewmodelController>();
            _weapons = GetComponentInParent<WeaponController>();
            _motor = GetComponentInParent<PlayerMotor>();
            _socket = _viewmodels != null ? _viewmodels.viewmodelSocket : null;
        }

        void Subscribe()
        {
            if (_weapons == null) return;
            _weapons.Fired -= OnFired;
            _weapons.WeaponChanged -= OnWeaponChanged;
            _weapons.Fired += OnFired;
            _weapons.WeaponChanged += OnWeaponChanged;
        }

        void Unsubscribe()
        {
            if (_weapons == null) return;
            _weapons.Fired -= OnFired;
            _weapons.WeaponChanged -= OnWeaponChanged;
        }

        void OnWeaponChanged(WeaponDefinition weapon)
        {
            _equipElapsed = 0f;
            _recoil = 0f;
            _recoilVelocity = 0f;
            _recoilPitch = 0f;
            _recoilPitchVelocity = 0f;
            ResolveSocket();
        }

        void OnFired(WeaponDefinition weapon)
        {
            float authored = 0.055f;
            if (weapon != null)
            {
                WeaponPresentationProfile profile = Resources.Load<WeaponPresentationProfile>(
                    "Data/Presentation/WeaponPresentation_" + weapon.name);
                if (profile != null) authored = profile.viewmodelRecoil;
            }

            authored = Mathf.Clamp(authored, 0.025f, 0.18f);
            _recoilVelocity += authored * 5.5f * recoilPositionMultiplier;
            _recoilPitchVelocity += authored * 235f * recoilPitchMultiplier;
        }

        void LateUpdate()
        {
            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.0001f, 0.05f);
            ResolveSocket();
            SampleLook(dt);
            SampleMovement(dt);
            SampleWallAvoidance(dt);
            SampleSprings(dt);
            ComposeAndApply(dt);
        }

        void ResolveSocket()
        {
            if (_viewmodels == null || _motor == null || _weapons == null) Resolve();
            Transform next = _viewmodels != null ? _viewmodels.viewmodelSocket : null;
            if (next == _socket) return;
            RestoreBaseline();
            _socket = next;
            _hasAppliedPose = false;
        }

        void SampleLook(float dt)
        {
            Quaternion current = transform.rotation;
            if (!_rotationReady)
            {
                _previousRigRotation = current;
                _rotationReady = true;
            }

            Quaternion delta = Quaternion.Inverse(_previousRigRotation) * current;
            _previousRigRotation = current;
            Vector3 degrees = SignedEuler(delta.eulerAngles) / dt;

            Vector3 targetEuler = new Vector3(
                Mathf.Clamp(-degrees.x * lookLagSeconds, -maxLookEuler.x, maxLookEuler.x),
                Mathf.Clamp(-degrees.y * lookLagSeconds, -maxLookEuler.y, maxLookEuler.y),
                Mathf.Clamp(degrees.y * lookLagSeconds * 0.42f,
                    -maxLookEuler.z, maxLookEuler.z));
            Vector3 targetPosition = new Vector3(
                Mathf.Clamp(-degrees.y * lookPositionScale.x,
                    -maxLookPosition.x, maxLookPosition.x),
                Mathf.Clamp(degrees.x * lookPositionScale.y,
                    -maxLookPosition.y, maxLookPosition.y),
                0f);

            _lookEuler = Vector3.SmoothDamp(_lookEuler, targetEuler,
                ref _lookEulerVelocity, lookSmoothTime, Mathf.Infinity, dt);
            _lookPosition = Vector3.SmoothDamp(_lookPosition, targetPosition,
                ref _lookPositionVelocity, lookSmoothTime, Mathf.Infinity, dt);
        }

        void SampleMovement(float dt)
        {
            Vector3 localVelocity = _motor != null
                ? transform.InverseTransformDirection(_motor.Velocity)
                : Vector3.zero;
            float speed01 = Mathf.Clamp01(
                new Vector2(localVelocity.x, localVelocity.z).magnitude /
                Mathf.Max(1f, movementReferenceSpeed));
            float strafe01 = Mathf.Clamp(localVelocity.x /
                Mathf.Max(1f, movementReferenceSpeed), -1f, 1f);

            bool grounded = _motor != null && _motor.Grounded;
            bool skiing = _motor != null && _motor.Skiing;
            bool jetting = _motor != null && _motor.Jetting;

            if (!grounded) _lastAirborneVerticalSpeed = Mathf.Min(
                _lastAirborneVerticalSpeed, localVelocity.y);
            if (grounded && !_wasGrounded)
            {
                float impact = Mathf.InverseLerp(3f, 26f, -_lastAirborneVerticalSpeed);
                _landingVelocity += impact * 4.2f;
                _lastAirborneVerticalSpeed = 0f;
            }
            _wasGrounded = grounded;

            float cadence = Mathf.Lerp(5f, 10.5f, speed01);
            _bobPhase += dt * cadence;
            float bobWeight = grounded && !skiing ? speed01 : 0f;
            float bob = Mathf.Sin(_bobPhase * Mathf.PI * 2f);
            float bobDouble = Mathf.Abs(Mathf.Cos(_bobPhase * Mathf.PI * 2f));

            Vector3 targetPosition = new Vector3(
                -strafe01 * strafePosition + bob * walkBobPosition * bobWeight,
                -bobDouble * walkBobPosition * bobWeight +
                    (grounded ? 0f : airborneLift) -
                    (skiing ? skiLower : 0f) -
                    (jetting ? jetLower : 0f),
                0f);
            Vector3 targetEuler = new Vector3(
                jetting ? 1.5f : 0f,
                0f,
                -strafe01 * (strafeRoll + (skiing ? skiRoll : 0f)) +
                    bob * walkBobRoll * bobWeight);

            _movementPosition = Vector3.SmoothDamp(_movementPosition, targetPosition,
                ref _movementPositionVelocity, movementSmoothTime, Mathf.Infinity, dt);
            _movementEuler = Vector3.SmoothDamp(_movementEuler, targetEuler,
                ref _movementEulerVelocity, movementSmoothTime, Mathf.Infinity, dt);
        }

        void SampleWallAvoidance(float dt)
        {
            float target = 0f;
            if (_socket != null && _socket.gameObject.activeInHierarchy)
            {
                Vector3 origin = transform.position + transform.forward * castRadius;
                if (Physics.SphereCast(origin, castRadius, transform.forward,
                    out RaycastHit hit, castDistance, obstacleMask,
                    QueryTriggerInteraction.Ignore))
                {
                    float usable = Mathf.Max(0.01f, castDistance - safeDistance);
                    target = 1f - Mathf.Clamp01((hit.distance - safeDistance) / usable);
                }
            }
            Obstruction = Mathf.SmoothDamp(Obstruction, target,
                ref _avoidanceVelocity, avoidanceSmoothTime, Mathf.Infinity, dt);
        }

        void SampleSprings(float dt)
        {
            _landing = Mathf.SmoothDamp(_landing, 0f, ref _landingVelocity,
                landingRecovery, Mathf.Infinity, dt);
            _recoil = Mathf.SmoothDamp(_recoil, 0f, ref _recoilVelocity,
                recoilRecovery, Mathf.Infinity, dt);
            _recoilPitch = Mathf.SmoothDamp(_recoilPitch, 0f,
                ref _recoilPitchVelocity, recoilRecovery, Mathf.Infinity, dt);
        }

        void ComposeAndApply(float dt)
        {
            if (_socket == null || !_socket.gameObject.activeInHierarchy) return;

            Vector3 baselinePosition;
            Quaternion baselineRotation;
            bool socketStillHasOurPose = _hasAppliedPose &&
                Vector3.SqrMagnitude(_socket.position - _lastAppliedPosition) < 0.00000001f &&
                Quaternion.Angle(_socket.rotation, _lastAppliedRotation) < 0.01f;
            if (socketStillHasOurPose)
            {
                baselinePosition = _lastBaselinePosition;
                baselineRotation = _lastBaselineRotation;
            }
            else
            {
                baselinePosition = _socket.position;
                baselineRotation = _socket.rotation;
            }

            _equipElapsed += dt;
            float equipT = Mathf.SmoothStep(0f, 1f,
                Mathf.Clamp01(_equipElapsed / Mathf.Max(0.05f, equipDuration)));
            float equipWeight = 1f - equipT;

            Vector3 localOffset = _lookPosition + _movementPosition;
            localOffset += new Vector3(0f, -landingDrop * _landing,
                -Mathf.Max(0f, _recoil));
            localOffset += equipOffset * equipWeight;
            localOffset += avoidanceOffset * Obstruction;

            Vector3 localEuler = _lookEuler + _movementEuler;
            localEuler.x += landingPitch * _landing - Mathf.Max(0f, _recoilPitch);
            localEuler += equipEuler * equipWeight;
            localEuler += avoidanceEuler * Obstruction;

            Quaternion cameraLocalRotation = Quaternion.Euler(localEuler);
            Quaternion worldOffsetRotation =
                transform.rotation * cameraLocalRotation * Quaternion.Inverse(transform.rotation);
            Vector3 appliedPosition = baselinePosition + transform.TransformVector(localOffset);
            Quaternion appliedRotation = worldOffsetRotation * baselineRotation;

            _lastBaselinePosition = baselinePosition;
            _lastBaselineRotation = baselineRotation;
            _lastAppliedPosition = appliedPosition;
            _lastAppliedRotation = appliedRotation;
            _socket.SetPositionAndRotation(appliedPosition, appliedRotation);
            _hasAppliedPose = true;

            CurrentLocalOffset = localOffset;
            CurrentLocalEuler = localEuler;
        }

        void RestoreBaseline()
        {
            if (_socket != null && _hasAppliedPose &&
                Vector3.SqrMagnitude(_socket.position - _lastAppliedPosition) < 0.00000001f &&
                Quaternion.Angle(_socket.rotation, _lastAppliedRotation) < 0.01f)
                _socket.SetPositionAndRotation(_lastBaselinePosition, _lastBaselineRotation);
            _hasAppliedPose = false;
        }

        static Vector3 SignedEuler(Vector3 degrees)
        {
            return new Vector3(
                Mathf.DeltaAngle(0f, degrees.x),
                Mathf.DeltaAngle(0f, degrees.y),
                Mathf.DeltaAngle(0f, degrees.z));
        }
    }
}
