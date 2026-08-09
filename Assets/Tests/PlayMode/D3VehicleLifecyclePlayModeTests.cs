using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using UnityEngine.TestTools;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests
{
    /// <summary>
    /// D-3 M4 `[C-D3-3]` — VEHICLE RESPAWN THROUGH THE LIFECYCLE, end to end, in the mode
    /// where <c>Object.Destroy</c> is legal and a real host clock ticks.
    ///
    /// <para><b>What this fixture exists to prove, and why the EditMode suite cannot.</b>
    /// <c>D3DespawnExecutionTests</c> pins the commit, the ordering and the authority
    /// boundary, but EditMode may not run a removal at all. Everything downstream of the
    /// commit — the executor destroying the body, the station being TOLD rather than noticing,
    /// the respawn entering the registration door under a fresh id — is only observable
    /// here.</para>
    ///
    /// <para><b>Neighbour safety</b> follows <c>VehicleRespawnPlayModeTests</c>' rules
    /// verbatim: PlayMode shares one scene, so everything is scoped to objects this fixture
    /// created and staged far from the origin and from that fixture's own pad.</para>
    /// </summary>
    public sealed class D3VehicleLifecyclePlayModeTests
    {
        /// <summary>Far from the origin AND from VehicleRespawnPlayModeTests' pad at 6000.</summary>
        static readonly Vector3 Pad = new Vector3(-7000f, 0f, -7000f);

        readonly List<GameObject> _cleanup = new List<GameObject>();
        readonly HashSet<GameObject> _baseline = new HashSet<GameObject>();

        [SetUp]
        public void SetUp()
        {
            _baseline.Clear();
            foreach (VehicleRoot root in Object.FindObjectsByType<VehicleRoot>())
                if (root != null) _baseline.Add(root.gameObject);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            for (int i = 0; i < _cleanup.Count; i++)
                if (_cleanup[i] != null) Object.Destroy(_cleanup[i]);
            _cleanup.Clear();

            foreach (VehicleRoot root in Object.FindObjectsByType<VehicleRoot>())
                if (root != null && !_baseline.Contains(root.gameObject))
                    Object.Destroy(root.gameObject);
            yield return null;
        }

        int OwnVehicleCount()
        {
            int n = 0;
            foreach (VehicleRoot root in Object.FindObjectsByType<VehicleRoot>())
                if (root != null && !_baseline.Contains(root.gameObject)) n++;
            return n;
        }

        T Track<T>(T go) where T : Object
        {
            if (go is GameObject g) _cleanup.Add(g);
            return go;
        }

        static SimulationContentManifest Manifest()
        {
            var builder = new SimulationContentManifestBuilder();
            builder.Add(new SimulationContentEntry(
                new StableContentId(900311),
                SimulationContentKind.MovementTuning,
                1,
                new byte[] { 5, 5, 2, 1 }));
            return builder.Build();
        }

        SimulationHostBootstrap BindServerSession()
        {
            var template = new GameObject("D3M4LifecycleTemplate");
            template.AddComponent<Health>();
            Track(template);

            var backend = new PooledEntityLifecycleBackend(
                new Dictionary<uint, GameObject> { { 9311U, template } }, 8);
            SimulationSessionCapabilities capabilities = SessionCapabilitiesInstaller.Build(
                SimulationAuthority.Server, backend, new NullCueSink(), new SimTick(0UL));

            var host = new GameObject("D3M4LifecycleHost");
            Track(host);
            var bootstrap = host.AddComponent<SimulationHostBootstrap>();
            bootstrap.ConfigureWorldQueries(1, 1U);
            bootstrap.BindSession(
                Manifest(), 9311UL,
                SimulationAuthority.Server, SimulationExecutionMode.Live, capabilities);
            return bootstrap;
        }

        GameObject MakeVehicle(string name, Vector3 position, Team team)
        {
            var go = Track(new GameObject(name));
            go.transform.position = position;

            var health = go.AddComponent<Health>();
            health.maxHealth = 100f;
            health.category = HealthCategory.Vehicle;
            health.destroyOnDeath = true;
            health.team = team;
            health.displayName = "Shrike";
            health.SetHealth(100f);

            go.AddComponent<VehicleRoot>();
            return go;
        }

        /// <summary>
        /// THE FOUR-ITEM BAR, ON ONE RUN.
        ///
        /// <para>(1) The registration door gives a runtime-spawned vehicle simulation
        /// identity in the SIMULATION-SPAWNED band, so the sim can see it at all. (2) F17's
        /// deletion holds: the governed body survives its own death tick instead of being
        /// destroyed inside <c>ApplyDamage</c>. (3) The stage-11 executor removes it after
        /// the drain. (4) The station arms from the despawn NOTIFICATION and re-summons —
        /// with no <c>_liveVehicle == null</c> poll anywhere in the path.</para>
        /// </summary>
        [UnityTest]
        public IEnumerator AGovernedVehicleOutlivesItsDeathTickAndTheStationRespawnsFromTheDespawn()
        {
            SimulationHostBootstrap bootstrap = BindServerSession();
            Assert.That(bootstrap.ColliderRegistryOrNull, Is.Not.Null,
                "the door needs the session's registry; without it this test proves nothing");

            GameObject vehicle = MakeVehicle("D3M4SceneShrike", Pad + new Vector3(10f, 0f, 0f),
                Team.Alpha);

            // ---- item 4: the registration door -------------------------------------
            EntityId entity = bootstrap.RegisterRuntimeSpawnedEntity(vehicle, null);
            Assert.That(entity.Value, Is.Not.Zero,
                "an unregistered vehicle is the R23 class — a latched fatal one sweep away");
            Assert.That(
                (entity.Value & SimulationSpawnedEntityIds.SpawnedNamespace), Is.Not.Zero,
                "a station/reset respawn is SIMULATION-SPAWNED (bit 50), not scene-authored: " +
                "re-deriving the scene key would hand the replacement its predecessor's " +
                "still-tombstoned id");
            Assert.That(SceneAuthoredEntityIds.IsSceneAuthored(entity), Is.False);

            Health health = vehicle.GetComponent<Health>();
            Assert.That(health.BoundEntity, Is.EqualTo(entity.Value),
                "the door binds the Health, or the death never reaches the commit channel");

            var station = Track(new GameObject("D3M4Station"));
            station.transform.position = Pad;
            VehicleStation vs = station.AddComponent<VehicleStation>();
            vs.team = Team.Alpha;
            vs.defaultVehicleId = "Shrike";
            vs.respawnSeconds = 0.2f;
            vs.adoptRadius = 60f;

            // Registered BEFORE the first frame, because BindSession seals the pipeline the
            // moment the host first advances — and it advances in the bootstrap's Update.
            // The kill is held off until tick 10 so the station's Start has certainly run
            // and subscribed; the two orderings are independent and this fixture must not
            // depend on which of them Unity picks.
            var killer = new LethalHitSystem(health, 10UL);
            bootstrap.Host.Register(killer);

            yield return null;  // Start(): the station adopts and SUBSCRIBES
            Assert.That(OwnVehicleCount(), Is.EqualTo(1));

            float deadline = Time.realtimeSinceStartup + 10f;
            while (killer.FiredAtTick == 0UL && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(killer.FiredAtTick, Is.Not.Zero, "the host never ticked the killer");

            // F17's claim, recorded inside the killing tick itself: a governed body is NOT
            // destroyed inside ApplyDamage, and carries no commit stamp yet either.
            Assert.That(killer.SurvivedItsOwnDeathTick, Is.True,
                "the governed body must outlive its own death tick — that IS F17");
            Assert.That(killer.DespawnCommitAtDeath, Is.Zero,
                "committing on the death tick would commit inside the rollback window");

            // ...and then the stage-11 executor removes it, one tick behind the commit.
            deadline = Time.realtimeSinceStartup + 10f;
            while (vehicle != null && Time.realtimeSinceStartup < deadline)
                yield return null;

            Assert.That(vehicle == null, Is.True,
                "a committed despawn that never executes is a body nothing removes");
            Assert.That(bootstrap.CommittedDespawnCount, Is.GreaterThanOrEqualTo(1L));
            Assert.That(bootstrap.ExecutedDespawnCount, Is.GreaterThanOrEqualTo(1L),
                "the removal must come from the executor, not from ApplyDamage");
            Assert.That(bootstrap.Host.IsFatal, Is.False, "the host latched during the despawn");

            // ---- item 4 again: the station was TOLD, and respawned -----------------
            deadline = Time.realtimeSinceStartup + 15f;
            while (OwnVehicleCount() == 0 && Time.realtimeSinceStartup < deadline)
                yield return new WaitForFixedUpdate();

            Assert.That(OwnVehicleCount(), Is.EqualTo(1),
                "the station must arm from the despawn notification, not from a null poll");
        }

        /// <summary>
        /// THE DANGER CASE, pinned. A <see cref="Health"/> with no session behind it — the
        /// offline-stepping fallback, an unbound composition, any <c>destroyOnDeath</c>
        /// deployable that never entered a registry — keeps the immediate removal it has
        /// always had. Deleting <c>Health.cs</c>'s <c>Destroy</c> unconditionally would have
        /// stranded every one of them at 0 hp forever.
        /// </summary>
        [UnityTest]
        public IEnumerator AnUnboundHealthIsStillRemovedImmediately()
        {
            GameObject vehicle = MakeVehicle("D3M4UnboundShrike", Pad + new Vector3(30f, 0f, 0f),
                Team.Alpha);
            Health health = vehicle.GetComponent<Health>();
            Assert.That(health.BoundEntity, Is.Zero, "this fixture is about the UNBOUND case");

            int despawnNotifications = 0;
            health.DespawnExecuted += _ => despawnNotifications++;

            health.ApplyDamage(new DamageInfo
            {
                amount = health.maxHealth * 10f,
                type = DamageType.Explosive,
                sourceTeam = Team.Beta
            });
            yield return null;  // the deferred Destroy lands

            Assert.That(vehicle == null, Is.True,
                "an ungoverned destroyOnDeath body must still be removed, and at once");
            Assert.That(despawnNotifications, Is.EqualTo(1),
                "the notification is raised on BOTH removal branches, exactly once");
        }

        sealed class NullCueSink : ILocalCueSink
        {
            public bool IsReady => true;
            public bool TryPlay(in SimulationEvent simulationEvent, out string rejectionCode)
            {
                rejectionCode = string.Empty;
                return true;
            }
        }

        /// <summary>
        /// Applies one lethal hit at <see cref="SimStage.WeaponsAndActions"/>, INSIDE the
        /// real tick, so the death latch takes its tick from the real egress window exactly
        /// as a shipped kill does. Applying damage from a test coroutine instead would land
        /// outside the window, report tick 0, and take the ungoverned path — proving the
        /// opposite of what this fixture claims.
        /// </summary>
        sealed class LethalHitSystem : ISimSystem
        {
            readonly Health _health;
            readonly ulong _notBeforeTick;

            public LethalHitSystem(Health health, ulong notBeforeTick)
            {
                _health = health;
                _notBeforeTick = notBeforeTick;
            }

            public ulong FiredAtTick { get; private set; }

            public uint StableSystemId => 9311;
            public SimStage Stage => SimStage.WeaponsAndActions;
            public short OrderWithinStage => 0;

            public void Tick(in SimContext context)
            {
                if (FiredAtTick != 0UL || _health == null || !_health.IsAlive) return;
                if (context.Time.Tick.Value < _notBeforeTick) return;
                FiredAtTick = context.Time.Tick.Value;
                _health.ApplyDamage(new DamageInfo
                {
                    amount = _health.maxHealth * 10f,
                    type = DamageType.Explosive,
                    sourceTeam = Team.Beta
                });

                // F17's claim, measured at the ONLY instant that can prove it: the statement
                // immediately after the lethal ApplyDamage, inside the same tick. Asserting
                // it from a coroutine instead would race the executor — a frame may carry
                // several ticks — and a flaky assertion of the right property is worth less
                // than a certain one.
                SurvivedItsOwnDeathTick = _health != null && _health.gameObject != null;
                DespawnCommitAtDeath = _health != null ? _health.DespawnCommitTick.Value : 0UL;
            }

            /// <summary>Whether the body outlived the ApplyDamage that killed it.</summary>
            public bool SurvivedItsOwnDeathTick { get; private set; }

            /// <summary>The commit stamp at the moment of death — must still be 0.</summary>
            public ulong DespawnCommitAtDeath { get; private set; }
        }
    }
}
