using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Bakes the "epic sky" dressing: two moon textures and meshes, a star cubemap
    /// for PhysicallyBasedSky space emission (stars appear at night physically —
    /// no star dome mesh), aurora ribbon meshes + noise, and the HDRP/Unlit
    /// transparent materials (fog disabled) they render with.
    /// Everything is assembled into a camera-anchored SkyRig prefab that SceneForge
    /// instantiates and SkyDirector (runtime) animates. Deterministic (fixed seeds),
    /// idempotent (delete-then-create per asset).
    /// </summary>
    internal static class SkyForge
    {
        const string TexDir = "Assets/ThirdParty/Textures/Sky/";
        const string MeshDir = "Assets/Meshes/Sky/";
        const string MatDir = "Assets/Materials/Sky/";
        const string RigPrefabPath = "Assets/Prefabs/Sky/SkyRig.prefab";
        const string StarCubemapPath = TexDir + "star_space_cube.asset";
        const string VolumeProfilePath = "Assets/Settings/TarsiegeVolumeProfile.asset";

        // Sky HDRI. Staged (not committed — 290 MB) and imported as a cubemap that
        // UrpSetup.CreateSkybox binds to Skybox/Cubemap. See SkyHdri* below.
        const string HdriStagingDir = "ThirdPartyStaging/Sky";
        const string HdriSourceName = "kloofendal_48d_partly_cloudy_puresky_8k.exr";
        internal const string SkyCubemapPath = TexDir + "sky_puresky_cube.exr";

        // Night HDRI, same staging contract as the day sky. UrpSetup builds
        // TarsiegeSky.mat on Tarsiege/SkyboxBlend when BOTH cubes exist and
        // SkyDirector cross-fades them on sun elevation; one cube alone keeps the
        // stock Skybox/Cubemap path.
        const string NightHdriSourceName = "moonless_golf_4k.exr";
        internal const string NightSkyCubemapPath = TexDir + "sky_night_cube.exr";

        /// <summary>
        /// Compass azimuth (deg) of the HDRI's sun at skybox _Rotation 0, measured off
        /// the source EXR: the brightest-texel centroid sits at equirect longitude
        /// 214.26 deg, which Skybox/Cubemap's mapping puts at azimuth 124.26.
        /// UrpSetup rotates the panorama by (this - forged sun yaw) so the painted sun
        /// lands on the directional light instead of the light moving to meet it.
        /// </summary>
        internal const float HdriSunAzimuthDeg = 124.26f;

        /// <summary>
        /// Sun elevation (deg) baked into the HDRI, measured the same way. The forged
        /// sun sits at 46.2 (SkyDirector.SunElevationDeg(0.638)), so the painted disk
        /// is 1.7 deg above the light that casts the shadows — below the threshold
        /// where anyone can see the disagreement, and far cheaper than re-tuning every
        /// lighting constant that was calibrated against 46.2.
        /// </summary>
        internal const float HdriSunElevationDeg = 47.88f;

        // GameLayers.SkyObject. Kept literal so this forge has no dependency on the
        // runtime layer table landing first; ProjectConfigurator names layer 15.
        const int SkyObjectLayer = 15;

        internal static void Run()
        {
            DeleteLegacyPlanetAssets();
            BakeSkyHdri();
            BakeNightSkyHdri();
            BakeMoonAlbedo("moon_albedo_a", 211);
            BakeMoonAlbedo("moon_albedo_b", 977);
            BakeAuroraNoise();
            BakeCloudSpriteAtlas();
            BakeCloudCoverageMaps();
            Cubemap stars = BakeStarCubemap();

            BuildMeshes();
            BuildMaterials();
            AssignSpaceEmission(stars);
            BuildSkyRigPrefab();
        }

        // ===================================================================== hdri

        /// <summary>
        /// Stage the sky HDRI and import it as a cubemap.
        ///
        /// The sky was a bare Skybox/Procedural gradient with no structure at all —
        /// the largest untextured surface on screen in a game whose camera spends half
        /// its time pointed up at jetpack apex. This replaces the gradient with a
        /// photographic sky; UrpSetup.CreateSkybox binds the result.
        ///
        /// The source is CC0 (polyhaven.com/a/kloofendal_48d_partly_cloudy_puresky,
        /// 8K EXR) and 290 MB, so it is staged like every other heavy third-party
        /// input rather than committed, and the imported copy lands under the
        /// gitignored Assets/ThirdParty tree. <b>Missing staging is not an error</b>:
        /// the forge warns and returns, and CreateSkybox falls back to the procedural
        /// sky, so a fresh clone without the fetch still builds a working scene.
        ///
        /// 8192 equirect gives a 2048 cube face, which is 1:1 with screen pixels at
        /// 1440p for this project's 75 deg vertical FOV (~107 deg horizontal) and
        /// over-provisioned at 1080p. BC6H keeps it HDR — the sun disk peaks at 75,264
        /// nits-equivalent against a 0.68 sky mean, and an LDR import would clip that
        /// to white and take the reflection highlights with it.
        /// </summary>
        static void BakeSkyHdri()
        {
            // MEASURED, twice: for a cubemap maxTextureSize caps the FACE, not the source width.
            // An 8192 equirect converts to a natural 4096 face, so both 8192 and 4096 clamped to
            // the same 4096 face (~134 MB with mips). 2048 is the face this project actually
            // wants — 1:1 with screen pixels at 1440p for a 107 deg horizontal FOV, ~33 MB — and
            // is only soft on a native-4K display. Raise to 4096 if 4K sharpness is worth ~100 MB.
            ImportSkyCube(HdriSourceName, SkyCubemapPath, 2048,
                TextureImporterFormat.BC6H,
                "skybox falls back to Skybox/Procedural",
                "Fetch the 8K EXR from " +
                "https://polyhaven.com/a/kloofendal_48d_partly_cloudy_puresky (CC0).");
        }

        /// <summary>
        /// Stage the NIGHT HDRI and import it as a second cubemap.
        ///
        /// The "night sky" up to now was this same daytime panorama dimmed to exposure
        /// 0.035 and tinted dark blue — the source of the muddy night look, because a
        /// crushed daylight sky has a daylight horizon gradient and no airglow.
        /// moonless_golf (polyhaven.com/a/moonless_golf, CC0) is a true moonless night
        /// capture: natural horizon airglow, and only faint baked stars that vanish at a
        /// 1024 face, so it cannot double up with the procedural star dome that owns the
        /// twinkle.
        ///
        /// 1024 faces (~8 MB with mips): a night sky has almost no high-frequency
        /// structure to resolve, and the procedural dome supplies every point source.
        /// <b>Missing staging is not an error</b> — the forge warns and returns, and
        /// UrpSetup keeps the single-cubemap skybox.
        /// </summary>
        static void BakeNightSkyHdri()
        {
            // RGBAHalf, not BC6H: this cube is a near-black smooth airglow gradient that
            // SkyDirector exposure-boosts at night, which is BC6H's pathological case —
            // its per-4x4-block endpoints quantize the gradient into visible mosaics.
            // 1024 faces at half float are ~48 MB of VRAM, paid only at night, at the
            // gain of a perfectly smooth sky.
            ImportSkyCube(NightHdriSourceName, NightSkyCubemapPath, 1024,
                TextureImporterFormat.RGBAHalf,
                "skybox keeps the day-only Skybox/Cubemap path",
                "Fetch the 4K EXR from https://polyhaven.com/a/moonless_golf (CC0).");
        }

        /// <summary>
        /// Copy a staged equirect EXR into Assets/ and import it as an HDR cubemap.
        /// Shared by the day and night skies: same staging contract, same copy-if-changed
        /// and reimport-on-drift guards, only the face size and the warning text differ.
        /// </summary>
        static void ImportSkyCube(string sourceName, string assetPath, int faceSize,
                                  TextureImporterFormat format,
                                  string fallbackNote, string fetchHint)
        {
            string staged = System.IO.Path.Combine(Forge.ProjectRoot, HdriStagingDir, sourceName);
            if (!System.IO.File.Exists(staged))
            {
                Debug.LogWarning("[SkyForge] Sky HDRI not staged at " + HdriStagingDir + "/" +
                                 sourceName + " — " + fallbackNote + ". " + fetchHint);
                return;
            }

            Forge.EnsureFolder(TexDir.TrimEnd('/'));
            string dst = Forge.ToAbsolute(assetPath);

            // Copy only when the source actually changed. The copy plus a BC6H reimport
            // of an 8K HDR cubemap is by far the slowest thing in this forge (minutes),
            // and ForgeSky runs at the head of the full chain — paying it on every run
            // would tax every unrelated re-forge. Length is a coarse change test, but
            // the alternative (hashing 290 MB) costs more than it saves.
            bool copied = false;
            if (!System.IO.File.Exists(dst) ||
                new System.IO.FileInfo(dst).Length != new System.IO.FileInfo(staged).Length)
            {
                System.IO.File.Copy(staged, dst, overwrite: true);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                copied = true;
            }

            if (!(AssetImporter.GetAtPath(assetPath) is TextureImporter ti))
            {
                Debug.LogWarning("[SkyForge] " + assetPath + " has no TextureImporter; " +
                                 fallbackNote + ".");
                return;
            }

            // Reimport only on real drift, for the same reason the copy is guarded.
            bool dirty = copied;
            if (ti.textureShape != TextureImporterShape.TextureCube)
            { ti.textureShape = TextureImporterShape.TextureCube; dirty = true; }
            // Equirectangular (latitude-longitude) source — Unity calls this layout
            // "Cylindrical". Getting it wrong does not fail, it just maps the panorama
            // onto the cube as if it were a cross layout and produces garbage.
            if (ti.generateCubemap != TextureImporterGenerateCubemap.Cylindrical)
            { ti.generateCubemap = TextureImporterGenerateCubemap.Cylindrical; dirty = true; }
            // cubemapConvolution is not on TextureImporter in Unity 6 — it is only
            // reachable through the settings block. Read-modify-write keeps the intent:
            // no convolution, this is a skybox source, not a reflection probe.
            TextureImporterSettings tis = new TextureImporterSettings();
            ti.ReadTextureSettings(tis);
            if (tis.cubemapConvolution != TextureImporterCubemapConvolution.None)
            {
                tis.cubemapConvolution = TextureImporterCubemapConvolution.None;
                ti.SetTextureSettings(tis);
                dirty = true;
            }
            // Linear: EXR carries scene-referred radiance, not sRGB-encoded colour.
            if (ti.sRGBTexture) { ti.sRGBTexture = false; dirty = true; }
            if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; dirty = true; }
            // maxTextureSize caps the FACE here, not the source width — see the callers.
            if (ti.maxTextureSize != faceSize) { ti.maxTextureSize = faceSize; dirty = true; }
            if (ti.wrapMode != TextureWrapMode.Clamp)
            { ti.wrapMode = TextureWrapMode.Clamp; dirty = true; }

            // Shape and HDR-ness must be COMMITTED before the format override is legal. Setting
            // both in one pass logged "format 'RGB HDR Compressed BC6H' ... is not valid with the
            // current texture type 'Default'" — the validity check runs against the serialized
            // state, which at that point was still a plain 2D LDR texture. Unity's own default
            // pick happened to land on BC6H anyway, so this is about determinism, not rescue.
            if (dirty) { ti.SaveAndReimport(); dirty = false; }

            // Compare FORMAT only. `overridden` is meaningless on the default platform settings
            // and does not round-trip, so gating on it would report drift on every single run and
            // trigger the multi-minute BC6H reimport this guard exists to avoid.
            TextureImporterPlatformSettings ps = ti.GetDefaultPlatformTextureSettings();
            if (ps.format != format || ps.maxTextureSize != faceSize)
            {
                ps.format = format;
                ps.maxTextureSize = faceSize;
                ti.SetPlatformTextureSettings(ps);
                dirty = true;
            }

            if (dirty) ti.SaveAndReimport();

            var cube = AssetDatabase.LoadAssetAtPath<Cubemap>(assetPath);
            if (cube == null)
            {
                Debug.LogWarning("[SkyForge] " + assetPath + " did not import as a Cubemap; " +
                                 fallbackNote + ".");
                return;
            }
            Forge.Ok(assetPath + " (cube face " + cube.width + ", " + cube.format + ")");
        }

        // ================================================================= textures

        /// <summary>
        /// The gas-giant planet + ring were cut after the v3 playtest (they crowded
        /// the sky; dusk/night now leans on moons + aurora + stars). Delete their
        /// stale bakes so a re-forge leaves no orphaned assets. Silent when gone.
        /// </summary>
        static void DeleteLegacyPlanetAssets()
        {
            string[] legacy =
            {
                TexDir + "planet_albedo.png",
                TexDir + "planet_ring.png",
                MeshDir + "planet_sphere.asset",
                MeshDir + "ring_annulus.asset",
                MatDir + "M_Planet.mat",
                MatDir + "M_PlanetRing.mat",
            };
            foreach (string path in legacy)
                if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path) != null)
                    AssetDatabase.DeleteAsset(path);
        }

        /// <summary>Grey cratered moon, 1024^2, terminator shading baked (unlit render).</summary>
        static void BakeMoonAlbedo(string name, int seed)
        {
            const int W = 1024, H = 1024;
            var px = new Color32[W * H];
            var rng = new System.Random(seed);
            const int craterCount = 70;
            var cx = new float[craterCount];
            var cy = new float[craterCount];
            var cr = new float[craterCount];
            for (int i = 0; i < craterCount; i++)
            {
                cx[i] = (float)rng.NextDouble();
                cy[i] = (float)rng.NextDouble();
                cr[i] = 0.006f + (float)rng.NextDouble() * 0.035f;
            }
            Vector3 light = new Vector3(-0.18f, 0.30f, 0.94f).normalized; // lon~0 lit: faces viewer after LookRotation

            for (int y = 0; y < H; y++)
            {
                float v = y / (float)(H - 1);
                float lat = (v - 0.5f) * Mathf.PI;
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)(W - 1);
                    float lon = u * 2f * Mathf.PI;
                    float g = 0.52f + (TileableFbm(u, v, 8, 8, 2, seed) - 0.5f) * 0.28f;
                    for (int i = 0; i < craterCount; i++)
                    {
                        float dx = Mathf.Abs(u - cx[i]);
                        if (dx > 0.5f) dx = 1f - dx; // longitude wrap
                        float dy = v - cy[i];
                        float d = Mathf.Sqrt(dx * dx + dy * dy) / cr[i];
                        if (d > 1.4f) continue;
                        if (d < 0.8f) g *= 0.78f + 0.22f * d;                 // floor
                        else if (d < 1.15f) g *= 1.18f;                        // rim
                    }
                    var n = new Vector3(Mathf.Cos(lat) * Mathf.Sin(lon), Mathf.Sin(lat),
                                        Mathf.Cos(lat) * Mathf.Cos(lon));
                    float ndl = Mathf.Max(0f, Vector3.Dot(n, light));
                    g *= 0.05f + 0.95f * Mathf.Pow(ndl, 0.8f);
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(g * 255f), 0, 255);
                    px[y * W + x] = new Color32(b, b, (byte)Mathf.Min(255, b + 6), 255);
                }
            }
            WriteTexture(name, W, H, px);
        }

        /// <summary>
        /// 2x2 atlas of four distinct cumulus puff sprites, 1024^2. Each sprite is a
        /// horizontally-elongated cluster of gaussian blobs with sun-lit tops and
        /// shaded bellies baked in — the shape/light structure the raymarched dome
        /// never had. Alpha is the blob field; rgb carries the top-lit shading.
        /// </summary>
        static void BakeCloudSpriteAtlas()
        {
            const int N = 1024, Cell = N / 2;
            var px = new Color32[N * N];
            var rng = new System.Random(9001);
            for (int cell = 0; cell < 4; cell++)
            {
                int cx0 = (cell % 2) * Cell, cy0 = (cell / 2) * Cell;
                int blobs = 9 + rng.Next(6);
                var bx = new float[blobs]; var by = new float[blobs]; var br = new float[blobs];
                for (int i = 0; i < blobs; i++)
                {
                    bx[i] = 0.5f + ((float)rng.NextDouble() - 0.5f) * 0.62f;
                    by[i] = 0.52f + ((float)rng.NextDouble() - 0.5f) * 0.24f;
                    br[i] = 0.10f + (float)rng.NextDouble() * 0.13f;
                }
                for (int y = 0; y < Cell; y++)
                {
                    float v = y / (float)(Cell - 1);
                    for (int x = 0; x < Cell; x++)
                    {
                        float u = x / (float)(Cell - 1);
                        float field = 0f, top = 0f;
                        for (int i = 0; i < blobs; i++)
                        {
                            float dx = (u - bx[i]) / br[i];
                            float dy = (v - by[i]) / (br[i] * 0.72f);
                            float g = Mathf.Exp(-(dx * dx + dy * dy) * 0.9f);
                            field += g;
                            // how near this pixel is to a blob's upper rim
                            top += g * Mathf.Clamp01((v - by[i]) / br[i] + 0.35f);
                        }
                        float a = Mathf.Clamp01(field * 0.75f - 0.18f);
                        a = Mathf.Pow(a, 1.25f);
                        float lit = field > 1e-4f ? Mathf.Clamp01(top / field) : 0f;
                        float shade = Mathf.Lerp(0.58f, 1.05f, lit);
                        byte c = (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 255f), 0, 255);
                        px[(cy0 + y) * N + (cx0 + x)] =
                            new Color32(c, c, (byte)Mathf.Min(255, c + 5),
                                        (byte)Mathf.RoundToInt(a * 255f));
                    }
                }
            }
            WriteTexture("cloud_sprites", N, N, px);
        }

        /// <summary>
        /// Curtain noise for Tarsiege/SkyAurora, 512^2 RGBA32 — FOUR uncorrelated tileable
        /// fields, not one greyscale mask. The single field baked before forced every
        /// aurora feature to be a scaled read of the same pattern, which is why the
        /// curtains read as one blurry arc: rays, folds and the lower border all moved
        /// together. Each channel is now an independent term the shader composes:
        ///   R  fine ray fbm  48x2  — extreme X:Y anisotropy, i.e. vertical filaments
        ///   G  coarse rays   12x2  — ray bundles / brightness patches over the filaments
        ///   B  folds          4x3  — domain warp: the curtain's plan-view folding
        ///   A  edge           6x1  — height variation of the lower border
        /// </summary>
        static void BakeAuroraNoise()
        {
            const int W = 512, H = 512;
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                // No -1: the shader wraps this texture, so the last row must not repeat
                // the first (the old bake did, and seamed at the wrap).
                float v = y / (float)H;
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)W;
                    // Contrast stretch on the ray field only: a 2-octave lattice fbm spans
                    // roughly [0.2, 0.8], and the shader's pow() sharpening needs the tails
                    // to reach 0 and 1 or every filament resolves to the same mid-grey.
                    float rays = TileableFbm(u, v, 48, 2, 2, 311);
                    rays = Mathf.Clamp01((rays - 0.5f) * 1.7f + 0.5f);
                    float bundles = TileableFbm(u, v, 12, 2, 2, 419);
                    float folds = TileableFbm(u, v, 4, 3, 3, 577);
                    float edge = TileableFbm(u, v, 6, 1, 2, 733);
                    px[y * W + x] = new Color32(
                        (byte)Mathf.RoundToInt(rays * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(bundles) * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(folds) * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(edge) * 255f));
                }
            }
            WriteTexture("aurora_noise", W, H, px);
            // Same import policy as the cloud coverage maps, and for the same reasons plus
            // one: block compression on ADDITIVE filaments shows up as visible banding
            // across the curtain, where a coverage mask only stair-steps its edges.
            ConfigureCoverageImport(TexDir + "aurora_noise.png");
        }

        // ===================================================== cloud coverage maps

        /// <summary>
        /// Weather maps for HDRP VolumetricClouds in <b>Advanced</b> control mode: one
        /// tileable greyscale coverage mask per cloud type (cumulus / altostratus /
        /// cumulonimbus). HDRP's compute combines them into the packed cloud map that
        /// drives where clouds exist and how tall they grow.
        ///
        /// These exist because Simple/preset mode has NO weather map — HDRP feeds the
        /// raymarcher a 1x1 constant (coverage 0.9, one cloud type), so the entire sky
        /// comes from a single 3D shape-noise octave at one scale. That is the uniform
        /// "popcorn" ceiling: every cloud the same size, evenly spread, no clear lanes.
        /// Real skies have coverage structure — clusters, gaps, wind-aligned streets,
        /// and a size hierarchy — and that structure can only come from these maps.
        ///
        /// Sampled with a repeat sampler over the cloud domain, so every map must tile
        /// seamlessly in both axes (TileableFbm guarantees that).
        /// </summary>
        static void BakeCloudCoverageMaps()
        {
            BakeCumulusMap();
            BakeAltostratusMap();
            BakeCumulonimbusMap();
        }

        /// <summary>
        /// Fair-weather cumulus: the hero layer. Broad weather cells gate mid-scale
        /// masses so roughly half the sky stays open blue, and the mass noise is
        /// deliberately anisotropic (fx 9, fy 15) so clumps elongate into wind-aligned
        /// cloud streets instead of isotropic blobs — the strongest photographic cue
        /// that a cumulus field is real.
        /// </summary>
        static void BakeCumulusMap()
        {
            BakeCoverage("cloud_cumulus", 512, (u, v) =>
            {
                // Where weather is active at all: big soft cells, several km across.
                // Gently modulates (0.55-1.35x) rather than gating — a strong gate here
                // collapses the sky into two cloud "continents" with a dead zone between.
                float cells = TileableFbm(u, v, 3, 2, 2, 1201);
                // Individual cloud masses, stretched along X into wind-aligned streets.
                // 3 octaves is what produces the size hierarchy: big masses with smaller
                // puffs shed around them, instead of one uniform puff size everywhere.
                float masses = TileableFbm(u, v, 9, 15, 3, 1301);
                // Ragged mass edges so the coverage silhouette is not smooth.
                float detail = TileableFbm(u, v, 20, 26, 2, 1409);

                // Break the mass edges up before thresholding rather than after. Scaling
                // the finished plateau would drag its edges down into the dead band
                // described below, where they render as nothing instead of as soft edges.
                float field = masses * (0.55f + 0.80f * cells) * (0.96f + 0.08f * detail);

                // A near-BINARY plateau, and both numbers are measured, not taste.
                // HDRP squares coverage when evaluating density, and the response to it
                // is a cliff rather than a ramp — measured on this scene at 1500/4000:
                //   coverage 0.60 -> 0.2% sky covered   (nothing at all)
                //   coverage 0.70 -> 7.4%
                //   coverage 0.80 -> 21.3%
                //   coverage 0.85 -> 24.7%   <- peak
                //   coverage 1.00 -> 22.3%   (saturated)
                // So anything the map writes between ~0.05 and ~0.75 is wasted area: it
                // is not "thin cloud", it is no cloud. The plateau therefore sits at the
                // 0.85 peak and the shoulder is deliberately narrow to spend as little of
                // the map as possible crossing the dead band.
                //
                // The map is mostly FILLED (~79% plateau, ~11% true holes) rather than
                // half-and-half, and that was also measured rather than assumed: a 58%
                // map rendered small, thin, scattered clouds, because chopping coverage
                // up at this scale cuts the 3D shape noise off before it can grow a large
                // coherent mass. Keeping the map mostly open lets the shape noise work at
                // its own scale — big cumulus with real silhouettes — while the holes
                // still supply large-scale weather variation that Simple mode's constant
                // 0.9 cannot. On-screen this reads as roughly a third of the sky clouded.
                return Mathf.Clamp01(Step01(0.32f, 0.41f, field) * 0.85f);
            });
        }

        /// <summary>
        /// Altostratus — used here as a TALL-CLOUD MASK, not as a visible veil.
        ///
        /// On its own this layer can never be seen: its values top out around 0.44, and
        /// coverage below ~0.75 renders nothing (see the response curve on the cumulus
        /// bake). What it actually does is flip the cloud TYPE wherever it overlaps
        /// cumulus, and that raises HDRP's max cloud height from CUMULUS_ONLY (0.5 of the
        /// altitude range) to the full 1.0. So this map is what decides which parts of
        /// the sky get squat fair-weather puffs and which get clouds that tower through
        /// the whole 4 km slab — the single strongest source of vertical variety.
        /// ~35% footprint: a good mix of both, rather than a sky of uniform height.
        /// </summary>
        static void BakeAltostratusMap()
        {
            BakeCoverage("cloud_altostratus", 256, (u, v) =>
            {
                float sheet = TileableFbm(u, v, 2, 3, 3, 2207);
                float fray = TileableFbm(u, v, 7, 11, 2, 2311);
                float cov = Step01(0.62f, 0.88f, sheet);
                return cov * (0.60f + 0.40f * fray) * 0.8f;
            });
        }

        /// <summary>
        /// Cumulonimbus towers, deliberately rare. HDRP gives cumulonimbus precedence
        /// over every other type wherever its coverage is non-zero (and the multiplier
        /// only gates it — it does not scale the height), so this map must be almost
        /// entirely black or a couple of storm cells swallow the whole sky. The high
        /// threshold leaves one or two isolated towers for vertical scale on the skyline.
        /// </summary>
        static void BakeCumulonimbusMap()
        {
            BakeCoverage("cloud_cumulonimbus", 256, (u, v) =>
            {
                // Thresholds sit just under this field's actual peak (~0.93) rather than
                // at a round number: a 2x2 lattice FBM averages out and never reaches 0.8,
                // so the obvious "> 0.8" cut silently yields a fully black map and no
                // towers at all. This lands ~3% coverage at near-full amplitude — two
                // isolated cells that grow to full height instead of a wide weak smear.
                float cell = TileableFbm(u, v, 4, 3, 2, 4101);
                return Step01(0.820f, 0.925f, cell) * 0.9f;
            });
        }

        /// <summary>
        /// Evaluate a coverage function over a tileable UV grid and write it as a
        /// linear (non-sRGB), repeat-wrapped greyscale PNG. HDRP samples these as
        /// Texture2D&lt;float&gt; — only the red channel is read.
        /// </summary>
        static void BakeCoverage(string name, int size, Func<float, float, float> coverage)
        {
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size; // no -1: the map wraps, so it must not repeat an edge row
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    byte c = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(coverage(u, v)) * 255f), 0, 255);
                    px[y * size + x] = new Color32(c, c, c, 255);
                }
            }
            WriteTexture(name, size, size, px);
            ConfigureCoverageImport(TexDir + name + ".png");
        }

        /// <summary>
        /// Coverage maps are data, not colour: sRGB would gamma-bend the thresholds and
        /// Clamp wrap would seam the sky at the domain edge. Compression is off because
        /// block artifacts in a coverage mask become visible cloud-edge stair-stepping.
        /// </summary>
        static void ConfigureCoverageImport(string path)
        {
            if (!(AssetImporter.GetAtPath(path) is TextureImporter ti))
            {
                Debug.LogWarning("[Forge] No TextureImporter at " + path + "; left at import defaults.");
                return;
            }
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = false;
            ti.wrapMode = TextureWrapMode.Repeat;
            ti.filterMode = FilterMode.Bilinear;
            ti.mipmapEnabled = false;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.SaveAndReimport();
        }

        /// <summary>
        /// Star cubemap: ~4500 point stars drawn from a REAL magnitude distribution plus a
        /// milky band with a dust lane and its own resolved granularity, baked into an HDR
        /// cubemap the star dome (Tarsiege/SkyStars) samples.
        ///
        /// The old 85/13/2 brightness tiers are what made the night sky read as uniform
        /// snow: 85% of stars sat inside one narrow band, so the eye found no hierarchy
        /// and no constellations. Real star counts are cumulative in magnitude —
        /// N(&lt; m) ∝ 10^(0.5m) — which puts almost everything at the invisible faint end
        /// and leaves a handful of genuinely bright anchors, for free, at the right ratio.
        /// </summary>
        static Cubemap BakeStarCubemap()
        {
            const int N = 1024;
            var faces = new Color[6][];
            for (int f = 0; f < 6; f++)
                faces[f] = new Color[N * N];

            // Milky band: gaussian falloff around a tilted great circle, modulated
            // by seam-free 3D value noise, with a dark dust lane cut through it.
            Vector3 bandNormal = new Vector3(0.35f, 0.85f, 0.4f).normalized;
            for (int f = 0; f < 6; f++)
            {
                Color[] buf = faces[f];
                for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    Vector3 dir = FaceDir(f, x, y, N);
                    float d = Vector3.Dot(dir, bandNormal) / 0.16f;
                    float band = Mathf.Exp(-d * d);
                    if (band < 0.01f) continue;
                    float n = ValueNoise3(dir * 9f) * 0.7f + ValueNoise3(dir * 23f) * 0.3f;
                    // 0.16 rather than 0.08: at the old multiplier the band was below the
                    // threshold where ACES leaves it distinguishable from black.
                    float i = band * (0.015f + 0.16f * n * n);
                    // Dust lane. The Milky Way's defining feature at naked eye is not its
                    // glow but the Great Rift splitting it — an even glowing band reads as
                    // a rendering artifact. Offset from the band centre and ragged.
                    float lane = Mathf.Exp(-Mathf.Pow((d - 0.35f) / 0.55f, 2f));
                    i *= 1f - 0.70f * lane * (0.55f + 0.45f * ValueNoise3(dir * 5f));
                    buf[y * N + x] = new Color(i * 0.75f, i * 0.82f, i, 0f);
                }
            }

            var rng = new System.Random(4242);
            const int starCount = 4500;
            for (int s = 0; s < starCount; s++)
                PlaceStar(faces, N, RandomOnSphere(rng), SampleMagnitude(rng), rng);

            // Band granularity: ~1500 faint stars rejection-sampled INSIDE the band, so the
            // milky way resolves into points near its core instead of staying a smooth
            // smear. Only the faint end — anything brighter would be a catalogue star and
            // the isotropic pass above already places those.
            int placed = 0;
            for (int guard = 0; placed < 1500 && guard < 200000; guard++)
            {
                Vector3 dir = RandomOnSphere(rng);
                float d = Vector3.Dot(dir, bandNormal) / 0.16f;
                if (rng.NextDouble() > Mathf.Exp(-d * d)) continue;
                PlaceStar(faces, N, dir, 4.5f + (float)rng.NextDouble() * 2.0f, rng);
                placed++;
            }

            // Bilinear is load-bearing: point sampling is what turned the gaussian
            // splats into hard squares and the milky band into blocky noise.
            var cube = new Cubemap(N, TextureFormat.RGBAHalf, false)
            { name = "star_space_cube", filterMode = FilterMode.Bilinear };
            for (int f = 0; f < 6; f++)
                cube.SetPixels(faces[f], (CubemapFace)f);
            cube.Apply(false, false); // stays readable so the asset serializes pixel data
            Forge.CreateAsset(cube, StarCubemapPath);
            return AssetDatabase.LoadAssetAtPath<Cubemap>(StarCubemapPath);
        }

        /// <summary>
        /// Inverse-CDF sample of apparent magnitude over m ∈ [-1.5, 6.5] (Sirius to the
        /// naked-eye limit) for the cumulative law N(&lt; m) ∝ 10^(0.5m). Inverting it is
        /// one log: 10^(0.5m) is uniform between the endpoints' values.
        /// </summary>
        static float SampleMagnitude(System.Random rng)
        {
            const float lo = 0.17783f;   // 10^(0.5 * -1.5)
            const float hi = 1778.28f;   // 10^(0.5 *  6.5)
            float k = lo + (float)rng.NextDouble() * (hi - lo);
            return 2f * Mathf.Log10(k);
        }

        /// <summary>
        /// Splat one star of apparent magnitude <paramref name="m"/>. Intensity is the
        /// photometric relation 6 * 10^(-0.4m) — a five-magnitude span is exactly a
        /// factor of 100, which is the dynamic range the old three tiers flattened away.
        /// Hero stars additionally get the halo and diffraction spikes a real camera (and
        /// a real eye, through lashes) produces on the brightest few.
        /// </summary>
        static void PlaceStar(Color[][] faces, int n, Vector3 dir, float m, System.Random rng)
        {
            float intensity = 6f * Mathf.Pow(10f, -0.4f * m);
            // Slight temperature variation: cool blue-white to warm.
            float warm = (float)rng.NextDouble();
            var c = new Color(Mathf.Lerp(0.75f, 1f, warm), Mathf.Lerp(0.85f, 0.95f, warm),
                              Mathf.Lerp(1f, 0.75f, warm)) * intensity;
            DirToPixel(dir, n, out int face, out int px, out int py);
            Color[] buf = faces[face];
            Splat(buf, n, px, py, c);
            if (intensity <= HeroIntensity) return;

            // Wide faint halo: ~15% of the core's energy spread over sigma 2.2. This is
            // what separates "bright star" from "brighter dot" — the core alone saturates
            // and stops reading as brighter past a point, the halo keeps scaling.
            SplatGaussian(buf, n, px, py, c, 2.2f, 5, 0.15f * SplatEnergy);
            // Diffraction spikes along the two axes. Single-texel wide, exponential
            // falloff; c already carries the star's intensity.
            for (int d = 1; d <= 5; d++)
            {
                float w = 0.25f * Mathf.Exp(-d / 1.8f);
                AddTexel(buf, n, px + d, py, c * w);
                AddTexel(buf, n, px - d, py, c * w);
                AddTexel(buf, n, px, py + d, c * w);
                AddTexel(buf, n, px, py - d, c * w);
            }
        }

        /// <summary>
        /// Intensity above which a star gets a halo and spikes. DERIVED, not chosen: the
        /// cumulative law puts ~10 of 4500 stars brighter than m = 1.23, and
        /// 6 * 10^(-0.4 * 1.23) = 1.93. (The design note's "intensity &gt; 8" is the same
        /// idea with the arithmetic run against a different constant — 8 lands ~1 star,
        /// which is not a sky with hero anchors in it.)
        /// </summary>
        const float HeroIntensity = 2.0f;

        /// <summary>Total energy the core PSF deposits per unit colour — the historical
        /// calibration every star brightness downstream was tuned against.</summary>
        const float SplatEnergy = 2.44f;

        static void Splat(Color[] buf, int n, int x, int y, Color c)
        {
            // True gaussian PSF over 5x5. The old 3x3 plus-shape concentrated ~41% of
            // the energy in one texel; at 1024 faces one texel is ~4 screen px at 1440p,
            // so stars rendered as hard squares. Sigma 0.6 (was 1.0): 1-2 texel cores
            // rather than blobs, which is the other half of the uniform-snow look. The
            // normalization is re-derived for it — the 5x5 kernel sums to 2.27 at this
            // sigma, so total deposited energy stays at the calibrated SplatEnergy.
            const float sigma = 0.6f, norm = SplatEnergy / 2.27f;
            for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                int px = x + dx, py = y + dy;
                if (px < 0 || px >= n || py < 0 || py >= n) continue;
                float w = Mathf.Exp(-(dx * dx + dy * dy) / (2f * sigma * sigma)) * norm;
                int i = py * n + px;
                buf[i] += c * w;
            }
        }

        /// <summary>
        /// Gaussian splat of arbitrary sigma/radius that deposits exactly
        /// <paramref name="energy"/> * c. The kernel is summed first rather than assumed:
        /// at sigma 2.2 a radius-5 window truncates enough tail that a closed-form
        /// normalization would be visibly wrong.
        /// </summary>
        static void SplatGaussian(Color[] buf, int n, int x, int y, Color c,
                                  float sigma, int radius, float energy)
        {
            float sum = 0f;
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
                sum += Mathf.Exp(-(dx * dx + dy * dy) / (2f * sigma * sigma));
            if (sum <= 0f) return;
            float k = energy / sum;
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
                AddTexel(buf, n, x + dx, y + dy,
                         c * (Mathf.Exp(-(dx * dx + dy * dy) / (2f * sigma * sigma)) * k));
        }

        /// <summary>Additive write with bounds rejection. Cube faces do not wrap — a
        /// spike that runs off an edge is dropped rather than wrapping to the far side.</summary>
        static void AddTexel(Color[] buf, int n, int x, int y, Color c)
        {
            if (x < 0 || x >= n || y < 0 || y >= n) return;
            buf[y * n + x] += c;
        }

        // Standard cubemap face conventions (kept consistent with DirToPixel below;
        // stars are isotropic so a global flip would be invisible anyway).
        static Vector3 FaceDir(int face, int x, int y, int n)
        {
            float uc = 2f * (x + 0.5f) / n - 1f;
            float vc = 2f * (y + 0.5f) / n - 1f;
            switch (face)
            {
                case 0: return new Vector3(1f, -vc, -uc).normalized;   // +X
                case 1: return new Vector3(-1f, -vc, uc).normalized;   // -X
                case 2: return new Vector3(uc, 1f, vc).normalized;     // +Y
                case 3: return new Vector3(uc, -1f, -vc).normalized;   // -Y
                case 4: return new Vector3(uc, -vc, 1f).normalized;    // +Z
                default: return new Vector3(-uc, -vc, -1f).normalized; // -Z
            }
        }

        static void DirToPixel(Vector3 d, int n, out int face, out int x, out int y)
        {
            float ax = Mathf.Abs(d.x), ay = Mathf.Abs(d.y), az = Mathf.Abs(d.z);
            float uc, vc, m;
            if (ax >= ay && ax >= az)
            {
                m = ax;
                if (d.x > 0) { face = 0; uc = -d.z / m; vc = -d.y / m; }
                else { face = 1; uc = d.z / m; vc = -d.y / m; }
            }
            else if (ay >= az)
            {
                m = ay;
                if (d.y > 0) { face = 2; uc = d.x / m; vc = d.z / m; }
                else { face = 3; uc = d.x / m; vc = -d.z / m; }
            }
            else
            {
                m = az;
                if (d.z > 0) { face = 4; uc = d.x / m; vc = -d.y / m; }
                else { face = 5; uc = -d.x / m; vc = -d.y / m; }
            }
            x = Mathf.Clamp((int)((uc + 1f) * 0.5f * n), 0, n - 1);
            y = Mathf.Clamp((int)((vc + 1f) * 0.5f * n), 0, n - 1);
        }

        static Vector3 RandomOnSphere(System.Random rng)
        {
            // Marsaglia gaussian triplet, normalized.
            float G()
            {
                double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
                return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
            }
            var v = new Vector3(G(), G(), G());
            return v.sqrMagnitude < 1e-8f ? Vector3.up : v.normalized;
        }

        // ============================================================ noise helpers

        /// <summary>GLSL-style smoothstep: 0 at edge0, 1 at edge1 (Mathf.SmoothStep
        /// interpolates between its first two args instead — not what fades need).</summary>
        static float Step01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + seed * 1442695041;
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0x7fffffff) / (float)0x7fffffff;
            }
        }

        /// <summary>Lattice value noise, wrapped modulo (fx, fy) — tiles in both axes.</summary>
        static float TileableNoise(float u, float v, int fx, int fy, int seed)
        {
            float x = u * fx, y = v * fy;
            int x0 = (int)Mathf.Floor(x), y0 = (int)Mathf.Floor(y);
            float tx = Mathf.SmoothStep(0f, 1f, x - x0);
            float ty = Mathf.SmoothStep(0f, 1f, y - y0);
            int x1 = x0 + 1, y1 = y0 + 1;
            float a = Hash(((x0 % fx) + fx) % fx, ((y0 % fy) + fy) % fy, seed);
            float b = Hash(((x1 % fx) + fx) % fx, ((y0 % fy) + fy) % fy, seed);
            float c = Hash(((x0 % fx) + fx) % fx, ((y1 % fy) + fy) % fy, seed);
            float d = Hash(((x1 % fx) + fx) % fx, ((y1 % fy) + fy) % fy, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
        }

        static float TileableFbm(float u, float v, int fx, int fy, int octaves, int seed)
        {
            float sum = 0f, amp = 0.5f, total = 0f;
            for (int o = 0; o < octaves; o++)
            {
                sum += TileableNoise(u, v, fx << o, fy << o, seed + o * 101) * amp;
                total += amp;
                amp *= 0.5f;
            }
            return sum / total;
        }

        /// <summary>Trilinear 3D value noise (seam-free on the sphere; cubemap band).</summary>
        static float ValueNoise3(Vector3 p)
        {
            int x0 = (int)Mathf.Floor(p.x), y0 = (int)Mathf.Floor(p.y), z0 = (int)Mathf.Floor(p.z);
            float tx = Mathf.SmoothStep(0f, 1f, p.x - x0);
            float ty = Mathf.SmoothStep(0f, 1f, p.y - y0);
            float tz = Mathf.SmoothStep(0f, 1f, p.z - z0);
            float Corner(int i, int j, int k) => Hash(x0 + i, (y0 + j) * 57, 811 + (z0 + k) * 113);
            float c00 = Mathf.Lerp(Corner(0, 0, 0), Corner(1, 0, 0), tx);
            float c10 = Mathf.Lerp(Corner(0, 1, 0), Corner(1, 1, 0), tx);
            float c01 = Mathf.Lerp(Corner(0, 0, 1), Corner(1, 0, 1), tx);
            float c11 = Mathf.Lerp(Corner(0, 1, 1), Corner(1, 1, 1), tx);
            return Mathf.Lerp(Mathf.Lerp(c00, c10, ty), Mathf.Lerp(c01, c11, ty), tz);
        }

        static void WriteTexture(string name, int w, int h, Color32[] px)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels32(px);
            tex.Apply();
            Forge.WritePngAndImport(TexDir + name + ".png", tex);
            UnityEngine.Object.DestroyImmediate(tex);
        }

        // =================================================================== meshes

        static void BuildMeshes()
        {
            SaveMesh("moon_sphere", UvSphere(0.5f, 24, 16));
            SaveMesh("aurora_ribbon_a", AuroraRibbon(3, 0.20f));
            SaveMesh("aurora_ribbon_b", AuroraRibbon(17, 0.32f));
            SaveMesh("aurora_ribbon_c", AuroraRibbon(29, 0.14f));
        }

        static void SaveMesh(string name, Mesh mesh)
        {
            mesh.name = name;
            Forge.CreateAsset(mesh, MeshDir + name + ".asset");
        }

        /// <summary>Unit-diameter UV sphere (radius passed for clarity), u = lon, v = lat.</summary>
        static Mesh UvSphere(float radius, int lonSegs, int latSegs)
        {
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            for (int la = 0; la <= latSegs; la++)
            {
                float fv = la / (float)latSegs;
                float lat = (fv - 0.5f) * Mathf.PI;
                for (int lo = 0; lo <= lonSegs; lo++)
                {
                    float fu = lo / (float)lonSegs;
                    float lon = fu * 2f * Mathf.PI;
                    v.Add(new Vector3(Mathf.Cos(lat) * Mathf.Sin(lon), Mathf.Sin(lat),
                                      Mathf.Cos(lat) * Mathf.Cos(lon)) * radius);
                    uv.Add(new Vector2(fu, fv));
                }
            }
            int stride = lonSegs + 1;
            for (int la = 0; la < latSegs; la++)
            for (int lo = 0; lo < lonSegs; lo++)
            {
                int a = la * stride + lo, b = a + 1, c = a + stride, d = c + 1;
                t.Add(a); t.Add(c); t.Add(d);
                t.Add(a); t.Add(d); t.Add(b);
            }
            return FinishMesh(v, uv, null, t);
        }

        /// <summary>
        /// Unit aurora curtain: X = length [-0.5, 0.5], Y = height [0, 1], bowed in Z.
        /// 96x16 grid (was 40x8): the shader now derives its shape from height above a
        /// noisy lower border, and a 40-segment ribbon quantises that border into visible
        /// steps. 1649 verts per ribbon, five ribbons — still nothing.
        /// Vertex alpha fades the top, bottom edge, and both ends.
        /// </summary>
        static Mesh AuroraRibbon(int seed, float bow)
        {
            const int lengthSegs = 96, heightSegs = 16;
            var rng = new System.Random(seed);
            float wobblePhase = (float)rng.NextDouble() * 10f;
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var col = new List<Color>();
            var t = new List<int>();
            for (int h = 0; h <= heightSegs; h++)
            {
                float fy = h / (float)heightSegs;
                for (int l = 0; l <= lengthSegs; l++)
                {
                    float fx = l / (float)lengthSegs;
                    float x = fx - 0.5f;
                    // Second S-curve term at ~half a period across the ribbon: the single
                    // arc bowed the curtain uniformly, so it presented the same silhouette
                    // from every angle. Two incommensurate arcs fold it in PLAN view, which
                    // is what produces parallax between the near and far halves when the
                    // player strafes — the strongest cue that the curtain has depth.
                    float z = Mathf.Sin(fx * Mathf.PI) * bow
                              + Mathf.Sin(fx * 3.1f + wobblePhase) * bow * 1.6f
                              + Mathf.Sin(fx * 9f + wobblePhase) * 0.03f;
                    v.Add(new Vector3(x, fy, z));
                    uv.Add(new Vector2(fx, fy));
                    // Bright lower rim, slow fade that keeps the curtain readable to
                    // ~90% height (the old 25% cutoff rendered as a thin tape strip),
                    // soft ends. Consumed by Tarsiege/SkyAurora via COLOR semantics.
                    float aV = Step01(0f, 0.06f, fy) * (1f - Step01(0.55f, 0.92f, fy));
                    float aH = Step01(0f, 0.12f, fx) * (1f - Step01(0.88f, 1f, fx));
                    // Altitude hue: emerald base -> teal midriff -> violet crown, the
                    // classic oxygen/nitrogen emission stack.
                    Color hue = fy < 0.45f
                        ? Color.Lerp(new Color(0.20f, 1.00f, 0.42f),
                                     new Color(0.16f, 0.75f, 0.85f), fy / 0.45f)
                        : Color.Lerp(new Color(0.16f, 0.75f, 0.85f),
                                     new Color(0.52f, 0.28f, 0.95f), (fy - 0.45f) / 0.55f);
                    hue.a = aV * aH;
                    col.Add(hue);
                }
            }
            int stride = lengthSegs + 1;
            for (int h = 0; h < heightSegs; h++)
            for (int l = 0; l < lengthSegs; l++)
            {
                int a = h * stride + l, b = a + 1, c = a + stride, d = c + 1;
                t.Add(a); t.Add(c); t.Add(d);
                t.Add(a); t.Add(d); t.Add(b);
                t.Add(a); t.Add(d); t.Add(c); // back face
                t.Add(a); t.Add(b); t.Add(d);
            }
            return FinishMesh(v, uv, col, t);
        }

        static Mesh FinishMesh(List<Vector3> v, List<Vector2> uv, List<Color> col, List<int> t)
        {
            var mesh = new Mesh();
            if (v.Count > 65000)
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(v);
            mesh.SetUVs(0, uv);
            if (col != null) mesh.SetColors(col);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // ================================================================ materials

        static void BuildMaterials()
        {
            // HDRP/Unlit _UnlitColor is POST-exposure (display-relative): these
            // ~0.3-1.5 values read the same at any EV — never physical nits.
            CreateUnlit("M_Moon", TexDir + "moon_albedo_a.png",
                Color.white * 1.1f, additive: false, sortPriority: -60);
            CreateUnlit("M_Moon_B", TexDir + "moon_albedo_b.png",
                Color.white * 1.0f, additive: false, sortPriority: -60);
            // Aurora shows only at night (sun < -8°). Hue, rays, folds and the lower
            // border are all fragment-derived in Tarsiege/SkyAurora off the four-channel
            // noise bake — Metal binds the ribbon vertex colors as white regardless of
            // what the mesh carries, so nothing may depend on them.
            CreateAuroraMaterial();
            CreateUnlit("M_Contrail", null,
                new Color(0.92f, 0.94f, 1f) * 1.5f, additive: false, sortPriority: -30,
                alpha: 0.4f);
            CreateUnlit("M_SkyStreak", null,
                new Color(1f, 0.86f, 0.62f) * 2.5f, additive: true, sortPriority: -30);

            CreateStarMaterial();
            CreateCloudMaterial();
        }

        /// <summary>
        /// Star dome material. The cubemap baked by <see cref="BakeStarCubemap"/> was written for
        /// HDRP's PhysicallyBasedSky.spaceEmissionTexture and has had no consumer since the port,
        /// so night skies were empty. Same asset, new shader.
        /// </summary>
        static void CreateStarMaterial()
        {
            Shader shader = Shader.Find("Tarsiege/SkyStars");
            if (shader == null)
            {
                Debug.LogError("[SkyForge] Tarsiege/SkyStars not found — stars skipped.");
                return;
            }
            var mat = new Material(shader) { name = "M_Stars" };
            var cube = AssetDatabase.LoadAssetAtPath<Cubemap>(StarCubemapPath);
            if (cube != null) mat.SetTexture("_StarCube", cube);
            else Debug.LogWarning("[SkyForge] star cubemap missing at " + StarCubemapPath);
            mat.SetFloat("_Intensity", 1f);      // SkyDirector fades this with sun elevation
            mat.SetColor("_Tint", new Color(0.92f, 0.95f, 1f, 1f));
            mat.SetFloat("_Twinkle", 0.25f);
            Forge.CreateAsset(mat, MatDir + "M_Stars.mat");
        }

        /// <summary>Aurora curtain material (Tarsiege/SkyAurora, vertex-color driven).</summary>
        static void CreateAuroraMaterial()
        {
            Shader shader = Shader.Find("Tarsiege/SkyAurora");
            if (shader == null)
            {
                Debug.LogError("[SkyForge] Tarsiege/SkyAurora not found — aurora skipped.");
                return;
            }
            var mat = new Material(shader) { name = "M_Aurora" };
            var noise = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "aurora_noise.png");
            if (noise != null) mat.SetTexture("_NoiseTex", noise);
            // CALIBRATED: 2.2 clipped every visible texel past ACES white (postExposure
            // bias +1.42 compounds); 0.4 keeps the base bright while the curtain body
            // holds its green-teal-violet vertex hue.
            mat.SetFloat("_Intensity", 0.55f);   // SkyDirector fades via _Fade
            mat.SetFloat("_Fade", 1f);
            Forge.CreateAsset(mat, MatDir + "M_Aurora.mat");
        }

        /// <summary>
        /// Cloud dome material. Raymarched slab rather than billboards, so the layer holds up
        /// while the camera turns and climbs — Tarsiege's whole traversal is vertical.
        /// </summary>
        static void CreateCloudMaterial()
        {
            Shader shader = Shader.Find("Tarsiege/SkyCloudSprites");
            if (shader == null)
            {
                Debug.LogError("[SkyForge] Tarsiege/SkyCloudSprites not found — clouds skipped.");
                return;
            }
            var mat = new Material(shader) { name = "M_Clouds" };
            // Photoreal CC0 cloud photography (OlegVegan, itch.io) staged by the
            // asset run; falls back to the procedural bake if the staging is absent.
            string staged = System.IO.Path.Combine(Forge.ProjectRoot,
                "ThirdPartyStaging/CloudSprites/cloud_photo_atlas.png");
            if (System.IO.File.Exists(staged))
            {
                System.IO.File.Copy(staged,
                    System.IO.Path.Combine(Forge.ProjectRoot, TexDir + "cloud_photo_atlas.png"),
                    overwrite: true);
                AssetDatabase.ImportAsset(TexDir + "cloud_photo_atlas.png",
                    ImportAssetOptions.ForceSynchronousImport);
                if (AssetImporter.GetAtPath(TexDir + "cloud_photo_atlas.png") is TextureImporter ti)
                {
                    ti.sRGBTexture = true;
                    ti.alphaIsTransparency = true;
                    ti.wrapMode = TextureWrapMode.Clamp;
                    ti.maxTextureSize = 4096;
                    ti.SaveAndReimport();
                }
            }
            var atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "cloud_photo_atlas.png");
            if (atlas == null)
                atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "cloud_sprites.png");
            if (atlas != null) mat.SetTexture("_CloudAtlas", atlas);
            mat.SetColor("_SunColor", new Color(1f, 0.99f, 0.96f, 1f));
            mat.SetFloat("_Intensity", 1f);
            mat.SetFloat("_Coverage", 0.5f);
            Forge.CreateAsset(mat, MatDir + "M_Clouds.mat");
        }

        /// <summary>
        /// Inward-facing UV sphere for the star and cloud domes. Normals point inward because the
        /// camera sits at the centre; the shaders cull front faces to match.
        /// </summary>
        static Mesh BuildDomeMesh(string name, int segments, int rings, bool hemisphere)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            float maxLat = hemisphere ? 0.5f : 1f;   // fraction of pi covered from the top

            for (int y = 0; y <= rings; y++)
            {
                float v = (float)y / rings * maxLat;
                float theta = v * Mathf.PI;
                for (int x = 0; x <= segments; x++)
                {
                    float u = (float)x / segments;
                    float phi = u * Mathf.PI * 2f;
                    verts.Add(new Vector3(
                        Mathf.Sin(theta) * Mathf.Cos(phi),
                        Mathf.Cos(theta),
                        Mathf.Sin(theta) * Mathf.Sin(phi)));
                }
            }
            for (int y = 0; y < rings; y++)
            {
                for (int x = 0; x < segments; x++)
                {
                    int a = y * (segments + 1) + x;
                    int b = a + segments + 1;
                    // Reversed winding: the camera sits inside the dome, so the faces must
                    // point inward. With outward winding every triangle is back-facing from the
                    // centre and culling removes the entire dome silently.
                    tris.Add(a); tris.Add(a + 1); tris.Add(b);
                    tris.Add(a + 1); tris.Add(b + 1); tris.Add(b);
                }
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            // Real bounds. An earlier attempt forced a 20000-unit box here to "never cull", which
            // scaled to 104 million units on the instance and made the domes vanish entirely —
            // bounds that large defeat the culling system rather than bypassing it. The dome is
            // centred on the camera anyway, so its true bounds always contain the view.
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// HDRP/Unlit, SurfaceType Transparent, fog disabled (mandatory: the height
        /// fog band would otherwise fully swallow anything near the horizon at
        /// 4.5-5 km), sorted at the head of the transparent queue.
        /// </summary>
        /// <summary>
        /// URP/Unlit sky element. The HDRP names this was written against (_UnlitColor,
        /// _UnlitColorMap, _SurfaceType, _BlendMode) do not exist on URP/Unlit and fail
        /// silently, which left every SkyRig element opaque white and blew out the night sky.
        /// URP surface state has to be driven explicitly: _Surface, _Blend, blend factors,
        /// ZWrite, render queue and the _ALPHAPREMULTIPLY_ON / _SURFACE_TYPE_TRANSPARENT keywords.
        /// </summary>
        static void CreateUnlit(string name, string texPath, Color hdrColor, bool additive,
                                float sortPriority, bool doubleSided = false, float alpha = 1f)
        {
            Shader shader = UrpShaders.Find(UrpShaders.Unlit);
            if (shader == null)
                throw new InvalidOperationException("URP Unlit shader not found — is URP active?");
            var mat = new Material(shader) { name = name };

            mat.SetColor("_BaseColor", new Color(hdrColor.r, hdrColor.g, hdrColor.b, alpha));
            if (texPath != null)
            {
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
                if (tex != null) mat.SetTexture("_BaseMap", tex);
                else Debug.LogWarning("[Forge] " + name + ": texture missing at " + texPath);
            }

            // Transparent surface, additive or alpha.
            SafeSetFloat(mat, "_Surface", 1f);
            SafeSetFloat(mat, "_Blend", additive ? 2f : 0f);
            SafeSetFloat(mat, "_ZWrite", 0f);
            SafeSetFloat(mat, "_Cull", doubleSided ? 0f : 2f);
            SafeSetFloat(mat, "_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            SafeSetFloat(mat, "_DstBlend", additive
                ? (float)UnityEngine.Rendering.BlendMode.One
                : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            // sortPriority carried over as a render-queue offset (HDRP had a dedicated field).
            mat.renderQueue =
                (int)UnityEngine.Rendering.RenderQueue.Transparent + Mathf.RoundToInt(sortPriority);

            Forge.CreateAsset(mat, MatDir + name + ".mat");
        }

        static void SafeSetFloat(Material m, string prop, float v)
        {
            if (m.HasProperty(prop)) m.SetFloat(prop, v);
            else Debug.LogWarning("[Forge] " + m.name + " lacks property " + prop);
        }

        // ===================================================== profile star wiring

        /// <summary>
        /// Wire the star cubemap into the main profile's PhysicallyBasedSky when the
        /// profile already exists (SetupHdrp also does this on its next run, so
        /// either ordering works). Null-guarded reflection, log-and-skip.
        /// </summary>
        static void AssignSpaceEmission(Cubemap stars)
        {
            if (stars == null) return;
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            if (profile == null)
            {
                Debug.Log("[Forge] Main volume profile not baked yet; SetupHdrp will wire stars.");
                return;
            }
            VolumeComponent pbs = null;
            foreach (var comp in profile.components)
                if (comp != null && comp.GetType().Name == "PhysicallyBasedSky") { pbs = comp; break; }
            if (pbs == null)
            {
                Debug.LogWarning("[Forge] PhysicallyBasedSky not on profile; stars skipped.");
                return;
            }
            SetVolumeParam(pbs, "spaceEmissionTexture", stars);
            SetVolumeParam(pbs, "spaceEmissionMultiplier", 40f);
            EditorUtility.SetDirty(profile);
            Forge.Ok(VolumeProfilePath + " (spaceEmissionTexture)");
        }

        /// <summary>Null-guarded reflection set of a VolumeParameter (HDRP drift tolerant).</summary>
        static void SetVolumeParam(VolumeComponent comp, string fieldName, object value)
        {
            try
            {
                var f = comp.GetType().GetField(fieldName,
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                if (f == null)
                {
                    Debug.LogWarning("[Forge] " + comp.GetType().Name + "." + fieldName +
                                     " not found; skipped.");
                    return;
                }
                object param = f.GetValue(comp);
                if (param == null) return;
                param.GetType().GetProperty("overrideState")?.SetValue(param, true);
                var valueProp = param.GetType().GetProperty("value");
                if (valueProp == null) return;
                Type vt = valueProp.PropertyType;
                object converted = vt.IsInstanceOfType(value) ? value : Convert.ChangeType(value, vt);
                valueProp.SetValue(param, converted);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] Failed to set " + comp.GetType().Name + "." +
                                 fieldName + ": " + e.Message);
            }
        }

        // ================================================================== sky rig

        /// <summary>
        /// Camera-anchored celestial rig. SceneForge instantiates this prefab and
        /// SkyDirector repositions the root to the camera every frame (objects sit
        /// at 4.5-5 km — inside farClip 6000, no parallax). Two moons + aurora only:
        /// the gas-giant planet + ring were cut after the v3 playtest (SceneForge's
        /// FindRenderer wiring and SkyDirector both null-tolerate the missing
        /// Planet/PlanetRing children).
        /// </summary>
        static void BuildSkyRigPrefab()
        {
            var root = new GameObject("SkyRig");
            try
            {
                // Star dome first so it sorts behind everything else.
                AddDome(root, "StarDome", "sky_star_dome", "M_Stars", 5200f, sphere: true);
                AddCloudSprites(root);

                var moonA = CelestialChild(root, "Moon_A", "moon_sphere", "M_Moon",
                    Dir(155f, 22f) * 4500f, 240f);
                moonA.transform.rotation =
                    Quaternion.LookRotation(-moonA.transform.position.normalized);
                var moonB = CelestialChild(root, "Moon_B", "moon_sphere", "M_Moon_B",
                    Dir(300f, 9f) * 4600f, 140f);
                moonB.transform.rotation =
                    Quaternion.LookRotation(-moonB.transform.position.normalized);

                // Aurora curtains in the northern sky; SkyDirector toggles and animates
                // them (active when sun < -8 deg). TALLER AND LOWER than the first pass:
                // Y scale 1800-2600 (was 800-1500) and base elevations dropped 8-10 deg,
                // so the curtains tower from near the horizon toward the zenith instead of
                // sitting as short bands overhead where a horizon-framed camera clips them.
                //
                // The placement RADII come in with the height (4100-4500 -> 3500-4000)
                // because the ribbon's origin is its BASE: world distance to the top vertex
                // is sqrt((r cos e)^2 + (r sin e + Y)^2), and at the old radii the tallest
                // curtain reached 6509 m — past the 6000 m far clip, which silently clips
                // the top of the curtain rather than failing. Every entry below tops out
                // between 4700 and 5750 m.
                var aurora = new GameObject("Aurora");
                aurora.transform.SetParent(root.transform, false);
                PlaceRibbon(aurora, "Ribbon_0", "aurora_ribbon_a", Dir(352f, 52f) * 3800f,
                    new Vector3(3400f, 2000f, 1200f), 352f);
                PlaceRibbon(aurora, "Ribbon_1", "aurora_ribbon_b", Dir(8f, 60f) * 3600f,
                    new Vector3(2800f, 2300f, 1200f), 8f);
                PlaceRibbon(aurora, "Ribbon_2", "aurora_ribbon_c", Dir(337f, 56f) * 3500f,
                    new Vector3(2400f, 1800f, 1000f), 337f);
                // Deeper pair pulls the display down toward the horizon band, where a
                // horizon-framed night camera actually sees it, and layers parallax.
                PlaceRibbon(aurora, "Ribbon_3", "aurora_ribbon_a", Dir(322f, 36f) * 4000f,
                    new Vector3(3800f, 2400f, 1300f), 322f);
                PlaceRibbon(aurora, "Ribbon_4", "aurora_ribbon_b", Dir(21f, 41f) * 3600f,
                    new Vector3(3100f, 2600f, 1200f), 21f);

                SetLayerRecursive(root, SkyObjectLayer);
                Forge.EnsureFolder("Assets/Prefabs/Sky");
                // Overwrite in place (keeps the GUID stable for scene references).
                PrefabUtility.SaveAsPrefabAsset(root, RigPrefabPath, out bool success);
                if (!success)
                    throw new InvalidOperationException("[SkyForge] Failed saving " + RigPrefabPath);
                Forge.Ok(RigPrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Billboard cloud field: ~26 sprite quads on a wide ring around the rig,
        /// 900-2300 m up, 260-720 m across, each pointing at one of the four atlas
        /// cells. All four verts of a quad sit at the cloud CENTER; TEXCOORD1
        /// carries the corner offset the shader expands along the view axes.
        /// Deterministic layout (fixed seed) with a clear lane straight overhead so
        /// jetpack apex views keep open sky.
        /// </summary>
        static void AddCloudSprites(GameObject parent)
        {
            var rng = new System.Random(6202);
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var corner = new List<Vector2>();
            var t = new List<int>();
            // 22 cloud MASSES, each 2-4 overlapping quads: overlap is what breaks
            // the single-sprite lenticular-UFO silhouette into cumulus complexity.
            const int Masses = 22;
            var centers = new List<Vector3>();
            var widths = new List<float>();
            for (int m = 0; m < Masses; m++)
            {
                float az = (m / (float)Masses) * Mathf.PI * 2f
                           + (float)rng.NextDouble() * 0.55f;
                float dist = 1400f + (float)rng.NextDouble() * 2600f;
                float alt = 850f + (float)rng.NextDouble() * 1500f;
                var baseC = new Vector3(Mathf.Sin(az) * dist, alt, Mathf.Cos(az) * dist);
                float baseW = 420f + (float)rng.NextDouble() * 620f;
                int puffs = 2 + rng.Next(3);
                for (int q = 0; q < puffs; q++)
                {
                    float off = q == 0 ? 0f : (0.28f + 0.25f * (float)rng.NextDouble());
                    float side = rng.Next(2) == 0 ? -1f : 1f;
                    var c = baseC + new Vector3(
                        Mathf.Cos(az) * off * baseW * side,
                        ((float)rng.NextDouble() - 0.35f) * baseW * 0.16f,
                        -Mathf.Sin(az) * off * baseW * side);
                    centers.Add(c);
                    widths.Add(baseW * (q == 0 ? 1f : 0.55f + 0.3f * (float)rng.NextDouble()));
                }
            }
            // Atlas layout adapts to whichever atlas CreateCloudMaterial selected:
            // 4x3 photo atlas (10 used cells) when staged, 2x2 procedural fallback.
            bool photoAtlas = AssetDatabase.LoadAssetAtPath<Texture2D>(
                TexDir + "cloud_photo_atlas.png") != null;
            int atlasCols = photoAtlas ? 4 : 2;
            int atlasRows = photoAtlas ? 3 : 2;
            float[] aspects = photoAtlas
                ? new[] { 0.446f, 0.652f, 0.545f, 0.606f, 0.481f,
                          0.506f, 0.424f, 0.705f, 0.697f, 0.579f }
                : new[] { 0.65f, 0.70f, 0.60f, 0.68f };
            float du = 1f / atlasCols, dv = 1f / atlasRows;
            for (int i = 0; i < centers.Count; i++)
            {
                Vector3 center = centers[i];
                float w = widths[i];
                int cell = rng.Next(aspects.Length);
                float h = w * aspects[cell];
                float u0 = (cell % atlasCols) * du, v0 = (cell / atlasCols) * dv;
                int b = v.Count;
                for (int c = 0; c < 4; c++) v.Add(center);
                uv.Add(new Vector2(u0, v0));
                uv.Add(new Vector2(u0 + du, v0));
                uv.Add(new Vector2(u0, v0 + dv));
                uv.Add(new Vector2(u0 + du, v0 + dv));
                corner.Add(new Vector2(-w * 0.5f, -h * 0.5f));
                corner.Add(new Vector2(w * 0.5f, -h * 0.5f));
                corner.Add(new Vector2(-w * 0.5f, h * 0.5f));
                corner.Add(new Vector2(w * 0.5f, h * 0.5f));
                t.Add(b); t.Add(b + 2); t.Add(b + 3);
                t.Add(b); t.Add(b + 3); t.Add(b + 1);
            }
            var mesh = new Mesh { name = "sky_cloud_sprites" };
            mesh.SetVertices(v);
            mesh.SetUVs(0, uv);
            mesh.SetUVs(1, corner);
            mesh.SetTriangles(t, 0);
            // Bounds must span the whole ring or the camera-anchored field culls.
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(9000f, 5200f, 9000f));
            Forge.CreateAsset(mesh, MeshDir + "sky_cloud_sprites.asset");

            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "M_Clouds.mat");
            if (mat == null)
            {
                Debug.LogWarning("[SkyForge] M_Clouds missing; cloud sprites skipped.");
                return;
            }
            var go = new GameObject("CloudDome");
            go.transform.SetParent(parent.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh =
                AssetDatabase.LoadAssetAtPath<Mesh>(MeshDir + "sky_cloud_sprites.asset");
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        }

        /// <summary>
        /// Star / cloud dome child. The mesh is generated and saved here rather than fetched,
        /// because nothing in the mesh library is an inward-facing sphere.
        /// </summary>
        static void AddDome(GameObject parent, string name, string meshName, string matName,
                            float radius, bool sphere)
        {
            Mesh mesh = BuildDomeMesh(meshName, 48, sphere ? 24 : 14, hemisphere: !sphere);
            string meshPath = MeshDir + meshName + ".asset";
            Forge.CreateAsset(mesh, meshPath);

            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatDir + matName + ".mat");
            if (mat == null)
            {
                Debug.LogWarning($"[SkyForge] {matName} missing; {name} skipped.");
                return;
            }

            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.transform.localScale = Vector3.one * radius;
            go.AddComponent<MeshFilter>().sharedMesh =
                AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        }

        /// <summary>Compass azimuth (0 = +Z north) / elevation to a unit direction.</summary>
        static Vector3 Dir(float azimuthDeg, float elevationDeg)
        {
            float az = azimuthDeg * Mathf.Deg2Rad, el = elevationDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el),
                               Mathf.Cos(az) * Mathf.Cos(el));
        }

        static GameObject CelestialChild(GameObject parent, string name, string meshName,
                                         string matName, Vector3 localPos, float scale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = Vector3.one * scale;
            AddSkyRenderer(go, meshName, matName);
            return go;
        }

        static void PlaceRibbon(GameObject parent, string name, string meshName,
                                Vector3 pos, Vector3 scale, float yawDeg)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.transform.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
            AddSkyRenderer(go, meshName, "M_Aurora");
        }

        static void AddSkyRenderer(GameObject go, string meshName, string matName)
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshDir + meshName + ".asset");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatDir + matName + ".mat");
            if (mesh == null)
                throw new InvalidOperationException("[SkyForge] Missing mesh " + meshName);
            if (mat == null)
                throw new InvalidOperationException("[SkyForge] Missing material " + matName);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            // Never in the sun's shadow pass, never probed: pure sky dressing.
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform t in go.transform)
                SetLayerRecursive(t.gameObject, layer);
        }
    }
}
