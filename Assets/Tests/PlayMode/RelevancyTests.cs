using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Networking
{
    public sealed class RelevancyTests
    {
        static RelevanceRelationKey Relation(ulong observer = 7, ulong target = 9) =>
            new RelevanceRelationKey(observer, new EntityId(target));

        static RelevanceInput Input(
            uint tick,
            bool owner = false,
            bool los = false,
            bool carrier = false,
            bool spotted = false,
            bool cloaked = false,
            bool cloakRevealed = false,
            bool jammed = false) =>
            new RelevanceInput(
                tick, owner, los, carrier, spotted,
                cloaked, cloakRevealed, jammed);

        [Test]
        public void ScheduleCoversAllOrderedRelationsInEqualBatches()
        {
            var counts = new int[RelevanceSchedule.BatchCount];
            var relations = new HashSet<(int observer, int target)>();
            for (int observer = 0;
                 observer < RelevanceSchedule.PlayerCapacity;
                 observer++)
            {
                for (int target = 0;
                     target < RelevanceSchedule.PlayerCapacity;
                     target++)
                {
                    if (observer == target) continue;
                    int batch = RelevanceSchedule.BatchFor(
                        observer, target);
                    counts[batch]++;
                    Assert.That(
                        relations.Add((observer, target)),
                        Is.True);
                }
            }

            Assert.That(
                relations.Count,
                Is.EqualTo(RelevanceSchedule.OrderedRelationCount));
            Assert.That(
                counts,
                Is.All.EqualTo(RelevanceSchedule.QueriesPerTick));
        }

        [Test]
        public void LatestLosResultStopsExactStateImmediately()
        {
            var solver = new RelevanceSolver();
            RelevanceRelationKey relation = Relation();

            RelevanceDecision visible = solver.Evaluate(
                in relation, Input(10, los: true));
            RelevanceDecision occluded = solver.Evaluate(
                in relation, Input(11));

            Assert.That(visible.Tier, Is.EqualTo(RelevanceTier.Full));
            Assert.That(
                visible.ReasonCode,
                Is.EqualTo("relevance_promoted"));
            Assert.That(
                occluded.Tier,
                Is.EqualTo(RelevanceTier.Hidden));
            Assert.That(
                occluded.ReasonCode,
                Is.EqualTo("relevance_evicted"));
        }

        [Test]
        public void CarrierNeverFallsBelowCoarse()
        {
            var solver = new RelevanceSolver();
            RelevanceRelationKey relation = Relation();
            RelevanceDecision decision = solver.Evaluate(
                in relation,
                Input(
                    20,
                    carrier: true,
                    cloaked: true,
                    jammed: true));

            Assert.That(
                decision.Tier,
                Is.EqualTo(RelevanceTier.Coarse));
        }

        [Test]
        public void CloakAndJammerOnlyReduceSpotInformation()
        {
            Assert.That(
                SpottingModel.GrantsCoarse(
                    true, false, false, false),
                Is.True);
            Assert.That(
                SpottingModel.GrantsCoarse(
                    true, true, false, false),
                Is.False);
            Assert.That(
                SpottingModel.GrantsCoarse(
                    true, true, true, false),
                Is.True);
            Assert.That(
                SpottingModel.GrantsCoarse(
                    true, false, false, true),
                Is.False);
            Assert.That(
                SpottingModel.GrantsCoarse(
                    false, false, false, false),
                Is.False);
        }

        [Test]
        public void SpotLeaseRejectsClientClaimAndExpiresAcrossTickWrap()
        {
            var spots = new SpottingModel();
            RelevanceRelationKey relation = Relation();

            Assert.That(
                spots.TryGrant(
                    in relation,
                    uint.MaxValue - 5,
                    serverValidated: false,
                    durationTicks: 10),
                Is.False);
            Assert.That(
                spots.TryGrant(
                    in relation,
                    uint.MaxValue - 5,
                    serverValidated: true,
                    durationTicks: 10),
                Is.True);
            Assert.That(
                spots.IsSpotted(
                    in relation,
                    uint.MaxValue - 1,
                    false,
                    false,
                    false),
                Is.True);
            Assert.That(
                spots.IsSpotted(
                    in relation,
                    4,
                    false,
                    false,
                    false),
                Is.False);
            Assert.That(spots.Count, Is.Zero);
        }

        [Test]
        public void PresentationHoldNeverChangesWireTier()
        {
            var hysteresis = new RelevanceHysteresis();
            RelevanceRelationKey relation = Relation();
            hysteresis.Apply(in relation, RelevanceTier.Full, 0);

            RelevancePresentationResult held = hysteresis.Apply(
                in relation, RelevanceTier.Hidden, 1);
            RelevancePresentationResult stillHeld = hysteresis.Apply(
                in relation, RelevanceTier.Hidden, 15);
            RelevancePresentationResult expired = hysteresis.Apply(
                in relation, RelevanceTier.Hidden, 16);

            Assert.That(
                held.WireTier,
                Is.EqualTo(RelevanceTier.Hidden));
            Assert.That(
                held.PresentedTier,
                Is.EqualTo(RelevanceTier.Full));
            Assert.That(held.HoldingLastKnown, Is.True);
            Assert.That(
                held.ReasonCode,
                Is.EqualTo("relevance_hysteresis_held"));
            Assert.That(stillHeld.HoldingLastKnown, Is.True);
            Assert.That(expired.HoldingLastKnown, Is.False);
            Assert.That(
                expired.PresentedTier,
                Is.EqualTo(RelevanceTier.Hidden));
            Assert.That(
                expired.ReasonCode,
                Is.EqualTo("relevance_evicted"));
        }

        [Test]
        public void PromotionInterruptsPresentationHoldImmediately()
        {
            var hysteresis = new RelevanceHysteresis();
            RelevanceRelationKey relation = Relation();
            hysteresis.Apply(in relation, RelevanceTier.Full, 0);
            hysteresis.Apply(in relation, RelevanceTier.Hidden, 1);

            RelevancePresentationResult restored = hysteresis.Apply(
                in relation, RelevanceTier.Full, 2);

            Assert.That(restored.HoldingLastKnown, Is.False);
            Assert.That(
                restored.PresentedTier,
                Is.EqualTo(RelevanceTier.Full));
        }

        [Test]
        public void RelationCapacityFailsClosed()
        {
            var solver = new RelevanceSolver(capacity: 1);
            RelevanceRelationKey first = Relation(1, 2);
            RelevanceRelationKey second = Relation(1, 3);
            solver.Evaluate(in first, Input(0));

            Assert.Throws<InvalidOperationException>(
                () => solver.Evaluate(in second, Input(1)));
        }
    }
}
