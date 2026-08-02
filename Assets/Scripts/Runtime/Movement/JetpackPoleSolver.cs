using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Composes posture, measured counter-vectoring, velocity sweep and idle motion,
    /// then resolves the four poles and their traveling sockets with second-order springs.
    /// </summary>
    public sealed class JetpackPoleSolver
    {
        public const float SoftKneeDegrees = 35f;
        public const float HardMaxDegrees = 85f;
        public const float MaxSocketTravel = 0.035f;
        public const float SkiRetractDuration = 0.18f;
        public const float SkiRotateDuration = 0.25f;
        public const float SkiExtendDuration = 0.12f;
        public const float SkiTransitionDuration =
            SkiRetractDuration + SkiRotateDuration + SkiExtendDuration;

        const float TransitionDuration = 0.34f;
        const float GravityEpsilon = 0.0001f;

        static readonly float[] FrequencyJitter =
            { 0.91f, 1.08f, 0.95f, 1.12f };
        static readonly float[] ZetaJitter =
            { 1.06f, 0.93f, 1.08f, 0.92f };
        static readonly float[] NoisePhase =
            { 0.37f, 2.11f, 4.29f, 5.83f };
        static readonly float[] DeployDelay =
            { 0.065f, 0.080f, 0f, 0.015f };
        static readonly float[] SkiRotationDelay =
            { 0.030f, 0.040f, 0f, 0.010f };

        Transform _root;
        Transform[] _pivots;
        JetpackPostureSet _postures;
        Vector3[] _angularVelocity;
        Vector3[] _socketVelocity;
        Vector3[] _socketRest;
        Quaternion[] _fromRotation;
        Vector3[] _fromOffset;
        Quaternion[] _baseRotation;
        Vector3[] _baseOffset;
        float[] _fromAuthority;
        float[] _baseAuthority;
        Transform[] _actuatorAnchors;
        Transform[] _actuatorAttaches;
        Transform[] _actuatorBarrels;
        Transform[] _actuatorPistons;
        Quaternion _rootRestLocalRotation;
        Vector3 _rootAngularVelocity;
        JetpackPosture _activePosture;
        float _transitionElapsed;
        float _deployment;
        bool _initialized;

        public float Deployment => _deployment;
        public JetpackPosture ActivePosture => _activePosture;

        public void Configure(
            Transform root,
            Transform[] pivots,
            JetpackPostureSet postures,
            Vector3[] socketRest)
        {
            _root = root;
            _rootRestLocalRotation = root != null
                ? root.localRotation
                : Quaternion.identity;
            _rootAngularVelocity = Vector3.zero;
            _pivots = pivots;
            _postures = postures;

            int count = pivots != null ? pivots.Length : 0;
            _angularVelocity = new Vector3[count];
            _socketVelocity = new Vector3[count];
            _socketRest = new Vector3[count];
            _fromRotation = new Quaternion[count];
            _fromOffset = new Vector3[count];
            _baseRotation = new Quaternion[count];
            _baseOffset = new Vector3[count];
            _fromAuthority = new float[count];
            _baseAuthority = new float[count];

            JetpackPostureSet.Posture stowed = default;
            bool hasStowed = postures != null &&
                postures.TryGetPosture(JetpackPosture.Stowed, out stowed);
            for (int i = 0; i < count; i++)
            {
                Transform pivot = pivots[i];
                _socketRest[i] = socketRest != null && i < socketRest.Length
                    ? socketRest[i]
                    : pivot != null ? pivot.localPosition : Vector3.zero;
                _baseRotation[i] = pivot != null
                    ? pivot.localRotation
                    : Quaternion.identity;
                _fromRotation[i] = _baseRotation[i];
                float authority = hasStowed
                    ? stowed.pods[i].authorityScale
                    : 0f;
                _fromAuthority[i] = authority;
                _baseAuthority[i] = authority;
            }

            _activePosture = JetpackPosture.Stowed;
            _transitionElapsed = TransitionDuration + DeployDelay[1];
            _deployment = 0f;
            _initialized = hasStowed &&
                           count == JetpackPostureSet.PodCount;
        }

        public void ConfigureActuators(
            Transform[] anchors,
            Transform[] attaches,
            Transform[] barrels,
            Transform[] pistons)
        {
            int count = anchors != null ? anchors.Length : 0;
            if (count == 0 || attaches == null || barrels == null || pistons == null ||
                attaches.Length != count || barrels.Length != count || pistons.Length != count)
            {
                _actuatorAnchors = _actuatorAttaches =
                    _actuatorBarrels = _actuatorPistons = null;
                return;
            }
            _actuatorAnchors = anchors;
            _actuatorAttaches = attaches;
            _actuatorBarrels = barrels;
            _actuatorPistons = pistons;
        }

        public void SetSocketRestPositions(Vector3[] positions)
        {
            if (_socketRest == null || positions == null) return;
            int count = Mathf.Min(_socketRest.Length, positions.Length);
            for (int i = 0; i < count; i++)
                _socketRest[i] = positions[i];
        }

        public void SetRootRestRotation(Quaternion rotation)
        {
            _rootRestLocalRotation = rotation;
            _rootAngularVelocity = Vector3.zero;
        }

        public void Step(
            JetpackMotionState.Snapshot motion,
            float motionCharacter,
            float time,
            float dt)
        {
            if (!_initialized || _root == null || _pivots == null ||
                _postures == null)
                return;

            dt = Mathf.Max(dt, 0f);
            if (motion.posture != _activePosture)
                BeginTransition(motion.posture);

            _transitionElapsed += dt;
            float deployedTarget = motion.posture == JetpackPosture.Stowed ? 0f : 1f;
            _deployment = Mathf.Lerp(
                _deployment, deployedTarget,
                MathsUtil.ExpDamp(8.5f * Mathf.Max(motionCharacter, 0.1f), dt));

            Vector3 desiredExhaust = DesiredExhaust(motion);
            for (int i = 0; i < _pivots.Length; i++)
            {
                Transform pivot = _pivots[i];
                if (pivot == null) continue;

                JetpackPostureSet.PolePose pose =
                    _postures.GetPose(_activePosture, i);
                float transition01 = Transition01(i);
                float rotation01 = _activePosture == JetpackPosture.Ski
                    ? SkiRotation01(_transitionElapsed, i)
                    : transition01;
                float easedTransition =
                    rotation01 * rotation01 * (3f - 2f * rotation01);

                Quaternion postureRotation = Quaternion.Slerp(
                    _fromRotation[i], pose.restRotation, easedTransition);
                Vector3 postureOffset = _activePosture == JetpackPosture.Ski
                    ? SkiSocketOffset(i, pose.socketOffset)
                    : Vector3.Lerp(
                        _fromOffset[i], pose.socketOffset, easedTransition);
                _baseRotation[i] = postureRotation;
                _baseOffset[i] = postureOffset;
                float authority = Mathf.Lerp(
                    _fromAuthority[i],
                    pose.authorityScale,
                    easedTransition);
                _baseAuthority[i] = authority;

                Quaternion counterVector = CounterVectorLayer(
                    postureRotation, desiredExhaust,
                    authority * Mathf.Max(motionCharacter, 0.1f));
                Quaternion sweep = SweepLayer(motion.localVelocity, motion.speed01, i);
                Quaternion idle = IdleLayer(_activePosture, i, time);
                Quaternion twist = TwistLayer(motion.speed01, i, time);
                Quaternion outrigger = OutriggerCantLayer(
                    _activePosture, motion.carve, i);
                Quaternion targetRotation =
                    counterVector * postureRotation * outrigger * sweep * idle * twist;

                float snap = Mathf.SmoothStep(0f, 1f,
                    Mathf.InverseLerp(0.78f, 1f, transition01));
                float frequency = pose.springFrequency *
                                  FrequencyJitter[i] *
                                  Mathf.Lerp(1f, 1.55f, snap);
                float zeta = Mathf.Clamp(
                    pose.springZeta * ZetaJitter[i],
                    0.05f, 2f);
                zeta = Mathf.Lerp(zeta, 0.42f, snap);

                pivot.localRotation = MathsUtil.SpringDamp(
                    pivot.localRotation, targetRotation,
                    ref _angularVelocity[i],
                    frequency, zeta, dt);

                Vector3 socketTarget = SocketTarget(
                    i, postureOffset, motion.verticalLoad,
                    _activePosture, motion.carve);
                if (motion.landingImpulse > 0f)
                    _socketVelocity[i] +=
                        Vector3.up * (motion.landingImpulse * 0.70f);

                Vector3 socket = MathsUtil.SpringDamp(
                    pivot.localPosition, socketTarget,
                    ref _socketVelocity[i],
                    frequency * 0.72f, Mathf.Max(zeta, 0.58f), dt);
                pivot.localPosition = ClampSocket(i, socket);
            }

            UpdateRootRoll(motion, dt);
            UpdateActuators();
        }

        void UpdateActuators()
        {
            if (_actuatorAnchors == null) return;
            for (int i = 0; i < _actuatorAnchors.Length; i++)
            {
                Transform anchor = _actuatorAnchors[i];
                Transform attach = _actuatorAttaches[i];
                Transform barrel = _actuatorBarrels[i];
                Transform piston = _actuatorPistons[i];
                if (anchor == null || attach == null || barrel == null || piston == null ||
                    !barrel.gameObject.activeInHierarchy)
                    continue;

                Vector3 start = anchor.position;
                Vector3 end = attach.position;
                PlaceActuatorSegment(
                    barrel, start, Vector3.Lerp(start, end, 0.58f));
                PlaceActuatorSegment(
                    piston, Vector3.Lerp(start, end, 0.42f), end);
            }
        }

        void PlaceActuatorSegment(Transform segment, Vector3 start, Vector3 end)
        {
            Vector3 delta = end - start;
            float length = delta.magnitude;
            if (length < 0.0001f) return;
            Vector3 direction = delta / length;
            Vector3 up = _root != null ? _root.up : Vector3.up;
            if (Mathf.Abs(Vector3.Dot(direction, up)) > 0.98f)
                up = _root != null ? _root.forward : Vector3.forward;
            segment.SetPositionAndRotation(
                (start + end) * 0.5f,
                Quaternion.LookRotation(direction, up));
            Vector3 scale = segment.localScale;
            float parentScale = segment.parent != null
                ? Mathf.Max(0.0001f, segment.parent.lossyScale.z)
                : 1f;
            scale.z = length / parentScale;
            segment.localScale = scale;
        }

        void BeginTransition(JetpackPosture posture)
        {
            for (int i = 0; i < _pivots.Length; i++)
            {
                _fromRotation[i] = _baseRotation[i];
                _fromOffset[i] = _baseOffset[i];
                _fromAuthority[i] = _baseAuthority[i];
            }
            _activePosture = posture;
            _transitionElapsed = 0f;
        }

        float Transition01(int podIndex)
        {
            if (_activePosture == JetpackPosture.Ski)
                return Mathf.Clamp01(_transitionElapsed /
                    (SkiTransitionDuration + SkiRotationDelay[podIndex]));
            float delay = DeployDelay[podIndex];
            return Mathf.Clamp01(
                (_transitionElapsed - delay) / TransitionDuration);
        }

        public static float SkiRotation01(float elapsed, int podIndex)
        {
            int index = Mathf.Clamp(podIndex, 0, SkiRotationDelay.Length - 1);
            return Mathf.Clamp01((elapsed - SkiRetractDuration -
                SkiRotationDelay[index]) / SkiRotateDuration);
        }

        Vector3 SkiSocketOffset(int podIndex, Vector3 finalPoseOffset)
        {
            Vector3 retracted = Vector3.down * MaxSocketTravel;
            float elapsed = Mathf.Max(0f, _transitionElapsed);
            if (elapsed < SkiRetractDuration)
            {
                float t = Mathf.SmoothStep(0f, 1f,
                    elapsed / SkiRetractDuration);
                return Vector3.Lerp(_fromOffset[podIndex], retracted, t);
            }

            float extensionStart = SkiRetractDuration + SkiRotateDuration +
                SkiRotationDelay[podIndex];
            if (elapsed < extensionStart)
                return retracted;

            Vector3 extended = finalPoseOffset + Vector3.up * 0.03f;
            extended.x = Mathf.Clamp(extended.x, -MaxSocketTravel, MaxSocketTravel);
            extended.y = Mathf.Clamp(extended.y, -MaxSocketTravel, MaxSocketTravel);
            extended.z = Mathf.Clamp(extended.z, -MaxSocketTravel, MaxSocketTravel);
            float extend01 = Mathf.SmoothStep(0f, 1f,
                Mathf.Clamp01((elapsed - extensionStart) / SkiExtendDuration));
            return Vector3.Lerp(retracted, extended, extend01);
        }

        Vector3 DesiredExhaust(JetpackMotionState.Snapshot motion)
        {
            if (motion.posture == JetpackPosture.Airbrake)
            {
                Vector3 diveWorld = Vector3.Slerp(
                    -_root.forward, Vector3.up, 0.45f).normalized;
                return _root.InverseTransformDirection(diveWorld).normalized;
            }

            Vector3 localGravity =
                _root.InverseTransformDirection(Physics.gravity);
            Vector3 supportedAcceleration =
                motion.localAccel - localGravity;
            return supportedAcceleration.sqrMagnitude > GravityEpsilon
                ? -supportedAcceleration.normalized
                : Vector3.down;
        }

        static Quaternion CounterVectorLayer(
            Quaternion postureRotation,
            Vector3 desiredExhaust,
            float authority)
        {
            Vector3 postureExhaust = postureRotation * Vector3.down;
            Quaternion delta = Quaternion.FromToRotation(
                postureExhaust, desiredExhaust);
            delta.ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) angle -= 360f;
            float compressed = SoftCompressAngle(Mathf.Abs(angle));
            if (angle < 0f) compressed = -compressed;
            Quaternion elastic = axis.sqrMagnitude > 0.000001f
                ? Quaternion.AngleAxis(compressed, axis.normalized)
                : Quaternion.identity;
            return Quaternion.SlerpUnclamped(
                Quaternion.identity, elastic, Mathf.Clamp01(authority));
        }

        static Quaternion SweepLayer(
            Vector3 localVelocity, float speed01, int podIndex)
        {
            float pitch = Mathf.Clamp(
                -localVelocity.z * 0.16f, -14f, 14f) * speed01;
            float roll = Mathf.Clamp(
                localVelocity.x * 0.13f, -11f, 11f) * speed01;
            float row = podIndex < 2 ? 1f : -1f;
            return Quaternion.Euler(pitch * row * 0.32f, 0f, roll);
        }

        static Quaternion IdleLayer(
            JetpackPosture posture, int podIndex, float time)
        {
            float amplitude = posture == JetpackPosture.Armed
                ? 3.2f
                : posture == JetpackPosture.Stowed ? 1.25f : 1.85f;
            float phase = NoisePhase[podIndex];
            float t = time * (0.54f + podIndex * 0.037f) + phase;
            float diagonal = podIndex == 0 || podIndex == 3 ? 1f : -1f;
            return Quaternion.Euler(
                Mathf.Sin(t * 1.13f) * amplitude * 0.62f,
                Mathf.Cos(t * 0.79f + phase) * amplitude * 0.48f,
                Mathf.Sin(t * 0.47f + phase * 0.5f) *
                amplitude * diagonal);
        }

        static Quaternion TwistLayer(
            float speed01, int podIndex, float time)
        {
            float diagonal = podIndex == 0 || podIndex == 3 ? 1f : -1f;
            float twist = Mathf.Sin(time * 0.61f + NoisePhase[podIndex]) *
                          (8f * speed01) * diagonal;
            return Quaternion.AngleAxis(twist, Vector3.down);
        }

        static Quaternion OutriggerCantLayer(
            JetpackPosture posture, float carve, int podIndex)
        {
            if (posture != JetpackPosture.Ski) return Quaternion.identity;
            float side = podIndex == 0 || podIndex == 2 ? -1f : 1f;
            float carve01 = Mathf.Clamp(carve / 40f, -1f, 1f);
            float outboard = Mathf.Max(0f, -side * carve01);
            return Quaternion.AngleAxis(side * outboard * 11f, Vector3.forward);
        }

        Vector3 SocketTarget(
            int podIndex, Vector3 postureOffset, float verticalLoad,
            JetpackPosture posture, float carve)
        {
            float loadTravel = Mathf.Clamp(
                verticalLoad / 40f, -1f, 1f) * 0.027f;
            Vector3 offset = postureOffset + Vector3.down * loadTravel;
            if (posture == JetpackPosture.Ski)
            {
                float side = podIndex == 0 || podIndex == 2 ? -1f : 1f;
                float carve01 = Mathf.Clamp(carve / 40f, -1f, 1f);
                float outboard = Mathf.Max(0f, -side * carve01);
                offset.x += side * outboard * 0.025f;
                offset.y -= outboard * 0.012f;
            }
            offset.x = Mathf.Clamp(offset.x, -MaxSocketTravel, MaxSocketTravel);
            offset.y = Mathf.Clamp(offset.y, -MaxSocketTravel, MaxSocketTravel);
            offset.z = Mathf.Clamp(offset.z, -MaxSocketTravel, MaxSocketTravel);
            return _socketRest[podIndex] + offset;
        }

        void UpdateRootRoll(JetpackMotionState.Snapshot motion, float dt)
        {
            float carve01 = motion.posture == JetpackPosture.Ski
                ? Mathf.Clamp(motion.carve / 40f, -1f, 1f)
                : 0f;
            Quaternion target = _rootRestLocalRotation *
                Quaternion.Euler(0f, 0f, -carve01 * 10f);
            _root.localRotation = MathsUtil.SpringDamp(
                _root.localRotation, target, ref _rootAngularVelocity,
                4.8f, 0.72f, dt);
        }

        Vector3 ClampSocket(int podIndex, Vector3 position)
        {
            Vector3 offset = position - _socketRest[podIndex];
            offset.x = Mathf.Clamp(offset.x, -MaxSocketTravel, MaxSocketTravel);
            offset.y = Mathf.Clamp(offset.y, -MaxSocketTravel, MaxSocketTravel);
            offset.z = Mathf.Clamp(offset.z, -MaxSocketTravel, MaxSocketTravel);

            if (Mathf.Abs(offset.x) >= MaxSocketTravel &&
                Mathf.Sign(_socketVelocity[podIndex].x) == Mathf.Sign(offset.x))
                _socketVelocity[podIndex].x = 0f;
            if (Mathf.Abs(offset.y) >= MaxSocketTravel &&
                Mathf.Sign(_socketVelocity[podIndex].y) == Mathf.Sign(offset.y))
                _socketVelocity[podIndex].y = 0f;
            if (Mathf.Abs(offset.z) >= MaxSocketTravel &&
                Mathf.Sign(_socketVelocity[podIndex].z) == Mathf.Sign(offset.z))
                _socketVelocity[podIndex].z = 0f;

            return _socketRest[podIndex] + offset;
        }

        public static float SoftCompressAngle(float angleDegrees)
        {
            float angle = Mathf.Max(0f, angleDegrees);
            if (angle <= SoftKneeDegrees) return angle;
            float range = HardMaxDegrees - SoftKneeDegrees;
            return SoftKneeDegrees +
                   range * (float)System.Math.Tanh(
                       (angle - SoftKneeDegrees) / range);
        }
    }
}
