using System;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege
{
    /// <summary>
    /// Resolves a stable entity identity to the live lifecycle instance that carries it.
    /// The production lifecycle backend implements this over its own active table, so
    /// commit handlers can reach presentation components without duplicating state.
    /// </summary>
    public interface IEntityInstanceResolver
    {
        bool TryResolve(EntityId entity, out IEntityLifecycleInstance instance);
    }

    /// <summary>
    /// C4 checkpoint item 5: the five concrete §C5 layer-3 translators. One handler per
    /// committed event type, each decoding its versioned
    /// <see cref="SimulationEventPayloads"/> layout and owning the presentation outputs
    /// that exist at this layer today. A refused payload returns false with the §C13
    /// code — the commit adapter escalates, because a committed effect that cannot
    /// translate is a protocol defect, not a cosmetic loss.
    ///
    /// <para>C5 changes who EMITS these events (the Health/projectile migration); it does
    /// not change what happens here. No handler subscribes to <c>Health.Died</c> — the
    /// commit channel replaces that path rather than bridging it.</para>
    /// </summary>
    public sealed class DamageDealtCommitHandler : ICommittedEventHandler
    {
        [SimField(SimFieldClass.Presentation)]
        int _appliedCount;

        public ushort EventType => SimulationEventType.DamageDealt;
        public bool IsReady => true;
        public int AppliedCount => _appliedCount;

        public bool TryApply(in SimulationEvent simulationEvent, out string rejectionCode)
        {
            if (!SimulationEventPayloads.TryDecodeDamageDealt(
                    simulationEvent.Payload.Span,
                    out SimulationEventPayloads.DamageDealtPayload payload,
                    out rejectionCode))
                return false;

            _appliedCount++;
            GameEvents.RaiseDamageDealt(
                CommittedEventPresentation.ToWorld(
                    payload.HitXMillimetres, payload.HitYMillimetres, payload.HitZMillimetres),
                payload.AmountCenti / 100f,
                payload.Lethal);
            rejectionCode = string.Empty;
            return true;
        }
    }

    public sealed class ObjectDestroyedCommitHandler : ICommittedEventHandler
    {
        [SimField(SimFieldClass.Presentation)]
        readonly IEntityInstanceResolver _resolver;
        [SimField(SimFieldClass.Presentation)]
        int _appliedCount;
        [SimField(SimFieldClass.Presentation)]
        int _retiredToleratedCount;

        public ObjectDestroyedCommitHandler(IEntityInstanceResolver resolver) =>
            _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));

        public ushort EventType => SimulationEventType.ObjectDestroyed;
        public bool IsReady => true;
        public int AppliedCount => _appliedCount;

        /// <summary>
        /// Kills narrated from a TOMBSTONE rather than from a live victim — the
        /// <c>commit.victim_retired</c> count. Nonzero is the ordinary shape of a match with
        /// despawning content in it, not a fault; it is exposed so the condition is COUNTABLE
        /// rather than merely survivable, which is the difference between this and catching.
        /// </summary>
        public int RetiredToleratedCount => _retiredToleratedCount;

        public bool TryApply(in SimulationEvent simulationEvent, out string rejectionCode)
        {
            if (!SimulationEventPayloads.TryDecodeObjectDestroyed(
                    simulationEvent.Payload.Span,
                    out SimulationEventPayloads.ObjectDestroyedPayload payload,
                    out rejectionCode))
                return false;

            if (!Enum.IsDefined(typeof(DamageType), (int)payload.DamageTypeRaw))
                return CommittedEventPresentation.Fail(
                    "commit.damage_type_invalid", out rejectionCode);
            if (!Enum.IsDefined(typeof(Team), (int)payload.AttackerTeamRaw))
                return CommittedEventPresentation.Fail(
                    "commit.team_invalid", out rejectionCode);

            // TWO SEAMS, and the second is not a fallback for a broken first (C5 milestone
            // 4). Pooled content — deployables, projectiles — carries identity on a
            // LifecycleEntityTag the backend resolves. Player avatars do not: they are
            // NGO-spawned player objects that enter the simulation through
            // SimulationHostBootstrap.RegisterAvatar, never through the lifecycle backend,
            // so the backend's table has no row for them and a kill naming an avatar victim
            // would fail closed here on every live death. Health.TryFindBound is the seam
            // for identity the SESSION granted rather than the backend.
            Health victim = null;
            if (_resolver.TryResolve(payload.Victim, out IEntityLifecycleInstance instance))
                victim = (instance as Component)?.GetComponent<Health>();
            if (victim == null) Health.TryFindBound(payload.Victim.Value, out victim);

            // ── THE THIRD SEAM (R27 §2(b)), AND IT IS SCOPED TO ObjectDestroyed ALONE ─────
            //
            // The first two seams answer "where is the victim". This one answers a different
            // and strictly weaker question — "did this victim EXIST" — and it is the only
            // question that can be answered once the body is gone. R27 §1 ruled that gap
            // designed rather than accidental: on the server the death, the despawn and the
            // drain race inside one frontier advance; on a predicting client the frontier lags
            // by RTT, so the interval between removal and drain is nonzero BY CONSTRUCTION.
            //
            // MEASURED CONSEQUENCE OF NOT HAVING IT: a B1 dummy died at
            // Artifacts/d-1-b1-switch/runs/clean-20-01 t = 48.7126 s, this branch failed, the
            // commit adapter threw, and SimulationHost latched fatal for the remaining 7.5 s of
            // the match — which is the whole of D-1's 456 command_future and 786
            // command_byte_limit. One dummy dying killed the authoritative tick.
            //
            // ⚠ THE LATCH RULE IS UNTOUCHED. An entity the tombstone has NEVER SEEN still falls
            // through to commit.victim_unresolved below and still latches. This is not a catch
            // around a fatal — it is the legitimate case ceasing to be a failure, which is the
            // only sanctioned way to retire one (never "fix" a latched fatal by catching it).
            // A fabricated ObjectDestroyed naming an id that never existed is the
            // plausible-result substitution the C2 doctrine forbids, and it must stay loud.
            if (victim == null &&
                HealthTombstones.TryFindRetired(
                    payload.Victim.Value, simulationEvent.Key.Tick, out RetiredEntity retired))
            {
                Vector3 retiredHitPoint = CommittedEventPresentation.ToWorld(
                    payload.HitXMillimetres, payload.HitYMillimetres, payload.HitZMillimetres);

                GameObject retiredAttacker = null;
                if (payload.AttackerValue != 0UL &&
                    Health.TryFindBound(payload.AttackerValue, out Health retiredAttackerHealth))
                    retiredAttacker = retiredAttackerHealth.gameObject;

                _appliedCount++;
                _retiredToleratedCount++;

                // THE COUNT LEAVES THE PROCESS HERE. Staged take-once rather than written,
                // because the trace lives two assemblies up and this line runs inside the
                // commit window, where a handler that throws latches the host — so it must not
                // touch I/O. Networking drains it and writes `commit_tolerated`; the
                // `command_missing` shape exactly.
                HealthTombstones.ReportTolerated(retired.Entity, simulationEvent.Key.Tick.Value);

                // EVERY VICTIM FIELD COMES FROM `retired`, i.e. from the tombstone cached at
                // unbind — never from the payload (R27bis boundary). The payload's
                // AttackerTeamRaw is the ATTACKER's team and says nothing about the victim's.
                GameEvents.RaiseObjectDestroyedRetired(retired, new DamageInfo
                {
                    amount = 0f,
                    type = (DamageType)payload.DamageTypeRaw,
                    hitPoint = retiredHitPoint,
                    source = retiredAttacker,
                    sourceTeam = (Team)payload.AttackerTeamRaw,
                    selfInflicted = payload.SelfInflicted
                });

                rejectionCode = string.Empty;
                return true;
            }

            if (victim == null)
                return CommittedEventPresentation.Fail(
                    "commit.victim_unresolved", out rejectionCode);

            GameObject attacker = null;
            if (payload.AttackerValue != 0UL)
            {
                if (_resolver.TryResolve(
                        new EntityId(payload.AttackerValue),
                        out IEntityLifecycleInstance attackerInstance))
                    attacker = (attackerInstance as Component)?.gameObject;
                if (attacker == null &&
                    Health.TryFindBound(payload.AttackerValue, out Health attackerHealth))
                    attacker = attackerHealth.gameObject;
            }

            Vector3 hitPoint = CommittedEventPresentation.ToWorld(
                payload.HitXMillimetres, payload.HitYMillimetres, payload.HitZMillimetres);
            _appliedCount++;
            GameEvents.RaiseObjectDestroyed(victim, new DamageInfo
            {
                amount = 0f,
                type = (DamageType)payload.DamageTypeRaw,
                hitPoint = hitPoint,
                source = attacker,
                sourceTeam = (Team)payload.AttackerTeamRaw,
                selfInflicted = payload.SelfInflicted
            });
            rejectionCode = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Despawn PRESENTATION has no output today — death visuals ride ObjectDestroyed,
    /// and despawn execution is the lifecycle service's job on the simulation side. This
    /// handler is the at-most-once accounting surface for the event: it validates the
    /// payload and keeps the applied count the §C14 telemetry answer reads.
    /// </summary>
    public sealed class EntityDespawnedCommitHandler : ICommittedEventHandler
    {
        [SimField(SimFieldClass.Presentation)]
        int _appliedCount;

        public ushort EventType => SimulationEventType.EntityDespawned;
        public bool IsReady => true;
        public int AppliedCount => _appliedCount;

        public bool TryApply(in SimulationEvent simulationEvent, out string rejectionCode)
        {
            if (!SimulationEventPayloads.TryDecodeEntityDespawned(
                    simulationEvent.Payload.Span, out _, out rejectionCode))
                return false;

            _appliedCount++;
            rejectionCode = string.Empty;
            return true;
        }
    }

    public sealed class ScoreAwardedCommitHandler : ICommittedEventHandler
    {
        [SimField(SimFieldClass.Presentation)]
        int _appliedCount;

        public ushort EventType => SimulationEventType.ScoreAwarded;
        public bool IsReady => true;
        public int AppliedCount => _appliedCount;

        public bool TryApply(in SimulationEvent simulationEvent, out string rejectionCode)
        {
            if (!SimulationEventPayloads.TryDecodeScoreAwarded(
                    simulationEvent.Payload.Span,
                    out SimulationEventPayloads.ScoreAwardedPayload payload,
                    out rejectionCode))
                return false;

            _appliedCount++;
            GameEvents.RaiseXpGained(
                payload.AmountCenti / 100,
                CommittedEventPresentation.ScoreReason(payload.ReasonRaw));
            rejectionCode = string.Empty;
            return true;
        }
    }

    public sealed class ObjectiveStateChangedCommitHandler : ICommittedEventHandler
    {
        [SimField(SimFieldClass.Presentation)]
        int _appliedCount;

        public ushort EventType => SimulationEventType.ObjectiveStateChanged;
        public bool IsReady => true;
        public int AppliedCount => _appliedCount;

        public bool TryApply(in SimulationEvent simulationEvent, out string rejectionCode)
        {
            if (!SimulationEventPayloads.TryDecodeObjectiveStateChanged(
                    simulationEvent.Payload.Span,
                    out SimulationEventPayloads.ObjectiveStateChangedPayload payload,
                    out rejectionCode))
                return false;

            if (!Enum.IsDefined(typeof(Team), (int)payload.TeamRaw))
                return CommittedEventPresentation.Fail(
                    "commit.team_invalid", out rejectionCode);

            switch (payload.Kind)
            {
                case SimulationEventPayloads.ObjectiveKind.FlagCarryState:
                    if (!Enum.IsDefined(typeof(FlagCarryState), (int)payload.StateRaw))
                        return CommittedEventPresentation.Fail(
                            "commit.flag_state_invalid", out rejectionCode);
                    _appliedCount++;
                    GameEvents.RaiseFlagStateChanged(
                        (Team)payload.TeamRaw, (FlagCarryState)payload.StateRaw);
                    break;

                case SimulationEventPayloads.ObjectiveKind.MatchStage:
                    if (!Enum.IsDefined(typeof(RaidStage), (int)payload.StateRaw))
                        return CommittedEventPresentation.Fail(
                            "commit.raid_stage_invalid", out rejectionCode);
                    _appliedCount++;
                    GameEvents.RaiseMatchStageChanged(
                        (Team)payload.TeamRaw, (RaidStage)payload.StateRaw);
                    break;

                default:
                    return CommittedEventPresentation.Fail(
                        "commit.objective_kind_invalid", out rejectionCode);
            }

            rejectionCode = string.Empty;
            return true;
        }
    }

    static class CommittedEventPresentation
    {
        internal static Vector3 ToWorld(int xMillimetres, int yMillimetres, int zMillimetres) =>
            new Vector3(xMillimetres / 1000f, yMillimetres / 1000f, zMillimetres / 1000f);

        internal static string ScoreReason(ushort reasonRaw)
        {
            switch (reasonRaw)
            {
                case 1: return "Kill";
                case 2: return "Assist";
                case 3: return "Objective";
                default: return "Score";
            }
        }

        internal static bool Fail(string value, out string code)
        {
            code = value;
            return false;
        }
    }
}
