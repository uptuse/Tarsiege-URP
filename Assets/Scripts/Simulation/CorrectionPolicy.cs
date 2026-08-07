using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// What reconciliation does about a divergence. Protocol-visible; append-only, never
    /// renumbered. Numbering matches the execution map's D-3 type list exactly.
    ///
    /// <para>D-3 milestone M3: <b>1 enumdecl + 3 enumv of the bundle's eight pre-declared
    /// atoms</b> (FINGERPRINT_LEDGER row 3).</para>
    /// </summary>
    public enum CorrectionKind : byte
    {
        /// <summary>
        /// Divergence is inside the declared band. The client keeps its own prediction and does
        /// not restore.
        ///
        /// <para>This is a real decision, not the absence of one. Restoring on every tick that
        /// differs by any float would mean 60 corrections a second and would make the execution
        /// map's "&lt; 2 soft corrections/s" budget unmeetable by construction. The deadband is why
        /// §C6 declares three hashes rather than one: an exact comparison "makes ordinary
        /// sub-tolerance PhysX drift a total mismatch every tick". Error cannot accumulate past
        /// the band plus one tick of growth, because each evaluation compares against fresh
        /// authority rather than against the last correction.</para>
        /// </summary>
        None = 1,

        /// <summary>
        /// Simulation state is set to the authoritative state <b>exactly</b>, and the visible
        /// error is carried by a decaying presentation offset.
        ///
        /// <para>"Soft" describes the PICTURE, never the simulation. Blending simulation state
        /// toward authority would leave the client running a third state that is neither its
        /// prediction nor the server's, which makes the next tick's prediction unreproducible and
        /// quietly breaks §C10 contract 1's meaning for the predicted path. §C15.4 also forbids
        /// the inverse — presentation never writes simulation state — so the offset is strictly
        /// one-way: simulation → presentation.</para>
        /// </summary>
        SoftBlend = 2,

        /// <summary>
        /// Simulation state is set to authority and the presentation offset is <b>discarded</b>
        /// rather than decayed.
        ///
        /// <para>Smoothing a multi-metre error takes longer than the error itself lasts and
        /// produces an avatar that is visibly somewhere its own client knows it is not. Execution
        /// map §4 R2 is explicit that a snap "must count against the hard-snap budget rather than
        /// hide inside a blend", and the way to guarantee that is for the two branches to be
        /// visibly different rather than differing only by a decay rate.</para>
        /// </summary>
        HardSnap = 3
    }

    /// <summary>
    /// When a client stops trusting its own prediction. <b>Client-local policy, deliberately not
    /// §C8 content</b> — two peers may hold different comfort thresholds without disagreeing about
    /// any authoritative fact, so these never enter the content hash.
    ///
    /// <para>NO VALUE IS CHOSEN HERE except the one that is already frozen. The soft thresholds
    /// and the blend length are D-3 matrix parameters and belong in
    /// <c>docs/MULTIPLAYER_D3_PREREGISTRATION.md</c>, declared before the first counted run like
    /// every other number in this project's evidence discipline. A default written into this
    /// struct would be a threshold nobody preregistered, which is the shape of a post-hoc choice
    /// even when it is not one.</para>
    /// </summary>
    public readonly struct CorrectionThresholds
    {
        /// <summary>D-3 M3: the fourth and last of the bundle's pre-declared <c>const</c> atoms.</summary>
        public const ushort CurrentSchemaVersion = 1;

        /// <summary>Metres. Above this, correct with a decaying presentation offset.</summary>
        public readonly float SoftPositionMetres;

        /// <summary>
        /// Metres. At or above this, snap without smoothing. Validated against
        /// <see cref="CorrectionBudgets.FrozenHardCorrectionMetres"/>, which is the frozen B1
        /// allowance and therefore a ceiling this may sit below but never above.
        /// </summary>
        public readonly float HardPositionMetres;

        /// <summary>m/s. Above this, correct with a decaying presentation offset.</summary>
        public readonly float SoftVelocityMetresPerSecond;

        /// <summary>
        /// m/s. At or above this, snap.
        ///
        /// <para>Velocity has its own thresholds because position error is an integral of velocity
        /// error: a large velocity disagreement with a still-small position disagreement is the
        /// EARLIEST moment the divergence is detectable, and correcting there costs a smaller
        /// visible jump than waiting for the position to catch up.</para>
        /// </summary>
        public readonly float HardVelocityMetresPerSecond;

        /// <summary>
        /// Ticks over which a soft correction's presentation offset decays to zero. §C2's tick,
        /// never a wall-clock duration — a decay expressed in seconds drifts against the tick rate
        /// the correction was measured in.
        /// </summary>
        public readonly byte SoftBlendTicks;

        /// <summary>
        /// Metres. Ceiling on the presentation offset. Validated at or above
        /// <see cref="HardPositionMetres"/>, because every error a soft correction can carry is by
        /// definition below the hard threshold, and an offset cap under it would clip exactly the
        /// corrections it exists to smooth.
        ///
        /// <para>The cap exists at all so that a bug in the offset accumulator produces a bounded
        /// visual artefact instead of an avatar rendered a kilometre from its own simulation.</para>
        /// </summary>
        public readonly float MaxPresentationOffsetMetres;

        public CorrectionThresholds(
            float softPositionMetres,
            float hardPositionMetres,
            float softVelocityMetresPerSecond,
            float hardVelocityMetresPerSecond,
            byte softBlendTicks,
            float maxPresentationOffsetMetres)
        {
            SoftPositionMetres = softPositionMetres;
            HardPositionMetres = hardPositionMetres;
            SoftVelocityMetresPerSecond = softVelocityMetresPerSecond;
            HardVelocityMetresPerSecond = hardVelocityMetresPerSecond;
            SoftBlendTicks = softBlendTicks;
            MaxPresentationOffsetMetres = maxPresentationOffsetMetres;
        }

        public StateValidationResult Validate()
        {
            if (!Positive(SoftPositionMetres) || !Positive(HardPositionMetres) ||
                !Positive(SoftVelocityMetresPerSecond) || !Positive(HardVelocityMetresPerSecond) ||
                !Positive(MaxPresentationOffsetMetres))
                return StateValidationResult.Invalid("correction.threshold_not_positive_finite");

            if (SoftPositionMetres >= HardPositionMetres)
                return StateValidationResult.Invalid("correction.position_soft_not_below_hard");
            if (SoftVelocityMetresPerSecond >= HardVelocityMetresPerSecond)
                return StateValidationResult.Invalid("correction.velocity_soft_not_below_hard");

            if (HardPositionMetres > CorrectionBudgets.FrozenHardCorrectionMetres)
                return StateValidationResult.Invalid("correction.hard_position_exceeds_frozen_allowance");

            if (SoftBlendTicks == 0)
                return StateValidationResult.Invalid("correction.soft_blend_ticks_zero");
            // A blend longer than the rollback window would still be decaying an old error when
            // the next unrecoverable divergence arrives, so two corrections would be visible at
            // once and neither would be attributable.
            if (SoftBlendTicks > SimulationProtocol.MaxRollbackTicks)
                return StateValidationResult.Invalid("correction.soft_blend_exceeds_rollback");

            if (MaxPresentationOffsetMetres < HardPositionMetres)
                return StateValidationResult.Invalid("correction.offset_cap_below_hard_threshold");

            return StateValidationResult.Valid;
        }

        static bool Positive(float value) =>
            value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
    }

    /// <summary>
    /// Typed, component-level difference between the authoritative state and what the client
    /// predicted for the same tick.
    ///
    /// <para>§C6: "Diagnostics report the first differing component and its typed error values,
    /// not merely that a hash differed. A bare mismatch is undiagnosable at 60 Hz."</para>
    ///
    /// <para><b>IT IS A FIELD COMPARISON, NOT A HASH COMPARISON, and that is forced rather than
    /// preferred.</b> <c>DiagnosticStateDigest</c> cannot be compared across peers today:
    /// <see cref="PlayerMovementState.SimulationTick"/> is a per-process motor counter and is
    /// inside both <c>AppendExact</c> and <c>AppendDiagnostic</c>, so two peers that spawned on
    /// different frames disagree permanently on identical physical state. OQ-2 ruled that both
    /// hash appends STAY and the cross-peer digest comparison stays forbidden — which is what this
    /// type implements.</para>
    /// </summary>
    public readonly struct MovementDivergence
    {
        public readonly float PositionErrorMetres;
        public readonly float VelocityErrorMetresPerSecond;

        /// <summary>
        /// The discrete branch, and the one the bundle's whole attachment risk was about: there is
        /// no state between attached and airborne, so a disagreement here is a bifurcation and the
        /// trajectories separate at the rate of gravity, not at the rate of float noise.
        /// </summary>
        public readonly bool AttachedDisagrees;

        /// <summary>
        /// Tracks <see cref="AttachedDisagrees"/> exactly in the current motor
        /// (<c>_skiing = _attached</c>) and is kept separate anyway, so that decoupling them later
        /// shows up as a new disagreement rather than as silence.
        /// </summary>
        public readonly bool SkiingDisagrees;

        public readonly bool GroundedDisagrees;
        public readonly bool JettingDisagrees;
        public readonly bool DivingDisagrees;

        /// <summary>
        /// The <c>ReattachTimer &gt; 0</c> LATCH, not the timer's value. The motor reads the
        /// continuous timers through a boolean edge, so comparing the floats would fire on noise
        /// that changes no behaviour while comparing the latch fires exactly when the branch
        /// differs — the same reasoning as quantizing a predicate input rather than the state
        /// behind it.
        /// </summary>
        public readonly bool ReattachLatchDisagrees;

        /// <summary>The <c>GroundExemptTimer &gt; 0</c> latch. Same reasoning.</summary>
        public readonly bool GroundExemptLatchDisagrees;

        MovementDivergence(
            float positionErrorMetres,
            float velocityErrorMetresPerSecond,
            bool attachedDisagrees,
            bool skiingDisagrees,
            bool groundedDisagrees,
            bool jettingDisagrees,
            bool divingDisagrees,
            bool reattachLatchDisagrees,
            bool groundExemptLatchDisagrees)
        {
            PositionErrorMetres = positionErrorMetres;
            VelocityErrorMetresPerSecond = velocityErrorMetresPerSecond;
            AttachedDisagrees = attachedDisagrees;
            SkiingDisagrees = skiingDisagrees;
            GroundedDisagrees = groundedDisagrees;
            JettingDisagrees = jettingDisagrees;
            DivingDisagrees = divingDisagrees;
            ReattachLatchDisagrees = reattachLatchDisagrees;
            GroundExemptLatchDisagrees = groundExemptLatchDisagrees;
        }

        /// <summary>
        /// Any disagreement that sends the two peers down different code paths next tick.
        ///
        /// <para>Deliberately EXCLUDES <see cref="JettingDisagrees"/> and
        /// <see cref="DivingDisagrees"/>, which are outputs of the current tick's input and
        /// re-derive from the next command rather than latching — including them would count a
        /// one-tick input-timing difference as a bifurcation. Asserted by
        /// <c>D3CorrectionPolicyTests.BranchDisagreementExcludesNonLatchingFlags</c>, so the
        /// exclusion is a tested decision and not an omission.</para>
        /// </summary>
        public bool AnyBranchDisagreement =>
            AttachedDisagrees || SkiingDisagrees || GroundedDisagrees ||
            ReattachLatchDisagrees || GroundExemptLatchDisagrees;

        /// <summary>
        /// Measure authoritative against predicted. Both must already have passed
        /// <see cref="PlayerMovementState.Validate"/>; this does no finiteness checking of its own,
        /// because the only correct response to a non-finite authoritative state is to reject the
        /// correction at the codec.
        ///
        /// <para>Magnitudes are accumulated in <c>double</c> and returned as <c>float</c>. At the
        /// map scale in play a float difference of two large coordinates loses precision in the
        /// millimetres, which is the same order as the divergence being measured.</para>
        /// </summary>
        public static MovementDivergence Measure(
            in PlayerMovementState authoritative,
            in PlayerMovementState predicted)
        {
            return new MovementDivergence(
                Magnitude(authoritative.Position, predicted.Position),
                Magnitude(authoritative.Velocity, predicted.Velocity),
                authoritative.Attached != predicted.Attached,
                authoritative.Skiing != predicted.Skiing,
                authoritative.WasGrounded != predicted.WasGrounded,
                authoritative.Jetting != predicted.Jetting,
                authoritative.Diving != predicted.Diving,
                (authoritative.ReattachTimer > 0f) != (predicted.ReattachTimer > 0f),
                (authoritative.GroundExemptTimer > 0f) != (predicted.GroundExemptTimer > 0f));
        }

        static float Magnitude(SimVec3 a, SimVec3 b)
        {
            double dx = (double)a.X - b.X;
            double dy = (double)a.Y - b.Y;
            double dz = (double)a.Z - b.Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
    }

    /// <summary>
    /// What reconciliation decided, and the machine-readable reason it decided it. Ground rule G3:
    /// no bundle returns a bare <c>false</c>.
    ///
    /// <para>Every field here has a destination in the registered <c>correction_applied</c> trace
    /// row (<c>blend, ev, magnitude, reason, t, tick</c>): <see cref="Kind"/> → <c>blend</c>,
    /// <see cref="ErrorMagnitude"/> → <c>magnitude</c>, <see cref="Code"/> → <c>reason</c>, via
    /// <see cref="SimDiagnosticCodes.ToRegisteredCode"/>.</para>
    /// </summary>
    public readonly struct CorrectionDecision
    {
        /// <summary>
        /// False only when the correction was refused outright — a malformed payload, or state
        /// that failed validation. A refused correction changes nothing and the client keeps
        /// predicting on its own state.
        /// </summary>
        public readonly bool IsAccepted;

        public readonly CorrectionKind Kind;
        public readonly SimDiagnosticCode Code;

        /// <summary>
        /// The magnitude that triggered the decision, in the units of whatever triggered it —
        /// metres for a position trigger, m/s for velocity, and the position error for a branch or
        /// replayability trigger, because that is the number a reader wants next. Zero for
        /// <see cref="CorrectionKind.None"/>.
        /// </summary>
        public readonly float ErrorMagnitude;

        /// <summary>
        /// Which component diverged. Supplied by the caller rather than hard-coded, because
        /// <c>PlayerMotorStateAdapter.StableComponentType</c> lives in <c>Tarsiege.Runtime</c> and
        /// §C1's dependency direction is one-way: Simulation may not name it.
        /// </summary>
        public readonly ComponentTypeId Component;

        public CorrectionDecision(
            bool isAccepted,
            CorrectionKind kind,
            SimDiagnosticCode code,
            float errorMagnitude,
            ComponentTypeId component)
        {
            IsAccepted = isAccepted;
            Kind = kind;
            Code = code;
            ErrorMagnitude = errorMagnitude;
            Component = component;
        }

        public bool RequiresRestore => IsAccepted && Kind != CorrectionKind.None;
        public bool IsHardSnap => IsAccepted && Kind == CorrectionKind.HardSnap;
    }

    /// <summary>
    /// The correction ladder: one pure function from a measured divergence to a decision.
    ///
    /// <para>PURE ON PURPOSE. No clock, no state, no physics, no allocation. Every rule D-3 is
    /// judged on is decidable in EditMode from a struct literal, so the ladder can be tested
    /// exhaustively without a scene — and a rule that is only reachable through a PlayMode
    /// scenario is a rule that gets tested once.</para>
    ///
    /// <para><b>THIS LADDER OWNS THE ESCALATION DECISION. <see cref="ReconciliationPlanner"/> DOES
    /// NOT.</b> (Frontier review 2026-08-07, condition C-D3-4; the same paragraph appears at
    /// <see cref="ReconciliationPlanner.Plan"/>, and neither file may state it alone.) The package
    /// once contradicted itself here: this ladder ESCALATES a history gap, an over-deep rollback
    /// and a sequence mismatch into a <b>hard snap</b>, while the planner REFUSED on the same three
    /// conditions — leaving the owner diverged with a coded excuse. <b>Escalate, never strand</b>
    /// is the ruling, and it is sound structurally rather than stylistically: the correction
    /// carries a <b>complete</b> <c>MovementState</c>, so a snap always converges. There is no
    /// input this ladder can receive for which "do nothing" is a better answer than "snap". The
    /// planner is arithmetic feeding this decision — echo detection, the restore tick, the
    /// replayable count — and its only remaining refusal is malformed input.</para>
    /// </summary>
    public static class CorrectionPolicy
    {
        /// <summary>
        /// Evaluate the ladder. <b>First match wins, and the order is part of the contract</b> —
        /// <c>D3CorrectionPolicyTests.LadderOrderIsStableUnderSimultaneousTriggers</c> pins it,
        /// because a reordering would silently change which reason code the D-3 matrix attributes
        /// a failure to.
        ///
        /// <para>The order, and why it is this order:</para>
        /// <list type="number">
        /// <item><b>History gap</b> → hard snap, <see cref="SimDiagnosticCode.RollbackHistoryExhausted"/>.
        /// There is nothing to restore to. Every other test needs a predicted state to compare
        /// against, so this must be first or they read uninitialised data.</item>
        /// <item><b>Rollback depth</b> → hard snap, <see cref="SimDiagnosticCode.RollbackDepthExceeded"/>.
        /// §C2 caps rollback at 16 ticks. This is execution map §4 R2 — the frozen
        /// <c>impaired-150</c> backlog lands exactly here — so it outranks every magnitude test: a
        /// 0.2 m error 38 ticks back is still unreplayable. <b>The two rungs carry different codes
        /// on purpose</b> (OQ-5): "grow the history" and "reduce correction latency" are different
        /// operator actions and a single counter cannot tell them apart.</item>
        /// <item><b>Sequence mismatch</b> → hard snap,
        /// <see cref="SimDiagnosticCode.CorrectionSequenceMismatch"/>. The client's tick→sequence
        /// mapping disagrees with the server's, so "replay from this tick" does not mean the same
        /// thing on both sides and replaying would reproduce the divergence rather than remove
        /// it.</item>
        /// <item><b>Branch disagreement past grace</b> → hard snap,
        /// <see cref="SimDiagnosticCode.AttachmentThreshold"/>. Ranked above magnitude because a
        /// bifurcation's error is GROWING and a magnitude's is not: a 0.1 m error with the wrong
        /// attachment branch is worse than a 1.9 m error with the right one. This is also what
        /// makes the hard-snap budget the honest reporter of attachment instability.</item>
        /// <item>5-6. <b>Hard magnitude</b>, position then velocity.</item>
        /// <item>7-8. <b>Soft magnitude</b>, position then velocity.</item>
        /// <item>9. Otherwise <see cref="CorrectionKind.None"/>.</item>
        /// </list>
        ///
        /// <para>Position precedes velocity within each pair only so the reported reason is stable
        /// when both trip; neither ordering changes the resulting <see cref="CorrectionKind"/>.</para>
        /// </summary>
        /// <param name="divergence">Authoritative vs predicted at the authoritative tick.</param>
        /// <param name="thresholds">Client-local policy.</param>
        /// <param name="historyHoldsAuthoritativeTick">
        /// <c>OwnerPredictionHistory.Contains(correction.AuthoritativeTick)</c>.
        /// </param>
        /// <param name="sequenceMatchesHistory">
        /// Whether the sequence the client recorded for the authoritative tick equals
        /// <c>OwnerCorrection.LastAcceptedSequence</c>. Pass <c>true</c> when the client cannot
        /// check — it must not manufacture a mismatch it did not observe.
        /// </param>
        /// <param name="replayTickCount">
        /// <see cref="OwnerPredictionHistory.CountTicksAfter"/> for the authoritative tick.
        /// </param>
        /// <param name="branchDisagreementGraceTicks">
        /// How many consecutive ticks of branch disagreement are tolerated before escalating. Zero
        /// means escalate on the first. (B2-2 discharged the attachment quantum, so this is the
        /// only attachment knob left, and it is client-local rather than §C8 content.)
        /// </param>
        /// <param name="consecutiveBranchDisagreementTicks">
        /// How many consecutive corrections have carried a branch disagreement, THIS ONE INCLUDED.
        /// Passed in rather than counted here so the ladder stays a pure function;
        /// <see cref="OwnerReconciliationCounters"/> owns the counter.
        /// </param>
        /// <param name="component">The diverging component's stable ID.</param>
        public static CorrectionDecision Evaluate(
            in MovementDivergence divergence,
            in CorrectionThresholds thresholds,
            bool historyHoldsAuthoritativeTick,
            bool sequenceMatchesHistory,
            int replayTickCount,
            int branchDisagreementGraceTicks,
            int consecutiveBranchDisagreementTicks,
            ComponentTypeId component)
        {
            // 1 — nothing to restore to. OQ-5's split member: the history no longer holds it.
            if (!historyHoldsAuthoritativeTick)
                return Snap(SimDiagnosticCode.RollbackHistoryExhausted, divergence.PositionErrorMetres, component);

            // 2 — §C2 rollback cap. Execution map §4 R2.
            if (replayTickCount > SimulationProtocol.MaxRollbackTicks)
                return Snap(SimDiagnosticCode.RollbackDepthExceeded, divergence.PositionErrorMetres, component);

            // 3 — the two peers do not agree on what "this tick" means.
            if (!sequenceMatchesHistory)
                return Snap(SimDiagnosticCode.CorrectionSequenceMismatch, divergence.PositionErrorMetres, component);

            // 4 — bifurcation, past whatever grace is configured.
            if (divergence.AnyBranchDisagreement &&
                consecutiveBranchDisagreementTicks > branchDisagreementGraceTicks)
                return Snap(SimDiagnosticCode.AttachmentThreshold, divergence.PositionErrorMetres, component);

            // 5, 6 — hard magnitude.
            if (divergence.PositionErrorMetres >= thresholds.HardPositionMetres)
                return Snap(SimDiagnosticCode.PositionThreshold, divergence.PositionErrorMetres, component);
            if (divergence.VelocityErrorMetresPerSecond >= thresholds.HardVelocityMetresPerSecond)
                return Snap(SimDiagnosticCode.VelocityThreshold, divergence.VelocityErrorMetresPerSecond, component);

            // 7, 8 — soft magnitude.
            if (divergence.PositionErrorMetres > thresholds.SoftPositionMetres)
                return Blend(SimDiagnosticCode.PositionThreshold, divergence.PositionErrorMetres, component);
            if (divergence.VelocityErrorMetresPerSecond > thresholds.SoftVelocityMetresPerSecond)
                return Blend(SimDiagnosticCode.VelocityThreshold, divergence.VelocityErrorMetresPerSecond, component);

            // 9 — inside the band. Keep the prediction.
            return new CorrectionDecision(true, CorrectionKind.None, SimDiagnosticCode.None, 0f, component);
        }

        static CorrectionDecision Snap(SimDiagnosticCode code, float magnitude, ComponentTypeId component) =>
            new CorrectionDecision(true, CorrectionKind.HardSnap, code, magnitude, component);

        static CorrectionDecision Blend(SimDiagnosticCode code, float magnitude, ComponentTypeId component) =>
            new CorrectionDecision(true, CorrectionKind.SoftBlend, code, magnitude, component);

        /// <summary>
        /// The decision for a correction that never got as far as being evaluated — a malformed
        /// payload from the codec, or a state that failed validation. Separate from the ladder
        /// because a refusal is not a correction and must not be counted as one: folding it into
        /// the soft-correction rate would let a peer spamming garbage blow the "&lt; 2/s" budget
        /// without ever moving the avatar.
        ///
        /// <para>This is the SAME split the planner makes, from the other side: there,
        /// <c>Refuse</c> is reserved for malformed input and every recoverable condition escalates.
        /// One vocabulary, two call sites.</para>
        /// </summary>
        public static CorrectionDecision Refuse(SimDiagnosticCode code, ComponentTypeId component) =>
            new CorrectionDecision(false, CorrectionKind.None, code, 0f, component);
    }

    /// <summary>
    /// The small amount of state the pure ladder cannot hold: the consecutive branch disagreement
    /// counter that feeds rung 4, and the correction tallies the D-3 matrix reports against its
    /// budgets.
    ///
    /// <para>Kept in its own type, next to the pure function rather than inside it, so
    /// <see cref="CorrectionPolicy.Evaluate"/> stays exhaustively testable from literals while the
    /// counter still lives somewhere with an owner and a reset.</para>
    /// </summary>
    public sealed class OwnerReconciliationCounters
    {
        [SimField(SimFieldClass.DerivedCache)] int _consecutiveBranchDisagreementTicks;
        [SimField(SimFieldClass.DerivedCache)] long _softCorrections;
        [SimField(SimFieldClass.DerivedCache)] long _hardSnaps;
        [SimField(SimFieldClass.DerivedCache)] long _refusedCorrections;

        public int ConsecutiveBranchDisagreementTicks => _consecutiveBranchDisagreementTicks;
        public long SoftCorrections => _softCorrections;
        public long HardSnaps => _hardSnaps;
        public long RefusedCorrections => _refusedCorrections;

        /// <summary>
        /// Advance the branch counter for one incoming correction, <b>before</b> the ladder runs —
        /// rung 4 compares the counter INCLUDING the current tick against the grace window, so a
        /// grace of 0 must produce an immediate snap on the first disagreement.
        /// </summary>
        public int ObserveBranchState(bool disagrees)
        {
            _consecutiveBranchDisagreementTicks = disagrees
                ? _consecutiveBranchDisagreementTicks + 1
                : 0;
            return _consecutiveBranchDisagreementTicks;
        }

        /// <summary>Tally a decision after the ladder has run.</summary>
        public void Observe(in CorrectionDecision decision)
        {
            if (!decision.IsAccepted) { _refusedCorrections++; return; }
            switch (decision.Kind)
            {
                case CorrectionKind.SoftBlend: _softCorrections++; break;
                case CorrectionKind.HardSnap: _hardSnaps++; break;
            }
        }

        /// <summary>
        /// Clear the branch counter only. Called with <see cref="OwnerPredictionHistory.Reset"/> on
        /// hard snap, reconnect and respawn — the counter must not survive a snap, or the grace
        /// window it feeds is measured across a discontinuity it was never about.
        ///
        /// <para>Deliberately does <b>not</b> clear the tallies. Those are the numbers the D-3
        /// matrix divides by run duration to check "&lt; 2 soft corrections/s" and "&lt; 1 hard
        /// snap per 10 player-minutes"; zeroing them on every hard snap would make the hard-snap
        /// rate structurally incapable of exceeding its own budget, which is the most convenient
        /// possible bug and the hardest to notice in a green report.</para>
        /// </summary>
        public void ResetBranchCounter() => _consecutiveBranchDisagreementTicks = 0;

        /// <summary>
        /// Clear everything, including the budget tallies. Session scope only: called when a new
        /// match or a new measurement run begins, never on a correction.
        /// </summary>
        public void ResetForNewSession()
        {
            _consecutiveBranchDisagreementTicks = 0;
            _softCorrections = 0;
            _hardSnaps = 0;
            _refusedCorrections = 0;
        }
    }
}
