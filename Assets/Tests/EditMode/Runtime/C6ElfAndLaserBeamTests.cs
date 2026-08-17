using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// C6 — the two BEAM REPEATS that follow the Repair Tool exemplar
    /// (<see cref="C6RepairToolBeamTests"/>), and they are not the same kind of repeat.
    ///
    /// <list type="number">
    /// <item><b>The ELF is the easy one.</b> Its whole effect is
    /// <c>EnergyPool.ForceDrain</c> on the VICTIM, and <c>EnergyPoolState</c> is component 2
    /// of that victim's own D-6 avatar baseline — so the effect replicates with no new bytes
    /// and no new channel. Only the per-weapon case needs pinning here: the
    /// <c>TeamUtil.IsHostile</c> gate, which is the mirror image of the one the repair-tool
    /// exemplar had to ADD. Everything shared with the beam family — the per-tick
    /// arithmetic, the energy taper, two-run bit identity — stays in the exemplar and is
    /// deliberately not copied.</item>
    /// <item><b>The Targeting Laser is NOT a clean repeat.</b> Its designation is written
    /// only by the server-side weapon step and read only by a client-side harness component,
    /// so in a dedicated-server match it reaches nobody. The test below pins that as a FACT
    /// — see its own remarks, which say when it must be retired.</item>
    /// </list>
    /// </summary>
    public sealed class C6ElfAndLaserBeamTests
    {
        // Far from anything the sandbox scene or another fixture may have left in the
        // physics world, following C6RepairToolBeamTests — and at a DIFFERENT altitude
        // from it, so the two fixtures cannot see each other's colliders either.
        static readonly Vector3 Origin = new Vector3(0f, 12000f, 0f);
        const int PlayerLayer = 6;    // GameLayers.Player  — inside DamageableMask
        const int TerrainLayer = 11;  // GameLayers.Terrain — inside SolidMask
        const float TickSeconds = 1f / 60f;

        BeamWeaponDef _elf;
        BeamWeaponDef _laser;
        GameObject _shooter;
        GameObject _victim;
        GameObject _wall;
        GameObject _spotHost;
        SpotSystem _spots;

        [SetUp]
        public void SetUp()
        {
            // Authored to match Assets/Resources/Data/Weapons/Elf.asset. The asset itself is
            // not loaded: this fixture is about the gate and the arithmetic, and a Resources
            // load would make every assertion here a hostage to a content edit.
            _elf = ScriptableObject.CreateInstance<BeamWeaponDef>();
            _elf.mode = BeamMode.Elf;
            _elf.range = 18f;
            _elf.energyDrainPerSecond = 3f;
            _elf.beamRadius = 0.4f;
            _elf.targetEnergyDrainPerSecond = 30f;
            _elf.healPerSecond = 0f;
            _elf.selfHealPerSecond = 0f;

            // Authored to match Assets/Resources/Data/Weapons/TargetingLaser.asset, with the
            // weaponId the real asset carries because SetLoadout resolves it through
            // WeaponTypeIds (protocol 4017) and throws on an unregistered name.
            _laser = ScriptableObject.CreateInstance<BeamWeaponDef>();
            _laser.weaponId = "TargetingLaser";
            _laser.ammoType = string.Empty;
            _laser.fireInterval = 0.1f;
            _laser.mode = BeamMode.TargetingLaser;
            _laser.range = 300f;
            _laser.energyDrainPerSecond = 10f;
            _laser.beamRadius = 0.2f;

            RegistryOf<SpotMarker>.Items.Clear();
            RegistryOf<PlayerAvatar>.Items.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            // Marker cleanup goes through the system so the registry stays coherent,
            // following SpotTests.
            if (_spots != null) _spots.Tick(1000f);
            RegistryOf<SpotMarker>.Items.Clear();
            RegistryOf<PlayerAvatar>.Items.Clear();

            if (_spotHost != null) UnityEngine.Object.DestroyImmediate(_spotHost);
            if (_wall != null) UnityEngine.Object.DestroyImmediate(_wall);
            if (_victim != null) UnityEngine.Object.DestroyImmediate(_victim);
            if (_shooter != null) UnityEngine.Object.DestroyImmediate(_shooter);
            if (_elf != null) UnityEngine.Object.DestroyImmediate(_elf);
            if (_laser != null) UnityEngine.Object.DestroyImmediate(_laser);
            _spots = null;
        }

        // ------------------------------------------------------------------ rig

        EnergyPool MakeShooter(float energy = 100f)
        {
            _shooter = new GameObject("beam-repeat-shooter");
            _shooter.transform.position = Origin;
            EnergyPool pool = _shooter.AddComponent<EnergyPool>();
            pool.capacity = 100f;
            pool.SetFull();
            if (energy < 100f) pool.ForceDrain(100f - energy);
            return pool;
        }

        EnergyPool MakeVictim(Team team, out Health health, float distance = 5f)
        {
            _victim = new GameObject("beam-repeat-victim") { layer = PlayerLayer };
            _victim.transform.position = Origin + new Vector3(0f, 0f, distance);
            _victim.AddComponent<BoxCollider>().size = new Vector3(2f, 2f, 2f);
            health = _victim.AddComponent<Health>();
            health.maxHealth = 200f;
            health.team = team;
            health.destroyOnDeath = false;
            health.SetHealth(150f);
            EnergyPool pool = _victim.AddComponent<EnergyPool>();
            pool.capacity = 100f;
            pool.SetFull();
            Physics.SyncTransforms();
            return pool;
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

        static SimTime Time(ulong tick) =>
            new SimTime(
                new SimTick(tick),
                SimulationProtocol.AuthoritativeTickRate,
                SimulationProtocol.MovementSubsteps);

        // ------------------------------------------------------------------ 1. the ELF

        /// <summary>
        /// THE SMALLEST MEANINGFUL PER-WEAPON CASE, and the mirror image of the defect the
        /// repair-tool exemplar found. The ELF has always asked
        /// <c>TeamUtil.IsHostile</c> — this pins that it still does, in both directions, and
        /// that the effect lands where the §C14 record says it lands: on the VICTIM's own
        /// <c>EnergyPool</c>, which is component 2 of the victim's D-6 avatar baseline and
        /// therefore already replicated. A friendly body is REFUSED rather than merely
        /// unaffected, which is what stops the beam falling through to any other branch.
        /// </summary>
        [Test]
        public void TheElfDrainsAHostilePoolAndRefusesAFriendlyOne()
        {
            MakeShooter();
            EnergyPool victimPool = MakeVictim(Team.Beta, out Health victim);

            BeamTickOutcome drained = _elf.Tick(Context(Team.Alpha), TickSeconds);

            Assert.That(drained.HitTarget, Is.True);
            Assert.That(drained.RefusedTarget, Is.False);
            Assert.That(drained.TargetEnergyDrained,
                Is.EqualTo(30f * TickSeconds).Within(1e-5f));
            Assert.That(victimPool.Value,
                Is.EqualTo(100f - 30f * TickSeconds).Within(1e-4f),
                "the drain must land on the VICTIM's pool, not the wielder's");

            victim.team = Team.Alpha;
            victimPool.SetFull();

            BeamTickOutcome refused = _elf.Tick(Context(Team.Alpha), TickSeconds);

            Assert.That(refused.HitTarget, Is.True, "the beam still LANDS on a friend");
            Assert.That(refused.RefusedTarget, Is.True);
            Assert.That(refused.TargetEnergyDrained, Is.Zero);
            Assert.That(BitConverter.SingleToInt32Bits(victimPool.Value),
                Is.EqualTo(BitConverter.SingleToInt32Bits(100f)),
                "a friendly pool must not lose a single unit to an ELF");
        }

        // ------------------------------------------------------------------ 2. the laser

        /// <summary>
        /// THE FACT TEST, and it exists to be RETIRED. It pins the reason
        /// <c>weapon.targetinglaser</c>'s §C14 row classifies laser designation as
        /// offline/listen-host only at launch: the painted point is written by
        /// <c>WeaponController.StepWeaponsAndActions</c> and by nothing else in the
        /// repository, and only the server runs that step (only the server registers
        /// <c>AvatarGameplaySystem</c>). Its only consumer, <c>SpotSystem</c>, polls
        /// <c>WeaponController.BeamPainting</c> from a client-side harness component that
        /// <c>DedicatedServerSceneStripper</c> deletes from the server build — so producer
        /// and consumer sit on opposite sides of the wire and a networked client's spot
        /// count is structurally zero.
        ///
        /// <para><b>WHEN THE REPLICATED SPOT POINT ATOM LANDS, THIS TEST MUST BE CONSCIOUSLY
        /// RETIRED AND REPLACED</b> — not adjusted. Its first half asserts the ABSENCE of a
        /// designation on an unstepped controller, which is exactly the state a client is
        /// permanently in today and exactly the state the atom exists to end. A test that
        /// still passes after the fix would mean the fix did not reach the consumer.</para>
        /// </summary>
        [Test]
        public void LaserDesignationIsProducedOnlyByTheAuthoritativeWeaponStep()
        {
            EnergyPool energy = MakeShooter();

            // Solid geometry to designate. Terrain is inside SolidMask, which is what the
            // laser's TryResolveSolidHit raycasts against — a 4 m box centred 25 m out, so
            // the near face is at 23 m and well inside the 300 m range.
            _wall = new GameObject("beam-repeat-wall") { layer = TerrainLayer };
            _wall.transform.position = Origin + new Vector3(0f, 0f, 25f);
            _wall.AddComponent<BoxCollider>().size = new Vector3(4f, 4f, 4f);
            Physics.SyncTransforms();

            var weapons = _shooter.AddComponent<WeaponController>();
            weapons.Initialize(_shooter, Team.Alpha, null, energy, null);
            weapons.SetLoadout(new List<WeaponDefinition> { _laser });

            var avatar = _shooter.AddComponent<PlayerAvatar>();
            avatar.team = Team.Alpha;
            avatar.weapons = weapons;
            RegistryOf<PlayerAvatar>.Register(avatar);

            _spotHost = new GameObject("beam-repeat-spot-system");
            _spots = _spotHost.AddComponent<SpotSystem>();
            _spots.lingerSeconds = 12f;

            // A NETWORKED CLIENT'S WHOLE WORLD. FireHeld is replicated — bit 0 of
            // WeaponControllerState, restored onto every client-side avatar by
            // BaselineApplySystem — but the authoritative step that would derive a
            // designation from it never runs there.
            weapons.SetFireHeld(true);

            Assert.That(weapons.BeamPainting, Is.False,
                "a held trigger alone is not a designation");
            _spots.Tick(TickSeconds);
            Assert.That(RegistryOf<SpotMarker>.Items.Count, Is.Zero,
                "SpotSystem polls BeamPainting, so a peer that never steps the weapon " +
                "never produces a spot — which is every client of a dedicated server");

            // THE SERVER'S WORLD: the same controller, one authoritative tick later.
            weapons.StepWeaponsAndActions(Time(1));

            Assert.That(weapons.BeamPainting, Is.True);
            Assert.That(
                Vector3.Distance(weapons.BeamPaintPoint, Origin + new Vector3(0f, 0f, 23f)),
                Is.LessThan(0.05f),
                "the designated point is the solid hit, not the full-range end point");
            _spots.Tick(TickSeconds);
            Assert.That(RegistryOf<SpotMarker>.Items.Count, Is.EqualTo(1));
            Assert.That(RegistryOf<SpotMarker>.Items[0].team, Is.EqualTo(Team.Alpha));
        }

        /// <summary>
        /// The beam CUE is weapon-agnostic, so both repeats inherit the exemplar's decision
        /// with no new code: <c>WeaponController.Awake</c> adds
        /// <see cref="ReplicatedBeamCue"/> unconditionally, and
        /// <c>ReplicatedBeamCue.Evaluate</c> branches on the beam's PRESENCE and four bools
        /// (three before v13), never on <c>BeamMode</c>. Asserted for both new weapons so the
        /// §C14 answer-08 claim cannot rot into an assumption.
        ///
        /// <para>What this does NOT prove: TargetingLaser.asset authors no <c>fireSound</c>
        /// where RepairTool and Elf both do — so a remotely-held targeting laser has always
        /// been silent, and since v13 is silent-but-visible rather than silent-and-lineless.
        /// That is an unassigned content field, deliberately left to the asset rather than
        /// pinned here.</para>
        /// </summary>
        [Test]
        public void TheBeamCueIsWeaponAgnosticAcrossBothRepeats()
        {
            foreach (BeamWeaponDef beam in new[] { _elf, _laser })
            {
                // PIN MOVED AT v13. This block used to assert LineVisible == false for the remote
                // case with the reason "aim pitch is not on the wire, so a remote beam line would
                // lie". PitchUnits IS on the wire since v13, so the weapon-agnostic claim is now
                // that BOTH repeats follow the exemplar's two-branch rule — audio-only without
                // replicated pitch, audio AND line with it.
                BeamCueState blind = ReplicatedBeamCue.Evaluate(
                    beam, fireHeld: true, aimIsLocallyAuthored: false, steppedLocally: false,
                    aimIsReplicated: false);
                Assert.That(blind.AudioLooping, Is.True);
                Assert.That(blind.LineVisible, Is.False,
                    "without replicated pitch the direction is unknown and a line would lie");
                Assert.That(blind.Reason, Is.EqualTo(BeamCueReason.RemoteNoDirection));

                BeamCueState remote = ReplicatedBeamCue.Evaluate(
                    beam, fireHeld: true, aimIsLocallyAuthored: false, steppedLocally: false,
                    aimIsReplicated: true);
                Assert.That(remote.AudioLooping, Is.True);
                Assert.That(remote.LineVisible, Is.True,
                    "v13 replicates the aim pitch, so the remote line is the wielder's real one");
                Assert.That(remote.Reason, Is.EqualTo(BeamCueReason.RemoteReplicatedAim));

                BeamCueState owner = ReplicatedBeamCue.Evaluate(
                    beam, fireHeld: true, aimIsLocallyAuthored: true, steppedLocally: false);
                Assert.That(owner.LineVisible, Is.True);
                Assert.That(owner.Reason, Is.EqualTo(BeamCueReason.LocalAim));

                BeamCueState stepped = ReplicatedBeamCue.Evaluate(
                    beam, fireHeld: true, aimIsLocallyAuthored: true, steppedLocally: true);
                Assert.That(stepped.LineVisible, Is.False);
                Assert.That(stepped.AudioLooping, Is.True);
                Assert.That(stepped.Reason, Is.EqualTo(BeamCueReason.SteppedLocally));

                Assert.That(
                    ReplicatedBeamCue.Evaluate(beam, false, true, false).Active, Is.False);
            }
        }
    }
}
