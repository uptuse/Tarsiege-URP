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
    /// C4 checkpoint item 6: pack deployables on durable entity identity. These tests
    /// prove the id derivation, the schema-v3 capture of live deployables (the declared
    /// C3 restore gap, closed), rollback across a spawn, and that the legacy unbound
    /// path still fails capture closed. All content is the real frozen pack table and
    /// real deployable prefabs — no invented registry rows.
    /// </summary>
    [TestFixture]
    public sealed class C4DeployableIdentityTests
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

        static PackDefinition FindDeployablePack(bool satchel)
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
                bool isSatchel =
                    (PackTypeIds.BehaviourOf(id) & PackBehaviour.Satchel) != 0;
                if (isSatchel == satchel) return definition;
            }

            Assert.Fail(satchel
                ? "No frozen satchel pack found in Resources."
                : "No frozen non-satchel deployable pack found in Resources.");
            return null;
        }

        (PackController controller, EntityLifecycleService service,
         PooledEntityLifecycleBackend backend) BoundRig()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.position = Vector3.zero;
            ground.transform.localScale = new Vector3(10f, 1f, 10f);
            _cleanup.Add(ground);

            var owner = new GameObject("C4DeployableOwner");
            owner.transform.position = new Vector3(0f, 0.5f, 0f);
            PackController controller = owner.AddComponent<PackController>();
            _cleanup.Add(owner);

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

            controller.BindEntityLifecycle(service, backend, new EntityId(77UL));
            return (controller, service, backend);
        }

        void TrackDeployedInstances(PooledEntityLifecycleBackend backend, params ulong[] entities)
        {
            for (int i = 0; i < entities.Length; i++)
                if (backend.TryResolve(new EntityId(entities[i]),
                        out IEntityLifecycleInstance instance) &&
                    instance is Component component)
                    _cleanup.Add(component.gameObject);
        }

        [Test]
        public void DerivedIdsAreDeterministicNamespacedAndNonzero()
        {
            var owner = new EntityId(77UL);
            EntityId first = SimulationSpawnedEntityIds.DeriveDeployable(owner, 1UL);
            EntityId again = SimulationSpawnedEntityIds.DeriveDeployable(owner, 1UL);
            EntityId second = SimulationSpawnedEntityIds.DeriveDeployable(owner, 2UL);
            EntityId otherOwner = SimulationSpawnedEntityIds.DeriveDeployable(
                new EntityId(78UL), 1UL);

            Assert.That(again, Is.EqualTo(first), "same inputs must re-derive the same id");
            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(otherOwner, Is.Not.EqualTo(first));
            Assert.That(
                first.Value & SimulationSpawnedEntityIds.SpawnedNamespace,
                Is.Not.Zero,
                "spawned ids carry the namespace bit");

            ulong sequence = SimulationSpawnedEntityIds.DeriveRequestSequence(owner, 1UL, 10UL);
            Assert.That(sequence, Is.Not.Zero);
            Assert.That(
                SimulationSpawnedEntityIds.DeriveRequestSequence(owner, 1UL, 10UL),
                Is.EqualTo(sequence));
            Assert.That(
                SimulationSpawnedEntityIds.DeriveRequestSequence(new EntityId(78UL), 1UL, 10UL),
                Is.Not.EqualTo(sequence),
                "request sequences are owner-salted; the service dedups on sequence alone");
            Assert.That(
                SimulationSpawnedEntityIds.DeriveRequestSequence(owner, 1UL, 11UL),
                Is.Not.EqualTo(sequence),
                "a post-rollback request at a new tick must never collide with history");

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                SimulationSpawnedEntityIds.DeriveDeployable(default, 1UL));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                SimulationSpawnedEntityIds.DeriveDeployable(owner, 0UL));
        }

        [Test]
        public void StateV3CodecRoundTripsIdentitiesAndRejectsMalformedPayloads()
        {
            var state = PackControllerState.CreateEmpty();
            state.DeploySequence = 5UL;
            state.SatchelEntity = (1UL << 50) | 9UL;
            state.DeployedCount = 2;
            state.DeployedEntities = new[] { (1UL << 50) | 3UL, (1UL << 50) | 4UL };
            Assert.That(state.Validate().IsValid, Is.True);

            byte[] bytes = PackControllerStateCodec.Serialize(state);
            Assert.That(bytes.Length, Is.EqualTo(PackControllerStateCodec.ByteSize));
            PackControllerState decoded = PackControllerStateCodec.Deserialize(bytes);
            Assert.That(decoded.DeploySequence, Is.EqualTo(5UL));
            Assert.That(decoded.SatchelEntity, Is.EqualTo(state.SatchelEntity));
            Assert.That(decoded.DeployedCount, Is.EqualTo(2));
            Assert.That(decoded.DeployedEntities, Is.EqualTo(state.DeployedEntities));

            // Non-canonical padding is rejected, never guessed at.
            byte[] corrupted = (byte[])bytes.Clone();
            corrupted[PackControllerStateCodec.ByteSize - 1] = 7;
            Assert.Throws<ArgumentException>(() =>
                PackControllerStateCodec.Deserialize(corrupted));

            var overflow = PackControllerState.CreateEmpty();
            overflow.DeployedCount = PackControllerState.MaxDeployedEntities + 1;
            Assert.That(overflow.Validate().Code, Is.EqualTo("pack.deployed_overflow"));

            var zeroEntry = PackControllerState.CreateEmpty();
            zeroEntry.DeployedCount = 1;
            zeroEntry.DeployedEntities = new ulong[] { 0UL };
            Assert.That(zeroEntry.Validate().Code, Is.EqualTo("pack.zero_deployed_entity"));

            var duplicate = PackControllerState.CreateEmpty();
            duplicate.DeployedCount = 2;
            duplicate.DeployedEntities = new[] { 6UL, 6UL };
            Assert.That(
                duplicate.Validate().Code, Is.EqualTo("pack.duplicate_deployed_entity"));
        }

        [Test]
        public void BoundDeploysCarryDurableIdentityAndCaptureRestoreSucceeds()
        {
            (PackController controller, _, PooledEntityLifecycleBackend backend) = BoundRig();
            PackDefinition pack = FindDeployablePack(satchel: false);
            controller.Equip(pack);

            controller.ToggleActive();
            controller.transform.position = new Vector3(4f, 0.5f, 0f);
            controller.ToggleActive();

            // The declared C3 restore gap, closed: capture with LIVE deployables
            // succeeds and carries durable ids.
            PackControllerState captured = controller.CaptureSimulationState();
            int expected = Math.Min(2, Math.Max(1, pack.maxDeployed));
            Assert.That(captured.DeployedCount, Is.EqualTo(expected));
            Assert.That(captured.DeploySequence, Is.GreaterThanOrEqualTo((ulong)expected));
            for (int i = 0; i < captured.DeployedCount; i++)
            {
                ulong entity = captured.DeployedEntities[i];
                Assert.That(entity & SimulationSpawnedEntityIds.SpawnedNamespace, Is.Not.Zero);
                Assert.That(
                    backend.TryResolve(new EntityId(entity), out _),
                    Is.True,
                    "every captured deployable id must resolve to a live instance");
            }
            TrackDeployedInstances(backend, captured.DeployedEntities);

            controller.RestoreSimulationState(captured);
            PackControllerState recaptured = controller.CaptureSimulationState();
            Assert.That(recaptured.DeployedCount, Is.EqualTo(captured.DeployedCount));
            Assert.That(recaptured.DeployedEntities, Is.EqualTo(captured.DeployedEntities));
        }

        [Test]
        public void RollbackAcrossASpawnDespawnsTheSpawnedDeployable()
        {
            (PackController controller, _, PooledEntityLifecycleBackend backend) = BoundRig();
            PackDefinition pack = FindDeployablePack(satchel: false);
            controller.Equip(pack);

            PackControllerState before = controller.CaptureSimulationState();
            Assert.That(before.DeployedCount, Is.Zero);

            controller.ToggleActive();
            PackControllerState after = controller.CaptureSimulationState();
            Assert.That(after.DeployedCount, Is.EqualTo(1));
            ulong spawned = after.DeployedEntities[0];
            TrackDeployedInstances(backend, spawned);
            Assert.That(
                backend.TryResolve(new EntityId(spawned),
                    out IEntityLifecycleInstance instance),
                Is.True);
            GameObject instanceObject = ((Component)instance).gameObject;

            controller.RestoreSimulationState(before);

            Assert.That(
                backend.TryResolve(new EntityId(spawned), out _),
                Is.False,
                "rolling back across a spawn must despawn the spawned entity");
            Assert.That(
                instanceObject.activeSelf,
                Is.False,
                "the despawned instance returns to the pool");
            Assert.That(controller.CaptureSimulationState().DeployedCount, Is.Zero);
        }

        [Test]
        public void SatchelDeployCarriesIdentityAndCaptureSucceeds()
        {
            (PackController controller, _, PooledEntityLifecycleBackend backend) = BoundRig();
            PackDefinition satchel = FindDeployablePack(satchel: true);
            controller.Equip(satchel);

            controller.ToggleActive();

            PackControllerState captured = controller.CaptureSimulationState();
            Assert.That(captured.SatchelEntity, Is.Not.Zero);
            Assert.That(
                captured.SatchelEntity & SimulationSpawnedEntityIds.SpawnedNamespace,
                Is.Not.Zero);
            Assert.That(
                backend.TryResolve(new EntityId(captured.SatchelEntity), out _),
                Is.True);
            TrackDeployedInstances(backend, captured.SatchelEntity);
        }

        [Test]
        public void LegacyUnboundDeployStillFailsCaptureClosed()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = new Vector3(10f, 1f, 10f);
            _cleanup.Add(ground);
            var owner = new GameObject("C4LegacyDeployableOwner");
            owner.transform.position = new Vector3(0f, 0.5f, 0f);
            PackController controller = owner.AddComponent<PackController>();
            _cleanup.Add(owner);

            controller.Equip(FindDeployablePack(satchel: false));
            controller.ToggleActive();

            Assert.Throws<InvalidOperationException>(
                () => controller.CaptureSimulationState(),
                "an identity-less live deployable must keep refusing capture");

            // The legacy instance is a scene object, not pooled — track it for cleanup.
            foreach (Health health in UnityEngine.Object.FindObjectsByType<Health>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
                _cleanup.Add(health.gameObject);
        }
    }
}
