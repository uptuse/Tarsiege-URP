using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;

namespace Tarsiege.Tests.Lifecycle
{
    [TestFixture]
    public sealed class LifecycleIdempotenceTests
    {
        [Test]
        public void RepeatedSpawnRequestIsADuplicateNotASecondEntity()
        {
            Rig rig = new Rig();
            EntityLifecycleRequest request = Request(EntityLifecycleKind.Spawn, 10, 1, 5);

            EntityLifecycleResult first = rig.Service.Apply(request);
            EntityLifecycleResult duplicate = rig.Service.Apply(request);

            Assert.That(first.Applied, Is.True);
            Assert.That(duplicate.Applied, Is.False);
            Assert.That(duplicate.WasDuplicate, Is.True);
            Assert.That(rig.Backend.AuthoritativeSpawnCalls, Is.EqualTo(1));
            Assert.That(rig.Service.ActiveCount, Is.EqualTo(1));
        }

        [Test]
        public void SameSequenceWithDifferentRequestFailsClosed()
        {
            Rig rig = new Rig();
            Assert.That(rig.Service.Apply(Request(EntityLifecycleKind.Spawn, 10, 1, 5)).Applied, Is.True);

            EntityLifecycleResult conflict =
                rig.Service.Apply(Request(EntityLifecycleKind.Spawn, 11, 1, 5));

            Assert.That(conflict.Applied, Is.False);
            Assert.That(
                conflict.RejectionCode,
                Is.EqualTo("lifecycle.request_sequence_conflict"));
            Assert.That(rig.Backend.AuthoritativeSpawnCalls, Is.EqualTo(1));
        }

        [Test]
        public void PooledReuseKeepsTheRequestedStableEntityIdentity()
        {
            Rig rig = new Rig();
            for (ulong cycle = 0; cycle < 3; cycle++)
            {
                EntityLifecycleResult spawn = rig.Service.Apply(Request(
                    EntityLifecycleKind.Spawn, 42, cycle * 2 + 1, cycle + 1));
                EntityLifecycleResult despawn = rig.Service.Apply(Request(
                    EntityLifecycleKind.Despawn, 42, cycle * 2 + 2, cycle + 1));
                Assert.That(spawn.Applied && despawn.Applied, Is.True);
            }

            Assert.That(rig.Backend.UniqueInstanceCount, Is.EqualTo(1));
            Assert.That(rig.Backend.LastEntity.Value, Is.EqualTo(42UL));
            Assert.That(rig.Service.ActiveCount, Is.Zero);
        }

        [Test]
        public void PredictedSpawnMergesAndTimeoutCancelsByTick()
        {
            Rig rig = new Rig();
            EntityLifecycleRequest predicted = Request(
                EntityLifecycleKind.Spawn, 50, 1, 10, new PredictionId(70));
            Assert.That(rig.Service.Apply(predicted).Applied, Is.True);

            EntityLifecycleRequest merge = Request(
                EntityLifecycleKind.MergePredicted, 500, 2, 11, new PredictionId(70));
            Assert.That(rig.Service.Apply(merge).Applied, Is.True);
            Assert.That(rig.Predicted.Count, Is.Zero);
            Assert.That(rig.Service.ActiveCount, Is.EqualTo(1));

            EntityLifecycleRequest expiring = Request(
                EntityLifecycleKind.Spawn, 51, 3, 20, new PredictionId(71));
            Assert.That(rig.Service.Apply(expiring).Applied, Is.True);
            Assert.That(
                rig.Predicted.TryCancelExpired(
                    new SimTick(22), out int early, out _),
                Is.True);
            Assert.That(early, Is.Zero);
            Assert.That(
                rig.Predicted.TryCancelExpired(
                    new SimTick(23), out int timedOut, out _),
                Is.True);
            Assert.That(timedOut, Is.EqualTo(1));
            Assert.That(rig.Backend.CancelCalls, Is.EqualTo(1));
        }

        static EntityLifecycleRequest Request(
            EntityLifecycleKind kind,
            ulong entity,
            ulong sequence,
            ulong tick,
            PredictionId? prediction = null) =>
            new EntityLifecycleRequest(
                kind,
                new EntityId(entity),
                prediction,
                new StableContentId(9),
                new SimTick(tick),
                sequence);

