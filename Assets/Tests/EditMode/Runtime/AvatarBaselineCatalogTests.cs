using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests
{
    public sealed class AvatarBaselineCatalogTests
    {
        [Test]
        public void CanonicalArmourAndOrderedWeaponsResolveWithoutMutation()
        {
            uint[] weapons = { 4015U, 4002U, 4013U };
            ulong fingerprint =
                WeaponControllerState.ComputeLoadoutFingerprint(weapons);
            var current = new Loadout
            {
                armor = "Light",
                pack = "ShieldPack",
                grenades = 7,
                mines = 2,
                spinfusorChassis = 7,
                spinfusorColorway = 9
            };

            Assert.That(AvatarBaselineCatalog.TryBuildLoadout(
                1003U,
                weapons,
                current,
                fingerprint,
                out Loadout resolved,
                out string rejection), Is.True, rejection);
            Assert.That(resolved.armor, Is.EqualTo("Medium"));
            Assert.That(resolved.weapons,
                Is.EqualTo(new[] { "Spinfusor", "Chaingun", "RepairTool" }));
            Assert.That(resolved.pack, Is.EqualTo("ShieldPack"));
            Assert.That(resolved.grenades, Is.EqualTo(7));
            Assert.That(resolved.spinfusorChassis, Is.EqualTo(7));
            Assert.That(resolved.spinfusorColorway, Is.EqualTo(9));
            Assert.That(current.armor, Is.EqualTo("Light"));
        }

        [Test]
        public void UnknownContentAndFingerprintMismatchFailBeforeLoadoutPublication()
        {
            uint[] weapons = { 4015U };
            Assert.That(AvatarBaselineCatalog.TryBuildLoadout(
                9999U, weapons, new Loadout(), 1UL,
                out Loadout missingArmour, out string armourCode), Is.False);
            Assert.That(missingArmour, Is.Null);
            Assert.That(armourCode, Is.EqualTo("baseline.armour_content"));

            Assert.That(AvatarBaselineCatalog.TryBuildLoadout(
                1003U, weapons, new Loadout(), 1UL,
                out Loadout mismatch, out string mismatchCode), Is.False);
            Assert.That(mismatch, Is.Null);
            Assert.That(mismatchCode, Is.EqualTo("baseline.loadout_fingerprint"));
        }
    }
}
