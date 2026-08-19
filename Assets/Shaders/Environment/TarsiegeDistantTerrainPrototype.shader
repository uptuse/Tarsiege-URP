Shader "Tarsiege/DistantTerrainPrototype"
{
    Properties
    {
        _MacroTex("Aerial Macro Albedo", 2D) = "gray" {}
        _RockTex("Rock Face Albedo", 2D) = "gray" {}
    }

    SubShader
    {
        Tags
        {
            "RenderType"="Opaque"
            "Queue"="Geometry"
            "RenderPipeline"="UniversalPipeline"
        }

        Pass
        {
            Name "DistantTerrain"
            Tags { "LightMode"="UniversalForward" }
            ZWrite On
            ZTest LEqual
            // The camera can sit below a distant heightfield peak while looking at its
            // inward slope. Two-sided rendering avoids dropping those silhouettes; only
            // two or three collar sectors are visible, so the pixel cost stays bounded.
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_MacroTex);
            SAMPLER(sampler_MacroTex);
            TEXTURE2D(_RockTex);
            SAMPLER(sampler_RockTex);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 normalWS : TEXCOORD0;
                half3 color : COLOR;
                float2 uv : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.color = input.color.rgb;
                output.uv = input.uv;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half3 n = normalize(input.normalWS);
                Light sun = GetMainLight();
                half nDotL = saturate(dot(n, sun.direction));
                // One aerial macro-albedo lookup keeps the coarse LOD from reading as a
                // smooth plastic sheet. A second lookup uses the dominant world axis for
                // rock faces: one sample rather than full three-sample triplanar blending.
                half3 macroA = SAMPLE_TEXTURE2D(_MacroTex, sampler_MacroTex, input.uv).rgb;
                // A rotated, non-integer-scale reuse of the same source texture breaks its
                // obvious repeat without another asset or material. This is one extra sample
                // on only the few distant sectors that survive LOD/culling.
                float2 macroUvB = float2(input.uv.x * 0.371 - input.uv.y * 0.593,
                                         input.uv.x * 0.593 + input.uv.y * 0.371) + 3.17;
                half3 macroB = SAMPLE_TEXTURE2D(_MacroTex, sampler_MacroTex, macroUvB).rgb;
                half region = frac(sin(dot(floor(input.positionWS.xz / 780.0),
                                            float2(12.9898, 78.233))) * 43758.5453);
                half3 macro = lerp(macroA, macroB, 0.26h + region * 0.34h);
                half3 an = abs(n);
                float2 rockUv;
                if (an.x > an.y && an.x > an.z)
                    rockUv = input.positionWS.zy / 112.0;
                else if (an.z > an.y)
                    rockUv = input.positionWS.xy / 112.0;
                else
                    rockUv = input.positionWS.xz / 112.0;
                half3 rock = SAMPLE_TEXTURE2D(_RockTex, sampler_RockTex, rockUv).rgb;
                half slope = smoothstep(0.16h, 0.58h, 1.0h - an.y);
                half3 ground = input.color * lerp(1.0h, macro * 1.25h + 0.62h, 0.34h);
                half3 rockFace = rock * 0.78h + input.color * 0.30h;
                half3 surface = lerp(ground, rockFace, slope * 0.88h);
                // Very broad material regions keep neighbouring massifs from sharing exactly
                // the same hue/value while avoiding another texture lookup.
                half macroTone = 0.94h + 0.09h * sin(input.positionWS.x * 0.00137h +
                                                     input.positionWS.z * 0.00083h);
                surface *= lerp(macroTone.xxx, half3(macroTone * 0.94h, macroTone,
                                                     macroTone * 1.055h), region * 0.35h);
                // Distant ranges must retain readable mass on their unlit faces. The scene's
                // fullscreen aerial perspective supplies the depth cue after this pass.
                half3 lighting = 0.74h + sun.color * (0.08h + 0.26h * nDotL);
                half3 lit = surface * lighting;
                // A cheap material-side aerial bias gives high peaks the cool rear-range
                // separation that height fog intentionally preserves. Low valleys still flow
                // through the fullscreen fog, while summits no longer read as tan foreground.
                float distanceToCamera = distance(input.positionWS, GetCameraPositionWS());
                half aerial = smoothstep(1800.0, 5200.0, distanceToCamera) *
                              lerp(0.38h, 0.66h, saturate(input.positionWS.y / 1500.0));
                lit = lerp(lit, half3(0.39h, 0.53h, 0.72h), aerial);
                return half4(lit, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
