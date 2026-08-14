
#ifndef UNIVERSAL_TERRAIN_LIT_PASSES_INCLUDED
#define UNIVERSAL_TERRAIN_LIT_PASSES_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutput.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"

struct Attributes
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float2 texcoord : TEXCOORD0;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 uvMainAndLM              : TEXCOORD0; // xy: control, zw: lightmap
    #ifndef TERRAIN_SPLAT_BASEPASS
        float4 uvSplat01                : TEXCOORD1; // xy: splat0, zw: splat1
        float4 uvSplat23                : TEXCOORD2; // xy: splat2, zw: splat3
    #endif

    #if defined(_NORMALMAP) && !defined(ENABLE_TERRAIN_PERPIXEL_NORMAL)
        half4 normal                    : TEXCOORD3;    // xyz: normal, w: viewDir.x
        half4 tangent                   : TEXCOORD4;    // xyz: tangent, w: viewDir.y
        half4 bitangent                 : TEXCOORD5;    // xyz: bitangent, w: viewDir.z
    #else
        half3 normal                    : TEXCOORD3;
        half3 vertexSH                  : TEXCOORD4; // SH
    #endif

    #ifdef _ADDITIONAL_LIGHTS_VERTEX
        half4 fogFactorAndVertexLight   : TEXCOORD6; // x: fogFactor, yzw: vertex light
    #else
        half  fogFactor                 : TEXCOORD6;
    #endif

    float3 positionWS               : TEXCOORD7;

    #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
        float4 shadowCoord              : TEXCOORD8;
    #endif

#if defined(DYNAMICLIGHTMAP_ON)
    float2 dynamicLightmapUV        : TEXCOORD9;
#endif

#ifdef USE_APV_PROBE_OCCLUSION
    float4 probeOcclusion           : TEXCOORD10;
#endif

    float4 clipPos                  : SV_POSITION;
    UNITY_VERTEX_OUTPUT_STEREO
};

// ---------------------------------------------------------- Tarsiege baked occlusion
//
// A terrain-wide ambient occlusion map baked offline by TerrainSurfaceForge using
// horizon sampling: gullies, the feet of cliffs and valley floors darken, ridges and
// open ground stay bright. Sampled with the main terrain UV, so it is one texture read
// and it agrees with the geometry because it was derived from it.
//
// Declared at file scope, NOT inside the TERRAIN_SPLAT_BASEPASS guard: both the
// basepass and the splat path call it. Defaults to white, so a material without the
// map assigned is simply unshadowed rather than black.
// Everything a layer sample needs, gathered once per pixel. Declared unconditionally because
// the mix functions take it on both paths; only the array path reads more than the position.
//
// The two positions are NOT the same and the difference is load-bearing. `samplePositionWS` is
// where the surface is read from — the parallax march moves it along the view ray.
// `basePositionWS` is where the pixel actually is, and it is what derivatives, hashes and the
// triplanar projection must use: the march is a discrete search, so its offset is not smooth
// across a quad, and taking ddx of a marched position spikes the mip exactly the way a slice
// swap does.
struct TarsiegeSampleFrame
{
    float3 basePositionWS;      // raw pixel position: derivatives, index-map hash
    float3 warpedPositionWS;    // + tile warp: triplanar, which takes implicit derivatives
    float3 samplePositionWS;    // + tile warp + parallax: every gradient-explicit layer read
    float2 dWSdx, dWSdy;        // ddx/ddy of basePositionWS.xz — stable across the quad
    half4  slices;              // role -> slice index, fetched ONCE per pixel
};

// ---------------------------------------------------------------- Tarsiege tile warp
//
// Clusters break the pattern BETWEEN regions; this breaks it WITHIN one. A material still
// repeats at its own tile size wherever it is selected — rock_face_03 every 112 m, dirt_floor
// every 38 m — and on open ground that reads as a lattice of identical squares no amount of
// material variety fixes.
//
// Bending the lattice costs nothing but ALU: displace the sampling position by a smooth,
// long-wavelength field before the per-slice scale is applied. Within one tile the warp is
// very nearly a translation, so nothing distorts visibly; across many tiles it accumulates
// past a full tile and the rows stop lining up.
//
// Three rules hold this together:
//   * Wavelengths (363/690/400/587 m) are non-harmonic with each other AND with every entry
//     in PaletteTile (6-300 m). A warp sharing a period with the thing it hides trades one
//     visible pattern for a worse one — the same reason the cluster field picks 310/254/437/188.
//   * It is applied to the POSITION, once, so all four layers and the triplanar sample bend
//     together. A per-slice warp would tear every blend seam.
//   * Amplitude is bounded by the stretch it implies, not by taste: d(warp)/dx peaks at
//     amplitude * 0.0173, so 10 m gives at most ~17% local stretch, about a quarter of a mip.
//     That is why the derivatives are NOT re-derived from the warped position — the error is
//     small, and feeding a warped derivative back in would reintroduce exactly the quad
//     divergence SampleSliceGrad exists to remove.
float2 TarsiegeTileWarp(float2 positionXZ)
{
    float2 w;
    w.x = sin(positionXZ.x * 0.0173 + 1.7) * 0.62 + sin(positionXZ.y * 0.0091 - 0.4) * 0.38;
    w.y = sin(positionXZ.y * 0.0157 - 2.3) * 0.60 + sin(positionXZ.x * 0.0107 + 1.1) * 0.40;
    return w * _TarsiegeTileWarp;   // metres
}

#if defined(_TARSIEGE_LAYER_ARRAY)
// Cheap stable 2D hash. World-space input on purpose — a screen-space hash would crawl under
// camera motion, and this project has no TAA to resolve it.
float2 TarsiegeHash2(float2 p)
{
    float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.xx + p3.yz) * p3.zy);
}

// The four slice indices filling the four roles here.
//
// STOCHASTIC LOOKUP, and this is what makes materials blend at all. The index map is
// point-sampled by necessity — an interpolated index is a material that does not exist — so a
// texel boundary is a HARD swap, and at 4 m texels that reads as sharp rectangular patches on
// the ground and blocky steps up a mountainside. Dithering the SELECTION at bake time only
// moves the seam; it cannot soften it.
//
// Jittering the lookup UV per pixel does soften it: near a boundary, neighbouring pixels land
// in different index texels and pick different materials, so the seam becomes a fine stipple
// that reads as a gradient at any distance. Costs a hash and no extra texture fetch, which is
// why it is done here rather than by blending two materials per role (that would double every
// albedo, normal and mask sample).
//
// The jitter fades out with the pixel footprint: once one pixel covers more than an index
// texel the boundary is already sub-pixel, and jittering there would only add noise.
half4 TarsiegeRoleSlices(float2 terrainUV, float3 positionWS)
{
    float texelUV = _TarsiegeIndexTexel;                 // 1 / index map resolution
    float footprint = max(length(ddx(terrainUV)), length(ddy(terrainUV)));
    float fade = saturate(1.0 - footprint / max(texelUV, 1e-6));

    float2 jitter = (TarsiegeHash2(positionWS.xz * 1.4) - 0.5)
                  * (texelUV * _TarsiegeIndexBlend * fade);

    return SAMPLE_TEXTURE2D_LOD(_TarsiegeRoleIndex, sampler_TarsiegeRoleIndex,
                                terrainUV + jitter, 0) * 255.0h;
}

