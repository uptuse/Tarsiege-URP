using System;
using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests
{
    public sealed class SimQueryOrderingTests
    {
        static SimQueryHit Hit(uint id, float distance) => new SimQueryHit(
            new StableColliderId(id), default, SimColliderClass.StaticLevel,
            SimQueryOrdering.QuantizeDistance(distance, 1), distance, default,
            new SimVec3(0f, 1f, 0f));

        [Test]
        public void TiedDistancesUseStableColliderId()
        {
            var candidates = new[] { Hit(20, 1.0001f), Hit(10, 1.0004f) };
            var output = new SimQueryHit[2];
            SimQueryOrdering.OrderAndCopy(candidates, 2, output, 2);
            Assert.That(output[0].ColliderId.Value, Is.EqualTo(10));
            Assert.That(output[1].ColliderId.Value, Is.EqualTo(20));
        }

        [Test]
        public void ExactFullAndOutputOverflowAreDistinct()
        {
            var exact = new[] { Hit(2, 2f), Hit(1, 1f) };
            var result = new SimQueryHit[2];
            SimQueryResult full = SimQueryOrdering.OrderAndCopy(exact, 2, result, 2);
            Assert.That(full.IsExactFull(2), Is.True);
            var overflow = new[] { Hit(3, 3f), Hit(1, 1f), Hit(2, 2f) };
            SimQueryResult truncated = SimQueryOrdering.OrderAndCopy(overflow, 3, result, 2);
            Assert.That(truncated.Count, Is.EqualTo(2));
            Assert.That(truncated.Overflowed, Is.True);
            Assert.That(result[0].ColliderId.Value, Is.EqualTo(1));
            Assert.That(result[1].ColliderId.Value, Is.EqualTo(2));
        }

        [TestCase(-1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void InvalidDistancesAreRejected(float value)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => SimQueryOrdering.QuantizeDistance(value, 1));
        }
    }
}