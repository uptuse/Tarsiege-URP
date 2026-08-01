using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Shapes the terrain surface from the materials painted on it, in one pass with
    /// three outputs.
    ///
    /// The idea this generalises: a tiling material already describes its own surface
    /// at every scale — the depth map holds the metres, the normal map the centimetres,
    /// the albedo the colour. Drive the heightmap from that same depth map and the
    /// shape agrees with the paint by construction, instead of being an unrelated noise
    /// field the texture happens to sit on.
    ///
    /// Supersedes CliffRoughForge, which did this for the rock layer alone and gated on
    /// slope. Weighting by the splat map replaces that gate outright and is strictly
    /// better: the splat already knows rock lives on cliffs and grass on flats, so each
    /// layer's displacement lands exactly where that material is painted.
    ///
    /// Outputs:
    ///   1. Displaced heights   — every layer contributes, weighted by its splat share.
    ///   2. A cavity field      — where the new surface is concave. Used to bias the
    ///                            splat so vegetation gathers in hollows and bare rock
    ///                            holds the ridges.
    ///   3. An occlusion map    — baked by horizon sampling, read by
    ///                            Tarsiege/TerrainTriplanar, so crevices read dark at
    ///                            no runtime cost.
    ///
    /// Hard limit, unchanged: the heightmap has a point every 2 m. Nothing finer than
    /// roughly 4 m can exist as shape here at any amplitude — that stays the normal
    /// map's job.
    /// </summary>
    internal static class TerrainSurfaceForge
    {
        /// <summary>
        /// Peak displacement per layer, in metres, indexed to TerrainForge.LayerDefs:
        /// forest floor / aerial macro / rock / mud-scree.
        ///
        /// Rock is at the diagnostic 40 m carried over from the cliff work — it is under
        /// evaluation, not settled. The ground layers are deliberately small: they run
        /// across terrain the player walks and builds on, and metre-scale bumps under a
        /// base read as broken rather than natural.
        /// </summary>
        /// Rock reads 62 rather than the 40 that was tuned under the old slope gate.
        /// Displacement is now weighted by SPLAT SHARE, and rock is rarely the whole
        /// mix — typically 0.6-0.8 alongside grass — so the same number delivered
        /// noticeably less relief (25.3 m of movement fell to 15.2 m). 62 restores it.
        static readonly float[] LayerAmplitude = { 1.2f, 2.0f, 62f, 2.5f };

        /// <summary>Sample each layer at its own tile size plus two harmonics.</summary>
        static readonly float[] ScaleRatios = { 1.0f, 0.42f, 1.9f };
        static readonly float[] ScaleWeights = { 0.50f, 0.30f, 0.20f };

        /// <summary>
        /// Sites stay flat. Buildings are seated on the terrain by SceneForge afterwards,
        /// and a plateau that undulates puts a base hall on a slope.
        /// </summary>
        const float SiteProtectRadius = 190f;
        const float SiteProtectFeather = 90f;

        // ---- Splat bias (grass into crevices).
        /// <summary>How far cavity may shift a layer's weight, 0-1.</summary>
        const float SplatBiasStrength = 0.35f;
        /// <summary>Layer indices that collect in hollows, and those that hold ridges.</summary>
        static readonly int[] HollowLayers = { 0, 1 };  // forest floor, grass macro
        static readonly int[] RidgeLayers = { 2, 3 };   // rock, mud-scree

        // ---- Occlusion bake.
        const int AoResolution = 1024;
        const int AoDirections = 8;
        const int AoSteps = 12;

        /// <summary>
        /// How far to look for occluders. Kept SHORT on purpose. A first pass used 90 m,
        /// which meant every point inside a cliff bowl saw rising land in most
        /// directions and the entire face went muddy. Long-range darkening is also
        /// duplicated work — the sun already casts real shadows at that scale. This
        /// wants to catch gullies and the foot of a wall, nothing bigger.
        /// </summary>
        const float AoReachMetres = 35f;

        /// <summary>0 = no darkening, 1 = full horizon occlusion. 0.75 was far too much.</summary>
        const float AoStrength = 0.3f;
        internal const string AoPath = "Assets/Settings/TarsiegeTerrainAO.png";

        /// <summary>
        /// Displaces the heightmap from every layer's depth map and returns the cavity
        /// field of the result (positive = concave). Writes the heights back to
        /// <paramref name="td"/>.
        /// </summary>
        internal static float[,] Run(TerrainData td, float terrainSize, float[,,] splat,
                                     (string slug, float tile)[] layers,
                                     Vector2[] protectedSites)
        {
            int hres = td.heightmapResolution;
            float heightRange = td.size.y;
            float spacing = terrainSize / (hres - 1);
            int aRes = splat.GetLength(0);
            int layerCount = Mathf.Min(layers.Length, splat.GetLength(2));

            // Load a mip pyramid per layer. A missing depth map is tolerated — that
            // layer simply contributes no shape.
            var pyramids = new List<float[]>[layerCount];
            var baseSizes = new int[layerCount];
            int loaded = 0;
            for (int i = 0; i < layerCount; i++)
            {
                pyramids[i] = LoadFirstAvailable(layers[i].slug, out baseSizes[i]);
                if (pyramids[i] != null) loaded++;
                else Debug.LogWarning("[TerrainSurface] No _disp map for layer '" +
                                      layers[i].slug + "' — it contributes no shape. " +
                                      "Run Pipeline.FetchAssets to download one.");
            }
            if (loaded == 0)
            {
                Debug.LogWarning("[TerrainSurface] No layer depth maps found; surface unchanged.");
                return new float[hres, hres];
            }

            float[,] heights = td.GetHeights(0, 0, hres, hres);
            var original = (float[,])heights.Clone();

            // Precompute mip level per layer per harmonic.
            var levels = new int[layerCount][];
            for (int i = 0; i < layerCount; i++)
            {
                if (pyramids[i] == null) continue;
                levels[i] = new int[ScaleRatios.Length];
                for (int s = 0; s < ScaleRatios.Length; s++)
                    levels[i][s] = PickMip(pyramids[i].Count, baseSizes[i],
                                           layers[i].tile * ScaleRatios[s], spacing);
            }

            float biggest = 0f;
            for (int z = 0; z < hres; z++)
            {
                float wz = z * spacing;
                for (int x = 0; x < hres; x++)
                {
                    float wx = x * spacing;
                    float protect = SiteProtection(wx, wz, protectedSites);
                    if (protect <= 0.001f) continue;

                    // Splat is a coarser grid than the heightmap; nearest is fine since
                    // the alphamap is itself smooth.
                    int az = Mathf.Clamp(Mathf.RoundToInt(z * (aRes - 1) / (float)(hres - 1)), 0, aRes - 1);
                    int ax = Mathf.Clamp(Mathf.RoundToInt(x * (aRes - 1) / (float)(hres - 1)), 0, aRes - 1);

                    float push = 0f;
                    for (int i = 0; i < layerCount; i++)
                    {
                        if (pyramids[i] == null) continue;
                        float share = splat[az, ax, i];
                        if (share <= 0.002f) continue;

                        float sum = 0f;
                        for (int s = 0; s < ScaleRatios.Length; s++)
                        {
                            float scale = layers[i].tile * ScaleRatios[s];
                            int level = levels[i][s];
                            sum += ScaleWeights[s] * SampleBilinear(
                                pyramids[i][level], baseSizes[i] >> level, wx / scale, wz / scale);
                        }
                        // Centre on zero so ground moves both ways, not only down.
                        push += share * (sum - 0.5f) * 2f * LayerAmplitude[i];
                    }

                    push *= protect;
                    heights[z, x] = Mathf.Clamp01(heights[z, x] + push / heightRange);
                    float moved = Mathf.Abs(push);
                    if (moved > biggest) biggest = moved;
                }
            }

            td.SetHeights(0, 0, heights);
            EditorUtility.SetDirty(td);

            float[,] cavity = Cavity(heights, hres, heightRange, spacing);
            Debug.Log(string.Format(
                "[TerrainSurface] Displaced from {0}/{1} layer depth maps; largest move {2:F1} m.",
                loaded, layerCount, biggest));
            return cavity;
        }

        /// <summary>
        /// Concavity of the surface: how far each point sits below the average of its
        /// neighbours, in metres, normalised to roughly 0-1. Positive means a hollow.
        /// </summary>
        static float[,] Cavity(float[,] heights, int hres, float heightRange, float spacing)
        {
            var cavity = new float[hres, hres];
            // Widened stencil: a 1-sample cross only sees 2 m and would call the whole
            // cliff flat. 3 samples reads dips a player can actually stand in.
            const int R = 3;
            float norm = 1f / Mathf.Max(1f, R * spacing * 0.6f);

            for (int z = 0; z < hres; z++)
            {
                int zm = Mathf.Max(0, z - R), zp = Mathf.Min(hres - 1, z + R);
                for (int x = 0; x < hres; x++)
                {
                    int xm = Mathf.Max(0, x - R), xp = Mathf.Min(hres - 1, x + R);
                    float around = (heights[zm, x] + heights[zp, x] +
                                    heights[z, xm] + heights[z, xp]) * 0.25f;
                    float delta = (around - heights[z, x]) * heightRange;
                    cavity[z, x] = Mathf.Clamp(delta * norm, -1f, 1f);
                }
            }
            return cavity;
        }

        /// <summary>
        /// Nudges the splat so green layers gather where the surface is concave and
        /// bare/rock layers hold the convex ridges. This is how "grass in the crevices"
        /// is expressed here: geometry grass is disabled in this project (PaintDetails
        /// clears detailPrototypes and keeps a material meadow), so there are no detail
        /// instances to bias — doing it in the splat gets the same read for free.
        /// </summary>
        internal static void BiasSplat(float[,,] splat, float[,] cavity, int hres)
        {
            int aRes = splat.GetLength(0);
            int layers = splat.GetLength(2);

            for (int az = 0; az < aRes; az++)
            {
                int hz = Mathf.Clamp(Mathf.RoundToInt(az * (hres - 1) / (float)(aRes - 1)), 0, hres - 1);
                for (int ax = 0; ax < aRes; ax++)
                {
                    int hx = Mathf.Clamp(Mathf.RoundToInt(ax * (hres - 1) / (float)(aRes - 1)), 0, hres - 1);
                    float c = cavity[hz, hx];
                    if (Mathf.Abs(c) < 0.02f) continue;

                    float gain = 1f + SplatBiasStrength * c;
                    float loss = 1f - SplatBiasStrength * c;

                    float total = 0f;
                    for (int i = 0; i < layers; i++)
                    {
                        float f = 1f;
                        if (System.Array.IndexOf(HollowLayers, i) >= 0) f = gain;
                        else if (System.Array.IndexOf(RidgeLayers, i) >= 0) f = loss;
                        splat[az, ax, i] = Mathf.Max(0f, splat[az, ax, i] * f);
                        total += splat[az, ax, i];
                    }
                    if (total <= 1e-5f) continue;
                    for (int i = 0; i < layers; i++) splat[az, ax, i] /= total;
                }
            }
        }

        /// <summary>
        /// Bakes a terrain-wide occlusion map by horizon sampling: for each point, look
        /// out in several directions and record how high the land rises. Valleys,
        /// gullies and the foot of a cliff darken; ridges and open ground stay bright.
        /// Sampled by Tarsiege/TerrainTriplanar with the main terrain UV, so it costs
        /// one texture read at runtime.
        /// </summary>
        internal static Texture2D BakeOcclusion(TerrainData td, float terrainSize)
        {
            int hres = td.heightmapResolution;
            float heightRange = td.size.y;
            float spacing = terrainSize / (hres - 1);
            float[,] heights = td.GetHeights(0, 0, hres, hres);

            var pixels = new Color32[AoResolution * AoResolution];
            float stepMetres = AoReachMetres / AoSteps;

            for (int y = 0; y < AoResolution; y++)
            {
                float v = y / (float)(AoResolution - 1);
                float wz = v * terrainSize;
                for (int x = 0; x < AoResolution; x++)
                {
                    float u = x / (float)(AoResolution - 1);
                    float wx = u * terrainSize;
                    float h0 = SampleHeight(heights, hres, spacing, wx, wz) * heightRange;

                    float occlusion = 0f;
                    for (int d = 0; d < AoDirections; d++)
                    {
                        float angle = d * Mathf.PI * 2f / AoDirections;
                        float dx = Mathf.Cos(angle), dz = Mathf.Sin(angle);
                        float highest = 0f;
                        for (int s = 1; s <= AoSteps; s++)
                        {
                            float dist = s * stepMetres;
                            float hs = SampleHeight(heights, hres, spacing,
                                                    wx + dx * dist, wz + dz * dist) * heightRange;
                            float tan = (hs - h0) / dist;
                            if (tan > highest) highest = tan;
                        }
                        // sin of the horizon angle: 0 when nothing rises, ->1 at a wall.
                        occlusion += highest / Mathf.Sqrt(1f + highest * highest);
                    }
                    occlusion /= AoDirections;

                    float ao = Mathf.Clamp01(1f - occlusion * AoStrength);
                    byte b = (byte)Mathf.RoundToInt(ao * 255f);
                    pixels[y * AoResolution + x] = new Color32(b, b, b, 255);
                }
            }

            var tex = new Texture2D(AoResolution, AoResolution, TextureFormat.RGBA32, false, true);
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(Forge.ToAbsolute(AoPath), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(AoPath, ImportAssetOptions.ForceUpdate);

            var importer = AssetImporter.GetAtPath(AoPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.SingleChannel;
                importer.sRGBTexture = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.maxTextureSize = AoResolution;
                importer.SaveAndReimport();
            }

            Debug.Log("[TerrainSurface] Baked occlusion -> " + AoPath);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(AoPath);
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>1 away from bases, falling to 0 over the protected radius.</summary>
        static float SiteProtection(float wx, float wz, Vector2[] sites)
        {
            if (sites == null) return 1f;
            var p = new Vector2(wx, wz);
            float weakest = 1f;
            for (int i = 0; i < sites.Length; i++)
            {
                float d = Vector2.Distance(p, sites[i]);
                float t = Mathf.InverseLerp(SiteProtectRadius,
                                            SiteProtectRadius + SiteProtectFeather, d);
                weakest = Mathf.Min(weakest, t * t * (3f - 2f * t));
            }
            return weakest;
        }

        static float SampleHeight(float[,] h, int hres, float spacing, float wx, float wz)
        {
            float fx = Mathf.Clamp(wx / spacing, 0f, hres - 1.001f);
            float fz = Mathf.Clamp(wz / spacing, 0f, hres - 1.001f);
            int x0 = (int)fx, z0 = (int)fz;
            int x1 = Mathf.Min(x0 + 1, hres - 1), z1 = Mathf.Min(z0 + 1, hres - 1);
            float tx = fx - x0, tz = fz - z0;
            float a = Mathf.Lerp(h[z0, x0], h[z0, x1], tx);
            float b = Mathf.Lerp(h[z1, x0], h[z1, x1], tx);
            return Mathf.Lerp(a, b, tz);
        }

        /// <summary>Smallest mip whose texels are no finer than a terrain sample.</summary>
        static int PickMip(int mipCount, int baseSize, float scale, float spacing)
        {
            for (int level = 0; level < mipCount; level++)
                if (scale / (baseSize >> level) >= spacing) return level;
            return mipCount - 1;
        }

        static float SampleBilinear(float[] map, int size, float u, float v)
        {
            float fx = u * size, fy = v * size;
            int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
            float tx = fx - x0, ty = fy - y0;
            int x1 = Wrap(x0 + 1, size), y1 = Wrap(y0 + 1, size);
            x0 = Wrap(x0, size); y0 = Wrap(y0, size);
            float a = Mathf.Lerp(map[y0 * size + x0], map[y0 * size + x1], tx);
            float b = Mathf.Lerp(map[y1 * size + x0], map[y1 * size + x1], tx);
            return Mathf.Lerp(a, b, ty);
        }

        static int Wrap(int i, int n)
        {
            i %= n;
            return i < 0 ? i + n : i;
        }

        /// <summary>
        /// Terrain textures live under two roots in this project: TerrainForge builds
        /// its layers from ThirdParty, while AssetFetcher downloads into Assets/Textures.
        /// Depth maps are not reliably present in both, so try each rather than making
        /// the caller guess which one a given slug landed in.
        /// </summary>
        static readonly string[] TextureRoots =
        {
            "Assets/ThirdParty/Textures/Terrain/",
            "Assets/Textures/Terrain/",
        };

        static List<float[]> LoadFirstAvailable(string slug, out int baseSize)
        {
            foreach (string root in TextureRoots)
            {
                var mips = LoadMips(root + slug + "/" + slug + "_disp.png", out baseSize);
                if (mips != null) return mips;
            }
            baseSize = 0;
            return null;
        }

        /// <summary>
        /// Reads a depth PNG off disk (bypassing import settings, as
        /// TerrainForge.GetOrBakeTerrainMask does) and box-filters a mip pyramid.
        /// </summary>
        static List<float[]> LoadMips(string assetPath, out int baseSize)
        {
            baseSize = 0;
            string abs = Forge.ToAbsolute(assetPath);
            if (!File.Exists(abs)) return null;

            Texture2D tex = null;
            try
            {
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                if (!tex.LoadImage(File.ReadAllBytes(abs))) return null;
                if (tex.width != tex.height) return null;

                baseSize = tex.width;
                Color32[] px = tex.GetPixels32();
                var level0 = new float[px.Length];
                for (int i = 0; i < px.Length; i++) level0[i] = px[i].r / 255f;

                var mips = new List<float[]> { level0 };
                int size = baseSize;
                while (size > 4)
                {
                    mips.Add(Downsample(mips[mips.Count - 1], size));
                    size >>= 1;
                }
                return mips;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[TerrainSurface] " + assetPath + ": " + e.Message);
                return null;
            }
            finally
            {
                if (tex != null) Object.DestroyImmediate(tex);
            }
        }

        static float[] Downsample(float[] src, int size)
        {
            int half = size >> 1;
            var dst = new float[half * half];
            for (int y = 0; y < half; y++)
            {
                int sy = y << 1;
                for (int x = 0; x < half; x++)
                {
                    int sx = x << 1;
                    dst[y * half + x] = (src[sy * size + sx] + src[sy * size + sx + 1] +
                                         src[(sy + 1) * size + sx] + src[(sy + 1) * size + sx + 1]) * 0.25f;
                }
            }
            return dst;
        }
    }
}
