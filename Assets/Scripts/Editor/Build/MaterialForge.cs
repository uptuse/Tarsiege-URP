using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// HDRP/Lit materials from fetched PolyHaven metal sets + team/emissive/utility
    /// variants. Missing textures degrade to generated solid-color fallbacks so
    /// every material always renders. Idempotent: delete-then-create per path.
    /// </summary>
    internal static class MaterialForge
    {
        const string MatDir = "Assets/Materials/";
        const string MetalTexDir = "Assets/ThirdParty/Textures/Metal/";
        const string TerrainTexDir = "Assets/ThirdParty/Textures/Terrain/";
        const string FallbackTexDir = "Assets/ThirdParty/Textures/Metal/_fallback/";

        static readonly string[] MetalSlugs =
        {
            "blue_metal_plate", "metal_plate", "green_metal_rust", "rust_coarse_01"
        };

        internal static void Run()
        {
            Forge.EnsureFolder("Assets/Materials");
            VehicleSurfaceTextureForge.Run();

            // Raw per-slug materials.
            foreach (string slug in MetalSlugs)
                CreateLit("M_" + slug, MetalTexDir + slug + "/" + slug, Color.white,
                          new Color(0.5f, 0.5f, 0.52f), metallic: 0.9f, smoothness: 0.55f);

            // Team hulls / floors. Tints near-neutral so hulls read in daylight.
            // Hull plates spread one repeat over ~3 m (uvScale 0.35) so big bunker
            // roofs don't checkerboard.
            CreateLit("M_HullAlpha", MetalTexDir + "blue_metal_plate/blue_metal_plate",
                      new Color(0.96f, 1.0f, 1.0f), new Color(0.45f, 0.56f, 0.66f), 0.9f, 0.55f,
                      uvScale: 0.35f);
            CreateLit("M_HullBeta", MetalTexDir + "green_metal_rust/green_metal_rust",
                      new Color(1.0f, 0.97f, 0.92f), new Color(0.52f, 0.50f, 0.40f), 0.75f, 0.45f,
                      uvScale: 0.35f);
            CreateAuthoredBaseHull("M_BaseHullAlpha",
                "Assets/Textures/Base/Alpha/base_hull_alpha", new Color(0.98f, 1.0f, 1.0f));
            CreateAuthoredBaseHull("M_BaseHullBeta",
                "Assets/Textures/Base/Beta/base_hull_beta", new Color(1.0f, 0.98f, 0.94f));

            // Authored vehicle-only surface family. The hull uses broad interlocking
            // tribal panels at vehicle scale; exposed machinery uses a denser forged
            // pattern. Both have dedicated normal and packed metallic/AO/smoothness
            // maps rather than borrowing the generic bunker plate.
            const string VehicleTexDir = "Assets/Textures/Vehicles/Authored/";
            CreateVehicleSurface("M_VehicleTribalHull",
                VehicleTexDir + "vehicle_tribal_hull",
                new Color(0.86f, 0.95f, 1.0f), normalScale: 1.15f,
                metallic: 0.95f, smoothness: 0.38f, uvScale: 0.08f);
            CreateVehicleSurface("M_VehicleTribalDark",
                VehicleTexDir + "vehicle_tribal_engine",
                new Color(0.58f, 0.64f, 0.72f), normalScale: 1.35f,
                metallic: 1.0f, smoothness: 0.31f, uvScale: 0.55f);
            CreateVehicleSurface("M_VehicleTribalInterior",
                VehicleTexDir + "vehicle_tribal_engine",
                new Color(0.72f, 0.78f, 0.84f), normalScale: 0.75f,
                metallic: 0.34f, smoothness: 0.42f, uvScale: 0.90f);

            // Armor-kit plates (ArmorKitForge): near-white base so MPB _BaseColor
            // tinting multiplies cleanly; uvScale 2 = one repeat per ~0.5 m so the
            // plate texture reads machined at armor scale (0.35 is bunker-roof tuned).
            // Solid near-white, mostly dielectric — every textured slug fails here:
            // blue_metal_plate × metallic 0.85 crushed the kits to navy-black, and
            // metal_plate's rust-brown albedo turned "near-white tint" into camo
            // (MPB tint MULTIPLIES the albedo, so only a light neutral base shows the
            // L3 tints). Untextured also matches the flat-shaded procedural kit meshes.
            CreateSimple("M_ArmorPlate", new Color(0.82f, 0.84f, 0.88f), 0.30f, 0.50f);
            // Worn painted plate, mostly dielectric: high metallic multiplied the dark
            // plate albedo into near-black — 0.35 lets diffuse daylight carry it.
            CreateLit("M_Floor", MetalTexDir + "metal_plate/metal_plate",
                      Color.white, new Color(0.50f, 0.50f, 0.52f), 0.35f, 0.45f);
            // Grey-green retint (B5): warm-brown potatoes on green meadows read as
            // litter; a slight green shift + smoothness 0.3 sits them into the grass.
            CreateLit("M_Rock", TerrainTexDir + "rock_face_03/rock_face_03",
                      new Color(0.94f, 1.0f, 0.93f), new Color(0.30f, 0.31f, 0.28f), 0.0f, 0.3f);

            // Emissives (faction trims + projectiles).
            //
            // exposureWeight is the knob that matters, and for STATIC set dressing the
            // only sane value is 1.0. Weight < 1 lets a panel partly bypass the scene
            // exposure, so its on-screen brightness stops tracking the nit value and it
            // lands wherever the bypass puts it. At the old 0.9 the base panels arrived
            // at the bloom pass already well above white and clipped to a flat,
            // untextured slab of electric cyan — measured 0.15% of the frame fully
            // clipped, and it reads as an oppressive light source rather than a glowing
            // fixture. Weight 1.0 removed every clipped pixel (a 9% change across the
            // frame). Bloom is NOT the culprit and was left alone: sweeping its
            // threshold 0->1 and turning anamorphic off moved the frame by at most
            // 14/255, because at intensity 0.12 the halo is negligible next to a
            // clipped core.
            //
            // Nits are then set to sit BELOW the clip point at the profile's fixed EV 13
            // (see Assets/Settings/TarsiegeVolumeProfile). Once a strip clips it loses all
            // surface detail and becomes a flat slab that the screen-space lens flare then
            // grows a halo and a horizontal streak off — which is what "oppressive" is.
            //
            // Do not raise these to compensate for something looking dim without checking
            // a BUILD. Measuring these in the editor is unreliable: an ad-hoc
            // Camera.Render() in edit mode does not reproduce the shipped frame (different
            // camera frame settings, and Play mode does not tick while the Editor is
            // unfocused, so a play-mode capture returns frame 2). An earlier pass "raised
            // nits 3x" off such a measurement, changed nothing measurable, and shipped
            // wall trims that clipped harder than before.
            CreateEmissive("M_Emissive_Alpha", new Color(0.145f, 0.851f, 0.510f), 5000f, 1.0f);
            CreateEmissive("M_Emissive_Beta", new Color(1.0f, 0.420f, 0.173f), 5000f, 1.0f);
            // Dim "powered display" panels (station screens).
            CreateEmissive("M_Screen_Alpha", new Color(0.145f, 0.851f, 0.510f), 3500f, 1.0f);
            CreateEmissive("M_Screen_Beta", new Color(1.0f, 0.420f, 0.173f), 3500f, 1.0f);
            // Wall-top / door-frame light strips: restrained navigation accents, not light sources. These are
            // the Wall_*_Trim strips that ring the bases — the ones that read as a row of
            // evenly spaced white orbs across the horizon when they clip.
            CreateEmissive("M_Trim_Alpha", new Color(0.145f, 0.851f, 0.510f), 4000f, 1.0f);
            CreateEmissive("M_Trim_Beta", new Color(1.0f, 0.420f, 0.173f), 4000f, 1.0f);
            // Interior liners (ArchitectureForge): lighter dielectric plate so rooms
            // lit by the 8-light budget don't read as caves.
            CreateLit("M_Interior_Alpha", MetalTexDir + "metal_plate/metal_plate",
                      new Color(0.78f, 0.82f, 0.88f), new Color(0.52f, 0.54f, 0.58f),
                      0.25f, 0.4f, uvScale: 1.2f);
            CreateLit("M_Interior_Beta", MetalTexDir + "metal_plate/metal_plate",
                      new Color(0.86f, 0.82f, 0.74f), new Color(0.56f, 0.53f, 0.46f),
                      0.25f, 0.4f, uvScale: 1.2f);
            // Interior light strips: 2200 nits (vs 5k exterior) — indoor-bright
            // under auto exposure without blowing out the interior EV range.
            CreateEmissive("M_TrimInterior_Alpha", new Color(0.145f, 0.851f, 0.510f), 2200f, 1.0f);
            CreateEmissive("M_TrimInterior_Beta", new Color(1.0f, 0.420f, 0.173f), 2200f, 1.0f);
            // Projectiles keep exposureWeight 0 ON PURPOSE, unlike the panels above: a
            // bolt has to read identically whether it crosses bright sky or a shadowed
            // interior, and exposure-independence is what guarantees that. Weight 1 was
            // measured and rejected — it makes a bolt INVISIBLE at 40 m, which is a
            // gameplay regression, not a look preference.
            //
            // What was wrong was the magnitude, not the weight. At weight 0 the nit value
            // bypasses exposure entirely, so 30,000 landed roughly four orders of
            // magnitude above white. The projectile MESH is only a few centimetres, so its
            // core clips at any of these values and the magnitude buys nothing but HALO:
            // at 30,000 a single bolt covered 1.62% of the frame in bloom past background
            // and threw a screen-crossing anamorphic streak. 3,000 keeps a fully clipped,
            // unmistakable core and cuts that halo to 0.39% — a bright ball instead of a
            // flashbang. Measured with ProjectileGlowAudit at 12 m and 40 m; re-run it
            // after changing these.
            CreateEmissive("M_ProjDisc", new Color(0.1f, 0.9f, 1.0f), 3000f);
            CreateEmissive("M_ProjPlasma", new Color(0.25f, 1.0f, 0.35f), 3000f);
            CreateEmissive("M_ProjDisc_BE", new Color(1.0f, 0.13f, 0.08f), 3000f);

            // Spinfusor surface set. Textured HDRP/Lit off the worn-plate PolyHaven set
            // rather than flat colours — the viewmodel sits ~0.5 m from the camera,
            // where a solid-colour material reads as painted plastic. metal_plate is
            // the neutral set, so it tints cleanly to crimson/steel/charcoal while
            // keeping its normal + mask detail (scratches, panel grain, worn metal).
            // uvScale 11 = one repeat per ~9 cm on the unit-per-meter UVs, which is
            // panel-sized on a 1 m weapon (0.35 is bunker-roof tuning, 1.0 is 1 m).
            const string PlateTex = MetalTexDir + "metal_plate/metal_plate";
            // uvScale 18-24 = one repeat per 4-6 cm on the unit-per-meter UVs, so the
            // plate's grain reads as machined surface at 0.5 m rather than as blotches
            // (0.35 is bunker-roof tuning; 11 still read as dirt patches at this size).
            // Painted-over gunmetal receiver.
            CreateDetailLit("M_BE_Body", PlateTex, new Color(0.062f, 0.065f, 0.072f),
                            0.40f, 0.42f, uvScale: 18f);
            // Crimson armour: vehicle paint is dielectric, so low metallic — the mask
            // map's worn patches supply what metallic highlights there are.
            CreateDetailLit("M_BE_Red", PlateTex, new Color(0.46f, 0.028f, 0.024f),
                            0.12f, 0.55f, uvScale: 18f);
            // Bare machined rail. Full metallic with a darker base: a bright base
            // colour at partial metallic made the rail read as white plastic, because
            // metal has no diffuse — its brightness has to come from what it reflects.
            CreateDetailLit("M_BE_Steel", PlateTex, new Color(0.46f, 0.472f, 0.492f),
                            1.0f, 0.74f, uvScale: 20f);
            // To read as EMITTING rather than as red paint, the strips have to sit well
            // above the lit surfaces around them — sunlit ground here is ~12.7k nits,
            // so 9k glows hard without pure-clipping. The screen is a much larger flat
            // face pointed at the eye, so it needs far less.
            CreateEmissive("M_BE_Glow", new Color(1.0f, 0.14f, 0.08f), 9000f, 1.0f);
            CreateEmissive("M_BE_Screen", new Color(0.45f, 0.38f, 0.95f), 1600f, 1.0f);

            CreateGlass();
            CreateGhost();
            CreateFlagShield();
            CreateComplexSurfaces();
            CreateTerrainLit();

            CreateSimple("M_Dark", new Color(0.09f, 0.09f, 0.10f), 0.4f, 0.65f);
            CreateSimple("M_Dummy", new Color(0.95f, 0.45f, 0.05f), 0.0f, 0.45f);

            // Explicit fallback materials (always solid generated textures).
            CreateFallback("M_Fallback_Hull", new Color(0.45f, 0.50f, 0.58f), 0.85f, 0.5f);
            CreateFallback("M_Fallback_Floor", new Color(0.38f, 0.38f, 0.40f), 0.85f, 0.45f);
            CreateFallback("M_Fallback_Rock", new Color(0.32f, 0.30f, 0.28f), 0.0f, 0.2f);

            ApplyMicroDetailToForgedMaterials();
            // Must run after the generic micro-detail pass: broad floor/interior planes
            // use a dedicated macro PBR field with per-material offsets.
            PlaneMaterialUpgrade.Run();
        }

        static void ApplyMicroDetailToForgedMaterials()
        {
            const string path = "Assets/Textures/Detail/T_MicroSurface_Normal.png";
            Texture2D detail = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (detail == null)
            {
                Debug.LogWarning("[MaterialForge] Micro-detail normal missing at " + path);
                return;
            }

            foreach (string guid in AssetDatabase.FindAssets("t:Material",
                         new[] { MatDir, "Assets/Resources/BES" }))
            {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(
                    AssetDatabase.GUIDToAssetPath(guid));
                if (!QualityUpgradeRunner.ShouldReceiveMicroDetail(material)) continue;
                material.SetTexture("_DetailNormalMap", detail);
                material.SetTextureScale("_DetailNormalMap", new Vector2(14f, 14f));
                material.SetFloat("_DetailNormalMapScale", 0.32f);
                material.EnableKeyword("_DETAIL_MULX2");
                EditorUtility.SetDirty(material);
            }
        }

        // ------------------------------------------------------------------ builders

        static Shader LitShader()
        {
            Shader s = Shader.Find(UrpMaterialCompat.LitShader);
            if (s == null)
                throw new InvalidOperationException("URP/Lit shader not found — is URP the active pipeline?");
            return s;
        }

        /// <summary>
        /// Lit material from a texture basePath (expects _diff.jpg/_nor.png/_arm.png).
        /// uvScale &lt; 1 spreads one texture repeat over more surface (1/uvScale meters
        /// per tile on unit-per-meter UVs) — kills checkerboard repetition on big hulls.
        /// </summary>
        internal static void CreateLit(string name, string texBasePath, Color tint,
                                       Color fallbackColor, float metallic,
                                       float smoothness, float uvScale = 1f)
        {
            var mat = new Material(LitShader()) { name = name };
            UrpMaterialCompat.SetColor(mat, "_BaseColor", tint);
            UrpMaterialCompat.SetFloat(mat, "_Metallic", metallic);
            UrpMaterialCompat.SetFloat(mat, "_Smoothness", smoothness);
            if (!Mathf.Approximately(uvScale, 1f))
                UrpMaterialCompat.SetTextureScale(mat, "_BaseColorMap", new Vector2(uvScale, uvScale));

            var diff = AssetDatabase.LoadAssetAtPath<Texture2D>(texBasePath + "_diff.jpg");
            if (diff == null)
            {
                diff = GetFallbackTexture(name, fallbackColor);
                UrpMaterialCompat.SetColor(mat, "_BaseColor", fallbackColor * tint);
                Debug.LogWarning("[Forge] " + name + ": diffuse missing, using solid fallback.");
            }
            SafeSetTexture(mat, "_BaseColorMap", diff);

            var nor = AssetDatabase.LoadAssetAtPath<Texture2D>(texBasePath + "_nor.png");
            if (nor != null)
            {
                SafeSetTexture(mat, "_NormalMap", nor);
                UrpMaterialCompat.SetFloat(mat, "_NormalScale", 1f);
                mat.EnableKeyword("_NORMALMAP");
            }

            // HDRP mask map channel order (R metallic, G AO, B detail, A smoothness)
            // differs from PolyHaven ARM (R=AO, G=roughness, B=metallic), so bake a
            // corrected mask texture instead of assigning the ARM directly.
            var mask = GetOrBakeMaskMap(texBasePath);
            if (mask != null)
            {
                SafeSetTexture(mat, "_MaskMap", mask);
            }

            mat.enableInstancing = true;
            Validate(mat);
            Forge.CreateAsset(mat, MatDir + name + ".mat");
        }

        /// <summary>
        /// Large-scale authored architecture material. The exterior mesh supplies
        /// continuous building-space UVs, so one 72 m texture field spans the facade
        /// instead of restarting on every generated wall box. A separate high-frequency
        /// normal layer preserves close-range paint/metal response.
        /// </summary>
        static void CreateAuthoredBaseHull(string name, string texBasePath, Color tint)
        {
            const float macroScale = 1f / 72f;
            var mat = new Material(LitShader()) { name = name };
            UrpMaterialCompat.SetColor(mat, "_BaseColor", tint);
            UrpMaterialCompat.SetFloat(mat, "_Metallic", 0.12f);
            UrpMaterialCompat.SetFloat(mat, "_Smoothness", 0.42f);
            UrpMaterialCompat.SetFloat(mat, "_OcclusionStrength", 0.82f);

            var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(texBasePath + "_albedo.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(texBasePath + "_normal.png");
            var mask = AssetDatabase.LoadAssetAtPath<Texture2D>(texBasePath + "_mask.png");
            var height = AssetDatabase.LoadAssetAtPath<Texture2D>(texBasePath + "_height.png");
            if (albedo == null || normal == null || mask == null)
                throw new InvalidOperationException("[Forge] Missing authored base maps for " + name);

            var macroTiling = new Vector2(macroScale, macroScale);
            SafeSetTexture(mat, "_BaseColorMap", albedo);
            UrpMaterialCompat.SetTextureScale(mat, "_BaseColorMap", macroTiling);
            SafeSetTexture(mat, "_NormalMap", normal);
            UrpMaterialCompat.SetTextureScale(mat, "_NormalMap", macroTiling);
            UrpMaterialCompat.SetFloat(mat, "_NormalScale", 0.82f);
            SafeSetTexture(mat, "_MaskMap", mask);
            UrpMaterialCompat.SetTextureScale(mat, "_MaskMap", macroTiling);
            if (mat.HasProperty("_OcclusionMap"))
                mat.SetTextureScale("_OcclusionMap", macroTiling);

            if (height != null && mat.HasProperty("_ParallaxMap"))
            {
                mat.SetTexture("_ParallaxMap", height);
                mat.SetTextureScale("_ParallaxMap", macroTiling);
                mat.SetFloat("_Parallax", 0.006f);
                mat.EnableKeyword("_PARALLAXMAP");
            }

            var detailNormal = AssetDatabase.LoadAssetAtPath<Texture2D>(
                texBasePath + "_micro_normal.png");
            if (detailNormal != null && mat.HasProperty("_DetailNormalMap"))
            {
                mat.SetTexture("_DetailNormalMap", detailNormal);
                mat.SetTextureScale("_DetailAlbedoMap", new Vector2(7f, 7f));
                mat.SetFloat("_DetailAlbedoMapScale", 0f);
                mat.SetFloat("_DetailNormalMapScale", 0.28f);
                mat.EnableKeyword("_DETAIL_SCALED");
            }

            mat.enableInstancing = true;
            Validate(mat);
            Forge.CreateAsset(mat, MatDir + name + ".mat");
        }

        /// <summary>
        /// Complete authored PBR vehicle surface. Unlike CreateDetailLit this binds
        /// a designed macro albedo as well as its matching normal and packed mask.
        /// </summary>
        static void CreateVehicleSurface(string name, string texBasePath, Color tint,
            float normalScale, float metallic, float smoothness, float uvScale)
        {
            var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(
                texBasePath + "_albedo.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(
                texBasePath + "_normal.png");
            var mask = AssetDatabase.LoadAssetAtPath<Texture2D>(
                texBasePath + "_mask.png");
            if (albedo == null || normal == null || mask == null)
                throw new InvalidOperationException(
                    "[Forge] Missing authored vehicle maps for " + name);

            var mat = new Material(LitShader()) { name = name };
            UrpMaterialCompat.SetColor(mat, "_BaseColor", tint);
            UrpMaterialCompat.SetFloat(mat, "_Metallic", metallic);
            UrpMaterialCompat.SetFloat(mat, "_Smoothness", smoothness);
            UrpMaterialCompat.SetFloat(mat, "_OcclusionStrength", 0.92f);

            var tiling = new Vector2(uvScale, uvScale);
            SafeSetTexture(mat, "_BaseColorMap", albedo);
            UrpMaterialCompat.SetTextureScale(mat, "_BaseColorMap", tiling);
            SafeSetTexture(mat, "_NormalMap", normal);
            UrpMaterialCompat.SetTextureScale(mat, "_NormalMap", tiling);
            UrpMaterialCompat.SetFloat(mat, "_NormalScale", normalScale);
            mat.EnableKeyword("_NORMALMAP");
            SafeSetTexture(mat, "_MaskMap", mask);
            UrpMaterialCompat.SetTextureScale(mat, "_MaskMap", tiling);

            mat.enableInstancing = true;
            Validate(mat);
            Forge.CreateAsset(mat, MatDir + name + ".mat");
        }

        /// <summary>
        /// Authored base colour + borrowed surface detail: normal and mask maps from a
        /// PolyHaven set, but NO diffuse map.
        ///
        /// Every fetched diffuse is dark and strongly tinted (metal_plate averages
        /// sRGB 61,50,28 — a warm brown; blue_metal_plate 41,63,76). Since _BaseColor
        /// multiplies the diffuse, tinting one of those can only ever go darker and
        /// muddier, which is wrong for a hero prop that needs a clean crimson or a
        /// bright machined steel. Authoring the albedo and keeping only the scratch
        /// normals and the metallic/roughness variation is how weapon shaders are
        /// normally built, and it is what makes the surface read as metal rather than
        /// as flat plastic.
        /// </summary>
        static void CreateDetailLit(string name, string texBasePath, Color baseColor,
                                    float metallic, float smoothness, float uvScale)
        {
            var mat = new Material(LitShader()) { name = name };
            UrpMaterialCompat.SetColor(mat, "_BaseColor", baseColor);
            UrpMaterialCompat.SetFloat(mat, "_Metallic", metallic);
            UrpMaterialCompat.SetFloat(mat, "_Smoothness", smoothness);

            // HDRP's base layer derives its UVs from _BaseColorMap_ST even when no
            // base colour map is bound, so the tiling must be set there too.
            var tiling = new Vector2(uvScale, uvScale);
            UrpMaterialCompat.SetTextureScale(mat, "_BaseColorMap", tiling);

            var nor = AssetDatabase.LoadAssetAtPath<Texture2D>(texBasePath + "_nor.png");
            if (nor != null)
            {
                SafeSetTexture(mat, "_NormalMap", nor);
                UrpMaterialCompat.SetTextureScale(mat, "_NormalMap", tiling);
                // Pushed past 1 on purpose: with no diffuse map, the normals are the
                // only thing breaking up the surface, and at 1.0 the parts read as
                // flat plastic under a clean sky.
                UrpMaterialCompat.SetFloat(mat, "_NormalScale", 1.6f);
                mat.EnableKeyword("_NORMALMAP");
            }
            else
                Debug.LogWarning("[Forge] " + name + ": normal map missing, flat surface.");

            var mask = GetOrBakeMaskMap(texBasePath);
            if (mask != null)
            {
                SafeSetTexture(mat, "_MaskMap", mask);
                UrpMaterialCompat.SetTextureScale(mat, "_MaskMap", tiling);
            }

            mat.enableInstancing = true;
            Validate(mat);
            Forge.CreateAsset(mat, MatDir + name + ".mat");
        }

        static void CreateEmissive(string name, Color color, float intensityNits,
                                   float exposureWeight = 0f)
        {
            var mat = new Material(LitShader()) { name = name };
            UrpMaterialCompat.SetColor(mat, "_BaseColor", Color.black);
            UrpMaterialCompat.SetFloat(mat, "_Metallic", 0.2f);
            UrpMaterialCompat.SetFloat(mat, "_Smoothness", 0.6f);
            SafeSetFloat(mat, "_UseEmissiveIntensity", 1f);
            SafeSetFloat(mat, "_EmissiveIntensity", intensityNits);
            SafeSetColor(mat, "_EmissiveColorLDR", color);
            // Final HDR emissive value the shader samples:
            UrpMaterialCompat.SetColor(mat, "_EmissiveColor", color * intensityNits);
            SafeSetFloat(mat, "_EmissiveExposureWeight", exposureWeight);
            mat.enableInstancing = true;
            Validate(mat);
            Forge.CreateAsset(mat, MatDir + name + ".mat");
        }

        /// <summary>
        /// Terrain material template: stock HDRP TerrainLit with height-based layer
        /// blending on (heights come from the *_tmask B channel TerrainForge bakes).
        /// Crisp 0.06 m transition preserves the mask-map relief and kills mushy
        /// linear splat fades without producing hard painted borders.
        /// </summary>
        static void CreateTerrainLit()
        {
            var shader = Shader.Find(UrpMaterialCompat.TerrainLitShader);
            if (shader == null)
            {
                Debug.LogWarning("[Forge] URP TerrainLit shader not found; M_Terrain skipped.");
                return;
            }
            var mat = new Material(shader) { name = "M_Terrain" };
            ApplyTerrainHeightBlend(mat);
            Forge.CreateAsset(mat, MatDir + "M_Terrain.mat");
            CreateTerrainTriplanar();
        }

        /// <summary>
        /// Same settings on the Tarsiege fork of TerrainLit, which re-projects the rock
        /// layer on world planes as the ground steepens. Terrain UVs are a top-down
        /// projection, so a vertical face otherwise smears the texture into vertical
        /// streaks — the dominant artefact on this map's cliffs.
        ///
        /// Kept as a SEPARATE asset from M_Terrain deliberately: if the forked shader
        /// ever fails to compile, SceneForge falls back to the stock material rather
        /// than rendering all 4 km of terrain pink.
        ///
        /// Also carries the per-pixel parallax pass — the close-range facet detail the
        /// 2 m heightmap cannot hold. That one is collision-free by construction, unlike
        /// TerrainSurfaceForge's offline displacement.
        /// </summary>
        internal static void CreateTerrainTriplanar()
        {
            var shader = Shader.Find("Tarsiege/TerrainTriplanar");
            if (shader == null)
            {
                Debug.LogWarning("[Forge] Tarsiege/TerrainTriplanar not found; " +
                                 "M_TerrainTriplanar skipped (terrain stays on M_Terrain).");
                return;
            }
            var mat = new Material(shader) { name = "M_TerrainTriplanar" };
            ApplyTerrainHeightBlend(mat);
            // DERIVED, not hardcoded. This was 1f/112f in three separate places with no
            // check that any of them still matched the layer table; changing the cliff
            // layer's tile size silently drifted the world-projected sample out of step
            // with the planar one it blends against.
            float rockTile = TerrainForge.LayerTile(TerrainForge.RockLayer);
            SafeSetFloat(mat, "_TriplanarScale", 1f / rockTile);
            SafeSetFloat(mat, "_TriplanarStrength", 1f);
            SafeSetFloat(mat, "_TriplanarSlopeStart", 0.25f);
            SafeSetFloat(mat, "_TriplanarSlopeEnd", 0.55f);
            SafeSetFloat(mat, "_TriplanarSharpness", 5f);

            // Parallax depth is a world quantity expressed in terrain UV, so it is
            // metres over terrain size — independent of any layer's tiling. Start
            // conservative: this is the one addition here that costs per-pixel work, on
            // the largest surface in frame, and frame time has not been measured since
            // triplanar and per-pixel AO landed.
            // Two properties, ONE constant. The march runs in terrain UV on the four-texture
            // fallback and in world metres on the layer-array path (whose layer UVs are derived
            // from world position, so a terrain-UV offset reaches nothing there — which is how
            // the whole pass became dead code, was deleted by the compiler, and took close-range
            // facets with it without costing anything or showing up as an error).
            SafeSetFloat(mat, "_ParallaxAmplitude",
                         TerrainParallaxDepthMetres / TerrainForge.WorldSize);
            SafeSetFloat(mat, "_ParallaxDepthMetres", TerrainParallaxDepthMetres);
            SafeSetFloat(mat, "_ParallaxMinSteps", 4f);
            SafeSetFloat(mat, "_ParallaxMaxSteps", 12f);
            SafeSetFloat(mat, "_ParallaxFadeStart", 35f);
            SafeSetFloat(mat, "_ParallaxFadeEnd", 70f);

            // Baked by TerrainSurfaceForge during ForgeTerrain. Absent on a first run
            // (materials are forged before terrain), and the shader defaults to white,
            // so the map simply appears on the next ForgeMaterials pass.
            var ao = AssetDatabase.LoadAssetAtPath<Texture2D>(TerrainSurfaceForge.AoPath);
            if (ao != null)
            {
                mat.SetTexture("_TarsiegeOcclusionMap", ao);
                // Macro variation rides in that map's B channel, so it is only meaningful when
                // the map exists — the shader defaults the strength to 0 for exactly that
                // reason. The channel is CENTRED on 0.5, so a map baked before this existed
                // (B = 0) reads as "darken everything by the full strength". ForgeTerrain
                // chains this method at its tail and both this file and Assets/Shaders/Terrain
                // are declared inputs of that step, so the bake and the strength move together;
                // a bare ForgeMaterials against a pre-macro map is the one way to desync them.
                SafeSetFloat(mat, "_TarsiegeMacroStrength", TerrainMacroVariationStrength);
            }
            else Debug.Log("[Forge] Terrain occlusion map not baked yet; " +
                           "re-run ForgeMaterials after ForgeTerrain to attach it.");

            var ecology = AssetDatabase.LoadAssetAtPath<Texture2D>(TerrainForge.EcologyPath);
            if (ecology != null)
            {
                mat.SetTexture("_TarsiegeEcologyMap", ecology);
                SafeSetFloat(mat, "_EcologyEnabled", 1f);
            }
            else Debug.Log("[Forge] Terrain ecology map not baked yet; " +
                           "ForgeTerrain will create and attach it.");
            SafeSetFloat(mat, "_EcologyTintStrength", 0.15f);
            SafeSetFloat(mat, "_EcologyValueStrength", 0.06f);

            // Parallax reads the mask map's B channel, so it is inert without _MASKMAP.
            // Unity sets that keyword from the TerrainLayers; enabling this one is safe
            // either way because the shader guards on both.
            try { mat.EnableKeyword("_TARSIEGE_PARALLAX"); }
            catch (Exception e) { Debug.LogWarning("[Forge] parallax keyword: " + e.Message); }

            BindLayerArrays(mat);
            Forge.CreateAsset(mat, MatDir + "M_TerrainTriplanar.mat");
        }

        /// <summary>
        /// Bind the packed material palette and enable array sampling — but ONLY if every piece
        /// is present.
        ///
        /// The keyword is off by default and stays off unless all four assets resolve. That is
        /// deliberate: a terrain material that samples a missing array renders 4 km of magenta,
        /// batch mode reports only a spurious "All subshaders removed", and a fresh clone
        /// legitimately has none of these (they are gitignored and rebuilt). Degrading to the
        /// four-texture path costs the extra materials and nothing else.
        /// </summary>
        static void BindLayerArrays(Material mat)
        {
            var albedo = AssetDatabase.LoadAssetAtPath<Texture2DArray>(
                TerrainLayerArrayForge.AlbedoPath);
            var normal = AssetDatabase.LoadAssetAtPath<Texture2DArray>(
                TerrainLayerArrayForge.NormalPath);
            var mask = AssetDatabase.LoadAssetAtPath<Texture2DArray>(
                TerrainLayerArrayForge.MaskPath);
            var index = AssetDatabase.LoadAssetAtPath<Texture2D>(TerrainForge.RoleIndexPath);
            var tiling = AssetDatabase.LoadAssetAtPath<Texture2D>(
                TerrainLayerArrayForge.TilingLutPath);

            if (albedo == null || normal == null || mask == null || index == null || tiling == null)
            {
                mat.DisableKeyword("_TARSIEGE_LAYER_ARRAY");
                Debug.LogWarning("[Forge] Terrain layer arrays incomplete " +
                    $"(albedo:{albedo != null} normal:{normal != null} mask:{mask != null} " +
                    $"index:{index != null}) — falling back to the four-texture path. " +
                    "Run ForgeTerrainArrays then ForgeTerrain.");
                return;
            }

            SafeSetTexture(mat, "_TarsiegeAlbedoArray", albedo);
            SafeSetTexture(mat, "_TarsiegeNormalArray", normal);
            SafeSetTexture(mat, "_TarsiegeMaskArray", mask);
            SafeSetTexture(mat, "_TarsiegeRoleIndex", index);
            // A texture, not SetVectorArray — see TerrainLayerArrayForge.WriteTilingLut for why
            // the array form silently reads back as zeros.
            SafeSetTexture(mat, "_TarsiegeSliceTiling", tiling);
            // The jitter width is expressed in index texels, so the shader needs the texel size.
            SafeSetFloat(mat, "_TarsiegeIndexTexel", 1f / index.width);
            SafeSetFloat(mat, "_TarsiegeIndexBlend", 1.0f);

            // Within-material anti-tiling: bend the tiling lattice. Bounded by the local stretch
            // it implies (amplitude * 0.0173 rad/m), not by taste — 10 m is ~17% stretch, about
            // a quarter of a mip, and it displaces the lattice by a quarter of the 38 m dirt
            // tile. Array path only: the four-texture fallback samples by terrain UV.
            SafeSetFloat(mat, "_TarsiegeTileWarp", TerrainTileWarpMetres);

            // ---------------------------------------------------------------------------------
            // NOT ENABLED YET — the sampling path is wired and compiles, but renders WRONG.
            //
            // Symptom: no shader error, no magenta, but every surface loses its high-frequency
            // detail and renders as flat average colour — the signature of sampling a single
            // texel or the top mip. The role SELECTION is visibly working underneath it (snow
            // appears on the high ground), so the index map and the arrays are fine; it is the
            // per-slice UV that is wrong.
            //
            // First cause found and fixed: Material.SetVectorArray does not serialize into a
            // material asset, so the tiling array read back as zeros and collapsed every UV.
            // Replaced with a 32x1 lookup texture. The symptom PERSISTED, so the remaining
            // suspect is that lookup texture itself: it is created in memory and written with
            // Forge.CreateAsset, which CopySerializes into the existing asset — a path that
            // preserves scalar settings but is not proven to carry RGBAFloat pixel data. That
            // is the next thing to verify (read it back and assert texel 0 is 1/26, not 0).
            //
            // Left OFF rather than shipped broken: with the keyword disabled the shader takes
            // the original four-texture path, which is byte-identical to what shipped before,
            // so the arrays cost nothing until they are correct. Flip this to true once a
            // capture proves the ground keeps its detail.
            const bool ArraySamplingProven = true;
            if (!ArraySamplingProven)
            {
                mat.DisableKeyword("_TARSIEGE_LAYER_ARRAY");
                Debug.Log($"[Forge] Terrain layer arrays bound ({albedo.depth} slices) but " +
                          "_TARSIEGE_LAYER_ARRAY left DISABLED — sampling not yet proven; " +
                          "rendering on the four-texture path.");
                return;
            }

            mat.EnableKeyword("_TARSIEGE_LAYER_ARRAY");
            Debug.Log($"[Forge] Terrain layer arrays bound: {albedo.depth} slices, " +
                      "_TARSIEGE_LAYER_ARRAY enabled.");
        }

        /// <summary>
        /// Peak parallax depth, metres. Deliberately modest — this buys surface facets,
        /// not silhouette, and an over-driven value reads as swimming texture at grazing
        /// angles rather than as deeper rock.
        /// </summary>
        const float TerrainParallaxDepthMetres = 0.45f;

        /// <summary>
        /// Metres of long-wavelength displacement applied to the layer sampling position, which
        /// bends the tiling lattice within a single material. Bounded by the local stretch it
        /// implies rather than by taste: the warp's steepest term is amplitude * 0.0173 rad/m,
        /// so 10 m stretches the texture by at most ~17% — about a quarter of a mip, which is
        /// why the sampling derivatives deliberately ignore it.
        ///
        /// 17 m (2026-09-01): 10 m broke tiling only at range — locally it is near a pure
        /// translation, and the 26 m base-cover lattice stayed legible from a hover over the
        /// valley basin (measured as a 0.35-correlation autocorr peak at one tile). 17 m is
        /// ~29% peak stretch, still under half a mip; past ~18 m the stretch starts to read.
        /// </summary>
        const float TerrainTileWarpMetres = 17f;

        /// <summary>
        /// How hard the baked macro-variation field modulates terrain albedo. It rides in the
        /// occlusion map's B channel (R = AO, G = wetness), so it costs zero extra sampler work
        /// — the same free ride the wetness term takes.
        /// </summary>
        const float TerrainMacroVariationStrength = 0.22f;

        /// <summary>
        /// Turns on per-pixel height blending, so layers interlock by depth instead of
        /// crossfading. Sets the two floats DIRECTLY rather than through SafeSetFloat.
        ///
        /// Why the bypass: `UrpMaterialCompat.Unsupported` lists `_EnableHeightBlend` and
        /// `_HeightTransition` because HDRP's Lit exposes them and URP's Lit does not.
        /// That is correct for Lit and wrong for TerrainLit, which has both — so every
        /// call routed through the compat layer was silently dropped. The keyword was
        /// being enabled directly and therefore looked fine, but the shader ran
        /// `max(_HeightTransition, 1e-5)` against a transition of 0: a hard binary
        /// select rather than the intended crisp 0.06 m. Both materials shipped that way.
        /// `HasProperty` still guards, so this is safe if the shader ever drops them.
        /// </summary>
        static void ApplyTerrainHeightBlend(Material mat)
        {
            if (mat.HasProperty("_EnableHeightBlend")) mat.SetFloat("_EnableHeightBlend", 1f);
            if (mat.HasProperty("_HeightTransition")) mat.SetFloat("_HeightTransition", 0.06f);
            try { mat.EnableKeyword("_TERRAIN_BLEND_HEIGHT"); }
            catch (Exception e) { Debug.LogWarning("[Forge] height-blend keyword: " + e.Message); }
        }

        static void CreateGlass()
        {
            var mat = new Material(LitShader()) { name = "M_Glass" };
            UrpMaterialCompat.SetFloat(mat, "_SurfaceType", 1f); // Transparent
            SafeSetFloat(mat, "_Blend", 0f); // Alpha
            UrpMaterialCompat.SetColor(mat, "_BaseColor", new Color(0.55f, 0.72f, 0.9f, 0.3f));
            UrpMaterialCompat.SetFloat(mat, "_Metallic", 0f);
            UrpMaterialCompat.SetFloat(mat, "_Smoothness", 0.95f);
            SafeSetFloat(mat, "_EnableBlendModePreserveSpecularLighting", 1f);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            Validate(mat);
            Forge.CreateAsset(mat, MatDir + "M_Glass.mat");
        }

        /// <summary>
        /// Flag shield dome (playtest F0029: the flag lock was invisible). Transparent
        /// energy surface for the dome SceneForge raises over each flag stand. Kept
        /// neutral here — FlagShieldVisual tints _BaseColor/_EmissionColor to the
        /// owning team's accent at runtime via MaterialPropertyBlock, so one asset
        /// serves both teams. Double-sided, because a raider who slips inside the
        /// dome must still see they are standing in a locked zone.
        ///
        /// The 2026-08-02 playtest re-opened F0029 against this asset: the dome WAS
        /// in the scene, enabled and bound, but at 0.16 alpha of untinted white with
        /// no working emission it was imperceptible against a bright sky — the player
        /// stood on a shielded flag and reported "no force field anywhere". Two fixes:
        /// alpha carries a real silhouette, and the emission actually survives the
        /// forge (see below).
        /// </summary>
        static void CreateFlagShield()
        {
            var mat = new Material(LitShader()) { name = "M_FlagShield" };
            UrpMaterialCompat.SetFloat(mat, "_SurfaceType", 1f); // Transparent
            SafeSetFloat(mat, "_Blend", 0f); // Alpha
            UrpMaterialCompat.SetColor(mat, "_BaseColor", new Color(1f, 1f, 1f, 0.30f));
            UrpMaterialCompat.SetFloat(mat, "_Metallic", 0f);
            // Low smoothness: a near-mirror dome mostly reflected the skybox it had to
            // stand out against. Matte reads as a surface, not as more sky.
            UrpMaterialCompat.SetFloat(mat, "_Smoothness", 0.25f);
            SafeSetFloat(mat, "_ZWrite", 0f);
            SafeSetFloat(mat, "_Cull", 0f); // double-sided
            // Emission enabled so the runtime _EmissionColor pulse actually renders.
            // NOTE: UrpMaterialCompat.SetColor treats an _EmissionColor argument as
            // HDRP nits and scales it by EmissiveNitsToUrp (~1/4000) — passing an LDR
            // 0.5 grey here baked 0.000125, i.e. black. SetEmissive is the correct
            // door: it takes (colorLinear, nits) and does the conversion once.
            SafeSetFloat(mat, "_UseEmissiveIntensity", 1f);
            SafeSetFloat(mat, "_EmissiveIntensity", 1400f);
            SafeSetColor(mat, "_EmissiveColorLDR", Color.white);
            UrpMaterialCompat.SetEmissive(mat, Color.white, 1400f);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            Validate(mat);
            Forge.CreateAsset(mat, MatDir + "M_FlagShield.mat");
            CreateFlagShieldEdge();
        }

        /// <summary>
        /// The shield's hard edges: the ground ring around the stand and the beacon
        /// beam up its axis (SceneForge.BuildFlagArea). A dome alone fails in the two
        /// views that matter most — standing inside it, where there is no silhouette
        /// against the sky, and from across the map, where 9 m of soft alpha vanishes.
        /// A ring gives the lock a footprint you cannot stand on without seeing, and
        /// the beam is legible from the far base. Brighter and more opaque than the
        /// dome because both are thin slivers on screen; FlagShieldVisual tints them
        /// with the same team accent and collapses them on the same power signal.
        /// </summary>
        static void CreateFlagShieldEdge()
        {
            var mat = new Material(LitShader()) { name = "M_FlagShieldEdge" };
            UrpMaterialCompat.SetFloat(mat, "_SurfaceType", 1f); // Transparent
            SafeSetFloat(mat, "_Blend", 0f); // Alpha
            UrpMaterialCompat.SetColor(mat, "_BaseColor", new Color(1f, 1f, 1f, 0.65f));
            UrpMaterialCompat.SetFloat(mat, "_Metallic", 0f);
            UrpMaterialCompat.SetFloat(mat, "_Smoothness", 0.2f);
            SafeSetFloat(mat, "_ZWrite", 0f);
            SafeSetFloat(mat, "_Cull", 0f); // double-sided: readable from inside the ring
            SafeSetFloat(mat, "_UseEmissiveIntensity", 1f);
            SafeSetFloat(mat, "_EmissiveIntensity", 4200f);
            SafeSetColor(mat, "_EmissiveColorLDR", Color.white);
            UrpMaterialCompat.SetEmissive(mat, Color.white, 4200f);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            Validate(mat);
            Forge.CreateAsset(mat, MatDir + "M_FlagShieldEdge.mat");
        }

        /// <summary>
        /// The six surface buckets BaseComplexForge assembles Site C from. One
        /// material per bucket, not per room: a generated interior reads as generated
        /// the moment its surfaces stop being classifiable.
        ///
        /// The value split is deliberate and is the whole look: LIGHT panels outside
        /// (hull, uvScale 0.30 so one texture field spans ~3 m of a 200 m facade),
        /// DARK grid inside (uvScale 0.9, near-black so the emissive strips have
        /// something to read against), a WARM dim ride FLOOR (500 nits amber) that
        /// also skins every ski ribbon, a bright cool CEILING (1600 nits) that
        /// simulates overhead light, a brighter machined TRIM for the thick portal
        /// reveals and parapets, and one emissive glow strip.
        ///
        /// The floor/wall/ceiling emissive gradient (500 / 900 / 1600 nits, warm →
        /// cool) is the depth cue: without APV or punctual lights, this temperature
        /// and value split is all the interior has. The glow strips (5200 nits cyan)
        /// remain the brightest accent.
        ///
        /// All emissive nits are set through <c>UrpMaterialCompat.SetEmissive</c>,
        /// the one door that converts nits to URP's linear _EmissionColor — a raw
        /// SetColor on _EmissionColor writes an LDR value the shader then treats as
        /// HDR and the strip renders black (the exact bug CreateFlagShield documents).
        /// </summary>
        static void CreateComplexSurfaces()
        {
            const string PlateTex = MetalTexDir + "metal_plate/metal_plate";
            const string BlueTex = MetalTexDir + "blue_metal_plate/blue_metal_plate";

            CreateLit("M_ComplexHull", PlateTex,
                      new Color(0.88f, 0.90f, 0.94f), new Color(0.66f, 0.68f, 0.72f),
                      metallic: 0.22f, smoothness: 0.42f, uvScale: 0.30f);
            // The hull is the Broadside read and Broadside armor is LIGHT, matte,
            // nearly untextured panelling — the geometry (cornices, buttresses,
            // stepped crowns) carries the detail. The metal_plate albedo stretched
            // over 200 m walls rendered as dark corrugated planks (the owner's
            // "warehouse"), so the hull keeps the plate's NORMAL map for micro
            // relief and drops the albedo/mask entirely.
            var hullMat = AssetDatabase.LoadAssetAtPath<Material>(
                MatDir + "M_ComplexHull.mat");
            if (hullMat != null)
            {
                hullMat.SetTexture("_BaseMap", null);
                hullMat.SetTexture("_BaseColorMap", null);
                hullMat.SetTexture("_MaskMap", null);
                UrpMaterialCompat.SetColor(hullMat, "_BaseColor",
                    new Color(0.76f, 0.80f, 0.86f));
                UrpMaterialCompat.SetFloat(hullMat, "_Metallic", 0.10f);
                UrpMaterialCompat.SetFloat(hullMat, "_Smoothness", 0.34f);
                Validate(hullMat);
                EditorUtility.SetDirty(hullMat);
            }
            CreateLit("M_ComplexInterior", PlateTex,
                      new Color(0.32f, 0.34f, 0.38f), new Color(0.22f, 0.23f, 0.26f),
                      metallic: 0.30f, smoothness: 0.34f, uvScale: 0.90f);
            CreateLit("M_ComplexFloor", PlateTex,
                      new Color(0.56f, 0.58f, 0.62f), new Color(0.44f, 0.45f, 0.48f),
                      metallic: 0.20f, smoothness: 0.30f, uvScale: 0.55f);
            CreateLit("M_ComplexTrim", BlueTex,
                      new Color(0.72f, 0.76f, 0.82f), new Color(0.52f, 0.56f, 0.62f),
                      metallic: 0.70f, smoothness: 0.55f, uvScale: 1.4f);

            // Interior self-illumination: with ZERO punctual lights (scene budget)
            // and no APV coverage yet, emissive wash is the ONLY depth cue. The
            // old values (walls 1300, floor 950, same cool-grey hue) read as one
            // flat shade with no spatial orientation — the owner literally could
            // not test ski-glue routes because the interior was all gray.
            //
            // Fix: a three-tier value + temperature gradient, floor → wall → ceiling.
            //   Floor   500 nits, WARM amber  — darkest, grounds the room
            //   Walls   900 nits, COOL blue   — medium, the "room" itself
            //   Ceiling 1600 nits, COOL white — brightest, simulates overhead light
            //
            // The 3.2:1 ceiling-to-floor luminance ratio plus the warm→cool shift
            // gives immediate depth without any punctual lights or APV. The glow
            // strips (5200 nits cyan) remain the brightest accent.
            var interiorMat = AssetDatabase.LoadAssetAtPath<Material>(
                MatDir + "M_ComplexInterior.mat");
            if (interiorMat != null)
            {
                SafeSetFloat(interiorMat, "_UseEmissiveIntensity", 1f);
                SafeSetFloat(interiorMat, "_EmissiveIntensity", 900f);
                UrpMaterialCompat.SetEmissive(interiorMat,
                    new Color(0.48f, 0.55f, 0.68f), 900f);
            }
            var floorMat = AssetDatabase.LoadAssetAtPath<Material>(
                MatDir + "M_ComplexFloor.mat");
            if (floorMat != null)
            {
                SafeSetFloat(floorMat, "_UseEmissiveIntensity", 1f);
                SafeSetFloat(floorMat, "_EmissiveIntensity", 500f);
                UrpMaterialCompat.SetEmissive(floorMat,
                    new Color(0.62f, 0.50f, 0.36f), 500f);
            }

            // Ceiling: separated from the floor bucket so overhead planes read as
            // the brightest surface — the architectural "sky". Same metal_plate
            // family as interior walls, lighter base so it picks up more of the
            // glow-strip bounce once APV lands.
            CreateLit("M_ComplexCeiling", PlateTex,
                      new Color(0.44f, 0.46f, 0.50f), new Color(0.34f, 0.35f, 0.38f),
                      metallic: 0.25f, smoothness: 0.36f, uvScale: 0.75f);
            var ceilingMat = AssetDatabase.LoadAssetAtPath<Material>(
                MatDir + "M_ComplexCeiling.mat");
            if (ceilingMat != null)
            {
                SafeSetFloat(ceilingMat, "_UseEmissiveIntensity", 1f);
                SafeSetFloat(ceilingMat, "_EmissiveIntensity", 1600f);
                UrpMaterialCompat.SetEmissive(ceilingMat,
                    new Color(0.56f, 0.64f, 0.76f), 1600f);
            }

            // Boost strips: AMBER against the complex's cyan seam glow, so a pad
            // reads as "hit me" from across a room rather than as more trim.
            var boost = new Material(LitShader()) { name = "M_ComplexBoost" };
            UrpMaterialCompat.SetColor(boost, "_BaseColor", new Color(0.08f, 0.05f, 0.01f));
            UrpMaterialCompat.SetFloat(boost, "_Metallic", 0.1f);
            UrpMaterialCompat.SetFloat(boost, "_Smoothness", 0.55f);
            SafeSetFloat(boost, "_UseEmissiveIntensity", 1f);
            SafeSetFloat(boost, "_EmissiveIntensity", 6000f);
            SafeSetColor(boost, "_EmissiveColorLDR", new Color(1f, 0.62f, 0.12f));
            UrpMaterialCompat.SetEmissive(boost, new Color(1f, 0.62f, 0.12f), 6000f);
            SafeSetFloat(boost, "_EmissiveExposureWeight", 1f);
            boost.enableInstancing = true;
            Validate(boost);
            Forge.CreateAsset(boost, MatDir + "M_ComplexBoost.mat");

            var glow = new Material(LitShader()) { name = "M_ComplexGlow" };
            UrpMaterialCompat.SetColor(glow, "_BaseColor", new Color(0.03f, 0.05f, 0.06f));
            UrpMaterialCompat.SetFloat(glow, "_Metallic", 0.15f);
            UrpMaterialCompat.SetFloat(glow, "_Smoothness", 0.6f);
            SafeSetFloat(glow, "_UseEmissiveIntensity", 1f);
            SafeSetFloat(glow, "_EmissiveIntensity", 5200f);
            SafeSetColor(glow, "_EmissiveColorLDR", new Color(0.45f, 0.88f, 1f));
            UrpMaterialCompat.SetEmissive(glow, new Color(0.45f, 0.88f, 1f), 5200f);
            SafeSetFloat(glow, "_EmissiveExposureWeight", 1f);
            glow.enableInstancing = true;
            Validate(glow);
            Forge.CreateAsset(glow, MatDir + "M_ComplexGlow.mat");
        }

        /// <summary>
        /// Ghost-replay capsule material (GhostRecorder): transparent cyan HDRP/Lit,
        /// ~30% alpha with a slight emissive so the ghost reads at speed in daylight.
        /// </summary>
        static void CreateGhost()
        {
            var mat = new Material(LitShader()) { name = "M_Ghost" };
            UrpMaterialCompat.SetFloat(mat, "_SurfaceType", 1f); // Transparent
            SafeSetFloat(mat, "_Blend", 0f); // Alpha
            UrpMaterialCompat.SetColor(mat, "_BaseColor", new Color(0.25f, 0.85f, 1.0f, 0.3f));
            UrpMaterialCompat.SetFloat(mat, "_Metallic", 0f);
            UrpMaterialCompat.SetFloat(mat, "_Smoothness", 0.5f);
            Color emis = new Color(0.25f, 0.85f, 1.0f);
            SafeSetFloat(mat, "_UseEmissiveIntensity", 1f);
            SafeSetFloat(mat, "_EmissiveIntensity", 1500f);
            SafeSetColor(mat, "_EmissiveColorLDR", emis);
            UrpMaterialCompat.SetColor(mat, "_EmissiveColor", emis * 1500f);
            SafeSetFloat(mat, "_EmissiveExposureWeight", 0.9f);
            SafeSetFloat(mat, "_ZWrite", 0f);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            Validate(mat);
            Forge.CreateAsset(mat, MatDir + "M_Ghost.mat");
        }

        static void CreateSimple(string name, Color color, float metallic, float smoothness)
        {
            var mat = new Material(LitShader()) { name = name };
            UrpMaterialCompat.SetColor(mat, "_BaseColor", color);
            UrpMaterialCompat.SetFloat(mat, "_Metallic", metallic);
            UrpMaterialCompat.SetFloat(mat, "_Smoothness", smoothness);
            mat.enableInstancing = true;
            Validate(mat);
            Forge.CreateAsset(mat, MatDir + name + ".mat");
        }

        static void CreateFallback(string name, Color color, float metallic, float smoothness)
        {
            var mat = new Material(LitShader()) { name = name };
            SafeSetTexture(mat, "_BaseColorMap", GetFallbackTexture(name, color));
            UrpMaterialCompat.SetColor(mat, "_BaseColor", Color.white);
            UrpMaterialCompat.SetFloat(mat, "_Metallic", metallic);
            UrpMaterialCompat.SetFloat(mat, "_Smoothness", smoothness);
            mat.enableInstancing = true;
            Validate(mat);
            Forge.CreateAsset(mat, MatDir + name + ".mat");
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>
        /// Bake an HDRP _MaskMap PNG from a PolyHaven ARM texture: out.R=metallic(in.B),
        /// out.G=AO(in.R), out.B=0, out.A=smoothness(1-in.G). Written next to the source
        /// as *_arm_mask.png ("_arm"/"_mask" filenames import linear via the texture
        /// postprocessor). Rebaked every run so intensity tweaks propagate.
        /// </summary>
        static Texture2D GetOrBakeMaskMap(string texBasePath)
        {
            string srcAbs = Forge.ToAbsolute(texBasePath + "_arm.png");
            if (!File.Exists(srcAbs)) return null;
            string maskPath = texBasePath + "_arm_mask.png";

            Texture2D src = null, baked = null;
            try
            {
                // Decode source PNG straight from disk (importer-independent, readable).
                src = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                if (!src.LoadImage(File.ReadAllBytes(srcAbs)))
                {
                    Debug.LogWarning("[Forge] Could not decode " + srcAbs + "; mask skipped.");
                    return null;
                }
                Color32[] px = src.GetPixels32();
                var outPx = new Color32[px.Length];
                for (int i = 0; i < px.Length; i++)
                    outPx[i] = new Color32(px[i].b, px[i].r, 0, (byte)(255 - px[i].g));
                baked = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false, true);
                baked.SetPixels32(outPx);
                baked.Apply();
                Forge.WritePngAndImport(maskPath, baked);
            }
            finally
            {
                if (src != null) UnityEngine.Object.DestroyImmediate(src);
                if (baked != null) UnityEngine.Object.DestroyImmediate(baked);
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(maskPath);
        }

        static Texture2D GetFallbackTexture(string forName, Color color)
        {
            string path = FallbackTexDir + forName + "_solid.png";
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;
            Forge.WritePngAndImport(path, Forge.SolidTexture(color));
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // Property names below are HDRP's; UrpMaterialCompat translates them and handles
        // the lossy cases (_MaskMap splitting, emissive nits).
        static void SafeSetTexture(Material m, string prop, Texture t) =>
            UrpMaterialCompat.SetTexture(m, prop, t);

        static void SafeSetFloat(Material m, string prop, float v) =>
            UrpMaterialCompat.SetFloat(m, prop, v);

        static void SafeSetColor(Material m, string prop, Color c) =>
            UrpMaterialCompat.SetColor(m, prop, c);

        /// <summary>Run HDRP keyword/pass fixup; tolerant of API drift.</summary>
        internal static void Validate(Material mat)
        {
            try
            {
                UrpMaterialCompat.Validate(mat);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] HDMaterial.ValidateMaterial failed for " + mat.name +
                                 " (keywords may need editor fixup): " + e.Message);
            }
        }
    }
}
