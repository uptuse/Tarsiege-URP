using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-3b M3 — <c>OwnerPredictionController</c>, the half that is a DECISION and therefore
    /// belongs in EditMode.
    ///
    /// <para><b>What is here and what is not, measured rather than preferred.</b> A
    /// <c>PlayerMotor</c> built in edit mode has never run <c>Awake</c> — Unity does not run it
    /// for a non-<c>ExecuteAlways</c> MonoBehaviour outside play mode, the same constraint M1
    /// and M2 measured — so its <c>CharacterController</c> reference is null and
    /// <c>PlayerMotor.Tick</c> cannot be called. Everything that does NOT step the motor is
    /// here: the history bookkeeping, the ladder wiring, the depth-1 slot, the refusal path,
    /// the emissions and the two ownership assertions. Everything that DOES step it — the
    /// replay walk — is <c>D3bOwnerPredictionControllerPlayModeTests</c>, with a real motor on
    /// a real surface, because "the replay reproduces the prediction it replaces" is a claim
    /// about physics and cannot be asserted against a motor that never moved.</para>
    ///
    /// <para>Zero protocol atoms: nothing in this milestone lives under
    /// <c>Assets/Scripts/Simulation/</c>.</para>
    /// </summary>
    public sealed class D3bOwnerPredictionControllerTests
    {
        readonly List<GameObject> _spawned = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null) UnityEngine.Object.DestroyImmediate(_spawned[i]);
            _spawned.Clear();
        }

        // ------------------------------------------------------------------ fixture

        /// <summary>
        /// Thresholds wide enough that an ordinary tick is inside the band and narrow enough
        /// that the test's own offsets cross it deliberately. <b>They are the TEST's numbers,
        /// not the product's</b> — <see cref="CorrectionThresholds"/> deliberately ships no
        /// default, because the shipping values are D-3 matrix parameters that belong in
        /// <c>docs/MULTIPLAYER_D3_PREREGISTRATION.md</c> (M6) and a default written into a type
        /// would be a threshold nobody preregistered.
        /// </summary>
        static CorrectionThresholds Thresholds(
            float softPosition = 0.10f, float hardPosition = 2.0f) =>
            new CorrectionThresholds(softPosition, hardPosition, 0.50f, 20f, 8, 2.0f);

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
                new RuntimeSimDiagnostics("d3b-m3", 0));
        }

        PlayerAvatar BuildOwner()
        {
            var go = new GameObject("D3bOwner");
            _spawned.Add(go);
            PlayerMotor motor = go.AddComponent<PlayerMotor>();
            PlayerAvatar avatar = go.AddComponent<PlayerAvatar>();
            // Awake does not run in edit mode, so the wiring Awake would do is done here.
            avatar.motor = motor;
            return avatar;
        }

        static OwnerPredictionController Bind(
            PlayerAvatar avatar, in CorrectionThresholds thresholds, int grace = 0)
        {
            var controller = new OwnerPredictionController(
                SimulationHostBootstrap.OwnerPredictionSystemId);
            controller.BindOwner(avatar, thresholds, grace);
            return controller;
        }

        static PlayerCommand Command(uint tick, ushort sequence, sbyte moveY = 100) =>
            new PlayerCommand(tick, sequence, 0, moveY, 0, 0, CommandButton.None, 0);

        /// <summary>
        /// Runs ticks <c>first</c>..<c>last</c> inclusive, one command each. The controller
        /// appends the OUTCOME of tick T at the top of tick T+1, so after this the history
        /// holds <c>first</c>..<c>last-1</c>.
        /// </summary>
        static void Drive(OwnerPredictionController controller, uint first, uint last)
        {
            for (uint tick = first; tick <= last; tick++)
            {
                controller.SubmitCommand(Command(tick, unchecked((ushort)tick)));
                controller.Tick(Context(tick));
            }
        }

        /// <summary>
        /// Row 11 (BUNDLE_PLAN §18) — the branch-sample ring's algebra: staged once per
        /// closed tick, drained oldest-first and contiguous, and a full ring drops the OLDEST
        /// and COUNTS (a measurement condition, never a throw on the tick path). Driving
        /// ticks 1..40 closes 39 ticks against a capacity of 32, so exactly 7 drop and the
        /// survivors are ticks 8..39 in order.
        /// </summary>
        [Test]
        public void TheBranchSampleRingDropsOldestAndCounts()
        {
            OwnerPredictionController controller = Bind(BuildOwner(), Thresholds());
            Drive(controller, 1u, 40u);

            Assert.That(controller.DroppedBranchSampleCount, Is.EqualTo(7L),
                "39 closed ticks against capacity 32 must drop exactly the 7 oldest — " +
                "silently losing a sample would put an unannounced hole in the phase stream");

            uint expected = 8u;
            while (controller.TryTakeBranchSample(
                       out uint tick, out bool _, out bool replayed))
            {
                Assert.That(tick, Is.EqualTo(expected),
                    "drain order must be oldest-first and contiguous");
                Assert.That(replayed, Is.False,
                    "no replay ran in this drive — every sample is the forward prediction's");
                expected++;
            }
            Assert.That(expected, Is.EqualTo(40u),
                "the drain must yield exactly the 32 surviving ticks, 8..39");
            Assert.That(controller.TryTakeBranchSample(out _, out _, out _), Is.False,
                "a drained ring answers false, never repeats");
        }

        static PlayerMovementState StateAt(Vector3 position, ushort schemaProbe = 0)
        {
            return new PlayerMovementState
            {
                Position = new SimVec3(position.x, position.y, position.z),
                PreviousPosition = new SimVec3(position.x, position.y, position.z),
                Velocity = new SimVec3(0f, 0f, 0f),
                Acceleration = new SimVec3(0f, 0f, 0f),
                SimulationTick = schemaProbe,
                DiveRamp = 0f,
                GroundExemptTimer = 0f,
                SkiExitTimer = 0f,
                ReattachTimer = 0f,
                LastLandingQuality = 0f,
                WasGrounded = false,
                Skiing = false,
                Jetting = false,
                Diving = false,
                Attached = false
            };
        }

        // ------------------------------------------------------------------ the forward path

        [Test]
        public void APredictedTickAppendsExactlyOneHistoryEntry()
        {
            OwnerPredictionController controller = Bind(BuildOwner(), Thresholds());

            Assert.That(controller.History.Count, Is.Zero,
                "a freshly bound owner has predicted nothing");

            Drive(controller, 1u, 6u);

            // Five appends for six ticks: the outcome of tick T is captured at the top of
            // T+1, because that is the first moment after the tick at which the motor is
            // guaranteed to be at a tick boundary. Tick 6's outcome is still pending.
            Assert.That(controller.History.Count, Is.EqualTo(5),
                "exactly one history entry per COMPLETED predicted tick — not zero (the " +
                "append never ran) and not two (the command ring and the state ring got out " +
                "of step, which is the misalignment OwnerPredictionHistory is one type to " +
                "make unrepresentable)");
            Assert.That(controller.PredictedTickCount, Is.EqualTo(5L));
            Assert.That(controller.History.OldestTick, Is.EqualTo(1u));
            Assert.That(controller.History.NewestTick, Is.EqualTo(5u));

            // The command really is the one that was submitted, per tick. A history whose
            // commands were re-derived rather than recorded would replay a different
            // experiment than the one the server was sent.
            for (uint tick = 1u; tick <= 5u; tick++)
            {
                Assert.That(controller.History.TryGetSequence(tick, out ushort sequence),
                    Is.True, "tick " + tick + " must be retained");
                Assert.That(sequence, Is.EqualTo((ushort)tick));
            }
        }

        [Test]
        public void AControllerWithNoOwnerPredictsNothingAndDoesNotThrow()
        {
            // The shipping composition registers the controller with NO owner, because the
            // registration seam closes on the pipeline's first Advance while the avatar spawns
            // many frames later. So an unbound tick is the NORMAL state of a fresh client
            // session, and it has to be a cheap no-op rather than a latched fatal.
            var controller = new OwnerPredictionController(
                SimulationHostBootstrap.OwnerPredictionSystemId);

            Assert.That(controller.IsOwnerBound, Is.False);
            for (uint tick = 1u; tick <= 4u; tick++)
            {
                controller.SubmitCommand(Command(tick, unchecked((ushort)tick)));
                Assert.DoesNotThrow(() => controller.Tick(Context(tick)));
            }

            Assert.That(controller.History.Count, Is.Zero);
            Assert.That(controller.PredictedTickCount, Is.Zero);
        }

        [Test]
        public void TheStageHookIsAcceptAndValidateCommandsAndRunsBeforeCommandIngest()
        {
            var controller = new OwnerPredictionController(
                SimulationHostBootstrap.OwnerPredictionSystemId);

            // §C16: "an incoming owner correction enters a reconciliation queue, consumed at
            // `accept commands`". Stage 1 by contract, and BEFORE the ingest system so a tick
            // that consumes a correction replays before it ingests this tick's command.
            Assert.That(controller.Stage, Is.EqualTo(SimStage.AcceptAndValidateCommands));
            Assert.That((int)SimStage.AcceptAndValidateCommands, Is.EqualTo(1));

            var ingest = new SimCommandIngestSystem(
                SimulationHostBootstrap.CommandIngestSystemId,
                new SimCommandQueue(4),
                new PlayerAvatarCommandApplier());
            Assert.That(ingest.Stage, Is.EqualTo(controller.Stage),
                "the two share a stage, so the ORDER within it is what decides which runs " +
                "first — a stage difference would make this assertion vacuous");
            Assert.That(controller.OrderWithinStage, Is.LessThan(ingest.OrderWithinStage),
                "the controller must sort ahead of command ingest");

            Assert.Throws<InvalidOperationException>(
                () => controller.Tick(WrongStage(1UL)),
                "a system handed the wrong stage must refuse rather than run somewhere it " +
                "was never ordered against — and it must refuse BEFORE the owner check, or " +
                "an unbound controller would swallow a misordered pipeline silently");
        }

        static SimContext WrongStage(ulong tick)
        {
            SimulationConfig config = Config();
            return new SimContext(
                new SimTime(new SimTick(tick), config.TickRate, config.MovementSubsteps),
                SimStage.MovementSubstep1,
                SimulationAuthority.PredictingOwner,
                SimulationExecutionMode.Prediction,
                new DeterministicRngStreams(config.MatchSeed),
                new C1UnavailableWorldQuery(),
                new C1UnavailableEntityLifecycle(),
                new C1UnavailableMutationSink(),
                new C1UnavailableEventSink(),
                config,
                new RuntimeSimDiagnostics("d3b-m3", 0));
        }

        // ------------------------------------------------------------------ the ladder wiring

        [Test]
        public void ABlendEmitsCorrectionAppliedWithBlendTrue()
        {
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());
            Drive(controller, 1u, 6u);           // history holds 1..5

            // A divergence between the soft (0.10 m) and hard (2.0 m) thresholds, naming the
            // tick that is NEWEST once tick 7 has closed tick 6 — so the plan has nothing
            // retained after it to replay and the assertion is about the DECISION rather than
            // about a replay walk (which is PlayMode's, because it steps a real motor).
            controller.EnqueueCorrection(new OwnerCorrection(6u, 6, StateAt(new Vector3(0f, 0f, 0.5f))));
            controller.SubmitCommand(Command(7u, 7));
            controller.Tick(Context(7u));

            Assert.That(controller.Counters.SoftCorrections, Is.EqualTo(1L),
                "a divergence past the soft threshold and below the hard one is a soft " +
                "correction, and the ladder is what said so");
            Assert.That(controller.Counters.HardSnaps, Is.Zero);

            Assert.That(
                controller.TryTakeCorrectionReport(
                    out bool blend, out float magnitude, out string reason, out uint tick),
                Is.True,
                "state MOVED, so correction_applied is emitted — the event exists to count " +
                "exactly the movements the D-3 budgets are stated over");
            Assert.That(blend, Is.True, "`blend` is what distinguishes the two budgets");
            Assert.That(magnitude, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(reason, Is.EqualTo("correction_position_threshold"),
                "REGISTERED-STRING-WINS: the reason is resolved from the diagnostic code, " +
                "never retyped");
            Assert.That(tick, Is.EqualTo(6u));

            Assert.That(controller.TryTakeCorrectionReport(out _, out _, out _, out _),
                Is.False, "the drain is take-once, or one correction reports twice");

            Assert.That(avatar.motor.SimulationPosition.z, Is.EqualTo(0.5f).Within(1e-4f),
                "a soft correction sets SIMULATION state to authority EXACTLY — 'soft' " +
                "describes the picture, never the simulation");
            Assert.That(controller.HasAppliedCorrection, Is.True);
            Assert.That(controller.LastAppliedCorrectionTick, Is.EqualTo(6u));
        }

        /// <summary>
        /// <b>ROW 6b (OQ-B13, BUNDLE_PLAN §13) MOVED THE RETAINED-HISTORY FORM OF THIS TEST TO
        /// PLAYMODE, and the reason is the same measured constraint this file opens with.</b>
        /// The exhausted snap now HARVESTS the in-flight commands and re-drives them through the
        /// motor before recording them, so an exhausted snap on a NON-EMPTY history steps
        /// <c>PlayerMotor.Tick</c> — which an edit-mode motor cannot do, because it never ran
        /// <c>Awake</c> and has no <c>GroundProbe</c>. It is asserted, far more strongly, by
        /// <c>D3bExhaustedConvergenceTests</c> (PlayMode): the harvested set, its order, its
        /// sequences, the rollback cap, the §C5 branch reset AND the absorbing-state pin.
        ///
        /// <para>What stays here is the DECISION, which is what this file is for: an exhausted
        /// correction on an owner with nothing in flight escalates to a hard snap, emits
        /// <c>correction_applied</c> with <c>blend = false</c> under OQ-5's split code, and adopts
        /// the authoritative state wholesale. Nothing is in flight, so the harvest is empty and
        /// the re-record does not run — which is itself part of §13's contract rather than a
        /// convenience.</para>
        /// </summary>
        [Test]
        public void ASnapEmitsCorrectionAppliedWithBlendFalse()
        {
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());

            // A correction for a tick the history never held. Rung 1 of the ladder: there is
            // nothing to restore to, so it ESCALATES to a hard snap rather than stranding the
            // owner with a coded excuse (C-D3-4, "escalate, never strand").
            controller.EnqueueCorrection(new OwnerCorrection(100u, 100, StateAt(new Vector3(9f, 0f, 0f))));
            controller.SubmitCommand(Command(207u, 207));
            controller.Tick(Context(207u));

            Assert.That(controller.Counters.HardSnaps, Is.EqualTo(1L));
            Assert.That(controller.Counters.SoftCorrections, Is.Zero);

            Assert.That(
                controller.TryTakeCorrectionReport(
                    out bool blend, out _, out string reason, out uint tick),
                Is.True);
            Assert.That(blend, Is.False,
                "a hard snap must count against the hard-snap budget rather than hide " +
                "inside a blend");
            Assert.That(reason, Is.EqualTo("rollback_history_exhausted"),
                "OQ-5's split: 'grow the history' and 'reduce the correction latency' are " +
                "different operator actions and must never share a counter");
            Assert.That(tick, Is.EqualTo(100u));

            Assert.That(avatar.motor.SimulationPosition.x, Is.EqualTo(9f).Within(1e-4f));
            Assert.That(controller.History.IsEmpty, Is.True,
                "§C5 pairs the history reset with the snap, and with NOTHING IN FLIGHT there is " +
                "nothing for §13's anchored re-record to put back: the reset stands alone, " +
                "exactly as it did before OQ-B13. The in-flight case is " +
                "D3bExhaustedConvergenceTests.TheExhaustedSnapReplaysOnlyInFlightCommands");
            Assert.That(controller.ReplayedTickCount, Is.Zero,
                "and no command was re-driven — an owner with an empty history has none to " +
                "re-drive, which is the boundary condition §13's harvest is defined at");
        }

        [Test]
        public void AnEchoCorrectionEmitsNothingAndMovesNothing()
        {
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());
            Drive(controller, 1u, 6u);

            var correction = new OwnerCorrection(6u, 6, StateAt(new Vector3(0f, 0f, 0.5f)));
            controller.EnqueueCorrection(in correction);
            controller.SubmitCommand(Command(7u, 7));
            controller.Tick(Context(7u));

            Assert.That(controller.TryTakeCorrectionReport(out _, out _, out _, out _),
                Is.True, "the FIRST delivery is a real correction");
            long softAfterFirst = controller.Counters.SoftCorrections;
            Vector3 afterFirst = avatar.motor.SimulationPosition;

            // §C2 permits the server to restate a correction the owner has already folded in.
            // That is redundancy, not an event: counting it would inflate exactly the rate
            // the "< 2 soft corrections/s" budget is stated over.
            controller.EnqueueCorrection(in correction);
            controller.SubmitCommand(Command(8u, 8));
            controller.Tick(Context(8u));

            Assert.That(controller.TryTakeCorrectionReport(out _, out _, out _, out _),
                Is.False, "an echo emits NOTHING");
            Assert.That(controller.Counters.SoftCorrections, Is.EqualTo(softAfterFirst),
                "and is not counted as a correction");
            Assert.That(controller.Counters.HardSnaps, Is.Zero);
            Assert.That(avatar.motor.SimulationPosition, Is.EqualTo(afterFirst),
                "and moves nothing");
            Assert.That(controller.LastAppliedCorrectionTick, Is.EqualTo(6u),
                "the echo rung's anchor is the last APPLIED correction and an echo does not " +
                "move it");
        }

        [Test]
        public void ARefusedCorrectionMovesNothingAndIsNotCountedAsACorrection()
        {
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());
            Drive(controller, 1u, 6u);
            Vector3 before = avatar.motor.SimulationPosition;

            PlayerMovementState malformed = StateAt(new Vector3(float.NaN, 0f, 0f));
            Assert.That(malformed.Validate().IsValid, Is.False,
                "the fixture must really be malformed, or this test refuses nothing");

            controller.EnqueueCorrection(new OwnerCorrection(6u, 6, malformed));
            controller.SubmitCommand(Command(7u, 7));

            Assert.DoesNotThrow(() => controller.Tick(Context(7u)),
                "PlayerMotor.RestoreSimulationState THROWS on an invalid state, and a throw " +
                "from the correction path would latch a fatal — which is never fixed by " +
                "catching. The controller must not REACH the restore with an unvalidated " +
                "state in the first place");

            Assert.That(controller.Counters.RefusedCorrections, Is.EqualTo(1L));
            Assert.That(controller.Counters.SoftCorrections, Is.Zero,
                "a refusal is not a correction — folding it in would let a peer spamming " +
                "garbage blow the budget without ever moving the avatar");
            Assert.That(controller.Counters.HardSnaps, Is.Zero);
            Assert.That(controller.TryTakeCorrectionReport(out _, out _, out _, out _),
                Is.False);
            Assert.That(avatar.motor.SimulationPosition, Is.EqualTo(before));
            Assert.That(controller.HasAppliedCorrection, Is.False);
        }

        // ------------------------------------------------------------------ OQ-B6, the slot

        [Test]
        public void TheCorrectionQueueIsADepthOneLatestWinsSlot()
        {
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());
            Drive(controller, 1u, 8u);           // history holds 1..7

            // Three arrivals between two ticks — the impaired case a Reliable 60 Hz stream
            // produces. OQ-B6: keep-newest-only, and the supersession is COUNTED.
            controller.EnqueueCorrection(new OwnerCorrection(6u, 6, StateAt(new Vector3(0f, 0f, 1f))));
            Assert.That(controller.PendingCorrectionCount, Is.EqualTo(1));
            controller.EnqueueCorrection(new OwnerCorrection(7u, 7, StateAt(new Vector3(0f, 0f, 2f))));
            controller.EnqueueCorrection(new OwnerCorrection(8u, 8, StateAt(new Vector3(0f, 0f, 0.5f))));

            Assert.That(controller.PendingCorrectionCount, Is.EqualTo(1),
                "depth ONE: a queue that grew would be the unbounded ingress §C16 forbids");
            Assert.That(controller.SupersededCorrectionCount, Is.EqualTo(2L),
                "superseded corrections are counted as instance state — the " +
                "UnackedOverflowCount pattern. No new trace event and no new diagnostic " +
                "code: the D-3 code set is frozen at three members");

            // A REORDERED arrival must not evict the newer resident. Ticks are a wrapping
            // 32-bit counter, so "newer" is TickMath's answer and never a bare comparison.
            controller.EnqueueCorrection(new OwnerCorrection(5u, 5, StateAt(new Vector3(0f, 0f, 50f))));
            Assert.That(controller.SupersededCorrectionCount, Is.EqualTo(2L),
                "an older arrival supersedes nothing");

            controller.SubmitCommand(Command(9u, 9));
            controller.Tick(Context(9u));

            Assert.That(
                controller.TryTakeCorrectionReport(out _, out _, out _, out uint tick),
                Is.True);
            Assert.That(tick, Is.EqualTo(8u),
                "the NEWEST correction is the one that was applied");
            Assert.That(controller.PendingCorrectionCount, Is.Zero,
                "at most ONE correction is consumed per tick and the slot is then empty");
            Assert.That(controller.LastAppliedCorrectionTick, Is.EqualTo(8u),
                "the echo rung anchors on the last APPLIED tick, which supersession does " +
                "not disturb");
        }

        // ------------------------------------------------------------------ OQ-4 overflow

        [Test]
        public void AnOverflowReportEmitsPredictionHistoryOverflowWithUnackedTicks()
        {
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());

            Drive(controller, 1u, 3u);

            // An acknowledgement has to exist before an overflow is meaningful: "an owner that
            // has never been acknowledged is NOT degraded", the same discipline as the
            // confirmation frontier's "0 is unusable, not tick zero". This correction is
            // inside the band, so it acknowledges and moves nothing.
            controller.EnqueueCorrection(new OwnerCorrection(2u, 2, StateAt(Vector3.zero)));
            controller.SubmitCommand(Command(4u, 4));
            controller.Tick(Context(4u));
            Assert.That(controller.History.HasAcknowledged, Is.True);
            Assert.That(controller.TryTakeCorrectionReport(out _, out _, out _, out _),
                Is.False, "an in-band divergence is a KEPT prediction, not a correction");

            // Now predict past the history's capacity without another acknowledgement — the
            // impaired-150 shutout, in miniature. OQ-4: drop-oldest, report, expose a degraded
            // state, and NEVER refuse the owner's own input.
            int capacity = controller.History.Capacity;
            Drive(controller, 5u, (uint)(capacity + 12));

            Assert.That(controller.History.IsDegraded, Is.True,
                "the un-acked span has reached capacity, which is the legible form of the " +
                "degraded state the matrix reads");
            Assert.That(controller.History.UnackedOverflowCount, Is.GreaterThan(0L));

            Assert.That(
                controller.TryTakeOverflowReport(
                    out int dropped, out uint newestTick, out int unackedTicks),
                Is.True);
            Assert.That(dropped, Is.GreaterThan(0),
                "`dropped` is the count SINCE THE LAST REPORT so a reader can integrate " +
                "without differencing");
            Assert.That(unackedTicks, Is.EqualTo(capacity),
                "`unacked_ticks` equal to capacity IS the degraded state, spelled so a " +
                "trace reader can see it without knowing the capacity");
            Assert.That(newestTick, Is.EqualTo(controller.History.NewestTick));

            Assert.That(
                controller.TryTakeOverflowReport(out _, out _, out _), Is.False,
                "a DRAIN, not a level: under sustained impairment this fires every tick, and " +
                "re-reporting the same backlog would make the rate a function of how often " +
                "anyone looked");
        }

        // ------------------------------------------------- C-D3-4: it owns no threshold

        [Test]
        public void TheControllerContainsNoThresholdOfItsOwn()
        {
            var offenders = new List<string>();
            FieldInfo[] fields = typeof(OwnerPredictionController).GetFields(
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

            Assert.That(fields, Is.Not.Empty,
                "the reflective scan found no fields at all — it would then pass vacuously");

            foreach (FieldInfo field in fields)
            {
                Type type = field.FieldType;
                if (type == typeof(float) || type == typeof(double) || type == typeof(decimal))
                    offenders.Add(field.Name + " : " + type.Name);
            }

            Assert.That(offenders, Is.Empty,
                "C-D3-4: CorrectionPolicy's ladder is authoritative and the controller " +
                "EXECUTES. A magnitude of its own would be a second place a threshold could " +
                "live, and the two would agree right up until one was tuned. Found:\n  " +
                string.Join("\n  ", offenders.ToArray()));

            // And the injected thresholds are really the ones that decide, which is the half
            // reflection cannot see: the SAME divergence must produce a different answer under
            // different thresholds, or the controller is reading something else.
            PlayerAvatar wide = BuildOwner();
            // 1.5 m soft under the 2.0 m hard ceiling — CorrectionThresholds.Validate refuses
            // a soft band at or above the hard one, which is itself validated against
            // CorrectionBudgets.FrozenHardCorrectionMetres.
            OwnerPredictionController lenient = Bind(wide, Thresholds(softPosition: 1.5f));
            Drive(lenient, 1u, 6u);
            lenient.EnqueueCorrection(new OwnerCorrection(6u, 6, StateAt(new Vector3(0f, 0f, 0.5f))));
            lenient.SubmitCommand(Command(7u, 7));
            lenient.Tick(Context(7u));
            Assert.That(lenient.Counters.SoftCorrections, Is.Zero,
                "0.5 m is inside a 1.5 m soft band and must be a KEPT prediction");

            PlayerAvatar tight = BuildOwner();
            OwnerPredictionController strict = Bind(tight, Thresholds(softPosition: 0.01f));
            Drive(strict, 1u, 6u);
            strict.EnqueueCorrection(new OwnerCorrection(6u, 6, StateAt(new Vector3(0f, 0f, 0.5f))));
            strict.SubmitCommand(Command(7u, 7));
            strict.Tick(Context(7u));
            Assert.That(strict.Counters.SoftCorrections, Is.EqualTo(1L),
                "the same 0.5 m outside a 0.01 m soft band is a soft correction — the " +
                "threshold the CALLER supplied is what moved the answer");
        }

        // ------------------------------------------------- OQ-B5's attached condition

        [Test]
        public void MovementDivergenceMeasureDoesNotReadSimulationTick()
        {
            // OQ-B5's ruling — "the correction defines the counter", a restore is wholesale
            // adoption of the server's MovementState with SimulationTick included — carries a
            // CONDITION: MovementDivergence.Measure must not read SimulationTick. If it did,
            // every correction would report a divergence purely because two peers spawned on
            // different frames, and fixing that would be a behavioural change owed by M3.
            //
            // Measured rather than read off the source: two states identical in every field
            // except SimulationTick must measure as identical.
            PlayerMovementState a = StateAt(new Vector3(1f, 2f, 3f), schemaProbe: 0);
            PlayerMovementState b = StateAt(new Vector3(1f, 2f, 3f), schemaProbe: 0);
            b.SimulationTick = 987654321L;
            a.SimulationTick = 17L;

            Assert.That(a.SimulationTick, Is.Not.EqualTo(b.SimulationTick),
                "the fixture must really differ in the field under test");

            MovementDivergence divergence = MovementDivergence.Measure(a, b);

            Assert.That(divergence.PositionErrorMetres, Is.Zero);
            Assert.That(divergence.VelocityErrorMetresPerSecond, Is.Zero);
            Assert.That(divergence.AnyBranchDisagreement, Is.False,
                "a per-process motor counter is not a divergence, and a diagnostic that " +
                "always fires is a diagnostic nobody reads");
        }
    }

    /// <summary>
    /// D-3b M3 — §C16's ingress half. The transport callback validates, parses and ENQUEUES,
    /// and the simulation consumes the result at a named §C3 tick boundary.
    /// </summary>
    public sealed class D3bCorrectionIngressTests
    {
        readonly List<GameObject> _spawned = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null) UnityEngine.Object.DestroyImmediate(_spawned[i]);
            _spawned.Clear();
        }

        [Test]
        public void TheRpcEnqueuesAndAppliesNothingInsideTheCallback()
        {
            var go = new GameObject("D3bIngressOwner");
            _spawned.Add(go);
            PlayerMotor motor = go.AddComponent<PlayerMotor>();
            PlayerAvatar avatar = go.AddComponent<PlayerAvatar>();
            avatar.motor = motor;

            var controller = new OwnerPredictionController(
                SimulationHostBootstrap.OwnerPredictionSystemId);
            controller.BindOwner(
                avatar, new CorrectionThresholds(0.10f, 2.0f, 0.5f, 20f, 8, 2.0f), 0);

            Vector3 before = motor.SimulationPosition;

            var message = new Tarsiege.Networking.OwnerCorrectionMessage
            {
                Correction = new OwnerCorrection(
                    5u, 5, new PlayerMovementState
                    {
                        Position = new SimVec3(0f, 0f, 40f),
                        PreviousPosition = new SimVec3(0f, 0f, 40f),
                        Velocity = new SimVec3(0f, 0f, 0f),
                        Acceleration = new SimVec3(0f, 0f, 0f)
                    }),
                DecodeCode = SimDiagnosticCode.None,
                DecodeValidationCode = string.Empty
            };

            Assert.That(
                Tarsiege.Networking.OwnerCorrectionIngress.Accept(in message, controller),
                Is.True);

            // THE WHOLE ASSERTION: it is queued and NOTHING has been applied. §C16 permits a
            // transport callback three things — validate, parse, enqueue — and the simulation
            // consumes the result at `accept commands`, which is a tick this test has not run.
            Assert.That(controller.PendingCorrectionCount, Is.EqualTo(1));
            Assert.That(motor.SimulationPosition, Is.EqualTo(before),
                "the motor must not have moved inside the callback");
            Assert.That(controller.Counters.SoftCorrections, Is.Zero);
            Assert.That(controller.Counters.HardSnaps, Is.Zero);
            Assert.That(controller.Counters.RefusedCorrections, Is.Zero,
                "nothing has been DECIDED either — the ladder has not run");
            Assert.That(controller.HasAppliedCorrection, Is.False);
        }

        [Test]
        public void ADecodeFailureNeverReachesTheSlot()
        {
            var controller = new OwnerPredictionController(
                SimulationHostBootstrap.OwnerPredictionSystemId);

            var message = new Tarsiege.Networking.OwnerCorrectionMessage
            {
                Correction = default,
                DecodeCode = SimDiagnosticCode.CommandRangeInvalid,
                DecodeValidationCode = "correction.byte_length"
            };

            Assert.That(
                Tarsiege.Networking.OwnerCorrectionIngress.Accept(in message, controller),
                Is.False,
                "OwnerCorrectionMessage cannot refuse a malformed payload at the transport " +
                "boundary — INetworkSerializable has no failure channel — so it carries the " +
                "failure as DATA and this is the caller that must not treat a " +
                "default-constructed correction as a real one");
            Assert.That(controller.PendingCorrectionCount, Is.Zero);
        }

        [Test]
        public void AProcessWithNoPredictionPathEnqueuesNothingRatherThanThrowing()
        {
            // A host, a dedicated server and the offline sandbox are all ❌ in §C11's Predicts
            // column and carry no controller at all. An RPC that arrived there anyway must be
            // a no-op, not an exception on the transport path.
            var message = new Tarsiege.Networking.OwnerCorrectionMessage
            {
                Correction = new OwnerCorrection(1u, 1, default),
                DecodeCode = SimDiagnosticCode.None,
                DecodeValidationCode = string.Empty
            };

            Assert.That(
                Tarsiege.Networking.OwnerCorrectionIngress.Accept(in message, null),
                Is.False);
        }
    }
}
