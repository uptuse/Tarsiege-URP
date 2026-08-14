#ifndef UNIVERSAL_TERRAIN_LIT_INPUT_INCLUDED
#define UNIVERSAL_TERRAIN_LIT_INPUT_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"

CBUFFER_START(UnityPerMaterial)
    float4 _MainTex_ST;
    half4 _BaseColor;
    half _Cutoff;

    UNITY_TEXTURE_STREAMING_DEBUG_VARS_FOR_TEX(_Control);
    float4 _Splat0_TexelSize, _Splat1_TexelSize, _Splat2_TexelSize, _Splat3_TexelSize;
    UNITY_TEXTURE_STREAMING_DEBUG_VARS_FOR_TEX(_Splat0);
    UNITY_TEXTURE_STREAMING_DEBUG_VARS_FOR_TEX(_Splat1);
    UNITY_TEXTURE_STREAMING_DEBUG_VARS_FOR_TEX(_Splat2);
    UNITY_TEXTURE_STREAMING_DEBUG_VARS_FOR_TEX(_Splat3);
CBUFFER_END

// ---------------------------------------------------------------- layer array
// Lifts Unity's four-material ceiling. The four splat channels stay ROLES; these say which
// MATERIAL fills each role at a texel, so every placement rule, the grass gate and the
// displacement amplitudes keep working untouched.
//
// Behind a keyword that defaults OFF: a terrain material that fails to compile renders 4 km of
// magenta, and batch mode reports only a spurious "All subshaders removed", so the fallback has
// to be the existing four-texture path rather than a broken screen.
TEXTURE2D_ARRAY(_TarsiegeAlbedoArray);  SAMPLER(sampler_TarsiegeAlbedoArray);
TEXTURE2D_ARRAY(_TarsiegeNormalArray);
TEXTURE2D_ARRAY(_TarsiegeMaskArray);
// Point-sampled by construction: these are INDICES. Bilinear would invent material 7 between
// 6 and 8, and a mip would average distinct materials into one that does not exist.
TEXTURE2D(_TarsiegeRoleIndex);          SAMPLER(sampler_TarsiegeRoleIndex);
// xy = 1/tileMetres, zw = tileOffset/tileMetres, one texel per slice.
//
// A TEXTURE, not a float4 array: Material.SetVectorArray does not serialize into a material
// asset, so an array bound that way reads back as ZEROS on load and every UV collapses to one
// texel — the terrain renders as flat average colour with no shader error and no magenta.
TEXTURE2D(_TarsiegeSliceTiling);        SAMPLER(sampler_TarsiegeSliceTiling);
float _TarsiegeIndexTexel;
float _TarsiegeIndexBlend;
// Metres of long-wavelength displacement applied to the sampling position, which bends the
// tiling lattice so one material stops reading as rows of identical squares. 0 restores the
// straight grid, which is the useful A/B.
float _TarsiegeTileWarp;
// How hard the baked macro-variation field (occlusion map, B channel) modulates albedo.
float _TarsiegeMacroStrength;

TEXTURE2D(_TarsiegeOcclusionMap);
SAMPLER(sampler_TarsiegeOcclusionMap);
TEXTURE2D(_TarsiegeEcologyMap);
SAMPLER(sampler_TarsiegeEcologyMap);

#define _Surface 0.0 // Terrain is always opaque

