Shader "Tarsiege/PlasmaOrb"
{
    Properties
    {
        _BaseColor ("Core Color", Color) = (0.35, 1.0, 0.62, 1)
        _RimColor ("Rim Color", Color) = (0.1, 0.65, 1.0, 1)
        _Emission ("Emission", Range(0, 8)) = 2
        _RimPower ("Rim Power", Range(0.5, 8)) = 3
        _CoreWeight ("Core Weight", Range(0, 2)) = 0.8
        _NoiseAmount ("Turbulence", Range(0, 1)) = 0.35
        _NoiseScale ("Turbulence Scale", Range(1, 30)) = 10
        _Speed ("Flow Speed", Range(0, 8)) = 2
        _Alpha ("Density", Range(0, 1)) = 0.75
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "PlasmaVolumeShell"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha One
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half3 viewWS : TEXCOORD2;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _RimColor;
                half _Emission;
                half _RimPower;
                half _CoreWeight;
                half _NoiseAmount;
                half _NoiseScale;
                half _Speed;
                half _Alpha;
            CBUFFER_END

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = pos.positionCS;
                output.positionWS = pos.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewWS = GetWorldSpaceNormalizeViewDir(pos.positionWS);
                return output;
            }

            half hash31(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            half4 frag(Varyings input) : SV_Target
            {
                half3 n = normalize(input.normalWS);
                half ndv = saturate(dot(n, normalize(input.viewWS)));
                half fresnel = pow(saturate(1.0h - ndv), _RimPower);

                float3 flow = input.positionWS * _NoiseScale;
                flow += float3(0.73, 1.17, -0.91) * (_Time.y * _Speed);
                half coarse = hash31(floor(flow));
                half fine = 0.5h + 0.5h * sin(flow.x + sin(flow.y * 1.31 + flow.z));
                half turbulence = lerp(1.0h, saturate(coarse * 0.65h + fine * 0.7h), _NoiseAmount);

                half core = pow(ndv, 0.65h) * _CoreWeight;
                half3 color = (_BaseColor.rgb * core + _RimColor.rgb * fresnel) *
                    _Emission * turbulence;
                half alpha = saturate((core * 0.55h + fresnel) * _Alpha * turbulence);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
