using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// The compliance gate.
    ///
    /// Tarsiege ships CC-BY art and Unity-Companion-Licensed content, and every licence
    /// file in the working tree lives under a gitignored directory — so the forged
    /// CreditsManifest and the generated THIRD_PARTY.md are the only attribution that
    /// actually survives a clean clone. These tests exist so that stays true.
    ///
    /// Assertions are on `id`, never on display text, so wording can be reworded freely.
    /// Deliberately uses Application.dataPath rather than the editor Forge helper, so the
    /// suite does not depend on the Tarsiege.Editor assembly compiling.
    /// </summary>
    public sealed class CreditsTests
    {
        static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;

        static CreditsManifest Load()
        {
            var manifest = CreditsManifest.Load();
            if (manifest == null)
                Assert.Ignore("CreditsManifest not forged yet — run Pipeline.ForgeCredits. "
                              + "Ignored rather than failed so a fresh clone is not red before "
                              + "its first forge.");
            return manifest;
        }

        [Test]
        public void CreditsManifest_ForgedAsset_ContainsEveryRequiredThirdPartySource()
        {
            var manifest = Load();
            string[] required = { "sungraphica", "fpssample", "polyhaven", "ambientcg", "scifitrooper", "faxlab3d" };

            foreach (string id in required)
                Assert.IsTrue(manifest.TryGet(id, out _),
                    "credits entry '" + id + "' is missing — every third-party source the "
                    + "project ships must be attributable, and this list is what makes "
                    + "'we forgot one' a test failure instead of a legal problem");
        }

        [Test]
        public void CreditsManifest_EveryEntry_HasAnAuthorAndALicenceField()
        {
            var manifest = Load();

            foreach (var e in manifest.entries)
            {
                Assert.IsFalse(string.IsNullOrEmpty(e.author),
                    "credits entry '" + e.id + "' has no author — a half-filled row renders a "
                    + "credits screen that silently omits who made something");
                Assert.IsFalse(string.IsNullOrEmpty(e.license),
                    "credits entry '" + e.id + "' has no licence field");
            }
        }

        [Test]
        public void CreditsManifest_CcByEntries_CarryTheVerbatimAttributionString()
        {
            var manifest = Load();
            Assert.IsTrue(manifest.TryGet("sungraphica", out CreditsEntry entry),
                "the SunGraphica entry must exist — it is the one hard legal obligation here");

            Assert.AreEqual("CC BY 4.0", entry.license,
                "SunGraphica's pack is CC BY 4.0; changing this silently changes what we owe");
            Assert.IsTrue(entry.requiresAttribution,
                "CC BY REQUIRES attribution — this flag is what drives the credits screen to "
                + "render the notice at all");
            StringAssert.Contains("SunGraphica", entry.attribution,
                "the required credit string is verbatim 'SunGraphica' per the itch.io listing; "
                + "paraphrasing it does not satisfy the licence");
            Assert.IsFalse(string.IsNullOrEmpty(entry.sourceUrl),
                "the download itself carries no licence text, so the listing URL is the "
                + "licence of record and must be recorded");
        }

        [Test]
        public void CreditsManifest_EveryEntryRequiringAttribution_ActuallyCarriesOne()
        {
            var manifest = Load();

            foreach (var e in manifest.entries)
            {
                if (!e.requiresAttribution) continue;
                Assert.IsFalse(string.IsNullOrEmpty(e.attribution),
                    "credits entry '" + e.id + "' is flagged as requiring attribution but "
                    + "carries none — that combination ships a licence violation");
            }
        }

        [Test]
        public void CreditsManifest_NoEntryShipsAnUnverifiedLicence()
        {
            var manifest = Load();

            foreach (var e in manifest.entries)
                Assert.IsTrue(e.licenseVerified,
                    "credits entry '" + e.id + "' (" + e.title + ") has an UNVERIFIED licence. "
                    + "Nothing in this repository records it — the directory is gitignored and "
                    + "carries no licence file. Read the actual purchase/download terms and fill "
                    + "it in at CreditsForge.BuildTable(). This failing is the point: asserting a "
                    + "licence nobody has read would be worse than admitting we have not.");
        }

        [Test]
        public void ThirdPartyDoc_AtRepoRoot_ExistsAndNamesEveryCreditedAuthor()
        {
            var manifest = Load();
            string path = Path.Combine(ProjectRoot, "THIRD_PARTY.md");

            Assert.IsTrue(File.Exists(path),
                "THIRD_PARTY.md is missing — it is the attribution surface for source "
                + "distribution, and the in-tree licence files are all gitignored. "
                + "Run Pipeline.ForgeCredits.");

            string text = File.ReadAllText(path);
            foreach (var e in manifest.entries)
                StringAssert.Contains(e.author, text,
                    "THIRD_PARTY.md does not mention '" + e.author + "'. The doc and the manifest "
                    + "come from one table, so this means a source was added without re-running "
                    + "ForgeCredits.");
        }

        [Test]
        public void ThirdPartyDirectoriesPresentOnDisk_EachHaveAMatchingCreditsEntry()
        {
            var manifest = Load();

            // Conditional on the directory EXISTING: these paths are gitignored and simply
            // absent on a clean clone, so requiring them would make the suite fail for the
            // wrong reason. What is checked is that anything actually present is covered.
            string[] roots = { "Assets/ThirdParty/FPSSample", "Assets/ThirdParty/SciFiTrooper", "Assets/FaxLab3D" };

            foreach (string rel in roots)
            {
                if (!Directory.Exists(Path.Combine(ProjectRoot, rel))) continue;

                bool covered = false;
                foreach (var e in manifest.entries)
                    if (!string.IsNullOrEmpty(e.assetPath) && rel.StartsWith(e.assetPath)) covered = true;

                Assert.IsTrue(covered,
                    "'" + rel + "' is present on disk but no credits entry claims it — "
                    + "third-party content is shipping with no attribution path");
            }
        }
    }
}