        sealed class Rig
        {
            public readonly FakeLifecycleBackend Backend =
                new FakeLifecycleBackend();
            public readonly PredictedArtifactRegistry Predicted;
            public readonly EntityLifecycleService Service;

            public Rig()
            {
                Predicted = new PredictedArtifactRegistry(
                    Backend,
                    new PredictedArtifactRegistryConfig(8, 3));
                Service = new EntityLifecycleService(
                    SimulationAuthority.Server,
                    Backend,
                    Predicted,
                    new EntityLifecycleServiceConfig(8, 4, 8));
                Assert.That(
                    Service.TryResetSession(
                        new SimTick(0), out string code),
                    Is.True,
                    code);
            }
        }
    }

    [TestFixture]
    public sealed class CommittedEventTests
    {
        [Test]
        public void EmittedOnceUnderReplayAndRetransmission()
        {
            var log = new CommittedEventLog();
            SimulationEvent simulationEvent = Event(10, 1, 0, SimulationEventType.ObjectDestroyed);

            CommittedEventOutcome first = log.Record(
                simulationEvent,
                new SimTick(10),
                SimulationExecutionMode.Live);
            CommittedEventOutcome replay = log.Record(
                simulationEvent,
                new SimTick(10),
                SimulationExecutionMode.Replay);

            Assert.That(first.Decision, Is.EqualTo(CommittedEventDecision.Pending));
            Assert.That(
                replay.Decision,
                Is.EqualTo(CommittedEventDecision.DuplicateSuppressed));
            Assert.That(log.AdvanceFrontier(new SimTick(10)), Is.EqualTo(1));
            Assert.That(log.TryDequeueCommitted(out SimulationEvent committed), Is.True);
            Assert.That(committed.Key, Is.EqualTo(simulationEvent.Key));
            Assert.That(log.TryDequeueCommitted(out _), Is.False);

            CommittedEventOutcome retransmit = log.Record(
                simulationEvent,
                new SimTick(10),
                SimulationExecutionMode.Live);
            Assert.That(
                retransmit.Decision,
                Is.EqualTo(CommittedEventDecision.DuplicateSuppressed));
            Assert.That(log.Promote(), Is.Zero);
        }

        [Test]
        public void OrdinalDistinguishesTwoEventsInOneActionAndOrdersThem()
        {
            var log = new CommittedEventLog();
            SimulationEvent second = Event(20, 7, 1, SimulationEventType.ScoreAwarded);
            SimulationEvent first = Event(20, 7, 0, SimulationEventType.ObjectDestroyed);

            Assert.That(
                log.Record(second, new SimTick(20), SimulationExecutionMode.Live).Accepted,
                Is.True);
            Assert.That(
                log.Record(first, new SimTick(20), SimulationExecutionMode.Live).Accepted,
                Is.True);
            Assert.That(log.AdvanceFrontier(new SimTick(20)), Is.EqualTo(2));

            Assert.That(log.TryDequeueCommitted(out SimulationEvent committedFirst), Is.True);
            Assert.That(log.TryDequeueCommitted(out SimulationEvent committedSecond), Is.True);
            Assert.That(committedFirst.Key.PerActionOrdinal, Is.EqualTo(0));
            Assert.That(committedSecond.Key.PerActionOrdinal, Is.EqualTo(1));
        }

        [Test]
        public void ReconnectResetDropsOldKeysWithoutSuppressingNewBaseline()
        {
            var log = new CommittedEventLog();
            SimulationEvent oldEvent = Event(10, 9, 0, SimulationEventType.ObjectDestroyed);
            Assert.That(
                log.Record(oldEvent, new SimTick(10), SimulationExecutionMode.Live).Accepted,
                Is.True);

            log.ResetToBaseline(new SimTick(20));
            Assert.That(log.RetainedKeyCount, Is.Zero);
            Assert.That(
                log.Record(oldEvent, new SimTick(20), SimulationExecutionMode.Live).Decision,
                Is.EqualTo(CommittedEventDecision.RejectedStale));

            SimulationEvent current = Event(20, 9, 0, SimulationEventType.ObjectDestroyed);
            Assert.That(
                log.Record(current, new SimTick(20), SimulationExecutionMode.Live).Accepted,
                Is.True);
        }

