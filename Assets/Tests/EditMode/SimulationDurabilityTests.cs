using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Simulation
{
    public sealed class SimulationDurabilityTests
    {
        [Test]
        public void SimulationAssembly_HasNoUnityEngineDependency()
        {
            string[] references = typeof(SimTick).Assembly.GetReferencedAssemblies()
                .Select(assembly => assembly.Name)
                .ToArray();

            Assert.That(references, Has.None.StartsWith("UnityEngine"));
            Assert.That(references, Has.None.EqualTo("Tarsiege.Runtime"));
            Assert.That(references, Has.None.EqualTo("Tarsiege.Networking"));
        }

        [Test]
        public void Pipeline_UsesDeclaredStableOrder_AndRejectsDuplicates()
        {
            var calls = new List<uint>();
            var pipeline = new SimPipeline();
            pipeline.Register(new RecordingSystem(30, SimStage.WeaponsAndActions, 0, calls));
            pipeline.Register(new RecordingSystem(20, SimStage.MovementSubstep1, 5, calls));
            pipeline.Register(new RecordingSystem(10, SimStage.MovementSubstep1, -2, calls));

            Assert.Throws<InvalidOperationException>(() =>
                pipeline.Register(new RecordingSystem(20, SimStage.ObjectivesAndWorldRules, 0, calls)));

            pipeline.Seal();
            pipeline.Tick(CreateContext());

            Assert.That(calls, Is.EqualTo(new uint[] { 10, 20, 30 }));
            Assert.Throws<InvalidOperationException>(() =>
                pipeline.Register(new RecordingSystem(40, SimStage.BuildSnapshots, 0, calls)));
        }

        [Test]
        public void RngStreams_CaptureRestore_ReplaysExactly()
        {
            var streams = new DeterministicRngStreams(1234UL);
            var entity = new EntityId(17);

            streams.NextUInt(RngStream.WeaponSpread, entity, 9);
            RngState captured = streams.Capture(RngStream.WeaponSpread, entity, 9);
            uint expected = streams.NextUInt(RngStream.WeaponSpread, entity, 9);

            streams.Restore(RngStream.WeaponSpread, entity, 9, captured);
            Assert.That(streams.NextUInt(RngStream.WeaponSpread, entity, 9), Is.EqualTo(expected));
        }

        [Test]
        public void ComposedAdapter_CaptureMutateRestore_ReturnsExactHash()
        {
            var first = new FakeAdapter(1, 42);
            var second = new FakeAdapter(2, -7);
            var registry = new ComposedStateAdapterRegistry();
            registry.Register(second);
            registry.Register(first);
            registry.Seal();

            ulong before = registry.ExactStateHash();
            byte[][] captured = registry.CaptureAll();
            first.Value = 900;
            second.Value = 901;
            Assert.That(registry.ExactStateHash(), Is.Not.EqualTo(before));

            registry.RestoreAll(captured);
            Assert.That(registry.ExactStateHash(), Is.EqualTo(before));
            Assert.That(registry.ValidateAll().IsValid, Is.True);
        }

        [Test]
        public void StateAdapterRegistry_RejectsDuplicateComponentIds()
        {
            var registry = new ComposedStateAdapterRegistry();
            registry.Register(new FakeAdapter(5, 1));

            Assert.Throws<InvalidOperationException>(() =>
                registry.Register(new FakeAdapter(5, 2)));
        }

        [Test]
        public void ContentManifest_IsOrderIndependent_AndContentSensitive()
        {
            SimulationContentEntry a = Entry(100, 1, 1, 2, 3);
            SimulationContentEntry b = Entry(200, 1, 4, 5, 6);

            var left = new SimulationContentManifestBuilder();
            left.Add(a);
            left.Add(b);

            var right = new SimulationContentManifestBuilder();
            right.Add(b);
            right.Add(a);

            Assert.That(left.Build().Hash, Is.EqualTo(right.Build().Hash));

            var changed = new SimulationContentManifestBuilder();
            changed.Add(a);
            changed.Add(Entry(200, 1, 4, 5, 7));
            Assert.That(changed.Build().Hash, Is.Not.EqualTo(left.Build().Hash));
        }

        [Test]
        public void Registries_RejectDuplicateOrIncompleteProtocolDeclarations()
        {
            var manifest = new SimulationContentManifestBuilder();
            manifest.Add(Entry(10, 1, 1));
            Assert.Throws<InvalidOperationException>(() => manifest.Add(Entry(10, 1, 2)));

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ProtocolMessageDescriptor(
                    1, 1, 0, NetworkDeliveryPolicy.Reliable, 99));

            var messages = new ProtocolMessageRegistry();
            var descriptor = new ProtocolMessageDescriptor(
                7, 1, 128, NetworkDeliveryPolicy.UnreliableSequenced, 0x1234UL);
            messages.Register(descriptor);
            Assert.Throws<InvalidOperationException>(() => messages.Register(descriptor));
            Assert.That(messages.GoldenSchemaDigest(), Is.Not.Zero);
        }

        [Test]
        public void MutableSimulationFields_DeclareClassification()
        {
            var fields = typeof(DeterministicRngStreams).GetFields(
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Public);

            foreach (var field in fields.Where(field => !field.IsLiteral))
                Assert.That(
                    field.GetCustomAttributes(typeof(SimFieldAttribute), true),
                    Is.Not.Empty,
                    $"{field.Name} has no §C6 field classification.");
        }

        [Test]
        public void StableIdentifiers_ReserveZero()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new EntityId(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new StableContentId(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new StableColliderId(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ComponentTypeId(0));
        }

        static SimulationContentEntry Entry(uint id, ushort schema, params byte[] bytes) =>
            new SimulationContentEntry(
                new StableContentId(id),
                SimulationContentKind.Weapon,
                schema,
                bytes);

        static SimContext CreateContext()
        {
            var config = new SimulationConfig(
                SimulationProtocol.Version,
                SimulationProtocol.AuthoritativeTickRate,
                SimulationProtocol.MovementSubsteps,
                1,
                default,
                1);
            return new SimContext(
                new SimTime(new SimTick(1), config.TickRate, config.MovementSubsteps),
                SimStage.AcceptAndValidateCommands,
                SimulationAuthority.Server,
                SimulationExecutionMode.Live,
                new DeterministicRngStreams(config.MatchSeed),
                new NoopWorld(),
                new NoopLifecycle(),
                new NoopMutations(),
                new NoopEvents(),
                config,
                new NoopDiagnostics());
        }

        sealed class RecordingSystem : ISimSystem
        {
            readonly List<uint> _calls;
            public uint StableSystemId { get; }
            public SimStage Stage { get; }
            public short OrderWithinStage { get; }

            public RecordingSystem(uint id, SimStage stage, short order, List<uint> calls)
            {
                StableSystemId = id;
                Stage = stage;
                OrderWithinStage = order;
                _calls = calls;
            }

            public void Tick(in SimContext context)
            {
                Assert.That(context.Stage, Is.EqualTo(Stage));
                _calls.Add(StableSystemId);
            }
        }

        sealed class FakeAdapter : IComponentStateAdapter
        {
            [SimField(SimFieldClass.SimState)]
            int _value;

            [SimField(SimFieldClass.SimConfig)]
            readonly ComponentTypeId _componentType;

            public int Value { get => _value; set => _value = value; }
            public ComponentTypeId ComponentType => _componentType;
            public ushort SchemaVersion => 1;

            public FakeAdapter(uint componentType, int value)
            {
                _componentType = new ComponentTypeId(componentType);
                _value = value;
            }

            public byte[] Capture() =>
                new[]
                {
                    (byte)_value,
                    (byte)(_value >> 8),
                    (byte)(_value >> 16),
                    (byte)(_value >> 24)
                };

            public void Restore(ReadOnlySpan<byte> state)
            {
                if (state.Length != 4) throw new ArgumentException("Expected four bytes.", nameof(state));
                _value = state[0] |
                         state[1] << 8 |
                         state[2] << 16 |
                         state[3] << 24;
            }

            public void AppendExactState(ref StateHashBuilder builder) =>
                builder.AppendInt32(_value);

            public void AppendDiagnosticState(ref StateHashBuilder builder) =>
                builder.AppendInt32(_value);

            public StateValidationResult Validate() => StateValidationResult.Valid;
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
                new EntityLifecycleResult(true, false, request.Entity, string.Empty);
        }

        sealed class NoopMutations : ISimMutationSink
        {
            public void ComponentMutated(EntityId entity, ComponentTypeId component) { }
        }

        sealed class NoopEvents : ISimEventSink
        {
            public void Emit(in SimulationEvent simulationEvent) { }
        }

        sealed class NoopDiagnostics : ISimDiagnostics
        {
            public void Counter(ushort metricId, long delta) { }
            public void Trace(ushort traceId, EntityId entity, long value) { }
        }
    

[Test]
        public void MovementStateCodec_RoundTripsCanonicalBytes()
        {
            var state = new PlayerMovementState
            {
                Position = new SimVec3(1.25f, -2.5f, 3.75f),
                PreviousPosition = new SimVec3(1f, 2f, 3f),
                Velocity = new SimVec3(4f, 5f, 6f),
                Acceleration = new SimVec3(-1f, -2f, -3f),
                SimulationTick = 123456789,
                DiveRamp = 0.5f,
                GroundExemptTimer = 0.125f,
                SkiExitTimer = 0.25f,
                ReattachTimer = 0.375f,
                LastLandingQuality = 0.75f,
                WasGrounded = true,
                Skiing = true,
                Diving = true
            };

            byte[] encoded = PlayerMovementStateCodec.Serialize(state);
            PlayerMovementState decoded = PlayerMovementStateCodec.Deserialize(encoded);

            Assert.That(encoded.Length, Is.EqualTo(PlayerMovementStateCodec.ByteSize));
            Assert.That(decoded.Validate().IsValid, Is.True);
            var expected = new StateHashBuilder();
            var actual = new StateHashBuilder();
            state.AppendExact(ref expected);
            decoded.AppendExact(ref actual);
            Assert.That(actual.Value, Is.EqualTo(expected.Value));
        }
}
}
