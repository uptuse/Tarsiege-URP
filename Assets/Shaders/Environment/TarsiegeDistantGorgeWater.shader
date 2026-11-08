Shader "Tarsiege/DistantGorgeWater"
{
    Properties
    {
        _DeepColor("Deep Water", Color) = (0.018, 0.105, 0.145, 1)
        _ShallowColor("Shallow Water", Color) = (0.055, 0.285, 0.31, 1)
        _ReflectionColor("Sky Reflection", Color) = (0.36, 0.60, 0.69, 1)
        _FoamColor("Shore Foam", Color) = (0.44, 0.64, 0.63, 1)
        _RippleScale("Wave Scale", Range(0.006, 0.06)) = 0.030
        _RippleSpeed("Wave Speed", Range(0, 2)) = 0.10
        _RippleStrength("Wave Normal Strength", Range(0, 1)) = 0.38
        _FresnelStrength("Fresnel Strength", Range(0, 1)) = 0.78
        _SunGlint("Sun Glint", Range(0, 2)) = 0.48
        _Roughness("Surface Roughness", Range(0.08, 0.65)) = 0.31
        _ColorVariation("Water Color Variation", Range(0, 0.25)) = 0.07
        [NoScaleOffset] _NormalMap("Water Normal Detail", 2D) = "gray" {}
        _NormalTiling("Normal Tiling", Range(0.001, 0.04)) = 0.0105
        _NormalStrength("Normal Strength", Range(0, 1)) = 0.46
        _NormalSpeed("Normal Speed", Range(0, 0.25)) = 0.055
    }

    SubShader
    {
        Tags
        {
            "RenderType"="Opaque"
            "Queue"="Geometry+12"
            "RenderPipeline"="UniversalPipeline"
            "IgnoreProjector"="True"
        }

        Pass
        {
            Name "DistantGorgeWater"
            Tags { "LightMode"="UniversalForward" }

            ZWrite On
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_NormalMap);
            SAMPLER(sampler_NormalMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _DeepColor;
                float4 _ShallowColor;
                float4 _ReflectionColor;
                float4 _FoamColor;
                float _RippleScale;
                float _RippleSpeed;
                float _RippleStrength;
                float _FresnelStrength;
                float _SunGlint;
                float _Roughness;
                float _ColorVariation;
                float _NormalTiling;
                float _NormalStrength;
                float _NormalSpeed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                // Two broad, non-harmonic waves break up the color and macro reflection.
                // Fine capillary detail comes from two mipmapped samples of a compact,
                // pre-baked slope texture, avoiding expensive per-pixel noise octaves.
                float2 p = input.positionWS.xz * _RippleScale;
                float time = _Time.y * _RippleSpeed;
                half sA, cA, sB, cB;
                sincos(dot(p,        float2( 0.927h,  0.375h)) + time * 0.47h, sA, cA);
                sincos(dot(p * 1.73, float2(-0.438h,  0.899h)) + sA * 0.34h - time, sB, cB);

                float normalTime = _Time.y * _NormalSpeed;
                float2 normalUvA = input.positionWS.xz * _NormalTiling +
                                   float2(0.71h, 0.29h) * normalTime;
                float2 normalUvB = input.positionWS.xz * (_NormalTiling * 0.57h) +
                                   float2(-0.23h, 0.64h) * normalTime;
                half2 slopeA = SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, normalUvA).rg * 2.0h - 1.0h;
                half2 slopeB = SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, normalUvB).rg * 2.0h - 1.0h;

                // Mipmapping handles most aerial filtering; this derivative fade removes the
                // last sub-pixel sparkle while retaining broad reflection movement.
                half detailFade = saturate(1.0h - length(fwidth(input.positionWS.xz)) *
                                                    _NormalTiling * 1.35h);
                float2 slope = (slopeA + slopeB * 0.62h) * (_NormalStrength * detailFade);
                slope += cA * float2( 0.927h, 0.375h) * (_RippleStrength * 0.070h);
                slope += cB * float2(-0.438h, 0.899h) * (_RippleStrength * 0.045h);
                half3 rippleNormal = normalize(half3(-slope.x, 1.0h, -slope.y));
                half3 geometricNormal = normalize(input.normalWS);
                half3 normalWS = normalize(lerp(geometricNormal, rippleNormal, detailFade));

                half3 viewDir = SafeNormalize(GetCameraPositionWS() - input.positionWS);
                // Real large bodies of water reflect as a coherent sheet. The detailed
                // normal drives the sun glitter, while a calmer normal drives Fresnel so
                // grazing views do not turn each wave into a bright/dark ribbon.
                half3 reflectionNormal = normalize(lerp(geometricNormal, normalWS,
                                                        0.32h * detailFade));
                half noV = saturate(dot(reflectionNormal, viewDir));
                half grazing = 1.0h - noV;
                half grazing2 = grazing * grazing;
                half fresnel = 0.02h + 0.98h * grazing2 * grazing2 * grazing;

                // Only the map-facing boundary is treated as shoreline. Lighting the remote
                // edge created a cyan contour that could read as water painted onto land.
                half shore = 1.0h - smoothstep(0.015h, 0.24h, input.uv.x);
                half broadVariation = saturate(0.5h + sA * 0.30h + sB * 0.16h);

                half3 water = lerp(_DeepColor.rgb, _ShallowColor.rgb,
                                   saturate(0.10h + shore * 0.58h +
                                            broadVariation * _ColorVariation));
                half3 reflectionDir = reflect(-viewDir, reflectionNormal);
                half skyHeight = smoothstep(-0.12h, 0.72h, reflectionDir.y);
                // Reuse URP's existing sky/reflection-probe cubemap. This is one filtered
                // cubemap fetch—not a reflection camera, screen-space pass, or render texture.
                half3 environment = GlossyEnvironmentReflection(reflectionDir, input.positionWS,
                                                                 _Roughness, 1.0h);
                half3 analyticFallback = _ReflectionColor.rgb * lerp(0.62h, 1.12h, skyHeight);
                half3 reflectedSky = lerp(analyticFallback, environment, 0.78h);
                reflectedSky = lerp(reflectedSky, reflectedSky * _ReflectionColor.rgb, 0.24h);
                reflectedSky += (broadVariation - 0.5h) * 0.018h;
                water = lerp(water, reflectedSky,
                             saturate(0.07h + fresnel * _FresnelStrength));

                Light sun = GetMainLight();
                half3 halfDir = SafeNormalize(sun.direction + viewDir);
                half noH = saturate(dot(normalWS, halfDir));
                half highlightPower = lerp(180.0h, 42.0h, _Roughness);
                half specular = pow(noH, highlightPower);
                half crestBreakup = smoothstep(0.36h, 0.88h,
                    saturate(0.5h + sA * 0.29h + sB * 0.19h + slopeA.x * 0.07h));
                water += sun.color * specular * _SunGlint *
                         lerp(0.22h, 1.0h, crestBreakup) * sun.distanceAttenuation;

                // Thin, broken shore wash. Reuses wave phases instead of sampling a foam map.
                half foamNoise = saturate(0.52h + sB * 0.23h + slopeB.y * 0.16h);
                half foam = smoothstep(0.86h, 0.995h, shore) *
                            (0.006h + foamNoise * 0.032h);
                water = lerp(water, _FoamColor.rgb, foam);

                // This is intentionally opaque and depth-writing. The project's atmospheric
                // fullscreen pass can then haze it with the same distance language as the
                // mountain collar, while the color work still reads as glossy water overhead.
                return half4(water, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
