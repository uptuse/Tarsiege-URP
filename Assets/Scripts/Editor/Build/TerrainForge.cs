using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Generates the 4096x4096 m green-valley TerrainData (4097 heightmap, 1024
    /// alphamap), six splat layers with slope/height/curvature rules, and a rock
    /// scatter JSON for SceneForge. Deterministic: seed 1337.
    /// </summary>
    internal static class TerrainForge
    {
        const int Seed = 1337;
        // Macro landforms deliberately remain on the proven 2 m grid. The finished
        // TerrainData is twice as dense so a second, texture-aligned pass can express
        // real 2-10 m surface forms without regenerating or eroding the whole map at a
        // different scale.
        const int MacroHRes = 2049;
        const int HRes = 4097;           // finished heightmap resolution (1 m posts)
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

        /// <summary>
        /// Everything that defines one splat layer. This struct is the SINGLE SOURCE OF
        /// TRUTH: TerrainSurfaceUpgrade used to carry a second copy of these numbers that
        /// had drifted (mud at 96 m against this table's 6 m, every normalScale and
        /// smoothness different), so running RepaintTerrainSurfaces silently reverted
        /// tuning. Both paths now read this table. Do not fork it again.
        /// </summary>
        internal enum SurfaceFamily
        {
            BaseGround,
            MacroVisual,
            Cliff,
            WornGround,
        }

        internal readonly struct LayerDef
        {
            internal readonly string slug;
            internal readonly float tile;          // world metres per texture repeat
            internal readonly Color fallback;      // solid colour when the source is absent
            internal readonly Vector2 offset;      // decorrelates layers that share landmarks
            internal readonly float normalScale;
            internal readonly float smoothness;
            internal readonly Vector4 remapMax;    // remapMin is always zero: this multiplies
            // Optional distinct asset key. Lets two layers draw from the SAME texture slug
            // at different tiles without colliding on Layer_{slug}.asset — e.g. the macro
            // layer reusing the base rock at 512 m. Null → the asset is named for the slug.
            internal readonly string assetKey;
            internal readonly SurfaceFamily surfaceFamily;
            internal readonly float maxSurfaceLift;

            internal LayerDef(string slug, float tile, Color fallback, Vector2 offset,
                              float normalScale, float smoothness, Vector4 remapMax,
                              SurfaceFamily surfaceFamily, float maxSurfaceLift,
                              string assetKey = null)
            {
                this.slug = slug; this.tile = tile; this.fallback = fallback;
                this.offset = offset; this.normalScale = normalScale;
                this.smoothness = smoothness; this.remapMax = remapMax;
                this.assetKey = assetKey;
                this.surfaceFamily = surfaceFamily;
                this.maxSurfaceLift = maxSurfaceLift;
            }

            /// <summary>Unique per-layer asset/name — the slug unless an assetKey overrides it.</summary>
            internal string AssetName => "Layer_" + (assetKey ?? slug);
        }

        /// <summary>
        /// Array order defines alphamap channel order. Mossy/green rock set: rock-with-
        /// vegetation ground, an aerial macro layer that kills detail tiling at distance,
        /// true cliff faces, and one merged worn-ground layer (path + scree + aprons).
        ///
        /// KEEP THIS AT 4. Unity packs 4 layers per RGBA control texture, so a 5th layer
        /// adds a second control texture and the terrain — the largest surface in frame —
        /// renders in two passes instead of one. Measured on this map: gravel_road and
        /// dirt_aerial_02 carried 0.26% and 0.23% of total splat weight while costing
        /// that entire second pass.
        ///
        /// Tile sizes are deliberately non-harmonic (26 / 512 / 112 / 9) so no two layers
        /// realign into a visible shared period.
        /// </summary>
        static readonly LayerDef[] LayerDefs =
        {
            // Base cover. Green with embedded stone, so the displacement pass reads as
            // rock under moss rather than as lumpy grass.
            new LayerDef("rocky_terrain_02", 26f, new Color(0.34f, 0.42f, 0.26f),
                new Vector2(7.3f, 13.7f), 1.18f, 0.07f, new Vector4(0.62f, 0.80f, 0.55f, 1f),
                SurfaceFamily.BaseGround, 1.10f),
            // Macro. Rides everywhere the base cover lives; its whole job is to break the
            // detail layer's repeat at distance, which is why it is 512 m.
            //
            // Was aerial_grass_rock — an acid-green moss shot through with big patches of
            // pale grey dirt. At 512 m those pale patches ballooned into smooth milky
            // blobs that no remap could rescue. Now it reuses the BASE rock texture
            // (rocky_terrain_02) at macro scale: same clean green-with-stone palette, no
            // pale dirt, still breaks the repeat because 512 m ≠ 26 m. assetKey keeps it a
            // distinct TerrainLayer asset from the base's own Layer_rocky_terrain_02.
            new LayerDef("rocky_terrain_02", 512f, new Color(0.30f, 0.40f, 0.24f),
                new Vector2(173f, 289f), 0.55f, 0.06f, new Vector4(0.55f, 0.72f, 0.48f, 1f),
                SurfaceFamily.MacroVisual, 0f,
                assetKey: "rocky_terrain_02_macro"),
            // Cliffs. The ONLY true vertical rock-face scan in the set — every Poly Haven
            // aerial_* source is shot top-down and smears on a vertical face even through
            // triplanar. This layer is also the one TarsiegeTriplanarAlbedo re-projects
            // and the one carrying the large displacement amplitude. Its 112 m tile is
            // load-bearing: _TriplanarScale is derived from it.
            new LayerDef("rock_face_03", 112f, new Color(0.25f, 0.24f, 0.24f),
                new Vector2(41.9f, 17.1f), 1.35f, 0.15f, new Vector4(0.48f, 0.60f, 0.44f, 1f),
                SurfaceFamily.Cliff, 62f),
            // Worn ground: valley path, scree and base aprons resolve here. Was
            // grass_path_2 — a pale dusty gravel that read as a milky, characterless wash
            // across every base apron. Swapped for aerial_rocks_04: a top-down capture of
            // mossy rock with exposed shelves and embedded boulders, so the aprons and
            // scree read as living rock, not dead gravel. Top-down is the RIGHT projection
            // for flat ground (the cliff scan only works on vertical faces).
            //
            // 90 m tile — deliberately large, and the biggest of the ground layers. Tile
            // size must track FEATURE size: this texture's shelves/boulders are big, so a
            // big tile renders them at believable outcrop scale (~14-22 m) and hides the
            // repeat. A small tile would mince the same rocks into busy noise. This is the
            // OPPOSITE case to the old 9 m grass gravel, whose features were fine — same
            // reasoning, inverted. Normals decisive, smoothness low: it is rock.
            new LayerDef("aerial_rocks_04", 90f, new Color(0.30f, 0.34f, 0.24f),
                new Vector2(29.7f, 53.2f), 1.30f, 0.05f, new Vector4(0.70f, 0.80f, 0.58f, 1f),
                SurfaceFamily.WornGround, 2.00f),
        };

        /// <summary>
        /// Index of the cliff layer. Named because three separate things key off it:
        /// the shader's _TriplanarScale, TerrainSurfaceForge's displacement amplitude,
        /// and its RidgeLayers membership.
        /// </summary>
        internal const int RockLayer = 2;

        /// <summary>
        /// Diagnostic mode: paint the cliff scan over the entire map and drive the ground
        /// from the cliff's own depth map, so the successful cliff treatment can be judged
        /// on flat ground. Env-gated rather than a config edit because it destroys the
        /// green palette by design — it is an experiment, not a look.
        /// </summary>
        internal static bool RockProof =>
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TARSIEGE_ROCK_PROOF"));

        /// <summary>
        /// Terrain edge length in metres. Exposed because the shader's parallax depth is
        /// expressed in terrain UV — metres over this — and hardcoding 4096 in
        /// MaterialForge would be a fourth copy of a number that already drifted once.
        /// </summary>
        internal static float WorldSize => Size;

        internal static int LayerCount => LayerDefs.Length;
        internal static string LayerSlug(int i) => LayerDefs[i].slug;
        internal static float LayerTile(int i) => LayerDefs[i].tile;
        internal static LayerDef LayerDefinition(int i) => LayerDefs[i];
        /// <summary>Per-layer TerrainLayer asset name (distinct even when the slug repeats).</summary>
        internal static string LayerAssetName(int i) => LayerDefs[i].AssetName;

        /// <summary>
        /// Canonical description of every setting and source file that makes the approved
        /// texture-driven microrelief. TerrainMicroreliefGuard fingerprints this string;
        /// changing any physical layer, UV, source image, sampling rule, cap, or terrain
        /// resolution invalidates approval before a forge can touch TerrainData.
        /// </summary>
        internal static string CurrentMicroreliefPolicyDescriptor()
        {
            var text = new StringBuilder(2048);
            // The two base-ground layers intentionally share source maps. Hash each
            // physical file once per policy evaluation so guard checks stay cheap while
            // still detecting every byte-level source change.
            var sourceHashes = new Dictionary<string, string>(StringComparer.Ordinal);
            text.AppendLine("tarsiege-terrain-microrelief/v1");
            text.AppendFormat(CultureInfo.InvariantCulture,
                "terrain=macro:{0};height:{1};alpha:{2};size:{3:R};range:{4:R};seed:{5}\n",
                MacroHRes, HRes, ARes, Size, Height, Seed);
            text.AppendLine("exclusions=oriented-structure-footprints-v1;feather=4m");
            // The proof repaints and reshapes the whole map, so it must move the
            // fingerprint — otherwise an env var silently rewrites approved terrain.
            text.AppendLine("rockProof=" + (RockProof ? "true" : "false"));
            text.AppendLine(TerrainSurfaceForge.CurrentPolicyDescriptor());

            for (int i = 0; i < LayerDefs.Length; i++)
            {
                LayerDef layer = LayerDefs[i];
                text.AppendFormat(CultureInfo.InvariantCulture,
                    "layer:{0};family:{1};slug:{2};asset:{3};tile:{4:R};offset:{5:R},{6:R};lift:{7:R}\n",
                    i, layer.surfaceFamily, layer.slug, layer.AssetName, layer.tile,
                    layer.offset.x, layer.offset.y, layer.maxSurfaceLift);
                AppendSourceFingerprint(text, sourceHashes, layer.slug, "_diff.jpg", "_diff.png");
                AppendSourceFingerprint(text, sourceHashes, layer.slug, "_nor.png", null);
                AppendSourceFingerprint(text, sourceHashes, layer.slug, "_disp.png", null);
            }
            return text.ToString();
        }

        static void AppendSourceFingerprint(StringBuilder text,
                                            Dictionary<string, string> sourceHashes,
                                            string slug,
                                            string preferredSuffix, string fallbackSuffix)
        {
            string path = TerrainTextures.Resolve(slug, preferredSuffix);
            if (path == null && fallbackSuffix != null)
                path = TerrainTextures.Resolve(slug, fallbackSuffix);
            string hash = "missing";
            if (path != null && !sourceHashes.TryGetValue(path, out hash))
            {
                hash = FileSha256(Forge.ToAbsolute(path));
                sourceHashes.Add(path, hash);
            }
            text.Append("source:").Append(slug).Append(':').Append(preferredSuffix)
                .Append(";path:").Append(path ?? "missing").Append(";sha256:")
                .Append(hash)
                .AppendLine();
        }

        static string FileSha256(string path)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(File.ReadAllBytes(path));
                var text = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) text.Append(hash[i].ToString("x2"));
                return text.ToString();
            }
        }

        /// <summary>
        /// Applies every non-texture setting for a layer. Shared by CreateLayers (fresh
        /// assets) and TerrainSurfaceUpgrade (existing assets, in place).
        /// </summary>
        internal static void ApplyLayerSettings(TerrainLayer layer, int index)
        {
            LayerDef def = LayerDefs[index];
            layer.tileSize = new Vector2(def.tile, def.tile);
            layer.tileOffset = def.offset;
            layer.normalScale = def.normalScale;
            layer.smoothness = def.smoothness;
            layer.diffuseRemapMin = Vector4.zero;
            layer.diffuseRemapMax = def.remapMax;
        }

        // Noise offsets derived once from the seed. APPEND ONLY: InitNoise draws these in
        // order from one seeded RNG, so inserting a field shifts every later offset and
        // silently regenerates the whole 4 km map.
        static Vector2[] _offsMain, _offsWarpX, _offsWarpY, _offsRidge, _offsSplat;
        static Vector2[] _offsProvince;
        static float[] _cumLen; static float _pathLen;
        static Vector2[] _activeValleyPath = ValleyPath;

        internal static void Run()
        {
            // This is intentionally first. A policy mismatch must abort before a new
            // TerrainData asset, AO bake, or scatter file can overwrite the approved map.
            TerrainMicroreliefGuard.RequireApprovedPolicy();
            TerrainMicroreliefGuard.MarkGenerationStarted();

            var authoring = AssetDatabase.LoadAssetAtPath<EnvironmentAuthoringProfile>(
                "Assets/Resources/Data/Presentation/EnvironmentAuthoring.asset");
            if (authoring != null && authoring.PrimaryRoute?.worldPoints?.Length >= 2)
                _activeValleyPath = authoring.PrimaryRoute.worldPoints;
            InitNoise();
            InitPolyline();

            Debug.Log("[Forge] TerrainForge: building heightmap...");
            float[,] macroHeights = BuildHeightmap();
            Debug.Log("[Forge] TerrainForge: thermal erosion...");
            ThermalErosion(macroHeights, 30);
            float[,] heights = UpsampleHeights(macroHeights, HRes);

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
            float[,] cavity = TerrainSurfaceForge.Run(
                td, Size, splat, LayerDefs, BuildReliefExclusions());
            heights = td.GetHeights(0, 0, HRes, HRes);

            Debug.Log("[Forge] TerrainForge: repainting splats over the new surface...");
            splat = PaintSplats(td, heights);
            // Vegetation gathers in the hollows the displacement just created; rock and
            // scree hold the ridges.
            TerrainSurfaceForge.BiasSplat(splat, cavity);
            td.SetAlphamaps(0, 0, splat);

            Debug.Log("[Forge] TerrainForge: baking terrain occlusion...");
            TerrainSurfaceForge.BakeOcclusion(td, Size);

            Debug.Log("[Forge] TerrainForge: painting grass details...");
            PaintDetails(td, splat);
            EditorUtility.SetDirty(td);

            WriteRockScatter(td);

            // Re-derive the terrain material from what this run just produced: the AO map
            // baked above, plus _TriplanarScale and _ParallaxAmplitude derived from
            // LayerDefs. ForgeMaterials runs BEFORE ForgeTerrain in the canonical chain,
            // so without this the material always trails one full forge behind — and the
            // documented workaround was "remember to run ForgeMaterials again afterwards",
            // which is precisely the manual step that gets forgotten. Chained here rather
            // than in Pipeline.cs because PipelineSteps bypasses Pipeline entirely.
            Debug.Log("[Forge] TerrainForge: re-deriving terrain material...");
            MaterialForge.CreateTerrainTriplanar();
            TerrainMicroreliefGuard.MarkGenerated();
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
            _offsProvince = Offsets(2); // last: see the APPEND ONLY note on the fields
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

        // ----------------------------------------------------------------- provinces

        /// <summary>
        /// Size of one geological province. Big enough that a player crosses two or three
        /// in a full traverse, small enough that a single sightline is rarely uniform.
        /// </summary>
        const float ProvinceCell = 700f;

        /// <summary>
        /// Domain warp applied before the cellular lookup. Without it province edges read
        /// as recognizably Voronoi — straight-ish segments meeting at vertices. This is
        /// the same trick BuildHeightmap uses on its base field.
        /// </summary>
        const float ProvinceWarp = 180f;

        /// <summary>
        /// How far from a cell border the two neighbouring provinces stay mixed, as a
        /// fraction of cell size. Wider reads as a gradient, narrower as a seam.
        /// </summary>
        const float ProvinceFeather = 0.22f;

        // Province cells use the existing Hash01(x, y, channel) further down this file —
        // same contract (seeded, channel-decorrelated, independent of RNG draw order), so
        // there is no reason for a second one.

        /// <summary>
        /// Cellular "which geology am I standing on" field.
        ///
        /// This replaces elevation as the source of large-scale variety. Elevation bands
        /// paint contour stripes — the same material at the same height all the way round
        /// every hill — which is precisely the flat, repetitive read this is fixing. FBM
        /// alone is not a substitute either: it produces soft blobs, whereas real geology
        /// changes in REGIONS with definite boundaries. A cellular field gives regions;
        /// the domain warp keeps their edges from looking constructed.
        ///
        /// Returns three biases in -1..+1, each interpolated between the two nearest
        /// provinces so crossing a border is gradual and needs no separate feather pass.
        /// </summary>
        static void ProvinceMix(float x, float z,
                                out float rockBias, out float wornBias, out float macroBias)
        {
            // Warp the lookup, not the output: bending the space the cells live in keeps
            // cells convex in warped space while their borders wander in world space.
            float wx = x + (Fbm(x, z, 900f, _offsProvince) - 0.5f) * 2f * ProvinceWarp;
            float wz = z + (Fbm(x + 4210f, z - 1730f, 900f, _offsProvince) - 0.5f) * 2f * ProvinceWarp;

            float gx = wx / ProvinceCell, gz = wz / ProvinceCell;
            int bx = Mathf.FloorToInt(gx), bz = Mathf.FloorToInt(gz);

            // Nearest and second-nearest jittered feature points over the 3x3 neighbourhood.
            float f1 = float.MaxValue, f2 = float.MaxValue;
            int c1x = bx, c1z = bz, c2x = bx, c2z = bz;
            for (int oz = -1; oz <= 1; oz++)
            {
                for (int ox = -1; ox <= 1; ox++)
                {
                    int cx = bx + ox, cz = bz + oz;
                    float px = cx + Hash01(cx, cz, 1);
                    float pz = cz + Hash01(cx, cz, 2);
                    float dx = px - gx, dz = pz - gz;
                    float d = dx * dx + dz * dz;
                    if (d < f1)
                    {
                        f2 = f1; c2x = c1x; c2z = c1z;
                        f1 = d; c1x = cx; c1z = cz;
                    }
                    else if (d < f2) { f2 = d; c2x = cx; c2z = cz; }
                }
            }
            f1 = Mathf.Sqrt(f1); f2 = Mathf.Sqrt(f2);

            // t = 0 on the border between the two cells, 1 deep inside the nearest one.
            float t = Smooth(0f, ProvinceFeather, f2 - f1);

            Bias(c1x, c1z, out float r1, out float w1, out float m1);
            Bias(c2x, c2z, out float r2, out float w2, out float m2);
            rockBias = Mathf.Lerp((r1 + r2) * 0.5f, r1, t);
            wornBias = Mathf.Lerp((w1 + w2) * 0.5f, w1, t);
            macroBias = Mathf.Lerp((m1 + m2) * 0.5f, m1, t);

            static void Bias(int cx, int cz, out float rock, out float worn, out float macro)
            {
                rock = Hash01(cx, cz, 11) * 2f - 1f;
                worn = Hash01(cx, cz, 23) * 2f - 1f;
                macro = Hash01(cx, cz, 37) * 2f - 1f;
            }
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
            var h = new float[MacroHRes, MacroHRes];
            float half = Size * 0.5f;

            for (int iy = 0; iy < MacroHRes; iy++)
            {
                float z = iy / (float)(MacroHRes - 1) * Size;
                for (int ix = 0; ix < MacroHRes; ix++)
                {
                    float x = ix / (float)(MacroHRes - 1) * Size;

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
            int res = h.GetLength(0);
            var delta = new float[res, res];

            for (int it = 0; it < iterations; it++)
            {
                Array.Clear(delta, 0, delta.Length);
                for (int iy = 1; iy < res - 1; iy++)
                {
                    for (int ix = 1; ix < res - 1; ix++)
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
                for (int iy = 0; iy < res; iy++)
                    for (int ix = 0; ix < res; ix++)
                        h[iy, ix] += delta[iy, ix];
            }
        }

        /// <summary>
        /// Resamples the proven 2 m macro terrain onto the 1 m surface grid. Sampling
        /// exactly at every other destination post reproduces the source bit-for-bit;
        /// the inserted posts are only interpolation, so increasing the TerrainData
        /// resolution cannot redesign the valley or alter the erosion result.
        /// </summary>
        internal static float[,] UpsampleHeights(float[,] source, int destinationResolution)
        {
            int srcRes = source.GetLength(0);
            if (source.GetLength(1) != srcRes)
                throw new ArgumentException("Height source must be square.", nameof(source));
            if (destinationResolution < 2)
                throw new ArgumentOutOfRangeException(nameof(destinationResolution));

            var result = new float[destinationResolution, destinationResolution];
            float ratio = (srcRes - 1f) / (destinationResolution - 1f);
            for (int z = 0; z < destinationResolution; z++)
            {
                float fz = z * ratio;
                int z0 = Mathf.FloorToInt(fz);
                int z1 = Mathf.Min(z0 + 1, srcRes - 1);
                float tz = fz - z0;
                for (int x = 0; x < destinationResolution; x++)
                {
                    float fx = x * ratio;
                    int x0 = Mathf.FloorToInt(fx);
                    int x1 = Mathf.Min(x0 + 1, srcRes - 1);
                    float tx = fx - x0;
                    float a = Mathf.Lerp(source[z0, x0], source[z0, x1], tx);
                    float b = Mathf.Lerp(source[z1, x0], source[z1, x1], tx);
                    result[z, x] = Mathf.Lerp(a, b, tz);
                }
            }
            return result;
        }

        static TerrainSurfaceForge.ReliefExclusion[] BuildReliefExclusions()
        {
            var exclusions = new List<TerrainSurfaceForge.ReliefExclusion>();
            AddBaseReliefExclusions(exclusions, SiteA, SiteB, true);
            AddBaseReliefExclusions(exclusions, SiteB, SiteA, false);
            return exclusions.ToArray();
        }

        static void AddBaseReliefExclusions(
            List<TerrainSurfaceForge.ReliefExclusion> dst,
            Vector2 site, Vector2 toward, bool alpha)
        {
            Vector2 forward = (toward - site).normalized;
            Vector2 right = new Vector2(forward.y, -forward.x);

            Vector2 At(float r, float f) => site + right * r + forward * f;
            void Box(float r, float f, float halfR, float halfF) => dst.Add(
                TerrainSurfaceForge.ReliefExclusion.Box(
                    At(r, f), right, new Vector2(halfR, halfF), 4f));

            // Shared 96x64 halls and the 76 m diameter foundation disc.
            Box(0f, alpha ? 0f : 8f, 52f, 36f);
            Box(0f, 0f, 40f, 40f);

            if (alpha)
            {
                // Vehicle bay, inventory pads and their immediate spawn/door clearance.
                Box(55f, -16f, 14f, 22f);
                Box(-12f, -20f, 5f, 5f);
                Box(12f, -20f, 5f, 5f);
                Box(58f, -15f, 17f, 18f);
                Box(0f, 76f, 12f, 18f); // main gate approach
                dst.Add(TerrainSurfaceForge.ReliefExclusion.Ring(site, 91f, 99f, 4f));
            }
            else
            {
                // Beta's flanking bastions, rear spawns/inventory, and gate wall pair.
                Box(-34f, -10f, 28f, 20f);
                Box(34f, -10f, 28f, 20f);
                Box(0f, 58f, 28f, 14f);
                Box(0f, 46f, 7f, 7f);
                Box(0f, -45f, 14f, 8f);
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
                string slug = LayerDefs[i].slug;

                // Resolved per FILE across both texture roots, never per folder: a slug
                // may hold its colour under one root and its depth under the other, and
                // assuming one folder is what silently reduced three of four layers to
                // luminance-as-height. See TerrainTextures.
                string diffPath = TerrainTextures.Resolve(slug, "_diff.jpg")
                               ?? TerrainTextures.Resolve(slug, "_diff.png");
                var diff = diffPath != null
                    ? AssetDatabase.LoadAssetAtPath<Texture2D>(diffPath) : null;
                if (diff == null)
                {
                    // Solid-color fallback so the terrain always renders.
                    string fbPath = TerrainTextures.PrimaryDir(slug) + slug + "_fallback.png";
                    if (AssetDatabase.LoadAssetAtPath<Texture2D>(fbPath) == null)
                        Forge.WritePngAndImport(fbPath, Forge.SolidTexture(LayerDefs[i].fallback));
                    diff = AssetDatabase.LoadAssetAtPath<Texture2D>(fbPath);
                    Debug.LogWarning("[Forge] Terrain layer '" + slug + "' missing diffuse; using fallback.");
                }
                string norPath = TerrainTextures.Resolve(slug, "_nor.png");
                var nor = norPath != null
                    ? AssetDatabase.LoadAssetAtPath<Texture2D>(norPath) : null;

                // Asset name is the layer's AssetName, NOT the slug — so a second layer
                // reusing the same texture (the macro reusing base rock) gets its own asset.
                string assetName = LayerDefs[i].AssetName;
                var layer = new TerrainLayer
                {
                    name = assetName,
                    diffuseTexture = diff,
                    normalMapTexture = nor,                     // null tolerated
                    maskMapTexture = GetOrBakeTerrainMask(slug), // null tolerated
                };
                // Tiling, relief and colour remap all come from LayerDefs — the same
                // call TerrainSurfaceUpgrade makes, so the two can never disagree.
                ApplyLayerSettings(layer, i);
                layers[i] = Forge.CreateAsset(layer, "Assets/Settings/" + assetName + ".asset");
            }
            return layers;
        }

        /// <summary>
        /// Bake the URP TerrainLit mask map from PolyHaven sources. TerrainLit
        /// channel layout differs from Lit: R=metallic(arm.B), G=AO(arm.R),
        /// B=HEIGHT (drives height-based layer blending AND the shader's parallax
        /// pass; _disp map, else diffuse luminance approximation), A=smoothness(1-arm.G).
        /// Written as *_tmask.png ("_mask" suffix imports linear via the texture
        /// postprocessor).
        ///
        /// Each source is resolved independently across both texture roots. Resolving
        /// the folder once and appending suffixes is what made three of four layers fall
        /// through to the luminance path while reporting success.
        /// </summary>
        static Texture2D GetOrBakeTerrainMask(string slug)
        {
            string armPath = TerrainTextures.Resolve(slug, "_arm.png");
            if (armPath == null) return null;
            string maskPath = TerrainTextures.PrimaryDir(slug) + slug + "_tmask.png";

            Texture2D arm = null, disp = null, diffTex = null, baked = null;
            try
            {
                arm = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                if (!arm.LoadImage(File.ReadAllBytes(Forge.ToAbsolute(armPath)))) return null;

                string dispPath = TerrainTextures.Resolve(slug, "_disp.png");
                if (dispPath != null)
                {
                    disp = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                    if (!disp.LoadImage(File.ReadAllBytes(Forge.ToAbsolute(dispPath)))) disp = null;
                }
                string diffPath = disp == null
                    ? (TerrainTextures.Resolve(slug, "_diff.jpg")
                       ?? TerrainTextures.Resolve(slug, "_diff.png"))
                    : null;
                if (diffPath != null)
                {
                    Debug.LogWarning("[Forge] Terrain layer '" + slug + "' has no _disp.png; " +
                                     "mask height falls back to diffuse luminance. Height blending " +
                                     "and parallax will be weak here — run Pipeline.FetchAssets.");
                    diffTex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                    if (!diffTex.LoadImage(File.ReadAllBytes(Forge.ToAbsolute(diffPath)))) diffTex = null;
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
            int hres = heights.GetLength(0);
            float hScale = (hres - 1) / (float)(ARes - 1);

            for (int iy = 0; iy < ARes; iy++)
            {
                float nz = iy / (float)(ARes - 1);
                float z = nz * Size;
                for (int ix = 0; ix < ARes; ix++)
                {
                    float nx = ix / (float)(ARes - 1);
                    float x = nx * Size;

                    int hy = Mathf.Clamp(Mathf.RoundToInt(iy * hScale), 1, hres - 2);
                    int hx = Mathf.Clamp(Mathf.RoundToInt(ix * hScale), 1, hres - 2);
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

                    // Which geology this region is made of. Supplies the large-scale
                    // variety that elevation banding used to (badly): elevation paints the
                    // same material at the same height around every hill, which is the
                    // contour-stripe read this replaces.
                    ProvinceMix(x, z, out float provRock, out float provWorn, out float provMacro);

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
                    // rockEdge is ADDED to the slope thresholds, so negative = rock starts
                    // earlier. A rocky province therefore subtracts: its hillsides break
                    // into cliff at a shallower angle than a vegetated province's do.
                    float rockEdge = 5.5f * (boundaryNoise * 2f - 1f)
                                   + 3.0f * (patchNoise * 2f - 1f)
                                   - 6.0f * provRock;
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
                    // Some provinces shed scree freely, others hold vegetation on the
                    // same slope. Half a decade of weathering difference, one multiply.
                    wMud *= Mathf.Clamp01(1f + 0.55f * provWorn);
                    // gravel_road: ONLY the narrow worn path along the valley spine.
                    float wPath = 1f - Smooth(14f, 30f, d);
                    float wGravel = 1.2f * wPath;
                    wGravel *= 1f - Smooth(10f, 16f, slope);
                    // dirt: worn aprons around the base plateaus + sparse sun-facing
                    // dirt patches on gentle low slopes (Tribes hillside breakup).
                    float wApron = 1f - Smooth(55f, 105f, dSite);
                    // Sun-facing worn patches on gentle ground. The elevation gate this
                    // used to carry (thin them out above 0.32-0.45 height) is gone with
                    // the rest of the elevation banding; province worn-bias decides
                    // instead, so patches cluster by region rather than by altitude.
                    float wDirtPatch = 0.18f * facing
                        * Mathf.Clamp01(0.55f + 0.75f * provWorn)
                        * Smooth(3f, 7f, slope) * (1f - Smooth(16f, 22f, slope))
                        * Smooth(0.52f, 0.62f, patchNoise);
                    float wDirt = Mathf.Max(2.5f * wApron * (1f - Smooth(10f, 16f, slope)),
                                            wDirtPatch);
                    // Base cover: the default, ~65-90% weight, yielding on steep rock.
                    // Was Lerp(0.85, 0.70, Smooth(0.35, 0.65, hf)) — thinner cover the
                    // higher you stood, i.e. a snowline without snow, and the single
                    // biggest contributor to every hill reading the same as every other.
                    float wGrass = Mathf.Clamp(0.78f - 0.16f * provRock + 0.06f * provMacro,
                                               0.35f, 0.95f);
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
                    // The macro layer rides along everywhere the base cover lives; its job
                    // is killing detail tiling at distance. Its weight used to rise with
                    // altitude, which stacked a second contour band on top of the first.
                    // Province + patch noise now drive it, so the mix varies across a
                    // sightline instead of up a hillside.
                    float wGrassMacro = (0.55f + 0.30f * provMacro
                                       + 0.35f * (patchNoise - 0.5f)) * wGrass;
                    if (wGrassMacro < 0.04f) wGrassMacro = 0.04f;

                    var w = new float[NLayers];
                    w[0] = wGrass;
                    w[1] = wGrassMacro;
                    w[2] = wRockFace;
                    // Worn ground is one channel: scree, valley path and base aprons all
                    // resolve to the same layer so the terrain stays 4-layer and therefore
                    // single-pass. See LayerDefs.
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

                    if (RockProof)
                    {
                        // Diagnostic: the whole map wears the cliff scan. This answers one
                        // question and only one — whether the cliff READ survives on ground
                        // that is not vertical — so it deliberately discards the painted
                        // geology rather than blending with it.
                        for (int l = 0; l < NLayers; l++)
                            map[iy, ix, l] = l == RockLayer ? 1f : 0f;
                    }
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