// UV *and* its analytic derivatives for a slice.
//
// Hardware derivatives are unusable here. Two neighbouring pixels in a quad can select
// DIFFERENT slices with different tile sizes, so the UV jumps between them and ddx/ddy spike —
// the sampler then drops to a far mip and the ground smears along every material boundary.
//
// ddx(positionWS) is smooth across the quad regardless of which material each pixel picked, so
// scaling that by this pixel's own 1/tile gives the derivative the UV *would* have had if the
// whole quad shared this slice. That is the correct gradient for this sample, and it removes
// the smear without softening anything real.
//
// The world-planar UV also cannot come from _Splat0_ST..3_ST any more: Unity writes those from
// the four TerrainLayers, and a role can now resolve to a material with a different tile.
void TarsiegeSliceUVGrad(TarsiegeSampleFrame frame, int slice,
                         out float2 uv, out float2 duvdx, out float2 duvdy)
{
    // LOAD, not a filtered sample. This is an indexed table lookup, not a texture: point
    // filtering already meant the sampler was doing nothing useful, and a texel fetch skips
    // the filter unit entirely. It runs once per layer sample (12x per pixel), so the
    // difference is not academic.
    float4 t = LOAD_TEXTURE2D(_TarsiegeSliceTiling, int2(slice, 0));
    uv    = frame.samplePositionWS.xz * t.xy + t.zw;
    duvdx = frame.dWSdx * t.xy;
    duvdy = frame.dWSdy * t.xy;
}

half4 SampleSliceGrad(TEXTURE2D_ARRAY_PARAM(tex, samp), TarsiegeSampleFrame frame, int slice)
{
    float2 uv, dx, dy;
    TarsiegeSliceUVGrad(frame, slice, uv, dx, dy);
    return SAMPLE_TEXTURE2D_ARRAY_GRAD(tex, samp, uv, slice, dx, dy);
}
#endif

half TarsiegeBakedOcclusion(float2 terrainUV)
{
    return SAMPLE_TEXTURE2D(_TarsiegeOcclusionMap, sampler_TarsiegeOcclusionMap, terrainUV).r;
}

// R = baked occlusion, G = wetness, B = macro variation. ONE fetch for all three: this map was
// already being sampled for AO with .gba discarded, so both extra terms are free at the sampler.
half3 TarsiegeOcclusionSample(float2 terrainUV)
{
    return SAMPLE_TEXTURE2D(_TarsiegeOcclusionMap, sampler_TarsiegeOcclusionMap, terrainUV).rgb;
}

// Terrain-wide luminance variation, and the other half of the within-material anti-tiling.
//
// The warp bends the lattice; this breaks the SIGNATURE. What makes a repeat legible at range
// is not the geometry of the grid, it is recognising the same light and dark blotches over and
// over — so a low-frequency field that cannot repeat (it is one baked map across the whole
// 4096 m, 4 m per texel) modulates them apart. It multiplies, so it keeps hue and only moves
// value, and it lands after the ecology tint, which is the same idea two octaves coarser.
//
// The channel is CENTRED on 0.5. That makes zero mean "darken by the full strength" rather
// than "no effect", which is why MaterialForge only sets a non-zero strength when it has an
// occlusion map to attach, and why the shader default is 0.
half3 TarsiegeMacroVariation(half3 albedo, half macro)
{
    return albedo * (1.0h + (macro * 2.0h - 1.0h) * _TarsiegeMacroStrength);
}

// Wet ground is DARKER and SHINIER — water fills the surface's pores, so less light scatters
// back out (albedo down) and what reflects does so more specularly (smoothness up). Two lerps,
// no branch, no extra sample.
void TarsiegeApplyWetness(half wet, inout half3 albedo, inout half smoothness)
{
    half w = saturate(wet * _WetnessStrength);
    albedo *= lerp(1.0h, _WetnessDarken, w);
    smoothness = lerp(smoothness, max(smoothness, _WetnessSmoothness), w);
}

half3 TarsiegeEcologyAlbedo(float2 terrainUV, half3 albedo)
{
    half4 ecology = SAMPLE_TEXTURE2D(
        _TarsiegeEcologyMap, sampler_TarsiegeEcologyMap, terrainUV);
    const half3 luminanceWeights = half3(0.2126h, 0.7152h, 0.0722h);
    half sourceLuminance = max(dot(albedo, luminanceWeights), 0.01h);
    half paletteLuminance = max(dot(ecology.rgb, luminanceWeights), 0.01h);
    half3 hueMapped = ecology.rgb * (sourceLuminance / paletteLuminance);
    half strength = _EcologyTintStrength * _EcologyEnabled;
    half3 hueBlended = lerp(albedo, hueMapped, strength);
    half value = 1.0h + (ecology.a * 2.0h - 1.0h)
               * _EcologyValueStrength * _EcologyEnabled;
    return max(0.0h, hueBlended * value);
}

void InitializeInputData(Varyings IN, half3 normalTS, out InputData inputData)
{
    inputData = (InputData)0;

    inputData.positionWS = IN.positionWS;
    inputData.positionCS = IN.clipPos;

    #if defined(_NORMALMAP) && !defined(ENABLE_TERRAIN_PERPIXEL_NORMAL)
        half3 viewDirWS = half3(IN.normal.w, IN.tangent.w, IN.bitangent.w);
        inputData.tangentToWorld = half3x3(-IN.tangent.xyz, IN.bitangent.xyz, IN.normal.xyz);
        inputData.normalWS = TransformTangentToWorld(normalTS, inputData.tangentToWorld);
        half3 SH = 0;
    #elif defined(ENABLE_TERRAIN_PERPIXEL_NORMAL)
        half3 viewDirWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
        float2 sampleCoords = (IN.uvMainAndLM.xy / _TerrainHeightmapRecipSize.zw + 0.5f) * _TerrainHeightmapRecipSize.xy;
        half3 normalWS = TransformObjectToWorldNormal(normalize(SAMPLE_TEXTURE2D(_TerrainNormalmapTexture, sampler_TerrainNormalmapTexture, sampleCoords).rgb * 2 - 1));
        half3 tangentWS = cross(GetObjectToWorldMatrix()._13_23_33, normalWS);
        inputData.normalWS = TransformTangentToWorld(normalTS, half3x3(-tangentWS, cross(normalWS, tangentWS), normalWS));
        half3 SH = IN.vertexSH;
    #else
        half3 viewDirWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
        inputData.normalWS = IN.normal;
        half3 SH = IN.vertexSH;
    #endif

    inputData.normalWS = NormalizeNormalPerPixel(inputData.normalWS);
    inputData.viewDirectionWS = viewDirWS;

    #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
        inputData.shadowCoord = IN.shadowCoord;
    #elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
        inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);
    #else
        inputData.shadowCoord = float4(0, 0, 0, 0);
    #endif

    #ifdef _ADDITIONAL_LIGHTS_VERTEX
        inputData.fogCoord = InitializeInputDataFog(float4(IN.positionWS, 1.0), IN.fogFactorAndVertexLight.x);
        inputData.vertexLighting = IN.fogFactorAndVertexLight.yzw;
    #else
    inputData.fogCoord = InitializeInputDataFog(float4(IN.positionWS, 1.0), IN.fogFactor);
    #endif

    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.clipPos);

    #if defined(DEBUG_DISPLAY)
    #if defined(DYNAMICLIGHTMAP_ON)
    inputData.dynamicLightmapUV = IN.dynamicLightmapUV;
    #endif
    #if defined(LIGHTMAP_ON)
    inputData.staticLightmapUV = IN.uvMainAndLM.zw;
    #else
    inputData.vertexSH = SH;
    #endif
    #if defined(USE_APV_PROBE_OCCLUSION)
    inputData.probeOcclusion = IN.probeOcclusion;
    #endif
    #endif
}

