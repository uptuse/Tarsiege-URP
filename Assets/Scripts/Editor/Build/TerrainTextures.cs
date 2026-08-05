using System.IO;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Resolves terrain material maps across the two roots this project keeps them in.
    ///
    /// Why this exists: TerrainForge built its layers from ThirdParty while AssetFetcher
    /// downloaded into Assets/Textures, and the two sets are not identical. Three of the
    /// four painted slugs had a _diff/_nor/_arm under ThirdParty and their _disp under
    /// Assets/Textures only. TerrainForge saw no depth map and silently baked
    /// height = diffuse luminance into the mask map's B channel instead — which is what
    /// drives _TERRAIN_BLEND_HEIGHT and the shader's parallax pass. It looked like it
    /// worked. It did not.
    ///
    /// The fix is per-FILE resolution, not per-folder: a slug may legitimately have its
    /// colour under one root and its depth under the other. Every consumer must go
    /// through here so a slug can never again resolve differently in two places.
    /// </summary>
    internal static class TerrainTextures
    {
        /// <summary>Search order. First hit wins, per file.</summary>
        internal static readonly string[] Roots =
        {
            "Assets/ThirdParty/Textures/Terrain/",
            "Assets/Textures/Terrain/",
        };

        /// <summary>
        /// Asset path of one map for a slug (e.g. "_disp.png"), or null if no root has it.
        /// Checks the file system rather than the AssetDatabase: callers read these with
        /// Texture2D.LoadImage to bypass import settings, and an un-imported file is still
        /// perfectly readable that way.
        /// </summary>
        internal static string Resolve(string slug, string suffix)
        {
            for (int i = 0; i < Roots.Length; i++)
            {
                string path = Roots[i] + slug + "/" + slug + suffix;
                if (File.Exists(Forge.ToAbsolute(path))) return path;
            }
            return null;
        }

        /// <summary>
        /// Where derived maps for this slug are written (_tmask, _fallback). The root that
        /// already holds its source art, so bakes land beside what they were baked from;
        /// Roots[0] when the slug is absent everywhere.
        /// </summary>
        internal static string PrimaryDir(string slug)
        {
            for (int i = 0; i < Roots.Length; i++)
            {
                string dir = Roots[i] + slug + "/";
                if (Directory.Exists(Forge.ToAbsolute(dir))) return dir;
            }
            return Roots[0] + slug + "/";
        }

        /// <summary>
        /// True when this slug can contribute shape. Both the offline heightmap
        /// displacement and the per-pixel parallax pass read the depth map; without one a
        /// layer is visually flat no matter what amplitude it is given.
        /// </summary>
        internal static bool HasDepthMap(string slug) => Resolve(slug, "_disp.png") != null;
    }
}
