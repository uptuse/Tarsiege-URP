using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// D-3b M3 — the half of <c>OwnerPredictionController</c> that STEPS A REAL MOTOR.
    ///
    /// <para><b>Why these three are PlayMode and the rest are not.</b> A <c>PlayerMotor</c>
    /// built in edit mode has never run <c>Awake</c>, so it has no
    /// <c>CharacterController</c> and <c>PlayerMotor.Tick</c> cannot be called at all. The
    /// replay walk is the one part of this milestone whose subject IS the motor's physics, so
    /// it is measured here, against the same 22° ramp and the same
    /// <c>OfflineWorldQuery</c> ground probe the landed movement fixtures use.</para>
    ///
    /// <para><b>THE RISK §3.3 NAMES, MEASURED RATHER THAN ASSUMED.</b>
    /// <c>PlayerMotor.RestoreSimulationState</c> resets <c>_accumulator</c>,
    /// <c>_appliedStepOffset</c>, <c>_walkableCos</c>, <c>_collisionNormalCount</c> and calls
    /// <c>_probe.ResetNormal()</c>. Whether a replay that restores mid-history reproduces the
    /// original trajectory <i>through those resets</i> is a measurable property, and the plan
    /// is explicit that M3 measures it rather than assuming it — <i>"if it does not reproduce,
    /// M3 refuses"</i>, because a replay that does not reproduce is a correction loop that
    /// corrects its own replay. <see cref="ReplayFromHistoryReproducesThePredictionItReplaces"/>
    /// is that measurement.</para>
    ///
    /// <para>The forward loop below is deliberately shaped like the pipeline it stands in for:
    /// stage 1 (the controller) then the two movement substeps inside the motor's own external
    /// bracket, which is exactly what <c>SimMovementSubstepSystem</c> drives through
    /// <c>PlayerMotorMovementActor</c>. A forward path shaped differently from the replay path
    /// would make "the replay reproduces the prediction" a claim about the fixture.</para>
    /// </summary>
    public sealed class D3bOwnerPredictionControllerPlayModeTests
    {
        const float RampAngle = 22f;
        const uint FirstTick = 1u;
        const uint LastForwardTick = 40u;
        const uint CorrectionTick = 25u;

        GameObject _ramp;
        readonly List<GameObject> _spawned = new List<GameObject>();

        static float SurfaceY(float z) =>
            (0.5f - Mathf.Sin(RampAngle * Mathf.Deg2Rad) * z) /
            Mathf.Cos(RampAngle * Mathf.Deg2Rad);

        [SetUp]
        public void SetUp()
        {
            Physics.gravity = new Vector3(0f, -20f, 0f);
            _ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ramp.name = "D3bOwnerPredictionRamp";
            _ramp.transform.localScale = new Vector3(160f, 1f, 900f);
            _ramp.transform.rotation = Quaternion.Euler(RampAngle, 0f, 0f);
            _ramp.layer = GameLayers.Terrain;
            Physics.SyncTransforms();
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null) Object.DestroyImmediate(_spawned[i]);
            _spawned.Clear();
            if (_ramp != null) Object.DestroyImmediate(_ramp);
            _ramp = null;
        }

        // ------------------------------------------------------------------ fixture

        static SimulationConfig Config() => new SimulationConfig(
            SimulationProtocol.Version,
            SimulationProtocol.AuthoritativeTickRate,
            SimulationProtocol.MovementSubsteps,
            1337UL,
            new SimulationContentManifestBuilder().Build().Hash,
            1);

        static SimContext Context(ulong tick)
        {
            SimulationConfig config = Config();
            return new SimContext(
                new SimTime(new SimTick(tick), config.TickRate, config.MovementSubsteps),
                SimStage.AcceptAndValidateCommands,
                SimulationAuthority.PredictingOwner,
                SimulationExecutionMode.Prediction,
                new DeterministicRngStreams(config.MatchSeed),
                new C1UnavailableWorldQuery(),
                new C1UnavailableEntityLifecycle(),
                new C1UnavailableMutationSink(),
                new C1UnavailableEventSink(),
                config,
                new RuntimeSimDiagnostics("d3b-m3-playmode", 0));
        }

        PlayerAvatar BuildOwner()
        {
            ArmorDefinition armor =
                Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + "Light");
            Assert.IsNotNull(armor, "the real Light armor asset is required");

            const float startZ = -300f;
            var go = new GameObject("D3bPredictedOwner") { layer = GameLayers.Player };
            _spawned.Add(go);
            go.transform.position = new Vector3(0f, SurfaceY(startZ) + 1f, startZ);
            go.AddComponent<CharacterController>();
            go.AddComponent<GroundProbe>().BindWorldQuery(new OfflineWorldQuery());
            EnergyPool energy = go.AddComponent<EnergyPool>();
            PlayerMotor motor = go.AddComponent<PlayerMotor>();
            PlayerAvatar avatar = go.AddComponent<PlayerAvatar>();

            motor.ApplyArmor(armor);
            energy.SetFull();
            motor.enableRenderInterpolation = false;
            // The host owns this motor's tick boundaries, and its own Update must not also
            // advance it — the same shape SimMovementSubstepSystem composes.
            motor.enabled = false;
            motor.DrivenExternally = true;
            avatar.motor = motor;

            Physics.SyncTransforms();
            return avatar;
        }

        static OwnerPredictionController Bind(PlayerAvatar avatar, float softPosition = 0.10f)
        {
            var controller = new OwnerPredictionController(
                SimulationHostBootstrap.OwnerPredictionSystemId);
            controller.BindOwner(
                avatar,
                new CorrectionThresholds(softPosition, 2.0f, 0.5f, 20f, 8, 2.0f),
                0);
            return controller;
        }

        /// <summary>Forward, skiing down the ramp — a trajectory with real attachment edges.</summary>
        static PlayerCommand Command(uint tick) =>
            new PlayerCommand(
                tick, unchecked((ushort)tick), 0, 100, 0, 0, CommandButton.Ski, 0);

        /// <summary>
        /// One authoritative tick, shaped like the pipeline: stage 1 (the controller) then the
        /// two movement substeps inside the motor's external bracket.
        /// </summary>
        static void ForwardTick(
            OwnerPredictionController controller, PlayerMotor motor, uint tick)
        {
            controller.SubmitCommand(Command(tick));
            controller.Tick(Context(tick));

            SimTime time = Context(tick).Time;
            float substepSeconds = (float)time.SubstepSeconds;
            motor.BeginExternalTick();
            for (int substep = 0; substep < time.SubstepsPerTick; substep++)
                motor.Tick(substepSeconds);
            motor.EndExternalTick();
        }

        static void DriveForward(
            OwnerPredictionController controller, PlayerMotor motor, uint first, uint last)
        {
            for (uint tick = first; tick <= last; tick++)
                ForwardTick(controller, motor, tick);
        }

        static Dictionary<uint, PlayerMovementState> Snapshot(
            OwnerPredictionController controller, uint first, uint last)
        {
            var states = new Dictionary<uint, PlayerMovementState>();
            for (uint tick = first; tick <= last; tick++)
            {
                Assert.That(
                    controller.History.TryGetPredictedState(tick, out PlayerMovementState state),
                    Is.True, "tick " + tick + " must be retained before the correction");
                states[tick] = state;
            }
            return states;
        }

        /// <summary>
        /// The same state with <c>Skiing</c> flipped and every other field byte-identical —
        /// row 4b's trajectory-neutral escalation lever.
        ///
        /// <para><c>MovementDivergence</c> counts <c>SkiingDisagrees</c> inside
        /// <c>AnyBranchDisagreement</c>, so this trips the ladder's branch rung with position
        /// and velocity error at EXACTLY zero. It cannot change the trajectory:
        /// <c>PlayerMotor:764</c> assigns <c>_skiing = _attached || (skiHeld &amp;&amp;
        /// effectiveGrounded &amp;&amp; _skiExitTimer &gt; 0f)</c> at the top of every substep,
        /// ahead of every read of it, so a restored value is dead on arrival. <c>Attached</c> is
        /// deliberately NOT flipped — that one IS an initial condition the integrator consumes.</para>
        /// </summary>
        static PlayerMovementState WithSkiingFlipped(in PlayerMovementState state)
        {
            PlayerMovementState flipped = state;
            flipped.Skiing = !state.Skiing;
            return flipped;
        }

        static Vector3 Position(in PlayerMovementState state) =>
            new Vector3(state.Position.X, state.Position.Y, state.Position.Z);

        static Vector3 Velocity(in PlayerMovementState state) =>
            new Vector3(state.Velocity.X, state.Velocity.Y, state.Velocity.Z);

        // ------------------------------------------------------- the measurement §3.3 asks for

        [UnityTest]
        public IEnumerator ReplayFromHistoryReproducesThePredictionItReplaces()
        {
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            DriveForward(controller, avatar.motor, FirstTick, LastForwardTick);
            Assert.That(controller.PredictedTickCount,
                Is.EqualTo((long)(LastForwardTick - FirstTick)),
                "the forward run must have predicted real ticks, or the replay below " +
                "replays nothing and passes for the wrong reason");

            Dictionary<uint, PlayerMovementState> before =
                Snapshot(controller, CorrectionTick + 1u, LastForwardTick - 1u);
            Assert.That(
                Vector3.Distance(
                    Position(before[CorrectionTick + 1u]),
                    Position(before[LastForwardTick - 1u])),
                Is.GreaterThan(1f),
                "the ramp must actually have moved the avatar across the replay range — a " +
                "stationary trajectory reproduces itself trivially");

            // THE DOOR — REBUILT AT ROW 4b, and the property it protects is unchanged.
            //
            // It still carries the owner's OWN recorded state at CorrectionTick, so anything
            // the replay changes is the RESETS' doing and nothing else; using a divergent
            // state would confound the property under test with the divergence that provoked
            // it. What changed is the LEVER that makes the ladder demand a restore.
            //
            // The M3 door forged `LastAcceptedSequence = 0xBEEF` — "a sequence the owner never
            // sent" — to trip rung 3. Under OQ-B12bis (BUNDLE_PLAN §12) the sequence is no
            // longer a cross-check against a tick-addressed entry, it is THE ADDRESSING KEY, so
            // that forge no longer means what it used to mean. Measured, not assumed: 0xBEEF is
            // 48879 and the history's newest sequence is 40, a true gap of 48839 — beyond the
            // 32768 at which SequenceMath's own contract says wrap is ambiguous. Every entry
            // therefore reads as NEWER than Q, nothing resolves, and the honest answer is
            // rung 1 `rollback_history_exhausted` → the planner's snap arm → history reset →
            // ZERO ticks replayed. Correct behaviour; the wrong door.
            //
            // AND RUNG 3 CANNOT BE THE DOOR ANY MORE, structurally rather than incidentally:
            // rung 3 requires Q to be ahead of the newest sequence this owner authored, and
            // under the ≤ rule any such Q resolves to the NEWEST entry — which has nothing
            // after it to replay. "The server names a command I never sent" and "restore me
            // fifteen ticks back" are now mutually exclusive, which is the design being
            // honest rather than the test being weakened.
            //
            // THE NEW DOOR IS RUNG 4, and it is chosen because it is the one escalation that
            // is TRAJECTORY-NEUTRAL. Q is a REAL authored sequence (the one recorded at
            // CorrectionTick), so addressing resolves to CorrectionTick with fifteen ticks
            // after it. The state is byte-identical except `Skiing`, which is flipped: that
            // makes MovementDivergence.SkiingDisagrees true — so AnyBranchDisagreement fires
            // and, with the grace window at 0, escalates on the first disagreement — while
            // leaving position and velocity error EXACTLY zero. The flip cannot perturb the
            // replay: PlayerMotor:764 recomputes `_skiing` from `_attached`, `skiHeld`,
            // `effectiveGrounded` and `_skiExitTimer` at the top of every substep, before any
            // use of it, so the restored value is overwritten before it is ever read. And that
            // claim is not taken on trust either — `attachmentMismatches` below compares
            // Skiing across every replayed tick and would catch it if it were false.
            Assert.That(
                controller.History.TryGetPredictedState(
                    CorrectionTick, out PlayerMovementState authoritative),
                Is.True);
            Assert.That(
                controller.History.TryGetSequence(
                    CorrectionTick, out ushort authoritativeSequence),
                Is.True);

            controller.EnqueueCorrection(
                new OwnerCorrection(
                    CorrectionTick, authoritativeSequence, WithSkiingFlipped(authoritative)));
            ForwardTick(controller, avatar.motor, LastForwardTick + 1u);

            Assert.That(controller.Counters.HardSnaps, Is.EqualTo(1L),
                "the branch disagreement must have reached the ladder — if it did not, no " +
                "restore happened and this test measured nothing");
            Assert.That(controller.ReplayedTickCount, Is.GreaterThan(0L),
                "and the plan must have REPLAYED rather than snapped: a snap discards the " +
                "history, which is the case this test is not about");
            Assert.That(controller.TryGetLastRestoreTick(out uint restoreTick), Is.True);
            Assert.That(restoreTick, Is.EqualTo(CorrectionTick));

            float maxPositionError = 0f;
            float maxVelocityError = 0f;
            int attachmentMismatches = 0;
            for (uint tick = CorrectionTick + 1u; tick <= LastForwardTick - 1u; tick++)
            {
                Assert.That(
                    controller.History.TryGetPredictedState(
                        tick, out PlayerMovementState after),
                    Is.True, "tick " + tick + " must still be retained after the replay");

                PlayerMovementState original = before[tick];
                maxPositionError = Mathf.Max(maxPositionError,
                    Vector3.Distance(Position(original), Position(after)));
                maxVelocityError = Mathf.Max(maxVelocityError,
                    Vector3.Distance(Velocity(original), Velocity(after)));
                if (original.Attached != after.Attached ||
                    original.Skiing != after.Skiing ||
                    original.WasGrounded != after.WasGrounded)
                    attachmentMismatches++;
            }

            // The tolerance is the one FixedStepEquivalenceTests already uses for its own
            // equivalence claim on this ramp, cited rather than invented here.
            Assert.That(maxPositionError, Is.LessThanOrEqualTo(0.02f),
                "a replay that does not reproduce the prediction it replaces is a " +
                "correction loop that corrects its own replay — §3.3's refusal condition. " +
                "Max position error: " + maxPositionError);
            Assert.That(maxVelocityError, Is.LessThanOrEqualTo(0.02f),
                "max velocity error: " + maxVelocityError);
            Assert.That(attachmentMismatches, Is.Zero,
                "a branch that flipped across the replay is a bifurcation the correction " +
                "ladder would then escalate on every following correction");

            yield return null;
        }

        [UnityTest]
        public IEnumerator ReplayReAppliesCommandsAndNotStates()
        {
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            DriveForward(controller, avatar.motor, FirstTick, LastForwardTick);
            Dictionary<uint, PlayerMovementState> before =
                Snapshot(controller, CorrectionTick + 1u, LastForwardTick - 1u);

            var recordedSequences = new Dictionary<uint, ushort>();
            for (uint tick = CorrectionTick + 1u; tick <= LastForwardTick - 1u; tick++)
            {
                Assert.That(
                    controller.History.TryGetSequence(tick, out ushort sequence), Is.True);
                recordedSequences[tick] = sequence;
            }

            // A correction that genuinely disagrees: the same tick, lifted 3 m. If replay
            // copied stored STATES back, ticks after the restore would be untouched. Because
            // it re-runs the recorded COMMANDS from a different starting state, every one of
            // them moves — which is the discriminator, and it is why the history holds both
            // halves but Rewrite takes only the state.
            Assert.That(
                controller.History.TryGetPredictedState(
                    CorrectionTick, out PlayerMovementState recorded),
                Is.True);
            var lifted = new PlayerMovementState
            {
                Position = new SimVec3(
                    recorded.Position.X, recorded.Position.Y + 3f, recorded.Position.Z),
                PreviousPosition = recorded.PreviousPosition,
                Velocity = recorded.Velocity,
                Acceleration = recorded.Acceleration,
                SimulationTick = recorded.SimulationTick,
                DiveRamp = recorded.DiveRamp,
                GroundExemptTimer = recorded.GroundExemptTimer,
                SkiExitTimer = recorded.SkiExitTimer,
                ReattachTimer = recorded.ReattachTimer,
                LastLandingQuality = recorded.LastLandingQuality,
                WasGrounded = recorded.WasGrounded,
                Skiing = recorded.Skiing,
                Jetting = recorded.Jetting,
                Diving = recorded.Diving,
                Attached = recorded.Attached
            };

            controller.EnqueueCorrection(
                new OwnerCorrection(
                    CorrectionTick, unchecked((ushort)CorrectionTick), lifted));
            ForwardTick(controller, avatar.motor, LastForwardTick + 1u);

            Assert.That(controller.ReplayedTickCount, Is.GreaterThan(0L),
                "the replay must have run");

            int moved = 0;
            for (uint tick = CorrectionTick + 1u; tick <= LastForwardTick - 1u; tick++)
            {
                Assert.That(
                    controller.History.TryGetPredictedState(
                        tick, out PlayerMovementState after),
                    Is.True);
                if (Vector3.Distance(Position(before[tick]), Position(after)) > 1e-4f) moved++;

                // AND THE COMMAND IS UNTOUCHED. Rewrite deliberately has no overload that
                // takes both an existing tick and a command: re-deriving the command would
                // make the replay a different experiment from the one the server was sent.
                Assert.That(
                    controller.History.TryGetSequence(tick, out ushort sequence), Is.True);
                Assert.That(sequence, Is.EqualTo(recordedSequences[tick]),
                    "replay must never invent or revise a command — tick " + tick);
            }

            Assert.That(moved, Is.EqualTo(before.Count),
                "EVERY replayed tick must have moved. A replay that wrote stored states back " +
                "would leave them all identical, which is the failure this test discriminates");

            yield return null;
        }

        [UnityTest]
        public IEnumerator TheRestoreTickPassedToEvictionIsThePlansRestoreTickAndIsComputedOnce()
        {
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            DriveForward(controller, avatar.motor, FirstTick, LastForwardTick);

            Assert.That(controller.TryGetLastRestoreTick(out _), Is.False,
                "nothing has been restored yet — a restore tick that existed here would be " +
                "a leftover, and OQ-7 is precisely about the value being computed ONCE");

            // The same row-4b door as ReplayFromHistoryReproducesThePredictionItReplaces, and
            // for the same reason: Q must be a REAL authored sequence or the ≤ rule resolves
            // nothing and the plan snaps instead of replaying — see that test for the measured
            // arithmetic. The escalation is the trajectory-neutral Skiing flip.
            Assert.That(
                controller.History.TryGetPredictedState(
                    CorrectionTick, out PlayerMovementState authoritative),
                Is.True);
            Assert.That(
                controller.History.TryGetSequence(
                    CorrectionTick, out ushort authoritativeSequence),
                Is.True);
            controller.EnqueueCorrection(
                new OwnerCorrection(
                    CorrectionTick, authoritativeSequence, WithSkiingFlipped(authoritative)));

            // Capture the planner's own inputs at the moment the controller will use them:
            // the append for LastForwardTick happens inside the next Tick, so the planner
            // sees a history whose newest is LastForwardTick.
            ForwardTick(controller, avatar.motor, LastForwardTick + 1u);

            Assert.That(controller.TryGetLastRestoreTick(out uint restoreTick), Is.True);

            ReconciliationPlan recomputed = ReconciliationPlanner.Plan(
                CorrectionTick,
                LastForwardTick,
                controller.History.OldestTick,
                LastForwardTick,
                (int)(LastForwardTick - CorrectionTick),
                false,
                0u);

            Assert.That(recomputed.ShouldReplay, Is.True,
                "the recomputation must reach the same arm, or it is not the same plan");
            Assert.That(restoreTick, Is.EqualTo(recomputed.RestoreTick),
                "OQ-7's whole content: the value handed to CommittedEventLog.EvictPendingAfter " +
                "is the PLAN's RestoreTick and is never computed a second time. M5 makes the " +
                "call; M3 pins the value it will be given");
            Assert.That(restoreTick, Is.EqualTo(CorrectionTick));

            yield return null;
        }
    }
}
