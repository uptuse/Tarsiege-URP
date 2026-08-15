using System;
using System.Collections.Generic;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Bounded server-owned spot leases. Clients may request a spotting action,
    /// but only a caller that has already validated it may grant a lease.
    /// Cloak and jammer reduce information; neither can promote a target.
    /// </summary>
    public sealed class SpottingModel
    {
        public const uint DefaultDurationTicks = 180;
        public const int DefaultCapacity =
            RelevanceSchedule.OrderedRelationCount;

        readonly Dictionary<RelevanceRelationKey, uint> _exclusiveEndTicks;
        readonly int _capacity;

        public SpottingModel(int capacity = DefaultCapacity)
        {
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
            _exclusiveEndTicks =
                new Dictionary<RelevanceRelationKey, uint>(capacity);
        }

        public int Count => _exclusiveEndTicks.Count;

        public bool TryGrant(
            in RelevanceRelationKey relation,
            uint tick,
            bool serverValidated,
            uint durationTicks = DefaultDurationTicks)
        {
            if (!serverValidated || durationTicks == 0 ||
                durationTicks > int.MaxValue)
                return false;

            if (!_exclusiveEndTicks.ContainsKey(relation) &&
                _exclusiveEndTicks.Count >= _capacity)
                return false;

            _exclusiveEndTicks[relation] =
                unchecked(tick + durationTicks);
            return true;
        }

        public bool Revoke(in RelevanceRelationKey relation) =>
            _exclusiveEndTicks.Remove(relation);

        public bool IsSpotted(
            in RelevanceRelationKey relation,
            uint tick,
            bool targetCloaked,
            bool cloakRevealed,
            bool observerJammed)
        {
            if (!_exclusiveEndTicks.TryGetValue(
                    relation, out uint exclusiveEnd))
                return false;

            int remaining = TickMath.Distance(exclusiveEnd, tick);
            if (remaining <= 0)
            {
                _exclusiveEndTicks.Remove(relation);
                return false;
            }

            return GrantsCoarse(
                serverValidatedSpot: true,
                targetCloaked,
                cloakRevealed,
                observerJammed);
        }

        public static bool GrantsCoarse(
            bool serverValidatedSpot,
            bool targetCloaked,
            bool cloakRevealed,
            bool observerJammed) =>
            serverValidatedSpot &&
            !observerJammed &&
            (!targetCloaked || cloakRevealed);
    }
}
