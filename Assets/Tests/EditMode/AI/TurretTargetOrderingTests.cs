using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege;

namespace Tarsiege.Tests.EditMode
{
    /// <summary>
    /// Launch track, base defense — the §C6 claim for turret targeting, and ONLY that
    /// claim: <b>same candidates, any arrival order, same target</b>.
    ///
    /// <para><b>What was wrong.</b> <c>TurretBrain.Think</c> walked
    /// <c>RegistryOf&lt;TargetableEntity&gt;.Items</c> — enable order, i.e. the order
    /// objects happened to wake up in — and kept the first candidate whose raw float score
    /// strictly beat the running best. Two peers with identical world state could walk the
    /// same candidates in different sequences, and every tie or near-tie resolved to
    /// whichever target had spawned first. For a turret facing a crowd, near-ties are the
    /// normal case.</para>
    ///
    /// <para><b>Why these tests do not build turrets.</b> The fix is a strict total order
    /// (<see cref="TurretTargetOrdering"/>) plus an argmax over it, and the property that
    /// makes the argmax order-independent is a property of the COMPARATOR: a strict total
    /// order has a unique maximum, so any permutation of the same set selects the same
    /// element. Testing that against the comparator directly proves it for every candidate
    /// set, where a scene fixture would prove it for one. The scene-level twin — that
    /// TurretBrain actually calls this — is the responsibility of the PlayMode base-defense
    /// pass, and this fixture deliberately does not pretend to be it.</para>
    ///
    /// <para><b>What is NOT claimed.</b> An ordered choice is not a deterministic one. The
    /// eligibility inputs feeding the score still read wall clock and raw PhysX
    /// (<c>TargetableEntity.Velocity</c> is <c>Time.deltaTime</c>-derived,
    /// <c>TargetFilter.HasLineOfSight</c> is a bare <c>Physics.Raycast</c>), so two peers
    /// can still disagree about WHICH candidates are eligible. Closing that is F3's. The
    /// launch bar this fixture pins is the narrower one the wave was scoped to.</para>
    /// </summary>
    [TestFixture]
    public sealed class TurretTargetOrderingTests
    {
        readonly struct Candidate
        {
            public readonly string Name;
            public readonly uint Score;
            public readonly uint Distance;
            public readonly ulong Key;

            public Candidate(string name, uint score, uint distance, ulong key)
            {
                Name = name;
                Score = score;
                Distance = distance;
                Key = key;
            }

            public override string ToString() =>
                Name + "(s=" + Score + ",d=" + Distance + ",k=" + Key + ")";
        }

        /// <summary>
        /// The exact argmax shape <c>TurretBrain.Think</c> runs: one pass, pairwise
        /// comparison against the running best, no sort and no allocation.
        /// </summary>
        static Candidate ArgMax(IReadOnlyList<Candidate> candidates)
        {
            Candidate best = default;
            bool has = false;
            for (int i = 0; i < candidates.Count; i++)
            {
                Candidate c = candidates[i];
                if (c.Score == 0u) continue;         // "not a candidate", as in Think
                if (has && !TurretTargetOrdering.Beats(
                        c.Score, c.Distance, c.Key,
                        best.Score, best.Distance, best.Key))
                    continue;
                best = c;
                has = true;
            }
            Assert.That(has, Is.True, "the fixture must supply at least one candidate");
            return best;
        }

        static IEnumerable<List<Candidate>> Permutations(List<Candidate> source)
        {
            if (source.Count <= 1)
            {
                yield return new List<Candidate>(source);
                yield break;
            }
            for (int i = 0; i < source.Count; i++)
            {
                var rest = new List<Candidate>(source);
                Candidate head = rest[i];
                rest.RemoveAt(i);
                foreach (List<Candidate> tail in Permutations(rest))
                {
                    var built = new List<Candidate> { head };
                    built.AddRange(tail);
                    yield return built;
                }
            }
        }

        static void AssertPermutationInvariant(List<Candidate> candidates, string expected)
        {
            int seen = 0;
            foreach (List<Candidate> order in Permutations(candidates))
            {
                Assert.That(ArgMax(order).Name, Is.EqualTo(expected),
                    "arrival order " + string.Join(",", order.ConvertAll(c => c.Name)) +
                    " selected a different target; the registry walk is enable order, so " +
                    "an order-sensitive choice is a target chosen by scene-load history");
                seen++;
            }
            Assert.That(seen, Is.GreaterThan(1),
                "a single permutation proves nothing about order independence");
        }

        [Test]
        public void TheHighestScoreWinsWhateverOrderItArrivesIn()
        {
            AssertPermutationInvariant(new List<Candidate>
            {
                new Candidate("near", 4000u, 50u, 900UL),
                new Candidate("best", 9000u, 400u, 100UL),
                new Candidate("far", 1000u, 800u, 5UL),
            }, "best");
        }

        [Test]
        public void EqualScoresBreakOnDistanceNotOnArrivalOrder()
        {
            // THE CASE THAT WAS BROKEN. Two raiders whose scores land in the same bucket:
            // before the ordering, whichever woke first won.
            AssertPermutationInvariant(new List<Candidate>
            {
                new Candidate("closer", 5000u, 120u, 777UL),
                new Candidate("further", 5000u, 121u, 42UL),
                new Candidate("weaker", 4999u, 1u, 1UL),
            }, "closer");
        }

