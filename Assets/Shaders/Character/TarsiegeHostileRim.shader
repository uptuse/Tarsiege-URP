// Hostile silhouette rim. Drawn by TarsiegeHostileHighlightFeature as an override
// material over every renderer HostileHighlighter has tagged with the hostile rendering
// layer (HostileHighlight.RenderingLayer), after opaques and against the camera depth —
// so it never shows through terrain or walls. Additive: the body keeps its paint, and a
// wide fresnel band plus a whole-body tint lift it off a dark backdrop regardless of sun
// side, time of day or the armour's own (deliberately dark) faction colours. The far boost
// widens the band as the silhouette shrinks to a few pixels, which is where playtest
// enemies vanished, and a slow pulse adds the motion a still eye catches first. Owner
// asked for "even brighter and obvious" on 2026-09-03 after the first pass; these
// defaults are that second pass (the feature's serialised values are what ships).
Shader "Tarsiege/HostileRim"
{
    Properties
    {
        [HDR] _RimColor ("Rim Colour", Color) = (3.4, 0.38, 0.16, 1)
        _RimPower ("Rim Power", Range(0.5, 8)) = 1.6
        _RimIntensity ("Rim Intensity", Range(0, 8)) = 2.8
        _Fill ("Body Fill", Range(0, 2)) = 0.32
        _FarStart ("Far Boost Start (m)", Float) = 60
        _FarEnd ("Far Boost End (m)", Float) = 320
        _FarGain ("Far Boost Gain", Range(1, 8)) = 3.6
        _Pulse ("Pulse Depth", Range(0, 1)) = 0.3
        _PulseHz ("Pulse Rate (Hz)", Range(0, 6)) = 1.4
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }

        Pass
        {
            Name "HostileRim"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            // The body was just drawn with the same matrices; bias a hair toward the camera
            // so equal-depth pixels cannot speckle out of the LEqual test.
            Offset -1, -1
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float4 _RimColor;
            float _RimPower;
            float _RimIntensity;
            float _Fill;
            float _FarStart;
            float _FarEnd;
            float _FarGain;
            float _Pulse;
            float _PulseHz;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 viewDirWS : TEXCOORD1;
                float viewDist : TEXCOORD2;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewDirWS = GetWorldSpaceViewDir(positionWS);
                output.viewDist = distance(positionWS, GetCameraPositionWS());
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 n = normalize(input.normalWS);
                float3 v = normalize(input.viewDirWS);
                float ndv = saturate(dot(n, v));
                float rim = pow(1.0 - ndv, _RimPower);
                float far = saturate((input.viewDist - _FarStart) / max(1.0, _FarEnd - _FarStart));
                float gain = lerp(1.0, _FarGain, far);
                // Slow breathing on the whole term: motion is what the eye catches first
                // in a still landscape, and a pulse never drops below (1 - depth).
                float pulse = 1.0 - _Pulse * (0.5 + 0.5 * sin(_Time.y * _PulseHz * 6.2831853));
                float3 c = _RimColor.rgb * (rim * _RimIntensity + _Fill) * gain * pulse;
                return half4(c, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
