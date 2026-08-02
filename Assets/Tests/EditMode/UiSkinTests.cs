using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Guards the optional SunGraphica skin.
    ///
    /// The load-bearing contract is that ABSENT art is a supported look, not an error —
    /// most clones will never have the archive, because it is a manual name-your-own-price
    /// download with no scriptable URL. So the fallback path is tested unconditionally and
    /// the art-present path self-ignores.
    /// </summary>
    public sealed class UiSkinTests
    {
        static string SkinDir =>
            Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                         "Assets/Resources/UI/Skin");

        [Test]
        public void SkinLibrary_WhenManifestUnavailable_LeavesElementBackgroundUnset()
        {
            var manifest = UiSkinManifest.Load();
            if (manifest != null && manifest.available)
                Assert.Ignore("Skin art is installed; the fallback path is covered by a clean clone.");

            var element = new VisualElement();
            Assert.DoesNotThrow(() => SkinLibrary.ApplyBackground(element, SkinRole.PanelFrame),
                "applying a skin role with no art installed must be a silent no-op — every "
                + "screen calls this unconditionally so there is only one layout path to maintain");
            Assert.IsNull(element.style.backgroundImage.value.texture,
                "the no-op must not set a background, and must not clear what the caller set");
        }

        [Test]
        public void SkinLibrary_RolesNeverThrow_RegardlessOfInstallState()
        {
            var element = new VisualElement();
            foreach (SkinRole role in System.Enum.GetValues(typeof(SkinRole)))
                Assert.DoesNotThrow(() => SkinLibrary.ApplyBackground(element, role),
                    "SkinRole." + role + " must be safe to apply whether or not art is installed");
        }

        [Test]
        public void UiSkinManifest_WhenPresent_EverySlicedEntryHasBordersInsideTextureBounds()
        {
            var manifest = UiSkinManifest.Load();
            if (manifest == null || !manifest.available)
                Assert.Ignore("Skin art not installed — nothing to validate.");

            foreach (var entry in manifest.entries)
            {
                if (!entry.Sliced) continue;

                Assert.Less(entry.slice.x + entry.slice.y, entry.width,
                    "9-slice left+right for " + entry.role + " exceeds the texture width. A slice "
                    + "wider than its texture still RENDERS — it just smears — which is exactly "
                    + "the silent-failure class this pipeline exists to prevent. Note the borders "
                    + "are in IMPORTED pixels: the postprocessor caps sources at 1024.");
                Assert.Less(entry.slice.z + entry.slice.w, entry.height,
                    "9-slice top+bottom for " + entry.role + " exceeds the texture height");
            }
        }

        [Test]
        public void UiSkinManifest_WhenPresent_EveryEntryResolvesToADecodableTexture()
        {
            var manifest = UiSkinManifest.Load();
            if (manifest == null || !manifest.available)
                Assert.Ignore("Skin art not installed — nothing to validate.");

            foreach (var entry in manifest.entries)
            {
                var texture = Resources.Load<Texture2D>(entry.resourceKey);
                Assert.IsNotNull(texture,
                    "'" + entry.resourceKey + "' does not resolve. A PNG Unity refuses to decode "
                    + "loads as null and the background simply never draws, with no error.");
                Assert.Greater(texture.width, 0,
                    "'" + entry.resourceKey + "' decoded to a zero-width texture");
            }
        }

        [Test]
        public void UiSkin_WhenArtIsPresent_AttributionFileShipsAlongsideIt()
        {
            if (!Directory.Exists(SkinDir)) Assert.Ignore("No skin folder — nothing to attribute.");
            string[] pngs = Directory.GetFiles(SkinDir, "*.png");
            if (pngs.Length == 0) Assert.Ignore("No skin art installed — nothing to attribute.");

            string attribution = Path.Combine(SkinDir, "ATTRIBUTION.txt");
            Assert.IsTrue(File.Exists(attribution),
                "skin art is present but ATTRIBUTION.txt is not. The pack is CC BY 4.0 and the "
                + "credit must travel with the work — shipping the art without it is a licence "
                + "violation, not a documentation gap.");
            StringAssert.Contains("SunGraphica", File.ReadAllText(attribution),
                "the attribution file must name the required credit string verbatim");
        }

        [Test]
        public void UiSkinBudget_CommittedSkinFolder_StaysUnderFourMegabytes()
        {
            if (!Directory.Exists(SkinDir)) Assert.Ignore("No skin folder yet.");

            long bytes = 0;
            foreach (string file in Directory.GetFiles(SkinDir))
                if (!file.EndsWith(".meta")) bytes += new FileInfo(file).Length;

            Assert.Less(bytes, 4L * 1024 * 1024,
                "the committed skin folder is " + (bytes / 1024) + " KB. Everything under "
                + "Resources/ ships in every build with no stripping, so this folder is a "
                + "permanent size cost — the source pack is 52 MB and only a curated subset "
                + "belongs here.");
        }
    }
}
