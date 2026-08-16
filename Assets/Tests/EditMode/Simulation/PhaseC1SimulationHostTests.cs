using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Simulation
{
    public sealed class PhaseC1SimulationHostTests
    {
        sealed class FixedClock : ISimFrameClock
        {
            public double ElapsedSeconds { get; set; }
        }

        sealed class NoopWorld : ISimWorldQuery
        {
            public SimQueryResult Raycast(in SimRaycastQuery query, SimQueryHit[] results) => new SimQueryResult(0, false);
            public SimQueryResult SphereCast(in SimSphereCastQuery query, SimQueryHit[] results) => new SimQueryResult(0, false);
            public SimQueryResult OverlapSphere(in SimOverlapSphereQuery query, SimQueryHit[] results) => new SimQueryResult(0, false);
        }

        sealed class NoopLifecycle : IEntityLifecycle
        {
            public EntityLifecycleResult Apply(in EntityLifecycleRequest request) =>
                new EntityLifecycleResult(false, false, request.Entity, "test.noop");
        }

        sealed class NoopMutations : ISimMutationSink
        {
            public void ComponentMutated(EntityId entity, ComponentTypeId component) { }
        }

        sealed class NoopEvents : ISimEventSink
        {
            public void Emit(in SimulationEvent simulationEvent) { }
        }

        sealed class RecordingApplier : ISimCommandApplier
        {
            public readonly List<SimPlayerCommand> Applied =
                new List<SimPlayerCommand>();
            public bool Accepted { get; private set; }

            public readonly List<uint> Brackets = new List<uint>();

            public void BeginApplyTick(uint tick) => Brackets.Add(tick);
            public void EndApplyTick(uint tick) { }

            public void ApplyCommand(in SimPlayerCommand command)
            {
                Accepted = true;
                Applied.Add(command);
            }
        }

        sealed class RecordingActor : ISimMovementActor
        {
            readonly RecordingApplier _applier;
            public EntityId Entity { get; }
            public bool Active { get; set; } = true;
            public bool DeactivateOnFirstSubstep { get; set; }
            public bool IsActive => Active;
            public bool IsTickOpen { get; private set; }
            public int BeginCount { get; private set; }
            public int SubstepCount { get; private set; }
            public int EndCount { get; private set; }
            public bool AcceptanceObservedBeforeBegin { get; private set; }

            public RecordingActor(ulong entity, RecordingApplier applier)
            {
                Entity = new EntityId(entity);
                _applier = applier;
            }

public void BeginTick()
            {
                BeginCount++;
                IsTickOpen = true;
                AcceptanceObservedBeforeBegin = _applier.Accepted;
            }

public void AdvanceSubstep(float deltaSeconds)
            {
                Assert.That(deltaSeconds, Is.EqualTo(1f / 120f).Within(0.0000001f));
                SubstepCount++;
                if (DeactivateOnFirstSubstep && SubstepCount == 1) Active = false;
            }

public void EndTick()
            {
                EndCount++;
                IsTickOpen = false;
            }
        }

        sealed class ActorSet : ISimMovementActorSet
        {
            readonly ISimMovementActor _actor;
            public ActorSet(ISimMovementActor actor) => _actor = actor;
            public int Count => 1;
            public ISimMovementActor Actor(int index) =>
                index == 0 ? _actor : throw new ArgumentOutOfRangeException(nameof(index));
        }

        sealed class CountingSystem : ISimSystem
        {
            public uint StableSystemId { get; }
            public SimStage Stage { get; }
            public short OrderWithinStage => 0;
            public int TickCount { get; private set; }

            public CountingSystem(uint id, SimStage stage)
            {
                StableSystemId = id;
                Stage = stage;
            }

            public void Tick(in SimContext context) => TickCount++;
        }

        sealed class ThrowingSystem : ISimSystem
        {
            public uint StableSystemId => 99;
            public SimStage Stage => SimStage.WeaponsAndActions;
            public short OrderWithinStage => 0;
            public int Attempts { get; private set; }

            public void Tick(in SimContext context)
            {
                Attempts++;
                throw new ApplicationException("partial tick");
            }
        }

        GameObject _hostObject;
        SimulationHost _host;
        SimCommandQueue _queue;
        RecordingApplier _applier;
        RecordingActor _actor;
        CountingSimDiagnostics _diagnostics;

        static SimulationConfig TestLiveConfig()
        {
            var builder = new SimulationContentManifestBuilder();
            builder.Add(new SimulationContentEntry(
                new StableContentId(900001),
                SimulationContentKind.MovementTuning,
                1,
                new byte[] { 1, 2, 3, 4 }));

            return new SimulationConfig(
                SimulationProtocol.Version,
                SimulationProtocol.AuthoritativeTickRate,
                SimulationProtocol.MovementSubsteps,
                123UL,
                builder.Build().Hash,
                1);
        }

        static SimContext TestContext(SimStage stage)
        {
            SimulationConfig config = TestLiveConfig();
            return new SimContext(
                new SimTime(new SimTick(1), config.TickRate, config.MovementSubsteps),
                stage,
                SimulationAuthority.Server,
                SimulationExecutionMode.Live,
                new DeterministicRngStreams(config.MatchSeed),
                new NoopWorld(),
                new NoopLifecycle(),
                new NoopMutations(),
                new NoopEvents(),
                config,
                new CountingSimDiagnostics());
        }

        void CreateBoundHost(bool registerRequiredSystems = true)
        {
            _hostObject = new GameObject("C1HostUnderTest");
            _host = _hostObject.AddComponent<SimulationHost>();
            _queue = new SimCommandQueue(8);
            _applier = new RecordingApplier();
            _actor = new RecordingActor(1UL, _applier);
            _diagnostics = new CountingSimDiagnostics();

            _host.Bind(
                new SimContextFactory(
                    TestLiveConfig(),
                    SimulationAuthority.Server,
                    SimulationExecutionMode.Live,
                    new DeterministicRngStreams(123UL),
                    new NoopWorld(),
                    new NoopLifecycle(),
                    new NoopMutations(),
                    new NoopEvents(),
                    _diagnostics),
                _queue,
                new FixedClock());

            if (!registerRequiredSystems) return;
            _host.Register(new SimCommandIngestSystem(10, _queue, _applier));
            _host.Register(new SimMovementSubstepSystem(
                1, SimStage.MovementSubstep1, new ActorSet(_actor)));
            _host.Register(new SimMovementSubstepSystem(
                2, SimStage.MovementSubstep2, new ActorSet(_actor)));
        }

        [TearDown]
        public void TearDown()
        {
            if (_hostObject != null) UnityEngine.Object.DestroyImmediate(_hostObject);
            _hostObject = null;
            _host = null;
        }

        [Test]
        public void LiveContextRequiresExplicitAuthorityCadenceCapabilitiesAndContentHash()
        {
            var zeroHashConfig = new SimulationConfig(
                SimulationProtocol.Version,
                SimulationProtocol.AuthoritativeTickRate,
                SimulationProtocol.MovementSubsteps,
                1UL,
                default,
                1);

            Assert.Throws<ArgumentException>(() => new SimContextFactory(
                zeroHashConfig,
                SimulationAuthority.Server,
                SimulationExecutionMode.Live,
                new DeterministicRngStreams(1),
                new NoopWorld(),
                new NoopLifecycle(),
                new NoopMutations(),
                new NoopEvents(),
                new CountingSimDiagnostics()));

            Assert.Throws<ArgumentOutOfRangeException>(() => new SimContextFactory(
                TestLiveConfig(),
                (SimulationAuthority)0,
                SimulationExecutionMode.Live,
                new DeterministicRngStreams(1),
                new NoopWorld(),
                new NoopLifecycle(),
                new NoopMutations(),
                new NoopEvents(),
                new CountingSimDiagnostics()));

            Assert.Throws<ArgumentNullException>(() => new SimContextFactory(
                TestLiveConfig(),
                SimulationAuthority.Server,
                SimulationExecutionMode.Live,
                new DeterministicRngStreams(1),
                null,
                new NoopLifecycle(),
                new NoopMutations(),
                new NoopEvents(),
                new CountingSimDiagnostics()));
        }

        [Test]
        public void C1UnavailableProductionCapabilitiesFailClosed()
        {
            Assert.Throws<InvalidOperationException>(() =>
                new C1UnavailableWorldQuery().Raycast(default, new SimQueryHit[1]));
            Assert.Throws<InvalidOperationException>(() =>
                new C1UnavailableEntityLifecycle().Apply(default));
            Assert.Throws<InvalidOperationException>(() =>
                new C1UnavailableMutationSink().ComponentMutated(
                    new EntityId(1), new ComponentTypeId(1)));
            Assert.Throws<InvalidOperationException>(() =>
                new C1UnavailableEventSink().Emit(default));
        }

        [Test]
        public void UnboundAndZeroSystemHostsAreRejected()
        {
            _hostObject = new GameObject("UnboundC1Host");
            _host = _hostObject.AddComponent<SimulationHost>();
            Assert.Throws<InvalidOperationException>(() => _host.Advance(0d));

            UnityEngine.Object.DestroyImmediate(_hostObject);
            _hostObject = null;
            _host = null;

            CreateBoundHost(registerRequiredSystems: false);
            Assert.Throws<InvalidOperationException>(() => _host.Advance(0d));
            Assert.That(_host.IsSealed, Is.False);
        }

        [Test]
        public void InvalidElapsedTimeIsRejected()
        {
            CreateBoundHost();
            Assert.Throws<ArgumentOutOfRangeException>(() => _host.Advance(-0.1d));
            Assert.Throws<ArgumentOutOfRangeException>(() => _host.Advance(double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _host.Advance(double.PositiveInfinity));
            Assert.That(_host.CompletedTickCount, Is.Zero);
        }

        [Test]
        public void OnePipelinePassRunsAcceptanceThenExactlyTwoMovementSubsteps()
        {
            CreateBoundHost();
            var oncePerTick = new CountingSystem(50, SimStage.BuildSnapshots);
            _host.Register(oncePerTick);
            _queue.TryEnqueue(new SimPlayerCommand(
                new EntityId(1), 0, 1, 0.5f, 0f, 0f, 0f, false, false, false,
                false, false, false, false, 0));

            int ran = _host.Advance(SimulationHost.TickSeconds * 4d);

            Assert.That(ran, Is.EqualTo(4));
            Assert.That(oncePerTick.TickCount, Is.EqualTo(4));
            Assert.That(_actor.BeginCount, Is.EqualTo(4));
            Assert.That(_actor.SubstepCount, Is.EqualTo(8));
            Assert.That(_actor.EndCount, Is.EqualTo(4));
            Assert.That(_actor.AcceptanceObservedBeforeBegin, Is.True);
            Assert.That(_host.CompletedTickCount, Is.EqualTo(4));
            Assert.That(_host.CurrentTick.Value, Is.EqualTo(4));
            Assert.That(_host.IsSealed, Is.True);
            Assert.Throws<InvalidOperationException>(() =>
                _host.Register(new CountingSystem(51, SimStage.BuildSnapshots)));
        }

        [Test]
        public void CatchUpDebtIsReportedAndNeverDiscarded()
        {
            CreateBoundHost();
            _host.MaxCatchUpTicks = 2;

            Assert.That(
                _host.Advance(SimulationHost.TickSeconds * 7d),
                Is.EqualTo(2));
            Assert.That(_host.PendingSeconds, Is.GreaterThanOrEqualTo(
                SimulationHost.TickSeconds * 4.9d));
            Assert.That(
                _diagnostics.Total(SimMetrics.TickOverrunBacklogTicks),
                Is.GreaterThan(0));

            while (_host.PendingSeconds + 1e-12d >= SimulationHost.TickSeconds)
                _host.Advance(0d);

            Assert.That(_host.CompletedTickCount, Is.EqualTo(7));
            Assert.That(_actor.SubstepCount, Is.EqualTo(14));
        }

        [Test]
        public void PartialTickExceptionLatchesFatalWithoutRetryOrSkip()
        {
            CreateBoundHost();
            var failure = new ThrowingSystem();
            _host.Register(failure);

            Assert.Throws<InvalidOperationException>(() =>
                _host.Advance(SimulationHost.TickSeconds));
            Assert.That(_host.IsFatal, Is.True);
            Assert.That(_host.CompletedTickCount, Is.Zero);
            Assert.That(_host.CurrentTick.Value, Is.Zero);
            Assert.That(failure.Attempts, Is.EqualTo(1));
            int substepsAfterFailure = _actor.SubstepCount;

            Assert.Throws<InvalidOperationException>(() =>
                _host.Advance(SimulationHost.TickSeconds));
            Assert.That(failure.Attempts, Is.EqualTo(1));
            Assert.That(_actor.SubstepCount, Is.EqualTo(substepsAfterFailure));
            Assert.That(
                _diagnostics.Total(SimMetrics.FatalTickExceptions),
                Is.EqualTo(1));
        }

        [Test]
        public void QueueIsBoundedCanonicalAndOnlyDrainedByAcceptanceSystem()
        {
            var queue = new SimCommandQueue(2);
            var applier = new RecordingApplier();
            queue.TryEnqueue(new SimPlayerCommand(
                new EntityId(7), 0, 1, 0f, 0f, 0f, 0f, false, false, false,
                false, false, false, false, 0));
            queue.TryEnqueue(new SimPlayerCommand(
                new EntityId(3), 0, 1, 0f, 0f, 0f, 0f, false, false, false,
                false, false, false, false, 0));
            SimCommandEnqueueResult overflow = queue.TryEnqueue(new SimPlayerCommand(
                new EntityId(5), 0, 1, 0f, 0f, 0f, 0f, false, false, false,
                false, false, false, false, 0));

            Assert.That(overflow.Accepted, Is.True);
            Assert.That(overflow.DroppedOldest, Is.True);
            Assert.That(overflow.Code, Is.EqualTo(SimDiagnosticCode.CommandQueueOverflow));
            Assert.That(queue.Count, Is.EqualTo(2));
            Assert.That(queue.DroppedOldestCount, Is.EqualTo(1));

            var ingest = new SimCommandIngestSystem(10, queue, applier);
            Assert.Throws<InvalidOperationException>(() =>
                ingest.Tick(TestContext(SimStage.MovementSubstep1)));

            ingest.Tick(TestContext(SimStage.AcceptAndValidateCommands));
            Assert.That(applier.Applied.Select(c => c.Entity.Value),
                Is.EqualTo(new ulong[] { 3, 5 }));
            Assert.That(queue.Count, Is.Zero);
        }

        [Test]
        public void QueueResetRequiresTypedReasonAndReturnsDiscardCount()
        {
            var queue = new SimCommandQueue(2);
            queue.TryEnqueue(new SimPlayerCommand(
                new EntityId(1), 0, 1, 0f, 0f, 0f, 0f, false, false, false,
                false, false, false, false, 0));

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                queue.Reset((SimCommandQueueResetReason)0));
            SimCommandQueueResetResult reset =
                queue.Reset(SimCommandQueueResetReason.ReconnectBaseline);

            Assert.That(reset.Reason,
                Is.EqualTo(SimCommandQueueResetReason.ReconnectBaseline));
            Assert.That(reset.DiscardedCommandCount, Is.EqualTo(1));
            Assert.That(queue.Count, Is.Zero);
        }

        [Test]
        public void QueueAndHostFieldsCarryHonestExplicitClassifications()
        {
            AssertClassification<SimCommandQueue>("_ring", SimFieldClass.SimState);
            AssertClassification<SimCommandQueue>("_drainScratch", SimFieldClass.TickScratch);
            AssertClassification<SimCommandQueue>("_droppedOldest", SimFieldClass.Presentation);
            AssertClassification<SimulationHost>("_accumulator", SimFieldClass.SimState);
            AssertClassification<SimulationHost>("_tick", SimFieldClass.SimState);
            AssertClassification<SimulationHost>("_fatalException", SimFieldClass.Presentation);

            foreach (FieldInfo field in typeof(SimPlayerCommand).GetFields(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                Assert.That(
                    field.GetCustomAttribute<SimFieldAttribute>(),
                    Is.Not.Null,
                    "SimPlayerCommand." + field.Name + " is unclassified");
        }

        [Test]
        public void SimulationUnityAssemblyDependencyPointsOnlyInward()
        {
            string[] references = typeof(SimulationHost).Assembly
                .GetReferencedAssemblies()
                .Select(a => a.Name)
                .ToArray();

            Assert.That(references, Has.Some.EqualTo("Tarsiege.Simulation"));
            Assert.That(references, Has.None.EqualTo("Tarsiege.Runtime"));
            Assert.That(references, Has.None.EqualTo("Tarsiege.Networking"));
            Assert.That(references, Has.None.EqualTo("Unity.Netcode.Runtime"));
            Assert.That(references, Has.None.EqualTo("Unity.Cinemachine"));
            Assert.That(references, Has.None.EqualTo("Unity.InputSystem"));
        }

        static void AssertClassification<T>(string fieldName, SimFieldClass expected)
        {
            FieldInfo field = typeof(T).GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null);
            SimFieldAttribute attribute = field.GetCustomAttribute<SimFieldAttribute>();
            Assert.That(attribute, Is.Not.Null, typeof(T).Name + "." + fieldName);
            Assert.That(attribute.Classification, Is.EqualTo(expected));
        }


[Test]
        public void ActorDeactivatedDuringSubstepStillCompletesItsOpenTickBracket()
        {
            CreateBoundHost();
            _actor.DeactivateOnFirstSubstep = true;

            Assert.That(_host.Advance(SimulationHost.TickSeconds), Is.EqualTo(1));
            Assert.That(_actor.BeginCount, Is.EqualTo(1));
            Assert.That(_actor.SubstepCount, Is.EqualTo(2));
            Assert.That(_actor.EndCount, Is.EqualTo(1));
            Assert.That(_actor.IsTickOpen, Is.False);

            _host.Advance(SimulationHost.TickSeconds);
            Assert.That(_actor.SubstepCount, Is.EqualTo(2),
                "an actor inactive at the next tick boundary was advanced again");
        }
}
}
