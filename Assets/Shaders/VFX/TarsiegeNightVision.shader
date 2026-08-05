// Image-intensifier tube (night vision goggles) as a fullscreen blit.
//
// Enqueued at BeforeRenderingPostProcessing + 2, i.e. after contact shadows (+0) and height fog
// (+1) and BEFORE tonemapping. That ordering is the whole trick: the amplification happens on the
// linear HDR buffer, so forged Bloom and the lens flares — which run after us — see the amplified
// image. A muzzle flash or a jet plume escapes the soft knee below and blooms violently for free,
// which is exactly what a real tube does, and ACES then rolls the saturated green toward white,
// giving the P43 white-green clip without a second pass.
//
// The soft knee caps ordinary midtones at <= 1.0 so an amplified night frame never trips the
// bloom threshold (1.2) by itself; only true HDR emitters do.
//
// Uniforms are written by TarsiegeNightVisionFeature through material.SetFloat on a
// CoreUtils.CreateEngineMaterial instance, so they deliberately sit outside any CBUFFER.
Shader "Tarsiege/NightVision"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "NightVision"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _NvgIntensity;   // 0 = untouched source, 1 = full tube (eased toggle fade)
            float _NvgGain;        // luminance multiplier; driven from the day/night EV gap
            float _NvgNoise;       // grain amplitude, strongest in the darks
            float _NvgScanline;    // scanline modulation depth
            float _NvgMask;        // circular tube mask strength

            // P43 phosphor: near-black floor, the 545 nm body green, and the white-green the
            // phosphor clips to when the tube saturates.
            static const float3 NvgDark  = float3(0.00, 0.05, 0.01);
            static const float3 NvgGreen = float3(0.05, 0.85, 0.18);
            static const float3 NvgHot   = float3(0.72, 1.00, 0.78);
            static const float  NvgKnee  = 0.55;   // v at which the ramp reaches the body green

            float Hash21 (float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            half4 frag (Varyings IN) : SV_Target
            {
                float2 uv = IN.texcoord;
                half4 src = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                if (_NvgIntensity <= 0.0) return src;

                float lum = max(0.0, dot(src.rgb, float3(0.2126, 0.7152, 0.0722))) * _NvgGain;

                // Soft knee: the body saturates toward 1 (no midtone can trip bloom), while a
                // genuinely hot emitter keeps a bounded HDR overshoot.
                float body = lum / (1.0 + lum);
                float hot = max(lum - 4.0, 0.0);
                float v = body + min(hot * 0.5, 5.0);

                // Grain: hashed on screen pixels (not uv) so it does not scale with render
                // resolution, quantised per frame, and weighted toward the darks where a real
                // intensifier's photon noise lives.
                float2 px = uv * _ScreenParams.xy;
                float frame = floor(_Time.y * 60.0);
                float n = Hash21(px + frame * float2(7.13, 3.71));
                v = max(0.0, v + (n - 0.5) * _NvgNoise * (1.0 - saturate(body)));

                float3 ph = v < NvgKnee
                    ? lerp(NvgDark, NvgGreen, saturate(v / NvgKnee))
                    : lerp(NvgGreen, NvgHot, saturate((v - NvgKnee) / (1.0 - NvgKnee)));
                // Above v = 1 the ramp has nowhere left to go, so magnitude carries the HDR
                // instead of chromaticity — that is what lets bloom and the flares fire.
                ph *= max(1.0, v);

                float scan = 1.0 - _NvgScanline * (0.5 + 0.5 * sin(uv.y * 1000.0));
                ph *= scan;

                // Tube mask, aspect-corrected so it stays circular rather than elliptical.
                float2 c = uv - 0.5;
                c.x *= _ScreenParams.x / max(1.0, _ScreenParams.y);
                float r = length(c);
                ph *= lerp(1.0, smoothstep(1.05, 0.55, r), _NvgMask);

                return half4(lerp(src.rgb, ph, saturate(_NvgIntensity)), src.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
