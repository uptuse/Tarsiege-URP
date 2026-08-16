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
    /// <para><b>These tests are red until the forge runs.</b> The asset assertions read
    /// the prefab on disk, which is forge output: after a ledger edit the sequence is
    /// ForgePrefabs → <c>Tarsiege/Build/Forge Network Prefab Content</c> → tests. A red
    /// here after a ledger edit means the forge has not run, which is exactly the failure
    /// the vehicles shipped with for weeks.</para>
    /// </summary>
    [TestFixture]
    public sealed class L2ProjectileNetworkIdentityTests
    {
        const string DiscPath = "Assets/Resources/Prefabs/Projectiles/Proj_Disc.prefab";
        const uint DiscStableId = 7004U;
        const string LedgerPath = "Tools/boundary/a2/network-prefabs.tsv";
        const string PrefabListPath = "Assets/DefaultNetworkPrefabs.asset";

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
