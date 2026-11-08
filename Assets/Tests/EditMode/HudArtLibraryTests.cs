using System;
using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class HudArtLibraryTests
    {
        [Test]
        public void EveryConfiguredRole_HasRuntimeTexture()
        {
            foreach (HudArtRole role in Enum.GetValues(typeof(HudArtRole)))
            {
                if (role == HudArtRole.None) continue;

                Assert.IsTrue(HudArtLibrary.TryGet(role, out Texture2D texture),
                    $"HUD art role {role} must resolve from Resources/UI/HUD2026.");
                Assert.NotNull(texture);
                Assert.Greater(texture.width, 0);
                Assert.Greater(texture.height, 0);
            }
        }

        [TestCase("default", false, HudArtRole.ReticleDefault)]
        [TestCase("disc", false, HudArtRole.ReticleProjectile)]
        [TestCase("chain", false, HudArtRole.ReticleChaingun)]
        [TestCase("sniper", false, HudArtRole.ReticleSniper)]
        [TestCase("missile", false, HudArtRole.ReticleMissile)]
        [TestCase("missile", true, HudArtRole.ReticleMissileLocked)]
        [TestCase("beam", false, HudArtRole.ReticleBeam)]
        public void ReticleRole_MapsWeaponFamily(string id, bool locked, HudArtRole expected)
        {
            Assert.AreEqual(expected, HudArtLibrary.ReticleRole(id, locked));
        }
    }
}
