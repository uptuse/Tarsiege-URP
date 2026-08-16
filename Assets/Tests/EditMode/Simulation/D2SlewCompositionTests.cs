using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-2 review condition C-D2-3 — THE SLEW ARTIFACTS, one test per direction.
    ///
    /// <para>A bounded slew changes the tick a command CLAIMS, so it necessarily interacts with
    /// the tick-keyed drain D-1 landed. Two artifacts exist and exactly two, one per direction,
    /// and each composes with a specific landed clause rather than needing new machinery:</para>
    /// <list type="bullet">
    /// <item><b>slew DOWN</b> re-stamps the next send onto the tick the previous one used, so two
    /// commands claim the SAME tick. Landed drain clause 4 absorbs it: keep-last by SEQUENCE,
    /// loser reported <see cref="SimDiagnosticCode.CommandDuplicate"/>.</item>
    /// <item><b>slew UP</b> skips a tick, so some tick receives nothing. §C16's missing-command
    /// policy fills it, and the fill synthesizes no pressed edge by arithmetic.</item>
    /// </list>
    ///
    /// <para>Both tests drive the PRODUCTION estimator, the PRODUCTION drain and the PRODUCTION
    /// resolver. Only the applier is a local recorder, because the shipping applier needs a
    /// <c>PlayerAvatar</c> and this claim is about the drain's bracket, not about avatars.</para>
    /// </summary>
    public sealed class D2SlewCompositionTests
    {
        sealed class BracketedApplier : ISimCommandApplier
        {
            readonly MissingCommandResolver _resolver;
            readonly EntityId _entity;
            bool _servedThisTick;

            public readonly List<SimPlayerCommand> Applied = new List<SimPlayerCommand>();
            public readonly List<SimPlayerCommand> Filled = new List<SimPlayerCommand>();
            public readonly List<MissingCommandPolicy> Arms = new List<MissingCommandPolicy>();

            public BracketedApplier(EntityId entity, MissingCommandResolver resolver)
            {
                _entity = entity;
                _resolver = resolver;
            }

            public void BeginApplyTick(uint tick) => _servedThisTick = false;

            public void ApplyCommand(in SimPlayerCommand command)
            {
                _servedThisTick = true;
                _resolver.Observe(command);
                Applied.Add(command);
            }

            public void EndApplyTick(uint tick)
            {
                if (_servedThisTick) return;
                Filled.Add(_resolver.ResolveMissing(
                    _entity, tick, out _, out MissingCommandPolicy arm));
                Arms.Add(arm);
            }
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
            public SimQueryResult Raycast(in SimRaycastQuery q, SimQueryHit[] r) => new SimQueryResult(0, false);
            public SimQueryResult SphereCast(in SimSphereCastQuery q, SimQueryHit[] r) => new SimQueryResult(0, false);
            public SimQueryResult OverlapSphere(in SimOverlapSphereQuery q, SimQueryHit[] r) => new SimQueryResult(0, false);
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

        static readonly EntityId Owner = new EntityId(1);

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

        static SimPlayerCommand Cmd(uint tick, ushort sequence, bool fire) =>
            new SimPlayerCommand(Owner, tick, sequence, 0f, 0f, 0f, 0f, false, false, fire,
                                 false, false, false, false, 1);

        /// <summary>
        /// The estimator really does emit the same tick twice when it slews down, and really does
        /// skip one when it slews up. Establishes that the two fixtures below are reproducing a
        /// consequence of the shipped type rather than a hypothetical.
        /// </summary>
        [Test]
        public void ASlewProducesExactlyOneRepeatedTickDownAndOneSkippedTickUp()
        {
            // DOWN: seeded at 1001; the next observation targets 1000, so the estimate steps back
            // one and the same stamp is issued twice in a row.
            var down = new ClientTickEstimator(60);
            uint first = down.EstimateSendTick(1000u, 0d);
            uint second = down.EstimateSendTick(999u, 0d);
            Assert.That(first, Is.EqualTo(1001u));
            Assert.That(second, Is.EqualTo(1000u));
            Assert.That(down.LastSlewTicks, Is.EqualTo(-1));

            // UP: the estimate steps forward while time also advances, so a tick is skipped.
            var up = new ClientTickEstimator(60);
            uint a = up.EstimateSendTick(2000u, 0d);          // 2001
            up.AdvanceOneTick();                              // 2002 — time passed
            uint b = up.EstimateSendTick(2002u, 0d);          // target 2003, slews to 2003
            Assert.That(a, Is.EqualTo(2001u));
            Assert.That(b, Is.EqualTo(2003u));
            Assert.That((int)(b - a), Is.EqualTo(2), "exactly one tick, 2002, is skipped");
        }

        /// <summary>
        /// SLEW DOWN → a same-tick pair, absorbed by landed drain clause 4.
        ///
        /// <para>The assertion is the CODE, not merely the survivor. Keep-last was already the
        /// landed behaviour before D-1; what D-1 added was saying so, and a slew artifact that
        /// vanished silently would be exactly the defect that drain was rebuilt to remove.</para>
        /// </summary>
        [Test]
        public void SlewDown_TheSameTickPairIsAbsorbedAsACommandDuplicate()
        {
            var queue = new SimCommandQueue(16);
            var resolver = new MissingCommandResolver(MissingCommandPolicy.HoldLastInput, 6);
            var applier = new BracketedApplier(Owner, resolver);
            var report = new RecordingReport();
            queue.DrainReport = report;

            // The pair a downward slew produces: two sends, ONE tick, ascending sequences.
            queue.TryEnqueue(Cmd(1000, 10, fire: false));
            queue.TryEnqueue(Cmd(1000, 11, fire: false));

            new SimCommandIngestSystem(1, queue, applier).Tick(Acceptance(1000));

            Assert.That(applier.Applied.Count, Is.EqualTo(1),
                "a downward slew must not apply the same tick twice — that is batch replay");
            Assert.That(applier.Applied[0].Sequence, Is.EqualTo((ushort)11),
                "keep-last by SEQUENCE, which is the client's own ordering and the only one " +
                "reproducible from a trace");
            Assert.That(applier.Filled, Is.Empty, "the tick was served; nothing to fill");

            Assert.That(report.Records.Count, Is.EqualTo(1));
            Assert.That(report.Records[0].Code, Is.EqualTo(SimDiagnosticCode.CommandDuplicate),
                "drain clause 4: the same-tick loser is reported CommandDuplicate, not discarded " +
                "silently");
            Assert.That(report.Records[0].Sequence, Is.EqualTo((ushort)10));
            Assert.That(queue.SameTickDuplicateCount, Is.EqualTo(1));
        }

        /// <summary>
        /// SLEW UP → a tick with no command, filled by the policy, WITH NO SYNTHESIZED EDGE.
        ///
        /// <para><c>ButtonEdges.Pressed(x, x) == 0</c> is the assertion that matters: the fill
        /// repeats a LEVEL, so a held trigger cannot re-arm across the gap. If it could, §C2's
        /// four-deep redundancy would have become an input multiplier through the back door D-1
        /// closed at the front.</para>
        /// </summary>
        [Test]
        public void SlewUp_TheSkippedTickIsFilledAndNoPressedEdgeIsSynthesized()
        {
            var queue = new SimCommandQueue(16);
            var resolver = new MissingCommandResolver(MissingCommandPolicy.HoldLastInput, 6);
            var applier = new BracketedApplier(Owner, resolver);
            var report = new RecordingReport();
            queue.DrainReport = report;
            var ingest = new SimCommandIngestSystem(1, queue, applier);

            // Tick 2001 is served with FIRE HELD.
            queue.TryEnqueue(Cmd(2001, 10, fire: true));
            ingest.Tick(Acceptance(2001));

            // Tick 2002 is the one the upward slew skipped: nothing arrives for it.
            ingest.Tick(Acceptance(2002));

            // Tick 2003 is served again, still holding fire.
            queue.TryEnqueue(Cmd(2003, 11, fire: true));
            ingest.Tick(Acceptance(2003));

            Assert.That(applier.Applied.Count, Is.EqualTo(2));
            Assert.That(applier.Filled.Count, Is.EqualTo(1),
                "exactly the skipped tick is filled — the bracket must open on an EMPTY tick too, " +
                "which is precisely the tick a missing-command policy exists for");
            Assert.That(applier.Arms[0], Is.EqualTo(MissingCommandPolicy.HoldLastInput));
            Assert.That(applier.Filled[0].Tick, Is.EqualTo(2002u));
            Assert.That(applier.Filled[0].FireHeld, Is.True, "the held level bridges the gap");
            Assert.That(applier.Filled[0].Sequence, Is.EqualTo((ushort)10),
                "the fill keeps the ORIGINAL sequence and mints none of its own");

            // THE EDGE CLAIM, over the whole applied-plus-filled sequence in tick order.
            var levels = new List<CommandButton>
            {
                applier.Applied[0].FireHeld ? CommandButton.Fire : CommandButton.None,
                applier.Filled[0].FireHeld ? CommandButton.Fire : CommandButton.None,
                applier.Applied[1].FireHeld ? CommandButton.Fire : CommandButton.None
            };

            int pressedEdges = 0;
            for (int i = 1; i < levels.Count; i++)
                if (ButtonEdges.Pressed(levels[i], levels[i - 1]) != CommandButton.None)
                    pressedEdges++;

            Assert.That(pressedEdges, Is.Zero,
                "a slew-up fill must not synthesize a pressed edge; a second shot from one held " +
                "trigger is the fault §C16's bounded-hold rule exists to make impossible");

            Assert.That(report.Records, Is.Empty,
                "a missing tick is not a DRAIN refusal — nothing was refused, so the drain report " +
                "must stay silent and the condition surfaces as command_missing instead");
        }

        /// <summary>
        /// The bracket is opened and closed exactly once per drain, INCLUDING on a tick with
        /// nothing to apply. An applier that only saw ticks with work would be blind to its own
        /// subject.
        /// </summary>
        [Test]
        public void TheApplyBracketOpensOnEveryTickIncludingEmptyOnes()
        {
            var queue = new SimCommandQueue(16);
            var resolver = new MissingCommandResolver(MissingCommandPolicy.ZeroInput, 0);
            var applier = new BracketedApplier(Owner, resolver);
            var ingest = new SimCommandIngestSystem(1, queue, applier);

            for (ulong tick = 500; tick < 510; tick++) ingest.Tick(Acceptance(tick));

            Assert.That(applier.Applied, Is.Empty);
            Assert.That(applier.Filled.Count, Is.EqualTo(10),
                "ten empty ticks must produce ten missing-command resolutions");
            Assert.That(resolver.RunLength, Is.EqualTo(10));
        }
    }
}
