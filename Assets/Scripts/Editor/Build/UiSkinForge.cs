using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Derives the optional SunGraphica UI skin into Assets/Resources/UI/Skin/.
    ///
    /// The source is "Sci Fi Game UI Collection FREE Version" (SunGraphica, CC BY 4.0), a
    /// manual name-your-own-price download with no scriptable URL. Drop the archive or the
    /// extracted folder at ThirdPartyStaging/SunGraphica/ and run
    /// Pipeline.ForgeUiSkin. Without it this step logs an actionable warning and exits
    /// cleanly — absent skin is a supported look, matching how AssetFetcher and
    /// CharacterFetch degrade rather than failing the pipeline.
    ///
    /// ORDERING RULE, and the reason this class is shaped the way it is: the manifest is
    /// always derived from what exists in the COMMITTED output folder, never from staging.
    /// Otherwise a developer without the archive runs this step and silently overwrites a
    /// good manifest with an empty one — deleting the skin for everyone while the PNGs sit
    /// right there on disk. So staging only ever ADDS files, and the manifest scan always
    /// runs.
    ///
    /// Only PNG is read. Unity in this project cannot import SVG/EPS/AI: the manifest has
    /// com.unity.modules.vectorgraphics (the UI Toolkit vector module), not
    /// com.unity.vectorgraphics (the SVG importer).
    /// </summary>
    internal static class UiSkinForge
    {
        const string StagingRel = "ThirdPartyStaging/SunGraphica";
        const string OutDir = "Assets/Resources/UI/Skin/";
        const string AttributionFile = OutDir + "ATTRIBUTION.txt";

        /// <summary>Only White sources are imported; SkinLibrary tints them to Styles.Accent
        /// at runtime. The pack ships no cyan variant, so tinting a neutral source is what
        /// makes the skin match Tarsiege's #40D9FF palette exactly.</summary>
        readonly struct SkinDef
        {
            public readonly SkinRole Role;
            public readonly string SourceRelPath;
            public readonly string OutName;
            public readonly Vector4 Slice;   // left, right, top, bottom

            public SkinDef(SkinRole role, string sourceRelPath, string outName, Vector4 slice)
            {
                Role = role;
                SourceRelPath = sourceRelPath;
                OutName = outName;
                Slice = slice;
            }
        }

        // Hand-authored, deliberately. Auto-detecting 9-slice borders from the alpha channel
        // is unreviewable and fails on any frame with a corner ornament — and it fails by
        // producing plausible-looking WRONG numbers, which is precisely the silent-failure
        // class AssetFetcher.PickExt:240 exists to prevent. The bounds check in
        // ScanCommittedArt() catches a bad row here rather than letting it smear at runtime.
        //
        // Source directory naming in the pack is inconsistent ("button" vs "Button with
        // border", "white" vs "White", scale dirs spelled 1x / x1 / 1080 / "New folder"),
        // which is the other reason this is a table and not a directory walk.
        //
        // SLICE UNITS: pixels of the IMPORTED texture, not of the source file. The
        // postprocessor caps these at maxTextureSize 1024, so a 1770-wide source lands at
        // 1024 and a border authored against the source would read ~1.7x too wide. Tune
        // against the width/height recorded in SkinManifest.asset, not against the PNG on
        // disk. ScanCommittedArt() validates against the imported size for the same reason.
        static readonly SkinDef[] Defs =
        {
            // Small corners on purpose. The source is a 2.4:1 landscape ornament and the
            // panels it dresses are near-square, so the nine-slice centre is scaled
            // anisotropically no matter what — the only question is how much art gets
            // dragged along. At 96/72 the protected corners were 50% of a 380px panel's
            // width and the solid corner wedge swallowed the title. At 40/28 the ornament
            // reads as a corner accent and the stretched centre is plain enough that the
            // anisotropy is not visible. Verified against a live capture, not by arithmetic.
            new SkinDef(SkinRole.PanelFrame,
                "PNG/Borders/White/1080/Group 5 copy@0,5x.png", "frame_panel",
                new Vector4(40f, 40f, 28f, 28f)),

            new SkinDef(SkinRole.ButtonNormal,
                "PNG/Button with border/White/1x/Asset 8.png", "button_normal",
                new Vector4(64f, 64f, 48f, 48f)),

            new SkinDef(SkinRole.ButtonActive,
                "PNG/Button with border/White/1x/Asset 6.png", "button_active",
                new Vector4(64f, 64f, 48f, 48f)),

            new SkinDef(SkinRole.BarTrack,
                "PNG/Bars/white/x1/Asset 10.png", "bar_track",
                new Vector4(48f, 48f, 16f, 16f)),

            new SkinDef(SkinRole.Divider,
                "PNG/Bars/white/x1/Asset 4.png", "divider",
                new Vector4(24f, 24f, 0f, 0f)),
        };

        static readonly byte[] PngMagic = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        internal static void Run()
        {
            string staged = null;
            try
            {
                staged = ResolveStagedRoot();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] UiSkin: staging failed (skipped, non-fatal): " + e.Message);
            }

            if (string.IsNullOrEmpty(staged))
                LogMissingSource();
            else
                try { CopyFromStaging(staged); }
                catch (Exception e)
                {
                    Debug.LogWarning("[Forge] UiSkin: copy failed (non-fatal): " + e.Message);
                }

            // ALWAYS runs — see the ordering rule in the class summary.
            ScanCommittedArt();
        }

        static void LogMissingSource()
        {
            Debug.LogWarning(
                "[Forge] UiSkin: no SunGraphica source found. The UI falls back to the procedural "
                + "Styles palette — this is a supported look, not an error.\n"
                + "  To skin it:\n"
                + "    1. Download \"Sci Fi Game UI Collection FREE Version\" (SunGraphica, CC BY 4.0)\n"
                + "       https://sungraphica.itch.io/sci-fi-game-ui-collection-free-version\n"
                + "    2. Put the .zip OR the extracted folder at "
                + Path.Combine(Forge.ProjectRoot, StagingRel) + "\n"
                + "    3. Unity -batchmode -executeMethod Tarsiege.EditorBuild.Pipeline.ForgeUiSkin");
        }

        // ==================================================================== staging

        /// <summary>Absolute path of a directory containing the pack's PNG/ tree, or null.</summary>
        static string ResolveStagedRoot()
        {
            string staging = Path.Combine(Forge.ProjectRoot, StagingRel);
            if (!Directory.Exists(staging)) return null;

            string found = FindPngRoot(staging);
            if (found != null) return found;

            // Not extracted yet: take the first archive we can open.
            foreach (string zip in Directory.GetFiles(staging, "*.zip", SearchOption.TopDirectoryOnly))
            {
                string dest = Path.Combine(staging, "extracted");
                if (Directory.Exists(dest)) Directory.Delete(dest, true);
                Directory.CreateDirectory(dest);

                if (!TryExtract(zip, dest))
                {
                    Debug.LogWarning("[Forge] UiSkin: could not extract " + Path.GetFileName(zip));
                    continue;
                }

                found = FindPngRoot(dest);
                if (found != null) return found;
            }

            return null;
        }

        /// <summary>
        /// ZipFile lives in System.IO.Compression.FileSystem, which is present under Unity's
        /// .NET Standard profile but has historically been unreliable. The unzip fallback is
        /// what makes this safe — it is not redundant, do not remove it. Mirrors the sips
        /// shell-out at CharacterFetch.cs:368.
        /// </summary>
        static bool TryExtract(string zipPath, string destDir)
        {
            try
            {
                ZipFile.ExtractToDirectory(zipPath, destDir);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] UiSkin: managed unzip failed (" + e.Message
                                 + "), falling back to /usr/bin/unzip");
            }

            try
            {
                var psi = new ProcessStartInfo("/usr/bin/unzip", "-qo \"" + zipPath + "\" -d \"" + destDir + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return false;
                    p.WaitForExit(120000);
                    return p.ExitCode == 0;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] UiSkin: unzip fallback failed: " + e.Message);
                return false;
            }
        }

        /// <summary>Find the directory that directly contains a "PNG" folder.</summary>
        static string FindPngRoot(string root)
        {
            if (Directory.Exists(Path.Combine(root, "PNG"))) return root;
            foreach (string dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
                if (Directory.Exists(Path.Combine(dir, "PNG"))) return dir;
            return null;
        }

        // ======================================================================= copy

        static void CopyFromStaging(string packRoot)
        {
            Forge.EnsureFolder(OutDir.TrimEnd('/'));

            // Licence FIRST, before any art — the rule at CharacterFetch.cs:271. An
            // interrupted run must never leave attributable art without its attribution.
            WriteAttribution();

            int copied = 0, skipped = 0;
            foreach (var def in Defs)
            {
                string src = Path.Combine(packRoot, def.SourceRelPath.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(src))
                {
                    Debug.LogWarning("[Forge] UiSkin: source missing for " + def.Role + " — expected "
                                     + def.SourceRelPath + " (entry skipped)");
                    skipped++;
                    continue;
                }

                if (!LooksLikePng(src))
                {
                    // The AssetFetcher.PickExt:240 failure class, caught by CONTENT rather
                    // than by filename: a mislabelled file imports as a null texture and the
                    // background simply never draws, with no error anywhere.
                    Debug.LogWarning("[Forge] UiSkin: " + def.SourceRelPath
                                     + " is not a PNG despite its extension (entry skipped)");
                    skipped++;
                    continue;
                }

                string dst = OutDir + def.OutName + ".png";
                File.Copy(src, Forge.ToAbsolute(dst), true);
                AssetDatabase.ImportAsset(dst, ImportAssetOptions.ForceUpdate);
                Forge.Ok(dst);
                copied++;
            }

            Debug.Log("[Forge] UiSkin: copied " + copied + " source PNG(s), skipped " + skipped + ".");
        }

        static bool LooksLikePng(string absPath)
        {
            try
            {
                using (var fs = File.OpenRead(absPath))
                {
                    var head = new byte[PngMagic.Length];
                    if (fs.Read(head, 0, head.Length) != head.Length) return false;
                    for (int i = 0; i < PngMagic.Length; i++)
                        if (head[i] != PngMagic[i]) return false;
                    return true;
                }
            }
            catch { return false; }
        }

        static void WriteAttribution()
        {
            const string text =
                "Sci Fi Game UI Collection FREE Version\n" +
                "Author: SunGraphica\n" +
                "Licence: Creative Commons Attribution 4.0 International (CC BY 4.0)\n" +
                "         https://creativecommons.org/licenses/by/4.0/\n" +
                "Source and licence of record:\n" +
                "         https://sungraphica.itch.io/sci-fi-game-ui-collection-free-version\n" +
                "\n" +
                "Required credit, verbatim: SunGraphica\n" +
                "\n" +
                "The PNGs in this folder are derived from that pack (White variants only;\n" +
                "Let Gravity Wait tints them to its own accent colour at runtime). They are committed\n" +
                "rather than gitignored because the source is a manual download with no\n" +
                "scriptable URL and cannot be re-fetched by the forge. See THIRD_PARTY.md.\n" +
                "\n" +
                "This file is generated by Tarsiege.EditorBuild.UiSkinForge.\n";

            string path = OutDir + "ATTRIBUTION.txt";
            File.WriteAllText(Forge.ToAbsolute(path), text);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            Forge.Ok(path);
        }

        // =================================================================== manifest

        static void ScanCommittedArt()
        {
            var entries = new List<SkinEntry>();

            foreach (var def in Defs)
            {
                string assetPath = OutDir + def.OutName + ".png";
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);

                // A PNG Unity refuses to decode loads as null, and a zero-size one draws
                // nothing. Both are silent at runtime, so assert here.
                if (tex == null || tex.width <= 0 || tex.height <= 0) continue;

                // A slice wider than the texture produces a smeared frame that still
                // renders — the same fails-but-looks-fine signature this forge guards
                // against everywhere else.
                if (def.Slice.x + def.Slice.y >= tex.width || def.Slice.z + def.Slice.w >= tex.height)
                {
                    Debug.LogWarning("[Forge] UiSkin: 9-slice borders for " + def.Role
                                     + " exceed the texture (" + tex.width + "x" + tex.height
                                     + "); entry dropped. Fix the row in UiSkinForge.Defs.");
                    continue;
                }

                entries.Add(new SkinEntry
                {
                    role = def.Role,
                    resourceKey = TarsiegePaths.UiSkinDir + def.OutName,
                    slice = def.Slice,
                    width = tex.width,
                    height = tex.height,
                });
            }

            bool hasAttribution = File.Exists(Forge.ToAbsolute(AttributionFile));
            if (entries.Count > 0 && !hasAttribution)
            {
                // Art without its CC-BY notice must never ship. Treat it as no skin rather
                // than as a working one.
                Debug.LogError("[Forge] UiSkin: skin art is present but " + AttributionFile
                               + " is missing. Refusing to publish the manifest — re-run "
                               + "ForgeUiSkin with the source archive staged.");
                entries.Clear();
            }

            var manifest = ScriptableObject.CreateInstance<UiSkinManifest>();
            manifest.name = "SkinManifest";
            manifest.entries = entries.ToArray();
            manifest.available = entries.Count > 0;
            Forge.CreateAsset(manifest, "Assets/Resources/" + TarsiegePaths.UiSkinManifest + ".asset");

            Debug.Log("[Forge] UiSkin: manifest published with " + entries.Count
                      + " entr(ies); available=" + manifest.available + ".");
        }
    }
}
