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
        /// Peak GEOMETRY displacement per layer, in metres, indexed to
        /// TerrainForge.LayerDefs: lichen ground / dry soil / rock cliffs / worn path.
        ///
        /// This pass moves the heightmap, which IS the collider. It is not where
        /// close-range detail belongs — that is the shader's per-pixel parallax, which
        /// pops the texture's own features (stones, cracks, moss) without touching
        /// geometry. The division of labour is deliberate: parallax makes the TEXTURE
        /// pop, this pass shapes the TERRAIN, and the two are tuned independently.
        ///
        /// 2026-08-03 tuning history:
        ///   {1.2, 2.0, 62, 2.5}  original — ground invisible, cliffs good.
        ///   {62, 62, 62, 62}     diagnostic push — proved the mechanism, but the small
        ///                        ground tiles (26 m base, 9 m path) quilted the whole
        ///                        surface into aggressive mini-waves. Confirmed on foot:
        ///                        too much terrain, not enough texture.
        ///   {6, 12, 62, 3}       lowered amplitude — wrong lever. Shrinking the waves
        ///                        kept their MACRO character (26-49 m swells), just
        ///                        smaller. The complaint was scale, not height.
        ///   {9,12,62,6}+FS 0.32  over-corrected: FeatureScale 0.32 put base features at
        ///                        ~8 m, right at the 2 m-post floor where they resolve to
        ///                        no information and come out FLATTER than coarser. "All
        ///                        the height went away." The documented 13/31 m failure.
        ///   {20,12,62,10}+FS0.65. Middle band: base features ~17 m — finer than
        ///                        the 26-49 m waves, but well clear of the vanish-floor —
        ///                        with amplitude back up so the relief is clearly there.
        ///   {20,2.5,62,34}       ecology pass: the 512 m centred macro swell is removed.
        ///                        Dry soil gets bounded raise-only relief instead.
        static readonly float[] LayerAmplitude = { 20f, 2.5f, 62f, 34f };

        /// <summary>
        /// Displacement MODE per layer — the fix for "the technique makes mini-hills".
        ///
        /// TRUE = raise-only: the heightmap lifts ONLY where this material's depth rises
        /// above its ground level (LiftBaseline). Rocks and artifacts protrude from flat
        /// ground like a dropped mesh; the gaps between them stay at the base terrain
        /// height. FALSE = centred: the old symmetric push, which digs the gaps DOWN as
        /// much as it raises the rock — on flat ground that rolls the whole surface into
        /// hills, but on a steep cliff the recesses read as craggy strata, so cliffs keep
        /// it. Ground layers raise; only cliffs remain centred.
        /// </summary>
        static readonly bool[] RaiseOnly = { true, true, false, true };

        /// <summary>
        /// For raise-only layers, sampled depth at or below this is flat ground and
        /// contributes no lift; above it the feature stands up. Higher = only the tallest
        /// rock protrudes and more of the surface stays flat.
        /// </summary>
        static readonly float[] LiftBaseline = { 0.45f, 0.48f, 0.5f, 0.42f };

        /// <summary>
        /// Multiplies the sampling scale PER LAYER, decoupling displacement wavelength
        /// from the visual tile size. This is the fix for "displaced, but not so macro".
        ///
        /// The displacement reads the depth map at tile × ScaleRatios. For the 26 m base
        /// that is 26/11/49 m — so one bump in the texture becomes a 26-49 m terrain
        /// swell, which on flat ground reads as corrugation. The cliff layer WANTS that
        /// (112 m tile → 50-100 m facets read as rock strata), but the ground does not.
        ///
        /// Shrinking the ground layers here samples the SAME depth map at ~8-15 m, so the
        /// heightmap follows the texture's medium features — the parts worth elevating —
        /// rather than tiling its overall shape into waves. Kept at 1.0 for cliffs (big
        /// facets stay). Dry soil is sampled at a medium scale that clears the terrain
        /// post floor without recreating the old macro swell.
        ///
        /// Hard floor: the heightmap has a 2 m post, so nothing finer than ~4 m survives
        /// as geometry no matter how small this goes. Individual-stone pop is the
        /// shader's per-pixel parallax, a separate pass; this only reaches down to the
        /// coarse-clump scale the heightmap can actually hold.
        static readonly float[] FeatureScale = { 0.50f, 0.55f, 1.0f, 0.25f };

        /// <summary>Sample each layer at its own tile size plus two harmonics.</summary>
        static readonly float[] ScaleRatios = { 1.0f, 0.42f, 1.9f };
        static readonly float[] ScaleWeights = { 0.50f, 0.30f, 0.20f };

        /// <summary>
        /// Sites stay flat. Buildings are seated on the terrain by SceneForge afterwards,
        /// and a plateau that undulates puts a base hall on a slope.
        /// </summary>
        /// <summary>Crag-free half-width of the ski line, then a feather onto the walls.</summary>
        const float ValleyProtectRadius = 110f;
        const float ValleyProtectFeather = 190f;

        const float SiteProtectRadius = 190f;
        const float SiteProtectFeather = 90f;

        // ---- Splat bias (grass into crevices).
        /// <summary>How far cavity may shift a layer's weight, 0-1.</summary>
        const float SplatBiasStrength = 0.35f;
        /// <summary>Layer indices that collect in hollows, and those that hold ridges.</summary>
        static readonly int[] HollowLayers = { 0 };     // lichen ground
        static readonly int[] RidgeLayers = { 1, 2, 3 };// dry soil, rock, worn ground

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
        /// Wavelengths, in metres, of the macro-variation field baked into this map's B
        /// channel. Deliberately NON-HARMONIC with each other and with every entry in
        /// TerrainLayerArrayForge.PaletteTile (6-300 m) and with the cluster field
        /// (310/254/437/188 m): a variation field that shares a period with the thing it is
        /// meant to hide trades one visible pattern for a worse one.
        ///
        /// The floor is set by resolution, not taste. At 1024 across 4096 m one texel is 4 m,
        /// so anything under ~16 m aliases into per-texel noise instead of reading as ground.
        /// </summary>
        static readonly float[] MacroWavelengths = { 287f, 131f, 57f, 23f };

        /// <summary>
        /// Perlin phase offsets for the field above. HARDCODED, not drawn from TerrainForge's
        /// seeded RNG: every existing offset set comes off one shared sequence, so taking a new
        /// draw anywhere but its end would shift every later set and MOVE THE HEIGHTMAP, which
        /// is the collider and is pinned by md5 in TerrainLookTests.
        /// </summary>
        static readonly Vector2[] MacroOffsets =
        {
            new Vector2(137.13f, 411.70f),
            new Vector2(902.41f,  58.36f),
            new Vector2(311.87f, 744.02f),
            new Vector2(629.55f, 190.48f),
        };

        /// <summary>
        /// Terrain-wide luminance variation, 0..1 centred near 0.5.
        ///
        /// This is the half of the within-material anti-tiling that the shader cannot do for
        /// free. A material tiles at its own size wherever it is selected, and what makes that
        /// legible at range is recognising the same light and dark blotches repeating — so a
        /// field that CANNOT repeat, because it is one baked map across the whole 4096 m,
        /// modulates them apart. Four octaves, each contributing half the previous, so the
        /// coarse bands carry the read and the fine ones only break up their edges.
        /// </summary>
        static float MacroVariation(float wx, float wz)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            for (int i = 0; i < MacroWavelengths.Length; i++)
            {
                sum += amp * Mathf.PerlinNoise(wx / MacroWavelengths[i] + MacroOffsets[i].x,
                                               wz / MacroWavelengths[i] + MacroOffsets[i].y);
                norm += amp;
                amp *= 0.5f;
            }
            // PerlinNoise clusters around 0.5 rather than filling 0..1, so stretch it back out
            // before it is quantised to a byte — otherwise most of the range is never used and
            // the field arrives at the shader weaker than the strength dial claims.
            float v = sum / norm;
            return Mathf.Clamp01((v - 0.5f) * 1.9f + 0.5f);
        }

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
                float featureScale = i < FeatureScale.Length ? FeatureScale[i] : 1f;
                for (int s = 0; s < ScaleRatios.Length; s++)
                    levels[i][s] = PickMip(pyramids[i].Count, baseSizes[i],
                                           layers[i].tile * ScaleRatios[s] * featureScale, spacing);
            }

            float biggest = 0f;
            // Displacement is accumulated into its own field and SMOOTHED before it reaches the
            // heightmap. Applied per-post directly (as it was), the rock harmonics resolve to a
            // ~3.5 m texel spacing against a 2 m post spacing, which puts a large step between
            // neighbouring posts — measured at a median 46 deg and p90 64 deg of local slope
            // across ONE post at saturated rock. On a 2 m grid that renders as the triangular
            // faceting visible along every high ridgeline, and because this heightmap is the
            // collider it is also what GroundProbe feels: its normal sample averages over a
            // 0.7 m radius, narrower than the post spacing, so a one-post spike is a catch
            // rather than something the probe smooths away.
            var pushField = new float[hres, hres];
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
                        float featureScale = i < FeatureScale.Length ? FeatureScale[i] : 1f;
                        for (int s = 0; s < ScaleRatios.Length; s++)
                        {
                            float scale = layers[i].tile * ScaleRatios[s] * featureScale;
                            int level = levels[i][s];
                            sum += ScaleWeights[s] * SampleBilinear(
                                pyramids[i][level], baseSizes[i] >> level, wx / scale, wz / scale);
                        }
                        // How sampled depth becomes displacement — see RaiseOnly.
                        float disp;
                        if (RaiseOnly[i])
                        {
                            // Lift ONLY where the material rises above its ground level, so
                            // rock forms stand up and the gaps stay flat (the dropped-mesh
                            // hack). LINEAR, not squared: squaring only lifted the very
                            // peaks and left the rock reading flat (~3-5 m). Linear puts the
                            // whole rock form up; the baseline still holds the gaps flat.
                            float bl = LiftBaseline[i];
                            disp = Mathf.Clamp01((sum - bl) / Mathf.Max(1e-3f, 1f - bl));
                        }
                        else
                        {
                            // Centred: symmetric in/out, for cliff faceting.
                            disp = (sum - 0.5f) * 2f;
                        }
                        push += share * disp * LayerAmplitude[i];
                    }

                    pushField[z, x] = push * protect;
                }
            }

            // Separable 1-2-1 blur, twice. Deliberately mild: it removes the single-post step
            // without touching the macro crag, because the crag lives at the 47-213 m harmonic
            // scales and this kernel only reaches two posts (4 m). Enough to turn a triangular
            // facet into a face; nowhere near enough to round a cliff off.
            pushField = SmoothField(pushField, hres, 2);

            for (int z = 0; z < hres; z++)
                for (int x = 0; x < hres; x++)
                {
                    float push = pushField[z, x];
                    if (push == 0f) continue;
                    heights[z, x] = Mathf.Clamp01(heights[z, x] + push / heightRange);
                    float moved = Mathf.Abs(push);
                    if (moved > biggest) biggest = moved;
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
        /// bare/rock layers hold the convex ridges. Doing it in the splat also steers the
        /// geometry grass for free: PaintDetails gates instance density on the base-cover
        /// weight this biases, so tufts follow the hollows without a second cavity pass.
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

            // Macro field first, and RE-CENTRED on its own mean. Summed Perlin lands wherever
            // its octaves happen to land — the first bake came out at 0.437 — and since the
            // shader reads this channel as a signed term around 0.5, an off-centre field is a
            // silent global brightness change riding along with the variation. Measure the
            // mean and subtract it, so the strength dial only ever moves texels apart.
            var macroField = new float[AoResolution * AoResolution];
            double macroSum = 0.0;
            for (int y = 0; y < AoResolution; y++)
            {
                float wz = y / (float)(AoResolution - 1) * terrainSize;
                for (int x = 0; x < AoResolution; x++)
                {
                    float m = MacroVariation(x / (float)(AoResolution - 1) * terrainSize, wz);
                    macroField[y * AoResolution + x] = m;
                    macroSum += m;
                }
            }
            float macroBias = 0.5f - (float)(macroSum / macroField.Length);
            Debug.Log($"[TerrainSurface] Macro variation re-centred by {macroBias:F4}");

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
                    // G = wetness. Free ride: the terrain shader already samples this map for AO
                    // and discards .gba, so a wet-ground term costs ZERO extra texture fetches.
                    // (The ecology map has no spare channel — RGB is the palette, A a signed value
                    // term — and is sRGB, which is the wrong encoding for a linear mask.)
                    float wet = TerrainForge.Wetness(td, u, v);
                    // B = macro variation, the second free ride in this map. Centred on 0.5,
                    // so a map baked before this channel existed (B = 0) reads as a full-
                    // strength darken rather than as neutral — MaterialForge therefore only
                    // enables the strength when it has this map to attach.
                    float macro = Mathf.Clamp01(macroField[y * AoResolution + x] + macroBias);
                    pixels[y * AoResolution + x] = new Color32(
                        (byte)Mathf.RoundToInt(ao * 255f),
                        (byte)Mathf.RoundToInt(wet * 255f),
                        (byte)Mathf.RoundToInt(macro * 255f), 255);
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
                // Default, NOT SingleChannel: SingleChannel keeps R and discards G/B/A on import,
                // which would throw the wetness channel away between bake and load. Linear,
                // because both channels are masks and neither is a colour.
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.maxTextureSize = AoResolution;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.SaveAndReimport();
            }

            Debug.Log("[TerrainSurface] Baked occlusion -> " + AoPath);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(AoPath);
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>
        /// 1 away from bases AND away from the ski line, falling to 0 over each protected
        /// radius.
        ///
        /// <para>The valley term is new and it is load-bearing. Until now this file protected
        /// the two base sites and <b>nothing else</b> — no valley, no route, no reference to
        /// the polyline at all. That was survivable only by accident: the valley spine is
        /// low-slope, so PaintSplats gave it ~zero rock share and a pass that scales linearly
        /// with share therefore did nothing there.</para>
        ///
        /// <para>Central ridged hills break that accident. They put genuinely steep faces on
        /// the valley walls, those faces paint rock, and rock displaces at
        /// <see cref="LayerAmplitude"/> 62 — so without this guard the capping route acquires
        /// crags with no falloff whatsoever. Two reasons that is unacceptable rather than
        /// merely ugly: this heightmap IS the collider, and GroundProbe.SampleNormal averages
        /// over a 0.7 m radius — narrower than the 2 m post spacing — so the single-post spikes
        /// this pass creates by design are felt underfoot as catches, not smoothed away.</para>
        ///
        /// <para>Note HillMask's own valley exclusion does not help here: that gates the
        /// heightmap term, not this displacement pass.</para>
        /// </summary>
        static float SiteProtection(float wx, float wz, Vector2[] sites)
        {
            var p = new Vector2(wx, wz);
            float weakest = 1f;
            if (sites != null)
            {
                for (int i = 0; i < sites.Length; i++)
                {
                    float d = Vector2.Distance(p, sites[i]);
                    float t = Mathf.InverseLerp(SiteProtectRadius,
                                                SiteProtectRadius + SiteProtectFeather, d);
                    weakest = Mathf.Min(weakest, t * t * (3f - 2f * t));
                }
            }
            float dv = TerrainForge.DistanceToValley(wx, wz);
            if (dv >= 0f)
            {
                float tv = Mathf.InverseLerp(ValleyProtectRadius,
                                             ValleyProtectRadius + ValleyProtectFeather, dv);
                weakest = Mathf.Min(weakest, tv * tv * (3f - 2f * tv));
            }
            return weakest;
        }

        /// <summary>
        /// Separable 1-2-1 blur over the displacement field, run <paramref name="passes"/> times.
        /// Reach is 1 post per pass in each axis, so two passes touch 4 m — below every feature
        /// scale this pass displaces at (47 m, 112 m, 213 m for rock), which is why it kills the
        /// per-post facet without softening the crag itself.
        /// </summary>
        static float[,] SmoothField(float[,] f, int n, int passes)
        {
            var a = f;
            var b = new float[n, n];
            for (int p = 0; p < passes; p++)
            {
                for (int z = 0; z < n; z++)
                    for (int x = 0; x < n; x++)
                    {
                        int x0 = x > 0 ? x - 1 : 0, x1 = x < n - 1 ? x + 1 : n - 1;
                        b[z, x] = (a[z, x0] + 2f * a[z, x] + a[z, x1]) * 0.25f;
                    }
                for (int z = 0; z < n; z++)
                {
                    int z0 = z > 0 ? z - 1 : 0, z1 = z < n - 1 ? z + 1 : n - 1;
                    for (int x = 0; x < n; x++)
                        a[z, x] = (b[z0, x] + 2f * b[z, x] + b[z1, x]) * 0.25f;
                }
            }
            return a;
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
