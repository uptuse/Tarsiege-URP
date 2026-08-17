Shader "Tarsiege/FilamentErode"
{
    // Explosion filament-shell shader (Broadside layer 2). The particle's
    // vertex-color ALPHA is not opacity — it is the erosion clock: the
    // controller animates colorOverLifetime alpha 1 -> 0, and this shader
    // erodes the texture by luminance as it falls, rim first (radial bias),
    // so dim rope tips vanish before the bright core. RGB vertex color is the
    // HDR tint (startColor), boosted by _EmissionBoost into bloom range.
    Properties
    {
        _BaseMap ("Filament Texture (luminance)", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1,1,1,1)
        _EmissionBoost ("Emission Boost (HDR)", Range(0,16)) = 4
        _ErodeSoftness ("Erode Edge Softness", Range(0.01,0.5)) = 0.12
        _RimBiasLo ("Erode Threshold At Center", Range(0,2)) = 0.55
        _RimBiasHi ("Erode Threshold At Rim", Range(0,2)) = 1.35
        _SoftParticleDistance ("Soft Particle Distance", Range(0.01,4)) = 0.5
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source Blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Destination Blend", Float) = 1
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
            Name "FilamentErode"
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
            float _ErodeSoftness;
            float _RimBiasLo;
            float _RimBiasHi;
            float _SoftParticleDistance;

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
                float4 screenPos : TEXCOORD1;
                float eyeDepth : TEXCOORD2;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.color = input.color * _BaseColor;
                output.screenPos = ComputeScreenPos(position.positionCS);
                output.eyeDepth = -TransformWorldToView(position.positionWS).z;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half lum = max(tex.r, max(tex.g, tex.b));

                // Radial distance from sprite center (billboard UV covers 0..1).
                float2 c = input.uv * 2.0 - 1.0;
                half r = saturate(length(c));

                // Erosion clock from vertex alpha: 0 = fully formed, 1 = gone.
                half erode = 1.0h - input.color.a;
                // Rim erodes first: at full erode the center still needs
                // _RimBiasLo luminance to survive, the rim needs _RimBiasHi
                // (>1 = nothing survives out there).
                half threshold = erode * lerp(_RimBiasLo, _RimBiasHi, r);
                half vis = smoothstep(threshold, threshold + _ErodeSoftness, lum);

                half4 color;
                color.rgb = tex.rgb * input.color.rgb * (_EmissionBoost * vis);
                color.a = vis * lum;

                // Soft-particle fade against scene depth (same construction as
                // Tarsiege/Ribbon) so the shell never knifes through walls.
                float2 screenUv = input.screenPos.xy / input.screenPos.w;
                float sceneRawDepth = SampleSceneDepth(screenUv);
                float sceneEyeDepth = LinearEyeDepth(sceneRawDepth, _ZBufferParams);
                float depthFade = saturate(
                    (sceneEyeDepth - input.eyeDepth) / _SoftParticleDistance);
                color.a *= depthFade;
                color.rgb *= depthFade;

                return color;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