CBUFFER_START(_Terrain)
    half _NormalScale0, _NormalScale1, _NormalScale2, _NormalScale3;

    // Tarsiege triplanar. _TriplanarScale is UV-per-metre and must match the rock
    // TerrainLayer's tiling (1/112 for a 112 m tile), or the world-projected sample
    // drifts out of step with the planar one it blends against.
    half _TriplanarScale;
    half _TriplanarStrength;
    half _TriplanarSlopeStart;
    half _TriplanarSlopeEnd;
    half _TriplanarSharpness;
    half _EcologyEnabled;
    half _EcologyTintStrength;
    half _EcologyValueStrength;

    // Wetness, packed into the occlusion map's G channel — zero extra texture samples.
    half _WetnessStrength;
    half _WetnessDarken;
    half _WetnessSmoothness;

    // Tarsiege parallax. The heightmap has a post every 2 m, so nothing finer than
    // ~4 m can exist as geometry at any amplitude — this is where close-range facets
    // live instead, and being per-pixel it never touches the TerrainCollider that the
    // ski movement reads.
    //
    // TWO amplitudes because the march runs in two different spaces, one per sampling path
    // (see TarsiegeParallaxOffset). MaterialForge derives BOTH from the single constant
    // TerrainParallaxDepthMetres, so they cannot drift apart.
    //
    // _ParallaxAmplitude is a depth in TERRAIN UV units, i.e. metres / terrain size, and is
    // used only by the four-texture fallback path.
    // MUST be float, not half: half a metre over a 4096 m terrain is 1.2e-4, which sits
    // at the bottom of half's normal range and quantises into visible banding.
    float _ParallaxAmplitude;
    // _ParallaxDepthMetres is the same depth in metres, used by the layer-array path, whose
    // layer UVs are derived from world position rather than from the terrain UV.
    float _ParallaxDepthMetres;
    half _ParallaxMinSteps;
    half _ParallaxMaxSteps;
    // Fade is NOT optional. basemapDistance is 4000 on this terrain, so the full
    // shader runs across the whole 4 km map with no cheap distant path; without a
    // fade every terrain pixel on screen pays for the ray march.
    float _ParallaxFadeStart;
    float _ParallaxFadeEnd;
    half _Metallic0, _Metallic1, _Metallic2, _Metallic3;
    half _Smoothness0, _Smoothness1, _Smoothness2, _Smoothness3;
    half4 _DiffuseRemapScale0, _DiffuseRemapScale1, _DiffuseRemapScale2, _DiffuseRemapScale3;
    half4 _MaskMapRemapOffset0, _MaskMapRemapOffset1, _MaskMapRemapOffset2, _MaskMapRemapOffset3;
    half4 _MaskMapRemapScale0, _MaskMapRemapScale1, _MaskMapRemapScale2, _MaskMapRemapScale3;

    float4 _Control_ST;
    float4 _Control_TexelSize;
    half _DiffuseHasAlpha0, _DiffuseHasAlpha1, _DiffuseHasAlpha2, _DiffuseHasAlpha3;
    half _LayerHasMask0, _LayerHasMask1, _LayerHasMask2, _LayerHasMask3;
    half _SmoothnessSource0, _SmoothnessSource1, _SmoothnessSource2, _SmoothnessSource3;
    half4 _Splat0_ST, _Splat1_ST, _Splat2_ST, _Splat3_ST;
    half _HeightTransition;
    half _NumLayersCount;
    float _TerrainBasemapDistance;

#ifdef UNITY_INSTANCING_ENABLED
    float4 _TerrainHeightmapRecipSize;   // float4(1.0f/width, 1.0f/height, 1.0f/(width-1), 1.0f/(height-1))
#endif
    float4 _TerrainHeightmapScale;       // float4(hmScale.x, hmScale.y / (float)(kMaxHeight), hmScale.z, 0.0f)
    #ifdef SCENESELECTIONPASS
    int _ObjectId;
    int _PassValue;
    #endif
CBUFFER_END

TEXTURE2D(_Control);    SAMPLER(sampler_Control);
TEXTURE2D(_Splat0);     SAMPLER(sampler_Splat0);
TEXTURE2D(_Splat1);     SAMPLER(sampler_Splat1);
TEXTURE2D(_Splat2);     SAMPLER(sampler_Splat2);
TEXTURE2D(_Splat3);     SAMPLER(sampler_Splat3);

TEXTURE2D(_Normal0);     SAMPLER(sampler_Normal0);
TEXTURE2D(_Normal1);     SAMPLER(sampler_Normal1);
TEXTURE2D(_Normal2);     SAMPLER(sampler_Normal2);
TEXTURE2D(_Normal3);     SAMPLER(sampler_Normal3);

TEXTURE2D(_Mask0);      SAMPLER(sampler_Mask0);
TEXTURE2D(_Mask1);      SAMPLER(sampler_Mask1);
TEXTURE2D(_Mask2);      SAMPLER(sampler_Mask2);
TEXTURE2D(_Mask3);      SAMPLER(sampler_Mask3);

TEXTURE2D(_MainTex);       SAMPLER(sampler_MainTex);
TEXTURE2D(_SpecGlossMap);  SAMPLER(sampler_SpecGlossMap);
TEXTURE2D(_MetallicTex);   SAMPLER(sampler_MetallicTex);

#if defined(UNITY_INSTANCING_ENABLED) && defined(_TERRAIN_INSTANCED_PERPIXEL_NORMAL)
#define ENABLE_TERRAIN_PERPIXEL_NORMAL
#endif

#ifdef UNITY_INSTANCING_ENABLED
TEXTURE2D(_TerrainHeightmapTexture);
TEXTURE2D(_TerrainNormalmapTexture);
SAMPLER(sampler_TerrainNormalmapTexture);
#endif

