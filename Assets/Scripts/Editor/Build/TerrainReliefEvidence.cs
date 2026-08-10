using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Measures whether the finished TerrainData actually carries the shape of the
    /// terrain textures — the claim the microrelief pass exists to make, and the one
    /// thing neither a compile, a forge "pass" line, nor a wide screenshot can settle.
    ///
    /// It answers two questions with numbers:
    ///
    ///   1. RELIEF. Peak-to-trough of the real heightmap over a player-sized patch.
    ///      The renderer-only attempt this supersedes drew metres of rock over ground
    ///      that measured 0.142 m across 20 m — the camera and the collider disagreed.
    ///      This reports the collider's own figure, so that gap cannot reappear unseen.
    ///
    ///   2. AGREEMENT. Pearson correlation between the local (high-passed) terrain
    ///      height and the layer depth map sampled at that layer's real tile UV.
    ///      Amplitude alone proves nothing — noise of any size would pass a relief
    ///      check. Correlation is what distinguishes "the ground is bumpy" from
    ///      "the ground is bumpy WHERE THE TEXTURE HAS A ROCK", which is the actual
    ///      requirement. High-passing removes the macro valley, which is authored by
    ///      the noise field and would otherwise dominate and mask the texture signal.
    ///
    /// Read-only: opens no scene, writes no asset, and never touches TerrainData.
    /// </summary>
    internal static class TerrainReliefEvidence
    {
        const string TerrainPath = "Assets/Settings/TarsiegeTerrain.asset";

        /// <summary>Half-width of the player-sized relief window, metres.</summary>
        const int ReliefHalfWindow = 10;

        /// <summary>
        /// Half-width of the correlation patch, metres. Wide enough to span several
        /// source features at a 26-90 m tile, small enough that the macro terrain is
        /// close to a plane under it.
        /// </summary>
        const int CorrelationHalfWindow = 40;

        /// <summary>
        /// Radius of the box blur that defines "macro", metres. The relief this pass
        /// bakes tops out near 2 m over a few metres; anything smoother than this is
        /// the authored valley, not texture detail.
        /// </summary>
        const int MacroBlurRadius = 12;

        struct Site
        {
            public string name;
            public Vector2 world;
        }

        static readonly Site[] Sites =
        {
            // The diagnosed failure coordinate.
            new Site { name = "flatspot_928_931", world = new Vector2(928f, 930.78f) },
            new Site { name = "open_plain",       world = new Vector2(1420f, 1500f) },
            new Site { name = "mid_valley",       world = new Vector2(1900f, 1980f) },
            new Site { name = "beta_approach",    world = new Vector2(2900f, 2800f) },
            // Inside Alpha's protected footprint: relief here must stay near zero or
            // the exclusions are not doing their job and doorways will snag.
            new Site { name = "alpha_footprint",  world = new Vector2(900f, 1000f) },
        };

        internal static void Run()
        {
            TerrainData td = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainPath);
            if (td == null)
                throw new InvalidOperationException("No TerrainData at " + TerrainPath);

            int hres = td.heightmapResolution;
            float size = td.size.x;
            float heightRange = td.size.y;
            float spacing = size / (hres - 1);
            float[,] heights = td.GetHeights(0, 0, hres, hres);

            // The layer whose depth map should be visible in open ground. WornGround
            // carries the largest amplitude, so it is the one a correlation can see.
            int wornIndex = -1, baseIndex = -1;
            for (int i = 0; i < TerrainForge.LayerCount; i++)
            {
                var f = TerrainForge.LayerDefinition(i).surfaceFamily;
                if (f == TerrainForge.SurfaceFamily.WornGround) wornIndex = i;
                if (f == TerrainForge.SurfaceFamily.BaseGround) baseIndex = i;
            }

            var report = new StringBuilder();
            report.Append("{\"schema\":\"tarsiege-terrain-relief-evidence/1\",");
            report.Append("\"terrain\":{\"heightmapResolution\":").Append(hres)
                  .Append(",\"sizeMetres\":").Append(F(size))
                  .Append(",\"heightRangeMetres\":").Append(F(heightRange))
                  .Append(",\"spacingMetres\":").Append(F(spacing)).Append("},");

            report.Append("\"sites\":[");
            bool first = true;
            for (int s = 0; s < Sites.Length; s++)
            {
                Site site = Sites[s];
                float relief = PeakToTrough(heights, hres, spacing, heightRange,
                                            site.world, ReliefHalfWindow);

                double corrWorn = wornIndex >= 0
                    ? Correlate(heights, hres, spacing, heightRange, site.world, wornIndex)
                    : double.NaN;
                double corrBase = baseIndex >= 0
                    ? Correlate(heights, hres, spacing, heightRange, site.world, baseIndex)
                    : double.NaN;

                if (!first) report.Append(',');
                first = false;
                report.Append("{\"name\":\"").Append(site.name).Append("\"")
                      .Append(",\"worldX\":").Append(F(site.world.x))
                      .Append(",\"worldZ\":").Append(F(site.world.y))
                      .Append(",\"reliefPeakToTroughMetres_20m\":").Append(F(relief))
                      .Append(",\"textureAgreementWorn\":").Append(F((float)corrWorn))
                      .Append(",\"textureAgreementBase\":").Append(F((float)corrBase))
                      .Append('}');

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "[ReliefEvidence] {0}: relief {1:F3} m over {2} m, texture agreement worn {3:F3} / base {4:F3}",
                    site.name, relief, ReliefHalfWindow * 2, corrWorn, corrBase));
            }
            report.Append("]}");

            string outDir = Path.Combine(Forge.ProjectRoot, "Artifacts", "terrain");
            Directory.CreateDirectory(outDir);
            string outPath = Path.Combine(outDir, "relief-evidence.json");
            File.WriteAllText(outPath, report.ToString());
            Debug.Log("[ReliefEvidence] -> " + outPath);
        }

        static string F(float v) =>
            float.IsNaN(v) ? "null" : v.ToString("F4", CultureInfo.InvariantCulture);

        /// <summary>Highest minus lowest real terrain height over a square window.</summary>
        static float PeakToTrough(float[,] heights, int hres, float spacing,
                                  float heightRange, Vector2 world, int halfMetres)
        {
            int cx = Mathf.RoundToInt(world.x / spacing);
            int cz = Mathf.RoundToInt(world.y / spacing);
            int r = Mathf.RoundToInt(halfMetres / spacing);
            float lo = float.MaxValue, hi = float.MinValue;
            for (int z = cz - r; z <= cz + r; z++)
            {
                if (z < 0 || z >= hres) continue;
                for (int x = cx - r; x <= cx + r; x++)
                {
                    if (x < 0 || x >= hres) continue;
                    float h = heights[z, x];
                    if (h < lo) lo = h;
                    if (h > hi) hi = h;
                }
            }
            return (hi <= lo) ? 0f : (hi - lo) * heightRange;
        }

        /// <summary>
        /// Pearson r between high-passed terrain height and the layer's depth map over
        /// a patch. ~0 means the ground ignores the texture; strongly positive means a
        /// bright (raised) texel sits under high ground — a rock in the picture is a
        /// rock in the collider.
        /// </summary>
        static double Correlate(float[,] heights, int hres, float spacing,
                                float heightRange, Vector2 world, int layerIndex)
        {
            TerrainForge.LayerDef layer = TerrainForge.LayerDefinition(layerIndex);
            float[] disp = LoadDisp(layer.slug, out int dispSize);
            if (disp == null) return double.NaN;

            int cx = Mathf.RoundToInt(world.x / spacing);
            int cz = Mathf.RoundToInt(world.y / spacing);
            int r = Mathf.RoundToInt(CorrelationHalfWindow / spacing);
            int blur = Mathf.Max(1, Mathf.RoundToInt(MacroBlurRadius / spacing));

            var terrainDetail = new List<double>();
            var textureValue = new List<double>();

            for (int z = cz - r; z <= cz + r; z++)
            {
                if (z - blur < 0 || z + blur >= hres) continue;
                for (int x = cx - r; x <= cx + r; x++)
                {
                    if (x - blur < 0 || x + blur >= hres) continue;

                    // High-pass: subtract the local macro plane so the authored valley
                    // cannot masquerade as texture agreement.
                    double macro = 0.0;
                    int n = 0;
                    for (int bz = z - blur; bz <= z + blur; bz += 2)
                        for (int bx = x - blur; bx <= x + blur; bx += 2)
                        {
                            macro += heights[bz, bx];
                            n++;
                        }
                    macro /= Mathf.Max(1, n);
                    double detail = (heights[z, x] - macro) * heightRange;

                    Vector2 uv = TerrainSurfaceForge.LayerUv(
                        new Vector2(x * spacing, z * spacing), layer);
                    double tex = SampleWrapped(disp, dispSize, uv.x, uv.y);

                    terrainDetail.Add(detail);
                    textureValue.Add(tex);
                }
            }
            return Pearson(terrainDetail, textureValue);
        }

        static double Pearson(List<double> a, List<double> b)
        {
            int n = Mathf.Min(a.Count, b.Count);
            if (n < 8) return double.NaN;
            double ma = 0, mb = 0;
            for (int i = 0; i < n; i++) { ma += a[i]; mb += b[i]; }
            ma /= n; mb /= n;
            double sab = 0, saa = 0, sbb = 0;
            for (int i = 0; i < n; i++)
            {
                double da = a[i] - ma, db = b[i] - mb;
                sab += da * db; saa += da * da; sbb += db * db;
            }
            double denom = Math.Sqrt(saa * sbb);
            return denom < 1e-12 ? double.NaN : sab / denom;
        }

        static readonly Dictionary<string, float[]> DispCache =
            new Dictionary<string, float[]>(StringComparer.Ordinal);
        static readonly Dictionary<string, int> DispSize =
            new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>
        /// Reads the depth PNG off disk exactly as TerrainSurfaceForge does — bypassing
        /// import settings — so the correlation is measured against the same bytes the
        /// bake consumed, not a re-compressed editor copy.
        /// </summary>
        static float[] LoadDisp(string slug, out int size)
        {
            if (DispCache.TryGetValue(slug, out float[] cached))
            {
                size = DispSize[slug];
                return cached;
            }
            size = 0;
            string path = TerrainTextures.Resolve(slug, "_disp.png");
            if (path == null) return null;
            string abs = Forge.ToAbsolute(path);
            if (!File.Exists(abs)) return null;

            Texture2D tex = null;
            try
            {
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                if (!tex.LoadImage(File.ReadAllBytes(abs))) return null;
                if (tex.width != tex.height) return null;
                size = tex.width;
                Color32[] px = tex.GetPixels32();
                var values = new float[px.Length];
                for (int i = 0; i < px.Length; i++) values[i] = px[i].r / 255f;
                DispCache[slug] = values;
                DispSize[slug] = size;
                return values;
            }
            finally
            {
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        static float SampleWrapped(float[] map, int size, float u, float v)
        {
            int x = Wrap(Mathf.FloorToInt(u * size), size);
            int y = Wrap(Mathf.FloorToInt(v * size), size);
            return map[y * size + x];
        }

        static int Wrap(int i, int n)
        {
            i %= n;
            return i < 0 ? i + n : i;
        }
    }
}
