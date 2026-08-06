using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    public sealed class C3AvatarAggregateReplayPlayModeTests
    {
        const float HostDt = 1f / SimulationProtocol.AuthoritativeTickRate;
        const float SubstepDt =
            HostDt / SimulationProtocol.MovementSubsteps;

        GameObject _avatar;
        WeaponDefinition _weapon;

        sealed class EmptyWorldQuery : ISimWorldQuery
        {
            public SimQueryResult Raycast(
                in SimRaycastQuery query,
                SimQueryHit[] results) =>
                new SimQueryResult(0, false);

            public SimQueryResult SphereCast(
                in SimSphereCastQuery query,
                SimQueryHit[] results) =>
                new SimQueryResult(0, false);

            public SimQueryResult OverlapSphere(
                in SimOverlapSphereQuery query,
                SimQueryHit[] results) =>
                new SimQueryResult(0, false);
        }

        readonly struct DirectSample
        {
            public readonly ulong AggregateHash;
            public readonly ulong DiagnosticDigest;
            public readonly byte[][] ComponentBytes;
            public readonly Vector3 Position;
            public readonly Vector3 Velocity;
            public readonly Vector3 Acceleration;
            public readonly long SimulationTick;
            public readonly float Energy;
            public readonly float Health;
            public readonly int Grenades;
            public readonly int Mines;
            public readonly int WeaponSlot;
            public readonly bool PackActive;
            public readonly bool Grounded;
            public readonly bool Attached;
            public readonly bool Skiing;
            public readonly bool Jetting;
            public readonly bool Diving;

            public DirectSample(
                ComposedStateAdapterRegistry registry,
                PlayerMotor motor,
                GroundProbe probe,
                EnergyPool energy,
                Health health,
                AmmoInventory ammo,
                WeaponController weapons,
                PackController packs)
            {
                AggregateHash = registry.ExactStateHash();
                DiagnosticDigest = registry.DiagnosticStateDigest();
                ComponentBytes = registry.CaptureAll();
                Position = motor.SimulationPosition;
                Velocity = motor.Velocity;
                Acceleration = motor.Acceleration;
                SimulationTick = motor.SimulationTickCount;
                Energy = energy.Value;
                Health = health.Current;
                Grenades = ammo.Grenades;
                Mines = ammo.Mines;
                WeaponSlot = weapons.CurrentSlot;
                PackActive = packs.IsActive;
                Grounded = probe.Grounded;
                Attached = motor.Attached;
                Skiing = motor.Skiing;
                Jetting = motor.Jetting;
                Diving = motor.Diving;
            }
        }

        [TearDown]
        public void TearDown()
        {
            if (_avatar != null)
                UnityEngine.Object.DestroyImmediate(_avatar);
            if (_weapon != null)
                UnityEngine.Object.DestroyImmediate(_weapon);
            _avatar = null;
            _weapon = null;
        }

        [UnityTest]
        public IEnumerator RestoreThenReplayMatchesAggregateAndIndependentChannels()
        {
            CharacterController controller;
            GroundProbe probe;
            EnergyPool energy;
            Health health;
            AmmoInventory ammo;
            WeaponController weapons;
            PackController packs;
            PlayerMotor motor;
            BuildAvatar(
                out controller,
                out probe,
                out energy,
                out health,
                out ammo,
                out weapons,
                out packs,
                out motor);

            yield return null;

            ArmorDefinition armor =
                Resources.Load<ArmorDefinition>(
                    TarsiegePaths.ArmorDir + "Light");
            PackDefinition repair =
                Resources.Load<PackDefinition>(
                    TarsiegePaths.PackDir + "RepairPack");
            Assert.That(armor, Is.Not.Null);
            Assert.That(repair, Is.Not.Null);

            motor.ApplyArmor(armor);
            motor.DrivenExternally = true;
            motor.ExternalInput = true;
            motor.SetVelocity(new Vector3(2.5f, 1.25f, 8f));
            probe.BindWorldQuery(new EmptyWorldQuery());

            energy.SetFull();
            health.ApplyDamage(new DamageInfo
            {
                amount = 35f,
                type = DamageType.Energy,
                sourceTeam = Team.Beta
            });
            ammo.SetCarriedCounts(3, 2);

            _weapon = ScriptableObject.CreateInstance<WeaponDefinition>();
            _weapon.weaponId = "Blaster";
            _weapon.fireInterval = 0.2f;
            _weapon.ammoType = string.Empty;
            weapons.SetLoadout(
                new List<WeaponDefinition> { _weapon });

            packs.Equip(repair);
            packs.ToggleActive();
            Assert.That(packs.IsActive, Is.True);

            AvatarStateAdapterSet adapters =
                AvatarStateAdapterSet.Build(_avatar);
            ComposedStateAdapterRegistry registry = adapters.Registry;

            for (ulong tick = 1; tick <= 8; tick++)
                Step(tick, motor, energy, health, ammo, weapons, packs);

            byte[][] captured = registry.CaptureAll();
            ulong captureHash = registry.ExactStateHash();
            DirectSample captureDirect = Sample(
                registry, motor, probe, energy, health, ammo, weapons, packs);

            const ulong FirstReplayTick = 9;
            const ulong LastReplayTick = 48;
            var baseline = new List<DirectSample>();
            for (ulong tick = FirstReplayTick; tick <= LastReplayTick; tick++)
            {
                Step(tick, motor, energy, health, ammo, weapons, packs);
                baseline.Add(Sample(
                    registry, motor, probe, energy, health, ammo, weapons, packs));
            }

            PoisonBeforeRestore(motor, energy, health, ammo, weapons, packs);

            Assert.That(
                registry.ExactStateHash(),
                Is.Not.EqualTo(captureHash),
                "the replay segment did not mutate aggregate state");

            registry.RestoreAll(captured);
            Assert.That(registry.ExactStateHash(), Is.EqualTo(captureHash));
            AssertDirectEqual(
                captureDirect,
                Sample(registry, motor, probe, energy, health, ammo, weapons, packs),
                "capture boundary");

            for (ulong tick = FirstReplayTick; tick <= LastReplayTick; tick++)
            {
                Step(tick, motor, energy, health, ammo, weapons, packs);
                DirectSample replayed = Sample(
                    registry, motor, probe, energy, health, ammo, weapons, packs);
                AssertDirectEqual(
                    baseline[(int)(tick - FirstReplayTick)],
                    replayed,
                    "tick " + tick);
            }
        }

        void BuildAvatar(
            out CharacterController controller,
            out GroundProbe probe,
            out EnergyPool energy,
            out Health health,
            out AmmoInventory ammo,
            out WeaponController weapons,
            out PackController packs,
            out PlayerMotor motor)
        {
            _avatar = new GameObject("C3AggregateReplayAvatar");
            controller = _avatar.AddComponent<CharacterController>();
            probe = _avatar.AddComponent<GroundProbe>();
            energy = _avatar.AddComponent<EnergyPool>();
            health = _avatar.AddComponent<Health>();
            ammo = _avatar.AddComponent<AmmoInventory>();
            weapons = _avatar.AddComponent<WeaponController>();
            packs = _avatar.AddComponent<PackController>();
            motor = _avatar.AddComponent<PlayerMotor>();
        }

        static void Step(
            ulong tick,
            PlayerMotor motor,
            EnergyPool energy,
            Health health,
            AmmoInventory ammo,
            WeaponController weapons,
            PackController packs)
        {
            int phase = (int)(tick % 6);
            motor.moveInput = phase < 3
                ? new Vector2(0.35f, 0.8f)
                : new Vector2(-0.2f, 0.65f);
            motor.spaceHeld = false;
            motor.skiHeld = false;

            motor.BeginExternalTick();
            for (int substep = 0;
                 substep < SimulationProtocol.MovementSubsteps;
                 substep++)
                motor.Tick(SubstepDt);
            motor.EndExternalTick();

            if (tick == 11) ammo.TryUseGrenade();
            if (tick == 17) ammo.AddMines(1);
            if (tick == 23)
                health.Repair(0.75f);

            bool fireHeld = tick == 10 || tick == 24 || tick == 38;
            weapons.SetFireHeld(fireHeld);

            var time = new SimTime(
                new SimTick(tick),
                SimulationProtocol.AuthoritativeTickRate,
                SimulationProtocol.MovementSubsteps);
            energy.Step(time.Tick, HostDt);
            packs.StepPack(time);
            weapons.StepWeaponsAndActions(time);
        }

        static DirectSample Sample(
            ComposedStateAdapterRegistry registry,
            PlayerMotor motor,
            GroundProbe probe,
            EnergyPool energy,
            Health health,
            AmmoInventory ammo,
            WeaponController weapons,
            PackController packs) =>
            new DirectSample(
                registry,
                motor,
                probe,
                energy,
                health,
                ammo,
                weapons,
                packs);

static void AssertDirectEqual(
            in DirectSample expected,
            in DirectSample actual,
            string label)
        {
            // Component 1 is PlayerMotor/PhysX. Same-process restore is exact at the capture
            // boundary, but replay through CharacterController.Move is only bounded (§C10).
            // Components 2-7 are pure/header state and must remain byte-exact.
            for (int i = 1; i < expected.ComponentBytes.Length; i++)
                Assert.That(
                    actual.ComponentBytes[i],
                    Is.EqualTo(expected.ComponentBytes[i]),
                    label + " component " + (i + 1) + " bytes");

            Assert.That(
                Vector3.Distance(actual.Position, expected.Position),
                Is.LessThanOrEqualTo(0.02f),
                label + " position residual");
            Assert.That(
                Vector3.Distance(actual.Velocity, expected.Velocity),
                Is.LessThanOrEqualTo(0.02f),
                label + " velocity residual");
            Assert.That(
                Vector3.Distance(actual.Acceleration, expected.Acceleration),
                Is.LessThanOrEqualTo(0.05f),
                label + " acceleration residual");
            Assert.That(actual.DiagnosticDigest, Is.EqualTo(expected.DiagnosticDigest),
                label + " diagnostic digest");
            Assert.That(actual.SimulationTick, Is.EqualTo(expected.SimulationTick),
                label + " simulation tick");
            Assert.That(actual.Energy, Is.EqualTo(expected.Energy),
                label + " energy");
            Assert.That(actual.Health, Is.EqualTo(expected.Health),
                label + " health");
            Assert.That(actual.Grenades, Is.EqualTo(expected.Grenades),
                label + " grenades");
            Assert.That(actual.Mines, Is.EqualTo(expected.Mines),
                label + " mines");
            Assert.That(actual.WeaponSlot, Is.EqualTo(expected.WeaponSlot),
                label + " weapon slot");
            Assert.That(actual.PackActive, Is.EqualTo(expected.PackActive),
                label + " pack active");
            Assert.That(actual.Grounded, Is.EqualTo(expected.Grounded),
                label + " grounded");
            Assert.That(actual.Attached, Is.EqualTo(expected.Attached),
                label + " attached");
            Assert.That(actual.Skiing, Is.EqualTo(expected.Skiing),
                label + " skiing");
            Assert.That(actual.Jetting, Is.EqualTo(expected.Jetting),
                label + " jetting");
            Assert.That(actual.Diving, Is.EqualTo(expected.Diving),
                label + " diving");
        }
    

static void PoisonBeforeRestore(
            PlayerMotor motor,
            EnergyPool energy,
            Health health,
            AmmoInventory ammo,
            WeaponController weapons,
            PackController packs)
        {
            motor.Teleport(
                new Vector3(50f, 60f, 70f),
                new Vector3(-9f, -8f, -7f));
            energy.ForceDrain(17f);
            health.SetHealth(1f);
            ammo.SetCarriedCounts(97, 89);
            weapons.SetFireHeld(true);
            if (packs.IsActive) packs.ToggleActive();
        }
}
}
