using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Pins vehicle re-supply. A destroyed Shrike used to be gone for the rest of the
    /// session: <see cref="MatchWorldReset"/> revived structures but skipped vehicles,
    /// and although <see cref="VehicleStation.SpawnVehicle"/> existed, nothing drove it
    /// periodically offline (playtest F-series, "vehicles never respawn").
    ///
    /// Two owners split that between them and both are guarded here — the station's own
    /// timer *during* a match, and the world reset *across* a restart.
    ///
    /// PlayMode rather than EditMode: <see cref="Health"/> ends a vehicle through
    /// <c>Object.Destroy</c>, which does not land until the end of the frame, so the
    /// dead→respawned transition is not observable in an EditMode test.
    ///
    /// <b>D-3 M4 — what these fixtures now cover, and what they deliberately do not.</b>
    /// The station no longer infers death from <c>_liveVehicle == null</c>: it subscribes to
    /// <see cref="Health.DespawnExecuted"/>, raised at the single removal site by whichever
    /// branch performs the removal `[C-D3-3]`. The vehicles below are UNBOUND — no session,
    /// no entity id — so they exercise the ungoverned branch, which is not a fixture
    /// shortcut but a real shipping configuration (the offline-stepping fallback with no sim
    /// host, and every <c>destroyOnDeath</c> deployable that never entered a registry). The
    /// GOVERNED branch — the registration door, the deferred body, the stage-11 executor —
    /// is covered by <c>D3VehicleLifecyclePlayModeTests</c>, which builds a bound server
    /// session; splitting them keeps each fixture's failure legible instead of making these
    /// three station tests depend on a whole simulation host.
    ///
    /// <b>Neighbour safety.</b> PlayMode tests share one scene, and these fixtures both
    /// count vehicles and run a world-wide reset. Everything below is therefore scoped to
    /// vehicles *this* test created (see <see cref="_baseline"/>) and staged far from the
    /// origin: counting globally made these pass alone and fail in a full run, and a
    /// TearDown that destroyed every <see cref="VehicleRoot"/> in the scene would have
    /// sabotaged whichever test ran next.
    ///
    /// <b>Known red in a full run.</b> These pass in isolation but fail in the whole
    /// PlayMode suite, on an exception they do not cause: an earlier fixture leaves a rig
    /// whose GroundProbe has no ISimWorldQuery binding, and it throws every FixedUpdate
    /// for the rest of the run. Waiting out a respawn timer means waiting in fixed steps,
    /// so these collect it — exactly as VisualHarness and WorldQuerySharedSceneTests
    /// already do. <c>LogAssert.ignoreFailingMessages</c> does not help: it covers
    /// unexpected error logs, not unhandled exceptions. They are carried in
    /// Tools/testledger/expected-failures.tsv against that leak and should go green on
    /// their own the moment the bots T2 binding migration lands — at which point the rows
    /// should be deleted, not renewed.
    /// </summary>
    public sealed class VehicleRespawnPlayModeTests
    {
        /// <summary>Far from the origin, where the other PlayMode fixtures build.</summary>
        static readonly Vector3 Pad = new Vector3(6000f, 0f, 6000f);

        readonly List<GameObject> _created = new List<GameObject>();
        readonly HashSet<GameObject> _baseline = new HashSet<GameObject>();

        [SetUp]
        public void SetUp()
        {
            // Whatever the neighbours left behind is not ours to count or to clean up.
            _baseline.Clear();
            foreach (VehicleRoot root in Object.FindObjectsByType<VehicleRoot>())
                if (root != null) _baseline.Add(root.gameObject);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in _created)
                if (go != null) Object.DestroyImmediate(go);
            _created.Clear();

            // Also removes vehicles a station summoned during the test, which were never
            // tracked — but never anything that predates it.
            foreach (VehicleRoot root in Object.FindObjectsByType<VehicleRoot>())
                if (root != null && !_baseline.Contains(root.gameObject))
                    Object.DestroyImmediate(root.gameObject);

            MatchWorldReset.CaptureSceneVehicles(); // leave no snapshot of ours behind
            MatchWorldReset.Despawn = null;
        }

        GameObject Track(GameObject go)
        {
            _created.Add(go);
            return go;
        }

        /// <summary>Vehicles this test is responsible for, ignoring the neighbours'.</summary>
        int OwnVehicleCount()
        {
            int n = 0;
            foreach (VehicleRoot root in Object.FindObjectsByType<VehicleRoot>())
                if (root != null && !_baseline.Contains(root.gameObject)) n++;
            return n;
        }

        /// <summary>
        /// A stand-in for a scene-baked vehicle: adoption only looks for a live
        /// same-team <see cref="VehicleRoot"/>, so this needs no prefab. Dies for real
        /// (<c>destroyOnDeath</c>), which is what arms the station's timer.
        /// </summary>
        GameObject MakeSceneVehicle(Vector3 position, Team team, VehicleDefinition def = null)
        {
            var go = Track(new GameObject("SceneShrike"));
            go.transform.position = position;

            var health = go.AddComponent<Health>();
            health.maxHealth = 100f;
            health.category = HealthCategory.Vehicle;
            health.destroyOnDeath = true;
            health.team = team;
            health.displayName = "Shrike";
            health.SetHealth(100f);

            go.AddComponent<VehicleRoot>().def = def;
            return go;
        }

        GameObject MakeStation(Vector3 position, Team team, string defaultVehicleId,
            float respawnSeconds)
        {
            var go = Track(new GameObject("VehicleStation"));
            go.transform.position = position;

            // Added last so Awake sees the finished object; the station has no Health or
            // PoweredObject here, which reads as "powered and functional" by design.
            var station = go.AddComponent<VehicleStation>();
            station.team = team;
            station.defaultVehicleId = defaultVehicleId;
            station.respawnSeconds = respawnSeconds;
            station.adoptRadius = 60f;
            return go;
        }

        static void Kill(Health health) => health.ApplyDamage(new DamageInfo
        {
            amount = health.maxHealth * 10f,
            type = DamageType.Explosive,
            sourceTeam = Team.Beta
        });

        // ------------------------------------------------------------- station timer

        [UnityTest]
        public IEnumerator StationRespawnsItsAdoptedSceneVehicleAfterItDies()
        {
            GameObject vehicle = MakeSceneVehicle(Pad + new Vector3(10f, 0f, 0f), Team.Alpha);
            MakeStation(Pad, Team.Alpha, "Shrike", 0.2f);

            yield return null; // Start() runs: the station adopts the parked vehicle

            Assert.That(OwnVehicleCount(), Is.EqualTo(1), "fixture should start with one vehicle");

            Kill(vehicle.GetComponent<Health>());
            yield return null; // deferred Destroy lands

            Assert.That(vehicle == null, Is.True, "the scene vehicle should be destroyed outright");
            Assert.That(OwnVehicleCount(), Is.Zero, "no vehicle should exist while the timer runs");

            // respawnSeconds is counted in fixed steps, so wait in fixed steps.
            for (int i = 0; i < 120 && OwnVehicleCount() == 0; i++)
                yield return new WaitForFixedUpdate();

            Assert.That(OwnVehicleCount(), Is.EqualTo(1),
                "the station should have respawned its default vehicle");
        }

        [UnityTest]
        public IEnumerator StationWithoutADefaultVehicleIdNeverRespawns()
        {
            // The inspector contract is "Empty = auto-respawn disabled". Worth pinning:
            // an empty id reaching SpawnVehicle would only warn, so a regression here
            // would be silent rather than loud.
            GameObject vehicle = MakeSceneVehicle(Pad + new Vector3(10f, 0f, 0f), Team.Alpha);
            MakeStation(Pad, Team.Alpha, string.Empty, 0.2f);

            yield return null;
            Kill(vehicle.GetComponent<Health>());
            yield return null;

            for (int i = 0; i < 60; i++)
                yield return new WaitForFixedUpdate();

            Assert.That(OwnVehicleCount(), Is.Zero,
                "a station with no default vehicle id must not summon anything");
        }

        [UnityTest]
        public IEnumerator StationDoesNotAdoptTheOtherTeamsVehicle()
        {
            GameObject vehicle = MakeSceneVehicle(Pad + new Vector3(10f, 0f, 0f), Team.Beta);
            MakeStation(Pad, Team.Alpha, "Shrike", 0.2f);

            yield return null;
            Kill(vehicle.GetComponent<Health>());
            yield return null;

            for (int i = 0; i < 60; i++)
                yield return new WaitForFixedUpdate();

            Assert.That(OwnVehicleCount(), Is.Zero,
                "an Alpha station must not have been watching a Beta vehicle");
        }

        [UnityTest]
        public IEnumerator StationRespawnsTheAdoptedTypeNotItsDefault()
        {
            // Playtest F0051: a station that adopted a scene-baked Havoc used to respawn
            // its defaultVehicleId (Shrike) — the pad silently swapped vehicle types on
            // the first death. The respawn must replace like with like.
            var havoc = Resources.Load<VehicleDefinition>(TarsiegePaths.VehicleDir + "Havoc");
            Assert.That(havoc, Is.Not.Null, "fixture needs the real Havoc definition");

            GameObject vehicle = MakeSceneVehicle(Pad + new Vector3(10f, 0f, 0f), Team.Alpha, havoc);
            MakeStation(Pad, Team.Alpha, "Shrike", 0.2f);

            yield return null; // Start() runs: the station adopts the parked Havoc
            Kill(vehicle.GetComponent<Health>());
            yield return null;

            for (int i = 0; i < 120 && OwnVehicleCount() == 0; i++)
                yield return new WaitForFixedUpdate();

            VehicleRoot spawned = null;
            foreach (VehicleRoot root in Object.FindObjectsByType<VehicleRoot>())
                if (root != null && !_baseline.Contains(root.gameObject)) spawned = root;

            Assert.That(spawned, Is.Not.Null, "the station should have respawned something");
            Assert.That(spawned.def, Is.EqualTo(havoc),
                "the respawn must be the adopted vehicle's type, not defaultVehicleId");
        }

        [UnityTest]
        public IEnumerator TwoStationsNeverAdoptTheSameVehicle()
        {
            // Playtest F0051 (the other half): two stations parked near one vehicle both
            // adopted it and both armed respawn timers — one death produced two vehicles.
            GameObject vehicle = MakeSceneVehicle(Pad + new Vector3(10f, 0f, 0f), Team.Alpha);
            MakeStation(Pad, Team.Alpha, "Shrike", 0.2f);
            MakeStation(Pad + new Vector3(20f, 0f, 0f), Team.Alpha, "Shrike", 0.2f);

            yield return null; // both Start() adoptions run; first claim must win
            Kill(vehicle.GetComponent<Health>());
            yield return null;

            for (int i = 0; i < 120 && OwnVehicleCount() == 0; i++)
                yield return new WaitForFixedUpdate();
            // Give a hypothetical second timer time to double-spawn before counting.
            for (int i = 0; i < 30; i++)
                yield return new WaitForFixedUpdate();

            Assert.That(OwnVehicleCount(), Is.EqualTo(1),
                "one dead vehicle must produce exactly one respawn, not one per station");
        }

        // --------------------------------------------------------------- world reset

        [UnityTest]
        public IEnumerator MatchWorldResetReinstantiatesDestroyedSceneVehicles()
        {
            var def = Resources.Load<VehicleDefinition>(TarsiegePaths.VehicleDir + "Shrike");
            Assert.That(def, Is.Not.Null, "fixture needs the real Shrike definition");

            GameObject vehicle = MakeSceneVehicle(Pad, Team.Alpha, def);
            MatchWorldReset.CaptureSceneVehicles(); // staged after scene load; see the seam's docs

            Kill(vehicle.GetComponent<Health>());
            yield return null;
            Assert.That(vehicle == null, Is.True);
            Assert.That(OwnVehicleCount(), Is.Zero);

            MatchWorldReset.Run(0UL);

            // Asserted on the world rather than on Report.VehiclesRestored: that counter
            // also ticks for every vehicle merely healed in place, including any the
            // neighbouring fixtures left registered.
            Assert.That(OwnVehicleCount(), Is.EqualTo(1),
                "a restarted match should not begin without its vehicles");
        }

        [UnityTest]
        public IEnumerator MatchWorldResetLeavesAnOccupiedPadAlone()
        {
            // The station may have already respawned onto the same pad mid-match;
            // re-instantiating the snapshot inside it would detonate both on contact.
            var def = Resources.Load<VehicleDefinition>(TarsiegePaths.VehicleDir + "Shrike");
            Assert.That(def, Is.Not.Null);

            GameObject vehicle = MakeSceneVehicle(Pad, Team.Alpha, def);
            MatchWorldReset.CaptureSceneVehicles();

            Kill(vehicle.GetComponent<Health>());
            yield return null;

            // Something else parks on the pad before the reset runs.
            MakeSceneVehicle(Pad + new Vector3(2f, 0f, 0f), Team.Alpha, def);

            MatchWorldReset.Run(0UL);

            Assert.That(OwnVehicleCount(), Is.EqualTo(1),
                "the occupied pad should have been skipped, not double-stacked");
        }
    }
}
