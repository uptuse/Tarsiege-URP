using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Read-only measurement of the baked TerrainData — the numbers that decide whether the map
    /// moved.
    ///
    /// <b>Why this exists.</b> Assets/Settings/TarsiegeTerrain.asset is gitignored (it is ~750 MB),
    /// so the map is not stored anywhere: it exists only as a function of the forge source plus
    /// seed 1337. Nothing in the repo pinned it. A heightmap fingerprint lived in one prose
    /// sentence of a handoff doc, and the one gate that ever existed (TerrainMicroreliefGuard)
    /// hashed the POLICY string, not the heights, so it could not have caught a map that moved.
    /// That is how a "hydraulic erosion regression" was misdiagnosed: the regression reproduced
    /// identically at zero droplets, because the cause was re-forging at all.
    ///
    /// <b>What it measures</b>, and why each one is here:
    ///   - heightHash   — the whole surface. This IS the TerrainCollider, so it is the gameplay
    ///                    pin: skiing reads this and nothing else.
    ///   - sites        — both plateaus are clamped to fixed heights (0.30 / 0.40 of 600 m) with a
    ///                    180-300 m feather. Bases must not move even when the terrain around
    ///                    them does.
    ///   - bands        — the slope histogram, bucketed at the edges the ski model actually cares
    ///                    about rather than round numbers (see BandEdgesDeg).
    ///   - skiLineRock  — rock/scree share along the valley centreline, which is what proves
    ///                    TerrainSurfaceForge's valley guard still holds. Painted rock displaces
    ///                    the heightmap, so rock on the ski line is a crag in the racing groove.
    ///
    /// <b>It asserts nothing.</b> This is the measurement; TerrainLookTests owns the pin. Keeping
    /// them apart means the same code produces both the gate and the report you read when the
    /// gate goes red, so a re-bless is a diff of numbers rather than a fresh investigation.
    /// </summary>
    internal static class TerrainFingerprint
    {
        internal const string ReportPath = "Artifacts/terrain/fingerprint.json";

        /// <summary>
        /// Slope band edges in degrees. The two interior ones are NOT round numbers: they are
        /// PlayerMotor.SteepFactor's own knees, solved out of
        /// <c>clamp01((1 - |n.y| - 0.10) / 0.22)</c> — it leaves zero at |n.y| = 0.90
        /// (acos = 25.84 deg) and reaches one at |n.y| = 0.68 (acos = 47.16 deg). So the middle
        /// band is exactly the ground on which carving can generate speed. Measuring anywhere
        /// else would be measuring a number the game does not use.
        /// </summary>
        internal static readonly float[] BandEdgesDeg = { 8f, 25.84f, 47.16f, 60f, 75f };

        internal const float SiteRingRadius = 60f;
        const int SiteRingSamples = 72;
        const int BandGrid = 200;
        const float SkiLineStepMeters = 4f;

        internal struct Report
        {
            public bool present;
            public int heightmapResolution;
            public string heightHash;
            public float siteAHeight, siteBHeight;
            public float siteARingDeviation, siteBRingDeviation;
            /// <summary>Percent of samples in each band, length BandEdgesDeg.Length + 1.</summary>
            public float[] bandPercent;
            public float skiLineRockShare;
            public int skiLineSamples;
        }

        internal static TerrainData Load() =>
            AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainForge.TerrainPath);

        /// <summary>
        /// MD5 over the heightmap in a form that does not depend on float bit patterns.
        ///
        /// GetHeights returns normalised floats, but Unity stores heights as 16-bit, so hashing
        /// the raw floats would pin representation noise rather than terrain. Heights are
        /// therefore requantised to the ushort the engine actually keeps, emitted row-major,
        /// little-endian, two bytes per post. Spelled out here rather than left to BitConverter
        /// so the pin means the same thing on any host.
        /// </summary>
        internal static string HashHeights(TerrainData td)
        {
            int res = td.heightmapResolution;
            float[,] h = td.GetHeights(0, 0, res, res);
            var buf = new byte[res * res * 2];
            int o = 0;
            for (int y = 0; y < res; y++)
            {
                for (int x = 0; x < res; x++)
                {
                    int q = Mathf.Clamp(Mathf.RoundToInt(h[y, x] * 65535f), 0, 65535);
                    buf[o++] = (byte)(q & 0xFF);
                    buf[o++] = (byte)((q >> 8) & 0xFF);
                }
            }

            using var md5 = MD5.Create();
            byte[] hash = md5.ComputeHash(buf);
            var sb = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        static float HeightAt(TerrainData td, float x, float z) =>
            td.GetInterpolatedHeight(x / TerrainForge.Size, z / TerrainForge.Size);

        /// <summary>
        /// Largest height difference anywhere on a ring around a site. The plateau clamp is what
        /// keeps a base buildable, so the interesting number is the WORST post on the ring, not
        /// its mean — a mean hides a single spike straight through a spawn.
        /// </summary>
        static float RingDeviation(TerrainData td, Vector2 site)
        {
            float centre = HeightAt(td, site.x, site.y);
            float worst = 0f;
            for (int i = 0; i < SiteRingSamples; i++)
            {
                float a = i * Mathf.PI * 2f / SiteRingSamples;
                float h = HeightAt(td,
                    site.x + Mathf.Cos(a) * SiteRingRadius,
                    site.y + Mathf.Sin(a) * SiteRingRadius);
                worst = Mathf.Max(worst, Mathf.Abs(h - centre));
            }
            return worst;
        }

        static float[] SlopeBands(TerrainData td)
        {
            var counts = new int[BandEdgesDeg.Length + 1];
            for (int j = 0; j < BandGrid; j++)
            {
                float nz = (j + 0.5f) / BandGrid;
                for (int i = 0; i < BandGrid; i++)
                {
                    float steep = td.GetSteepness((i + 0.5f) / BandGrid, nz);
                    int band = BandEdgesDeg.Length;
                    for (int b = 0; b < BandEdgesDeg.Length; b++)
                    {
                        if (steep < BandEdgesDeg[b]) { band = b; break; }
                    }
                    counts[band]++;
                }
            }

            var pct = new float[counts.Length];
            float total = BandGrid * (float)BandGrid;
            for (int b = 0; b < counts.Length; b++) pct[b] = counts[b] * 100f / total;
            return pct;
        }

        /// <summary>
        /// Mean rock + scree splat weight along the valley centreline. Walks the SAME polyline the
        /// terrain was shaped around (ResolveValleyPath), not the hardcoded fallback — measuring
        /// the wrong line would report a clean groove while the real one craggs up.
        /// </summary>
        static float SkiLineRockShare(TerrainData td, out int samples)
        {
            samples = 0;
            Vector2[] path = TerrainForge.ResolveValleyPath();
            if (path == null || path.Length < 2) return -1f;

            int aw = td.alphamapWidth, ah = td.alphamapHeight, layers = td.alphamapLayers;
            float[,,] alpha = td.GetAlphamaps(0, 0, aw, ah);
            int rock = TerrainForge.RockLayer;
            bool hasScree = layers > rock + 1;

            float total = 0f;
            for (int seg = 0; seg + 1 < path.Length; seg++)
            {
                Vector2 a = path[seg], b = path[seg + 1];
                int steps = Mathf.Max(1, Mathf.RoundToInt(Vector2.Distance(a, b) / SkiLineStepMeters));
                for (int s = 0; s < steps; s++)
                {
                    Vector2 p = Vector2.Lerp(a, b, s / (float)steps);
                    int ax = Mathf.Clamp(Mathf.RoundToInt(p.x / TerrainForge.Size * (aw - 1)), 0, aw - 1);
                    int az = Mathf.Clamp(Mathf.RoundToInt(p.y / TerrainForge.Size * (ah - 1)), 0, ah - 1);
                    float w = alpha[az, ax, rock];
                    if (hasScree) w += alpha[az, ax, rock + 1];
                    total += w;
                    samples++;
                }
            }
            return samples > 0 ? total / samples : -1f;
        }

        internal static Report Measure()
        {
            TerrainData td = Load();
            if (td == null) return new Report { present = false };

            return new Report
            {
                present = true,
                heightmapResolution = td.heightmapResolution,
                heightHash = HashHeights(td),
                siteAHeight = HeightAt(td, TerrainForge.SiteA.x, TerrainForge.SiteA.y),
                siteBHeight = HeightAt(td, TerrainForge.SiteB.x, TerrainForge.SiteB.y),
                siteARingDeviation = RingDeviation(td, TerrainForge.SiteA),
                siteBRingDeviation = RingDeviation(td, TerrainForge.SiteB),
                bandPercent = SlopeBands(td),
                skiLineRockShare = SkiLineRockShare(td, out int n),
                skiLineSamples = n,
            };
        }

        static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

        /// <summary>
        /// Batch/step entry: measure and write the report. Degrades rather than throwing when the
        /// terrain has not been forged yet — a fresh clone has no TerrainData at all, and that is
        /// a normal state here, not a failure.
        /// </summary>
        internal static void Run()
        {
            Report r = Measure();
            var sb = new StringBuilder();
            sb.Append("{\n  \"schema\": \"tarsiege-terrain-fingerprint/1\",\n");
            sb.Append("  \"present\": ").Append(r.present ? "true" : "false").Append(",\n");
            if (r.present)
            {
                sb.Append("  \"heightmapResolution\": ").Append(r.heightmapResolution).Append(",\n");
                sb.Append("  \"heightHash\": \"").Append(r.heightHash).Append("\",\n");
                sb.Append("  \"siteAHeight\": ").Append(F(r.siteAHeight)).Append(",\n");
                sb.Append("  \"siteBHeight\": ").Append(F(r.siteBHeight)).Append(",\n");
                sb.Append("  \"siteARingDeviation\": ").Append(F(r.siteARingDeviation)).Append(",\n");
                sb.Append("  \"siteBRingDeviation\": ").Append(F(r.siteBRingDeviation)).Append(",\n");
                sb.Append("  \"bandEdgesDeg\": [");
                for (int i = 0; i < BandEdgesDeg.Length; i++)
                    sb.Append(i > 0 ? ", " : "").Append(F(BandEdgesDeg[i]));
                sb.Append("],\n  \"bandPercent\": [");
                for (int i = 0; i < r.bandPercent.Length; i++)
                    sb.Append(i > 0 ? ", " : "").Append(F(r.bandPercent[i]));
                sb.Append("],\n");
                sb.Append("  \"skiLineRockShare\": ").Append(F(r.skiLineRockShare)).Append(",\n");
                sb.Append("  \"skiLineSamples\": ").Append(r.skiLineSamples).Append("\n");
            }
            else
            {
                sb.Append("  \"note\": \"no TerrainData at ")
                  .Append(TerrainForge.TerrainPath)
                  .Append(" - run ForgeTerrain\"\n");
            }
            sb.Append("}\n");

            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, sb.ToString());

            if (!r.present)
            {
                Debug.LogWarning("[Forge] TerrainFingerprint: no terrain at " +
                                 TerrainForge.TerrainPath + " — run ForgeTerrain.");
                Forge.Ok(ReportPath + " (no terrain)");
                return;
            }

            Debug.Log("[Forge] TerrainFingerprint: hash=" + r.heightHash +
                      " sites=" + F(r.siteAHeight) + "/" + F(r.siteBHeight) +
                      " ring=" + F(r.siteARingDeviation) + "/" + F(r.siteBRingDeviation) +
                      " skiLineRock=" + F(r.skiLineRockShare) + " over " + r.skiLineSamples);
            Forge.Ok(ReportPath);
        }
    }
}
