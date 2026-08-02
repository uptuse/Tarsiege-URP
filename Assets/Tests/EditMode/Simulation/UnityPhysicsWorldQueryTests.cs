using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class UnityPhysicsWorldQueryTests
    {
        const int Layer = 31;
        const uint Mask = 1u << Layer;

        GameObject _firstOwner;
        GameObject _secondOwner;
        GameObject _thirdOwner;

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject owner in
                     new[] { _firstOwner, _secondOwner, _thirdOwner })
            {
                if (owner != null) Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void ExactFullOutputOverflowAndSourceOverflowAreDistinct()
        {
            Collider first = Create(ref _firstOwner, 2f, 10);
            Collider second = Create(ref _secondOwner, 4f, 20);
            Physics.SyncTransforms();
            SimColliderRegistry registry = SimColliderRegistry.Build(
                new[] { first, second }, Mask);
            var diagnostics = new CountingSimDiagnostics();

            var exactWorld = new UnityPhysicsWorldQuery(
                registry, diagnostics, Config(), SimColliderClassMask.ServerAll, 2);
            var exactHits = new SimQueryHit[2];
            SimQueryResult exact = exactWorld.Raycast(Query(2), exactHits);
            Assert.That(exact.IsExactFull(2), Is.True);

            var outputWorld = new UnityPhysicsWorldQuery(
                registry, diagnostics, Config(), SimColliderClassMask.ServerAll, 2);
            SimQueryResult output = outputWorld.Raycast(
                Query(1), new SimQueryHit[1]);
            Assert.That(output.Overflowed, Is.True);

            var cappedWorld = new UnityPhysicsWorldQuery(
                registry, diagnostics, Config(), SimColliderClassMask.ServerAll, 1);
            Assert.Throws<SimWorldQueryException>(
                () => cappedWorld.Raycast(Query(1), new SimQueryHit[1]));
        }

        [Test]
        public void PredictorFiltersServerOnly()
        {
            Collider collider = Create(
                ref _firstOwner,
                2f,
                7,
                SimColliderClass.ServerOnlyDynamic,
                9);
            Physics.SyncTransforms();
            var world = new UnityPhysicsWorldQuery(
                SimColliderRegistry.Build(new[] { collider }, Mask),
                new CountingSimDiagnostics(),
                Config(),
                SimColliderClassMask.PredictorDefault,
                1);

            Assert.That(
                world.Raycast(Query(1), new SimQueryHit[1]).Count,
                Is.Zero);
        }

        static SimulationConfig Config()
        {
            return new SimulationConfig(
                SimulationProtocol.Version, 60, 2, 1, default, 1);
        }

        static SimRaycastQuery Query(ushort limit)
        {
            return new SimRaycastQuery(
                new SimVec3(0, 10000, 0),
                new SimVec3(1, 0, 0),
                10,
                Mask,
                limit);
        }

        static Collider Create(
            ref GameObject owner,
            float x,
            uint id,
            SimColliderClass colliderClass = SimColliderClass.StaticLevel,
            ulong entityId = 0)
        {
            owner = new GameObject(id.ToString()) { layer = Layer };
            owner.transform.position = new Vector3(x, 10000, 0);
            BoxCollider collider = owner.AddComponent<BoxCollider>();
            owner.AddComponent<SimColliderAuthoring>().Configure(
                id, entityId, colliderClass);
            return collider;
        }
    }
}
