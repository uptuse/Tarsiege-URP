using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using Debug = UnityEngine.Debug;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Shared Assets/-relative locations of the fetched FPSSample character content.
    /// Referenced by CharacterFetch (copy), TarsiegeCharacterPostprocessor (import
    /// rules) and CharacterForge (materials / controllers / prefabs).
    /// </summary>
    internal static class CharacterPaths
    {
        internal const string Root = "Assets/ThirdParty/FPSSample/";
        internal const string ModelDir = Root + "Models/Terraformer/";
        internal const string WeaponModelDir = Root + "Models/Weapons/";
        internal const string CharTexDir = Root + "Textures/Character/";
        internal const string WeaponTexDir = Root + "Textures/Weapons/";
        internal const string TpClipDir = Root + "Anim/TP/Clips/";
        internal const string FpClipDir = Root + "Anim/FP/Clips/";

        internal const string CharacterFbx = ModelDir + "Terraformer_A.fbx";
        internal const string ArmsFbx = ModelDir + "Terraformer_A--FirstPerson.fbx";
        internal const string WeaponA1P = WeaponModelDir + "Terraformer_Weapon_A_1P.fbx";
        internal const string WeaponA3P = WeaponModelDir + "Terraformer_Weapon_A_3P.fbx";
        internal const string Sniper1P = WeaponModelDir + "Terraformer_Weapon_A_1P--Sniper.fbx";
        internal const string Sniper3P = WeaponModelDir + "Terraformer_Weapon_A_3P--Sniper.fbx";
    }

    /// <summary>
    /// The Sci-Fi Trooper Man v3 character — the model actually worn by the player.
    /// Vendored into the repo (not fetched like the FPSSample content), so these
    /// paths are simply where the FBX and its four-map texture set live.
    ///
    /// The rig is a stock Unreal mannequin skeleton (root/pelvis/spine_01..03/
    /// neck_01/head/clavicle_*/upperarm_*/lowerarm_*/hand_*/thigh_*/calf_*/foot_*/
    /// ball_* plus twist, "Muscle" and ik_* helpers). Unity's humanoid auto-mapper
    /// reads those names, so the FPSSample clips — which stay the animation source —
    /// retarget onto it through the humanoid avatar. Proportions match the
    /// Terraformer closely enough to swap 1:1: hips sit at 0.985 m against the
    /// Terraformer's 0.989 m, so no import scale factor is applied.
    /// </summary>
    internal static class TrooperPaths
    {
        internal const string Root = "Assets/ThirdParty/SciFiTrooper/";
        internal const string ModelDir = Root + "Models/";
        internal const string TexDir = Root + "Textures/";

        internal const string CharacterFbx = ModelDir + "SK_SciFiTrooperManV3.fbx";
        internal const string TexPrefix = TexDir + "T_SciFiTrooperV3_";

        /// <summary>FBX material slot name -> forged HDRP material, per the asset's own split.</summary>
        internal const string TopSlot = "03 - Default";
        internal const string BottomSlot = "02 - Default";
    }

    /// <summary>
    /// FaxLab3D Sci-Fi Robot Characters Pack — the source of the three armor-tier
    /// bodies. Note the pack's own naming asymmetry, which is easy to get wrong:
    /// the base (unpainted) variant is material "M_&lt;Char&gt;" with NO suffix, but
    /// prefab "&lt;Char&gt;_Base" WITH one. Colour variants are suffixed on both.
    /// Also, M_UtilityBot_Black does not exist even though UtilityBot_Black.prefab
    /// does — a vendor inconsistency, harmless here since UtilityBot is not a tier.
    /// </summary>
    internal static class RobotPaths
    {
        internal const string Root = "Assets/FaxLab3D/SciFiRobotCharactersPack/";
        internal const string ModelDir = Root + "Models/";
        internal const string MatDir = Root + "Materials/";
        internal const string PrefabDir = Root + "Prefabs/";
        internal const string AnimDir = Root + "Animation/";

        internal static string Fbx(string character) =>
            ModelDir + "SK_" + character + ".fbx";

        /// <summary>Pass an empty/null colour for the unpainted base material.</summary>
        internal static string Mat(string character, string color) =>
            MatDir + "M_" + character +
            (string.IsNullOrEmpty(color) || color == "Base" ? "" : "_" + color) + ".mat";
    }

    /// <summary>
    /// Pipeline step FetchCharacter: sparse git clone (blob-filtered) of the Unity
    /// FPSSample repo + anonymous Git LFS pull of just the Terraformer character,
    /// 1P arms, FP/TP animation clips and Terraformer_Weapon_A/Sniper models with
    /// their source textures, staged OUTSIDE Assets at ThirdPartyStaging/FPSSample,
    /// then copied into Assets/ThirdParty/FPSSample (with the Unity Companion
    /// License). Idempotent: existing staged/copied files are skipped. Degrades
    /// gracefully — any network/tool failure logs a warning and returns without
    /// throwing, so the pipeline continues and PrefabForge keeps the capsule body.
    /// </summary>
    internal static class CharacterFetch
    {
        const string RepoUrl = "https://github.com/Unity-Technologies/FPSSample.git";

        static string StagingDir =>
            Path.Combine(Forge.ProjectRoot, "ThirdPartyStaging", "FPSSample");

        static readonly string[] SparseDirs =
        {
            "Assets/Models/Characters/Terraformer",
            "Assets/Models/Weapons/Terraformer_Weapon_A",
            "Assets/Models/Weapons/Terraformer_Sniper_A",
            "Assets/Animation/Characters/Terraformer",
            "Assets/Animation/Characters/Terraformer_1P",
            "Assets/Textures/Characters/Terraformer_A",
            "Assets/Textures/Weapons/Terraformer_Weapon_A"
        };

        // Character texture sets to copy (prefix x suffix; missing combos skipped).
        static readonly string[] CharTexPrefixes =
            { "Body", "Head", "Helmet", "Backpack", "Hair", "Eye", "Teeth", "Firstperson" };
        static readonly string[] CharTexSuffixes =
            { "Albedo", "Normal", "Mask_map", "Emissive" };

        static readonly string[] WeaponTexPrefixes = { "", "Container_A_", "Glass_A_", "Liquids_A_" };
        static readonly string[] WeaponTexSuffixes = { "BaseColor_A", "Normals", "MaskMap" };

        internal static void Run()
        {
            try
            {
                if (!EnsureStaged())
                {
                    Debug.LogWarning("[Forge] FetchCharacter: staging incomplete — character " +
                                     "content skipped (capsule body fallback stays).");
                    return;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] FetchCharacter: staging failed (skipped, non-fatal): " + e.Message);
                return;
            }

            try
            {
                CopyIntoAssets();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] FetchCharacter: copy into Assets failed (non-fatal): " + e.Message);
            }
        }

        // ------------------------------------------------------------------ staging

        /// <summary>True when the staging clone holds real (LFS-smudged) content.</summary>
        static bool EnsureStaged()
        {
            if (StagingLooksComplete())
            {
                Debug.Log("[Forge] FetchCharacter: staging already complete at " + StagingDir);
                return true;
            }

            if (!Directory.Exists(Path.Combine(StagingDir, ".git")))
            {
                Directory.CreateDirectory(StagingDir);
                if (!RunGit("clone --depth 1 --filter=blob:none --sparse " + RepoUrl + " .",
                        StagingDir, timeoutMinutes: 20))
                    return false;
            }

            if (!RunGit("sparse-checkout set " + string.Join(" ", SparseDirs),
                    StagingDir, timeoutMinutes: 20))
                return false;

            if (!RunGit("lfs install --local", StagingDir, timeoutMinutes: 2))
            {
                Debug.LogWarning("[Forge] FetchCharacter: git-lfs unavailable — cannot smudge " +
                                 "large files. Install git-lfs (brew install git-lfs) and re-run.");
                return false;
            }

            // Anonymous LFS pull (verified working against this repo). A blob:none
            // clone makes the LFS scanner warn about pruned blobs; files still smudge,
            // so verify by content below rather than by exit code alone.
            RunGit("lfs pull", StagingDir, timeoutMinutes: 45);

            return StagingLooksComplete();
        }

        /// <summary>Key files exist and are real content, not ~130-byte LFS pointers.</summary>
        static bool StagingLooksComplete()
        {
            return StagedFileOk("Assets/Models/Characters/Terraformer/Terraformer_A.fbx", 1_000_000) &&
                   StagedFileOk("Assets/Models/Characters/Terraformer/Terraformer_A--FirstPerson.fbx", 100_000) &&
                   StagedFileOk("Assets/Models/Weapons/Terraformer_Weapon_A/Terraformer_Weapon_A_3P.fbx", 100_000) &&
                   StagedFileOk("Assets/Animation/Characters/Terraformer/Clips/Stand--Idle.anim.fbx", 50_000) &&
                   StagedFileOk("Assets/Animation/Characters/Terraformer_1P/Clips/Firstperson--Idle.anim.fbx", 10_000) &&
                   StagedFileOk("Assets/Textures/Characters/Terraformer_A/Terraformer_A_Body_Albedo.tif", 1_000_000) &&
                   File.Exists(Path.Combine(StagingDir, "LICENSE.md"));
        }

        static bool StagedFileOk(string rel, long minBytes)
        {
            string abs = Path.Combine(StagingDir, rel.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(abs) && new FileInfo(abs).Length >= minBytes;
        }

        /// <summary>Run git with args; logs output; false on failure/missing binary.</summary>
        static bool RunGit(string args, string workDir, int timeoutMinutes)
        {
            foreach (string git in new[]
                     { "git", "/opt/homebrew/bin/git", "/usr/local/bin/git", "/usr/bin/git" })
            {
                try
                {
                    var psi = new ProcessStartInfo(git, args)
                    {
                        WorkingDirectory = workDir,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                    // Batchmode Unity may not inherit a brew-aware PATH; git-lfs needs it.
                    string path = psi.EnvironmentVariables.ContainsKey("PATH")
                        ? psi.EnvironmentVariables["PATH"] : "";
                    psi.EnvironmentVariables["PATH"] =
                        path + ":/opt/homebrew/bin:/usr/local/bin:/usr/bin";

                    using (var p = Process.Start(psi))
                    {
                        string stdout = p.StandardOutput.ReadToEnd();
                        string stderr = p.StandardError.ReadToEnd();
                        if (!p.WaitForExit(timeoutMinutes * 60 * 1000))
                        {
                            try { p.Kill(); } catch { /* already gone */ }
                            Debug.LogWarning("[Forge] git " + args + " timed out after " +
                                             timeoutMinutes + " min.");
                            return false;
                        }
                        Debug.Log("[Forge] git " + args + " (exit " + p.ExitCode + ")\n" +
                                  Tail(stdout) + Tail(stderr));
                        return p.ExitCode == 0;
                    }
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // Binary not found at this candidate path; try the next one.
                }
            }
            Debug.LogWarning("[Forge] git executable not found — character fetch skipped.");
            return false;
        }

        static string Tail(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string[] lines = s.Split('\n');
            int n = Math.Min(lines.Length, 8);
            return string.Join("\n", lines, lines.Length - n, n) + "\n";
        }

        // --------------------------------------------------------------------- copy

        static void CopyIntoAssets()
        {
            string stagedChar = "Assets/Models/Characters/Terraformer/";
            string stagedWeap = "Assets/Models/Weapons/Terraformer_Weapon_A/";
            string stagedCharTex = "Assets/Textures/Characters/Terraformer_A/";
            string stagedWeapTex = "Assets/Textures/Weapons/Terraformer_Weapon_A/";
            string stagedTp = "Assets/Animation/Characters/Terraformer/Clips/";
            string stagedFp = "Assets/Animation/Characters/Terraformer_1P/Clips/";

            // License first — required by the Unity Companion License.
            Copy("LICENSE.md", CharacterPaths.Root + "LICENSE.md");

            // Textures before models so materials find real maps on first import.
            // Source TIFFs run up to 268 MB (4K 16-bit) — downscale to 2048 PNG via
            // macOS sips where possible; fall back to a raw copy.
            foreach (string prefix in CharTexPrefixes)
                foreach (string suffix in CharTexSuffixes)
                {
                    string name = "Terraformer_A_" + prefix + "_" + suffix;
                    CopyTexture(stagedCharTex + name + ".tif", CharacterPaths.CharTexDir, name);
                }
            foreach (string prefix in WeaponTexPrefixes)
                foreach (string suffix in WeaponTexSuffixes)
                {
                    string name = "Terraformer_Weapon_A_" + prefix + suffix;
                    CopyTexture(stagedWeapTex + name + ".tif", CharacterPaths.WeaponTexDir, name);
                }

            // Main character FBX FIRST + synchronous import: TP clips copy their
            // avatar from it (postprocessor), so it must exist before any clip imports.
            Copy(stagedChar + "Terraformer_A.fbx", CharacterPaths.CharacterFbx);
            AssetDatabase.ImportAsset(CharacterPaths.CharacterFbx, ImportAssetOptions.ForceUpdate);

            Copy(stagedChar + "Terraformer_A--FirstPerson.fbx", CharacterPaths.ArmsFbx);

            Copy(stagedWeap + "Terraformer_Weapon_A_1P.fbx", CharacterPaths.WeaponA1P);
            Copy(stagedWeap + "Terraformer_Weapon_A_3P.fbx", CharacterPaths.WeaponA3P);
            Copy(stagedWeap + "Terraformer_Weapon_A_1P--Sniper.fbx", CharacterPaths.Sniper1P);
            Copy(stagedWeap + "Terraformer_Weapon_A_3P--Sniper.fbx", CharacterPaths.Sniper3P);

            // Animation clips: top-level Clips/ only (Sequences/ = menu cinematics).
            CopyClips(stagedTp, CharacterPaths.TpClipDir);
            CopyClips(stagedFp, CharacterPaths.FpClipDir);

            AssetDatabase.Refresh();
            Debug.Log("[Forge] FetchCharacter: FPSSample Terraformer content copied to " +
                      CharacterPaths.Root);
        }

        static void CopyClips(string stagedRelDir, string destAssetDir)
        {
            string absDir = Path.Combine(StagingDir,
                stagedRelDir.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(absDir))
            {
                Debug.LogWarning("[Forge] FetchCharacter: missing staged clip dir " + stagedRelDir);
                return;
            }
            var files = new List<string>(Directory.GetFiles(absDir, "*.fbx"));
            files.Sort(StringComparer.Ordinal);
            foreach (string abs in files)
                CopyAbs(abs, destAssetDir + Path.GetFileName(abs));
        }

        static void Copy(string stagedRel, string destAssetPath, bool optional = false)
        {
            string abs = Path.Combine(StagingDir,
                stagedRel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(abs))
            {
                if (!optional)
                    Debug.LogWarning("[Forge] FetchCharacter: staged file missing: " + stagedRel);
                return;
            }
            CopyAbs(abs, destAssetPath);
        }

        /// <summary>
        /// Copy a staged source texture to destDir/baseName.png (sips-downscaled to
        /// 2048) or .tif (raw fallback / already small). Skips when either exists.
        /// </summary>
        static void CopyTexture(string stagedRel, string destDirAsset, string baseName)
        {
            string abs = Path.Combine(StagingDir,
                stagedRel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(abs)) return; // not every prefix has every suffix

            string pngDest = destDirAsset + baseName + ".png";
            string tifDest = destDirAsset + baseName + ".tif";
            if (ExistsNonEmpty(pngDest) || ExistsNonEmpty(tifDest)) return;

            const long smallEnough = 8 * 1024 * 1024;
            if (new FileInfo(abs).Length > smallEnough && TrySipsConvert(abs, Forge.ToAbsolute(pngDest)))
            {
                Forge.Ok(pngDest + " (sips 2048)");
                return;
            }
            CopyAbs(abs, tifDest);
        }

        static bool ExistsNonEmpty(string assetPath)
        {
            string abs = Forge.ToAbsolute(assetPath);
            return File.Exists(abs) && new FileInfo(abs).Length > 0;
        }

        static bool TrySipsConvert(string srcAbs, string destAbs)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destAbs));
                var psi = new ProcessStartInfo("/usr/bin/sips",
                    "-s format png --resampleHeightWidthMax 2048 \"" + srcAbs +
                    "\" --out \"" + destAbs + "\"")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(120_000)) { try { p.Kill(); } catch { } return false; }
                    return p.ExitCode == 0 && File.Exists(destAbs) &&
                           new FileInfo(destAbs).Length > 0;
                }
            }
            catch
            {
                return false; // non-macOS or sips missing — raw copy fallback
            }
        }

        static void CopyAbs(string srcAbs, string destAssetPath)
        {
            string destAbs = Forge.ToAbsolute(destAssetPath);
            if (File.Exists(destAbs) && new FileInfo(destAbs).Length > 0)
                return; // idempotent — already copied
            Directory.CreateDirectory(Path.GetDirectoryName(destAbs));
            File.Copy(srcAbs, destAbs, overwrite: false);
            Forge.Ok(destAssetPath);
        }
    }
}
