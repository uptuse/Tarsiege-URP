using UnityEditor;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Import rules for fetched/baked textures:
    ///  _nor -> normal map; _arm/_rough/_ao -> linear (data) maps;
    ///  Terrain/Metal 2048, Hero/character 4096, Decals/VFX 1024; mips on; compressed.
    /// The vendored Sci-Fi Trooper set uses its own suffixes (_n / _RGBA) and gets the
    /// same treatment through the SciFiTrooper-scoped clauses below.
    ///
    /// The rules live in Apply() rather than in the callback, because a postprocessor
    /// only ever sees files imported AFTER it compiled — drop a texture into the
    /// project alongside the script that is supposed to govern it and Unity imports it
    /// with stock settings, silently. CharacterForge.ReimportTexturePass re-runs Apply
    /// over the character sets on every forge and reimports anything that drifted, so
    /// the rules hold no matter what order things landed in.
    /// </summary>
    public class TarsiegeTexturePostprocessor : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            Apply((TextureImporter)assetImporter, assetPath);
        }

        /// <summary>
        /// Writes the rules onto an importer. Safe to call on an already-imported
        /// texture — the caller reimports if anything actually changed.
        /// Returns false for paths these rules do not govern.
        /// </summary>
        internal static bool Apply(TextureImporter importer, string assetPath)
        {
            string path = assetPath.Replace('\\', '/');

            // The FaxLab robot pack authors its own import settings correctly and the
            // suffix rules below would get several of them WRONG — "_paintmask" does
            // not contain the substring "_mask", so Paintmask/Wearmask/Metallic/
            // Curvature would fall through to sRGB. Do not touch type or colour space.
            //
            // Resolution is already right too, and the .meta is misleading about it:
            // the legacy top-level maxTextureSize reads 2048, but that field does not
            // govern. DefaultTexturePlatform is 4096/CompressedHQ and the Standalone
            // block's 2048 has overridden:0, so it is inert — the pack genuinely
            // imports at 4096 BC7. Verified by reading Texture2D.width at runtime.
            //
            // So the two lines below are a pin, not a repair: they keep anything later
            // added under FaxLab3D at full resolution. Aniso is a real improvement
            // though — the vendor ships 1, and armour plate is exactly the grazing-
            // angle case anisotropic filtering exists for.
            if (path.StartsWith("Assets/FaxLab3D/"))
            {
                importer.maxTextureSize = 4096;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.anisoLevel = 8;
                return true;
            }

            if (!path.StartsWith("Assets/Textures/") && !path.Contains("/Textures/"))
                return false;

            string lower = path.ToLowerInvariant();

            // Sci-Fi Trooper naming: "<base>_n" normal, "<base>_RGBA" packed
            // metal/AO/smoothness (already in HDRP mask-map channel order),
            // "<base>_a" albedo, "<base>_emissive" emissive.
            bool trooper = lower.Contains("/scifitrooper/textures/");

            bool isNormal = lower.Contains("_nor") || (trooper && lower.Contains("_n."));
            // Note: "_tmask" does NOT match "_mask" (different substring), hence the
            // explicit entry. _disp/_height are displacement data, also linear.
            bool isDataMap = lower.Contains("_arm") || lower.Contains("_rough") ||
                             lower.Contains("_ao") || lower.Contains("_mask") ||
                             lower.Contains("_tmask") || lower.Contains("_disp") ||
                             lower.Contains("_height") ||
                             (trooper && lower.Contains("_rgba"));

            if (isNormal)
            {
                importer.textureType = TextureImporterType.NormalMap;
            }
            else if (isDataMap)
            {
                // Mask/AO/roughness are data, not colour. Left sRGB, the metallic and
                // AO channels get gamma-decoded on sample and mid-tones sink — armour
                // that should read as polished metal comes out looking like plastic.
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
            }

            if (lower.Contains("/textures/cliffs/"))
            {
                // Cap, not a target: AssetFetcher downloads 2K for most scans and 4K
                // only for the three that carry every wall placement in the cliff
                // ribbon. Leaving this at 2048 silently discarded that — the files
                // were 4K on disk and imported at half size, so the extra download
                // bought nothing. Poly Haven rates coastal_cliff_04 at 1.3 px/cm for
                // its 8K set, meaning 2K lands near 3 cm/texel, which is the softness
                // that shows when a player stands at the cliff.
                importer.maxTextureSize = 4096;
            }
            else if (lower.Contains("/textures/terrain/") || lower.Contains("/textures/metal/"))
            {
                importer.maxTextureSize = 2048;
            }
            else if (lower.Contains("/textures/hero/") || trooper)
            {
                // The player model is the closest thing to the camera in the game — in
                // 1P its arms fill a third of the screen — and this set ships at 4096.
                // The stock 2048 cap threw away half of it.
                importer.maxTextureSize = 4096;
            }
            else if (lower.Contains("/textures/decals/") || lower.Contains("/textures/vfx/"))
            {
                importer.maxTextureSize = 1024;
                if (!isNormal && !isDataMap)
                    importer.sRGBTexture = true;
            }

            importer.mipmapEnabled = true;
            // Aniso 8 (16 on terrain splats and cliff faces — both are viewed at
            // grazing angles all game, which is exactly the case anisotropic filtering
            // exists for); normals get the HQ compressor (BC-artifact bumps shimmer).
            importer.anisoLevel = lower.Contains("/textures/terrain/") ||
                                  lower.Contains("/textures/cliffs/") ? 16 : 8;
            importer.compressionQuality = 100;
            importer.textureCompression = isNormal
                ? TextureImporterCompression.CompressedHQ
                : TextureImporterCompression.Compressed;
            return true;
        }

        /// <summary>
        /// True when <paramref name="importer"/> already matches the rules — used by
        /// the forge to reimport only what actually drifted.
        /// </summary>
        internal static bool Matches(TextureImporter importer, string assetPath,
                                     out string before, out string after)
        {
            before = Describe(importer);
            Apply(importer, assetPath);
            after = Describe(importer);
            return before == after;
        }

        static string Describe(TextureImporter i) =>
            i.textureType + "|" + i.sRGBTexture + "|" + i.maxTextureSize + "|" +
            i.mipmapEnabled + "|" + i.anisoLevel + "|" + i.textureCompression + "|" +
            i.compressionQuality;
    }
}
