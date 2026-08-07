namespace Tarsiege.Simulation
{
    // ══ B2-2 DISCHARGED THE ATTACHMENT CONSTRAINT, SO THE KNOB THAT SELECTED IT IS NOT HERE ══
    //
    // The pre-B2-2 shape of this file carried `AttachmentMitigation` (enum, 3 members) and
    // `AttachmentMitigationSettings` (struct, 3 fields + 2 consts). They existed to carry ONE
    // number D-3 could not choose — the attachment quantum — and to fail construction loudly while
    // it was unknown.
    //
    // THE NUMBER ARRIVED, AND IT IS ZERO. Artifacts/b2-2-run1/grid.json and .../b2-2-run2/grid.json
    // (two runs, same decision, every substantive field byte-identical): verdict
    // `primary_supported`, quantum 0, hysteresis 0, replica_fidelity 1.0 against the pre-registered
    // 0.90 floor, tape.ballistic_detaches 2 so the branch under test actually fired. All 150 cells
    // report zero attachment flips from eps 1e-6 to 1e-2. The objective is min(quantum/2 +
    // hysteresis) and the IDENTITY candidate is admissible, so the answer is: do not quantize.
    //
    // KEEPING THE ENUM "FOR LATER" WOULD BE THE WORSE ERROR, and the reason is atoms rather than
    // tidiness: every member of a protocol-visible enum and every field of a governed struct is a
    // line of the A2-006 surface. Shipping a selector whose only admissible value is "do nothing"
    // spends surface on a decision already made — and freezes it, because enum members are
    // permanent once archived. ~9 surface lines D-3 does not spend.
    //
    // WHAT STILL NEEDS AN ANSWER, and it is NOT this type: whether a PREDICTING CLIENT sees the
    // robustness a two-run same-process sweep saw. B2-2 is one physics scene (its own §9 risk 4).
    // The review accepted that scope for D-3 with two tripwires: the D-3 matrix carries an
    // attach-edge correction-clustering counter, and B2-3's separate-process envelope must exist
    // before D-3's verdict claims its envelope. See BUNDLE_PLAN.md OQ-1.

    /// <summary>
    /// The budgets D-3 is judged against, in one place so the tests and the matrix analyzer cite
    /// the same numbers.
    ///
    /// <para>These are QUOTED, not chosen. Each carries where it came from, because a threshold
    /// whose provenance is lost gets widened the first time it fails.</para>
    ///
    /// <para>D-3 milestone M3. These three <c>const</c>s are <b>three of the eight pre-declared
    /// atoms</b> of this bundle (FINGERPRINT_LEDGER row 3). They are consts rather than tunables
    /// precisely because they must NOT be tunable: a budget you can retune when it fails is not a
    /// budget. The tunables that sit under them live in <see cref="CorrectionThresholds"/> and are
    /// passed as values, which costs nothing.</para>
    /// </summary>
    public static class CorrectionBudgets
    {
        /// <summary>
        /// Metres. The frozen allowance for maximum unexpected authoritative discontinuity, from
        /// <c>docs/MULTIPLAYER_B1_PREREGISTRATION.md</c> and quoted in
        /// <c>docs/MULTIPLAYER_B1_RESULT.md</c>: <c>impaired-150</c> failed at 4.432 m and 5.851 m
        /// against it. B2-2's grid carries the same value as <c>HardCorrectionMetres</c>.
        ///
        /// <para>It is the CEILING on the hard threshold, not the hard threshold itself —
        /// <see cref="CorrectionThresholds.HardPositionMetres"/> may be set lower and is validated
        /// against this.</para>
        /// </summary>
        public const float FrozenHardCorrectionMetres = 2.0f;

        /// <summary>
        /// Execution map D-3 Done 3: "soft corrections &lt; 2/s". A RATE, not a magnitude — it
        /// constrains the D-3 matrix report, never a runtime branch. Nothing in this assembly
        /// reads it to make a decision, and that is deliberate: a budget that throttles itself
        /// stops being a measurement of the system and becomes a measurement of the throttle.
        /// </summary>
        public const float SoftCorrectionsPerSecondCeiling = 2.0f;

        /// <summary>
        /// Execution map D-3 Done 3: "hard snaps &lt; 1 per 10 player-minutes". Also a rate.
        ///
        /// <para>This is the budget that makes prediction instability VISIBLE. Every escalation in
        /// <see cref="CorrectionPolicy.Evaluate"/> is a hard snap, so a mechanism that does not
        /// work spends this budget instead of quietly smearing a bifurcation into a blend — which
        /// is exactly what execution map §4 R2 forbids.</para>
        /// </summary>
        public const float HardSnapsPerTenPlayerMinutesCeiling = 1.0f;
    }

    /// <summary>
    /// The R25 §5 precondition-4 gate parameter, made concrete.
    ///
    /// <para><b>THE FACT IT ENCODES.</b> C5 recorded, as a PLAUSIBLE note, that a death produces
    /// exactly one Health-component mismatch between authority and prediction: the owner predicts
    /// the death (<see cref="HealthState.DeathTick"/> is predicted freely and rolls back like any
    /// other SimState field) while <see cref="HealthState.DespawnCommitTick"/> is written ONLY by
    /// authority and ONLY at or before the confirmation frontier. So for the interval between the
    /// two, the predicted and authoritative Health states legitimately differ in exactly one
    /// field, on exactly one entity, once per death.</para>
    ///
    /// <para><b>IT IS A THRESHOLD, NOT A SUPPRESSION</b>, and the distinction is the whole point.
    /// A gate that tolerates "some" Health mismatches around a death tolerates the defect too. A
    /// SECOND mismatch on the same death is a real divergence and is still reported —
    /// <see cref="StateHashMismatchAllowance"/> returns the exact count that is expected, and the
    /// caller compares rather than ignores.</para>
    ///
    /// <para><b>WHY A PROPERTY AND NOT A <c>const</c>.</b> A <c>const</c> under
    /// <c>Assets/Scripts/Simulation/</c> is an A2-006 protocol-surface atom whose VALUE is
    /// hashed. This bundle pre-declared eight atoms and this is not one of them; a ninth appearing
    /// here would be exactly the "unexplained line" the fingerprint ledger exists to catch. The
    /// same reasoning already governs <c>CommandAcceptanceWindow.Default</c>'s literals, which are
    /// constructor arguments in a static property for this reason.</para>
    /// </summary>
    public static class CorrectionGates
    {
        /// <summary>
        /// How many Health-component mismatches a correction gate must EXPECT for one entity that
        /// died and has not yet had its despawn committed. Exactly one — the
        /// <see cref="HealthState.DespawnCommitTick"/> field itself.
        /// </summary>
        public static int ExpectedHealthMismatchesPerDeath => 1;

        /// <summary>
        /// The allowance a correction-magnitude gate applies to one entity's Health component,
        /// given that entity's authoritative Health state.
        ///
        /// <para>Returns <see cref="ExpectedHealthMismatchesPerDeath"/> only while the entity is
        /// in the window the allowance is about: <b>died, despawn not yet committed</b>. Outside
        /// that window it returns 0 — before the death there is nothing to disagree about, and
        /// after the commit both peers hold the same two ticks. An allowance that applied
        /// unconditionally would excuse a Health divergence at any time, which is a permanent
        /// blind spot bought to cover a bounded one.</para>
        ///
        /// <para>The landed invariants this leans on are asserted by
        /// <see cref="HealthState.Validate"/>, not re-derived here: a commit implies a death
        /// (<c>health.commit_without_death</c>), and a commit never precedes its death
        /// (<c>health.commit_before_death</c>).</para>
        /// </summary>
        public static int StateHashMismatchAllowance(in HealthState authoritative)
        {
            bool died = authoritative.DeathTick != 0UL;
            bool committed = authoritative.DespawnCommitTick != 0UL;
            return died && !committed ? ExpectedHealthMismatchesPerDeath : 0;
        }
    }

    /// <summary>
    /// Everything D-3 needs to configure, composed from the §C8 half and the local half.
    ///
    /// <para>ONE HALF NOW, NOT TWO. The attachment half is deleted above — B2-2 discharged the
    /// constraint it existed to carry — and with it goes the content-hash payload it used to
    /// write. What remains is local-only correction tuning, which does not enter the content hash
    /// and <b>must not</b>: a correction threshold is a client-side comfort decision, and two peers
    /// may legitimately hold different ones without disagreeing about any authoritative fact.</para>
    /// </summary>
    public readonly struct OwnerPredictionTuning
    {
        public readonly CorrectionThresholds Corrections;

        public OwnerPredictionTuning(in CorrectionThresholds corrections)
        {
            Corrections = corrections;
        }

        /// <summary>
        /// Called once when the match config is built, never per tick: a per-tick validation of
        /// immutable configuration is a cost with no possible finding.
        /// </summary>
        public StateValidationResult Validate() => Corrections.Validate();
    }
}
