// Billboard sprite clouds. Replaces the raymarched cloud dome: a couple dozen
// authored puff billboards cost near-zero fill rate next to a 28-step raymarch,
// and the shapes are art-directed rather than noise. Each quad's four verts sit
// at the cloud CENTER; texcoord1 carries the corner offset in meters, expanded
// here along the view axes so the sprite always faces the camera.
// SkyDirector drives the same MPB properties the old dome used: _SunColor
// (time-of-day tint), _Intensity (day/night level), _Coverage (storm blend —
// sprites fatten and darken toward storms).
Shader "Tarsiege/SkyCloudSprites"
{
    Properties
    {
        [NoScaleOffset] _CloudAtlas ("Cloud Atlas", 2D) = "white" {}
        _SunColor ("Sun Color", Color) = (1, 0.99, 0.96, 1)
        _Intensity ("Intensity", Float) = 1.0
        _Coverage ("Coverage", Range(0,1)) = 0.5
    }

    SubShader
    {
        // In front of the star dome, behind the moons — same slot as the old dome.
        Tags { "RenderType"="Transparent" "Queue"="Transparent-5" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "CloudSprites"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_CloudAtlas);
            SAMPLER(sampler_CloudAtlas);

            // MPB-driven (no CBUFFER on purpose; see Tarsiege/SkyStars).
                float4 _SunColor;
                float  _Intensity;
                float  _Coverage;

            struct Attributes
            {
                float4 positionOS : POSITION;   // cloud center (rig-local meters)
                float2 uv         : TEXCOORD0;  // atlas cell uv
                float2 corner     : TEXCOORD1;  // corner offset in meters
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float  vFade      : TEXCOORD1;
            };

            Varyings vert (Attributes IN)
            {
                Varyings OUT;
                float3 centerWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 camRight = UNITY_MATRIX_V[0].xyz;
                float3 camUp    = UNITY_MATRIX_V[1].xyz;
                float3 posWS = centerWS + camRight * IN.corner.x + camUp * IN.corner.y;
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.uv = IN.uv;
                // Horizon fade: clouds thin as they drop toward the fog band.
                float3 dir = normalize(centerWS - _WorldSpaceCameraPos);
                OUT.vFade = saturate(dir.y * 6.0 + 0.25);
                return OUT;
            }

            half4 frag (Varyings IN) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_CloudAtlas, sampler_CloudAtlas, IN.uv);
                // Coverage: clear skies keep airy sprites; storms fatten alpha and
                // pull the body toward a grey ceiling.
                half storm = saturate((_Coverage - 0.5) * 2.0);
                half alpha = tex.a * lerp(0.85, 1.0, storm) * IN.vFade;
                half3 body = tex.rgb * _SunColor.rgb;
                body = lerp(body, body * half3(0.62, 0.65, 0.7), storm);
                return half4(body * _Intensity, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
