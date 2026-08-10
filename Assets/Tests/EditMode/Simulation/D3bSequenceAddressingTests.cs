using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-3b row 4b — <b>THE CONVERGENCE PINS FOR RULING OQ-B12bis</b> (BUNDLE_PLAN §12).
    ///
    /// <para>The ruling retains §11's premise-gating pattern and applies it to itself: <i>"this
    /// ruling's own load-bearing claims — the ≤ rule's convergence under holds/fills/mirror-beat
    /// — must be pinned by EditMode tests BEFORE the live wiring lands, so a falsified claim
    /// stops the unit rather than shipping inside it."</i> These are those pins. Each one is
    /// named after the claim it is pinning, and a red here is a STOP on row 4b as a whole, not a
    /// test to adjust.</para>
    ///
    /// <para><b>What makes these assertable in EditMode at all.</b> A <c>PlayerMotor</c> built in
    /// edit mode has never run <c>Awake</c>, so <c>PlayerMotor.Tick</c> cannot be called — the
    /// same constraint <c>D3bOwnerPredictionControllerTests</c> measured. But
    /// <c>RestoreSimulationState</c> CAN be: it null-guards its <c>CharacterController</c> and
    /// its <c>GroundProbe</c>. So a test can place the motor's simulation state between ticks and
    /// the controller records a DISTINCT predicted state per tick, which is exactly what an
    /// addressing test needs and what a stepping test cannot have. The replay WALK still belongs
    /// to <c>D3bOwnerPredictionControllerPlayModeTests</c>, with a real motor on a real surface;
    /// what is pinned here is which local tick the walk is handed.</para>
    ///
    /// <para><b>The read-out is the acknowledgement mark.</b> <c>OwnerPredictionHistory</c>'s
    /// acknowledged tick is a LOCAL tick and the controller sets it to L* — so a correction whose
    /// state matches the prediction (in-band, nothing moves) makes <c>AcknowledgedTick</c> a
    /// direct, non-invasive read-out of the addressing decision. No test hook was added to the
    /// production type to obtain it.</para>
    ///
    /// <para><b>Local ticks and server ticks are deliberately DISJOINT in every fixture below</b>
    /// (local 1..N, <c>AuthoritativeTick</c> in the 5000s). Under the superseded (D′) design the
    /// two spaces were bridged, and a test whose spaces coincide cannot tell a sequence-addressed
    /// implementation from a tick-addressed one. Here, a tick-addressed implementation cannot
    /// resolve ANY entry.</para>
    ///
    /// <para>Zero protocol atoms: nothing under <c>Assets/Scripts/Simulation/</c> is exercised
    /// that this milestone changed, and the milestone changed no code there at all.</para>
    /// </summary>
    public sealed class D3bSequenceAddressingTests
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
                new RuntimeSimDiagnostics("d3b-4b", 0));
        }

        PlayerAvatar BuildOwner()
        {
            var go = new GameObject("D3b4bOwner");
            _spawned.Add(go);
            PlayerMotor motor = go.AddComponent<PlayerMotor>();
            PlayerAvatar avatar = go.AddComponent<PlayerAvatar>();
            avatar.motor = motor;                      // Awake does not run in edit mode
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

        static PlayerCommand Command(uint tick, ushort sequence) =>
            new PlayerCommand(tick, sequence, 0, 100, 0, 0, CommandButton.None, 0);

        static PlayerMovementState StateAt(Vector3 position) => new PlayerMovementState
        {
            Position = new SimVec3(position.x, position.y, position.z),
            PreviousPosition = new SimVec3(position.x, position.y, position.z),
            Velocity = new SimVec3(0f, 0f, 0f),
            Acceleration = new SimVec3(0f, 0f, 0f),
            SimulationTick = 0,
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

        /// <summary>
        /// Run ONE predicted local tick carrying <paramref name="sequence"/> and leave the motor
        /// at <paramref name="outcome"/>, so that this tick's history entry — appended at the top
        /// of the NEXT tick — records exactly that state against exactly that command.
        /// </summary>
        static void Predict(
            OwnerPredictionController controller,
            PlayerAvatar avatar,
            uint localTick,
            ushort sequence,
            Vector3 outcome)
        {
            controller.SubmitCommand(Command(localTick, sequence));
            controller.Tick(Context(localTick));
            avatar.motor.RestoreSimulationState(StateAt(outcome));
        }

        // ---------------------------------------------------------------- (i) HOLDS

        [Test]
        public void HoldsResolveToTheNewestEntryCarryingTheAcceptedSequence()
        {
            // §12(3)(i). §C16's hold-last-input arm reuses the previous PlayerCommand struct
            // UNCHANGED — same stamp AND same sequence — so a run of consecutive local ticks
            // carries one Q. The recon that killed (D′) falsified the idea that the sequence
            // could DISCRIMINATE within such a run; the ≤ rule does not try to. It takes the
            // NEWEST entry carrying Q, which is the client's final Q-application state.
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());

            Predict(controller, avatar, 1u, 5, new Vector3(0f, 0f, 1f));
            Predict(controller, avatar, 2u, 6, new Vector3(0f, 0f, 2f));
            Predict(controller, avatar, 3u, 7, new Vector3(0f, 0f, 3f));   // Q held from here
            Predict(controller, avatar, 4u, 7, new Vector3(0f, 0f, 4f));
            Predict(controller, avatar, 5u, 7, new Vector3(0f, 0f, 5f));
            Predict(controller, avatar, 6u, 8, new Vector3(0f, 0f, 6f));   // flushes tick 5

            Assert.That(controller.History.NewestTick, Is.EqualTo(5u),
                "the fixture must really have flushed ticks 1..5 into the history, or every " +
                "assertion below is about a history that does not exist");

            // The server's view: it applied sequence 7 and its state after doing so is the
            // client's tick-5 state. In band, so nothing moves and the acknowledgement mark is
            // the read-out of which entry was addressed.
            controller.EnqueueCorrection(
                new OwnerCorrection(5001u, 7, StateAt(new Vector3(0f, 0f, 5f))));
            controller.SubmitCommand(Command(7u, 9));
            controller.Tick(Context(7u));

            Assert.That(controller.History.HasAcknowledged, Is.True);
            Assert.That(controller.History.AcknowledgedTick, Is.EqualTo(5u),
                "L* is the NEWEST entry whose sequence is ≤ Q — local tick 5, not tick 3 " +
                "(the oldest carrying Q) and not tick 6 (which carries a newer one)");
            Assert.That(controller.TryTakeCorrectionReport(out _, out _, out _, out _),
                Is.False, "the server's Q-state matches the client's, so nothing moved");
        }

        [Test]
        public void AnOffByHoldDifferenceIsMeasuredAsGenuineDivergence()
        {
            // §12(3)(i)'s second half, and it is the claim that makes ≤ honest rather than
            // convenient: if the two sides held Q for DIFFERENT numbers of ticks, the resulting
            // difference is REAL divergence and is measured, blended and budgeted as such — it
            // is not silently absorbed by addressing an older entry until the numbers agree.
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());

            Predict(controller, avatar, 1u, 7, new Vector3(0f, 0f, 3f));
            Predict(controller, avatar, 2u, 7, new Vector3(0f, 0f, 4f));
            Predict(controller, avatar, 3u, 7, new Vector3(0f, 0f, 5f));
            Predict(controller, avatar, 4u, 7, new Vector3(0f, 0f, 6f));

            // The server held Q for one tick fewer and stopped at z = 5; the client held it one
            // tick longer and reached z = 6. L* is local tick 4, the newest entry carrying Q.
            controller.EnqueueCorrection(
                new OwnerCorrection(5002u, 7, StateAt(new Vector3(0f, 0f, 5f))));
            controller.SubmitCommand(Command(5u, 7));
            controller.Tick(Context(5u));                                  // flushes tick 4

            Assert.That(
                controller.TryTakeCorrectionReport(
                    out bool blend, out float magnitude, out _, out _),
                Is.True,
                "a one-tick hold difference of 1 m is past the 0.10 m soft band and must be " +
                "REPORTED, not absorbed");
            Assert.That(blend, Is.True);
            Assert.That(magnitude, Is.EqualTo(1.0f).Within(1e-4f),
                "measured against local tick 4 (z = 6), the NEWEST entry carrying Q. Measured " +
                "against tick 3 it would read 0 and the divergence would vanish — which is the " +
                "exact silent absorption this pin exists to forbid");
            Assert.That(controller.Counters.SoftCorrections, Is.EqualTo(1L));
            Assert.That(controller.Counters.HardSnaps, Is.Zero);
        }

        // ---------------------------------------------------------------- (ii) FILLS

        [Test]
        public void AServerFillAdvancesTheAuthoritativeTickWithoutMovingTheSequence()
        {
            // §12(3)(i) applied to the SEND side. The server's missing-command arm serves a fill
            // at its CURRENT tick carrying the sequence it held, so AuthoritativeTick advances
            // while Q does not. Addressing on the tick would chase a counter the client does not
            // own; addressing on Q follows the client's own hold, one entry at a time.
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());

            Predict(controller, avatar, 1u, 4, new Vector3(0f, 0f, 1f));
            Predict(controller, avatar, 2u, 7, new Vector3(0f, 0f, 2f));
            Predict(controller, avatar, 3u, 7, new Vector3(0f, 0f, 3f));
            Predict(controller, avatar, 4u, 7, new Vector3(0f, 0f, 4f));

            controller.EnqueueCorrection(
                new OwnerCorrection(5010u, 7, StateAt(new Vector3(0f, 0f, 4f))));
            Predict(controller, avatar, 5u, 7, new Vector3(0f, 0f, 5f));    // flushes tick 4
            Assert.That(controller.History.AcknowledgedTick, Is.EqualTo(4u));

            // A FILL: the server's next tick, same sequence, its state one tick further on.
            // The client has meanwhile predicted local tick 5 under the same held Q.
            controller.EnqueueCorrection(
                new OwnerCorrection(5011u, 7, StateAt(new Vector3(0f, 0f, 5f))));
            Predict(controller, avatar, 6u, 7, new Vector3(0f, 0f, 6f));    // flushes tick 5

            Assert.That(controller.History.AcknowledgedTick, Is.EqualTo(5u),
                "the fill addresses the client's NEW newest-Q entry, so the two sides walk the " +
                "hold together — one fill, one entry");
            Assert.That(controller.Counters.HardSnaps, Is.Zero,
                "a fill is ordinary operation and must never spend the hard-snap budget");
        }

        // ---------------------------------------------------------------- (iii) MIRROR BEAT

        [Test]
        public void ASequenceSentButNeverPredictedFallsThroughToTheNearestEarlierEntry()
        {
            // §12(3)(ii). The send cadence and the sim clock are both 60 Hz and are not the same
            // clock, so two sends can land inside one sim tick and the overtaken command is SENT
            // but never locally predicted. The server can then apply a Q this history never
            // recorded. Under `=` that was a rung-1 hard snap AT THE CLOCK-BEAT FREQUENCY —
            // the momentum regression. Under `≤` it is the nearest earlier entry, and the
            // commands the client DID record after it are exactly what replay re-applies.
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());

            Predict(controller, avatar, 1u, 1, new Vector3(0f, 0f, 1f));
            Predict(controller, avatar, 2u, 2, new Vector3(0f, 0f, 2f));   // sequence 3 is SENT
            Predict(controller, avatar, 3u, 4, new Vector3(0f, 0f, 3f));   //   and overtaken here
            Predict(controller, avatar, 4u, 5, new Vector3(0f, 0f, 4f));
            Predict(controller, avatar, 5u, 6, new Vector3(0f, 0f, 5f));   // flushes tick 4

            Assert.That(controller.History.TryGetSequence(3u, out ushort afterHole), Is.True);
            Assert.That(afterHole, Is.EqualTo((ushort)4),
                "the fixture must really skip sequence 3 locally, or there is no mirror beat");

            controller.EnqueueCorrection(
                new OwnerCorrection(5020u, 3, StateAt(new Vector3(0f, 0f, 2f))));
            controller.SubmitCommand(Command(6u, 7));
            controller.Tick(Context(6u));

            Assert.That(controller.History.AcknowledgedTick, Is.EqualTo(2u),
                "Q = 3 was never recorded, so L* is the newest entry at or before it: local " +
                "tick 2, carrying sequence 2");
            Assert.That(controller.Counters.HardSnaps, Is.Zero,
                "and it is NOT a snap — a mirror beat is ordinary operation");

            // The replay SET is then exactly the recorded commands strictly newer than Q. The
            // walk itself steps a real motor and belongs to the PlayMode twin; what is pinned
            // here is the set it is handed.
            Assert.That(controller.History.CountTicksAfter(2u), Is.EqualTo(3),
                "local ticks 3, 4 and 5 are what remain to re-apply");
            Assert.That(controller.History.TryGetSequence(3u, out ushort first), Is.True);
            Assert.That(controller.History.TryGetSequence(4u, out ushort second), Is.True);
            Assert.That(controller.History.TryGetSequence(5u, out ushort third), Is.True);
            Assert.That(new[] { first, second, third }, Is.EqualTo(new ushort[] { 4, 5, 6 }),
                "exactly the recorded commands with a sequence newer than Q — and sequence 3, " +
                "which was sent but never predicted, is not among them because there is no " +
                "local tick that owns it");
        }

        // ---------------------------------------------------------------- (iv) THE RUNGS

        /// <summary>
        /// §12(4). Not-found — even the oldest retained entry is newer than Q — is honest rung 1:
        /// there is nothing to restore to, and the operator action is "grow the history", which
        /// is why OQ-5 split this code from <c>RollbackDepthExceeded</c>.
        ///
        /// <para><b>ROW 6b (OQ-B13, §13) MOVED THE RETAINED-HISTORY FORM OF THIS PIN TO
        /// PLAYMODE.</b> The rung is unchanged and the addressing arithmetic is unchanged — what
        /// changed is what the snap arm DOES afterwards: it now harvests the in-flight commands
        /// and re-drives them through <c>PlayerMotor.Tick</c>, which an edit-mode motor cannot do
        /// (this file's own header measures why). The retained-history form, with the harvested
        /// set and its sequences asserted entry by entry, is
        /// <c>D3bExhaustedConvergenceTests.TheExhaustedSnapReplaysOnlyInFlightCommands</c> and
        /// <c>.TheSeededHistoryResolvesTheNextSequenceExactly</c>. What is pinned HERE is the
        /// unchanged half: an unresolvable Q answers rung 1 under its own code, in server tick
        /// space, and escalates rather than stranding.</para>
        /// </summary>
        [Test]
        public void ASequenceOlderThanEverythingRetainedIsRungOne()
        {
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());

            controller.EnqueueCorrection(
                new OwnerCorrection(5030u, 100, StateAt(new Vector3(9f, 0f, 0f))));
            controller.SubmitCommand(Command(7u, 220));
            controller.Tick(Context(7u));

            Assert.That(
                controller.TryTakeCorrectionReport(
                    out bool blend, out _, out string reason, out uint tick2),
                Is.True);
            Assert.That(blend, Is.False, "it escalates to a hard snap — escalate, never strand");
            Assert.That(reason, Is.EqualTo(SimDiagnosticCodes.ToRegisteredCode(
                    SimDiagnosticCode.RollbackHistoryExhausted)));
            Assert.That(tick2, Is.EqualTo(5030u),
                "the trace carries the SERVER's tick, which is the field a reader correlates " +
                "with the server's own record of the same correction");
            Assert.That(controller.Counters.HardSnaps, Is.EqualTo(1L));
            Assert.That(controller.History.IsEmpty, Is.True,
                "§C5 pairs the history reset with the snap — and with nothing in flight, §13's " +
                "anchored re-record has nothing to put back");
        }

        [Test]
        public void ASequenceAheadOfTheOwnersOwnNewestIsRungThree()
        {
            // §12(4). Q ahead of the newest sequence this client ever AUTHORED means the server
            // claims to have applied a command that was never sent. That is accounting
            // corruption, and rung 3 regains its true meaning: a DETECTED mismatch, loudly, not
            // a plausible wrong entry silently.
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());

            for (uint tick = 1u; tick <= 6u; tick++)
                Predict(controller, avatar, tick, (ushort)tick, new Vector3(0f, 0f, tick));

            Assert.That(controller.History.TryGetSequence(
                    controller.History.NewestTick, out ushort newestAuthored), Is.True);
            Assert.That(newestAuthored, Is.EqualTo((ushort)5),
                "the fixture must really cap the authored sequences below the Q below");

            controller.EnqueueCorrection(
                new OwnerCorrection(5040u, 900, StateAt(new Vector3(0f, 0f, 5f))));
            controller.SubmitCommand(Command(7u, 7));
            controller.Tick(Context(7u));

            Assert.That(
                controller.TryTakeCorrectionReport(out bool blend, out _, out string reason, out _),
                Is.True,
                "a sequence mismatch is a real correction and is reported — silence here is " +
                "the failure mode (D′) was ruled dead for");
            Assert.That(blend, Is.False);
            Assert.That(reason, Is.EqualTo(SimDiagnosticCodes.ToRegisteredCode(
                    SimDiagnosticCode.CorrectionSequenceMismatch)));
            Assert.That(controller.Counters.HardSnaps, Is.EqualTo(1L));
        }

        [Test]
        public void AnOwnerThatHasAuthoredNothingManufacturesNoSequenceMismatch()
        {
            // CorrectionPolicy.Evaluate's own parameter contract: "pass true when the client
            // cannot check — it must not manufacture a mismatch it did not observe". A freshly
            // bound owner has recorded nothing, so there is no newest authored sequence to
            // compare against, and the honest answer is rung 1 (nothing to restore to) rather
            // than rung 3 (the server is lying).
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());

            controller.EnqueueCorrection(
                new OwnerCorrection(5050u, 900, StateAt(new Vector3(0f, 0f, 7f))));
            controller.SubmitCommand(Command(1u, 1));
            Assert.DoesNotThrow(() => controller.Tick(Context(1u)));

            Assert.That(
                controller.TryTakeCorrectionReport(out _, out _, out string reason, out _),
                Is.True);
            Assert.That(reason, Is.EqualTo(SimDiagnosticCodes.ToRegisteredCode(
                    SimDiagnosticCode.RollbackHistoryExhausted)),
                "an empty history is a history gap, not an accounting error");
        }

        // ---------------------------------------------------------------- (v) THE ECHO

        [Test]
        public void TheEchoAnchorStaysInServerSpaceAndAnEchoMovesNothing()
        {
            // §12(1) and §12(4): the wire changes NOT AT ALL, and AuthoritativeTick keeps its
            // server-space meaning as the opaque monotonic echo anchor. This fixture's local
            // ticks (1..7) and server ticks (5060, 5061) share no arithmetic at all, so an
            // implementation that anchored the echo on the resolved LOCAL tick, or that
            // addressed on the wire tick, cannot pass.
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());

            for (uint tick = 1u; tick <= 6u; tick++)
                Predict(controller, avatar, tick, (ushort)tick, new Vector3(0f, 0f, tick));

            var correction =
                new OwnerCorrection(5060u, 6, StateAt(new Vector3(0f, 0f, 6.5f)));
            controller.EnqueueCorrection(in correction);
            controller.SubmitCommand(Command(7u, 6));
            controller.Tick(Context(7u));

            Assert.That(controller.TryTakeCorrectionReport(out _, out _, out _, out _), Is.True,
                "the FIRST delivery is a real correction");
            Assert.That(controller.HasAppliedCorrection, Is.True);
            Assert.That(controller.LastAppliedCorrectionTick, Is.EqualTo(5060u),
                "the anchor is the SERVER's tick, not the local tick the correction resolved " +
                "to — the two are unrelated counters and this fixture keeps them so");
            Assert.That(controller.History.AcknowledgedTick, Is.EqualTo(6u),
                "while the LOCAL bookkeeping is keyed on the resolved local tick");

            long softAfterFirst = controller.Counters.SoftCorrections;
            Vector3 afterFirst = avatar.motor.SimulationPosition;

            controller.EnqueueCorrection(in correction);          // §C2 redundancy: a restatement
            controller.SubmitCommand(Command(8u, 7));
            controller.Tick(Context(8u));

            Assert.That(controller.TryTakeCorrectionReport(out _, out _, out _, out _), Is.False,
                "an echo emits NOTHING");
            Assert.That(controller.Counters.SoftCorrections, Is.EqualTo(softAfterFirst));
            Assert.That(controller.Counters.HardSnaps, Is.Zero);
            Assert.That(avatar.motor.SimulationPosition, Is.EqualTo(afterFirst),
                "and moves nothing");
            Assert.That(controller.LastAppliedCorrectionTick, Is.EqualTo(5060u),
                "and does not disturb the anchor");
        }

        [Test]
        public void TheAuthoritativeTickIsNotAnAddressingKey()
        {
            // The single sharpest statement of the ruling: TWO corrections carrying the same Q
            // and wildly different AuthoritativeTicks must address the SAME local entry. A
            // tick-keyed implementation — the (D′) design, and the thing an executor might
            // reintroduce by "fixing" the addressing back to the wire field — cannot.
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());

            for (uint tick = 1u; tick <= 6u; tick++)
                Predict(controller, avatar, tick, (ushort)tick, new Vector3(0f, 0f, tick));

            controller.EnqueueCorrection(
                new OwnerCorrection(5070u, 4, StateAt(new Vector3(0f, 0f, 4f))));
            controller.SubmitCommand(Command(7u, 6));
            controller.Tick(Context(7u));
            Assert.That(controller.History.AcknowledgedTick, Is.EqualTo(4u));

            controller.EnqueueCorrection(
                new OwnerCorrection(900070u, 4, StateAt(new Vector3(0f, 0f, 4f))));
            controller.SubmitCommand(Command(8u, 6));
            controller.Tick(Context(8u));

            Assert.That(controller.History.AcknowledgedTick, Is.EqualTo(4u),
                "an AuthoritativeTick nearly a million apart addresses the same entry, " +
                "because the tick is not what addresses anything");
            Assert.That(controller.Counters.HardSnaps, Is.Zero,
                "and neither delivery escalated");
        }

        [Test]
        public void TheRestoreTickHandedToReplayIsTheResolvedLocalTick()
        {
            // OQ-7's identity, restated under the new addressing: the value M5 will hand to
            // CommittedEventLog.EvictPendingAfter is a LOCAL tick. Handing it a server tick
            // would evict a range that means nothing on this peer.
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());

            for (uint tick = 1u; tick <= 6u; tick++)
                Predict(controller, avatar, tick, (ushort)tick, new Vector3(0f, 0f, tick));

            // Q = 6 resolves to local tick 6, which is the NEWEST retained entry once tick 6
            // flushes — so there is nothing after it to re-run and the replay WALK (a PlayMode
            // claim, because it steps a real motor) is deliberately not exercised here.
            controller.EnqueueCorrection(
                new OwnerCorrection(5080u, 6, StateAt(new Vector3(0f, 0f, 6.5f))));
            controller.SubmitCommand(Command(7u, 6));
            controller.Tick(Context(7u));

            Assert.That(controller.TryGetLastRestoreTick(out uint restoreTick), Is.True);
            Assert.That(restoreTick, Is.EqualTo(6u),
                "the resolved LOCAL tick, never the correction's AuthoritativeTick (5080)");
        }

        // ---------------------------------------------------------------- the mirror-beat count

        [Test]
        public void AnOvertakenStagedCommandIsCountedRatherThanDroppedSilently()
        {
            // Row 4b's own hand-back condition: an overwritten stage is TOLERABLE under ≤
            // addressing, but the recording must not be dropped further than the design states.
            // Counting it is what keeps "the client predicted every command it sent" and "most
            // of them" distinguishable in M6's matrix.
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar, Thresholds());

            Assert.That(controller.OverwrittenStagedCommandCount, Is.Zero);

            controller.SubmitCommand(Command(1u, 1));
            controller.SubmitCommand(Command(1u, 2));      // two sends inside one sim tick
            controller.Tick(Context(1u));

            Assert.That(controller.OverwrittenStagedCommandCount, Is.EqualTo(1L));

            controller.SubmitCommand(Command(2u, 3));
            controller.Tick(Context(2u));

            Assert.That(controller.OverwrittenStagedCommandCount, Is.EqualTo(1L),
                "a consumed stage is not an overwrite");
            Assert.That(controller.History.TryGetSequence(1u, out ushort recorded), Is.True);
            Assert.That(recorded, Is.EqualTo((ushort)2),
                "latest-wins: the tick predicted the newest command that had been submitted");
        }
    }
}