        [Test]
        public void EqualScoreAndDistanceBreakOnTheStableKey()
        {
            AssertPermutationInvariant(new List<Candidate>
            {
                new Candidate("high-id", 5000u, 120u, 999UL),
                new Candidate("low-id", 5000u, 120u, 12UL),
                new Candidate("also-high", 5000u, 120u, 4000UL),
            }, "low-id");
        }

        [Test]
        public void AZeroScoreIsNotACandidate()
        {
            // Preserves the pre-existing `w > bestScore` gate with bestScore starting at
            // zero: a target at exactly maximum range scored zero and was not engaged.
            var candidates = new List<Candidate>
            {
                new Candidate("at-max-range", 0u, 10u, 1UL),
                new Candidate("engageable", 1u, 900u, 9UL),
            };
            AssertPermutationInvariant(candidates, "engageable");
        }

        // ---------------------------------------------------------------- the comparator

        [Test]
        public void BeatsIsAStrictTotalOrder()
        {
            var keys = new List<Candidate>
            {
                new Candidate("a", 1u, 1u, 1UL),
                new Candidate("b", 1u, 1u, 2UL),
                new Candidate("c", 1u, 2u, 1UL),
                new Candidate("d", 2u, 1u, 1UL),
                new Candidate("e", 2u, 9u, 9UL),
            };

            foreach (Candidate x in keys)
            {
                Assert.That(
                    TurretTargetOrdering.Beats(
                        x.Score, x.Distance, x.Key, x.Score, x.Distance, x.Key),
                    Is.False, "irreflexive: " + x + " cannot beat itself");

                foreach (Candidate y in keys)
                {
                    if (x.Name == y.Name) continue;
                    bool xy = TurretTargetOrdering.Beats(
                        x.Score, x.Distance, x.Key, y.Score, y.Distance, y.Key);
                    bool yx = TurretTargetOrdering.Beats(
                        y.Score, y.Distance, y.Key, x.Score, x.Distance, x.Key);
                    Assert.That(xy, Is.Not.EqualTo(yx),
                        "antisymmetric and TOTAL: exactly one of " + x + " / " + y +
                        " must win, or the argmax has a tie it resolves by arrival order");
                }
            }
        }

        // -------------------------------------------------------------- quantization

        [Test]
        public void ScoreQuantizationCollapsesFloatNoiseOntoTheDistanceTieBreak()
        {
            // Two scores a hundred-thousandth apart — well inside the arithmetic wobble a
            // division plus two multiplications produces, and well outside anything a
            // designer authored. They must land in the same bucket, so the CHOICE falls
            // through to distance rather than to the last mantissa bit.
            uint a = TurretTargetOrdering.QuantizeScore(0.500001f);
            uint b = TurretTargetOrdering.QuantizeScore(0.500002f);
            Assert.That(a, Is.EqualTo(b));

            // A real difference still separates them.
            Assert.That(TurretTargetOrdering.QuantizeScore(0.6f),
                Is.GreaterThan(TurretTargetOrdering.QuantizeScore(0.5f)));
        }

        [Test]
        public void NonPositiveAndNonFiniteScoresAreRefusedRatherThanRanked()
        {
            Assert.That(TurretTargetOrdering.QuantizeScore(0f), Is.EqualTo(0u));
            Assert.That(TurretTargetOrdering.QuantizeScore(-3f), Is.EqualTo(0u));
            Assert.That(TurretTargetOrdering.QuantizeScore(float.NaN), Is.EqualTo(0u));
            Assert.That(TurretTargetOrdering.QuantizeScore(float.PositiveInfinity),
                Is.EqualTo(uint.MaxValue));
        }

        [Test]
        public void DistanceQuantizationClampsRatherThanThrowing()
        {
            // A turret must never latch the host fatal because an aim point produced an
            // odd number — WeaponHitOrdering makes the same call for the same reason.
            Assert.That(TurretTargetOrdering.QuantizeDistance(-1f, 1), Is.EqualTo(0u));
            Assert.That(TurretTargetOrdering.QuantizeDistance(float.NaN, 1),
                Is.EqualTo(uint.MaxValue));
            Assert.That(TurretTargetOrdering.QuantizeDistance(2f, 1000), Is.EqualTo(2u));
        }

        [Test]
        public void TheUnboundFallbackKeyCanNeverBeMistakenForAnEntityId()
        {
            // Entity ids live in the bit 48/49/50 namespaces. The fallback sits at bit 55
            // so a mixed comparison sorts every real id first and no instance id can ever
            // impersonate one.
            const ulong highestEntityId = (1UL << 51) - 1UL;
            Assert.That(TurretTargetOrdering.UnboundKeyBase,
                Is.GreaterThan(highestEntityId));
            Assert.That(TurretTargetOrdering.UnboundKeyBase,
                Is.LessThan(ulong.MaxValue / 2UL),
                "headroom for the instance id added on top");
        }

        [Test]
        public void AnUnboundSessionStillReportsAUsableDistanceQuantum()
        {
            // No session bound in EditMode: the quantum falls back to a millimetre and
            // SimQueryOrdering.QuantizeDistance refuses a zero quantum by name, so a zero
            // here would throw inside every turret think.
            Assert.That(TurretTargetOrdering.SessionQuantum(), Is.GreaterThan((ushort)0));
        }

        [Test]
        public void AMissingCandidateSortsLastRatherThanFirst()
        {
            // A null candidate is skipped by the caller, but StableKey must still be total:
            // returning 0 would make a destroyed object the most preferred target.
            Assert.That(TurretTargetOrdering.StableKey(null), Is.EqualTo(ulong.MaxValue));
        }
    }
}
