using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Lifecycle
{
    /// <summary>
    /// Launch track, BASE DEFENSE — the turret's shot identity and the two networked
    /// deployables, in the shape <c>L2ProjectileNetworkIdentityTests</c> established for
    /// the player's projectiles.
    ///
    /// <para><b>The claim under test is narrow and worth stating before the code.</b> A
    /// turret round is now spawned by the entity lifecycle — which is what gives it a
    /// <c>NetworkObject</c>, a placement that is correct at <c>NetworkObject.Spawn()</c>,
    /// and a client that can see it — while its FLIGHT is still stepped by
    /// <c>Projectile.Update</c>, not by <c>ProjectileSystem</c>. These tests pin the
    /// identity and the ownership. They deliberately make no claim about replay
    /// stability, because turret fire is <c>Update</c>-driven and a replayed tick would
    /// not re-run it at all; that is F3's.</para>
    ///
    /// <para><b>Asset assertions are red until the forge runs.</b> After a ledger edit the
    /// sequence is ForgePrefabs → <c>Tarsiege/Build/Forge Network Prefab Content</c> →
    /// tests. A red here right after a ledger edit means the forge has not run.</para>
    /// </summary>
    [TestFixture]
    public sealed class L2TurretAndDeployableNetworkIdentityTests
    {
        const string DeployableDir = "Assets/Resources/Prefabs/Deployables/";
        const string TurretPath = DeployableDir + "Dep_Turret.prefab";
        const string MinePath = DeployableDir + "Dep_Mine.prefab";
        const string SatchelPath = DeployableDir + "Dep_Satchel.prefab";
        const uint TurretStableId = 7013U;
        const uint MineStableId = 7014U;
        const string LedgerPath = "Tools/boundary/a2/network-prefabs.tsv";
        const string PrefabListPath = "Assets/DefaultNetworkPrefabs.asset";

        /// <summary>
        /// Every deployable and the id its row must carry. The base-defense wave registered
        /// the first two; the deployables-breadth wave registered the rest, so the set is
        /// now closed — <b>this dictionary and the folder must agree exactly</b>, which is
        /// what <c>TheLedgerDeclaresEveryDeployableAndNothingElse</c> asserts.
        /// </summary>
        static readonly Dictionary<string, uint> LedgeredDeployables =
            new Dictionary<string, uint>(StringComparer.Ordinal)
            {
                { DeployableDir + "Dep_Turret.prefab", 7013U },
                { DeployableDir + "Dep_Mine.prefab", 7014U },
                { DeployableDir + "Dep_InvStation.prefab", 7015U },
                { DeployableDir + "Dep_PulseSensor.prefab", 7016U },
                { DeployableDir + "Dep_MotionSensor.prefab", 7017U },
                { DeployableDir + "Dep_Satchel.prefab", 7018U },
            };

        /// <summary>
        /// THE OBJECTS THAT STAY OUT, and the exclusion this fixture now pins instead of
        /// the old four-deployable one. Everything under <c>Prefabs/BaseObjects</c> is
        /// SCENE-AUTHORED: both peers load it from the scene, so it needs no NGO
        /// registration and would be a different mechanism if it had one. What those
        /// objects DO need — health, power and functional state a client can see — is a
        /// protocol atom and cannot be bought with a row here, so a row appearing on one of
        /// them is a sign someone reached for the wrong lever.
        /// </summary>
        const string BaseObjectDir = "Assets/Resources/Prefabs/BaseObjects/";

        static readonly string[] DeliberatelyUnledgeredSceneAuthored =
        {
            "Generator", "ForceField", "ForceField_Large", "InventoryStation",
            "PulseSensorMast", "VehicleStation", "BaseTurret"
        };

        /// <summary>
        /// Every gameplay behaviour that rides a LEDGERED deployable, and the one-word
        /// answer to "what stops this running four times on four peers".
        ///
        /// <para><c>gated</c> means the type stands down on <c>TurretBrain.IsFiringAuthority</c>
        /// and the source is checked for it below — a claim in a comment is not a gate.
        /// <c>reads-only</c> means the type mutates NOTHING, so replicating it duplicates no
        /// simulation; that is the sensors' answer and it is a different answer, not a
        /// weaker one. <c>inert</c> means the component holds authored data and behaviour
        /// that is already server-scoped elsewhere.</para>
        /// </summary>
        static readonly Dictionary<string, string> DeployableBehaviourStandDown =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "Tarsiege.BaseTurret", "gated" },
                { "Tarsiege.TurretBrain", "gated" },
                { "Tarsiege.DeployableMine", "gated" },
                { "Tarsiege.InventoryStation", "gated" },
                { "Tarsiege.PulseSensor", "reads-only" },
                { "Tarsiege.Health", "inert" },
                { "Tarsiege.TargetableEntity", "inert" },
                { "Tarsiege.EnergyPool", "inert" },
                { "Tarsiege.Networking.NetworkEntityPolicyAuthoring", "inert" },
                // Post-forge the ledgered prefabs carry the NGO identity itself; it holds
                // no gameplay behaviour to stand down — spawning is the server's act.
                { "Unity.Netcode.NetworkObject", "inert" },
            };

        /// <summary>Source files backing the <c>gated</c> verdicts above.</summary>
        static readonly Dictionary<string, string> GatedBehaviourSources =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "Tarsiege.BaseTurret", "Assets/Scripts/Runtime/AI/TurretBrain.cs" },
                { "Tarsiege.TurretBrain", "Assets/Scripts/Runtime/AI/TurretBrain.cs" },
                { "Tarsiege.DeployableMine", "Assets/Scripts/Runtime/Weapons/DeployableMine.cs" },
                { "Tarsiege.InventoryStation", "Assets/Scripts/Runtime/Base/InventoryStation.cs" },
            };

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
                rows[cells[0].Trim()] = cells;
            }
            return rows;
        }

        // ------------------------------------------------------------ shot identity

        [Test]
        public void ATurretShotDerivesTheSameIdentityMechanismAnAvatarShotDoes()
        {
            // ONE mechanism, two callers. The salts (4 and 5) and the argument order must
            // be identical, or a turret round and a player round could be told apart by
            // how their ids were built — and worse, a future edit could make one of them
            // collide with a deployable.
            var shooter = new EntityId(
                SceneAuthoredEntityIds.SceneAuthoredNamespace | 4242UL);

            EntityId first = ProjectileEventIdentity.DeriveProjectile(shooter, 1UL, 0);
            EntityId again = ProjectileEventIdentity.DeriveProjectile(shooter, 1UL, 0);
            Assert.That(again.Value, Is.EqualTo(first.Value),
                "derivation must be a pure function of its inputs");

            EntityId second = ProjectileEventIdentity.DeriveProjectile(shooter, 2UL, 0);
            Assert.That(second.Value, Is.Not.EqualTo(first.Value),
                "two shots from one turret must never share an entity id");
        }

        [Test]
        public void ASceneTurretsShotsCannotCollideWithAnAvatarsOrADeployables()
        {
            // The separation is in the INPUT SPACE, not in hash luck: avatars allocate
            // upward from bit 48, scene-authored entities carry bit 49, and
            // simulation-spawned entities carry bit 50. A turret shooter is therefore
            // never a value an avatar shooter can take, so no (shooter, sequence) pair is
            // reachable from both sides.
            var sceneTurret = new EntityId(
                SceneAuthoredEntityIds.SceneAuthoredNamespace | 77UL);
            var avatar = new EntityId((1UL << 48) | 77UL);
            var deployedTurret = SimulationSpawnedEntityIds.DeriveDeployable(avatar, 5UL);

            Assert.That(SceneAuthoredEntityIds.IsSceneAuthored(sceneTurret), Is.True);
            Assert.That(SceneAuthoredEntityIds.IsSceneAuthored(avatar), Is.False);

            var produced = new HashSet<ulong>();
            for (ulong sequence = 1UL; sequence <= 64UL; sequence++)
            {
                Assert.That(produced.Add(
                    ProjectileEventIdentity.DeriveProjectile(sceneTurret, sequence, 0).Value),
                    Is.True, "scene turret sequence " + sequence + " collided");
                Assert.That(produced.Add(
                    ProjectileEventIdentity.DeriveProjectile(avatar, sequence, 0).Value),
                    Is.True, "avatar sequence " + sequence + " collided with a turret's");
                Assert.That(produced.Add(
                    ProjectileEventIdentity.DeriveProjectile(deployedTurret, sequence, 0).Value),
                    Is.True, "deployed turret sequence " + sequence + " collided");
            }
        }

        [Test]
        public void ADespawnRequestNeverReusesItsSpawnsSequence()
        {
            // The lifecycle service keys idempotence on the request sequence ALONE, so a
            // despawn that reused the spawn's number is swallowed as a duplicate and the
            // entity never leaves — a round that stays spawned on every client forever.
            var shooter = new EntityId(
                SceneAuthoredEntityIds.SceneAuthoredNamespace | 11UL);
            ulong spawn = ProjectileEventIdentity.DeriveRequestSequence(shooter, 1UL, 0, 90UL);
            ulong despawn = ProjectileEventIdentity.DeriveRequestSequence(shooter, 2UL, 0, 90UL);
            Assert.That(despawn, Is.Not.EqualTo(spawn));
        }

        // ------------------------------------------------- the shared spawn helper

        [Test]
        public void TheTurretSpawnDeclaresItsMuzzleBeforeAskingTheLifecycle()
        {
            var seam = new RecordingLifecycleSeam(_cleanup);
            var shooter = new EntityId(
                SceneAuthoredEntityIds.SceneAuthoredNamespace | 5150UL);
            var muzzle = new Vector3(-14f, 33f, 210f);

            Assert.That(
                WeaponTypeIds.TryFromLegacyWeaponId("TurretAAShot", out StableContentId shot),
                Is.True, "TurretAAShot must already be a protocol id — no bump is needed");

            Assert.That(BoundProjectileSpawn.TrySpawn(
                    seam, seam, shooter, 1UL, 0, 90UL, shot.Value,
                    muzzle, Quaternion.identity,
                    out GameObject instance, out EntityId entity, out string refusal),
                Is.True, refusal);
            Assert.That(instance, Is.Not.Null);
            Assert.That(entity.Value,
                Is.EqualTo(ProjectileEventIdentity.DeriveProjectile(shooter, 1UL, 0).Value));

            // ORDER IS THE ASSERTION, exactly as it is for the avatar path: the NGO spawn
            // happens inside Apply, so a placement declared after it is a replicated
            // teleport in from the world origin rather than a spawn position.
            CollectionAssert.AreEqual(new[] { "place", "apply", "clear" }, seam.Calls);
            Assert.That((seam.PlacementAtApply - muzzle).sqrMagnitude,
                Is.LessThan(1e-6f));
        }

        [Test]
        public void TheTurretSpawnRefusesByNameRatherThanThrowing()
        {
            var seam = new RecordingLifecycleSeam(_cleanup) { RefuseWith = "lifecycle.unknown_content" };
            var shooter = new EntityId(
                SceneAuthoredEntityIds.SceneAuthoredNamespace | 9UL);

            Assert.That(BoundProjectileSpawn.TrySpawn(
                    seam, seam, shooter, 1UL, 0, 4UL, 4018U,
                    Vector3.zero, Quaternion.identity,
                    out GameObject instance, out EntityId _, out string refusal),
                Is.False);
            Assert.That(instance, Is.Null);
            Assert.That(refusal, Is.EqualTo("lifecycle.unknown_content"));

            // The placement is dropped in a finally even on the refusal path; a stale
            // muzzle would put the NEXT shot — a different turret — at this one's barrel.
            CollectionAssert.AreEqual(new[] { "place", "apply", "clear" }, seam.Calls);
        }

        [Test]
        public void AZeroShooterOrZeroSequenceIsRefusedAtTheDoor()
        {
            var seam = new RecordingLifecycleSeam(_cleanup);
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                BoundProjectileSpawn.TrySpawn(
                    seam, seam, default, 1UL, 0, 4UL, 4018U,
                    Vector3.zero, Quaternion.identity, out _, out _, out _),
                "an unbound composition has nothing to derive identity from and must take " +
                "the legacy path instead of minting a zero-shooter id");
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                BoundProjectileSpawn.TrySpawn(
                    seam, seam, new EntityId(1UL << 49), 0UL, 0, 4UL, 4018U,
                    Vector3.zero, Quaternion.identity, out _, out _, out _));
        }

        // --------------------------------------------------- the turret weapon catalog

        [Test]
        public void EveryTurretBarrelsShotIsInTheLifecycleCatalog()
        {
            // THE DEFECT THIS PINS: ProjectileCatalog scanned Resources/Data/Weapons only,
            // while every turret's projectile-weapon asset lives in Resources/Data/Turrets.
            // A turret shot therefore had a protocol id, a prefab, and (after this wave) a
            // ledger row, and would still have been refused mid-match as
            // lifecycle.unknown_content the first time a turret fired.
            var catalog = new Dictionary<uint, GameObject>();
            ProjectileCatalog.AddTo(catalog);

            foreach (string weaponId in
                     new[] { "TurretAAShot", "TurretPlasmaShot", "TurretMortarShot", "ClampShot" })
            {
                Assert.That(
                    WeaponTypeIds.TryFromLegacyWeaponId(weaponId, out StableContentId id),
                    Is.True, weaponId + " has no protocol id");
                Assert.That(catalog.ContainsKey(id.Value), Is.True,
                    weaponId + " is absent from the lifecycle catalog; BaseTurret.Fire " +
                    "would be refused as lifecycle.unknown_content on its first shot");
            }

            // The Missile sentry is homing and stays OUT, by the same predicate the fire
            // path uses — so the catalog and BaseTurret.TryFireBound cannot disagree.
            Assert.That(
                WeaponTypeIds.TryFromLegacyWeaponId("TurretMissile", out StableContentId missile),
                Is.True);
            Assert.That(catalog.ContainsKey(missile.Value), Is.False,
                "cataloguing a homing weapon advertises a bound spawn nothing drives");
        }

        // -------------------------------------------------- the deployable ledger half

        [Test]
        public void TheLedgerDeclaresEveryDeployableAndNothingElse()
        {
            Dictionary<string, string[]> rows = DeclaredRows();

            foreach (KeyValuePair<string, uint> expected in LedgeredDeployables)
            {
                Assert.That(rows.ContainsKey(expected.Key), Is.True,
                    expected.Key + " has no §C11 row; without one NetworkIdentityForge " +
                    "leaves it alone and a placed deployable is server-only — solid, " +
                    "damaging and lethal there, invisible to every client");
                Assert.That(uint.Parse(rows[expected.Key][1]), Is.EqualTo(expected.Value));
            }

            // THE FOLDER IS THE OTHER HALF. A new deployable prefab that nobody ledgered is
            // exactly as bad as a ledger row nobody forged, and only this direction catches
            // it: the assertions above would pass forever while a seventh deployable sat
            // server-only.
            string[] onDisk = Directory.GetFiles(
                Path.Combine(RepositoryRoot(), DeployableDir), "*.prefab");
            Assert.That(onDisk.Length, Is.EqualTo(LedgeredDeployables.Count),
                "Resources/Prefabs/Deployables holds a prefab this fixture does not know " +
                "about. Every deployable is network-relevant — give it a row and an entry " +
                "here in the same change, or state why it is the first exception. Found:\n  " +
                string.Join("\n  ", onDisk));

            int deployableRows = 0;
            foreach (KeyValuePair<string, string[]> pair in rows)
                if (pair.Key.StartsWith(DeployableDir, StringComparison.Ordinal))
                    deployableRows++;
            Assert.That(deployableRows, Is.EqualTo(LedgeredDeployables.Count),
                "the ledger holds a deployable row this fixture does not know about — an " +
                "unpinned row is exactly the silent registration D9's inventory pin exists " +
                "to catch");
        }

        [Test]
        public void TheSceneAuthoredBaseObjectsStayOutOfTheLedger()
        {
            Dictionary<string, string[]> rows = DeclaredRows();

            foreach (string name in DeliberatelyUnledgeredSceneAuthored)
            {
                string path = BaseObjectDir + name + ".prefab";
                Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(path), Is.Not.Null,
                    path + " — this fixture pins an EXCLUSION, so the prefab vanishing " +
                    "silently turns the pin into a tautology");
                Assert.That(rows.ContainsKey(path), Is.False,
                    path + " gained a §C11 row. It is SCENE-AUTHORED: both peers already " +
                    "load it, so a row buys nothing and an in-scene-placed NetworkObject " +
                    "is a different NGO mechanism. What it actually needs — health, power " +
                    "and functional state a client can see — is a protocol atom.");
            }
        }

        /// <summary>
        /// The claim the ledger rows rest on, checked rather than trusted: every gameplay
        /// behaviour riding a registered deployable has a NAMED reason it does not run four
        /// times on four peers, and where that reason is "it stands down", the source
        /// actually contains the stand-down.
        /// </summary>
        [Test]
        public void EveryLedgeredDeployablesBehaviourIsClassifiedAndAnyGateIsReal()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (string path in LedgeredDeployables.Keys)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.That(prefab, Is.Not.Null, path + " is missing");

                foreach (MonoBehaviour behaviour in
                         prefab.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (behaviour == null) continue;
                    string typeName = behaviour.GetType().FullName;
                    seen.Add(typeName);
                    Assert.That(DeployableBehaviourStandDown.ContainsKey(typeName), Is.True,
                        path + " carries " + typeName + ", which has no recorded answer to " +
                        "\"what stops this running once per client\". Classify it gated / " +
                        "reads-only / inert in the same change that puts it on a registered " +
                        "prefab — an unclassified behaviour on a replicated object is the " +
                        "defect DeployableMine had before 7014.");
                }
            }

            foreach (string typeName in seen)
            {
                if (DeployableBehaviourStandDown[typeName] != "gated") continue;
                string source = Path.Combine(
                    RepositoryRoot(), GatedBehaviourSources[typeName]);
                Assert.That(File.Exists(source), Is.True, source + " is missing");
                Assert.That(
                    File.ReadAllText(source).Contains("IsFiringAuthority"), Is.True,
                    typeName + " is recorded as gated and " + GatedBehaviourSources[typeName] +
                    " no longer mentions the session-authority predicate. A stand-down that " +
                    "was deleted is worse than one that never existed: the ledger row still " +
                    "says simulation=ServerOnly.");
            }
        }

        /// <summary>
        /// THE SATCHEL'S OPEN QUESTION, closed as a fixture. The wave asked whether a
        /// client-initiated satchel deploy reaches the server bound, or falls into
        /// <c>PackController.Deploy</c>'s unbound local-only <c>Instantiate</c>. The answer
        /// is structural and this test pins the structure rather than restating it: the
        /// satchel is spawned by the PACK's protocol id through the same catalog every
        /// other deployable uses, its prefab id is not a catalog key, and the prefab itself
        /// carries no behaviour at all — everything a satchel DOES (arming, tracking,
        /// detonating) lives in <c>PackController</c>, which is only ever bound on the
        /// server, so there was never anything to stand down.
        /// </summary>
        [Test]
        public void TheSatchelHasNothingToStandDownBecausePackControllerOwnsAllOfIt()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SatchelPath);
            Assert.That(prefab, Is.Not.Null, SatchelPath + " is missing");

            foreach (MonoBehaviour behaviour in
                     prefab.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null) continue;
                Assert.That(
                    DeployableBehaviourStandDown[behaviour.GetType().FullName],
                    Is.EqualTo("inert"),
                    SatchelPath + " gained the behaviour " + behaviour.GetType().FullName +
                    ". The satchel is registered on the strength of having NONE — if it now " +
                    "runs something per-peer, that thing needs an authority gate before " +
                    "row 7018 is honest again.");
            }

            Dictionary<uint, GameObject> catalog = PackDeployableCatalog.Build();
            Assert.That(catalog.ContainsKey(7018U), Is.False,
                "7018 is the PREFAB's §C8 identity and must not also key the lifecycle " +
                "catalog; the satchel is spawned by the pack's protocol id");
        }

        [Test]
        public void TheForgedDeployablesCarryWhatTheirRowsPromise()
        {
            Dictionary<string, string[]> rows = DeclaredRows();

            foreach (string path in LedgeredDeployables.Keys)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.That(prefab, Is.Not.Null, path + " is missing");

                Assert.That(prefab.GetComponent<NetworkObject>(), Is.Not.Null,
                    path + " has a ledger row and no NetworkObject — Netcode discards the " +
                    "DefaultNetworkPrefabs entry at startup as an invalid network prefab, " +
                    "which is how 7002 and 7003 were unspawnable while every table agreed");

                var policy = prefab.GetComponent<NetworkEntityPolicyAuthoring>();
                Assert.That(policy, Is.Not.Null, path + " carries no §C11 policy");

                string[] row = rows[path];
                Assert.That(policy.StableContentId, Is.EqualTo(uint.Parse(row[1])));
                EntityPolicy built = policy.BuildPolicy();
                Assert.That(built.Authority.ToString(), Is.EqualTo(row[2]));
                Assert.That(built.Simulation.ToString(), Is.EqualTo(row[3]));
                Assert.That(built.Replication.ToString(), Is.EqualTo(row[4]));
                Assert.That(built.Persistence.ToString(), Is.EqualTo(row[5]));
                Assert.That(built.Visibility.ToString(), Is.EqualTo(row[6]));
                Assert.That(built.Lifecycle.ToString(), Is.EqualTo(row[7]));
                Assert.That(built.Relevance.ToString(), Is.EqualTo(row[8]));
            }
        }

        [Test]
        public void ADeployableCarriesNoNetworkTransform()
        {
            // NOT an oversight, and the assertion is here so it cannot become one. A
            // deployable's root never moves after placement, so the spawn message
            // (NetworkObject.SynchronizeTransform) already carries where it is and a
            // NetworkTransform would add a per-tick stream carrying nothing.
            // THE COST, stated rather than hidden: Dep_Turret's yaw and pitch pivots DO
            // move and nothing replicates them, so a remote client sees a turret whose
            // barrel never turns. Adding the traverse is a measured piece with a bandwidth
            // row, not a free component — bandwidth-budget.tsv 7013 says so too. The
            // breadth wave's four are genuinely static after placement — a pad, two masts
            // and a charge — so for them the claim holds with no asterisk at all.
            foreach (string path in LedgeredDeployables.Keys)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.That(prefab, Is.Not.Null);
                Assert.That(
                    prefab.GetComponentInChildren<Unity.Netcode.Components.NetworkTransform>(true),
                    Is.Null,
                    path + " gained a NetworkTransform. If the traverse is now replicated, " +
                    "update bandwidth-budget.tsv 7013 in the same change — an unmeasured " +
                    "stream is the unattributed budget §C11 forbids.");
            }
        }

        [Test]
        public void TheDeployablesAreRegisteredWithNetcode()
        {
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(PrefabListPath);
            Assert.That(list, Is.Not.Null, PrefabListPath + " is missing");

            foreach (string path in LedgeredDeployables.Keys)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.That(list.Contains(prefab), Is.True,
                    path + " is not in " + PrefabListPath + "; a §C11 row means Netcode " +
                    "spawns it, and an unlisted prefab is one Netcode cannot spawn at all");
            }
        }

        [Test]
        public void TheDeployableIdsAreNotAlsoLifecycleCatalogKeys()
        {
            // The 7004 exemplar's trap, applied to deployables: Dep_Turret answers to TWO
            // numbers. 7013 is the PREFAB's §C8 identity; 2008 (PackTypeIds.DeployTurret)
            // is what the DEPLOY asks the backend to spawn, and Dep_Mine's is 4009, the
            // MINE WEAPON's protocol id rather than its manifest id. Merging them would
            // collide with the pack band on one side and the network-prefab band on the
            // other.
            Dictionary<uint, GameObject> catalog = PackDeployableCatalog.Build();
            Assert.That(catalog.ContainsKey(TurretStableId), Is.False,
                "7013 is a prefab id and must not also key the lifecycle catalog");
            Assert.That(catalog.ContainsKey(MineStableId), Is.False);

            Assert.That(WeaponTypeIds.TryFromLegacyWeaponId("Mine", out StableContentId mine),
                Is.True);
            Assert.That(catalog.ContainsKey(mine.Value), Is.True,
                "the mine weapon's protocol id is what TryDeployBoundContent spawns by");
            Assert.That(catalog[mine.Value].name, Is.EqualTo("Dep_Mine"));
        }

        /// <summary>
        /// A lifecycle + resolver + placement sink in one object, recording the ORDER in
        /// which the caller touches them. Deliberately not the production backend: what
        /// needs proving here is the caller's sequencing, not the consumer's.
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

            /// <summary>When set, Apply refuses with this code instead of spawning.</summary>
            public string RefuseWith { get; set; }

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
                if (!string.IsNullOrEmpty(RefuseWith))
                    return new EntityLifecycleResult(
                        false, false, request.Entity, RefuseWith);

                var go = new GameObject("L2TurretRecordedInstance");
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
    }
}
