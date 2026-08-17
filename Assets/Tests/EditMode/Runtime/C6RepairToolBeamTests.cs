using System;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// C6 — the Repair Tool as the BEAM multiplayer exemplar, the way
    /// <c>C6ChaingunRemoteCueTests</c> is the hitscan one. A beam differs from a shot in the two
    /// places that decide whether it can be certified at all, and each has its own section here:
    ///
    /// <list type="number">
    /// <item>It applies its effect CONTINUOUSLY, once per authoritative tick, so "one shot, one
    /// outcome" has no meaning and the per-tick arithmetic and its energy accounting are the
    /// thing to pin.</item>
    /// <item>It advances no <c>NextFireTick</c>, so <c>ReplicatedWeaponFireCue</c> — which derives
    /// every remote cue from an advance of exactly that field — is structurally blind to it. The
    /// replicated signal for a beam is the <c>FireHeld</c> LEVEL, and
    /// <see cref="ReplicatedBeamCue"/> is what reads it.</item>
    /// </list>
    ///
    /// <para>What is deliberately NOT re-tested here: the 31-byte weapon component and its round
    /// trip (<c>C3AvatarStateAdapterSetTests</c>, <c>C3StateCodecTests</c>), the canonical hit
    /// ordering the beam's sweep shares with every other weapon
    /// (<c>C5WeaponDeterminismTests</c>), and death/commit ordering
    /// (<c>C5HealthDeathTests</c>).</para>
    /// </summary>
    public sealed class C6RepairToolBeamTests
    {
        // Far from anything the sandbox scene or another fixture may have left in the physics
        // world, following UnityPhysicsWorldQueryTests. The beam is a real SphereCastAll.
        static readonly Vector3 Origin = new Vector3(0f, 10000f, 0f);
        const int PlayerLayer = 6;   // GameLayers.Player — inside DamageableMask
        const float TickSeconds = 1f / 60f;

        BeamWeaponDef _repair;
        GameObject _shooter;
        GameObject _target;

        [SetUp]
        public void SetUp()
        {
            // Authored to match Assets/Resources/Data/Weapons/RepairTool.asset. The asset itself
            // is not loaded: this fixture is about the arithmetic, and a Resources load would
            // make every assertion here a hostage to a content edit.
            _repair = ScriptableObject.CreateInstance<BeamWeaponDef>();
            _repair.mode = BeamMode.Repair;
            _repair.range = 15f;
            _repair.energyDrainPerSecond = 8f;
            _repair.beamRadius = 0.4f;
            _repair.healPerSecond = 25f;
            _repair.selfHealPerSecond = 10f;
        }

        [TearDown]
        public void TearDown()
        {
            if (_shooter != null) UnityEngine.Object.DestroyImmediate(_shooter);
            if (_target != null) UnityEngine.Object.DestroyImmediate(_target);
            if (_repair != null) UnityEngine.Object.DestroyImmediate(_repair);
        }

        // ------------------------------------------------------------------ rig

        Health MakeShooter(float health = 100f, float startingHealth = 100f, float energy = 100f)
        {
            _shooter = new GameObject("beam-shooter");
            _shooter.transform.position = Origin;
            Health h = _shooter.AddComponent<Health>();
            h.maxHealth = health;
            h.destroyOnDeath = false;
            h.SetHealth(startingHealth);
            EnergyPool pool = _shooter.AddComponent<EnergyPool>();
            pool.capacity = 100f;
            pool.SetFull();
            if (energy < 100f) pool.ForceDrain(100f - energy);
            return h;
        }

        Health MakeTarget(Team team, float max = 200f, float current = 50f, float distance = 5f)
        {
            _target = new GameObject("beam-target") { layer = PlayerLayer };
            _target.transform.position = Origin + new Vector3(0f, 0f, distance);
            _target.AddComponent<BoxCollider>().size = new Vector3(2f, 2f, 2f);
            Health h = _target.AddComponent<Health>();
            h.maxHealth = max;
            h.team = team;
            h.destroyOnDeath = false;
            h.SetHealth(current);
            Physics.SyncTransforms();
            return h;
        }

        FireContext Context(Team shooterTeam) =>
            new FireContext
            {
                origin = Origin,
                direction = Vector3.forward,
                team = shooterTeam,
                owner = _shooter,
                energyPool = _shooter != null ? _shooter.GetComponent<EnergyPool>() : null
            };

        // ------------------------------------------------------------------ 1. the effect

        /// <summary>
        /// FIRST, because it is the defect this exemplar found rather than a property it merely
        /// restates: the beam accepted the first damageable body in its path and healed it with
        /// no team question asked, so a repair tool restored 25 hp/s to ENEMY players, generators
        /// and turrets from 15 m away. The ELF has always asked (TeamUtil.IsHostile); the repair
        /// tool now asks its mirror image.
        /// </summary>
        [Test]
        public void TheRepairBeamHealsAFriendAndRefusesAnEnemy()
        {
            MakeShooter();
            Health friend = MakeTarget(Team.Alpha);

            BeamTickOutcome healed = _repair.Tick(Context(Team.Alpha), TickSeconds);

            Assert.That(healed.HitTarget, Is.True);
            Assert.That(healed.RefusedTarget, Is.False);
            Assert.That(healed.HealApplied, Is.EqualTo(25f * TickSeconds).Within(1e-5f));
            Assert.That(friend.Current, Is.GreaterThan(50f));

            friend.team = Team.Beta;
            friend.SetHealth(50f);

            BeamTickOutcome refused = _repair.Tick(Context(Team.Alpha), TickSeconds);

            Assert.That(refused.HitTarget, Is.True, "the beam still LANDS on an enemy");
            Assert.That(refused.RefusedTarget, Is.True);
            Assert.That(refused.HealApplied, Is.Zero);
            Assert.That(friend.Current, Is.EqualTo(50f),
                "an enemy body must not gain a single hit point from a repair beam");
        }

        /// <summary>
        /// Neutral is hostile to nobody, so unowned props, target dummies and neutral deployables
        /// stay repairable by both sides. Asserted separately because it is the case the team gate
        /// is most likely to break by accident.
        /// </summary>
        [Test]
        public void ANeutralBodyStaysRepairableByEitherSide()
        {
            MakeShooter();
            Health dummy = MakeTarget(Team.Neutral);

            Assert.That(_repair.Tick(Context(Team.Alpha), TickSeconds).HealApplied, Is.Positive);
            Assert.That(_repair.Tick(Context(Team.Beta), TickSeconds).HealApplied, Is.Positive);
            Assert.That(dummy.Current, Is.GreaterThan(50f));
        }

        /// <summary>
        /// Pointing the tool at an enemy must not pay the wielder either. The beam is OCCUPIED —
        /// falling through to the missed-beam self-repair would turn "aim at the enemy generator"
        /// into a 10 hp/s self-heal that costs nothing to discover.
        /// </summary>
        [Test]
        public void AnEnemyInTheBeamSuppressesTheSelfRepairToo()
        {
            Health shooter = MakeShooter(startingHealth: 40f);
            MakeTarget(Team.Beta);

            BeamTickOutcome outcome = _repair.Tick(Context(Team.Alpha), TickSeconds);

            Assert.That(outcome.SelfHealApplied, Is.Zero);
            Assert.That(shooter.Current, Is.EqualTo(40f));
        }

        /// <summary>
        /// A missed beam self-repairs, which is the tool's authored fallback and stays intact.
        /// </summary>
        [Test]
        public void AMissedBeamSelfRepairsTheWielder()
        {
            Health shooter = MakeShooter(startingHealth: 40f);

            BeamTickOutcome outcome = _repair.Tick(Context(Team.Alpha), TickSeconds);

            Assert.That(outcome.HitTarget, Is.False);
            Assert.That(outcome.SelfHealApplied, Is.EqualTo(10f * TickSeconds).Within(1e-5f));
            Assert.That(shooter.Current, Is.GreaterThan(40f));
        }

        /// <summary>
        /// PER TICK, not per frame. A held second is sixty ticks of <c>healPerSecond / 60</c>, and
        /// the sum is the authored rate — which is what makes the tool heal the same amount on a
        /// 30 fps client and a 240 fps one, and replay identically.
        /// </summary>
        [Test]
        public void OneHeldSecondAppliesExactlyTheAuthoredRate()
        {
            MakeShooter();
            Health friend = MakeTarget(Team.Alpha, max: 500f, current: 100f);

            float applied = 0f;
            for (int tick = 0; tick < 60; tick++)
                applied += _repair.Tick(Context(Team.Alpha), TickSeconds).HealApplied;

            Assert.That(applied, Is.EqualTo(25f).Within(0.01f));
            Assert.That(friend.Current, Is.EqualTo(125f).Within(0.01f));
        }

        // ------------------------------------------------------------------ 2. energy

        /// <summary>
        /// The energy accounting is the beam's only per-tick cost, and two identical runs must
        /// produce BIT-identical pools and health — not merely close ones. A beam held for four
        /// seconds is 240 accumulations, which is exactly where a non-deterministic ordering or a
        /// wall-clock dt would show up as a divergence report instead of as a failing test.
        /// </summary>
        [Test]
        public void TwoIdenticalRunsLeaveBitIdenticalEnergyAndHealth()
        {
            float[] energy = new float[2];
            float[] health = new float[2];

            for (int run = 0; run < 2; run++)
            {
                MakeShooter();
                Health friend = MakeTarget(Team.Alpha, max: 500f, current: 100f);

                for (int tick = 0; tick < 240; tick++)
                    _repair.Tick(Context(Team.Alpha), TickSeconds);

                energy[run] = _shooter.GetComponent<EnergyPool>().Value;
                health[run] = friend.Current;

                UnityEngine.Object.DestroyImmediate(_shooter);
                UnityEngine.Object.DestroyImmediate(_target);
                _shooter = null;
                _target = null;
            }

            Assert.That(BitConverter.SingleToInt32Bits(energy[1]),
                Is.EqualTo(BitConverter.SingleToInt32Bits(energy[0])));
            Assert.That(BitConverter.SingleToInt32Bits(health[1]),
                Is.EqualTo(BitConverter.SingleToInt32Bits(health[0])));
        }

        /// <summary>
        /// An empty pool makes the beam INERT, not weak: the outcome is a no-op and the end point
        /// collapses to the origin so no line is drawn. Without the floor, a pool holding a
        /// millionth of the tick's cost would heal a millionth of a hit point forever.
        /// </summary>
        [Test]
        public void AStarvedPoolMakesTheBeamInertRatherThanWeak()
        {
            MakeShooter();
            Health friend = MakeTarget(Team.Alpha);
            _shooter.GetComponent<EnergyPool>().ForceDrain(1000f);

            BeamTickOutcome outcome = _repair.Tick(Context(Team.Alpha), TickSeconds);

            Assert.That(outcome.EnergyFraction, Is.Zero);
            Assert.That(outcome.HealApplied, Is.Zero);
            Assert.That(outcome.DidNothing, Is.True);
            Assert.That(outcome.End, Is.EqualTo(Origin));
            Assert.That(friend.Current, Is.EqualTo(50f));
        }

        /// <summary>
        /// A pool that can pay only part of the tick's cost heals only that part. The fraction is
        /// the pool's own answer (<c>EnergyPool.DrainUpTo</c> returns drained/requested), so the
        /// last drops of energy taper the beam instead of switching it off a tick early.
        /// </summary>
        [Test]
        public void APartiallyPaidTickHealsInProportion()
        {
            MakeShooter();
            Health friend = MakeTarget(Team.Alpha);

            EnergyPool pool = _shooter.GetComponent<EnergyPool>();
            float perTickCost = 8f * TickSeconds;
            pool.ForceDrain(pool.Value - perTickCost * 0.5f);

            BeamTickOutcome outcome = _repair.Tick(Context(Team.Alpha), TickSeconds);

            Assert.That(outcome.EnergyFraction, Is.EqualTo(0.5f).Within(1e-3f));
            Assert.That(outcome.HealApplied,
                Is.EqualTo(25f * TickSeconds * 0.5f).Within(1e-4f));
            Assert.That(friend.Current, Is.GreaterThan(50f));
        }

        // ------------------------------------------------------------------ 3. revive

        /// <summary>
        /// The control for the test below: an ordinary repair past the threshold clears the death
        /// latch and announces the revive, exactly as every generator, switch and turret expects.
        /// </summary>
        [Test]
        public void RepairPastTheThresholdClearsTheLatchAndAnnouncesTheRevive()
        {
            Health health = MakeShooter(health: 100f);
            HealthState dead = health.CaptureSimulationState();
            dead.Current = 0f;
            dead.DeathTick = 10UL;
            health.RestoreSimulationState(dead);

            int revives = 0;
            health.Revived += _ => revives++;
            health.Repair(100f);

            Assert.That(revives, Is.EqualTo(1));
            Assert.That(health.IsDead, Is.False);
        }

        /// <summary>
        /// THE PLANTED REGRESSION. <c>DeathCommitment.ClearDeath</c> refuses once the despawn is
        /// committed — "revive the despawned is a lifecycle spawn, not a health change" — but it
        /// refuses silently, through an out-code <c>Health.Repair</c> discarded. So the latch
        /// correctly stayed set and <c>Revived</c> fired anyway, announcing a revive that did not
        /// happen to every subscriber. A repair beam held on a body between its commit and
        /// <c>DespawnExecutionSystem</c>'s removal one stage later produces it at 60 raises per
        /// second, which is why a BEAM is the weapon that surfaces it.
        /// </summary>
        [Test]
        public void RepairDoesNotAnnounceAReviveAfterACommittedDespawn()
        {
            Health health = MakeShooter(health: 100f);
            HealthState committed = health.CaptureSimulationState();
            committed.Current = 0f;
            committed.DeathTick = 10UL;
            committed.DespawnCommitTick = 12UL;
            health.RestoreSimulationState(committed);

            int revives = 0;
            health.Revived += _ => revives++;

            for (int tick = 0; tick < 60; tick++)
                health.Repair(25f * TickSeconds);

            Assert.That(revives, Is.Zero,
                "a committed despawn is not revivable; the latch refused and the notification " +
                "must refuse with it");
            Assert.That(health.IsDead, Is.True, "the latch itself is unchanged, as it always was");
        }

        // ------------------------------------------------------------------ 4. the remote cue

        /// <summary>
        /// The reason a beam needed a second cue component at all: nothing a beam does advances
        /// <c>NextFireTick</c>, so the shot-derived cue observes a beam held for a full second as
        /// sixty identical states and plays nothing. Asserted directly against the landed cue so
        /// this claim cannot rot.
        /// </summary>
        [Test]
        public void TheShotCueIsStructurallyBlindToAHeldBeam()
        {
            var proxy = new GameObject("beam-cue-proxy");
            try
            {
                var shotCue = proxy.AddComponent<ReplicatedWeaponFireCue>();
                var held = new WeaponControllerState { FireHeld = true, NextFireTick = 900UL };

                for (int tick = 0; tick < 60; tick++) shotCue.Observe(held);

                Assert.That(shotCue.PlayedCueCount, Is.Zero);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(proxy);
            }
        }

        [Test]
        public void NoBeamAndNoHeldTriggerAreBothIdle()
        {
            Assert.That(ReplicatedBeamCue.Evaluate(null, true, true, false).Active, Is.False);
            Assert.That(ReplicatedBeamCue.Evaluate(_repair, false, true, false).Active, Is.False);
        }

        /// <summary>
        /// PIN MOVED AT v13, DELIBERATELY. This test used to be named
        /// <c>ARemoteProxyGetsTheSoundAndNeverTheLine</c> and asserted that a remote beam is
        /// audio-only, because a proxy's aim PITCH was not on the wire — the baseline carried yaw
        /// alone, so a line drawn on a proxy pointed at the horizon while its wielder aimed down
        /// at a generator, and stayed wrong for as long as the trigger was held.
        ///
        /// <para>v13 put <c>PitchUnits</c> on the full baseline and the delta, so that premise is
        /// now false and the assertion had to move with it. What survives UNCHANGED is the RULE
        /// the exemplar was really pinning: a line is drawn only when the direction is known.
        /// Below, both halves of that rule are pinned side by side — the same weapon, the same
        /// held trigger, the two answers separated solely by whether pitch arrived.</para>
        /// </summary>
        [Test]
        public void ARemoteProxyGetsTheLineOnlyOnceItsPitchIsReplicated()
        {
            BeamCueState withoutPitch = ReplicatedBeamCue.Evaluate(
                _repair, fireHeld: true, aimIsLocallyAuthored: false, steppedLocally: false,
                aimIsReplicated: false);

            Assert.That(withoutPitch.Active, Is.True);
            Assert.That(withoutPitch.AudioLooping, Is.True);
            Assert.That(withoutPitch.LineVisible, Is.False,
                "with no replicated pitch the direction is still unknown, and a guessed line " +
                "is worse than none");
            Assert.That(withoutPitch.Reason, Is.EqualTo(BeamCueReason.RemoteNoDirection));

            BeamCueState withPitch = ReplicatedBeamCue.Evaluate(
                _repair, fireHeld: true, aimIsLocallyAuthored: false, steppedLocally: false,
                aimIsReplicated: true);

            Assert.That(withPitch.Active, Is.True);
            Assert.That(withPitch.AudioLooping, Is.True);
            Assert.That(withPitch.LineVisible, Is.True,
                "v13 replicates the aim pitch, so the remote line is the wielder's real one");
            Assert.That(withPitch.Reason, Is.EqualTo(BeamCueReason.RemoteReplicatedAim));
        }

        /// <summary>
        /// The v13 default is the PRE-v13 BEHAVIOUR. <c>aimIsReplicated</c> is an optional
        /// parameter, so every call site that predates the bump — and every wielder that is not a
        /// <c>PlayerAvatar</c>, such as a turret — keeps the audio-only remote cue rather than
        /// silently acquiring a line it has no direction for.
        /// </summary>
        [Test]
        public void TheOmittedReplicatedAimArgumentIsTheOldRefusal()
        {
            BeamCueState state = ReplicatedBeamCue.Evaluate(
                _repair, fireHeld: true, aimIsLocallyAuthored: false, steppedLocally: false);

            Assert.That(state.LineVisible, Is.False);
            Assert.That(state.Reason, Is.EqualTo(BeamCueReason.RemoteNoDirection));
        }

        /// <summary>
        /// A locally-stepped beam stands down whatever the wire says, and a peer that AUTHORS its
        /// own aim never consults the wire's copy of it. Both are ordering rules inside
        /// <c>Evaluate</c>, and both would be invisible if only the remote branch were pinned.
        /// </summary>
        [Test]
        public void ReplicatedPitchNeverOverridesLocalAimOrALocalStep()
        {
            Assert.That(
                ReplicatedBeamCue.Evaluate(_repair, true, true, false, aimIsReplicated: true)
                    .Reason,
                Is.EqualTo(BeamCueReason.LocalAim));
            Assert.That(
                ReplicatedBeamCue.Evaluate(_repair, true, true, true, aimIsReplicated: true)
                    .Reason,
                Is.EqualTo(BeamCueReason.SteppedLocally));
            Assert.That(
                ReplicatedBeamCue.Evaluate(_repair, false, false, false, aimIsReplicated: true)
                    .Active,
                Is.False,
                "a replicated pitch is not a reason to draw a beam nobody is holding");
        }

        /// <summary>
        /// The wielder draws its own beam immediately from its own input and its own aim. The
        /// EFFECT is still the server's; only the line is local.
        /// </summary>
        [Test]
        public void TheWielderDrawsItsOwnBeamImmediately()
        {
            BeamCueState state = ReplicatedBeamCue.Evaluate(
                _repair, fireHeld: true, aimIsLocallyAuthored: true, steppedLocally: false);

            Assert.That(state.LineVisible, Is.True);
            Assert.That(state.Reason, Is.EqualTo(BeamCueReason.LocalAim));
        }

        /// <summary>
        /// Offline and on a listen host the WeaponController steps the beam itself and already
        /// draws a line; the cue stands down rather than drawing a second one on top. It keeps the
        /// AUDIO, because the locally-stepped beam branch has never played the fireSound its
        /// assets author — no beam weapon in this game has ever made a sound.
        /// </summary>
        [Test]
        public void ALocallySteppedBeamSuppressesTheDuplicateLineButKeepsTheSound()
        {
            BeamCueState state = ReplicatedBeamCue.Evaluate(
                _repair, fireHeld: true, aimIsLocallyAuthored: true, steppedLocally: true);

            Assert.That(state.LineVisible, Is.False);
            Assert.That(state.AudioLooping, Is.True);
            Assert.That(state.Reason, Is.EqualTo(BeamCueReason.SteppedLocally));
        }

        /// <summary>
        /// A LEVEL, not an edge, and that is what makes the cue loss-tolerant where the shot cue
        /// is only undercount-tolerant: sixty observations of a held beam are one activation, a
        /// duplicated or reordered delta cannot invent a second, and a dropped delta costs a few
        /// frames of sound rather than a missed event.
        ///
        /// <para>PIN MOVED AT v13: the counter assertion below used to read
        /// <c>DirectionlessActivationCount == 1</c> for the remote case, because every remote
        /// activation was directionless. It now drives the same sixty observations WITH pitch and
        /// asserts the mirror — directionless zero, replicated-aim one. That inversion is the
        /// whole consumption claim expressed as a number, and it is why the old counter was kept
        /// rather than deleted: a nonzero reading is now a regression signal.</para>
        /// </summary>
        [Test]
        public void AHeldBeamCountsOneActivationHoweverManyDeltasCarryIt()
        {
            var proxy = new GameObject("beam-cue-state");
            try
            {
                var cue = proxy.AddComponent<ReplicatedBeamCue>();

                for (int tick = 0; tick < 60; tick++)
                    cue.Observe(_repair, true, false, false, aimIsReplicated: true);

                Assert.That(cue.ActivationCount, Is.EqualTo(1));
                Assert.That(cue.ReplicatedAimActivationCount, Is.EqualTo(1));
                Assert.That(cue.DirectionlessActivationCount, Is.Zero,
                    "a v13 session replicates the pitch, so no activation should be blind");

                cue.Observe(_repair, false, false, false, aimIsReplicated: true);
                Assert.That(cue.State.Active, Is.False);

                cue.Observe(_repair, true, false, false, aimIsReplicated: true);
                Assert.That(cue.ActivationCount, Is.EqualTo(2),
                    "a released and re-held trigger is a second activation");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(proxy);
            }
        }

        /// <summary>
        /// The DEGRADED path still counts itself. An avatar that has not yet received a baseline
        /// carrying pitch — or a wielder that is not a <c>PlayerAvatar</c> at all — keeps the
        /// pre-v13 audio-only cue and increments the directionless counter, which is what makes
        /// that counter a usable detector rather than a constant zero.
        /// </summary>
        [Test]
        public void AnActivationWithoutReplicatedPitchStillCountsAsDirectionless()
        {
            var proxy = new GameObject("beam-cue-degraded");
            try
            {
                var cue = proxy.AddComponent<ReplicatedBeamCue>();

                for (int tick = 0; tick < 10; tick++)
                    cue.Observe(_repair, true, false, false, aimIsReplicated: false);

                Assert.That(cue.ActivationCount, Is.EqualTo(1));
                Assert.That(cue.DirectionlessActivationCount, Is.EqualTo(1));
                Assert.That(cue.ReplicatedAimActivationCount, Is.Zero);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(proxy);
            }
        }
    }
}
