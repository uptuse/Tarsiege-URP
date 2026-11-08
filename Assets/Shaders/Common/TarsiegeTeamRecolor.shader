Shader "Tarsiege/TeamRecolor"
{
    Properties
    {
        [MainTexture] _BaseMap("Authored Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Authored Tint", Color) = (1, 1, 1, 1)
        [NoScaleOffset] _BumpMap("Authored Normal", 2D) = "bump" {}
        [NoScaleOffset] _MetallicGlossMap("Metallic / Smoothness", 2D) = "white" {}
        [NoScaleOffset] _RoughnessMap("Roughness", 2D) = "white" {}
        [NoScaleOffset] _OcclusionMap("Occlusion", 2D) = "white" {}
        [NoScaleOffset] _EmissionMap("Emission", 2D) = "black" {}
        [HDR] _EmissionColor("Emission Color", Color) = (0, 0, 0, 0)

        _BumpScale("Normal Strength", Range(0, 2)) = 1
        _Metallic("Metallic", Range(0, 1)) = 1
        _Smoothness("Smoothness", Range(0, 1)) = 1
        _OcclusionStrength("Occlusion", Range(0, 1)) = 1
        _UseSeparateRoughness("Use Separate Roughness", Range(0, 1)) = 0

        _TeamPrimary("Team Primary", Color) = (0.027, 0.239, 0.165, 1)
        _TeamSecondary("Team Secondary", Color) = (0.91, 0.94, 0.91, 1)
        [HDR] _TeamAccent("Team Accent", Color) = (0.145, 0.851, 0.51, 1)

        _KeyA("Replace Key A", Color) = (0.5, 0.5, 0.5, 1)
        _KeyATolerance("Key A Chroma Tolerance", Range(0.005, 0.35)) = 0.10
        _KeyALumaTolerance("Key A Luminance Tolerance", Range(0.02, 1)) = 0.55
        _KeyAStrength("Key A Strength", Range(0, 1)) = 1
        _KeyATarget("Key A Target (0 Primary, 1 Secondary, 2 Accent)", Range(0, 2)) = 0

        _KeyB("Replace Key B", Color) = (1, 1, 1, 1)
        _KeyBTolerance("Key B Chroma Tolerance", Range(0.005, 0.35)) = 0.07
        _KeyBLumaTolerance("Key B Luminance Tolerance", Range(0.02, 1)) = 0.25
        _KeyBStrength("Key B Strength", Range(0, 1)) = 0
        _KeyBTarget("Key B Target (0 Primary, 1 Secondary, 2 Accent)", Range(0, 2)) = 1
        _LuminancePreservation("Preserve Authored Value", Range(0, 1)) = 0.82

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
            #pragma vertex TeamVertex
            #pragma fragment TeamFragment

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

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MetallicGlossMap); SAMPLER(sampler_MetallicGlossMap);
            TEXTURE2D(_RoughnessMap); SAMPLER(sampler_RoughnessMap);
            TEXTURE2D(_OcclusionMap); SAMPLER(sampler_OcclusionMap);
            TEXTURE2D(_EmissionMap); SAMPLER(sampler_EmissionMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _EmissionColor;
                half _BumpScale;
                half _Metallic;
                half _Smoothness;
                half _OcclusionStrength;
                half _UseSeparateRoughness;
                half4 _TeamPrimary;
                half4 _TeamSecondary;
                half4 _TeamAccent;
                half4 _KeyA;
                half _KeyATolerance;
                half _KeyALumaTolerance;
                half _KeyAStrength;
                half _KeyATarget;
                half4 _KeyB;
                half _KeyBTolerance;
                half _KeyBLumaTolerance;
                half _KeyBStrength;
                half _KeyBTarget;
                half _LuminancePreservation;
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
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 tangentWS : TEXCOORD2;
                float2 uv : TEXCOORD3;
                float4 shadowCoord : TEXCOORD4;
                half4 fogAndVertexLight : TEXCOORD5;
                half3 vertexSH : TEXCOORD6;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings TeamVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normals = GetVertexNormalInputs(input.normalOS, input.tangentOS);
                output.positionCS = positions.positionCS;
                output.positionWS = positions.positionWS;
                output.normalWS = normals.normalWS;
                output.tangentWS = half4(normals.tangentWS,
                    input.tangentOS.w * GetOddNegativeScale());
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.shadowCoord = GetShadowCoord(positions);
                output.fogAndVertexLight.x = ComputeFogFactor(positions.positionCS.z);
                output.fogAndVertexLight.yzw = VertexLighting(positions.positionWS, normals.normalWS);
                output.vertexSH = SampleSHVertex(normals.normalWS);
                return output;
            }

            half Luma(half3 color)
            {
                return dot(color, half3(0.2126h, 0.7152h, 0.0722h));
            }

            half3 Chroma(half3 color)
            {
                return color / max(color.r + color.g + color.b, 0.001h);
            }

            half KeyMask(half3 source, half3 key, half chromaTolerance,
                         half lumaTolerance, half strength)
            {
                half chromaDistance = distance(Chroma(source), Chroma(key));
                half chroma = 1.0h - smoothstep(chromaTolerance,
                    chromaTolerance * 1.75h, chromaDistance);
                half lumaDistance = abs(Luma(source) - Luma(key));
                half value = 1.0h - smoothstep(lumaTolerance,
                    lumaTolerance * 1.45h, lumaDistance);
                return saturate(chroma * value * strength);
            }

            half3 TeamTarget(half role)
            {
                if (role < 0.5h) return _TeamPrimary.rgb;
                if (role < 1.5h) return _TeamSecondary.rgb;
                return _TeamAccent.rgb;
            }

            half3 RecolorPreservingValue(half3 source, half3 target)
            {
                half sourceLuma = max(Luma(source), 0.002h);
                half targetLuma = max(Luma(target), 0.002h);
                half3 valueMatched = saturate(target * (sourceLuma / targetLuma));
                return lerp(target, valueMatched, _LuminancePreservation);
            }

            half4 TeamFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 authored = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 source = authored.rgb * _BaseColor.rgb;
                half maskA = KeyMask(authored.rgb, _KeyA.rgb, _KeyATolerance,
                    _KeyALumaTolerance, _KeyAStrength);
                half maskB = KeyMask(authored.rgb, _KeyB.rgb, _KeyBTolerance,
                    _KeyBLumaTolerance, _KeyBStrength) * (1.0h - maskA);
                half3 albedo = lerp(source,
                    RecolorPreservingValue(source, TeamTarget(_KeyATarget)), maskA);
                albedo = lerp(albedo,
                    RecolorPreservingValue(source, TeamTarget(_KeyBTarget)), maskB);

                half3 normalTS = UnpackNormalScale(
                    SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
                half3 bitangentWS = input.tangentWS.w *
                    cross(input.normalWS, input.tangentWS.xyz);
                half3 normalWS = normalize(TransformTangentToWorld(normalTS,
                    half3x3(input.tangentWS.xyz, bitangentWS, input.normalWS)));

                half4 metalSample = SAMPLE_TEXTURE2D(
                    _MetallicGlossMap, sampler_MetallicGlossMap, input.uv);
                half roughness = SAMPLE_TEXTURE2D(
                    _RoughnessMap, sampler_RoughnessMap, input.uv).r;
                half metallic = saturate(metalSample.r * _Metallic);
                half packedSmoothness = metalSample.a * _Smoothness;
                half separateSmoothness = (1.0h - roughness) * _Smoothness;
                half smoothness = lerp(packedSmoothness, separateSmoothness,
                    _UseSeparateRoughness);
                half ao = SAMPLE_TEXTURE2D(
                    _OcclusionMap, sampler_OcclusionMap, input.uv).g;
                half occlusion = lerp(1.0h, ao, _OcclusionStrength);
                half3 emission = SAMPLE_TEXTURE2D(
                    _EmissionMap, sampler_EmissionMap, input.uv).rgb * _EmissionColor.rgb;

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.positionCS = input.positionCS;
                inputData.normalWS = NormalizeNormalPerPixel(normalWS);
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                inputData.shadowCoord = input.shadowCoord;
                inputData.fogCoord = input.fogAndVertexLight.x;
                inputData.vertexLighting = input.fogAndVertexLight.yzw;
                inputData.bakedGI = input.vertexSH;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                half4 color = UniversalFragmentPBR(inputData, albedo, metallic,
                    half3(0, 0, 0), smoothness, occlusion, emission, authored.a);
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
