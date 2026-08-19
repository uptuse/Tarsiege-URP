// Cheap art-directed daylight sky for the URP fallback path.
//
// This deliberately avoids a texture fetch, raymarch, or fullscreen cloud pass. The sky is
// an analytical four-colour gradient with a soft solar aureole. Photographic cloud sprites
// sit in front of it as one separate draw call, so the background keeps strong depth and
// weather structure without making fill rate scale with a volumetric step count.
Shader "Tarsiege/AtmosphericSkybox"
{
    Properties
    {
        _ZenithColor ("Zenith", Color) = (0.08, 0.23, 0.54, 1)
        _MidColor ("Upper Sky", Color) = (0.27, 0.51, 0.84, 1)
        _HorizonColor ("Horizon", Color) = (0.70, 0.84, 0.98, 1)
        _GroundColor ("Below Horizon", Color) = (0.22, 0.28, 0.36, 1)
        _SunColor ("Sun / Aureole", Color) = (1.00, 0.83, 0.58, 1)
        _SkyTint ("Day / Night Tint", Color) = (0.62, 0.66, 0.72, 1)
        _AtmosphereThickness ("Atmosphere Thickness", Range(0, 2)) = 1
        _SunSize ("Sun Angular Size", Range(0.001, 0.08)) = 0.018
        _Exposure ("Exposure", Range(0, 8)) = 1
        _Rotation ("Rotation", Range(0, 360)) = 0
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #include "UnityCG.cginc"

            half4 _ZenithColor;
            half4 _MidColor;
            half4 _HorizonColor;
            half4 _GroundColor;
            half4 _SunColor;
            half4 _SkyTint;
            half _AtmosphereThickness;
            half _SunSize;
            half _Exposure;
            float _Rotation;

            struct appdata_t
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float3 dir : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float3 RotateY(float3 p, float degrees)
            {
                float s, c;
                sincos(degrees * UNITY_PI / 180.0, s, c);
                return float3(c * p.x - s * p.z, p.y, s * p.x + c * p.z);
            }

            v2f vert(appdata_t v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.dir = RotateY(v.vertex.xyz, _Rotation);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                float3 dir = normalize(i.dir);
                float above = saturate(dir.y);
                float below = saturate(-dir.y);

                // Keep the horizon broad enough to meet the height-fog band. A smooth two-stage
                // ramp gives the upper sky a clean saturated body instead of one flat pastel.
                half3 sky = lerp(_HorizonColor.rgb, _MidColor.rgb,
                                 smoothstep(0.015, 0.38, above));
                sky = lerp(sky, _ZenithColor.rgb, smoothstep(0.36, 0.92, above));
                sky = lerp(sky, _GroundColor.rgb, smoothstep(0.00, 0.24, below));

                float horizon = exp2(-abs(dir.y) * lerp(4.2, 7.0, _AtmosphereThickness));
                sky += _HorizonColor.rgb * horizon * 0.085;

                // Broad directional variation gives the blue dome geographic character: the
                // sunward atmosphere is subtly milkier while the opposite upper sky is deeper.
                // Two low-frequency waves prevent a perfectly smooth CG gradient, but remain
                // far below cloud contrast so they cannot read as another sprite layer.
                float2 horizontal = normalize(dir.xz + float2(0.0001, 0.0001));
                float2 sunHorizontal = normalize(_WorldSpaceLightPos0.xz + float2(0.0001, 0.0001));
                float sunward = dot(horizontal, sunHorizontal) * 0.5 + 0.5;
                float upperMask = smoothstep(0.08, 0.42, above) * (1.0 - smoothstep(0.82, 1.0, above));
                float azimuth = atan2(dir.z, dir.x);
                float broadVariation = sin(azimuth * 2.0 + above * 8.0) * 0.62 +
                                       sin(azimuth * 5.0 - above * 15.0) * 0.38;
                sky *= 1.0 + broadVariation * upperMask * 0.035;
                sky = lerp(sky * half3(0.93, 0.97, 1.04), sky,
                           saturate(sunward + above * 0.55));
                sky += _SunColor.rgb * horizon * sunward * 0.035;

                // Unity publishes the direction toward the RenderSettings sun here for skybox
                // passes. One dot product supplies a small disk and a much wider warm aureole.
                float sunDot = saturate(dot(dir, normalize(_WorldSpaceLightPos0.xyz)));
                float disk = smoothstep(1.0 - _SunSize * 0.22, 1.0, sunDot);
                float aureole = pow(sunDot, lerp(96.0, 42.0, saturate(_AtmosphereThickness)));
                sky += _SunColor.rgb * (disk * 2.4 + aureole * 0.24);

                // SkyDirector uses _SkyTint for day/night. Treat its authored daylight value as
                // a chroma bias, not a raw multiplier, so it cannot grey the entire dome again.
                half3 tint = _SkyTint.rgb / max(0.001h, dot(_SkyTint.rgb, half3(0.2126,0.7152,0.0722)));
                sky *= lerp(half3(1,1,1), tint, 0.28h);
                return half4(sky * _Exposure, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