        [Test]
        public void RetainedKeysStayWithinTheDerivedWindowBound()
        {
            var log = new CommittedEventLog();
            for (ulong tick = 1; tick <= 400; tick++)
            {
                SimulationEvent simulationEvent = Event(
                    tick,
                    tick,
                    0,
                    SimulationEventType.ScoreAwarded);
                Assert.That(
                    log.Record(
                        simulationEvent,
                        new SimTick(tick),
                        SimulationExecutionMode.Live).Accepted,
                    Is.True);
                log.AdvanceFrontier(new SimTick(tick));
                while (log.TryDequeueCommitted(out _)) { }
                Assert.That(
                    log.RetainedKeyCount,
                    Is.LessThanOrEqualTo(log.MaxRetainedKeys));
            }
        }

        [Test]
        public void RouterSuppressesLocalCueDuringReplay()
        {
            var log = new CommittedEventLog();
            var router = new SimulationEventRouter(log);
            SimContext context = Context(
                new SimTick(30),
                SimulationExecutionMode.Replay,
                router);

            router.BeginTick(context);
            ActionStreamId action =
                new ActionStreamId(SimulationEventStream.PlayerAction, 3);
            Assert.That(
                router.TryAllocateKey(
                    new EntityId(2), action, out SimulationEventKey key, out string code),
                Is.True,
                code);

            router.Emit(new SimulationEvent(
                key,
                SimulationEventType.DamageDealt,
                SimulationEffectLayer.SpeculativeLocalCue,
                new byte[] { 1 }));

            Assert.That(router.PendingCueCount, Is.Zero);
            Assert.That(
                router.LastOutcome.Code,
                Is.EqualTo("event.cue_suppressed_on_replay"));
        }

        [Test]
        public void GameEventsCannotEscapeFromInsideSimulationTick()
        {
            Assert.That(SimTickScope.IsInsideTick, Is.False);
            using (SimTickScope.Enter())
            {
                Assert.That(SimTickScope.IsInsideTick, Is.True);
                Assert.Throws<InvalidOperationException>(
                    () => GameEvents.Notify("must not escape"));
            }

            Assert.That(SimTickScope.IsInsideTick, Is.False);
            Assert.DoesNotThrow(() => GameEvents.Notify("presentation is allowed"));
        }

        [Test]
        public void CommitAdapterDrainsConfirmedEventsOnceAndSkipsReplay()
        {
            var log = new CommittedEventLog();
            var frontier = new ConfirmationFrontier();
            var destroyed = new FakeCommitHandler(
                SimulationEventType.ObjectDestroyed);
            var system = new CommitAdapterSystem(
                log,
                frontier,
                new FakeCommitHandler(SimulationEventType.DamageDealt),
                destroyed,
                new FakeCommitHandler(SimulationEventType.EntityDespawned),
                new FakeCommitHandler(SimulationEventType.ScoreAwarded),
                new FakeCommitHandler(SimulationEventType.ObjectiveStateChanged));

            SimulationEvent confirmed = Event(
                40, 1, 0, SimulationEventType.ObjectDestroyed);
            Assert.That(
                log.Record(
                    confirmed,
                    new SimTick(40),
                    SimulationExecutionMode.Live).Accepted,
                Is.True);

            system.Tick(Context(
                new SimTick(40),
                SimulationExecutionMode.Live,
                new SimulationEventRouter(log)));
            Assert.That(destroyed.AppliedCount, Is.EqualTo(1));

            Assert.That(
                log.Record(
                    confirmed,
                    new SimTick(40),
                    SimulationExecutionMode.Live).Decision,
                Is.EqualTo(CommittedEventDecision.DuplicateSuppressed));
            system.Tick(Context(
                new SimTick(40),
                SimulationExecutionMode.Live,
                new SimulationEventRouter(log)));
            Assert.That(destroyed.AppliedCount, Is.EqualTo(1));

            SimulationEvent replayed = Event(
                41, 2, 0, SimulationEventType.ObjectDestroyed);
            Assert.That(
                log.Record(
                    replayed,
                    new SimTick(41),
                    SimulationExecutionMode.Replay).Accepted,
                Is.True);
            system.Tick(Context(
                new SimTick(41),
                SimulationExecutionMode.Replay,
                new SimulationEventRouter(log)));
            Assert.That(destroyed.AppliedCount, Is.EqualTo(1));
        }

