namespace Tarsiege.Simulation
{
    /// <summary>
    /// Decision + history → **what to restore and what to replay**. Pure arithmetic over ticks: no
    /// engine, no physics, no clock, no allocation, and — deliberately — no ability to perform the
    /// rollback it plans.
    ///
    /// <para><b>WHY A PLAN OBJECT AND NOT A ROLLBACK METHOD.</b> The thing that actually restores
    /// state is engine-coupled (it walks <c>IComponentStateAdapter</c>s and re-steps
    /// <c>PlayerMotor</c>), and the thing that decides is arithmetic. Separating them is what makes
    /// the decision unit-testable in EditMode without a scene — the same split B2-2 used, for the
    /// same reason. A plan that cannot execute itself also cannot half-execute itself.</para>
    ///
    /// <para><b>FOUR OUTCOMES, AND THEY ARE NOT SYMMETRIC.</b> <see cref="ShouldReplay"/> and
    /// <see cref="ShouldSnap"/> are both *do something*; a plain no-op is convergence, the common
    /// case; <see cref="IsRefusal"/> means the input was not a correction at all. See
    /// <see cref="ReconciliationPlanner.Plan"/> for who owns which decision.</para>
    ///
    /// <para>D-3 milestone M1. <b>Zero protocol atoms</b>: this is a plain readonly struct that
    /// appears in no <c>state_struct</c> row of <c>Tools/boundary/a2/config.tsv</c> and is never
    /// serialised. It is a local decision object; the moment anyone proposes putting one on the
    /// wire it becomes a governed struct with a literal ByteSize and a golden, like
    /// <c>OwnerCorrection</c>. It declares no <c>const</c> and no enum — deliberately, since an
    /// enum for the four outcomes would cost an <c>enumdecl</c> plus four <c>enumv</c> atoms to
    /// express what three bools already express.</para>
    /// </summary>
    public readonly struct ReconciliationPlan
    {
        /// <summary>The tick to restore captured state to. Meaningless unless <see cref="ShouldReplay"/>.</summary>
        public readonly uint RestoreTick;

        /// <summary>
        /// How many ticks are re-simulated after the restore: exactly the count of history slots
        /// strictly newer than <see cref="RestoreTick"/> that the owner still holds commands for.
        /// </summary>
        public readonly int ReplayTicks;

        /// <summary>Restore to <see cref="RestoreTick"/> and re-run <see cref="ReplayTicks"/> ticks.</summary>
        public readonly bool ShouldReplay;

        /// <summary>
        /// Take the correction's authoritative state wholesale — there is nothing replayable to
        /// converge from. Always carries a <see cref="Reason"/>.
        /// </summary>
        public readonly bool ShouldSnap;

        /// <summary>
        /// The input was not a correction (malformed payload, self-contradictory history bounds).
        /// Always carries a <see cref="Reason"/>. Distinct from a no-op: a refusal must never be
        /// counted as a correction, or a peer spamming garbage blows the correction-rate budget
        /// without ever moving an avatar.
        /// </summary>
        public readonly bool IsRefusal;

        /// <summary>
        /// The coded reason for a snap or a refusal; <c>None</c> otherwise. Ground rule G3: no
        /// bundle returns a bare <c>false</c>, and a reconciliation that silently declines is
        /// indistinguishable from one that converged.
        /// </summary>
        public readonly SimDiagnosticCode Reason;

        ReconciliationPlan(uint restoreTick, int replayTicks, bool shouldReplay, bool shouldSnap,
                           bool isRefusal, SimDiagnosticCode reason)
        {
            RestoreTick = restoreTick;
            ReplayTicks = replayTicks;
            ShouldReplay = shouldReplay;
            ShouldSnap = shouldSnap;
            IsRefusal = isRefusal;
            Reason = reason;
        }

        public static ReconciliationPlan Replay(uint restoreTick, int replayTicks) =>
            new ReconciliationPlan(restoreTick, replayTicks, true, false, false, SimDiagnosticCode.None);

        /// <summary>Nothing to do. NOT a failure — the common case on a converged client, and the
        /// answer to an echoed correction the owner has already folded in.</summary>
        public static ReconciliationPlan NoOp() =>
            new ReconciliationPlan(0u, 0, false, false, false, SimDiagnosticCode.None);

        /// <summary>Escalate to a hard snap, with the reason that forced it.</summary>
        public static ReconciliationPlan Snap(SimDiagnosticCode code) =>
            new ReconciliationPlan(0u, 0, false, true, false, code);

        /// <summary>
        /// Reserved for malformed input. **Not** for a correction the owner cannot replay — that
        /// escalates; see <see cref="ReconciliationPlanner.Plan"/>.
        /// </summary>
        public static ReconciliationPlan Refuse(SimDiagnosticCode code) =>
            new ReconciliationPlan(0u, 0, false, false, true, code);
    }

