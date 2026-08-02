Shader "Tarsiege/Ribbon"
{
    Properties
    {
        _BaseMap ("Ribbon Texture", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1,1,1,1)
        _EmissionBoost ("Emission Boost (HDR)", Range(0,8)) = 2
        _RimStrength ("Twist Rim Strength", Range(0,2)) = 0.65
        _RimPower ("Twist Rim Power", Range(0.5,8)) = 2.2
        _SoftParticleDistance ("Soft Particle Distance", Range(0.01,4)) = 0.65
        _FlowStrength ("Flow Noise Strength", Range(0,1)) = 0
        _FlowScale ("Flow Features Along Trail", Float) = 6
        _FlowSpeed ("Flow Scroll Speed", Float) = 0.35
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source Blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Destination Blend", Float) = 10
    }

    SubShader
    {
        Tags
        {
            "RenderType"="Transparent"
            "Queue"="Transparent"
            "RenderPipeline"="UniversalPipeline"
            "IgnoreProjector"="True"
        }

        Pass
        {
            Name "Ribbon"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            float4 _BaseMap_ST;
            float4 _BaseColor;
            float _EmissionBoost;
            float _RimStrength;
            float _RimPower;
            float _SoftParticleDistance;
            float _FlowStrength;
            float _FlowScale;
            float _FlowSpeed;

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
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
                float4 screenPos : TEXCOORD3;
                float eyeDepth : TEXCOORD4;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.color = input.color * _BaseColor;
                output.screenPos = ComputeScreenPos(position.positionCS);
                output.eyeDepth = -TransformWorldToView(position.positionWS).z;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half4 textureSample = SAMPLE_TEXTURE2D(
                    _BaseMap, sampler_BaseMap, input.uv);
                half4 color = textureSample * input.color;
                half widthFade = saturate(1.0h - abs(input.uv.y * 2.0h - 1.0h));
                // Squared smoothstep: a gaussian-ish cross-section with feathered
                // edges. The single smoothstep left a readable hard rim ("tape").
                half soft = smoothstep(0.0h, 1.0h, widthFade);
                color.a *= soft * soft;

                // Flow-noise interior, two beat-scrolled reads along the arc (same
                // shimmer construction as Tarsiege/SkyAurora). uv.x is arc length,
                // 1 at the nozzle, so +time drifts features toward the tail.
                float2 flowUvA = float2(
                    input.uv.x * _FlowScale + _Time.y * _FlowSpeed,
                    input.uv.y * 1.7);
                float2 flowUvB = float2(
                    input.uv.x * _FlowScale * 2.3 + _Time.y * _FlowSpeed * 0.62 + 17.0,
                    input.uv.y * 0.9 + 4.0);
                half nA = half(ValueNoise(flowUvA) * 0.75 + ValueNoise(flowUvA * 2.13) * 0.25);
                half nB = half(ValueNoise(flowUvB));
                half flow = saturate(nA * (0.55h + 0.90h * nB));
                color.rgb *= lerp(1.0h, flow * 2.0h, half(_FlowStrength));
                color.a *= lerp(1.0h, saturate(0.30h + 1.10h * flow), half(_FlowStrength));

                half3 normalWS = normalize(input.normalWS);
                half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half facing = abs(dot(normalWS, viewDirWS));
                half wrap = 0.58h + 0.42h * facing;
                half rim = pow(saturate(1.0h - facing), _RimPower);
                color.rgb *= _EmissionBoost * (wrap + rim * _RimStrength);

                float2 screenUv = input.screenPos.xy / input.screenPos.w;
                float sceneRawDepth = SampleSceneDepth(screenUv);
                float sceneEyeDepth = LinearEyeDepth(sceneRawDepth, _ZBufferParams);
                float depthFade = saturate(
                    (sceneEyeDepth - input.eyeDepth) / _SoftParticleDistance);
                color.a *= depthFade;

                return color;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
