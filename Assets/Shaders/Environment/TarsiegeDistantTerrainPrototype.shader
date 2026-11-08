Shader "Tarsiege/DistantTerrainPrototype"
{
    Properties
    {
        _MacroTex("Aerial Macro Albedo", 2D) = "gray" {}
        _RockTex("Rock Face Albedo", 2D) = "gray" {}
        _TerrainOlive("Panorama Olive Earth", Color) = (0.245, 0.245, 0.175, 1)
        _RockTaupe("Panorama Warm Rock", Color) = (0.365, 0.335, 0.305, 1)
        _HighRock("Panorama High Rock", Color) = (0.335, 0.355, 0.395, 1)
        _ShadowBlue("Panorama Cool Shadow", Color) = (0.49, 0.60, 0.73, 1)
        _HazeColor("Panorama Distance Haze", Color) = (0.41, 0.50, 0.61, 1)
        _BoundaryFogColor("Boundary Transition Fog", Color) = (0.40, 0.47, 0.56, 1)
        _PaletteStrength("Panorama Palette Strength", Range(0, 1)) = 0.78
        _ShadowStrength("Cool Shadow Strength", Range(0, 1)) = 0.42
        _AerialStrength("Distance Haze Strength", Range(0, 1)) = 0.72
        _BoundaryFogStrength("Boundary Fog Strength", Range(0, 1)) = 0.32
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

            CBUFFER_START(UnityPerMaterial)
                float4 _TerrainOlive;
                float4 _RockTaupe;
                float4 _HighRock;
                float4 _ShadowBlue;
                float4 _HazeColor;
                float4 _BoundaryFogColor;
                float _PaletteStrength;
                float _ShadowStrength;
                float _AerialStrength;
                float _BoundaryFogStrength;
            CBUFFER_END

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

                // Rebuild the albedo around the restrained palette of the photographic
                // panorama. Source textures still supply all of the fine luminance detail,
                // but no longer push the collar into saturated game-terrain orange/green.
                half sourceLuma = dot(surface, half3(0.2126h, 0.7152h, 0.0722h));
                half rockMask = smoothstep(0.12h, 0.72h, slope);
                half heightMask = smoothstep(720.0h, 1760.0h, input.positionWS.y);
                half3 panoramaPalette = lerp(_TerrainOlive.rgb, _RockTaupe.rgb, rockMask);
                panoramaPalette = lerp(panoramaPalette, _HighRock.rgb,
                                       heightMask * (0.34h + rockMask * 0.50h));
                half tonalDetail = lerp(0.62h, 1.34h, saturate(sourceLuma * 1.42h));
                half3 gradedSurface = panoramaPalette * tonalDetail;
                surface = lerp(surface, gradedSurface, _PaletteStrength);

                // The photographed range is lit through broad, soft daylight rather than a
                // hard game-light terminator. Wrapped diffuse retains ravine detail, while a
                // restrained blue shadow wash matches the panorama's ambient sky response.
                half wrappedLight = saturate((dot(n, sun.direction) + 0.32h) / 1.32h);
                half3 lighting = 0.72h + sun.color * (0.08h + 0.25h * wrappedLight);
                half3 lit = surface * lighting;
                half shadowWash = (1.0h - wrappedLight) * _ShadowStrength;
                lit = lerp(lit, lit * _ShadowBlue.rgb, shadowWash);

                // A world-stable fog stage begins just beyond the playable terrain seam and
                // grows through the 3D collar. Unlike camera-distance haze, this transition
                // does not slide across the mountains as the player skis or jets. It pools in
                // the low connecting valleys while leaving enough upper-ridge contrast for the
                // parallax silhouette to remain legible against the photographic panorama.
                float2 outsideDelta = max(abs(input.positionWS.xz - 2048.0) - 2048.0, 0.0);
                float outsideTerrain = length(outsideDelta);
                half boundaryBand = smoothstep(140.0, 1480.0, outsideTerrain);
                half valleyRetention = lerp(0.92h, 0.26h,
                    smoothstep(260.0h, 1580.0h, input.positionWS.y));
                half boundaryFog = boundaryBand * valleyRetention * _BoundaryFogStrength;
                lit = lerp(lit, _BoundaryFogColor.rgb, boundaryFog);

                // Start the photographic aerial grade inside the collar, before the global
                // fog takes over, so its last 3D ridges transition into the flat panorama
                // instead of forming a second unrelated colour band.
                float distanceToCamera = distance(input.positionWS, GetCameraPositionWS());
                half aerial = smoothstep(1250.0, 4850.0, distanceToCamera) *
                              lerp(0.36h, 0.70h, saturate(input.positionWS.y / 1750.0));
                lit = lerp(lit, _HazeColor.rgb, aerial * _AerialStrength);
                return half4(lit, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
