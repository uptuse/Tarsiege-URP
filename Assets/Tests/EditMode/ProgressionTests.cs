using System.IO;
using NUnit.Framework;
using Tarsiege;
using UnityEngine;

namespace Tarsiege.Tests
{
    public class ProgressionTests
    {
        string _path;

        [SetUp]
        public void SetUp()
        {
            _path = Path.Combine(Path.GetTempPath(),
                "tarsiege_profile_test_" + System.Guid.NewGuid().ToString("N") + ".json");
            ProfileStore.OverridePath = _path;
            ProfileStore.ResetCache();
        }

        [TearDown]
        public void TearDown()
        {
            ProfileStore.OverridePath = null;
            ProfileStore.ResetCache();
            if (File.Exists(_path)) File.Delete(_path);
        }

        [Test]
        public void LevelMath_MatchesQuadraticThresholds()
        {
            // Level(xp) = floor(sqrt(xp/100)) + 1; threshold for level n = 100·(n−1)².
            Assert.AreEqual(1, Progression.Level(0));
            Assert.AreEqual(1, Progression.Level(99));
            Assert.AreEqual(2, Progression.Level(100));
            Assert.AreEqual(2, Progression.Level(399));
            Assert.AreEqual(3, Progression.Level(400));
            Assert.AreEqual(3, Progression.Level(899));
            Assert.AreEqual(4, Progression.Level(900));
            Assert.AreEqual(6, Progression.Level(2500));

            Assert.AreEqual(0, Progression.XpForLevel(1));
            Assert.AreEqual(100, Progression.XpForLevel(2));
            Assert.AreEqual(400, Progression.XpForLevel(3));
            Assert.AreEqual(2500, Progression.XpForLevel(6));

            // Round-trip consistency across the whole tested band.
            for (int level = 1; level <= 10; level++)
            {
                int xp = Progression.XpForLevel(level);
                Assert.AreEqual(level, Progression.Level(xp), "at threshold of L" + level);
                if (xp > 0)
                    Assert.AreEqual(level - 1, Progression.Level(xp - 1), "below L" + level);
            }
        }

        [Test]
        public void Unlocks_GateByLevel()
        {
            Assert.IsFalse(Progression.IsUnlocked(UnlockId.SkiTrailCyan, 1));
            Assert.IsTrue(Progression.IsUnlocked(UnlockId.SkiTrailCyan, 2));
            Assert.IsFalse(Progression.IsUnlocked(UnlockId.ArmorTints, 2));
            Assert.IsTrue(Progression.IsUnlocked(UnlockId.ArmorTints, 3));
            Assert.IsTrue(Progression.IsUnlocked(UnlockId.ExtraPresetSlot, 4));
            Assert.IsTrue(Progression.IsUnlocked(UnlockId.SkiTrailGold, 5));
            Assert.IsFalse(Progression.IsUnlocked(UnlockId.DroneSkins, 5));
            Assert.IsTrue(Progression.IsUnlocked(UnlockId.DroneSkins, 6));
        }

        [Test]
        public void ProfileStore_RoundTripsThroughJson()
        {
            var profile = new PlayerProfile
            {
                xp = 1234,
                bestCourseTime = 42.5f,
                trailColorIndex = 1,
                armorTintIndex = 2,
                droneSkinIndex = 1
            };
            profile.extraPresets.Add(new Loadout());
            ProfileStore.Save(profile);

            ProfileStore.ResetCache();
            var loaded = ProfileStore.Current;
            Assert.AreEqual(1234, loaded.xp);
            Assert.AreEqual(42.5f, loaded.bestCourseTime, 1e-4f);
            Assert.AreEqual(1, loaded.trailColorIndex);
            Assert.AreEqual(2, loaded.armorTintIndex);
            Assert.AreEqual(1, loaded.droneSkinIndex);
            Assert.AreEqual(1, loaded.extraPresets.Count);
        }

        [Test]
        public void ProfileStore_CorruptFile_ReturnsDefaults()
        {
            File.WriteAllText(_path, "{not json at all");
            ProfileStore.ResetCache();
            var loaded = ProfileStore.Current;
            Assert.IsNotNull(loaded);
            Assert.AreEqual(0, loaded.xp);
            Assert.IsNotNull(loaded.extraPresets);
        }

        [Test]
        public void ProfileStore_MissingFile_ReturnsDefaults()
        {
            var loaded = ProfileStore.Current;
            Assert.IsNotNull(loaded);
            Assert.AreEqual(0, loaded.xp);
            Assert.AreEqual(1, Progression.Level(loaded.xp));
        }
    }
}
