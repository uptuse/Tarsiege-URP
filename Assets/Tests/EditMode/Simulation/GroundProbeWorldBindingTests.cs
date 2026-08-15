using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests.Simulation
{
    public sealed class GroundProbeWorldBindingTests
    {
        sealed class NoopWorld : ISimWorldQuery
        {
            public SimQueryResult Raycast(
                in SimRaycastQuery query, SimQueryHit[] results) =>
                new SimQueryResult(0, false);

            public SimQueryResult SphereCast(
                in SimSphereCastQuery query, SimQueryHit[] results) =>
                new SimQueryResult(0, false);

            public SimQueryResult OverlapSphere(
                in SimOverlapSphereQuery query, SimQueryHit[] results) =>
                new SimQueryResult(0, false);
        }

        [Test]
        public void OnlyTheOwningWorldCanReleaseAProbeBinding()
        {
            var go = new GameObject("GroundProbeWorldBindingTests");
            try
            {
                GroundProbe probe = go.AddComponent<GroundProbe>();
                var owner = new NoopWorld();
                var foreign = new NoopWorld();

                probe.BindWorldQuery(owner);
                Assert.That(probe.UnbindWorldQuery(foreign), Is.False);
                Assert.That(probe.WorldOrNull, Is.SameAs(owner));
                Assert.Throws<System.InvalidOperationException>(
                    () => probe.BindWorldQuery(foreign));

                Assert.That(probe.UnbindWorldQuery(owner), Is.True);
                Assert.That(probe.WorldOrNull, Is.Null);
                Assert.DoesNotThrow(() => probe.BindWorldQuery(foreign));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