void InitializeBakedGIData(Varyings IN, inout InputData inputData)
{
    #if defined(_NORMALMAP) && !defined(ENABLE_TERRAIN_PERPIXEL_NORMAL)
    half3 SH = 0;
    #else
    half3 SH = IN.vertexSH;
    #endif

#if defined(_SCREEN_SPACE_IRRADIANCE)
    inputData.bakedGI = SAMPLE_GI(_ScreenSpaceIrradiance, inputData.positionCS.xy);
#elif defined(DYNAMICLIGHTMAP_ON)
    inputData.bakedGI = SAMPLE_GI(IN.uvMainAndLM.zw, IN.dynamicLightmapUV, SH, inputData.normalWS);
    inputData.shadowMask = SAMPLE_SHADOWMASK(IN.uvMainAndLM.zw);
#elif !defined(LIGHTMAP_ON) && (defined(PROBE_VOLUMES_L1) || defined(PROBE_VOLUMES_L2))
    inputData.bakedGI = SAMPLE_GI(SH,
        GetAbsolutePositionWS(inputData.positionWS),
        inputData.normalWS,
        inputData.viewDirectionWS,
        inputData.positionCS.xy,
        IN.probeOcclusion,
        inputData.shadowMask);
#else
    inputData.bakedGI = SAMPLE_GI(IN.uvMainAndLM.zw, SH, inputData.normalWS);
    inputData.shadowMask = SAMPLE_SHADOWMASK(IN.uvMainAndLM.zw);
#endif
}

#ifndef TERRAIN_SPLAT_BASEPASS

// ---------------------------------------------------------------- Tarsiege triplanar
//
// Terrain UVs are a top-down projection of world XZ. On a near-vertical face the UV
// barely advances as you climb, so the texture smears into vertical streaks — the
// single worst artefact on this map's cliffs, and the reason sculpting the heightmap
// alone never made them read as rock.
//
// Fix: on steep ground, sample the ROCK layer (index 2 — see TerrainForge.LayerDefs)
// projected on all three world planes and blend by the face normal. Only layer 2 is
// treated this way; it is what gets painted on cliffs, and doing all four would
// quadruple the sample count for surfaces that are never steep.
//
// _TriplanarScale is UV-per-metre and must match the rock TerrainLayer's tiling
// (1/112 for a 112 m tile) or geometry and paint drift apart.

half TarsiegeSteepMask(half3 geoNormalWS)
{
    // 1 at vertical, 0 at flat.
    half flatness = saturate(geoNormalWS.y);
    return smoothstep(_TriplanarSlopeStart, _TriplanarSlopeEnd, 1.0h - flatness) * _TriplanarStrength;
}

half3 TarsiegeTriplanarWeights(half3 geoNormalWS)
{
    half3 w = abs(geoNormalWS);
    w = pow(max(w, 1e-4h), _TriplanarSharpness);
    return w / max(w.x + w.y + w.z, 1e-4h);
}

// The cliff sample, re-projected on all three world planes for steep ground.
//
// Under the layer array this MUST follow the selected cliff material, not _Splat2: role 2 can
// resolve to lichen_rock or rock_06, and sampling the role's TerrainLayer here would have left
// every steep face showing the original rock while the flat ground around it changed.
// _TriplanarScale stays derived from rock_face_03's 112 m tile — slice 17 is deliberately tiled
// near it (110 m) so the world-projected scale stays honest across a swap.
half4 TarsiegeTriplanarAlbedo(float3 positionWS, half3 blend, int cliffSlice)
{
    float3 uvw = positionWS * _TriplanarScale;
#if defined(_TARSIEGE_LAYER_ARRAY)
    half4 x = SAMPLE_TEXTURE2D_ARRAY(_TarsiegeAlbedoArray, sampler_TarsiegeAlbedoArray, uvw.zy, cliffSlice);
    half4 y = SAMPLE_TEXTURE2D_ARRAY(_TarsiegeAlbedoArray, sampler_TarsiegeAlbedoArray, uvw.xz, cliffSlice);
    half4 z = SAMPLE_TEXTURE2D_ARRAY(_TarsiegeAlbedoArray, sampler_TarsiegeAlbedoArray, uvw.xy, cliffSlice);
#else
    half4 x = SAMPLE_TEXTURE2D(_Splat2, sampler_Splat0, uvw.zy);
    half4 y = SAMPLE_TEXTURE2D(_Splat2, sampler_Splat0, uvw.xz);
    half4 z = SAMPLE_TEXTURE2D(_Splat2, sampler_Splat0, uvw.xy);
#endif
    return x * blend.x + y * blend.y + z * blend.z;
}

// NOTE — no triplanar on NORMALS, deliberately.
//
// A first attempt sampled the rock normal on three world planes, combined them with a
// whiteout blend, and then tried to return the result to the terrain's tangent space by
// swizzling components. That is not a valid transform: reordering the channels of a
// world-space vector does not express it in tangent space. Every steep pixel received a
// wrong normal, the lighting went dark and flat, and the cliff looked WORSE than the
// stock shader. Doing this properly needs the terrain's actual tangent frame plumbed
// into the mix function; until then normals stay on the stock planar path, which is
// merely stretched rather than wrong.

// ---------------------------------------------------------------- Tarsiege parallax
//
// Per-pixel depth for the ground — the close-range facets the heightmap cannot hold.
//
// Why it has to be per-pixel: the terrain heightmap carries one post every 2 m, so no
// feature finer than roughly 4 m can exist as geometry at ANY amplitude. An attempt at
// 13 m and 31 m bump sizes came out flatter than larger ones, because at that size the
// source depth map resolved to 4x4 and 8x8 pixels — no information — while still
// spending half the height budget. Close-range detail is therefore a shading problem,
// not a displacement problem.
//
// The consequence that matters for this game: TerrainSurfaceForge's offline
// displacement writes the same TerrainData the TerrainCollider uses, so it changes the
// surface PlayerMotor skis on. This pass cannot. It moves no vertex and writes no
// height; skiing is bit-identical with it on or off.
//
// THE TANGENT FRAME HERE IS EXACT — unlike the swizzle that sank triplanar normals
// above. Terrain UVs parameterise a heightfield over world XZ, and for h(x,z) the
// surface normal is proportional to (-dh/dx, 1, -dh/dz). That inverts: both tangents
// fall straight out of the normal, with no per-vertex tangent plumbing.
//
// It fades out as the ground steepens, deliberately. That parameterisation degenerates
// as ny -> 0, and near-vertical is precisely the band triplanar takes over, so the two
// hand off to each other rather than fighting over the same pixels.

#if defined(_TARSIEGE_PARALLAX) && defined(_MASKMAP)

// Which of the four roles has the most weight here, and how to read that role out of a
// half4 without dynamic indexing (which forces the whole vector to memory on some targets).
int TarsiegeDominantRole(half4 w)
{
    int i = (w.g > w.r) ? 1 : 0;
    half m = max(w.r, w.g);
    i = (w.b > m) ? 2 : i;  m = max(m, w.b);
    i = (w.a > m) ? 3 : i;
    return i;
}

half TarsiegeSelect4(half4 v, int i)
{
    half2 ab = (i < 2) ? v.xy : v.zw;
    return ((i & 1) == 0) ? ab.x : ab.y;
}

