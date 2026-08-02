// Aurora curtains. The forge bakes ribbon meshes whose VERTEX COLORS carry the
// green->teal->purple altitude gradient and the edge/top alpha fades — URP/Unlit
// discards vertex color entirely, which is why the first pass rendered the
// ribbons as hard-edged flat "tape". This shader multiplies vertex color with
// two differently-scrolled samples of the baked curtain noise (vertical
// striations) so the sheet shimmers like falling drapery. All animation state
// (_Fade, _ScrollA, _ScrollB) is MPB-driven by SkyDirector: zero in edit mode so
// deterministic captures stay deterministic, Time.time-driven in play mode.
Shader "Tarsiege/SkyAurora"
{
    Properties
    {
        [NoScaleOffset] _NoiseTex ("Curtain Noise", 2D) = "gray" {}
        _Intensity ("HDR Intensity", Float) = 2.2
        _Fade ("Fade", Range(0,1)) = 1.0
        _ScrollA ("Scroll A (uv offset)", Vector) = (0,0,0,0)
        _ScrollB ("Scroll B (uv offset)", Vector) = (0,0,0,0)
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
                float4 _ScrollA;
                float4 _ScrollB;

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
                // Two noise reads, opposing drift: the beat between them is the shimmer.
                // X is compressed (curtain folds), Y stretched (vertical rays read tall).
                float2 uvA = float2(IN.uv.x * 2.0, IN.uv.y * 0.35) + _ScrollA.xy;
                float2 uvB = float2(IN.uv.x * 3.4, IN.uv.y * 0.22) - _ScrollB.xy;
                half nA = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uvA).r;
                half nB = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uvB).r;
                half curtain = saturate(nA * (0.45 + 0.9 * nB));

                // Lower-edge brightening: real aurora is sharpest along its bottom rim.
                half rim = 1.0 + 1.2 * saturate(1.0 - IN.uv.y * 3.5);

                // Altitude hue ramp lives HERE, not in vertex color: the emerald base ->
                // teal midriff -> violet crown of the oxygen/nitrogen emission stack.
                // (Mesh vertex color bound as white on Metal despite valid data; uv is
                // the reliable channel, and the ramp is authored state anyway.)
                half3 hue = IN.uv.y < 0.45
                    ? lerp(half3(0.20, 1.00, 0.42), half3(0.16, 0.75, 0.85), IN.uv.y / 0.45)
                    : lerp(half3(0.16, 0.75, 0.85), half3(0.52, 0.28, 0.95), (IN.uv.y - 0.45) / 0.55);
                // Curtain body: bright rim, readable to ~90% height, soft ends.
                half aV = smoothstep(0.0, 0.06, IN.uv.y) * (1.0 - smoothstep(0.55, 0.92, IN.uv.y));
                half aH = smoothstep(0.0, 0.12, IN.uv.x) * (1.0 - smoothstep(0.88, 1.0, IN.uv.x));

                half3 col = hue * curtain * rim * _Intensity * _Fade * (aV * aH);
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
