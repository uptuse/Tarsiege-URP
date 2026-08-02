using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Lifecycle
{
    /// <summary>
    /// C4 checkpoint item 3: the session capability bundle. These tests prove the
    /// bundle's constructive guarantee — one log behind both the router and the commit
    /// adapter, one backend behind both the lifecycle service and the predicted
    /// registry — and that every validation seam it composes still fails closed
    /// through it.
    /// </summary>
    [TestFixture]
    public sealed class C4SessionCapabilitiesTests
    {
        static ICommittedEventHandler[] RequiredHandlers(
            FakeCommitHandler destroyed = null) => new ICommittedEventHandler[]
        {
            new FakeCommitHandler(SimulationEventType.DamageDealt),
            destroyed ?? new FakeCommitHandler(SimulationEventType.ObjectDestroyed),
            new FakeCommitHandler(SimulationEventType.EntityDespawned),
            new FakeCommitHandler(SimulationEventType.ScoreAwarded),
            new FakeCommitHandler(SimulationEventType.ObjectiveStateChanged)
        };

        static SimulationSessionCapabilities Bundle(
            IEntityLifecycleBackend backend = null,
            ICommittedEventHandler[] handlers = null,
            ILocalCueSink cueSink = null,
            ulong baseline = 0UL)
        {
            return new SimulationSessionCapabilities(
                SimulationAuthority.Server,
                backend ?? new FakeLifecycleBackend(),
                new EntityLifecycleServiceConfig(8, 4, 8),
                new PredictedArtifactRegistryConfig(8, 3),
                handlers ?? RequiredHandlers(),
                cueSink ?? new FakeCueSink(),
                new SimTick(baseline));
        }

        static SimulationConfig LiveConfig()
        {
            var builder = new SimulationContentManifestBuilder();
            builder.Add(new SimulationContentEntry(
                new StableContentId(900101),
                SimulationContentKind.MovementTuning,
                1,
                new byte[] { 4, 4, 1, 1 }));
            return new SimulationConfig(
                SimulationProtocol.Version,
                SimulationProtocol.AuthoritativeTickRate,
                SimulationProtocol.MovementSubsteps,
                321UL,
                builder.Build().Hash,
                1);
        }

        static SimContext Context(
            SimTick tick,
            SimulationSessionCapabilities capabilities,
            SimulationExecutionMode mode = SimulationExecutionMode.Live)
        {
            SimulationConfig config = LiveConfig();
            return new SimContext(
                new SimTime(tick, config.TickRate, config.MovementSubsteps),
                SimStage.CommitConfirmedEffects,
                SimulationAuthority.Server,
                mode,
                new DeterministicRngStreams(config.MatchSeed),
                new C1UnavailableWorldQuery(),
                capabilities.Lifecycle,
                new C1UnavailableMutationSink(),
                capabilities.Router,
                config,
                new CountingSimDiagnostics());
        }

        [Test]
        public void NullSeamsFailClosedAtConstruction()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new SimulationSessionCapabilities(
                    SimulationAuthority.Server,
                    null,
                    new EntityLifecycleServiceConfig(8, 4, 8),
                    new PredictedArtifactRegistryConfig(8, 3),
                    RequiredHandlers(),
                    new FakeCueSink(),
                    new SimTick(0)));
            Assert.Throws<ArgumentNullException>(() =>
                new SimulationSessionCapabilities(
                    SimulationAuthority.Server,
                    new FakeLifecycleBackend(),
                    new EntityLifecycleServiceConfig(8, 4, 8),
                    new PredictedArtifactRegistryConfig(8, 3),
                    null,
                    new FakeCueSink(),
                    new SimTick(0)));
            Assert.Throws<ArgumentNullException>(() =>
                new SimulationSessionCapabilities(
                    SimulationAuthority.Server,
                    new FakeLifecycleBackend(),
                    new EntityLifecycleServiceConfig(8, 4, 8),
                    new PredictedArtifactRegistryConfig(8, 3),
                    RequiredHandlers(),
                    null,
                    new SimTick(0)));
        }

        [Test]
        public void MissingRequiredHandlerFailsClosedThroughTheBundle()
        {
            var incomplete = new ICommittedEventHandler[]
            {
                new FakeCommitHandler(SimulationEventType.DamageDealt),
                new FakeCommitHandler(SimulationEventType.ObjectDestroyed),
                new FakeCommitHandler(SimulationEventType.EntityDespawned),
                new FakeCommitHandler(SimulationEventType.ScoreAwarded)
            };

            Assert.Throws<InvalidOperationException>(() => Bundle(handlers: incomplete));
        }

        [Test]
        public void LifecycleIsInitializedToTheBaselineAtConstruction()
        {
            SimulationSessionCapabilities capabilities = Bundle(baseline: 5UL);

            EntityLifecycleResult applied = capabilities.Lifecycle.Apply(
                new EntityLifecycleRequest(
                    EntityLifecycleKind.Spawn,
                    new EntityId(10UL),
                    null,
                    new StableContentId(9U),
                    new SimTick(5UL),
                    1UL));

            Assert.That(applied.Applied, Is.True, applied.RejectionCode);
            Assert.That(capabilities.Frontier.LastAcknowledgedTick, Is.EqualTo(new SimTick(5UL)));
        }

        [Test]
        public void OneLogFeedsBothTheRouterAndTheCommitAdapter()
        {
            var destroyed = new FakeCommitHandler(SimulationEventType.ObjectDestroyed);
            SimulationSessionCapabilities capabilities = Bundle(
                handlers: RequiredHandlers(destroyed));
            SimContext context = Context(new SimTick(40UL), capabilities);

            capabilities.Router.BeginTick(context);
            var action = new ActionStreamId(SimulationEventStream.ServerAuthoritative, 7UL);
            Assert.That(
                capabilities.Router.TryAllocateKey(
                    new EntityId(2UL), action, out SimulationEventKey key, out string code),
                Is.True,
                code);

            capabilities.Router.Emit(new SimulationEvent(
                key,
                SimulationEventType.ObjectDestroyed,
                SimulationEffectLayer.CommittedEffect,
                new byte[] { 1 }));
            Assert.That(capabilities.Log.PendingCount, Is.EqualTo(1));

            capabilities.CommitSystem.Tick(context);

            Assert.That(destroyed.AppliedCount, Is.EqualTo(1));
            Assert.That(capabilities.Log.PendingCount, Is.Zero);
        }

        [Test]
        public void HostTicksSixSystemsAndPlaysTheCueBeforeTheCommitUnderTheBundle()
        {
            var order = new List<string>();
            var destroyed = new OrderRecordingHandler(
                SimulationEventType.ObjectDestroyed, order);
            var cueSink = new OrderRecordingCueSink(order);
            SimulationSessionCapabilities capabilities = Bundle(
                handlers: new ICommittedEventHandler[]
                {
                    new FakeCommitHandler(SimulationEventType.DamageDealt),
                    destroyed,
                    new FakeCommitHandler(SimulationEventType.EntityDespawned),
                    new FakeCommitHandler(SimulationEventType.ScoreAwarded),
                    new FakeCommitHandler(SimulationEventType.ObjectiveStateChanged)
                },
                cueSink: cueSink);

            var hostObject = new GameObject("C4BundleHostUnderTest");
            try
            {
                SimulationHost host = hostObject.AddComponent<SimulationHost>();
                host.AdvanceInUpdate = false;
                var commands = new SimCommandQueue(8);

                host.Bind(
                    new SimContextFactory(
                        LiveConfig(),
                        SimulationAuthority.Server,
                        SimulationExecutionMode.Live,
                        new DeterministicRngStreams(321UL),
                        new C1UnavailableWorldQuery(),
                        capabilities.Lifecycle,
                        new C1UnavailableMutationSink(),
                        capabilities.Router,
                        new CountingSimDiagnostics()),
                    commands,
                    new ZeroClock());

                host.Register(new SimCommandIngestSystem(
                    10, commands, new PlayerAvatarCommandApplier()));
                host.Register(new SimMovementSubstepSystem(
                    1, SimStage.MovementSubstep1, new PlayerMotorActorSet()));
                host.Register(new SimMovementSubstepSystem(
                    2, SimStage.MovementSubstep2, new PlayerMotorActorSet()));
                host.Register(new CommittedEmitterSystem());
                host.Register(capabilities.CuePump);
                host.Register(capabilities.CommitSystem);

                int ran = host.Advance(SimulationHost.TickSeconds);

                Assert.That(ran, Is.EqualTo(1));
                Assert.That(host.SystemCount, Is.EqualTo(6));
                Assert.That(host.IsFatal, Is.False);
                Assert.That(
                    destroyed.AppliedCount,
                    Is.EqualTo(1),
                    "the event emitted inside the tick must commit through the same log " +
                    "the bundle handed the commit adapter");
                Assert.That(
                    order,
                    Is.EqualTo(new[] { "cue", "commit" }),
                    "the bundle's pump drains the tick's speculative cue strictly " +
                    "before its committed effects translate");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(hostObject);
            }
        }

        [Test]
        public void BootstrapEventOverloadRejectsANullBundle()
        {
            var compositionObject = new GameObject("C4BundleBootstrapUnderTest");
            try
            {
                SimulationHostBootstrap bootstrap =
                    compositionObject.AddComponent<SimulationHostBootstrap>();
                var manifest = new SimulationContentManifestBuilder().Build();

                Assert.Throws<ArgumentNullException>(() => bootstrap.BindSession(
                    manifest,
                    1UL,
                    SimulationAuthority.Server,
                    SimulationExecutionMode.Live,
                    null));
                Assert.That(bootstrap.IsSessionBound, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(compositionObject);
            }
        }

        sealed class ZeroClock : ISimFrameClock
        {
            public double ElapsedSeconds => 0d;
        }

        /// <summary>
        /// Emits one speculative cue and one committed ObjectDestroyed per tick through
        /// the context sink, so one host tick exercises both drain paths.
        /// </summary>
        sealed class CommittedEmitterSystem : ISimSystem
        {
            public uint StableSystemId => 900U;
            public SimStage Stage => SimStage.WeaponsAndActions;
            public short OrderWithinStage => 0;

            public void Tick(in SimContext context)
            {
                if (!(context.Events is SimulationEventRouter router))
                    throw new InvalidOperationException(
                        "The bundle composition installs the router as the event sink.");

                var action = new ActionStreamId(
                    SimulationEventStream.ServerAuthoritative, 11UL);
                if (!router.TryAllocateKey(
                        new EntityId(3UL), action, out SimulationEventKey cueKey, out string cueCode))
                    throw new InvalidOperationException(cueCode);
                router.Emit(new SimulationEvent(
                    cueKey,
                    SimulationEventType.DamageDealt,
                    SimulationEffectLayer.SpeculativeLocalCue,
                    new byte[] { 1 }));

                if (!router.TryAllocateKey(
                        new EntityId(3UL), action, out SimulationEventKey key, out string code))
                    throw new InvalidOperationException(code);
                router.Emit(new SimulationEvent(
                    key,
                    SimulationEventType.ObjectDestroyed,
                    SimulationEffectLayer.CommittedEffect,
                    new byte[] { 2 }));
            }
        }

        sealed class OrderRecordingHandler : ICommittedEventHandler
        {
            readonly List<string> _order;

            public OrderRecordingHandler(ushort eventType, List<string> order)
            {
                EventType = eventType;
                _order = order;
            }

            public ushort EventType { get; }
            public bool IsReady => true;
            public int AppliedCount { get; private set; }

            public bool TryApply(
                in SimulationEvent simulationEvent,
                out string rejectionCode)
            {
                AppliedCount++;
                _order.Add("commit");
                rejectionCode = string.Empty;
                return true;
            }
        }

        sealed class OrderRecordingCueSink : ILocalCueSink
        {
            readonly List<string> _order;

            public OrderRecordingCueSink(List<string> order) => _order = order;

            public bool IsReady => true;

            public bool TryPlay(in SimulationEvent cue, out string rejectionCode)
            {
                _order.Add("cue");
                rejectionCode = string.Empty;
                return true;
            }
        }
    }
}
