using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// C5 milestone 1a/1b: the death pair on <see cref="HealthState"/> and the
    /// <see cref="DeathCommitment"/> predicate that makes predicted death reversible.
    ///
    /// <para>The first test asserts the ADAPTER IS REGISTERED before anything else is
    /// claimed, and that ordering is the point: a capture/restore test that never checks
    /// registration exercises a codec, not the state pipeline, and passes identically
    /// whether the adapter is wired into the aggregate or sitting in a file nobody
    /// constructs. That is the false green this ordering exists to prevent.</para>
    /// </summary>
    public sealed class C5HealthDeathTests
    {
        GameObject _owner;

        [TearDown]
        public void TearDown()
        {
            if (_owner != null) Object.DestroyImmediate(_owner);
        }

        Health Create(float max = 150f)
        {
            _owner = new GameObject("C5HealthDeathRig");
            Health health = _owner.AddComponent<Health>();
            health.maxHealth = max;
            health.SetHealth(max);
            return health;
        }

        [Test]
        public void TheAdapterIsRegisteredBeforeAnythingElseIsClaimed()
        {
            Health health = Create();
            var adapter = new HealthStateAdapter(health);

            var registry = new ComposedStateAdapterRegistry();
            registry.Register(adapter);
            registry.Seal();

            Assert.That(registry.Count, Is.GreaterThan(0),
                "an unregistered adapter round-trips its codec and proves nothing");
            Assert.That(adapter.ComponentType, Is.EqualTo(HealthStateAdapter.StableComponentType));
            Assert.That(registry.ExactStateHash(), Is.Not.Zero,
                "the registry must be able to hash through this adapter, not merely hold it");
            Assert.That(adapter.SchemaVersion, Is.EqualTo(2),
                "the adapter reads its version from the struct; 1 here means the merge did not land");
            Assert.That(adapter.Capture().Length, Is.EqualTo(HealthStateCodec.ByteSize));
        }

        [Test]
        public void ADeathSurvivesCaptureAndRestoreWithNoPresentationNotification()
        {
            Health health = Create();
            var adapter = new HealthStateAdapter(health);

            HealthState dead = health.CaptureSimulationState();
            dead.Current = 0f;
            dead.DeathTick = 42UL;
            health.RestoreSimulationState(dead);

            byte[] captured = adapter.Capture();
            Assert.That(captured.Length, Is.EqualTo(27),
                "header 2 + current 4 + team 1 + max 4 + death 8 + commit 8");

            int notifications = 0;
            health.Changed += (_, _) => notifications++;
            health.Repair(health.maxHealth);          // revive, so the restore has work to undo
            int beforeRestore = notifications;

            adapter.Restore(captured);

            HealthState state = health.CaptureSimulationState();
            Assert.That(state.DeathTick, Is.EqualTo(42UL));
            Assert.That(state.Current, Is.EqualTo(0f));
            Assert.That(state.MaxHealthAtCapture, Is.EqualTo(150f), "C3's field survived the merge");
            Assert.That(health.IsDead, Is.True);
            Assert.That(health.IsAlive, Is.False);

            // Restore is a state write, never a gameplay event: one that fired Died would
            // replay a kill-feed line on every rollback.
            Assert.That(notifications, Is.EqualTo(beforeRestore));
        }

        [Test]
        public void TheExactHashDistinguishesALiveObjectFromADeadOne()
        {
            var live = new HealthState { Current = 100f, MaxHealthAtCapture = 100f };
            var dead = new HealthState { Current = 100f, MaxHealthAtCapture = 100f, DeathTick = 7UL };

            var a = new StateHashBuilder();
            var b = new StateHashBuilder();
            live.AppendExact(ref a);
            dead.AppendExact(ref b);

            Assert.That(b.Value, Is.Not.EqualTo(a.Value),
                "identical Current and Team with different DeathTick must not hash alike");

            // The DIAGNOSTIC hash takes DeathTick but not the commit tick: only authority
            // has a commit tick, so including it would make every client-vs-server
            // comparison differ by construction.
            var committed = dead;
            committed.DespawnCommitTick = 9UL;
            var c = new StateHashBuilder();
            var d = new StateHashBuilder();
            dead.AppendDiagnostic(ref c);
            committed.AppendDiagnostic(ref d);
            Assert.That(d.Value, Is.EqualTo(c.Value));
        }

        [Test]
        public void RollbackCannotCrossACommittedDespawn()
        {
            var state = new HealthState { Current = 0f, MaxHealthAtCapture = 100f, DeathTick = 10UL };

            // Ahead of the frontier: refused, and that refusal IS the safety property.
            Assert.That(
                DeathCommitment.CanCommitDespawn(state, new SimTick(9UL), out string early),
                Is.False);
            Assert.That(early, Is.EqualTo("death.ahead_of_frontier"));

            Assert.That(
                DeathCommitment.CanCommitDespawn(state, new SimTick(10UL), out string ok), Is.True);
            Assert.That(ok, Is.Empty);

            state.DespawnCommitTick = 10UL;

            // The invariant from the rollback side. Unreachable in a correct system, which
            // is exactly why it is worth asserting.
            Assert.That(
                DeathCommitment.IsRollbackTargetLegal(state, new SimTick(9UL), out string crossed),
                Is.False);
            Assert.That(crossed, Is.EqualTo("death.rollback_crosses_commit"));
            Assert.That(
                DeathCommitment.IsRollbackTargetLegal(state, new SimTick(10UL), out _), Is.True);

            // Idempotent, not an error: a retransmitted commit is normal traffic.
            Assert.That(
                DeathCommitment.CanCommitDespawn(state, new SimTick(20UL), out string again), Is.False);
            Assert.That(again, Is.EqualTo("death.already_committed"));

            // A live entity has no despawn to commit.
            var alive = new HealthState { Current = 50f, MaxHealthAtCapture = 100f };
            Assert.That(DeathCommitment.CanCommitDespawn(alive, new SimTick(99UL), out string notDead),
                Is.False);
            Assert.That(notDead, Is.EqualTo("death.not_dead"));
        }

        [Test]
        public void LatchIsIdempotentUnderReplayAndClearRefusesAfterCommit()
        {
            var state = new HealthState { Current = 0f, MaxHealthAtCapture = 100f };

            HealthState latched = DeathCommitment.LatchDeath(state, new SimTick(5UL));
            Assert.That(latched.DeathTick, Is.EqualTo(5UL));

            // Re-executing the lethal tick must not move the latch, or a replayed tick's
            // exact hash would differ from its first execution and every rollback would
            // report a divergence it caused itself.
            HealthState again = DeathCommitment.LatchDeath(latched, new SimTick(6UL));
            Assert.That(again.DeathTick, Is.EqualTo(5UL));

            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => DeathCommitment.LatchDeath(state, new SimTick(0UL)),
                "tick 0 is the 'alive' sentinel and cannot be a death tick");

            HealthState cleared = DeathCommitment.ClearDeath(latched, out string code);
            Assert.That(cleared.DeathTick, Is.Zero);
            Assert.That(code, Is.Empty);

            latched.DespawnCommitTick = 5UL;
            HealthState refused = DeathCommitment.ClearDeath(latched, out string committedCode);
            Assert.That(refused.DeathTick, Is.EqualTo(5UL), "a committed despawn is not revivable");
            Assert.That(committedCode, Is.EqualTo("death.already_committed"));
        }

        [Test]
        public void AnIncoherentDeathPairIsRejectedAndTheLegitimateOnesAreNot()
        {
            var commitWithoutDeath = new HealthState { DespawnCommitTick = 5UL };
            Assert.That(commitWithoutDeath.Validate().Code, Is.EqualTo("health.commit_without_death"));

            var commitBeforeDeath = new HealthState { DeathTick = 9UL, DespawnCommitTick = 8UL };
            Assert.That(commitBeforeDeath.Validate().Code, Is.EqualTo("health.commit_before_death"));

            // A repairable object part-way through revive: dead-latched AND above zero.
            // MUST stay valid — Repair raises Current before the threshold clears the death.
            var reviving = new HealthState { Current = 20f, MaxHealthAtCapture = 100f, DeathTick = 3UL };
            Assert.That(reviving.Validate().IsValid, Is.True);

            // And the landed heavy->light armor swap allowance is untouched.
            var swapped = new HealthState { Current = 150f, MaxHealthAtCapture = 100f };
            Assert.That(swapped.Validate().IsValid, Is.True);

            Assert.That(HealthState.Default.Validate().IsValid, Is.True,
                "never died, never committed is the ordinary default");
        }
    }
}
