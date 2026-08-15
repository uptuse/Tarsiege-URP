using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests
{
    public sealed class D8ProductionLifecycleOrderingPlayModeTests
    {
        readonly List<GameObject> _cleanup = new List<GameObject>();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            for (int i = 0; i < _cleanup.Count; i++)
                if (_cleanup[i] != null)
                    UnityEngine.Object.Destroy(_cleanup[i]);
            _cleanup.Clear();
            yield return null;
        }

        [UnityTest]
        public IEnumerator GovernedDeathPublishesFinalStateThenEffectsThenDespawns()
        {
            var backend = new PooledEntityLifecycleBackend(
                new Dictionary<uint, GameObject>(), 8);
            SimulationSessionCapabilities capabilities =
                SessionCapabilitiesInstaller.Build(
                    SimulationAuthority.Server,
                    backend,
                    new ReadyCueSink(),
                    new SimTick(0UL));

            var hostObject = new GameObject("D8ProductionHost");
            _cleanup.Add(hostObject);
            var bootstrap = hostObject.AddComponent<SimulationHostBootstrap>();
            bootstrap.ConfigureWorldQueries(1, 1U);
            bootstrap.BindSession(
                LiveManifest(),
                808UL,
                SimulationAuthority.Server,
                SimulationExecutionMode.Live,
                capabilities);

            var victimObject = new GameObject("D8GovernedVictim");
            _cleanup.Add(victimObject);
            victimObject.AddComponent<BoxCollider>();
            Health victim = victimObject.AddComponent<Health>();
            victim.destroyOnDeath = true;
            victim.SetHealth(10f);

            EntityId entity = bootstrap.RegisterRuntimeSpawnedEntity(
                victimObject, hostObject);
            Assert.That(entity.Value, Is.Not.Zero);

            var lethal = new LethalDamageSystem(victim);
            bootstrap.Host.Register(lethal);

            int destroyed = 0;
            Action<Health, DamageInfo> listener = (health, _) =>
            {
                if (health == victim) destroyed++;
            };
            GameEvents.ObjectDestroyed += listener;
            try
            {
                float deadline = Time.realtimeSinceStartup + 5f;
                while (victimObject != null && Time.realtimeSinceStartup < deadline)
                    yield return null;
            }
            finally
            {
                GameEvents.ObjectDestroyed -= listener;
            }

            Assert.That(lethal.Applied, Is.True, "the lethal simulation stage never ran");
            Assert.That(victimObject == null, Is.True, "the committed body was not removed");
            Assert.That(bootstrap.Host.IsFatal, Is.False);
            Assert.That(destroyed, Is.EqualTo(1));
            Assert.That(
                capabilities.LifecycleOrdering.TryGetCurrent(
                    entity, out uint generation, out byte ordinal),
                Is.True);
            Assert.That(generation, Is.EqualTo(1U));
            Assert.That(ordinal, Is.EqualTo((byte)LifecycleOrdinal.Despawn));
        }

        static SimulationContentManifest LiveManifest()
        {
            var builder = new SimulationContentManifestBuilder();
            builder.Add(new SimulationContentEntry(
                new StableContentId(900808U),
                SimulationContentKind.MovementTuning,
                1,
                new byte[] { 8, 0, 8 }));
            return builder.Build();
        }

        sealed class ReadyCueSink : ILocalCueSink
        {
            public bool IsReady => true;

            public bool TryPlay(
                in SimulationEvent simulationEvent,
                out string rejectionCode)
            {
                rejectionCode = string.Empty;
                return true;
            }
        }

        sealed class LethalDamageSystem : ISimSystem
        {
            readonly Health _victim;

            public LethalDamageSystem(Health victim) => _victim = victim;

            public uint StableSystemId => 908U;
            public SimStage Stage => SimStage.WeaponsAndActions;
            public short OrderWithinStage => short.MaxValue;
            public bool Applied { get; private set; }

            public void Tick(in SimContext context)
            {
                if (Applied) return;
                Applied = true;
                _victim.ApplyDamage(new DamageInfo
                {
                    amount = 20f,
                    hitPoint = _victim.transform.position,
                    sourceTeam = Team.Beta,
                    type = DamageType.Kinetic
                });
            }
        }
    }
}
