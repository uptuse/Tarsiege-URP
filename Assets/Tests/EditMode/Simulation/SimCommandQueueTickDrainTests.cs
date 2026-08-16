using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-1 CONDITION C1 — the tick-keyed drain.
    ///
    /// <para>WHAT THIS FIXTURE EXISTS TO PIN, stated as the two failures it stands between:</para>
    /// <list type="bullet">
    /// <item><b>The landed collapse.</b> The pre-D-1 drain reduced every queued command for an
    /// entity to the LAST ONE in arrival order, counted the discarded ones as applied, and
    /// reported no code at all. A command that vanishes with no diagnostic is the one outcome
    /// §C13 exists to make impossible.</item>
    /// <item><b>Batch replay.</b> The obvious repair — apply all four redundant copies in tick
    /// order — steps the same tick's input four times. §C2's redundancy exists so a LOST packet
    /// is recovered, not so a DELIVERED one counts four times.</item>
    /// </list>
    /// </summary>
    public sealed class SimCommandQueueTickDrainTests
    {
        sealed class RecordingApplier : ISimCommandApplier
        {
            public readonly List<SimPlayerCommand> Applied = new List<SimPlayerCommand>();
            public readonly List<uint> Opened = new List<uint>();
            public readonly List<uint> Closed = new List<uint>();

            public void BeginApplyTick(uint tick) => Opened.Add(tick);
            public void EndApplyTick(uint tick) => Closed.Add(tick);
            public void ApplyCommand(in SimPlayerCommand command) => Applied.Add(command);
        }

        sealed class RecordingReport : ISimCommandDrainReport
        {
            public readonly List<(ulong Entity, ushort Sequence, uint Tick, SimDiagnosticCode Code)>
                Records = new List<(ulong, ushort, uint, SimDiagnosticCode)>();

            public void ReportDrain(EntityId entity, ushort sequence, uint tick, SimDiagnosticCode code)
                => Records.Add((entity.Value, sequence, tick, code));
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

        sealed class NoopDiagnostics : ISimDiagnostics
        {
            public void Counter(ushort metricId, long delta) { }
            public void Trace(ushort traceId, EntityId entity, long value) { }
        }

        static SimulationConfig Config() =>
            new SimulationConfig(
                SimulationProtocol.Version,
                SimulationProtocol.AuthoritativeTickRate,
                SimulationProtocol.MovementSubsteps,
                7UL,
                default,
                1);

        static SimContext Acceptance(ulong tick)
        {
            SimulationConfig config = Config();
            return new SimContext(
                new SimTime(new SimTick(tick), config.TickRate, config.MovementSubsteps),
                SimStage.AcceptAndValidateCommands,
                SimulationAuthority.Server,
                SimulationExecutionMode.Live,
                new DeterministicRngStreams(config.MatchSeed),
                new NoopWorld(), new NoopLifecycle(), new NoopMutations(), new NoopEvents(),
                config, new NoopDiagnostics());
        }

        static SimPlayerCommand Cmd(ulong entity, uint tick, ushort sequence, bool fire = false) =>
            new SimPlayerCommand(new EntityId(entity), tick, sequence,
                                 0f, 0f, 0f, 0f, false, false, fire,
                                 false, false, false, false, 0);

        [Test]
        public void AtMostOneCommandPerEntityIsAppliedPerDrain()
        {
            var queue = new SimCommandQueue(16);
            var applier = new RecordingApplier();
            var report = new RecordingReport();
            queue.DrainReport = report;

            // A four-copy §C2 redundancy burst, all due at tick 10.
            queue.TryEnqueue(Cmd(1, 7, 7));
            queue.TryEnqueue(Cmd(1, 8, 8));
            queue.TryEnqueue(Cmd(1, 9, 9));
            queue.TryEnqueue(Cmd(1, 10, 10));

            new SimCommandIngestSystem(1, queue, applier).Tick(Acceptance(10));

            Assert.That(applier.Applied.Count, Is.EqualTo(1),
                "four redundant copies must produce ONE application, not four — batch replay " +
                "would step the same tick's input four times");
            Assert.That(applier.Applied[0].Tick, Is.EqualTo(10u),
                "the newest DUE command is the one that is applied");
        }

        [Test]
        public void EveryDiscardedCommandIsReportedWithACode()
        {
            var queue = new SimCommandQueue(16);
            var applier = new RecordingApplier();
            var report = new RecordingReport();
            queue.DrainReport = report;

            queue.TryEnqueue(Cmd(1, 7, 7));
            queue.TryEnqueue(Cmd(1, 8, 8));
            queue.TryEnqueue(Cmd(1, 9, 9));
            queue.TryEnqueue(Cmd(1, 10, 10));

            new SimCommandIngestSystem(1, queue, applier).Tick(Acceptance(10));

            Assert.That(report.Records.Count, Is.EqualTo(3),
                "the three superseded copies must each be named — the landed drain discarded " +
                "them silently and counted them as applied");
            foreach (var record in report.Records)
                Assert.That(record.Code, Is.EqualTo(SimDiagnosticCode.CommandStale));
            Assert.That(queue.SupersededStaleCount, Is.EqualTo(3));
        }

        [Test]
        public void AFutureTickCommandStaysQueuedRatherThanBeingAppliedEarlyOrDropped()
        {
            var queue = new SimCommandQueue(16);
            var applier = new RecordingApplier();

            queue.TryEnqueue(Cmd(1, 10, 10));
            queue.TryEnqueue(Cmd(1, 12, 12));   // two ticks ahead

            var ingest = new SimCommandIngestSystem(1, queue, applier);
            ingest.Tick(Acceptance(10));

            Assert.That(applier.Applied.Count, Is.EqualTo(1));
            Assert.That(applier.Applied[0].Tick, Is.EqualTo(10u));
            Assert.That(queue.Count, Is.EqualTo(1), "the future command must still be queued");

            ingest.Tick(Acceptance(11));
            Assert.That(applier.Applied.Count, Is.EqualTo(1), "and must not be applied early");
            Assert.That(queue.Count, Is.EqualTo(1));

            ingest.Tick(Acceptance(12));
            Assert.That(applier.Applied.Count, Is.EqualTo(2));
            Assert.That(applier.Applied[1].Tick, Is.EqualTo(12u));
            Assert.That(queue.Count, Is.Zero);
        }

        [Test]
        public void SameTickDuplicatesAreKeepLastBySequenceAndCoded()
        {
            var queue = new SimCommandQueue(16);
            var applier = new RecordingApplier();
            var report = new RecordingReport();
            queue.DrainReport = report;

            queue.TryEnqueue(Cmd(1, 10, 40));
            queue.TryEnqueue(Cmd(1, 10, 41));

            new SimCommandIngestSystem(1, queue, applier).Tick(Acceptance(10));

            Assert.That(applier.Applied.Count, Is.EqualTo(1));
            Assert.That(applier.Applied[0].Sequence, Is.EqualTo((ushort)41), "keep-last by sequence");
            Assert.That(queue.SameTickDuplicateCount, Is.EqualTo(1));
            Assert.That(report.Records.Count, Is.EqualTo(1));
            Assert.That(report.Records[0].Code, Is.EqualTo(SimDiagnosticCode.CommandDuplicate));
            Assert.That(report.Records[0].Sequence, Is.EqualTo((ushort)40));
        }

        [Test]
        public void MultipleEntitiesEachGetExactlyOneApplicationInEntityOrder()
        {
            var queue = new SimCommandQueue(16);
            var applier = new RecordingApplier();

            queue.TryEnqueue(Cmd(9, 10, 1));
            queue.TryEnqueue(Cmd(3, 10, 1));
            queue.TryEnqueue(Cmd(9, 10, 2));
            queue.TryEnqueue(Cmd(5, 10, 1));

            new SimCommandIngestSystem(1, queue, applier).Tick(Acceptance(10));

            Assert.That(applier.Applied.Count, Is.EqualTo(3));
            Assert.That(applier.Applied[0].Entity.Value, Is.EqualTo(3UL));
            Assert.That(applier.Applied[1].Entity.Value, Is.EqualTo(5UL));
            Assert.That(applier.Applied[2].Entity.Value, Is.EqualTo(9UL),
                "application order is by entity id — arrival order is a transport artifact");
        }

        [Test]
        public void AFireTapInsideABurstIsAppliedExactlyOnce()
        {
            // C1's user-visible proof, in EditMode form: a single tap surrounded by held-off
            // commands survives, and survives ONCE. Under the landed collapse it survived only
            // if it happened to be the last copy; under batch replay it would fire up to four
            // times. The two-process half proves the same claim end to end.
            var queue = new SimCommandQueue(16);
            var applier = new RecordingApplier();
            var ingest = new SimCommandIngestSystem(1, queue, applier);

            queue.TryEnqueue(Cmd(1, 10, 10, fire: false));
            queue.TryEnqueue(Cmd(1, 11, 11, fire: true));
            queue.TryEnqueue(Cmd(1, 12, 12, fire: false));

            ingest.Tick(Acceptance(10));
            ingest.Tick(Acceptance(11));
            ingest.Tick(Acceptance(12));

            int fireLevels = 0;
            foreach (SimPlayerCommand applied in applier.Applied) if (applied.FireHeld) fireLevels++;
            Assert.That(applier.Applied.Count, Is.EqualTo(3));
            Assert.That(fireLevels, Is.EqualTo(1),
                "exactly one applied command carries the fire LEVEL — the consumer derives the " +
                "edge from consecutive applications, so one level means one trigger");

            // And the edge derivation over the applied sequence yields exactly one press.
            int pressedEdges = 0;
            CommandButton previous = CommandButton.None;
            foreach (SimPlayerCommand applied in applier.Applied)
            {
                if (ButtonEdges.Pressed(applied.Buttons, previous) != CommandButton.None)
                    pressedEdges++;
                previous = applied.Buttons;
            }
            Assert.That(pressedEdges, Is.EqualTo(1),
                "the server DERIVES the edge from consecutive commands and synthesizes none");
        }

        [Test]
        public void EnqueueRefusesTheReservedEntityWithASenderMismatchCode()
        {
            // `new EntityId(0)` throws by design, so the reserved id can only arrive as a
            // DEFAULT-CONSTRUCTED struct — which is exactly how a decoded-but-unrouted command
            // would reach the queue. That is the case this guard is for.
            var queue = new SimCommandQueue(4);
            SimCommandEnqueueResult result = queue.TryEnqueue(
                new SimPlayerCommand(default, 1, 1, 0f, 0f, 0f, 0f,
                                     false, false, false,
                                     false, false, false, false, 0));
            Assert.That(result.Accepted, Is.False);
            Assert.That(result.Code, Is.EqualTo(SimDiagnosticCode.CommandSenderMismatch),
                "an entity id of 0 is a command claiming an owner that cannot be its sender");
        }
    }
}
