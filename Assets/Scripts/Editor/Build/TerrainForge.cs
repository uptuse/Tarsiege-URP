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
        internal const int HRes = 2049;  // heightmap resolution
        const int ARes = 1024;           // alphamap resolution
        const int NLayers = 4;           // MUST stay 4 — see LayerDefs (single-pass terrain)
        internal const float Size = 4096f;   // meters
        internal const float Height = 600f;  // meters (height range)
        internal const string TerrainPath = "Assets/Settings/TarsiegeTerrain.asset";
        internal const string EcologyPath = "Assets/Settings/TarsiegeTerrainEcology.png";
        const int EcologyResolution = 512;
        const string ScatterPath = "Assets/Settings/rock_scatter.json";

        /// <summary>
        /// Droplets cast by <see cref="HydraulicErosion"/>. <b>OFF (0) — measured regression,
        /// not an untried idea.</b>
        ///
        /// Three forge runs were captured and compared on the same bookmarks: 420k droplets,
        /// 420k with an added valley guard, and 0 droplets. What the pass DOES do is measured
        /// and good — site protection is exact (both plateaus pinned at 180.00 / 239.99 m with
        /// 0.00 m deviation anywhere in a 60 m ring) and it barely touches the ski surface
        /// (pump band 26-47 deg: 11.8% on vs 11.9% off).
        ///
        /// It is off because the run that surfaced a visible regression — the mid-field rock
        /// ridge flattening into a bare worn-ground channel — reproduced IDENTICALLY at zero
        /// droplets. Erosion was not the cause and never was. The change came from re-running
        /// ForgeTerrain at all, against a file that was then mid-revert: the terrain it
        /// generated was not the terrain on disk, so no terrain experiment could be attributed
        /// to its own change.
        ///
        /// That revert has since landed and the heightmap is pinned by TerrainLookTests, so a
        /// re-forge is attributable again — the pin is what says whether the map moved.
        /// The erosion is therefore unproven rather than rejected, and the flow map it produces
        /// is still the right replacement for BroadConcavity in BakeEcology. Re-enabling it
        /// MOVES THE HEIGHTMAP, which is the collider: it re-blesses the pin and is a gameplay
        /// change, not a look change. Do it as its own reviewed lane, never drive-by.
        /// </summary>
        const int HydraulicDroplets = 0;

        /// <summary>
        /// Flow accumulation from the last <see cref="HydraulicErosion"/> run, at heightmap
        /// resolution. Static rather than threaded through PaintSplats/BakeEcology so the
        /// erosion change stays a small, reviewable diff.
        /// Null until erosion has run; every consumer must treat null as "no flow data".
        /// </summary>
        static float[,] _flowMap;

        internal static readonly Vector2 SiteA = new Vector2(900f, 1000f);   // player plateau (h = 0.30)
        internal static readonly Vector2 SiteB = new Vector2(3200f, 3100f);  // hostile plateau (h = 0.40)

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

            internal LayerDef(string slug, float tile, Color fallback, Vector2 offset,
                              float normalScale, float smoothness, Vector4 remapMax,
                              string assetKey = null)
            {
                this.slug = slug; this.tile = tile; this.fallback = fallback;
                this.offset = offset; this.normalScale = normalScale;
                this.smoothness = smoothness; this.remapMax = remapMax;
                this.assetKey = assetKey;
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
        /// Tile sizes are deliberately non-harmonic (26 / 38 / 112 / 90) so no two layers
        /// realign into a visible shared period.
        /// </summary>
        static readonly LayerDef[] LayerDefs =
        {
            // Base cover. Green with embedded stone, so the displacement pass reads as
            // rock under moss rather than as lumpy grass.
            new LayerDef("rocky_terrain_02", 26f, new Color(0.34f, 0.39f, 0.27f),
                new Vector2(7.3f, 13.7f), 1.18f, 0.07f, new Vector4(0.66f, 0.72f, 0.54f, 1f)),
            // Dry mineral soil. This replaces the 512 m duplicate-rock layer, which was
            // being asked to provide both macro hue and physical relief. Macro variation
            // now comes from the ecology map; this slot supplies a genuinely distinct
            // close/mid-frequency material without a second terrain pass.
            new LayerDef("dirt_floor", 38f, new Color(0.46f, 0.39f, 0.29f),
                new Vector2(19.3f, 31.7f), 0.92f, 0.04f, new Vector4(0.55f, 0.49f, 0.42f, 1f)),
            // Cliffs. The ONLY true vertical rock-face scan in the set — every Poly Haven
            // aerial_* source is shot top-down and smears on a vertical face even through
            // triplanar. This layer is also the one TarsiegeTriplanarAlbedo re-projects
            // and the one carrying the large displacement amplitude. Its 112 m tile is
            // load-bearing: _TriplanarScale is derived from it.
            new LayerDef("rock_face_03", 112f, new Color(0.31f, 0.31f, 0.30f),
                new Vector2(41.9f, 17.1f), 1.35f, 0.12f, new Vector4(0.58f, 0.58f, 0.55f, 1f)),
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
            new LayerDef("aerial_rocks_04", 90f, new Color(0.38f, 0.31f, 0.25f),
                new Vector2(29.7f, 53.2f), 1.30f, 0.04f, new Vector4(0.68f, 0.54f, 0.42f, 1f)),
        };

        /// <summary>
        /// One material a role may resolve to, and the conditions under which it does.
        ///
        /// <paramref name="slice"/> indexes <see cref="TerrainLayerArrayForge.Palette"/>, i.e. the
        /// slice in the packed Texture2DArrays. <paramref name="share"/> is its relative pull
        /// inside the cluster noise — not a probability, a width on the 0-1 cluster axis.
        /// </summary>
        internal readonly struct RoleMaterial
        {
            internal readonly int slice;
            internal readonly float share;
            internal readonly float minAlt, maxAlt;   // normalised terrain height gate

            internal RoleMaterial(int slice, float share, float minAlt = -1f, float maxAlt = 2f)
            {
                this.slice = slice; this.share = share;
                this.minAlt = minAlt; this.maxAlt = maxAlt;
            }
        }

        /// <summary>
        /// Which materials may fill each ROLE, and where.
        ///
        /// This is the whole point of the texture array. The four splat channels remain roles —
        /// base cover, dry soil, rock face, worn ground — so every placement rule, the grass
        /// gate and the displacement amplitudes keep working unchanged. What changes is that a
        /// role is no longer welded to one material.
        ///
        /// Two jobs are being done here at once, and they are different:
        ///
        /// 1. ALTITUDE tells a story. Snow above the line, moss and lichen on damp high rock.
        ///    That is new information: across 600 m of vertical range the ground currently says
        ///    nothing about height.
        ///
        /// 2. CLUSTERS kill the repeat. Several materials of the SAME family inside one role,
        ///    selected by a noise whose scale is unrelated to any tile size, so the eye cannot
        ///    lock onto a period. This is why the palette carries four rocky-ground variants and
        ///    a yellow cliff rather than six more distinct families — same-family variety is the
        ///    raw material for anti-tiling, and distinct families cannot do this job.
        ///
        /// Note what this does NOT fix: a material still repeats at its own tile size wherever it
        /// is selected. Clusters break the pattern BETWEEN regions; within-material repeat needs
        /// a second sampling scale in the shader. Both are required before "no visible pattern"
        /// is honest.
        /// </summary>
        /// <remarks>
        /// 2026-09-01 curation pass, judged against the fixed-EV capture sweep. The first
        /// 21-slice cut produced brown-on-brown sludge, and the captures + measured slice
        /// stats said exactly why:
        ///
        ///   · grass_medium_01 averages #050402 — near BLACK — and covered ~7% of the map
        ///     as illegible murk. Removed from selection (it stays packed in the array).
        ///     Grass tufts survive: the habitat gate also accepts slices 6 and 8.
        ///   · dirt_floor averages #B58A62, ~2 stops brighter than the #514F1E base cover
        ///     it abuts, so every soil patch read as an alien salmon blotch. Demoted to a
        ///     bounded mid-band accent; the value-matched dirt_aerial_02 (#816243) carries
        ///     the soil role instead.
        ///   · The map's altitude mass sits at 0.2–0.7, so the 0.78 cliff-snow gate sat
        ///     above the ENTIRE terrain and roles 1/3 had no altitude story at all: brown
        ///     dirt ran to the summits. There is now ONE snowline — 0.62 (~372 m) — and
        ///     every role turns white above it.
        ///   · gravel_road (6 m tile) and rocky_terrain minced the worn-ground role into
        ///     busy noise at speed. Retired; gray scree + rocks_ground read calmer.
        ///
        /// Band structure, bottom to top: valley greens (grass_rock + leaf litter, mud in
        /// the damp), an olive moss-stone mid-band with restrained dirt accents, a grey
        /// talus/lichen transition, then snow on every role. Variety now lives WITHIN each
        /// band (value-matched families), not as cross-band colour collisions.
        /// </remarks>
        static readonly RoleMaterial[][] RoleClusters =
        {
            // Role 0 — base cover. Greens low, olive stone mid, snow high.
            new[]
            {
                new RoleMaterial(6, 1.00f, maxAlt: 0.58f),   // aerial_grass_rock, valley workhorse
                new RoleMaterial(8, 0.45f, maxAlt: 0.45f),   // forrest_ground_01, low + sheltered
                // minAlt 0.42, raised from 0.35 (2026-09-01): its 26 m tile stamped a legible
                // stone-cluster grid across the wet valley basin, where the macro-variation
                // camouflage is value-crushed. The 140 m aerial_grass_rock owns the floor instead.
                new RoleMaterial(0, 0.90f, minAlt: 0.42f, maxAlt: 0.68f), // rocky_terrain_02, mid-band
                new RoleMaterial(15, 1.40f, minAlt: 0.62f),  // snow_01, clean cover above the line
                new RoleMaterial(4, 0.80f, minAlt: 0.70f),   // snow_02, trampled, higher still
            },
            // Role 1 — dry mineral soil. Mid-value browns; the pale dirts are bounded accents.
            new[]
            {
                new RoleMaterial(10, 1.00f, maxAlt: 0.62f),  // dirt_aerial_02, value-matched workhorse
                new RoleMaterial(9, 0.45f, maxAlt: 0.38f),   // brown_mud_leaves_01, low damp accent
                new RoleMaterial(1, 0.55f, minAlt: 0.30f, maxAlt: 0.58f), // dirt_floor, pale accent
                new RoleMaterial(20, 0.35f, minAlt: 0.40f, maxAlt: 0.58f), // dry_ground_rocks, sparse
                new RoleMaterial(19, 0.60f, minAlt: 0.58f, maxAlt: 0.66f), // gray_rocks, talus verge
                new RoleMaterial(4, 1.00f, minAlt: 0.62f),   // snow_02, trampled above the line
            },
            // Role 2 — cliff face. The one place a wrong pick is obvious, so the original keeps
            // the largest share; rock_06's yellow stays a LOW-band accent so the high walls
            // read as one massif, and the summits frost like everything else.
            new[]
            {
                new RoleMaterial(2, 1.00f),                  // rock_face_03 (the original)
                new RoleMaterial(16, 0.40f, minAlt: 0.30f),  // lichen_rock, alpine
                new RoleMaterial(18, 0.45f, minAlt: 0.35f, maxAlt: 0.60f), // mossy_rock, damp mid
                new RoleMaterial(17, 0.35f, maxAlt: 0.55f),  // rock_06, yellow accent, low-mid only
                new RoleMaterial(5, 0.90f, minAlt: 0.64f),   // snow_field_aerial, frosted high walls
            },
            // Role 3 — worn ground: valley path, scree, base aprons. Calm scree family; the
            // fine gravels quilted at speed and are retired.
            new[]
            {
                // gray_rocks demoted 0.60 → 0.35 (2026-09-01): retiring the fine gravels
                // concentrated the path into it and its tile period emerged as a measured
                // 0.54-correlation grid on the valley floor. The 90 m aerial capture owns
                // the path; gray scree is the accent.
                new RoleMaterial(3, 1.00f),                  // aerial_rocks_04 (the original)
                new RoleMaterial(19, 0.35f),                 // gray_rocks, scree accent
                new RoleMaterial(13, 0.40f),                 // rocks_ground_02
                new RoleMaterial(4, 0.80f, minAlt: 0.64f),   // snow_02, trampled routes up high
            },
        };

        /// <summary>
        /// Cluster noise scale per role, in metres. Deliberately large, mutually non-harmonic, and
        /// unrelated to any layer tile size (26 / 38 / 112 / 90 m) — a cluster field that shared a
        /// period with the texture it selects would replace one visible pattern with a worse one.
        /// </summary>
        static readonly float[] ClusterScale = { 310f, 254f, 437f, 188f };

        /// <summary>
        /// Index of the cliff layer. Named because three separate things key off it:
        /// the shader's _TriplanarScale, TerrainSurfaceForge's displacement amplitude,
        /// and its RidgeLayers membership.
        /// </summary>
        internal const int RockLayer = 2;

        /// <summary>
        /// Terrain edge length in metres. Exposed because the shader's parallax depth is
        /// expressed in terrain UV — metres over this — and hardcoding 4096 in
        /// MaterialForge would be a fourth copy of a number that already drifted once.
        /// </summary>
        internal static float WorldSize => Size;

        internal static int LayerCount => LayerDefs.Length;
        internal static string LayerSlug(int i) => LayerDefs[i].slug;
        internal static float LayerTile(int i) => LayerDefs[i].tile;
        /// <summary>Per-layer TerrainLayer asset name (distinct even when the slug repeats).</summary>
        internal static string LayerAssetName(int i) => LayerDefs[i].AssetName;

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
        static Vector2[] _offsDetail; // grass clumping; drawn LAST, see the note above
        static float[] _cumLen; static float _pathLen;
        static Vector2[] _activeValleyPath = ValleyPath;

        /// <summary>
        /// The valley centreline this map is actually shaped around: the authored route from
        /// EnvironmentAuthoring when it exists, else the hardcoded <see cref="ValleyPath"/>.
        ///
        /// This is a shared resolver rather than an inline lookup because the two were allowed to
        /// drift: SceneForge.BuildSkiCourse still carries a hardcoded route byte-identical to the
        /// FALLBACK, so its practice gates were placed against a centreline the terrain no longer
        /// uses (control points up to 116.6 m apart; gates land 1-34 m off the authored axis, and
        /// gate 2 sits outside the authored 22 m visual corridor). Every consumer calls this.
        /// </summary>
        internal static Vector2[] ResolveValleyPath()
        {
            var authoring = AssetDatabase.LoadAssetAtPath<EnvironmentAuthoringProfile>(
                "Assets/Resources/Data/Presentation/EnvironmentAuthoring.asset");
            return authoring != null && authoring.PrimaryRoute?.worldPoints?.Length >= 2
                ? authoring.PrimaryRoute.worldPoints
                : ValleyPath;
        }

        internal static void Run()
        {
            _activeValleyPath = ResolveValleyPath();
            InitNoise();
            InitPolyline();

            Debug.Log("[Forge] TerrainForge: building heightmap...");
            float[,] heights = BuildHeightmap();
            Debug.Log("[Forge] TerrainForge: thermal erosion...");
            ThermalErosion(heights, 30);
            // Hydraulic AFTER thermal and BEFORE CreateTerrainData: it wants the slumped
            // surface to route over, and it must finish while this is still a plain float[,]
            // with no TerrainData, no collider and no splat derived from it. Running it later
            // would also leave the cavity field TerrainSurfaceForge returns stale.
            Debug.Log("[Forge] TerrainForge: hydraulic erosion...");
            HydraulicErosion(heights, HydraulicDroplets, out _flowMap);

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
            // Citadel collar BEFORE the surface pass: the splat derives from slope, so
            // carving first paints the collar as cliff rock with no extra work. A terrain
            // re-forge therefore re-applies the carve instead of silently eating it.
            CitadelCarveForge.Apply(td);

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

            // AFTER BiasSplat, so the selection is baked against final role weights and the
            // heights the surface pass actually produced. Roles are unchanged by this — it only
            // records WHICH material fills each role, which is what lifts the four-material
            // ceiling without touching a single placement rule.
            Debug.Log("[Forge] TerrainForge: selecting role materials...");
            PaintRoleMaterialIndices(td);

            Debug.Log("[Forge] TerrainForge: baking terrain occlusion...");
            TerrainSurfaceForge.BakeOcclusion(td, Size);

            Debug.Log("[Forge] TerrainForge: baking terrain ecology...");
            BakeEcology(td, cavity);

            // Rock placement is deterministic and baked too. Build it before grass so the
            // detail map can gather vegetation around rock feet without querying scene
            // GameObjects (ForgeScene has not been built yet in the canonical chain).
            RockScatterData rockScatter = WriteRockScatter(td);

            Debug.Log("[Forge] TerrainForge: painting grass details...");
            PaintDetails(td, splat, rockScatter);
            EditorUtility.SetDirty(td);

            // Re-derive the terrain material from what this run just produced: the AO map
            // baked above, plus _TriplanarScale and _ParallaxAmplitude derived from
            // LayerDefs. ForgeMaterials runs BEFORE ForgeTerrain in the canonical chain,
            // so without this the material always trails one full forge behind — and the
            // documented workaround was "remember to run ForgeMaterials again afterwards",
            // which is precisely the manual step that gets forgotten. Chained here rather
            // than in Pipeline.cs because PipelineSteps bypasses Pipeline entirely.
            Debug.Log("[Forge] TerrainForge: re-deriving terrain material...");
            MaterialForge.CreateTerrainTriplanar();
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
            _offsProvince = Offsets(2);
            _offsDetail = Offsets(3); // last: see the APPEND ONLY note on the fields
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

        /// <summary>
        /// Distance in metres to the authored ski line, or -1 when the polyline has not been
        /// initialised yet. Exists so <see cref="TerrainSurfaceForge"/> can keep crags off the
        /// capping route — that pass had site protection and nothing else, and it scales
        /// displacement linearly with rock share at LayerAmplitude 62.
        /// </summary>
        internal static float DistanceToValley(float x, float z)
        {
            if (_activeValleyPath == null || _activeValleyPath.Length < 2) return -1f;
            return DistToValley(x, z, out _);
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
                    // 0.55 -> 0.42 (330 m -> 252 m). The flanking walls were tall enough to
                    // dominate every sightline and to make the new central hills read as a
                    // trough between them; lowering the rim closes that gap from the top while
                    // the hills close it from below.
                    //
                    // RimGate cuts low passes through the wall at a few angles so the bowl is
                    // enterable at ground level instead of only over the top.
                    float rimGate = RimGate(x - half, z - half);
                    v += Ridged(x, z, 2500f, _offsRidge) * rimMask * rimGate * 0.42f;
                    // Shortening the ridge is not enough on its own: measured, it dropped the
                    // crest only 10 m, because most of the height at the wall is the BASE field
                    // (0.22 + 0.30*Fbm, i.e. 132-312 m) and the ridged term riding on top of it
                    // is comparatively thin out there. So also cut a floor through the pass —
                    // this is what turns "a slightly lower wall" into somewhere you can ski in.
                    float gateOpen = (1f - rimGate) / Mathf.Max(1e-3f, RimPassDepth);
                    v -= gateOpen * rimMask * RimPassCarve;

                    // Skiable hills. Placed AFTER the rim and BEFORE the valley carve so the
                    // trench still cuts down through them and the plateau clamp below still
                    // wins at both bases — i.e. every existing guarantee survives.
                    //
                    // Sized from PlayerMotor.SteepFactor, not by eye. That gate generates ZERO
                    // carve pump below 25.8 deg and saturates at 47.2 deg, and above 40 m/s
                    // only slopes past ~26 deg keep accelerating you at all. So a hill that
                    // does not reach 26 deg is scenery, not gameplay. For a sine field the
                    // peak slope is 2*pi*A/lambda, so A/lambda = tan(30deg)/2pi = 0.092 puts
                    // the steepest faces right in the middle of the pump band.
                    //
                    // Conservative by instruction: HillMask is zero near the valley, near both
                    // bases, and out in the glacial rim (already steep), so this only fills the
                    // flat mid-field that no route uses today.
                    float hill = HillField(x, z) * HillMask(x, z, rimMask);
                    v += hill;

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

        /// <summary>
        /// Droplet hydraulic erosion. Thermal erosion (above) only slumps material past the
        /// angle of repose, which is why the map reads uniform: every slope trends to the same
        /// angle and valleys neither branch nor converge. This carves — water picks a downhill
        /// path, lifts sediment where it runs fast over steep ground, and drops it where it
        /// slows. Out of it fall branching drainage, concave slope profiles and thinned ridges.
        ///
        /// It also returns a <b>flow accumulation</b> field for free, which is the real prize:
        /// <see cref="BakeEcology"/> currently fakes drainage with <see cref="BroadConcavity"/>,
        /// a static "is the land around me higher" test with no notion of upstream area — a long
        /// gully and a round pit read identically to it.
        ///
        /// <para><b>Two properties this terrain specifically requires.</b></para>
        /// <list type="number">
        /// <item><b>Brush-radius deposition, never point.</b> GroundProbe.SampleNormal averages
        /// raycasts at a 0.7 m radius — NARROWER than the 2 m heightmap post spacing — so a
        /// single-post spike is not smoothed away by the probe, it is felt underfoot as a
        /// catch. Erosion and deposition are therefore spread over a 3-post kernel.</item>
        /// <item><b>Site protection.</b> Neither BuildHeightmap nor ThermalErosion protects the
        /// bases; thermal gets away with it because the plateaus are dead flat so nothing
        /// exceeds talus. Water has no such courtesy — it will happily run across a flat
        /// plateau and cut a channel straight through a base. Protection is feathered over
        /// 300 m, wider than BuildHeightmap's 180-300 m clamp and TerrainSurfaceForge's
        /// 190-280 m guard, so it sits outside both.</item>
        /// </list>
        /// Deterministic: its own RNG stream, seeded off <see cref="Seed"/>, deliberately NOT
        /// drawn from InitNoise's generator — that sequence is append-only and consuming from
        /// it here would shift every later offset and regenerate the whole 4 km map.
        /// </summary>
        // ------------------------------------------------------------------- skiable hills

        /// <summary>
        /// Central hills are built out of the SAME part as the cliff behind both bases: a
        /// 4-octave ridged multifractal. The rim is <c>Ridged(x, z, 2500f, _offsRidge) * 0.55</c>
        /// — base scale 2500 m, amplitude 330 m, ratio A/lambda = 0.132 — and the reason it
        /// reads as cliff rather than swell is that ridged crests hold a steep face where a
        /// sine field only ever reaches its inflection.
        ///
        /// That ratio is not cosmetic, it is what clears two thresholds:
        /// <list type="bullet">
        /// <item>ThermalErosion's talus is 1.2 m over a 2 m post = <b>30.96 deg</b>, run 30
        /// iterations. It slumps anything steeper toward itself.</item>
        /// <item>PaintSplats starts rock weight at <b>33 deg</b> in a neutral province.</item>
        /// </list>
        /// The erosion threshold sits 2 deg BELOW the paint threshold, so a face has to be
        /// steep enough to survive slumping and still land past 33 deg. The previous sine
        /// field peaked at 36.4 deg with p90 at 28.4 — it lost that race, landed in the scree
        /// band (25-40 deg) and read as scree. Matching the rim's ratio is what wins it.
        /// </summary>
        // Tuned against the slope histogram, not derived. The rim's A/lambda = 0.132 is the
        // right ratio for a MOUNTAIN RANGE at 2500 m base scale, but Ridged() squares its
        // output (line ~319: `sum += amp * r * r`), which pushes most of the field toward the
        // troughs and leaves the crests sparse. At hill scale that costs a lot of average
        // gradient: 800 m / 105 m moved the pump band only 17.1% -> 19.0%. Roughly double the
        // ratio gets the median face, not just the crests, into the band.
        const float HillBaseScale = 600f;
        // 0.26 -> 0.30 (156 m -> 180 m). More height in the middle, but the rim is now 252 m,
        // so the flanks still read as the taller ground the map is framed by.
        // 0.30 -> 0.36. Pulling the hills back to r=1126-1597 m so the bowl reads as a circle
        // cost coverage, and the pump band fell 29.9% -> 22.2% with it. Amplitude buys it back
        // inside the smaller footprint rather than spreading hills into the rim annulus again,
        // which is the thing that blurred the wall in the first place.
        const float HillAmplitude = 0.36f;
        // Slow amplitude modulation, so hill height varies across the middle instead of being
        // one uniform corrugation. Never reaches 0 — the floor keeps the low basins hilly
        // rather than flat, which is the thing being fixed in the first place.
        const float HillVaryMin = 0.55f;
        const float HillVaryMax = 1.35f;
        const int HillOctaves = 4;

        /// <summary>
        /// Own offset stream, deliberately NOT drawn from <see cref="InitNoise"/>. That
        /// generator is append-only by contract (see the note on the offset fields): taking
        /// draws from it — even appended at the end — is a standing invitation for the next
        /// edit to insert one line higher up and silently regenerate the entire 4 km map.
        /// A private RNG cannot be disturbed by anything.
        /// </summary>
        static Vector2[] _offsHills;

        /// <summary>Offsets for the slow amplitude-variation field. Same private stream.</summary>
        static Vector2[] _offsHillVary;

        static void EnsureHillOffsets()
        {
            if (_offsHills != null) return;
            var r = new System.Random(Seed ^ 0x5411);
            _offsHills = new Vector2[HillOctaves];
            for (int i = 0; i < _offsHills.Length; i++)
                _offsHills[i] = new Vector2(
                    (float)r.NextDouble() * 10000f, (float)r.NextDouble() * 10000f);
            // Appended AFTER the hill offsets in this private stream, so adding it does not
            // shift the hills themselves — the same discipline InitNoise demands, applied here.
            _offsHillVary = new Vector2[3];
            for (int i = 0; i < _offsHillVary.Length; i++)
                _offsHillVary[i] = new Vector2(
                    (float)r.NextDouble() * 10000f, (float)r.NextDouble() * 10000f);
        }

        /// <summary>
        /// Ridged multifractal hills, in NORMALIZED height units. Same call the glacial rim
        /// makes, at a hill's scale instead of a mountain range's.
        /// </summary>
        static float HillField(float x, float z)
        {
            EnsureHillOffsets();
            // Amplitude is modulated by a slow field so the middle is not one uniform height of
            // hill. Some basins stay low and open, some massifs stand up — variety, and it
            // gives a flier something to read the ground by. 2200 m is deliberately much longer
            // than the 600 m hill scale, so it varies WHOLE GROUPS of hills rather than
            // individual ones (which would just look like noise on noise).
            float vary = Mathf.Lerp(HillVaryMin, HillVaryMax,
                                    Fbm(x, z, 2200f, _offsHillVary));
            return Ridged(x, z, HillBaseScale, _offsHills) * HillAmplitude * vary;
        }

        // ------------------------------------------------------------------- rim passes

        /// <summary>How many low passes are cut through the bowl wall.</summary>
        const int RimPassCount = 4;
        /// <summary>Radians. Offsets the passes so they do not land on the map axes.</summary>
        const float RimPassPhase = 0.6f;
        /// <summary>Angular half-width, as a cosine threshold. Larger = wider gate.</summary>
        const float RimPassWidth = 0.30f;
        /// <summary>Fraction of the ridged wall height removed at a gate centre.</summary>
        const float RimPassDepth = 0.92f;
        /// <summary>Normalized height carved out of the base field at a gate. 0.10 = 60 m.</summary>
        const float RimPassCarve = 0.10f;

        /// <summary>
        /// Cuts <see cref="RimPassCount"/> low passes through the rim wall, evenly spaced by
        /// angle. Without them the bowl is a closed ring: the only way in or out is over 252 m
        /// of ridge, which forces every approach into a climb and makes the flanking canyons
        /// dead ends. Returns 0..1 to multiply the rim amplitude by.
        /// </summary>
        static float RimGate(float dx, float dz)
        {
            float ang = Mathf.Atan2(dz, dx);
            // cos(N*theta) peaks N times around the circle — one peak per pass.
            float g = Mathf.Cos(ang * RimPassCount + RimPassPhase);
            float open = Smooth(1f - RimPassWidth, 1f, g);
            return 1f - open * RimPassDepth;
        }

        /// <summary>
        /// Where hills are allowed: away from the ski line, away from both bases, and inside
        /// the rim. Returns 0..1.
        /// </summary>
        static float HillMask(float x, float z, float rimMask)
        {
            float dV = DistToValley(x, z, out _);
            // Hills everywhere, but the trench FLOOR stays a clean fast run. Held off only the
            // immediate floor now (was 300 m + a 320 m feather, which is what left the centre
            // flat — the valley runs diagonally through it). The valley carve at the call site
            // runs AFTER this, so the capping route survives as a trench cut through hill
            // country rather than a trench through a plain.
            float valley = Smooth(120f, 300f, dV);
            float dA = Vector2.Distance(new Vector2(x, z), SiteA);
            float dB = Vector2.Distance(new Vector2(x, z), SiteB);
            float site = Smooth(320f, 620f, Mathf.Min(dA, dB));
            // Hills fade out BEFORE the rim wall starts, which is what makes the bowl read as a
            // bowl. Overlapping them (hills held full strength to r=1536 m, rim rising from
            // r=1126 m) filled the annulus and blurred the circular wall into general lumpy
            // ground. Full strength to r=1126 m, gone by r=1597 m, leaves a clean ring of pure
            // rim outside that — a circular wall around hilly country, rather than hills that
            // happen to get taller toward the edge.
            float rn = Mathf.Sqrt((x - Size * 0.5f) * (x - Size * 0.5f) +
                                  (z - Size * 0.5f) * (z - Size * 0.5f)) / (Size * 0.5f);
            float interior = 1f - Smooth(0.55f, 0.78f, rn);
            return valley * site * interior;
        }

        static void HydraulicErosion(float[,] h, int droplets, out float[,] flow)
        {
            flow = new float[HRes, HRes];

            // Metres per heightmap post, and the normalized-height <-> metre conversion.
            const float PostM = Size / (HRes - 1);          // 2.0 m
            const float SiteProtectM = 300f;                // outside both existing guards
            // The valley Gaussian is sigma 260 m; hold erosion fully off the trench floor and
            // feather out over the shoulder so the transition is not a visible seam.
            const float ValleyProtectM = 150f;
            const float ValleyFeatherM = 260f;

            // Conservative on purpose: this is the ski collider, not a texture.
            const float Inertia = 0.05f;
            const float Capacity = 3.2f;
            const float MinSlope = 0.0016f;
            const float ErodeRate = 0.30f;
            const float DepositRate = 0.30f;
            const float Evaporate = 0.020f;
            const float Gravity = 6f;
            const int MaxSteps = 56;
            const int Brush = 1;                            // 3x3 posts

            var rng = new System.Random(Seed ^ 0x4A5D);

            // Feathered 0..1 protection: 0 inside a base or on the ski line, 1 well clear.
            //
            // The VALLEY guard is not optional, it is the whole reason a first pass without it
            // was thrown away. The valley is an authored Gaussian trench — the primary capping
            // route — so it is the lowest ground for hundreds of metres and every droplet on
            // the map drains into it. Unprotected, erosion widened and flattened the floor,
            // PaintSplats saw the new slope and repainted it as bare worn ground, and the run
            // came out with a sand highway down the middle of the ski line and the rock ridge
            // beside it buried. Water concentrating in the lowest channel is correct physics
            // and wrong level design: this corridor is gameplay geometry, not landscape.
            float Protect(float wx, float wz)
            {
                float dA = Mathf.Sqrt((wx - SiteA.x) * (wx - SiteA.x) + (wz - SiteA.y) * (wz - SiteA.y));
                float dB = Mathf.Sqrt((wx - SiteB.x) * (wx - SiteB.x) + (wz - SiteB.y) * (wz - SiteB.y));
                float site = Mathf.SmoothStep(0f, 1f,
                    Mathf.Clamp01(Mathf.Min(dA, dB) / SiteProtectM));
                float dValley = DistToValley(wx, wz, out _);
                float valley = Mathf.SmoothStep(0f, 1f,
                    Mathf.Clamp01((dValley - ValleyProtectM) / ValleyFeatherM));
                return Mathf.Min(site, valley);
            }

            for (int n = 0; n < droplets; n++)
            {
                float px = (float)rng.NextDouble() * (HRes - 2) + 0.5f;
                float pz = (float)rng.NextDouble() * (HRes - 2) + 0.5f;
                float dx = 0f, dz = 0f, speed = 0f, water = 1f, sediment = 0f;

                for (int step = 0; step < MaxSteps; step++)
                {
                    int cx = (int)px, cz = (int)pz;
                    if (cx < 1 || cz < 1 || cx >= HRes - 2 || cz >= HRes - 2) break;
                    float fx = px - cx, fz = pz - cz;

                    // Bilinear height and gradient at the droplet, in normalized units.
                    float h00 = h[cz, cx], h10 = h[cz, cx + 1];
                    float h01 = h[cz + 1, cx], h11 = h[cz + 1, cx + 1];
                    float gx = (h10 - h00) * (1f - fz) + (h11 - h01) * fz;
                    float gz = (h01 - h00) * (1f - fx) + (h11 - h10) * fx;
                    float hOld = h00 * (1 - fx) * (1 - fz) + h10 * fx * (1 - fz)
                               + h01 * (1 - fx) * fz + h11 * fx * fz;

                    flow[cz, cx] += water;

                    dx = dx * Inertia - gx * (1f - Inertia);
                    dz = dz * Inertia - gz * (1f - Inertia);
                    float len = Mathf.Sqrt(dx * dx + dz * dz);
                    if (len < 1e-6f) break;                 // flat: nowhere to go
                    dx /= len; dz /= len;

                    px += dx; pz += dz;
                    int nx = (int)px, nz = (int)pz;
                    if (nx < 1 || nz < 1 || nx >= HRes - 2 || nz >= HRes - 2) break;

                    float hNew = h[nz, nx];
                    float dh = hNew - hOld;                 // positive = uphill

                    float protect = Protect(cx * PostM, cz * PostM);
                    float capacity = Mathf.Max(-dh, MinSlope) * speed * water * Capacity;

                    if (dh > 0f || sediment > capacity)
                    {
                        // Uphill or over capacity: drop sediment. Uphill fills the pit exactly
                        // enough to escape it rather than over-filling into a bump.
                        float drop = dh > 0f
                            ? Mathf.Min(dh, sediment)
                            : (sediment - capacity) * DepositRate;
                        drop *= protect;
                        sediment -= drop;
                        Deposit(h, cx, cz, fx, fz, drop);
                    }
                    else
                    {
                        // Never take more than the step's own drop, or the droplet digs a spike.
                        float erode = Mathf.Min((capacity - sediment) * ErodeRate, -dh) * protect;
                        erode = Splash(h, cx, cz, erode, Brush);
                        sediment += erode;
                    }

                    speed = Mathf.Sqrt(Mathf.Max(0f, speed * speed - dh * Gravity));
                    water *= (1f - Evaporate);
                    if (water < 0.01f) break;
                }
            }
        }

        /// <summary>Bilinear deposit at one post — deposition is already local and smooth.</summary>
        static void Deposit(float[,] h, int cx, int cz, float fx, float fz, float amount)
        {
            if (amount <= 0f) return;
            h[cz, cx] += amount * (1 - fx) * (1 - fz);
            h[cz, cx + 1] += amount * fx * (1 - fz);
            h[cz + 1, cx] += amount * (1 - fx) * fz;
            h[cz + 1, cx + 1] += amount * fx * fz;
        }

        /// <summary>
        /// Spread erosion over a kernel and return what was actually removed. Point erosion
        /// would cut a one-post pit that GroundProbe's 0.7 m normal sample cannot average out.
        /// </summary>
        static float Splash(float[,] h, int cx, int cz, float amount, int radius)
        {
            if (amount <= 0f) return 0f;
            float wsum = 0f;
            for (int j = -radius; j <= radius; j++)
                for (int i = -radius; i <= radius; i++)
                {
                    int x = cx + i, z = cz + j;
                    if (x < 0 || z < 0 || x >= HRes || z >= HRes) continue;
                    wsum += Mathf.Max(0f, radius + 1 - Mathf.Sqrt(i * i + j * j));
                }
            if (wsum <= 0f) return 0f;
            float removed = 0f;
            for (int j = -radius; j <= radius; j++)
                for (int i = -radius; i <= radius; i++)
                {
                    int x = cx + i, z = cz + j;
                    if (x < 0 || z < 0 || x >= HRes || z >= HRes) continue;
                    float w = Mathf.Max(0f, radius + 1 - Mathf.Sqrt(i * i + j * j)) / wsum;
                    float take = amount * w;
                    h[z, x] -= take;
                    removed += take;
                }
            return removed;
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
                var mask = GetOrBakeTerrainMask(slug);

                // Asset name is the layer's AssetName, NOT the slug — so a second layer
                // reusing the same texture (the macro reusing base rock) gets its own asset.
                string assetName = LayerDefs[i].AssetName;
                var layer = new TerrainLayer
                {
                    name = assetName,
                    diffuseTexture = diff,
                    normalMapTexture = nor,                     // null tolerated
                    maskMapTexture = mask,                       // null tolerated
                };
                // Tiling, relief and colour remap all come from LayerDefs — the same
                // call TerrainSurfaceUpgrade makes, so the two can never disagree.
                ApplyLayerSettings(layer, i);
                TerrainLayer saved = Forge.CreateAsset(
                    layer, "Assets/Settings/" + assetName + ".asset");
                // CopySerialized has dropped texture references on some Unity 6 terrain
                // layer updates even while preserving scalar settings. Rebind explicitly
                // after the GUID-preserving update so forge output matches the source set.
                saved.diffuseTexture = diff;
                saved.normalMapTexture = nor;
                saved.maskMapTexture = mask;
                ApplyLayerSettings(saved, i);
                EditorUtility.SetDirty(saved);
                layers[i] = saved;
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
        internal static Texture2D GetOrBakeTerrainMask(string slug)
        {
            string armPath = TerrainTextures.Resolve(slug, "_arm.png");
            string maskPath = TerrainTextures.PrimaryDir(slug) + slug + "_tmask.png";
            if (armPath == null)
            {
                // Some staged sets already carry a correctly packed terrain mask but no
                // source ARM. Use that derivative rather than declaring the layer
                // maskless; dirt_floor is one such set.
                string existingPath = TerrainTextures.Resolve(slug, "_tmask.png");
                return existingPath != null
                    ? AssetDatabase.LoadAssetAtPath<Texture2D>(existingPath)
                    : null;
            }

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
                    // Dry soil is a physical material, not a macro tint carrier. It opens
                    // on sun-facing, well-drained ground and in dry provinces while the
                    // lichen base remains dominant in hollows and along the valley.
                    float valleyMoisture = 1f - Smooth(180f, 760f, d);
                    float dryField = Mathf.Clamp01(
                        0.42f - 0.22f * provMacro
                        + 0.28f * (patchNoise - 0.5f)
                        + 0.20f * facing
                        + 0.16f * (1f - valleyMoisture));
                    float wDrySoil = wGrass * Mathf.Lerp(0.10f, 0.68f, dryField)
                                       + wDirt + wGravel;

                    var w = new float[NLayers];
                    w[0] = wGrass;
                    w[1] = wDrySoil;
                    w[2] = wRockFace;
                    // Coarse worn rock is reserved for scree. Base aprons, gentle dirt
                    // patches, and the valley path use dry soil above; the path crosses
                    // both bases, so leaving it on the 90 m aerial scan kept the giant
                    // shelves visible even after the apron itself moved layers.
                    w[3] = wMud;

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
        /// Bakes terrain-scale ecological colour structure. RGB is an authored palette;
        /// A is a signed value term with 0.5 as neutral. The shader preserves source
        /// luminance while blending toward RGB, so this creates hue regions rather than
        /// dirty-AO multiplication.
        /// </summary>
        static void BakeEcology(TerrainData td, float[,] cavity)
        {
            var pixels = new Color32[EcologyResolution * EcologyResolution];
            Color wetLichen = new Color(0.29f, 0.39f, 0.28f, 1f);
            Color dryMineral = new Color(0.53f, 0.49f, 0.38f, 1f);
            Color wornOxide = new Color(0.46f, 0.32f, 0.25f, 1f);
            int hres = td.heightmapResolution;

            for (int y = 0; y < EcologyResolution; y++)
            {
                float v = y / (float)(EcologyResolution - 1);
                float z = v * Size;
                for (int x = 0; x < EcologyResolution; x++)
                {
                    float u = x / (float)(EcologyResolution - 1);
                    float wx = u * Size;
                    float h = td.GetInterpolatedHeight(u, v);
                    float elevation = Mathf.Clamp01(h / Mathf.Max(1f, td.size.y));
                    float slope = td.GetSteepness(u, v);
                    Vector3 normal = td.GetInterpolatedNormal(u, v);
                    Vector2 downhill = new Vector2(normal.x, normal.z);
                    float sunFacing = downhill.sqrMagnitude > 1e-5f
                        ? Mathf.Clamp01((Vector2.Dot(downhill.normalized,
                            new Vector2(-0.5f, -0.866f)) + 1f) * 0.5f)
                        : 0.5f;

                    ProvinceMix(wx, z, out _, out float provinceWear,
                                out float provinceMoisture);
                    float patch = Fbm(wx, z, 260f, _offsSplat);
                    float drainage = 0.58f * BroadConcavity(td, u, v, h, 72f)
                                    + 0.42f * BroadConcavity(td, u, v, h, 210f);
                    float valleyDistance = DistToValley(wx, z, out _);
                    float valley = 1f - Smooth(170f, 820f, valleyDistance);

                    float localCavity = 0f;
                    if (cavity != null)
                    {
                        int hz = Mathf.Clamp(Mathf.RoundToInt(v * (hres - 1)), 0, hres - 1);
                        int hx = Mathf.Clamp(Mathf.RoundToInt(u * (hres - 1)), 0, hres - 1);
                        localCavity = Mathf.Max(0f, cavity[hz, hx]);
                    }

                    float moisture = Mathf.Clamp01(
                        0.08f + 0.46f * drainage + 0.20f * valley
                        + 0.16f * (provinceMoisture * 0.5f + 0.5f)
                        + 0.06f * localCavity - 0.10f * sunFacing
                        - 0.08f * elevation);

                    // Wear follows the authored route and bases, but not with ruler-straight
                    // lines or perfect circular halos. Low-frequency domain warp keeps the
                    // generated field deterministic while breaking that geometric read.
                    float wearWarpX = (Fbm(wx + 317f, z - 991f, 190f, _offsWarpX)
                                      * 2f - 1f) * 62f;
                    float wearWarpZ = (Fbm(wx - 743f, z + 211f, 190f, _offsWarpY)
                                      * 2f - 1f) * 62f;
                    Vector2 wearPoint = new Vector2(wx + wearWarpX, z + wearWarpZ);
                    float dSite = Mathf.Min(Vector2.Distance(wearPoint, SiteA),
                                            Vector2.Distance(wearPoint, SiteB));
                    float apronNoise = Fbm(wx - 211f, z + 487f, 140f, _offsProvince);
                    float apronInner = Mathf.Lerp(56f, 80f, apronNoise);
                    float apronOuter = Mathf.Lerp(142f, 188f, apronNoise);
                    float apron = 1f - Smooth(apronInner, apronOuter, dSite);
                    float wearValleyDistance = DistToValley(wearPoint.x, wearPoint.y, out _);
                    float path = 1f - Smooth(16f, 58f, wearValleyDistance);
                    float wearVariation = Fbm(wx + 619f, z - 353f, 125f, _offsSplat);
                    float pathVariation = Fbm(wx - 877f, z + 137f, 95f, _offsProvince);
                    path *= Mathf.Lerp(0.25f, 0.88f,
                        Smooth(0.30f, 0.72f, pathVariation));
                    float apronWear = apron * Mathf.Lerp(0.42f, 0.94f, wearVariation);
                    float slopeWear = Smooth(20f, 34f, slope)
                                    * (1f - Smooth(48f, 60f, slope));
                    float wear = Mathf.Clamp01(Mathf.Max(apronWear, path * 0.72f)
                        + slopeWear * Mathf.Clamp01(0.22f + 0.24f * provinceWear)
                        + Mathf.Max(0f, patch - 0.62f) * 0.22f);

                    float wetWeight = moisture * (1f - wear);
                    float wornWeight = wear;
                    float dryWeight = Mathf.Max(0f, 1f - wetWeight - wornWeight);
                    float total = Mathf.Max(1e-4f, wetWeight + wornWeight + dryWeight);
                    Color palette = (wetLichen * wetWeight + wornOxide * wornWeight
                                   + dryMineral * dryWeight) / total;
                    float valueSignal = Mathf.Clamp(dryWeight - wetWeight
                        - 0.28f * wornWeight
                        + (patch - 0.5f) * 0.18f
                        + apron * (wearVariation - 0.5f) * 0.50f, -1f, 1f);
                    palette.a = 0.5f + valueSignal * 0.5f;
                    pixels[y * EcologyResolution + x] = palette;
                }
            }

            var tex = new Texture2D(EcologyResolution, EcologyResolution,
                                    TextureFormat.RGBA32, false, false);
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(Forge.ToAbsolute(EcologyPath), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(EcologyPath, ImportAssetOptions.ForceUpdate);

            var importer = AssetImporter.GetAtPath(EcologyPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.mipmapEnabled = true;
                importer.maxTextureSize = EcologyResolution;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.SaveAndReimport();
            }
            Debug.Log("[Forge] Terrain ecology -> " + EcologyPath);
        }

        /// <summary>
        /// Where water collects, 0-1. Same field <see cref="BakeEcology"/> uses to place the wet
        /// lichen palette, exposed so <see cref="TerrainSurfaceForge.BakeOcclusion"/> can pack it
        /// into the AO map's green channel — the shader then darkens albedo and raises smoothness
        /// there for ZERO extra texture samples, because it already fetches that map for AO and
        /// throws .gba away.
        ///
        /// The ecology map was the obvious home and is the WRONG one: its RGB carries the palette
        /// and its alpha a signed value term, so all four channels are taken. It is also sRGB,
        /// which is the wrong encoding for a linear mask.
        ///
        /// Omits BakeEcology's localCavity term: that comes from TerrainSurfaceForge's own cavity
        /// field, which does not exist yet when occlusion bakes. It contributes at most 0.06, and
        /// leaving it out here keeps ONE definition rather than two that drift.
        ///
        /// If hydraulic erosion is ever switched on, its flow-accumulation map is a strictly
        /// better mask than the BroadConcavity proxy — that is what emitting it was for.
        /// </summary>
        internal static float Wetness(TerrainData td, float u, float v)
        {
            float wx = u * Size, z = v * Size;
            float h = td.GetInterpolatedHeight(u, v);
            float elevation = Mathf.Clamp01(h / Mathf.Max(1f, td.size.y));

            Vector3 normal = td.GetInterpolatedNormal(u, v);
            var downhill = new Vector2(normal.x, normal.z);
            float sunFacing = downhill.sqrMagnitude > 1e-5f
                ? Mathf.Clamp01((Vector2.Dot(downhill.normalized,
                    new Vector2(-0.5f, -0.866f)) + 1f) * 0.5f)
                : 0.5f;

            ProvinceMix(wx, z, out _, out _, out float provinceMoisture);
            float drainage = 0.58f * BroadConcavity(td, u, v, h, 72f)
                           + 0.42f * BroadConcavity(td, u, v, h, 210f);
            float valley = 1f - Smooth(170f, 820f, DistToValley(wx, z, out _));

            return Mathf.Clamp01(
                0.08f + 0.46f * drainage + 0.20f * valley
                + 0.16f * (provinceMoisture * 0.5f + 0.5f)
                - 0.10f * sunFacing - 0.08f * elevation);
        }

        static float BroadConcavity(TerrainData td, float u, float v, float h0,
                                    float radiusMetres)
        {
            float du = radiusMetres / Mathf.Max(1f, td.size.x);
            float dv = radiusMetres / Mathf.Max(1f, td.size.z);
            float around = 0f;
            const int directions = 8;
            for (int i = 0; i < directions; i++)
            {
                float a = i * Mathf.PI * 2f / directions;
                float su = Mathf.Clamp01(u + Mathf.Cos(a) * du);
                float sv = Mathf.Clamp01(v + Mathf.Sin(a) * dv);
                around += td.GetInterpolatedHeight(su, sv);
            }
            float delta = around / directions - h0;
            return Mathf.Clamp01(0.5f + delta / Mathf.Max(12f, radiusMetres * 0.11f));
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
            _activeValleyPath = ResolveValleyPath();
            InitNoise();
            InitPolyline();
            float[,] heights = td.GetHeights(0, 0, td.heightmapResolution, td.heightmapResolution);
            float[,,] splat = PaintSplats(td, heights);
            BakeEcology(td, null);
            PaintDetails(td, splat, LoadRockScatter(td));
            EditorUtility.SetDirty(td);
            AssetDatabase.SaveAssets();
            Debug.Log("[Forge] Existing terrain splats repainted with broken rock/grass transitions.");
        }

        /// <summary>
        /// Rebuilds only the baked detail maps against the terrain and rock scatter already on
        /// disk. This is the fast art iteration path: no height, splat, collider, material or
        /// scene data changes, and there is still no runtime generator.
        /// </summary>
        internal static void RepaintGrassExisting()
        {
            TerrainData td = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainPath);
            if (td == null)
                throw new InvalidOperationException("Missing existing terrain: " + TerrainPath);
            if (td.alphamapWidth != DRes || td.alphamapHeight != DRes)
                throw new InvalidOperationException("Grass detail grid expects the " + DRes +
                    "x" + DRes + " terrain alphamap; found " + td.alphamapWidth + "x" +
                    td.alphamapHeight + ".");

            _activeValleyPath = ResolveValleyPath();
            InitNoise();
            InitPolyline();
            float[,,] splat = td.GetAlphamaps(0, 0, DRes, DRes);
            PaintDetails(td, splat, LoadRockScatter(td));
            EditorUtility.SetDirty(td);
            AssetDatabase.SaveAssets();
            Debug.Log("[Forge] Existing grass detail maps repainted from baked ecology rules.");
        }

        /// <summary>
        /// Deterministic per-cell hash in [0,1). Seeded off <see cref="Seed"/> so the
        /// forge stays reproducible; <paramref name="channel"/> decorrelates layers
        /// that sample the same cell.
        /// </summary>
        internal const string RoleIndexPath = "Assets/Settings/TarsiegeTerrainRoleIndex.png";

        /// <summary>
        /// Which material fills a role at this point, as a slice index into the packed arrays.
        ///
        /// The cluster field is low-frequency, so a region settles on one material and reads as a
        /// place rather than as noise. A fine DITHER is added on top: without it two neighbouring
        /// texels choosing different materials produce a hard 4 m stair, because the index map is
        /// point-sampled by construction (indices must never be interpolated). The dither turns
        /// that edge into a stipple at alphamap granularity, which the grass and the ecology tint
        /// then read as natural mixing rather than as a seam.
        /// </summary>
        static byte SelectRoleSlice(int role, float x, float z, float alt01)
        {
            RoleMaterial[] cands = RoleClusters[role];

            float total = 0f;
            for (int i = 0; i < cands.Length; i++)
                if (alt01 >= cands[i].minAlt && alt01 <= cands[i].maxAlt) total += cands[i].share;
            if (total <= 0f) return (byte)cands[0].slice;   // never leave a role unfilled

            // Warp the SAMPLE POINT, not the result. A boundary that follows the cluster field's
            // own contour reads as a smooth curve stair-stepped across 4 m texels; warping the
            // coordinate at ~28 m makes it wander at a scale bigger than a texel, so the same
            // point sampling reads as interlocking patches instead of a staircase.
            float wx = x + (Fbm(x + 77f, z - 133f, 28f, _offsWarpX) * 2f - 1f) * 34f;
            float wz = z + (Fbm(x - 211f, z + 59f, 28f, _offsWarpY) * 2f - 1f) * 34f;

            // Dither ONLY enough to break the boundary, not enough to randomise the pick.
            // This was 0.22, which is nearly four times the field's own spread — measured
            // sigma is ~0.06 about 0.5 for this Fbm — so it swamped the signal and every texel
            // chose independently: salt-and-pepper 4 m blocks rather than regions.
            float dither = (Hash01(Mathf.FloorToInt(x * 0.25f),
                                   Mathf.FloorToInt(z * 0.25f), 131 + role) - 0.5f) * 0.03f;

            // Expand the field to its USABLE range before selecting. At sigma 0.06 about 0.5 the
            // raw value spans roughly 0.35-0.65, so mapping it straight onto cumulative weights
            // made the first and last candidates in every role unreachable — a material could be
            // in the palette, in the cluster, and still never appear anywhere on the map.
            float raw = Fbm(wx + 613f * (role + 1), wz - 419f * (role + 1),
                            ClusterScale[role], _offsSplat) + dither;
            float c = Mathf.Clamp01((raw - 0.35f) / 0.30f);

            float t = c * total;
            for (int i = 0; i < cands.Length; i++)
            {
                if (alt01 < cands[i].minAlt || alt01 > cands[i].maxAlt) continue;
                t -= cands[i].share;
                if (t <= 0f) return (byte)cands[i].slice;
            }
            return (byte)cands[0].slice;
        }

        /// <summary>
        /// Bake the per-role material selection into an RGBA map: one slice index per role.
        ///
        /// Imported POINT-filtered, uncompressed, linear, no mips — every one of those matters.
        /// These are indices, not colour: bilinear filtering would invent material 7 between 6 and
        /// 8, block compression would corrupt them outright, and a mip would average distinct
        /// materials into a nonexistent one at distance.
        /// </summary>
        static void PaintRoleMaterialIndices(TerrainData td)
        {
            var px = new Color32[ARes * ARes];
            float heightRange = Mathf.Max(1f, td.size.y);

            for (int y = 0; y < ARes; y++)
            {
                float v = (y + 0.5f) / ARes;
                float z = v * Size;
                for (int x = 0; x < ARes; x++)
                {
                    float u = (x + 0.5f) / ARes;
                    float wx = u * Size;
                    float alt = Mathf.Clamp01(td.GetInterpolatedHeight(u, v) / heightRange);
                    px[y * ARes + x] = new Color32(
                        SelectRoleSlice(0, wx, z, alt),
                        SelectRoleSlice(1, wx, z, alt),
                        SelectRoleSlice(2, wx, z, alt),
                        SelectRoleSlice(3, wx, z, alt));
                }
            }

            var tex = new Texture2D(ARes, ARes, TextureFormat.RGBA32, false, true);
            tex.SetPixels32(px);
            tex.Apply();
            Forge.WritePngAndImport(RoleIndexPath, tex);
            UnityEngine.Object.DestroyImmediate(tex);

            if (AssetImporter.GetAtPath(RoleIndexPath) is TextureImporter imp)
            {
                imp.textureType = TextureImporterType.Default;
                imp.sRGBTexture = false;
                imp.filterMode = FilterMode.Point;
                imp.mipmapEnabled = false;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.maxTextureSize = ARes;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.alphaSource = TextureImporterAlphaSource.FromInput;
                imp.alphaIsTransparency = false;
                var plat = imp.GetPlatformTextureSettings("Standalone");
                plat.overridden = true;
                plat.format = TextureImporterFormat.RGBA32;
                plat.maxTextureSize = ARes;
                imp.SetPlatformTextureSettings(plat);
                imp.SaveAndReimport();
            }

            var used = new HashSet<byte>();
            foreach (Color32 c in px) { used.Add(c.r); used.Add(c.g); used.Add(c.b); used.Add(c.a); }
            Debug.Log($"[Forge] Role material index map -> {RoleIndexPath} " +
                      $"({ARes}^2, {used.Count} distinct slices in use)");
        }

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

        // 4 m detail cells: 1:1 with the alphamap, so a cell reads its own splat weights
        // with no resampling. 32 posts per patch = 32x32 patches over the 4 km map.
        const int DRes = ARes;
        const int DResPerPatch = 32;
        /// <summary>
        /// Instances in a fully-closed clump core. 8 tufts of ~1.3 m across a 16 m2 cell is
        /// ~53% ground coverage in the cores against ~23% on average — dense enough to read
        /// as a clump, open enough that the mineral soil still shows through.
        /// </summary>
        const int MaxPerCell = 8;

        // Palette slices that are legitimate soil-cover habitats for 3D grass. Role 0 can
        // also resolve to rock or snow; keying only off the role weight made tufts grow out
        // of whichever material happened to fill it. Keep this list beside the detail rules
        // so adding a new grass material is an explicit vegetation decision.
        const byte AerialGrassSlice = 6;
        const byte MeadowGrassSlice = 7;
        const byte ForestGroundSlice = 8;

        /// <summary>
        /// Stamps cheap world-space masks from the already-authored rock scatter. The hard
        /// core prevents grass intersecting rock meshes; the soft annulus gathers it at the
        /// foot where soil and moisture plausibly collect. This is editor-only work and adds
        /// no runtime component, query or allocation.
        /// </summary>
        static void BuildRockGrassMasks(RockScatterData scatter, float[,] shelter,
                                        bool[,] exclusion)
        {
            if (scatter?.entries == null) return;
            const float cell = Size / DRes;

            foreach (RockScatterEntry entry in scatter.entries)
            {
                // Wall scans are vertical decoration; Terrain detail meshes remain upright on
                // the heightfield. Shelves/talus may receive a foot ring, ordinary rocks always do.
                if (entry.kind == CliffRibbonForge.KindRibbon &&
                    entry.role == CliffRibbonForge.RoleWall)
                    continue;

                float authoredRadius = entry.kind == CliffRibbonForge.KindRibbon
                    ? Mathf.Max(1f, entry.uniformScale)
                    : Mathf.Max(0.8f, entry.scale);
                float core = 1.5f + authoredRadius * 1.15f;
                float outer = core + 5f + authoredRadius * 1.8f;
                int minX = Mathf.Max(0, Mathf.FloorToInt((entry.x - outer) / cell));
                int maxX = Mathf.Min(DRes - 1, Mathf.FloorToInt((entry.x + outer) / cell));
                int minY = Mathf.Max(0, Mathf.FloorToInt((entry.z - outer) / cell));
                int maxY = Mathf.Min(DRes - 1, Mathf.FloorToInt((entry.z + outer) / cell));

                for (int y = minY; y <= maxY; y++)
                {
                    float wz = (y + 0.5f) * cell;
                    for (int x = minX; x <= maxX; x++)
                    {
                        float wx = (x + 0.5f) * cell;
                        float d = Vector2.Distance(new Vector2(wx, wz),
                                                   new Vector2(entry.x, entry.z));
                        if (d <= core)
                        {
                            exclusion[y, x] = true;
                            continue;
                        }
                        if (d >= outer) continue;
                        float ring = 1f - Smooth(core, outer, d);
                        shelter[y, x] = Mathf.Max(shelter[y, x], ring);
                    }
                }
            }
        }

        /// <summary>
        /// Grass does not belong on a vertical face, but narrow shelves, the foot and the lip
        /// of a cliff are high-value silhouette locations. Detect those places from nearby
        /// steep terrain while requiring the receiving cell itself to stay plantable.
        /// </summary>
        static float CliffShelfInfluence(float[,] slopes, int x, int y)
        {
            float local = slopes[y, x];
            if (local > 34f) return 0f;

            float nearby = 0f;
            // 12 m and 24 m on the 4 m detail grid. Avoid a params/array allocation here:
            // this method runs once for every one of the map's million detail cells.
            for (int pass = 0; pass < 2; pass++)
            {
                int r = pass == 0 ? 3 : 6;
                int x0 = Mathf.Max(0, x - r), x1 = Mathf.Min(DRes - 1, x + r);
                int y0 = Mathf.Max(0, y - r), y1 = Mathf.Min(DRes - 1, y + r);
                nearby = Mathf.Max(nearby, slopes[y, x0]);
                nearby = Mathf.Max(nearby, slopes[y, x1]);
                nearby = Mathf.Max(nearby, slopes[y0, x]);
                nearby = Mathf.Max(nearby, slopes[y1, x]);
                nearby = Mathf.Max(nearby, slopes[y0, x0]);
                nearby = Mathf.Max(nearby, slopes[y0, x1]);
                nearby = Mathf.Max(nearby, slopes[y1, x0]);
                nearby = Mathf.Max(nearby, slopes[y1, x1]);
            }
            return Smooth(36f, 52f, nearby) * (1f - Smooth(24f, 34f, local));
        }

        /// <summary>
        /// Paints the geometry grass layers.
        ///
        /// The previous attempt at this was removed because "the hillsides read as a
        /// rash" — small, uniform, evenly spread. That is a PLACEMENT failure, so the
        /// whole design here is about placement: two noise scales multiply, and the
        /// combined field is thresholded hard enough that a real fraction of the map
        /// gets exactly zero instances. Bare mineral soil between clumps is the look;
        /// continuous cover at any density is the failure mode.
        ///
        /// Three prototypes, an ecological hierarchy rather than a random mix:
        /// dry straw dominates the uplands, green concentrates along the moist valley
        /// belt, and a sparse oversized ring carries a silhouette past the point where
        /// the dense layers stop resolving.
        /// </summary>
        static bool GeometryGrassEnabled => false;

        static void PaintDetails(TerrainData td, float[,,] splat, RockScatterData rockScatter)
        {
            // Geometry grass is intentionally disabled. Keep this in the canonical terrain
            // forge so a later full rebuild cannot silently restore the detail carpet.
            // Painted terrain materials remain; only the three instanced tuft layers go away.
            if (!GeometryGrassEnabled)
            {
                int existingLayerCount = td.detailPrototypes != null
                    ? td.detailPrototypes.Length : 0;
                if (existingLayerCount > 0 && td.detailWidth > 0 && td.detailHeight > 0)
                {
                    var empty = new int[td.detailHeight, td.detailWidth];
                    for (int layer = 0; layer < existingLayerCount; layer++)
                        td.SetDetailLayer(0, 0, layer, empty);
                }
                td.detailPrototypes = Array.Empty<DetailPrototype>();
                Debug.Log("[Forge] Geometry grass disabled: cleared all terrain detail layers and prototypes.");
                Forge.Ok(TerrainPath + " (no geometry grass)");
                return;
            }

            const string dir = "Assets/Prefabs/Detail/";
            var dryPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "DryTuft.prefab");
            var greenPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "GrassTuft.prefab");
            var farPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "FarTuft.prefab");
            if (dryPrefab == null || greenPrefab == null || farPrefab == null)
            {
                // Degrade, never throw: a missing prototype must not take the chain down.
                td.detailPrototypes = Array.Empty<DetailPrototype>();
                Debug.LogWarning("[Forge] Detail prototype prefabs missing from " + dir +
                                 " — run ForgeGrass. Terrain painted without geometry grass.");
                Forge.Ok(TerrainPath + " (no detail prototypes)");
                return;
            }

            // Height/width are SCALE FACTORS on the prototype mesh, which GrassForge
            // builds 1.08 m tall x 1.3 m wide. 0.79-1.57 lands 0.85-1.70 m: tall enough
            // to break the ground plane at eye height, which is the half of "tall,
            // clumped, dry" that placement alone cannot deliver.
            DetailPrototype Proto(GameObject go, float minH, float maxH, float minW, float maxW,
                                  float spread, int seed) => new DetailPrototype
            {
                prototype = go,
                usePrototypeMesh = true,
                renderMode = DetailRenderMode.VertexLit, // required by useInstancing
                useInstancing = true,                    // materials carry the palette
                minHeight = minH,
                maxHeight = maxH,
                minWidth = minW,
                maxWidth = maxW,
                noiseSpread = spread,
                noiseSeed = seed,
                holeEdgePadding = 0f,
            };

            // MUST be set explicitly. Unity 6 creates TerrainData in CoverageMode, where a
            // detail-map entry is a coverage PERCENTAGE (of targetCoverage, 0-255) and
            // Unity derives the instance count from the mesh footprint. Every density
            // number below is calibrated in instances-per-cell, so inheriting the default
            // silently reinterpreted "7" as ~3% coverage. Setting the mode also makes the
            // forge immune to the default changing again.
            td.SetDetailScatterMode(DetailScatterMode.InstanceCountMode);
            td.detailPrototypes = new[]
            {
                Proto(dryPrefab, 0.79f, 1.57f, 0.82f, 1.42f, 0.34f, Seed + 1),
                Proto(greenPrefab, 0.72f, 1.34f, 0.78f, 1.28f, 0.31f, Seed + 2),
                // Far ring: oversized and sparse. Reads as a silhouette, not as cover.
                Proto(farPrefab, 1.48f, 2.20f, 1.35f, 1.95f, 0.55f, Seed + 3),
            };
            td.SetDetailResolution(DRes, DResPerPatch);

            var dryMap = new int[DRes, DRes];
            var greenMap = new int[DRes, DRes];
            var farMap = new int[DRes, DRes];

            // Precompute editor-only habitat inputs once. The runtime receives only the three
            // integer detail maps; it never evaluates slopes, rocks, routes or altitude.
            var slopes = new float[DRes, DRes];
            var rockShelter = new float[DRes, DRes];
            var rockExclusion = new bool[DRes, DRes];
            for (int y = 0; y < DRes; y++)
            {
                float v = (y + 0.5f) / DRes;
                for (int x = 0; x < DRes; x++)
                    slopes[y, x] = td.GetSteepness((x + 0.5f) / DRes, v);
            }
            BuildRockGrassMasks(rockScatter, rockShelter, rockExclusion);

            long totalDry = 0, totalGreen = 0, totalFar = 0;
            int cellsWithGrass = 0, compatibleCells = 0, featureCells = 0;

            for (int dy = 0; dy < DRes; dy++)
            {
                float nz = (dy + 0.5f) / DRes;
                float z = nz * Size;
                for (int dx = 0; dx < DRes; dx++)
                {
                    float nx = (dx + 0.5f) / DRes;
                    float x = nx * Size;

                    float baseCover = splat[dy, dx, 0];
                    float rock = splat[dy, dx, 2];
                    float scree = splat[dy, dx, 3];
                    float slope = slopes[dy, dx];

                    if (rockExclusion[dy, dx]) continue;

                    float altitude = Mathf.Clamp01(td.GetInterpolatedHeight(nx, nz) /
                                                   Mathf.Max(1f, td.size.y));
                    byte baseSlice = SelectRoleSlice(0, x, z, altitude);
                    float materialHabitat = baseSlice == MeadowGrassSlice ? 1f
                        : baseSlice == AerialGrassSlice ? 0.78f
                        : baseSlice == ForestGroundSlice ? 0.62f : 0f;

                    float cliffShelf = CliffShelfInfluence(slopes, dx, dy);
                    float feature = Mathf.Max(rockShelter[dy, dx], cliffShelf);
                    // A little dry pioneer grass may gather at a rock/cliff foot even when the
                    // base-cover slice is mossy stone. Snow and non-base roles never receive it.
                    float pioneer = baseSlice == 0 ? feature * 0.48f : 0f;
                    float habitat = Mathf.Clamp01(Mathf.Max(materialHabitat, pioneer));
                    habitat *= 1f - Smooth(0.54f, 0.64f, altitude);
                    if (habitat <= 0f) continue;
                    compatibleCells++;
                    if (feature > 0.15f) featureCells++;

                    float dValley = DistToValley(x, z, out _);
                    // Preserve a readable, fast ski groove. Grass starts at the route's edge
                    // and eases in rather than popping from a ruler-straight exclusion line.
                    float routeClear = Smooth(14f, 36f, dValley);
                    float dSite = Mathf.Min(Vector2.Distance(new Vector2(x, z), SiteA),
                                    Mathf.Min(Vector2.Distance(new Vector2(x, z), SiteB),
                                              Vector2.Distance(new Vector2(x, z),
                                                               BaseComplexForge.SiteC)));
                    float siteClear = Smooth(125f, 205f, dSite);

                    // Role weight, chosen material, altitude and authored exclusions all agree
                    // before a single tuft is emitted. Dense islands remain dense; the savings
                    // come from making most cells exactly empty rather than thinning everything
                    // into an even rash.
                    float cover = Smooth(0.34f, 0.66f, baseCover);
                    cover *= 1f - Smooth(27f, 36f, slope);     // off the cliff faces
                    cover *= 1f - Smooth(0.30f, 0.55f, rock + scree);
                    cover *= habitat * routeClear * siteClear;
                    cover *= Mathf.Lerp(0.82f, 1.18f, feature);
                    if (cover <= 0f) continue;

                    // Two scales, and ONLY the small one is allowed to reach zero. That
                    // asymmetry is the whole design: gaps must live at clump scale (bare
                    // dirt between tufts, ~26 m) and not at field scale, because a 190 m
                    // noise that gates to zero carves bare holes bigger than the draw
                    // distance. Measured when it did: the primary_route viewpoint had
                    // ZERO instances within 40 m and the first grass 100 m out, which
                    // reads as "occasional grass in the distance", not as a meadow. The
                    // macro term therefore only modulates 0.35-1.0 — it still says where
                    // the grass is richer, it just cannot empty a whole hillside.
                    //
                    // The ramp widths are MEASURED, not guessed. A first pass with wide
                    // ramps (0.44-0.72 / 0.38-0.70) left 82.7% of the map bare; solving
                    // the observed mean instance count back through StochasticRound (which
                    // preserves the mean exactly) put this 3-octave Fbm at sigma ~0.06
                    // about a mean of 0.5 — far tighter than a wide ramp assumes, so most
                    // of the map sat in the ramp's dead zone. Ramps ~2 sigma wide and
                    // centred just below the mean are what keep the clump term BIMODAL:
                    // dense cores next to real gaps, little in between. Uniformity is the
                    // rash; local variance is the meadow.
                    float macro = Fbm(x + 311f, z - 173f, 190f, _offsDetail);
                    float clump = Fbm(x, z, 26f, _offsDetail);
                    float field = Mathf.Lerp(0.35f, 1f, Smooth(0.43f, 0.59f, macro))
                                * Smooth(0.45f, 0.58f, clump);
                    // Feature rings should read as intentional pockets, but still break up at
                    // tuft scale so every rock does not acquire a perfect procedural halo.
                    field = Mathf.Max(field,
                        feature * 0.72f * Smooth(0.42f, 0.57f, clump));
                    if (field <= 0f) continue;

                    // OVER-DISPERSED, and this is what stops the grass reading as a lattice.
                    //
                    // cover * field * MaxPerCell lands around 2.2 over most of the meadow, and
                    // StochasticRound of 2.2 is always 2 or 3 — so every 4 m cell got very
                    // nearly the same number of tufts, and a point process that regular IS a
                    // grid. It showed up as rows of shrubs marching across the hillside, the
                    // most artificial thing in any capture of this map.
                    //
                    // Fix the distribution, not the mean: multiply by a per-cell Exp(1) draw,
                    // whose mean is exactly 1, so every calibrated density above still holds
                    // while cells start coming out empty, ordinary or stuffed. 4 m cells cannot
                    // express structure finer than this any other way — raising DRes doubles
                    // the detail maps on an asset already at 783 MB.
                    //
                    // FADED OUT AS THE CELL FILLS, and that part is measured, not taste. A
                    // multiplicative burst on a cell whose mean is already MaxPerCell has to
                    // overshoot the cell's ceiling half the time, and clamping there threw away
                    // 19% of all instances on the first attempt — precisely in the clump cores
                    // that "dense enough to read as a clump" depends on. Lerping the burst to 1
                    // as the mean approaches the ceiling keeps E[burst] = 1 at every density,
                    // leaves the cores exactly as they were, and spends all the variance on the
                    // thin and medium ground where the grid was legible in the first place.
                    //
                    // Independent per cell on purpose: the 26 m clump term already supplies the
                    // spatially-correlated structure, and correlating this one too would just
                    // move the same regularity to a coarser scale.
                    float mean = cover * field * MaxPerCell;
                    float burst = Mathf.Lerp(-Mathf.Log(1f - 0.9995f * Hash01(dx, dy, 53)),
                                             1f, Mathf.Clamp01(mean / MaxPerCell));
                    int n = StochasticRound(mean * burst, Hash01(dx, dy, 41));
                    // The Exp tail is unbounded and the cell is not. At the densities this
                    // reaches, the cap costs well under 0.1% of instances.
                    n = Mathf.Min(n, MaxPerCell + MaxPerCell / 2);

                    // Ecological split: the valley belt is the moist ground, so green
                    // gathers there and the uplands stay straw. Same moisture field the
                    // splat's own dry/wet term uses, so the two agree — but gated on the
                    // dry-soil weight as well, because valley distance alone put green
                    // tufts on bare mineral aprons that the splat had already called dry.
                    // Grass should match the ground it stands in, not just its map region.
                    float drySoil = splat[dy, dx, 1];
                    float moist = 1f - Smooth(180f, 760f, dValley);
                    float greenShare = (0.10f + 0.58f * moist)
                                     * (1f - Smooth(0.25f, 0.65f, drySoil))
                                     * (1f - Smooth(0.38f, 0.56f, altitude));
                    int nGreen = StochasticRound(n * Mathf.Clamp01(greenShare),
                                                 Hash01(dx, dy, 43));
                    int nDry = n - nGreen;

                    // The far ring keys off the macro field ONLY, so its gaps do not
                    // coincide with the dense layers' gaps. Its own ramp sits above the
                    // mean so it stays a sparse silhouette rather than a second cover
                    // layer — but not so far above that it vanishes (0.52-0.84 measured
                    // out at a 0.03 mean, i.e. invisible).
                    //
                    // It reaches here now in cells where the dense layers came out empty: an
                    // early `if (n <= 0) continue` used to skip them, quietly coupling the far
                    // ring to the very gaps this comment says it must not share. Harmless while
                    // n was almost never 0; not harmless once the burst above started emptying
                    // cells on purpose (it cost the far ring 11% of its instances).
                    int nFar = StochasticRound(cover * Smooth(0.50f, 0.66f, macro) * 2.2f,
                                               Hash01(dx, dy, 47));

                    dryMap[dy, dx] = nDry;
                    greenMap[dy, dx] = nGreen;
                    farMap[dy, dx] = nFar;
                    totalDry += nDry; totalGreen += nGreen; totalFar += nFar;
                    if (nDry + nGreen + nFar > 0) cellsWithGrass++;
                }
            }

            td.SetDetailLayer(0, 0, 0, dryMap);
            td.SetDetailLayer(0, 0, 1, greenMap);
            td.SetDetailLayer(0, 0, 2, farMap);

            // Coverage is the number that decides rash-vs-meadow, so it is logged rather
            // than eyeballed. Bare fraction well under ~50% means the threshold is too
            // soft and the gaps have closed up.
            double cells = (double)DRes * DRes;
            Debug.Log(string.Format(
                "[Forge] Grass detail: {0:N0} dry + {1:N0} green + {2:N0} far instances over " +
                "{3:N0} cells ({4:P1} of the map carries grass, {5:P1} bare); " +
                "{6:N0} material/height-compatible cells, {7:N0} feature-adjacent.",
                totalDry, totalGreen, totalFar, cellsWithGrass,
                cellsWithGrass / cells, 1.0 - cellsWithGrass / cells,
                compatibleCells, featureCells));
            Forge.Ok(TerrainPath + " (3 detail layers, " +
                     (totalDry + totalGreen + totalFar).ToString("N0") + " instances)");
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
        /// RepaintExisting must follow the rocks actually placed by the saved scene rather than
        /// silently inventing a second scatter. A full ForgeTerrain run always regenerates and
        /// passes the new data directly; this is only the targeted repaint path.
        /// </summary>
        static RockScatterData LoadRockScatter(TerrainData td)
        {
            string absolute = Forge.ToAbsolute(ScatterPath);
            if (File.Exists(absolute))
            {
                try
                {
                    RockScatterData data = JsonUtility.FromJson<RockScatterData>(
                        File.ReadAllText(absolute));
                    if (data?.entries != null && data.schemaVersion >= 3)
                        return data;
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Forge] Could not read existing rock scatter for grass: " +
                                     e.Message);
                }
            }

            Debug.LogWarning("[Forge] Rock scatter missing/stale; rebuilding it before grass.");
            return WriteRockScatter(td);
        }

        /// <summary>
        /// Clustered rock scatter: Poisson-ish hillside clusters + scree bands,
        /// lone mid-field rocks and rare large sentinels. Scales are mesh-radius
        /// multipliers (rock meshes are ~1 m radius): 0.4-3 typical, ~5 sentinels.
        /// </summary>
        static RockScatterData WriteRockScatter(TerrainData td)
        {
            // Keep this method independently callable for fast coverage-only rebuilds.
            // A domain reload resets the authored route/noise caches even when the
            // TerrainData itself remains valid.
            _activeValleyPath = ResolveValleyPath();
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
            return data;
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