// ---- the space the march runs in --------------------------------------------------------
//
// ONE loop, two coordinate spaces, chosen by how layers are actually sampled:
//
//   layer array   WORLD XZ, IN METRES. Every layer UV on that path is derived from
//                 positionWS, so an offset expressed in terrain UV reaches NOTHING — which
//                 is exactly what this pass did from the moment the array path was enabled
//                 until this fix. It wrote its result into IN.uvSplat01/23, which only the
//                 four-texture branches read, so the whole march was dead code and the
//                 compiler removed it: the effect vanished silently and for FREE. Measured
//                 A/B, same session, control bookmark within 1%: restoring it costs 3-8%.
//                 The 5-16% in TERRAIN_SURFACE.md is a PRE-ARRAY number for the four-mask
//                 march and is not what this pass costs now.
//   four-texture  TERRAIN UV, which is what _Splat0_ST..3_ST transform.
//
// Amplitude follows the space — metres, or metres over terrain size. MaterialForge derives
// both from the one constant TerrainParallaxDepthMetres, so they cannot drift apart.

// Surface height at a marching-space coordinate. Height is the mask map's B channel
// (TerrainForge bakes _disp.png there). Explicit gradients: inside the march the coordinate
// is a loop variable, so implicit derivatives would be meaningless and would also drop the
// sampler to full rate.
//
// ONE fetch on the array path, not four. The old four-mask blend predates the role index:
// there was no per-pixel notion of WHICH material's relief a pixel shows, so it blended all
// four and threw most of it away. The index map answers that directly, so the march follows
// the dominant role's slice. That is the 4x saving TERRAIN_SURFACE.md names.
//
// The cost is a seam wherever dominance flips: the marched height field switches source, so
// the offset jumps by up to the full amplitude (0.45 m) across that line. It is a STATIC
// line in world space, and the alternative — picking stochastically so the flip stipples —
// trades it for per-pixel noise in a shading term with no TAA to resolve it. Static beats
// crawling here. If it ever reads badly, shrink _ParallaxDepthMetres before adding fetches.
half TarsiegeSurfaceHeight(float2 p, float2 dpdx, float2 dpdy,
                           half4 splatControl, half4 hasMask, int slice, half sliceHasMask)
{
#if defined(_TARSIEGE_LAYER_ARRAY)
    float4 t = LOAD_TEXTURE2D(_TarsiegeSliceTiling, int2(slice, 0));
    half h = SAMPLE_TEXTURE2D_ARRAY_GRAD(_TarsiegeMaskArray, sampler_TarsiegeAlbedoArray,
                                         p * t.xy + t.zw, slice,
                                         dpdx * t.xy, dpdy * t.xy).b;
    return lerp(0.5h, h, sliceHasMask);
#else
    half4 h;
    h.x = SAMPLE_TEXTURE2D_GRAD(_Mask0, sampler_Mask0, p * _Splat0_ST.xy + _Splat0_ST.zw,
                                dpdx * _Splat0_ST.xy, dpdy * _Splat0_ST.xy).b;
    h.y = SAMPLE_TEXTURE2D_GRAD(_Mask1, sampler_Mask0, p * _Splat1_ST.xy + _Splat1_ST.zw,
                                dpdx * _Splat1_ST.xy, dpdy * _Splat1_ST.xy).b;
    h.z = SAMPLE_TEXTURE2D_GRAD(_Mask2, sampler_Mask0, p * _Splat2_ST.xy + _Splat2_ST.zw,
                                dpdx * _Splat2_ST.xy, dpdy * _Splat2_ST.xy).b;
    h.w = SAMPLE_TEXTURE2D_GRAD(_Mask3, sampler_Mask0, p * _Splat3_ST.xy + _Splat3_ST.zw,
                                dpdx * _Splat3_ST.xy, dpdy * _Splat3_ST.xy).b;
    // A layer with no mask map contributes flat mid-height rather than a hole.
    h = lerp(half4(0.5h, 0.5h, 0.5h, 0.5h), h, hasMask);
    return dot(splatControl, h);
#endif
}

// Offset along the view ray, in the marching space. Returns zero wherever the effect is
// faded out, which is the common case and costs one branch instead of a march.
//
// The derivatives are passed IN, not taken here: they used to be read after the early-out,
// i.e. inside divergent control flow, where the result is undefined by the language even
// though every compiler we build with hoists them.
float2 TarsiegeParallaxOffset(float2 p, float2 dpdx, float2 dpdy,
                              half4 splatControl, half4 hasMask, int slice, half sliceHasMask,
                              float3 positionWS, half3 geoNormalWS)
{
    float3 viewVec = GetWorldSpaceViewDir(positionWS);
    float viewDist = length(viewVec);

    float fade = 1.0 - saturate((viewDist - _ParallaxFadeStart) /
                                max(_ParallaxFadeEnd - _ParallaxFadeStart, 1e-3));
    // Hand off to triplanar as the ground goes vertical, where terrain UVs stop meaning
    // anything useful and this parameterisation degenerates.
    fade *= 1.0 - TarsiegeSteepMask(geoNormalWS);
    if (fade <= 0.01)
        return float2(0.0, 0.0);

    half ny = max(geoNormalWS.y, 1e-3h);
    half3 tangentWS = normalize(half3(1.0h, -geoNormalWS.x / ny, 0.0h));
    half3 bitangentWS = normalize(half3(0.0h, -geoNormalWS.z / ny, 1.0h));
    half3 viewWS = (half3)(viewVec / max(viewDist, 1e-4));
    half3 viewTS = half3(dot(viewWS, tangentWS), dot(viewWS, bitangentWS),
                         dot(viewWS, geoNormalWS));

#if defined(_TARSIEGE_LAYER_ARRAY)
    float amplitude = _ParallaxDepthMetres;     // p is world XZ in metres
#else
    float amplitude = _ParallaxAmplitude;       // p is terrain UV
#endif

    // Clamped so a grazing view cannot drive the offset to infinity and smear.
    half nz = max(viewTS.z, 0.05h);
    float2 maxOffset = (float2)(viewTS.xy / nz) * amplitude * fade;

    // More steps when looking along the surface (where parallax is most visible and
    // most prone to stepping), fewer when looking straight down at it.
    int steps = (int)clamp(lerp(_ParallaxMaxSteps, _ParallaxMinSteps, saturate(nz)), 2.0h, 32.0h);
    float stepDepth = 1.0 / steps;
    float2 stepOffset = maxOffset * stepDepth;

    float prevDepth = 0.0, currDepth = 0.0;
    float2 prevP = p, currP = p;
    half prevHeight, currHeight;
    currHeight = TarsiegeSurfaceHeight(currP, dpdx, dpdy, splatControl, hasMask,
                                       slice, sliceHasMask);
    prevHeight = currHeight;

    [loop]
    for (int i = 0; i < steps; i++)
    {
        if (currDepth >= 1.0 - currHeight)
            break;
        prevDepth = currDepth; prevP = currP; prevHeight = currHeight;
        currDepth += stepDepth;
        currP -= stepOffset;
        currHeight = TarsiegeSurfaceHeight(currP, dpdx, dpdy, splatControl, hasMask,
                                           slice, sliceHasMask);
    }

    // One linear refinement across the straddled interval. Without it the step count
    // shows up directly as terracing on shallow gradients.
    float after = (1.0 - currHeight) - currDepth;
    float before = (1.0 - prevHeight) - prevDepth;
    float t = saturate(before / max(before - after, 1e-5));
    return lerp(prevP, currP, t) - p;
}

#endif // _TARSIEGE_PARALLAX && _MASKMAP

