using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Enemy readability at range. At 200 m a medium armour is roughly a 7x3 pixel smudge with no
    /// LOD, no impostor and no shadow (shadow distance is 60/90/250 m by tier), so the few
    /// channels that DO carry identity have to actually work.
    /// </summary>
    [Category("Silhouette")]
    public sealed class SilhouetteReadabilityTests
    {
        const string VolumeProfilePath = "Assets/Settings/TarsiegeVolumeProfile.asset";

        /// <summary>
        /// The armour accent must be able to bloom.
        ///
        /// This is a cross-forge invariant and that is exactly why it broke: the bloom threshold
        /// is authored by UrpSetup (SetupUrp) and the accent magnitude by AestheticForge
        /// (ForgeAesthetics), so neither forge could see the other drift. The accent chain ran
        /// NormalizeHdrColor (divides the authored 6.0 peak away) -> x0.42 -> x0.68 -> x1.35 and
        /// landed at 0.33 against a threshold of 1.2. The nozzle glows hid it — they multiply by
        /// 3.5-16.5 and always crossed — so the ONE channel with enough screen area to read at
        /// distance was the only one that never haloed, and nothing failed.
        ///
        /// Asserted against the forged assets rather than the constants, because the assets are
        /// what ships.
        /// </summary>
        [Test]
        public void ArmorAccentEmissive_CanActuallyBloom()
        {
            var profile = Resources.Load<ArtDirectionProfile>("Data/Presentation/ArtDirection");
            Assert.NotNull(profile, "Run ForgeAesthetics before silhouette validation.");

            float threshold = BloomThreshold();
            Assert.Greater(threshold, 0f, "A zero bloom threshold would make this test vacuous.");
            Assert.Greater(profile.armorAccentEmissive, threshold,
                "Armour accent peaks at " + profile.armorAccentEmissive + " against a bloom " +
                "threshold of " + threshold + ", so it can never halo at any exposure. Raise " +
                "ArtDirectionProfile.DefaultArmorAccentEmissive or lower the threshold in " +
                "UrpSetup.CreateVolumeProfile — and re-run the forge that owns whichever moved.");
        }

        /// <summary>
        /// Magnitude comes from art direction; HUE still comes from the muted display accent. A
        /// rescale that also shifted colour would trade one readability problem for a worse one:
        /// the two teams are told apart by hue, not brightness.
        /// </summary>
        [Test]
        public void ScaleToPeak_SetsMagnitudeWithoutMovingHue()
        {
            var source = new Color(0.05f, 0.30f, 0.40f, 1f);
            Color scaled = InvokeScaleToPeak(source, 1.6f);

            Assert.AreEqual(1.6f, Mathf.Max(scaled.r, Mathf.Max(scaled.g, scaled.b)), 1e-4f,
                "Peak channel must equal the requested magnitude.");
            // Ratios preserved => hue preserved.
            Assert.AreEqual(source.r / source.b, scaled.r / scaled.b, 1e-4f);
            Assert.AreEqual(source.g / source.b, scaled.g / scaled.b, 1e-4f);
            Assert.AreEqual(1f, scaled.a, 1e-6f);

            Color black = InvokeScaleToPeak(new Color(0f, 0f, 0f, 1f), 1.6f);
            Assert.AreEqual(0f, black.r + black.g + black.b, 1e-6f,
                "A black accent must stay black rather than dividing by zero.");
        }

        /// <summary>
        /// Read Bloom.threshold out of the forged volume profile WITHOUT a compile-time URP
        /// reference. The EditMode asmdef does not reference URP, and adding one would touch a
        /// serial-only surface (Assets/Tests/CLAUDE.md) for a single float — so the Bloom
        /// sub-asset is found by type name and its ClampedFloatParameter unwrapped by reflection.
        /// </summary>
        static float BloomThreshold()
        {
            Object[] all = AssetDatabase.LoadAllAssetsAtPath(VolumeProfilePath);
            Assert.IsNotEmpty(all, "Run SetupUrp before silhouette validation.");
            foreach (Object o in all)
            {
                if (o == null || o.GetType().Name != "Bloom") continue;
                var field = o.GetType().GetField("threshold");
                Assert.NotNull(field, "URP Bloom no longer exposes a 'threshold' field.");
                object param = field.GetValue(o);
                var value = param.GetType().GetProperty("value")
                            ?? param.GetType().BaseType?.GetProperty("value");
                Assert.NotNull(value, "Bloom.threshold is no longer a VolumeParameter<float>.");
                return (float)value.GetValue(param);
            }
            Assert.Fail("No Bloom override on " + VolumeProfilePath + " — run SetupUrp.");
            return 0f;
        }

        static Color InvokeScaleToPeak(Color c, float peak)
        {
            var method = typeof(JetpackVisualController).GetMethod("ScaleToPeak",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.NotNull(method, "JetpackVisualController.ScaleToPeak is gone or was renamed.");
            return (Color)method.Invoke(null, new object[] { c, peak });
        }
    }
}
