// Day/night cubemap skybox. Semantically a clone of the built-in Skybox/Cubemap —
// same Background queue, same Cull Off / ZWrite Off, same _Tint * unity_ColorSpaceDouble
// * _Exposure output — with a SECOND cubemap and its own rotation, cross-faded by _Blend.
//
// It exists because the night sky was the DAYTIME panorama crushed to exposure 0.035 and
// tinted dark blue, which is not what a night sky looks like: a dimmed daylight gradient
// keeps its daylight horizon falloff and has no airglow. SkyForge bakes a real moonless
// night cubemap and SkyDirector drives _Blend off sun elevation.
//
// ⚠ _Exposure MUST stay the MASTER multiplier over the whole blended output. ApvForge
// blacks the sky through it to bake bounce without a sky term, so any path that survives
// _Exposure = 0 silently poisons the probe volume bake.
//
// Written against UnityCG.cginc rather than the URP shader library on purpose: this is a
// skybox, drawn by the same built-in skybox pass that Skybox/Cubemap uses, and DecodeHDR /
// unity_ColorSpaceDouble / the rotation helper are that path's contract.
Shader "Tarsiege/SkyboxBlend"
{
    Properties
    {
        _Tint ("Tint Color", Color) = (.5, .5, .5, .5)
        [Gamma] _Exposure ("Exposure", Range(0, 8)) = 1.0
        _Rotation ("Day Rotation", Range(0, 360)) = 0
        [NoScaleOffset] _Tex ("Day Cubemap   (HDR)", Cube) = "grey" {}
        _NightRotation ("Night Rotation", Range(0, 360)) = 0
        // Black, not grey: an unstaged night cubemap must blend toward nothing rather
        // than toward a flat grey dome that looks like a broken sky.
        [NoScaleOffset] _NightTex ("Night Cubemap (HDR)", Cube) = "black" {}
        _Blend ("Night Blend", Range(0, 1)) = 0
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

            samplerCUBE _Tex;
            half4 _Tex_HDR;
            samplerCUBE _NightTex;
            half4 _NightTex_HDR;
            half4 _Tint;
            half _Exposure;
            half _Blend;
            float _Rotation;
            float _NightRotation;

            float3 RotateAroundYInDegrees (float3 vertex, float degrees)
            {
                float alpha = degrees * UNITY_PI / 180.0;
                float sina, cosa;
                sincos(alpha, sina, cosa);
                float2x2 m = float2x2(cosa, -sina, sina, cosa);
                return float3(mul(m, vertex.xz), vertex.y).xzy;
            }

            struct appdata_t
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex   : SV_POSITION;
                float3 dayDir   : TEXCOORD0;
                float3 nightDir : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata_t v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                // Skybox/Cubemap's convention: the GEOMETRY is rotated and the unrotated
                // object position is the lookup, so the sampled direction ends up rotated
                // by -_Rotation. The day path is left bit-identical to it.
                float3 rotated = RotateAroundYInDegrees(v.vertex.xyz, _Rotation);
                o.vertex = UnityObjectToClipPos(rotated);
                o.dayDir = v.vertex.xyz;
                // Only one rotation can be baked into the geometry, so the night cube is
                // corrected back in the lookup: R(_Rotation - _NightRotation) applied to
                // the day lookup yields exactly the direction _NightRotation alone would.
                o.nightDir = RotateAroundYInDegrees(v.vertex.xyz, _Rotation - _NightRotation);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                half3 day = DecodeHDR(texCUBE(_Tex, i.dayDir), _Tex_HDR);
                half3 night = DecodeHDR(texCUBE(_NightTex, i.nightDir), _NightTex_HDR);
                half3 c = lerp(day, night, _Blend);
                // _Tint is applied against unity_ColorSpaceDouble, so 0.5 grey is NEUTRAL.
                c = c * _Tint.rgb * unity_ColorSpaceDouble.rgb;
                c *= _Exposure;   // master multiplier — see the APV note in the header
                return half4(c, 1);
            }
            ENDCG
        }
    }

    Fallback Off
}
