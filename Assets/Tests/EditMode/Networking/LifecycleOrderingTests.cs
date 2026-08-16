using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;

namespace Tarsiege.Tests.Networking
{
    [TestFixture]
    public sealed class LifecycleOrderingTests
    {
        static readonly EntityId Entity = new EntityId(42);

        [Test]
        public void FinalStatePrecedesCommittedEffectsWhichPrecedeDespawn()
        {
            var policy = new LifecycleOrderingPolicy();
            Assert.That(policy.TryBegin(Entity, 1, out _), Is.True);
            Assert.That(policy.TryEmit(Entity, 1, LifecycleOrdinal.FinalState, out _), Is.True);
            Assert.That(policy.TryEmit(Entity, 1, LifecycleOrdinal.CommittedEffects, out _), Is.True);
            Assert.That(policy.TryEmit(Entity, 1, LifecycleOrdinal.Despawn, out _), Is.True);
            Assert.That(policy.TryGet(Entity, out _, out LifecycleOrdinal last), Is.True);
            Assert.That(last, Is.EqualTo(LifecycleOrdinal.Despawn));
        }

        [TestCase(LifecycleOrdinal.CommittedEffects)]
        [TestCase(LifecycleOrdinal.Despawn)]
        public void OutOfOrderEmissionIsRejectedWithACode(LifecycleOrdinal first)
        {
            var policy = new LifecycleOrderingPolicy();
            policy.TryBegin(Entity, 1, out _);
            Assert.That(policy.TryEmit(Entity, 1, first, out SimDiagnosticCode code), Is.False);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));
            Assert.That(policy.TryGet(Entity, out _, out LifecycleOrdinal last), Is.True);
            Assert.That((byte)last, Is.Zero, "a refusal must not silently advance or reorder");
        }

        [Test]
        public void RepeatedStagesAndDespawnAreIdempotent()
        {
            var policy = Complete();
            Assert.That(policy.TryEmit(Entity, 1, LifecycleOrdinal.Despawn, out var code), Is.True);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.None));
        }

        [Test]
        public void PooledRespawnKeepsIdentityAndStartsANewerGeneration()
        {
            var policy = Complete();
            Assert.That(policy.TryBegin(Entity, 2, out _), Is.True);
            Assert.That(policy.TryGet(Entity, out uint generation, out LifecycleOrdinal last), Is.True);
            Assert.That(generation, Is.EqualTo(2));
            Assert.That((byte)last, Is.Zero);
            Assert.That(policy.TryEmit(Entity, 2, LifecycleOrdinal.FinalState, out _), Is.True);
        }

        [Test]
        public void RespawnBeforeCommittedDespawnIsRejected()
        {
            var policy = new LifecycleOrderingPolicy();
            policy.TryBegin(Entity, 1, out _);
            policy.TryEmit(Entity, 1, LifecycleOrdinal.FinalState, out _);
            Assert.That(policy.TryBegin(Entity, 2, out SimDiagnosticCode code), Is.False);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));
        }

        [Test]
        public void WrongGenerationCannotAdvanceTheActiveSequence()
        {
            var policy = new LifecycleOrderingPolicy();
            policy.TryBegin(Entity, 7, out _);
            Assert.That(policy.TryEmit(Entity, 8, LifecycleOrdinal.FinalState,
                out SimDiagnosticCode code), Is.False);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));
        }

        [Test]
        public void CapacityIsFixedAndFailsClosed()
        {
            var policy = new LifecycleOrderingPolicy(1);
            Assert.That(policy.TryBegin(Entity, 1, out _), Is.True);
            Assert.That(policy.TryBegin(new EntityId(43), 1, out SimDiagnosticCode code), Is.False);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));
            Assert.That(policy.Capacity, Is.EqualTo(1));
        }

        [Test]
        public void EnumValuesAreAppendOnlyContractValues()
        {
            Assert.That((byte)LifecycleOrdinal.FinalState, Is.EqualTo(1));
            Assert.That((byte)LifecycleOrdinal.CommittedEffects, Is.EqualTo(2));
            Assert.That((byte)LifecycleOrdinal.Despawn, Is.EqualTo(3));
        }


        [Test]
        public void ProductionOverloadsAdvanceCurrentGenerationAndReuseAfterDespawn()
        {
            var policy = new LifecycleOrderingPolicy();
            Assert.That(policy.TryBegin(Entity, out _), Is.True);
            Assert.That(policy.TryEmitFinalState(Entity, out _), Is.True);
            Assert.That(policy.TryEmitCommittedEffects(Entity, out _), Is.True);
            Assert.That(policy.TryEmitDespawn(Entity, out _), Is.True);
            Assert.That(
                policy.TryGetCurrent(Entity, out uint firstGeneration, out byte firstOrdinal),
                Is.True);
            Assert.That(firstGeneration, Is.EqualTo(1U));
            Assert.That(firstOrdinal, Is.EqualTo((byte)LifecycleOrdinal.Despawn));

            Assert.That(policy.TryBegin(Entity, out _), Is.True);
            Assert.That(
                policy.TryGetCurrent(Entity, out uint secondGeneration, out byte secondOrdinal),
                Is.True);
            Assert.That(secondGeneration, Is.EqualTo(2U));
            Assert.That(secondOrdinal, Is.Zero);
        }

        [Test]
        public void ProductionOverloadsRefuseSkippingFinalState()
        {
            var policy = new LifecycleOrderingPolicy();
            Assert.That(policy.TryBegin(Entity, out _), Is.True);
            Assert.That(
                policy.TryEmitCommittedEffects(
                    Entity, out SimDiagnosticCode code),
                Is.False);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));
        }

        // ------------------------------------------------- D-8: the violation REPORTS

        /// <summary>
        /// The D-8 emitter, driven through the PRODUCTION pair — a real
        /// <see cref="LifecycleOrderingPolicy"/> behind a real
        /// <see cref="SimulationDamageEgress"/>, refusing at the same three
        /// <c>Require*</c> seams <c>DamageEgressSystems</c> calls from stages 7, 11 and 11.
        ///
        /// <para><b>Both halves are asserted, and the second one is the point.</b> Until this
        /// bundle <see cref="SimDiagnosticCode.DespawnOrderingViolation"/> — member 26 since
        /// v7 — was named by nothing that ran: the refusal threw and the code existed only
        /// inside the exception's message text, so a run could not count violations and
        /// <c>SimulationDiagnosticCodeTests</c> carried the member as declared-unmapped. The
        /// fix reports it and then throws. A test that asserted only the report would let a
        /// future edit turn a fail-closed violation into a counted tolerance and still pass,
        /// which is the "fix the latched fatal by catching it" move the contract forbids, so
        /// every case here asserts the throw as well.</para>
        /// </summary>
        [Test]
        public void TheEgressReportsTheViolationToDiagnosticsAndStillThrows()
        {
            var policy = new LifecycleOrderingPolicy();
            var diagnostics = new RecordingDiagnostics();
            var egress = new SimulationDamageEgress(null, policy, diagnostics);

            // A registered entity, at ordinal 0. Asking for DESPAWN skips both FinalState and
            // CommittedEffects — a real gap in the chain, not an unknown identity.
            Assert.That(policy.TryBegin(Entity, out _), Is.True);

            var thrown = Assert.Throws<InvalidOperationException>(
                () => egress.RequireDespawn(Entity),
                "the ordering violation must stay fail-closed");
            Assert.That(thrown.Message, Does.Contain("D-8 lifecycle ordering refused despawn"));
            Assert.That(thrown.Message, Does.Contain(
                SimDiagnosticCode.DespawnOrderingViolation.ToString()));

            Assert.That(diagnostics.Counters.Count, Is.EqualTo(1),
                "exactly one counter fact per violation");
            Assert.That(diagnostics.Counters[0].MetricId,
                Is.EqualTo(SimMetrics.LifecycleOrderingViolations));
            Assert.That(diagnostics.Counters[0].Delta, Is.EqualTo(1L));

            Assert.That(diagnostics.Traces.Count, Is.EqualTo(1),
                "the counter says how many; the trace says which entity and which code");
            Assert.That(diagnostics.Traces[0].TraceId,
                Is.EqualTo(SimMetrics.LifecycleOrderingViolations));
            Assert.That(diagnostics.Traces[0].Entity, Is.EqualTo(Entity));
            Assert.That(diagnostics.Traces[0].Value,
                Is.EqualTo((long)SimDiagnosticCode.DespawnOrderingViolation));

            // The refusal left the journal alone, so the report is a report and not a
            // side-effect that advanced the very ordering it refused.
            Assert.That(policy.TryGetCurrent(Entity, out _, out byte ordinal), Is.True);
            Assert.That(ordinal, Is.Zero);
        }

        /// <summary>
        /// Every <c>Require*</c> seam reports, not just the one the code is named after.
        /// The member reads "despawn ordering", but the guard refuses at all three ordinals
        /// and a violation counted at only one of them would under-report by construction.
        /// </summary>
        [Test]
        public void EveryRequireSeamReportsBeforeItThrows()
        {
            var policy = new LifecycleOrderingPolicy();
            var diagnostics = new RecordingDiagnostics();
            var egress = new SimulationDamageEgress(null, policy, diagnostics);

            // NOTHING is registered, so all three ordinals refuse on an unknown generation.
            Assert.Throws<InvalidOperationException>(() => egress.RequireFinalState(Entity));
            Assert.Throws<InvalidOperationException>(() => egress.RequireCommittedEffects(Entity));
            Assert.Throws<InvalidOperationException>(() => egress.RequireDespawn(Entity));

            Assert.That(diagnostics.Counters.Count, Is.EqualTo(3));
            Assert.That(diagnostics.Traces.Count, Is.EqualTo(3));
            for (int i = 0; i < diagnostics.Traces.Count; i++)
                Assert.That(diagnostics.Traces[i].Value,
                    Is.EqualTo((long)SimDiagnosticCode.DespawnOrderingViolation));
        }

        /// <summary>
        /// No sink is not a downgrade. A composition without diagnostics loses the COUNT and
        /// keeps the refusal — the reverse would be a diagnostic that decides whether the
        /// session is fail-closed.
        /// </summary>
        [Test]
        public void AnEgressWithNoDiagnosticsStillRefuses()
        {
            var policy = new LifecycleOrderingPolicy();
            var egress = new SimulationDamageEgress(null, policy);
            Assert.Throws<InvalidOperationException>(() => egress.RequireDespawn(Entity));
        }

        /// <summary>
        /// The reported code is the one the §C13 registry names. Asserted HERE, beside the
        /// emitter, because <c>SimulationDiagnosticCodeTests</c> proves the map is closed and
        /// registered while this proves the emitter reports the mapped member — a spelling
        /// that drifts on either side is caught by exactly one of the two.
        /// </summary>
        [Test]
        public void TheReportedCodeResolvesToItsRegisteredSpelling()
        {
            Assert.That(
                SimDiagnosticCodes.ToRegisteredCode(SimDiagnosticCode.DespawnOrderingViolation),
                Is.EqualTo("despawn_ordering_violation"));
        }

        static LifecycleOrderingPolicy Complete()
        {
            var policy = new LifecycleOrderingPolicy();
            policy.TryBegin(Entity, 1, out _);
            policy.TryEmit(Entity, 1, LifecycleOrdinal.FinalState, out _);
            policy.TryEmit(Entity, 1, LifecycleOrdinal.CommittedEffects, out _);
            policy.TryEmit(Entity, 1, LifecycleOrdinal.Despawn, out _);
            return policy;
        }

        /// <summary>
        /// Records both <see cref="ISimDiagnostics"/> channels verbatim. The production sink
        /// (<c>RuntimeSimDiagnostics</c>) sums counters and only COUNTS traces, so it cannot
        /// answer "which entity" — which is exactly the fact the trace channel carries.
        /// </summary>
        sealed class RecordingDiagnostics : ISimDiagnostics
        {
            public readonly List<(ushort MetricId, long Delta)> Counters =
                new List<(ushort, long)>();
            public readonly List<(ushort TraceId, EntityId Entity, long Value)> Traces =
                new List<(ushort, EntityId, long)>();

            public void Counter(ushort metricId, long delta) =>
                Counters.Add((metricId, delta));

            public void Trace(ushort traceId, EntityId entity, long value) =>
                Traces.Add((traceId, entity, value));
        }
    }
}
