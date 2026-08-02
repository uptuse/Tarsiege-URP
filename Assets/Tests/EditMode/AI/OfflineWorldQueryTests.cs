using NUnit.Framework;
using Tarsiege;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;

namespace Tarsiege.Tests.EditMode
{
    /// <summary>
    /// Contract tests for the offline ISimWorldQuery: GroundProbe reads
    /// results[0] as the nearest hit and SimQueryHit's constructor rejects a zero
    /// collider id, so nearest-first ordering and synthetic id validity are
    /// load-bearing, not cosmetic.
    /// </summary>
    public class OfflineWorldQueryTests
    {
        GameObject _near;
        GameObject _far;

        [SetUp]
        public void SetUp()
        {
            _near = CreateGroundPlane("QueryTest_Near", new Vector3(0f, -2f, 0f));
            _far = CreateGroundPlane("QueryTest_Far", new Vector3(0f, -10f, 0f));
            Physics.SyncTransforms();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_near);
            Object.DestroyImmediate(_far);
        }

        static GameObject CreateGroundPlane(string name, Vector3 position)
        {
            var go = new GameObject(name) { layer = GameLayers.Terrain };
            go.transform.position = position;
            var box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(100f, 0.5f, 100f);
            return go;
        }

        static SimRaycastQuery DownRay(float maxDistance, ushort limit) => new(
            SimVectors.ToSim(new Vector3(0f, 5f, 0f)),
            SimVectors.ToSim(Vector3.down),
            maxDistance,
            unchecked((uint)GameLayers.GroundMask),
            limit);

        [Test]
        public void Raycast_ReturnsNearestFirst_WithValidSyntheticIds()
        {
            var query = new OfflineWorldQuery();
            var results = new SimQueryHit[4];

            SimQueryResult outcome = query.Raycast(DownRay(50f, 4), results);

            Assert.That(outcome.Count, Is.EqualTo(2), "both planes should be hit");
            Assert.That(results[0].Distance, Is.LessThan(results[1].Distance),
                "results must be nearest-first: GroundProbe reads results[0]");
            Assert.That(results[0].ColliderId.Value, Is.Not.Zero);
            Assert.That(results[1].ColliderId.Value, Is.Not.Zero);
            Assert.That(results[0].Distance, Is.EqualTo(6.75f).Within(0.1f),
                "nearest hit is the top face of the -2m plane");
        }

        [Test]
        public void Raycast_HonoursResultLimit_AndReportsOverflow()
        {
            var query = new OfflineWorldQuery();
            var results = new SimQueryHit[4];

            SimQueryResult outcome = query.Raycast(DownRay(50f, 1), results);

            Assert.That(outcome.Count, Is.EqualTo(1));
            Assert.That(outcome.Overflowed, Is.True,
                "a second in-range hit exists beyond the limit");
        }

        [Test]
        public void SphereCast_GroundProbeShape_FindsNearestGround()
        {
            var query = new OfflineWorldQuery();
            var results = new SimQueryHit[8];
            var sphere = new SimSphereCastQuery(
                SimVectors.ToSim(new Vector3(0f, 5f, 0f)),
                SimVectors.ToSim(Vector3.down),
                0.4f,
                50f,
                unchecked((uint)GameLayers.GroundMask),
                8,
                SimInitialOverlapPolicy.Exclude);

            SimQueryResult outcome = query.SphereCast(sphere, results);

            Assert.That(outcome.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(results[0].Distance, Is.LessThan(8f),
                "nearest surface is the -2m plane");
            Assert.That(SimVectors.ToUnity(results[0].Normal).y,
                Is.GreaterThan(0.9f), "top-face normal points up");
        }

        [Test]
        public void Raycast_MissReturnsZeroCount()
        {
            var query = new OfflineWorldQuery();
            var results = new SimQueryHit[2];
            // Cast upward: nothing above the origin.
            var up = new SimRaycastQuery(
                SimVectors.ToSim(new Vector3(0f, 5f, 0f)),
                SimVectors.ToSim(Vector3.up),
                50f,
                unchecked((uint)GameLayers.GroundMask),
                2);

            SimQueryResult outcome = query.Raycast(up, results);

            Assert.That(outcome.Count, Is.Zero);
            Assert.That(outcome.Overflowed, Is.False);
        }
    }
}
