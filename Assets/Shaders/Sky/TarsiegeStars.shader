// Star dome. HDRP got stars free via PhysicallyBasedSky.spaceEmissionTexture, which URP has no
// equivalent for — SkyForge still bakes the cubemap (~6000 splatted stars on a real magnitude
// distribution + a milky-way band with its dust lane) but
// nothing consumed it, so night skies were empty. This samples that same cubemap on an inverted
// sphere parented to the SkyRig, so no new art is needed.
Shader "Tarsiege/SkyStars"
{
    Properties
    {
        [NoScaleOffset] _StarCube ("Star Cubemap", Cube) = "black" {}
        _Intensity ("Intensity", Float) = 1.0
        _Tint ("Tint", Color) = (1,1,1,1)
        _Twinkle ("Twinkle", Range(0,1)) = 0.25
    }

    SubShader
    {
        // 2990: after all opaque geometry (so terrain still occludes the sky through the depth
        // test) but before the cloud dome at 2995 and the moons above that.
        Tags { "RenderType"="Transparent" "Queue"="Transparent-10" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "Stars"
            // URP only draws passes it can classify. Without an explicit LightMode the
            // pass is skipped by the forward renderer entirely — the geometry is present,
            // enabled and on-screen, and simply never rasterises.
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend One One            // additive: stars only ever add light
            ZWrite Off
            ZTest LEqual
            // Cull Off: the dome surrounds the camera, and getting winding and cull
            // mode to agree cost two silent misses. Two draws either way.
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURECUBE(_StarCube);
            SAMPLER(sampler_StarCube);

            // No UnityPerMaterial CBUFFER on purpose: an SRP-Batcher-compatible
            // shader ignores MaterialPropertyBlock, and SkyDirector drives these
            // per frame through one. Two draw calls; the batching loss is nil.
                float  _Intensity;
                float4 _Tint;
                float  _Twinkle;

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dirWS      : TEXCOORD0;
            };

            Varyings vert (Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = p.positionCS;
                // Direction from the dome centre, which is the camera: the rig is anchored to it.
                OUT.dirWS = normalize(IN.positionOS.xyz);
                return OUT;
            }

            // Cheap hash for per-star scintillation. Quantised to a coarse grid so neighbouring
            // pixels of the same star twinkle together rather than turning into noise.
            float hash13 (float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            half4 frag (Varyings IN) : SV_Target
            {
                float3 dir = normalize(IN.dirWS);
                half3 stars = SAMPLE_TEXTURECUBE_LOD(_StarCube, sampler_StarCube, dir, 0).rgb;

                // Atmospheric scintillation: stronger near the horizon, where a real line of
                // sight passes through far more air.
                float horizon = saturate(1.0 - abs(dir.y));
                float hs = hash13(floor(dir * 220.0));
                // PER-STAR rate. One global rate made the entire dome breathe in lockstep,
                // which is the tell that the twinkle is a shader and not the atmosphere.
                float tw = _Time.y * (1.1 + 1.8 * hs) + hs * 6.2831;
                // Two-sine beat at an incommensurate harmonic: a single sine is visibly
                // periodic on any star held in view for more than a second or two.
                float beat = 0.6 * sin(tw) + 0.4 * sin(tw * 2.63);
                float amp = _Twinkle * (0.35 + 0.65 * horizon);
                float flicker = 1.0 + beat * amp;
                // Chromatic scintillation. Real low-altitude twinkling is colour-split —
                // the atmosphere disperses the star and the red and blue images arrive
                // out of phase — so the flicker separates into red/blue near the horizon
                // and stays achromatic overhead.
                float chroma = 0.35 * amp * horizon;
                half3 disperse = half3(1.0 + chroma * sin(tw + 1.7), 1.0,
                                       1.0 + chroma * sin(tw + 4.2));

                return half4(stars * _Tint.rgb * _Intensity * flicker * disperse, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
