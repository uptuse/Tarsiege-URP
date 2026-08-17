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
            SpawnAllocator.ExhaustionPolicy = SpawnExhaustionPolicy.PlaceAnyway;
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
            SpawnAllocator.ExhaustionPolicy = SpawnExhaustionPolicy.PlaceAnyway;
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

            // REGISTER BY HAND. `SpawnPoint` puts itself in the registry from `OnEnable`, and
            // EditMode never calls it: MonoBehaviour lifecycle callbacks do not run outside
            // play mode unless the type is [ExecuteAlways], which this one is not.
            //
            // So every marker this helper built was invisible to the allocator, every case
            // below took the no-markers branch, and the suite reported `Fallback` for
            // everything — which is how fourteen of these came to be blessed in
            // expected-failures.tsv as "team spawn allocation fallback rework pending". There
            // was no allocator defect to rework: the fixture never handed it a marker. The
            // four that passed are the two that expect the fallback and the two that compared
            // one fallback sequence against an identical one — false greens, not evidence.
            RegistryOf<SpawnPoint>.Register(sp);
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

        // ------------------------------------------------------------------ two teams at once
        //
        // BOT_PLAN.md T1.4–6's gate is literally "two teams spawn to their own bases,
        // simultaneously, with no duplicate allocation". The cases above prove each half for
        // one team; these prove the conjunction, which is the thing an actual match start does.

        /// <summary>
        /// Alpha's markers are keys 0–3, Beta's are keys 4–7. A whole roster spawns at one
        /// instant — a constant clock, so no reservation has had time to release — and every
        /// body must land on its OWN base's marker, with no marker serving twice.
        /// </summary>
        [Test]
        public void BothTeamsSpawnToTheirOwnBaseSimultaneously()
        {
            for (int i = 0; i < 4; i++) Marker(Team.Alpha, i);
            for (int i = 4; i < 8; i++) Marker(Team.Beta, i);

            var used = new HashSet<int>();
            for (int round = 0; round < 4; round++)
            {
                Assert.That(SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement a), Is.True);
                Assert.That(SpawnAllocator.TryAllocate(Team.Beta, 0f, out SpawnPlacement b), Is.True);

                Assert.That(a.Point.team, Is.EqualTo(Team.Alpha));
                Assert.That(b.Point.team, Is.EqualTo(Team.Beta));
                Assert.That(IndexOf(a), Is.InRange(0, 3), "Alpha must not spawn in Beta's base.");
                Assert.That(IndexOf(b), Is.InRange(4, 7), "Beta must not spawn in Alpha's base.");

                Assert.That(used.Add(IndexOf(a)), Is.True, "A marker served twice.");
                Assert.That(used.Add(IndexOf(b)), Is.True, "A marker served twice.");
            }

            Assert.That(used.Count, Is.EqualTo(8), "Every marker on both bases was used once.");
        }

        /// <summary>
        /// Each team draws from its own <c>RngStream.Spawn</c> sub-stream, keyed by team
        /// index and that team's own request ordinal. So the order the two teams' requests
        /// arrive in cannot change either team's sequence — which is what makes a replay that
        /// interleaves differently (different arrival order, same joins) still reproduce the
        /// same placements.
        /// </summary>
        [Test]
        public void TeamStreamsAreIndependentOfInterleaving()
        {
            for (int i = 0; i < 4; i++) Marker(Team.Alpha, i);
            for (int i = 4; i < 8; i++) Marker(Team.Beta, i);

            // Interleaved.
            var alphaInterleaved = new List<int>();
            var betaInterleaved = new List<int>();
            SpawnAllocator.Reset(4242UL);
            for (int i = 0; i < 4; i++)
            {
                SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement a);
                SpawnAllocator.TryAllocate(Team.Beta, 0f, out SpawnPlacement b);
                alphaInterleaved.Add(IndexOf(a));
                betaInterleaved.Add(IndexOf(b));
            }

            // Sequential: all of Alpha, then all of Beta.
            var alphaSequential = new List<int>();
            var betaSequential = new List<int>();
            SpawnAllocator.Reset(4242UL);
            for (int i = 0; i < 4; i++)
            {
                SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement a);
                alphaSequential.Add(IndexOf(a));
            }
            for (int i = 0; i < 4; i++)
            {
                SpawnAllocator.TryAllocate(Team.Beta, 0f, out SpawnPlacement b);
                betaSequential.Add(IndexOf(b));
            }

            Assert.That(alphaSequential, Is.EqualTo(alphaInterleaved));
            Assert.That(betaSequential, Is.EqualTo(betaInterleaved));
        }

        // ------------------------------------------------------------------ exhaustion
        //
        // The ceiling audit's finding: a base whose markers are all occupied never REFUSED —
        // it fell through to SpawnQuality.Occupied and interpenetrated bodies, and no caller
        // could tell that from a good placement. Exhaustion is now a named state with a
        // policy, and the default is unchanged because for a living player an overlap beats
        // not being in the match.

        [Test]
        public void ExhaustionIsRefusableAndNamesItself()
        {
            Markers(Team.Alpha, 3);
            for (int i = 0; i < 3; i++) _probe.Blocked.Add(i);
            SpawnAllocator.ExhaustionPolicy = SpawnExhaustionPolicy.Refuse;

            bool served = SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p);

            Assert.That(served, Is.False);
            Assert.That(p.Quality, Is.EqualTo(SpawnQuality.Exhausted));
            Assert.That(p.Point, Is.Not.Null,
                "A refusal still says WHERE it would have gone — that is what makes it diagnosable.");
        }

        /// <summary>
        /// The other half of the gate: the default must not have moved. Refusing to spawn a
        /// live player is a worse bug than an overlap, so the shipped behaviour stays, and
        /// what changed is only that a caller can now choose.
        /// </summary>
        [Test]
        public void TheDefaultPolicyStillPlacesRatherThanRefusing()
        {
            Markers(Team.Alpha, 3);
            for (int i = 0; i < 3; i++) _probe.Blocked.Add(i);

            Assert.That(SpawnAllocator.ExhaustionPolicy,
                Is.EqualTo(SpawnExhaustionPolicy.PlaceAnyway));
            Assert.That(SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p), Is.True);
            Assert.That(p.Quality, Is.EqualTo(SpawnQuality.Occupied));
        }

        /// <summary>
        /// Same reason <c>FailedAllocationDoesNotConsumeARequestOrdinal</c> exists: the counter
        /// keys the RNG, so a refusal that advanced it would make two machines whose occupancy
        /// momentarily differed diverge for the rest of the match.
        /// </summary>
        [Test]
        public void ARefusedExhaustionConsumesNoRequestOrdinal()
        {
            Markers(Team.Alpha, 2);
            _probe.Blocked.Add(0);
            _probe.Blocked.Add(1);
            SpawnAllocator.ExhaustionPolicy = SpawnExhaustionPolicy.Refuse;

            SpawnAllocator.TryAllocate(Team.Alpha, 0f, out _);
            SpawnAllocator.TryAllocate(Team.Alpha, 0f, out _);

            Assert.That(SpawnAllocator.RequestsServed(Team.Alpha), Is.Zero);

            // …and the sequence resumes exactly where it would have without the refusals.
            _probe.Blocked.Clear();
            SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement afterRefusals);

            SpawnAllocator.Reset(0UL);
            SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement withoutRefusals);

            Assert.That(IndexOf(afterRefusals), Is.EqualTo(IndexOf(withoutRefusals)),
                "A refusal must be invisible to the deterministic stream.");
        }

        [Test]
        public void ExhaustionIsNotTheSameThingAsHavingNoMarkers()
        {
            // No markers at all is a content bug (Fallback), not a full base.
            Assert.That(SpawnAllocator.IsExhausted(Team.Beta), Is.False);

            Markers(Team.Beta, 2);
            Assert.That(SpawnAllocator.IsExhausted(Team.Beta), Is.False);

            _probe.Blocked.Add(0);
            Assert.That(SpawnAllocator.IsExhausted(Team.Beta), Is.False, "One marker is still free.");

            _probe.Blocked.Add(1);
            Assert.That(SpawnAllocator.IsExhausted(Team.Beta), Is.True);
        }

        /// <summary>
        /// A capacity gate has to be able to ask every tick, so the query must not draw
        /// randomness, take a reservation or consume an ordinal.
        /// </summary>
        [Test]
        public void AskingWhetherABaseIsFullDoesNotPerturbTheSequence()
        {
            Markers(Team.Alpha, 4);

            SpawnAllocator.Reset(99UL);
            var withoutAsking = new List<int>();
            for (int i = 0; i < 4; i++)
            {
                SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p);
                withoutAsking.Add(IndexOf(p));
            }

            SpawnAllocator.Reset(99UL);
            var withAsking = new List<int>();
            for (int i = 0; i < 4; i++)
            {
                Assert.That(SpawnAllocator.IsExhausted(Team.Alpha), Is.False);
                SpawnAllocator.TryAllocate(Team.Alpha, 0f, out SpawnPlacement p);
                withAsking.Add(IndexOf(p));
            }

            Assert.That(withAsking, Is.EqualTo(withoutAsking));
            Assert.That(SpawnAllocator.RequestsServed(Team.Alpha), Is.EqualTo(4));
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
