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
    /// D-3b row 6b — <b>THE CONVERGENCE PINS FOR RULING OQ-B13</b> (BUNDLE_PLAN §13), against
    /// the absorbing exhausted-snap loop M6 measured
    /// (<c>docs/MULTIPLAYER_D3_B1_RESULT.md</c> §2).
    ///
    /// <para><b>The defect these pin.</b> The snap arm paired <c>RestoreAuthoritative</c> with
    /// <c>_history.Reset()</c>; post-reset the oldest retained sequence is the newest authored,
    /// while <c>LastAcceptedSequence</c> (Q) trails authorship by the wire+apply lag (measured
    /// 4-8 ticks, mode 7). With OQ-B1's unconditional 60 Hz stream the next correction arrives
    /// after ONE tick of regrowth, resolves nothing, snaps, resets — a 60 Hz exhausted-snap loop
    /// at ~0 m that one hard snap engages permanently. §13 ruled design (A) anchored re-record:
    /// the in-flight <c>(command, sequence)</c> pairs are harvested BEFORE the reset and
    /// re-driven from the adopted wire state, so the NEXT correction resolves its own sequence
    /// exactly and the loop dissolves by construction.</para>
    ///
    /// <para><b>Why these are PlayMode and their EditMode siblings are not.</b> The re-record
    /// drives the motor through the SAME seam <c>Replay</c> uses —
    /// <c>BeginExternalTick / Tick(dt) × substeps / EndExternalTick</c> — and a
    /// <c>PlayerMotor</c> built in edit mode has never run <c>Awake</c>, so it has no
    /// <c>GroundProbe</c> and <c>PlayerMotor.Tick</c> cannot be called at all
    /// (<c>D3bOwnerPredictionControllerTests</c> and <c>D3bSequenceAddressingTests</c> both
    /// measured that constraint). An exhausted snap on a NON-EMPTY history now always re-records,
    /// so it is only assertable where a real motor exists — the same split M3 made for the replay
    /// walk, applied to the arm §13 moved into the same machinery.</para>
    ///
    /// <para><b>The "server" in these fixtures is the client's own honest integration,
    /// recorded.</b> No divergence is injected anywhere except where a test says so, so the
    /// server's state after applying sequence <c>s</c> IS the state this motor reached on the
    /// tick that applied <c>s</c> — captured into <see cref="_server"/> at each forward tick, the
    /// same construction <c>D3bSequenceAddressingTests</c> uses ("its state after doing so is the
    /// client's tick-5 state"). Sequence 0 is the state BEFORE any command was applied, which is
    /// the honest server state for a Q that predates every authored sequence.</para>
    ///
    /// <para><b>Local ticks and sequences are deliberately offset.</b> The controller appends the
    /// outcome of tick T at the top of T+1, and a re-record is keyed by a synthetic contiguous
    /// tick — so a pin that read the sequence off the key would pass on an implementation that
    /// never carried the harvested sequence at all. Every assertion below reads
    /// <c>TryGetSequence</c>.</para>
    ///
    /// <para>Zero protocol atoms: nothing under <c>Assets/Scripts/Simulation/</c> is changed by
    /// row 6b, and the A2-006 surface is re-measured byte-identically rather than assumed.</para>
    /// </summary>
    public sealed class D3bExhaustedConvergenceTests
    {
        const float RampAngle = 22f;

        /// <summary>The measured Q lag this loop is stated over (result doc §2: 4-8, mode 7).</summary>
        const int MeasuredAcknowledgementLagTicks = 7;

        GameObject _ramp;
        readonly List<GameObject> _spawned = new List<GameObject>();

        /// <summary>Sequence → the honest authoritative state after that command was applied.</summary>
        readonly Dictionary<ushort, PlayerMovementState> _server =
            new Dictionary<ushort, PlayerMovementState>();

        static float SurfaceY(float z) =>
            (0.5f - Mathf.Sin(RampAngle * Mathf.Deg2Rad) * z) /
            Mathf.Cos(RampAngle * Mathf.Deg2Rad);

        [SetUp]
        public void SetUp()
        {
            Physics.gravity = new Vector3(0f, -20f, 0f);
            _ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ramp.name = "D3bExhaustedConvergenceRamp";
            _ramp.transform.localScale = new Vector3(160f, 1f, 900f);
            _ramp.transform.rotation = Quaternion.Euler(RampAngle, 0f, 0f);
            _ramp.layer = GameLayers.Terrain;
            Physics.SyncTransforms();
            _server.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null) Object.DestroyImmediate(_spawned[i]);
            _spawned.Clear();
            if (_ramp != null) Object.DestroyImmediate(_ramp);
            _ramp = null;
            _server.Clear();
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
                new RuntimeSimDiagnostics("d3b-6b", 0));
        }

        PlayerAvatar BuildOwner()
        {
            ArmorDefinition armor =
                Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + "Light");
            Assert.IsNotNull(armor, "the real Light armor asset is required");

            const float startZ = -300f;
            var go = new GameObject("D3bConvergenceOwner") { layer = GameLayers.Player };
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
            motor.enabled = false;
            motor.DrivenExternally = true;
            avatar.motor = motor;

            Physics.SyncTransforms();
            return avatar;
        }

        /// <summary>
        /// Step the motor onto the ramp BEFORE the controller is bound, so the measured window is
        /// a settled ski rather than the spawn drop. The drop is a real trajectory and the
        /// re-record reproduces it, but re-recording it is not what any of these tests is about,
        /// and a branch flag that flips inside the transient would escalate the ladder for a
        /// reason unrelated to the ruling.
        /// </summary>
        static void SettleOnRamp(PlayerAvatar avatar, int ticks)
        {
            SimTime time = Context(0UL).Time;
            float substepSeconds = (float)time.SubstepSeconds;
            for (int i = 0; i < ticks; i++)
            {
                avatar.SetExternalInput(new Vector2(0f, 1f), false, true, false, 0f, 0f);
                avatar.motor.BeginExternalTick();
                for (int substep = 0; substep < time.SubstepsPerTick; substep++)
                    avatar.motor.Tick(substepSeconds);
                avatar.motor.EndExternalTick();
            }
        }

        OwnerPredictionController Bind(
            PlayerAvatar avatar, float softPosition = 0.10f, int grace = 0)
        {
            var controller = new OwnerPredictionController(
                SimulationHostBootstrap.OwnerPredictionSystemId);
            controller.BindOwner(
                avatar,
                new CorrectionThresholds(softPosition, 2.0f, 0.5f, 20f, 8, 2.0f),
                grace);
            // Sequence 0 — the state before any command was applied. A Q of 0 therefore names a
            // real authoritative point that predates every authored sequence, which is exactly
            // the exhausted-rung condition, WITHOUT the fixture inventing a state nobody
            // integrated.
            _server[0] = avatar.motor.CaptureSimulationState();
            return controller;
        }

        /// <summary>Forward, skiing down the ramp — sequence == local tick, by construction.</summary>
        static PlayerCommand Command(uint tick) =>
            new PlayerCommand(
                tick, unchecked((ushort)tick), 0, 100, 0, 0, CommandButton.Ski, 0);

        /// <summary>
        /// One authoritative tick, shaped like the pipeline: stage 1 (the controller) then the two
        /// movement substeps inside the motor's external bracket — the same shape
        /// <c>SimMovementSubstepSystem</c> drives through <c>PlayerMotorMovementActor</c>.
        /// The outcome is recorded as the server's state for the sequence that produced it.
        /// </summary>
        void ForwardTick(OwnerPredictionController controller, PlayerAvatar avatar, uint tick)
        {
            controller.SubmitCommand(Command(tick));
            controller.Tick(Context(tick));

            SimTime time = Context(tick).Time;
            float substepSeconds = (float)time.SubstepSeconds;
            avatar.motor.BeginExternalTick();
            for (int substep = 0; substep < time.SubstepsPerTick; substep++)
                avatar.motor.Tick(substepSeconds);
            avatar.motor.EndExternalTick();

            _server[unchecked((ushort)tick)] = avatar.motor.CaptureSimulationState();
        }

        void DriveForward(
            OwnerPredictionController controller, PlayerAvatar avatar, uint first, uint last)
        {
            for (uint tick = first; tick <= last; tick++)
                ForwardTick(controller, avatar, tick);
        }

        /// <summary>
        /// One 60 Hz correction, addressed by a sequence the server really accepted and carrying
        /// the state the server really reached by applying it.
        /// </summary>
        void Correct(OwnerPredictionController controller, uint serverTick, ushort acceptedSequence)
        {
            Assert.That(_server.ContainsKey(acceptedSequence), Is.True,
                "the fixture must hold an authoritative state for sequence " + acceptedSequence +
                ", or the correction it sends is invented rather than integrated");
            controller.EnqueueCorrection(
                new OwnerCorrection(serverTick, acceptedSequence, _server[acceptedSequence]));
        }

        static PlayerMovementState WithSkiingFlipped(in PlayerMovementState state)
        {
            PlayerMovementState flipped = state;
            flipped.Skiing = !state.Skiing;
            return flipped;
        }

        static PlayerMovementState Lifted(in PlayerMovementState state, float metres)
        {
            PlayerMovementState lifted = state;
            lifted.Position = new SimVec3(
                state.Position.X, state.Position.Y + metres, state.Position.Z);
            return lifted;
        }

        static int DrainReports(OwnerPredictionController controller)
        {
            int drained = 0;
            while (controller.TryTakeCorrectionReport(out _, out _, out _, out _)) drained++;
            return drained;
        }

        /// <summary>The sequences the history retains, oldest key first.</summary>
        static ushort[] RetainedSequences(OwnerPredictionController controller)
        {
            int count = controller.History.Count;
            var sequences = new ushort[count];
            uint tick = controller.History.OldestTick;
            for (int i = 0; i < count; i++, tick = unchecked(tick + 1u))
            {
                Assert.That(controller.History.TryGetSequence(tick, out ushort sequence), Is.True,
                    "the history must be contiguous — key " + tick + " is missing");
                sequences[i] = sequence;
            }
            return sequences;
        }

        // ------------------------------------------------- THE PLANTED RED (C-B1 discrimination)

        /// <summary>
        /// <b>ONE HARD SNAP MUST NOT LATCH SERVER-FOLLOWER MODE.</b> This is row 6b's planted
        /// red: it FAILS against the pre-fix controller and passes once §13 (A) lands, and it is
        /// the whole discrimination — a fix that merely stopped snapping would pass a test that
        /// only counted snaps.
        ///
        /// <para>The shape is M6's measured one, in miniature and at the same rates: a settled
        /// owner predicting at 60 Hz, ONE forced exhausted hard snap, then an unconditional 60 Hz
        /// correction stream whose Q trails the newest authored sequence by the measured lag and
        /// whose states are the honest server integration. Pre-fix the reset leaves one entry,
        /// every following correction resolves nothing, and <c>correction_applied</c> fires on
        /// EVERY tick forever. Post-fix the anchored re-record leaves the in-flight window
        /// retained, the very next correction resolves its own sequence, and the ladder answers
        /// rung 0 and stays there.</para>
        /// </summary>
        [UnityTest]
        public IEnumerator AHardSnapIsNotAnAbsorbingState()
        {
            PlayerAvatar avatar = BuildOwner();
            SettleOnRamp(avatar, 15);
            OwnerPredictionController controller = Bind(avatar);

            const uint snapTick = 9u;
            const uint quietFirst = snapTick + 3u;      // two corrections of settling, then quiet
            const uint quietLast = quietFirst + 59u;    // sixty ticks of silence

            DriveForward(controller, avatar, 1u, snapTick - 1u);
            Assert.That(controller.History.Count, Is.GreaterThan(0),
                "the owner must really have predicted before the snap, or the harvest under " +
                "test has nothing to harvest and the test passes vacuously");

            // THE FORCED EXHAUSTED HARD SNAP. Q = 0 is the authoritative point BEFORE the first
            // authored sequence, so it predates everything retained: planner rung 2,
            // `rollback_history_exhausted`. The state is the one the fixture really integrated
            // from, so the adoption is honest rather than a teleport.
            Correct(controller, 5000u, 0);
            ForwardTick(controller, avatar, snapTick);

            Assert.That(controller.Counters.HardSnaps, Is.EqualTo(1L),
                "the fixture must really have produced ONE hard snap, or there is no latch to " +
                "measure");
            Assert.That(
                controller.TryTakeCorrectionReport(out bool blend, out _, out string reason, out _),
                Is.True);
            Assert.That(blend, Is.False);
            Assert.That(reason, Is.EqualTo(SimDiagnosticCodes.ToRegisteredCode(
                    SimDiagnosticCode.RollbackHistoryExhausted)),
                "and it must be the EXHAUSTED rung — the one M6 measured 96-99% of corrections " +
                "arriving on");

            // The settling window the ruling allows: at most two corrections to return to rung 0.
            for (uint tick = snapTick + 1u; tick < quietFirst; tick++)
            {
                Correct(controller, 5000u + tick,
                    unchecked((ushort)(tick - 1u - MeasuredAcknowledgementLagTicks)));
                ForwardTick(controller, avatar, tick);
                DrainReports(controller);
            }

            long snapsAfterSettling = controller.Counters.HardSnaps;
            long softAfterSettling = controller.Counters.SoftCorrections;

            // AND NOW THE MEASUREMENT: sixty ticks of the same unconditional 60 Hz stream.
            int emissions = 0;
            for (uint tick = quietFirst; tick <= quietLast; tick++)
            {
                Correct(controller, 5000u + tick,
                    unchecked((ushort)(tick - 1u - MeasuredAcknowledgementLagTicks)));
                ForwardTick(controller, avatar, tick);
                emissions += DrainReports(controller);
            }

            Assert.That(emissions, Is.Zero,
                "rung 1 must not be an absorbing state: after the ladder has returned to rung 0, " +
                "a 60 Hz stream of corrections that AGREE with the owner's own integration must " +
                "emit NOTHING. Emissions over the quiet window: " + emissions);
            Assert.That(controller.Counters.HardSnaps, Is.EqualTo(snapsAfterSettling),
                "no further hard snap — the loop M6 measured is one snap per tick, forever");
            Assert.That(controller.Counters.SoftCorrections, Is.EqualTo(softAfterSettling),
                "and no soft correction either: the re-anchored history must agree with the " +
                "server, not merely stop snapping");
            Assert.That(controller.History.Count,
                Is.GreaterThan(MeasuredAcknowledgementLagTicks),
                "the history must have REGROWN past the lag — a history pinned at one entry is " +
                "the latch itself");

            yield return null;
        }

        // ------------------------------------------------- the harvest set

        /// <summary>
        /// The re-recorded set is EXACTLY the in-flight commands — those whose sequence is newer
        /// than Q — carried with their own harvested sequences, in their original order. Not the
        /// states (§13 (B) seed-only was rejected), not an approximation, and not the whole
        /// history when the whole history is not in flight (see
        /// <see cref="TheReplayWindowIsCappedByTheRollbackContract"/>).
        /// </summary>
        [UnityTest]
        public IEnumerator TheExhaustedSnapReplaysOnlyInFlightCommands()
        {
            PlayerAvatar avatar = BuildOwner();
            SettleOnRamp(avatar, 15);
            OwnerPredictionController controller = Bind(avatar);

            DriveForward(controller, avatar, 1u, 8u);
            ushort[] beforeSnap = RetainedSequences(controller);
            Assert.That(beforeSnap, Is.EqualTo(new ushort[] { 1, 2, 3, 4, 5, 6, 7 }),
                "the fixture must hold the sequences it thinks it holds — the outcome of tick T " +
                "is appended at the top of T+1, so tick 8's is still pending here");

            // Tick 9 appends sequence 8 at the top of the tick and THEN reconciles, so the
            // in-flight set at the moment of the snap is 1..8. Q = 0 predates all of it.
            Correct(controller, 5000u, 0);
            ForwardTick(controller, avatar, 9u);

            Assert.That(controller.Counters.HardSnaps, Is.EqualTo(1L));
            Assert.That(RetainedSequences(controller),
                Is.EqualTo(new ushort[] { 1, 2, 3, 4, 5, 6, 7, 8 }),
                "every command the server had not yet accepted is re-recorded, with ITS OWN " +
                "sequence and in ITS OWN order — and sequence 9 is absent because tick 9 has " +
                "not closed yet, so it was never in flight");
            Assert.That(controller.History.Count, Is.EqualTo(8));
            Assert.That(controller.ReplayedTickCount, Is.EqualTo(8L),
                "the re-record really re-ran the motor for each harvested command — a seeded " +
                "entry that was never integrated would leave this at zero");

            yield return null;
        }

        /// <summary>
        /// The property the whole ruling turns on: after the snap, the NEXT correction's
        /// sequence resolves to a re-record EXACTLY, rather than falling through to an earlier
        /// entry (an approximation) or to nothing (the latch).
        /// </summary>
        [UnityTest]
        public IEnumerator TheSeededHistoryResolvesTheNextSequenceExactly()
        {
            PlayerAvatar avatar = BuildOwner();
            SettleOnRamp(avatar, 15);
            OwnerPredictionController controller = Bind(avatar);

            DriveForward(controller, avatar, 1u, 8u);
            Correct(controller, 5000u, 0);
            ForwardTick(controller, avatar, 9u);
            Assert.That(controller.Counters.HardSnaps, Is.EqualTo(1L));
            Assert.That(DrainReports(controller), Is.EqualTo(1),
                "the snap's own report is drained here, or the assertion below would read IT " +
                "rather than the next correction's — the ring is a drain, not a level");
            Assert.That(controller.History.HasAcknowledged, Is.False,
                "an exhausted correction resolved to no local tick, so it moved no " +
                "acknowledgement mark — the read-out below is therefore the NEXT correction's");

            // Q + 1. Under the pre-fix reset this resolved to nothing at all; under §13 (A) it
            // must resolve to the re-record CARRYING sequence 1, which is a different local key
            // from the one it originally occupied only if the arithmetic is wrong — so the
            // assertion is on the SEQUENCE at the resolved key, never on the key itself.
            Correct(controller, 5001u, 1);
            ForwardTick(controller, avatar, 10u);

            bool emitted = controller.TryTakeCorrectionReport(
                out bool blend, out float magnitude, out string emittedReason, out _);

            Assert.That(controller.Counters.HardSnaps, Is.EqualTo(1L),
                "the next correction must NOT snap — that is the absorbing step");

            // AND WHAT IT MAY STILL REPORT, measured rather than assumed. The first re-driven
            // tick carries the RESTORE's own resets — PlayerMotor.RestoreSimulationState clears
            // the accumulator, the applied step offset and the probe normal — which is the same
            // residue §3.3 made M3 measure on the replay arm rather than assume away. It must
            // stay inside the D-3 soft-position band M6 PINNED AT 0.25 m (result doc §6, n = 53),
            // because that is the threshold the shipping composition supplies: a residue above it
            // would mean the anchored re-record manufactures corrections of its own, which is
            // exactly the hazard that got §13 candidate (B) rejected. This fixture runs the
            // TIGHTER 0.10 m band deliberately, so the residue is visible here rather than
            // hidden under the shipping threshold.
            if (emitted)
            {
                Assert.That(blend, Is.True,
                    "the residue must never escalate — measured " + magnitude + " (" +
                    emittedReason + ")");
                Assert.That(magnitude, Is.LessThan(0.25f),
                    "the restore residue on the first re-driven tick must stay inside the " +
                    "PINNED 0.25 m soft-position band, or the fix manufactures corrections out " +
                    "of itself — measured " + magnitude + " m (" + emittedReason + ")");
            }

            Assert.That(controller.History.HasAcknowledged, Is.True,
                "an in-band correction that RESOLVED moves the acknowledgement mark — that is " +
                "the non-invasive read-out of the addressing decision");
            Assert.That(
                controller.History.TryGetSequence(
                    controller.History.AcknowledgedTick, out ushort resolved),
                Is.True);
            Assert.That(resolved, Is.EqualTo((ushort)1),
                "TryResolveNewestAtOrBefore(Q+1) hit the re-record for sequence 1 EXACTLY, not " +
                "the nearest earlier entry");

            yield return null;
        }

        /// <summary>
        /// §13's bounded honesty: the re-record window is <c>MaxRollbackTicks</c>, composed off
        /// the landed constant and never widened. Past that depth, corrections naming older
        /// sequences STILL exhaust and re-anchor — measured degradation, not masked.
        /// </summary>
        [UnityTest]
        public IEnumerator TheReplayWindowIsCappedByTheRollbackContract()
        {
            PlayerAvatar avatar = BuildOwner();
            SettleOnRamp(avatar, 15);
            OwnerPredictionController controller = Bind(avatar);

            const uint driven = 40u;
            DriveForward(controller, avatar, 1u, driven);

            // Forty in flight against a window of sixteen.
            Correct(controller, 5000u, 0);
            ForwardTick(controller, avatar, driven + 1u);

            Assert.That(controller.Counters.HardSnaps, Is.EqualTo(1L));
            Assert.That(DrainReports(controller), Is.EqualTo(1),
                "the first snap's report is drained here, so the one read below is the SECOND " +
                "correction's and not a stale ring entry");
            Assert.That(controller.History.Count,
                Is.EqualTo((int)SimulationProtocol.MaxRollbackTicks),
                "the window is the ROLLBACK contract's, composed off the const — a re-record " +
                "that re-ran forty ticks would be this controller inventing a depth policy");

            ushort[] window = RetainedSequences(controller);
            Assert.That(window[window.Length - 1], Is.EqualTo(unchecked((ushort)driven)),
                "the NEWEST-most window is the one kept: the oldest in-flight commands are the " +
                "ones the contract drops");
            Assert.That(
                window[0],
                Is.EqualTo(unchecked((ushort)(driven - SimulationProtocol.MaxRollbackTicks + 1))));

            // AND AN OLDER-SEQUENCE CORRECTION STILL EXHAUSTS HONESTLY. Q = 10 is inside what
            // the owner authored but outside the retained window, which under §13 is exactly the
            // sustained-impairment case OQ-4 ruled a server-authoritative degradation.
            Correct(controller, 5001u, 10);
            ForwardTick(controller, avatar, driven + 2u);

            Assert.That(controller.Counters.HardSnaps, Is.EqualTo(2L),
                "it must escalate rather than silently address something it does not hold");
            Assert.That(
                controller.TryTakeCorrectionReport(out bool blend, out _, out string reason, out _),
                Is.True);
            Assert.That(blend, Is.False);
            Assert.That(reason, Is.EqualTo(SimDiagnosticCodes.ToRegisteredCode(
                    SimDiagnosticCode.RollbackHistoryExhausted)),
                "under the SAME code — the fix must not launder a genuinely un-replayable " +
                "correction into a quiet one");
            Assert.That(controller.History.Count,
                Is.EqualTo((int)SimulationProtocol.MaxRollbackTicks),
                "and the second re-anchor is capped by the same contract");
            Assert.That(controller.SnapCount, Is.EqualTo(2L),
                "counters stay coherent across a capped re-record");

            yield return null;
        }

        // ------------------------------------------------- what §13 did NOT change

        /// <summary>
        /// §C5's pairing stands: a snap still resets the branch-grace window. §13 changed what
        /// survives the reset, not the reset's own contract — a grace window measured across the
        /// discontinuity would be measured across something it was never about.
        /// </summary>
        [UnityTest]
        public IEnumerator ASnapStillResetsTheBranchGraceWindow()
        {
            PlayerAvatar avatar = BuildOwner();
            SettleOnRamp(avatar, 15);
            // A grace of 4 so the branch disagreement below ACCUMULATES rather than escalating
            // on arrival — a counter that never rose cannot be shown to have been reset.
            OwnerPredictionController controller = Bind(avatar, grace: 4);

            DriveForward(controller, avatar, 1u, 8u);

            // A trajectory-neutral branch disagreement (row 4b's lever): every field identical
            // except Skiing, which MovementDivergence counts inside AnyBranchDisagreement while
            // leaving position and velocity error at exactly zero.
            controller.EnqueueCorrection(
                new OwnerCorrection(5000u, 6, WithSkiingFlipped(_server[6])));
            ForwardTick(controller, avatar, 9u);

            Assert.That(controller.Counters.ConsecutiveBranchDisagreementTicks, Is.EqualTo(1),
                "the disagreement must really have been counted, or the reset below is vacuous");
            Assert.That(controller.Counters.HardSnaps, Is.Zero,
                "and it must be inside the grace window — an escalation here would make this " +
                "test about rung 4 rather than about the reset");

            // Now the exhausted snap, itself carrying a branch disagreement so the counter is
            // non-zero at the moment the snap arm runs.
            controller.EnqueueCorrection(
                new OwnerCorrection(5001u, 0, WithSkiingFlipped(_server[0])));
            ForwardTick(controller, avatar, 10u);

            Assert.That(controller.Counters.HardSnaps, Is.EqualTo(1L));
            Assert.That(controller.Counters.ConsecutiveBranchDisagreementTicks, Is.Zero,
                "§C5 pairs the two resets and they must happen together — the anchored " +
                "re-record does not un-pair them");
            Assert.That(controller.History.IsEmpty, Is.False,
                "while the HISTORY no longer vanishes: that is precisely what §13 changed");

            yield return null;
        }

        /// <summary>
        /// The soft path is untouched (M4b's signature pin). A blend restores and replays through
        /// the arm that never reset the history, and §13 added nothing to it — a fix that
        /// re-anchored on every correction would show up here as a shortened history.
        /// </summary>
        [UnityTest]
        public IEnumerator ASoftBlendStillNeverResets()
        {
            PlayerAvatar avatar = BuildOwner();
            SettleOnRamp(avatar, 15);
            OwnerPredictionController controller = Bind(avatar);

            DriveForward(controller, avatar, 1u, 12u);
            int retainedBefore = controller.History.Count;
            uint oldestBefore = controller.History.OldestTick;
            Assert.That(retainedBefore, Is.EqualTo(11));

            // 0.5 m off: past the 0.10 m soft band, inside the 2.0 m hard one, and inside the
            // 16-tick rollback depth — the replay arm, which owns no reset at all.
            controller.EnqueueCorrection(
                new OwnerCorrection(5000u, 6, Lifted(_server[6], 0.5f)));
            ForwardTick(controller, avatar, 13u);

            Assert.That(controller.Counters.SoftCorrections, Is.EqualTo(1L));
            Assert.That(controller.Counters.HardSnaps, Is.Zero,
                "a snap here would take the other arm and this test would measure nothing");
            Assert.That(controller.ReplayCount, Is.EqualTo(1L));
            Assert.That(controller.ReplayedTickCount, Is.GreaterThan(0L));
            Assert.That(controller.History.OldestTick, Is.EqualTo(oldestBefore),
                "the soft arm keeps EVERYTHING it held, including entries at or before Q — a " +
                "re-anchor on this path would have dropped them");
            Assert.That(controller.History.Count, Is.EqualTo(retainedBefore + 1),
                "and it grew by exactly the tick that closed at the top of this one");
            Assert.That(RetainedSequences(controller)[0], Is.EqualTo((ushort)1),
                "sequence 1 is at or before Q and must still be retained");

            yield return null;
        }
    }
}
