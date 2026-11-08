using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Composes posture, measured counter-vectoring, velocity sweep and idle motion,
    /// then resolves the active tier's poles and traveling sockets with second-order springs.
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

        const float TransitionDuration = 0.40f;
        const float GravityEpsilon = 0.0001f;

        static readonly float[] FrequencyJitter =
            { 0.91f, 1.08f, 0.95f, 1.12f, 1.02f, 0.97f };
        static readonly float[] ZetaJitter =
            { 1.06f, 0.93f, 1.08f, 0.92f, 0.98f, 1.04f };
        static readonly float[] NoisePhase =
            { 0.37f, 2.11f, 4.29f, 5.83f, 1.31f, 3.47f };

        Transform _root;
        Transform[] _pivots;
        JetpackPostureSet _postures;
        JetpackPostureSet.PodRole[] _roles;
        JetpackArmorTier _tier;
        Vector3[] _angularVelocity;
        Vector3[] _socketVelocity;
        Vector3[] _socketRest;
        Quaternion[] _fromRotation;
        Vector3[] _fromOffset;
        Quaternion[] _baseRotation;
        Vector3[] _baseOffset;
        float _skiUpperLift;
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
        float _landingFlare;
        bool _initialized;

        public float Deployment => _deployment;
        public JetpackPosture ActivePosture => _activePosture;
        public float SkiUpperLift => _skiUpperLift;

        public void Configure(
            Transform root,
            Transform[] pivots,
            JetpackPostureSet postures,
            Vector3[] socketRest,
            JetpackArmorTier tier)
        {
            _root = root;
            _rootRestLocalRotation = root != null
                ? root.localRotation
                : Quaternion.identity;
            _rootAngularVelocity = Vector3.zero;
            _pivots = pivots;
            _postures = postures;
            _tier = tier;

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
                postures.TryGetPosture(tier, JetpackPosture.Stowed, out stowed);
            _roles = new JetpackPostureSet.PodRole[count];
            for (int i = 0; i < count; i++)
            {
                if (postures != null && i < postures.GetPodCount(tier))
                    _roles[i] = postures.GetRole(tier, i);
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
            _transitionElapsed = TransitionDuration + 0.1f;
            _deployment = 0f;
            _initialized = hasStowed &&
                           count == postures.GetPodCount(tier);
        }

        public void Configure(
            Transform root,
            Transform[] pivots,
            JetpackPostureSet postures,
            Vector3[] socketRest)
        {
            Configure(root, pivots, postures, socketRest, JetpackArmorTier.Medium);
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

        public void SetSkiUpperLift(float lift)
        {
            _skiUpperLift = Mathf.Max(0f, lift);
        }


        public void SetRootRestRotation(Quaternion rotation)
        {
            _rootRestLocalRotation = rotation;
            _rootAngularVelocity = Vector3.zero;
        }

        /// <summary>
        /// One-shot landing beat: the wings kick up briefly against the impact
        /// and the second-order springs sell the recoil and settle for free.
        /// </summary>
        public void NotifyLanding(float impulse01)
        {
            _landingFlare = Mathf.Max(_landingFlare, Mathf.Clamp01(impulse01));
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
                    _postures.GetPose(_tier, _activePosture, i);
                float transition01 = Transition01(i);
                float rotation01 = _activePosture == JetpackPosture.Ski &&
                    IsDetachingPod(i)
                    ? SkiRotation01(_transitionElapsed, i)
                    : transition01;
                float easedTransition =
                    rotation01 * rotation01 * (3f - 2f * rotation01);

                Quaternion postureRotation = Quaternion.Slerp(
                    _fromRotation[i], pose.restRotation, easedTransition);
                Vector3 postureOffset = _activePosture == JetpackPosture.Ski &&
                    IsDetachingPod(i)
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
                Quaternion twist = TwistLayer(_activePosture, motion.speed01, i, time);
                Quaternion outrigger = OutriggerCantLayer(
                    _activePosture, motion.carve, i);
                Quaternion airbornePhysics = AirbornePhysicsLayer(motion, i);
                Quaternion landingFlare = LandingFlareLayer(i);
                Quaternion targetRotation =
                    counterVector * postureRotation * outrigger * sweep *
                    airbornePhysics * landingFlare * idle * twist;

                float snap = Mathf.SmoothStep(0f, 1f,
                    Mathf.InverseLerp(0.78f, 1f, transition01));
                float frequency = pose.springFrequency *
                                  FrequencyJitter[i % FrequencyJitter.Length] *
                                  Mathf.Lerp(1f, 1.55f, snap);
                float zeta = Mathf.Clamp(
                    pose.springZeta * ZetaJitter[i % ZetaJitter.Length],
                    0.05f, 2f);
                // Settle firmly into the latch. The old 0.42 target added a visible
                // second bounce exactly when the mechanism should feel locked.
                zeta = Mathf.Lerp(zeta, 0.82f, snap);

                pivot.localRotation = MathsUtil.SpringDamp(
                    pivot.localRotation, targetRotation,
                    ref _angularVelocity[i],
                    frequency, zeta, dt);

                Vector3 socketTarget = SocketTarget(
                    i, postureOffset, motion, _activePosture);
                if (motion.landingImpulse > 0f)
                    _socketVelocity[i] +=
                        Vector3.up * (motion.landingImpulse * 0.70f);

                Vector3 socket = MathsUtil.SpringDamp(
                    pivot.localPosition, socketTarget,
                    ref _socketVelocity[i],
                    frequency * 0.72f, Mathf.Max(zeta, 0.58f), dt);
                pivot.localPosition = ClampSocket(i, socket);
            }

            _landingFlare = Mathf.MoveTowards(_landingFlare, 0f, dt * 2.6f);
            UpdateRootRoll(motion, dt);
            UpdateActuators();
        }

        Quaternion LandingFlareLayer(int podIndex)
        {
            if (_landingFlare <= 0.001f) return Quaternion.identity;
            float side = SideSign(podIndex);
            float row = Role(podIndex).layer == 0 ? 1f : -1f;
            return Quaternion.Euler(
                -_landingFlare * (13f + 5f * row),
                0f,
                side * _landingFlare * 6f);
        }

        // Measured attached-pose spans peak at 0.13 m; ski detaches the pods to
        // the feet and stretched these rods to 1.7-2.0 m of visible spaghetti.
        // A real ram has a stroke limit: past full span the rod stops following
        // and draws back to a docked stub aimed at its departed pod.
        const float ActuatorFullSpan = 0.30f;
        // Short enough that the retracted piston seats into the barrel against
        // the anchor housing — a 0.14 stub still read as a rod floating in air.
        const float ActuatorDockSpan = 0.055f;
        const float ActuatorDockFade = 0.25f;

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
                Vector3 delta = end - start;
                float length = delta.magnitude;
                if (length > ActuatorFullSpan)
                {
                    float excess01 = Mathf.Clamp01(
                        (length - ActuatorFullSpan) / ActuatorDockFade);
                    float span = Mathf.Lerp(
                        ActuatorFullSpan, ActuatorDockSpan, excess01);
                    end = start + delta / length * span;
                }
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
            if (_activePosture == JetpackPosture.Ski && IsDetachingPod(podIndex))
                return Mathf.Clamp01(_transitionElapsed /
                    (SkiTransitionDuration + SkiDelay(podIndex)));
            float delay = Role(podIndex).deploymentDelay;
            return Mathf.Clamp01(
                (_transitionElapsed - delay) / TransitionDuration);
        }

        public static float SkiRotation01(float elapsed, int podIndex)
        {
            return Mathf.Clamp01((elapsed - SkiRetractDuration -
                StaticSkiDelay(podIndex)) / SkiRotateDuration);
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
                SkiDelay(podIndex);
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

        Quaternion SweepLayer(
            Vector3 localVelocity, float speed01, int podIndex)
        {
            // Direction language, gated by deployment so a stowed pack never
            // flaps while sprinting. The old gains needed ~85 m/s of lateral
            // speed to reach an 11-degree cap — invisible at gameplay speeds.
            float side = SideSign(podIndex);
            float row = Role(podIndex).layer == 0 ? 1f : -1f;
            // Airstream rake: wings trail the flow, sweeping back with forward
            // speed and recovering forward when falling or reversing.
            float rake = Mathf.Clamp(localVelocity.z * 0.55f, -18f, 32f);
            // Lateral slip banks both wings toward the motion while the inside
            // wing tucks and the outside one extends — the bird read.
            float bank = Mathf.Clamp(localVelocity.x * 0.42f, -22f, 22f);
            float tuck = Mathf.Clamp(side * localVelocity.x * 0.30f, -14f, 14f);
            float gate = speed01 * _deployment;
            return Quaternion.Euler(
                (rake * (0.55f + 0.45f * row) + tuck) * gate,
                0f,
                bank * gate);
        }

        Quaternion IdleLayer(
            JetpackPosture posture, int podIndex, float time)
        {
            // Dead still when stowed or skiing. Both postures are supposed to read as
            // ONE rigid object — a pack folded into itself, or a board under the feet.
            // Per-pod desynced wobble (NoisePhase) on a folded Light pack is what made
            // its pods look like beating wings; the same wobble on a deployed board
            // is what made the board look like it was coming apart.
            if (posture == JetpackPosture.Stowed || posture == JetpackPosture.Ski)
                return Quaternion.identity;

            float amplitude = posture == JetpackPosture.Armed ? 1.55f : 1.10f;
            float phase = NoisePhase[podIndex % NoisePhase.Length];
            float t = time * (0.54f + podIndex * 0.037f) + phase;
            float diagonal = DiagonalSign(podIndex);
            return Quaternion.Euler(
                Mathf.Sin(t * 1.13f) * amplitude * 0.62f,
                Mathf.Cos(t * 0.79f + phase) * amplitude * 0.48f,
                Mathf.Sin(t * 0.47f + phase * 0.5f) *
                amplitude * diagonal);
        }

        Quaternion TwistLayer(
            JetpackPosture posture, float speed01, int podIndex, float time)
        {
            // Same rule as IdleLayer, and it mattered more here: twist scales with
            // speed01, so the fastest skiing produced the most per-pod counter-twist
            // on what should be a rigid board.
            if (posture == JetpackPosture.Stowed || posture == JetpackPosture.Ski)
                return Quaternion.identity;

            float diagonal = DiagonalSign(podIndex);
            float twist = Mathf.Sin(time * 0.61f +
                          NoisePhase[podIndex % NoisePhase.Length]) *
                          (5f * speed01) * diagonal;
            return Quaternion.AngleAxis(twist, Vector3.down);
        }

        Quaternion OutriggerCantLayer(
            JetpackPosture posture, float carve, int podIndex)
        {
            if (posture != JetpackPosture.Ski) return Quaternion.identity;
            float side = SideSign(podIndex);
            float carve01 = Mathf.Clamp(carve / 40f, -1f, 1f);
            float outboard = Mathf.Max(0f, -side * carve01);
            return Quaternion.AngleAxis(side * outboard * 9f, Vector3.forward);
        }

        /// <summary>
        /// A bounded inertial response layered after the authored posture. This is
        /// deliberately presentation-only: acceleration pushes the ball joint in all
        /// three axes while lateral air flow splays the banks slightly outboard. The
        /// existing second-order spring supplies mass, overshoot and recovery, so the
        /// motion remains alive under every character animation without modifying the
        /// Animator or gameplay physics.
        /// </summary>
        Quaternion AirbornePhysicsLayer(
            JetpackMotionState.Snapshot motion, int podIndex)
        {
            if (motion.grounded || motion.posture == JetpackPosture.Ski)
                return Quaternion.identity;

            Vector3 acceleration = Vector3.ClampMagnitude(motion.localAccel, 70f);
            Vector3 velocity = Vector3.ClampMagnitude(motion.localVelocity, 65f);
            Vector3 jerk = Vector3.ClampMagnitude(motion.jerk, 180f);
            float side = SideSign(podIndex);
            float row = Role(podIndex).layer == 0 ? 1f : -1f;

            // Braking flare: opposing acceleration and travel spread the wings
            // against the airstream — the whole pack visibly digs in.
            float closing = Mathf.Max(0f, -(velocity.z * acceleration.z));
            float flare01 = Mathf.Clamp01(closing / 900f);

            float pitch = Mathf.Clamp(
                -acceleration.z * 0.27f - acceleration.y * 0.09f * row -
                velocity.y * 0.08f,
                -22f, 22f) - flare01 * 14f;
            float yaw = Mathf.Clamp(
                acceleration.x * 0.22f + velocity.x * 0.06f +
                side * Mathf.Abs(velocity.x) * 0.09f,
                -18f, 18f) + side * flare01 * 8f;
            float roll = Mathf.Clamp(
                -acceleration.x * 0.30f + jerk.x * 0.013f +
                side * acceleration.z * 0.06f,
                -24f, 24f);
            return Quaternion.Euler(pitch, yaw, roll);
        }

        Vector3 SocketTarget(
            int podIndex, Vector3 postureOffset,
            JetpackMotionState.Snapshot motion, JetpackPosture posture)
        {
            float loadTravel = Mathf.Clamp(
                motion.verticalLoad / 40f, -1f, 1f) * 0.027f;
            Vector3 offset = postureOffset + Vector3.down * loadTravel;
            if (!motion.grounded && posture != JetpackPosture.Ski)
            {
                // Translational compliance in the ball socket. Rotation communicates
                // the large motion; this small lag makes the joint itself visibly bear
                // load without ever escaping the mechanical collar.
                Vector3 inertial = new Vector3(
                    -motion.localAccel.x * 0.00032f,
                    -motion.localAccel.y * 0.00022f,
                    -motion.localAccel.z * 0.00030f);
                offset += Vector3.ClampMagnitude(inertial, 0.018f);
            }
            if (posture == JetpackPosture.Ski)
            {
                float side = SideSign(podIndex);
                float carve01 = Mathf.Clamp(motion.carve / 40f, -1f, 1f);
                float outboard = Mathf.Max(0f, -side * carve01);
                offset.x += side * outboard * 0.025f;
                offset.y -= outboard * 0.012f;
            }
            offset.x = Mathf.Clamp(offset.x, -MaxSocketTravel, MaxSocketTravel);
            offset.y = Mathf.Clamp(offset.y, -MaxSocketTravel, MaxSocketTravel);
            offset.z = Mathf.Clamp(offset.z, -MaxSocketTravel, MaxSocketTravel);
            Vector3 armorPostureOffset = posture == JetpackPosture.Ski &&
                Role(podIndex).function == JetpackPodFunction.BackAuthority
                ? Vector3.up * _skiUpperLift
                : Vector3.zero;
            return _socketRest[podIndex] + armorPostureOffset + offset;
        }

        void UpdateRootRoll(JetpackMotionState.Snapshot motion, float dt)
        {
            float carve01 = motion.posture == JetpackPosture.Ski
                ? Mathf.Clamp(motion.carve / 40f, -1f, 1f)
                : 0f;
            // Airborne bank: the whole pack leans into lateral motion so flight
            // direction reads from the silhouette, not just the wing tips.
            float airBank = 0f;
            if (!motion.grounded && motion.posture != JetpackPosture.Ski)
                airBank = Mathf.Clamp(
                    motion.localVelocity.x * 0.35f + motion.localAccel.x * 0.12f,
                    -16f, 16f) * _deployment;
            Quaternion target = _rootRestLocalRotation *
                Quaternion.Euler(0f, 0f, -carve01 * 8f - airBank);
            _root.localRotation = MathsUtil.SpringDamp(
                _root.localRotation, target, ref _rootAngularVelocity,
                5.2f, 0.82f, dt);
        }

        Vector3 ClampSocket(int podIndex, Vector3 position)
        {
            Vector3 armorPostureOffset =
                _activePosture == JetpackPosture.Ski &&
                Role(podIndex).function == JetpackPodFunction.BackAuthority
                    ? Vector3.up * _skiUpperLift
                    : Vector3.zero;
            Vector3 effectiveRest = _socketRest[podIndex] + armorPostureOffset;
            Vector3 offset = position - effectiveRest;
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

            return effectiveRest + offset;
        }

        JetpackPostureSet.PodRole Role(int podIndex)
        {
            return _roles != null && podIndex >= 0 && podIndex < _roles.Length
                ? _roles[podIndex]
                : default;
        }

        /// <summary>
        /// Pods that leave the pack and become the ski board.
        /// </summary>
        /// <remarks>
        /// InnerSkiRail counts. Heavy's two pods are authored InnerSkiRail (its rails
        /// deploy from inside the macro housing rather than detaching outright), and
        /// testing only for SkiRotor silently excluded the entire Heavy class from the
        /// retract/rotate/extend choreography below — it fell through to the generic
        /// 0.40 s transition, which is why Heavy's board read as broken and gapped
        /// while Light and Medium did not.
        /// </remarks>
        bool IsDetachingPod(int podIndex)
        {
            JetpackPodFunction function = Role(podIndex).function;
            return function == JetpackPodFunction.SkiRotor ||
                   function == JetpackPodFunction.InnerSkiRail;
        }

        float SkiDelay(int podIndex)
        {
            return Role(podIndex).deploymentDelay * 0.72f;
        }

        static float StaticSkiDelay(int podIndex)
        {
            return Mathf.Max(0f, podIndex) * 0.01f;
        }

        float SideSign(int podIndex)
        {
            return Role(podIndex).side == JetpackPodSide.Left ? -1f : 1f;
        }

        float DiagonalSign(int podIndex)
        {
            JetpackPostureSet.PodRole role = Role(podIndex);
            bool left = role.side == JetpackPodSide.Left;
            return left == ((role.layer & 1) == 0) ? 1f : -1f;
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
