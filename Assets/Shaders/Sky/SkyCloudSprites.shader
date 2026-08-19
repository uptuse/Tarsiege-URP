// Billboard sprite clouds. Authored puff billboards at near-zero fill rate.
// Each quad's four verts sit at the cloud CENTER; texcoord1 carries the corner
// offset in meters, expanded here along the view axes so the sprite always
// faces the camera. Wind drift scrolls the field to match the slowly rotating
// HDRI skybox, with per-cloud jitter so the sprites breathe independently.
// SkyDirector drives properties via MPB: _SunColor (time-of-day tint),
// _SunDir (lighting direction), _Intensity (day/night level), _Coverage
// (storm blend), _WindScroll (accumulated XZ offset), _WindJitter (time).
Shader "Tarsiege/SkyCloudSprites"
{
    Properties
    {
        [NoScaleOffset] _CloudAtlas ("Cloud Atlas", 2D) = "white" {}
        _SunColor ("Sun Color", Color) = (1, 0.99, 0.96, 1)
        _SunDir ("Sun Direction", Vector) = (0, 1, 0, 0)
        _Intensity ("Intensity", Float) = 1.0
        _Coverage ("Coverage", Range(0,1)) = 0.5
        _WindScroll ("Wind Scroll (XZ)", Vector) = (0, 0, 0, 0)
        _WindJitter ("Wind Jitter Time", Float) = 0.0
        _AtlasGrid ("Atlas Grid", Vector) = (4, 3, 0, 0)
        _Opacity ("Opacity", Range(0,1)) = 0.56
    }

    SubShader
    {
        // In front of the star dome, behind the moons — same slot as the old dome.
        Tags { "RenderType"="Transparent" "Queue"="Transparent-5" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "CloudSprites"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_CloudAtlas);
            SAMPLER(sampler_CloudAtlas);

            // MPB-driven (no CBUFFER on purpose; see Tarsiege/SkyStars).
                float4 _SunColor;
                float4 _SunDir;
                float  _Intensity;
                float  _Coverage;
                float4 _WindScroll;
                float  _WindJitter;
                float4 _AtlasGrid;
                float  _Opacity;

            struct Attributes
            {
                float4 positionOS : POSITION;   // cloud center (rig-local meters)
                float2 uv         : TEXCOORD0;  // atlas cell uv
                float2 corner     : TEXCOORD1;  // corner offset in meters
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float  vFade      : TEXCOORD1;
                float  vHash      : TEXCOORD2;
                float  sunFacing  : TEXCOORD3;
                float  altitudeFade : TEXCOORD4;
            };

            Varyings vert (Attributes IN)
            {
                Varyings OUT;
                float3 centerWS = TransformObjectToWorld(IN.positionOS.xyz);

                // Per-cloud identity from center position (all 4 verts share it).
                float hash = frac(sin(dot(IN.positionOS.xz,
                    float2(12.9898, 78.233))) * 43758.5453);

                // Wind drift: higher clouds drift faster, each at its own speed.
                float altFactor = saturate(centerWS.y * 0.0005) * 0.4 + 0.8;
                float speedVar = 0.75 + hash * 0.5;
                centerWS.xz += _WindScroll.xy * speedVar * altFactor;

                // Per-cloud jitter: lazy wander so the field breathes.
                float jt = _WindJitter;
                centerWS.x += sin(jt * (0.08 + hash * 0.04) + hash * 6.28) * 120.0;
                centerWS.z += cos(jt * (0.06 + hash * 0.03) + hash * 4.71) * 90.0;
                centerWS.y += sin(jt * (0.04 + hash * 0.02) + hash * 2.34) * 30.0;

                float3 camRight = UNITY_MATRIX_V[0].xyz;
                float3 camUp    = UNITY_MATRIX_V[1].xyz;
                float3 posWS = centerWS + camRight * IN.corner.x + camUp * IN.corner.y;
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.uv = IN.uv;
                // Horizon fade: clouds thin as they drop toward the fog band.
                float3 dir = normalize(centerWS - _WorldSpaceCameraPos);
                OUT.vFade = saturate(dir.y * 6.0 + 0.25);
                OUT.vHash = hash;
                OUT.sunFacing = pow(saturate(dot(dir, normalize(_SunDir.xyz))), 6.0);
                // The highest sheets are the easiest place to perceive a camera-facing plane.
                // Keep their contribution quieter than the banks integrated into horizon haze.
                OUT.altitudeFade = lerp(1.0, 0.72, smoothstep(1700.0, 2650.0, centerWS.y));
                return OUT;
            }

            half4 frag (Varyings IN) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_CloudAtlas, sampler_CloudAtlas, IN.uv);
                // Coverage: clear skies keep airy sprites; storms fatten alpha and
                // pull the body toward a grey ceiling.
                half storm = saturate((_Coverage - 0.5) * 2.0);
                // One offset alpha sample provides a tiny embossed relief cue. Clamp it to
                // the current atlas cell so neighbouring photographs can never bleed in.
                float2 atlasLocal = frac(IN.uv * _AtlasGrid.xy);
                float2 atlasCell = floor(IN.uv * _AtlasGrid.xy);
                float2 reliefLocal = clamp(atlasLocal + float2(-0.035, 0.045),
                                           0.012, 0.988);
                float2 reliefUv = (atlasCell + reliefLocal) / _AtlasGrid.xy;
                half reliefAlpha = SAMPLE_TEXTURE2D(_CloudAtlas, sampler_CloudAtlas,
                                                    reliefUv).a;
                half density = smoothstep(0.035h, 0.82h, tex.a);
                // Transparent feather plus a mild per-cloud erosion threshold makes the edge
                // atmospheric instead of reading as the rectangular plane's pasted cutout.
                half erosion = 0.025h + 0.045h * IN.vHash;
                half alpha = smoothstep(erosion, 0.90h, tex.a) * tex.a * _Opacity *
                             lerp(0.88h, 1.0h, storm) * IN.vFade * IN.altitudeFade;
                alpha *= lerp(0.55h, 1.0h, density);
                half3 body = tex.rgb * _SunColor.rgb;
                // Sky ambient bleed: cloud body picks up the HDRI's blue so the
                // sprites sit in the atmosphere rather than looking pasted on.
                half sunUp = saturate(_SunDir.y);
                half3 skyTint = lerp(half3(0.72, 0.78, 0.92),
                                     half3(0.85, 0.88, 0.95), sunUp);
                half3 localSky = lerp(half3(0.70, 0.82, 0.96),
                                      half3(0.38, 0.56, 0.82), saturate(IN.vFade * 0.72));
                body = body * 0.76h + body * skyTint * 0.24h;
                // The lower-density perimeter inherits the surrounding sky. This is the key
                // depth cue that makes the sprite participate in the dome rather than sit on it.
                body = lerp(localSky, body, 0.30h + density * 0.36h);
                // Per-cloud brightness variation breaks uniformity.
                body *= 0.92 + IN.vHash * 0.16;
                // A darker base and brighter crown restore volume that is lost when the
                // photographic cutout is viewed against a bright analytical sky.
                half localV = frac(IN.uv.y * max(1.0, _AtlasGrid.y));
                body *= lerp(0.70h, 1.00h, smoothstep(0.03h, 0.84h, localV));
                half relief = saturate(0.48h + (reliefAlpha - tex.a) * 2.8h);
                body *= lerp(0.78h, 1.06h, relief);
                // Cheap silver lining: use the atlas' own soft alpha ramp as the edge mask.
                // This costs no extra texture sample and only appears when looking sunward.
                half edge = saturate(4.0h * tex.a * (1.0h - tex.a));
                body += _SunColor.rgb * edge * IN.sunFacing * 0.13h;
                body = lerp(body, body * half3(0.62, 0.65, 0.7), storm);
                return half4(body * _Intensity, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
