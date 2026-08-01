using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Builds cliff faces out of the Poly Haven scans as continuous *ribbons* rather
    /// than a per-cell scatter.
    ///
    /// The previous coverage solver rasterised the rock splat into 16 m cells and
    /// dropped one mesh per cell, oriented so the scan's face lay along the terrain
    /// normal. On a 50 degree hillside that tips every formation onto its back, and
    /// a grid of independently-jittered rocks reads as a rash rather than as a cliff.
    ///
    /// This solver instead treats a cliff as what it geologically is: a line. It
    /// traces iso-elevation contours through the steep, rock-painted parts of the
    /// terrain and lays overlapping wall scans end-to-end along them, upright, in
    /// stacked courses separated by terraces, with a talus line burying the base
    /// seam. Every piece keeps world up as its up axis and its scanned face pointing
    /// out of the hill.
    /// </summary>
    /// <summary>
    /// Cliff generation. This module now carries TWO strategies over one shared
    /// discovery front-end (band detection -> marching-squares contour chains ->
    /// stacked courses):
    ///
    ///   Sculpt() — LIVE. Cuts the courses straight into the heightmap. Terrain is
    ///     already being drawn, so relief costs no extra draw calls, and it can cover
    ///     the whole map rather than only where meshes were placed.
    ///   Build()  — RETIRED, kept intact and uncalled. Placed Poly Haven scans along
    ///     the same chains. Superseded because 438 meshes bought silhouette only where
    ///     they stood. Its one real advantage is the one a height field cannot have:
    ///     overhangs. Re-point TerrainForge at it to bring the meshes back.
    ///
    /// Two failure modes from the mesh-era terrain carve are design rules here, both
    /// diagnosed from a visible 5 m crease in play:
    ///   * Clamp depth, never skip a sample. Skipping left a sample at full height
    ///     beside a neighbour carved the full cap — a 5 m step across 2 m of ground.
    ///   * Smoothing must be free to RAISE a sample as well as lower it. Min-ing the
    ///     smoothed result against the carved one discards exactly the half that
    ///     softens a step edge, which is why the old smoothing pass never removed it.
    /// </summary>
    internal static class CliffRibbonForge
    {
        // ---------------------------------------------------------------- tuning

        /// <summary>Sample grid across the terrain. 512 gives 8 m cells on 4 km.</summary>
        const int Resolution = 512;

        /// <summary>A cell is cliff when it is this steep AND painted this rocky.</summary>
        const float BandSlopeMin = 38f;
        const float BandRockMin = 0.30f;
        const int MinBandCells = 24;

        /// <summary>
        /// Height of one course of wall, in metres, and how many may stack. Courses
        /// are contiguous, so these two together bound how much relief a ribbon
        /// covers — 22 m x 12 reaches 264 m, enough for the tallest band on this map.
        /// 22 m also keeps coastal_cliff_02 near scale 2.2, well inside the range
        /// where the scan's texel density still holds up.
        /// </summary>
        const float CourseHeight = 22f;
        const int MaxCourses = 12;

        /// <summary>Prototype scope: how far from the anchor to look for a band.</summary>
        const float PrototypeRadius = 1200f;

        // ------------------------------------------------- terrain sculpting (live)

        /// <summary>
        /// Horizontal run of one course's drop, in metres. Steepness is
        /// courseHeight / faceWidth, so 22 m over 8 m is about 70 degrees. The
        /// heightmap samples every 2.0 m (2049 across 4096 m), so 8 m is four
        /// samples — near the practical floor. Going materially narrower cannot be
        /// represented and just returns a one-sample cliff with stair-stepped sides.
        /// </summary>
        const float SculptFaceWidth = 8f;

        /// <summary>Shelf flattened on the uphill side of each contour, in metres.</summary>
        const float SculptBenchWidth = 6f;

        /// <summary>Per-metre-of-arc variation in face width, as a fraction.</summary>
        const float FaceWidthJitter = 0.35f;
        /// <summary>Wavelength of that variation along the contour, in metres.</summary>
        const float FaceWidthWavelength = 70f;

        /// <summary>
        /// Vertical channels cut into the face. Real cliffs are drained by gullies;
        /// without them a sculpted band is a smooth extruded curve, which reads as
        /// terrain-with-a-filter rather than as rock.
        /// </summary>
        const float GougeThreshold = 0.62f;
        const float GougeWavelength = 26f;
        const float GougeDepthFraction = 0.38f;
        const float GougeNarrowing = 0.45f;

        /// <summary>
        /// Smoothing passes over the sculpted region. Unlike the retired carve these
        /// are free to raise a sample as well as lower it, bounded only by never
        /// exceeding the original terrain.
        /// </summary>
        const int SculptSmoothPasses = 2;

        /// <summary>
        /// How far a course wanders vertically along its own length, as a fraction of
        /// CourseHeight. Without this every course is a perfectly level bench and the
        /// stack reads as an amphitheatre.
        /// </summary>
        const float UndulationFraction = 0.42f;
        /// <summary>Per-piece deviation from the course height, so the top edge breaks up.</summary>
        const float CourseHeightJitter = 0.22f;
        /// <summary>
        /// A size hierarchy. Rock does not come in one grade: without a minority of
        /// clearly bigger and clearly smaller blocks every piece reads as the same
        /// object at the same scale, which is the core of the "too consistent" look.
        /// </summary>
        const float OversizeChance = 0.18f;
        // Kept low and not too small: an undersized piece replaces a full-height one on
        // its station, so every one of them is a potential hole through to bare terrain.
        const float UndersizeChance = 0.10f;
        /// <summary>
        /// Courses are scaled slightly taller than their spacing so consecutive rows
        /// overlap vertically instead of abutting. Abutting rows expose the hillside
        /// wherever a piece lands at the short end of its height jitter.
        /// </summary>
        const float CourseOverlapFactor = 1.22f;
        /// <summary>
        /// Yaw wander off the contour normal. Pieces all facing exactly outward catch
        /// the sun at exactly the same angle, so the whole face shades as one flat
        /// plane however varied the geometry is.
        /// </summary>
        const float YawJitterDegrees = 16f;
        /// <summary>Chance a station is left empty, opening multi-course vertical faces.</summary>
        const float CourseGapChance = 0.07f;
        /// <summary>Only every Nth course gets a terrace; terracing all of them bands the hill.</summary>
        const int TerraceEveryNthCourse = 3;
        /// <summary>Fraction of terrace stations actually filled.</summary>
        const float TerraceDensity = 0.45f;

        /// <summary>
        /// Fraction of a wall piece's height buried below its contour. Generous on
        /// purpose: these scans are cropped rectangles, so the bottom edge is a
        /// dead-straight cut that has to finish underground.
        /// </summary>
        const float WallSinkMin = 0.28f;
        const float WallSinkMax = 0.40f;

        /// <summary>
        /// How much consecutive pieces overlap along the chain. Raised so a piece's
        /// vertical crop edge always lands behind its neighbour rather than in open
        /// view — the straight left/right cuts are as conspicuous as the bottom one.
        /// </summary>
        const float OverlapMin = 0.40f;
        const float OverlapMax = 0.52f;

        /// <summary>
        /// Fraction of a piece's depth pushed back into the hillside. Only the middle
        /// of a scan should ever be visible — its left and right boundaries are crop
        /// lines, and the deeper the piece sits the further those retreat into the
        /// hill. Pairs with the higher overlap below, which hides them behind the
        /// neighbouring piece.
        /// </summary>
        const float EmbedDepthFraction = 0.42f;

        /// <summary>Scan scale is clamped here; beyond it the photogrammetry smears.</summary>
        const float ScaleMin = 0.7f;
        const float ScaleMax = 3.6f;

        /// <summary>Per-axis deviation from uniform. Texel density dies past ~1.3:1.</summary>
        const float Anisotropy = 0.12f;

        const float ChainResampleMetres = 4f;
        const float MinChainMetres = 40f;

        // ------------------------------------------------------------------ types

        /// <summary>A scan plus the orientation it is used in for wall duty.</summary>
        struct WallOption
        {
            public CliffForge.CliffPiece piece;
            public bool pitched;
        }

        sealed class Band
        {
            public int id;
            public readonly List<Vector2Int> cells = new List<Vector2Int>();
            public Vector2 centroid;
            public float minHeight = float.MaxValue;
            public float maxHeight = float.MinValue;
        }

        sealed class Chain
        {
            public int id;
            public int course;
            public float elevation;
            /// <summary>This band's course height; varies per band, not global.</summary>
            public float courseHeight = CourseHeight;
            public readonly List<Vector2> points = new List<Vector2>();
            public readonly List<Vector2> outward = new List<Vector2>();
            public float Length;
        }

        // ------------------------------------------------------------------ entry

        /// <summary>
        /// Appends ribbon placements to <paramref name="data"/>. When
        /// <paramref name="anchor"/> is supplied only the single band nearest it is
        /// built — the prototype scope. Pass null to build every qualifying band.
        /// </summary>
        internal static void Build(TerrainData td, float terrainSize, int seed,
                                   Vector2? anchor, TerrainForge.RockScatterData data)
        {
            CliffForge.CliffPiece[] shelves = CliffForge.PiecesInRole(CliffForge.CliffRole.Shelf);
            CliffForge.CliffPiece[] talus = CliffForge.PiecesInRole(CliffForge.CliffRole.Talus);
            // Wall pool = the upright Wall scans plus every Shelf scan pitched onto its
            // side. Three meshes across two hundred placements repeats visibly however
            // hard the scale and yaw are jittered; pitching doubles the pool with
            // silhouettes that are genuinely different shapes rather than the same
            // shape resized.
            var pool = new List<WallOption>();
            foreach (CliffForge.CliffPiece p in CliffForge.PiecesInRole(CliffForge.CliffRole.Wall))
                pool.Add(new WallOption { piece = p, pitched = false });
            foreach (CliffForge.CliffPiece p in shelves)
                pool.Add(new WallOption { piece = p, pitched = true });
            WallOption[] walls = pool.ToArray();
            if (walls.Length == 0)
            {
                Debug.LogWarning("[CliffRibbonForge] No wall-role scans; skipping ribbons. " +
                                 "Run ForgeCliffs first.");
                return;
            }

            int n = Resolution;
            float cell = terrainSize / n;
            float[,] height = new float[n, n];
            bool[,] isCliff = new bool[n, n];
            SampleTerrain(td, terrainSize, n, cell, height, isCliff);

            List<Band> bands = FindBands(isCliff, height, n, cell);
            if (bands.Count == 0)
            {
                Debug.LogWarning("[CliffRibbonForge] No cliff bands found.");
                return;
            }

            List<Band> selected = bands;
            if (anchor.HasValue)
            {
                // Pick the LARGEST band in range, not the nearest. The hill that fills
                // the view from the player plateau wraps around it, so its centroid
                // lands close to the anchor — a nearest-but-at-least-200 m rule skips
                // the 1200-cell face entirely and picks a 29-cell scrap a kilometre out.
                Band best = null;
                foreach (Band band in bands)
                {
                    if (Vector2.Distance(band.centroid, anchor.Value) > PrototypeRadius) continue;
                    if (best == null || band.cells.Count > best.cells.Count) best = band;
                }
                if (best == null)
                {
                    Debug.LogWarning("[CliffRibbonForge] No cliff band within " +
                                     PrototypeRadius + " m of the anchor.");
                    return;
                }
                selected = new List<Band> { best };
                Debug.Log(string.Format(
                    "[CliffRibbonForge] Prototype band {0}: {1} cells, centroid ({2:F0}, {3:F0}), " +
                    "{4:F0} m from anchor, relief {5:F0} m",
                    best.id, best.cells.Count, best.centroid.x, best.centroid.y,
                    Vector2.Distance(best.centroid, anchor.Value),
                    best.maxHeight - best.minHeight));
            }

            int chainId = 0;
            int wallCount = 0, shelfCount = 0, talusCount = 0;
            foreach (Band band in selected)
            {
                float relief = band.maxHeight - band.minHeight;
                // Per-band course height and starting phase. A single global course
                // height marches identical strata up the whole hill at one fixed
                // period — the strongest remaining "this is procedural" cue once the
                // benches are gone. Varying the period and the offset per band means
                // no two stretches of cliff share a rhythm.
                float bandCourseHeight = CourseHeight *
                    Mathf.Lerp(0.80f, 1.15f, Hash01(Hash(band.id, 991, seed), 3));
                float coursePhase = Mathf.Lerp(0.05f, 0.85f,
                    Hash01(Hash(band.id, 997, seed), 5));
                // Courses stack contiguously from the foot of the band upward, one
                // course-height apart, so consecutive rows of wall touch. Spreading a
                // fixed course count evenly across the relief instead leaves bare
                // terrain between them — this band is 246 m tall, so three evenly
                // spaced 16 m courses would show 65 m of naked hillside between each.
                int courses = Mathf.Clamp(Mathf.CeilToInt(relief / bandCourseHeight), 1, MaxCourses);
                bool[,] mask = BandMask(band, n);

                for (int course = 0; course < courses; course++)
                {
                    // The phase inset keeps the lowest course off the band's very edge,
                    // where the contour degenerates into scraps.
                    float elevation = band.minHeight + (course + coursePhase) * bandCourseHeight;
                    if (elevation > band.maxHeight) break;
                    List<List<Vector2>> raw = MarchingSquares(height, mask, n, cell, elevation);

                    foreach (List<Vector2> polyline in raw)
                    {
                        Chain chain = BuildChain(polyline, td, terrainSize, elevation,
                                                 chainId, course);
                        if (chain == null) continue;
                        chain.courseHeight = bandCourseHeight;
                        chainId++;
                        wallCount += PlaceCourse(chain, walls, band, seed, data);
                        // Terracing every course is what turned the first build into a
                        // flight of quarry benches. Ledges belong at a few horizons.
                        if (course < courses - 1 && shelves.Length > 0 &&
                            course % TerraceEveryNthCourse == 1)
                            shelfCount += PlaceTerrace(chain, shelves, band, seed, data);
                        // Scree needs ground to sit on. At the band's foot that is the
                        // valley floor; higher up it is only the terrace courses.
                        // Spilling it from every course leaves boulders hanging in
                        // mid-air a few metres out from a vertical face.
                        bool onTerrace = course % TerraceEveryNthCourse == 1;
                        if (talus.Length > 0 && (course == 0 || onTerrace))
                            talusCount += PlaceTalus(chain, talus, band, seed, data,
                                                     dense: course == 0);
                        if (course == courses - 1 && shelves.Length > 0)
                            shelfCount += PlaceBrow(chain, shelves, band, seed, data);
                    }
                }
            }

            data.coverage.regionCount = selected.Count;
            data.coverage.cellSizeMeters = cell;
            Debug.Log(string.Format(
                "[CliffRibbonForge] {0} band(s), {1} chains -> {2} wall, {3} terrace/brow, " +
                "{4} talus ({5} pieces total)",
                selected.Count, chainId, wallCount, shelfCount, talusCount,
                wallCount + shelfCount + talusCount));
        }

        // ----------------------------------------------------------------- sampling

        // ------------------------------------------------------------ sculpt entry

        /// <summary>
        /// Cuts cliff courses into the heightmap along the same contour chains the
        /// mesh ribbon used. Carve-only: a sample is never raised above the terrain
        /// the noise generated, so this cannot create floating ground and re-running
        /// it converges instead of drifting.
        ///
        /// Pass null for <paramref name="anchor"/> to sculpt every qualifying band;
        /// pass a site to sculpt only the largest band near it (prototype scope).
        /// </summary>
        internal static void Sculpt(TerrainData td, float terrainSize, int seed,
                                    Vector2? anchor)
        {
            int n = Resolution;
            float cell = terrainSize / n;
            var height = new float[n, n];
            var isCliff = new bool[n, n];
            SampleTerrain(td, terrainSize, n, cell, height, isCliff);

            List<Band> bands = FindBands(isCliff, height, n, cell);
            if (bands.Count == 0)
            {
                Debug.LogWarning("[CliffSculpt] No cliff bands found.");
                return;
            }

            List<Band> selected = SelectBands(bands, anchor);
            if (selected == null) return;

            int hres = td.heightmapResolution;
            float heightRange = td.size.y;
            float[,] heights = td.GetHeights(0, 0, hres, hres);
            var original = (float[,])heights.Clone();
            var touched = new bool[hres, hres];

            int chainId = 0, chains = 0;
            foreach (Band band in selected)
            {
                float relief = band.maxHeight - band.minHeight;
                float bandCourseHeight = CourseHeight *
                    Mathf.Lerp(0.80f, 1.15f, Hash01(Hash(band.id, 991, seed), 3));
                float coursePhase = Mathf.Lerp(0.05f, 0.85f,
                    Hash01(Hash(band.id, 997, seed), 5));
                int courses = Mathf.Clamp(Mathf.CeilToInt(relief / bandCourseHeight),
                                          1, MaxCourses);
                bool[,] mask = BandMask(band, n);

                for (int course = 0; course < courses; course++)
                {
                    float elevation = band.minHeight + (course + coursePhase) * bandCourseHeight;
                    if (elevation > band.maxHeight) break;

                    foreach (List<Vector2> polyline in
                             MarchingSquares(height, mask, n, cell, elevation))
                    {
                        Chain chain = BuildChain(polyline, td, terrainSize, elevation,
                                                 chainId, course);
                        if (chain == null) continue;
                        chain.courseHeight = bandCourseHeight;
                        chainId++;
                        chains++;
                        SculptChain(heights, touched, hres, terrainSize, heightRange,
                                    chain, seed);
                    }
                }
            }

            if (chains == 0)
            {
                Debug.LogWarning("[CliffSculpt] Bands found but no contour chains built.");
                return;
            }

            SmoothSculpt(heights, original, touched, hres);

            float deepest = 0f;
            int cut = 0;
            for (int z = 0; z < hres; z++)
                for (int x = 0; x < hres; x++)
                {
                    float drop = (original[z, x] - heights[z, x]) * heightRange;
                    if (drop <= 1e-4f) continue;
                    cut++;
                    if (drop > deepest) deepest = drop;
                }

            td.SetHeights(0, 0, heights);
            UnityEditor.EditorUtility.SetDirty(td);
            Debug.Log(string.Format(
                "[CliffSculpt] {0} chains over {1} band(s): {2} samples cut, deepest {3:F1} m.",
                chains, selected.Count, cut, deepest));
        }

        /// <summary>Shared band pick: all of them, or the largest near an anchor.</summary>
        static List<Band> SelectBands(List<Band> bands, Vector2? anchor)
        {
            if (!anchor.HasValue) return bands;

            Band best = null;
            foreach (Band band in bands)
            {
                if (Vector2.Distance(band.centroid, anchor.Value) > PrototypeRadius) continue;
                if (best == null || band.cells.Count > best.cells.Count) best = band;
            }
            if (best == null)
            {
                Debug.LogWarning("[CliffSculpt] No cliff band within " +
                                 PrototypeRadius + " m of the anchor.");
                return null;
            }
            Debug.Log(string.Format(
                "[CliffSculpt] Band {0}: {1} cells, centroid ({2:F0}, {3:F0}), relief {4:F0} m",
                best.id, best.cells.Count, best.centroid.x, best.centroid.y,
                best.maxHeight - best.minHeight));
            return new List<Band> { best };
        }

        /// <summary>
        /// Cuts one contour into the heightmap. For every sample within reach of the
        /// chain we take the signed horizontal distance to it — negative uphill,
        /// positive downhill — and lower the sample to the course profile at that
        /// distance. Nearest-segment wins, so corners resolve to the tighter cut
        /// rather than double-carving.
        /// </summary>
        static void SculptChain(float[,] heights, bool[,] touched, int hres,
                                float terrainSize, float heightRange,
                                Chain chain, int seed)
        {
            float spacing = terrainSize / (hres - 1);
            float courseHeight = chain.courseHeight;
            float maxReach = SculptBenchWidth + SculptFaceWidth * (1f + FaceWidthJitter);
            float arcBase = Hash01(Hash(chain.id, 733, seed), 11) * 1000f;

            float arc = 0f;
            for (int i = 0; i + 1 < chain.points.Count; i++)
            {
                Vector2 a = chain.points[i];
                Vector2 b = chain.points[i + 1];
                Vector2 seg = b - a;
                float segLen = seg.magnitude;
                if (segLen < 1e-3f) continue;
                Vector2 dir = seg / segLen;
                Vector2 outward = chain.outward[i];

                int minX = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, b.x) - maxReach) / spacing));
                int maxX = Mathf.Min(hres - 1, Mathf.CeilToInt((Mathf.Max(a.x, b.x) + maxReach) / spacing));
                int minZ = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.y, b.y) - maxReach) / spacing));
                int maxZ = Mathf.Min(hres - 1, Mathf.CeilToInt((Mathf.Max(a.y, b.y) + maxReach) / spacing));

                for (int z = minZ; z <= maxZ; z++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        var p = new Vector2(x * spacing, z * spacing);
                        Vector2 toP = p - a;
                        float t = Mathf.Clamp(Vector2.Dot(toP, dir), 0f, segLen);
                        Vector2 closest = a + dir * t;
                        Vector2 offset = p - closest;
                        float dist = offset.magnitude;
                        if (dist > maxReach) continue;

                        // Signed: outward (downhill) is the face, inward is the bench.
                        float signed = Vector2.Dot(offset, outward) >= 0f ? dist : -dist;
                        float target = FaceProfile(signed, arc + t + arcBase, courseHeight,
                                                   chain.elevation);
                        if (float.IsNaN(target)) continue;

                        float normalized = Mathf.Clamp01(target / heightRange);
                        if (normalized < heights[z, x])
                        {
                            heights[z, x] = normalized;
                            touched[z, x] = true;
                        }
                        else
                        {
                            // Still mark it: the smoothing pass needs the untouched
                            // shoulder next to a cut, or it has nothing to blend into.
                            touched[z, x] = true;
                        }
                    }
                }
                arc += segLen;
            }
        }

        /// <summary>
        /// Height of the cliff profile at signed horizontal distance
        /// <paramref name="s"/> from the contour (positive = downhill). Returns NaN
        /// where the profile has no opinion, so the caller leaves the sample alone.
        /// </summary>
        static float FaceProfile(float s, float arc, float courseHeight, float elevation)
        {
            // Face width breathes along the contour, and gullies periodically bite in
            // and steepen it. Perlin rather than a hash so neighbouring samples agree.
            float widthNoise = Mathf.PerlinNoise(arc / FaceWidthWavelength, 0.5f);
            float width = SculptFaceWidth *
                          Mathf.Lerp(1f - FaceWidthJitter, 1f + FaceWidthJitter, widthNoise);

            float gouge = Mathf.PerlinNoise(arc / GougeWavelength, 11.7f);
            float gougeAmount = gouge > GougeThreshold
                ? Mathf.InverseLerp(GougeThreshold, 1f, gouge)
                : 0f;
            width *= 1f - GougeNarrowing * gougeAmount;
            float drop = courseHeight * (1f + GougeDepthFraction * gougeAmount);

            if (s <= -SculptBenchWidth) return float.NaN;   // uphill, out of reach
            if (s <= 0f) return elevation;                  // bench: flatten to contour
            if (s >= width) return float.NaN;               // downhill, past the face

            float k = Mathf.Clamp01(s / width);
            return elevation - drop * (k * k * (3f - 2f * k));
        }

        /// <summary>
        /// Blurs the sculpted region. Crucially this may RAISE a sample — that is the
        /// half the retired carve's smoothing threw away, and the reason its 5 m steps
        /// survived. The only hard bound is the original terrain: sculpting carves.
        /// </summary>
        static void SmoothSculpt(float[,] heights, float[,] original, bool[,] touched, int hres)
        {
            for (int pass = 0; pass < SculptSmoothPasses; pass++)
            {
                var source = (float[,])heights.Clone();
                for (int z = 1; z < hres - 1; z++)
                {
                    for (int x = 1; x < hres - 1; x++)
                    {
                        if (!touched[z, x]) continue;
                        float blurred = (source[z, x] * 4f +
                                         source[z - 1, x] + source[z + 1, x] +
                                         source[z, x - 1] + source[z, x + 1]) / 8f;
                        heights[z, x] = Mathf.Min(blurred, original[z, x]);
                    }
                }
            }
        }

        static void SampleTerrain(TerrainData td, float terrainSize, int n, float cell,
                                  float[,] height, bool[,] isCliff)
        {
            float[,,] alpha = td.GetAlphamaps(0, 0, td.alphamapWidth, td.alphamapHeight);
            int rockChannel = Mathf.Min(2, td.alphamapLayers - 1);
            for (int z = 0; z < n; z++)
            {
                float nz = (z + 0.5f) / n;
                int az = Mathf.Clamp(Mathf.RoundToInt(nz * (td.alphamapHeight - 1)),
                                     0, td.alphamapHeight - 1);
                for (int x = 0; x < n; x++)
                {
                    float nx = (x + 0.5f) / n;
                    int ax = Mathf.Clamp(Mathf.RoundToInt(nx * (td.alphamapWidth - 1)),
                                         0, td.alphamapWidth - 1);
                    height[z, x] = td.GetInterpolatedHeight(nx, nz);
                    isCliff[z, x] = td.GetSteepness(nx, nz) >= BandSlopeMin &&
                                    alpha[az, ax, rockChannel] >= BandRockMin;
                }
            }
        }

        static List<Band> FindBands(bool[,] isCliff, float[,] height, int n, float cell)
        {
            var bands = new List<Band>();
            var seen = new bool[n, n];
            var queue = new Queue<Vector2Int>();
            int[] dx = { -1, 0, 1, -1, 1, -1, 0, 1 };
            int[] dz = { -1, -1, -1, 0, 0, 1, 1, 1 };

            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    if (!isCliff[z, x] || seen[z, x]) continue;
                    var band = new Band { id = bands.Count };
                    seen[z, x] = true;
                    queue.Enqueue(new Vector2Int(x, z));
                    var sum = Vector2.zero;
                    while (queue.Count > 0)
                    {
                        Vector2Int p = queue.Dequeue();
                        band.cells.Add(p);
                        sum += new Vector2((p.x + 0.5f) * cell, (p.y + 0.5f) * cell);
                        float h = height[p.y, p.x];
                        if (h < band.minHeight) band.minHeight = h;
                        if (h > band.maxHeight) band.maxHeight = h;
                        for (int d = 0; d < 8; d++)
                        {
                            int qx = p.x + dx[d], qz = p.y + dz[d];
                            if (qx < 0 || qz < 0 || qx >= n || qz >= n) continue;
                            if (seen[qz, qx] || !isCliff[qz, qx]) continue;
                            seen[qz, qx] = true;
                            queue.Enqueue(new Vector2Int(qx, qz));
                        }
                    }
                    if (band.cells.Count < MinBandCells) continue;
                    band.centroid = sum / band.cells.Count;
                    band.id = bands.Count;
                    bands.Add(band);
                }
            }
            return bands;
        }

        /// <summary>
        /// Band membership dilated by one cell. Marching squares needs all four
        /// corners of a cell inside the mask, so an undilated band loses its own
        /// outermost ring — exactly the downhill edge the ribbon should sit on.
        /// </summary>
        static bool[,] BandMask(Band band, int n)
        {
            var core = new bool[n, n];
            foreach (Vector2Int p in band.cells) core[p.y, p.x] = true;
            var dilated = new bool[n, n];
            foreach (Vector2Int p in band.cells)
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int qx = p.x + dx, qz = p.y + dz;
                        if (qx < 0 || qz < 0 || qx >= n || qz >= n) continue;
                        dilated[qz, qx] = true;
                    }
            return dilated;
        }

        // --------------------------------------------------------- marching squares

        /// <summary>
        /// Standard marching squares over the height field, restricted to the band,
        /// returning linked polylines at the given elevation. This is what turns a
        /// 2D patch of "steep and rocky" into the 1D lines a cliff is actually made of.
        /// </summary>
        static List<List<Vector2>> MarchingSquares(float[,] h, bool[,] mask, int n,
                                                   float cell, float iso)
        {
            var segments = new List<Vector2>(); // consecutive pairs form one segment
            for (int z = 0; z < n - 1; z++)
            {
                for (int x = 0; x < n - 1; x++)
                {
                    if (!mask[z, x] || !mask[z, x + 1] || !mask[z + 1, x] || !mask[z + 1, x + 1])
                        continue;
                    float bl = h[z, x], br = h[z, x + 1], tr = h[z + 1, x + 1], tl = h[z + 1, x];
                    int code = (bl > iso ? 1 : 0) | (br > iso ? 2 : 0) |
                               (tr > iso ? 4 : 0) | (tl > iso ? 8 : 0);
                    if (code == 0 || code == 15) continue;

                    // Edge crossing points, in world metres.
                    Vector2 origin = new Vector2(x + 0.5f, z + 0.5f) * cell;
                    Vector2 bottom = origin + new Vector2(Frac(bl, br, iso) * cell, 0f);
                    Vector2 right = origin + new Vector2(cell, Frac(br, tr, iso) * cell);
                    Vector2 top = origin + new Vector2(Frac(tl, tr, iso) * cell, cell);
                    Vector2 left = origin + new Vector2(0f, Frac(bl, tl, iso) * cell);

                    switch (code)
                    {
                        case 1: case 14: Add(segments, left, bottom); break;
                        case 2: case 13: Add(segments, bottom, right); break;
                        case 3: case 12: Add(segments, left, right); break;
                        case 4: case 11: Add(segments, right, top); break;
                        case 6: case 9: Add(segments, bottom, top); break;
                        case 7: case 8: Add(segments, left, top); break;
                        // Saddles: resolve both ways; the pair is what the surface does.
                        case 5: Add(segments, left, top); Add(segments, bottom, right); break;
                        case 10: Add(segments, left, bottom); Add(segments, right, top); break;
                    }
                }
            }
            return LinkSegments(segments);
        }

        static float Frac(float a, float b, float iso)
        {
            float d = b - a;
            return Mathf.Abs(d) < 1e-6f ? 0.5f : Mathf.Clamp01((iso - a) / d);
        }

        static void Add(List<Vector2> segments, Vector2 a, Vector2 b)
        {
            segments.Add(a);
            segments.Add(b);
        }

        /// <summary>Joins loose marching-squares segments into ordered polylines.</summary>
        static List<List<Vector2>> LinkSegments(List<Vector2> segments)
        {
            int count = segments.Count / 2;
            var used = new bool[count];
            // Endpoints are shared exactly between neighbouring cells, so a coarse
            // quantisation is enough to index them.
            var index = new Dictionary<long, List<int>>();
            for (int i = 0; i < count; i++)
            {
                AddIndex(index, segments[i * 2], i);
                AddIndex(index, segments[i * 2 + 1], i);
            }

            var polylines = new List<List<Vector2>>();
            for (int i = 0; i < count; i++)
            {
                if (used[i]) continue;
                used[i] = true;
                var line = new LinkedList<Vector2>();
                line.AddLast(segments[i * 2]);
                line.AddLast(segments[i * 2 + 1]);
                Extend(line, index, segments, used, forward: true);
                Extend(line, index, segments, used, forward: false);
                var list = new List<Vector2>(line);
                if (list.Count >= 3) polylines.Add(list);
            }
            return polylines;
        }

        static void Extend(LinkedList<Vector2> line, Dictionary<long, List<int>> index,
                           List<Vector2> segments, bool[] used, bool forward)
        {
            while (true)
            {
                Vector2 tip = forward ? line.Last.Value : line.First.Value;
                if (!index.TryGetValue(Key(tip), out List<int> candidates)) return;
                int next = -1;
                Vector2 other = Vector2.zero;
                foreach (int s in candidates)
                {
                    if (used[s]) continue;
                    Vector2 a = segments[s * 2], b = segments[s * 2 + 1];
                    if (Key(a) == Key(tip)) { next = s; other = b; break; }
                    if (Key(b) == Key(tip)) { next = s; other = a; break; }
                }
                if (next < 0) return;
                used[next] = true;
                if (forward) line.AddLast(other); else line.AddFirst(other);
            }
        }

        static void AddIndex(Dictionary<long, List<int>> index, Vector2 p, int segment)
        {
            long k = Key(p);
            if (!index.TryGetValue(k, out List<int> list))
            {
                list = new List<int>(2);
                index[k] = list;
            }
            list.Add(segment);
        }

        static long Key(Vector2 p) =>
            ((long)Mathf.RoundToInt(p.x * 16f) << 32) ^ (uint)Mathf.RoundToInt(p.y * 16f);

        // -------------------------------------------------------------- chain build

        /// <summary>
        /// Resamples a raw contour to even spacing, smooths the yaw jitter out of it,
        /// and records the outward (downhill) horizontal direction at every station.
        /// </summary>
        static Chain BuildChain(List<Vector2> polyline, TerrainData td, float terrainSize,
                                float elevation, int id, int course)
        {
            float length = 0f;
            for (int i = 1; i < polyline.Count; i++)
                length += Vector2.Distance(polyline[i - 1], polyline[i]);
            if (length < MinChainMetres) return null;

            var resampled = new List<Vector2>();
            float travelled = 0f, nextStation = 0f;
            resampled.Add(polyline[0]);
            for (int i = 1; i < polyline.Count; i++)
            {
                Vector2 a = polyline[i - 1], b = polyline[i];
                float seg = Vector2.Distance(a, b);
                if (seg < 1e-4f) continue;
                while (nextStation + ChainResampleMetres <= travelled + seg)
                {
                    nextStation += ChainResampleMetres;
                    resampled.Add(Vector2.Lerp(a, b, (nextStation - travelled) / seg));
                }
                travelled += seg;
            }
            if (resampled.Count < 3) return null;

            // A 5-tap box smooth: the raw contour steps cell to cell, and that jitter
            // shows up directly as pieces rotating a few degrees against each other.
            var smoothed = new List<Vector2>(resampled.Count);
            for (int i = 0; i < resampled.Count; i++)
            {
                Vector2 sum = Vector2.zero;
                int taps = 0;
                for (int k = -2; k <= 2; k++)
                {
                    int j = i + k;
                    if (j < 0 || j >= resampled.Count) continue;
                    sum += resampled[j];
                    taps++;
                }
                smoothed.Add(sum / taps);
            }

            var chain = new Chain { id = id, course = course, elevation = elevation };
            foreach (Vector2 p in smoothed)
            {
                float nx = Mathf.Clamp01(p.x / terrainSize);
                float nz = Mathf.Clamp01(p.y / terrainSize);
                Vector3 normal = td.GetInterpolatedNormal(nx, nz);
                var outward = new Vector2(normal.x, normal.z);
                if (outward.sqrMagnitude < 1e-6f) continue;
                chain.points.Add(p);
                chain.outward.Add(outward.normalized);
            }
            if (chain.points.Count < 3) return null;

            for (int i = 1; i < chain.points.Count; i++)
                chain.Length += Vector2.Distance(chain.points[i - 1], chain.points[i]);
            return chain.Length >= MinChainMetres ? chain : null;
        }

        // ----------------------------------------------------------------- placement

        static int PlaceCourse(Chain chain, WallOption[] walls, Band band,
                               int seed, TerrainForge.RockScatterData data)
        {
            int placed = 0;
            float distance = 0f;
            int step = 0;
            while (distance < chain.Length)
            {
                int hash = Hash(chain.id * 7919 + step, chain.course, seed);
                WallOption option = walls[Mathf.Abs(hash / 3) % walls.Length];
                CliffForge.CliffPiece piece = option.piece;
                bool pitched = option.pitched;

                // Scale so pieces in a course stand at roughly one height — mixed
                // widths then read as one geological band rather than a row of
                // separately-sized rocks — but not exactly, or the course's top edge
                // rules a straight line across the hill.
                float heightRoll = Hash01(hash, 71);
                float sizeClass;
                if (heightRoll < OversizeChance) sizeClass = Mathf.Lerp(1.45f, 1.9f, Hash01(hash, 89));
                else if (heightRoll > 1f - UndersizeChance) sizeClass = Mathf.Lerp(0.72f, 0.88f, Hash01(hash, 97));
                else sizeClass = Mathf.Lerp(1f - CourseHeightJitter, 1f + CourseHeightJitter, Hash01(hash, 101));
                float targetHeight = chain.courseHeight * sizeClass * CourseOverlapFactor;
                float scale = Mathf.Clamp(targetHeight / Mathf.Max(0.01f, piece.HeightWhen(pitched)),
                                          ScaleMin, ScaleMax);
                // Taper the last stretch so the ribbon dies into the hillside.
                float remaining = chain.Length - distance;
                float pieceWidth = piece.WidthWhen(pitched) * scale;
                if (remaining < pieceWidth * 1.5f) scale *= 0.78f;

                Sample(chain, distance, out Vector2 point, out Vector2 outward);

                // Leave occasional gaps. A course that runs unbroken all the way round
                // is what makes stacked courses read as quarry benches; the holes let
                // one tall face show through several courses at once, which is what a
                // real cliff does.
                bool gap = Hash01(hash, 73) < CourseGapChance && step > 0 &&
                           remaining > pieceWidth * 2f;
                if (!gap)
                {
                    Emit(data, piece, point, outward, chain, scale, hash,
                         elevation: chain.elevation + CourseUndulation(chain, distance),
                         sinkFraction: Mathf.Lerp(WallSinkMin, WallSinkMax, Hash01(hash, 11)),
                         allowMirror: true, pitched: pitched);
                    placed++;
                }

                float overlap = Mathf.Lerp(OverlapMin, OverlapMax, Hash01(hash, 23));
                distance += Mathf.Max(4f, piece.WidthWhen(pitched) * scale * (1f - overlap));
                step++;
                if (step > 4000) break;
            }
            return placed;
        }

        /// <summary>
        /// Smooth rise and fall of a course along its own length. Marching squares
        /// hands back a mathematically level contour, and building on it directly
        /// stacks perfectly horizontal benches — the single strongest "open-pit mine"
        /// cue. Sampling coherent noise along arc length instead lets each course
        /// wander several metres, so the bands interleave.
        /// </summary>
        static float CourseUndulation(Chain chain, float distance)
        {
            float phase = chain.id * 13.37f + chain.course * 4.71f;
            float broad = Mathf.PerlinNoise(distance / 140f + phase, phase * 0.5f) - 0.5f;
            float fine = Mathf.PerlinNoise(distance / 42f + phase * 2f, phase) - 0.5f;
            return (broad * 2f + fine) * CourseHeight * UndulationFraction;
        }

        /// <summary>
        /// The terrace between two courses. These scans (coastal_cliff_04, rock_face_01)
        /// have mostly-upward surface normals — they are ledges, and used as ledges
        /// they give the ribbon a stepped profile instead of one flat curtain.
        /// </summary>
        static int PlaceTerrace(Chain chain, CliffForge.CliffPiece[] shelves, Band band,
                                int seed, TerrainForge.RockScatterData data)
        {
            int placed = 0;
            float distance = chain.Length * 0.12f;
            int step = 0;
            while (distance < chain.Length)
            {
                int hash = Hash(chain.id * 104729 + step, chain.course + 41, seed);
                CliffForge.CliffPiece piece = shelves[Mathf.Abs(hash / 5) % shelves.Length];
                float scale = Mathf.Clamp(22f / Mathf.Max(0.01f, piece.Width), ScaleMin, ScaleMax);

                // Broken ledges, not a continuous cornice running the whole contour.
                if (Hash01(hash, 79) < TerraceDensity)
                {
                    Sample(chain, distance, out Vector2 point, out Vector2 outward);
                    // Sit on the lip of this course, pulled back so it reads as a shelf,
                    // and follow the course's own undulation rather than cutting across it.
                    Emit(data, piece, point - outward * (piece.Depth * scale * 0.25f), outward,
                         chain, scale, hash,
                         elevation: chain.elevation + CourseUndulation(chain, distance) +
                                    CourseHeight * Mathf.Lerp(0.78f, 0.96f, Hash01(hash, 83)),
                         sinkFraction: 0.45f, allowMirror: true);
                    placed++;
                }
                distance += Mathf.Max(10f, piece.Width * scale * 1.35f);
                step++;
                if (step > 2000) break;
            }
            return placed;
        }

        /// <summary>Broken lip along the top so the ribbon does not end on a straight line.</summary>
        static int PlaceBrow(Chain chain, CliffForge.CliffPiece[] shelves, Band band,
                             int seed, TerrainForge.RockScatterData data)
        {
            int placed = 0;
            float distance = chain.Length * 0.05f;
            int step = 0;
            while (distance < chain.Length)
            {
                int hash = Hash(chain.id * 15485863 + step, chain.course + 97, seed);
                if ((hash & 3) != 0) { distance += 14f; step++; continue; }
                CliffForge.CliffPiece piece = shelves[Mathf.Abs(hash / 7) % shelves.Length];
                float scale = Mathf.Clamp(14f / Mathf.Max(0.01f, piece.Width), ScaleMin, ScaleMax);
                Sample(chain, distance, out Vector2 point, out Vector2 outward);
                Emit(data, piece, point - outward * 2f, outward, chain, scale, hash,
                     elevation: chain.elevation + CourseUndulation(chain, distance) +
                                CourseHeight * 0.98f,
                     sinkFraction: 0.55f, allowMirror: true);
                placed++;
                distance += Mathf.Max(8f, piece.Width * scale * 1.1f);
                step++;
                if (step > 2000) break;
            }
            return placed;
        }

        /// <summary>
        /// The scree line at the foot of the ribbon. Half-buried boulders across the
        /// mesh/terrain contact are what actually hide the seam — without them the
        /// ribbon reads as a wall standing on a lawn.
        /// </summary>
        static int PlaceTalus(Chain chain, CliffForge.CliffPiece[] talus, Band band,
                              int seed, TerrainForge.RockScatterData data, bool dense)
        {
            int placed = 0;
            float distance = 0f;
            int step = 0;
            while (distance < chain.Length)
            {
                int hash = Hash(chain.id * 32452843 + step, 613, seed);
                CliffForge.CliffPiece piece = talus[Mathf.Abs(hash / 11) % talus.Length];
                float scale = Mathf.Lerp(1.4f, 4.2f, Hash01(hash, 5));

                Sample(chain, distance, out Vector2 point, out Vector2 outward);
                // Spill outward and downhill from the wall foot, with a jittered apron.
                // A ledge is only a few metres deep, so scree on one cannot spill as
                // far as scree at the foot of the whole band.
                // A proper scree fan reaches well out from the wall foot and thins with
                // distance, so bias the draw toward the wall.
                float spillT = Hash01(hash, 7);
                float spill = dense ? Mathf.Lerp(1f, 26f, spillT * spillT)
                                    : Mathf.Lerp(0.5f, 4f, spillT);
                float along = Mathf.Lerp(-3f, 3f, Hash01(hash, 13));
                var side = new Vector2(-outward.y, outward.x);
                Vector2 p = point + outward * spill + side * along;

                var entry = NewEntry(piece, p, chain, scale, hash);
                // Boulders are closed meshes, so any yaw reads correctly.
                entry.rotY = Hash01(hash, 17) * 360f;
                entry.tiltX = Mathf.Lerp(-14f, 14f, Hash01(hash, 19));
                entry.tiltZ = Mathf.Lerp(-14f, 14f, Hash01(hash, 29));
                // Scree is the one thing here that belongs ON the ground rather than on
                // the contour. Deriving its height from the contour buried the whole
                // apron: the band's lowest contour sits a few metres above the valley
                // floor, so every boulder ended up under the terrain and the wall met
                // the grass along a bare hard line. SceneForge seats these from the
                // live terrain height instead; `sink` is how deep to bury them.
                entry.y = chain.elevation + CourseUndulation(chain, distance);
                entry.sink = piece.Height * scale * Mathf.Lerp(0.35f, 0.58f, Hash01(hash, 37));
                entry.role = RoleTalus;
                data.entries.Add(entry);
                placed++;

                distance += dense ? Mathf.Lerp(3.5f, 7f, Hash01(hash, 41))
                                  : Mathf.Lerp(12f, 26f, Hash01(hash, 41));
                step++;
                if (step > 6000) break;
            }
            return placed;
        }

        static void Sample(Chain chain, float distance, out Vector2 point, out Vector2 outward)
        {
            float t = Mathf.Clamp01(distance / Mathf.Max(0.001f, chain.Length));
            float f = t * (chain.points.Count - 1);
            int i = Mathf.Clamp(Mathf.FloorToInt(f), 0, chain.points.Count - 2);
            float frac = f - i;
            point = Vector2.Lerp(chain.points[i], chain.points[i + 1], frac);
            outward = Vector2.Lerp(chain.outward[i], chain.outward[i + 1], frac).normalized;
        }

        /// <summary>
        /// Emits one upright, outward-facing placement. This is the whole correction
        /// over the old solver: prefab +Z carries the scanned face out of the hill,
        /// prefab +Y stays world up, and the piece is pushed back so its open shell
        /// back is buried.
        /// </summary>
        static void Emit(TerrainForge.RockScatterData data, CliffForge.CliffPiece piece,
                         Vector2 point, Vector2 outward, Chain chain, float scale, int hash,
                         float elevation, float sinkFraction, bool allowMirror,
                         bool pitched = false)
        {
            Vector2 embedded =
                point - outward * (piece.DepthWhen(pitched) * scale * EmbedDepthFraction);
            var entry = NewEntry(piece, embedded, chain, scale, hash);
            entry.rotY = Mathf.Atan2(outward.x, outward.y) * Mathf.Rad2Deg +
                         Mathf.Lerp(-YawJitterDegrees, YawJitterDegrees, Hash01(hash, 103));
            entry.tiltX = Mathf.Lerp(-6f, 6f, Hash01(hash, 43));
            entry.tiltZ = Mathf.Lerp(-6f, 6f, Hash01(hash, 47));
            entry.pitched = pitched ? 1 : 0;
            if (allowMirror && (hash & 1) == 0)
            {
                entry.scaleX = -entry.scaleX;
                entry.mirrored = 1;
            }
            // Seat the measured base of the prefab below the contour.
            float seat = elevation - piece.HeightWhen(pitched) * scale * sinkFraction;
            entry.y = seat - piece.BaseOffsetWhen(pitched) * scale;
            // A pitched shelf is doing wall duty, so it counts and shadows as a wall.
            entry.role = !pitched && piece.role == CliffForge.CliffRole.Shelf
                ? RoleShelf : RoleWall;
            data.entries.Add(entry);
        }

        static TerrainForge.RockScatterEntry NewEntry(CliffForge.CliffPiece piece, Vector2 p,
                                                      Chain chain, float scale, int hash)
        {
            // Near-uniform only. Beyond about 1.3:1 the scan's texel density visibly
            // smears, which is what made the previous 9x/2.8x entries read as mush.
            float sx = scale * Mathf.Lerp(1f - Anisotropy, 1f + Anisotropy, Hash01(hash, 53));
            float sy = scale * Mathf.Lerp(1f - Anisotropy, 1f + Anisotropy, Hash01(hash, 59));
            float sz = scale * Mathf.Lerp(1f - Anisotropy, 1f + Anisotropy, Hash01(hash, 61));
            return new TerrainForge.RockScatterEntry
            {
                palette = WeatheringAt(p, hash),
                x = p.x,
                z = p.y,
                scale = 1f,
                scaleX = sx,
                scaleY = sy,
                scaleZ = sz,
                uniformScale = scale,
                kind = KindRibbon,
                variant = piece.variant,
                regionId = chain.id,
                chainId = chain.id,
                courseIndex = chain.course,
                coverageRadius = piece.Width * scale * 0.5f,
                rockWeight = 1f,
            };
        }

        /// <summary>
        /// Picks a weathering variant for a placement. Driven by coherent noise rather
        /// than per-piece randomness: rock gets wet, bleached or lichened in patches
        /// tens of metres across, so scattering the four variants independently would
        /// read as confetti and, at distance, average back out to the flat single
        /// colour it is meant to break up. A minority of pieces defect from their
        /// patch so the boundaries are not clean lines.
        /// </summary>
        static int WeatheringAt(Vector2 p, int hash)
        {
            int count = Mathf.Max(1, CliffForge.WeatheringCount);
            // Rare, or the outliers read as scattered odd-coloured slabs.
            if (Hash01(hash, 107) < 0.07f) return Mathf.Abs(hash / 17) % count;
            // Wavelength must be several pieces wide. At 85 m it was about ONE piece
            // wide, so adjacent pieces flipped variant and every tonal change landed
            // exactly on a scan's crop boundary — drawing the rectangle instead of
            // hiding it. A zone now spans a stretch of wall.
            float n = Mathf.PerlinNoise(p.x / 240f + 13.7f, p.y / 240f + 4.2f);
            float band = Mathf.Clamp01(n) * count;
            return Mathf.Min(count - 1, Mathf.FloorToInt(band));
        }

        internal const int KindRibbon = 3;
        internal const int RoleWall = 0;
        internal const int RoleShelf = 1;
        internal const int RoleTalus = 2;

        // ------------------------------------------------------------ terrain conform

        /// <summary>Terrain never rises closer than this to the visible rock surface.</summary>
        const float CarveMargin = 0.4f;
        /// <summary>Most the carve may recess the terrain at any one sample.</summary>
        const float MaxCarveDepth = 5f;
        /// <summary>
        /// Radius of the ring used to sample rock height, in metres. Wide enough to
        /// straddle a silhouette at the 2 m heightmap spacing.
        /// </summary>
        const float EdgeProbeRadius = 2.6f;
        /// <summary>
        /// How far in from the ribbon's outer boundary the carve reaches full strength,
        /// in heightmap samples (2 m each).
        ///
        /// The feather belongs at the boundary of the whole ribbon, not at each piece.
        /// Feathering per piece leaves terrain standing between neighbours, and since
        /// these scans are cropped rectangles the rock-meets-terrain line then traces
        /// that crop — which is exactly the slab silhouette it was meant to hide.
        /// Carving the interior flat-out means the visible surface between pieces is
        /// other rock, and the only rock/terrain boundary left is the ribbon's own
        /// perimeter, where this taper blends it into the hill.
        /// </summary>
        const int BoundaryFeatherSamples = 5;
        /// <summary>Extra footprint sampled around each piece, in heightmap samples.</summary>
        const int CarveFeather = 3;
        /// <summary>Rock splat forced under the ribbon, feathered out over this radius.</summary>
        const float SplatFeatherMetres = 12f;

        /// <summary>
        /// Lowers the heightmap to just below the placed rock wherever the terrain
        /// would otherwise poke through it, then paints the ground under the ribbon
        /// as stone.
        ///
        /// This is what makes the ribbon a replacement rather than a decoration. It is
        /// a *min* carve: where the rock stands proud of the hill the terrain is left
        /// alone, and only ground that would erupt through a scan is pushed back. That
        /// keeps the TerrainCollider — which still carries all collision, the pieces
        /// are visual-only — hugging the visible surface closely, and it makes the pass
        /// idempotent: re-running it over already-carved terrain changes nothing.
        /// </summary>
        internal static void ConformTerrain(Terrain terrain,
                                            TerrainForge.RockScatterData data,
                                            Transform ribbonRoot)
        {
            if (terrain == null || ribbonRoot == null) return;
            bool any = false;
            foreach (TerrainForge.RockScatterEntry entry in data.entries)
                if (entry.kind == KindRibbon) { any = true; break; }
            if (!any) return;

            TerrainData td = terrain.terrainData;
            Vector3 origin = terrain.transform.position;
            Vector3 size = td.size;
            int res = td.heightmapResolution;
            float sampleSpacing = size.x / (res - 1);

            // Temporary colliders so the carve can ask the actual meshes where their
            // surface is. LOD2 is within a few centimetres of LOD0 at this scale and
            // builds its collision mesh far faster.
            var temporary = new List<MeshCollider>();
            var footprint = new Bounds();
            bool haveFootprint = false;
            foreach (MeshFilter filter in ribbonRoot.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                if (!filter.name.ToUpperInvariant().Contains("LOD2")) continue;
                MeshCollider collider = filter.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = filter.sharedMesh;
                temporary.Add(collider);
                if (!haveFootprint) { footprint = collider.bounds; haveFootprint = true; }
                else footprint.Encapsulate(collider.bounds);
            }
            if (!haveFootprint)
            {
                Debug.LogWarning("[CliffRibbonForge] No LOD2 meshes to conform against.");
                return;
            }
            Physics.SyncTransforms();

            int x0 = Mathf.Max(0, Mathf.FloorToInt((footprint.min.x - origin.x) / sampleSpacing) - CarveFeather);
            int x1 = Mathf.Min(res - 1, Mathf.CeilToInt((footprint.max.x - origin.x) / sampleSpacing) + CarveFeather);
            int z0 = Mathf.Max(0, Mathf.FloorToInt((footprint.min.z - origin.z) / sampleSpacing) - CarveFeather);
            int z1 = Mathf.Min(res - 1, Mathf.CeilToInt((footprint.max.z - origin.z) / sampleSpacing) + CarveFeather);
            int width = x1 - x0 + 1, depth = z1 - z0 + 1;
            if (width <= 2 || depth <= 2) { CleanUp(temporary); return; }

            float[,] heights = td.GetHeights(x0, z0, width, depth);
            float rayTop = footprint.max.y + 20f;
            float rayLength = footprint.size.y + 60f;
            // Ribbon pieces are put on the Terrain layer alongside the TerrainCollider
            // itself, so the mask cannot separate them; the hit loop discards
            // TerrainCollider hits explicitly instead.
            int layerMask = 1 << GameLayers.Terrain;

            // A centre ray plus a ring wide enough to straddle a silhouette edge. Two
            // jobs: the lowest hit gives a conservative carve depth (the heightmap is
            // coarser than the rock detail), and the *fraction* of rays that hit tells
            // us whether this sample sits in the middle of a piece or out at its
            // cropped boundary. See EdgeFeatherCoverage.
            Vector2[] jitter =
            {
                Vector2.zero,
                new Vector2(-EdgeProbeRadius, 0f), new Vector2(EdgeProbeRadius, 0f),
                new Vector2(0f, -EdgeProbeRadius), new Vector2(0f, EdgeProbeRadius),
                new Vector2(-0.7f * EdgeProbeRadius, -0.7f * EdgeProbeRadius),
                new Vector2(0.7f * EdgeProbeRadius, -0.7f * EdgeProbeRadius),
                new Vector2(-0.7f * EdgeProbeRadius, 0.7f * EdgeProbeRadius),
                new Vector2(0.7f * EdgeProbeRadius, 0.7f * EdgeProbeRadius),
            };

            var carved = new float[depth, width];
            var hits = new RaycastHit[32];
            var rockTop = new float[depth, width];
            var hasRock = new bool[depth, width];

            // Pass 1: where is there rock above this sample, and how low does it reach?
            for (int z = 0; z < depth; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    carved[z, x] = heights[z, x];
                    float worldX = origin.x + (x0 + x) * sampleSpacing;
                    float worldZ = origin.z + (z0 + z) * sampleSpacing;
                    // Per ray take the HIGHEST rock surface — the first stone you would
                    // meet coming down. Across the jittered rays take the LOWEST of
                    // those, so a sample never sits above rock anywhere nearby.
                    float lowestTop = float.MaxValue;
                    for (int j = 0; j < jitter.Length; j++)
                    {
                        var ray = new Ray(
                            new Vector3(worldX + jitter[j].x, rayTop, worldZ + jitter[j].y),
                            Vector3.down);
                        // RaycastAll, not Raycast: where the terrain currently erupts
                        // through a piece it is the nearer hit, and that is precisely
                        // the sample that needs carving.
                        int count = Physics.RaycastNonAlloc(ray, hits, rayLength, layerMask,
                                                            QueryTriggerInteraction.Ignore);
                        float top = float.MinValue;
                        for (int h = 0; h < count; h++)
                        {
                            if (hits[h].collider is TerrainCollider) continue;
                            if (hits[h].point.y > top) top = hits[h].point.y;
                        }
                        if (top == float.MinValue) continue;
                        if (top < lowestTop) lowestTop = top;
                    }
                    if (lowestTop == float.MaxValue) continue;
                    hasRock[z, x] = true;
                    rockTop[z, x] = lowestTop;
                }
            }

            // Pass 2: distance (in samples) from the ribbon's outer boundary, by
            // repeated erosion. Cheap, and all we need is a few samples of falloff.
            int[,] inset = BoundaryDistance(hasRock, width, depth, BoundaryFeatherSamples);

            // Pass 3: carve, at full strength inside and tapering at the perimeter.
            int carvedSamples = 0;
            float deepest = 0f;
            for (int z = 0; z < depth; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (!hasRock[z, x]) continue;
                    float target = Mathf.Clamp01((rockTop[z, x] - CarveMargin - origin.y) / size.y);
                    float current = heights[z, x];
                    // Cap the recession. Where a piece is buried deep inside the hill
                    // the terrain above it is metres of solid hillside, not poke-through
                    // — carving down to that surface excavates the whole face into a
                    // crater (measured 53 m before this cap). Only shave the terrain
                    // that is genuinely erupting through visible rock.
                    if ((current - target) * size.y > MaxCarveDepth) continue;

                    float weight = Mathf.Clamp01(inset[z, x] / (float)BoundaryFeatherSamples);
                    weight = weight * weight * (3f - 2f * weight);
                    if (weight <= 0.001f) continue;

                    carved[z, x] = Mathf.Lerp(current, Mathf.Min(current, target), weight);
                    if (carved[z, x] < current - 1e-6f)
                    {
                        carvedSamples++;
                        deepest = Mathf.Max(deepest, (current - carved[z, x]) * size.y);
                    }
                }
            }
            CleanUp(temporary);
            if (carvedSamples == 0)
            {
                Debug.Log("[CliffRibbonForge] Ribbon already stands proud; no carve needed.");
            }
            else
            {
                // One smoothing pass: a per-sample min against rock detail leaves 2 m
                // stair steps that read as terracing through the gaps between pieces.
                var smoothed = (float[,])carved.Clone();
                for (int z = 1; z < depth - 1; z++)
                    for (int x = 1; x < width - 1; x++)
                        smoothed[z, x] = (carved[z, x] * 4f +
                                          carved[z - 1, x] + carved[z + 1, x] +
                                          carved[z, x - 1] + carved[z, x + 1]) / 8f;
                // Smoothing may lift a sample back into the rock; re-apply the min.
                for (int z = 0; z < depth; z++)
                    for (int x = 0; x < width; x++)
                        heights[z, x] = Mathf.Min(heights[z, x],
                                                  Mathf.Min(smoothed[z, x], carved[z, x]));
                td.SetHeights(x0, z0, heights);
                Debug.Log(string.Format(
                    "[CliffRibbonForge] Conformed terrain under the ribbon: {0} samples " +
                    "recessed, deepest {1:F1} m.", carvedSamples, deepest));
            }

            PaintRibbonSplat(td, origin, size, footprint, ribbonRoot);
            UnityEditor.EditorUtility.SetDirty(td);
        }

        /// <summary>
        /// For each covered sample, how many erosion steps it survives — an integer
        /// approximation of distance to the mask's boundary, capped at
        /// <paramref name="maxSteps"/>. Uncovered samples are 0.
        /// </summary>
        static int[,] BoundaryDistance(bool[,] mask, int width, int depth, int maxSteps)
        {
            var distance = new int[depth, width];
            var current = (bool[,])mask.Clone();
            var next = new bool[depth, width];
            for (int step = 0; step < maxSteps; step++)
            {
                for (int z = 0; z < depth; z++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        if (!current[z, x]) { next[z, x] = false; continue; }
                        // Treat the sampled window's border as outside, so the taper
                        // also applies where the ribbon runs past the carve region.
                        bool interior = x > 0 && z > 0 && x < width - 1 && z < depth - 1 &&
                                        current[z, x - 1] && current[z, x + 1] &&
                                        current[z - 1, x] && current[z + 1, x];
                        next[z, x] = interior;
                        if (interior) distance[z, x] = step + 1;
                    }
                }
                bool[,] swap = current; current = next; next = swap;
            }
            return distance;
        }

        static void CleanUp(List<MeshCollider> temporary)
        {
            foreach (MeshCollider collider in temporary)
                if (collider != null) Object.DestroyImmediate(collider);
            Physics.SyncTransforms();
        }

        /// <summary>
        /// Drives the rock splat channel up under the ribbon so the ground meeting the
        /// stone is stone. Without this the carve exposes grass right where the mesh
        /// silhouette meets the terrain, which is the seam the ribbon exists to hide.
        /// </summary>
        static void PaintRibbonSplat(TerrainData td, Vector3 origin, Vector3 size,
                                     Bounds footprint, Transform ribbonRoot)
        {
            int layers = td.alphamapLayers;
            if (layers < 3) return;
            const int RockChannel = 2;

            int res = td.alphamapResolution;
            float spacing = size.x / res;
            int pad = Mathf.CeilToInt(SplatFeatherMetres / spacing) + 1;
            int x0 = Mathf.Max(0, Mathf.FloorToInt((footprint.min.x - origin.x) / spacing) - pad);
            int x1 = Mathf.Min(res - 1, Mathf.CeilToInt((footprint.max.x - origin.x) / spacing) + pad);
            int z0 = Mathf.Max(0, Mathf.FloorToInt((footprint.min.z - origin.z) / spacing) - pad);
            int z1 = Mathf.Min(res - 1, Mathf.CeilToInt((footprint.max.z - origin.z) / spacing) + pad);
            int width = x1 - x0 + 1, depth = z1 - z0 + 1;
            if (width <= 1 || depth <= 1) return;

            // Flatten the ribbon to a 2D footprint once; per-texel distance to every
            // piece would be O(texels * pieces).
            var pieces = new List<Bounds>();
            foreach (Renderer renderer in ribbonRoot.GetComponentsInChildren<Renderer>(true))
                pieces.Add(renderer.bounds);
            if (pieces.Count == 0) return;

            float[,,] alpha = td.GetAlphamaps(x0, z0, width, depth);
            for (int z = 0; z < depth; z++)
            {
                float worldZ = origin.z + (z0 + z) * spacing;
                for (int x = 0; x < width; x++)
                {
                    float worldX = origin.x + (x0 + x) * spacing;
                    float nearest = float.MaxValue;
                    foreach (Bounds b in pieces)
                    {
                        float dx = Mathf.Max(0f, Mathf.Max(b.min.x - worldX, worldX - b.max.x));
                        float dz = Mathf.Max(0f, Mathf.Max(b.min.z - worldZ, worldZ - b.max.z));
                        float d = Mathf.Sqrt(dx * dx + dz * dz);
                        if (d < nearest) nearest = d;
                        if (nearest <= 0f) break;
                    }
                    float strength = 1f - Mathf.Clamp01(nearest / SplatFeatherMetres);
                    if (strength <= 0.001f) continue;
                    // Smoothstep so the stone does not end on a visible ring.
                    strength = strength * strength * (3f - 2f * strength);

                    float rock = alpha[z, x, RockChannel];
                    float target = Mathf.Max(rock, strength);
                    float remainder = 1f - target;
                    float others = 0f;
                    for (int l = 0; l < layers; l++)
                        if (l != RockChannel) others += alpha[z, x, l];
                    for (int l = 0; l < layers; l++)
                        alpha[z, x, l] = l == RockChannel
                            ? target
                            : (others > 1e-5f ? alpha[z, x, l] / others * remainder : 0f);
                }
            }
            td.SetAlphamaps(x0, z0, alpha);
        }

        static int Hash(int a, int b, int salt)
        {
            unchecked
            {
                uint h = (uint)(a * 374761393 + b * 668265263 + salt * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                return (int)(h ^ (h >> 16));
            }
        }

        /// <summary>
        /// Decorrelated 0..1 draw. Note this re-mixes rather than offsetting: the
        /// obvious `((hash + n) &amp; 0x7fffffff) / int.MaxValue` shifts the result by
        /// n/2^31, so every "independent" draw off one hash comes back the same value
        /// to seven decimal places — silhouette, overlap, tilt and per-axis scale all
        /// move together and the variation disappears.
        /// </summary>
        static float Hash01(int hash, int channel)
        {
            unchecked
            {
                uint h = (uint)hash ^ (uint)(channel * -1640531527);
                h ^= h >> 16; h *= 0x7feb352du;
                h ^= h >> 15; h *= 0x846ca68bu;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }
    }
}
