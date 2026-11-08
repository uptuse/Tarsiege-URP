using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// URP replacement for HdrpSetup.
    ///
    /// The structural difference from HDRP: HDRP kept one pipeline asset and toggled
    /// SSAO / SSR / volumetrics per frame through Volume overrides. URP cannot — those are
    /// Renderer Features compiled into a renderer asset — so each visual quality tier gets its
    /// own URP asset + renderer, and VisualQualityProfile.Apply swaps the whole asset.
    ///
    /// Features with no URP equivalent are deliberately absent rather than approximated:
    /// volumetric fog, volumetric clouds, screen-space reflections, screen-space GI,
    /// contact shadows, micro-shadows.
    /// </summary>
    internal static class UrpSetup
    {
        const string SettingsDir = "Assets/Settings";
        const string VolumeProfilePath = SettingsDir + "/TarsiegeVolumeProfile.asset";
        const string StormProfilePath = SettingsDir + "/TarsiegeStormProfile.asset";
        const string QualityDir = "Assets/Resources/Data/Presentation";
        const string SkyboxPath = SettingsDir + "/TarsiegeSky.mat";

        /// <summary>
        /// Compass azimuth of the forged sun: SkyDirector.SunYawDeg(bootTimeOfDay01 0.638) = 30.
        /// The HDRI is rotated onto this, not the other way round. Kept literal so this forge
        /// does not depend on the runtime assembly's private curve.
        /// </summary>
        const float ForgedSunAzimuthDeg = 30f;

        struct Tier
        {
            public string name;
            public bool ssao;
            public float shadowDistance;
            public int cascades;
            public float renderScale;
            public bool softShadows;
            public int shadowResolution;
            public bool contactShadows;
        }

        static readonly Tier[] Tiers =
        {
            // Preserve native output resolution in every tier. The fast-moving camera makes
            // sub-native rendering and reconstruction visibly soft even at modest reductions.
            // CALIBRATED: measured GPU 1.27ms (Performance) / 3.37ms (Showcase) at 1080p against
            // a 10ms budget — 3x headroom — so the HDRP-era scales were far too conservative.
            new Tier { name = "Performance", ssao = false, shadowDistance = 60f,  cascades = 2,
                       renderScale = 1.00f, softShadows = false, shadowResolution = 1024,
                       contactShadows = false },
            new Tier { name = "High",        ssao = true,  shadowDistance = 90f,  cascades = 4,
                       renderScale = 1.00f, softShadows = true,  shadowResolution = 2048,
                       contactShadows = true },
            new Tier { name = "Showcase",    ssao = true,  shadowDistance = 250f, cascades = 4,
                       renderScale = 1.25f, softShadows = true,  shadowResolution = 4096,
                       contactShadows = true },
        };

        internal static void Run()
        {
            Forge.EnsureFolder(SettingsDir);
            var assets = new Dictionary<string, UniversalRenderPipelineAsset>();

            foreach (Tier tier in Tiers)
                assets[tier.name] = CreateTierAsset(tier);

            CreateSkybox();
            CreateVolumeProfile();
            CreateStormProfile();
            WireQualityProfiles(assets);
            AssignPipeline(assets);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        /// <summary>
        /// URP has no PhysicallyBasedSky. A photographic HDRI cubemap stands in when SkyForge has
        /// baked one, and the stock procedural sky is the fallback when it has not. SkyDirector
        /// drives exposure (and, on the procedural path, tint/atmosphere) plus ambient intensity
        /// from sun elevation. Ambient is sourced from the skybox so it follows automatically.
        ///
        /// Both paths expose <c>_Exposure</c>, which is load-bearing beyond the day/night curve:
        /// ApvForge blacks the sky through it to bake bounce without a sky term.
        /// </summary>
        static void CreateSkybox()
        {
            Material mat = CreateHdriSkybox() ?? CreateProceduralSkybox();
            if (mat == null) return;

            RenderSettings.skybox = mat;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Skybox;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.defaultReflectionMode =
                UnityEngine.Rendering.DefaultReflectionMode.Skybox;
            // Built-in fog stays OFF: TarsiegeAtmosphereFeature's height-fog pass replaces it and
            // running both would double the haze. The built-in version had no altitude term, so
            // it hazed the distant peaks HDRP deliberately left clear above maximumHeight 700.
            RenderSettings.fog = false;
            Forge.Ok(SkyboxPath);
        }

        /// <summary>
        /// Photographic sky from the HDRI cubemap SkyForge bakes. Returns null when the cubemap is
        /// absent (no staged source on this machine), which is the fresh-clone case, not an error.
        /// When the NIGHT cubemap is baked too, the same asset is built on Tarsiege/SkyboxBlend,
        /// which carries both cubes and cross-fades them under SkyDirector's _Blend.
        ///
        /// The panorama is ROTATED to the sun rather than the sun being moved to the panorama.
        /// SkyDirector's whole lighting calibration — sun elevation 46.2 / yaw 30, fog colour,
        /// ambient level, APV intensity, contact-shadow strength — was tuned against the forged
        /// sun angle, and the APV bounce is baked at it. Rotating the sky is free; moving the sun
        /// invalidates all of that. See SkyForge.HdriSunAzimuthDeg for the measurement.
        ///
        /// ⚠ The _Rotation OFFSET is a computed starting value, not a verified one. The sun's
        /// position in the source EXR was measured directly (equirect longitude 214.26), but where
        /// the importer's Cylindrical conversion lands longitude 0 in cube space is a convention
        /// this was not able to test. If the painted sun does not sit on the directional light
        /// after the first forge run, the fix is one number: spin _Rotation on TarsiegeSky.mat
        /// until the disk lands on the light, then write that offset into ForgedSunAzimuthDeg's
        /// subtraction here. ELEVATION is convention-independent and needs no such check.
        /// </summary>
        static Material CreateHdriSkybox()
        {
            var cube = AssetDatabase.LoadAssetAtPath<Cubemap>(SkyForge.SkyCubemapPath);
            if (cube == null) return null;

            // Day + night cubes -> the blend shader; day alone -> the stock one. Both write
            // the SAME asset path, so the GUID (and every scene/profile reference to it)
            // survives a machine that has only the day HDRI staged.
            var nightCube = AssetDatabase.LoadAssetAtPath<Cubemap>(SkyForge.NightSkyCubemapPath);
            Shader blend = nightCube != null ? Shader.Find("Tarsiege/SkyboxBlend") : null;
            if (nightCube != null && blend == null)
                Debug.LogWarning("[UrpSetup] Tarsiege/SkyboxBlend not found; night cubemap " +
                                 "ignored and the sky stays on Skybox/Cubemap.");

            Shader shader = blend ?? Shader.Find("Skybox/Cubemap");
            if (shader == null)
            {
                Debug.LogWarning("[UrpSetup] Skybox/Cubemap not found; falling back to procedural.");
                return null;
            }

            var mat = new Material(shader) { name = "TarsiegeSky" };
            mat.SetTexture("_Tex", cube);
            if (blend != null)
            {
                mat.SetTexture("_NightTex", nightCube);
                // Starts fully on the day cube: SkyDirector.ApplySkyAmbient drives _Blend
                // from sun elevation every apply, and the forged clock is frozen at midday.
                mat.SetFloat("_Blend", 0f);
                // No sun to align the night panorama to, so it inherits the day rotation:
                // any horizon feature in either sky then keeps the same compass bearing
                // across the cross-fade. Retune by eye exactly like _Rotation if the night
                // HDRI's baked horizon lights land somewhere they should not.
                mat.SetFloat("_NightRotation",
                    Mathf.Repeat(SkyForge.HdriSunAzimuthDeg - ForgedSunAzimuthDeg, 360f));
            }
            // Skybox/Cubemap multiplies by unity_ColorSpaceDouble (2 in linear), so 0.5 grey is
            // the NEUTRAL tint here. White would silently double the sky's brightness.
            mat.SetColor("_Tint", new Color(0.5f, 0.5f, 0.5f, 1f));
            // Cosmetic on the asset: SkyDirector overwrites _Exposure every apply with its
            // day/night curve (DaySkyExposure 0.68 at the frozen midday the clock now holds).
            mat.SetFloat("_Exposure", 1f);
            mat.SetFloat("_Rotation",
                Mathf.Repeat(SkyForge.HdriSunAzimuthDeg - ForgedSunAzimuthDeg, 360f));
            // Take the return value — see CreateTierAsset. Returning the passed-in instance hands
            // back a DESTROYED object, and a destroyed UnityEngine.Object compares == null, so
            // CreateSkybox's null-guard would silently swallow the whole ambient/reflection/fog
            // wiring on every re-run while the .mat on disk looked perfectly correct.
            return Forge.CreateAsset(mat, SkyboxPath);
        }

        /// <summary>Art-directed analytical gradient — the fallback when no HDRI is staged.</summary>
        static Material CreateProceduralSkybox()
        {
            Shader shader = Shader.Find("Tarsiege/AtmosphericSkybox");
            if (shader == null)
                shader = Shader.Find("Skybox/Procedural");
            if (shader == null)
            {
                Debug.LogWarning("[UrpSetup] no procedural skybox shader found; sky left at default");
                return null;
            }
            var mat = new Material(shader) { name = "TarsiegeSky" };
            mat.SetFloat("_SunSize", 0.018f);
            mat.SetFloat("_AtmosphereThickness", 1.0f);
            mat.SetColor("_SkyTint", new Color(0.62f, 0.66f, 0.72f, 1f));
            if (shader.name == "Tarsiege/AtmosphericSkybox")
            {
                mat.SetColor("_ZenithColor", new Color(0.08f, 0.23f, 0.54f, 1f));
                mat.SetColor("_MidColor", new Color(0.27f, 0.51f, 0.84f, 1f));
                mat.SetColor("_HorizonColor", new Color(0.70f, 0.84f, 0.98f, 1f));
                mat.SetColor("_GroundColor", new Color(0.22f, 0.28f, 0.36f, 1f));
                mat.SetColor("_SunColor", new Color(1.00f, 0.83f, 0.58f, 1f));
            }
            else
            {
                mat.SetFloat("_SunSizeConvergence", 3f);
                mat.SetColor("_GroundColor", new Color(0.28f, 0.26f, 0.22f, 1f));
            }
            mat.SetFloat("_Exposure", 1f);
            // Take the return value — see CreateHdriSkybox.
            return Forge.CreateAsset(mat, SkyboxPath);
        }

        static UniversalRenderPipelineAsset CreateTierAsset(Tier tier)
        {
            string rendererPath = $"{SettingsDir}/URP_{tier.name}_Renderer.asset";
            string assetPath = $"{SettingsDir}/URP_{tier.name}.asset";

            var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            rendererData.name = $"URP_{tier.name}_Renderer";
            AssignPostProcessData(rendererData);
            // MUST take the return value. Forge.CreateAsset preserves the GUID by copy-serializing
            // into the EXISTING asset and DestroyImmediate-ing the instance passed in — so on any
            // re-run (the asset already exists) `rendererData` is a destroyed object and every
            // AddX below throws MissingReferenceException. Only the first-ever run, where there is
            // nothing to copy into and the instance survives, worked.
            rendererData = Forge.CreateAsset(rendererData, rendererPath);

            AddDecals(rendererData);
            AddAtmosphere(rendererData, tier);
            AddNightVision(rendererData);
            AddHostileHighlight(rendererData);
            if (tier.ssao)
                AddSsao(rendererData);
            if (tier.name == "Showcase")
                AddScreenSpaceReflections(rendererData);

            UniversalRenderPipelineAsset asset = UniversalRenderPipelineAsset.Create(rendererData);
            asset.name = $"URP_{tier.name}";
            asset.msaaSampleCount = tier.name == "Performance" ? 2 : 4;
            asset.supportsHDR = true;
            asset.hdrColorBufferPrecision = tier.name == "Showcase"
                ? HDRColorBufferPrecision._64Bits
                : HDRColorBufferPrecision._32Bits;
            asset.colorGradingMode = tier.name == "Showcase"
                ? ColorGradingMode.HighDynamicRange
                : ColorGradingMode.LowDynamicRange;
            // External ColorLookup LUTs are authored at 32^3 and the shared VolumeProfile
            // must validate under every quality tier, including Showcase.
            asset.colorGradingLutSize = 32;
            asset.renderScale = tier.renderScale;
            asset.shadowDistance = tier.shadowDistance;
            asset.shadowCascadeCount = tier.cascades;
            // Heat distortion (Tarsiege/HeatDistortion) samples the opaque texture for
            // screen-space refraction behind jet exhaust.
            asset.supportsCameraOpaqueTexture = true;
            asset.supportsCameraDepthTexture = true;

            // Same contract as the renderer above: take the return value or ApplyLightSettings
            // writes to a destroyed instance and the pipeline asset handed back to
            // WireQualityProfiles/AssignPipeline is dead.
            asset = Forge.CreateAsset(asset, assetPath);
            // URP 17 exposes light/shadow config as read-only properties; they are only
            // writable through the serialised backing fields.
            ApplyLightSettings(asset, tier);
            return asset;
        }

        /// <summary>
        /// mainLightRenderingMode, supportsMainLightShadows, additionalLightsRenderingMode,
        /// supportsAdditionalLightShadows and supportsSoftShadows are all get-only on
        /// UniversalRenderPipelineAsset, so tier shadow config goes through SerializedObject.
        /// </summary>
        static void ApplyLightSettings(UniversalRenderPipelineAsset asset, Tier tier)
        {
            var so = new SerializedObject(asset);
            SetInt(so, "m_MainLightRenderingMode", 1);          // PerPixel
            SetBool(so, "m_MainLightShadowsSupported", true);
            SetInt(so, "m_MainLightShadowmapResolution", tier.shadowResolution);
            SetInt(so, "m_AdditionalLightsRenderingMode", 1);   // PerPixel
            // URP defaults this to 4 and it is a per-renderer cap, not a scene cap. The bunker
            // hall carries 12 punctual lights on a handful of merged meshes, so at 4 most of the
            // interior lighting was being dropped before it could reach a pixel. 8 is the max.
            SetInt(so, "m_AdditionalLightsPerObjectLimit", 8);
            SetBool(so, "m_AdditionalLightShadowsSupported", true);
            SetBool(so, "m_SoftShadowsSupported", tier.softShadows);
            SetBool(so, "m_ReflectionProbeBlending", tier.name != "Performance");
            SetBool(so, "m_ReflectionProbeBoxProjection", tier.name != "Performance");
            // Adaptive Probe Volumes on every tier: the probe data itself is baked by
            // ApvForge (Pipeline.BakeApv, after ForgeScene). lightProbeSystem's setter is
            // internal, hence the serialized field.
            SetInt(so, "m_LightProbeSystem", 1);        // LightProbeSystem.ProbeVolumes
            SetInt(so, "m_ProbeVolumeSHBands",
                tier.name == "Performance" ? 1 : 2);    // L1 performance, L2 high/showcase
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
        }

        /// <summary>
        /// Flip APV on/off across all three tier assets in place. ApvForge uses the off
        /// path to guarantee a failed bake never leaves APV enabled without data.
        /// </summary>
        internal static void SetProbeVolumesEnabled(bool on)
        {
            foreach (Tier tier in Tiers)
            {
                string path = $"{SettingsDir}/URP_{tier.name}.asset";
                var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
                if (asset == null)
                {
                    Debug.LogWarning($"[UrpSetup] {path} missing; APV toggle skipped");
                    continue;
                }
                var so = new SerializedObject(asset);
                SetInt(so, "m_LightProbeSystem", on ? 1 : 0);
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(asset);
                Forge.Ok($"{path} lightProbeSystem={(on ? "ProbeVolumes" : "LegacyLightProbes")}");
            }
        }

        static void SetInt(SerializedObject so, string path, int value)
        {
            SerializedProperty p = so.FindProperty(path);
            if (p != null) p.intValue = value;
            else Debug.LogWarning($"[UrpSetup] URP asset field {path} not found (API drift)");
        }

        static void SetBool(SerializedObject so, string path, bool value)
        {
            SerializedProperty p = so.FindProperty(path);
            if (p != null) p.boolValue = value;
            else Debug.LogWarning($"[UrpSetup] URP asset field {path} not found (API drift)");
        }

        /// <summary>
        /// SSAO is a Renderer Feature in URP, stored as a sub-asset of the renderer data.
        /// The feature's settings live in a private field, so they are written through
        /// SerializedObject rather than a public API.
        /// </summary>
        static void AddSsao(UniversalRendererData rendererData)
        {
            var ssao = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>();
            ssao.name = "ScreenSpaceAmbientOcclusion";
            ssao.hideFlags = HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(ssao, rendererData);
            rendererData.rendererFeatures.Add(ssao);

            var so = new SerializedObject(ssao);
            SerializedProperty settings = so.FindProperty("m_Settings");
            if (settings != null)
            {
                SetIfPresent(settings, "Intensity", 1.0f);
                SetIfPresent(settings, "Radius", 0.3f);
                SetIfPresent(settings, "Falloff", 100f);
                SerializedProperty half = settings.FindPropertyRelative("Downsample");
                if (half != null) half.boolValue = false;
                SerializedProperty normals = settings.FindPropertyRelative("NormalSamples");
                if (normals != null) normals.enumValueIndex = 2; // High
                SerializedProperty samples = settings.FindPropertyRelative("Samples");
                if (samples != null) samples.enumValueIndex = 0; // High (12 samples)
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(rendererData);
        }

        /// <summary>
        /// Height fog + contact shadows, the two HDRP atmosphere features with no URP equivalent.
        /// Contact shadows are the expensive half, so the Performance tier takes fog only —
        /// this is exactly the kind of per-tier split the tier-asset architecture exists for.
        /// </summary>
        static void AddAtmosphere(UniversalRendererData rendererData, Tier tier)
        {
            var atmosphere = ScriptableObject.CreateInstance<TarsiegeAtmosphereFeature>();
            atmosphere.name = "TarsiegeAtmosphere";
            atmosphere.hideFlags = HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(atmosphere, rendererData);
            rendererData.rendererFeatures.Add(atmosphere);

            var so = new SerializedObject(atmosphere);
            AssignShader(so, "heightFogShader", "Tarsiege/HeightFog");
            AssignShader(so, "contactShadowShader", "Tarsiege/ContactShadows");
            SetBool(so, "enableHeightFog", true);
            SetBool(so, "enableContactShadows", tier.contactShadows);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(rendererData);
        }

        /// <summary>
        /// Night vision goggles. On every tier, not just Showcase: the pass is one fullscreen
        /// blit that is not even enqueued while the goggles are off, and a player who switches
        /// quality tiers must not lose a piece of kit.
        /// </summary>
        static void AddNightVision(UniversalRendererData rendererData)
        {
            var nvg = ScriptableObject.CreateInstance<TarsiegeNightVisionFeature>();
            nvg.name = "TarsiegeNightVision";
            nvg.hideFlags = HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(nvg, rendererData);
            rendererData.rendererFeatures.Add(nvg);

            var so = new SerializedObject(nvg);
            AssignShader(so, "shader", "Tarsiege/NightVision");
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(rendererData);
        }

        /// <summary>
        /// Hostile silhouette rim, every tier: the pass draws only renderers HostileHighlighter
        /// has tagged and is not enqueued while none are, so it costs nothing in an empty
        /// world — and a player who drops a quality tier must not lose the ability to see the
        /// enemy. Look tuning is the feature's serialised defaults.
        /// </summary>
        static void AddHostileHighlight(UniversalRendererData rendererData)
        {
            var rim = ScriptableObject.CreateInstance<TarsiegeHostileHighlightFeature>();
            rim.name = "TarsiegeHostileHighlight";
            rim.hideFlags = HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(rim, rendererData);
            rendererData.rendererFeatures.Add(rim);

            var so = new SerializedObject(rim);
            AssignShader(so, "shader", "Tarsiege/HostileRim");
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(rendererData);
        }

        static void AddScreenSpaceReflections(UniversalRendererData rendererData)
        {
            var ssr = ScriptableObject.CreateInstance<TarsiegeScreenSpaceReflectionsFeature>();
            ssr.name = "TarsiegeScreenSpaceReflections";
            ssr.hideFlags = HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(ssr, rendererData);
            rendererData.rendererFeatures.Add(ssr);

            var so = new SerializedObject(ssr);
            AssignShader(so, "shader", "Tarsiege/ScreenSpaceReflections");
            SetInt(so, "steps", 28);
            SerializedProperty intensity = so.FindProperty("intensity");
            if (intensity != null) intensity.floatValue = 0.28f;
            SerializedProperty distance = so.FindProperty("maxDistance");
            if (distance != null) distance.floatValue = 100f;
            SerializedProperty thickness = so.FindProperty("thickness");
            if (thickness != null) thickness.floatValue = 0.25f;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(rendererData);
        }

        /// <summary>
        /// Serialise a shader reference by name. Shader.Find works at runtime only for shaders
        /// that ship in a build, so the forge stores a hard asset reference instead — otherwise
        /// the passes silently no-op in a player.
        /// </summary>
        static void AssignShader(SerializedObject so, string field, string shaderName)
        {
            SerializedProperty p = so.FindProperty(field);
            if (p == null)
            {
                Debug.LogWarning($"[UrpSetup] atmosphere field {field} not found (API drift)");
                return;
            }
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogError($"[UrpSetup] shader '{shaderName}' not found — atmosphere pass " +
                               "will not render. Did it fail to compile?");
                return;
            }
            p.objectReferenceValue = shader;
        }

        /// <summary>
        /// A renderer built with CreateInstance has no PostProcessData, and URP silently skips
        /// its ENTIRE post stack when that reference is null — no tonemapping, no bloom, no
        /// grading, no warning. Only the Create > Rendering menu path assigns it, which is why
        /// building the renderer in code lost post processing without a single log line. Every
        /// Volume override in the project was dead behind this, independent of whether the
        /// profiles serialised.
        ///
        /// PostProcessData.GetDefaultPostProcessData() is internal, so the package asset is
        /// loaded from the same path it uses.
        /// </summary>
        static void AssignPostProcessData(UniversalRendererData rendererData)
        {
            const string path = "Packages/com.unity.render-pipelines.universal/" +
                                "Runtime/Data/PostProcessData.asset";
            var data = AssetDatabase.LoadAssetAtPath<PostProcessData>(path);
            if (data == null)
            {
                Debug.LogError("[UrpSetup] PostProcessData not found at " + path +
                               " — post processing will be skipped entirely (silently).");
                return;
            }
            rendererData.postProcessData = data;
        }

        /// <summary>
        /// URP decals need a renderer feature to exist at all. SceneForge places DecalProjectors
        /// and DecalAtlasBaker builds the materials, but without this feature on the renderer both
        /// are inert — no warning, nothing drawn. ScreenSpace technique avoids the DepthNormal
        /// prepass that DBuffer would add on Metal; normal blending is the only thing it gives up.
        /// </summary>
        static void AddDecals(UniversalRendererData rendererData)
        {
            var decals = ScriptableObject.CreateInstance<DecalRendererFeature>();
            decals.name = "DecalRendererFeature";
            decals.hideFlags = HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(decals, rendererData);
            rendererData.rendererFeatures.Add(decals);

            // m_Settings is private and DecalTechniqueOption is internal, so this goes through
            // SerializedObject like the SSAO settings below.
            var so = new SerializedObject(decals);
            SerializedProperty settings = so.FindProperty("m_Settings");
            if (settings != null)
            {
                SerializedProperty technique = settings.FindPropertyRelative("technique");
                if (technique != null) technique.enumValueIndex = 2;   // ScreenSpace
                SerializedProperty dist = settings.FindPropertyRelative("maxDrawDistance");
                if (dist != null) dist.floatValue = 250f;   // matches the Showcase shadow distance
            }
            else
            {
                Debug.LogWarning("[UrpSetup] DecalRendererFeature m_Settings not found (API drift)");
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(rendererData);
        }

        static void SetIfPresent(SerializedProperty parent, string name, float value)
        {
            SerializedProperty p = parent.FindPropertyRelative(name);
            if (p != null && p.propertyType == SerializedPropertyType.Float) p.floatValue = value;
        }

        /// <summary>
        /// The post stack SkiFlowFeedback (vignette pulse), TuningScreen and SkyDirector
        /// (postExposure) all reach into at runtime. Every component they TryGet must exist
        /// here or those systems silently no-op.
        /// </summary>
        static void CreateVolumeProfile()
        {
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            // Take the return value — see CreateTierAsset. On a re-run the instance passed in is
            // destroyed and every AddComponent below throws MissingReferenceException.
            profile = Forge.CreateAsset(profile, VolumeProfilePath);

            var tonemap = AddComponent<Tonemapping>(profile);
            tonemap.mode.Override(TonemappingMode.ACES);

            var bloom = AddComponent<Bloom>(profile);
            bloom.intensity.Override(0.22f);
            bloom.threshold.Override(1.2f);
            bloom.scatter.Override(0.52f);

            var vignette = AddComponent<Vignette>(profile);
            vignette.intensity.Override(0.12f);   // SkiFlowFeedback treats this as its baseline
            vignette.smoothness.Override(0.32f);

            var grain = AddComponent<FilmGrain>(profile);
            grain.active = false;
            grain.intensity.Override(0f);

            var chroma = AddComponent<ChromaticAberration>(profile);
            chroma.active = false;
            chroma.intensity.Override(0f);

            // URP 17 ships screen-space lens flare, the one HDRP effect that ported for free.
            // It samples the bloom pyramid, so it needs bloom.intensity > 0 above.
            var flare = AddComponent<ScreenSpaceLensFlare>(profile);
            flare.intensity.Override(1.2f);
            flare.bloomMip.Override(1);
            flare.firstFlareIntensity.Override(1f);
            flare.secondaryFlareIntensity.Override(0.8f);
            flare.warpedFlareIntensity.Override(0.7f);
            flare.samples.Override(1);            // 1 sample: the ghost count is already enough
            // Anamorphic streaks for the Broadside explosion core flash: only
            // pixels far above the bloom threshold streak, so the effect lives
            // and dies with the 0.07 s flash (and the brightest muzzle events).
            flare.streaksIntensity.Override(0.38f);
            flare.streaksLength.Override(0.6f);
            flare.streaksOrientation.Override(0f);
            flare.streaksThreshold.Override(0.9f);

            var balance = AddComponent<WhiteBalance>(profile);
            balance.temperature.Override(0f);
            balance.tint.Override(0f);

            // Fast ski/jet movement must remain readable. Even CameraOnly motion blur smears
            // the entire frame during turns, so keep the authored override explicitly off.
            var motion = AddComponent<MotionBlur>(profile);
            motion.active = false;
            motion.mode.Override(MotionBlurMode.CameraOnly);
            motion.quality.Override(MotionBlurQuality.Low);
            motion.intensity.Override(0f);
            motion.clamp.Override(0.05f);

            // SkyDirector fades APV out with the sun: the bounce is baked for the forged
            // daytime snapshot (bootTimeOfDay01 0.638) and glows wrongly at dusk/night
            // without this. intensityMultiplier 0 falls back to the ambient probe.
            var apv = AddComponent<ProbeVolumesOptions>(profile);
            apv.intensityMultiplier.Override(1f);

            // SkyDirector drives postExposure here; it must exist and be overridden or the
            // day/night curve has nothing to write to.
            var color = AddComponent<ColorAdjustments>(profile);
            color.postExposure.Override(0f);
            // Muted daylight without flattening the directional sun. These are explicit
            // midpoint choices from the terrain-look sweep; postExposure remains owned by
            // SkyDirector/ScreenshotTool so deterministic EV captures still work.
            color.contrast.Override(2f);
            color.saturation.Override(0f);

            EditorUtility.SetDirty(profile);
            Forge.Ok(VolumeProfilePath + " (components)");
        }

        static void CreateStormProfile()
        {
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            // Take the return value — see CreateTierAsset.
            profile = Forge.CreateAsset(profile, StormProfilePath);

            // HDRP leaned on volumetric fog for storms. URP has none, so the storm reads
            // through grading and vignette instead. NEEDS ART DIRECTION: this is a stand-in.
            var color = AddComponent<ColorAdjustments>(profile);
            color.saturation.Override(-32f);
            color.contrast.Override(-12f);
            // CALIBRATED: -1.5 was derived while post processing was being skipped entirely, so it
            // never actually ran. With the stack live it measured 0.82x, hence +0.28 stops.
            // Note this override REPLACES the base profile's postExposure (higher priority volume,
            // overrideState on), so ScreenshotTool's EV pin and UrpExposure.Bias do not reach a
            // storm shot — the value here has to be absolute. Raised again once the cloud layer
            // landed: an overcast storm sky is darker than the clear one this was tuned against.
            color.postExposure.Override(-0.83f);

            var vignette = AddComponent<Vignette>(profile);
            vignette.intensity.Override(0.32f);

            EditorUtility.SetDirty(profile);
            Forge.Ok(StormProfilePath + " (components)");
        }

        /// <summary>
        /// VolumeProfile.Add only instantiates the component and appends it to the in-memory
        /// list — it never calls AddObjectToAsset, so on save the component is dropped and the
        /// profile loads back with a null entry that OnEnable silently prunes. Every override
        /// authored without this helper is a no-op at runtime. HDRP's forge knew this
        /// (~/Tarsiege/Assets/Scripts/Editor/Build/HdrpSetup.cs AddComponent).
        /// </summary>
        static T AddComponent<T>(VolumeProfile profile) where T : VolumeComponent
        {
            T comp = profile.Add<T>(true);
            comp.name = typeof(T).Name;
            AssetDatabase.AddObjectToAsset(comp, profile);
            return comp;
        }

        /// <summary>Point each VisualQualityProfile at the URP asset built for its tier.</summary>
        static void WireQualityProfiles(Dictionary<string, UniversalRenderPipelineAsset> assets)
        {
            foreach (string tierName in new[] { "Performance", "High", "Showcase" })
            {
                string path = $"{QualityDir}/VisualQuality_{tierName}.asset";
                var profile = AssetDatabase.LoadAssetAtPath<VisualQualityProfile>(path);
                if (profile == null)
                {
                    Debug.LogWarning($"[UrpSetup] missing {path}; tier not wired");
                    continue;
                }
                profile.pipelineAsset = assets[tierName];
                EditorUtility.SetDirty(profile);
                Forge.Ok($"{path} -> URP_{tierName}");
            }
        }

        static void AssignPipeline(Dictionary<string, UniversalRenderPipelineAsset> assets)
        {
            // Performance is the boot default, matching the sandbox scene's initialTier.
            GraphicsSettings.defaultRenderPipeline = assets["Performance"];

            int active = QualitySettings.GetQualityLevel();
            int count = QualitySettings.names.Length;
            for (int i = 0; i < count; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                // Quality levels map onto tiers the same way VisualQualityProfile does:
                // 0-2 Performance, 3-4 High, 5 Showcase.
                QualitySettings.renderPipeline =
                    i >= 5 ? assets["Showcase"] : i >= 3 ? assets["High"] : assets["Performance"];
            }
            QualitySettings.SetQualityLevel(active, false);
            Forge.Ok("GraphicsSettings + QualitySettings render pipeline -> URP tier assets");
        }
    }
}
