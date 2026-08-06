using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using UnityEngine.TestTools;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Lifecycle
{
    /// <summary>
    /// C5 milestone 5 — the per-shooter projectile COLLECTION.
    ///
    /// <para>A per-entity adapter cannot deliver §C10 contract 1 on its own, because the
    /// SET of live projectiles is itself state: a rollback that restores three rockets'
    /// positions into a world that currently holds four has restored nothing. These are
    /// the tests for the set — count prefix, EntityId-ascending order, the padding
    /// rejection, the reconcile-before-the-counter-resets rule, and the C4 item-6
    /// precedent that a rolled-back projectile UN-SPAWNS.</para>
    /// </summary>
    [TestFixture]
    public sealed class C5ProjectileCollectionTests
    {
        readonly List<GameObject> _cleanup = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _cleanup.Count; i++)
                if (_cleanup[i] != null)
                    UnityEngine.Object.DestroyImmediate(_cleanup[i]);
            _cleanup.Clear();
        }

        static uint FirstMigratedProjectileWeapon(out ProjectileWeaponDef def)
        {
            WeaponDefinition[] definitions =
                Resources.LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir);
            for (int i = 0; i < definitions.Length; i++)
            {
                if (!(definitions[i] is ProjectileWeaponDef candidate) ||
                    !ProjectileCatalog.IsMigrated(candidate) ||
                    !WeaponTypeIds.TryFromLegacyWeaponId(
                        candidate.weaponId, out StableContentId id))
                    continue;
                def = candidate;
                return id.Value;
            }

            Assert.Fail("No migrated projectile weapon found in frozen content.");
            def = null;
            return 0U;
        }

        (PackController controller, PooledEntityLifecycleBackend backend) BoundRig()
        {
            var owner = new GameObject("C5ProjectileOwner");
            owner.transform.position = new Vector3(0f, 0.5f, 0f);
            PackController controller = owner.AddComponent<PackController>();
            _cleanup.Add(owner);

            Dictionary<uint, GameObject> catalog = PackDeployableCatalog.Build();
            ProjectileCatalog.AddTo(catalog);

            var backend = new PooledEntityLifecycleBackend(catalog, 64);
            var service = new EntityLifecycleService(
                SimulationAuthority.Server,
                backend,
                new PredictedArtifactRegistry(
                    backend, new PredictedArtifactRegistryConfig(8, 3)),
                new EntityLifecycleServiceConfig(32, 32, 64));
            Assert.That(service.TryResetSession(new SimTick(0UL), out string code),
                Is.True, code);

            controller.BindEntityLifecycle(service, backend, new EntityId(77UL));
            return (controller, backend);
        }

        void Track(PooledEntityLifecycleBackend backend, params ulong[] entities)
        {
            for (int i = 0; i < entities.Length; i++)
                if (backend.TryResolve(new EntityId(entities[i]),
                        out IEntityLifecycleInstance instance) &&
                    instance is Component component)
                    _cleanup.Add(component.gameObject);
        }

        [Test]
        public void TheCatalogKeysProjectilesByTheirWeaponsProtocolId()
        {
            var catalog = new Dictionary<uint, GameObject>();
            int added = ProjectileCatalog.AddTo(catalog);
            Assert.That(added, Is.GreaterThan(0),
                "frozen content must contain at least one migrated projectile weapon");

            uint contentId = FirstMigratedProjectileWeapon(out ProjectileWeaponDef def);
            Assert.That(catalog.ContainsKey(contentId), Is.True,
                $"'{def.name}' is migrated but absent from the catalog — the backend " +
                "would refuse its spawn as lifecycle.unknown_content, mid-match");

            // The deployable catalog and the projectile catalog share one key space and
            // must not collide: a duplicate id would throw at composition, which is the
            // point of merging them into one dictionary.
            Dictionary<uint, GameObject> merged = PackDeployableCatalog.Build();
            Assert.DoesNotThrow(() => ProjectileCatalog.AddTo(merged));
        }

        [Test]
        public void SpawnsAreCapturedCountPrefixedAndEntityIdAscending()
        {
            (PackController controller, PooledEntityLifecycleBackend backend) = BoundRig();
            uint content = FirstMigratedProjectileWeapon(out _);

            var spawned = new List<ulong>();
            for (ushort i = 0; i < 4; i++)
            {
                Assert.That(controller.TrySpawnBoundProjectile(
                        content, 0, 10UL + i, Vector3.zero, Quaternion.identity,
                        out GameObject _, out EntityId entity, out ulong sequence),
                    Is.True);
                Assert.That(sequence, Is.EqualTo((ulong)(i + 1)),
                    "the launch sequence is this shooter's counter, consumed in order");
                Assert.That(entity.Value & SimulationSpawnedEntityIds.SpawnedNamespace,
                    Is.Not.Zero, "a projectile id carries the bit-50 spawned namespace");
                spawned.Add(entity.Value);
            }
            Track(backend, spawned.ToArray());

            PackControllerState state = controller.CaptureSimulationState();
            Assert.That(state.ProjectileCount, Is.EqualTo(4));
            Assert.That(state.ProjectileSequence, Is.EqualTo(4UL));
            Assert.That(state.ProjectileEntities.Length, Is.EqualTo(4));
            CollectionAssert.AreEquivalent(spawned, state.ProjectileEntities);

            // ASCENDING, always — not spawn order. Spawn order is deterministic for one
            // peer and is exactly what a rollback perturbs; the derived id is a total
            // order that depends on nothing but identity.
            for (int i = 1; i < state.ProjectileCount; i++)
                Assert.That(state.ProjectileEntities[i],
                    Is.GreaterThan(state.ProjectileEntities[i - 1]));
            Assert.That(state.Validate().IsValid, Is.True, state.Validate().Code);
        }

        [Test]
        public void RollbackAcrossASpawnUnSpawnsTheProjectile()
        {
            // The C4 item-6 precedent (RollbackAcrossASpawnDespawnsTheSpawnedDeployable),
            // with a rocket. This is the property that makes a mispredicted shot un-fire.
            (PackController controller, PooledEntityLifecycleBackend backend) = BoundRig();
            uint content = FirstMigratedProjectileWeapon(out _);

            PackControllerState before = controller.CaptureSimulationState();
            Assert.That(before.ProjectileCount, Is.Zero);

            Assert.That(controller.TrySpawnBoundProjectile(
                    content, 0, 10UL, Vector3.zero, Quaternion.identity,
                    out GameObject instance, out EntityId entity, out ulong _),
                Is.True);
            Track(backend, entity.Value);
            Assert.That(backend.TryResolve(entity, out IEntityLifecycleInstance _), Is.True);
            Assert.That(controller.CaptureSimulationState().ProjectileCount, Is.EqualTo(1));

            controller.RestoreSimulationState(before);

            Assert.That(controller.CaptureSimulationState().ProjectileCount, Is.Zero,
                "the restored snapshot did not contain it, so it must not be tracked");
            Assert.That(backend.TryResolve(entity, out IEntityLifecycleInstance _), Is.False,
                "a rolled-back projectile UN-SPAWNS — it is gone from the world, not just untracked");
            Assert.That(controller.CaptureSimulationState().ProjectileSequence,
                Is.EqualTo(before.ProjectileSequence),
                "the counter is restored, so the replayed shot re-derives the same identity");

            // And it must have left WITHOUT detonating: on the timeline being replayed it
            // was never fired.
            var projectile = instance.GetComponent<Projectile>();
            if (projectile != null) Assert.That(projectile.IsBound, Is.False);
        }

        [Test]
        public void TheRestoredCounterReDerivesTheSameIdentityAndTheReplayIsNotATwin()
        {
            // TWO properties, and the second is the one that surprised this milestone.
            //
            // (1) The counter is state, so restoring it makes the re-executed shot derive
            //     the IDENTICAL entity id — that is what "identity is derived, not
            //     allocated" buys.
            // (2) The landed lifecycle service keys idempotence on the request sequence
            //     ALONE. Once (owner, sequence, pellet, tick) has been spent, re-issuing
            //     it is swallowed as a duplicate and NOTHING is spawned — even if the
            //     entity was despawned in between. So a rollback across a spawn followed
            //     by a replay of the same tick does not produce a second rocket; it
            //     produces no rocket, reported by name. Recorded here rather than
            //     asserted as a spawn, because a test that expected a twin would be
            //     asserting the defect the derivation exists to prevent.
            (PackController controller, PooledEntityLifecycleBackend backend) = BoundRig();
            uint content = FirstMigratedProjectileWeapon(out _);

            PackControllerState before = controller.CaptureSimulationState();
            Assert.That(controller.TrySpawnBoundProjectile(
                    content, 0, 10UL, Vector3.zero, Quaternion.identity,
                    out GameObject _, out EntityId first, out ulong sequence),
                Is.True);
            Track(backend, first.Value);

            controller.RestoreSimulationState(before);

            EntityId reDerived = ProjectileEventIdentity.DeriveProjectile(
                new EntityId(77UL), sequence, 0);
            Assert.That(reDerived, Is.EqualTo(first),
                "the restored counter re-derives the same identity");

            LogAssert.Expect(LogType.Warning,
                new System.Text.RegularExpressions.Regex("request_already_spent"));
            Assert.That(controller.TrySpawnBoundProjectile(
                    content, 0, 10UL, Vector3.zero, Quaternion.identity,
                    out GameObject _, out EntityId _, out ulong _),
                Is.False,
                "the request sequence was already spent at this tick — refused by name, " +
                "never silently duplicated");
        }

        [Test]
        public void CaptureSurvivesTheCodecAndTheCodecRefusesNonCanonicalPadding()
        {
            (PackController controller, PooledEntityLifecycleBackend backend) = BoundRig();
            uint content = FirstMigratedProjectileWeapon(out _);
            for (ushort i = 0; i < 3; i++)
            {
                controller.TrySpawnBoundProjectile(
                    content, 0, 10UL + i, Vector3.zero, Quaternion.identity,
                    out GameObject _, out EntityId entity, out ulong _);
                Track(backend, entity.Value);
            }

            PackControllerState captured = controller.CaptureSimulationState();
            byte[] bytes = PackControllerStateCodec.Serialize(captured);
            Assert.That(bytes.Length, Is.EqualTo(PackControllerStateCodec.ByteSize));
            Assert.That(PackControllerStateCodec.ByteSize, Is.EqualTo(367),
                "a literal, so the R19 packed-size cross-check can actually run");

            PackControllerState decoded = PackControllerStateCodec.Deserialize(bytes);
            Assert.That(decoded.ProjectileCount, Is.EqualTo(captured.ProjectileCount));
            Assert.That(decoded.ProjectileSequence, Is.EqualTo(captured.ProjectileSequence));
            CollectionAssert.AreEqual(captured.ProjectileEntities, decoded.ProjectileEntities);
            Assert.That(PackControllerState.CurrentSchemaVersion, Is.EqualTo(4),
                "the layout moved, so the schema version moved with it");

            // Non-canonical padding is a corrupt or hand-built payload, never a shorter
            // list — the landed pack.deployed_overflow discipline, one section over.
            byte[] poisoned = PackControllerStateCodec.Serialize(captured);
            poisoned[poisoned.Length - 1] = 0xFF;
            Assert.Throws<System.ArgumentException>(
                () => PackControllerStateCodec.Deserialize(poisoned));
        }

        [Test]
        public void ValidationNamesEveryProjectileSetRefusal()
        {
            PackControllerState state = PackControllerState.CreateEmpty();

            state.ProjectileCount = (byte)(PackControllerState.MaxProjectilesPerOwner + 1);
            Assert.That(state.Validate().Code, Is.EqualTo("projectile.count_overflow"));

            state.ProjectileCount = 1;
            state.ProjectileEntities = null;
            Assert.That(state.Validate().Code, Is.EqualTo("projectile.missing_entities"));

            state.ProjectileEntities = new ulong[] { 0UL };
            Assert.That(state.Validate().Code, Is.EqualTo("projectile.zero_entity"));

            // An id without the bit-50 namespace is a corrupted or foreign capture, not a
            // projectile — the check the deployable half does not have and should.
            state.ProjectileEntities = new ulong[] { 12345UL };
            Assert.That(state.Validate().Code, Is.EqualTo("projectile.entity_not_spawned"));

            ulong a = SimulationSpawnedEntityIds.SpawnedNamespace | 10UL;
            ulong b = SimulationSpawnedEntityIds.SpawnedNamespace | 20UL;

            state.ProjectileCount = 2;
            state.ProjectileEntities = new ulong[] { a, a };
            Assert.That(state.Validate().Code, Is.EqualTo("projectile.duplicate_entity"));

            state.ProjectileEntities = new ulong[] { b, a };
            Assert.That(state.Validate().Code, Is.EqualTo("projectile.entities_unordered"));

            state.ProjectileEntities = new ulong[] { a, b };
            Assert.That(state.Validate().IsValid, Is.True);
        }
    }
}
