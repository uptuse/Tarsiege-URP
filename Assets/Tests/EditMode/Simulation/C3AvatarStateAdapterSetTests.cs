using System;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class C3AvatarStateAdapterSetTests
    {
        GameObject _avatar;

        [SetUp]
        public void SetUp()
        {
            _avatar = new GameObject("C3AvatarStateAdapterSetTests");
            _avatar.AddComponent<CharacterController>();
            _avatar.AddComponent<GroundProbe>();
            _avatar.AddComponent<EnergyPool>();
            _avatar.AddComponent<Health>();
            _avatar.AddComponent<AmmoInventory>();
            _avatar.AddComponent<WeaponController>();
            _avatar.AddComponent<PackController>();
            _avatar.AddComponent<PlayerMotor>();
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_avatar);
        }

        [Test]
        public void AggregateSealsAllSevenAdaptersInStableIdOrder()
        {
            AvatarStateAdapterSet set =
                AvatarStateAdapterSet.Build(_avatar);

            Assert.That(set.Registry.IsSealed, Is.True);
            Assert.That(
                set.Registry.Count,
                Is.EqualTo(AvatarStateAdapterSet.ExpectedAdapterCount));
            Assert.That(set.Adapters.Count, Is.EqualTo(7));
            for (int i = 0; i < set.Adapters.Count; i++)
                Assert.That(
                    set.Adapters[i].ComponentType.Value,
                    Is.EqualTo((uint)(i + 1)));
            Assert.That(set.LayoutFingerprint, Is.Not.Zero);
        }

        [Test]
        public void CaptureMutateRestoreReturnsTheExactAggregateHash()
        {
            AvatarStateAdapterSet set =
                AvatarStateAdapterSet.Build(_avatar);
            ulong before = set.Registry.ExactStateHash();
            byte[][] captured = set.Registry.CaptureAll();

            _avatar.GetComponent<EnergyPool>().SetFull();
            _avatar.GetComponent<Health>().SetHealth(25f);
            _avatar.GetComponent<AmmoInventory>().AddGrenades(3);
            _avatar.GetComponent<WeaponController>().SetFireHeld(true);
            _avatar.GetComponent<PackController>().Equip(
                Resources.Load<PackDefinition>(
                    TarsiegePaths.PackDir + "RepairPack"));

            Assert.That(
                set.Registry.ExactStateHash(),
                Is.Not.EqualTo(before));

            set.Registry.RestoreAll(captured);

            Assert.That(
                set.Registry.ExactStateHash(),
                Is.EqualTo(before));
            Assert.That(set.Registry.ValidateAll().IsValid, Is.True);
        }

        [Test]
        public void LayoutMismatchFailsBeforeComponentRestore()
        {
            AvatarStateAdapterSet set =
                AvatarStateAdapterSet.Build(_avatar);

            InvalidOperationException error =
                Assert.Throws<InvalidOperationException>(
                    () => set.RequireCompatibleLayout(
                        set.LayoutFingerprint ^ 1UL));
            StringAssert.Contains("layout mismatch", error.Message);
            StringAssert.Contains("PlayerMotor#1", error.Message);
            StringAssert.Contains("PackController#7", error.Message);
        }

        [Test]
        public void GroundProbeOwnsAHeaderOnlySchemaSlot()
        {
            var adapter = new GroundProbeStateAdapter(
                _avatar.GetComponent<GroundProbe>());
            byte[] bytes = adapter.Capture();

            Assert.That(bytes.Length, Is.EqualTo(SimStateBytes.HeaderSize));
            Assert.DoesNotThrow(() => adapter.Restore(bytes));

            bytes[0]++;
            Assert.Throws<SimStateSchemaException>(
                () => adapter.Restore(bytes));
        }
    }
}
