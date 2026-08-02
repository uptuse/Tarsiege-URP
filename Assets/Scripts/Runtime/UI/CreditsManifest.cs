using System;
using UnityEngine;

namespace Tarsiege
{
    public enum CreditsSection
    {
        Engine,
        ThirdPartyArt,
        ThirdPartyCode,
        Tools,
    }

    /// <summary>
    /// One attributable component. <c>id</c> is the stable key — tests assert on it, never
    /// on display text, so wording can change without breaking the compliance gate.
    /// </summary>
    [Serializable]
    public sealed class CreditsEntry
    {
        public string id = "";
        public CreditsSection section = CreditsSection.ThirdPartyArt;

        public string title = "";
        public string author = "";

        /// <summary>What it provides IN Tarsiege, in one line. Keeps the screen readable
        /// rather than turning it into a licence dump.</summary>
        public string role = "";

        public string license = "";
        public string licenseUrl = "";
        public string sourceUrl = "";

        /// <summary>The exact required credit string, verbatim. Empty when none is required.</summary>
        public string attribution = "";

        public bool requiresAttribution;

        /// <summary>
        /// True when the licence has been read from the actual grant. False means nobody
        /// has verified it yet — CreditsTests fails on these deliberately, because a
        /// credits screen that asserts a wrong licence is worse than one that omits it.
        /// </summary>
        public bool licenseVerified;

        /// <summary>Repo-relative directory this covers; empty when not asset-backed.</summary>
        public string assetPath = "";

        /// <summary>
        /// False documents WHY the directory is gitignored — for EULA content the ignore
        /// rule is a redistribution restriction, not just the disk-space decision the
        /// .gitignore header describes.
        /// </summary>
        public bool redistributable = true;
    }

    /// <summary>
    /// Third-party attribution, forged into Resources so it ships inside the player build.
    ///
    /// This exists because every attribution file in the working tree lives under a
    /// gitignored directory (.gitignore:41-44) and vanishes on a clean clone —
    /// Assets/ThirdParty/FPSSample/LICENSE.md is written by CharacterFetch.cs:272 and then
    /// immediately ignored. THIRD_PARTY.md at the repo root is this table's twin, generated
    /// by the same forge from the same source, and covers the source-distribution channel
    /// the way this asset covers the binary one.
    /// </summary>
    public sealed class CreditsManifest : ScriptableObject
    {
        public string generatedBy = "Tarsiege.EditorBuild.CreditsForge";
        public CreditsEntry[] entries = Array.Empty<CreditsEntry>();

        public bool TryGet(string id, out CreditsEntry entry)
        {
            entry = null;
            if (entries == null || string.IsNullOrEmpty(id)) return false;
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i] != null && entries[i].id == id)
                {
                    entry = entries[i];
                    return true;
                }
            }
            return false;
        }

        /// <summary>Load the shipped manifest, or null when ForgeCredits has never run.</summary>
        public static CreditsManifest Load() =>
            Resources.Load<CreditsManifest>(TarsiegePaths.CreditsManifest);
    }
}
