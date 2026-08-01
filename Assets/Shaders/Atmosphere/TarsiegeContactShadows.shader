// Contact shadows and micro-occlusion.
//
// Two HDRP features URP has no equivalent for, closed with one screen-space pass because they are
// the same measurement at different scales: how much nearby geometry blocks the sun. Measured
// against the HDRP plates, near-field local contrast was 14.35 in HDRP against 10.62 in URP —
// objects read as floating rather than resting on the ground.
//
// The march is in screen space against the depth buffer, stepping toward the sun. A hit inside a
// short world-space radius darkens the pixel. It is an approximation: it darkens the composited
// colour rather than the direct light term alone, because a forward renderer has no separable
// direct buffer to multiply. Kept subtle for that reason.
Shader "Tarsiege/ContactShadows"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "ContactShadows"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float4 _CsSunDir;         // world-space direction TOWARD the sun
            float  _CsIntensity;
            float  _CsDistance;       // world-space march length in metres
            float  _CsThickness;      // depth difference beyond which a hit is ignored
            float  _CsSteps;
            float  _CsFadeDistance;   // camera distance at which the effect fades out entirely

            float SampleEyeDepth (float2 uv)
            {
                return LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
            }

            float InterleavedGradientNoise (float2 pos)
            {
                float3 magic = float3(0.06711056, 0.00583715, 52.9829189);
                return frac(magic.z * frac(dot(pos, magic.xy)));
            }

            half4 frag (Varyings IN) : SV_Target
            {
                float2 uv = IN.texcoord;
                half4 src = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);

                float rawDepth = SampleSceneDepth(uv);
            #if UNITY_REVERSED_Z
                if (rawDepth <= 1e-6) return src;      // sky
            #else
                if (rawDepth >= 1.0 - 1e-6) return src;
            #endif

                float3 posWS = ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP);
                float3 camWS = GetCameraPositionWS();
                float viewDist = length(posWS - camWS);

                // Contact shadows are a near-field cue; past the fade distance they are invisible
                // and would only cost bandwidth.
                float fade = 1.0 - saturate(viewDist / max(1.0, _CsFadeDistance));
                if (fade <= 0.001) return src;

                float3 sunDir = normalize(_CsSunDir.xyz);
                int steps = (int)clamp(_CsSteps, 4.0, 24.0);

                // Dither the start offset so banding becomes noise, which TAA then resolves.
                float jitter = InterleavedGradientNoise(IN.positionCS.xy);
                float stepLen = _CsDistance / steps;

                float occlusion = 0.0;
                [loop] for (int i = 1; i <= steps; i++)
                {
                    float3 samplePos = posWS + sunDir * (stepLen * (i + jitter));

                    float4 clip = mul(UNITY_MATRIX_VP, float4(samplePos, 1.0));
                    if (clip.w <= 0.0) break;
                    float2 sUV = (clip.xy / clip.w) * 0.5 + 0.5;
                #if UNITY_UV_STARTS_AT_TOP
                    sUV.y = 1.0 - sUV.y;
                #endif
                    if (any(sUV < 0.0) || any(sUV > 1.0)) break;

                    float sceneEye = SampleEyeDepth(sUV);
                    float sampleEye = -mul(UNITY_MATRIX_V, float4(samplePos, 1.0)).z;

                    float diff = sampleEye - sceneEye;
                    // Occluded if the ray passed behind geometry, but only within a thickness
                    // window — beyond it the "occluder" is an unrelated surface far in front.
                    if (diff > 0.02 && diff < _CsThickness)
                    {
                        occlusion = 1.0 - (float)i / steps;   // nearer hits shadow harder
                        break;
                    }
                }

                float shadow = 1.0 - occlusion * _CsIntensity * fade;
                return half4(src.rgb * shadow, src.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
