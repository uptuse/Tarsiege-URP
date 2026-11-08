using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Single source of third-party attribution, emitted to two channels:
    ///   1. Assets/Resources/Data/Credits/Credits.asset — ships inside the player build,
    ///      read by CreditsScreen.
    ///   2. THIRD_PARTY.md at the repo root — the source-distribution channel, i.e. what
    ///      someone browsing the repository sees.
    ///
    /// Both are needed because every attribution file in the working tree sits under a
    /// gitignored directory (.gitignore:41-44) and is absent on a clean clone. Before this
    /// forge existed the project shipped CC-BY and Unity-Companion-Licensed content with no
    /// attribution surface at all.
    ///
    /// The table below is the source of truth. Editing THIRD_PARTY.md by hand is pointless
    /// — the next ForgeCredits overwrites it.
    /// </summary>
    internal static class CreditsForge
    {
        const string Res = "Assets/Resources/";
        const string DocPath = "THIRD_PARTY.md";

        internal static void Run()
        {
            var entries = BuildTable();
            WarnOnUnverifiedLicenses(entries);

            var manifest = ScriptableObject.CreateInstance<CreditsManifest>();
            manifest.name = "Credits";
            manifest.entries = entries.ToArray();
            Forge.CreateAsset(manifest, Res + TarsiegePaths.CreditsManifest + ".asset");

            WriteThirdPartyDoc(entries);
        }

        // ===================================================================== the table

        static List<CreditsEntry> BuildTable()
        {
            var list = new List<CreditsEntry>();

            // ----------------------------------------------------------------- engine
            list.Add(new CreditsEntry
            {
                id = "unity-engine",
                section = CreditsSection.Engine,
                title = "Unity 6 (6000.5.3f1)",
                author = "Unity Technologies",
                role = "Engine, Universal Render Pipeline 17.5, and the editor tooling the forge pipeline runs on.",
                license = "Unity Editor Software Terms",
                licenseUrl = "https://unity.com/legal/editor-terms-of-service",
                sourceUrl = "https://unity.com",
                licenseVerified = true,
                redistributable = false,
            });

            list.Add(new CreditsEntry
            {
                id = "unity-packages",
                section = CreditsSection.Engine,
                title = "Netcode for GameObjects 2.11, Transport 6.5, Cinemachine 3.1.7, "
                      + "Input System 1.19, ProBuilder 6.1.2, Animation Rigging 1.4.1",
                author = "Unity Technologies",
                role = "Networking, camera rigs, input, and mesh authoring.",
                license = "Unity Companion License",
                licenseUrl = "https://unity.com/legal/licenses/unity-companion-license",
                sourceUrl = "https://docs.unity3d.com/Manual/PackagesList.html",
                licenseVerified = true,
                redistributable = false,
            });

            // Fab-export environment kits staged under ThirdPartyStaging/Fab and
            // imported selectively by FabForge (rock kit, brutalist base kit, cargo
            // ship, outpost + interior props). Personal Fab licence held by the
            // project owner; assets are never committed (ThirdPartyStaging is the
            // refetch source of record).
            list.Add(new CreditsEntry
            {
                id = "fab-environment-kits",
                section = CreditsSection.ThirdPartyArt,
                title = "Fab environment kits (Paradise Island, Red Echo, SF Brutalist City, "
                      + "Sci-Fi Flying Cargo Ship, Asteroid Base, Sci-Fi Hideout)",
                author = "Fab marketplace publisher (single-publisher stylized PBR series)",
                role = "Hero cliffs and mesa rocks, brutalist base structure kit, cargo "
                     + "flyover ship, outpost modules and generator-hall interior props.",
                license = "Fab Standard License",
                licenseUrl = "https://www.fab.com/eula",
                sourceUrl = "https://www.fab.com/",
                requiresAttribution = false,
                licenseVerified = true,
            });

            // ------------------------------------------------------------------- art
            // The one entry with a hard legal obligation: CC BY 4.0 requires the credit
            // string to travel with the work. `attribution` is verbatim from the itch.io
            // listing and CreditsTests asserts on it.
            list.Add(new CreditsEntry
            {
                id = "sungraphica",
                section = CreditsSection.ThirdPartyArt,
                title = "Sci Fi Game UI Collection FREE Version",
                author = "SunGraphica",
                role = "Menu, options, multiplayer and credits screen skin — panel frames, "
                     + "buttons, bars and icons. Optional: absent art falls back to the "
                     + "procedural Styles palette.",
                license = "CC BY 4.0",
                licenseUrl = "https://creativecommons.org/licenses/by/4.0/",
                // The download itself carries NO licence text — `Sungraphica + info .txt`
                // only links to gamedevmarket. The grant and the required credit string
                // live on the itch.io listing, so that is the URL of record.
                sourceUrl = "https://sungraphica.itch.io/sci-fi-game-ui-collection-free-version",
                attribution = "SunGraphica",
                requiresAttribution = true,
                licenseVerified = true,
                assetPath = "Assets/Resources/UI/Skin",
                redistributable = true,
            });

            list.Add(new CreditsEntry
            {
                id = "polyhaven",
                section = CreditsSection.ThirdPartyArt,
                title = "Poly Haven texture and model library",
                author = "Poly Haven",
                role = "Terrain, cliff, and metal PBR sets plus the sky HDRI, fetched by AssetFetcher.",
                license = "CC0 1.0",
                licenseUrl = "https://creativecommons.org/publicdomain/zero/1.0/",
                sourceUrl = "https://polyhaven.com",
                requiresAttribution = false,
                licenseVerified = true,
                assetPath = "Assets/Textures",
                redistributable = true,
            });

            list.Add(new CreditsEntry
            {
                id = "ambientcg",
                section = CreditsSection.ThirdPartyArt,
                title = "ambientCG materials (Metal031, Metal049A, Plastic006)",
                author = "ambientCG",
                role = "Disc Launcher weapon material family.",
                license = "CC0 1.0",
                licenseUrl = "https://creativecommons.org/publicdomain/zero/1.0/",
                sourceUrl = "https://ambientcg.com",
                requiresAttribution = false,
                licenseVerified = true,
                assetPath = "Assets/ThirdParty/Textures/Weapons/ambientcg",
                redistributable = true,
            });

            list.Add(new CreditsEntry
            {
                id = "daniel-wood-scifi-plasma-gun",
                section = CreditsSection.ThirdPartyArt,
                title = "Sci-Fi Plasma Gun",
                author = "Daniel Wood",
                role = "Mortar weapon model and authored PBR textures.",
                license = "CC BY 4.0",
                licenseUrl = "https://creativecommons.org/licenses/by/4.0/",
                sourceUrl = "https://sketchfab.com/3d-models/sci-fi-plasma-gun-35d1a819b7934bbb9af31ddc7348fb2e",
                attribution = "Sci-Fi Plasma Gun by Daniel Wood",
                requiresAttribution = true,
                licenseVerified = true,
                assetPath = "Assets/Content/Weapons/LockedModels/Swaps/SciFiPlasmaGun",
                redistributable = true,
            });

            list.Add(new CreditsEntry
            {
                id = "manny-ruiz-scifi-plasma-gun",
                section = CreditsSection.ThirdPartyArt,
                title = "Sci-fi Plasma Gun",
                author = "Manny Ruiz; original gun design by Eldar Safin",
                role = "Feel-test weapon candidate and authored PBR textures.",
                license = "CC BY 4.0",
                licenseUrl = "https://creativecommons.org/licenses/by/4.0/",
                sourceUrl = "https://sketchfab.com/3d-models/sci-fi-plasma-gun-7d3c20c761be48fa974aac0ab22fe560",
                attribution = "Sci-fi Plasma Gun by Manny Ruiz; original gun design by Eldar Safin",
                requiresAttribution = true,
                licenseVerified = true,
                assetPath = "Assets/ThirdParty/Weapons/sci-fi-plasma-gun-manny-ruiz",
                redistributable = true,
            });

            // ------------------------------------------------------------------ code
            list.Add(new CreditsEntry
            {
                id = "fpssample",
                section = CreditsSection.ThirdPartyCode,
                title = "FPS Sample",
                author = "Unity Technologies",
                role = "Character animation clips, weapon and character models, retargeted by CharacterForge.",
                license = "Unity Companion License",
                licenseUrl = "https://unity.com/legal/licenses/unity-companion-license",
                sourceUrl = "https://github.com/Unity-Technologies/FPSSample",
                requiresAttribution = true,
                attribution = "Copyright (c) 2018 Unity Technologies ApS",
                licenseVerified = true,
                assetPath = "Assets/ThirdParty/FPSSample",
                redistributable = false,
            });

            // ------------------------------------------------- unverified (see below)
            list.Add(new CreditsEntry
            {
                id = "scifitrooper",
                section = CreditsSection.ThirdPartyArt,
                title = "Sci-Fi Trooper character",
                author = "Unknown — not recorded in this repository",
                role = "Player character body mesh and textures.",
                license = "Unverified",
                licenseUrl = "",
                sourceUrl = "",
                licenseVerified = false,
                assetPath = "Assets/ThirdParty/SciFiTrooper",
                redistributable = false,
            });

            list.Add(new CreditsEntry
            {
                id = "faxlab3d",
                section = CreditsSection.ThirdPartyArt,
                title = "Sci-Fi Robot Characters Pack",
                author = "FaxLab3D",
                role = "Robot character variants.",
                license = "Unverified",
                licenseUrl = "",
                sourceUrl = "",
                licenseVerified = false,
                assetPath = "Assets/FaxLab3D",
                redistributable = false,
            });

            MergeImportedWeapons(list);

            return list;
        }

        /// <summary>
        /// Fold in the machine-maintained half of the table: licence records written by
        /// WeaponImportForge from the license.txt inside each download.
        ///
        /// This is a deliberate exception to "the table above is the source of truth", and
        /// the reason is volume. Shopping for silhouettes means dozens of CC-BY models, each
        /// with an obligation attached, and a human retyping author names out of a text file
        /// is exactly the drift this forge exists to prevent. The hand table stays
        /// authoritative for anything curated; imports are generated from the grant itself.
        ///
        /// A hand-written entry always wins on id collision, so pinning a licence by hand
        /// after verifying it survives the next triage run.
        /// </summary>
        static void MergeImportedWeapons(List<CreditsEntry> list)
        {
            foreach (var rec in WeaponImportForge.LoadRecords())
            {
                if (rec == null || string.IsNullOrEmpty(rec.id)) continue;
                if (list.Exists(e => e.id == rec.id)) continue;

                list.Add(new CreditsEntry
                {
                    id = rec.id,
                    section = CreditsSection.ThirdPartyArt,
                    title = rec.title,
                    author = rec.author,
                    role = "Weapon model.",
                    license = rec.license,
                    licenseUrl = rec.licenseUrl,
                    sourceUrl = rec.sourceUrl,
                    attribution = rec.attribution,
                    requiresAttribution = rec.requiresAttribution,
                    licenseVerified = rec.licenseVerified,
                    assetPath = rec.assetPath,
                    // Downloaded content under a gitignored tree: re-fetchable, not ours to
                    // redistribute in the repo. Matches how every other fetched source is filed.
                    redistributable = false,
                });
            }
        }

        // ================================================================== validation

        /// <summary>
        /// Warn, do not throw. Failing the pipeline here would block every downstream forge
        /// step over a documentation gap; CreditsTests carries the actual gate, so the
        /// obligation stays visible without bricking the build.
        /// </summary>
        static void WarnOnUnverifiedLicenses(List<CreditsEntry> entries)
        {
            foreach (var e in entries)
            {
                if (e.licenseVerified) continue;
                Debug.LogWarning(
                    "[Forge] Credits: '" + e.id + "' (" + e.title + ") has an UNVERIFIED licence. "
                    + "Nothing in this repository records it — " + e.assetPath + " is gitignored "
                    + "and carries no licence file. Read the actual purchase/download terms and "
                    + "fill it in at CreditsForge.BuildTable(). CreditsTests fails until then.");
            }
        }

        // ============================================================= THIRD_PARTY.md

        static void WriteThirdPartyDoc(List<CreditsEntry> entries)
        {
            var sb = new StringBuilder();

            sb.AppendLine("# Third-party content in Let Gravity Wait");
            sb.AppendLine();
            sb.AppendLine("<!-- GENERATED by Tarsiege.EditorBuild.CreditsForge. Hand edits are overwritten.");
            sb.AppendLine("     Edit the table in Assets/Scripts/Editor/Build/CreditsForge.cs and re-run:");
            sb.AppendLine("       Unity -batchmode -executeMethod Tarsiege.EditorBuild.Pipeline.ForgeCredits -->");
            sb.AppendLine();
            sb.AppendLine("## Why this file exists");
            sb.AppendLine();
            sb.AppendLine("Every licence file in the working tree lives under a gitignored directory");
            sb.AppendLine("(`.gitignore` ignores `/Assets/ThirdParty/`, `/Assets/FaxLab3D/`, `/Assets/Textures/`),");
            sb.AppendLine("so it is absent on a clean clone. `Assets/ThirdParty/FPSSample/LICENSE.md` is written");
            sb.AppendLine("by `CharacterFetch.cs:272` specifically to satisfy the Unity Companion License, and is");
            sb.AppendLine("then immediately ignored by git. This file, and the forged");
            sb.AppendLine("`Assets/Resources/Data/Credits/Credits.asset`, are the two attribution surfaces that");
            sb.AppendLine("actually survive — one for source distribution, one for the shipped build.");
            sb.AppendLine();
            sb.AppendLine("## Components");
            sb.AppendLine();
            sb.AppendLine("| Component | Author | Licence | Lands at | Committed? |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var e in entries)
            {
                string path = string.IsNullOrEmpty(e.assetPath) ? "—" : "`" + e.assetPath + "`";
                string committed = string.IsNullOrEmpty(e.assetPath)
                    ? "—"
                    : (IsGitIgnoredPath(e.assetPath) ? "no — refetch" : "yes");
                sb.AppendLine("| " + e.title + " | " + e.author + " | " + e.license + " | "
                              + path + " | " + committed + " |");
            }
            sb.AppendLine();

            sb.AppendLine("## Required attribution");
            sb.AppendLine();
            bool anyRequired = false;
            foreach (var e in entries)
            {
                if (!e.requiresAttribution || string.IsNullOrEmpty(e.attribution)) continue;
                anyRequired = true;
                sb.AppendLine("### " + e.title);
                sb.AppendLine();
                sb.AppendLine("> " + e.attribution);
                sb.AppendLine();
                sb.AppendLine("- Licence: " + e.license
                              + (string.IsNullOrEmpty(e.licenseUrl) ? "" : " — <" + e.licenseUrl + ">"));
                if (!string.IsNullOrEmpty(e.sourceUrl))
                    sb.AppendLine("- Source and licence of record: <" + e.sourceUrl + ">");
                sb.AppendLine("- Provides: " + e.role);
                sb.AppendLine();
            }
            if (!anyRequired) sb.AppendLine("_None._").AppendLine();

            var unverified = entries.FindAll(e => !e.licenseVerified);
            if (unverified.Count > 0)
            {
                sb.AppendLine("## Unverified licences — action required");
                sb.AppendLine();
                sb.AppendLine("Nothing in this repository records the licence for the following. Both");
                sb.AppendLine("directories are gitignored and carry no licence file, so the terms must be read");
                sb.AppendLine("from the original purchase or download page and filled in at");
                sb.AppendLine("`CreditsForge.BuildTable()`. `CreditsTests` fails until they are.");
                sb.AppendLine();
                foreach (var e in unverified)
                    sb.AppendLine("- **" + e.title + "** (" + e.author + ") — `" + e.assetPath + "`");
                sb.AppendLine();
            }

            sb.AppendLine("## Restoring third-party content on a clean clone");
            sb.AppendLine();
            sb.AppendLine("The heavy binaries are not committed; the scripts that fetch them are.");
            sb.AppendLine();
            sb.AppendLine("```bash");
            sb.AppendLine("Unity -batchmode -executeMethod Tarsiege.EditorBuild.Pipeline.FetchAssets");
            sb.AppendLine("Unity -batchmode -executeMethod Tarsiege.EditorBuild.Pipeline.FetchCharacter");
            sb.AppendLine("Unity -batchmode -executeMethod Tarsiege.EditorBuild.Pipeline.ForgeUiSkin");
            sb.AppendLine("```");
            sb.AppendLine();
            sb.AppendLine("`FetchAssets` and `FetchCharacter` download from Poly Haven and GitHub. `ForgeUiSkin`");
            sb.AppendLine("needs the SunGraphica archive placed at `ThirdPartyStaging/SunGraphica/` first — it is");
            sb.AppendLine("a manual, name-your-own-price download with no scriptable URL. Without it the UI falls");
            sb.AppendLine("back to the procedural palette, which is a supported look rather than an error.");
            sb.AppendLine();
            sb.AppendLine("## Why the derived skin art IS committed");
            sb.AppendLine();
            sb.AppendLine("`.gitignore` states the project rule: \"the recipe is committed, not the result\".");
            sb.AppendLine("`Assets/Resources/UI/Skin/` is a deliberate exception. Every other forge output can be");
            sb.AppendLine("regenerated from a committed script, but the SunGraphica source cannot be re-fetched by");
            sb.AppendLine("any script — it is a manual download behind a storefront. If the derived PNGs were");
            sb.AppendLine("ignored too, the skin would be unrecoverable for anyone who did not personally download");
            sb.AppendLine("the archive. **Do not add `Assets/Resources/UI/Skin/` to `.gitignore`.**");

            File.WriteAllText(Path.Combine(Forge.ProjectRoot, DocPath), sb.ToString());
            Debug.Log("[Forge] OK " + DocPath);
        }

        /// <summary>
        /// Mirrors the .gitignore asset rules. Kept as a small explicit list rather than
        /// shelling out to `git check-ignore` so the doc generates identically in batchmode
        /// on a machine without git on PATH.
        /// </summary>
        static bool IsGitIgnoredPath(string assetPath) =>
            assetPath.StartsWith("Assets/ThirdParty", StringComparison.Ordinal) ||
            assetPath.StartsWith("Assets/FaxLab3D", StringComparison.Ordinal) ||
            assetPath.StartsWith("Assets/Textures", StringComparison.Ordinal);
    }
}
