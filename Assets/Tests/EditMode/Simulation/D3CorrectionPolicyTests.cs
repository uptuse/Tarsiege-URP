using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-3 M3 — <see cref="CorrectionPolicy"/>, <see cref="CorrectionThresholds"/>,
    /// <see cref="CorrectionBudgets"/>, <see cref="CorrectionGates"/> and
    /// <see cref="OwnerReconciliationCounters"/>.
    ///
    /// <para>The ladder is a pure function, so it is tested EXHAUSTIVELY from struct literals with
    /// no scene, no physics and no clock — which is the reason it was built as a pure function.
    /// The order of the rungs is the contract, not an implementation detail: a reordering silently
    /// changes which reason code the D-3 matrix attributes a failure to, and every rung has a test
    /// that trips it while a lower rung is ALSO tripped.</para>
    /// </summary>
    [TestFixture]
    public class D3CorrectionPolicyTests
    {
        static readonly ComponentTypeId Motor = new ComponentTypeId(1);

        // Soft 0.10 m / 1.0 m-s, hard 1.50 m / 8.0 m-s, blend 8 ticks, offset cap 2.0 m.
        // These are TEST values and deliberately not defaults: no default is shipped, because a
        // threshold nobody preregistered is a post-hoc choice even when it is not one.
        static CorrectionThresholds Thresholds() =>
            new CorrectionThresholds(0.10f, 1.50f, 1.0f, 8.0f, 8, 2.0f);

        static PlayerMovementState State(
            float x = 0f, float vx = 0f, bool attached = false, bool skiing = false,
            bool grounded = false, bool jetting = false, bool diving = false,
            float reattach = 0f, float groundExempt = 0f)
        {
            var s = default(PlayerMovementState);
            s.Position = new SimVec3(x, 0f, 0f);
            s.Velocity = new SimVec3(vx, 0f, 0f);
            s.Attached = attached;
            s.Skiing = skiing;
            s.WasGrounded = grounded;
            s.Jetting = jetting;
            s.Diving = diving;
            s.ReattachTimer = reattach;
            s.GroundExemptTimer = groundExempt;
            return s;
        }

        static CorrectionDecision Evaluate(
            MovementDivergence divergence,
            bool historyHolds = true,
            bool sequenceMatches = true,
            int replayTicks = 4,
            int grace = 0,
            int consecutiveBranchTicks = 0) =>
            CorrectionPolicy.Evaluate(divergence, Thresholds(), historyHolds, sequenceMatches,
                                      replayTicks, grace, consecutiveBranchTicks, Motor);

        static MovementDivergence Diverge(float positionError = 0f, float velocityError = 0f) =>
            MovementDivergence.Measure(State(positionError, velocityError), State());

        // ── the ladder, rung by rung ─────────────────────────────────────────────────────────

        [Test]
        public void InsideTheBandTheClientKeepsItsOwnPrediction()
        {
            CorrectionDecision d = Evaluate(Diverge(0.05f, 0.5f));

            Assert.IsTrue(d.IsAccepted);
            Assert.AreEqual(CorrectionKind.None, d.Kind);
            Assert.IsFalse(d.RequiresRestore, "a no-op must not restore, or the budget is unmeetable");
            Assert.AreEqual(SimDiagnosticCode.None, d.Code);
            Assert.AreEqual(0f, d.ErrorMagnitude);
        }

        [Test]
        public void SoftAndHardMagnitudeSplitAtTheDeclaredThresholds()
        {
            Assert.AreEqual(CorrectionKind.SoftBlend, Evaluate(Diverge(positionError: 0.5f)).Kind);
            Assert.AreEqual(CorrectionKind.HardSnap, Evaluate(Diverge(positionError: 1.5f)).Kind,
                            "the hard threshold is inclusive: 'at or above this, snap'");
            Assert.AreEqual(CorrectionKind.SoftBlend, Evaluate(Diverge(velocityError: 2f)).Kind);
            Assert.AreEqual(CorrectionKind.HardSnap, Evaluate(Diverge(velocityError: 8f)).Kind);

            CorrectionDecision velocity = Evaluate(Diverge(velocityError: 8f));
            Assert.AreEqual(SimDiagnosticCode.VelocityThreshold, velocity.Code);
            Assert.AreEqual(8f, velocity.ErrorMagnitude, 1e-4f,
                            "a velocity trigger reports m/s, not the position error");
        }

        [Test]
        public void AHistoryGapOutranksEveryMagnitudeAndReportsTheSplitCode()
        {
            // Tiny error, but nothing to restore to: rung 1 fires anyway.
            CorrectionDecision d = Evaluate(Diverge(0.01f), historyHolds: false);

            Assert.AreEqual(CorrectionKind.HardSnap, d.Kind);
            Assert.AreEqual(SimDiagnosticCode.RollbackHistoryExhausted, d.Code,
                            "OQ-5's split member: the remediation is 'grow the history'");
            Assert.IsTrue(d.IsAccepted, "escalate, never strand — a snap is a decision, not a refusal");
        }

        [Test]
        public void ADeepReplaySetOutranksMagnitudeAndCarriesTheOtherRollbackCode()
        {
            CorrectionDecision d = Evaluate(
                Diverge(0.2f), replayTicks: SimulationProtocol.MaxRollbackTicks + 1);

            Assert.AreEqual(CorrectionKind.HardSnap, d.Kind);
            Assert.AreEqual(SimDiagnosticCode.RollbackDepthExceeded, d.Code,
                            "a 0.2 m error 17 ticks back is still unreplayable");
            Assert.AreNotEqual(SimDiagnosticCode.RollbackHistoryExhausted, d.Code,
                               "the two rollback conditions must stay distinguishable (OQ-5)");

            Assert.AreEqual(CorrectionKind.None,
                            Evaluate(Diverge(0.01f), replayTicks: SimulationProtocol.MaxRollbackTicks).Kind,
                            "exactly at the cap is still replayable");
        }

        [Test]
        public void ASequenceMismatchSnapsBecauseReplayWouldReproduceTheDivergence()
        {
            CorrectionDecision d = Evaluate(Diverge(0.01f), sequenceMatches: false);

            Assert.AreEqual(CorrectionKind.HardSnap, d.Kind);
            Assert.AreEqual(SimDiagnosticCode.CorrectionSequenceMismatch, d.Code);
        }

        [Test]
        public void ABranchDisagreementPastGraceOutranksAnyMagnitude()
        {
            MovementDivergence bifurcated = MovementDivergence.Measure(
                State(x: 0.1f, attached: true), State(x: 0f, attached: false));

            Assert.IsTrue(bifurcated.AnyBranchDisagreement);

            CorrectionDecision snapped = Evaluate(bifurcated, grace: 0, consecutiveBranchTicks: 1);
            Assert.AreEqual(CorrectionKind.HardSnap, snapped.Kind,
                            "a 0.1 m error on the wrong attachment branch is worse than a 1.4 m " +
                            "error on the right one: a bifurcation's error is GROWING");
            Assert.AreEqual(SimDiagnosticCode.AttachmentThreshold, snapped.Code);

            CorrectionDecision withinGrace = Evaluate(bifurcated, grace: 3, consecutiveBranchTicks: 2);
            Assert.AreEqual(CorrectionKind.None, withinGrace.Kind,
                            "inside the grace window the small magnitude governs");
        }

        /// <summary>
        /// The whole point of a first-match ladder: with EVERY rung tripped at once, the reported
        /// reason must be rung 1's, on every build.
        /// </summary>
        [Test]
        public void LadderOrderIsStableUnderSimultaneousTriggers()
        {
            MovementDivergence everything = MovementDivergence.Measure(
                State(x: 99f, vx: 99f, attached: true, skiing: true, grounded: true, reattach: 1f),
                State());

            Assert.AreEqual(SimDiagnosticCode.RollbackHistoryExhausted,
                            Evaluate(everything, historyHolds: false, sequenceMatches: false,
                                     replayTicks: 99, consecutiveBranchTicks: 99).Code);

            Assert.AreEqual(SimDiagnosticCode.RollbackDepthExceeded,
                            Evaluate(everything, sequenceMatches: false, replayTicks: 99,
                                     consecutiveBranchTicks: 99).Code);

            Assert.AreEqual(SimDiagnosticCode.CorrectionSequenceMismatch,
                            Evaluate(everything, sequenceMatches: false, consecutiveBranchTicks: 99).Code);

            Assert.AreEqual(SimDiagnosticCode.AttachmentThreshold,
                            Evaluate(everything, consecutiveBranchTicks: 99).Code);

            Assert.AreEqual(SimDiagnosticCode.PositionThreshold,
                            Evaluate(everything).Code,
                            "with no branch grace exceeded, magnitude governs and position wins the pair");
        }

        [Test]
        public void EveryEscalationIsAHardSnapAndCarriesACode()
        {
            SimDiagnosticCode[] escalations =
            {
                Evaluate(Diverge(0.01f), historyHolds: false).Code,
                Evaluate(Diverge(0.01f), replayTicks: 99).Code,
                Evaluate(Diverge(0.01f), sequenceMatches: false).Code,
                Evaluate(Diverge(2f)).Code
            };

            foreach (SimDiagnosticCode code in escalations)
                Assert.AreNotEqual(SimDiagnosticCode.None, code,
                                   "ground rule G3: no bundle returns a bare false");
        }

        /// <summary>
        /// A refusal is NOT a correction. Folding it into the soft-correction rate would let a peer
        /// spamming garbage blow the "&lt; 2/s" budget without ever moving an avatar.
        /// </summary>
        [Test]
        public void RefuseIsSeparateFromTheLadderAndIsNotAccepted()
        {
            CorrectionDecision d = CorrectionPolicy.Refuse(SimDiagnosticCode.CommandRangeInvalid, Motor);

            Assert.IsFalse(d.IsAccepted);
            Assert.IsFalse(d.RequiresRestore);
            Assert.IsFalse(d.IsHardSnap);
            Assert.AreEqual(SimDiagnosticCode.CommandRangeInvalid, d.Code);
        }

        // ── divergence measurement ───────────────────────────────────────────────────────────

        [Test]
        public void BranchDisagreementExcludesNonLatchingFlags()
        {
            MovementDivergence jetOnly = MovementDivergence.Measure(
                State(jetting: true), State(jetting: false));
            MovementDivergence diveOnly = MovementDivergence.Measure(
                State(diving: true), State(diving: false));

            Assert.IsTrue(jetOnly.JettingDisagrees);
            Assert.IsFalse(jetOnly.AnyBranchDisagreement,
                           "jet is an output of THIS tick's input and re-derives from the next " +
                           "command; counting it would call a one-tick input-timing difference a " +
                           "bifurcation");
            Assert.IsTrue(diveOnly.DivingDisagrees);
            Assert.IsFalse(diveOnly.AnyBranchDisagreement);

            foreach (MovementDivergence latching in new[]
                     {
                         MovementDivergence.Measure(State(attached: true), State()),
                         MovementDivergence.Measure(State(skiing: true), State()),
                         MovementDivergence.Measure(State(grounded: true), State()),
                         MovementDivergence.Measure(State(reattach: 0.2f), State()),
                         MovementDivergence.Measure(State(groundExempt: 0.2f), State())
                     })
                Assert.IsTrue(latching.AnyBranchDisagreement);
        }

        [Test]
        public void TimerComparisonIsTheLatchNotTheValue()
        {
            MovementDivergence bothLatched = MovementDivergence.Measure(
                State(reattach: 0.4f), State(reattach: 0.0001f));

            Assert.IsFalse(bothLatched.ReattachLatchDisagrees,
                           "two very different timer VALUES that are both above zero take the same " +
                           "branch, and the branch is what matters");
        }

        [Test]
        public void MagnitudesAreAccumulatedInDoubleAtMapScale()
        {
            // At map-scale coordinates a float difference loses precision in the millimetres,
            // which is the same order as the divergence being measured.
            var far = default(PlayerMovementState);
            far.Position = new SimVec3(8000.5f, 0f, 0f);
            var near = default(PlayerMovementState);
            near.Position = new SimVec3(8000f, 0f, 0f);

            MovementDivergence d = MovementDivergence.Measure(far, near);
            Assert.AreEqual(0.5f, d.PositionErrorMetres, 1e-3f);
        }

        // ── thresholds and budgets ───────────────────────────────────────────────────────────

        [Test]
        public void BudgetsCarryTheirFrozenValues()
        {
            Assert.AreEqual(2.0f, CorrectionBudgets.FrozenHardCorrectionMetres,
                            "the frozen B1 allowance; impaired-150 failed at 4.432 m against it");
            Assert.AreEqual(2.0f, CorrectionBudgets.SoftCorrectionsPerSecondCeiling);
            Assert.AreEqual(1.0f, CorrectionBudgets.HardSnapsPerTenPlayerMinutesCeiling);
            Assert.AreEqual(1, (int)CorrectionThresholds.CurrentSchemaVersion);
        }

        [Test]
        public void ThresholdValidationRefusesEveryIncoherentCombination()
        {
            Assert.IsTrue(Thresholds().Validate().IsValid);

            // hard position above the FROZEN allowance
            Assert.IsFalse(new CorrectionThresholds(0.1f, 2.5f, 1f, 8f, 8, 3f).Validate().IsValid);
            // soft not below hard
            Assert.IsFalse(new CorrectionThresholds(1.5f, 1.5f, 1f, 8f, 8, 2f).Validate().IsValid);
            Assert.IsFalse(new CorrectionThresholds(0.1f, 1.5f, 8f, 8f, 8, 2f).Validate().IsValid);
            // blend longer than the rollback window
            Assert.IsFalse(new CorrectionThresholds(
                0.1f, 1.5f, 1f, 8f, (byte)(SimulationProtocol.MaxRollbackTicks + 1), 2f).Validate().IsValid);
            Assert.IsFalse(new CorrectionThresholds(0.1f, 1.5f, 1f, 8f, 0, 2f).Validate().IsValid);
            // offset cap below the hard threshold clips exactly what it exists to smooth
            Assert.IsFalse(new CorrectionThresholds(0.1f, 1.5f, 1f, 8f, 8, 1.0f).Validate().IsValid);
            // non-finite
            Assert.IsFalse(new CorrectionThresholds(0.1f, float.NaN, 1f, 8f, 8, 2f).Validate().IsValid);

            Assert.IsTrue(new OwnerPredictionTuning(Thresholds()).Validate().IsValid);
        }

        // ── R25 §5 precondition 4: the one-mismatch-per-death gate parameter ────────────────

        [Test]
        public void TheHealthMismatchAllowanceIsOneAndOnlyInsideTheDeathWindow()
        {
            var alive = default(HealthState);
            var died = default(HealthState);
            died.DeathTick = 90UL;
            var committed = default(HealthState);
            committed.DeathTick = 90UL;
            committed.DespawnCommitTick = 94UL;

            Assert.AreEqual(0, CorrectionGates.StateHashMismatchAllowance(alive),
                            "before the death there is nothing to disagree about");
            Assert.AreEqual(CorrectionGates.ExpectedHealthMismatchesPerDeath,
                            CorrectionGates.StateHashMismatchAllowance(died),
                            "died, not yet committed: DespawnCommitTick is authority-only, so " +
                            "exactly one field legitimately differs");
            Assert.AreEqual(0, CorrectionGates.StateHashMismatchAllowance(committed),
                            "after the commit both peers hold the same two ticks");

            Assert.AreEqual(1, CorrectionGates.ExpectedHealthMismatchesPerDeath,
                            "it is a THRESHOLD, not a suppression: a second mismatch on the same " +
                            "death is a real divergence and must still be reported");
            Assert.IsTrue(committed.Validate().IsValid, "the landed invariants are leaned on, not re-derived");
        }

        // ── counters ─────────────────────────────────────────────────────────────────────────

        [Test]
        public void TheBranchCounterIncludesTheCurrentTickSoGraceZeroSnapsImmediately()
        {
            var counters = new OwnerReconciliationCounters();

            Assert.AreEqual(1, counters.ObserveBranchState(true));
            Assert.AreEqual(2, counters.ObserveBranchState(true));
            Assert.AreEqual(0, counters.ObserveBranchState(false), "the run must break on agreement");

            MovementDivergence bifurcated = MovementDivergence.Measure(
                State(attached: true), State());
            int ticks = counters.ObserveBranchState(bifurcated.AnyBranchDisagreement);
            Assert.AreEqual(CorrectionKind.HardSnap,
                            Evaluate(bifurcated, grace: 0, consecutiveBranchTicks: ticks).Kind);
        }

        [Test]
        public void ResetBranchCounterDoesNotZeroTheBudgetTallies()
        {
            var counters = new OwnerReconciliationCounters();
            counters.Observe(Evaluate(Diverge(positionError: 0.5f)));   // soft
            counters.Observe(Evaluate(Diverge(positionError: 1.6f)));   // hard
            counters.Observe(CorrectionPolicy.Refuse(SimDiagnosticCode.CommandRangeInvalid, Motor));
            counters.ObserveBranchState(true);

            counters.ResetBranchCounter();

            Assert.AreEqual(0, counters.ConsecutiveBranchDisagreementTicks);
            Assert.AreEqual(1L, counters.SoftCorrections);
            Assert.AreEqual(1L, counters.HardSnaps,
                            "zeroing the tallies on every hard snap would make the hard-snap rate " +
                            "structurally incapable of exceeding its own budget");
            Assert.AreEqual(1L, counters.RefusedCorrections,
                            "a refusal is tallied apart from the corrections, so garbage cannot " +
                            "blow the correction budget without moving an avatar");

            counters.ResetForNewSession();
            Assert.AreEqual(0L, counters.SoftCorrections);
            Assert.AreEqual(0L, counters.HardSnaps);
            Assert.AreEqual(0L, counters.RefusedCorrections);
        }

        [Test]
        public void ANoneDecisionIsCountedAsNeitherASoftNorAHardCorrection()
        {
            var counters = new OwnerReconciliationCounters();
            counters.Observe(Evaluate(Diverge(0.01f)));

            Assert.AreEqual(0L, counters.SoftCorrections);
            Assert.AreEqual(0L, counters.HardSnaps);
            Assert.AreEqual(0L, counters.RefusedCorrections);
        }

        // ── the codes this milestone appended ────────────────────────────────────────────────

        [Test]
        public void TheThreeAppendedCodesHaveTheirDeclaredNumbersAndRegisteredStrings()
        {
            Assert.AreEqual(28, (int)SimDiagnosticCode.CorrectionSequenceMismatch);
            Assert.AreEqual(29, (int)SimDiagnosticCode.RollbackHistoryExhausted);
            Assert.AreEqual(30, (int)SimDiagnosticCode.PredictionHistoryOverflow);

            Assert.AreEqual("correction_sequence_mismatch",
                            SimDiagnosticCodes.ToRegisteredCode(SimDiagnosticCode.CorrectionSequenceMismatch));
            Assert.AreEqual("rollback_history_exhausted",
                            SimDiagnosticCodes.ToRegisteredCode(SimDiagnosticCode.RollbackHistoryExhausted));
            Assert.AreEqual("prediction_unacked_overflow",
                            SimDiagnosticCodes.ToRegisteredCode(SimDiagnosticCode.PredictionHistoryOverflow));
            Assert.AreEqual("rollback_depth_exceeded",
                            SimDiagnosticCodes.ToRegisteredCode(SimDiagnosticCode.RollbackDepthExceeded),
                            "D-3 built the rollback path, so D-3 registered its code");

            Assert.IsFalse(SimDiagnosticCodes.IsCommandCategory(SimDiagnosticCode.RollbackHistoryExhausted),
                           "the appended members are correction-category, not command-category");
        }
    }
}
