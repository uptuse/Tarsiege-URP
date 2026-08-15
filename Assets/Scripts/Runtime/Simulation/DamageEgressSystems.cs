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

        /// <summary>
        /// D-3 M4: the window now also carries WHETHER THIS PEER OWNS REMOVAL. The pipeline
        /// is the only thing that knows both facts at once, and it already tells
        /// <c>Health</c> the tick — telling it the authority on the same call keeps the
        /// answer from being re-derived (wrongly, from a host global) inside
        /// <c>Health.ApplyDamage</c>. The predicate is exactly
        /// <c>DespawnExecutionSystem</c>'s own guard, written once and read twice.
        /// </summary>
        public void Tick(in SimContext context) => _egress.OpenTick(
            context.Time.Tick,
            !context.IsReplay && context.Authority == SimulationAuthority.Server);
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
                    if (health.TryCommitDespawn(frontier, out _))
                    {
                        _egress.RequireFinalState(new EntityId(entities[i]));
                        _committedDespawns++;
                    }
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


    /// <summary>
    /// D-8's production bridge between the commit drain and removal. It advances
    /// every committed death through the CommittedEffects ordinal only after
    /// CommitAdapterSystem (order 0) completed successfully.
    /// </summary>
    public sealed class LifecycleCommittedEffectsSystem : ISimSystem
    {
        public const uint SystemId = 35;

        [SimField(SimFieldClass.SimConfig)]
        readonly SimulationDamageEgress _egress;

        [SimField(SimFieldClass.Presentation)]
        long _completedEntities;

        public LifecycleCommittedEffectsSystem(SimulationDamageEgress egress) =>
            _egress = egress ?? throw new ArgumentNullException(nameof(egress));

        public uint StableSystemId => SystemId;
        public SimStage Stage => SimStage.CommitConfirmedEffects;
        public short OrderWithinStage => 1;
        public long CompletedEntityCount => _completedEntities;

        public void Tick(in SimContext context)
        {
            if (context.IsReplay || context.Authority != SimulationAuthority.Server) return;

            IReadOnlyList<ulong> entities = _egress.BoundEntitiesAscending;
            for (int i = 0; i < entities.Count; i++)
            {
                var entity = new EntityId(entities[i]);
                if (!_egress.TryGetBound(entities[i], out Health health) || health == null ||
                    health.DespawnCommitTick.Value == 0UL ||
                    _egress.HasCompletedDespawn(entity))
                    continue;

                _egress.RequireCommittedEffects(entity);
                _completedEntities++;
            }
        }
    }

    /// <summary>
    /// D-3 M4 — DESPAWN EXECUTION, the second half of the F17 pair, and the system R27 §2(c)
    /// has been waiting for since R27bis declared the ordering dormant.
    ///
    /// <para><b>Why a new system rather than a line in <c>DeathStateCommitSystem</c>.</b>
    /// The commit is decided at <see cref="SimStage.DamageImpulseAndDeathState"/> (7) and
    /// R27 §2(c) requires the commit DRAIN to precede the removal. The drain is
    /// <c>CommitAdapterSystem</c> at <see cref="SimStage.CommitConfirmedEffects"/> (11).
    /// Moving the death-state system down to 11 is determinism-visible and R27bis refuses
    /// it outright, so the removal moves UP to 11 instead, ordered after the drain by
    /// <see cref="OrderWithinStage"/> = <see cref="short.MaxValue"/> against the adapter's 0.
    /// <c>SimPipeline</c> sorts by (Stage, OrderWithinStage, StableSystemId), so that
    /// ordering is data, not a registration accident — and
    /// <c>D3DespawnExecutionTests.TheCommitDrainSchedulesStrictlyBeforeDespawnExecution</c>
    /// pins it.</para>
    ///
    /// <para><b>The one-tick lag is the design, not a delay to be optimised away.</b> A
    /// death at tick D is latched at stage 7 of D. The frontier that stage 7 compares
    /// against is written at stage 11 — of the PREVIOUS tick — so the commit lands at stage
    /// 7 of D+1 and the removal at stage 11 of D+1. A lifecycle-owned victim therefore
    /// outlives its own death report by exactly the interval the design intends (R27 §2(c)),
    /// and no test may assume a same-tick despawn.</para>
    ///
    /// <para><b>What it does NOT do.</b> It never decides. <c>Health.TryExecuteCommittedDespawn</c>
    /// refuses unless <c>DespawnCommitTick</c> is already set, and only
    /// <c>DeathStateCommitSystem</c> sets it, and only at or behind the frontier. This
    /// system is the hand, never the judgement — which is why its authority guard is a copy
    /// of the commit system's rather than a weaker one: a predicting peer that executed its
    /// own despawns would be making an irreversible decision it does not own (C-D3-8).</para>
    /// </summary>
    public sealed class DespawnExecutionSystem : ISimSystem
    {
        public const uint SystemId = 31;

        [SimField(SimFieldClass.SimConfig)]
        readonly SimulationDamageEgress _egress;

        /// <summary>
        /// Scratch, because removal unbinds: <c>Health.OnDisable</c> calls
        /// <c>UnbindHealth</c>, which mutates the very list
        /// <see cref="SimulationDamageEgress.BoundEntitiesAscending"/> hands back. Collected
        /// first, executed second — and reused rather than allocated per tick.
        /// </summary>
        [SimField(SimFieldClass.TickScratch)]
        readonly List<Health> _due = new List<Health>();

        [SimField(SimFieldClass.Presentation)]
        long _executedDespawns;

        public DespawnExecutionSystem(SimulationDamageEgress egress) =>
            _egress = egress ?? throw new ArgumentNullException(nameof(egress));

        public uint StableSystemId => SystemId;
        public SimStage Stage => SimStage.CommitConfirmedEffects;
        public short OrderWithinStage => short.MaxValue;

        /// <summary>Bodies removed by the committed-despawn path since bind. Diagnostic.</summary>
        public long ExecutedDespawnCount => _executedDespawns;

        public void Tick(in SimContext context)
        {
            // The same guard, in the same words, as DeathStateCommitSystem: removal is the
            // authority's act, and a replayed tick re-executes a removal that already
            // happened. C-D3-8 pins that this stays load-bearing.
            if (context.IsReplay || context.Authority != SimulationAuthority.Server) return;

            _due.Clear();
            IReadOnlyList<ulong> entities = _egress.BoundEntitiesAscending;
            for (int i = 0; i < entities.Count; i++)
            {
                if (!_egress.TryGetBound(entities[i], out Health health) || health == null)
                    continue;
                if (health.DespawnCommitTick.Value == 0UL ||
                    _egress.HasCompletedDespawn(new EntityId(entities[i]))) continue;
                _due.Add(health);
            }

            for (int i = 0; i < _due.Count; i++)
            {
                Health health = _due[i];
                if (health == null) continue;
                var entity = new EntityId(health.BoundEntity);
                _egress.RequireDespawn(entity);
                if (!health.TryExecuteCommittedDespawn())
                    throw new InvalidOperationException(
                        $"D-8 authorized despawn but entity {entity.Value} refused removal.");
                _executedDespawns++;
            }

            // Never hold a body reference between ticks: the objects in here are on their
            // way to being destroyed, and a retained one would be a fake-null next tick.
            _due.Clear();
        }
    }
}
