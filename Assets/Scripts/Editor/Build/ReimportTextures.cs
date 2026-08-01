using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Repairs textures whose import settings have drifted from the rules in
    /// TarsiegeTexturePostprocessor.
    ///
    /// Drift is the normal case, not the exception: an AssetPostprocessor only governs
    /// files imported AFTER it compiled, so a texture that lands in the same change as
    /// the rule describing it — or before that rule existed at all — gets stock
    /// settings and nothing says a word. Normals import as colour, mask maps stay sRGB
    /// and gamma-crush their metallic channel into looking like plastic, oversized
    /// sources get clamped. The material still builds and the model still renders; it
    /// just quietly looks wrong.
    ///
    /// This used to force-reimport Assets/Textures and nothing else, which missed
    /// every vendored set under Assets/ThirdParty/&lt;pack&gt;/Textures/ — where both
    /// character sets live — and had to be remembered and run by hand. Sweep() now
    /// re-runs the rules over any governed texture and reimports only the ones that
    /// actually changed, cheap enough that CharacterForge calls it on every forge.
    /// </summary>
    public static class ReimportTextures
    {
        /// <summary>Pipeline step: audit and repair every texture in the project.</summary>
        public static void Run()
        {
            try
            {
                int fixedUp = Sweep(null, "project");
                AssetDatabase.SaveAssets();
                Debug.Log("[Forge] OK texture import audit — " + fixedUp + " repaired.");
                EditorApplication.Exit(0);
            }
            catch (System.Exception e)
            {
                Debug.LogError("[Forge] ReimportTextures failed: " + e);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Re-asserts the import rules over the given Assets/-relative folders
        /// (recursively), or over the whole project when <paramref name="assetDirs"/>
        /// is null. Returns how many textures had drifted and were reimported.
        /// </summary>
        internal static int Sweep(string[] assetDirs, string context)
        {
            List<string> paths = assetDirs == null ? AllTexturePaths() : PathsUnder(assetDirs);
            paths.Sort(System.StringComparer.Ordinal);

            int fixedUp = 0;
            foreach (string assetPath in paths)
            {
                if (!(AssetImporter.GetAtPath(assetPath) is TextureImporter ti)) continue;
                if (TarsiegeTexturePostprocessor.Matches(ti, assetPath,
                        out string before, out string after))
                    continue;

                ti.SaveAndReimport();
                fixedUp++;
                Debug.Log("[Forge] texture audit: reimported " + Path.GetFileName(assetPath) +
                          "  " + before + "  ->  " + after);
            }

            if (fixedUp > 0)
                Debug.LogWarning("[Forge] texture audit (" + context + "): " + fixedUp +
                                 " texture(s) had drifted from the import rules and were " +
                                 "reimported — they had been imported before " +
                                 "TarsiegeTexturePostprocessor governed them.");
            return fixedUp;
        }

        static List<string> AllTexturePaths()
        {
            var paths = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D"))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if (p.StartsWith("Assets/")) paths.Add(p);
            }
            return paths;
        }

        static List<string> PathsUnder(string[] assetDirs)
        {
            var paths = new List<string>();
            foreach (string dir in assetDirs)
            {
                string abs = Forge.ToAbsolute(dir);
                if (!Directory.Exists(abs)) continue;
                foreach (string file in Directory.GetFiles(abs, "*", SearchOption.AllDirectories))
                {
                    if (file.EndsWith(".meta", System.StringComparison.OrdinalIgnoreCase)) continue;
                    string rel = dir.TrimEnd('/') + "/" +
                                 Path.GetRelativePath(abs, file).Replace('\\', '/');
                    paths.Add(rel);
                }
            }
            return paths;
        }
    }
}
