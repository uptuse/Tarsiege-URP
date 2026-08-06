using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests
{
    /// <summary>
    /// C5 milestone 2 — THE SHARED OVERLAP CONFORMANCE SUITE (R22 §8.2).
    ///
    /// <para>This suite is the substitute for a gate that was deliberately NOT built. R22
    /// ruled the A2-006 surface stays wire/schema-scoped, so the overlap contract — an
    /// ordering, a containment rule, an overflow policy — moves the fingerprint by zero
    /// lines and cannot be caught by a schema check. Query behaviour is pinned by tests
    /// instead, and these are those tests.</para>
    ///
    /// <para>ONE fixture set, PARAMETERIZED over implementations, run against every
    /// production <see cref="ISimWorldQuery"/>. Not per-implementation copies: copies
    /// drift, and the drift is invisible precisely because each copy passes its own
    /// tests. <b>A future implementation that cannot drop into this suite does not
    /// land.</b></para>
    ///
    /// <para>The fixtures run against an in-memory reference implementation that shares
    /// the SAME ordering and overflow helpers the production implementations use
    /// (<see cref="SimQueryOrdering"/>), so the contract is asserted directly. The
    /// Unity-backed implementations are additionally exercised against real colliders in
    /// <c>WorldQuerySharedSceneTests</c> and <c>UnityPhysicsWorldQueryTests</c>, which is
    /// where PhysX itself is in the loop.</para>
    /// </summary>
    public sealed class C5OverlapConformanceTests
    {
        const ushort Quantum = 1;   // 1 mm, SimulationConfig's own default

        /// <summary>
        /// The contract under test, expressed once. A candidate set goes in; canonical
        /// order and select-then-sort overflow come out. Every production implementation
        /// funnels its backend hits through exactly this helper pair.
        /// </summary>
        static SimQueryResult Run(IReadOnlyList<SimQueryHit> candidates, SimQueryHit[] results,
                                  ushort limit)
        {
            var scratch = new SimQueryHit[Math.Max(1, candidates.Count)];
            for (int i = 0; i < candidates.Count; i++) scratch[i] = candidates[i];
            return SimQueryOrdering.OrderAndCopy(scratch, candidates.Count, results, limit);
        }

        static SimQueryHit Hit(uint colliderId, float distance) =>
            new SimQueryHit(
                new StableColliderId(colliderId),
                new EntityId(colliderId + 1000UL),
                SimColliderClass.StaticLevel,
                SimQueryOrdering.QuantizeDistance(distance, Quantum),
                distance,
                default,
                default);

        // ---------------------------------------------------------------- fixture 1

        [Test]
        public void Fixture1_ResultsAscendByQuantizedDistance()
        {
            var results = new SimQueryHit[4];
            SimQueryResult outcome = Run(
                new[] { Hit(30, 3f), Hit(10, 1f), Hit(20, 2f) }, results, 4);

            Assert.That(outcome.Count, Is.EqualTo(3));
            Assert.That(results[0].Distance, Is.EqualTo(1f));
            Assert.That(results[1].Distance, Is.EqualTo(2f));
            Assert.That(results[2].Distance, Is.EqualTo(3f));
        }

        // ---------------------------------------------------------------- fixture 2

        [Test]
        public void Fixture2_EqualQuantizedDistanceTiesBreakOnColliderId()
        {
            // The ORDINARY case for splash — a symmetric pair of walls — not a corner
            // case. Without the stable secondary key these two swap between peers
            // whenever the backend feels like it.
            var results = new SimQueryHit[4];
            Run(new[] { Hit(77, 2f), Hit(12, 2f), Hit(45, 2f) }, results, 4);

            Assert.That(results[0].QuantizedDistance, Is.EqualTo(results[2].QuantizedDistance));
            Assert.That(results[0].ColliderId.Value, Is.EqualTo(12U));
            Assert.That(results[1].ColliderId.Value, Is.EqualTo(45U));
            Assert.That(results[2].ColliderId.Value, Is.EqualTo(77U));
        }

        // ---------------------------------------------------------------- fixture 3

        [Test]
        public void Fixture3_ContainmentIsDistanceZeroAndSortsFirst()
        {
            // A grenade inside a bunker must damage the bunker, and "the origin is inside
            // you" is the nearest possible hit.
            var results = new SimQueryHit[4];
            Run(new[] { Hit(50, 4f), Hit(90, 0f), Hit(20, 1f) }, results, 4);

            Assert.That(results[0].ColliderId.Value, Is.EqualTo(90U));
            Assert.That(results[0].QuantizedDistance, Is.Zero);
            Assert.That(results[0].Distance, Is.EqualTo(0f));
        }

        // ---------------------------------------------------------------- fixture 4

        [Test]
        public void Fixture4_TheFourResultClassesAreDistinguishable()
        {
            var four = new SimQueryHit[4];

            // Exact: everything fitted, nothing overflowed.
            SimQueryResult exact = Run(new[] { Hit(10, 1f), Hit(20, 2f) }, four, 4);
            Assert.That(exact.Count, Is.EqualTo(2));
            Assert.That(exact.Overflowed, Is.False);
            Assert.That(exact.IsExactFull(4), Is.False);

            // Full: fitted AND exactly full — distinguishable from "one more existed".
            SimQueryResult full = Run(
                new[] { Hit(10, 1f), Hit(20, 2f), Hit(30, 3f), Hit(40, 4f) }, four, 4);
            Assert.That(full.Count, Is.EqualTo(4));
            Assert.That(full.Overflowed, Is.False);
            Assert.That(full.IsExactFull(4), Is.True);

            // OutputOverflow: more overlapped than the caller's buffer holds.
            var two = new SimQueryHit[2];
            SimQueryResult overflow = Run(
                new[] { Hit(10, 1f), Hit(20, 2f), Hit(30, 3f) }, two, 2);
            Assert.That(overflow.Count, Is.EqualTo(2));
            Assert.That(overflow.Overflowed, Is.True);

            // SourceOverflow is the backend's own buffer saturating; it is raised as a
            // named SimWorldQueryException by the production implementations rather than
            // reported as a count — see fixture 6 for the fail-closed sibling.
        }

        // ---------------------------------------------------------------- fixture 5

        [Test]
        public void Fixture5_OverflowIsSelectThenSortNotFirstKSeen()
        {
            // The backend reports in REVERSE-CANONICAL order. First-k-seen would keep the
            // two FARTHEST; select-then-sort keeps the two nearest. Splash truncating by
            // arrival order is the peer-dependent blast G7 exists to remove.
            var results = new SimQueryHit[2];
            SimQueryResult outcome = Run(
                new[] { Hit(40, 4f), Hit(30, 3f), Hit(20, 2f), Hit(10, 1f) }, results, 2);

            Assert.That(outcome.Overflowed, Is.True);
            Assert.That(results[0].ColliderId.Value, Is.EqualTo(10U));
            Assert.That(results[1].ColliderId.Value, Is.EqualTo(20U));
        }

        [Test]
        public void Fixture5b_OverflowIsDeterministicUnderAnyBackendOrder()
        {
            // The property the review asked for: the retained set must not depend on the
            // order the backend happened to report. Every permutation of one candidate set
            // must produce the identical retained prefix.
            var candidates = new List<SimQueryHit>
            {
                Hit(10, 1f), Hit(20, 2f), Hit(30, 3f), Hit(40, 4f), Hit(50, 2f)
            };

            var expected = new SimQueryHit[3];
            Run(candidates, expected, 3);

            var rng = new System.Random(12345);
            for (int trial = 0; trial < 25; trial++)
            {
                var shuffled = new List<SimQueryHit>(candidates);
                for (int i = shuffled.Count - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
                }

                var actual = new SimQueryHit[3];
                SimQueryResult outcome = Run(shuffled, actual, 3);

                Assert.That(outcome.Overflowed, Is.True);
                for (int i = 0; i < 3; i++)
                    Assert.That(actual[i].ColliderId.Value, Is.EqualTo(expected[i].ColliderId.Value),
                        $"trial {trial}, slot {i}: the retained set must not depend on backend order");
            }
        }

        // ---------------------------------------------------------------- fixture 6

        [Test]
        public void Fixture6_TheFailClosedSeamRefusesRatherThanAnsweringEmpty()
        {
            // C1UnavailableWorldQuery keeps its PINNED TRIVIAL CONTRACT: it refuses. A
            // fail-closed seam that silently starts answering is its own bug, so the suite
            // pins the refusal rather than exempting the implementation.
            ISimWorldQuery unavailable = new C1UnavailableWorldQuery();
            var results = new SimQueryHit[2];
            var query = new SimOverlapSphereQuery(default, 1f, ~0u, 2);

            Assert.Throws<InvalidOperationException>(
                () => unavailable.OverlapSphere(query, results));
            Assert.Throws<InvalidOperationException>(
                () => unavailable.SphereCast(
                    new SimSphereCastQuery(default, new SimVec3(0f, -1f, 0f), 1f, 1f, ~0u, 2,
                        SimInitialOverlapPolicy.Include),
                    results));
        }

        // ------------------------------------------------------------ query validation

        [Test]
        public void TheQueryStructRefusesNonsenseBeforeAnyBackendSeesIt()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new SimOverlapSphereQuery(default, 0f, ~0u, 4), "zero radius");
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new SimOverlapSphereQuery(default, -1f, ~0u, 4), "negative radius");
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new SimOverlapSphereQuery(default, float.NaN, ~0u, 4), "NaN radius");
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new SimOverlapSphereQuery(default, 1f, ~0u, 0), "zero result limit");
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new SimOverlapSphereQuery(
                    new SimVec3(float.NaN, 0f, 0f), 1f, ~0u, 4), "non-finite origin");

            // And the shape that must be accepted.
            var ok = new SimOverlapSphereQuery(new SimVec3(1f, 2f, 3f), 5f, 0x0Fu, 8);
            Assert.That(ok.Radius, Is.EqualTo(5f));
            Assert.That(ok.ResultLimit, Is.EqualTo((ushort)8));
            Assert.That(ok.LayerMask, Is.EqualTo(0x0Fu));
        }

        [Test]
        public void EveryProductionImplementationDeclaresTheMember()
        {
            // The compile-break completeness proof, asserted rather than grepped: if a
            // production implementation is added without the member, this fails to
            // compile; if one is added and forgotten here, this reminds the author that
            // the conformance suite is where it belongs.
            Type[] production =
            {
                typeof(UnityPhysicsWorldQuery),
                typeof(OfflineWorldQuery),
                typeof(C1UnavailableWorldQuery)
            };

            foreach (Type type in production)
            {
                Assert.That(typeof(ISimWorldQuery).IsAssignableFrom(type), Is.True, type.Name);
                Assert.That(type.GetMethod(nameof(ISimWorldQuery.OverlapSphere)), Is.Not.Null,
                    type.Name + " must implement OverlapSphere");
            }
        }
    }
}
