using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-3 M1 — <see cref="ReconciliationPlanner"/>, as amended by frontier-review conditions
    /// C-D3-4 and C-D3-5.
    ///
    /// <para><b>THE CONTRACT UNDER TEST IS "ESCALATE, NEVER STRAND".</b> The package originally had
    /// <c>CorrectionPolicy</c> escalating a history gap / over-deep rollback / sequence mismatch to
    /// a hard snap while this planner <i>refused</i> the same conditions — leaving the owner
    /// diverged with a coded excuse. The policy's ladder is authoritative; this planner is
    /// arithmetic feeding it, and <c>Refuse</c> now means only "this input was not a correction".
    /// <see cref="WellFormedInputIsNeverRefused"/> is the test that keeps that true as the ladder is
    /// edited.</para>
    /// </summary>
    [TestFixture]
    public class D3ReconciliationPlannerTests
    {
        // A converged owner: correction at 100, local at 104, history 20..104, four replayable.
        static ReconciliationPlan PlanAt(
            uint correctionTick = 100u,
            uint localTick = 104u,
            uint historyOldest = 20u,
            uint historyNewest = 104u,
            int replayable = 4,
            bool hasApplied = false,
            uint lastApplied = 0u) =>
            ReconciliationPlanner.Plan(correctionTick, localTick, historyOldest, historyNewest,
                                       replayable, hasApplied, lastApplied);

        [Test]
        public void AReplayableCorrectionCarriesTheRestoreTickAndTheReplayCount()
        {
            ReconciliationPlan plan = PlanAt();

            Assert.IsTrue(plan.ShouldReplay);
            Assert.IsFalse(plan.ShouldSnap);
            Assert.IsFalse(plan.IsRefusal);
            Assert.AreEqual(100u, plan.RestoreTick,
                "RestoreTick is also the argument CommittedEventLog.EvictPendingAfter needs; the two must never be computed twice");
            Assert.AreEqual(4, plan.ReplayTicks);
            Assert.AreEqual(SimDiagnosticCode.None, plan.Reason);
        }

        [Test]
        public void AConvergedOwnerIsACheapSilentNoOp()
        {
            ReconciliationPlan plan = PlanAt(correctionTick: 104u, replayable: 0);

            Assert.IsFalse(plan.ShouldReplay);
            Assert.IsFalse(plan.ShouldSnap);
            Assert.IsFalse(plan.IsRefusal);
            Assert.AreEqual(SimDiagnosticCode.None, plan.Reason);
        }

        // ── C-D3-5: echo vs genuinely older ──────────────────────────────────────────────────

        [Test]
        public void AnEchoedCorrectionIsANoOpAndNotASnap()
        {
            // §C2 redundancy: the server may restate a correction the owner already folded in.
            ReconciliationPlan restated = PlanAt(correctionTick: 100u, hasApplied: true, lastApplied: 100u);
            Assert.IsFalse(restated.ShouldSnap, "a restatement of an applied correction must not snap the avatar");
            Assert.IsFalse(restated.ShouldReplay);
            Assert.IsFalse(restated.IsRefusal);

            ReconciliationPlan behind = PlanAt(correctionTick: 98u, hasApplied: true, lastApplied: 100u);
            Assert.IsFalse(behind.ShouldSnap);
            Assert.IsFalse(behind.ShouldReplay);
        }

        [Test]
        public void TheSameTickIsAnEchoOrASnapDependingOnlyOnTheLastAppliedParameter()
        {
            // This is the whole justification for the parameter: without it these two calls are the
            // same arithmetic, so the client must pick one wrong behaviour for both.
            const uint tick = 10u;
            ReconciliationPlan echo = PlanAt(correctionTick: tick, localTick: 104u,
                                             historyOldest: 20u, historyNewest: 104u,
                                             replayable: 84, hasApplied: true, lastApplied: 100u);
            ReconciliationPlan older = PlanAt(correctionTick: tick, localTick: 104u,
                                              historyOldest: 20u, historyNewest: 104u,
                                              replayable: 84, hasApplied: false);

            Assert.IsFalse(echo.ShouldSnap, "an echo is a no-op");
            Assert.IsFalse(echo.ShouldReplay);

            Assert.IsTrue(older.ShouldSnap, "a genuinely older correction escalates");
            Assert.AreEqual(SimDiagnosticCode.RollbackHistoryExhausted, older.Reason);
        }

        [Test]
        public void AnOwnerThatHasNeverAppliedACorrectionCannotEchoAtTickZero()
        {
            // hasApplied is a flag rather than a sentinel tick precisely because 0 is legal — the
            // same "0 is unusable, not tick zero" discipline the confirmation frontier needed.
            ReconciliationPlan plan = PlanAt(correctionTick: 100u, hasApplied: false, lastApplied: 0u);
            Assert.IsTrue(plan.ShouldReplay, "tick 0 must not read as 'already applied'");
        }

        // ── C-D3-4: escalate, never strand ───────────────────────────────────────────────────

        [Test]
        public void ACorrectionOlderThanTheRetainedHistorySnaps()
        {
            ReconciliationPlan plan = PlanAt(correctionTick: 5u, historyOldest: 20u, replayable: 84);

            Assert.IsTrue(plan.ShouldSnap, "the owner cannot replay what it no longer holds, and the correction carries a complete state");
            Assert.IsFalse(plan.IsRefusal, "this is not malformed input");
            Assert.AreEqual(SimDiagnosticCode.RollbackHistoryExhausted, plan.Reason);
        }

        [Test]
        public void ACorrectionAheadOfWhatTheOwnerHasSimulatedSnapsUnderItsOwnCode()
        {
            ReconciliationPlan aheadOfHistory = PlanAt(correctionTick: 110u, localTick: 120u, historyNewest: 104u);
            Assert.IsTrue(aheadOfHistory.ShouldSnap);
            Assert.AreEqual(SimDiagnosticCode.CommandFuture, aheadOfHistory.Reason,
                "distinct from BaselineMissing because the operator action differs: this is a clock problem, not a history-size one");

            ReconciliationPlan aheadOfLocal = PlanAt(correctionTick: 104u, localTick: 100u, historyNewest: 104u, replayable: 0);
            Assert.IsTrue(aheadOfLocal.ShouldSnap);
            Assert.AreEqual(SimDiagnosticCode.CommandFuture, aheadOfLocal.Reason);
        }

        [Test]
        public void ARollbackDeeperThanTheLandedCapSnaps()
        {
            int cap = SimulationProtocol.MaxRollbackTicks;

            ReconciliationPlan atCap = PlanAt(
                correctionTick: 100u, localTick: (uint)(100 + cap),
                historyOldest: 20u, historyNewest: (uint)(100 + cap), replayable: cap);
            Assert.IsTrue(atCap.ShouldReplay, "exactly at the cap is still replayable");

            ReconciliationPlan pastCap = PlanAt(
                correctionTick: 100u, localTick: (uint)(101 + cap),
                historyOldest: 20u, historyNewest: (uint)(101 + cap), replayable: cap + 1);
            Assert.IsTrue(pastCap.ShouldSnap);
            Assert.AreEqual(SimDiagnosticCode.RollbackDepthExceeded, pastCap.Reason);

            // Either measure alone is enough — depth reached, replay set still small.
            ReconciliationPlan deepButShallowReplay = PlanAt(
                correctionTick: 100u, localTick: (uint)(101 + cap),
                historyOldest: 20u, historyNewest: (uint)(101 + cap), replayable: 2);
            Assert.IsTrue(deepButShallowReplay.ShouldSnap);
            Assert.AreEqual(SimDiagnosticCode.RollbackDepthExceeded, deepButShallowReplay.Reason);
        }

        [Test]
        public void TheOrderIsTheContractAnEchoOutranksDepth()
        {
            // Both an echo AND deeper than the cap: the actionable fact is the echo.
            ReconciliationPlan plan = ReconciliationPlanner.Plan(
                correctionTick: 40u, localTick: 200u, historyOldest: 20u, historyNewest: 200u,
                replayableTicks: 160, hasAppliedCorrection: true, lastAppliedCorrectionTick: 100u);

            Assert.IsFalse(plan.ShouldSnap);
            Assert.AreEqual(SimDiagnosticCode.None, plan.Reason);
        }

        // ── Refuse is reserved for malformed input ───────────────────────────────────────────

        [Test]
        public void OnlyMalformedInputIsRefused()
        {
            ReconciliationPlan negativeReplay = PlanAt(replayable: -1);
            Assert.IsTrue(negativeReplay.IsRefusal);
            Assert.AreEqual(SimDiagnosticCode.CommandRangeInvalid, negativeReplay.Reason);

            ReconciliationPlan invertedBounds = PlanAt(historyOldest: 104u, historyNewest: 20u);
            Assert.IsTrue(invertedBounds.IsRefusal);
            Assert.AreEqual(SimDiagnosticCode.CommandRangeInvalid, invertedBounds.Reason);

            Assert.IsFalse(negativeReplay.ShouldSnap, "a refusal must not also be counted as a correction");
            Assert.IsFalse(negativeReplay.ShouldReplay);
        }

        /// <summary>
        /// The guard on C-D3-4. Sweeping well-formed inputs across the history, the local tick and
        /// the replay count, the planner must never refuse — and every outcome must be exactly one
        /// of replay / snap / no-op.
        /// </summary>
        [Test]
        public void WellFormedInputIsNeverRefused()
        {
            const uint oldest = 1000u;
            const uint newest = 1127u;
            int examined = 0;

            for (uint correction = oldest - 40u; correction <= newest + 40u; correction++)
                for (uint local = newest; local <= newest + 4u; local++)
                    foreach (bool hasApplied in new[] { false, true })
                    {
                        int replayable = local >= correction ? (int)(local - correction) : 0;
                        if (replayable > 128) replayable = 128;

                        ReconciliationPlan plan = ReconciliationPlanner.Plan(
                            correction, local, oldest, newest, replayable, hasApplied, oldest + 50u);

                        Assert.IsFalse(plan.IsRefusal,
                            $"well-formed input was refused (correction={correction}, local={local}, " +
                            "hasApplied=" + hasApplied + ") — Refuse is reserved for malformed input, " +
                            "and a refusal here strands the owner at a divergence");

                        int outcomes = (plan.ShouldReplay ? 1 : 0) + (plan.ShouldSnap ? 1 : 0);
                        Assert.LessOrEqual(outcomes, 1, "a plan must not be both a replay and a snap");
                        if (plan.ShouldSnap)
                            Assert.AreNotEqual(SimDiagnosticCode.None, plan.Reason,
                                "ground rule G3: a snap always carries its coded reason");
                        examined++;
                    }

            Assert.Greater(examined, 400, "the sweep must actually run; a sweep that examines nothing is a false green");
        }

        [Test]
        public void EveryDiagnosticCodeItReportsHasItsArchivedNumber()
        {
            // A synonym for a landed member splits its counter in half forever, and a RENUMBERED
            // member silently reclassifies every archived trace.
            Assert.AreEqual(24, (int)SimDiagnosticCode.RollbackDepthExceeded);
            Assert.AreEqual(4, (int)SimDiagnosticCode.CommandFuture);
            Assert.AreEqual(7, (int)SimDiagnosticCode.CommandRangeInvalid);
            Assert.AreEqual(29, (int)SimDiagnosticCode.RollbackHistoryExhausted);
        }

        /// <summary>
        /// OQ-5's split, stated as the property that justifies spending an enum member: the two
        /// rollback conditions must never report the same code, because "grow the history" and
        /// "reduce the correction latency" are opposite remediations.
        /// </summary>
        [Test]
        public void TheTwoRollbackConditionsReportDifferentCodes()
        {
            ReconciliationPlan olderThanHistory = PlanAt(correctionTick: 5u, historyOldest: 20u, replayable: 84);
            int cap = SimulationProtocol.MaxRollbackTicks;
            ReconciliationPlan deeperThanWindow = PlanAt(
                correctionTick: 100u, localTick: (uint)(101 + cap),
                historyOldest: 20u, historyNewest: (uint)(101 + cap), replayable: cap + 1);

            Assert.IsTrue(olderThanHistory.ShouldSnap && deeperThanWindow.ShouldSnap);
            Assert.AreEqual(SimDiagnosticCode.RollbackHistoryExhausted, olderThanHistory.Reason);
            Assert.AreEqual(SimDiagnosticCode.RollbackDepthExceeded, deeperThanWindow.Reason);
            Assert.AreNotEqual(olderThanHistory.Reason, deeperThanWindow.Reason,
                "one code for both conditions is one counter for two opposite operator actions");
        }

        /// <summary>
        /// D-6 owns the baseline vocabulary. D-3 emitting <c>BaselineMissing</c> for a history gap
        /// would take a decision the registry's own unmapped note reserves for that bundle.
        /// </summary>
        [Test]
        public void ThePlannerNeverReportsABaselineCode()
        {
            for (uint correction = 960u; correction <= 1170u; correction++)
            {
                ReconciliationPlan plan = ReconciliationPlanner.Plan(
                    correction, 1130u, 1000u, 1127u, 8, false, 0u);
                Assert.AreNotEqual(SimDiagnosticCode.BaselineMissing, plan.Reason);
                Assert.AreNotEqual(SimDiagnosticCode.BaselineInvalid, plan.Reason);
            }
        }
    }
}
