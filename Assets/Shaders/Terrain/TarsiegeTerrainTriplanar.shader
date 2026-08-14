Shader "Tarsiege/TerrainTriplanar"
{
    Properties
    {
        // --- Tarsiege triplanar (rock layer, index 2).
        // Terrain UVs project top-down, so a vertical face smears the texture into
        // streaks. These re-project the rock layer on all three world planes as the
        // ground steepens. 1/112 matches TerrainForge's rock tileSize.
        _TriplanarScale("Triplanar UV per metre", Float) = 0.00892857
        _TriplanarStrength("Triplanar Strength", Range(0, 1)) = 1.0
        _TriplanarSlopeStart("Triplanar Slope Start", Range(0, 1)) = 0.25
        _TriplanarSlopeEnd("Triplanar Slope End", Range(0, 1)) = 0.55
        _TriplanarSharpness("Triplanar Blend Sharpness", Range(1, 16)) = 5.0

        // --- Tarsiege per-pixel parallax (ground; cliffs stay on triplanar).
        // Depth is in TERRAIN UV units — metres divided by terrain size — because the
        // march runs in terrain UV and shares one offset across all four layers.
        // MaterialForge derives it; 0.00011 is ~0.45 m over this map's 4096 m.
        _ParallaxAmplitude("Parallax Depth (terrain UV)", Float) = 0.00011
        // The same depth in metres, for the layer-array path: there the layer UV comes from
        // world position, not from the terrain UV, so the march runs in metres.
        _ParallaxDepthMetres("Parallax Depth (metres)", Float) = 0.45
        _ParallaxMinSteps("Parallax Min Steps (looking down)", Range(2, 32)) = 4
        _ParallaxMaxSteps("Parallax Max Steps (grazing)", Range(2, 32)) = 12
        // The fade is load-bearing, not a nicety: basemapDistance is 4000 on this
        // terrain, so there is no cheap distant path and every pixel would otherwise
        // pay for the march. Keep the band short and measure before widening it.
        _ParallaxFadeStart("Parallax Fade Start (m)", Float) = 35.0
        _ParallaxFadeEnd("Parallax Fade End (m)", Float) = 70.0

        // Terrain-wide occlusion baked by TerrainSurfaceForge from the heightmap.
        // White default means an unassigned map leaves lighting untouched.
        // --- Material palette, sampled by role index. DECLARED HERE ON PURPOSE.
        // An HLSL declaration alone is NOT enough: a texture that is not a shader PROPERTY
        // cannot be serialized onto a material, so Material.SetTexture silently no-ops and the
        // sampler falls back to its default. That renders as flat grey/white with no shader
        // error and no magenta — indistinguishable at a glance from "the UVs are wrong", which
        // is exactly how it was misdiagnosed twice. Same class as Material.SetVectorArray not
        // serialising: bind nothing, get defaults, get no warning.
        [HideInInspector] _TarsiegeAlbedoArray("Terrain Albedo Array", 2DArray) = "" {}
        [HideInInspector] _TarsiegeNormalArray("Terrain Normal Array", 2DArray) = "" {}
        [HideInInspector] _TarsiegeMaskArray("Terrain Mask Array", 2DArray) = "" {}
        // Per-texel slice index for each of the four roles. Point-sampled: an interpolated
        // index is a material that does not exist.
        [NoScaleOffset] _TarsiegeRoleIndex("Role Material Index (RGBA)", 2D) = "black" {}
        // xy = 1/tileMetres per slice, one texel per slice.
        [NoScaleOffset] _TarsiegeSliceTiling("Slice Tiling LUT", 2D) = "black" {}
        // 1 / index-map resolution, and how many texels the per-pixel jitter may reach.
        // The jitter is what turns a hard 4 m index boundary into a readable blend; 0 disables it
        // and restores the blocky patches, which is the useful A/B.
        _TarsiegeIndexTexel("Index Texel Size (1/res)", Float) = 0.0009765625
        _TarsiegeIndexBlend("Index Blend Width (texels)", Range(0, 4)) = 1.6

        // Within-material anti-tiling. The warp bends the tiling lattice (metres of
        // long-wavelength displacement of the sampling position); the macro field is baked
        // into the occlusion map's B channel and modulates albedo at zero sampler cost.
        // Both default to their shipped values and both A/B to 0.
        _TarsiegeTileWarp("Tile Warp Amplitude (m)", Range(0, 40)) = 10.0
        _TarsiegeMacroStrength("Macro Variation Strength", Range(0, 0.6)) = 0.0

        // R = baked occlusion, G = wetness (TerrainSurfaceForge.BakeOcclusion packs both).
        // White default keeps an unassigned map neutral for AO — note that also reads as fully
        // wet, which is why _WetnessStrength defaults the effect off if the map is missing.
        [NoScaleOffset] _TarsiegeOcclusionMap("Baked Terrain Occlusion (R) + Wetness (G)", 2D) = "white" {}

        // Wet ground: darker and shinier. Water fills surface pores, so less light scatters back
        // out and what reflects does so more specularly.
        // Tuned DOWN from 0.85/0.62/0.55 after looking at the frame: the moist belt covers most
        // of the playable valley, so a strong darken turned the whole hillside muddy rather than
        // reading as damp ground. Wet should be a local accent, not a global grade.
        _WetnessStrength("Wetness Strength", Range(0, 1)) = 0.45
        _WetnessDarken("Wetness Albedo Multiply", Range(0.3, 1)) = 0.80
        _WetnessSmoothness("Wetness Smoothness Floor", Range(0, 1)) = 0.45

        // Terrain-scale hue regions baked by TerrainForge. RGB stores the ecology
        // palette and A stores a signed value term around 0.5.
        [NoScaleOffset] _TarsiegeEcologyMap("Baked Terrain Ecology", 2D) = "white" {}
        [HideInInspector] _EcologyEnabled("Ecology Enabled", Float) = 0
        _EcologyTintStrength("Ecology Hue Strength", Range(0, 1)) = 0.15
        _EcologyValueStrength("Ecology Value Strength", Range(0, 0.2)) = 0.06

        [HideInInspector] [ToggleUI] _EnableHeightBlend("EnableHeightBlend", Float) = 0.0
        _HeightTransition("Height Transition", Range(0, 1.0)) = 0.0
        // Layer count is passed down to guide height-blend enable/disable, due
        // to the fact that heigh-based blend will be broken with multipass.
        [HideInInspector] [PerRendererData] _NumLayersCount ("Total Layer Count", Float) = 1.0

        // set by terrain engine
        [HideInInspector] _Control("Control (RGBA)", 2D) = "red" {}
        [HideInInspector] _Splat3("Layer 3 (A)", 2D) = "grey" {}
        [HideInInspector] _Splat2("Layer 2 (B)", 2D) = "grey" {}
        [HideInInspector] _Splat1("Layer 1 (G)", 2D) = "grey" {}
        [HideInInspector] _Splat0("Layer 0 (R)", 2D) = "grey" {}
        [HideInInspector] _Normal3("Normal 3 (A)", 2D) = "bump" {}
        [HideInInspector] _Normal2("Normal 2 (B)", 2D) = "bump" {}
        [HideInInspector] _Normal1("Normal 1 (G)", 2D) = "bump" {}
        [HideInInspector] _Normal0("Normal 0 (R)", 2D) = "bump" {}
        [HideInInspector] _Mask3("Mask 3 (A)", 2D) = "grey" {}
        [HideInInspector] _Mask2("Mask 2 (B)", 2D) = "grey" {}
        [HideInInspector] _Mask1("Mask 1 (G)", 2D) = "grey" {}
        [HideInInspector] _Mask0("Mask 0 (R)", 2D) = "grey" {}
        [HideInInspector][Gamma] _Metallic0("Metallic 0", Range(0.0, 1.0)) = 0.0
        [HideInInspector][Gamma] _Metallic1("Metallic 1", Range(0.0, 1.0)) = 0.0
        [HideInInspector][Gamma] _Metallic2("Metallic 2", Range(0.0, 1.0)) = 0.0
        [HideInInspector][Gamma] _Metallic3("Metallic 3", Range(0.0, 1.0)) = 0.0
        [HideInInspector] _Smoothness0("Smoothness 0", Range(0.0, 1.0)) = 0.5
        [HideInInspector] _Smoothness1("Smoothness 1", Range(0.0, 1.0)) = 0.5
        [HideInInspector] _Smoothness2("Smoothness 2", Range(0.0, 1.0)) = 0.5
        [HideInInspector] _Smoothness3("Smoothness 3", Range(0.0, 1.0)) = 0.5

        // used in fallback on old cards & base map
        [HideInInspector] _MainTex("BaseMap (RGB)", 2D) = "grey" {}
        [HideInInspector] _BaseColor("Main Color", Color) = (1,1,1,1)

        [HideInInspector] _TerrainHolesTexture("Holes Map (RGB)", 2D) = "white" {}

        [ToggleUI] _EnableInstancedPerPixelNormal("Enable Instanced per-pixel normal", Float) = 1.0
    }

    HLSLINCLUDE

    #pragma multi_compile_fragment __ _ALPHATEST_ON

    // Sample the material palette from Texture2DArrays by role index instead of the four fixed
    // _Splat/_Normal/_Mask textures. File scope, not per-pass: SplatmapMix, NormalMapMix and
    // ComputeMasks are shared by ForwardLit, GBuffer and the depth/shadow passes, and a keyword
    // set on only some of them would sample different materials per pass.
    #pragma shader_feature_local _TARSIEGE_LAYER_ARRAY

    ENDHLSL

    SubShader
    {
        Tags { "Queue" = "Geometry-100" "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "Lit" "IgnoreProjector" = "False" "TerrainCompatible" = "True"}

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            // 3.5, not the stock 3.0: the parallax march is a dynamic fragment loop with
            // gradient-explicit sampling. 3.5 is the GLES3.0+ tier, which every platform
            // this project targets already meets. NOT tessellation — the renderer is
            // Forward and the primary target is Metal, which has no hull/domain stages.
            #pragma target 3.5

            #pragma vertex SplatmapVert
            #pragma fragment SplatmapFragment

            #define _METALLICSPECGLOSSMAP 1
            #define _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A 1

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
#if defined(UNITY_PLATFORM_META_QUEST)
            #pragma multi_compile _ META_QUEST_ORTHO_PROJ
            #pragma multi_compile _ META_QUEST_NO_SPOTLIGHTS_LIGHT_LOOP
#endif
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING
            #pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON
            #pragma multi_compile_fragment _ DEBUG_DISPLAY
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap

            #pragma shader_feature_local_fragment _TERRAIN_BLEND_HEIGHT
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local_fragment _MASKMAP
            // Sample normal in pixel shader when doing instancing
            #pragma shader_feature_local _TERRAIN_INSTANCED_PERPIXEL_NORMAL
            // Tarsiege per-pixel depth. A keyword rather than a constant so the A/B that
            // separates "shader too expensive" from "geometry too expensive" is a
            // material toggle, not a rebuild. Requires _MASKMAP — height is the mask B
            // channel — and compiles out entirely when off.
            #pragma shader_feature_local_fragment _TARSIEGE_PARALLAX

            #if USE_DYNAMIC_BRANCH_FOG_KEYWORD && SHADER_API_VULKAN && SHADER_API_MOBILE
            #define SKIP_SHADOWS_LIGHT_INDEX_CHECK 1
            #endif

            #include "Assets/Shaders/Terrain/TarsiegeTerrainInput.hlsl"
            #include "Assets/Shaders/Terrain/TarsiegeTerrainPasses.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags{"LightMode" = "ShadowCaster"}

            ZWrite On
            ColorMask 0

            HLSLPROGRAM
            #pragma target 2.0

            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment

            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap

            // -------------------------------------
            // Universal Pipeline keywords

            // This is used during shadow map generation to differentiate between directional and punctual light shadows, as they use different formulas to apply Normal Bias
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Assets/Shaders/Terrain/TarsiegeTerrainInput.hlsl"
            #include "Assets/Shaders/Terrain/TarsiegeTerrainPasses.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "GBuffer"
            Tags{"LightMode" = "UniversalGBuffer"}

            HLSLPROGRAM
            #pragma target 4.5

            // Deferred Rendering Path does not support the OpenGL-based graphics API:
            // Desktop OpenGL, OpenGL ES 3.0, WebGL 2.0.
            #pragma exclude_renderers gles3 glcore

            #pragma vertex SplatmapVert
            #pragma fragment SplatmapFragment

            #define _METALLICSPECGLOSSMAP 1
            #define _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A 1

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            //#pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            //#pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma multi_compile_fragment _ _RENDER_PASS_ENABLED
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING
            #pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap

            #pragma shader_feature_local _TERRAIN_BLEND_HEIGHT
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _MASKMAP
            // Sample normal in pixel shader when doing instancing
            #pragma shader_feature_local _TERRAIN_INSTANCED_PERPIXEL_NORMAL
            #define TERRAIN_GBUFFER 1

            #if USE_DYNAMIC_BRANCH_FOG_KEYWORD && SHADER_API_VULKAN && SHADER_API_MOBILE
            #define SKIP_SHADOWS_LIGHT_INDEX_CHECK 1
            #endif

            #include "Assets/Shaders/Terrain/TarsiegeTerrainInput.hlsl"
            #include "Assets/Shaders/Terrain/TarsiegeTerrainPasses.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutputFormat.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags{"LightMode" = "DepthOnly"}

            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 2.0

            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment

            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap

            #include "Assets/Shaders/Terrain/TarsiegeTerrainInput.hlsl"
            #include "Assets/Shaders/Terrain/TarsiegeTerrainPasses.hlsl"
            ENDHLSL
        }

        // This pass is used when drawing to a _CameraNormalsTexture texture
        Pass
        {
            Name "DepthNormals"
            Tags{"LightMode" = "DepthNormals"}

            ZWrite On

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex DepthNormalOnlyVertex
            #pragma fragment DepthNormalOnlyFragment

            #pragma shader_feature_local _NORMALMAP
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap

            #include "Assets/Shaders/Terrain/TarsiegeTerrainInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitDepthNormalsPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "SceneSelectionPass"
            Tags { "LightMode" = "SceneSelectionPass" }

            HLSLPROGRAM
            #pragma target 2.0

            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment

            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap

            #define SCENESELECTIONPASS
            #include "Assets/Shaders/Terrain/TarsiegeTerrainInput.hlsl"
            #include "Assets/Shaders/Terrain/TarsiegeTerrainPasses.hlsl"
            ENDHLSL
        }

        // This pass it not used during regular rendering, only for lightmap baking.
        Pass
        {
            Name "Meta"
            Tags{"LightMode" = "Meta"}

            Cull Off

            HLSLPROGRAM
            #pragma vertex TerrainVertexMeta
            #pragma fragment TerrainFragmentMeta

            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
            #pragma shader_feature EDITOR_VISUALIZATION
            #define _METALLICSPECGLOSSMAP 1
            #define _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A 1

            #include "Assets/Shaders/Terrain/TarsiegeTerrainInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitMetaPass.hlsl"

            ENDHLSL
        }

        UsePass "Hidden/Nature/Terrain/Utilities/PICKING"
    }
    Dependency "AddPassShader" = "Hidden/Universal Render Pipeline/Terrain/Lit (Add Pass)"
    Dependency "BaseMapShader" = "Hidden/Universal Render Pipeline/Terrain/Lit (Base Pass)"
    Dependency "BaseMapGenShader" = "Hidden/Universal Render Pipeline/Terrain/Lit (Basemap Gen)"

    CustomEditor "UnityEditor.Rendering.Universal.TerrainLitShaderGUI"

    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
