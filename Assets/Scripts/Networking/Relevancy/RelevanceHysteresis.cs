using System;
using System.Collections.Generic;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    public readonly struct RelevancePresentationResult
    {
        public readonly uint Tick;
        public readonly RelevanceTier WireTier;
        public readonly RelevanceTier PreviousPresentedTier;
        public readonly RelevanceTier PresentedTier;
        public readonly bool HoldingLastKnown;
        public readonly RelevanceTransitionReason Reason;

        internal RelevancePresentationResult(
            uint tick,
            RelevanceTier wireTier,
            RelevanceTier previousPresentedTier,
            RelevanceTier presentedTier,
            bool holdingLastKnown,
            RelevanceTransitionReason reason)
        {
            Tick = tick;
            WireTier = wireTier;
            PreviousPresentedTier = previousPresentedTier;
            PresentedTier = presentedTier;
            HoldingLastKnown = holdingLastKnown;
            Reason = reason;
        }

        public bool Changed =>
            PreviousPresentedTier != PresentedTier;
        public string ReasonCode => RelevanceReasonCodes.For(Reason);
    }

    /// <summary>
    /// Presentation-only stale-pose hold. It never upgrades WireTier and never
    /// authorizes another snapshot; it only controls when already-known visuals
    /// disappear after the server has evicted or demoted a target.
    /// </summary>
    public sealed class RelevanceHysteresis
    {
        public const uint HoldTicks = 15;

        struct State
        {
            internal RelevanceTier PresentedTier;
            internal uint HoldUntil;
            internal bool Holding;
        }

        readonly Dictionary<RelevanceRelationKey, State> _states;
        readonly int _capacity;

        public RelevanceHysteresis(
            int capacity = RelevanceSchedule.OrderedRelationCount)
        {
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
            _states = new Dictionary<RelevanceRelationKey, State>(
                capacity);
        }

        public RelevancePresentationResult Apply(
            in RelevanceRelationKey relation,
            RelevanceTier wireTier,
            uint tick)
        {
            if (!Enum.IsDefined(typeof(RelevanceTier), wireTier))
                throw new ArgumentOutOfRangeException(nameof(wireTier));

            bool existed = _states.TryGetValue(
                relation, out State state);
            if (!existed)
            {
                if (_states.Count >= _capacity)
                    throw new InvalidOperationException(
                        "Relevance presentation capacity exceeded.");
                state.PresentedTier = wireTier;
                _states.Add(relation, state);
                return new RelevancePresentationResult(
                    tick,
                    wireTier,
                    RelevanceTier.Hidden,
                    wireTier,
                    holdingLastKnown: false,
                    RelevanceSolver.Transition(
                        RelevanceTier.Hidden, wireTier));
            }

            RelevanceTier previous = state.PresentedTier;
            if (wireTier >= state.PresentedTier)
            {
                state.PresentedTier = wireTier;
                state.Holding = false;
            }
            else if (!state.Holding)
            {
                state.Holding = true;
                state.HoldUntil = unchecked(tick + HoldTicks);
            }
            else if (TickMath.Distance(tick, state.HoldUntil) >= 0)
            {
                state.PresentedTier = wireTier;
                state.Holding = false;
            }

            _states[relation] = state;
            RelevanceTransitionReason reason = state.Holding
                ? RelevanceTransitionReason.HysteresisHeld
                : RelevanceSolver.Transition(
                    previous, state.PresentedTier);
            return new RelevancePresentationResult(
                tick,
                wireTier,
                previous,
                state.PresentedTier,
                state.Holding,
                reason);
        }

        public bool Forget(in RelevanceRelationKey relation) =>
            _states.Remove(relation);

        public void Clear() => _states.Clear();
    }
}
