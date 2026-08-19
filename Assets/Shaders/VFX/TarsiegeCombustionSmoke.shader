Shader "Tarsiege/CombustionSmoke"
{
    Properties
    {
        _BaseMap ("Density / Shading", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1,1,1,1)
        _SootColor ("Soot", Color) = (0.055,0.05,0.045,1)
        _Heat ("Heat Fraction", Range(0,1)) = 0.2
        _EdgeHeat ("Thin Gas Heat", Range(0,4)) = 1.1
        _CoreHeat ("Dense Core Heat", Range(0,4)) = 0.55
        _EmissionBoost ("Emission", Range(0,8)) = 1.25
        _AmbientFloor ("Ambient Floor", Range(0,1)) = 0.18
        _SoftParticleDistance ("Soft Particle Distance", Range(0.01,4)) = 0.7
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source Blend", Float) = 1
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
            Name "CombustionSmoke"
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

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            float4 _BaseMap_ST;
            float4 _BaseColor;
            float4 _SootColor;
            float _Heat;
            float _EdgeHeat;
            float _CoreHeat;
            float _EmissionBoost;
            float _AmbientFloor;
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
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.color = input.color * _BaseColor;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half density = saturate(tex.a);
                half bakedLight = saturate(max(tex.r, max(tex.g, tex.b)));

                // The colored fringe is an optical-depth band, not a painted rim:
                // it appears only where hot gas is dense enough to read but thin
                // enough that soot has not extinguished it. A smaller hot core
                // survives in dense folds. Overlapping cards therefore reveal
                // different colors instead of producing one uniformly tinted puff.
                // Keep chemistry in two narrow optical-depth seams.  A broad
                // density tint makes the whole card look like coloured jelly;
                // real coloured flame is most visible just outside the soot and
                // in a few torn, hot folds through it.
                half outerGas = smoothstep(0.045h, 0.13h, density)
                              * (1.0h - smoothstep(0.22h, 0.34h, density));
                half foldGas = smoothstep(0.38h, 0.48h, density)
                             * (1.0h - smoothstep(0.60h, 0.72h, density));
                half hotCore = smoothstep(0.82h, 0.98h, density);
                half heatMask = saturate(_Heat * (outerGas + foldGas * 0.48h
                                                   + hotCore * 0.16h));

                half3 soot = _SootColor.rgb
                           * lerp(_AmbientFloor, 1.35h, bakedLight);
                half3 transmitted = input.color.rgb * (0.24h + bakedLight * 0.76h);
                half3 emission = input.color.rgb * _EmissionBoost * _Heat
                               * ((outerGas + foldGas * 0.35h) * _EdgeHeat
                                  + hotCore * _CoreHeat);
                half3 rgb = lerp(soot, transmitted, heatMask) + emission;

                half alpha = density * input.color.a * _BaseColor.a;
                // Premultiply before the One / OneMinusSrcAlpha blend. This keeps
                // overlapping soot dark while allowing only the hot gas to punch.
                rgb *= alpha;

                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
