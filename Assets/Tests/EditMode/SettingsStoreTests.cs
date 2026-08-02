using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Round-trip and migration guards for the settings file.
    ///
    /// These matter more now than before: the settings screen just gained sections and a
    /// ScrollView specifically so it can grow, and every future field lands in the same
    /// JSON a player already has on disk. Uses the SettingsStore.OverridePath /
    /// ResetCache internals hook, which AssemblyInfo.cs exposes for exactly this.
    /// </summary>
    public sealed class SettingsStoreTests
    {
        string _path;

        [SetUp]
        public void SetUp()
        {
            _path = Path.Combine(Path.GetTempPath(), "tarsiege_settings_test.json");
            if (File.Exists(_path)) File.Delete(_path);
            SettingsStore.OverridePath = _path;
            SettingsStore.ResetCache();
        }

        [TearDown]
        public void TearDown()
        {
            SettingsStore.OverridePath = null;
            SettingsStore.ResetCache();
            if (File.Exists(_path)) File.Delete(_path);
        }

        [Test]
        public void SettingsStore_SaveThenLoad_RoundTripsEveryFieldExactly()
        {
            var data = new SettingsData
            {
                fov = 92f,
                mouseSensitivity = 0.21f,
                masterVolume = 0.4f,
                sfxVolume = 0.6f,
                musicVolume = 0.15f,
                todSpeed = 3.5f,
                thirdPersonDefault = true,
                hitMarkers = false,
                damageNumbers = false,
                visualQuality = 1,
            };

            SettingsStore.Save(data);
            SettingsStore.ResetCache();
            var loaded = SettingsStore.Load();

            Assert.AreEqual(92f, loaded.fov, 0.001f, "fov must survive a save/load cycle");
            Assert.AreEqual(0.21f, loaded.mouseSensitivity, 0.001f, "mouse sensitivity must round-trip");
            Assert.AreEqual(0.4f, loaded.masterVolume, 0.001f, "master volume must round-trip");
            Assert.AreEqual(0.6f, loaded.sfxVolume, 0.001f, "sfx volume must round-trip");
            Assert.AreEqual(0.15f, loaded.musicVolume, 0.001f, "music volume must round-trip");
            Assert.AreEqual(3.5f, loaded.todSpeed, 0.001f, "time-of-day speed must round-trip");
            Assert.IsTrue(loaded.thirdPersonDefault, "third-person default must round-trip");
            Assert.IsFalse(loaded.hitMarkers, "hit markers toggle must round-trip");
            Assert.IsFalse(loaded.damageNumbers, "damage numbers toggle must round-trip");
            Assert.AreEqual(1, loaded.visualQuality, "visual quality tier must round-trip");
        }

        [Test]
        public void SettingsStore_LoadCorruptJson_ReturnsDefaultsWithoutThrowing()
        {
            File.WriteAllText(_path, "{ this is not json ");
            SettingsStore.ResetCache();

            SettingsData loaded = null;
            Assert.DoesNotThrow(() => loaded = SettingsStore.Load(),
                "a corrupt settings file must never take the game down on boot");
            Assert.IsNotNull(loaded, "a corrupt file falls back to defaults, not to null");
            Assert.AreEqual(75f, loaded.fov, 0.001f, "the fallback is the documented default FOV");
        }

        [Test]
        public void SettingsStore_SaveOutOfRangeValues_ClampsToDocumentedBounds()
        {
            SettingsStore.Save(new SettingsData { fov = 999f, mouseSensitivity = -5f, masterVolume = 42f });
            SettingsStore.ResetCache();
            var loaded = SettingsStore.Load();

            Assert.LessOrEqual(loaded.fov, 100f, "FOV is clamped to its 60..100 range on save");
            Assert.GreaterOrEqual(loaded.mouseSensitivity, 0f,
                "mouse sensitivity cannot go negative — a negative value inverts look silently");
            Assert.LessOrEqual(loaded.masterVolume, 1f, "volumes are clamped to 0..1");
        }

        [Test]
        public void SettingsStore_JsonMissingNewFields_LeavesThemAtCodeDefaults()
        {
            // The real migration hazard as the settings screen grows: JsonUtility leaves
            // absent fields at their C# initializer rather than zeroing them. That is the
            // correct behaviour, and it is worth locking BEFORE fields are added — not
            // after a player's saved file has eaten a default.
            File.WriteAllText(_path, "{\"fov\":88.0}");
            SettingsStore.ResetCache();

            var loaded = SettingsStore.Load();

            Assert.AreEqual(88f, loaded.fov, 0.001f, "the field that IS present must be read");
            Assert.AreEqual(1f, loaded.masterVolume, 0.001f,
                "a field absent from an older settings file must fall back to its code default, "
                + "not to zero — otherwise adding a field silently mutes existing players");
            Assert.IsTrue(loaded.hitMarkers,
                "absent bool fields must keep their code default rather than becoming false");
        }

        [Test]
        public void SettingsStore_Save_RaisesChangedExactlyOncePerSave()
        {
            int calls = 0;
            System.Action<SettingsData> handler = _ => calls++;
            SettingsStore.Changed += handler;
            try
            {
                SettingsStore.Save(new SettingsData());
                Assert.AreEqual(1, calls,
                    "SoundMixer, the quality controller and the camera appliers all rebuild on "
                    + "this event; a double-fire doubles that work on every slider drag");
            }
            finally
            {
                SettingsStore.Changed -= handler;
            }
        }
    }
}
