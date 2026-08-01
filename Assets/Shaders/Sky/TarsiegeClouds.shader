// Volumetric cloud layer.
//
// HDRP had a real VolumetricClouds override; URP has nothing, so the sky was an empty gradient.
// This raymarches a horizontal slab of procedural noise on the sky dome: view ray is intersected
// against the slab, density is integrated along it, and a short secondary march toward the sun
// gives self-shadowing and the bright rim on cloud edges.
//
// It is a slab, not a full volume — clouds sit in a band between _CloudBottom and _CloudTop and
// are only shaded where the view ray crosses it. That is the cheap 90% of the look; what it does
// not do is let you fly through them, which Tarsiege never does (ceiling is well below the deck).
Shader "Tarsiege/SkyClouds"
{
    Properties
    {
        _Coverage    ("Coverage", Range(0,1)) = 0.45
        _Density     ("Density", Float) = 1.0
        _CloudBottom ("Slab Bottom", Float) = 900
        _CloudTop    ("Slab Top", Float) = 2200
        _Scale       ("Noise Scale", Float) = 0.00035
        _WindScroll  ("Wind Scroll", Vector) = (1, 0.35, 0, 0)
        _CloudColor  ("Lit Colour", Color) = (1,1,1,1)
        _ShadowColor ("Shadowed Colour", Color) = (0.72,0.76,0.82,1)
        _SunDir      ("Sun Direction", Vector) = (0,1,0,0)
        _SunColor    ("Sun Colour", Color) = (1,0.96,0.9,1)
        _Intensity   ("Intensity", Float) = 1.0
        _Steps       ("View Steps", Float) = 28
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent-5" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "Clouds"
            // URP only draws passes it can classify. Without an explicit LightMode the
            // pass is skipped by the forward renderer entirely — the geometry is present,
            // enabled and on-screen, and simply never rasterises.
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            // Cull Off: the dome surrounds the camera; winding is not worth a
            // silent miss for a single draw call.
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            // No UnityPerMaterial CBUFFER on purpose: an SRP-Batcher-compatible
            // shader ignores MaterialPropertyBlock, and SkyDirector drives these
            // per frame through one. Two draw calls; the batching loss is nil.
                float  _Coverage;
                float  _Density;
                float  _CloudBottom;
                float  _CloudTop;
                float  _Scale;
                float4 _WindScroll;
                float4 _CloudColor;
                float4 _ShadowColor;
                float4 _SunDir;
                float4 _SunColor;
                float  _Intensity;
                float  _Steps;

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dirWS      : TEXCOORD0;
                float3 originWS   : TEXCOORD1;
            };

            Varyings vert (Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = p.positionCS;
                OUT.dirWS = normalize(IN.positionOS.xyz);
                OUT.originWS = GetCameraPositionWS();
                return OUT;
            }

            float hash (float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            // Value noise; smoothstep interpolation keeps the derivative continuous so the
            // fbm below does not show grid creases at low octave counts.
            float valueNoise (float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(hash(i + float3(0,0,0)), hash(i + float3(1,0,0)), f.x),
                                 lerp(hash(i + float3(0,1,0)), hash(i + float3(1,1,0)), f.x), f.y),
                            lerp(lerp(hash(i + float3(0,0,1)), hash(i + float3(1,0,1)), f.x),
                                 lerp(hash(i + float3(0,1,1)), hash(i + float3(1,1,1)), f.x), f.y), f.z);
            }

            // Normalised to 0..1. The raw octave sum peaks at 0.9375 and averages ~0.47, so an
            // un-normalised value never reliably crosses a coverage threshold and the sky comes
            // out empty — which is exactly what happened first time round.
            float fbm (float3 p)
            {
                float v = 0.0, a = 0.5, norm = 0.0;
                [unroll] for (int i = 0; i < 4; i++)
                {
                    v += a * valueNoise(p);
                    norm += a;
                    p *= 2.03;      // non-integral lacunarity: avoids octaves aligning on the grid
                    a *= 0.5;
                }
                return v / norm;
            }

            // Density at a world point. Height falloff tapers the slab at top and bottom so the
            // layer has soft edges rather than reading as a slice through a solid.
            float densityAt (float3 wp)
            {
                float h = saturate((wp.y - _CloudBottom) / max(1.0, _CloudTop - _CloudBottom));
                float taper = smoothstep(0.0, 0.25, h) * smoothstep(1.0, 0.65, h);

                float3 q = wp * _Scale;
                q.xz += _WindScroll.xy * _Time.y * 0.006;
                float n = fbm(q * 3.0);
                // Coverage sets the threshold and rescales what survives it, so the parameter
                // means roughly "fraction of sky covered" rather than an arbitrary bias.
                float threshold = 1.0 - _Coverage;
                float d = saturate((n - threshold) / max(0.05, _Coverage));
                d = d * d * 3.0;     // erosion: sharpens edges, keeps cores dense
                return d * taper * _Density;
            }

            half4 frag (Varyings IN) : SV_Target
            {
                float3 dir = normalize(IN.dirWS);
                // Looking at or below the horizon: no slab crossing, nothing to draw.
                if (dir.y < 0.02) return half4(0,0,0,0);

                float3 ro = IN.originWS;
                float tBottom = (_CloudBottom - ro.y) / dir.y;
                float tTop    = (_CloudTop    - ro.y) / dir.y;
                float tNear = max(min(tBottom, tTop), 0.0);
                float tFar  = max(tBottom, tTop);
                if (tFar <= tNear) return half4(0,0,0,0);

                // Cap the march: near the horizon the slab crossing is enormously long and the
                // extra distance contributes almost nothing but cost.
                tFar = min(tFar, tNear + 4200.0);

                int steps = (int)clamp(_Steps, 8.0, 32.0);
                float dt = (tFar - tNear) / steps;
                float3 sunDir = normalize(_SunDir.xyz);

                float transmittance = 1.0;
                float3 scattered = 0.0;

                [loop] for (int i = 0; i < steps; i++)
                {
                    if (transmittance < 0.02) break;
                    float3 wp = ro + dir * (tNear + (i + 0.5) * dt);
                    float d = densityAt(wp);
                    if (d <= 0.001) continue;

                    // Short march toward the sun for self-shadowing.
                    float shadow = 0.0;
                    [unroll] for (int j = 1; j <= 3; j++)
                        shadow += densityAt(wp + sunDir * (j * 90.0));
                    // Floored: with no multiple-scattering term a fully self-shadowed sample goes
                    // black, and cumulus read as soot rather than cloud.
                    // A bright overcast floor keeps broad cloud bodies pearl-white;
                    // the short march still supplies enough contrast to show their volume.
                    float sunT = max(0.62, exp(-shadow * 0.22));

                    // Forward scattering: bright silver rim when looking toward the sun.
                    float cosA = dot(dir, sunDir);
                    float phase = 0.78 + 0.32 * cosA * cosA;

                    float3 lit = lerp(_ShadowColor.rgb, _CloudColor.rgb, sunT);
                    lit *= _SunColor.rgb * phase;

                    float absorbed = d * dt * 0.0026;
                    float stepT = exp(-absorbed);
                    scattered += lit * transmittance * (1.0 - stepT);
                    transmittance *= stepT;
                }

                float alpha = saturate(1.0 - transmittance);
                // Fade the layer out toward the horizon, where the slab model breaks down and
                // clouds would otherwise form a hard band against the sky.
                alpha *= smoothstep(0.02, 0.10, dir.y);
                return half4(scattered * _Intensity, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