void NormalMapMix(float2 terrainUV, float4 uvSplat01, float4 uvSplat23, inout half4 splatControl, inout half3 mixedNormal,
                  TarsiegeSampleFrame frame, half3 geoNormalWS)
{
    #if defined(_NORMALMAP)
        half3 nrm = half(0.0);
#if defined(_TARSIEGE_LAYER_ARRAY)
        int n0 = (int)frame.slices.r, n1 = (int)frame.slices.g, n2 = (int)frame.slices.b, n3 = (int)frame.slices.a;
        nrm += splatControl.r * UnpackNormalScale(SampleSliceGrad(_TarsiegeNormalArray, sampler_TarsiegeAlbedoArray, frame, n0), _NormalScale0);
        nrm += splatControl.g * UnpackNormalScale(SampleSliceGrad(_TarsiegeNormalArray, sampler_TarsiegeAlbedoArray, frame, n1), _NormalScale1);
        nrm += splatControl.b * UnpackNormalScale(SampleSliceGrad(_TarsiegeNormalArray, sampler_TarsiegeAlbedoArray, frame, n2), _NormalScale2);
        nrm += splatControl.a * UnpackNormalScale(SampleSliceGrad(_TarsiegeNormalArray, sampler_TarsiegeAlbedoArray, frame, n3), _NormalScale3);
#else
        nrm += splatControl.r * UnpackNormalScale(SAMPLE_TEXTURE2D(_Normal0, sampler_Normal0, uvSplat01.xy), _NormalScale0);
        nrm += splatControl.g * UnpackNormalScale(SAMPLE_TEXTURE2D(_Normal1, sampler_Normal0, uvSplat01.zw), _NormalScale1);
        nrm += splatControl.b * UnpackNormalScale(SAMPLE_TEXTURE2D(_Normal2, sampler_Normal0, uvSplat23.xy), _NormalScale2);
        nrm += splatControl.a * UnpackNormalScale(SAMPLE_TEXTURE2D(_Normal3, sampler_Normal0, uvSplat23.zw), _NormalScale3);
#endif

        // avoid risk of NaN when normalizing.
        #if !HALF_IS_FLOAT
            nrm.z += half(0.01);
        #else
            nrm.z += 1e-5f;
        #endif

        mixedNormal = normalize(nrm.xyz);
    #endif
}

void SplatmapMix(float4 uvMainAndLM, float4 uvSplat01, float4 uvSplat23, inout half4 splatControl, out half weight, out half4 mixedDiffuse, out half4 defaultSmoothness, inout half3 mixedNormal,
                 TarsiegeSampleFrame frame, half3 geoNormalWS)
{
    half4 diffAlbedo[4];

#if defined(_TARSIEGE_LAYER_ARRAY)
    int s0 = (int)frame.slices.r, s1 = (int)frame.slices.g, s2 = (int)frame.slices.b, s3 = (int)frame.slices.a;
    diffAlbedo[0] = SampleSliceGrad(_TarsiegeAlbedoArray, sampler_TarsiegeAlbedoArray, frame, s0);
    diffAlbedo[1] = SampleSliceGrad(_TarsiegeAlbedoArray, sampler_TarsiegeAlbedoArray, frame, s1);
    diffAlbedo[2] = SampleSliceGrad(_TarsiegeAlbedoArray, sampler_TarsiegeAlbedoArray, frame, s2);
    diffAlbedo[3] = SampleSliceGrad(_TarsiegeAlbedoArray, sampler_TarsiegeAlbedoArray, frame, s3);
#else
    diffAlbedo[0] = SAMPLE_TEXTURE2D(_Splat0, sampler_Splat0, uvSplat01.xy);
    diffAlbedo[1] = SAMPLE_TEXTURE2D(_Splat1, sampler_Splat0, uvSplat01.zw);
    diffAlbedo[2] = SAMPLE_TEXTURE2D(_Splat2, sampler_Splat0, uvSplat23.xy);
    diffAlbedo[3] = SAMPLE_TEXTURE2D(_Splat3, sampler_Splat0, uvSplat23.zw);
#endif

    // Swap the rock layer for a world-projected sample on steep ground.
    half tarsiegeSteep = TarsiegeSteepMask(geoNormalWS);
    if (tarsiegeSteep > 0.001h)
    {
        half3 blend = TarsiegeTriplanarWeights(geoNormalWS);
#if defined(_TARSIEGE_LAYER_ARRAY)
        int cliffSlice = s2;          // role 2's selected material, so steep faces follow the swap
#else
        int cliffSlice = 0;           // unused on the four-texture path
#endif
        // WARPED but not marched: this sample takes implicit derivatives, so the smooth warp
        // is safe to include (and cliffs need the lattice bent as much as the ground does)
        // while the march's discrete offset is not.
        diffAlbedo[2] = lerp(diffAlbedo[2],
                             TarsiegeTriplanarAlbedo(frame.warpedPositionWS, blend, cliffSlice),
                             tarsiegeSteep);
    }

    half4 diffuseAlpha = half4(diffAlbedo[0].a, diffAlbedo[1].a, diffAlbedo[2].a, diffAlbedo[3].a);
    half4 smoothnessConstants = half4(_Smoothness0, _Smoothness1, _Smoothness2, _Smoothness3);
    half4 smoothnessSources = half4(_SmoothnessSource0, _SmoothnessSource1, _SmoothnessSource2, _SmoothnessSource3);

    // Process each layer's smoothness based on its source mode.
    defaultSmoothness.r = (smoothnessSources.r < 0.5) ? diffuseAlpha.r * smoothnessConstants.r : // kConstantMultipliedByDiffuseAlpha
                          (smoothnessSources.r < 1.5) ? diffuseAlpha.r :                         // kDiffuseAlphaChannel
                          smoothnessConstants.r;                                                 // kConstant
    
    defaultSmoothness.g = (smoothnessSources.g < 0.5) ? diffuseAlpha.g * smoothnessConstants.g :
                          (smoothnessSources.g < 1.5) ? diffuseAlpha.g :
                          smoothnessConstants.g;
    
    defaultSmoothness.b = (smoothnessSources.b < 0.5) ? diffuseAlpha.b * smoothnessConstants.b :
                          (smoothnessSources.b < 1.5) ? diffuseAlpha.b :
                          smoothnessConstants.b;
    
    defaultSmoothness.a = (smoothnessSources.a < 0.5) ? diffuseAlpha.a * smoothnessConstants.a :
                          (smoothnessSources.a < 1.5) ? diffuseAlpha.a :
                          smoothnessConstants.a;

#ifndef _TERRAIN_BLEND_HEIGHT // density blending
    if(_NumLayersCount <= 4)
    {
        // 20.0 is the number of steps in inputAlphaMask (Density mask. We decided 20 empirically)
        half4 opacityAsDensity = saturate((half4(diffAlbedo[0].a, diffAlbedo[1].a, diffAlbedo[2].a, diffAlbedo[3].a) - (1 - splatControl)) * 20.0);
        opacityAsDensity += 0.001h * splatControl;      // if all weights are zero, default to what the blend mask says
        half4 useOpacityAsDensityParam = { _DiffuseRemapScale0.w, _DiffuseRemapScale1.w, _DiffuseRemapScale2.w, _DiffuseRemapScale3.w }; // 1 is off
        splatControl = lerp(opacityAsDensity, splatControl, useOpacityAsDensityParam);
    }
#endif

    // Now that splatControl has changed, we can compute the final weight and normalize
    weight = dot(splatControl, 1.0h);

#ifdef TERRAIN_SPLAT_ADDPASS
    clip(weight <= 0.005h ? -1.0h : 1.0h);
#endif

#ifndef _TERRAIN_BASEMAP_GEN
    // Normalize weights before lighting and restore weights in final modifier functions so that the overal
    // lighting result can be correctly weighted.
    splatControl /= (weight + HALF_MIN);
#endif

    mixedDiffuse = 0.0h;
    mixedDiffuse += diffAlbedo[0] * half4(_DiffuseRemapScale0.rgb * splatControl.rrr, 1.0h);
    mixedDiffuse += diffAlbedo[1] * half4(_DiffuseRemapScale1.rgb * splatControl.ggg, 1.0h);
    mixedDiffuse += diffAlbedo[2] * half4(_DiffuseRemapScale2.rgb * splatControl.bbb, 1.0h);
    mixedDiffuse += diffAlbedo[3] * half4(_DiffuseRemapScale3.rgb * splatControl.aaa, 1.0h);

    NormalMapMix(uvMainAndLM.xy, uvSplat01, uvSplat23, splatControl, mixedNormal, frame, geoNormalWS);
}

