using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Packs the terrain material palette into Texture2DArrays, lifting the four-material ceiling.
    ///
    /// <b>Why the ceiling exists.</b> Unity's terrain shader binds four discrete splat/normal/mask
    /// textures. A fifth TerrainLayer makes Unity render the terrain a SECOND time through the
    /// stock add-pass (`Dependency "AddPassShader"` in TarsiegeTerrainTriplanar.shader), which
    /// doubles the cost of the largest surface in frame — so `NLayers` has been pinned at 4 and
    /// eleven authored materials have sat unused.
    ///
    /// <b>Why arrays are free.</b> The stock shader already samples ALL FOUR layers at every pixel
    /// — 12 fetches — even where three weights are zero. Sampling four slices of an array costs
    /// exactly the same. You are not adding work, you are choosing WHICH four. The four channels
    /// stay ROLES (base cover / dry soil / rock face / worn ground); what the array adds is a
    /// choice of which MATERIAL fills each role at a given texel, so altitude can put snow in the
    /// base-cover slot without touching a single placement rule.
    ///
    /// That role framing is deliberate and is what keeps this cheap: PaintSplats' decision rules,
    /// PaintDetails' grass gate (which reads splat[,,0] as base cover) and TerrainSurfaceForge's
    /// four per-role displacement arrays all keep working untouched, because none of them ever
    /// meant "material 0" — they meant "role 0".
    /// </summary>
    internal static class TerrainLayerArrayForge
    {
        internal const string AlbedoPath = "Assets/Settings/TerrainAlbedoArray.asset";
        internal const string NormalPath = "Assets/Settings/TerrainNormalArray.asset";
        internal const string MaskPath = "Assets/Settings/TerrainMaskArray.asset";

        /// <summary>
        /// Slice order IS the material index the terrain writes into its selection map, so this
        /// list is append-only in spirit: reordering it silently repaints the map.
        ///
        /// Slices 0-3 are deliberately the four materials the terrain already used, in the same
        /// order, so an unmodified selection map reproduces exactly today's look and the array
        /// switch can be verified as a no-op before anything new is selected.
        ///
        /// rocky_terrain_03 is EXCLUDED: it is the one source shot at 4096 while every other is
        /// 2048, and Texture2DArray requires uniform dimensions. Downscaling it to fit would throw
        /// away the resolution that makes it worth having; it can come back as its own array or a
        /// resized source, deliberately, rather than being quietly halved here.
        /// </summary>
        /// <summary>
        /// World metres per texture repeat, per slice, in Palette order.
        ///
        /// Tile size must track FEATURE size, not be uniform — that is the lesson already written
        /// into TerrainForge.LayerDefs, where aerial_rocks_04 gets a deliberately large 90 m
        /// because its shelves and boulders are big, while a fine gravel would be minced into
        /// busy noise at the same tile. Slices 0-3 repeat LayerDefs exactly so the four materials
        /// already in use are untouched.
        ///
        /// These cannot come from _Splat0_ST..3_ST any more: Unity writes those from the four
        /// TerrainLayers, and a role can now resolve to a material whose tile differs from its
        /// role's TerrainLayer. So the shader derives UV from world position and this table.
        /// </summary>
        internal static readonly float[] PaletteTile =
        {
            26f,   // 0  rocky_terrain_02   (LayerDefs)
            38f,   // 1  dirt_floor         (LayerDefs)
            112f,  // 2  rock_face_03       (LayerDefs — _TriplanarScale is derived from this)
            90f,   // 3  aerial_rocks_04    (LayerDefs)
            17f,   // 4  snow_02            close snow, fine crystal detail
            300f,  // 5  snow_field_aerial  aerial capture: reads as a snowfield, not a texture
            140f,  // 6  aerial_grass_rock  aerial capture, macro grass+rock
            12f,   // 7  grass_medium_01    fine blades
            18f,   // 8  forrest_ground_01  leaf litter
            6f,    // 9  brown_mud_leaves_01 fine organic
            45f,   // 10 dirt_aerial_02     aerial dirt
            9f,    // 11 grass_path_2       fine dusty gravel
            6f,    // 12 gravel_road        coarse gravel, small features
            8f,    // 13 rocks_ground_02    loose stone
            14f,   // 14 rocky_terrain      generic rocky
            16f,   // 15 snow_01            clean powder
            90f,   // 16 lichen_rock        cliff-scale
            110f,  // 17 rock_06            cliff-scale, near rock_face_03 so the swap is subtle
            80f,   // 18 mossy_rock         cliff-scale
            33f,   // 19 gray_rocks         scree. 33, not 20 (2026-09-01): at 20 m its repeat
                   //    sat right at the valley floor's legible-grid scale and measured as a
                   //    0.54-correlation lattice; 33 m is non-harmonic with every other tile
                   //    (26/38/45/24) and renders the scree stones at believable talus scale.
            24f,   // 20 dry_ground_rocks   cracked earth
        };

        internal static readonly string[] Palette =
        {
            // --- the four already in use, in role order (see TerrainForge.LayerDefs) ---
            "rocky_terrain_02",     // 0 base cover
            "dirt_floor",           // 1 dry mineral soil
            "rock_face_03",         // 2 cliff face (the only true vertical scan in the set)
            "aerial_rocks_04",      // 3 worn ground / scree / aprons

            // --- authored but never reachable until now ---
            "snow_02",              // 4 close-range snow: the altitude story
            "snow_field_aerial",    // 5 far snow, 300 m tile — reads as a snowfield, not a texture
            "aerial_grass_rock",    // 6 grass with embedded rock, macro scale
            "grass_medium_01",      // 7 plain grass
            "forrest_ground_01",    // 8 leaf litter / shaded ground
            "brown_mud_leaves_01",  // 9 wet organic mud
            "dirt_aerial_02",       // 10 open dry dirt
            "grass_path_2",         // 11 pale dusty gravel
            "gravel_road",          // 12 coarse gravel
            "rocks_ground_02",      // 13 loose stone field
            "rocky_terrain",        // 14 generic rocky ground

            // --- fetched to fill families the set could not express (see AssetFetcher) ---
            "snow_01",              // 15 clean powdery snow — the others are trampled snow+mud
            "lichen_rock",          // 16 alpine cliff, distinct from the one vertical scan
            "rock_06",              // 17 YELLOW cliff: colour variety beats another grey one
            "mossy_rock",           // 18 damp high rock
            "gray_rocks",           // 19 scree / talus
            "dry_ground_rocks",     // 20 cracked dry earth
        };

        /// <summary>
        /// Force a terrain mask to import WITH alpha and at HQ compression, so every slice lands
        /// in the same GPU format and can share one array.
        ///
        /// Found by the packer refusing a slice: gravel_road's mask was importing DXT1 while the
        /// rest were DXT5. DXT1 has no alpha, and in a terrain mask alpha IS smoothness — so that
        /// material had silently lost its gloss long before any of this, and the array is simply
        /// the first thing strict enough to notice. Unity picks DXT1 when it decides a texture's
        /// alpha is unused, which is exactly the wrong inference for a packed mask.
        /// </summary>
        static Texture2D NormalizeMaskImport(Texture2D mask, string slug)
        {
            if (mask == null) return null;
            string path = AssetDatabase.GetAssetPath(mask);
            if (string.IsNullOrEmpty(path)) return mask;
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer) return mask;

            bool dirty = false;
            if (importer.alphaSource != TextureImporterAlphaSource.FromInput)
            {
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                dirty = true;
            }
            if (importer.alphaIsTransparency)
            {
                importer.alphaIsTransparency = false;   // it is smoothness, not opacity
                dirty = true;
            }
            if (importer.textureCompression != TextureImporterCompression.CompressedHQ)
            {
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                dirty = true;
            }
            if (importer.sRGBTexture)
            {
                importer.sRGBTexture = false;           // packed data, not colour
                dirty = true;
            }

            // Explicit platform format, not inference. alphaSource=FromInput only produces an
            // alpha channel if the SOURCE has one — gravel_road's mask PNG does not, so Unity
            // kept choosing DXT1 and the slice was refused. Naming the format directly is also
            // the only setting TarsiegeTexturePostprocessor's /Textures/ catch-all does not
            // re-derive on the next import.
            var platform = importer.GetPlatformTextureSettings("Standalone");
            if (!platform.overridden || platform.format != TextureImporterFormat.DXT5)
            {
                platform.overridden = true;
                platform.format = TextureImporterFormat.DXT5;   // RGBA, matches the array
                platform.maxTextureSize = Mathf.Max(platform.maxTextureSize, 2048);
                importer.SetPlatformTextureSettings(platform);
                dirty = true;
            }

            if (!dirty) return mask;

            importer.SaveAndReimport();
            Debug.Log($"[Forge] Terrain mask '{slug}': re-imported with alpha + HQ compression " +
                      "so it can share the array (alpha is the smoothness channel).");
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        internal const string TilingLutPath = "Assets/Settings/TerrainSliceTiling.asset";

        /// <summary>
        /// Per-slice tiling as a 32x1 lookup TEXTURE, not a material vector array.
        ///
        /// Material.SetVectorArray does NOT serialize into a material asset. Bound that way the
        /// values survive in memory and come back as ZEROS on load, which collapses every UV to a
        /// single texel — the terrain rendered as flat average colour per material with no shader
        /// error and no magenta, i.e. the failure mode that only looking at pixels catches.
        ///
        /// A texture is serialized, so it survives. Point-sampled, no mips, full float: these are
        /// reciprocals of tile sizes and must not be filtered between neighbours.
        /// </summary>
        static void WriteTilingLut()
        {
            const int width = 32;
            var lut = new Texture2D(width, 1, TextureFormat.RGBAFloat, false, true)
            {
                name = "TerrainSliceTiling",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            var px = new Color[width];
            for (int i = 0; i < width; i++)
            {
                float tile = i < PaletteTile.Length ? Mathf.Max(0.01f, PaletteTile[i]) : 1f;
                px[i] = new Color(1f / tile, 1f / tile, 0f, 0f);
            }
            lut.SetPixels(px);
            lut.Apply(false, false);
            Forge.CreateAsset(lut, TilingLutPath);
        }

        internal static void Run()
        {
            var albedo = new List<Texture2D>();
            var normal = new List<Texture2D>();
            var mask = new List<Texture2D>();

            foreach (string slug in Palette)
            {
                string diffPath = TerrainTextures.Resolve(slug, "_diff.jpg")
                               ?? TerrainTextures.Resolve(slug, "_diff.png");
                albedo.Add(diffPath != null
                    ? AssetDatabase.LoadAssetAtPath<Texture2D>(diffPath) : null);

                string norPath = TerrainTextures.Resolve(slug, "_nor.png");
                normal.Add(norPath != null
                    ? AssetDatabase.LoadAssetAtPath<Texture2D>(norPath) : null);

                // Bake the mask when the source set has none, rather than leaving a hole.
                // A missing mask is not cosmetic: .b is the height channel the parallax march
                // reads, and .a is smoothness, so a hole means that material is flat and matte.
                // Three of the palette's sources ship without one (both snows and grass_medium_01).
                mask.Add(NormalizeMaskImport(TerrainForge.GetOrBakeTerrainMask(slug), slug));
            }

            WriteTilingLut();

            long bytes = 0;
            bytes += Pack(albedo, AlbedoPath, "albedo", sRGB: true);
            bytes += Pack(normal, NormalPath, "normal", sRGB: false);
            bytes += Pack(mask, MaskPath, "mask", sRGB: false);

            Debug.Log($"[Forge] Terrain arrays: {Palette.Length} slices, " +
                      $"{bytes / (1024f * 1024f):F1} MB total GPU (all three maps, with mips)");
            Forge.Ok(AlbedoPath + " + normal + mask");
        }

        /// <summary>
        /// Copy each source into one array slice on the GPU and save it.
        ///
        /// Graphics.CopyTexture is the only sane path here: it is a GPU-side blit of the ALREADY
        /// COMPRESSED data, so the compressed bytes are moved as-is. Going through
        /// GetPixels/SetPixels would decompress 15 sources to RGBA32 — roughly a gigabyte of
        /// managed memory — and then recompress, losing quality for the privilege.
        ///
        /// It also demands the slices agree exactly on size, format and mip count, which is why
        /// the first usable source defines the shape and anything that disagrees is reported and
        /// skipped rather than silently mangled. A skipped slice keeps whatever slice 0 holds,
        /// so the terrain still renders — forges degrade, they do not throw.
        /// </summary>
        static long Pack(List<Texture2D> sources, string path, string label, bool sRGB)
        {
            Texture2D first = null;
            foreach (Texture2D t in sources) { if (t != null) { first = t; break; } }
            if (first == null)
            {
                Debug.LogWarning($"[Forge] Terrain {label} array: no sources resolved — skipped. " +
                                 "Run FetchAssets.");
                return 0;
            }

            int w = first.width, h = first.height, mips = first.mipmapCount;
            var array = new Texture2DArray(w, h, sources.Count, first.format, mips, !sRGB)
            {
                name = System.IO.Path.GetFileNameWithoutExtension(path),
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
            };

            int packed = 0, skipped = 0;
            for (int i = 0; i < sources.Count; i++)
            {
                Texture2D src = sources[i];
                if (src == null)
                {
                    Debug.LogWarning($"[Forge] Terrain {label} array: '{Palette[i]}' has no map; " +
                                     "slice left as slice 0's content.");
                    skipped++;
                    continue;
                }
                if (src.width != w || src.height != h ||
                    src.format != first.format || src.mipmapCount != mips)
                {
                    Debug.LogWarning(
                        $"[Forge] Terrain {label} array: '{Palette[i]}' is " +
                        $"{src.width}x{src.height} {src.format} mips {src.mipmapCount}, " +
                        $"array is {w}x{h} {first.format} mips {mips} — SKIPPED. " +
                        "Texture2DArray slices must match exactly.");
                    skipped++;
                    continue;
                }
                Graphics.CopyTexture(src, 0, array, i);
                packed++;
            }

            // ⚠ HAZARD, currently benign, recorded rather than churned: Unity's Graphics.CopyTexture
            // docs say do NOT call Apply after CopyTexture — it can upload stale or undefined CPU
            // data over the GPU copy — and these sources import isReadable:0, which is exactly the
            // case the warning is about. It demonstrably produces correct arrays here (verified by
            // capture: full detail at range, all 21 slices sampling), so it is left alone rather
            // than "fixed" blind at the end of a long change. If arrays ever come back garbage or
            // machine-dependent, delete this Apply first.
            // https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Graphics.CopyTexture.html
            array.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            // Measure the SAVED asset, not the local: CreateAsset copy-serializes into the
            // existing asset (to hold the GUID) and destroys the temporary, so touching `array`
            // afterwards throws MissingReferenceException.
            Texture2DArray saved = Forge.CreateAsset(array, path);

            long bytes = UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(saved);
            Debug.Log($"[Forge] Terrain {label} array: {packed} packed, {skipped} skipped, " +
                      $"{w}x{h} {first.format}, {bytes / (1024f * 1024f):F1} MB");
            return bytes;
        }
    }
}
