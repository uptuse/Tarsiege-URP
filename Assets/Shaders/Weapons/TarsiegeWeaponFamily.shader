Shader "Tarsiege/WeaponFamily"
{
    Properties
    {
        [MainTexture] _BaseMap("Surface Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Surface Tint", Color) = (1, 1, 1, 1)
        [NoScaleOffset] _NormalMap("Surface Normal", 2D) = "bump" {}
        [NoScaleOffset] _MaskMap("Mask (Metal/AO/Height/Smooth)", 2D) = "white" {}
        [NoScaleOffset] _EmissionMap("Emission", 2D) = "black" {}
        [HDR] _EmissionColor("Emission Color", Color) = (0, 0, 0, 0)
        _EmissionStrength("Emission Strength", Range(0, 8)) = 0
        _Tiling("Object-space Tiling", Range(0.25, 32)) = 8
        _ProjectionMode("Projection (0 Triplanar, 1 UV)", Range(0, 1)) = 0
        _BlendSharpness("Triplanar Blend", Range(1, 16)) = 6
        _NormalScale("Normal Depth", Range(0, 2)) = 0.55
        _Metallic("Metallic Multiplier", Range(0, 1)) = 1
        _Smoothness("Smoothness Multiplier", Range(0, 1)) = 1
        _OcclusionStrength("Occlusion Strength", Range(0, 1)) = 1
        _BandColor("Mechanical Band Color", Color) = (0.08, 0.10, 0.13, 1)
        _BandScale("Mechanical Band Scale", Range(0.1, 2)) = 0.8
        _BandWidth("Mechanical Band Width", Range(0.02, 0.24)) = 0.11
        _BandStrength("Mechanical Band Strength", Range(0, 1)) = 0.6
        // Surface-history vertex bake (R=self AO, G=heat scorch, B=edge wear,
        // A=emission gain). All default 0 so meshes without vertex colors and
        // every pre-existing material render bit-identical.
        _VertexBakeStrength("Baked Vertex AO", Range(0, 1)) = 0
        _ScorchStrength("Heat Scorch", Range(0, 1)) = 0
        _WearStrength("Edge Wear", Range(0, 1)) = 0
        _GrimeStrength("Grime", Range(0, 1)) = 0
        _EmissionVertexGain("Emission Vertex Gain", Range(0, 1)) = 0

        [HideInInspector] _Cutoff("Cutoff", Range(0, 1)) = 0.5
        [HideInInspector] _Surface("Surface", Float) = 0
        [HideInInspector] _Cull("Cull", Float) = 2
        [HideInInspector] _ZWrite("ZWrite", Float) = 1
        [HideInInspector] _BaseMap_ST("Base Map ST", Vector) = (1, 1, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Lit"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]
            ZWrite [_ZWrite]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex WeaponVertex
            #pragma fragment WeaponFragment

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);       SAMPLER(sampler_BaseMap);
            TEXTURE2D(_NormalMap);     SAMPLER(sampler_NormalMap);
            TEXTURE2D(_MaskMap);       SAMPLER(sampler_MaskMap);
            TEXTURE2D(_EmissionMap);   SAMPLER(sampler_EmissionMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _EmissionColor;
                half _EmissionStrength;
                half _Tiling;
                half _ProjectionMode;
                half _BlendSharpness;
                half _NormalScale;
                half _Metallic;
                half _Smoothness;
                half _OcclusionStrength;
                half4 _BandColor;
                half _BandScale;
                half _BandWidth;
                half _BandStrength;
                half _VertexBakeStrength;
                half _ScorchStrength;
                half _WearStrength;
                half _GrimeStrength;
                half _EmissionVertexGain;
                half _Cutoff;
                half _Surface;
                half _Cull;
                half _ZWrite;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half3 normalOS : NORMAL;
                half4 tangentOS : TANGENT;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 positionOS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
                half3 normalOS : TEXCOORD3;
                half4 tangentWS : TEXCOORD4;
                float2 uv : TEXCOORD5;
                float4 shadowCoord : TEXCOORD6;
                half4 fogAndVertexLight : TEXCOORD7;
                half3 vertexSH : TEXCOORD8;
                half4 bake : TEXCOORD9;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            struct SurfaceSample
            {
                half4 albedo;
                half4 mask;
                half3 normalWS;
                half3 emission;
            };

            Varyings WeaponVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs positionInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normalInputs = GetVertexNormalInputs(input.normalOS, input.tangentOS);
                output.positionCS = positionInputs.positionCS;
                output.positionWS = positionInputs.positionWS;
                output.positionOS = input.positionOS.xyz;
                output.normalWS = normalInputs.normalWS;
                output.normalOS = normalize(input.normalOS);
                half tangentSign = input.tangentOS.w * GetOddNegativeScale();
                output.tangentWS = half4(normalInputs.tangentWS, tangentSign);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.shadowCoord = GetShadowCoord(positionInputs);
                output.fogAndVertexLight.x = ComputeFogFactor(positionInputs.positionCS.z);
                output.fogAndVertexLight.yzw = VertexLighting(positionInputs.positionWS, normalInputs.normalWS);
                output.vertexSH = SampleSHVertex(normalInputs.normalWS);
                output.bake = input.color;
                return output;
            }

            half3 TriplanarWeights(half3 normalOS)
            {
                half3 weights = pow(max(abs(normalOS), 1e-4h), _BlendSharpness);
                return weights / max(weights.x + weights.y + weights.z, 1e-4h);
            }

            half3 DecodeNormal(half4 packed)
            {
                return UnpackNormalScale(packed, _NormalScale);
            }

            SurfaceSample SampleTriplanar(Varyings input)
            {
                SurfaceSample surface;
                half3 weights = TriplanarWeights(input.normalOS);
                float3 p = input.positionOS * _Tiling;
                float2 uvX = p.zy;
                float2 uvY = p.xz;
                float2 uvZ = p.xy;

                half4 baseX = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvX);
                half4 baseY = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvY);
                half4 baseZ = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvZ);
                surface.albedo = baseX * weights.x + baseY * weights.y + baseZ * weights.z;

                half4 maskX = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, uvX);
                half4 maskY = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, uvY);
                half4 maskZ = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, uvZ);
                surface.mask = maskX * weights.x + maskY * weights.y + maskZ * weights.z;

                half3 nx = DecodeNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uvX));
                half3 ny = DecodeNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uvY));
                half3 nz = DecodeNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uvZ));
                half3 signs = sign(input.normalOS);
                half3 objectNx = half3(signs.x * nx.z, nx.y, signs.x * nx.x);
                half3 objectNy = half3(ny.x, signs.y * ny.z, signs.y * ny.y);
                half3 objectNz = half3(nz.x, nz.y, signs.z * nz.z);
                half3 detailNormalOS = normalize(objectNx * weights.x + objectNy * weights.y + objectNz * weights.z);
                surface.normalWS = normalize(TransformObjectToWorldNormal(detailNormalOS));

                half3 emissionX = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, uvX).rgb;
                half3 emissionY = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, uvY).rgb;
                half3 emissionZ = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, uvZ).rgb;
                surface.emission = emissionX * weights.x + emissionY * weights.y + emissionZ * weights.z;
                return surface;
            }

            SurfaceSample SampleUV(Varyings input)
            {
                SurfaceSample surface;
                surface.albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                surface.mask = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, input.uv);
                half3 normalTS = DecodeNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, input.uv));
                half3 bitangentWS = input.tangentWS.w * cross(input.normalWS, input.tangentWS.xyz);
                surface.normalWS = normalize(TransformTangentToWorld(
                    normalTS, half3x3(input.tangentWS.xyz, bitangentWS, input.normalWS)));
                surface.emission = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv).rgb;
                return surface;
            }

            half MechanicalBandMask(float3 positionOS)
            {
                // Source weapons disagree about which local axis points down-barrel.
                // Chebyshev distance follows the dominant object-space axis, producing
                // cross-bands on any elongated mesh without renderer-name or UV data.
                float axialDistance = max(abs(positionOS.x),
                    max(abs(positionOS.y), abs(positionOS.z)));
                float bandCoordinate = axialDistance * _Tiling * _BandScale;
                half distanceToBandCenter = abs(frac(bandCoordinate) - 0.5h);
                half feather = max((half)fwidth(bandCoordinate), 0.015h);
                half band = 1.0h - smoothstep(_BandWidth,
                    _BandWidth + feather, distanceToBandCenter);
                return saturate(band * _BandStrength);
            }

            half4 WeaponFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                SurfaceSample surface;
                if (_ProjectionMode > 0.5h)
                    surface = SampleUV(input);
                else
                    surface = SampleTriplanar(input);
                half band = MechanicalBandMask(input.positionOS);
                half3 surfaceTint = lerp(_BaseColor.rgb, _BandColor.rgb, band);
                half3 albedo = surface.albedo.rgb * surfaceTint;
                half metallic = saturate(surface.mask.r * _Metallic);
                half occlusion = lerp(1.0h, surface.mask.g, _OcclusionStrength);
                half smoothness = saturate(surface.mask.a * _Smoothness) *
                    lerp(1.0h, 0.76h, band);
                half3 emission = surface.emission * _EmissionColor.rgb * _EmissionStrength;

                // Surface history from the baked vertex channels. Scorch runs a
                // bronze-into-charcoal heat ramp and kills gloss; wear exposes
                // bare alloy at machined edges; grime settles on down-facing
                // surfaces; baked self-AO deepens crevice contact within a part.
                half4 bake = input.bake;
                half scorch = bake.g * _ScorchStrength;
                half3 heatTint = lerp(half3(1.0h, 1.0h, 1.0h),
                    half3(1.05h, 0.62h, 0.40h), smoothstep(0.0h, 0.45h, scorch));
                heatTint = lerp(heatTint, half3(0.27h, 0.23h, 0.21h),
                    smoothstep(0.35h, 1.0h, scorch));
                albedo *= heatTint;
                smoothness = lerp(smoothness, 0.16h,
                    smoothstep(0.25h, 1.0h, scorch));
                half wear = bake.b * _WearStrength;
                albedo = lerp(albedo, half3(0.50h, 0.52h, 0.55h), wear);
                metallic = max(metallic, wear * 0.85h);
                smoothness = lerp(smoothness, 0.58h, wear * 0.70h);
                half grime = saturate(-surface.normalWS.y) * _GrimeStrength;
                albedo *= 1.0h - 0.38h * grime;
                smoothness *= 1.0h - 0.35h * grime;
                occlusion *= lerp(1.0h, bake.r, _VertexBakeStrength);
                emission *= lerp(1.0h, bake.a, _EmissionVertexGain);

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.positionCS = input.positionCS;
                inputData.normalWS = NormalizeNormalPerPixel(surface.normalWS);
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                inputData.shadowCoord = input.shadowCoord;
                inputData.fogCoord = input.fogAndVertexLight.x;
                inputData.vertexLighting = input.fogAndVertexLight.yzw;
                inputData.bakedGI = input.vertexSH;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                half4 color = UniversalFragmentPBR(inputData, albedo, metallic,
                    half3(0, 0, 0), smoothness, occlusion, emission, _BaseColor.a);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                color.a = 1;
                return color;
            }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
        UsePass "Universal Render Pipeline/Lit/Meta"
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
