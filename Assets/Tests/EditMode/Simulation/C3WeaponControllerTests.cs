using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class C3WeaponControllerTests
    {
        GameObject _owner;
        WeaponController _weapons;
        AmmoInventory _ammo;
        PackController _packs;
        TargetableEntity _targetable;
        readonly List<WeaponDefinition> _definitions =
            new List<WeaponDefinition>();

        [SetUp]
        public void SetUp()
        {
            _owner = new GameObject("C3WeaponControllerTests");
            _ammo = _owner.AddComponent<AmmoInventory>();
            _owner.AddComponent<EnergyPool>();
            _owner.AddComponent<Health>();
            _targetable = _owner.AddComponent<TargetableEntity>();
            _packs = _owner.AddComponent<PackController>();
            _weapons = _owner.AddComponent<WeaponController>();
            _weapons.Initialize(_owner, Team.Alpha, null, null, _ammo);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _definitions.Count; i++)
                UnityEngine.Object.DestroyImmediate(_definitions[i]);
            _definitions.Clear();
            UnityEngine.Object.DestroyImmediate(_owner);
        }

        [Test]
        public void AdapterRoundTripRestoresExactStateWithoutNotification()
        {
            WeaponDefinition blaster = Definition("Blaster", 0.2f);
            _weapons.SetLoadout(new List<WeaponDefinition> { blaster });
            _weapons.SetFireHeld(true);

            var adapter = new WeaponControllerStateAdapter(_weapons);
            byte[] captured = adapter.Capture();
            ulong before = Exact(adapter);

            _weapons.StepWeaponsAndActions(Time(1));
            Assert.That(Exact(adapter), Is.Not.EqualTo(before));

            adapter.Restore(captured);
            Assert.That(Exact(adapter), Is.EqualTo(before));
        }

        [Test]
        public void RestoreRejectsAChangedLoadout()
        {
            WeaponDefinition blaster = Definition("Blaster", 0.2f);
            WeaponDefinition plasma = Definition("Plasma", 0.2f);
            _weapons.SetLoadout(new List<WeaponDefinition> { blaster });
            byte[] captured = new WeaponControllerStateAdapter(_weapons).Capture();

            _weapons.SetLoadout(new List<WeaponDefinition> { plasma });

            InvalidOperationException error = Assert.Throws<InvalidOperationException>(
                () => new WeaponControllerStateAdapter(_weapons).Restore(captured));
            StringAssert.Contains("Weapon loadout changed", error.Message);
        }

        [Test]
        public void SemiAutomaticEdgeIsConsumedOnceAndCooldownIsTickExact()
        {
            WeaponDefinition blaster = Definition("Blaster", 0.2f);
            _weapons.SetLoadout(new List<WeaponDefinition> { blaster });

            int fired = 0;
            _weapons.Fired += _ => fired++;

            _weapons.SetFireHeld(true);
            _weapons.StepWeaponsAndActions(Time(1));
            Assert.That(fired, Is.EqualTo(1));

            _weapons.StepWeaponsAndActions(Time(2));
            Assert.That(fired, Is.EqualTo(1), "held semi-auto trigger repeated");

            _weapons.SetFireHeld(false);
            _weapons.SetFireHeld(true);
            _weapons.StepWeaponsAndActions(Time(12));
            Assert.That(fired, Is.EqualTo(1), "cooldown ended one tick early");

            _weapons.StepWeaponsAndActions(Time(13));
            Assert.That(fired, Is.EqualTo(2));
        }

[Test]
        public void TickUsesStableAmmoIdBoundBeforeAuthoredNamesCanChange()
        {
            WeaponDefinition weapon = Definition("Spinfusor", 0.2f);
            weapon.ammoType = "disc";
            weapon.maxAmmo = 2;
            weapon.ammoPerShot = 1;
            _weapons.SetLoadout(new List<WeaponDefinition> { weapon });
            _ammo.Add(AmmoTypeIds.Disc, 2);

            // Authored names are a binding-time migration bridge. Changing them after binding must
            // neither redirect ammo nor reach the tick or capture paths.
            weapon.ammoType = "unknown-after-bind";
            weapon.weaponId = "unknown-after-bind";

            int fired = 0;
            _weapons.Fired += _ => fired++;
            _weapons.SetFireHeld(true);
            _weapons.StepWeaponsAndActions(Time(1));

            Assert.That(fired, Is.EqualTo(1));
            Assert.That(_ammo.GetAmmo(AmmoTypeIds.Disc), Is.EqualTo(1));
            Assert.DoesNotThrow(() => _weapons.CaptureSimulationState());
        }

[Test]
        public void UnknownAmmoTokenFailsBeforeReplacingTheBoundLoadout()
        {
            WeaponDefinition current = Definition("Blaster", 0.2f);
            _weapons.SetLoadout(new List<WeaponDefinition> { current });

            WeaponDefinition invalid = Definition("Plasma", 0.2f);
            invalid.ammoType = "not-registered";

            InvalidOperationException error = Assert.Throws<InvalidOperationException>(
                () => _weapons.SetLoadout(
                    new List<WeaponDefinition> { invalid }));

            StringAssert.Contains("unknown ammo token", error.Message);
            Assert.That(_weapons.Current, Is.SameAs(current));
            Assert.That(_weapons.Slots.Count, Is.EqualTo(1));
        }



        [Test]
        public void SuccessfulTickFireCommitsAuthoritativeCloakBreak()
        {
            PackDefinition cloak = Resources.Load<PackDefinition>(
                TarsiegePaths.PackDir + "CloakPack");
            Assert.That(cloak, Is.Not.Null);
            _packs.Equip(cloak);
            _packs.ToggleActive();
            Assert.That(_targetable.IsCloaked, Is.True);

            WeaponDefinition blaster = Definition("Blaster", 0.2f);
            _weapons.SetLoadout(new List<WeaponDefinition> { blaster });
            _weapons.SetFireHeld(true);
            _weapons.StepWeaponsAndActions(Time(10));

            Assert.That(_targetable.IsCloaked, Is.False);
            Assert.That(_targetable.FiredRecently, Is.True);
            Assert.That(
                _packs.CaptureSimulationState().CloakBreakUntilTick,
                Is.EqualTo(130UL));
        }


        [Test]
        public void WeaponTypeTableIsStableAndRejectsUnknownNames()
        {
            WeaponTypeIds.ValidateTable();
            Assert.That(
                WeaponTypeIds.TryFromLegacyWeaponId(
                    "Spinfusor", out StableContentId id),
                Is.True);
            Assert.That(id.Value, Is.GreaterThan(0u));
            Assert.That(
                WeaponTypeIds.TryFromLegacyWeaponId("not-a-weapon", out _),
                Is.False);
        }

        WeaponDefinition Definition(string id, float interval)
        {
            var definition = ScriptableObject.CreateInstance<WeaponDefinition>();
            definition.weaponId = id;
            definition.fireInterval = interval;
            definition.ammoType = string.Empty;
            _definitions.Add(definition);
            return definition;
        }

        static SimTime Time(ulong tick) =>
            new SimTime(
                new SimTick(tick),
                SimulationProtocol.AuthoritativeTickRate,
                SimulationProtocol.MovementSubsteps);

        static ulong Exact(IComponentStateAdapter adapter)
        {
            var builder = new StateHashBuilder();
            adapter.AppendExactState(ref builder);
            return builder.Value;
        }
    }
}
