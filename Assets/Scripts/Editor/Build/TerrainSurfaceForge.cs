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
    /// The finished heightmap has a point every metre. Texture forms below roughly two
    /// metres remain the normal map's job; everything this pass raises is real terrain
    /// and therefore part of the collider.
    /// </summary>
    internal static class TerrainSurfaceForge
    {
        // The successful cliff treatment is intentionally frozen. Its world projection
        // ignores TerrainLayer offsets, exactly like the triplanar shader, and it keeps
        // the old 2 m mip choice even though the finished heightmap now has 1 m posts.
        static readonly float[] CliffScaleRatios = { 1.0f, 0.42f, 1.9f };
        static readonly float[] CliffScaleWeights = { 0.50f, 0.30f, 0.20f };
        const float CliffReferenceSpacing = 2f;

        // Ordinary-ground relief is Lipschitz-limited. 0.60 m/m (~31°) lets a 2 m
        // boulder shoulder out of the ground within a 3-4 m run — steep enough to read
        // as a real rock at player level — while still making a 34 m path spike
        // structurally impossible and keeping every bump a ski ramp, never a wall.
        // 0.95 m/m is 43.5 deg. The number is chosen against the shader, not by eye:
        // triplanar rock now fades in from 0.12 (~28 deg), so ground shoulders at this
        // slope sit well inside the band and get world-projected rock instead of the
        // stretched planar sample. The proof ran 1.2 (50 deg) and every fold came out the
        // same knife edge; backing off keeps the facets while leaving them skiable ramps.
        const float MaxGroundGradientMetresPerMetre = 0.95f;

        /// <summary>
        /// Amplitude of the cliff scan's forms when they shape ordinary ground. Well under
        /// the proof's 6 m — that was a diagnostic, and at 6 m the map stopped being
        /// skiable. This buys outcrop-scale rock while the base and worn layers keep
        /// supplying the metre-scale variation on top.
        /// </summary>
        const float CliffShapeLiftMetres = 6.0f;

        // Hard ceiling on base+worn lift combined, metres. The per-layer maxSurfaceLift
        // values already bound each source; this only stops the two from stacking past
        // what the exclusion feathers and gradient limiter were tuned for.
        // These caps have to clear CliffShapeLiftMetres or the cap silently becomes the
        // amplitude — a 6 m shape clipped at 4 m is a 4 m shape with its tops sheared
        // flat, which reads as mesas and would look like the dial did nothing.
        const float MaxCombinedGroundLiftMetres = 6.5f;
        const float MaxCombinedGroundCutMetres = 2.8f;

        // ---- Rock proof (TARSIEGE_ROCK_PROOF). Amplitude and slope are picked from the
        // shader, not from taste: TarsiegeSteepMask fades triplanar rock in over
        // 1-normalY = 0.25..0.55, i.e. 41 deg to 63 deg. Ordinary ground tops out at
        // atan(0.72) = 36 deg and therefore never qualifies, which is why it shades like
        // a field however tall its bumps get. 1.2 m/m is atan -> 50 deg: inside the band.
        const float ProofLiftMetres = 6f;
        const float ProofGradientMetresPerMetre = 1.2f;

        // Ground octaves. The cliff treatment reads as rock and the ground did not, and
        // the reason was structural rather than a matter of tuning: cliffs sum THREE
        // scales of the same depth map while ground sampled exactly one mip. One octave
        // can only produce one feature size, which is precisely the "uniform rolling
        // swells" look — every bump the same width, no small stones riding the big
        // forms. These ratios mirror CliffScaleRatios (deliberately non-harmonic so the
        // octaves cannot phase-lock into a visible grid) at ground proportions.
        static readonly float[] GroundScaleRatios = { 1.0f, 0.43f, 2.1f };
        static readonly float[] GroundScaleWeights = { 0.50f, 0.30f, 0.20f };

        /// <summary>
        /// Where the blended source height stops cutting and starts raising. The pass
        /// used to be raise-only, which meant every feature bulged UP from the macro
        /// surface and nothing ever sat below it — so the ground had no hollows, and
        /// without hollows there is no self-shadowing and rock reads as upholstery.
        /// Cliffs have always been signed (their `- 0.5f` centring); this is the same
        /// idea with the zero point biased so the ground still gains volume overall.
        /// </summary>
        const float GroundReliefCenter = 0.45f;

        /// <summary>
        /// How deep the signed component may cut, as a fraction of a layer's lift. Cuts
        /// are bounded well below raises: a dip is free speed to a skier, but a deep one
        /// next to a structure is a trap, and the exclusions only protect the structure
        /// itself.
        /// </summary>
        const float GroundCutFraction = 0.45f;

        // Keep the complete displacement shape. The former fine-minus-coarse pass then
        // discarded everything below the 75th positive-residual percentile. In practice
        // that left 86-87% of the visible ground on one macro plane and mapped the few
        // surviving crests toward the same cap: exactly the uniformly extruded-rock look
        // this pass exists to avoid. A robust 10th-99th remap removes only the source's
        // arbitrary baseline and outliers while preserving the ordering of every height
        // between them. The mild exponent keeps low ground quiet without quantising it.
        const float GroundLowPercentile = 0.10f;
        const float GroundHighPercentile = 0.99f;
        const float GroundReliefExponent = 1.25f;

        internal enum ReliefExclusionShape { Box, Ring }

        internal readonly struct ReliefExclusion
        {
            internal readonly ReliefExclusionShape shape;
            internal readonly Vector2 center;
            internal readonly Vector2 right;
            internal readonly Vector2 halfExtents;
            internal readonly float innerRadius;
            internal readonly float outerRadius;
            internal readonly float feather;

            ReliefExclusion(ReliefExclusionShape shape, Vector2 center, Vector2 right,
                            Vector2 halfExtents, float innerRadius, float outerRadius,
                            float feather)
            {
                this.shape = shape;
                this.center = center;
                this.right = right.sqrMagnitude > 0f ? right.normalized : Vector2.right;
                this.halfExtents = halfExtents;
                this.innerRadius = innerRadius;
                this.outerRadius = outerRadius;
                this.feather = Mathf.Max(0.001f, feather);
            }

            internal static ReliefExclusion Box(Vector2 center, Vector2 right,
                                                 Vector2 halfExtents, float feather) =>
                new ReliefExclusion(ReliefExclusionShape.Box, center, right,
                    halfExtents, 0f, 0f, feather);

            internal static ReliefExclusion Ring(Vector2 center, float innerRadius,
                                                  float outerRadius, float feather) =>
                new ReliefExclusion(ReliefExclusionShape.Ring, center, Vector2.right,
                    Vector2.zero, innerRadius, outerRadius, feather);

            /// <summary>0 on protected structure ground, 1 after the short feather.</summary>
            internal float Weight(Vector2 world)
            {
                float distance;
                if (shape == ReliefExclusionShape.Ring)
                {
                    float radius = Vector2.Distance(world, center);
                    distance = radius < innerRadius ? innerRadius - radius
                             : radius > outerRadius ? radius - outerRadius : 0f;
                }
                else
                {
                    Vector2 d = world - center;
                    Vector2 forward = new Vector2(-right.y, right.x);
                    float dx = Mathf.Max(0f, Mathf.Abs(Vector2.Dot(d, right)) - halfExtents.x);
                    float dz = Mathf.Max(0f, Mathf.Abs(Vector2.Dot(d, forward)) - halfExtents.y);
                    distance = Mathf.Sqrt(dx * dx + dz * dz);
                }
                float t = Mathf.Clamp01(distance / feather);
                return t * t * (3f - 2f * t);
            }
        }

        // ---- Splat bias (grass into crevices).
        /// <summary>How far cavity may shift a layer's weight, 0-1.</summary>
        const float SplatBiasStrength = 0.35f;
        /// <summary>Layer indices that collect in hollows, and those that hold ridges.</summary>
        static readonly int[] HollowLayers = { 0, 1 };  // forest floor, grass macro
        static readonly int[] RidgeLayers = { 2, 3 };   // rock, mud-scree

        // ---- Occlusion bake. This is the terrain's "contact shadow": crevices and the
        // feet of raised rock go dark REGARDLESS of sun direction, so raised rock reads as
        // raised even at high noon when the sun casts almost no cast-shadow. Sharpened for
        // exactly that on 2026-08-03 (was 1024 / 35 m / 0.3): a raised rock at midday was
        // invisible because nothing shadowed its base.
        // 1024 (4 m/texel), NOT 2048: the horizon bake is O(res² × dirs × steps), and
        // 2048×16 (~540 M height samples) was SIGKILLed mid-bake. The rock clusters are
        // 10 m+, so 4 m/texel still resolves their contact ring; the darkening READ comes
        // from strength and reach below, not from texel count.
        const int AoResolution = 1024;
        const int ContactAoResolution = 2048;
        const int AoDirections = 8;
        const int AoSteps = 12;

        /// <summary>
        /// How far to look for occluders. SHORT on purpose — this catches the foot of a
        /// raised rock and the lip of a gully, not broad terrain (the sun handles that at
        /// its own scale, and 90 m once muddied whole cliff bowls). Pulled in from 35 m to
        /// concentrate the darkening right at the rock base, where contact shadow reads.
        /// </summary>
        const float AoReachMetres = 26f;

        /// <summary>
        /// 0 = no darkening, 1 = full horizon occlusion. 0.75 was far too much (muddy);
        /// 0.3 was too weak to seat rock at high sun. 0.5 darkens the rock foot enough to
        /// read as contact without crushing the open ground.
        /// </summary>
        const float AoStrength = 0.5f;
        internal const string AoPath = "Assets/Settings/TarsiegeTerrainAO.png";

        /// <summary>
        /// The algorithm half of TerrainForge.CurrentMicroreliefPolicyDescriptor. Keep
        /// this machine-readable: changing one of these constants changes the approved
        /// fingerprint and blocks both terrain forge and player build until the user
        /// explicitly approves the new policy in the Editor.
        /// </summary>
        internal static string CurrentPolicyDescriptor() => string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "surface=cliff-shaped-ground-v3;cliffShapeLift:" +
                CliffShapeLiftMetres.ToString(
                    "R", System.Globalization.CultureInfo.InvariantCulture) + ";" +
            "low:{0:R};high:{1:R};exponent:{2:R};" +
            "groundMipBias:-1;raiseOnly:false;splat:bilinear;gradient:{3:R};" +
            "groundScales:" + string.Join(",", System.Array.ConvertAll(
                GroundScaleRatios, r => r.ToString(
                    "R", System.Globalization.CultureInfo.InvariantCulture))) + ";" +
            "groundWeights:" + string.Join(",", System.Array.ConvertAll(
                GroundScaleWeights, w => w.ToString(
                    "R", System.Globalization.CultureInfo.InvariantCulture))) + ";" +
            "groundCenter:" + GroundReliefCenter.ToString(
                "R", System.Globalization.CultureInfo.InvariantCulture) + ";" +
            "cutFraction:" + GroundCutFraction.ToString(
                "R", System.Globalization.CultureInfo.InvariantCulture) + ";" +
            "liftCap:" + MaxCombinedGroundLiftMetres.ToString(
                "R", System.Globalization.CultureInfo.InvariantCulture) + ";" +
            "cutCap:" + MaxCombinedGroundCutMetres.ToString(
                "R", System.Globalization.CultureInfo.InvariantCulture) + ";" +
            "cliff:centered-legacy-v1;cliffSpacing:{4:R};cliffScales:{5:R},{6:R},{7:R};" +
            "cliffWeights:{8:R},{9:R},{10:R};parallax:cliff-only-v1;" +
            "aoMacro:{11};aoContact:{12};aoReach:{13:R};aoStrength:{14:R};" +
            "localRadii:2,4,8;localDirections:8;localStrength:0.35",
            GroundLowPercentile, GroundHighPercentile, GroundReliefExponent,
            MaxGroundGradientMetresPerMetre, CliffReferenceSpacing,
            CliffScaleRatios[0], CliffScaleRatios[1], CliffScaleRatios[2],
            CliffScaleWeights[0], CliffScaleWeights[1], CliffScaleWeights[2],
            AoResolution, ContactAoResolution, AoReachMetres, AoStrength);

        /// <summary>
        /// Displaces the heightmap from every layer's depth map and returns the cavity
        /// field of the result (positive = concave). Writes the heights back to
        /// <paramref name="td"/>.
        /// </summary>
        internal static float[,] Run(TerrainData td, float terrainSize, float[,,] splat,
                                     TerrainForge.LayerDef[] layers,
                                     ReliefExclusion[] exclusions)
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
            var groundLevels = new int[layerCount][];
            var thresholdLow = new float[layerCount][];
            var thresholdHigh = new float[layerCount][];
            var cliffLevels = new int[layerCount][];
            for (int i = 0; i < layerCount; i++)
            {
                if (pyramids[i] == null) continue;
                if (layers[i].surfaceFamily == TerrainForge.SurfaceFamily.Cliff)
                {
                    cliffLevels[i] = new int[CliffScaleRatios.Length];
                    for (int s = 0; s < CliffScaleRatios.Length; s++)
                        cliffLevels[i][s] = PickMip(pyramids[i].Count, baseSizes[i],
                            layers[i].tile * CliffScaleRatios[s], CliffReferenceSpacing);
                    // Deliberately NO continue. The cliff scan now ALSO gets ground octaves,
                    // because it supplies the big rock forms for ordinary ground — that is
                    // the hybrid. The proof established that the cliff's shapes read as rock
                    // on ground that is not vertical, while its 112 m tile has no texel
                    // density underfoot. So the cliff drives SHAPE everywhere and the green
                    // layers keep their own fine tiling for COLOUR.
                }
                if (layers[i].surfaceFamily == TerrainForge.SurfaceFamily.MacroVisual)
                    continue;

                groundLevels[i] = new int[GroundScaleRatios.Length];
                thresholdLow[i] = new float[GroundScaleRatios.Length];
                thresholdHigh[i] = new float[GroundScaleRatios.Length];
                for (int s = 0; s < GroundScaleRatios.Length; s++)
                {
                    groundLevels[i][s] = PickGroundMip(pyramids[i].Count, baseSizes[i],
                        layers[i].tile * GroundScaleRatios[s], spacing);
                    GroundThresholds(pyramids[i][groundLevels[i][s]],
                                     out thresholdLow[i][s], out thresholdHigh[i][s]);
                }
            }

            int baseIndex = FindFamily(layers, TerrainForge.SurfaceFamily.BaseGround);
            int macroIndex = FindFamily(layers, TerrainForge.SurfaceFamily.MacroVisual);
            int cliffIndex = FindFamily(layers, TerrainForge.SurfaceFamily.Cliff);
            int wornIndex = FindFamily(layers, TerrainForge.SurfaceFamily.WornGround);

            var detailLift = new float[hres, hres];
            float biggestBase = 0f, biggestWorn = 0f;
            for (int z = 0; z < hres; z++)
            {
                float wz = z * spacing;
                for (int x = 0; x < hres; x++)
                {
                    float wx = x * spacing;
                    Vector2 world = new Vector2(wx, wz);
                    float protect = ExclusionWeight(world, exclusions);
                    if (protect <= 0.001f) continue;

                    float baseShare = baseIndex >= 0 ? SampleSplat(splat, baseIndex, wx / terrainSize, wz / terrainSize) : 0f;
                    if (macroIndex >= 0)
                        baseShare += SampleSplat(splat, macroIndex, wx / terrainSize, wz / terrainSize);
                    float wornShare = wornIndex >= 0 ? SampleSplat(splat, wornIndex, wx / terrainSize, wz / terrainSize) : 0f;

                    float baseLift = 0f;
                    if (baseIndex >= 0 && pyramids[baseIndex] != null && baseShare > 0.002f)
                    {
                        baseLift = baseShare * Signed(SampleGroundRelief(
                            pyramids[baseIndex], baseSizes[baseIndex], layers[baseIndex],
                            groundLevels[baseIndex],
                            thresholdLow[baseIndex], thresholdHigh[baseIndex], world),
                            layers[baseIndex].maxSurfaceLift);
                        biggestBase = Mathf.Max(biggestBase, Mathf.Abs(baseLift));
                    }

                    float wornLift = 0f;
                    if (wornIndex >= 0 && pyramids[wornIndex] != null && wornShare > 0.002f)
                    {
                        wornLift = wornShare * Signed(SampleGroundRelief(
                            pyramids[wornIndex], baseSizes[wornIndex], layers[wornIndex],
                            groundLevels[wornIndex],
                            thresholdLow[wornIndex], thresholdHigh[wornIndex], world),
                            layers[wornIndex].maxSurfaceLift);
                        biggestWorn = Mathf.Max(biggestWorn, Mathf.Abs(wornLift));
                    }
                    // The hybrid's load-bearing term: the cliff scan's forms, at ground
                    // amplitude, on ground that is painted green. Weighted by how much of
                    // this point is ordinary ground so it hands over to the real 62 m
                    // vertical-face push rather than adding to it on true cliffs.
                    float shapeLift = 0f;
                    if (cliffIndex >= 0 && pyramids[cliffIndex] != null &&
                        groundLevels[cliffIndex] != null)
                    {
                        float groundShare = Mathf.Clamp01(baseShare + wornShare);
                        if (groundShare > 0.002f)
                            shapeLift = groundShare * Signed(SampleGroundRelief(
                                pyramids[cliffIndex], baseSizes[cliffIndex], layers[cliffIndex],
                                groundLevels[cliffIndex],
                                thresholdLow[cliffIndex], thresholdHigh[cliffIndex], world),
                                CliffShapeLiftMetres);
                    }

                    float liftCap = TerrainForge.RockProof
                        ? ProofLiftMetres : MaxCombinedGroundLiftMetres;
                    float cutCap = TerrainForge.RockProof
                        ? ProofLiftMetres * GroundCutFraction : MaxCombinedGroundCutMetres;
                    detailLift[z, x] = Mathf.Clamp(
                        (baseLift + wornLift + shapeLift) * protect, -cutCap, liftCap);
                }
            }

            LimitDetailGradient(detailLift, (TerrainForge.RockProof
                ? ProofGradientMetresPerMetre
                : MaxGroundGradientMetresPerMetre) * spacing);

            float biggestCliff = 0f;
            for (int z = 0; z < hres; z++)
            {
                float wz = z * spacing;
                for (int x = 0; x < hres; x++)
                {
                    float wx = x * spacing;
                    float cliffPush = 0f;
                    if (!TerrainForge.RockProof &&
                        cliffIndex >= 0 && pyramids[cliffIndex] != null)
                    {
                        float share = SampleSplat(splat, cliffIndex, wx / terrainSize, wz / terrainSize);
                        if (share > 0.002f)
                        {
                            float sum = 0f;
                            for (int s = 0; s < CliffScaleRatios.Length; s++)
                            {
                                float scale = layers[cliffIndex].tile * CliffScaleRatios[s];
                                int level = cliffLevels[cliffIndex][s];
                                sum += CliffScaleWeights[s] * SampleBilinear(
                                    pyramids[cliffIndex][level], baseSizes[cliffIndex] >> level,
                                    wx / scale, wz / scale);
                            }
                            cliffPush = share * (sum - 0.5f) * 2f * layers[cliffIndex].maxSurfaceLift;
                            biggestCliff = Mathf.Max(biggestCliff, Mathf.Abs(cliffPush));
                        }
                    }
                    heights[z, x] = Mathf.Clamp01(
                        heights[z, x] + (detailLift[z, x] + cliffPush) / heightRange);
                }
            }

            td.SetHeights(0, 0, heights);
            EditorUtility.SetDirty(td);

            float[,] cavity = Cavity(heights, hres, heightRange, spacing, aRes);
            Debug.Log(string.Format(
                "[TerrainSurface] {0}/{1} depth maps. Ground <= {2:F2} m, worn <= {3:F2} m, cliff <= {4:F1} m.",
                loaded, layerCount, biggestBase, biggestWorn, biggestCliff));
            return cavity;
        }

        static int FindFamily(TerrainForge.LayerDef[] layers, TerrainForge.SurfaceFamily family)
        {
            for (int i = 0; i < layers.Length; i++)
                if (layers[i].surfaceFamily == family) return i;
            return -1;
        }

        internal static Vector2 LayerUv(Vector2 world, TerrainForge.LayerDef layer) =>
            LayerUvScaled(world, layer, layer.tile);

        /// <summary>Layer UV at an arbitrary tile size — one octave's projection.</summary>
        internal static Vector2 LayerUvScaled(Vector2 world, TerrainForge.LayerDef layer,
                                              float scale) =>
            new Vector2((world.x + layer.offset.x) / scale,
                        (world.y + layer.offset.y) / scale);

        /// <summary>
        /// Signed, multi-octave ground displacement in -1..1. Each octave is normalised
        /// against its OWN mip's percentiles before blending — a coarse mip has been box
        /// filtered toward its mean, so sharing one octave's thresholds would flatten the
        /// others to a whisper and undo the point of summing them.
        /// </summary>
        static float SampleGroundRelief(List<float[]> pyramid, int baseSize,
                                        TerrainForge.LayerDef layer, int[] levels,
                                        float[] low, float[] high, Vector2 world)
        {
            float blended = 0f;
            for (int s = 0; s < GroundScaleRatios.Length; s++)
            {
                int level = levels[s];
                Vector2 uv = LayerUvScaled(world, layer, layer.tile * GroundScaleRatios[s]);
                float sample = SampleBilinear(pyramid[level], baseSize >> level, uv.x, uv.y);
                blended += GroundScaleWeights[s] * GroundRelief(sample, low[s], high[s]);
            }
            return Mathf.Clamp((blended - GroundReliefCenter) /
                               Mathf.Max(1e-4f, 1f - GroundReliefCenter), -1f, 1f);
        }

        /// <summary>
        /// Applies a layer's amplitude to signed relief, with cuts held to a fraction of
        /// raises. Returns metres.
        /// </summary>
        internal static float Signed(float signedRelief, float maxLift) =>
            signedRelief >= 0f
                ? signedRelief * maxLift
                : signedRelief * maxLift * GroundCutFraction;

        /// <summary>
        /// Converts source displacement to raise-only terrain relief without losing the
        /// source's relative heights. Values below the robust floor remain on the macro
        /// terrain; intermediate stones all retain distinct heights; only true top-end
        /// outliers reach one. Octave blending signs the RESULT of this — the per-octave
        /// normalisation itself stays 0-1 so each scale contributes its full range.
        /// </summary>
        internal static float GroundRelief(float height, float low, float high)
        {
            float t = Mathf.Clamp01((height - low) / Mathf.Max(1e-5f, high - low));
            return Mathf.Pow(t, GroundReliefExponent);
        }

        static void GroundThresholds(float[] map, out float low, out float high)
        {
            if (map == null || map.Length < 4)
            {
                low = 0f;
                high = 1f;
                return;
            }
            var ordered = (float[])map.Clone();
            System.Array.Sort(ordered);
            low = ordered[Mathf.Clamp(
                Mathf.RoundToInt((ordered.Length - 1) * GroundLowPercentile),
                0, ordered.Length - 1)];
            high = ordered[Mathf.Clamp(
                Mathf.RoundToInt((ordered.Length - 1) * GroundHighPercentile),
                0, ordered.Length - 1)];
            if (high <= low + 1e-5f) high = low + 1e-5f;
        }

        static float SampleSplat(float[,,] splat, int layer, float u, float v)
        {
            int height = splat.GetLength(0), width = splat.GetLength(1);
            float fx = Mathf.Clamp01(u) * (width - 1);
            float fy = Mathf.Clamp01(v) * (height - 1);
            int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
            int x1 = Mathf.Min(x0 + 1, width - 1), y1 = Mathf.Min(y0 + 1, height - 1);
            float tx = fx - x0, ty = fy - y0;
            float a = Mathf.Lerp(splat[y0, x0, layer], splat[y0, x1, layer], tx);
            float b = Mathf.Lerp(splat[y1, x0, layer], splat[y1, x1, layer], tx);
            return Mathf.Lerp(a, b, ty);
        }

        static float ExclusionWeight(Vector2 world, ReliefExclusion[] exclusions)
        {
            if (exclusions == null) return 1f;
            float weight = 1f;
            for (int i = 0; i < exclusions.Length; i++)
                weight = Mathf.Min(weight, exclusions[i].Weight(world));
            return weight;
        }

        /// <summary>
        /// Two directional relaxation passes impose an axis-aligned Lipschitz bound, so
        /// no post-to-post step can exceed maxDelta in either direction. This is the
        /// guard that keeps every feature a ski ramp rather than a wall the motor can
        /// catch on; it now bounds cuts as well as raises, since the pass gained a
        /// signed component and a sharp-edged pit snags exactly like a sharp-edged step.
        /// </summary>
        internal static void LimitDetailGradient(float[,] detail, float maxDelta)
        {
            int height = detail.GetLength(0), width = detail.GetLength(1);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    float value = detail[y, x];
                    if (x > 0) value = Mathf.Min(value, detail[y, x - 1] + maxDelta);
                    if (y > 0) value = Mathf.Min(value, detail[y - 1, x] + maxDelta);
                    detail[y, x] = value;
                }
            for (int y = height - 1; y >= 0; y--)
                for (int x = width - 1; x >= 0; x--)
                {
                    float value = detail[y, x];
                    if (x + 1 < width) value = Mathf.Min(value, detail[y, x + 1] + maxDelta);
                    if (y + 1 < height) value = Mathf.Min(value, detail[y + 1, x] + maxDelta);
                    detail[y, x] = value;
                }
        }

        /// <summary>
        /// Concavity of the surface: how far each point sits below the average of its
        /// neighbours, in metres, normalised to roughly 0-1. Positive means a hollow.
        /// </summary>
        static float[,] Cavity(float[,] heights, int hres, float heightRange, float spacing,
                               int outputResolution)
        {
            var cavity = new float[outputResolution, outputResolution];
            const int R = 3; // metres on the 1 m surface grid
            float norm = 1f / Mathf.Max(1f, R * spacing * 0.6f);

            for (int oz = 0; oz < outputResolution; oz++)
            {
                int z = Mathf.Clamp(Mathf.RoundToInt(oz * (hres - 1) /
                    (float)(outputResolution - 1)), 0, hres - 1);
                int zm = Mathf.Max(0, z - R), zp = Mathf.Min(hres - 1, z + R);
                for (int ox = 0; ox < outputResolution; ox++)
                {
                    int x = Mathf.Clamp(Mathf.RoundToInt(ox * (hres - 1) /
                        (float)(outputResolution - 1)), 0, hres - 1);
                    int xm = Mathf.Max(0, x - R), xp = Mathf.Min(hres - 1, x + R);
                    float around = (heights[zm, x] + heights[zp, x] +
                                    heights[z, xm] + heights[z, xp]) * 0.25f;
                    float delta = (around - heights[z, x]) * heightRange;
                    cavity[oz, ox] = Mathf.Clamp(delta * norm, -1f, 1f);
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
        internal static void BiasSplat(float[,,] splat, float[,] cavity)
        {
            int aRes = splat.GetLength(0);
            int layers = splat.GetLength(2);
            if (cavity.GetLength(0) != aRes || cavity.GetLength(1) != aRes)
                throw new System.ArgumentException("Cavity must match the alphamap resolution.");

            for (int az = 0; az < aRes; az++)
            {
                for (int ax = 0; ax < aRes; ax++)
                {
                    float c = cavity[az, ax];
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

            // Preserve the proven long-range horizon bake at 1024. Running that same
            // O(res^2 * directions * steps) algorithm at 2048 previously exhausted the
            // editor process; a separate bounded stencil supplies the missing local read.
            var macroAo = new float[AoResolution * AoResolution];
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
                    macroAo[y * AoResolution + x] = Mathf.Clamp01(1f - occlusion * AoStrength);
                }
            }

            var pixels = new Color32[ContactAoResolution * ContactAoResolution];
            int[] radii = { 2, 4, 8 };
            const int localDirections = 8;
            const float localStrength = 0.35f;
            for (int y = 0; y < ContactAoResolution; y++)
            {
                float v = y / (float)(ContactAoResolution - 1);
                float wz = v * terrainSize;
                for (int x = 0; x < ContactAoResolution; x++)
                {
                    float u = x / (float)(ContactAoResolution - 1);
                    float wx = u * terrainSize;
                    float h0 = SampleHeight(heights, hres, spacing, wx, wz) * heightRange;
                    float localOcclusion = 0f;

                    for (int r = 0; r < radii.Length; r++)
                    {
                        float radius = radii[r];
                        float around = 0f;
                        for (int d = 0; d < localDirections; d++)
                        {
                            float angle = d * Mathf.PI * 2f / localDirections;
                            around += SampleHeight(heights, hres, spacing,
                                wx + Mathf.Cos(angle) * radius,
                                wz + Mathf.Sin(angle) * radius) * heightRange;
                        }
                        around /= localDirections;
                        // Symmetric neighbour averaging cancels a planar slope; only a
                        // local hollow or the foot of raised texture geometry survives.
                        float cavity = Mathf.Max(0f, around - h0);
                        localOcclusion = Mathf.Max(localOcclusion,
                            Mathf.Clamp01(cavity / Mathf.Max(0.10f, radius * 0.08f)));
                    }

                    float macro = SampleBilinearClamp(macroAo, AoResolution, u, v);
                    float local = 1f - localOcclusion * localStrength;
                    byte b = (byte)Mathf.RoundToInt(Mathf.Clamp01(macro * local) * 255f);
                    pixels[y * ContactAoResolution + x] = new Color32(b, b, b, 255);
                }
            }

            var tex = new Texture2D(ContactAoResolution, ContactAoResolution,
                                    TextureFormat.RGBA32, false, true);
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
                importer.maxTextureSize = ContactAoResolution;
                importer.SaveAndReimport();
            }

            Debug.Log("[TerrainSurface] Baked 1024 horizon + 2048 local contact occlusion -> " + AoPath);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(AoPath);
        }

        // ------------------------------------------------------------------ helpers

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

        /// <summary>
        /// Ground uses the finest source mip the 1 m height grid can represent. PickMip
        /// returns the first mip whose texel is already coarser than a terrain post, so
        /// step back once: roughly two source texels per smallest physical form. This is
        /// what retains the requested ~2 m stones instead of blurring them to 3-4 m.
        /// </summary>
        internal static int PickGroundMip(int mipCount, int baseSize, float scale,
                                          float spacing) =>
            Mathf.Max(0, PickMip(mipCount, baseSize, scale, spacing) - 1);

        internal static int PickCliffMipForTests(int mipCount, int baseSize, float scale) =>
            PickMip(mipCount, baseSize, scale, CliffReferenceSpacing);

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

        static float SampleBilinearClamp(float[] map, int size, float u, float v)
        {
            float fx = Mathf.Clamp01(u) * (size - 1);
            float fy = Mathf.Clamp01(v) * (size - 1);
            int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
            int x1 = Mathf.Min(x0 + 1, size - 1), y1 = Mathf.Min(y0 + 1, size - 1);
            float tx = fx - x0, ty = fy - y0;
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
        /// Terrain textures live under two roots in this project. Resolution is shared
        /// with TerrainForge via TerrainTextures so a slug can never resolve to a depth
        /// map here and to nothing there — that divergence is exactly what left three of
        /// four layers shaping the ground from a depth map the mask bake never saw.
        /// </summary>
        static List<float[]> LoadFirstAvailable(string slug, out int baseSize)
        {
            baseSize = 0;
            string path = TerrainTextures.Resolve(slug, "_disp.png");
            return path == null ? null : LoadMips(path, out baseSize);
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
