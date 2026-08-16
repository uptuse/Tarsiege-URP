using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Lifecycle
{
    /// <summary>
    /// Launch track — THE PROJECTILE EXEMPLAR. The Spinfusor disc is the first projectile
    /// that exists on every peer instead of on the server alone, and these are the tests
    /// for the two halves that make that true without one new protocol byte:
    ///
    /// <list type="number">
    /// <item><description>The <b>ledger half</b>: a row in
    /// <c>Tools/boundary/a2/network-prefabs.tsv</c> is the ONLY thing that turns a
    /// projectile into a network prefab, and the forged asset must carry what the row
    /// promises — NetworkObject, §C11 policy, NetworkTransform, and a
    /// DefaultNetworkPrefabs entry. The negative direction matters just as much: NGO's
    /// NetworkPrefabProcessor auto-registers ANY imported prefab carrying a
    /// NetworkObject, so an unledgered projectile that "harmlessly" gained one would
    /// register itself behind our back and fail A2-003 on the next import.</description></item>
    /// <item><description>The <b>placement half</b>: an authoritative spawn is rented
    /// where it belongs rather than at the world origin, because
    /// <c>NetworkObject.Spawn()</c> serialises the transform it finds AT THE CALL.
    /// Without this the disc is replicated as a teleport in from (0,0,0).</description></item>
    /// </list>
    ///
    /// <para><b>The exemplar was repeated, not replaced.</b> The disc-named tests below are
    /// kept verbatim as the worked example; the projectile-repeats wave added the
    /// <see cref="Ledgered"/> table and three tests that apply the same three claims to
    /// every ledgered projectile — 7004-7009 then, 7004-7012 since the base-defense wave
    /// added the three TURRET rounds — plus a pin on the ones that stay OUT. The
    /// per-projectile tests go further than the disc's in one place: they compare the
    /// forged prefab's whole §C11 policy against the ledger CELLS, because
    /// NetworkEntityPolicyAuthoring's own defaults (OwnerPredicted, DistanceTiered) are a
    /// plausible-looking classification, so an unstamped component does not read as an
    /// empty one.</para>
    ///
    /// <para><b>These tests are red until the forge runs.</b> The asset assertions read
    /// the prefab on disk, which is forge output: after a ledger edit the sequence is
    /// ForgePrefabs → <c>Tarsiege/Build/Forge Network Prefab Content</c> → tests. A red
    /// here after a ledger edit means the forge has not run, which is exactly the failure
    /// the vehicles shipped with for weeks.</para>
    /// </summary>
    [TestFixture]
    public sealed class L2ProjectileNetworkIdentityTests
    {
        const string ProjectileDir = "Assets/Resources/Prefabs/Projectiles/";
        const string DiscPath = ProjectileDir + "Proj_Disc.prefab";
        const uint DiscStableId = 7004U;
        const string LedgerPath = "Tools/boundary/a2/network-prefabs.tsv";
        const string PrefabListPath = "Assets/DefaultNetworkPrefabs.asset";

        /// <summary>
        /// Every projectile the §C11 ledger declares, and the weapon(s) that fire it.
        /// 7004 is the exemplar this fixture was written for; 7005-7009 are the
        /// mechanical repeat that took the exemplar to the remaining PLAIN projectiles.
        ///
        /// <para>Two entries name TWO weapons, and that is the shape, not an accident:
        /// one prefab is fired by two weapon defs (Blaster + VehicleBlaster;
        /// GrenadeLauncher + HandGrenade). The PREFAB gets one ledger row and one §C8
        /// identity, while the LIFECYCLE catalog is keyed per firing weapon — which is
        /// why the two ids can never be merged into one number.</para>
        /// </summary>
        static readonly LedgeredProjectile[] Ledgered =
        {
            new LedgeredProjectile("Proj_Disc", 7004U, "Spinfusor"),
            new LedgeredProjectile("Proj_Blaster", 7005U, "Blaster", "VehicleBlaster"),
            new LedgeredProjectile("Proj_Plasma", 7006U, "Plasma"),
            new LedgeredProjectile("Proj_Mortar", 7007U, "Mortar"),
            new LedgeredProjectile("Proj_Grenade", 7008U, "GrenadeLauncher", "HandGrenade"),
            new LedgeredProjectile("Proj_Bomb", 7009U, "HavocBomb"),
            // The base-defense wave. These three differ from the six above in exactly one
            // way that matters to this fixture: their firing weapon assets live in
            // Resources/Data/Turrets/, not Resources/Data/Weapons/. That is not a
            // cosmetic difference — ProjectileCatalog scanned only the second directory,
            // so a turret shot had a protocol id, a prefab and a ledger row and STILL
            // resolved to lifecycle.unknown_content at spawn time. The catalog now scans
            // both, and CatalogMapsEveryLedgeredProjectile is what would have caught it.
            new LedgeredProjectile("Proj_TurretAA", 7010U, "TurretAAShot"),
            new LedgeredProjectile("Proj_TurretPlasma", 7011U, "TurretPlasmaShot"),
            new LedgeredProjectile("Proj_TurretMortar", 7012U, "TurretMortarShot")
        };

        /// <summary>
        /// The projectiles that stay OUT of the ledger ON PURPOSE. Each is excluded for a
        /// reason that would have to be retired before it could be ledgered, so an entry
        /// appearing in network-prefabs.tsv is a claim that the reason no longer holds:
        ///
        /// <list type="bullet">
        /// <item><description><c>Proj_DiscBE</c> — emitted by BloodEagleForge, which does
        /// not call SaveProjectile, so a row here would promise a NetworkObject no forge
        /// stamps.</description></item>
        /// <item><description><c>Proj_Missile</c> — MissileLauncher is <c>homing:1</c>, and
        /// ProjectileCatalog.IsMigrated excludes homing weapons by the same predicate the
        /// fire path uses, so it has no bound spawn to replicate (F2c). The Missile SENTRY
        /// barrel fires this same prefab and is excluded by the same predicate in
        /// BaseTurret.TryFireBound, so the two halves cannot drift apart.</description></item>
        /// </list>
        ///
        /// <para><b>The three turret projectiles left this list in the base-defense
        /// wave</b>, and the reason they were here is worth keeping: they were excluded
        /// because "turret shots have no PackController owner and still run the legacy fire
        /// path". Half of that is still true — a turret still has no PackController, and
        /// its round is still stepped by <c>Projectile.Update</c> rather than by
        /// <c>ProjectileSystem</c>. What changed is that owning the INSTANCE and stepping
        /// the FLIGHT turned out to be separable: <c>BaseTurret</c> spawns through the
        /// lifecycle (identity, placement, NGO) and releases through
        /// <c>IBoundProjectileOwner</c>, while the flight stays legacy. Ledgering them is
        /// therefore a claim about visibility, not a claim that turret fire is
        /// tick-driven.</para>
        /// </summary>
        static readonly string[] DeliberatelyUnledgered =
        {
            "Proj_DiscBE", "Proj_Missile"
        };

        sealed class LedgeredProjectile
        {
            public readonly string Name;
            public readonly uint StableId;
            public readonly string[] Weapons;

            public LedgeredProjectile(string name, uint stableId, params string[] weapons)
            {
                Name = name;
                StableId = stableId;
                Weapons = weapons;
            }

            public string Path => ProjectileDir + Name + ".prefab";

            public override string ToString() => Name + " (" + StableId + ")";
        }

        readonly List<GameObject> _cleanup = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _cleanup.Count; i++)
                if (_cleanup[i] != null)
                    UnityEngine.Object.DestroyImmediate(_cleanup[i]);
            _cleanup.Clear();
        }

        static string RepositoryRoot() =>
            Directory.GetParent(Application.dataPath).FullName;

        /// <summary>prefab_path → stable_id, straight out of the §C11 ledger.</summary>
        static Dictionary<string, uint> DeclaredPrefabs()
        {
            string path = Path.Combine(RepositoryRoot(), LedgerPath);
            Assert.That(File.Exists(path), Is.True, LedgerPath + " is missing");

            var declared = new Dictionary<string, uint>();
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.TrimEnd();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                string[] cells = line.Split('\t');
                if (cells.Length < 2 || cells[0] == "prefab_path") continue;
                if (!uint.TryParse(cells[1], out uint id)) continue;
                declared[cells[0].Trim()] = id;
            }
            return declared;
        }

        /// <summary>prefab_path → the whole row, so the POLICY cells can be compared
        /// against what the forge actually stamped on the prefab.</summary>
        static Dictionary<string, string[]> DeclaredRows()
        {
            string path = Path.Combine(RepositoryRoot(), LedgerPath);
            Assert.That(File.Exists(path), Is.True, LedgerPath + " is missing");

            var rows = new Dictionary<string, string[]>();
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.TrimEnd();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                string[] cells = line.Split('\t');
                if (cells.Length < 9 || cells[0] == "prefab_path") continue;
                if (!uint.TryParse(cells[1], out uint _)) continue;
                rows[cells[0].Trim()] = cells;
            }
            return rows;
        }

        // ----------------------------------------------------------- the ledger half

        [Test]
        public void TheLedgerDeclaresTheDiscAndTheForgedAssetCarriesWhatItPromises()
        {
            Dictionary<string, uint> declared = DeclaredPrefabs();
            Assert.That(declared.ContainsKey(DiscPath), Is.True,
                "the disc has no §C11 row; without one NetworkIdentityForge leaves it " +
                "alone and it stays server-only");
            Assert.That(declared[DiscPath], Is.EqualTo(DiscStableId));

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DiscPath);
            Assert.That(prefab, Is.Not.Null, DiscPath);

            Assert.That(prefab.GetComponent<NetworkObject>(), Is.Not.Null,
                "no NetworkObject: Netcode discards the DefaultNetworkPrefabs entry as an " +
                "invalid network prefab at startup and the disc spawns for nobody. Re-run " +
                "ForgePrefabs.");

            var policy = prefab.GetComponent<NetworkEntityPolicyAuthoring>();
            Assert.That(policy, Is.Not.Null,
                "no serialized §C11 policy — a row in a text file is not a classification " +
                "the runtime can read");
            Assert.That(policy.StableContentId, Is.EqualTo(DiscStableId));

            var sync = prefab.GetComponent<NetworkTransform>();
            Assert.That(sync, Is.Not.Null,
                "no NetworkTransform: the disc would spawn on every client and then never " +
                "move, because Tarsiege's own v12 channel replicates avatars only");
            Assert.That(sync.Interpolate, Is.True);
            Assert.That(sync.InLocalSpace, Is.False);
            Assert.That(sync.SyncScaleX || sync.SyncScaleY || sync.SyncScaleZ, Is.False,
                "a projectile never rescales; shipping scale is bandwidth paid per disc " +
                "in flight");
        }

        [Test]
        public void TheDiscIsRegisteredWithNetcode()
        {
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(PrefabListPath);
            Assert.That(list, Is.Not.Null, PrefabListPath);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DiscPath);
            Assert.That(prefab, Is.Not.Null, DiscPath);
            Assert.That(list.Contains(prefab), Is.True,
                "the disc is not in " + PrefabListPath + " — a client has no entry to " +
                "instantiate from, so the server's spawn message names a prefab the " +
                "client cannot build. Re-run ForgePrefabs.");
        }

        [Test]
        public void UnledgeredProjectilesCarryNoNetworkIdentity()
        {
            Dictionary<string, uint> declared = DeclaredPrefabs();
            string[] guids = AssetDatabase.FindAssets(
                "t:Prefab", new[] { "Assets/Resources/Prefabs/Projectiles" });
            Assert.That(guids.Length, Is.GreaterThan(1),
                "the projectile folder should hold the whole family");

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (declared.ContainsKey(path)) continue;

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;
                Assert.That(prefab.GetComponent<NetworkObject>(), Is.Null,
                    path + " carries a NetworkObject with no §C11 row. NGO's " +
                    "NetworkPrefabProcessor auto-appends it to DefaultNetworkPrefabs on " +
                    "import, which fails A2-003 — identity must stay ledger-gated.");
            }
        }

        [Test]
        public void ThePrefabIdAndTheFiringWeaponsContentIdAreDifferentNumbers()
        {
            // The disc answers to TWO ids on purpose, and confusing them is the trap this
            // pins. 7004 is the PREFAB's §C8 identity — what DefaultNetworkPrefabs, the
            // content manifest and the D-9 canonical digest key on. The disc's LIFECYCLE
            // spawn is keyed by the firing weapon instead (ProjectileCatalog, R12), so the
            // Spinfusor's 4015 is the number PackController hands the backend. They live
            // in one dictionary inside the backend's catalog and must never collide.
            Assert.That(
                ContentManifestIds.NetworkPrefab.TryGetValue(DiscPath, out uint prefabId),
                Is.True, "ContentManifestIds is stale — re-run gen_manifest_ids.py");
            Assert.That(prefabId, Is.EqualTo(DiscStableId));

            Assert.That(
                WeaponTypeIds.TryFromLegacyWeaponId("Spinfusor", out StableContentId weapon),
                Is.True);
            Assert.That(weapon.Value, Is.Not.EqualTo(prefabId));

            var catalog = new Dictionary<uint, GameObject>();
            ProjectileCatalog.AddTo(catalog);
            Assert.That(catalog.ContainsKey(weapon.Value), Is.True,
                "the Spinfusor's projectile is absent from the catalog — its spawn would " +
                "be refused mid-match as lifecycle.unknown_content");
            Assert.That(catalog.ContainsKey(DiscStableId), Is.False,
                "7004 is the prefab id and must not also key the lifecycle catalog: " +
                "PooledEntityLifecycleBackend.FromNetworkPrefabs merges the network-prefab " +
                "ids with this dictionary and throws on a duplicate");
        }

        // ---------------------------------------- the ledger half, all nine projectiles

        [Test]
        public void TheLedgerDeclaresExactlyTheNineLedgeredProjectiles()
        {
            Dictionary<string, uint> declared = DeclaredPrefabs();

            foreach (LedgeredProjectile projectile in Ledgered)
            {
                Assert.That(declared.ContainsKey(projectile.Path), Is.True,
                    projectile + " has no §C11 row; without one NetworkIdentityForge " +
                    "leaves it alone and it stays server-only — lethal on every peer, " +
                    "visible on none");
                Assert.That(declared[projectile.Path], Is.EqualTo(projectile.StableId),
                    projectile.Path + " changed its stable id; §C8 identity is append-only");
            }

            foreach (string name in DeliberatelyUnledgered)
            {
                string path = ProjectileDir + name + ".prefab";
                Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(path), Is.Not.Null,
                    path + " — this fixture pins an EXCLUSION, so the prefab vanishing " +
                    "silently turns the pin into a tautology");
                Assert.That(declared.ContainsKey(path), Is.False,
                    path + " gained a §C11 row. Read the DeliberatelyUnledgered doc " +
                    "before deleting this line: Proj_DiscBE is not routed through " +
                    "SaveProjectile, and Proj_Missile is homing and therefore outside " +
                    "ProjectileCatalog — and outside BaseTurret.TryFireBound, which " +
                    "declines on the same predicate. A row for either promises a forged, " +
                    "catalogued spawn that does not exist.");
            }

            int projectileRows = 0;
            foreach (KeyValuePair<string, uint> pair in declared)
                if (pair.Key.StartsWith(ProjectileDir, StringComparison.Ordinal))
                    projectileRows++;
            Assert.That(projectileRows, Is.EqualTo(Ledgered.Length),
                "the ledger holds a projectile row this fixture does not know about — " +
                "add it to Ledgered (with its firing weapons) or to " +
                "DeliberatelyUnledgered, because an unpinned row is exactly the silent " +
                "registration D9's inventory pin exists to catch");
        }

        [Test]
        public void EveryLedgeredProjectileCarriesWhatItsRowPromises()
        {
            Dictionary<string, string[]> rows = DeclaredRows();
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(PrefabListPath);
            Assert.That(list, Is.Not.Null, PrefabListPath);

            foreach (LedgeredProjectile projectile in Ledgered)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(projectile.Path);
                Assert.That(prefab, Is.Not.Null, projectile.Path);

                Assert.That(prefab.GetComponent<NetworkObject>(), Is.Not.Null,
                    projectile + ": no NetworkObject. Netcode discards the " +
                    "DefaultNetworkPrefabs entry as an invalid network prefab at startup " +
                    "and it spawns for nobody. Re-run ForgePrefabs.");

                var policy = prefab.GetComponent<NetworkEntityPolicyAuthoring>();
                Assert.That(policy, Is.Not.Null,
                    projectile + ": no serialized §C11 policy — a row in a text file is " +
                    "not a classification the runtime can read");
                Assert.That(policy.StableContentId, Is.EqualTo(projectile.StableId),
                    projectile.Path);

                // The stamped policy must be the ROW's policy. Both defaults on
                // NetworkEntityPolicyAuthoring (OwnerPredicted, DistanceTiered) are wrong
                // for a projectile, so an unstamped component reads as a plausible
                // classification rather than as an empty one — which is why this compares
                // against the ledger cells instead of against literals.
                string[] cells = rows[projectile.Path];
                EntityPolicy built = policy.BuildPolicy();
                AssertCell(projectile, "authority", built.Authority.ToString(), cells[2]);
                AssertCell(projectile, "simulation", built.Simulation.ToString(), cells[3]);
                AssertCell(projectile, "replication", built.Replication.ToString(), cells[4]);
                AssertCell(projectile, "persistence", built.Persistence.ToString(), cells[5]);
                AssertCell(projectile, "visibility", built.Visibility.ToString(), cells[6]);
                AssertCell(projectile, "lifecycle", built.Lifecycle.ToString(), cells[7]);
                AssertCell(projectile, "relevance", built.Relevance.ToString(), cells[8]);

                var sync = prefab.GetComponent<NetworkTransform>();
                Assert.That(sync, Is.Not.Null,
                    projectile + ": no NetworkTransform — it would spawn on every client " +
                    "and then never move, because Tarsiege's own v12 channel replicates " +
                    "avatars only");
                Assert.That(sync.Interpolate, Is.True, projectile.Path);
                Assert.That(sync.InLocalSpace, Is.False, projectile.Path);
                Assert.That(sync.SyncScaleX || sync.SyncScaleY || sync.SyncScaleZ, Is.False,
                    projectile + ": a projectile never rescales; shipping scale is " +
                    "bandwidth paid per projectile IN FLIGHT");

                Assert.That(list.Contains(prefab), Is.True,
                    projectile + " is not in " + PrefabListPath + " — a client has no " +
                    "entry to instantiate from, so the server's spawn message names a " +
                    "prefab the client cannot build. Re-run ForgePrefabs.");
            }
        }

        static void AssertCell(
            LedgeredProjectile projectile, string column, string stamped, string declared)
        {
            Assert.That(stamped, Is.EqualTo(declared.Trim()),
                projectile + ": the forged prefab's " + column + " is '" + stamped +
                "' but network-prefabs.tsv declares '" + declared.Trim() + "'. The row " +
                "is the source; re-run ForgePrefabs so NetworkPolicyForge restamps it.");
        }

        [Test]
        public void EveryFiringWeaponIdIsDistinctFromItsPrefabIdAndIsCatalogued()
        {
            // The 7004 exemplar's trap, applied to all six: a projectile answers to TWO
            // ids on purpose. 700x is the PREFAB's §C8 identity (DefaultNetworkPrefabs,
            // the content manifest, the D-9 canonical digest); the LIFECYCLE spawn is
            // keyed by the firing weapon's 40xx instead (ProjectileCatalog, R12), which is
            // the number PackController hands the backend. PooledEntityLifecycleBackend
            // .FromNetworkPrefabs merges both into one dictionary and throws on a
            // duplicate, so the two id spaces must never meet.
            var catalog = new Dictionary<uint, GameObject>();
            ProjectileCatalog.AddTo(catalog);

            foreach (LedgeredProjectile projectile in Ledgered)
            {
                Assert.That(
                    ContentManifestIds.NetworkPrefab.TryGetValue(
                        projectile.Path, out uint prefabId),
                    Is.True, projectile + ": ContentManifestIds is stale — re-run " +
                    "gen_manifest_ids.py");
                Assert.That(prefabId, Is.EqualTo(projectile.StableId));
                Assert.That(catalog.ContainsKey(projectile.StableId), Is.False,
                    projectile + ": the prefab id must not also key the lifecycle catalog");

                Assert.That(projectile.Weapons.Length, Is.GreaterThan(0), projectile.Path);
                foreach (string weaponId in projectile.Weapons)
                {
                    Assert.That(
                        WeaponTypeIds.TryFromLegacyWeaponId(
                            weaponId, out StableContentId weapon),
                        Is.True, weaponId + " has no registered protocol id");
                    Assert.That(weapon.Value, Is.Not.EqualTo(prefabId), weaponId);
                    Assert.That(catalog.ContainsKey(weapon.Value), Is.True,
                        weaponId + "'s projectile is absent from the catalog — its spawn " +
                        "would be refused mid-match as lifecycle.unknown_content");
                    Assert.That(catalog[weapon.Value].name, Is.EqualTo(projectile.Name),
                        weaponId + " resolves to a different projectile prefab than the " +
                        "one its ledger row covers; two weapons sharing one prefab share " +
                        "one row, and this is the assertion that keeps that true");
                }
            }
        }

        // -------------------------------------------------------- the placement half

        PooledEntityLifecycleBackend Backend(out GameObject template)
        {
            template = new GameObject("L2PlacementTemplate");
            _cleanup.Add(template);
            return new PooledEntityLifecycleBackend(
                new Dictionary<uint, GameObject> { { 9101U, template } }, 8);
        }

        static EntityLifecycleRequest Spawn(ulong entity, ulong sequence,
            PredictionId? prediction = null) =>
            new EntityLifecycleRequest(
                EntityLifecycleKind.Spawn,
                new EntityId(entity),
                prediction,
                new StableContentId(9101U),
                new SimTick(4UL),
                sequence);

        GameObject SpawnedObject(IEntityLifecycleInstance instance)
        {
            var component = instance as Component;
            Assert.That(component, Is.Not.Null);
            _cleanup.Add(component.gameObject);
            return component.gameObject;
        }

        [Test]
        public void APlacedSpawnIsRentedAtThePlacementNotTheOrigin()
        {
            PooledEntityLifecycleBackend backend = Backend(out _);
            var muzzle = new Vector3(120f, 40f, -75f);
            Quaternion aim = Quaternion.Euler(0f, 90f, 0f);

            backend.SetNextSpawnPlacement(muzzle, aim);
            Assert.That(
                backend.TrySpawnAuthoritative(
                    Spawn(11UL, 1UL), out IEntityLifecycleInstance instance, out string code),
                Is.True, code);

            GameObject spawned = SpawnedObject(instance);
            Assert.That(spawned.transform.position, Is.EqualTo(muzzle).Using(Vector3Compare),
                "the instance must already be at the muzzle when NetworkObject.Spawn() " +
                "serialises its transform, or every remote client sees the disc fly in " +
                "from the world origin");
            Assert.That(Quaternion.Angle(spawned.transform.rotation, aim),
                Is.LessThan(0.01f));
        }

        [Test]
        public void APlacementIsConsumedByExactlyOneSpawn()
        {
            PooledEntityLifecycleBackend backend = Backend(out _);
            var muzzle = new Vector3(10f, 2f, 3f);

            backend.SetNextSpawnPlacement(muzzle, Quaternion.identity);
            Assert.That(backend.TrySpawnAuthoritative(
                Spawn(21UL, 1UL), out IEntityLifecycleInstance first, out string firstCode),
                Is.True, firstCode);
            Assert.That(SpawnedObject(first).transform.position,
                Is.EqualTo(muzzle).Using(Vector3Compare));

            Assert.That(backend.TrySpawnAuthoritative(
                Spawn(22UL, 2UL), out IEntityLifecycleInstance second, out string secondCode),
                Is.True, secondCode);
            Assert.That(SpawnedObject(second).transform.position,
                Is.EqualTo(Vector3.zero).Using(Vector3Compare),
                "a stale placement would put the next spawn — a different weapon, a " +
                "different owner — at the last shooter's muzzle");
        }

        [Test]
        public void ClearingDropsAnUnconsumedPlacement()
        {
            PooledEntityLifecycleBackend backend = Backend(out _);
            backend.SetNextSpawnPlacement(new Vector3(5f, 5f, 5f), Quaternion.identity);
            backend.ClearNextSpawnPlacement();

            Assert.That(backend.TrySpawnAuthoritative(
                Spawn(31UL, 1UL), out IEntityLifecycleInstance instance, out string code),
                Is.True, code);
            Assert.That(SpawnedObject(instance).transform.position,
                Is.EqualTo(Vector3.zero).Using(Vector3Compare),
                "a refused shot clears its placement in a finally; nothing may inherit it");
        }

        [Test]
        public void APredictedSpawnNeverConsumesAPlacement()
        {
            PooledEntityLifecycleBackend backend = Backend(out _);
            var muzzle = new Vector3(-40f, 12f, 8f);
            backend.SetNextSpawnPlacement(muzzle, Quaternion.identity);

            Assert.That(backend.TrySpawnPredicted(
                Spawn(401UL, 1UL, new PredictionId(9UL)),
                out IPredictedArtifact artifact, out string predictedCode),
                Is.True, predictedCode);
            var predicted = artifact as Component;
            Assert.That(predicted, Is.Not.Null);
            _cleanup.Add(predicted.gameObject);

            // §C5 layer 2a: a predicted artifact is local-only and never reaches NGO, so
            // it has no spawn message to place. The placement belongs to the authoritative
            // spawn that will merge it.
            Assert.That(backend.TrySpawnAuthoritative(
                Spawn(41UL, 2UL), out IEntityLifecycleInstance instance, out string code),
                Is.True, code);
            Assert.That(SpawnedObject(instance).transform.position,
                Is.EqualTo(muzzle).Using(Vector3Compare));
        }

        [Test]
        public void AnUnplacedSpawnBehavesExactlyAsItDidBefore()
        {
            PooledEntityLifecycleBackend backend = Backend(out _);
            Assert.That(backend.TrySpawnAuthoritative(
                Spawn(51UL, 1UL), out IEntityLifecycleInstance instance, out string code),
                Is.True, code);
            Assert.That(SpawnedObject(instance).transform.position,
                Is.EqualTo(Vector3.zero).Using(Vector3Compare));
        }

        // ------------------------------------------------- the two halves, joined up

        [Test]
        public void TheBoundProjectileSpawnDeclaresItsMuzzleBeforeAskingTheLifecycle()
        {
            var owner = new GameObject("L2ProjectileOwner");
            _cleanup.Add(owner);
            PackController packs = owner.AddComponent<PackController>();

            var seam = new RecordingLifecycleSeam(_cleanup);
            packs.BindEntityLifecycle(seam, seam, new EntityId(88UL));

            Assert.That(
                WeaponTypeIds.TryFromLegacyWeaponId("Spinfusor", out StableContentId weapon),
                Is.True);

            var muzzle = new Vector3(3f, 1.6f, 12f);
            Assert.That(packs.TrySpawnBoundProjectile(
                    weapon.Value, 0, 90UL, muzzle, Quaternion.identity,
                    out GameObject instance, out EntityId _, out ulong _),
                Is.True);
            Assert.That(instance, Is.Not.Null);

            // ORDER IS THE ASSERTION. The NGO spawn happens inside Apply, so a placement
            // declared after it is a replicated teleport rather than a spawn position.
            CollectionAssert.AreEqual(
                new[] { "place", "apply", "clear" }, seam.Calls);
            Assert.That(seam.PlacementAtApply, Is.EqualTo(muzzle).Using(Vector3Compare));
        }

        /// <summary>
        /// A lifecycle + resolver + placement sink in one object, recording the ORDER in
        /// which <see cref="PackController"/> touches them. It is deliberately not the
        /// production backend: the production backend consumes the placement privately,
        /// and what needs proving here is the caller's sequencing, not the consumer's.
        /// </summary>
        sealed class RecordingLifecycleSeam
            : IEntityLifecycle, IEntityInstanceResolver, IAuthoritativeSpawnPlacement
        {
            readonly List<GameObject> _cleanup;
            readonly List<string> _calls = new List<string>();
            readonly Dictionary<ulong, LifecycleEntityTag> _live =
                new Dictionary<ulong, LifecycleEntityTag>();
            Vector3 _pending;

            public RecordingLifecycleSeam(List<GameObject> cleanup) => _cleanup = cleanup;

            public IReadOnlyList<string> Calls => _calls;
            public Vector3 PlacementAtApply { get; private set; }

            public void SetNextSpawnPlacement(Vector3 position, Quaternion rotation)
            {
                _calls.Add("place");
                _pending = position;
            }

            public void ClearNextSpawnPlacement() => _calls.Add("clear");

            public EntityLifecycleResult Apply(in EntityLifecycleRequest request)
            {
                _calls.Add("apply");
                PlacementAtApply = _pending;

                var go = new GameObject("L2RecordedInstance");
                _cleanup.Add(go);
                _live[request.Entity.Value] = go.AddComponent<LifecycleEntityTag>();
                return new EntityLifecycleResult(true, false, request.Entity, string.Empty);
            }

            public bool TryResolve(EntityId entity, out IEntityLifecycleInstance instance)
            {
                bool found = _live.TryGetValue(entity.Value, out LifecycleEntityTag tag);
                instance = tag;
                return found;
            }
        }

        static readonly IEqualityComparer<Vector3> Vector3Compare = new Vector3Comparer();

        sealed class Vector3Comparer : IEqualityComparer<Vector3>
        {
            public bool Equals(Vector3 left, Vector3 right) =>
                (left - right).sqrMagnitude < 1e-6f;

            public int GetHashCode(Vector3 value) => value.GetHashCode();
        }
    }
}
