using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// C6 — the Chaingun as the hitscan multiplayer exemplar. These tests pin the ONE piece of
    /// new machinery the weapon needed to be certified: the client-side fire cue derived from
    /// already-replicated weapon state.
    ///
    /// <para>What is deliberately NOT re-tested here, because it already has owners:
    /// seeded-spread determinism and the canonical hit order are
    /// <c>C5WeaponDeterminismTests</c>; the seven-adapter avatar registry and its round trip are
    /// <c>C3AvatarStateAdapterSetTests</c> and <c>C3StateCodecTests</c>; committed damage and
    /// death ordering are <c>C5HealthDeathTests</c> and <c>C4LifecycleAndEventTests</c>.
    /// Duplicating them would buy coverage numbers, not confidence.</para>
    /// </summary>
    public sealed class C6ChaingunRemoteCueTests
    {
        GameObject _proxy;
        ReplicatedWeaponFireCue _cue;

        [SetUp]
        public void SetUp()
        {
            // A bare proxy: no WeaponController, so PlayCue finds no definition and returns
            // without spawning FX. That is the point — the OBSERVATION logic is what decides
            // whether a shot happened, and it must be provable without a render path.
            _proxy = new GameObject("cue-proxy");
            _cue = _proxy.AddComponent<ReplicatedWeaponFireCue>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_proxy != null) Object.DestroyImmediate(_proxy);
        }

        static WeaponControllerState StateAt(ulong nextFireTick) =>
            new WeaponControllerState
            {
                Slot = 0,
                NextFireTick = nextFireTick,
                SpinupSeconds = 0f,
                Bloom = 0f,
                FireHeld = true,
                TriggerQueued = false,
                LoadoutFingerprint = 0UL
            };

        /// <summary>
        /// The late-join case, and the reason it is first: a joiner's full baseline carries
        /// whatever deadline the shooter had already accumulated. Cueing on that would announce
        /// a shot that happened before the client existed.
        /// </summary>
        [Test]
        public void TheFirstObservationLatchesWithoutCueing()
        {
            Assert.That(_cue.IsSeeded, Is.False);

            bool cued = _cue.Observe(StateAt(9000UL));

            Assert.That(cued, Is.False, "a late joiner must not see a phantom shot");
            Assert.That(_cue.IsSeeded, Is.True);
            Assert.That(_cue.PlayedCueCount, Is.EqualTo(0));
            Assert.That(_cue.LatchedWithoutCueCount, Is.EqualTo(1));
        }

        /// <summary>
        /// The Chaingun's authored 0.083333 s interval is exactly 5 ticks at 60 Hz, and
        /// snapshots go out every other tick, so a continuous burst arrives as a run of
        /// 5-tick advances. Each one is one shot.
        /// </summary>
        [Test]
        public void EachFiveTickAdvanceIsOneChaingunShot()
        {
            uint cooldown = SimDuration.TicksFromSeconds(0.083333336d, 60);
            Assert.That(cooldown, Is.EqualTo(5U),
                "the exemplar's cooldown is the premise of this test");

            _cue.Observe(StateAt(1000UL));

            for (int shot = 1; shot <= 6; shot++)
            {
                bool cued = _cue.Observe(StateAt(1000UL + (ulong)(cooldown * shot)));
                Assert.That(cued, Is.True, $"advance {shot} is an authoritative shot");
            }

            Assert.That(_cue.PlayedCueCount, Is.EqualTo(6));
            Assert.That(_cue.LastObservedAdvanceTicks, Is.EqualTo(5UL));
        }

        /// <summary>
        /// The duplicate/reorder guard. NextFireTick is a LEVEL, so re-delivering the same
        /// snapshot — or merging two that carry the same value — cannot manufacture a shot.
        /// This is what makes an unreliable, redundant channel safe to cue from.
        /// </summary>
        [Test]
        public void AnUnchangedDeadlineNeverCues()
        {
            _cue.Observe(StateAt(500UL));

            Assert.That(_cue.Observe(StateAt(500UL)), Is.False);
            Assert.That(_cue.Observe(StateAt(500UL)), Is.False);
            Assert.That(_cue.PlayedCueCount, Is.EqualTo(0));
        }

        /// <summary>
        /// A respawn, or a full baseline that resets the weapon, moves the deadline BACKWARDS.
        /// That is not a shot; it is a new frame of reference, and the next genuine shot after
        /// it must still cue.
        /// </summary>
        [Test]
        public void ABackwardsDeadlineRelatchesSilentlyAndStillArmsTheNextShot()
        {
            _cue.Observe(StateAt(9000UL));

            Assert.That(_cue.Observe(StateAt(12UL)), Is.False, "a reset is not a shot");
            Assert.That(_cue.PlayedCueCount, Is.EqualTo(0));
            Assert.That(_cue.LatchedWithoutCueCount, Is.EqualTo(2));

            Assert.That(_cue.Observe(StateAt(17UL)), Is.True,
                "the first shot after a respawn must still be seen");
            Assert.That(_cue.PlayedCueCount, Is.EqualTo(1));
        }

        /// <summary>
        /// The declared failure mode, asserted rather than assumed. StateDeltaRpc is unreliable;
        /// when a delta is lost, several shots collapse into one advance and the cue UNDERCOUNTS.
        /// The test exists so that a successor who decides to reconstruct the count from
        /// <c>LastObservedAdvanceTicks</c> finds the raw evidence preserved and this assertion
        /// standing in their way rather than silence.
        /// </summary>
        [Test]
        public void LostDeltasUndercountAndTheRawAdvanceIsPreserved()
        {
            _cue.Observe(StateAt(1000UL));

            // Three shots occurred; only the last snapshot survived the wire.
            bool cued = _cue.Observe(StateAt(1015UL));

            Assert.That(cued, Is.True);
            Assert.That(_cue.PlayedCueCount, Is.EqualTo(1),
                "one cue for three shots: undercount by design, never overcount");
            Assert.That(_cue.LastObservedAdvanceTicks, Is.EqualTo(15UL),
                "the raw advance must survive so the loss is measurable");
        }

        /// <summary>
        /// The premise the whole cue rests on: a Chaingun shot, and only a shot, advances the
        /// replicated deadline. Driven through the real <see cref="WeaponController"/> capture
        /// path rather than a hand-built struct, so a change to what firing writes breaks this.
        /// </summary>
        [Test]
        public void FiringAdvancesTheReplicatedDeadlineThatTheCueReads()
        {
            var host = new GameObject("shooter");
            var weapon = ScriptableObject.CreateInstance<HitscanWeaponDef>();
            try
            {
                weapon.name = "Chaingun";
                weapon.weaponId = "Chaingun";
                weapon.fireInterval = 0.083333336f;
                weapon.automatic = true;
                weapon.range = 0.01f;
                weapon.damage = 11f;

                WeaponController weapons = host.AddComponent<WeaponController>();
                weapons.SetLoadout(new System.Collections.Generic.List<WeaponDefinition> { weapon });

                ulong before = weapons.CaptureSimulationState().NextFireTick;
                Assert.That(_cue.Observe(StateAt(before)), Is.False, "seeding observation");

                weapons.SetFireHeld(true);
                weapons.StepWeaponsAndActions(
                    new SimTime(
                        new SimTick(120UL),
                        SimulationProtocol.AuthoritativeTickRate,
                        SimulationProtocol.MovementSubsteps));

                ulong after = weapons.CaptureSimulationState().NextFireTick;
                Assert.That(after, Is.GreaterThan(before),
                    "a shot must move the deadline, or the cue has no signal to read");
                Assert.That(_cue.Observe(StateAt(after)), Is.True,
                    "and the cue must recognise that movement as a shot");
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(weapon);
            }
        }

        /// <summary>
        /// Per-weapon cooldown case, mirroring <see cref="FiringAdvancesTheReplicatedDeadlineThatTheCueReads"/>:
        /// LaserRifle's authored 1 s fireInterval is 60 ticks at 60 Hz — twelve times the
        /// Chaingun's 5-tick interval — and the cue reads WeaponControllerState the same way
        /// regardless of which HitscanWeaponDef produced it, so the only thing worth pinning
        /// per weapon is that ITS cooldown produces an advance the cue recognises.
        /// </summary>
        [Test]
        public void LaserRifleFiringAdvancesTheReplicatedDeadlineByItsOwnCooldown()
        {
            uint cooldown = SimDuration.TicksFromSeconds(1d, 60);
            Assert.That(cooldown, Is.EqualTo(60U),
                "LaserRifle's authored 1 s fireInterval is the premise of this test");

            var host = new GameObject("laser-shooter");
            var weapon = ScriptableObject.CreateInstance<HitscanWeaponDef>();
            try
            {
                weapon.name = "LaserRifle";
                weapon.weaponId = "LaserRifle";
                weapon.fireInterval = 1f;
                weapon.automatic = false;
                weapon.range = 0.01f;
                weapon.damage = 20f;

                WeaponController weapons = host.AddComponent<WeaponController>();
                weapons.SetLoadout(new System.Collections.Generic.List<WeaponDefinition> { weapon });

                ulong before = weapons.CaptureSimulationState().NextFireTick;
                Assert.That(_cue.Observe(StateAt(before)), Is.False, "seeding observation");

                weapons.SetFireHeld(true);
                weapons.StepWeaponsAndActions(
                    new SimTime(
                        new SimTick(120UL),
                        SimulationProtocol.AuthoritativeTickRate,
                        SimulationProtocol.MovementSubsteps));

                ulong after = weapons.CaptureSimulationState().NextFireTick;
                Assert.That(after, Is.EqualTo(120UL + cooldown),
                    "a LaserRifle shot at tick 120 must set the deadline to exactly tick + its own cooldown");
                Assert.That(_cue.Observe(StateAt(after)), Is.True,
                    "and the cue must recognise that movement as a shot");
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(weapon);
            }
        }

        /// <summary>
        /// Per-weapon cooldown case, mirroring <see cref="FiringAdvancesTheReplicatedDeadlineThatTheCueReads"/>:
        /// Shocklance's authored 1 s fireInterval is also 60 ticks at 60 Hz. Backstab and its
        /// short 8 m range are committed server-side damage effects, not cue-relevant — the cue
        /// only ever reads the cooldown deadline, so this pins that deadline and nothing else.
        /// </summary>
        [Test]
        public void ShocklanceFiringAdvancesTheReplicatedDeadlineByItsOwnCooldown()
        {
            uint cooldown = SimDuration.TicksFromSeconds(1d, 60);
            Assert.That(cooldown, Is.EqualTo(60U),
                "Shocklance's authored 1 s fireInterval is the premise of this test");

            var host = new GameObject("shocklance-shooter");
            var weapon = ScriptableObject.CreateInstance<HitscanWeaponDef>();
            try
            {
                weapon.name = "Shocklance";
                weapon.weaponId = "Shocklance";
                weapon.fireInterval = 1f;
                weapon.automatic = false;
                weapon.range = 0.01f;
                weapon.damage = 60f;

                WeaponController weapons = host.AddComponent<WeaponController>();
                weapons.SetLoadout(new System.Collections.Generic.List<WeaponDefinition> { weapon });

                ulong before = weapons.CaptureSimulationState().NextFireTick;
                Assert.That(_cue.Observe(StateAt(before)), Is.False, "seeding observation");

                weapons.SetFireHeld(true);
                weapons.StepWeaponsAndActions(
                    new SimTime(
                        new SimTick(120UL),
                        SimulationProtocol.AuthoritativeTickRate,
                        SimulationProtocol.MovementSubsteps));

                ulong after = weapons.CaptureSimulationState().NextFireTick;
                Assert.That(after, Is.EqualTo(120UL + cooldown),
                    "a Shocklance shot at tick 120 must set the deadline to exactly tick + its own cooldown");
                Assert.That(_cue.Observe(StateAt(after)), Is.True,
                    "and the cue must recognise that movement as a shot");
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(weapon);
            }
        }
    }
}
