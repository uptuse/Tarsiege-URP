using System.Collections;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    public sealed class WorldQuerySharedSceneTests
    {
        const int Layer = 31;
        const uint Mask = 1u << Layer;

        readonly GameObject[] _owners = new GameObject[3];

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject owner in _owners)
            {
                if (owner != null) Object.DestroyImmediate(owner);
            }
        }

        [UnityTest]
        public IEnumerator SharedSceneOrderAndSphereInitialOverlapAreStable()
        {
            for (int i = 0; i < _owners.Length; i++)
            {
                _owners[i] = new GameObject(i.ToString()) { layer = Layer };
                _owners[i].transform.position = new Vector3(3, 10000, 0);
                _owners[i].AddComponent<BoxCollider>();
                _owners[i].AddComponent<SimColliderAuthoring>().Configure(
                    (uint)(30 - i * 10),
                    (ulong)(i + 1),
                    SimColliderClass.DeterministicDynamic);
            }

            Physics.SyncTransforms();
            var colliders = new Collider[]
            {
                _owners[0].GetComponent<Collider>(),
                _owners[1].GetComponent<Collider>(),
                _owners[2].GetComponent<Collider>()
            };
            var world = new UnityPhysicsWorldQuery(
                SimColliderRegistry.Build(colliders, Mask),
                new CountingSimDiagnostics(),
                new SimulationConfig(1, 60, 2, 1, default, 1),
                SimColliderClassMask.ServerAll,
                3);
            var hits = new SimQueryHit[3];
            var ray = new SimRaycastQuery(
                new SimVec3(0, 10000, 0),
                new SimVec3(1, 0, 0),
                10,
                Mask,
                3);

            for (int repetition = 0; repetition < 20; repetition++)
            {
                Assert.That(world.Raycast(ray, hits).Count, Is.EqualTo(3));
                Assert.That(hits[0].ColliderId.Value, Is.EqualTo(10));
            }

            bool legacy = Physics.SphereCast(
                new Vector3(3, 10000, 0),
                1f,
                Vector3.right,
                out _,
                1f,
                unchecked((int)Mask),
                QueryTriggerInteraction.Ignore);
            SimQueryResult overlap = world.SphereCast(
                new SimSphereCastQuery(
                    new SimVec3(3, 10000, 0),
                    new SimVec3(1, 0, 0),
                    1f,
                    1f,
                    Mask,
                    3,
                    SimInitialOverlapPolicy.Exclude),
                hits);
            Assert.That(overlap.Count > 0, Is.EqualTo(legacy));
            if (legacy)
                Assert.That(hits[0].ColliderId.Value, Is.Not.EqualTo(0));

            SimQueryResult included = world.SphereCast(
                new SimSphereCastQuery(
                    new SimVec3(3, 10000, 0),
                    new SimVec3(1, 0, 0),
                    1f,
                    1f,
                    Mask,
                    3,
                    SimInitialOverlapPolicy.Include),
                hits);
            Assert.That(included.Count, Is.GreaterThan(0));
            Assert.That(hits[0].ColliderId.Value, Is.Not.EqualTo(0));

            yield return null;
        }
    }
}
