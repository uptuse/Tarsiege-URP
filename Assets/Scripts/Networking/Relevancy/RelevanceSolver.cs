using System;
using System.Collections.Generic;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    public enum RelevanceTier : byte
    {
        Hidden = 0,
        Coarse = 1,
        Full = 2,
    }

    public enum RelevanceTransitionReason : byte
    {
        None = 0,
        Promoted = 1,
        Demoted = 2,
        Evicted = 3,
        HysteresisHeld = 4,
    }

    public static class RelevanceReasonCodes
    {
        public static string For(RelevanceTransitionReason reason)
        {
            switch (reason)
            {
                case RelevanceTransitionReason.None: return string.Empty;
                case RelevanceTransitionReason.Promoted: return "relevance_promoted";
                case RelevanceTransitionReason.Demoted: return "relevance_demoted";
                case RelevanceTransitionReason.Evicted: return "relevance_evicted";
                case RelevanceTransitionReason.HysteresisHeld:
                    return "relevance_hysteresis_held";
                default:
                    throw new ArgumentOutOfRangeException(nameof(reason));
            }
        }
    }

    public readonly struct RelevanceRelationKey :
        IEquatable<RelevanceRelationKey>
    {
        public readonly ulong ObserverClientId;
        public readonly EntityId Target;

        public RelevanceRelationKey(ulong observerClientId, EntityId target)
        {
            ObserverClientId = observerClientId;
            Target = target;
        }

        public bool Equals(RelevanceRelationKey other) =>
            ObserverClientId == other.ObserverClientId && Target == other.Target;

        public override bool Equals(object obj) =>
            obj is RelevanceRelationKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)ObserverClientId ^ (int)(ObserverClientId >> 32);
                return hash * 397 ^ Target.GetHashCode();
            }
        }
    }

    public readonly struct RelevanceInput
    {
        public readonly uint Tick;
        public readonly bool IsOwner;
        public readonly bool HasLineOfSight;
        public readonly bool IsObjectiveCarrier;
        public readonly bool HasServerValidatedSpot;
        public readonly bool TargetCloaked;
        public readonly bool CloakRevealed;
        public readonly bool ObserverJammed;

        public RelevanceInput(
            uint tick,
            bool isOwner,
            bool hasLineOfSight,
            bool isObjectiveCarrier,
            bool hasServerValidatedSpot,
            bool targetCloaked,
            bool cloakRevealed,
            bool observerJammed)
        {
            Tick = tick;
            IsOwner = isOwner;
            HasLineOfSight = hasLineOfSight;
            IsObjectiveCarrier = isObjectiveCarrier;
            HasServerValidatedSpot = hasServerValidatedSpot;
            TargetCloaked = targetCloaked;
            CloakRevealed = cloakRevealed;
            ObserverJammed = observerJammed;
        }
    }

    public readonly struct RelevanceDecision
    {
        public readonly uint Tick;
        public readonly RelevanceTier PreviousTier;
        public readonly RelevanceTier Tier;
        public readonly RelevanceTransitionReason Reason;

        internal RelevanceDecision(
            uint tick,
            RelevanceTier previousTier,
            RelevanceTier tier,
            RelevanceTransitionReason reason)
        {
            Tick = tick;
            PreviousTier = previousTier;
            Tier = tier;
            Reason = reason;
        }

        public bool Changed => PreviousTier != Tier;
        public string ReasonCode => RelevanceReasonCodes.For(Reason);
    }

    /// <summary>
    /// Deterministic 64-player schedule from ADR-0009 R3. Every ordered relation
    /// is evaluated once across six ticks: exactly 672 checks per tick.
    /// </summary>
    public static class RelevanceSchedule
    {
        public const int PlayerCapacity = 64;
        public const int TickRate = 60;
        public const int OcclusionRate = 10;
        public const int BatchCount = TickRate / OcclusionRate;
        public const int OrderedRelationCount =
            PlayerCapacity * (PlayerCapacity - 1);
        public const int QueriesPerTick = OrderedRelationCount / BatchCount;

        public static int BatchFor(int observerOrdinal, int targetOrdinal)
        {
            if (observerOrdinal < 0 || observerOrdinal >= PlayerCapacity)
                throw new ArgumentOutOfRangeException(nameof(observerOrdinal));
            if (targetOrdinal < 0 || targetOrdinal >= PlayerCapacity)
                throw new ArgumentOutOfRangeException(nameof(targetOrdinal));
            if (observerOrdinal == targetOrdinal)
                throw new ArgumentException(
                    "An observer-target relation cannot target itself.");

            int targetWithoutSelf = targetOrdinal < observerOrdinal
                ? targetOrdinal
                : targetOrdinal - 1;
            int relationOrdinal =
                observerOrdinal * (PlayerCapacity - 1) + targetWithoutSelf;
            return relationOrdinal % BatchCount;
        }

        public static bool ShouldEvaluate(
            int observerOrdinal,
            int targetOrdinal,
            uint tick) =>
            BatchFor(observerOrdinal, targetOrdinal) ==
            (int)(tick % BatchCount);
    }

    /// <summary>
    /// Server wire-tier solver. It withholds exact updates immediately when the
    /// latest authoritative LOS result is false. Presentation hold/fade is owned
    /// separately by RelevanceHysteresis and never changes the received set.
    /// </summary>
    public sealed class RelevanceSolver
    {
        public const int DefaultRelationCapacity =
            RelevanceSchedule.OrderedRelationCount;

        readonly Dictionary<RelevanceRelationKey, RelevanceTier> _tiers;
        readonly int _capacity;

        public RelevanceSolver(int capacity = DefaultRelationCapacity)
        {
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
            _tiers = new Dictionary<RelevanceRelationKey, RelevanceTier>(
                capacity);
        }

        public int Count => _tiers.Count;

        public RelevanceDecision Evaluate(
            in RelevanceRelationKey relation,
            in RelevanceInput input)
        {
            bool existed = _tiers.TryGetValue(
                relation, out RelevanceTier previous);
            if (!existed && _tiers.Count >= _capacity)
                throw new InvalidOperationException(
                    "Relevance relation capacity exceeded.");

            RelevanceTier next = DesiredTier(in input);
            _tiers[relation] = next;
            return new RelevanceDecision(
                input.Tick,
                previous,
                next,
                Transition(previous, next));
        }

        public bool Forget(in RelevanceRelationKey relation) =>
            _tiers.Remove(relation);

        public void Clear() => _tiers.Clear();

        public static RelevanceTier DesiredTier(in RelevanceInput input)
        {
            if (input.IsOwner)
                return RelevanceTier.Full;

            bool cloakAllowsExact =
                !input.TargetCloaked || input.CloakRevealed;
            if (input.HasLineOfSight && cloakAllowsExact)
                return RelevanceTier.Full;

            if (input.IsObjectiveCarrier)
                return RelevanceTier.Coarse;

            if (SpottingModel.GrantsCoarse(
                    input.HasServerValidatedSpot,
                    input.TargetCloaked,
                    input.CloakRevealed,
                    input.ObserverJammed))
                return RelevanceTier.Coarse;

            return RelevanceTier.Hidden;
        }

        internal static RelevanceTransitionReason Transition(
            RelevanceTier previous,
            RelevanceTier next)
        {
            if (next == previous)
                return RelevanceTransitionReason.None;
            if (next == RelevanceTier.Hidden)
                return RelevanceTransitionReason.Evicted;
            if (next > previous)
                return RelevanceTransitionReason.Promoted;
            return RelevanceTransitionReason.Demoted;
        }
    }
}
