Shader "Tarsiege/Character/MediumLivery"
{
    Properties
    {
        [MainTexture] _BaseMap("Surface Detail", 2D) = "white" {}
        [NoScaleOffset] _BumpMap("Surface Normal", 2D) = "bump" {}
        _BumpScale("Normal Strength", Range(0, 2)) = 0.55
        [Normal] _DetailNormalMap("Armor Micro Normal", 2D) = "bump" {}
        _DetailNormalMapScale("Micro Normal Strength", Range(0, 2)) = 0.32
        [HideInInspector] _GlossMapScale("Gloss Map Scale", Range(0, 1)) = 1
        _Primary("Primary", Color) = (0.7, 0.74, 0.72, 1)
        _Secondary("Secondary", Color) = (0.04, 0.05, 0.06, 1)
        _Tertiary("Tertiary", Color) = (0.02, 0.08, 0.04, 1)
        _Accent("Accent", Color) = (0.10, 0.35, 0.20, 1)
        _Pattern("Pattern", Float) = 0
        _Marking("Marking", Float) = 0
        _Mirror("Mirror", Float) = 0
        _Metallic("Metallic", Range(0, 1)) = 0.16
        _SecondaryMetallic("Secondary Metallic", Range(0, 1)) = 0.36
        _Smoothness("Smoothness", Range(0, 1)) = 0.34
        _SecondarySmoothness("Secondary Smoothness", Range(0, 1)) = 0.46
        [HideInInspector] _PartMin("Part Min", Vector) = (0, 0, 0, 0)
        [HideInInspector] _PartMax("Part Max", Vector) = (1, 1, 1, 0)
        [HideInInspector] _Role("Role", Float) = 0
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
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex LiveryVertex
            #pragma fragment LiveryFragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma shader_feature_local _DETAIL_MULX2

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_DetailNormalMap); SAMPLER(sampler_DetailNormalMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _DetailNormalMap_ST;
                half4 _Primary;
                half4 _Secondary;
                half4 _Tertiary;
                half4 _Accent;
                half _BumpScale;
                half _DetailNormalMapScale;
                half _GlossMapScale;
                half _Pattern;
                half _Marking;
                half _Mirror;
                half _Metallic;
                half _SecondaryMetallic;
                half _Smoothness;
                half _SecondarySmoothness;
                float4 _PartMin;
                float4 _PartMax;
                half _Role;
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

            Varyings LiveryVertex(Attributes input)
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

            half Box(float2 p, float2 lo, float2 hi)
            {
                float2 edge = max(fwidth(p) * 1.35, 0.002);
                half2 low = smoothstep(lo - edge, lo + edge, p);
                half2 high = 1.0h - smoothstep(hi - edge, hi + edge, p);
                return low.x * low.y * high.x * high.y;
            }

            void PatternMasks(half pattern, float2 p, out half secondary,
                              out half tertiary, out half accent)
            {
                half diagonal = smoothstep(-0.025, 0.025, p.y - (0.78 - p.x * 0.72));
                half reverseDiagonal = smoothstep(-0.025, 0.025, p.y - (0.06 + p.x * 0.72));
                secondary = tertiary = accent = 0;

                if (pattern < 0.5h) { }
                else if (pattern < 1.5h)
                {
                    secondary = Box(p, float2(.30, 0), float2(.70, 1));
                    accent = Box(p, float2(.67, .12), float2(.74, .88));
                }
                else if (pattern < 2.5h)
                {
                    secondary = smoothstep(.58, .62, p.y);
                    accent = Box(p, float2(.08, .55), float2(.92, .62));
                }
                else if (pattern < 3.5h)
                {
                    secondary = diagonal;
                    accent = 1.0h - smoothstep(.025, .07, abs(p.y - (0.78 - p.x * .72)));
                }
                else if (pattern < 4.5h)
                {
                    secondary = reverseDiagonal;
                    accent = 1.0h - smoothstep(.025, .07, abs(p.y - (0.06 + p.x * .72)));
                }
                else if (pattern < 5.5h)
                {
                    secondary = Box(p, float2(.38, 0), float2(.62, 1));
                    tertiary = Box(p, float2(.45, .20), float2(.55, .82));
                    accent = Box(p, float2(.36, .66), float2(.64, .73));
                }
                else if (pattern < 6.5h)
                {
                    secondary = Box(p, float2(.06, 0), float2(.24, 1)) +
                                Box(p, float2(.76, 0), float2(.94, 1));
                    accent = Box(p, float2(.47, .08), float2(.53, .92));
                }
                else if (pattern < 7.5h)
                {
                    secondary = 1.0h - smoothstep(.40, .44, p.y);
                    accent = Box(p, float2(.06, .40), float2(.94, .47));
                }
                else if (pattern < 8.5h)
                {
                    secondary = smoothstep(.52, .56, p.y);
                    tertiary = Box(p, float2(.12, .73), float2(.88, .90));
                    accent = Box(p, float2(.12, .50), float2(.88, .57));
                }
                else if (pattern < 9.5h)
                {
                    secondary = smoothstep(.48, .52, p.x + p.y * .22);
                    tertiary = Box(p, float2(.68, .16), float2(.96, .48));
                    accent = Box(p, float2(.62, .44), float2(.92, .50));
                }
                else if (pattern < 10.5h)
                {
                    half chevron = smoothstep(.03, .07,
                        abs(p.y - (.25 + abs(p.x - .5) * .78)));
                    secondary = 1.0h - chevron;
                    accent = 1.0h - smoothstep(.04, .085,
                        abs(p.y - (.25 + abs(p.x - .5) * .78)));
                }
                else if (pattern < 11.5h)
                {
                    secondary = smoothstep(.47, .53, p.x);
                    accent = Box(p, float2(.47, .08), float2(.54, .92));
                }
                else if (pattern < 12.5h)
                {
                    float stepEdge = .22 + floor(p.y * 4.0) * .11;
                    secondary = smoothstep(stepEdge - .02, stepEdge + .02, p.x);
                    tertiary = Box(p, float2(.62, .16), float2(.91, .40));
                    accent = Box(p, float2(.55, .66), float2(.91, .73));
                }
                else if (pattern < 13.5h)
                {
                    secondary = Box(p, float2(0, .31), float2(1, .70));
                    accent = Box(p, float2(0, .66), float2(1, .73));
                }
                else if (pattern < 14.5h)
                {
                    secondary = Box(p, float2(.12, .12), float2(.88, .88));
                    tertiary = Box(p, float2(.22, .22), float2(.78, .78));
                    accent = Box(p, float2(.12, .72), float2(.42, .88));
                }
                else if (pattern < 15.5h)
                {
                    secondary = step(.5, p.x) * step(.5, p.y) +
                                (1.0h - step(.5, p.x)) * (1.0h - step(.5, p.y));
                    accent = Box(p, float2(.46, 0), float2(.54, 1));
                }
                else if (pattern < 16.5h)
                {
                    secondary = Box(p, float2(0, .16), float2(1, .38)) +
                                Box(p, float2(0, .67), float2(1, .83));
                    tertiary = Box(p, float2(.34, 0), float2(.66, 1));
                    accent = Box(p, float2(.08, .62), float2(.92, .68));
                }
                else if (pattern < 17.5h)
                {
                    secondary = smoothstep(.39, .43, p.x);
                    tertiary = Box(p, float2(.66, .12), float2(.90, .88));
                    accent = Box(p, float2(.37, .16), float2(.44, .84));
                }
                else if (pattern < 18.5h)
                {
                    half diamondDistance = abs(p.x - .5) + abs(p.y - .5);
                    half diamond = 1.0h - smoothstep(.32, .37, diamondDistance);
                    secondary = diamond;
                    tertiary = Box(p, float2(.39, .39), float2(.61, .61));
                    accent = 1.0h - smoothstep(.010, .024,
                        abs(diamondDistance - .345));
                }
                else if (pattern < 19.5h)
                {
                    secondary = 1.0h - Box(p, float2(.18, .12), float2(.82, .88));
                    tertiary = Box(p, float2(.30, .22), float2(.70, .78));
                    accent = Box(p, float2(.18, .78), float2(.82, .86));
                }
                else if (pattern < 20.5h)
                {
                    half spear = smoothstep(.02, .05,
                        p.y - (.10 + (1.0h - abs(p.x - .5) * 2.0h) * .76));
                    secondary = spear;
                    tertiary = Box(p, float2(.42, .14), float2(.58, .66));
                    accent = Box(p, float2(.38, .68), float2(.62, .75));
                }
                else if (pattern < 21.5h)
                {
                    secondary = Box(p, float2(0, 0), float2(.22, 1)) +
                                Box(p, float2(.78, 0), float2(1, 1));
                    tertiary = Box(p, float2(.22, .12), float2(.78, .88));
                    accent = Box(p, float2(.74, .18), float2(.82, .82));
                }
                else if (pattern < 22.5h)
                {
                    secondary = Box(p, float2(.14, .34), float2(.86, .66));
                    tertiary = Box(p, float2(.31, 0), float2(.69, 1));
                    accent = Box(p, float2(.10, .62), float2(.90, .69));
                }
                else if (pattern < 23.5h)
                {
                    half d = abs(p.y - (0.82 - p.x * .72));
                    secondary = 1.0h - smoothstep(.16, .20, d);
                    tertiary = 1.0h - smoothstep(.05, .09, d);
                    accent = 1.0h - smoothstep(.015, .04, d);
                }
                else if (pattern < 24.5h)
                {
                    half v = p.y - (.16 + abs(p.x - .5) * .64);
                    secondary = 1.0h - smoothstep(-.02, .02, v);
                    tertiary = Box(p, float2(.18, .08), float2(.82, .28));
                    accent = 1.0h - smoothstep(.01, .05, abs(v));
                }
                else if (pattern < 25.5h)
                {
                    secondary = smoothstep(.30, .34, p.x + p.y * .18);
                    tertiary = Box(p, float2(.08, .12), float2(.38, .88));
                    accent = Box(p, float2(.34, .58), float2(.42, .90));
                }
                else if (pattern < 26.5h)
                {
                    secondary = Box(p, float2(.17, 0), float2(.35, 1));
                    tertiary = Box(p, float2(.63, .18), float2(.88, .82));
                    accent = Box(p, float2(.35, .64), float2(.68, .72));
                }
                else if (pattern < 27.5h)
                {
                    secondary = smoothstep(-.02, .02, p.y - (.84 - p.x * .42));
                    tertiary = Box(p, float2(.12, .56), float2(.54, .88));
                    accent = Box(p, float2(.50, .53), float2(.90, .60));
                }
                else if (pattern < 28.5h)
                {
                    secondary = 1.0h - smoothstep(-.02, .02, p.y - (.16 + p.x * .42));
                    tertiary = Box(p, float2(.46, .12), float2(.88, .44));
                    accent = Box(p, float2(.10, .41), float2(.50, .48));
                }
                else
                {
                    secondary = Box(p, float2(.16, .18), float2(.84, .78));
                    tertiary = smoothstep(.03, .07,
                        abs(p.x - .5) + p.y * .22 - .28);
                    accent = Box(p, float2(.12, .76), float2(.58, .84));
                }

                secondary = saturate(secondary);
                tertiary = saturate(tertiary);
                accent = saturate(accent);
            }

            half MarkingMask(half marking, float2 p, half role)
            {
                if (marking < .5h || role < .5h) return 0;
                float2 q = p;
                q.x = frac(q.x * .86 + .07);
                half mask = 0;
                if (marking < 1.5h)
                    mask = Box(q, float2(.10, .73), float2(.38, .79)) +
                           Box(q, float2(.10, .83), float2(.55, .89));
                else if (marking < 2.5h)
                    mask = Box(q, float2(.67, .16), float2(.75, .46)) +
                           Box(q, float2(.79, .16), float2(.87, .62));
                else if (marking < 3.5h)
                    mask = Box(q, float2(.12, .13), float2(.21, .50)) +
                           Box(q, float2(.21, .42), float2(.46, .50));
                else if (marking < 4.5h)
                    mask = Box(q, float2(.62, .70), float2(.90, .78)) +
                           Box(q, float2(.70, .58), float2(.90, .66));
                else if (marking < 5.5h)
                    mask = Box(q, float2(.12, .72), float2(.20, .89)) +
                           Box(q, float2(.25, .72), float2(.33, .89)) +
                           Box(q, float2(.38, .72), float2(.46, .89));
                else if (marking < 6.5h)
                    mask = Box(q, float2(.68, .14), float2(.88, .22)) +
                           Box(q, float2(.68, .27), float2(.82, .35)) +
                           Box(q, float2(.68, .40), float2(.76, .48));
                else if (marking < 7.5h)
                    mask = Box(q, float2(.12, .14), float2(.19, .48)) +
                           Box(q, float2(.19, .14), float2(.42, .21)) +
                           Box(q, float2(.35, .21), float2(.42, .48));
                else
                    mask = Box(q, float2(.64, .65), float2(.90, .72)) +
                           Box(q, float2(.64, .78), float2(.82, .85));
                return saturate(mask);
            }

            half4 LiveryFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 span = max(_PartMax.xyz - _PartMin.xyz, 0.001);
                float3 part = saturate((input.positionWS - _PartMin.xyz) / span);
                float2 p = float2(part.x, part.y);
                if (_Mirror > .5h) p.x = 1.0h - p.x;

                half secondaryMask, tertiaryMask, accentMask;
                PatternMasks(_Pattern, p, secondaryMask, tertiaryMask, accentMask);
                accentMask = saturate(accentMask + MarkingMask(_Marking, p, _Role));

                half4 detailSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half detail = lerp(.76h, 1.12h,
                    dot(detailSample.rgb, half3(.2126h, .7152h, .0722h)));
                half3 albedo = _Primary.rgb;
                albedo = lerp(albedo, _Secondary.rgb, secondaryMask);
                albedo = lerp(albedo, _Tertiary.rgb, tertiaryMask);
                albedo = lerp(albedo, _Accent.rgb, accentMask);
                albedo *= detail;

                half3 normalTS = UnpackNormalScale(
                    SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
#if defined(_DETAIL_MULX2)
                half3 detailNormalTS = UnpackNormalScale(
                    SAMPLE_TEXTURE2D(_DetailNormalMap, sampler_DetailNormalMap,
                        TRANSFORM_TEX(input.uv, _DetailNormalMap)),
                    _DetailNormalMapScale);
                normalTS = normalize(half3(normalTS.xy + detailNormalTS.xy,
                    normalTS.z * detailNormalTS.z));
#endif
                half3 bitangentWS = input.tangentWS.w *
                    cross(input.normalWS, input.tangentWS.xyz);
                half3 normalWS = normalize(TransformTangentToWorld(normalTS,
                    half3x3(input.tangentWS.xyz, bitangentWS, input.normalWS)));

                half alternate = saturate(secondaryMask + tertiaryMask * .7h);
                half metallic = lerp(_Metallic, _SecondaryMetallic, alternate);
                half smoothness = lerp(_Smoothness, _SecondarySmoothness, alternate);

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
                    half3(0, 0, 0), smoothness, 1, half3(0, 0, 0), 1);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                color.a = 1;
                return color;
            }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