        [Test]
        public void LocalCuePlaysOnceAndNeverOnReplayOrConfirmation()
        {
            var sink = new FakeCueSink();
            var policy = new LocalCuePolicy(sink, 8, 32);
            SimulationEvent live = Cue(50, 1);

            Assert.That(
                policy.TryPlay(
                    live,
                    new SimTick(50),
                    SimulationExecutionMode.Live).Decision,
                Is.EqualTo(LocalCueDecision.Played));
            Assert.That(
                policy.TryPlay(
                    live,
                    new SimTick(50),
                    SimulationExecutionMode.Live,
                    true).Decision,
                Is.EqualTo(LocalCueDecision.ConfirmationSuppressed));

            SimulationEvent replay = Cue(51, 2);
            Assert.That(
                policy.TryPlay(
                    replay,
                    new SimTick(51),
                    SimulationExecutionMode.Replay).Decision,
                Is.EqualTo(LocalCueDecision.ReplaySuppressed));
            Assert.That(sink.PlayCount, Is.EqualTo(1));
        }

        static SimulationEvent Cue(ulong tick, ulong sequence)
        {
            var action = new ActionStreamId(
                SimulationEventStream.PlayerAction,
                sequence);
            return new SimulationEvent(
                SimulationEventKeys.Create(
                    new EntityId(1),
                    new SimTick(tick),
                    action,
                    0),
                SimulationEventType.DamageDealt,
                SimulationEffectLayer.SpeculativeLocalCue,
                new byte[] { 1 });
        }

        static SimulationEvent Event(
            ulong tick,
            ulong sequence,
            ushort ordinal,
            ushort eventType)
        {
            var action = new ActionStreamId(
                SimulationEventStream.ServerAuthoritative,
                sequence);
            SimulationEventKey key = SimulationEventKeys.Create(
                new EntityId(1),
                new SimTick(tick),
                action,
                ordinal);
            return new SimulationEvent(
                key,
                eventType,
                SimulationEffectLayer.CommittedEffect,
                new byte[] { (byte)eventType, (byte)ordinal });
        }

        static SimContext Context(
            SimTick tick,
            SimulationExecutionMode mode,
            ISimEventSink events)
        {
            var config = new SimulationConfig(
                SimulationProtocol.Version,
                SimulationProtocol.AuthoritativeTickRate,
                SimulationProtocol.MovementSubsteps,
                1UL,
                new ContentHash256(1, 2, 3, 4),
                1);
            var unavailable = new NullCapabilities();
            return new SimContext(
                new SimTime(
                    tick,
                    SimulationProtocol.AuthoritativeTickRate,
                    SimulationProtocol.MovementSubsteps),
                SimStage.WeaponsAndActions,
                SimulationAuthority.Server,
                mode,
                unavailable,
                unavailable,
                unavailable,
                unavailable,
                events,
                config,
                unavailable);
        }

        sealed class NullCapabilities :
            IDeterministicRngStreams,
            ISimWorldQuery,
            IEntityLifecycle,
            ISimMutationSink,
            ISimDiagnostics
        {
            public uint NextUInt(
                RngStream stream,
                EntityId entity,
                ulong actionSequence) => 1;
            public RngState Capture(
                RngStream stream,
                EntityId entity,
                ulong actionSequence) => default;
            public void Restore(
                RngStream stream,
                EntityId entity,
                ulong actionSequence,
                in RngState state) { }
            public SimQueryResult Raycast(
                in SimRaycastQuery query,
                SimQueryHit[] results) => default;
            public SimQueryResult SphereCast(
                in SimSphereCastQuery query,
                SimQueryHit[] results) => default;
            public SimQueryResult OverlapSphere(
                in SimOverlapSphereQuery query,
                SimQueryHit[] results) => default;
            public EntityLifecycleResult Apply(
                in EntityLifecycleRequest request) =>
                new EntityLifecycleResult(false, false, request.Entity, "test.unavailable");
            public void ComponentMutated(
                EntityId entity,
                ComponentTypeId component) { }
            public void Counter(ushort metricId, long delta) { }
            public void Trace(
                ushort traceId,
                EntityId entity,
                long value) { }
        }
    }

