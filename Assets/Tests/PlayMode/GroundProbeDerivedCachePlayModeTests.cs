using System.Collections;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests
{
    public sealed class GroundProbeDerivedCachePlayModeTests
    {
        sealed class FlatWorld : ISimWorldQuery
        {
            static readonly SimQueryHit Hit = new SimQueryHit(
                new StableColliderId(77),
                new EntityId(88),
                SimColliderClass.StaticLevel,
                100,
                0.1f,
                new SimVec3(0f, 0f, 0f),
                new SimVec3(0f, 1f, 0f));

            public SimQueryResult Raycast(
                in SimRaycastQuery query,
                SimQueryHit[] results)
            {
                results[0] = Hit;
                return new SimQueryResult(1, false);
            }

            public SimQueryResult SphereCast(
                in SimSphereCastQuery query,
                SimQueryHit[] results)
            {
                results[0] = Hit;
                return new SimQueryResult(1, false);
            }

            public SimQueryResult OverlapSphere(
                in SimOverlapSphereQuery query,
                SimQueryHit[] results)
            {
                results[0] = Hit;
                return new SimQueryResult(1, false);
            }
        }

        [UnityTest]
        public IEnumerator PoisonedProbeCachesDoNotChangeNextGameplayResult()
        {
            GameObject left = NewProbe("left", out GroundProbe a);
            GameObject right = NewProbe("right", out GroundProbe b);
            try
            {
                var world = new FlatWorld();
                a.BindWorldQuery(world);
                b.BindWorldQuery(world);

                Poison(a, new Vector3(1f, 0f, 0f), false, 89f);
                Poison(b, new Vector3(-1f, 0f, 0f), true, 1f);

                a.Probe(1f / 60f);
                b.Probe(1f / 60f);

                Assert.That(a.Grounded, Is.EqualTo(b.Grounded));
                Assert.That(a.Normal, Is.EqualTo(b.Normal));
                Assert.That(a.GroundAngle, Is.EqualTo(b.GroundAngle));
                Assert.That(
                    a.GroundColliderId,
                    Is.EqualTo(b.GroundColliderId));
                Assert.That(
                    a.GroundEntityId,
                    Is.EqualTo(b.GroundEntityId));
                Assert.That(a.Grounded, Is.True);
                Assert.That(a.Normal, Is.EqualTo(Vector3.up));
            }
            finally
            {
                Object.Destroy(left);
                Object.Destroy(right);
            }

            yield return null;
        }

        static GameObject NewProbe(
            string name,
            out GroundProbe probe)
        {
            var go = new GameObject(name);
            go.AddComponent<CharacterController>();
            probe = go.AddComponent<GroundProbe>();
            return go;
        }

        static void Poison(
            GroundProbe probe,
            Vector3 normal,
            bool grounded,
            float angle)
        {
            const BindingFlags Flags =
                BindingFlags.Instance | BindingFlags.NonPublic;

            typeof(GroundProbe).GetField("_normal", Flags)
                .SetValue(probe, normal);
            typeof(GroundProbe).GetField(
                    "<Grounded>k__BackingField", Flags)
                .SetValue(probe, grounded);
            typeof(GroundProbe).GetField(
                    "<GroundAngle>k__BackingField", Flags)
                .SetValue(probe, angle);
            typeof(GroundProbe).GetField(
                    "<GroundColliderId>k__BackingField", Flags)
                .SetValue(probe, new StableColliderId(999));
            typeof(GroundProbe).GetField(
                    "<GroundEntityId>k__BackingField", Flags)
                .SetValue(probe, new EntityId(1000));
        }
    }
}