UNITY_INSTANCING_BUFFER_START(Terrain)
UNITY_DEFINE_INSTANCED_PROP(float4, _TerrainPatchInstanceData)  // float4(xBase, yBase, skipScale, ~)
UNITY_INSTANCING_BUFFER_END(Terrain)

#ifdef _ALPHATEST_ON
TEXTURE2D(_TerrainHolesTexture);
SAMPLER(sampler_TerrainHolesTexture);

float SampleTerrainHolesTexture(float2 uv)
{
    return SAMPLE_TEXTURE2D(_TerrainHolesTexture, sampler_TerrainHolesTexture, uv).r;
}

void ClipHoles(float2 uv)
{
    float hole = SampleTerrainHolesTexture(uv);
    // Fixes bug where compression is enabled and 0 isn't actually 0 but low like 1/2047. (UUM-61913)
    float epsilon = 0.0005f;
    clip(hole < epsilon ? -1 : 1);
}
#endif

#define SampleLayerAlbedo(i) (SAMPLE_TEXTURE2D(_Splat##i, sampler_Splat0, splat##i##uv) * half4(_DiffuseRemapScale##i.rgb, 1.0h))

#ifdef _NORMALMAP
    #define SampleLayerNormal(i) UnpackNormalScale(SAMPLE_TEXTURE2D(_Normal##i, sampler_Normal0, splat##i##uv), _NormalScale##i)
#else
    #define SampleLayerNormal(i) half3(0.0, 0.0, 1.0)
#endif

#ifdef _MASKMAP
    #define SampleLayerMasks(i) (_MaskMapRemapOffset##i + _MaskMapRemapScale##i * lerp(0.5h, SAMPLE_TEXTURE2D(_Mask##i, sampler_Mask0, splat##i##uv), _LayerHasMask##i));
#else
    #define SampleLayerMasks(i) (_MaskMapRemapOffset##i + _MaskMapRemapScale##i * 0.5h);
#endif

half4 SampleMetallicSpecGloss(float2 uv, half albedoAlpha)
{
    half4 specGloss;
    specGloss = SAMPLE_TEXTURE2D(_MetallicTex, sampler_MetallicTex, uv);
    specGloss.a = albedoAlpha;
    return specGloss;
}

inline void InitializeStandardLitSurfaceData(float2 uv, out SurfaceData outSurfaceData)
{
    outSurfaceData = (SurfaceData)0;
    half4 albedoSmoothness = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);
    outSurfaceData.alpha = 1;

    half4 specGloss = SampleMetallicSpecGloss(uv, albedoSmoothness.a);
    outSurfaceData.albedo = albedoSmoothness.rgb;

    outSurfaceData.metallic = specGloss.r;
    outSurfaceData.specular = half3(0.0h, 0.0h, 0.0h);

    outSurfaceData.smoothness = specGloss.a;
    outSurfaceData.normalTS = SampleNormal(uv, TEXTURE2D_ARGS(_BumpMap, sampler_BumpMap));
    outSurfaceData.occlusion = 1;
    outSurfaceData.emission = 0;
}

void TerrainInstancing(inout float4 positionOS, inout float3 normal, inout float2 uv)
{
#ifdef UNITY_INSTANCING_ENABLED
    float2 patchVertex = positionOS.xy;
    float4 instanceData = UNITY_ACCESS_INSTANCED_PROP(Terrain, _TerrainPatchInstanceData);

    float2 sampleCoords = (patchVertex.xy + instanceData.xy) * instanceData.z; // (xy + float2(xBase,yBase)) * skipScale
    float height = UnpackHeightmap(_TerrainHeightmapTexture.Load(int3(sampleCoords, 0)));

    positionOS.xz = sampleCoords * _TerrainHeightmapScale.xz;
    positionOS.y = height * _TerrainHeightmapScale.y;

#ifdef ENABLE_TERRAIN_PERPIXEL_NORMAL
    normal = float3(0, 1, 0);
#else
    normal = _TerrainNormalmapTexture.Load(int3(sampleCoords, 0)).rgb * 2 - 1;
#endif
    uv = sampleCoords * _TerrainHeightmapRecipSize.zw;
#endif
}

void TerrainInstancing(inout float4 positionOS, inout float3 normal)
{
    float2 uv = { 0, 0 };
    TerrainInstancing(positionOS, normal, uv);
}

void TerrainInstancing(inout float4 positionOS)
{
    float3 normal = { 0, 0, 0 };
    TerrainInstancing(positionOS, normal);
}
#endif
