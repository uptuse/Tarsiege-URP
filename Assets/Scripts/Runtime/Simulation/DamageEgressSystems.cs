using System;
using System.Collections.Generic;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// C5 milestone 4 — opens the damage egress window with the EXECUTING tick.
    ///
    /// <para>Stage 1, order <see cref="short.MinValue"/>: before command ingest, and
    /// therefore before movement substeps (fall damage), before weapons and before
    /// projectiles — every stage that can reach <c>Health.ApplyDamage</c> inside the tick.
    /// The value stamped is <c>context.Time.Tick</c>, which is
    /// <c>SimulationHost.Advance</c>'s <c>candidateTick = _tick.Next()</c>: the tick being
    /// executed, not the last one committed.</para>
    /// </summary>
    public sealed class DamageEgressWindowSystem : ISimSystem
    {
        public const uint SystemId = 22;

        [SimField(SimFieldClass.SimConfig)]
        readonly SimulationDamageEgress _egress;

        public DamageEgressWindowSystem(SimulationDamageEgress egress) =>
            _egress = egress ?? throw new ArgumentNullException(nameof(egress));

        public uint StableSystemId => SystemId;
        public SimStage Stage => SimStage.AcceptAndValidateCommands;
        public short OrderWithinStage => short.MinValue;

        public void Tick(in SimContext context) => _egress.OpenTick(context.Time.Tick);
    }

    /// <summary>
    /// C5 milestone 4 — the death-state system, in the stage that has carried its name
    /// since the pipeline was sealed and had nothing registered in it
    /// (<see cref="SimStage.DamageImpulseAndDeathState"/> = 7).
    ///
    /// <para><b>What it does, and what it deliberately does not.</b> The death LATCH is
    /// layer 1 and happens inside <c>Health.ApplyDamage</c> on the transition, not here — a
    /// latch deferred to the next stage would record <c>DeathTick</c> as the tick AFTER the
    /// kill, corrupting <c>DeathCommitment.CanCommitDespawn</c>'s frontier comparison and
    /// <c>IsRollbackTargetLegal</c> (MIGRATION_PLAN §6 rejected alternative (C)). What
    /// happens here is the half that is NOT reversible: the authority's despawn commit, at
    /// the frontier, through <c>DeathCommitment.CanCommitDespawn</c> and nowhere else.</para>
    ///
    /// <para><b>The despawn-on-commit policy is <c>Health.destroyOnDeath</c></b> (F17's
    /// recommended reading, applied rather than restated): an entity whose policy is to stay
    /// in the world at 0 hp — every player avatar, every repairable generator and switch —
    /// has no despawn to commit, so committing one would make its revive impossible
    /// (<c>DeathCommitment.ClearDeath</c> refuses after a commit, by design). That is not a
    /// special case bolted on: it is what the field already means on all twelve prefabs
    /// that serialize it.</para>
    ///
    /// <para>It also CLOSES the egress window, after the last stage that can produce damage
    /// and before <see cref="SimStage.CommitConfirmedEffects"/> drains it. Order is
    /// <see cref="short.MaxValue"/> so anything a later bundle registers in stage 7 still
    /// runs inside an open window.</para>
    /// </summary>
    public sealed class DeathStateCommitSystem : ISimSystem
    {
        public const uint SystemId = 23;

        [SimField(SimFieldClass.SimConfig)]
        readonly SimulationDamageEgress _egress;
        [SimField(SimFieldClass.SimConfig)]
        readonly IConfirmationFrontier _frontier;

        [SimField(SimFieldClass.Presentation)]
        long _committedDespawns;
        [SimField(SimFieldClass.Presentation)]
        long _deadUncommitted;

        public DeathStateCommitSystem(
            SimulationDamageEgress egress, IConfirmationFrontier frontier)
        {
            _egress = egress ?? throw new ArgumentNullException(nameof(egress));
            _frontier = frontier;
        }

        public uint StableSystemId => SystemId;
        public SimStage Stage => SimStage.DamageImpulseAndDeathState;
        public short OrderWithinStage => short.MaxValue;

        /// <summary>Despawn commits latched since bind. Read by the live evidence runs.</summary>
        public long CommittedDespawnCount => _committedDespawns;

        /// <summary>
        /// Dead bound entities that were NOT committed on the most recent tick — the
        /// avatars and repairables whose policy keeps them in the world. Nonzero here with
        /// zero commits is the ordinary shape, not a stall.
        /// </summary>
        public long DeadUncommittedCount => _deadUncommitted;

        public void Tick(in SimContext context)
        {
            try
            {
                // A replayed tick may not commit: a commit is layer 3 and layer 3 never
                // happens during replay (§C5). Predicting peers commit nothing at all —
                // the despawn is the authority's decision, which is what makes the
                // predicted death reversible on their side.
                if (context.IsReplay || context.Authority != SimulationAuthority.Server) return;

                SimTick frontier = _frontier != null
                    ? _frontier.LastAcknowledgedTick
                    : context.Time.Tick;
                if (frontier > context.Time.Tick) frontier = context.Time.Tick;

                long dead = 0;
                IReadOnlyList<ulong> entities = _egress.BoundEntitiesAscending;
                for (int i = 0; i < entities.Count; i++)
                {
                    if (!_egress.TryGetBound(entities[i], out Health health) || health == null)
                        continue;
                    if (!health.IsDead) continue;
                    if (health.TryCommitDespawn(frontier, out _)) _committedDespawns++;
                    else dead++;
                }

                _deadUncommitted = dead;
            }
            finally
            {
                // Closed whatever happened above: a window left open would let the next
                // frame's out-of-tick damage report a stale tick as if it were live.
                _egress.CloseTick();
            }
        }
    }
}