    /// <summary>
    /// THE PLANNER. One entry point, no state, and every outcome named.
    ///
    /// <para><b>THIS TYPE IS ARITHMETIC. `CorrectionPolicy` OWNS THE ESCALATION DECISION.</b>
    /// (Frontier review 2026-08-07, condition C-D3-4; the same paragraph appears at
    /// <c>CorrectionPolicy.Evaluate</c>, and neither file may state it alone.) The package once
    /// contradicted itself here: the policy's ladder ESCALATES a history gap, an over-deep rollback
    /// and a sequence mismatch into a <b>hard snap</b>, while this planner REFUSED on the same three
    /// conditions — leaving the owner diverged with a coded excuse. <b>Escalate, never strand</b> is
    /// the ruling, and it is sound structurally rather than stylistically: the correction carries a
    /// <b>complete</b> <c>MovementState</c>, so a snap always converges. This planner therefore
    /// computes — echo detection, the restore tick, the replayable count — and emits a
    /// <see cref="ReconciliationPlan.Snap"/> where it used to refuse. Its only remaining refusal is
    /// malformed input.</para>
    ///
    /// <para><b>THE LANDED SEAMS IT IS WRITTEN AGAINST</b> — each verified in the tree:</para>
    /// <list type="bullet">
    /// <item><b>Rollback depth is 16 and already has a code.</b>
    /// <see cref="SimulationProtocol.MaxRollbackTicks"/> = 16 and
    /// <see cref="SimDiagnosticCode.RollbackDepthExceeded"/> = 24 already exists in D-0's landed
    /// registry. This file REUSES that member and does not append a synonym — a second code for one
    /// condition splits its count in half forever. OQ-5's split landed at M3:
    /// <see cref="SimDiagnosticCode.RollbackHistoryExhausted"/> is "older than history" (grow the
    /// history) and <see cref="SimDiagnosticCode.RollbackDepthExceeded"/> is "deeper than the
    /// window" (reduce the correction latency) — two operator actions, two counters, never
    /// one.</item>
    /// <item><b>The confirmation frontier is the rollback horizon, and it has a measured trap.</b>
    /// <c>ConfirmationFrontier.LastAcknowledgedTick</c> was measured 0 forever in an offline server
    /// session, so no despawn ever committed. A planner or system that reads the frontier must treat
    /// 0 as <i>unusable</i>, not as tick zero — which is why this planner takes
    /// <paramref name="hasAppliedCorrection"/> as a flag rather than reading a sentinel tick.</item>
    /// <item><b>Event eviction is landed and is this planner's callee.</b>
    /// <c>CommittedEventLog.EvictPendingAfter(SimTick restoreTick)</c> is D-pre's phantom-kill-feed
    /// mechanism. The plan does not call it — the executor does — but
    /// <see cref="Plan"/> produces the exact <c>RestoreTick</c> that must be passed to it, and the
    /// two must never be computed twice.</item>
    /// </list>
    ///
    /// <para>D-3 milestone M1. <b>Zero protocol atoms.</b></para>
    /// </summary>
    public static class ReconciliationPlanner
    {
        /// <summary>
        /// <param name="correctionTick">the correction's <c>AuthoritativeTick</c>.</param>
        /// <param name="localTick">the owner's current predicted tick.</param>
        /// <param name="historyOldest">oldest tick the history still holds.</param>
        /// <param name="historyNewest">newest tick the history holds.</param>
        /// <param name="replayableTicks">
        /// <c>OwnerPredictionHistory.CountTicksAfter(correctionTick)</c> — how many commands the
        /// owner can actually re-apply. Passed in rather than read, so this stays allocation-free
        /// and testable without a history instance.
        /// </param>
        /// <param name="hasAppliedCorrection">
        /// whether <paramref name="lastAppliedCorrectionTick"/> means anything yet. A flag rather
        /// than a sentinel because tick 0 is a legal tick.
        /// </param>
        /// <param name="lastAppliedCorrectionTick">
        /// the authoritative tick of the last correction this owner folded in.
        /// </param>
        ///
        /// <para><b>THE ORDER IS THE CONTRACT.</b> Each rung is checked before the next, so a
        /// correction that is both an echo AND too deep reports the echo — the actionable fact. An
        /// unordered ladder reports whichever check happened to run first, which is a different
        /// answer on a different build.</para>
        ///
        /// <para><b>RUNG 1 IS WHY <paramref name="lastAppliedCorrectionTick"/> EXISTS</b>
        /// (condition C-D3-5). An <i>echo</i> — a correction at or behind one already folded in,
        /// which §C2 redundancy permits the server to send — and a <i>genuinely older</i>
        /// correction the history can no longer replay are the same arithmetic against the history
        /// alone. Without this parameter the client must choose one wrong behaviour for both:
        /// snapping on every redundant restatement, or silently dropping a real correction. With
        /// it, an echo is a no-op and a genuinely older correction escalates.</para>
        ///
        /// <para><b>AN EMPTY HISTORY IS NOT THIS TYPE'S CASE.</b> <c>OwnerPredictionHistory</c>
        /// reports <c>OldestTick == NewestTick == 0</c> when empty, and those bounds are not
        /// meaningful. The history-gap decision belongs to <c>CorrectionPolicy</c>'s first rung
        /// (<c>historyHoldsAuthoritativeTick</c>), which snaps on <c>BaselineMissing</c> before this
        /// planner is consulted. Fed empty bounds anyway, this planner escalates for every
        /// correction the owner has not simulated, which is the same answer by a longer road.</para>
        /// </summary>
        public static ReconciliationPlan Plan(
            uint correctionTick,
            uint localTick,
            uint historyOldest,
            uint historyNewest,
            int replayableTicks,
            bool hasAppliedCorrection,
            uint lastAppliedCorrectionTick)
        {
            // 0 — MALFORMED INPUT, the only surviving refusal. A negative replay count or a history
            //     whose newest is older than its oldest is not a correction the owner mishandled;
            //     it is a caller bug or a corrupt payload, and executing anything on it would be
            //     acting on arithmetic nobody can reproduce.
            if (replayableTicks < 0 || TickMath.IsBehind(historyNewest, historyOldest))
                return ReconciliationPlan.Refuse(SimDiagnosticCode.CommandRangeInvalid);

            // 1 — ECHO. The server restating a correction this owner has already folded in. Not an
            //     error and not a snap: reported as a no-op so the counters can tell "converged"
            //     from "escalated". C-D3-5.
            if (hasAppliedCorrection && !TickMath.IsAhead(correctionTick, lastAppliedCorrectionTick))
                return ReconciliationPlan.NoOp();

            // 2 — GENUINELY OLDER than everything retained: the owner cannot replay what it no
            //     longer holds, and the correction carries a complete state, so it SNAPS. This is
            //     where the old ladder refused. C-D3-4. The code is OQ-5's split member, landed at
            //     M3 — it was BaselineMissing at M1 only because the split did not exist yet, and
            //     BaselineMissing belongs to D-6's baseline path rather than to this one.
            if (TickMath.IsBehind(correctionTick, historyOldest))
                return ReconciliationPlan.Snap(SimDiagnosticCode.RollbackHistoryExhausted);

            // 3 — AHEAD of everything predicted: the server is correcting a tick this owner has not
            //     simulated. Nothing to restore to, so it snaps as well — under a distinct code,
            //     because the operator action is different (this is a clock/estimator problem, not
            //     a history-size one).
            if (TickMath.IsAhead(correctionTick, historyNewest) ||
                TickMath.IsAhead(correctionTick, localTick))
                return ReconciliationPlan.Snap(SimDiagnosticCode.CommandFuture);

            // 4 — DEPTH, against the LANDED constant, never a local literal. Both measures are
            //     checked — how far back the restore reaches, and how many ticks would be re-run —
            //     under one code, because the operator action is the same: reduce correction
            //     latency.
            int depth = TickMath.Distance(localTick, correctionTick);
            if (depth > SimulationProtocol.MaxRollbackTicks ||
                replayableTicks > SimulationProtocol.MaxRollbackTicks)
                return ReconciliationPlan.Snap(SimDiagnosticCode.RollbackDepthExceeded);

            // 5 — CONVERGED. The overwhelmingly common case, and it must be CHEAP and SILENT — a
            //     no-op that logs is a no-op nobody will leave enabled.
            if (replayableTicks == 0) return ReconciliationPlan.NoOp();

            return ReconciliationPlan.Replay(correctionTick, replayableTicks);
        }
    }
}