#endif

#ifdef _TERRAIN_BLEND_HEIGHT
void HeightBasedSplatModify(inout half4 splatControl, in half4 masks[4])
{
    // heights are in mask blue channel, we multiply by the splat Control weights to get combined height
    half4 splatHeight = half4(masks[0].b, masks[1].b, masks[2].b, masks[3].b) * splatControl.rgba;
    half maxHeight = max(splatHeight.r, max(splatHeight.g, max(splatHeight.b, splatHeight.a)));

    // Ensure that the transition height is not zero.
    half transition = max(_HeightTransition, 1e-5);

    // This sets the highest splat to "transition", and everything else to a lower value relative to that, clamping to zero
    // Then we clamp this to zero and normalize everything
    half4 weightedHeights = splatHeight + transition - maxHeight.xxxx;
    weightedHeights = max(0, weightedHeights);

    // We need to add an epsilon here for active layers (hence the blendMask again)
    // so that at least a layer shows up if everything's too low.
    weightedHeights = (weightedHeights + 1e-6) * splatControl;

    // Normalize (and clamp to epsilon to keep from dividing by zero)
    half sumHeight = max(dot(weightedHeights, half4(1, 1, 1, 1)), 1e-6);
    splatControl = weightedHeights / sumHeight.xxxx;
}
#endif

void SplatmapFinalColor(inout half4 color, half fogCoord)
{
    color.rgb *= color.a;

    #ifndef TERRAIN_GBUFFER // Technically we don't need fogCoord, but it is still passed from the vertex shader.

    #ifdef TERRAIN_SPLAT_ADDPASS
        color.rgb = MixFogColor(color.rgb, half3(0,0,0), fogCoord);
    #else
        color.rgb = MixFog(color.rgb, fogCoord);
    #endif

    #endif
}

void SetupTerrainDebugTextureData(inout InputData inputData, float2 uv)
{
    #if defined(DEBUG_DISPLAY)
        #if defined(TERRAIN_SPLAT_ADDPASS)
            if (_DebugMipInfoMode != DEBUGMIPINFOMODE_NONE)
            {
                discard; // Layer 4 & beyond are done additively, doesn't make sense for the mipmap streaming debug views -> stop.
            }
        #endif

        switch (_DebugMipMapTerrainTextureMode)
        {
            case DEBUGMIPMAPMODETERRAINTEXTURE_CONTROL:
                SETUP_DEBUG_TEXTURE_DATA_FOR_TEX(inputData, TRANSFORM_TEX(uv, _Control), _Control);
                break;
            case DEBUGMIPMAPMODETERRAINTEXTURE_LAYER0:
                SETUP_DEBUG_TEXTURE_DATA_FOR_TEX(inputData, TRANSFORM_TEX(uv, _Splat0), _Splat0);
                break;
            case DEBUGMIPMAPMODETERRAINTEXTURE_LAYER1:
                SETUP_DEBUG_TEXTURE_DATA_FOR_TEX(inputData, TRANSFORM_TEX(uv, _Splat1), _Splat1);
                break;
            case DEBUGMIPMAPMODETERRAINTEXTURE_LAYER2:
                SETUP_DEBUG_TEXTURE_DATA_FOR_TEX(inputData, TRANSFORM_TEX(uv, _Splat2), _Splat2);
                break;
            case DEBUGMIPMAPMODETERRAINTEXTURE_LAYER3:
                SETUP_DEBUG_TEXTURE_DATA_FOR_TEX(inputData, TRANSFORM_TEX(uv, _Splat3), _Splat3);
                break;
            default:
                break;
        }

        // TERRAIN_STREAM_INFO: no streamInfo will have been set (no MeshRenderer); set status to "6" to reflect in the debug status that this is a terrain
        // also, set the per-material status to "4" to indicate warnings
        inputData.streamInfo = TERRAIN_STREAM_INFO;
    #endif
}

///////////////////////////////////////////////////////////////////////////////
//                  Vertex and Fragment functions                            //
///////////////////////////////////////////////////////////////////////////////

// Used in Standard Terrain shader
Varyings SplatmapVert(Attributes v)
{
    Varyings o = (Varyings)0;

    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    TerrainInstancing(v.positionOS, v.normalOS, v.texcoord);

    VertexPositionInputs Attributes = GetVertexPositionInputs(v.positionOS.xyz);

    o.uvMainAndLM.xy = v.texcoord;
    o.uvMainAndLM.zw = v.texcoord * unity_LightmapST.xy + unity_LightmapST.zw;

    #ifndef TERRAIN_SPLAT_BASEPASS
        o.uvSplat01.xy = TRANSFORM_TEX(v.texcoord, _Splat0);
        o.uvSplat01.zw = TRANSFORM_TEX(v.texcoord, _Splat1);
        o.uvSplat23.xy = TRANSFORM_TEX(v.texcoord, _Splat2);
        o.uvSplat23.zw = TRANSFORM_TEX(v.texcoord, _Splat3);
    #endif

#if defined(DYNAMICLIGHTMAP_ON)
    o.dynamicLightmapUV = v.texcoord * unity_DynamicLightmapST.xy + unity_DynamicLightmapST.zw;
#endif

    #if defined(_NORMALMAP) && !defined(ENABLE_TERRAIN_PERPIXEL_NORMAL)
        half3 viewDirWS = GetWorldSpaceNormalizeViewDir(Attributes.positionWS);
        float4 vertexTangent = float4(cross(float3(0, 0, 1), v.normalOS), 1.0);
        VertexNormalInputs normalInput = GetVertexNormalInputs(v.normalOS, vertexTangent);

        o.normal = half4(normalInput.normalWS, viewDirWS.x);
        o.tangent = half4(normalInput.tangentWS, viewDirWS.y);
        o.bitangent = half4(normalInput.bitangentWS, viewDirWS.z);
    #else
        o.normal = TransformObjectToWorldNormal(v.normalOS);
        OUTPUT_SH4(Attributes.positionWS, o.normal.xyz, GetWorldSpaceNormalizeViewDir(Attributes.positionWS), o.vertexSH, o.probeOcclusion);
    #endif

    half fogFactor = 0;
    #if !defined(_FOG_FRAGMENT)
        fogFactor = ComputeFogFactor(Attributes.positionCS.z);
    #endif

    #ifdef _ADDITIONAL_LIGHTS_VERTEX
        o.fogFactorAndVertexLight.x = fogFactor;
        o.fogFactorAndVertexLight.yzw = VertexLighting(Attributes.positionWS, o.normal.xyz);
    #else
        o.fogFactor = fogFactor;
    #endif

    o.positionWS = Attributes.positionWS;
    o.clipPos = Attributes.positionCS;

    #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
        o.shadowCoord = GetShadowCoord(Attributes);
    #endif

    return o;
}