    sealed class FakeCommitHandler : ICommittedEventHandler
    {
        public FakeCommitHandler(ushort eventType) =>
            EventType = eventType;

        public ushort EventType { get; }
        public bool IsReady => true;
        public int AppliedCount { get; private set; }

        public bool TryApply(
            in SimulationEvent simulationEvent,
            out string rejectionCode)
        {
            AppliedCount++;
            rejectionCode = string.Empty;
            return true;
        }
    }

    sealed class FakeCueSink : ILocalCueSink
    {
        public bool IsReady => true;
        public int PlayCount { get; private set; }

        public bool TryPlay(
            in SimulationEvent cue,
            out string rejectionCode)
        {
            PlayCount++;
            rejectionCode = string.Empty;
            return true;
        }
    }

    sealed class FakeLifecycleInstance :
        IEntityLifecycleInstance,
        IPredictedArtifact
    {
        public EntityId EntityId { get; set; }
        public PredictionId PredictionId { get; set; }
        public StableContentId ContentId { get; set; }
        public bool IsAlive { get; set; }
    }

    sealed class FakeLifecycleBackend : IEntityLifecycleBackend
    {
        readonly List<FakeLifecycleInstance> _instances =
            new List<FakeLifecycleInstance>();
        FakeLifecycleInstance _pooled;

        public PredictedArtifactBackendCapabilities PredictedCapabilities =>
            PredictedArtifactBackendCapabilities.Required;
        public EntityLifecycleBackendCapabilities LifecycleCapabilities =>
            EntityLifecycleBackendCapabilities.Required;
        public int AuthoritativeSpawnCalls { get; private set; }
        public int CancelCalls { get; private set; }
        public int UniqueInstanceCount => _instances.Count;
        public EntityId LastEntity { get; private set; }

        public bool IsAuthorized(
            SimulationAuthority authority,
            in EntityLifecycleRequest request,
            out string rejectionCode)
        {
            rejectionCode = string.Empty;
            return authority == SimulationAuthority.Server;
        }

        public bool TrySpawnAuthoritative(
            in EntityLifecycleRequest request,
            out IEntityLifecycleInstance instance,
            out string rejectionCode)
        {
            AuthoritativeSpawnCalls++;
            FakeLifecycleInstance value = _pooled;
            _pooled = null;
            if (value == null)
            {
                value = new FakeLifecycleInstance();
                _instances.Add(value);
            }

            value.EntityId = request.Entity;
            value.ContentId = request.Content;
            value.IsAlive = true;
            LastEntity = value.EntityId;
            instance = value;
            rejectionCode = string.Empty;
            return true;
        }

        public bool TrySpawnPredicted(
            in EntityLifecycleRequest request,
            out IPredictedArtifact artifact,
            out string rejectionCode)
        {
            var value = new FakeLifecycleInstance
            {
                EntityId = request.Entity,
                PredictionId = request.Prediction.Value,
                ContentId = request.Content,
                IsAlive = true
            };
            _instances.Add(value);
            artifact = value;
            rejectionCode = string.Empty;
            return true;
        }

        public bool TryMerge(
            IPredictedArtifact artifact,
            EntityId authoritativeEntity,
            out IEntityLifecycleInstance merged,
            out string rejectionCode)
        {
            var value = (FakeLifecycleInstance)artifact;
            value.EntityId = authoritativeEntity;
            merged = value;
            rejectionCode = string.Empty;
            return true;
        }

        public bool TryCancel(
            IPredictedArtifact artifact,
            out string rejectionCode)
        {
            CancelCalls++;
            ((FakeLifecycleInstance)artifact).IsAlive = false;
            rejectionCode = string.Empty;
            return true;
        }

        public bool TryDespawn(
            IEntityLifecycleInstance instance,
            out string rejectionCode)
        {
            var value = (FakeLifecycleInstance)instance;
            value.IsAlive = false;
            _pooled = value;
            rejectionCode = string.Empty;
            return true;
        }

        public bool TryResetSession(
            SimTick baseline,
            out string rejectionCode)
        {
            for (int i = 0; i < _instances.Count; i++)
                _instances[i].IsAlive = false;
            _pooled = null;
            rejectionCode = string.Empty;
            return true;
        }
    }
}
