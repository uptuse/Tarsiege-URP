Shader "Tarsiege/VaporShell"
{
    // No per-material colour properties on purpose: an earlier version tinted from a
    // _BaseColor CBUFFER and the SRP Batcher bled a neighbouring material's red into
    // it. The shell is driven entirely by vertex colour (set per-instance by
    // VaporRing), so there is no material constant left to misread. _SoftFade is a
    // scalar (not a colour) so the same batcher hazard does not apply.
    Properties
    {
        _SoftFade ("Soft Fade Distance", Range(0.05, 4)) = 1.2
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
            Name "VaporShell"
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

            float _SoftFade;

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
                float3 normalWS : TEXCOORD1;
                float3 viewDirWS : TEXCOORD2;
                float4 screenPos : TEXCOORD3;
                float eyeDepth : TEXCOORD4;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = pos.positionCS;
                output.uv = input.uv;
                output.color = input.color;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewDirWS = GetWorldSpaceViewDir(pos.positionWS);
                output.screenPos = ComputeScreenPos(pos.positionCS);
                output.eyeDepth = -TransformWorldToView(pos.positionWS).z;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half3 n = normalize(input.normalWS);
                half3 v = normalize(input.viewDirWS);
                // Silhouette glow, brightest where the shell turns edge-on to the eye.
                half facing = saturate(abs(dot(n, v)));
                half rim = pow(1.0h - facing, 2.2h);

                half along = saturate(input.uv.y);
                half body = smoothstep(0.0h, 0.25h, along);

                // Soft-particle fade: dissolve the shell as it approaches solid
                // geometry so the cone reads as vapour hugging surfaces, not a
                // membrane punching through walls.
                float2 screenUv = input.screenPos.xy / input.screenPos.w;
                float sceneEye = LinearEyeDepth(SampleSceneDepth(screenUv), _ZBufferParams);
                half depthFade = saturate((sceneEye - input.eyeDepth) / _SoftFade);

                half alpha = input.color.a * body * depthFade * (0.35h + rim * 1.9h);
                // Bright cool-white vapour, tinted only by the vertex colour.
                half3 rgb = input.color.rgb * half3(1.6h, 1.7h, 1.85h);
                return half4(rgb, saturate(alpha));
            }
            ENDHLSL
        }
    }
    Fallback Off
}
