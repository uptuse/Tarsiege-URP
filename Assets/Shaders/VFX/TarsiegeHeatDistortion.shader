Shader "Tarsiege/HeatDistortion"
{
    Properties
    {
        _DistortionStrength ("Distortion Strength", Range(0, 0.08)) = 0.018
        _NoiseScale ("Noise Scale", Float) = 7
        _NoiseSpeed ("Noise Speed", Float) = 1.8
        _SoftParticleDistance ("Soft Particle Distance", Range(0.01, 4)) = 1.2
    }

    SubShader
    {
        Tags
        {
            "RenderType"="Transparent"
            "Queue"="Transparent-100"
            "RenderPipeline"="UniversalPipeline"
            "IgnoreProjector"="True"
        }

        Pass
        {
            Name "HeatDistortion"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            float _DistortionStrength;
            float _NoiseScale;
            float _NoiseSpeed;
            float _SoftParticleDistance;

            float Hash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                float3 positionWS : TEXCOORD1;
                float4 screenPos : TEXCOORD2;
                float eyeDepth : TEXCOORD3;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = pos.positionCS;
                output.positionWS = pos.positionWS;
                output.uv = input.uv;
                output.color = input.color;
                output.screenPos = ComputeScreenPos(pos.positionCS);
                output.eyeDepth = -TransformWorldToView(pos.positionWS).z;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 screenUv = input.screenPos.xy / input.screenPos.w;

                float sceneRawDepth = SampleSceneDepth(screenUv);
                float sceneEyeDepth = LinearEyeDepth(sceneRawDepth, _ZBufferParams);
                float depthFade = saturate(
                    (sceneEyeDepth - input.eyeDepth) / _SoftParticleDistance);

                half widthFade = saturate(1.0h - abs(input.uv.y * 2.0h - 1.0h));
                widthFade = widthFade * widthFade;

                float strength = input.color.a * depthFade * widthFade;

                float2 noiseUvA = float2(
                    input.uv.x * _NoiseScale + _Time.y * _NoiseSpeed,
                    input.uv.y * _NoiseScale * 0.4);
                float2 noiseUvB = float2(
                    input.uv.x * _NoiseScale * 1.7 + _Time.y * _NoiseSpeed * 0.55 + 17.0,
                    input.uv.y * _NoiseScale * 0.6 + 7.0);
                float n1 = ValueNoise(noiseUvA) * 2.0 - 1.0;
                float n2 = ValueNoise(noiseUvB) * 2.0 - 1.0;

                float2 offset = float2(n1, n2) * _DistortionStrength * strength;
                half3 scene = SampleSceneColor(screenUv + offset);

                return half4(scene, strength);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