void ComputeMasks(out half4 masks[4], half4 hasMask, Varyings IN, TarsiegeSampleFrame frame)
{
    masks[0] = 0.5h;
    masks[1] = 0.5h;
    masks[2] = 0.5h;
    masks[3] = 0.5h;

#ifdef _MASKMAP
#if defined(_TARSIEGE_LAYER_ARRAY)
    int m0 = (int)frame.slices.r, m1 = (int)frame.slices.g, m2 = (int)frame.slices.b, m3 = (int)frame.slices.a;
    masks[0] = lerp(masks[0], SampleSliceGrad(_TarsiegeMaskArray, sampler_TarsiegeAlbedoArray, frame, m0), hasMask.x);
    masks[1] = lerp(masks[1], SampleSliceGrad(_TarsiegeMaskArray, sampler_TarsiegeAlbedoArray, frame, m1), hasMask.y);
    masks[2] = lerp(masks[2], SampleSliceGrad(_TarsiegeMaskArray, sampler_TarsiegeAlbedoArray, frame, m2), hasMask.z);
    masks[3] = lerp(masks[3], SampleSliceGrad(_TarsiegeMaskArray, sampler_TarsiegeAlbedoArray, frame, m3), hasMask.w);
#else
    masks[0] = lerp(masks[0], SAMPLE_TEXTURE2D(_Mask0, sampler_Mask0, IN.uvSplat01.xy), hasMask.x);
    masks[1] = lerp(masks[1], SAMPLE_TEXTURE2D(_Mask1, sampler_Mask0, IN.uvSplat01.zw), hasMask.y);
    masks[2] = lerp(masks[2], SAMPLE_TEXTURE2D(_Mask2, sampler_Mask0, IN.uvSplat23.xy), hasMask.z);
    masks[3] = lerp(masks[3], SAMPLE_TEXTURE2D(_Mask3, sampler_Mask0, IN.uvSplat23.zw), hasMask.w);
#endif
#endif

    masks[0] *= _MaskMapRemapScale0.rgba;
    masks[0] += _MaskMapRemapOffset0.rgba;
    masks[1] *= _MaskMapRemapScale1.rgba;
    masks[1] += _MaskMapRemapOffset1.rgba;
    masks[2] *= _MaskMapRemapScale2.rgba;
    masks[2] += _MaskMapRemapOffset2.rgba;
    masks[3] *= _MaskMapRemapScale3.rgba;
    masks[3] += _MaskMapRemapOffset3.rgba;
}

// Used in Standard Terrain shader
#ifdef TERRAIN_GBUFFER
GBufferFragOutput SplatmapFragment(Varyings IN)
#else
void SplatmapFragment(
    Varyings IN
    , out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
    )
#endif
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
#ifdef _ALPHATEST_ON
    ClipHoles(IN.uvMainAndLM.xy);
#endif

    half3 normalTS = half3(0.0h, 0.0h, 1.0h);
#ifdef TERRAIN_SPLAT_BASEPASS
    half3 albedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uvMainAndLM.xy).rgb;
    albedo = TarsiegeEcologyAlbedo(IN.uvMainAndLM.xy, albedo);
    half smoothness = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uvMainAndLM.xy).a;
    half metallic = SAMPLE_TEXTURE2D(_MetallicTex, sampler_MetallicTex, IN.uvMainAndLM.xy).r;
    half alpha = 1;
    half occlusion = TarsiegeBakedOcclusion(IN.uvMainAndLM.xy);
#else

    half4 hasMask = half4(_LayerHasMask0, _LayerHasMask1, _LayerHasMask2, _LayerHasMask3);

    // Control map is read BEFORE the masks now: the parallax march needs to know the
    // layer mix to blend their heights, and every subsequent layer read has to happen
    // at the shifted UV. Reordering is safe — splatUV depends only on uvMainAndLM.
    float2 splatUV = (IN.uvMainAndLM.xy * (_Control_TexelSize.zw - 1.0f) + 0.5f) * _Control_TexelSize.xy;
    half4 splatControl = SAMPLE_TEXTURE2D(_Control, sampler_Control, splatUV);

    // ONE frame per pixel, and in particular ONE role-index fetch: ComputeMasks, SplatmapMix
    // and NormalMapMix each used to call TarsiegeRoleSlices themselves, so the same index
    // texel was fetched three times per pixel with the same arguments and the same answer.
    TarsiegeSampleFrame frame;
    frame.basePositionWS = IN.positionWS;
    float2 tileWarp = TarsiegeTileWarp(IN.positionWS.xz);
    frame.warpedPositionWS = IN.positionWS + float3(tileWarp.x, 0.0, tileWarp.y);
    frame.samplePositionWS = frame.warpedPositionWS;
    // Derivatives come from the RAW position: they must be smooth across the quad, and they
    // are what stops a slice swap between neighbouring pixels from dropping the sampler to a
    // far mip. The warp's own contribution to them is <= ~17% and deliberately ignored.
    frame.dWSdx = ddx(IN.positionWS.xz);
    frame.dWSdy = ddy(IN.positionWS.xz);
    frame.slices = 0.0h;
#if defined(_TARSIEGE_LAYER_ARRAY)
    frame.slices = TarsiegeRoleSlices(IN.uvMainAndLM.xy, IN.positionWS);
#endif

#if defined(_TARSIEGE_PARALLAX) && defined(_MASKMAP)
    // Shift the sampling point along the view ray before ANY layer is read, so masks,
    // albedo and normals all agree on where the surface is. The control map itself is
    // deliberately NOT re-sampled: it is 1024 texels across 4096 m — 4 m per texel —
    // while this offset is centimetres, so it would return the same value for the cost
    // of another fetch. The role index is skipped for the same reason.
    {
        int dominant = TarsiegeDominantRole(splatControl);
        int slice = (int)TarsiegeSelect4(frame.slices, dominant);
        half sliceHasMask = TarsiegeSelect4(hasMask, dominant);

#if defined(_TARSIEGE_LAYER_ARRAY)
        // World XZ metres — the space every array sample is derived from. Writing the offset
        // into IN.uvSplat01/23 here, as this used to, reaches NOTHING on this path: those UVs
        // are read only by the four-texture branches, so the march was dead code the compiler
        // deleted, and close-range facets have been quietly absent since the array landed.
        // March in the WARPED space, not the raw one: the height field the march walks has to
        // be the same one the albedo will end up showing, or the relief lands next to the rock
        // instead of on it.
        float2 offset = TarsiegeParallaxOffset(
            frame.warpedPositionWS.xz, frame.dWSdx, frame.dWSdy, splatControl, hasMask,
            slice, sliceHasMask, IN.positionWS, normalize(half3(IN.normal.xyz)));
        frame.samplePositionWS.xz += offset;
#else
        float2 dUVdx = ddx(IN.uvMainAndLM.xy);
        float2 dUVdy = ddy(IN.uvMainAndLM.xy);
        float2 offset = TarsiegeParallaxOffset(
            IN.uvMainAndLM.xy, dUVdx, dUVdy, splatControl, hasMask,
            slice, sliceHasMask, IN.positionWS, normalize(half3(IN.normal.xyz)));
        IN.uvSplat01.xy += offset * _Splat0_ST.xy;
        IN.uvSplat01.zw += offset * _Splat1_ST.xy;
        IN.uvSplat23.xy += offset * _Splat2_ST.xy;
        IN.uvSplat23.zw += offset * _Splat3_ST.xy;
#endif
    }
