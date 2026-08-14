using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Downloads CC0 PolyHaven content (2K texture sets, one HDRI, optional rock FBX).
    /// Map URLs are discovered live via api.polyhaven.com/files/{slug} and extracted with
    /// a regex over the JSON blob. Every item is individually try/caught — a missing
    /// asset never fails the step (terrain has solid-color fallbacks downstream).
    /// </summary>
    internal static class AssetFetcher
    {
        /// <summary>
        /// Every slug must carry a _disp.png. Both the offline heightmap displacement and
        /// the shader's parallax pass read it; a layer without one is flat at any
        /// amplitude, and the mask bake silently substitutes diffuse luminance. Downloads
        /// skip files already present, so listing a slug only pulls what is missing.
        /// </summary>
        static readonly string[] TerrainSlugs =
        {
            // The four slugs TerrainForge.LayerDefs actually paints. Keep in sync.
            "rocky_terrain_02", "dirt_floor", "rock_face_03", "aerial_rocks_04",
            // The rest of the palette. No longer "legacy": TerrainLayerArrayForge packs all of
            // these into the terrain's Texture2DArrays, so any of them can fill a role.
            "aerial_grass_rock", "grass_path_2", "snow_02", "snow_field_aerial",
            "rocks_ground_02", "gravel_road", "rocky_terrain",
            "forrest_ground_01", "brown_mud_leaves_01",
            // Were on disk but NOT listed here, so nothing would ever complete them: both
            // arrived without a _disp.png (and grass_medium_01 without a mask). Listing them
            // makes FetchAssets pull the missing maps — Tools/terrain/disp_coverage.py is the
            // pre-flight that catches the gap, and a layer with no depth map is flat at any
            // amplitude because the mask bake silently substitutes diffuse luminance.
            "dirt_aerial_02", "grass_medium_01",
            // Chosen to fill MISSING FAMILIES, not to raise the count. The set above is 15 files
            // but only ~7 material families — four of them are variations on "rocky ground" —
            // so more rock scans would add tiling variety without adding information.
            //   snow_01          clean powdery snow; snow_02/snow_field_aerial are both trampled
            //                    snow-and-mud, so nothing in the set reads as fresh cover
            //   lichen_rock      alpine cliff character; rock_face_03 is the ONLY true vertical
            //                    scan in the whole set and every cliff in the map is it
            //   rock_06          a YELLOW cliff — colour variety is what actually breaks the
            //                    "same rock 36 times" read, more than another grey one would
            //   mossy_rock       damp high rock, the wet counterpart to lichen
            //   gray_rocks       scree/talus: an entirely absent family on a mountain map
            //   dry_ground_rocks cracked dry earth: also absent
            "snow_01", "lichen_rock", "rock_06", "mossy_rock",
            "gray_rocks", "dry_ground_rocks"
        };

        static readonly string[] MetalSlugs =
        {
            "blue_metal_plate", "metal_plate", "green_metal_rust", "rust_coarse_01"
        };

        /// <summary>
        /// Verdant Trail rock/cliff models consumed by CliffForge. Each gets its FBX *and* its own
        /// PBR set: PolyHaven serves model textures from /Models/ paths that still
        /// contain "/2k/", so DiscoverUrls and Pick handle them unchanged.
        ///
        /// Sizes are real-world metres from api.polyhaven.com/info:
        ///   coastal_cliff_04      86.8 x 24.2 x 11.0 m (background macro band)
        ///   coastal_cliff_02      40.9 x  8.7 x 10.1 m (macro band)
        ///   mountainside          10.2 x  5.3 x 10.5 m (mid-scale coverage)
        ///   rock_face_01           7.1 x 5.6 x 5.0 m,   20.2k tris, 214 px/m @2K
        ///   rock_face_02           4.9 x 3.5 x 4.7 m,   29.6k tris, 289 px/m
        ///   coast_rocks_05         3.0 x 2.8 x 1.0 m (transition/scree)
        ///   boulder_01             1.3 x 1.8 x 1.0 m (transition/talus)
        /// For reference the terrain's rock_face_03 layer resolves to ~36 px/m on a
        /// 71.7 deg face once the XZ-planar UV stretch is accounted for, so every one
        /// of these beats the surface it is covering.
        ///
        /// Every source goes through Tools/blender/decimate_cliffs.py. In particular,
        /// the two coastal cliffs are never referenced at their multi-million-triangle
        /// source LOD; the generated FBXs contain only the bounded runtime LOD chain.
        /// </summary>
        internal static readonly string[] ModelSlugs =
        {
            "coastal_cliff_04", "coastal_cliff_02", "mountainside",
            "rock_face_01", "rock_face_02", "boulder_01", "coast_rocks_05"
        };

        /// <summary>
        /// Raw scan staging, project-root relative and gitignored. Outside Assets/ so
        /// Unity never imports the full-density sources; decimate_cliffs.py reads from
        /// here and writes the _lod.fbx that Assets/ actually references.
        /// </summary>
        internal const string RawModelDir = "ThirdPartyStaging/PolyHavenModels/";

        const string HdriSlug = "horn_koppe_snow";
        const string HdriFallbackUrl =
            "https://dl.polyhaven.org/file/ph-assets/HDRIs/exr/2k/horn_koppe_snow_2k.exr";

        /// <summary>
        /// Night sky panorama for SkyForge.BakeNightSkyHdri. moonless_golf is the darkest
        /// night HDRI Poly Haven publishes: natural horizon airglow and only faint baked
        /// stars, which vanish at the 1024 face SkyForge imports — so it cannot double up
        /// with the procedural star dome that owns the twinkle.
        ///
        /// Staged OUTSIDE Assets/ like the day sky (SkyForge.HdriStagingDir), because the
        /// forge owns the cubemap conversion and the raw equirect has no other consumer.
        /// </summary>
        const string NightHdriSlug = "moonless_golf";
        const string NightHdriDest = "ThirdPartyStaging/Sky/moonless_golf_4k.exr";
        const string NightHdriFallbackUrl =
            "https://dl.polyhaven.org/file/ph-assets/HDRIs/exr/4k/moonless_golf_4k.exr";

        static readonly Regex UrlRegex = new Regex("\"url\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);

        static HttpClient _client;

        internal static void Run()
        {
            _client = new HttpClient();
            // Macro FBXs are 60-120 MB. Fifteen seconds was enough for textures but
            // made a clean Verdant Trail fetch fail nondeterministically.
            _client.Timeout = TimeSpan.FromMinutes(5);
            _client.DefaultRequestHeaders.UserAgent.ParseAdd("TarsiegeForge/1.0");

            try
            {
                foreach (string slug in TerrainSlugs)
                    TryFetchTextureSet(slug, "Assets/Textures/Terrain/" + slug);
                foreach (string slug in MetalSlugs)
                    TryFetchTextureSet(slug, "Assets/Textures/Metal/" + slug);

                TryFetchHdri();
                TryFetchNightHdri();

                foreach (string slug in ModelSlugs)
                {
                    TryFetchModel(slug);
                    TryFetchTextureSet(slug, "Assets/ThirdParty/Textures/Cliffs/" + slug);
                }
            }
            finally
            {
                _client.Dispose();
                _client = null;
            }
        }

        // ----------------------------------------------------------------- textures

        /// <summary>
        /// Scans whose texel density actually reaches the player. Poly Haven publishes
        /// coastal_cliff_04 at 1.3 px/cm for its 8K set, so a 2K download is ~0.33
        /// px/cm — 3 cm per texel. That is the softness you see standing at the cliff,
        /// and it also caps how far a piece can be scaled up before it smears, which
        /// in turn forces more instances to cover the same rock. These three carry
        /// every wall placement in the ribbon, so they earn 4K; everything else stays
        /// at 2K, because 4K across all nine slugs is roughly half a gigabyte of VRAM
        /// on a build that is already GPU-bound.
        /// </summary>
        static readonly HashSet<string> HighResSlugs = new HashSet<string>
        {
            "coastal_cliff_02",
            "mountainside",
            "rock_face_02",
        };

        static void TryFetchTextureSet(string slug, string assetFolder)
        {
            try
            {
                string res = HighResSlugs.Contains(slug) ? "4k" : "2k";
                List<string> urls = DiscoverUrls(slug, res);
                if (urls.Count == 0)
                {
                    Debug.LogWarning("[Forge] PolyHaven API returned no urls for '" + slug + "'; skipped.");
                    return;
                }

                // Diffuse (jpg), normal GL (png), ARM (png) with fallbacks.
                string diff = Pick(urls, "_diff_" + res + ".jpg") ?? PickExt(urls, "_diff_" + res, ".jpg", ".png") ??
                              Pick(urls, "_col_" + res + ".jpg") ?? Pick(urls, "_albedo_" + res + ".jpg");
                string nor = Pick(urls, "_nor_gl_" + res + ".png") ?? PickExt(urls, "_nor_gl_" + res, ".png", ".jpg") ??
                             Pick(urls, "_nor_" + res + ".png");
                string arm = Pick(urls, "_arm_" + res + ".png") ?? Pick(urls, "_arm_" + res + ".jpg") ??
                             Pick(urls, "_rough_" + res + ".png") ?? Pick(urls, "_rough_" + res + ".jpg") ??
                             Pick(urls, "_ao_" + res + ".png") ?? Pick(urls, "_ao_" + res + ".jpg");
                // Displacement: height source for terrain-layer height blending.
                string disp = Pick(urls, "_disp_" + res + ".png") ?? Pick(urls, "_disp_" + res + ".jpg") ??
                              Pick(urls, "_height_" + res + ".png") ?? Pick(urls, "_bump_" + res + ".png");

                if (diff != null) Download(diff, assetFolder + "/" + slug + "_diff.jpg");
                else Debug.LogWarning("[Forge] No diffuse url for '" + slug + "'.");
                if (nor != null) Download(nor, assetFolder + "/" + slug + "_nor.png");
                if (arm != null) Download(arm, assetFolder + "/" + slug + "_arm.png");
                if (disp != null) Download(disp, assetFolder + "/" + slug + "_disp.png");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] Texture set '" + slug + "' failed (continuing): " + e.Message);
            }
        }

        static void TryFetchHdri()
        {
            try
            {
                string dest = "Assets/Textures/horn_koppe_snow_2k.exr";
                string url = null;
                try
                {
                    List<string> urls = DiscoverUrls(HdriSlug);
                    url = urls.FirstOrDefault(u => u.Contains("/exr/2k/") && u.EndsWith(".exr")) ??
                          urls.FirstOrDefault(u => u.Contains("_2k.exr"));
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Forge] HDRI api discovery failed, using fallback url: " + e.Message);
                }
                Download(url ?? HdriFallbackUrl, dest);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] HDRI fetch failed (continuing): " + e.Message);
            }
        }

        static void TryFetchNightHdri()
        {
            try
            {
                string url = null;
                try
                {
                    List<string> urls = DiscoverUrls(NightHdriSlug, "4k");
                    url = urls.FirstOrDefault(u => u.Contains("/exr/4k/") && u.EndsWith(".exr")) ??
                          urls.FirstOrDefault(u => u.Contains("_4k.exr"));
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Forge] Night HDRI api discovery failed, using fallback url: " +
                                     e.Message);
                }
                Download(url ?? NightHdriFallbackUrl, NightHdriDest);
            }
            catch (Exception e)
            {
                // Not fatal: SkyForge warns and skips the night cubemap, UrpSetup keeps the
                // day-only skybox, and the night sky stays at the pre-blend look.
                Debug.LogWarning("[Forge] Night HDRI fetch failed (continuing): " + e.Message);
            }
        }

        static void TryFetchModel(string slug)
        {
            try
            {
                List<string> urls = DiscoverUrls(slug);
                // Only a single-file FBX is worth grabbing headlessly; gltf comes as a
                // multi-file bundle. If absent, TerrainForge scatters procedural rocks.
                string fbx = urls.FirstOrDefault(u =>
                    u.Contains("/fbx/") && u.Contains("2k") && u.EndsWith(".fbx")) ??
                    urls.FirstOrDefault(u => u.EndsWith("_2k.fbx")) ??
                    urls.FirstOrDefault(u => u.EndsWith(".fbx"));
                if (fbx == null)
                {
                    Debug.Log("[Forge] No single-file FBX for model '" + slug +
                              "'; procedural rocks will be used instead.");
                    return;
                }
                // Staged OUTSIDE Assets/, following the CharacterFetch precedent: these
                // are full-density scans (20k-194k tris) that nothing ever renders. Only
                // the decimated _lod.fbx that Tools/blender/decimate_cliffs.py produces
                // belongs in Assets/. Dropping the raw scans in Assets/ would cost
                // ~18 MB of import for meshes with no referent.
                Download(fbx, RawModelDir + slug + ".fbx");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] Model '" + slug + "' failed (continuing): " + e.Message);
            }
        }

        // ------------------------------------------------------------------- plumbing

        static List<string> DiscoverUrls(string slug, string res = "2k")
        {
            string json = _client.GetStringAsync("https://api.polyhaven.com/files/" + slug).Result;
            var urls = new List<string>();
            foreach (Match m in UrlRegex.Matches(json))
            {
                string u = m.Groups[1].Value;
                if (u.StartsWith("https://") && (u.Contains("/" + res + "/") || u.Contains("_" + res)))
                    urls.Add(u);
            }
            return urls;
        }

        static string Pick(List<string> urls, string mustContain) =>
            urls.FirstOrDefault(u => u.Contains(mustContain));

        /// <summary>
        /// Substring pick constrained to an extension whitelist. The bare-suffix
        /// fallbacks below ("_nor_gl_2k" with no extension) will otherwise happily
        /// match an .exr, whose bytes then get written to a file named {slug}_nor.png
        /// that Unity cannot import — and the material still builds, so it fails silently.
        /// </summary>
        static string PickExt(List<string> urls, string mustContain, params string[] exts) =>
            urls.FirstOrDefault(u => u.Contains(mustContain) &&
                exts.Any(e => u.EndsWith(e, StringComparison.OrdinalIgnoreCase)));

        /// <summary>Download url to an Assets/-relative path. Skips if the file exists (idempotent).</summary>
        static void Download(string url, string assetPath)
        {
            string abs = Forge.ToAbsolute(assetPath);
            if (File.Exists(abs) && new FileInfo(abs).Length > 0)
            {
                Debug.Log("[Forge] OK " + assetPath + " (already present, skipped download)");
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(abs));
            byte[] bytes = _client.GetByteArrayAsync(url).Result;
            File.WriteAllBytes(abs, bytes);
            Forge.Ok(assetPath + " (" + (bytes.Length / 1024) + " KiB)");
        }
    }
}
