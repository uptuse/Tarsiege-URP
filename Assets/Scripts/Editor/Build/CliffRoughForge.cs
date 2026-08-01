using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Roughs up steep terrain using the rock texture's OWN depth map, so the shape
    /// of the ground and the rock painted on it come from the same source and agree.
    ///
    /// Why this instead of sculpting terraces: cutting contour-following courses into
    /// the heightmap produced clean, evenly spaced benches that read as an open-pit
    /// quarry rather than a cliff. The goal is not big structure — it is enough
    /// small, varied depth that a steep face stops reading as flat painted terrain.
    ///
    /// Hard limit worth knowing: the heightmap has a point every 2 m. Rock detail
    /// finer than about 4 m cannot be represented as shape at all, at any amplitude.
    /// Close-range rock detail is the normal map's job, not this pass's. What this
    /// pass owns is everything from roughly 10 m upward.
    ///
    /// Displacement is centred, not subtractive — the ground moves both up and down
    /// around its original height, which is what makes it read as bumpy rock rather
    /// than as erosion. It is gated on slope, so plateaus, bases and the valley floor
    /// are never touched.
    /// </summary>
    internal static class CliffRoughForge
    {
        const string RockDispPath =
            "Assets/Textures/Terrain/rock_face_03/rock_face_03_disp.png";

        /// <summary>Below SlopeStart nothing happens; at SlopeFull the effect is full.</summary>
        const float SlopeStart = 24f;
        const float SlopeFull = 44f;

        /// <summary>
        /// Peak push, in metres, at full strength.
        ///
        /// DIAGNOSTIC VALUE — deliberately absurd. 6.5 m produced a change nobody could
        /// see, and "can't see it" has two very different causes: too subtle, or not
        /// running at all. Cranking it past believable separates those in one look.
        /// Once the effect is confirmed visible, scale back toward 8-12 m.
        /// </summary>
        const float Amplitude = 40f;

        /// <summary>
        /// Sizes to sample the depth map at, in metres, and how much each contributes.
        ///
        /// These are all deliberately LARGE, and that is forced by the grid rather than
        /// chosen. A point every 2 m means a feature needs roughly 30 m of width before
        /// the heightmap holds any real shape of it. An attempt at 13 / 31 m proved it:
        /// those sizes resolved to 4x4 and 8x8 pixels of source data — no information —
        /// while still consuming half the height budget, so the result came out FLATTER
        /// than this despite a higher amplitude ceiling.
        ///
        /// 112 m matches the terrain layer's own rock tiling so shape and paint agree.
        /// 47 m and 213 m exist to break that tile's repeat.
        ///
        /// Anything below ~30 m is the normal map's job, not this pass's.
        /// </summary>
        static readonly float[] Scales = { 112f, 47f, 213f };
        static readonly float[] Weights = { 0.50f, 0.30f, 0.20f };

        /// <summary>
        /// Blur passes over ROUGHED POINTS ONLY. The first version blurred the entire
        /// map after displacing it, which sanded off the very detail it had just added
        /// — the finest bumps sit at the 2 m sample scale, exactly what a blur eats.
        /// Left at zero: bilinear sampling already produces a continuous field, so
        /// there are no hard steps to smooth away.
        /// </summary>
        const int SmoothPasses = 0;

        internal static void Run(TerrainData td, float terrainSize)
        {
            List<float[]> mips = LoadDepthMips(out int baseSize);
            if (mips == null)
            {
                Debug.LogWarning("[CliffRough] " + RockDispPath +
                                 " missing or unreadable; steep terrain left flat.");
                return;
            }

            int hres = td.heightmapResolution;
            float heightRange = td.size.y;
            float spacing = terrainSize / (hres - 1);

            // Pick a mip per scale so we never point-sample a 2048 px map every 300
            // texels. Sampling a 13 m tile on a 2 m grid steps ~315 texels per point,
            // which aliases into noise rather than reading the rock's actual shape.
            var levels = new int[Scales.Length];
            for (int s = 0; s < Scales.Length; s++)
                levels[s] = PickMip(mips.Count, baseSize, Scales[s], spacing);

            float[,] heights = td.GetHeights(0, 0, hres, hres);
            var original = (float[,])heights.Clone();
            var roughed = new bool[hres, hres];

            int touched = 0;
            float biggest = 0f;

            for (int z = 0; z < hres; z++)
            {
                for (int x = 0; x < hres; x++)
                {
                    float weight = SlopeWeight(original, x, z, hres, spacing, heightRange);
                    if (weight <= 0.001f) continue;

                    // Sum the same map at several sizes, then centre it on zero so the
                    // ground moves both ways instead of only sinking.
                    float sum = 0f;
                    for (int s = 0; s < Scales.Length; s++)
                    {
                        int level = levels[s];
                        int size = baseSize >> level;
                        sum += Weights[s] * SampleBilinear(
                            mips[level], size,
                            x * spacing / Scales[s],
                            z * spacing / Scales[s]);
                    }
                    float push = (sum - 0.5f) * 2f * Amplitude * weight;

                    heights[z, x] = Mathf.Clamp01(heights[z, x] + push / heightRange);
                    roughed[z, x] = true;
                    touched++;
                    float moved = Mathf.Abs(push);
                    if (moved > biggest) biggest = moved;
                }
            }

            if (touched == 0)
            {
                Debug.LogWarning("[CliffRough] No slopes steep enough to rough up.");
                return;
            }

            Smooth(heights, roughed, hres);
            td.SetHeights(0, 0, heights);
            EditorUtility.SetDirty(td);
            Debug.Log(string.Format(
                "[CliffRough] Roughed {0} points on steep ground; largest move {1:F1} m. " +
                "Scales {2} m -> mips {3}.",
                touched, biggest, string.Join("/", Scales), string.Join("/", levels)));
        }

        /// <summary>
        /// Smallest mip whose texels are still at least as big as a terrain sample.
        /// Sampling finer than the grid can represent only produces aliasing.
        /// </summary>
        static int PickMip(int mipCount, int baseSize, float scale, float spacing)
        {
            for (int level = 0; level < mipCount; level++)
            {
                float texelWorld = scale / (baseSize >> level);
                if (texelWorld >= spacing) return level;
            }
            return mipCount - 1;
        }

        /// <summary>
        /// 0 on flat ground, ramping to 1 once the slope passes SlopeFull. Slope is
        /// measured from the ORIGINAL heights so early edits cannot feed back and
        /// snowball across the map.
        /// </summary>
        static float SlopeWeight(float[,] h, int x, int z, int hres,
                                 float spacing, float heightRange)
        {
            int xm = Mathf.Max(0, x - 1), xp = Mathf.Min(hres - 1, x + 1);
            int zm = Mathf.Max(0, z - 1), zp = Mathf.Min(hres - 1, z + 1);

            float dx = (h[z, xp] - h[z, xm]) * heightRange / ((xp - xm) * spacing);
            float dz = (h[zp, x] - h[zm, x]) * heightRange / ((zp - zm) * spacing);
            float slope = Mathf.Atan(Mathf.Sqrt(dx * dx + dz * dz)) * Mathf.Rad2Deg;

            float t = Mathf.InverseLerp(SlopeStart, SlopeFull, slope);
            return t * t * (3f - 2f * t);
        }

        /// <summary>Wrapping bilinear read of a square mip level, in tile units.</summary>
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

        /// <summary>Blurs only points this pass displaced, never the untouched map.</summary>
        static void Smooth(float[,] heights, bool[,] roughed, int hres)
        {
            for (int pass = 0; pass < SmoothPasses; pass++)
            {
                var src = (float[,])heights.Clone();
                for (int z = 1; z < hres - 1; z++)
                    for (int x = 1; x < hres - 1; x++)
                    {
                        if (!roughed[z, x]) continue;
                        heights[z, x] = (src[z, x] * 4f +
                                         src[z - 1, x] + src[z + 1, x] +
                                         src[z, x - 1] + src[z, x + 1]) / 8f;
                    }
            }
        }

        /// <summary>
        /// Reads the depth PNG straight off disk rather than through AssetDatabase, so
        /// it does not matter whether the asset is flagged readable — the same trick
        /// TerrainForge.GetOrBakeTerrainMask uses for the ARM maps. Returns a box-
        /// filtered pyramid, level 0 first.
        /// </summary>
        static List<float[]> LoadDepthMips(out int baseSize)
        {
            baseSize = 0;
            string abs = Forge.ToAbsolute(RockDispPath);
            if (!File.Exists(abs)) return null;

            Texture2D tex = null;
            try
            {
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                if (!tex.LoadImage(File.ReadAllBytes(abs))) return null;
                if (tex.width != tex.height)
                {
                    Debug.LogWarning("[CliffRough] Depth map is not square; skipping.");
                    return null;
                }

                baseSize = tex.width;
                Color32[] pixels = tex.GetPixels32();
                var level0 = new float[pixels.Length];
                for (int i = 0; i < pixels.Length; i++) level0[i] = pixels[i].r / 255f;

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
                Debug.LogWarning("[CliffRough] Could not read depth map: " + e.Message);
                return null;
            }
            finally
            {
                if (tex != null) Object.DestroyImmediate(tex);
            }
        }

        /// <summary>Halves a square map with a 2x2 box filter.</summary>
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
                    dst[y * half + x] = (src[sy * size + sx] +
                                         src[sy * size + sx + 1] +
                                         src[(sy + 1) * size + sx] +
                                         src[(sy + 1) * size + sx + 1]) * 0.25f;
                }
            }
            return dst;
        }
    }
}
