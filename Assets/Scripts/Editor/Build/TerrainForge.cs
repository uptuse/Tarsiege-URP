using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Generates the 4096x4096 m green-valley TerrainData (2049 heightmap, 1024
    /// alphamap), six splat layers with slope/height/curvature rules, and a rock
    /// scatter JSON for SceneForge. Deterministic: seed 1337.
    /// </summary>
    internal static class TerrainForge
    {
        const int Seed = 1337;
        const int HRes = 2049;           // heightmap resolution
        const int ARes = 1024;           // alphamap resolution
        const int NLayers = 4;           // MUST stay 4 — see LayerDefs (single-pass terrain)
        const float Size = 4096f;        // meters
        const float Height = 600f;       // meters (height range)
        const string TerrainPath = "Assets/Settings/TarsiegeTerrain.asset";
        const string ScatterPath = "Assets/Settings/rock_scatter.json";

        static readonly Vector2 SiteA = new Vector2(900f, 1000f);   // player plateau (h = 0.30)
        static readonly Vector2 SiteB = new Vector2(3200f, 3100f);  // hostile plateau (h = 0.40)

        // S-curve valley polyline A -> B.
        static readonly Vector2[] ValleyPath =
        {
            new Vector2(900f, 1000f),
            new Vector2(1600f, 1800f),
            new Vector2(2400f, 2500f),
            new Vector2(3200f, 3100f),
        };

        // slug, tileSize, fallbackColor — array order defines alphamap channel order.
        // GREEN Tribes set: grass detail + aerial grass/rock macro dominate, rock
        // cliffs, and one merged bare-ground layer (mud scree + valley path + aprons).
        //
        // KEEP THIS AT 4. Unity packs 4 layers per RGBA control texture, so a 5th
        // layer adds a second control texture and the terrain — the largest surface
        // in frame — renders in two passes instead of one. Measured on this map:
        // gravel_road and dirt_aerial_02 carried 0.26% and 0.23% of total splat
        // weight while costing that entire second pass. Folding them into
        // brown_mud_leaves_01 also removed the specular sparkle the gravel mask map
        // was producing along the valley path.
        static readonly (string slug, float tile, Color fallback)[] LayerDefs =
        {
            ("forrest_ground_01",   18f,  new Color(0.35f, 0.44f, 0.22f)),
            ("aerial_grass_rock",   512f, new Color(0.42f, 0.45f, 0.24f)),
            ("rock_face_03",        112f, new Color(0.25f, 0.24f, 0.24f)),
            // 6 m: at the previous 96 m one leaf rendered ~2-4 m long and the base
            // aprons read as giant wallpaper (the "weird leaf texture that is too
            // big"). 6 m puts leaves at ~20-30 cm with the macro layer hiding the
            // repeat at distance.
            ("brown_mud_leaves_01", 6f,   new Color(0.36f, 0.28f, 0.19f)),
        };

        // Noise offsets derived once from the seed.
        static Vector2[] _offsMain, _offsWarpX, _offsWarpY, _offsRidge, _offsSplat;
        static float[] _cumLen; static float _pathLen;
        static Vector2[] _activeValleyPath = ValleyPath;

        internal static void Run()
        {
            var authoring = AssetDatabase.LoadAssetAtPath<EnvironmentAuthoringProfile>(
                "Assets/Resources/Data/Presentation/EnvironmentAuthoring.asset");
            if (authoring != null && authoring.PrimaryRoute?.worldPoints?.Length >= 2)
                _activeValleyPath = authoring.PrimaryRoute.worldPoints;
            InitNoise();
            InitPolyline();

            Debug.Log("[Forge] TerrainForge: building heightmap...");
            float[,] heights = BuildHeightmap();
            Debug.Log("[Forge] TerrainForge: thermal erosion...");
            ThermalErosion(heights, 30);

            TerrainData td = CreateTerrainData();
            // Unity 6 clears TerrainData heights when newly-created TerrainLayer
            // assets are assigned. Layers must therefore land before SetHeights;
            // reversing these two lines silently flattened the whole 4 km map.
            td.terrainLayers = CreateLayers();
            td.SetHeights(0, 0, heights);
            // Splats are painted twice, and the ordering is load-bearing. The surface
            // pass needs a painted map to know which material is where; but displacing
            // then changes the slopes the paint is derived from. Paint, displace,
            // re-derive. PaintSplats builds a fresh map each call, so the second pass
            // replaces rather than accumulates.
            Debug.Log("[Forge] TerrainForge: painting splats...");
            float[,,] splat = PaintSplats(td, heights);

            // Shape the surface from every layer's own depth map, so ground and paint
            // agree. Supersedes CliffRoughForge (rock only, slope-gated) and
            // CliffRibbonForge.Sculpt (contour terraces, read as a quarry); both are
            // left in the repo and uncalled.
            Debug.Log("[Forge] TerrainForge: shaping surface from layer depth maps...");
            var layerSpec = new (string slug, float tile)[LayerDefs.Length];
            for (int i = 0; i < LayerDefs.Length; i++)
                layerSpec[i] = (LayerDefs[i].slug, LayerDefs[i].tile);
            float[,] cavity = TerrainSurfaceForge.Run(
                td, Size, splat, layerSpec, new[] { SiteA, SiteB });
            heights = td.GetHeights(0, 0, HRes, HRes);

            Debug.Log("[Forge] TerrainForge: repainting splats over the new surface...");
            splat = PaintSplats(td, heights);
            // Vegetation gathers in the hollows the displacement just created; rock and
            // scree hold the ridges.
            TerrainSurfaceForge.BiasSplat(splat, cavity, HRes);
            td.SetAlphamaps(0, 0, splat);

            Debug.Log("[Forge] TerrainForge: baking terrain occlusion...");
            TerrainSurfaceForge.BakeOcclusion(td, Size);

            Debug.Log("[Forge] TerrainForge: painting grass details...");
            PaintDetails(td, splat);
            EditorUtility.SetDirty(td);

            WriteRockScatter(td);
        }

        // ----------------------------------------------------------------- noise

        static void InitNoise()
        {
            var rng = new System.Random(Seed);
            Vector2[] Offsets(int n)
            {
                var o = new Vector2[n];
                for (int i = 0; i < n; i++)
                    o[i] = new Vector2((float)rng.NextDouble() * 997f, (float)rng.NextDouble() * 997f);
                return o;
            }
            _offsMain = Offsets(5);
            _offsWarpX = Offsets(3);
            _offsWarpY = Offsets(3);
            _offsRidge = Offsets(4);
            _offsSplat = Offsets(2);
        }

        static float Fbm(float x, float z, float baseScale, Vector2[] offs)
        {
            float sum = 0f, amp = 1f, freq = 1f, norm = 0f;
            for (int i = 0; i < offs.Length; i++)
            {
                sum += amp * Mathf.PerlinNoise(x / baseScale * freq + offs[i].x,
                                               z / baseScale * freq + offs[i].y);
                norm += amp;
                amp *= 0.5f;
                freq *= 2f;
            }
            return sum / norm; // 0..1
        }

        static float Ridged(float x, float z, float baseScale, Vector2[] offs)
        {
            float sum = 0f, amp = 1f, freq = 1f, norm = 0f;
            for (int i = 0; i < offs.Length; i++)
            {
                float n = Mathf.PerlinNoise(x / baseScale * freq + offs[i].x,
                                            z / baseScale * freq + offs[i].y);
                float r = 1f - Mathf.Abs(2f * n - 1f);
                sum += amp * r * r;
                norm += amp;
                amp *= 0.5f;
                freq *= 2.1f;
            }
            return sum / norm; // 0..1
        }

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        // ----------------------------------------------------------------- polyline

        static void InitPolyline()
        {
            _cumLen = new float[_activeValleyPath.Length];
            _cumLen[0] = 0f;
            for (int i = 1; i < _activeValleyPath.Length; i++)
                _cumLen[i] = _cumLen[i - 1] +
                    Vector2.Distance(_activeValleyPath[i - 1], _activeValleyPath[i]);
            _pathLen = _cumLen[_cumLen.Length - 1];
        }

        /// <summary>Distance to the valley polyline + arc-length s of the closest point.</summary>
        static float DistToValley(float x, float z, out float s)
        {
            var p = new Vector2(x, z);
            float best = float.MaxValue;
            s = 0f;
            for (int i = 0; i < _activeValleyPath.Length - 1; i++)
            {
                Vector2 a = _activeValleyPath[i], b = _activeValleyPath[i + 1];
                Vector2 ab = b - a;
                float len2 = ab.sqrMagnitude;
                float t = len2 > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2) : 0f;
                float d = Vector2.Distance(p, a + ab * t);
                if (d < best)
                {
                    best = d;
                    s = _cumLen[i] + t * Mathf.Sqrt(len2);
                }
            }
            return best;
        }

        // ----------------------------------------------------------------- heightmap

        static float[,] BuildHeightmap()
        {
            var h = new float[HRes, HRes];
            float half = Size * 0.5f;

            for (int iy = 0; iy < HRes; iy++)
            {
                float z = iy / (float)(HRes - 1) * Size;
                for (int ix = 0; ix < HRes; ix++)
                {
                    float x = ix / (float)(HRes - 1) * Size;

                    // Domain-warped 5-octave FBM base (feature ~1200 m, warp +/-150 m).
                    float wx = x + (Fbm(x, z, 1200f, _offsWarpX) * 2f - 1f) * 150f;
                    float wz = z + (Fbm(x, z, 1200f, _offsWarpY) * 2f - 1f) * 150f;
                    float baseN = Fbm(wx, wz, 1200f, _offsMain);
                    float v = 0.22f + 0.30f * baseN;

                    // Glacial rim: edge-masked ridged multifractal.
                    float rn = Mathf.Sqrt((x - half) * (x - half) + (z - half) * (z - half)) / half;
                    float rimMask = Smooth(0.55f, 1.0f, rn);
                    v += Ridged(x, z, 2500f, _offsRidge) * rimMask * 0.55f;

                    // Designed S-curve valley + ski-bowl rollers.
                    float d = DistToValley(x, z, out float s);
                    float g = Mathf.Exp(-(d / 260f) * (d / 260f));
                    v -= 55f * g / Height;

                    float midMask = Smooth(0.20f * _pathLen, 0.32f * _pathLen, s) *
                                    (1f - Smooth(0.68f * _pathLen, 0.80f * _pathLen, s));
                    v += 40f * Mathf.Sin(s * (2f * Mathf.PI / 450f)) * g * midMask / Height;

                    // Base plateaus (forced absolute heights for reliability).
                    float dA = Vector2.Distance(new Vector2(x, z), SiteA);
                    float wA = 1f - Smooth(180f, 300f, dA);
                    if (wA > 0f) v = Mathf.Lerp(v, 0.30f, wA);

                    float dB = Vector2.Distance(new Vector2(x, z), SiteB);
                    float wB = 1f - Smooth(180f, 300f, dB);
                    if (wB > 0f) v = Mathf.Lerp(v, 0.40f, wB);

                    h[iy, ix] = Mathf.Clamp(v, 0.02f, 0.98f);
                }
            }
            return h;
        }

        static void ThermalErosion(float[,] h, int iterations)
        {
            // Talus threshold: 0.6 slope over 2 m cells -> 1.2 m -> normalized by 600.
            const float talus = 1.2f / Height;
            var delta = new float[HRes, HRes];

            for (int it = 0; it < iterations; it++)
            {
                Array.Clear(delta, 0, delta.Length);
                for (int iy = 1; iy < HRes - 1; iy++)
                {
                    for (int ix = 1; ix < HRes - 1; ix++)
                    {
                        float c = h[iy, ix];
                        // lowest 4-neighbor
                        int ly = iy, lx = ix;
                        float lo = c;
                        float n;
                        n = h[iy - 1, ix]; if (n < lo) { lo = n; ly = iy - 1; lx = ix; }
                        n = h[iy + 1, ix]; if (n < lo) { lo = n; ly = iy + 1; lx = ix; }
                        n = h[iy, ix - 1]; if (n < lo) { lo = n; ly = iy; lx = ix - 1; }
                        n = h[iy, ix + 1]; if (n < lo) { lo = n; ly = iy; lx = ix + 1; }

                        float diff = c - lo;
                        if (diff > talus)
                        {
                            float move = 0.25f * (diff - talus);
                            delta[iy, ix] -= move;
                            delta[ly, lx] += move;
                        }
                    }
                }
                for (int iy = 0; iy < HRes; iy++)
                    for (int ix = 0; ix < HRes; ix++)
                        h[iy, ix] += delta[iy, ix];
            }
        }

        static TerrainData CreateTerrainData()
        {
            var td = new TerrainData();
            td.name = "TarsiegeTerrain";
            td.heightmapResolution = HRes;
            td.alphamapResolution = ARes;
            td.size = new Vector3(Size, Height, Size);
            td = td = Forge.CreateAsset(td, TerrainPath);
            return td;
        }

        // ----------------------------------------------------------------- layers

        static TerrainLayer[] CreateLayers()
        {
            var layers = new TerrainLayer[LayerDefs.Length];
            for (int i = 0; i < LayerDefs.Length; i++)
            {
                var (slug, tile, fallback) = LayerDefs[i];
                string texDir = "Assets/ThirdParty/Textures/Terrain/" + slug + "/";

                var diff = AssetDatabase.LoadAssetAtPath<Texture2D>(texDir + slug + "_diff.jpg");
                if (diff == null)
                {
                    // Solid-color fallback so the terrain always renders.
                    string fbPath = texDir + slug + "_fallback.png";
                    if (AssetDatabase.LoadAssetAtPath<Texture2D>(fbPath) == null)
                        Forge.WritePngAndImport(fbPath, Forge.SolidTexture(fallback));
                    diff = AssetDatabase.LoadAssetAtPath<Texture2D>(fbPath);
                    Debug.LogWarning("[Forge] Terrain layer '" + slug + "' missing diffuse; using fallback.");
                }
                var nor = AssetDatabase.LoadAssetAtPath<Texture2D>(texDir + slug + "_nor.png");

                var layer = new TerrainLayer
                {
                    name = "Layer_" + slug,
                    diffuseTexture = diff,
                    normalMapTexture = nor, // null tolerated
                    maskMapTexture = GetOrBakeTerrainMask(texDir + slug), // null tolerated
                    tileSize = new Vector2(tile, tile),
                    // Unrelated offsets prevent recognizable features in separate
                    // layers from lining up into shared bands.
                    tileOffset = i switch
                    {
                        0 => new Vector2(7.3f, 13.7f),
                        1 => new Vector2(173f, 289f),
                        2 => new Vector2(41.9f, 17.1f),
                        _ => new Vector2(29.7f, 53.2f),
                    },
                };
                layer.normalScale = i switch
                {
                    0 => 1.18f, // close ground: readable soil/leaf relief
                    1 => 0.88f, // macro grass/rock: broad but still lit
                    2 => 1.35f, // rock faces need decisive directional relief
                    _ => 1.02f, // path dirt: compacted, not glossy-flat
                };
                layer.smoothness = i == 2 ? 0.15f : i == 0 ? 0.07f : i == 1 ? 0.06f : 0.035f;
                // Both grass sources lean brown-olive; pull red/blue down so they
                // read summer-green (remap = multiply by remapMax when min is 0).
                if (slug == "forrest_ground_01")
                {
                    layer.diffuseRemapMin = Vector4.zero;
                    layer.diffuseRemapMax = new Vector4(0.55f, 0.78f, 0.52f, 1f);
                }
                else if (slug == "aerial_grass_rock")
                {
                    layer.diffuseRemapMin = Vector4.zero;
                    layer.diffuseRemapMax = new Vector4(0.60f, 0.78f, 0.55f, 1f);
                }
                else if (slug == "rock_face_03")
                {
                    layer.diffuseRemapMin = Vector4.zero;
                    layer.diffuseRemapMax = new Vector4(0.48f, 0.60f, 0.44f, 1f);
                }
                else if (slug == "brown_mud_leaves_01")
                {
                    layer.diffuseRemapMin = Vector4.zero;
                    layer.diffuseRemapMax = new Vector4(0.47f, 0.61f, 0.43f, 1f);
                }
                layers[i] = Forge.CreateAsset(layer, "Assets/Settings/Layer_" + slug + ".asset");
            }
            return layers;
        }

        /// <summary>
        /// Bake the HDRP TerrainLit mask map from PolyHaven sources. TerrainLit
        /// channel layout differs from Lit: R=metallic(arm.B), G=AO(arm.R),
        /// B=HEIGHT (drives height-based layer blending; _disp map, else diffuse
        /// luminance approximation), A=smoothness(1-arm.G). Written as
        /// *_tmask.png ("_mask" suffix imports linear via the texture postprocessor).
        /// </summary>
        static Texture2D GetOrBakeTerrainMask(string texBasePath)
        {
            string armAbs = Forge.ToAbsolute(texBasePath + "_arm.png");
            if (!File.Exists(armAbs)) return null;
            string maskPath = texBasePath + "_tmask.png";

            Texture2D arm = null, disp = null, diffTex = null, baked = null;
            try
            {
                arm = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                if (!arm.LoadImage(File.ReadAllBytes(armAbs))) return null;

                string dispAbs = Forge.ToAbsolute(texBasePath + "_disp.png");
                if (File.Exists(dispAbs))
                {
                    disp = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                    if (!disp.LoadImage(File.ReadAllBytes(dispAbs))) disp = null;
                }
                string diffAbs = Forge.ToAbsolute(texBasePath + "_diff.jpg");
                if (disp == null && File.Exists(diffAbs))
                {
                    diffTex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                    if (!diffTex.LoadImage(File.ReadAllBytes(diffAbs))) diffTex = null;
                }

                Color32[] a = arm.GetPixels32();
                var outPx = new Color32[a.Length];
                Color32[] hSrc = null;
                int hw = 0, hh = 0;
                if (disp != null) { hSrc = disp.GetPixels32(); hw = disp.width; hh = disp.height; }
                else if (diffTex != null) { hSrc = diffTex.GetPixels32(); hw = diffTex.width; hh = diffTex.height; }
                for (int i = 0; i < a.Length; i++)
                {
                    byte height = 128;
                    if (hSrc != null)
                    {
                        // Nearest-sample the (possibly differently sized) height source.
                        int y = i / arm.width, x = i - y * arm.width;
                        var hp = hSrc[(y * hh / arm.height) * hw + (x * hw / arm.width)];
                        height = disp != null
                            ? hp.r
                            : (byte)((hp.r * 77 + hp.g * 150 + hp.b * 29) >> 8);
                    }
                    outPx[i] = new Color32(a[i].b, a[i].r, height, (byte)(255 - a[i].g));
                }
                baked = new Texture2D(arm.width, arm.height, TextureFormat.RGBA32, false, true);
                baked.SetPixels32(outPx);
                baked.Apply();
                Forge.WritePngAndImport(maskPath, baked);
            }
            finally
            {
                if (arm != null) UnityEngine.Object.DestroyImmediate(arm);
                if (disp != null) UnityEngine.Object.DestroyImmediate(disp);
                if (diffTex != null) UnityEngine.Object.DestroyImmediate(diffTex);
                if (baked != null) UnityEngine.Object.DestroyImmediate(baked);
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(maskPath);
        }

        // ----------------------------------------------------------------- splats

        static float[,,] PaintSplats(TerrainData td, float[,] heights)
        {
            int nLayers = LayerDefs.Length;
            var map = new float[ARes, ARes, NLayers];
            float hScale = (HRes - 1) / (float)(ARes - 1);

            for (int iy = 0; iy < ARes; iy++)
            {
                float nz = iy / (float)(ARes - 1);
                float z = nz * Size;
                for (int ix = 0; ix < ARes; ix++)
                {
                    float nx = ix / (float)(ARes - 1);
                    float x = nx * Size;

                    int hy = Mathf.Clamp(Mathf.RoundToInt(iy * hScale), 1, HRes - 2);
                    int hx = Mathf.Clamp(Mathf.RoundToInt(ix * hScale), 1, HRes - 2);
                    float hf = heights[hy, hx];
                    float slope = td.GetSteepness(nx, nz); // degrees
                    // Laplacian curvature: positive = concave (neighbors higher).
                    float curv = heights[hy, hx + 1] + heights[hy, hx - 1] +
                                 heights[hy + 1, hx] + heights[hy - 1, hx] - 4f * hf;

                    float d = DistToValley(x, z, out _);
                    float dA = Vector2.Distance(new Vector2(x, z), SiteA);
                    float dB = Vector2.Distance(new Vector2(x, z), SiteB);
                    float dSite = Mathf.Min(dA, dB);

                    float boundaryNoise = Fbm(x, z, 60f, _offsSplat);  // fine boundary breakup
                    float patchNoise = Fbm(x, z, 260f, _offsSplat);    // macro patch mask

                    // Slope aspect: does this slope face the sun (sky azimuth ~210, SSW)?
                    float gx = heights[hy, hx + 1] - heights[hy, hx - 1]; // gradient points uphill
                    float gz = heights[hy + 1, hx] - heights[hy - 1, hx];
                    float gLen = Mathf.Sqrt(gx * gx + gz * gz);
                    float facing = 0f; // 1 = downhill direction points at the sun
                    if (gLen > 1e-6f)
                        facing = Mathf.Clamp01((-gx * -0.5f + -gz * -0.866f) / gLen);

                    // GREEN DEFAULT: rolling grass everywhere, displaced only by
                    // cliffs, mud scree, the valley path and dirt aprons/patches.
                    // Mountain rock uses a patchy shoulder plus a guaranteed steep
                    // core. The previous single 35-42 degree ramp painted a continuous
                    // brown contour band around every hill.
                    float rockEdge = 5.5f * (boundaryNoise * 2f - 1f)
                                   + 3.0f * (patchNoise * 2f - 1f);
                    float rockPatch = Smooth(0.38f, 0.72f, patchNoise);
                    float rockShoulder = Smooth(33f + rockEdge, 45f + rockEdge, slope)
                                       * Mathf.Lerp(0.22f, 1f, rockPatch);
                    float rockCore = Smooth(44f + rockEdge * 0.35f,
                                            53f + rockEdge * 0.35f, slope);
                    float wRockFace = Mathf.Max(rockShoulder, rockCore);

                    // Scree is discontinuous and concavity-biased, allowing grass
                    // fingers to reach into the rock instead of forming a brown halo.
                    float screePatch = Smooth(0.46f, 0.70f,
                        Fbm(x + 731f, z - 419f, 145f, _offsSplat));
                    float wMud = Smooth(25f + rockEdge * 0.25f,
                                        35f + rockEdge * 0.25f, slope)
                               * (1f - Smooth(40f + rockEdge * 0.20f,
                                             50f + rockEdge * 0.20f, slope));
                    wMud *= Mathf.Lerp(0.12f, 0.82f, screePatch);
                    wMud *= 0.55f + 0.75f * Mathf.Clamp01(curv * 400f);
                    // gravel_road: ONLY the narrow worn path along the valley spine.
                    float wPath = 1f - Smooth(14f, 30f, d);
                    float wGravel = 1.2f * wPath;
                    wGravel *= 1f - Smooth(10f, 16f, slope);
                    // dirt: worn aprons around the base plateaus + sparse sun-facing
                    // dirt patches on gentle low slopes (Tribes hillside breakup).
                    float wApron = 1f - Smooth(55f, 105f, dSite);
                    float wDirtPatch = 0.18f * facing
                        * (1f - Smooth(0.32f, 0.45f, hf))
                        * Smooth(3f, 7f, slope) * (1f - Smooth(16f, 22f, slope))
                        * Smooth(0.52f, 0.62f, patchNoise);
                    float wDirt = Mathf.Max(2.5f * wApron * (1f - Smooth(10f, 16f, slope)),
                                            wDirtPatch);
                    // grass: the default cover, ~70-85% weight, yielding on steep rock.
                    float wGrass = Mathf.Lerp(0.85f, 0.70f, Smooth(0.35f, 0.65f, hf));
                    // Retain grass later into the slope range so the wider rock mask
                    // blends through vegetation rather than against an empty edge.
                    wGrass *= 1f - Smooth(35f + rockEdge * 0.20f,
                                         53f + rockEdge * 0.20f, slope);
                    // Broad, authored service apron around each base: the previous
                    // 0.55 dirt weight normalized against two grass channels and left
                    // structures sitting directly on a lawn. Suppress vegetation from
                    // the building footprint through the defensive perimeter, then
                    // feather it back across the outer approach.
                    wGrass *= Mathf.Lerp(0.08f, 1f, Smooth(70f, 150f, dSite));
                    // Even exposed faces carry lichen/grass in cracks. Keeping a
                    // slope-aware vegetation floor removes the cut-paper boundary
                    // without erasing the steep-face read.
                    float rockGrassFloor = Mathf.Lerp(0.24f, 0.14f,
                        Smooth(48f, 68f, slope));
                    wGrass = Mathf.Max(wGrass, rockGrassFloor);
                    // macro aerial grass/rock rides along everywhere grass lives
                    // (kills detail tiling at distance). Weight rises with altitude
                    // + macro patch noise so hills aren't one uniform green.
                    float hfN = Smooth(0.28f, 0.52f, hf);
                    float wGrassMacro = (0.35f + 0.55f * hfN + 0.35f * (patchNoise - 0.5f)) * wGrass;
                    if (wGrassMacro < 0.04f) wGrassMacro = 0.04f;

                    var w = new float[NLayers];
                    w[0] = wGrass;
                    w[1] = wGrassMacro;
                    w[2] = wRockFace;
                    // Bare ground is one channel: scree, valley path and base aprons
                    // all resolve to brown_mud_leaves_01 so the terrain stays 4-layer
                    // and therefore single-pass. See LayerDefs.
                    w[3] = wMud + wGravel + wDirt;

                    // Noise-modulated boundaries (+/-10%) and normalization.
                    float sum = 0f;
                    for (int l = 0; l < NLayers; l++)
                    {
                        float n = Mathf.PerlinNoise(x / 47f + _offsSplat[0].x + l * 13.7f,
                                                    z / 47f + _offsSplat[0].y + l * 7.3f);
                        w[l] *= 1f + 0.1f * (n * 2f - 1f);
                        w[l] = Mathf.Max(w[l], l == 0 ? 0.02f : 0f); // grass floor avoids zero-sum
                        sum += w[l];
                    }
                    for (int l = 0; l < NLayers; l++)
                        map[iy, ix, l] = w[l] / sum;
                }
            }
            td.SetAlphamaps(0, 0, map);
            Forge.Ok(TerrainPath + " (alphamaps " + ARes + ", " + nLayers + " layers)");
            return map;
        }

        /// <summary>
        /// Repaints the existing TerrainData in place. This preserves its GUID and all
        /// scene references, unlike a full TerrainForge run.
        /// </summary>
        internal static void RepaintExisting()
        {
            TerrainData td = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainPath);
            if (td == null)
                throw new InvalidOperationException("Missing existing terrain: " + TerrainPath);
            var authoring = AssetDatabase.LoadAssetAtPath<EnvironmentAuthoringProfile>(
                "Assets/Resources/Data/Presentation/EnvironmentAuthoring.asset");
            _activeValleyPath = authoring != null &&
                authoring.PrimaryRoute?.worldPoints?.Length >= 2
                ? authoring.PrimaryRoute.worldPoints
                : ValleyPath;
            InitNoise();
            InitPolyline();
            float[,] heights = td.GetHeights(0, 0, td.heightmapResolution, td.heightmapResolution);
            float[,,] splat = PaintSplats(td, heights);
            PaintDetails(td, splat);
            EditorUtility.SetDirty(td);
            AssetDatabase.SaveAssets();
            Debug.Log("[Forge] Existing terrain splats repainted with broken rock/grass transitions.");
        }

        /// <summary>
        /// Deterministic per-cell hash in [0,1). Seeded off <see cref="Seed"/> so the
        /// forge stays reproducible; <paramref name="channel"/> decorrelates layers
        /// that sample the same cell.
        /// </summary>
        static float Hash01(int x, int y, int channel)
        {
            unchecked
            {
                uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663)
                       ^ (uint)((Seed + channel * 977) * 83492791);
                h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }

        /// <summary>Rounds down, then promotes with probability equal to the fraction.</summary>
        static int StochasticRound(float v, float r)
        {
            if (v <= 0f) return 0;
            int i = Mathf.FloorToInt(v);
            return (v - i) > r ? i + 1 : i;
        }

        // ---------------------------------------------------------------- details

        /// <summary>
        /// Geometry grass is deliberately disabled. The far-field terrain layers carry
        /// the meadow look without the high instance count and card-artifact cost.
        /// </summary>
        static void PaintDetails(TerrainData td, float[,,] splat)
        {
            td.detailPrototypes = Array.Empty<DetailPrototype>();
            Forge.Ok(TerrainPath + " (geometry grass disabled; material meadow retained)");
        }

        // ----------------------------------------------------------------- scatter

        [Serializable]
        public class RockScatterEntry
        {
            public float x, z, scale, rotY, tiltX, tiltZ, sink, slope;
            // Coverage v2 fields. scale remains for procedural-rock/backward compatibility.
            public float scaleX, scaleY, scaleZ, coverageRadius, rockWeight;
            public int regionId = -1, role, palette, colliderMode;
            // 0 = procedural rock, 1 = legacy cliff coverage, 2 = legacy transition,
            // 3 = ribbon piece (schema v3).
            public int kind, variant;

            // ------------------------------------------------- ribbon (schema v3)
            /// <summary>
            /// Absolute world Y of the transform. Ribbon pieces sit on an iso-elevation
            /// contour and are pushed back into the hill, so the terrain height at their
            /// own XZ is not where they belong — unlike the v2 entries, which were
            /// dropped onto the surface directly beneath them.
            /// </summary>
            public float y;
            /// <summary>Contour this piece belongs to; pieces sharing one are a run of wall.</summary>
            public int chainId = -1;
            /// <summary>Vertical course, 0 at the foot of the band.</summary>
            public int courseIndex;
            /// <summary>1 when scaleX is negated to flip the silhouette.</summary>
            public int mirrored;
            /// <summary>
            /// 1 when the scan is rotated 90 degrees about its own X so an up-facing
            /// scanned surface stands as a cliff face. See CliffPiece.HeightWhen.
            /// </summary>
            public int pitched;
            /// <summary>Base scale before the small per-axis deviation.</summary>
            public float uniformScale;
        }

        [Serializable]
        public class CoverageStats
        {
            public int regionCount, coreCells, coveredCoreCells, transitionCells;
            public int cliffPlacements, transitionPlacements;
            public float coverageFraction, cellSizeMeters, maxUncoveredGapMeters;
        }

        [Serializable]
        public class RockScatterData
        {
            public int schemaVersion = 3;
            public CoverageStats coverage = new CoverageStats();
            public List<RockScatterEntry> entries = new List<RockScatterEntry>();
        }

        /// <summary>
        /// Clustered rock scatter: Poisson-ish hillside clusters + scree bands,
        /// lone mid-field rocks and rare large sentinels. Scales are mesh-radius
        /// multipliers (rock meshes are ~1 m radius): 0.4-3 typical, ~5 sentinels.
        /// </summary>
        static void WriteRockScatter(TerrainData td)
        {
            // Keep this method independently callable for fast coverage-only rebuilds.
            // A domain reload resets the authored route/noise caches even when the
            // TerrainData itself remains valid.
            var authoring = AssetDatabase.LoadAssetAtPath<EnvironmentAuthoringProfile>(
                "Assets/Resources/Data/Presentation/EnvironmentAuthoring.asset");
            if (authoring != null && authoring.PrimaryRoute?.worldPoints?.Length >= 2)
                _activeValleyPath = authoring.PrimaryRoute.worldPoints;
            InitNoise();
            InitPolyline();

            var rng = new System.Random(Seed + 1);
            var data = new RockScatterData();
            float R() => (float)rng.NextDouble();

            bool Ok(float x, float z, float minSite)
            {
                if (x < 40f || z < 40f || x > Size - 40f || z > Size - 40f) return false;
                if (Vector2.Distance(new Vector2(x, z), SiteA) < minSite) return false;
                if (Vector2.Distance(new Vector2(x, z), SiteB) < minSite) return false;
                return true;
            }

            void Add(float x, float z, float scale)
            {
                data.entries.Add(new RockScatterEntry
                {
                    x = x,
                    z = z,
                    scale = scale,
                    rotY = R() * 360f,
                    tiltX = (R() * 2f - 1f) * 9f,
                    tiltZ = (R() * 2f - 1f) * 9f,
                    sink = 0.15f + R() * 0.15f,
                    slope = td.GetSteepness(x / Size, z / Size),
                });
            }

            // Prototype scope: build the single cliff band nearest the player plateau,
            // which is the one framed by the landmark/base_wide/vista bookmarks. Pass
            // null here to treat every qualifying band on the map.
            // Mesh ribbons are retired: cliff relief is now sculpted into the heightmap
            // by CliffRibbonForge.Sculpt earlier in Run(). Re-enabling this line brings
            // the 438 Poly Haven placements back — the one thing a height field cannot
            // do is overhang, so this stays available rather than deleted.
            // CliffRibbonForge.Build(td, Size, Seed, SiteA, data);

            // 1) Hillside clusters + scree bands (bulk of the scatter).
            int clustersDone = 0, guard = 0;
            // Premium composition + frame budget: a few readable geological groups
            // beat thousands of evenly distributed filler rocks.
            while (clustersDone < 70 && guard++ < 120000)
            {
                float cx = 60f + R() * (Size - 120f);
                float cz = 60f + R() * (Size - 120f);
                float cSlope = td.GetSteepness(cx / Size, cz / Size);
                if (cSlope < 8f || cSlope > 38f) continue;
                // v2 base scale-up: keep rocks clear of the 96 m halls + r 95 wall
                // rings (minSite 150/95/110/330 -> 230/170/180/380).
                if (!Ok(cx, cz, 230f)) continue;
                clustersDone++;
                int n = 3 + rng.Next(5);
                float spread = 18f + R() * 34f;
                float sizeBias = 1.15f + R() * 1.35f;
                for (int i = 0; i < n; i++)
                {
                    float ox = (R() + R() + R() - 1.5f) / 1.5f * spread;
                    float oz = (R() + R() + R() - 1.5f) / 1.5f * spread;
                    float x = cx + ox, z = cz + oz;
                    if (!Ok(x, z, 170f)) continue;
                    if (td.GetSteepness(x / Size, z / Size) > 45f) continue;
                    float t = R();
                    Add(x, z, Mathf.Max(0.4f, (0.4f + 2.6f * t * t) * sizeBias));
                }
            }

            // 2) Lone mid-field rocks.
            int lone = 0;
            guard = 0;
            while (lone < 80 && guard++ < 80000)
            {
                float x = 60f + R() * (Size - 120f);
                float z = 60f + R() * (Size - 120f);
                float slope = td.GetSteepness(x / Size, z / Size);
                if (slope < 4f || slope > 40f) continue;
                if (!Ok(x, z, 180f)) continue;
                float t = R();
                Add(x, z, 0.8f + 3.6f * t * t);
                lone++;
            }

            // 3) Rare sentinel monoliths (~10 m across) on open ground.
            int sentinels = 0;
            guard = 0;
            while (sentinels < 12 && guard++ < 80000)
            {
                float x = 120f + R() * (Size - 240f);
                float z = 120f + R() * (Size - 240f);
                if (td.GetSteepness(x / Size, z / Size) > 22f) continue;
                if (!Ok(x, z, 380f)) continue;
                Add(x, z, 4.2f + R() * 1.4f);
                sentinels++;
            }

            Forge.EnsureFolder("Assets/Settings");
            File.WriteAllText(Forge.ToAbsolute(ScatterPath), JsonUtility.ToJson(data, true));
            AssetDatabase.ImportAsset(ScatterPath, ImportAssetOptions.ForceUpdate);
            int ribbons = 0;
            foreach (RockScatterEntry entry in data.entries)
                if (entry.kind == CliffRibbonForge.KindRibbon) ribbons++;
            Forge.Ok(ScatterPath + " (" + data.entries.Count + " placements: " + ribbons +
                     " cliff ribbon, " + clustersDone + " clusters, " + lone + " lone, " +
                     sentinels + " sentinels)");
        }


        /// <summary>
        /// Ribbon invariants. The v2 predecessor asserted the opposite of what the
        /// scatter should do — it required a mesh per 16 m cell, which is what made
        /// the hillsides read as a rash — so none of its coverage gates survive here.
        /// What matters now is that no placement degrades the scan it instances.
        /// </summary>
        internal static bool ValidateCoverageData(RockScatterData data, out string error)
        {
            if (data == null || data.entries == null)
            {
                error = "Missing scatter data.";
                return false;
            }
            if (data.schemaVersion < 3)
            {
                // Older files are readable but describe the superseded carpet.
                error = "rock_scatter.json is schema v" + data.schemaVersion +
                        "; re-run ForgeTerrain to regenerate the cliff ribbons.";
                return false;
            }

            var chainLengths = new Dictionary<int, int>();
            foreach (RockScatterEntry entry in data.entries)
            {
                if (entry.x < 0f || entry.z < 0f || entry.x > Size || entry.z > Size)
                {
                    error = "Placement lies outside terrain bounds.";
                    return false;
                }
                if (entry.kind != CliffRibbonForge.KindRibbon) continue;

                if (entry.variant < 0 || entry.variant >= CliffForge.Slugs.Length)
                {
                    error = "Ribbon placement references unknown variant " + entry.variant + ".";
                    return false;
                }
                // scaleX is negated for mirrored pieces, so compare magnitudes.
                float sx = Mathf.Abs(entry.scaleX), sy = Mathf.Abs(entry.scaleY);
                float sz = Mathf.Abs(entry.scaleZ);
                if (sx <= 0f || sy <= 0f || sz <= 0f)
                {
                    error = "Ribbon placement has a zero scale axis.";
                    return false;
                }
                float largest = Mathf.Max(sx, Mathf.Max(sy, sz));
                float smallest = Mathf.Min(sx, Mathf.Min(sy, sz));
                if (largest / smallest > MaxRibbonAnisotropy)
                {
                    error = "Ribbon placement stretches the scan " +
                            (largest / smallest).ToString("F2") + ":1; scans smear past " +
                            MaxRibbonAnisotropy.ToString("F2") + ":1.";
                    return false;
                }
                if ((entry.mirrored != 0) != (entry.scaleX < 0f))
                {
                    error = "Ribbon placement's mirrored flag disagrees with scaleX sign.";
                    return false;
                }
                if (entry.colliderMode != 0)
                {
                    error = "Ribbon pieces are visual-only; the terrain collider carries " +
                            "the cliff.";
                    return false;
                }
                if (entry.chainId < 0)
                {
                    error = "Ribbon placement is not attached to a contour chain.";
                    return false;
                }
                chainLengths.TryGetValue(entry.chainId, out int seen);
                chainLengths[entry.chainId] = seen + 1;
            }

            foreach (KeyValuePair<int, int> chain in chainLengths)
            {
                if (chain.Value >= 2) continue;
                error = "Chain " + chain.Key + " holds a single piece; a lone scan on a " +
                        "hillside is the scatter this replaced.";
                return false;
            }

            error = null;
            return true;
        }

        /// <summary>Past this the scan's texel density visibly smears.</summary>
        internal const float MaxRibbonAnisotropy = 1.3f;
    }
}
