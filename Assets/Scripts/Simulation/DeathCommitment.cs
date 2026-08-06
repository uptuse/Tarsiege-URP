// C5 milestone 1b. Pure policy over HealthState: no state, no allocation, no clock.
//
// THE CLAIM THIS FILE EXISTS TO MAKE ATTACKABLE. C5 predicts death — a client that must
// wait for authority before showing a kill feels like a different game — so death is
// layer 1 (a deterministic mutation, rolled back like any other) while the DESPAWN that
// makes it irreversible is layer 3 (committed, never during replay). The safety argument:
//
//   A rollback never targets a tick before the confirmation frontier (§C5: an effect
//   becomes eligible to commit at the last acked authoritative tick; §C2 bounds the
//   rollback window at MaxRollbackTicks BEHIND THE LATEST, not behind the frontier).
//   A despawn commits only at or before the frontier. Therefore no rollback can require
//   un-despawning an entity.
//
// Prose does not fail a build. This file is that paragraph as one pure predicate, and
// C5DeathCommitmentTests.RollbackCannotCrossACommittedDespawn is the test that tries to
// break it. If it can be made to fail, C5's premise is wrong, and EditMode is a much
// better place to learn that than a divergence report from a live match.
//
// WHY IT IS NOT PART OF HealthState: that struct is serialized and every byte of it is
// protocol. This is policy with no wire representation, so it can be tightened later
// without moving a codec. It declares NO constant and moves the A2-006 surface by zero
// lines — see docs/proposed/phase-c5/FINGERPRINT_LEDGER.md entry 3.
//
// ON `DeathTick != 0 => Current == 0`: deliberately NOT an invariant. Health.Repair
// raises Current above zero BEFORE the revive threshold clears the death, so a generator
// repaired to 10% legitimately holds a latched death and positive health at once, and
// every repairable object subscribes to Revived rather than Changed. Forcing the coupling
// would throw on the landed revive path. THIS FILE THEREFORE PRESCRIBES: IsAlive stays
// `Current > 0f` and must NOT become `!IsDead`; the two predicates deliberately disagree
// during the repair window, and the coupling belongs to the transitions below.

using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// Whether a despawn may be committed, and whether a rollback target is legal given
    /// what has already been committed. Pure: no state, no allocation, no clock.
    /// </summary>
    public static class DeathCommitment
    {
        /// <summary>
        /// Authority may commit a despawn for a dead entity when the death is at or
        /// behind the confirmation frontier.
        ///
        /// <para>Three refusals, each for its own reason:</para>
        /// <list type="bullet">
        /// <item><b>Not dead.</b> A despawn commit for a live entity is a caller bug, not
        /// a race — nothing in the tick can produce it.</item>
        /// <item><b>Ahead of the frontier.</b> This is the safety property. Committing a
        /// death that is still inside the rollback window is precisely the thing that
        /// would make a rollback require un-despawning.</item>
        /// <item><b>Already committed.</b> Idempotence, not an error: a retransmitted or
        /// replayed commit is normal, and the caller distinguishes "no work" from
        /// "refused" by the code rather than by a bool.</item>
        /// </list>
        /// </summary>
        public static bool CanCommitDespawn(
            in HealthState state, SimTick frontier, out string code)
        {
            if (state.DeathTick == 0UL)
            {
                code = "death.not_dead";
                return false;
            }
            if (state.DespawnCommitTick != 0UL)
            {
                code = "death.already_committed";
                return false;
            }
            if (state.DeathTick > frontier.Value)
            {
                code = "death.ahead_of_frontier";
                return false;
            }
            code = string.Empty;
            return true;
        }

        /// <summary>
        /// The invariant, stated from the rollback side: a rollback target must not be
        /// earlier than any committed despawn.
        ///
        /// <para>This should be UNREACHABLE in a correct system — the frontier already
        /// bounds both sides — which is exactly why it is worth asserting. An assertion
        /// that can only fire when another invariant has already broken is a tripwire, and
        /// a tripwire that never fires costs nothing.</para>
        /// </summary>
        public static bool IsRollbackTargetLegal(
            in HealthState state, SimTick rollbackTarget, out string code)
        {
            if (state.DespawnCommitTick != 0UL &&
                rollbackTarget.Value < state.DespawnCommitTick)
            {
                code = "death.rollback_crosses_commit";
                return false;
            }
            code = string.Empty;
            return true;
        }

        /// <summary>
        /// Latch a death at <paramref name="tick"/>. Idempotent under replay: re-executing
        /// the lethal tick must not move the latch, or the exact-state hash of a replayed
        /// tick would differ from its first execution and every rollback would report a
        /// divergence it caused itself.
        /// </summary>
        public static HealthState LatchDeath(in HealthState state, SimTick tick)
        {
            if (tick.Value == 0UL)
                throw new ArgumentOutOfRangeException(
                    nameof(tick), "tick 0 is the 'alive' sentinel and cannot be a death tick");

            HealthState next = state;
            if (next.DeathTick == 0UL) next.DeathTick = tick.Value;
            return next;
        }

        /// <summary>
        /// Clear a death on revive. Refuses once the despawn is committed: at that point
        /// the entity is gone, and "revive the despawned" is a lifecycle spawn, not a
        /// health change. Returning the state unchanged rather than throwing keeps
        /// <c>Health.Repair</c>'s existing shape — it repairs what it can and says nothing.
        /// </summary>
        public static HealthState ClearDeath(in HealthState state, out string code)
        {
            if (state.DespawnCommitTick != 0UL)
            {
                code = "death.already_committed";
                return state;
            }
            HealthState next = state;
            next.DeathTick = 0UL;
            code = string.Empty;
            return next;
        }
    }
}
