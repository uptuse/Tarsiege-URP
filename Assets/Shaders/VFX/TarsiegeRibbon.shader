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
                color.a *= smoothstep(0.0h, 1.0h, widthFade);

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
