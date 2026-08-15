using System;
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
    /// C4 checkpoint item 5 PlayMode gate: the PRODUCTION composition — pooled/NGO
    /// backend, five concrete handlers, cue pump, commit adapter — bound through the
    /// real <see cref="SimulationHostBootstrap"/>, ticked by the real host, proving
    /// host commit, replay suppression, and retransmission dedup end to end. The NGO
    /// network leg stays off here (no listening NetworkManager); that path's live
    /// evidence belongs to the shipping-scene binding after manifest closure.
    /// </summary>
    public sealed class C4ProductionLifecyclePlayModeTests
    {
        readonly List<GameObject> _cleanup = new List<GameObject>();
        readonly List<(Vector3 position, float amount, bool lethal)> _damage =
            new List<(Vector3, float, bool)>();
        readonly List<(Health victim, DamageInfo info)> _destroyed =
            new List<(Health, DamageInfo)>();
        readonly List<(int amount, string reason)> _xp = new List<(int, string)>();
        readonly List<(Team team, FlagCarryState state)> _flag =
            new List<(Team, FlagCarryState)>();

        Action<Vector3, float, bool> _damageListener;
        Action<Health, DamageInfo> _destroyedListener;
        Action<int, string> _xpListener;
        Action<Team, FlagCarryState> _flagListener;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _damageListener = (position, amount, lethal) => _damage.Add((position, amount, lethal));
            _destroyedListener = (health, info) => _destroyed.Add((health, info));
            _xpListener = (amount, reason) => _xp.Add((amount, reason));
            _flagListener = (team, state) => _flag.Add((team, state));
            GameEvents.DamageDealt += _damageListener;
            GameEvents.ObjectDestroyed += _destroyedListener;
            GameEvents.XpGained += _xpListener;
            GameEvents.FlagStateChanged += _flagListener;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GameEvents.DamageDealt -= _damageListener;
            GameEvents.ObjectDestroyed -= _destroyedListener;
            GameEvents.XpGained -= _xpListener;
            GameEvents.FlagStateChanged -= _flagListener;
            _damage.Clear();
            _destroyed.Clear();
            _xp.Clear();
            _flag.Clear();
            for (int i = 0; i < _cleanup.Count; i++)
                if (_cleanup[i] != null)
                    UnityEngine.Object.Destroy(_cleanup[i]);
            _cleanup.Clear();
            yield return null;
        }

        static SimulationContentManifest LiveManifest()
        {
            var builder = new SimulationContentManifestBuilder();
            builder.Add(new SimulationContentEntry(
                new StableContentId(900301),
                SimulationContentKind.MovementTuning,
                1,
                new byte[] { 5, 5, 2, 1 }));
            return builder.Build();
        }

        [UnityTest]
        public IEnumerator ProductionBundleCommitsOnceUnderHostReplayAndRetransmission()
        {
            var template = new GameObject("C4ProductionPlayModeTemplate");
            template.AddComponent<Health>();
            _cleanup.Add(template);

            var backend = new PooledEntityLifecycleBackend(
                new Dictionary<uint, GameObject> { { 9101U, template } }, 8);
            var cueSink = new RecordingCueSink();
            SimulationSessionCapabilities capabilities = SessionCapabilitiesInstaller.Build(
                SimulationAuthority.Server,
                backend,
                cueSink,
                new SimTick(0UL));

            var compositionObject = new GameObject("C4ProductionPlayModeHost");
            _cleanup.Add(compositionObject);
            var bootstrap = compositionObject.AddComponent<SimulationHostBootstrap>();
            bootstrap.ConfigureWorldQueries(1, 1U);
            bootstrap.BindSession(
                LiveManifest(),
                901UL,
                SimulationAuthority.Server,
                SimulationExecutionMode.Live,
                capabilities);

            var emitter = new ProductionEmitterSystem();
            bootstrap.Host.Register(emitter);

            // Real frames drive the real host clock; ~0.25 s is comfortably >1 tick.
            float deadline = Time.realtimeSinceStartup + 5f;
            while (emitter.EmittedTick == 0UL && Time.realtimeSinceStartup < deadline)
                yield return null;
            deadline = Time.realtimeSinceStartup + 5f;
            while (bootstrap.Host.CurrentTick.Value < emitter.EmittedTick + 2UL &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;

            Assert.That(emitter.EmittedTick, Is.Not.Zero, "the emitter tick never ran");
            Assert.That(bootstrap.Host.IsFatal, Is.False);
            Assert.That(
                bootstrap.Host.SystemCount,
                Is.EqualTo(12),
                "production composition includes D-8's post-commit ordering system " +
                "between the commit adapter and despawn, plus the test emitter");

            // Host leg: every production handler translated exactly once, and the
            // layer-2b cue played exactly once, in the same host tick.
            Assert.That(_damage.Count, Is.EqualTo(1));
            Assert.That(_damage[0].amount, Is.EqualTo(34.5f).Within(0.001f));
            Assert.That(_damage[0].lethal, Is.True);
            Assert.That(_destroyed.Count, Is.EqualTo(1));
            Assert.That(_destroyed[0].info.sourceTeam, Is.EqualTo(Team.Beta));
            Assert.That(_xp.Count, Is.EqualTo(1));
            Assert.That(_xp[0].amount, Is.EqualTo(125));
            Assert.That(_flag.Count, Is.EqualTo(1));
            Assert.That(cueSink.PlayCount, Is.EqualTo(1));

            // The spawned entity is live, resolvable, and carried the stable identity.
            Assert.That(
                backend.TryResolve(new EntityId(42UL), out IEntityLifecycleInstance instance),
                Is.True);
            Assert.That(_destroyed[0].victim.gameObject,
                Is.EqualTo(((Component)instance).gameObject));

            // Retransmission leg: the same reliable events delivered again commit zero
            // additional times — at-most-once under retransmission, through the
            // production log/handler pair.
            SimTick now = bootstrap.Host.CurrentTick;
            foreach (SimulationEvent retransmit in emitter.EmittedCommits)
            {
                CommittedEventOutcome outcome = capabilities.Log.Record(
                    retransmit, now, SimulationExecutionMode.Live);
                Assert.That(
                    outcome.Decision,
                    Is.EqualTo(CommittedEventDecision.DuplicateSuppressed),
                    outcome.Code);
            }

            // Replay leg: re-recording the same tick's events in replay mode behind the
            // confirmed frontier is suppressed, never re-committed.
            foreach (SimulationEvent replayed in emitter.EmittedCommits)
            {
                CommittedEventOutcome outcome = capabilities.Log.Record(
                    replayed, now, SimulationExecutionMode.Replay);
                Assert.That(outcome.Accepted, Is.False, outcome.Code);
            }

            float settle = Time.realtimeSinceStartup + 0.2f;
            while (Time.realtimeSinceStartup < settle) yield return null;

            Assert.That(_damage.Count, Is.EqualTo(1), "retransmission/replay re-committed DamageDealt");
            Assert.That(_destroyed.Count, Is.EqualTo(1), "retransmission/replay re-committed ObjectDestroyed");
            Assert.That(_xp.Count, Is.EqualTo(1));
            Assert.That(_flag.Count, Is.EqualTo(1));
            Assert.That(cueSink.PlayCount, Is.EqualTo(1));

            // Despawn leg: the service despawns through the production backend and the
            // pooled instance deactivates without losing pool identity.
            GameObject pooled = ((Component)instance).gameObject;
            _cleanup.Add(pooled);
            EntityLifecycleResult despawned = capabilities.Lifecycle.Apply(
                new EntityLifecycleRequest(
                    EntityLifecycleKind.Despawn,
                    new EntityId(42UL),
                    null,
                    new StableContentId(9101U),
                    now,
                    2UL));
            Assert.That(despawned.Applied, Is.True, despawned.RejectionCode);
            Assert.That(pooled.activeSelf, Is.False, "a despawned instance returns to the pool");
            Assert.That(
                capabilities.LifecycleOrdering.TryGetCurrent(
                    new EntityId(42UL), out uint generation, out byte ordinal),
                Is.True);
            Assert.That(generation, Is.EqualTo(1U));
            Assert.That(ordinal, Is.EqualTo((byte)LifecycleOrdinal.Despawn));

            Assert.That(backend.TryResolve(new EntityId(42UL), out _), Is.False);
        }

        static PackDefinition FindSatchelPack()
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
                        definition.packId, out Tarsiege.Simulation.StableContentId id))
                    continue;
                if ((PackTypeIds.BehaviourOf(id) & PackBehaviour.Satchel) != 0)
                    return definition;
            }
            Assert.Fail("No frozen satchel pack found in Resources.");
            return null;
        }

        /// <summary>
        /// C4 item 6 PlayMode leg: a bound satchel deploys, captures by durable id, and
        /// detonates through the production backend's pooled despawn — the full
        /// spawn→capture→despawn cycle with real frozen content, live Explosion/FX.
        /// </summary>
        [UnityTest]
        public IEnumerator BoundSatchelDeploysCapturesAndDetonatesThroughTheProductionBackend()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = new Vector3(10f, 1f, 10f);
            _cleanup.Add(ground);
            var owner = new GameObject("C4SatchelOwner");
            owner.transform.position = new Vector3(0f, 0.5f, 0f);
            PackController packs = owner.AddComponent<PackController>();
            _cleanup.Add(owner);

            var backend = new PooledEntityLifecycleBackend(
                PackDeployableCatalog.Build(), 16);
            var service = new EntityLifecycleService(
                SimulationAuthority.Server,
                backend,
                new PredictedArtifactRegistry(
                    backend, new PredictedArtifactRegistryConfig(8, 3)),
                new EntityLifecycleServiceConfig(32, 16, 16));
            Assert.That(service.TryResetSession(new SimTick(0UL), out string reset),
                Is.True, reset);
            packs.BindEntityLifecycle(service, backend, new EntityId(88UL));

            packs.Equip(FindSatchelPack());
            packs.ToggleActive();
            yield return null;

            PackControllerState captured = packs.CaptureSimulationState();
            Assert.That(captured.SatchelEntity, Is.Not.Zero, "the satchel captures by id");
            Assert.That(
                backend.TryResolve(
                    new EntityId(captured.SatchelEntity),
                    out IEntityLifecycleInstance instance),
                Is.True);
            GameObject satchelObject = ((Component)instance).gameObject;
            _cleanup.Add(satchelObject);

            packs.ToggleActive();
            yield return null;

            Assert.That(
                backend.TryResolve(new EntityId(captured.SatchelEntity), out _),
                Is.False,
                "detonation despawns through the production backend");
            // The satchel's own blast damages it (Deployable is a damageable layer) and
            // Health's legacy death path Destroys the object — the §C5 irreversibility
            // C5 removes. Gone-from-world is the contract; HOW it left is C5's migration.
            Assert.That(
                satchelObject == null || !satchelObject.activeSelf,
                Is.True,
                "the detonated satchel leaves the world");
            Assert.That(packs.CaptureSimulationState().SatchelEntity, Is.Zero);
        }

        sealed class RecordingCueSink : ILocalCueSink
        {
            public bool IsReady => true;
            public int PlayCount { get; private set; }

            public bool TryPlay(in SimulationEvent cue, out string rejectionCode)
            {
                PlayCount++;
                rejectionCode = string.Empty;
                return true;
            }
        }

        /// <summary>
        /// On its first tick: spawns entity 42 through the production lifecycle, emits
        /// one committed event of every type with real encoded payloads, and one
        /// speculative cue. Silent afterwards.
        /// </summary>
        sealed class ProductionEmitterSystem : ISimSystem
        {
            readonly List<SimulationEvent> _emitted = new List<SimulationEvent>();

            public ulong EmittedTick { get; private set; }
            public IReadOnlyList<SimulationEvent> EmittedCommits => _emitted;

            public uint StableSystemId => 901U;
            public SimStage Stage => SimStage.WeaponsAndActions;
            public short OrderWithinStage => 0;

            public void Tick(in SimContext context)
            {
                if (EmittedTick != 0UL) return;
                EmittedTick = context.Time.Tick.Value;

                EntityLifecycleResult spawned = context.Lifecycle.Apply(
                    new EntityLifecycleRequest(
                        EntityLifecycleKind.Spawn,
                        new EntityId(42UL),
                        null,
                        new StableContentId(9101U),
                        context.Time.Tick,
                        1UL));
                if (!spawned.Applied)
                    throw new InvalidOperationException(spawned.RejectionCode);

                if (!(context.Events is SimulationEventRouter router))
                    throw new InvalidOperationException("The bundle installs the router.");

                var action = new ActionStreamId(SimulationEventStream.ServerAuthoritative, 21UL);

                Emit(router, action, SimulationEventType.DamageDealt,
                    SimulationEffectLayer.CommittedEffect,
                    SimulationEventPayloads.Encode(
                        new SimulationEventPayloads.DamageDealtPayload(
                            new EntityId(42UL), 1000, 0, 0, 3450U, true)));
                Emit(router, action, SimulationEventType.ObjectDestroyed,
                    SimulationEffectLayer.CommittedEffect,
                    SimulationEventPayloads.Encode(
                        new SimulationEventPayloads.ObjectDestroyedPayload(
                            new EntityId(42UL), 0UL, 1000, 0, 0, 1, 2, false)));
                Emit(router, action, SimulationEventType.EntityDespawned,
                    SimulationEffectLayer.CommittedEffect,
                    SimulationEventPayloads.Encode(
                        new SimulationEventPayloads.EntityDespawnedPayload(
                            new EntityId(42UL), new StableContentId(9101U), 1)));
                Emit(router, action, SimulationEventType.ScoreAwarded,
                    SimulationEffectLayer.CommittedEffect,
                    SimulationEventPayloads.Encode(
                        new SimulationEventPayloads.ScoreAwardedPayload(
                            new EntityId(42UL), 12500, 1)));
                Emit(router, action, SimulationEventType.ObjectiveStateChanged,
                    SimulationEffectLayer.CommittedEffect,
                    SimulationEventPayloads.Encode(
                        new SimulationEventPayloads.ObjectiveStateChangedPayload(
                            new EntityId(42UL),
                            SimulationEventPayloads.ObjectiveKind.FlagCarryState,
                            1, 1)));
                Emit(router, action, SimulationEventType.DamageDealt,
                    SimulationEffectLayer.SpeculativeLocalCue,
                    SimulationEventPayloads.Encode(
                        new SimulationEventPayloads.DamageDealtPayload(
                            new EntityId(42UL), 1000, 0, 0, 3450U, false)));
            }

            void Emit(
                SimulationEventRouter router,
                ActionStreamId action,
                ushort eventType,
                SimulationEffectLayer layer,
                byte[] payload)
            {
                if (!router.TryAllocateKey(
                        new EntityId(42UL), action, out SimulationEventKey key, out string code))
                    throw new InvalidOperationException(code);

                var simulationEvent = new SimulationEvent(key, eventType, layer, payload);
                router.Emit(simulationEvent);
                if (layer == SimulationEffectLayer.CommittedEffect)
                    _emitted.Add(simulationEvent);
            }
        }
    }
}
