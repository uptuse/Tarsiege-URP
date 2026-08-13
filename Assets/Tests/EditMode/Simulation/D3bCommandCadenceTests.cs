using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-3b row 8b — <b>THE CADENCE PINS FOR RULING §15</b> (BUNDLE_PLAN §15).
    ///
    /// <para>Row 8 attributed 72–77% of every R2 velocity-soft stream to a magnitude locked at
    /// ONE 60 Hz tick of jet acceleration (26 × 1.25 / 60 = 0.541667 m/s vs a 0.5 m/s soft
    /// band). §15 named the mechanism: commands were MINTED on the transport clock and
    /// PREDICTED on the sim clock, and the per-frame beat between the two metronomes produced
    /// sequences sent-but-never-predicted (overwrite) or predicted-twice (hold), whose
    /// ≤-addressed pairs are one integration tick apart — a phantom the divergence measure
    /// cannot tell from real divergence.</para>
    ///
    /// <para><b>The pin split, stated so the discrimination is legible.</b>
    /// <see cref="AMirrorBeatMeasuresExactlyOneTickOfAccelerationAsPhantomDivergence"/> proves
    /// the MECHANISM: it constructs the beat by hand and asserts the measured magnitude equals
    /// the acceleration's one-tick integral EXACTLY — the equation row 8 measured in
    /// production data (the red, proven against the pre-fix controller's live output). The
    /// remaining pins prove the FIX: with an <see cref="OwnerCommandSource"/> installed the
    /// controller mints on ITS OWN tick, so the beat is unconstructible — no held tick, no
    /// overwritten sequence, one minted sequence per predicted tick, by construction. The
    /// hold-beat mechanism twin is the landed
    /// <c>D3bSequenceAddressingTests.AnOffByHoldDifferenceIsMeasuredAsGenuineDivergence</c>,
    /// unchanged by this row: the MEASURE's honesty is not what §15 fixed.</para>
    ///
    /// <para>Fixture constraints are <c>D3bSequenceAddressingTests</c>'s: an edit-mode motor
    /// never ran <c>Awake</c>, so states are PLACED between ticks via
    /// <c>RestoreSimulationState</c> rather than stepped.</para>
    /// </summary>
    public sealed class D3bCommandCadenceTests
    {
        /// <summary>One 60 Hz tick of Light-armor jet acceleration — the phantom's magnitude.</summary>
        const float OneTickOfJetThrust = 26f * 1.25f / 60f;

        readonly List<GameObject> _spawned = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null) UnityEngine.Object.DestroyImmediate(_spawned[i]);
            _spawned.Clear();
        }

        // ------------------------------------------------------------------ fixture

        static CorrectionThresholds Thresholds() =>
            new CorrectionThresholds(1.0f, 2.0f, 0.50f, 20f, 8, 2.0f);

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
                new RuntimeSimDiagnostics("d3b-8b", 0));
        }

        PlayerAvatar BuildOwner()
        {
            var go = new GameObject("D3b8bOwner");
            _spawned.Add(go);
            PlayerMotor motor = go.AddComponent<PlayerMotor>();
            PlayerAvatar avatar = go.AddComponent<PlayerAvatar>();
            avatar.motor = motor;                      // Awake does not run in edit mode
            return avatar;
        }

        static OwnerPredictionController Bind(PlayerAvatar avatar)
        {
            var controller = new OwnerPredictionController(
                SimulationHostBootstrap.OwnerPredictionSystemId);
            controller.BindOwner(avatar, Thresholds(), 0);
            return controller;
        }

        static PlayerCommand Command(uint tick, ushort sequence) =>
            new PlayerCommand(tick, sequence, 0, 100, 0, 0, CommandButton.None, 0);

        static PlayerMovementState StateAt(Vector3 position, Vector3 velocity) =>
            new PlayerMovementState
            {
                Position = new SimVec3(position.x, position.y, position.z),
                PreviousPosition = new SimVec3(position.x, position.y, position.z),
                Velocity = new SimVec3(velocity.x, velocity.y, velocity.z),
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

        static void Predict(
            OwnerPredictionController controller,
            PlayerAvatar avatar,
            uint localTick,
            ushort sequence,
            Vector3 position,
            Vector3 velocity)
        {
            controller.SubmitCommand(Command(localTick, sequence));
            controller.Tick(Context(localTick));
            avatar.motor.RestoreSimulationState(StateAt(position, velocity));
        }

        // ------------------------------------------------- (1) the mechanism, as an equation

        [Test]
        public void AOneTickThrustBeatMeasuresExactlyOneTickOfAccelerationAsPhantomDivergence()
        {
            // The phantom's equation, pinned. Pre-8b the mint clock (network tick) and the
            // predict clock (sim tick) beat against each other, and either beat direction
            // hands the divergence measure a pair whose thrust-application counts differ by
            // ONE while everything else agrees: a held sequence one side applied for an extra
            // thrust tick, or a sequence the client sent and never predicted (the ≤ fall-through
            // the addressing pins prove). The measured |Δv| is then EXACTLY the thrust's
            // one-tick integral — 26 × √(1+0.75²) / 60 = 0.5417 m/s for Light jet thrust,
            // 8% over the 0.5 m/s soft band — a soft correction for a divergence NO INTEGRATOR
            // EVER PRODUCED. Row 8 measured 72–77% of every R2 velocity-soft stream at this
            // magnitude. §15 fixes the beat, not this measure: a hand-built beat still
            // measures, which is what keeps a REAL one-tick input difference honest.
            //
            // The fixture uses the hold direction (Q = the newest recorded sequence) because
            // an edit-mode motor cannot replay: L* = newest ⇒ a restore of zero replayed
            // ticks. The mirror direction differs only in which entry L* resolves to —
            // D3bSequenceAddressingTests pins that resolution.
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            var v = new Vector3(0f, 0f, 10f);
            Predict(controller, avatar, 1u, 5, new Vector3(0f, 0f, 1f), v);
            Predict(controller, avatar, 2u, 6, new Vector3(0f, 0f, 2f), v);
            Predict(controller, avatar, 3u, 7, new Vector3(0f, 0f, 3f), v);

            // The server's view of sequence 7: one MORE tick of jet thrust applied than the
            // client's seq-7 entry, same position (the pin isolates the velocity phantom).
            controller.EnqueueCorrection(new OwnerCorrection(
                6001u, 7,
                StateAt(new Vector3(0f, 0f, 3f),
                        v + new Vector3(0f, OneTickOfJetThrust, 0f))));
            controller.SubmitCommand(Command(4u, 8));
            controller.Tick(Context(4u));                  // flushes tick 3, then reconciles

            Assert.That(
                controller.TryTakeCorrectionReport(
                    out bool blend, out float magnitude, out _, out _),
                Is.True,
                "the phantom is over the soft velocity band and must be reported — the measure " +
                "is honest about what it was handed; the defect is what it was handed");
            Assert.That(blend, Is.True, "one tick of thrust is soft-band, not a snap");
            Assert.That(magnitude, Is.EqualTo(OneTickOfJetThrust).Within(1e-4f),
                "the measured divergence is EXACTLY one 60 Hz tick of the acceleration the " +
                "client never integrated — row 8's 0.541667, the phantom's signature");
            Assert.That(controller.Counters.SoftCorrections, Is.EqualTo(1L));
            Assert.That(controller.Counters.HardSnaps, Is.Zero);
        }

        // ------------------------------------------------- (2) the fix: one clock mints

        [Test]
        public void AnInstalledSourceMintsOnTheSimTickSoNoSequenceIsSkippedOrHeld()
        {
            // §15's structural claim: with the controller pulling a freshly minted command at
            // ITS OWN tick, every minted sequence is predicted exactly once. Ten ticks with no
            // staged push: ten mints, contiguous sequences in the history, zero holds, zero
            // overwrites. Pre-8b this property was statistical (true only while the two clocks
            // happened not to beat); the pin makes it structural.
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            ushort nextSequence = 0;
            controller.BindCommandSource((uint localTick, out PlayerCommand command) =>
            {
                command = Command(localTick, ++nextSequence);
                return true;
            });

            for (uint tick = 1u; tick <= 10u; tick++)
            {
                controller.Tick(Context(tick));
                avatar.motor.RestoreSimulationState(
                    StateAt(new Vector3(0f, 0f, tick), Vector3.zero));
            }

            Assert.That(controller.MintedCommandTickCount, Is.EqualTo(10L));
            Assert.That(controller.HeldCommandTickCount, Is.Zero,
                "a live source leaves the §C16 hold arm nothing to do");
            Assert.That(controller.OverwrittenStagedCommandCount, Is.Zero,
                "nothing pushes, so nothing can be overwritten");
            Assert.That(controller.History.NewestTick, Is.EqualTo(9u),
                "ticks 1..9 flushed; tick 10 is pending until the next tick's append");
            for (uint tick = 1u; tick <= 9u; tick++)
            {
                Assert.That(controller.History.TryGetSequence(tick, out ushort recorded),
                    Is.True);
                Assert.That(recorded, Is.EqualTo((ushort)tick),
                    "one minted sequence per predicted tick, contiguous — the beat cannot " +
                    "skip or repeat one");
            }
        }

        [Test]
        public void AStagedCommandWinsOverThePullSoAHarnessStillDrivesDirectly()
        {
            // SubmitCommand survives for harness driving (every landed D3b fixture uses it).
            // A staged command is THIS tick's input, already minted by the pusher — consulting
            // the source too would mint a sequence nothing predicts, recreating the beat.
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            int sourceCalls = 0;
            controller.BindCommandSource((uint localTick, out PlayerCommand command) =>
            {
                sourceCalls++;
                command = Command(localTick, 200);
                return true;
            });

            controller.SubmitCommand(Command(1u, 7));
            controller.Tick(Context(1u));
            avatar.motor.RestoreSimulationState(StateAt(Vector3.zero, Vector3.zero));
            controller.Tick(Context(2u));               // flushes tick 1

            Assert.That(sourceCalls, Is.EqualTo(1),
                "tick 1 had a staged command — only tick 2 pulled");
            Assert.That(controller.History.TryGetSequence(1u, out ushort recorded), Is.True);
            Assert.That(recorded, Is.EqualTo((ushort)7),
                "the pushed command is the one tick 1 predicted and recorded");
        }

        [Test]
        public void ARefusingSourceFallsBackToTheHoldArmUnchanged()
        {
            // The §C16 hold arm is the fallback, not a casualty: a source that cannot mint
            // (pre-spawn, ownership lost mid-session) leaves exactly the pre-8b behaviour —
            // hold the last command, keep the history contiguous, count the held tick.
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            bool sourceAlive = true;
            ushort nextSequence = 20;
            controller.BindCommandSource((uint localTick, out PlayerCommand command) =>
            {
                command = Command(localTick, ++nextSequence);
                return sourceAlive;
            });

            controller.Tick(Context(1u));
            avatar.motor.RestoreSimulationState(StateAt(Vector3.zero, Vector3.zero));
            sourceAlive = false;
            controller.Tick(Context(2u));               // pull refuses → hold
            avatar.motor.RestoreSimulationState(StateAt(Vector3.zero, Vector3.zero));
            controller.Tick(Context(3u));               // flushes tick 2

            Assert.That(controller.HeldCommandTickCount, Is.EqualTo(2L),
                "ticks 2 and 3 held after the source died");
            Assert.That(controller.History.TryGetSequence(1u, out ushort first), Is.True);
            Assert.That(controller.History.TryGetSequence(2u, out ushort held), Is.True);
            Assert.That(held, Is.EqualTo(first),
                "the hold arm reuses the previous command unchanged — same sequence, the " +
                "landed §C16 semantics D3bSequenceAddressingTests pins");
        }

        // --------------------------------------------- (3) row 10: the ship rides the mint

        // Row 10 (BUNDLE_PLAN §17). 8b unified the mint clock and was REFUTED by R3 for a
        // MARGIN reason (row 9, recon result §4.2: admission margin p50 ≤ +1 ⟺ phase
        // oscillation, 48/48 rows, zero overlap): deferring the ship to the next network tick
        // delayed every departure by the per-connection clock phase δ ∈ [0, 1) tick relative
        // to its stamp. Row 10 ships IN the mint call — mint→ship latency zero by
        // construction — and demotes the network tick to a stall fallback whose algebra is
        // `NetworkPlayerOwnership.CommandShipGate`. These pins hold the gate's algebra and the
        // same-call property; the cadence pins above are 8b's, returning unchanged.

        [Test]
        public void APulledMintShipsInTheSameCall()
        {
            // The same-call property is a property of TryMintPredictedCommand's body — the
            // site pin idiom D3bInstrumentTests landed. The pull must mint, ship, and record
            // the mint-ship on the gate before returning; a deferred ship is 8b's refuted
            // cadence coming back silently.
            string source = System.IO.File.ReadAllText(System.IO.Path.Combine(
                RepoRoot, "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs"));
            int start = source.IndexOf(
                "bool TryMintPredictedCommand(uint localTick, out PlayerCommand command)",
                System.StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThan(0), "the pull seam moved — re-pin the site");
            int end = source.IndexOf("PlayerCommand MintCommand()",
                System.StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(start), "MintCommand moved — re-pin the site");
            string body = source.Substring(start, end - start);

            int mint = body.IndexOf("command = MintCommand();", System.StringComparison.Ordinal);
            int ship = body.IndexOf("ShipCommandPacket();", System.StringComparison.Ordinal);
            int record = body.IndexOf("_shipGate.RecordMintShip();",
                System.StringComparison.Ordinal);
            Assert.That(mint, Is.GreaterThan(0), "the pull must mint");
            Assert.That(ship, Is.GreaterThan(mint),
                "the pull must SHIP in the same call, after the mint — row 10's whole point: " +
                "stamp and wire departure are one event, so no arrival headroom is spent");
            Assert.That(record, Is.GreaterThan(ship),
                "the mint-ship must be recorded on the gate so the network tick does not " +
                "double-ship");
        }

        [Test]
        public void ANetworkTickAfterAMintShipDoesNotDoubleShip()
        {
            // Healthy steady state: one packet per minted sequence — the R2 rate. The network
            // tick that follows a mint-ship must stand down, and must CLEAR, so it judges only
            // the interval behind it.
            var gate = new Tarsiege.Networking.NetworkPlayerOwnership.CommandShipGate();
            gate.RecordMintShip();
            Assert.That(gate.NetworkTickShouldShip(), Is.False,
                "a mint already shipped this interval — shipping again would double the " +
                "command packet rate");
            Assert.That(gate.NetworkTickShouldShip(), Is.True,
                "the gate clears at each network tick: a NEW interval with no mint-ship is a " +
                "stall, and the stall arm must fire");
        }

        [Test]
        public void ANetworkTickWithNoInterveningMintReShipsTheHeldHistoryOnce()
        {
            // The stall arm: a wedged sim (timeScale, accumulator starvation) must keep the
            // wire warm — one held-history re-ship per network tick, every tick, until the sim
            // mints again. That is 8b's ship semantics surviving as the fallback, and the
            // server reads it as held redundancy plus command_missing fills.
            var gate = new Tarsiege.Networking.NetworkPlayerOwnership.CommandShipGate();
            Assert.That(gate.NetworkTickShouldShip(), Is.True, "stall tick 1 re-ships");
            Assert.That(gate.NetworkTickShouldShip(), Is.True, "stall tick 2 re-ships");
            Assert.That(gate.NetworkTickShouldShip(), Is.True, "stall tick 3 re-ships");
            gate.RecordMintShip();
            Assert.That(gate.NetworkTickShouldShip(), Is.False,
                "the sim minted again — the fallback stands down in that interval");
        }

        static string RepoRoot =>
            System.IO.Path.GetFullPath(System.IO.Path.Combine(
                UnityEngine.Application.dataPath, ".."));
    }
}
