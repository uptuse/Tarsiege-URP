using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class WorldBoundaryForceFieldTests
    {
        const float Min = 596f;
        const float Max = 3500f;

        [Test]
        public void InsidePositionDoesNotResolveAsAContact()
        {
            Assert.That(
                WorldBoundaryForceField.TryGetContact(
                    new Vector3(2048f, 200f, 2048f), Min, Max, 1f, out _),
                Is.False);
        }

        [Test]
        public void FaceContactReportsPenetrationHitPlaneAndSafeCorrection()
        {
            bool outside = WorldBoundaryForceField.TryGetContact(
                new Vector3(3512f, 240f, 2048f), Min, Max, 1f, out WorldBoundaryContact contact);

            Assert.That(outside, Is.True);
            Assert.That(contact.Penetration, Is.EqualTo(12f).Within(0.001f));
            Assert.That(contact.HitPosition, Is.EqualTo(new Vector3(3500f, 240f, 2048f)));
            Assert.That(contact.CorrectedPosition, Is.EqualTo(new Vector3(3499f, 240f, 2048f)));
            Assert.That(contact.InwardNormal, Is.EqualTo(Vector3.left));
        }

        [Test]
        public void CornerContactUsesDiagonalNormalAndEuclideanPenetration()
        {
            bool outside = WorldBoundaryForceField.TryGetContact(
                new Vector3(3512f, 100f, 3520f), Min, Max, 1f, out WorldBoundaryContact contact);

            Assert.That(outside, Is.True);
            Assert.That(contact.Penetration, Is.EqualTo(Mathf.Sqrt(12f * 12f + 20f * 20f))
                .Within(0.001f));
            Assert.That(Vector3.Dot(
                contact.InwardNormal,
                new Vector3(-1f, 0f, -1f).normalized), Is.GreaterThan(0.9999f));
            Assert.That(contact.CorrectedPosition, Is.EqualTo(new Vector3(3499f, 100f, 3499f)));
        }

        [Test]
        public void ReboundPreservesVerticalAndTangentVelocity()
        {
            Vector3 reflected = WorldBoundaryForceField.ReflectVelocity(
                new Vector3(80f, 7f, 12f),
                Vector3.left,
                0.82f,
                32f);

            Assert.That(reflected.x, Is.EqualTo(-65.6f).Within(0.001f));
            Assert.That(reflected.y, Is.EqualTo(7f).Within(0.001f));
            Assert.That(reflected.z, Is.EqualTo(12f).Within(0.001f));
        }

        [Test]
        public void StationaryContactReceivesMinimumReturnSpeed()
        {
            Vector3 reflected = WorldBoundaryForceField.ReflectVelocity(
                Vector3.zero,
                Vector3.left,
                0.82f,
                32f);

            Assert.That(reflected, Is.EqualTo(Vector3.left * 32f));
        }

        [TestCase(8.99f, 0.139f, false)]
        [TestCase(9f, 0.01f, true)]
        [TestCase(0.1f, 0.14f, true)]
        public void ReboundWaitsForDistanceOrTimeFailSafe(
            float penetration,
            float elapsed,
            bool expected)
        {
            Assert.That(
                WorldBoundaryForceField.ShouldBounce(penetration, elapsed, 9f, 0.14f),
                Is.EqualTo(expected));
        }

        [Test]
        public void NearestBoundarySupportsRemoteSnapshotCueReconstruction()
        {
            bool resolved = WorldBoundaryForceField.TryGetNearestBoundary(
                new Vector3(3488f, 240f, 2000f),
                Min,
                Max,
                out Vector3 hit,
                out Vector3 outward,
                out float distance);

            Assert.That(resolved, Is.True);
            Assert.That(distance, Is.EqualTo(12f).Within(0.001f));
            Assert.That(hit, Is.EqualTo(new Vector3(3500f, 240f, 2000f)));
            Assert.That(outward, Is.EqualTo(Vector3.right));
        }
    }
}
