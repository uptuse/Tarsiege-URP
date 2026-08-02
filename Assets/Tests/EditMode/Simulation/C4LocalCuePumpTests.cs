using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Lifecycle
{
    /// <summary>
    /// C4 checkpoint item 4: the bounded layer-2b pump. These tests prove the pump's
    /// pipeline slot (strictly before the commit adapter), its replay discipline, the
    /// per-tick drain bound against a re-entrant sink, and that a sink failure is
    /// consumed rather than fatal — §C5 defines layer 2b loss as cosmetic.
    /// </summary>
    [TestFixture]
    public sealed class C4LocalCuePumpTests
    {
        static SimulationConfig Config() => new SimulationConfig(
            SimulationProtocol.Version,
            SimulationProtocol.AuthoritativeTickRate,
            SimulationProtocol.MovementSubsteps,
            7UL,
            new SimulationContentManifestBuilder().Build().Hash,
            1);

        static SimContext Context(
            SimulationEventRouter router,
            ulong tick,
            SimulationExecutionMode mode,
            CountingSimDiagnostics diagnostics = null)
        {
            SimulationConfig config = Config();
            return new SimContext(
                new SimTime(new SimTick(tick), config.TickRate, config.MovementSubsteps),
                SimStage.CommitConfirmedEffects,
                SimulationAuthority.Server,
                mode,
                new DeterministicRngStreams(config.MatchSeed),
                new C1UnavailableWorldQuery(),
                new C1UnavailableEntityLifecycle(),
                new C1UnavailableMutationSink(),
                router,
                config,
                diagnostics ?? new CountingSimDiagnostics());
        }

        static SimulationEvent Cue(ulong source, ulong tick, ulong sequence, ushort ordinal = 0) =>
            new SimulationEvent(
                SimulationEventKeys.Create(
                    new EntityId(source),
                    new SimTick(tick),
                    new ActionStreamId(SimulationEventStream.PlayerAction, sequence),
                    ordinal),
                SimulationEventType.DamageDealt,
                SimulationEffectLayer.SpeculativeLocalCue,
                new byte[] { 1 });

        static LocalCuePolicy Policy(ILocalCueSink sink) => new LocalCuePolicy(
            sink,
            CommittedEventProtocol.MaxLocalCueKeys,
            CommittedEventProtocol.LocalCueRetentionTicks);

        [Test]
        public void NullSeamsFailClosedAtConstruction()
        {
            var router = new SimulationEventRouter(new CommittedEventLog());
            Assert.Throws<ArgumentNullException>(() =>
                new LocalCuePumpSystem(null, Policy(new FakeCueSink())));
            Assert.Throws<ArgumentNullException>(() =>
                new LocalCuePumpSystem(router, null));
        }

        [Test]
        public void PumpSchedulesStrictlyBeforeTheCommitAdapter()
        {
            var log = new CommittedEventLog();
            var router = new SimulationEventRouter(log);
            var pump = new LocalCuePumpSystem(router, Policy(new FakeCueSink()));
            var commit = new CommitAdapterSystem(
                log,
                new ConfirmationFrontier(),
                new FakeCommitHandler(SimulationEventType.DamageDealt),
                new FakeCommitHandler(SimulationEventType.ObjectDestroyed),
                new FakeCommitHandler(SimulationEventType.EntityDespawned),
                new FakeCommitHandler(SimulationEventType.ScoreAwarded),
                new FakeCommitHandler(SimulationEventType.ObjectiveStateChanged));

            var pipeline = new SimPipeline();
            pipeline.Register(commit);
            pipeline.Register(pump);
            pipeline.Seal();

            var schedule = new List<uint>();
            pipeline.CopyScheduleTo(schedule);
            Assert.That(schedule, Is.EqualTo(new[]
            {
                LocalCuePumpSystem.SystemId,
                CommitAdapterSystem.SystemId
            }), "the pump must sort ahead of the commit adapter inside the stage");
            Assert.That(pump.Stage, Is.EqualTo(SimStage.CommitConfirmedEffects));
            Assert.That(pump.OrderWithinStage, Is.LessThan((short)0));
        }

        [Test]
        public void CueEmittedLivePlaysExactlyOnce()
        {
            var sink = new FakeCueSink();
            var router = new SimulationEventRouter(new CommittedEventLog());
            var pump = new LocalCuePumpSystem(router, Policy(sink));
            var diagnostics = new CountingSimDiagnostics();
            SimContext live = Context(router, 40UL, SimulationExecutionMode.Live, diagnostics);

            router.BeginTick(live);
            router.Emit(Cue(2UL, 40UL, 11UL));
            Assert.That(router.PendingCueCount, Is.EqualTo(1));

            pump.Tick(live);

            Assert.That(sink.PlayCount, Is.EqualTo(1));
            Assert.That(router.PendingCueCount, Is.Zero);
            Assert.That(diagnostics.Total(SimulationEventMetrics.CuesPlayed), Is.EqualTo(1));

            pump.Tick(live);
            Assert.That(sink.PlayCount, Is.EqualTo(1), "an empty queue plays nothing");
        }

        [Test]
        public void ReplayedTickDrainsNothingAndTheCueSurvivesForTheNextLiveTick()
        {
            var sink = new FakeCueSink();
            var router = new SimulationEventRouter(new CommittedEventLog());
            var pump = new LocalCuePumpSystem(router, Policy(sink));
            SimContext live = Context(router, 40UL, SimulationExecutionMode.Live);

            router.BeginTick(live);
            router.Emit(Cue(2UL, 40UL, 11UL));
            Assert.That(router.PendingCueCount, Is.EqualTo(1));

            pump.Tick(Context(router, 40UL, SimulationExecutionMode.Replay));
            Assert.That(sink.PlayCount, Is.Zero, "a replayed tick never plays a cue");
            Assert.That(
                router.PendingCueCount,
                Is.EqualTo(1),
                "the live-recorded cue survives the interleaved replay");

            pump.Tick(Context(router, 41UL, SimulationExecutionMode.Live));
            Assert.That(sink.PlayCount, Is.EqualTo(1));
            Assert.That(router.PendingCueCount, Is.Zero);
        }

        [Test]
        public void ADuplicateKeyCueIsSuppressedNotPlayedTwice()
        {
            var sink = new FakeCueSink();
            var router = new SimulationEventRouter(new CommittedEventLog());
            var pump = new LocalCuePumpSystem(router, Policy(sink));
            var diagnostics = new CountingSimDiagnostics();
            SimContext live = Context(router, 40UL, SimulationExecutionMode.Live, diagnostics);

            router.BeginTick(live);
            router.Emit(Cue(2UL, 40UL, 11UL));
            router.Emit(Cue(2UL, 40UL, 11UL));
            Assert.That(router.PendingCueCount, Is.EqualTo(2));

            pump.Tick(live);

            Assert.That(sink.PlayCount, Is.EqualTo(1));
            Assert.That(diagnostics.Total(SimulationEventMetrics.CuesPlayed), Is.EqualTo(1));
            Assert.That(diagnostics.Total(SimulationEventMetrics.CuesSuppressed), Is.EqualTo(1));
        }

        [Test]
        public void ASinkFailureIsConsumedNotFatal()
        {
            var sink = new RejectingCueSink();
            var router = new SimulationEventRouter(new CommittedEventLog());
            var pump = new LocalCuePumpSystem(router, Policy(sink));
            var diagnostics = new CountingSimDiagnostics();
            SimContext live = Context(router, 40UL, SimulationExecutionMode.Live, diagnostics);

            router.BeginTick(live);
            router.Emit(Cue(2UL, 40UL, 11UL));

            Assert.DoesNotThrow(() => pump.Tick(live), "layer 2b loss is cosmetic, never fatal");
            Assert.That(router.PendingCueCount, Is.Zero);
            Assert.That(
                diagnostics.Total(SimulationEventMetrics.CuesUncorrectable),
                Is.EqualTo(1));
        }

        [Test]
        public void DrainIsBoundedAgainstAReEntrantSink()
        {
            var sink = new ReEntrantCueSink();
            var router = new SimulationEventRouter(new CommittedEventLog());
            sink.Router = router;
            var pump = new LocalCuePumpSystem(router, Policy(sink));
            SimContext live = Context(router, 40UL, SimulationExecutionMode.Live);

            router.BeginTick(live);
            router.Emit(Cue(2UL, 40UL, 11UL));

            pump.Tick(live);

            Assert.That(
                pump.LastDrainCount,
                Is.EqualTo((int)CommittedEventProtocol.MaxReadyEvents),
                "the drain stops at the derived per-tick bound");
            Assert.That(sink.PlayCount, Is.EqualTo((int)CommittedEventProtocol.MaxReadyEvents));
            Assert.That(
                router.PendingCueCount,
                Is.EqualTo(1),
                "the cue emitted during the final bounded play stays queued for the next tick");
        }

        sealed class RejectingCueSink : ILocalCueSink
        {
            public bool IsReady => true;

            public bool TryPlay(in SimulationEvent cue, out string rejectionCode)
            {
                rejectionCode = "cue.test_rejection";
                return false;
            }
        }

        /// <summary>Emits one fresh-key cue back into the router on every play.</summary>
        sealed class ReEntrantCueSink : ILocalCueSink
        {
            ulong _nextSource = 1000UL;

            public SimulationEventRouter Router;
            public bool IsReady => true;
            public int PlayCount { get; private set; }

            public bool TryPlay(in SimulationEvent cue, out string rejectionCode)
            {
                PlayCount++;
                _nextSource++;
                Router.Emit(new SimulationEvent(
                    SimulationEventKeys.Create(
                        new EntityId(_nextSource),
                        cue.Key.Tick,
                        new ActionStreamId(
                            SimulationEventStream.PlayerAction, _nextSource),
                        0),
                    SimulationEventType.DamageDealt,
                    SimulationEffectLayer.SpeculativeLocalCue,
                    new byte[] { 3 }));
                rejectionCode = string.Empty;
                return true;
            }
        }
    }
}
