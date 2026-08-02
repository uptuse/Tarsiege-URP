Shader "Tarsiege/ScreenSpaceReflections"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "ScreenSpaceReflections"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _SsrSteps;
            float _SsrIntensity;
            float _SsrMaxDistance;
            float _SsrThickness;

            float EyeDepth(float2 uv)
            {
                return LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
            }

            float EdgeFade(float2 uv)
            {
                float2 edge = min(uv, 1.0 - uv);
                return saturate(min(edge.x, edge.y) * 12.0);
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                half4 src = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                float rawDepth = SampleSceneDepth(uv);
            #if UNITY_REVERSED_Z
                if (rawDepth <= 1e-6) return src;
            #else
                if (rawDepth >= 1.0 - 1e-6) return src;
            #endif

                float3 posWS = ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP);
                float3 normalWS = normalize(SampleSceneNormals(uv));
                float3 toCamera = normalize(GetCameraPositionWS() - posWS);

                // Selection mask: horizontal/near-horizontal hard surfaces at grazing angles.
                // This targets base floors, aprons and landing pads while leaving terrain slopes,
                // grass, characters and vertical walls visually stable.
                float upward = smoothstep(0.72, 0.94, normalWS.y);
                float fresnel = pow(1.0 - saturate(dot(normalWS, toCamera)), 4.0);
                float selection = upward * smoothstep(0.025, 0.32, fresnel);
                if (selection <= 0.001) return src;

                float3 rayDir = normalize(reflect(-toCamera, normalWS));
                if (rayDir.y < -0.15) return src;

                int steps = (int)clamp(_SsrSteps, 8.0, 48.0);
                float stepLength = _SsrMaxDistance / steps;
                float3 hitColor = 0.0;
                float hit = 0.0;
                float hitFade = 0.0;

                [loop] for (int i = 1; i <= steps; i++)
                {
                    float distanceAlongRay = stepLength * i;
                    float3 samplePos = posWS + normalWS * 0.04 +
                                       rayDir * distanceAlongRay;
                    float4 clip = mul(UNITY_MATRIX_VP, float4(samplePos, 1.0));
                    if (clip.w <= 0.0) break;

                    float2 sampleUv = clip.xy / clip.w * 0.5 + 0.5;
                #if UNITY_UV_STARTS_AT_TOP
                    sampleUv.y = 1.0 - sampleUv.y;
                #endif
                    if (any(sampleUv <= 0.0) || any(sampleUv >= 1.0)) break;

                    float rayEye = -mul(UNITY_MATRIX_V, float4(samplePos, 1.0)).z;
                    float sceneEye = EyeDepth(sampleUv);
                    float delta = rayEye - sceneEye;
                    float tolerance = _SsrThickness * (1.0 + distanceAlongRay * 0.015);
                    if (delta > 0.015 && delta < tolerance)
                    {
                        // The ray-march loop can exit at a different iteration per
                        // pixel, so implicit screen-space derivatives are undefined
                        // here. SSR reads the resolved colour buffer at mip zero.
                        hitColor = SAMPLE_TEXTURE2D_X_LOD(
                            _BlitTexture, sampler_LinearClamp, sampleUv, 0).rgb;
                        hitFade = EdgeFade(sampleUv) *
                                  (1.0 - distanceAlongRay / _SsrMaxDistance);
                        hit = 1.0;
                        break;
                    }
                }

                float amount = hit * hitFade * selection * _SsrIntensity;
                return half4(lerp(src.rgb, hitColor, saturate(amount)), src.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
