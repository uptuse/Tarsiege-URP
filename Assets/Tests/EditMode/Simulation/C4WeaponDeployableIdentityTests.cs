using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Lifecycle
{
    /// <summary>
    /// R12–R14: a WEAPON-placed deployable (today only the mine) carries the same durable
    /// identity a pack-placed one does. Before this, <c>DeployableWeaponDef.TryPlace</c>
    /// called <c>Instantiate</c> straight into a bound session, and skiing over the result
    /// threw <c>SimWorldQueryException: unknown collider Dep_Mine(Clone)</c> until the host
    /// latched fatal (<c>Artifacts/deployable-collider-fatal</c>).
    ///
    /// <para>The two claims under test are the two the ruling fixed: the mine is keyed by
    /// its PROTOCOL id (4009) rather than a manifest id that would collide with the pack
    /// band 2001–2011, and its spawn joins the owner's EXISTING deploy sequence rather than
    /// inventing a second counter.</para>
    /// </summary>
    [TestFixture]
    public sealed class C4WeaponDeployableIdentityTests
    {
        const uint MineProtocolId = 4009U;

        readonly List<GameObject> _cleanup = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _cleanup.Count; i++)
                if (_cleanup[i] != null)
                    UnityEngine.Object.DestroyImmediate(_cleanup[i]);
            _cleanup.Clear();
        }

        static PackDefinition FindDeployablePack()
        {
            PackDefinition[] definitions =
                Resources.LoadAll<PackDefinition>(TarsiegePaths.PackDir);
            for (int i = 0; i < definitions.Length; i++)
            {
                PackDefinition definition = definitions[i];
                if (definition == null ||
                    definition.kind != PackKind.Deployable ||
                    string.IsNullOrEmpty(definition.deployPrefabName))
                    continue;
                if (!PackTypeIds.TryFromLegacyPackId(
                        definition.packId, out StableContentId id))
                    continue;
                if ((PackTypeIds.BehaviourOf(id) & PackBehaviour.Satchel) != 0) continue;
                return definition;
            }

            Assert.Fail("No frozen non-satchel deployable pack found in Resources.");
            return null;
        }

        (PackController controller, PooledEntityLifecycleBackend backend) BoundRig(ulong owner)
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.position = Vector3.zero;
            ground.transform.localScale = new Vector3(10f, 1f, 10f);
            // autoSyncTransforms is off in this project: without this the collider is
            // still the unscaled 10 m plane and a placement probe a few metres out
            // silently misses the ground.
            Physics.SyncTransforms();
            _cleanup.Add(ground);

            var ownerObject = new GameObject("C4WeaponDeployableOwner");
            ownerObject.transform.position = new Vector3(0f, 0.5f, 0f);
            PackController controller = ownerObject.AddComponent<PackController>();
            _cleanup.Add(ownerObject);

            var backend = new PooledEntityLifecycleBackend(
                PackDeployableCatalog.Build(), 16);
            var service = new EntityLifecycleService(
                SimulationAuthority.Server,
                backend,
                new PredictedArtifactRegistry(
                    backend, new PredictedArtifactRegistryConfig(8, 3)),
                new EntityLifecycleServiceConfig(32, 16, 16));
            Assert.That(service.TryResetSession(new SimTick(0UL), out string code),
                Is.True, code);

            controller.BindEntityLifecycle(service, backend, new EntityId(owner));
            return (controller, backend);
        }

        [Test]
        public void CatalogCarriesTheMineAtItsProtocolIdAndLeavesPackEntriesUnchanged()
        {
            Dictionary<uint, GameObject> catalog = PackDeployableCatalog.Build();

            Assert.That(WeaponTypeIds.TryFromLegacyWeaponId("Mine", out StableContentId mine),
                Is.True, "the mine must have a registered protocol id");
            Assert.That(mine.Value, Is.EqualTo(MineProtocolId));

            Assert.That(catalog.ContainsKey(MineProtocolId), Is.True,
                "the weapon-placed deployable must be in the catalog the backend spawns from");
            Assert.That(catalog[MineProtocolId], Is.Not.Null);
            Assert.That(catalog[MineProtocolId].name, Is.EqualTo("Dep_Mine"));

            // The pack half is untouched: every deployable pack still contributes its own
            // pack id, and no weapon id landed inside the pack band.
            int packEntries = 0;
            PackDefinition[] packs = Resources.LoadAll<PackDefinition>(TarsiegePaths.PackDir);
            for (int i = 0; i < packs.Length; i++)
            {
                PackDefinition pack = packs[i];
                if (pack == null || pack.kind != PackKind.Deployable ||
                    string.IsNullOrEmpty(pack.deployPrefabName))
                    continue;
                Assert.That(PackTypeIds.TryFromLegacyPackId(pack.packId, out StableContentId id),
                    Is.True, pack.name);
                Assert.That(catalog.ContainsKey(id.Value), Is.True,
                    $"pack '{pack.name}' lost its catalog entry");
                Assert.That(catalog[id.Value].name, Is.EqualTo(pack.deployPrefabName));
                Assert.That(id.Value, Is.Not.EqualTo(MineProtocolId));
                packEntries++;
            }

            Assert.That(packEntries, Is.GreaterThan(0));
            Assert.That(catalog.Count, Is.EqualTo(packEntries + DeployableWeaponCount()),
                "the catalog is exactly the pack entries plus the deployable weapons");
        }

        static int DeployableWeaponCount()
        {
            int count = 0;
            WeaponDefinition[] weapons =
                Resources.LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir);
            for (int i = 0; i < weapons.Length; i++)
                if (weapons[i] is DeployableWeaponDef deployable &&
                    !string.IsNullOrEmpty(deployable.deployPrefabName))
                    count++;
            return count;
        }

        /// <summary>
        /// The catalog's consumer still fails closed. A hole in the catalog must be named
        /// at composition time, not at spawn time in a live match.
        /// </summary>
        [Test]
        public void CatalogConsumerStillRefusesHolesAndDuplicates()
        {
            Dictionary<uint, GameObject> catalog = PackDeployableCatalog.Build();

            var withNull = new Dictionary<uint, GameObject>(catalog) { [9999U] = null };
            Assert.Throws<ArgumentException>(
                () => new PooledEntityLifecycleBackend(withNull, 8),
                "a content id mapping to no prefab must throw, never ship a hole");

            var withZero = new Dictionary<uint, GameObject>(catalog)
            {
                [0U] = catalog[MineProtocolId]
            };
            Assert.Throws<ArgumentException>(
                () => new PooledEntityLifecycleBackend(withZero, 8),
                "content id zero is reserved");
        }

        [Test]
        public void WeaponPlacementJoinsTheOwnersExistingDeploySequence()
        {
            const ulong owner = 4242UL;
            (PackController controller, PooledEntityLifecycleBackend backend) = BoundRig(owner);
            controller.Equip(FindDeployablePack());

            // Pack deploy first, so the weapon spawn has a sequence to join rather than start.
            controller.ToggleActive();
            PackControllerState afterPack = controller.CaptureSimulationState();
            Assert.That(afterPack.DeploySequence, Is.EqualTo(1UL));
            Assert.That(afterPack.DeployedCount, Is.EqualTo(1));
            TrackDeployed(backend, afterPack.DeployedEntities, afterPack.DeployedCount);

            Assert.That(controller.HasBoundDeployLifecycle, Is.True);
            Assert.That(
                controller.TryDeployBoundContent(
                    MineProtocolId, new Vector3(3f, 0.02f, 0f), Quaternion.identity,
                    out GameObject firstMine),
                Is.True);
            Assert.That(firstMine, Is.Not.Null);
            _cleanup.Add(firstMine);

            PackControllerState afterMine = controller.CaptureSimulationState();
            Assert.That(afterMine.DeploySequence, Is.EqualTo(2UL),
                "the weapon placement consumes the next number in the SAME sequence");
            Assert.That(afterMine.DeployedCount, Is.EqualTo(afterPack.DeployedCount),
                "a weapon-placed deployable is not pack state; PackControllerState is unchanged");

            // Replayed derivation: the id the seam used is exactly the one a replay of the
            // same (owner, sequence) pair derives — no second counter, no hidden salt.
            EntityId expected = SimulationSpawnedEntityIds.DeriveDeployable(
                new EntityId(owner), 2UL);
            Assert.That(
                backend.TryResolve(expected, out IEntityLifecycleInstance resolved), Is.True,
                "the weapon spawn must resolve at the replay-derived id");
            Assert.That(((Component)resolved).gameObject, Is.SameAs(firstMine));
            Assert.That(expected.Value & SimulationSpawnedEntityIds.SpawnedNamespace,
                Is.Not.Zero, "spawned ids carry the namespace bit");

            // Two mines are two distinct entities, and the next pack deploy continues the
            // same run of numbers rather than colliding with either.
            Assert.That(
                controller.TryDeployBoundContent(
                    MineProtocolId, new Vector3(-3f, 0.02f, 0f), Quaternion.identity,
                    out GameObject secondMine),
                Is.True);
            _cleanup.Add(secondMine);
            Assert.That(secondMine, Is.Not.SameAs(firstMine));
            EntityId secondExpected = SimulationSpawnedEntityIds.DeriveDeployable(
                new EntityId(owner), 3UL);
            Assert.That(secondExpected, Is.Not.EqualTo(expected));
            Assert.That(backend.TryResolve(secondExpected, out IEntityLifecycleInstance second),
                Is.True);
            Assert.That(((Component)second).gameObject, Is.SameAs(secondMine));

            controller.transform.position = new Vector3(6f, 0.5f, 0f);
            controller.ToggleActive();
            PackControllerState afterSecondPack = controller.CaptureSimulationState();
            Assert.That(afterSecondPack.DeployedCount, Is.GreaterThan(0));
            Assert.That(
                afterSecondPack.DeployedEntities[afterSecondPack.DeployedCount - 1],
                Is.EqualTo(SimulationSpawnedEntityIds
                    .DeriveDeployable(new EntityId(owner), 4UL).Value),
                "a pack deploy AFTER two weapon placements takes the next number, 4 — " +
                "one shared run of sequence numbers, not two interleaved ones");
            Assert.That(afterSecondPack.DeploySequence, Is.GreaterThanOrEqualTo(4UL),
                "the pack's own maxDeployed eviction may consume further numbers; a " +
                "despawn is a sequenced request too");
            TrackDeployed(backend, afterSecondPack.DeployedEntities,
                afterSecondPack.DeployedCount);
        }

        void TrackDeployed(PooledEntityLifecycleBackend backend, ulong[] entities, int count)
        {
            for (int i = 0; entities != null && i < count; i++)
                if (backend.TryResolve(new EntityId(entities[i]),
                        out IEntityLifecycleInstance instance) &&
                    instance is Component component)
                    _cleanup.Add(component.gameObject);
        }

        [Test]
        public void AnUnboundControllerHasNoSeamAndRefusesByName()
        {
            var ownerObject = new GameObject("C4UnboundWeaponDeployableOwner");
            PackController controller = ownerObject.AddComponent<PackController>();
            _cleanup.Add(ownerObject);

            Assert.That(controller.HasBoundDeployLifecycle, Is.False);
            InvalidOperationException refusal = Assert.Throws<InvalidOperationException>(
                () => controller.TryDeployBoundContent(
                    MineProtocolId, Vector3.zero, Quaternion.identity, out _));
            Assert.That(refusal.Message, Does.Contain("HasBoundDeployLifecycle"),
                "the refusal must name the seam the caller was supposed to check");

            (PackController bound, _) = BoundRig(99UL);
            Assert.Throws<ArgumentOutOfRangeException>(
                () => bound.TryDeployBoundContent(
                    0U, Vector3.zero, Quaternion.identity, out _),
                "content id zero is not a deployable");
        }

        /// <summary>
        /// No bound session, no identity to carry, nothing that could query it: the offline
        /// composition keeps the legacy path exactly as it was.
        /// </summary>
        [Test]
        public void LegacyPlacementSurvivesWithoutABoundSession()
        {
            Assert.That(SimulationHostBootstrap.Instance, Is.Null,
                "this test asserts the UNBOUND path; a live host would invalidate it");

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = new Vector3(10f, 1f, 10f);
            _cleanup.Add(ground);

            var mineDef = Resources.Load<DeployableWeaponDef>(TarsiegePaths.WeaponDir + "Mine");
            Assert.That(mineDef, Is.Not.Null);

            var owner = new GameObject("C4LegacyMineOwner");
            owner.transform.position = new Vector3(0f, 1f, 0f);
            _cleanup.Add(owner);

            var ctx = new FireContext
            {
                origin = new Vector3(0f, 1f, 0f),
                direction = Vector3.down,
                team = Team.Alpha,
                owner = owner
            };

            Assert.That(mineDef.TryPlace(ctx), Is.True,
                "the offline sandbox must keep placing mines");

            foreach (Health health in UnityEngine.Object.FindObjectsByType<Health>(
                         FindObjectsInactive.Include))
                if (health.gameObject.name.StartsWith("Dep_Mine"))
                    _cleanup.Add(health.gameObject);
        }
    }
}
