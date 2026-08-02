using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class C3AmmoInventoryTests
    {
        GameObject _owner;

        [TearDown]
        public void TearDown()
        {
            if (_owner != null) Object.DestroyImmediate(_owner);
        }

        [Test]
        public void LegacyBridgePreservesCurrentAmmoSemantics()
        {
            AmmoInventory inventory = Create();
            inventory.RegisterCap("disc", 15);
            inventory.Add("disc", 12);
            Assert.That(inventory.GetAmmo("disc"), Is.EqualTo(12));
            Assert.That(inventory.GetCap("disc"), Is.EqualTo(15));
            Assert.That(inventory.TryConsume("disc", 4), Is.True);
            Assert.That(inventory.GetAmmo("disc"), Is.EqualTo(8));
            Assert.That(inventory.TryConsume(string.Empty, 999), Is.True);
        }

        [Test]
        public void CaptureRestoreUsesFixedSlotsAndRaisesNoNotification()
        {
            AmmoInventory inventory = Create();
            inventory.RegisterCap(AmmoTypeIds.Disc, 15);
            inventory.RegisterCap(AmmoTypeIds.Missile, 4);
            inventory.Add(AmmoTypeIds.Disc, 9);
            inventory.Add(AmmoTypeIds.Missile, 3);
            inventory.SetCarriedCounts(2, 1);
            AmmoInventoryState captured = inventory.CaptureSimulationState();
            int notifications = 0;
            inventory.Changed += () => notifications++;

            inventory.TryConsume(AmmoTypeIds.Disc, 5);
            inventory.AddGrenades(4);
            int beforeRestore = notifications;
            inventory.RestoreSimulationState(captured);

            Assert.That(notifications, Is.EqualTo(beforeRestore));
            Assert.That(inventory.GetAmmo(AmmoTypeIds.Disc), Is.EqualTo(9));
            Assert.That(inventory.GetAmmo(AmmoTypeIds.Missile), Is.EqualTo(3));
            Assert.That(inventory.Grenades, Is.EqualTo(2));
            Assert.That(inventory.Mines, Is.EqualTo(1));
        }

        [Test]
        public void AdapterCaptureMutateRestoreReturnsExactHash()
        {
            AmmoInventory inventory = Create();
            inventory.RegisterCap(AmmoTypeIds.Bullet, 100);
            inventory.Add(AmmoTypeIds.Bullet, 72);
            inventory.SetCarriedCounts(3, 2);
            var adapter = new AmmoInventoryStateAdapter(inventory);
            byte[] captured = adapter.Capture();
            var before = new StateHashBuilder();
            adapter.AppendExactState(ref before);

            inventory.TryConsume(AmmoTypeIds.Bullet, 17);
            inventory.TryUseGrenade();
            adapter.Restore(captured);
            var after = new StateHashBuilder();
            adapter.AppendExactState(ref after);

            Assert.That(after.Value, Is.EqualTo(before.Value));
            Assert.That(adapter.Validate().IsValid, Is.True);
            Assert.That(adapter.ComponentType.Value, Is.EqualTo(6));
        }

        [Test]
        public void UnknownLegacyTokenCannotCreateProtocolState()
        {
            AmmoInventory inventory = Create();
            inventory.RegisterCap("DISC", 99);
            inventory.Add("DISC", 50);
            Assert.That(inventory.GetCap("DISC"), Is.Zero);
            Assert.That(inventory.GetAmmo("DISC"), Is.Zero);
            Assert.That(inventory.TryConsume("DISC", 1), Is.False);
            Assert.That(inventory.CaptureSimulationState().Validate().IsValid, Is.True);
        }

        AmmoInventory Create()
        {
            _owner = new GameObject("C3AmmoInventory");
            return _owner.AddComponent<AmmoInventory>();
        }
    }
}
