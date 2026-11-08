using System;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;

// Unity 6 ships its own UnityEngine.EntityId; the simulation's is the one meant here.
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// <c>SimulationDamageEgress.BindHealth</c> is all-or-nothing.
    ///
    /// <para>It is called from <c>SimulationHostBootstrap.RegisterAvatar</c>, which runs
    /// inside <c>NetworkBehaviour.OnNetworkSpawn</c> — and Netcode logs-and-swallows
    /// anything thrown out of a spawn callback. So whatever a refusal leaves behind SURVIVES
    /// and is walked by the next tick. A refusal that had already written the bound map, but
    /// had not yet told the Health its identity, left the death-state walk an entity in
    /// <c>BoundEntitiesAscending</c> whose <c>Health.BoundEntity</c> was still zero.</para>
    /// </summary>
    [TestFixture]
    public sealed class DamageEgressBindAtomicityTests
    {
        GameObject _go;

        [TearDown]
        public void TearDown()
        {
            if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
            _go = null;
        }

        /// <summary>
        /// A D-8 refusal at bind leaves the egress exactly as it found it.
        ///
        /// <para>Against the unfixed egress this goes red at <c>BoundHealthCount</c>: the
        /// entity had already been inserted into the bound order, and the count read 1 for a
        /// Health that was never told it had an identity.</para>
        /// </summary>
        [Test]
        public void ARefusedBindLeavesNothingBehind()
        {
            // One slot, taken by a LIVE generation, so the next identity is genuinely
            // refused — the fail-closed case, not the leak.
            var policy = new LifecycleOrderingPolicy(1);
            Assert.That(policy.TryBegin(new EntityId(1), out _), Is.True);

            var egress = new SimulationDamageEgress(null, policy);
            _go = new GameObject("bind-atomicity");
            var health = _go.AddComponent<Health>();

            var refused = new EntityId(2);
            Assert.Throws<InvalidOperationException>(
                () => egress.BindHealth(refused, health),
                "the D-8 refusal stays fail-closed and still throws");

            Assert.That(egress.BoundHealthCount, Is.Zero,
                "a refused bind must not leave the identity in the bound order");
            Assert.That(egress.BoundEntitiesAscending, Is.Empty);
            Assert.That(egress.TryGetBound(refused.Value, out _), Is.False);
            Assert.That(health.BoundEntity, Is.Zero,
                "the Health was never told an identity, so it must not be listed as having one");
        }

        /// <summary>
        /// The success path is unchanged by the reordering: a bind that the guard accepts
        /// still registers the identity on both sides.
        /// </summary>
        [Test]
        public void AnAcceptedBindStillRegistersBothSides()
        {
            var policy = new LifecycleOrderingPolicy(4);
            var egress = new SimulationDamageEgress(null, policy);
            _go = new GameObject("bind-atomicity-ok");
            var health = _go.AddComponent<Health>();

            var entity = new EntityId(7);
            egress.BindHealth(entity, health);

            Assert.That(egress.BoundHealthCount, Is.EqualTo(1));
            Assert.That(egress.TryGetBound(entity.Value, out Health bound), Is.True);
            Assert.That(bound, Is.SameAs(health));
            Assert.That(health.BoundEntity, Is.EqualTo(entity.Value));
            Assert.That(policy.TryGetCurrent(entity, out uint generation, out byte ordinal),
                Is.True);
            Assert.That(generation, Is.EqualTo(1U));
            Assert.That(ordinal, Is.Zero);
        }
    }
}
