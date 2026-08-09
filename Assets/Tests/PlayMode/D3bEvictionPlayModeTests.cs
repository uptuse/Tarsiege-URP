using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using UnityEngine.TestTools;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests
{
    /// <summary>
    /// D-3b M5 — the half of the eviction generalization that needs a ROLLBACK WITH TICKS TO
    /// RE-RUN, and therefore a real motor on a real surface.
    ///
    /// <para><b>Why these two are here and the rest are EditMode.</b> A <c>PlayerMotor</c> built
    /// in edit mode has never run <c>Awake</c>, so <c>PlayerMotor.Tick</c> cannot be called at
    /// all — which confines <c>D3bEvictionTests</c> to the restore-with-zero-replay arm. The
    /// phantom kill feed is a claim about a rollback that DISCARDS SIMULATED TICKS, so the two
    /// cases that carry it run here, on the same 22° ramp and the same <c>OfflineWorldQuery</c>
    /// ground probe <c>D3bOwnerPredictionControllerPlayModeTests</c> uses. The fixture is
    /// duplicated rather than shared for the reason the test contract states: there is no shared
    /// test base class in this project and one is not to be invented mid-task.</para>
    ///
    /// <para><b>The deaths are recorded AT the ticks that caused them</b>, one per forward tick,
    /// rather than in a batch before the correction. That is both realistic and the only way the
    /// log's own retention window accepts them — and it means the pending queue at the moment of
    /// the rollback is the queue a real predicting client would be holding.</para>
    ///
    /// <para>Zero protocol atoms: nothing under <c>Assets/Scripts/Simulation/</c> is modified by
    /// this milestone.</para>
    /// </summary>
    public sealed class D3bEvictionPlayModeTests
    {
        const float RampAngle = 22f;
        const uint FirstTick = 1u;
        const uint LastForwardTick = 40u;
        const uint CorrectionTick = 25u;
        const uint ReconcileTick = LastForwardTick + 1u;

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
            _ramp.name = "D3bEvictionRamp";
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

        static SimContext Context(ulong tick, ISimEventSink events)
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
                events,
                config,
                new RuntimeSimDiagnostics("d3b-m5-playmode", 0));
        }

        PlayerAvatar BuildOwner()
        {
            ArmorDefinition armor =
                Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + "Light");
            Assert.IsNotNull(armor, "the real Light armor asset is required");

            const float startZ = -300f;
            var go = new GameObject("D3bM5PredictedOwner") { layer = GameLayers.Player };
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

        static OwnerPredictionController Bind(PlayerAvatar avatar)
        {
            var controller = new OwnerPredictionController(
                SimulationHostBootstrap.OwnerPredictionSystemId);
            controller.BindOwner(
                avatar, new CorrectionThresholds(0.10f, 2.0f, 0.5f, 20f, 8, 2.0f), 0);
            return controller;
        }

        static PlayerCommand Command(uint tick) =>
            new PlayerCommand(
                tick, unchecked((ushort)tick), 0, 100, 0, 0, CommandButton.Ski, 0);

        static void ForwardTick(
            OwnerPredictionController controller,
            PlayerMotor motor,
            uint tick,
            ISimEventSink events)
        {
            controller.SubmitCommand(Command(tick));
            controller.Tick(Context(tick, events));

            SimTime time = Context(tick, events).Time;
            float substepSeconds = (float)time.SubstepSeconds;
            motor.BeginExternalTick();
            for (int substep = 0; substep < time.SubstepsPerTick; substep++)
                motor.Tick(substepSeconds);
            motor.EndExternalTick();
        }

        static SimulationEvent Death(ulong source, uint tick) =>
            new SimulationEvent(
                SimulationEventKeys.Create(
                    new EntityId(source),
                    new SimTick(tick),
                    SimulationEventStream.ServerAuthoritative,
                    tick,
                    0),
                SimulationEventType.ObjectDestroyed,
                SimulationEffectLayer.CommittedEffect,
                new byte[] { 1, 2, 3, 4 });

        /// <summary>
        /// Drive the forward trajectory, recording one predicted death at each tick named in
        /// <paramref name="deathTicks"/> — at that tick, with that tick as the log's current
        /// tick, which is both realistic and what the log's retention window accepts.
        /// </summary>
        static void DriveForward(
            OwnerPredictionController controller,
            PlayerMotor motor,
            CommittedEventLog log,
            ISimEventSink events,
            params uint[] deathTicks)
        {
            for (uint tick = FirstTick; tick <= LastForwardTick; tick++)
            {
                ForwardTick(controller, motor, tick, events);

                if (System.Array.IndexOf(deathTicks, tick) < 0) continue;
                Assert.That(
                    log.Record(
                        Death(1000UL + tick, tick),
                        new SimTick(tick),
                        SimulationExecutionMode.Live).Accepted,
                    Is.True,
                    "the fixture must really have queued the death at tick " + tick);
            }
        }

        /// <summary>
        /// The same state with <c>Skiing</c> flipped and every other field byte-identical — row
        /// 4b's trajectory-neutral escalation lever, reused verbatim because a correction that
        /// MOVED the avatar would make the replay's own arithmetic the subject of this test
        /// instead of the eviction. See
        /// <c>D3bOwnerPredictionControllerPlayModeTests.WithSkiingFlipped</c> for why the flip
        /// cannot change the trajectory.
        /// </summary>
        static PlayerMovementState WithSkiingFlipped(in PlayerMovementState state)
        {
            PlayerMovementState flipped = state;
            flipped.Skiing = !state.Skiing;
            return flipped;
        }

        /// <summary>
        /// Deliver the correction addressing <see cref="CorrectionTick"/> and run the tick that
        /// consumes it. Returns the restore tick the plan produced.
        /// </summary>
        static uint Reconcile(
            OwnerPredictionController controller, PlayerMotor motor, ISimEventSink events)
        {
            Assert.That(
                controller.History.TryGetPredictedState(
                    CorrectionTick, out PlayerMovementState authoritative),
                Is.True, "the correction must address a tick the history still holds");
            Assert.That(
                controller.History.TryGetSequence(CorrectionTick, out ushort sequence),
                Is.True);

            controller.EnqueueCorrection(
                new OwnerCorrection(CorrectionTick, sequence, WithSkiingFlipped(authoritative)));
            ForwardTick(controller, motor, ReconcileTick, events);

            Assert.That(controller.TryGetLastRestoreTick(out uint restoreTick), Is.True,
                "the correction must have RESTORED, or this test measures nothing");
            Assert.That(restoreTick, Is.EqualTo(CorrectionTick));
            Assert.That(controller.ReplayCount, Is.EqualTo(1),
                "and it must have taken the REPLAY arm — the whole reason this case is PlayMode");
            Assert.That(controller.ReplayedTickCount, Is.GreaterThan(0),
                "a replay of zero ticks is the EditMode arm wearing this test's name");
            return restoreTick;
        }

        // ------------------------------------------------------------------ the two claims

        /// <summary>
        /// The call, over a rollback that really discards simulated ticks: pending events keyed
        /// strictly after the plan's restore tick are dropped AND their dedup keys released,
        /// while everything at or before it survives untouched.
        /// </summary>
        [UnityTest]
        public IEnumerator AReplayEvictsPendingEventsAfterTheRestoreTick()
        {
            var log = new CommittedEventLog();
            var router = new SimulationEventRouter(log);
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            // Two deaths the rollback KEEPS (at and before the restore tick) and two it
            // DISCARDS — so a sweep that took too much or too little is visible either way.
            DriveForward(controller, avatar.motor, log, router, 24u, 25u, 26u, 33u);
            Assert.That(log.PendingCount, Is.EqualTo(4));
            int keysBefore = log.RetainedKeyCount;

            Reconcile(controller, avatar.motor, router);

            Assert.That(controller.EvictedPendingEventCount, Is.EqualTo(2),
                "ticks 26 and 33 were discarded by the rollback and their deaths go with them");
            Assert.That(log.PendingCount, Is.EqualTo(2));
            Assert.That(log.RetainedKeyCount, Is.EqualTo(keysBefore - 2),
                "the KEY goes with the event — without that, the corrected re-simulation's own " +
                "death would be suppressed as a duplicate and the real kill would vanish");

            log.AdvanceFrontier(new SimTick(ReconcileTick));
            log.Promote();

            var drained = new List<SimulationEventKey>();
            while (log.TryDequeueCommitted(out SimulationEvent e)) drained.Add(e.Key);

            Assert.That(drained.Count, Is.EqualTo(2));
            Assert.That(drained.Contains(Death(1024UL, 24u).Key), Is.True,
                "the death before the restore tick is untouched by the rollback");
            Assert.That(drained.Contains(Death(1025UL, 25u).Key), Is.True,
                "and so is the one caused by the tick the rollback KEEPS");
            Assert.That(drained.Contains(Death(1026UL, 26u).Key), Is.False);
            Assert.That(drained.Contains(Death(1033UL, 33u).Key), Is.False);

            yield return null;
        }

        /// <summary>
        /// <b>THE PHANTOM-KILL-FEED ASSERTION</b>, and the defect D-pre built the mechanism for:
        /// <c>Promote</c> is purely time-gated and the log is deliberately not
        /// captured/restored, so before M5 a rollback that discarded a predicted death left the
        /// <c>ObjectDestroyed</c> it had already recorded sitting pending — the frontier passed
        /// its tick and the kill feed fired for a death that did not happen. Latent while the
        /// only authority was a server that never predicts; reachable the moment a predicting
        /// client has committed-event ingress.
        /// </summary>
        [UnityTest]
        public IEnumerator AMispredictedDeathNeverPromotes()
        {
            var log = new CommittedEventLog();
            var router = new SimulationEventRouter(log);
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            DriveForward(controller, avatar.motor, log, router, 30u);
            Assert.That(log.PendingCount, Is.EqualTo(1),
                "a zero pending count would make every assertion below vacuous");

            Reconcile(controller, avatar.motor, router);

            // The frontier now sweeps well past the mispredicted tick — the exact condition
            // that used to promote it.
            log.AdvanceFrontier(new SimTick(ReconcileTick));
            log.Promote();

            Assert.That(log.ReadyCount, Is.Zero,
                "a mispredicted death must never reach the commit adapter");
            Assert.That(log.TryDequeueCommitted(out _), Is.False,
                "and the drain must yield nothing at all");

            yield return null;
        }
    }
}
