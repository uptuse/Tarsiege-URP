Shader "Tarsiege/WorldBoundaryForceField"
{
    Properties
    {
        [HDR] _FieldColor("Field Color", Color) = (0.08, 0.78, 1.0, 1.0)
        _IdleAlpha("Idle Alpha", Range(0, 0.1)) = 0.0045
        _HitDuration("Hit Duration", Float) = 1.1
        _HitPosition("Hit Position", Vector) = (0, 0, 0, 0)
        _HitNormal("Hit Outward Normal", Vector) = (0, 0, 1, 0)
        _HitTime("Hit Time", Float) = -1000
        _ImpactStrength("Impact Strength", Range(0, 1)) = 1
        _PatchMode("Rubber Patch Mode", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType"="Transparent"
            "Queue"="Transparent+40"
            "RenderPipeline"="UniversalPipeline"
        }

        Pass
        {
            Name "BoundaryField"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _FieldColor;
                half _IdleAlpha;
                float _HitDuration;
                float4 _HitPosition;
                float4 _HitNormal;
                float _HitTime;
                half _ImpactStrength;
                half _PatchMode;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float RubberResponse(float age)
            {
                if (age < 0.0 || age > _HitDuration)
                    return 0.0;

                const float loadTime = 0.14;
                if (age < loadTime)
                    return smoothstep(0.0, loadTime, age);

                float released = age - loadTime;
                return cos(released * 16.0) * exp2(-released * 4.2);
            }

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                if (_PatchMode > 0.5h)
                {
                    float distanceFromHit = distance(positionWS, _HitPosition.xyz);
                    float falloff = saturate(1.0 - distanceFromHit / 72.0);
                    falloff = falloff * falloff * (3.0 - 2.0 * falloff);
                    float displacement = 11.5 * _ImpactStrength *
                                         RubberResponse(_Time.y - _HitTime) * falloff;
                    positionWS += SafeNormalize(_HitNormal.xyz) * displacement;
                }

                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                return output;
            }

            half HexLattice(float2 surfacePosition)
            {
                const float2 repeatSize = float2(1.0, 1.7320508);
                const float2 halfRepeat = repeatSize * 0.5;
                float2 p = surfacePosition / 17.0;
                float2 cellA = frac(p / repeatSize) * repeatSize - halfRepeat;
                float2 cellB = frac((p - halfRepeat) / repeatSize) * repeatSize - halfRepeat;
                float2 nearestCell = dot(cellA, cellA) < dot(cellB, cellB) ? cellA : cellB;
                float2 absoluteCell = abs(nearestCell);
                float hexDistance = max(
                    absoluteCell.x,
                    dot(absoluteCell, normalize(float2(1.0, 1.7320508))));
                float antiAlias = max(fwidth(hexDistance) * 0.9, 0.004);
                return smoothstep(0.472 - antiAlias, 0.472 + antiAlias, hexDistance);
            }

            half4 frag(Varyings input) : SV_Target
            {
                float age = _Time.y - _HitTime;
                half active = step(0.0, age) * step(age, max(_HitDuration, 0.05));
                half envelope = active * saturate(1.0 - age / max(_HitDuration, 0.05));
                envelope *= envelope;

                float distanceFromHit = distance(input.positionWS, _HitPosition.xyz);
                float waveRadius = age * 155.0;
                half wave = 1.0h - smoothstep(7.0, 25.0, abs(distanceFromHit - waveRadius));
                half core = exp2(-distanceFromHit * 0.032);
                half glow = envelope * saturate(core * 1.12h + wave) * _ImpactStrength;

                half3 wallNormal = normalize(input.normalWS);
                float2 tangentXZ = float2(-wallNormal.z, wallNormal.x);
                tangentXZ /= max(length(tangentXZ), 0.001);
                float surfaceU = dot(input.positionWS.xz, tangentXZ);
                half lattice = HexLattice(float2(surfaceU, input.positionWS.y));
                half scan = 0.70h + 0.30h *
                    sin(input.positionWS.y * 0.115h - _Time.y * 5.2h);

                half3 viewDirection = SafeNormalize(GetCameraPositionWS() - input.positionWS);
                half viewEdge = pow(
                    1.0h - saturate(abs(dot(viewDirection, wallNormal))),
                    2.4h);
                half alpha = _IdleAlpha * (0.18h + lattice * 0.34h + viewEdge * 0.20h);
                alpha += glow * (0.080h + lattice * 0.20h + viewEdge * 0.090h) * scan;

                float uvEdge = min(min(input.uv.x, 1.0 - input.uv.x),
                                   min(input.uv.y, 1.0 - input.uv.y));
                half patchEdgeFade = smoothstep(0.0, 0.12, uvEdge);
                alpha *= lerp(1.0h, patchEdgeFade, _PatchMode);

                // Camera-safe in first person: the net may bow around the eye, but never
                // becomes an opaque plane clipping through the weapon or camera.
                half nearCameraFade = smoothstep(
                    0.75,
                    2.6,
                    distance(input.positionWS, GetCameraPositionWS()));
                alpha *= nearCameraFade;
                alpha = min(alpha, 0.44h);

                half intensity = 1.22h + lattice * 0.58h + glow * 2.15h;
                return half4(_FieldColor.rgb * intensity, alpha);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
