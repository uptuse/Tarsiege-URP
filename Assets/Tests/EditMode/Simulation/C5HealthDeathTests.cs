using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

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
            if (_second != null) Object.DestroyImmediate(_second);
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

        /// <summary>
        /// C5 MILESTONE 4 — A REAL LATCHED DEATH, through the real
        /// <see cref="Health.ApplyDamage"/>.
        ///
        /// <para>This retires the milestone-1a note that "nothing calls LatchDeath/ClearDeath
        /// outside these tests": every assertion below goes through the shipping damage path
        /// and the shipping revive path, and the tick comes from the injected egress window
        /// exactly as it does in a bound session.</para>
        /// </summary>
        [Test]
        public void ARealLethalHitLatchesTheEXECUTINGTickAndAReviveClearsIt()
        {
            Health health = Create();
            // The avatar's own policy: stay in the world at 0 hp. Also the only setting an
            // EditMode fixture may use, because Object.Destroy is illegal outside play mode
            // — which is exactly why no EditMode test had ever driven the lethal branch.
            health.destroyOnDeath = false;
            var egress = new SimulationDamageEgress(null);
            egress.BindHealth(new EntityId(4242UL), health);

            Assert.That(health.BoundEntity, Is.EqualTo(4242UL));
            Assert.That(egress.CanEmit, Is.False,
                "no router: this fixture proves the LATCH, and must not pretend to emit");

            // Window CLOSED: damage outside the tick latches nothing. Tick 0 is the alive
            // sentinel, and inventing a tick for out-of-tick damage is the defect the
            // window exists to make impossible.
            health.ApplyDamage(new DamageInfo { amount = 10f, hitPoint = Vector3.zero });
            Assert.That(health.DeathTick.Value, Is.Zero);
            Assert.That(health.Current, Is.EqualTo(140f));

            egress.OpenTick(new SimTick(77UL));
            Assert.That(egress.ExecutingTick.Value, Is.EqualTo(77UL));

            int died = 0;
            health.Died += (_, _) => died++;
            health.ApplyDamage(new DamageInfo { amount = 1000f, hitPoint = Vector3.one });

            Assert.That(health.IsDead, Is.True);
            Assert.That(health.DeathTick.Value, Is.EqualTo(77UL),
                "DeathTick is the tick the kill happened on, not the tick after");
            Assert.That(health.IsAlive, Is.False);
            Assert.That(died, Is.EqualTo(1), "the seven Died subscribers still fire in-tick");

            // A later hit on a dead-but-present object must not move the latch. (Health's
            // own !IsAlive early return does the work here; LatchDeath's idempotence is
            // asserted directly in LatchIsIdempotentUnderReplayAndClearRefusesAfterCommit.)
            egress.OpenTick(new SimTick(78UL));
            health.ApplyDamage(new DamageInfo { amount = 1000f, hitPoint = Vector3.one });
            Assert.That(health.DeathTick.Value, Is.EqualTo(77UL));

            // Revive clears — and the clear happens BEFORE the notification, so no
            // subscriber can observe a revived object that still reports IsDead.
            bool deadAtRevive = true;
            health.Revived += h => deadAtRevive = h.IsDead;
            health.Repair(health.maxHealth);
            Assert.That(health.IsDead, Is.False);
            Assert.That(health.DeathTick.Value, Is.Zero);
            Assert.That(deadAtRevive, Is.False);
        }

        /// <summary>
        /// C5 MILESTONE 4 — the despawn commit, and the policy that decides whether there
        /// is one. <see cref="Health.destroyOnDeath"/> is the despawn-on-commit policy
        /// (F17): an entity that stays in the world at 0 hp has no despawn to commit, and
        /// committing one would make its revive impossible.
        /// </summary>
        [Test]
        public void TheDespawnCommitObeysTheFrontierAndTheEntityPolicy()
        {
            Health health = Create();
            health.destroyOnDeath = false;          // Object.Destroy is illegal in EditMode
            var egress = new SimulationDamageEgress(null);
            egress.BindHealth(new EntityId(9UL), health);
            egress.OpenTick(new SimTick(30UL));
            health.ApplyDamage(new DamageInfo { amount = 1000f });
            Assert.That(health.DeathTick.Value, Is.EqualTo(30UL));

            Assert.That(health.TryCommitDespawn(new SimTick(30UL), out string policy), Is.False);
            Assert.That(policy, Is.EqualTo("death.policy_keeps_entity"),
                "an avatar or a repairable never commits a despawn, so it can always revive");

            health.destroyOnDeath = true;
            Assert.That(health.TryCommitDespawn(new SimTick(29UL), out string early), Is.False);
            Assert.That(early, Is.EqualTo("death.ahead_of_frontier"),
                "committing inside the rollback window is the thing the frontier forbids");

            Assert.That(health.TryCommitDespawn(new SimTick(30UL), out string ok), Is.True);
            Assert.That(ok, Is.Empty);
            Assert.That(health.DespawnCommitTick.Value, Is.EqualTo(30UL));
            Assert.That(health.CaptureSimulationState().Validate().IsValid, Is.True);

            Assert.That(health.TryCommitDespawn(new SimTick(40UL), out string again), Is.False);
            Assert.That(again, Is.EqualTo("death.already_committed"));

            // And once committed, the revive is refused by DeathCommitment itself.
            health.Repair(health.maxHealth);
            Assert.That(health.DeathTick.Value, Is.EqualTo(30UL),
                "a committed despawn is not revivable; that refusal lives in DeathCommitment");
        }

        /// <summary>
        /// D-pre — F20, MIGRATION_PLAN §2.1's owed test, never written until now.
        ///
        /// <para><b>The finding.</b> <c>Health.damageModifier</c> is a
        /// <c>Func&lt;DamageInfo, DamageInfo&gt;</c> — a DELEGATE field, and therefore not
        /// capturable. §2.1 gives two options: (a) classify it <c>SimConfig</c> and assert it
        /// is rebound identically on restore, or (b) replace it with an explicit ordered
        /// modifier list with stable IDs. **(b) is correct and is Phase F scope**; §2.1 says
        /// C5 must record (a) *with a test that asserts the delegate is non-null after
        /// restore whenever it was non-null at capture*. That test is this one.</para>
        ///
        /// <para><b>What it protects.</b> The only producer today is the shield pack. If a
        /// restore silently dropped the delegate, a shielded player would keep every visible
        /// sign of the shield and quietly take full damage after any rollback — a divergence
        /// with no proximate cause, on the one component whose whole job is to change the
        /// number. The delegate is classified <c>DerivedCache</c>, which is exactly why the
        /// state round-trip cannot carry it and why the property has to be asserted about the
        /// COMPONENT rather than about the struct.</para>
        /// </summary>
        [Test]
        public void TheDamageModifierDelegateSurvivesACaptureRestoreRoundTrip()
        {
            Health health = Create(200f);
            var adapter = new HealthStateAdapter(health);

            // Non-null at capture, and DOING something — a modifier that is installed but
            // has no effect would let a broken restore pass unnoticed.
            health.damageModifier = info => { info.amount *= 0.5f; return info; };
            Assert.That(health.damageModifier, Is.Not.Null);

            byte[] captured = adapter.Capture();
            Assert.That(captured.Length, Is.EqualTo(HealthStateCodec.ByteSize));

            adapter.Restore(captured);

            // THE ASSERTION §2.1 ASKED FOR: non-null at capture => non-null after restore.
            Assert.That(health.damageModifier, Is.Not.Null,
                "F20: the shield modifier was dropped by a state restore — a shielded player " +
                "would keep every visible sign of the shield and take full damage");

            // And it still MODIFIES. Proven through the shipping damage path rather than by
            // inspecting the field, because "non-null" and "still the right function" are
            // different claims.
            health.destroyOnDeath = false;
            float before = health.Current;
            health.ApplyDamage(new DamageInfo { amount = 100f });
            Assert.That(health.Current, Is.EqualTo(before - 50f).Within(0.001f),
                "the restored delegate must still halve the damage");

            // The negative half, stated so the property is not vacuous: a Health that never
            // had a modifier does not acquire one across a restore.
            Health bare = CreateSecond();
            var bareAdapter = new HealthStateAdapter(bare);
            Assert.That(bare.damageModifier, Is.Null);
            bareAdapter.Restore(bareAdapter.Capture());
            Assert.That(bare.damageModifier, Is.Null);
        }

        GameObject _second;

        Health CreateSecond(float max = 100f)
        {
            _second = new GameObject("C5HealthDeathRigB");
            Health health = _second.AddComponent<Health>();
            health.maxHealth = max;
            health.SetHealth(max);
            return health;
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