#endif

    half4 masks[4];
    ComputeMasks(masks, hasMask, IN, frame);

    half alpha = dot(splatControl, 1.0h);
#ifdef _TERRAIN_BLEND_HEIGHT
    // disable Height Based blend when there are more than 4 layers (multi-pass breaks the normalization)
    if (_NumLayersCount <= 4)
        HeightBasedSplatModify(splatControl, masks);
#endif

    half weight;
    half4 mixedDiffuse;
    half4 defaultSmoothness;
    SplatmapMix(IN.uvMainAndLM, IN.uvSplat01, IN.uvSplat23, splatControl, weight, mixedDiffuse, defaultSmoothness, normalTS,
                frame, normalize(half3(IN.normal.xyz)));
    half3 albedo = mixedDiffuse.rgb;
    albedo = TarsiegeEcologyAlbedo(IN.uvMainAndLM.xy, albedo);

    half4 defaultMetallic = half4(_Metallic0, _Metallic1, _Metallic2, _Metallic3);
    half4 defaultOcclusion = half4(_MaskMapRemapScale0.g, _MaskMapRemapScale1.g, _MaskMapRemapScale2.g, _MaskMapRemapScale3.g) +
                            half4(_MaskMapRemapOffset0.g, _MaskMapRemapOffset1.g, _MaskMapRemapOffset2.g, _MaskMapRemapOffset3.g);

    half4 maskSmoothness = half4(masks[0].a, masks[1].a, masks[2].a, masks[3].a);
    defaultSmoothness = lerp(defaultSmoothness, maskSmoothness, hasMask);
    half smoothness = dot(splatControl, defaultSmoothness);

    half4 maskMetallic = half4(masks[0].r, masks[1].r, masks[2].r, masks[3].r);
    defaultMetallic = lerp(defaultMetallic, maskMetallic, hasMask);
    half metallic = dot(splatControl, defaultMetallic);

    half4 maskOcclusion = half4(masks[0].g, masks[1].g, masks[2].g, masks[3].g);
    defaultOcclusion = lerp(defaultOcclusion, maskOcclusion, hasMask);
    half3 aoWetMacro = TarsiegeOcclusionSample(IN.uvMainAndLM.xy);
    half occlusion = dot(splatControl, defaultOcclusion) * aoWetMacro.r;
    albedo = TarsiegeMacroVariation(albedo, aoWetMacro.b);
    TarsiegeApplyWetness(aoWetMacro.g, albedo, smoothness);
#endif

    InputData inputData;
    InitializeInputData(IN, normalTS, inputData);
    SetupTerrainDebugTextureData(inputData, IN.uvMainAndLM.xy);

#if defined(_DBUFFER)
    half3 specular = half3(0.0h, 0.0h, 0.0h);
    ApplyDecal(IN.clipPos,
        albedo,
        specular,
        inputData.normalWS,
        metallic,
        occlusion,
        smoothness);
#endif

    InitializeBakedGIData(IN, inputData);

#ifdef TERRAIN_GBUFFER

    BRDFData brdfData;
    InitializeBRDFData(albedo, metallic, /* specular */ half3(0.0h, 0.0h, 0.0h), smoothness, alpha, brdfData);

    // Baked lighting.
    half4 color;
    Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, inputData.shadowMask);
    MixRealtimeAndBakedGI(mainLight, inputData.normalWS, inputData.bakedGI, inputData.shadowMask);
    color.rgb = GlobalIllumination(brdfData, (BRDFData)0, 0, inputData.bakedGI, occlusion, inputData.positionWS,
                                   inputData.normalWS, inputData.viewDirectionWS, inputData.normalizedScreenSpaceUV);
    color.a = alpha;
    SplatmapFinalColor(color, inputData.fogCoord);

    // Dynamic lighting: emulate SplatmapFinalColor() by scaling gbuffer material properties. This will not give the same results
    // as forward renderer because we apply blending pre-lighting instead of post-lighting.
    // Blending of smoothness and normals is also not correct but close enough?
    brdfData.albedo.rgb *= alpha;
    brdfData.diffuse.rgb *= alpha;
    brdfData.specular.rgb *= alpha;
    brdfData.reflectivity *= alpha;
    inputData.normalWS = inputData.normalWS * alpha;
    smoothness *= alpha;

    return PackGBuffersBRDFData(brdfData, inputData, smoothness, color.rgb, occlusion);
#else

    half4 color = UniversalFragmentPBR(inputData, albedo, metallic, /* specular */ half3(0.0h, 0.0h, 0.0h), smoothness, occlusion, /* emission */ half3(0, 0, 0), alpha);

    SplatmapFinalColor(color, inputData.fogCoord);

    outColor = half4(color.rgb, 1.0h);

#ifdef _WRITE_RENDERING_LAYERS
    outRenderingLayers = EncodeMeshRenderingLayer();
#endif
#endif
}

// Shadow pass

// Shadow Casting Light geometric parameters. These variables are used when applying the shadow Normal Bias and are set by UnityEngine.Rendering.Universal.ShadowUtils.SetupShadowCasterConstantBuffer in com.unity.render-pipelines.universal/Runtime/ShadowUtils.cs
// For Directional lights, _LightDirection is used when applying shadow Normal Bias.
// For Spot lights and Point lights, _LightPosition is used to compute the actual light direction because it is different at each shadow caster geometry vertex.
float3 _LightDirection;
float3 _LightPosition;

struct AttributesLean
{
    float4 position     : POSITION;
    float3 normalOS       : NORMAL;
    float2 texcoord     : TEXCOORD0;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct VaryingsLean
{
    float4 clipPos      : SV_POSITION;
    float2 texcoord     : TEXCOORD0;
    UNITY_VERTEX_OUTPUT_STEREO
};

VaryingsLean ShadowPassVertex(AttributesLean v)
{
    VaryingsLean o = (VaryingsLean)0;
    UNITY_SETUP_INSTANCE_ID(v);
    TerrainInstancing(v.position, v.normalOS, v.texcoord);

    float3 positionWS = TransformObjectToWorld(v.position.xyz);
    float3 normalWS = TransformObjectToWorldNormal(v.normalOS);

#if _CASTING_PUNCTUAL_LIGHT_SHADOW
    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
#else
    float3 lightDirectionWS = _LightDirection;
#endif

    float4 clipPos = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));

#if UNITY_REVERSED_Z
    clipPos.z = min(clipPos.z, UNITY_NEAR_CLIP_VALUE);
#else
    clipPos.z = max(clipPos.z, UNITY_NEAR_CLIP_VALUE);
#endif

    o.clipPos = clipPos;

    o.texcoord = v.texcoord;

    return o;
}

half4 ShadowPassFragment(VaryingsLean IN) : SV_TARGET
{
#ifdef _ALPHATEST_ON
    ClipHoles(IN.texcoord);
#endif
    return 0;
}

// Depth pass

VaryingsLean DepthOnlyVertex(AttributesLean v)
{
    VaryingsLean o = (VaryingsLean)0;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    TerrainInstancing(v.position, v.normalOS);
    o.clipPos = TransformObjectToHClip(v.position.xyz);
    o.texcoord = v.texcoord;
    return o;
}

half4 DepthOnlyFragment(VaryingsLean IN) : SV_TARGET
{
#ifdef _ALPHATEST_ON
    ClipHoles(IN.texcoord);
#endif
#ifdef SCENESELECTIONPASS
    // We use depth prepass for scene selection in the editor, this code allow to output the outline correctly
    return half4(_ObjectId, _PassValue, 1.0, 1.0);
#endif
    return IN.clipPos.z;
}

#endif
