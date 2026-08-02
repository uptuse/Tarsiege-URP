using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Guards the four properties BOT_PLAN.md T1.5 requires of spawn allocation, each of
    /// which the previous picker lacked: deterministic selection, canonical ordering,
    /// selection without replacement, and an occupancy check.
    ///
    /// The clearance probe is injected, so every case here runs headlessly with no physics
    /// scene and no colliders. That separation is the reason <c>SpawnAllocator</c> holds the
    /// selection rules and <c>PhysicsSpawnClearanceProbe</c> holds the queries.
    /// </summary>
    public class SpawnAllocationTests
    {
        /// <summary>
        /// Keyed on the marker's X decametre so a test can talk about "marker 3" without
        /// depending on float equality of a world position.
        /// </summary>
        class FakeProbe : ISpawnClearanceProbe
        {
            public readonly HashSet<int> Blocked = new HashSet<int>();
            public readonly Dictionary<int, float> HostileAt = new Dictionary<int, float>();

            public static int KeyOf(Vector3 p) => Mathf.RoundToInt(p.x / 10f);

            public bool IsBodyClear(Vector3 standPosition) => !Blocked.Contains(KeyOf(standPosition));

            public float NearestHostileDistance(Vector3 standPosition, Team team) =>
                HostileAt.TryGetValue(KeyOf(standPosition), out float d) ? d : float.PositiveInfinity;
        }

        readonly List<GameObject> _created = new List<GameObject>();
        FakeProbe _probe;

        [SetUp]
        public void SetUp()
        {
            RegistryOf<SpawnPoint>.Items.Clear();
            _probe = new FakeProbe();
            SpawnAllocator.Probe = _probe;
            SpawnAllocator.Reset(0UL);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in _created)
                if (go != null) Object.DestroyImmediate(go);
            _created.Clear();
            RegistryOf<SpawnPoint>.Items.Clear();
            SpawnAllocator.Probe = null; // back to the PhysX-backed default
            SpawnAllocator.Reset(0UL);
        }

        /// <summary>Marker <paramref name="index"/> sits at x = index * 10.</summary>
        SpawnPoint Marker(Team team, int index)
        {
            var go = new GameObject($"Spawn_{team}_{index}");
            go.transform.position = new Vector3(index * 10f, 0f, 0f);
            _created.Add(go);

            var sp = go.AddComponent<SpawnPoint>();
            sp.team = team;
            sp.ordinal = (int)team * 100 + index;
            return sp;
        }

        void Markers(Team team, int count)
        {
            for (int i = 0; i < count; i++) Marker(team, i);
        }

        static int IndexOf(SpawnPlacement placement) => FakeProbe.KeyOf(placement.Position);

        // ------------------------------------------------------------------ no markers

        [Test]
        public void NoMarkersForTeam_ReportsFallback()
        {
            Markers(Team.Alpha, 4);

            bool found = SpawnAllocator.TryAllocate(Team.Beta, 0f, out SpawnPlacement placement);

            Assert.That(found, Is.False);
            Assert.That(placement.Quality, Is.EqualTo(SpawnQuality.Fallback));
            Assert.That(placement.Position, Is.EqualTo(SpawnAllocator.FallbackPosition));
            Assert.That(placement.Point, Is.Null);
        }

        /// <summary>
        /// The regression this whole workstream started from: the shipped scene carried
        /// four markers, all Alpha, so every Beta spawn silently resolved to the world
        /// origin. The fallback is still reachable — but it now reports itself.
        /// </summary>
        [Test]
        public void FallbackIsDistinguishableFromASuccessfulAllocation()
        {
            Markers(Team.Alpha, 1);

            SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement ok);
            SpawnAllocator.TryAllocate(Team.Beta, 0f, out SpawnPlacement bad);

            Assert.That(ok.Quality, Is.Not.EqualTo(SpawnQuality.Fallback));
            Assert.That(bad.Quality, Is.EqualTo(SpawnQuality.Fallback));
        }

        // ------------------------------------------------------------------ team filter

        [Test]
        public void OnlyTheRequestedTeamsMarkersAreConsidered()
        {
            Markers(Team.Alpha, 3);
            SpawnPoint betaOnly = Marker(Team.Beta, 9);

            for (int i = 0; i < 12; i++)
            {
                Assert.That(SpawnAllocator.TryAllocate(Team.Alpha, i, out SpawnPlacement p), Is.True);
                Assert.That(p.Point, Is.Not.EqualTo(betaOnly));
                Assert.That(p.Point.team, Is.EqualTo(Team.Alpha));
            }
        }

        // ------------------------------------------------------------------ determinism

        [Test]
        public void SameSeedAndOrdinal_PicksTheSameMarker()
        {
            Markers(Team.Alpha, 6);

            var first = new List<int>();
            SpawnAllocator.Reset(1234UL);
            for (int i = 0; i < 6; i++)
            {
                SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p);
                first.Add(IndexOf(p));
            }

            var second = new List<int>();
            SpawnAllocator.Reset(1234UL);
            for (int i = 0; i < 6; i++)
            {
                SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p);
                second.Add(IndexOf(p));
            }

            Assert.That(second, Is.EqualTo(first),
                "Selection must be replayable — that is what UnityEngine.Random cost us (§C7).");
        }

        [Test]
        public void DifferentSeeds_ProduceDifferentSequences()
        {
            Markers(Team.Alpha, 8);

            var a = new List<int>();
            SpawnAllocator.Reset(1UL);
            for (int i = 0; i < 8; i++)
            {
                SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p);
                a.Add(IndexOf(p));
            }

            var b = new List<int>();
            SpawnAllocator.Reset(2UL);
            for (int i = 0; i < 8; i++)
            {
                SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p);
                b.Add(IndexOf(p));
            }

            Assert.That(b, Is.Not.EqualTo(a));
        }

        /// <summary>
        /// §C6: ordering is canonical, so it cannot depend on the order the markers
        /// happened to be created (which is what a registry, or a scene hierarchy, gives
        /// you). Two scenes with identical markers in opposite creation order must allocate
        /// identically.
        /// </summary>
        [Test]
        public void OrderingIsCanonical_NotCreationOrder()
        {
            Markers(Team.Alpha, 5);
            SpawnAllocator.Reset(77UL);
            var forward = new List<int>();
            for (int i = 0; i < 5; i++)
            {
                SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p);
                forward.Add(IndexOf(p));
            }

            TearDown();
            SetUp();

            for (int i = 4; i >= 0; i--) Marker(Team.Alpha, i); // reversed creation order
            SpawnAllocator.Reset(77UL);
            var reversed = new List<int>();
            for (int i = 0; i < 5; i++)
            {
                SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p);
                reversed.Add(IndexOf(p));
            }

            Assert.That(reversed, Is.EqualTo(forward));
        }

        // ------------------------------------------------------------------ replacement

        [Test]
        public void ConcurrentAllocations_DoNotShareAMarker()
        {
            Markers(Team.Alpha, 4);

            var used = new HashSet<int>();
            for (int i = 0; i < 4; i++)
            {
                // Constant clock: nothing has had time to release, so every reservation
                // taken in this burst is still held.
                Assert.That(SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p), Is.True);
                Assert.That(used.Add(IndexOf(p)), Is.True,
                    "Selection with replacement is what puts two spawns on one marker.");
            }
            Assert.That(used.Count, Is.EqualTo(4));
        }

        [Test]
        public void ReservationsExpire_SoASmallBaseIsNeverStarved()
        {
            Marker(Team.Alpha, 0);

            Assert.That(SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement first), Is.True);
            Assert.That(first.Quality, Is.EqualTo(SpawnQuality.Clear));

            // Still reserved: the only marker is taken, so quality degrades rather than failing.
            SpawnAllocator.TryAllocate(Team.Alpha, 0.1f, out SpawnPlacement during);
            Assert.That(during.Point, Is.EqualTo(first.Point));

            // Past the window: a clean allocation again.
            SpawnAllocator.TryAllocate(
                Team.Alpha, SpawnAllocator.ReservationSeconds + 1f, out SpawnPlacement after);
            Assert.That(after.Quality, Is.EqualTo(SpawnQuality.Clear));
        }

        // ------------------------------------------------------------------ clearance

        [Test]
        public void OccupiedMarkersAreSkipped()
        {
            Markers(Team.Alpha, 4);
            _probe.Blocked.Add(0);
            _probe.Blocked.Add(1);
            _probe.Blocked.Add(2);

            for (int i = 0; i < 6; i++)
            {
                SpawnAllocator.TryAllocate(Team.Alpha, i * 10f, out SpawnPlacement p);
                Assert.That(IndexOf(p), Is.EqualTo(3), "Only marker 3 is clear.");
            }
        }

        [Test]
        public void EverythingOccupied_StillSpawns_AndSaysSo()
        {
            Markers(Team.Alpha, 3);
            for (int i = 0; i < 3; i++) _probe.Blocked.Add(i);

            Assert.That(SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p), Is.True);
            Assert.That(p.Quality, Is.EqualTo(SpawnQuality.Occupied),
                "Spawning into a body is recoverable; refusing to spawn is not.");
            Assert.That(p.Point, Is.Not.Null);
        }

        // ------------------------------------------------------------------ hostiles

        [Test]
        public void MarkersNearHostilesAreAvoidedWhenAnAlternativeExists()
        {
            Markers(Team.Alpha, 4);
            _probe.HostileAt[0] = 3f;
            _probe.HostileAt[1] = 5f;
            _probe.HostileAt[2] = 10f;
            // marker 3 has no hostile nearby

            for (int i = 0; i < 5; i++)
            {
                SpawnAllocator.TryAllocate(Team.Alpha, i * 10f, out SpawnPlacement p);
                Assert.That(IndexOf(p), Is.EqualTo(3));
                Assert.That(p.Quality, Is.EqualTo(SpawnQuality.Clear));
            }
        }

        [Test]
        public void AllMarkersContested_DegradesToContestedRatherThanFailing()
        {
            Markers(Team.Alpha, 3);
            for (int i = 0; i < 3; i++)
                _probe.HostileAt[i] = SpawnAllocator.PreferredHostileClearance - 1f;

            Assert.That(SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p), Is.True);
            Assert.That(p.Quality, Is.EqualTo(SpawnQuality.Contested));
        }

        [Test]
        public void HostileJustOutsideTheStandoff_CountsAsClear()
        {
            Marker(Team.Alpha, 0);
            _probe.HostileAt[0] = SpawnAllocator.PreferredHostileClearance + 0.5f;

            SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p);
            Assert.That(p.Quality, Is.EqualTo(SpawnQuality.Clear));
        }

        // ------------------------------------------------------------------ bookkeeping

        [Test]
        public void RequestCountAdvancesPerTeam_AndResets()
        {
            Markers(Team.Alpha, 2);
            Markers(Team.Beta, 2);

            SpawnAllocator.TryAllocate(Team.Alpha, 0f, out _);
            SpawnAllocator.TryAllocate(Team.Alpha, 0f, out _);
            SpawnAllocator.TryAllocate(Team.Beta, 0f, out _);

            Assert.That(SpawnAllocator.RequestsServed(Team.Alpha), Is.EqualTo(2));
            Assert.That(SpawnAllocator.RequestsServed(Team.Beta), Is.EqualTo(1));

            SpawnAllocator.Reset(0UL);
            Assert.That(SpawnAllocator.RequestsServed(Team.Alpha), Is.Zero);
            Assert.That(SpawnAllocator.RequestsServed(Team.Beta), Is.Zero);
        }

        [Test]
        public void FailedAllocationDoesNotConsumeARequestOrdinal()
        {
            // Otherwise the counter — which keys the RNG — would advance differently on a
            // machine whose scene happened to be missing markers, and replay would drift.
            SpawnAllocator.TryAllocate(Team.Beta, 0f, out _);
            Assert.That(SpawnAllocator.RequestsServed(Team.Beta), Is.Zero);
        }

        [Test]
        public void PlacementRotationIsYawOnly()
        {
            // A marker's pitch and roll are authoring noise — a spawn must not tip the
            // player over because someone nudged the gizmo. Kept inside the canonical Euler
            // range so the round-trip through eulerAngles is unambiguous.
            SpawnPoint marker = Marker(Team.Alpha, 0);
            marker.transform.rotation = Quaternion.Euler(15f, 45f, 10f);

            SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p);

            Vector3 euler = p.Rotation.eulerAngles;
            Assert.That(Mathf.DeltaAngle(0f, euler.x), Is.EqualTo(0f).Within(0.05f));
            Assert.That(Mathf.DeltaAngle(0f, euler.z), Is.EqualTo(0f).Within(0.05f));
            Assert.That(Mathf.DeltaAngle(45f, euler.y), Is.EqualTo(0f).Within(0.05f));
        }

        [Test]
        public void StandPositionLiftsOffTheAuthoredPlane()
        {
            SpawnPoint marker = Marker(Team.Alpha, 0);

            SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p);

            Assert.That(p.Position.y - marker.transform.position.y,
                Is.EqualTo(SpawnAllocator.GroundLift).Within(0.0001f));
        }

        [Test]
        public void InactiveMarkersAreIgnored()
        {
            SpawnPoint live = Marker(Team.Alpha, 0);
            SpawnPoint disabled = Marker(Team.Alpha, 1);
            disabled.gameObject.SetActive(false);

            for (int i = 0; i < 4; i++)
            {
                SpawnAllocator.TryAllocate(Team.Alpha, i * 10f, out SpawnPlacement p);
                Assert.That(p.Point, Is.EqualTo(live));
            }
        }
    }
}
