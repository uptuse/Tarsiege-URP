using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;

// Unity 6 ships its own UnityEngine.EntityId; the simulation's is the one meant here.
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// A PLAYER WHO DISCONNECTS WHILE ALIVE LEAKS A LIVE D-8 SLOT — and a live slot is the
    /// one kind that never comes back.
    ///
    /// <para>Death was already steady-state: dying walks the declared chain — final state,
    /// committed effects, despawn — so the slot RETIRES, and the respawn takes it again at
    /// the next generation. Disconnecting walked none of it. <c>UnregisterAvatar</c> dropped
    /// the colliders, the command route and the actors, and left behind an identity the guard
    /// still believed was live. Reclaim deliberately never evicts a live generation — that is
    /// what makes reclaim safe — so the slot was gone for the life of the process.</para>
    ///
    /// <para>At 64 players with the roster turning over every 20 minutes that is one slot
    /// every 19 seconds: past one playtest, comfortably inside a weekend of uptime, and it
    /// stacks with every other pressure on the same table.</para>
    ///
    /// <para><b>The fix is a synthetic despawn, not a forget-door.</b> A disconnecting player
    /// genuinely HAS left the world, so completing their lifecycle models what happened, and
    /// the retired slot it leaves is indistinguishable from a real despawn's — including
    /// still refusing a later emission on that generation. A door that let a live identity
    /// vanish without walking the chain would be a door that could erase an ordering
    /// violation in flight.</para>
    /// </summary>
    [TestFixture]
    public sealed class AvatarDisconnectIdentityReleaseTests
    {
        readonly List<GameObject> _spawned = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null) UnityEngine.Object.DestroyImmediate(_spawned[i]);
            _spawned.Clear();
        }

        /// <summary>
        /// THE LEAK, CLOSED. A table only big enough for the roster survives an unbounded
        /// number of join/disconnect cycles.
        ///
        /// <para>Against the unfixed egress this goes red on round 9: eight departed players
        /// hold all eight slots as LIVE generations, nothing can evict them, and the ninth
        /// join is refused with <c>DespawnOrderingViolation</c>.</para>
        /// </summary>
        [Test]
        public void RepeatedJoinAndDisconnectWhileAliveStrandsNoLiveSlot()
        {
            var policy = new LifecycleOrderingPolicy(8);
            var egress = new SimulationDamageEgress(null, policy);

            for (int round = 1; round <= 500; round++)
            {
                var entity = new EntityId((ulong)round);
                Health health = NewHealth($"joiner-{round}");

                Assert.That(() => egress.BindHealth(entity, health), Throws.Nothing,
                    $"join {round} was refused: {policy.LiveCount} of {policy.Capacity} " +
                    "slots are held by players who already disconnected");

                Assert.That(egress.ReleaseBoundIdentity(health), Is.True,
                    $"disconnect {round} completed no identity");

                GameObject body = health.gameObject;
                _spawned.Remove(body);
                UnityEngine.Object.DestroyImmediate(body);
            }

            Assert.That(policy.LiveCount, Is.Zero,
                "every departed player's generation must be complete");
            Assert.That(egress.BoundHealthCount, Is.Zero);
            Assert.That(egress.ReleasedIdentityCount, Is.EqualTo(500L));
        }

        /// <summary>
        /// THE DOUBLE-FIRE GUARD, both orders.
        ///
        /// <para>A player who disconnects in the same tick they die reaches a chain some
        /// other path already completed, and the release must be an EMPTY WALK rather than an
        /// out-of-turn emission — which would be a refusal, and a refusal on that path
        /// throws.</para>
        /// </summary>
        [Test]
        public void ReleaseAfterTheDeathChainIsANoOpAndNeverThrows()
        {
            var policy = new LifecycleOrderingPolicy(8);
            var egress = new SimulationDamageEgress(null, policy);
            Health health = NewHealth("died-then-disconnected");

            var entity = new EntityId(1);
            egress.BindHealth(entity, health);

            // Death, through the ordinary chain.
            egress.RequireFinalState(entity);
            egress.RequireCommittedEffects(entity);
            egress.RequireDespawn(entity);
            Assert.That(egress.HasCompletedDespawn(entity), Is.True);

            int retiredBefore = policy.RetiredCount;

            Assert.That(() => egress.ReleaseBoundIdentity(health), Throws.Nothing,
                "a disconnect landing on an already-complete identity must not throw");
            Assert.That(policy.RetiredCount, Is.EqualTo(retiredBefore),
                "the release changed the table on an identity that was already complete");
            Assert.That(egress.ReleasedIdentityCount, Is.Zero,
                "nothing was owed, so nothing was released");

            // And repeatedly, because OnNetworkDespawn is not guaranteed to run once.
            Assert.That(() => egress.ReleaseBoundIdentity(health), Throws.Nothing);
            Assert.That(() => egress.ReleaseBoundIdentity(health), Throws.Nothing);
            Assert.That(policy.LiveCount, Is.Zero);
        }

        /// <summary>
        /// The other order: the disconnect wins the race, and the death commit arrives
        /// afterwards. It must be REFUSED exactly as an out-of-order emission always was —
        /// the release retires the generation, it does not reopen it.
        /// </summary>
        [Test]
        public void AnEmissionArrivingAfterAReleaseIsStillRefused()
        {
            var policy = new LifecycleOrderingPolicy(8);
            var egress = new SimulationDamageEgress(null, policy);
            Health health = NewHealth("disconnected-then-died");

            var entity = new EntityId(2);
            egress.BindHealth(entity, health);
            Assert.That(egress.ReleaseBoundIdentity(health), Is.True);

            Assert.Throws<InvalidOperationException>(
                () => egress.RequireFinalState(entity),
                "a final state emitted after the identity completed must still be refused, " +
                "and refusal on an emission path still throws");
        }

        /// <summary>
        /// The release is not a shortcut. It walks every ordinal it owes, in order, through
        /// the same gate — so the identity ends at Despawn HAVING PASSED THROUGH final state
        /// and committed effects, and an out-of-turn emission before it is still refused.
        /// </summary>
        [Test]
        public void ReleaseWalksTheDeclaredChainRatherThanJumpingToDespawn()
        {
            var policy = new LifecycleOrderingPolicy(8);
            var egress = new SimulationDamageEgress(null, policy);
            Health health = NewHealth("walker");

            var entity = new EntityId(3);
            egress.BindHealth(entity, health);

            Assert.Throws<InvalidOperationException>(
                () => egress.RequireDespawn(entity),
                "a despawn ahead of the chain is refused, before any release exists");

            Assert.That(egress.ReleaseBoundIdentity(health), Is.True);
            Assert.That(policy.TryGetCurrent(entity, out uint generation, out byte ordinal),
                Is.True, "release must not make the identity vanish — it retires it");
            Assert.That(generation, Is.EqualTo(1U));
            Assert.That(ordinal, Is.EqualTo((byte)LifecycleOrdinal.Despawn));
            Assert.That(policy.RetiredCount, Is.EqualTo(1),
                "the slot is retired, exactly as a real despawn would have left it");
        }

        /// <summary>
        /// A released slot is reclaimable, which is the whole point: the capacity a
        /// disconnect gives back has to be usable by the next player through the door.
        /// </summary>
        [Test]
        public void AReleasedSlotIsReclaimedByTheNextIdentity()
        {
            var policy = new LifecycleOrderingPolicy(1);
            var egress = new SimulationDamageEgress(null, policy);

            Health leaver = NewHealth("leaver");
            egress.BindHealth(new EntityId(10), leaver);
            Assert.That(egress.ReleaseBoundIdentity(leaver), Is.True);

            Health joiner = NewHealth("joiner");
            Assert.That(() => egress.BindHealth(new EntityId(11), joiner), Throws.Nothing,
                "the departed player's slot must be available to the next arrival");
            Assert.That(policy.ReclaimedCount, Is.EqualTo(1L));
        }

        /// <summary>
        /// Releasing something that was never bound is a counted no-op, not a throw and not
        /// an invented slot. A PredictingOwner session binds no healths at all, and throwing
        /// out of a disconnect handler would make one player's departure everybody's fatal —
        /// the exact blast radius the avatar-registration unwind was written to remove.
        ///
        /// <para>Fail-closed is untouched where it matters: the EMISSION paths still refuse
        /// an unknown identity and still throw. That is asserted here beside the no-op so the
        /// two cannot be confused for each other.</para>
        /// </summary>
        [Test]
        public void ReleasingAnUnboundIdentityIsACountedNoOpWhileEmissionStillFailsClosed()
        {
            var policy = new LifecycleOrderingPolicy(8);
            var egress = new SimulationDamageEgress(null, policy);
            Health unbound = NewHealth("never-bound");

            Assert.That(egress.ReleaseBoundIdentity(unbound), Is.False);
            Assert.That(egress.ReleaseBoundIdentity(null), Is.False);
            Assert.That(policy.LiveCount, Is.Zero);
            Assert.That(policy.RetiredCount, Is.Zero,
                "a release must never invent a slot for an identity that never began");

            Assert.Throws<InvalidOperationException>(
                () => egress.RequireFinalState(new EntityId(4242)),
                "an unknown identity on an EMISSION path must still fail closed");
        }

        /// <summary>
        /// A session composed without a D-8 guard keeps working. Nothing here may turn the
        /// eventless composition into a hard requirement.
        /// </summary>
        [Test]
        public void ReleaseIsInertOnASessionWithNoOrderingGuard()
        {
            var egress = new SimulationDamageEgress(null);
            Health health = NewHealth("no-guard");
            egress.BindHealth(new EntityId(5), health);

            Assert.That(egress.EnforcesLifecycleOrdering, Is.False);
            Assert.That(() => egress.ReleaseBoundIdentity(health), Throws.Nothing);
            Assert.That(egress.BoundHealthCount, Is.Zero,
                "the binding is still dropped — only the ordering half is absent");
        }

        /// <summary>
        /// A RECYCLED NetworkObject must come back fully bound.
        ///
        /// <para>Netcode may despawn a player object without destroying it, so the release
        /// cannot simply drop the session's map and walk away: <c>BindHealthIdentity</c>
        /// refuses to rebind a Health that still carries an id, and the avatar would return
        /// registered everywhere except in the egress — silently, for the rest of its life,
        /// with no committed damage or death leaving through the channel. The release clears
        /// the Health's identity as well, through the same unbind site
        /// <c>Health.OnDisable</c> uses, so the next spawn is a clean new generation.</para>
        /// </summary>
        [Test]
        public void ARecycledAvatarRebindsCleanlyAtTheNextGeneration()
        {
            var policy = new LifecycleOrderingPolicy(8);
            var egress = new SimulationDamageEgress(null, policy);
            Health health = NewHealth("recycled");

            var entity = new EntityId(21);
            egress.BindHealth(entity, health);
            Assert.That(egress.ReleaseBoundIdentity(health), Is.True);

            Assert.That(health.BoundEntity, Is.Zero,
                "a released Health must not keep an identity, or it can never rebind");

            // The recycle: same object, same entity, spawned again.
            Assert.That(() => egress.BindHealth(entity, health), Throws.Nothing);
            Assert.That(egress.BoundHealthCount, Is.EqualTo(1));
            Assert.That(health.BoundEntity, Is.EqualTo(entity.Value));
            Assert.That(policy.TryGetCurrent(entity, out uint generation, out byte ordinal),
                Is.True);
            Assert.That(generation, Is.EqualTo(2U), "the recycle is a NEW generation");
            Assert.That(ordinal, Is.Zero, "and it starts at the beginning of the chain");
            Assert.That(policy.LiveCount, Is.EqualTo(1));
        }

        Health NewHealth(string name)
        {
            var go = new GameObject(name);
            _spawned.Add(go);
            return go.AddComponent<Health>();
        }
    }
}
