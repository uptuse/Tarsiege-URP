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
    /// C4 checkpoint item 5: the production pooled/NGO lifecycle backend, the five
    /// concrete committed-event handlers, and the production composition installer.
    /// The NGO leg itself is exercised only when a server session is listening; these
    /// EditMode tests prove the pooled path, the authority matrix, identity discipline
    /// across pooled reuse, payload codecs, and handler translation.
    /// </summary>
    [TestFixture]
    public sealed class C4ProductionBackendTests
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

        GameObject Template(string name, bool withHealth = false)
        {
            var template = new GameObject(name);
            if (withHealth) template.AddComponent<Health>();
            _cleanup.Add(template);
            return template;
        }

        PooledEntityLifecycleBackend Backend(
            out GameObject template, bool withHealth = false, int capacity = 8)
        {
            template = Template("C4ProductionTemplate", withHealth);
            var backend = new PooledEntityLifecycleBackend(
                new Dictionary<uint, GameObject> { { 9001U, template } }, capacity);
            return backend;
        }

        static EntityLifecycleRequest SpawnRequest(
            ulong entity, ulong sequence, PredictionId? prediction = null) =>
            new EntityLifecycleRequest(
                EntityLifecycleKind.Spawn,
                new EntityId(entity),
                prediction,
                new StableContentId(9001U),
                new SimTick(10UL),
                sequence);

        void TrackInstance(IEntityLifecycleInstance instance)
        {
            var component = instance as Component;
            if (component != null) _cleanup.Add(component.gameObject);
        }

        // ------------------------------------------------------------------ backend

        [Test]
        public void AuthorizationMatrixFailsClosedByRole()
        {
            PooledEntityLifecycleBackend backend = Backend(out _);
            EntityLifecycleRequest authoritative = SpawnRequest(2UL, 1UL);
            EntityLifecycleRequest predicted = SpawnRequest(300UL, 2UL, new PredictionId(5UL));

            Assert.That(
                backend.IsAuthorized(SimulationAuthority.Server, authoritative, out _),
                Is.True);
            Assert.That(
                backend.IsAuthorized(SimulationAuthority.Server, predicted, out string serverCode),
                Is.False);
            Assert.That(serverCode, Is.EqualTo("lifecycle.server_never_predicts"));

            Assert.That(
                backend.IsAuthorized(SimulationAuthority.PredictingOwner, predicted, out _),
                Is.True);
            Assert.That(
                backend.IsAuthorized(
                    SimulationAuthority.PredictingOwner, authoritative, out string ownerCode),
                Is.False);
            Assert.That(ownerCode, Is.EqualTo("lifecycle.owner_not_authoritative"));
        }

        [Test]
        public void AuthoritativeSpawnRentsAPooledInstanceWithStableIdentity()
        {
            PooledEntityLifecycleBackend backend = Backend(out _);

            Assert.That(
                backend.TrySpawnAuthoritative(
                    SpawnRequest(42UL, 1UL),
                    out IEntityLifecycleInstance instance,
                    out string code),
                Is.True,
                code);
            TrackInstance(instance);

            Assert.That(instance.IsAlive, Is.True);
            Assert.That(instance.EntityId, Is.EqualTo(new EntityId(42UL)));
            Assert.That(instance.ContentId, Is.EqualTo(new StableContentId(9001U)));
            Assert.That(
                backend.TryResolve(new EntityId(42UL), out IEntityLifecycleInstance resolved),
                Is.True);
            Assert.That(ReferenceEquals(resolved, instance), Is.True);
        }

        [Test]
        public void UnknownContentIsRejectedByName()
        {
            PooledEntityLifecycleBackend backend = Backend(out _);
            var request = new EntityLifecycleRequest(
                EntityLifecycleKind.Spawn,
                new EntityId(2UL),
                null,
                new StableContentId(555U),
                new SimTick(10UL),
                1UL);

            Assert.That(
                backend.TrySpawnAuthoritative(request, out _, out string code),
                Is.False);
            Assert.That(code, Is.EqualTo("lifecycle.unknown_content"));
        }

        [Test]
        public void PooledReuseRestampsIdentityAndNeverLeaksThePreviousEntity()
        {
            PooledEntityLifecycleBackend backend = Backend(out _);

            Assert.That(
                backend.TrySpawnAuthoritative(
                    SpawnRequest(42UL, 1UL), out IEntityLifecycleInstance first, out string code),
                Is.True, code);
            var firstObject = ((Component)first).gameObject;
            _cleanup.Add(firstObject);

            Assert.That(backend.TryDespawn(first, out code), Is.True, code);
            Assert.That(first.IsAlive, Is.False);
            Assert.That(backend.TryResolve(new EntityId(42UL), out _), Is.False);

            Assert.That(
                backend.TrySpawnAuthoritative(
                    SpawnRequest(77UL, 2UL), out IEntityLifecycleInstance second, out code),
                Is.True, code);
            TrackInstance(second);

            Assert.That(
                ReferenceEquals(((Component)second).gameObject, firstObject),
                Is.True,
                "the pool must reuse the returned instance for this test to bite");
            Assert.That(second.EntityId, Is.EqualTo(new EntityId(77UL)));
            Assert.That(backend.TryResolve(new EntityId(42UL), out _), Is.False);
            Assert.That(backend.TryResolve(new EntityId(77UL), out _), Is.True);
        }

        [Test]
        public void PredictedSpawnMergePromotesTheIdentity()
        {
            PooledEntityLifecycleBackend backend = Backend(out _);
            EntityLifecycleRequest request = SpawnRequest(300UL, 1UL, new PredictionId(70UL));

            Assert.That(
                backend.TrySpawnPredicted(
                    request, out IPredictedArtifact artifact, out string code),
                Is.True, code);
            _cleanup.Add(((Component)artifact).gameObject);

            Assert.That(artifact.PredictionId, Is.EqualTo(new PredictionId(70UL)));
            Assert.That(
                backend.TryResolve(new EntityId(300UL), out _),
                Is.False,
                "an unmerged artifact must not resolve as an active entity");

            Assert.That(
                backend.TryMerge(
                    artifact, new EntityId(300UL),
                    out IEntityLifecycleInstance merged, out code),
                Is.True, code);
            Assert.That(merged.EntityId, Is.EqualTo(new EntityId(300UL)));
            Assert.That(backend.TryResolve(new EntityId(300UL), out _), Is.True);
        }

        [Test]
        public void ForeignInstancesAndArtifactsAreRejectedByName()
        {
            PooledEntityLifecycleBackend backend = Backend(out _);
            var foreign = new ForeignInstance();

            Assert.That(backend.TryDespawn(foreign, out string despawnCode), Is.False);
            Assert.That(despawnCode, Is.EqualTo("lifecycle.foreign_instance"));
            Assert.That(backend.TryCancel(foreign, out string cancelCode), Is.False);
            Assert.That(cancelCode, Is.EqualTo("lifecycle.foreign_artifact"));
        }

        [Test]
        public void SessionResetTearsDownEveryTrackedInstance()
        {
            PooledEntityLifecycleBackend backend = Backend(out _);

            Assert.That(
                backend.TrySpawnAuthoritative(
                    SpawnRequest(42UL, 1UL), out IEntityLifecycleInstance a, out string code),
                Is.True, code);
            TrackInstance(a);
            Assert.That(
                backend.TrySpawnPredicted(
                    SpawnRequest(300UL, 2UL, new PredictionId(70UL)),
                    out IPredictedArtifact b, out code),
                Is.True, code);
            _cleanup.Add(((Component)b).gameObject);

            Assert.That(backend.TrackedCount, Is.EqualTo(2));
            Assert.That(backend.TryResetSession(new SimTick(50UL), out code), Is.True, code);
            Assert.That(backend.TrackedCount, Is.Zero);
            Assert.That(a.IsAlive, Is.False);
            Assert.That(b.IsAlive, Is.False);
            Assert.That(backend.TryResolve(new EntityId(42UL), out _), Is.False);
        }

        // ----------------------------------------------------------------- payloads

        [Test]
        public void PayloadCodecsRoundTripAndRejectMalformedEnvelopes()
        {
            byte[] damage = SimulationEventPayloads.Encode(
                new SimulationEventPayloads.DamageDealtPayload(
                    new EntityId(4UL), 1500, -2000, 250, 3450U, true));
            Assert.That(
                SimulationEventPayloads.TryDecodeDamageDealt(
                    damage, out SimulationEventPayloads.DamageDealtPayload decoded, out string code),
                Is.True, code);
            Assert.That(decoded.Victim, Is.EqualTo(new EntityId(4UL)));
            Assert.That(decoded.HitYMillimetres, Is.EqualTo(-2000));
            Assert.That(decoded.AmountCenti, Is.EqualTo(3450U));
            Assert.That(decoded.Lethal, Is.True);

            Assert.That(
                SimulationEventPayloads.TryDecodeDamageDealt(
                    new byte[3], out _, out code),
                Is.False);
            Assert.That(code, Is.EqualTo("payload.length_invalid"));

            byte[] wrongVersion = (byte[])damage.Clone();
            wrongVersion[0] = 9;
            Assert.That(
                SimulationEventPayloads.TryDecodeDamageDealt(wrongVersion, out _, out code),
                Is.False);
            Assert.That(code, Is.EqualTo("payload.schema_unsupported"));

            byte[] destroyed = SimulationEventPayloads.Encode(
                new SimulationEventPayloads.ObjectDestroyedPayload(
                    new EntityId(4UL), 8UL, 0, 0, 0, 1, 2, false));
            Assert.That(
                SimulationEventPayloads.TryDecodeObjectDestroyed(
                    destroyed,
                    out SimulationEventPayloads.ObjectDestroyedPayload destroyedDecoded,
                    out code),
                Is.True, code);
            Assert.That(destroyedDecoded.AttackerValue, Is.EqualTo(8UL));

            byte[] despawned = SimulationEventPayloads.Encode(
                new SimulationEventPayloads.EntityDespawnedPayload(
                    new EntityId(4UL), new StableContentId(9001U), 2));
            Assert.That(
                SimulationEventPayloads.TryDecodeEntityDespawned(despawned, out _, out code),
                Is.True, code);

            byte[] score = SimulationEventPayloads.Encode(
                new SimulationEventPayloads.ScoreAwardedPayload(new EntityId(4UL), 12500, 1));
            Assert.That(
                SimulationEventPayloads.TryDecodeScoreAwarded(
                    score, out SimulationEventPayloads.ScoreAwardedPayload scoreDecoded, out code),
                Is.True, code);
            Assert.That(scoreDecoded.AmountCenti, Is.EqualTo(12500));

            byte[] objective = SimulationEventPayloads.Encode(
                new SimulationEventPayloads.ObjectiveStateChangedPayload(
                    new EntityId(4UL),
                    SimulationEventPayloads.ObjectiveKind.FlagCarryState,
                    1, 1));
            Assert.That(
                SimulationEventPayloads.TryDecodeObjectiveStateChanged(objective, out _, out code),
                Is.True, code);
        }

        // ----------------------------------------------------------------- handlers

        static SimulationEvent Committed(ushort eventType, byte[] payload) =>
            new SimulationEvent(
                SimulationEventKeys.Create(
                    new EntityId(3UL),
                    new SimTick(10UL),
                    new ActionStreamId(SimulationEventStream.ServerAuthoritative, 6UL),
                    0),
                eventType,
                SimulationEffectLayer.CommittedEffect,
                payload);

        [Test]
        public void DamageDealtHandlerRaisesTheLegacyEventOnce()
        {
            var handler = new DamageDealtCommitHandler();
            var received = new List<(Vector3 position, float amount, bool lethal)>();
            Action<Vector3, float, bool> listener = (position, amount, lethal) =>
                received.Add((position, amount, lethal));
            GameEvents.DamageDealt += listener;
            try
            {
                SimulationEvent commit = Committed(
                    SimulationEventType.DamageDealt,
                    SimulationEventPayloads.Encode(
                        new SimulationEventPayloads.DamageDealtPayload(
                            new EntityId(4UL), 1500, 2000, -500, 3450U, true)));

                Assert.That(handler.TryApply(commit, out string code), Is.True, code);
                Assert.That(received.Count, Is.EqualTo(1));
                Assert.That(received[0].position.x, Is.EqualTo(1.5f).Within(0.0001f));
                Assert.That(received[0].amount, Is.EqualTo(34.5f).Within(0.0001f));
                Assert.That(received[0].lethal, Is.True);

                Assert.That(
                    handler.TryApply(
                        Committed(SimulationEventType.DamageDealt, new byte[4]),
                        out string rejection),
                    Is.False);
                Assert.That(rejection, Is.EqualTo("payload.length_invalid"));
                Assert.That(received.Count, Is.EqualTo(1));
            }
            finally
            {
                GameEvents.DamageDealt -= listener;
            }
        }

        [Test]
        public void ObjectDestroyedHandlerResolvesTheVictimThroughTheBackend()
        {
            PooledEntityLifecycleBackend backend = Backend(out _, withHealth: true);
            Assert.That(
                backend.TrySpawnAuthoritative(
                    SpawnRequest(42UL, 1UL), out IEntityLifecycleInstance victim, out string code),
                Is.True, code);
            TrackInstance(victim);

            var handler = new ObjectDestroyedCommitHandler(backend);
            var received = new List<(Health victim, DamageInfo info)>();
            Action<Health, DamageInfo> listener = (health, info) => received.Add((health, info));
            GameEvents.ObjectDestroyed += listener;
            try
            {
                SimulationEvent commit = Committed(
                    SimulationEventType.ObjectDestroyed,
                    SimulationEventPayloads.Encode(
                        new SimulationEventPayloads.ObjectDestroyedPayload(
                            new EntityId(42UL), 0UL, 100, 0, 0, 1, 2, false)));

                Assert.That(handler.TryApply(commit, out code), Is.True, code);
                Assert.That(received.Count, Is.EqualTo(1));
                Assert.That(
                    received[0].victim.gameObject,
                    Is.EqualTo(((Component)victim).gameObject));
                Assert.That(received[0].info.type, Is.EqualTo(DamageType.Explosive));
                Assert.That(received[0].info.sourceTeam, Is.EqualTo(Team.Beta));

                SimulationEvent unresolved = Committed(
                    SimulationEventType.ObjectDestroyed,
                    SimulationEventPayloads.Encode(
                        new SimulationEventPayloads.ObjectDestroyedPayload(
                            new EntityId(999UL), 0UL, 0, 0, 0, 0, 0, false)));
                Assert.That(handler.TryApply(unresolved, out string rejection), Is.False);
                Assert.That(rejection, Is.EqualTo("commit.victim_unresolved"));
            }
            finally
            {
                GameEvents.ObjectDestroyed -= listener;
            }
        }

        [Test]
        public void ScoreAndObjectiveAndDespawnHandlersTranslateAndValidate()
        {
            var score = new ScoreAwardedCommitHandler();
            var xp = new List<(int amount, string reason)>();
            Action<int, string> xpListener = (amount, reason) => xp.Add((amount, reason));
            var flag = new List<(Team team, FlagCarryState state)>();
            Action<Team, FlagCarryState> flagListener = (team, state) => flag.Add((team, state));
            GameEvents.XpGained += xpListener;
            GameEvents.FlagStateChanged += flagListener;
            try
            {
                Assert.That(
                    score.TryApply(
                        Committed(
                            SimulationEventType.ScoreAwarded,
                            SimulationEventPayloads.Encode(
                                new SimulationEventPayloads.ScoreAwardedPayload(
                                    new EntityId(4UL), 12500, 1))),
                        out string code),
                    Is.True, code);
                Assert.That(xp.Count, Is.EqualTo(1));
                Assert.That(xp[0].amount, Is.EqualTo(125));
                Assert.That(xp[0].reason, Is.EqualTo("Kill"));

                var objective = new ObjectiveStateChangedCommitHandler();
                Assert.That(
                    objective.TryApply(
                        Committed(
                            SimulationEventType.ObjectiveStateChanged,
                            SimulationEventPayloads.Encode(
                                new SimulationEventPayloads.ObjectiveStateChangedPayload(
                                    new EntityId(4UL),
                                    SimulationEventPayloads.ObjectiveKind.FlagCarryState,
                                    1, 2))),
                        out code),
                    Is.True, code);
                Assert.That(flag.Count, Is.EqualTo(1));
                Assert.That(flag[0].team, Is.EqualTo(Team.Alpha));
                Assert.That(flag[0].state, Is.EqualTo(FlagCarryState.Dropped));

                byte[] badState = SimulationEventPayloads.Encode(
                    new SimulationEventPayloads.ObjectiveStateChangedPayload(
                        new EntityId(4UL),
                        SimulationEventPayloads.ObjectiveKind.FlagCarryState,
                        1, 9));
                Assert.That(
                    objective.TryApply(
                        Committed(SimulationEventType.ObjectiveStateChanged, badState),
                        out string rejection),
                    Is.False);
                Assert.That(rejection, Is.EqualTo("commit.flag_state_invalid"));

                var despawn = new EntityDespawnedCommitHandler();
                Assert.That(
                    despawn.TryApply(
                        Committed(
                            SimulationEventType.EntityDespawned,
                            SimulationEventPayloads.Encode(
                                new SimulationEventPayloads.EntityDespawnedPayload(
                                    new EntityId(4UL), new StableContentId(9001U), 1))),
                        out code),
                    Is.True, code);
                Assert.That(despawn.AppliedCount, Is.EqualTo(1));
            }
            finally
            {
                GameEvents.XpGained -= xpListener;
                GameEvents.FlagStateChanged -= flagListener;
            }
        }

        // ---------------------------------------------------------------- installer

        [Test]
        public void InstallerBuildsTheProductionBundleWithDerivedBounds()
        {
            PooledEntityLifecycleBackend backend = Backend(out _);
            SimulationSessionCapabilities capabilities = SessionCapabilitiesInstaller.Build(
                SimulationAuthority.Server,
                backend,
                new FakeCueSink(),
                new SimTick(0UL));

            Assert.That(capabilities.Lifecycle, Is.Not.Null);
            Assert.That(capabilities.CommitSystem, Is.Not.Null);
            Assert.That(capabilities.CuePump, Is.Not.Null);
            Assert.That(capabilities.Router, Is.Not.Null);

            Assert.Throws<ArgumentNullException>(() => SessionCapabilitiesInstaller.Build(
                SimulationAuthority.Server, null, new FakeCueSink(), new SimTick(0UL)));
            Assert.Throws<ArgumentNullException>(() => SessionCapabilitiesInstaller.Build(
                SimulationAuthority.Server, backend, null, new SimTick(0UL)));
        }

        sealed class ForeignInstance : IEntityLifecycleInstance, IPredictedArtifact
        {
            public EntityId EntityId => new EntityId(1UL);
            public PredictionId PredictionId => new PredictionId(1UL);
            public StableContentId ContentId => new StableContentId(1U);
            public bool IsAlive => true;
        }
    }
}
