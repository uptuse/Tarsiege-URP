// Aurora curtains. Everything the curtain looks like is computed HERE, from uv and
// the four-channel noise the forge bakes (R fine rays / G ray bundles / B folds /
// A lower-border height): Metal binds the ribbon mesh's vertex colors as white
// regardless of what the mesh carries, so no term may depend on them.
//
// The shape comes from HEIGHT ABOVE THE CURTAIN'S OWN LOWER BORDER, not from raw
// uv.y. That one change is what turns a flat glowing sheet into an aurora: real
// curtains have a sharp, ragged bottom edge at the altitude where the electron beam
// stops, a hot rim just above it, and an exponential decay upward — all of which
// have to key off a border that varies along the ribbon.
//
// All animation state (_Fade, _AuroraTime, _Phase, _Activity) is MPB-driven by
// SkyDirector: zero in edit mode so deterministic captures stay deterministic,
// Time.time-driven in play mode. The look must therefore be HERO at _AuroraTime 0 —
// every time term below is an offset onto a spatial field, never a gate, so t = 0
// shows folded curtains with filaments rather than a degenerate frame.
Shader "Tarsiege/SkyAurora"
{
    Properties
    {
        [NoScaleOffset] _NoiseTex ("Curtain Noise (RGBA)", 2D) = "gray" {}
        _Intensity ("HDR Intensity", Float) = 0.55
        _Fade ("Fade", Range(0,1)) = 1.0
        _AuroraTime ("Aurora Clock", Float) = 0
        _Phase ("Per-ribbon Phase", Float) = 0
        _Activity ("Shimmer Activity", Range(0,1)) = 0
    }

    SubShader
    {
        // Between the star dome (2990) and the moons: stars behind the curtains.
        Tags { "RenderType"="Transparent" "Queue"="Transparent-8" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "Aurora"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend One One            // additive: curtains only ever add light
            ZWrite Off
            ZTest LEqual
            Cull Off                 // sheets are viewed from both sides

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_NoiseTex);
            SAMPLER(sampler_NoiseTex);

            // No UnityPerMaterial CBUFFER on purpose: SkyDirector drives these per
            // frame through a MaterialPropertyBlock (see Tarsiege/SkyStars).
                float  _Intensity;
                float  _Fade;
                float  _AuroraTime;
                float  _Phase;
                float  _Activity;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
            };

            Varyings vert (Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = GetVertexPositionInputs(IN.positionOS.xyz).positionCS;
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag (Varyings IN) : SV_Target
            {
                float t = _AuroraTime;
                float ph = _Phase;

                // --- lower border. Horizontal drift ONLY: a border that also moves
                // vertically reads as the whole curtain sliding down the sky.
                float2 uvE = float2(IN.uv.x * 1.7 + ph * 0.31 + t * 0.004, 0.12 + ph * 0.07);
                half edge = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uvE).a;
                float baseY = 0.04 + 0.10 * edge;
                float h = IN.uv.y - baseY;

                // --- folds. The warp amplitude GROWS WITH HEIGHT so the base stays
                // anchored on its border and only the top sways: a curtain hinges at
                // the bottom, and warping it uniformly just shears the whole sheet.
                float2 uvF = float2(IN.uv.x * 1.1 + ph * 0.19 - t * 0.006,
                                    IN.uv.y * 0.30 + t * 0.003);
                half fold = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uvF).b;
                float u = IN.uv.x + (fold - 0.5) * 0.28 * (0.30 + 0.70 * saturate(IN.uv.y));

                // --- rays. Two X-compressed reads with opposing slow drift: the fine
                // filaments (R) gated by the coarse bundles (G), then pow-sharpened so
                // the field resolves into thin bright rays with dark gaps between them
                // rather than a continuous wash. This is the anisotropy the whole
                // four-channel bake exists for.
                float2 uvA = float2(u * 1.5 + ph * 0.53 + t * 0.010, h * 0.35 - t * 0.004);
                float2 uvB = float2(u * 1.5 - ph * 0.37 - t * 0.007, h * 0.18 + t * 0.002);
                half nA = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uvA).r;
                half nB = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uvB).g;
                half rays = pow(saturate(nA * (0.35 + 1.30 * nB)), 2.5);

                // --- shimmer, gated by the activity envelope. Aurora is majestic most
                // of the time and breaks into fast flicker during a substorm; running
                // this ungated would make every night look like the same nervous loop.
                float2 uvS = float2(u * 2.2 + ph + t * 0.090, h * 0.50 - t * 0.060);
                half shim = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uvS).g;
                rays *= 1.0 + _Activity * (shim - 0.35) * 1.6;

                // --- vertical profile. Sharp defined bottom (the beam stop), exponential
                // decay upward, plus a hot rim in the first ~5% above the border.
                half body = smoothstep(0.0, 0.015, h) * exp(-h * 2.2);
                half rim  = smoothstep(0.0, 0.010, h) * exp(-h * 18.0);

                // --- emission ramp, keyed on h. Physics, not taste: N2+ pink at the very
                // bottom where the beam reaches lowest and ionises nitrogen, the 557.7 nm
                // atomic-oxygen green that is 95% of what anyone has ever seen, then the
                // 630 nm forbidden-oxygen red/purple that only survives in the thin tops.
                half3 ramp = h < 0.06
                    ? lerp(half3(1.00, 0.30, 0.55), half3(0.10, 1.00, 0.30), saturate(h / 0.06))
                    : lerp(half3(0.10, 1.00, 0.30), half3(0.45, 0.15, 0.85),
                           saturate((h - 0.06) / 0.55));

                // Ends taper, and the very top fades out so the curtain does not end on a
                // hard mesh edge against the star field.
                half aH = smoothstep(0.0, 0.12, IN.uv.x) * (1.0 - smoothstep(0.88, 1.0, IN.uv.x));
                half top = 1.0 - smoothstep(0.72, 1.0, IN.uv.y);

                half3 col = ramp * (body * rays + rim * 0.9) * aH * top * _Intensity * _Fade;
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
