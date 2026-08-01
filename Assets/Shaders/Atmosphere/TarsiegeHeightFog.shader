// Height-limited atmospheric fog.
//
// URP's built-in fog thickens purely with distance and has no altitude term, so it hazed the
// distant peaks that HDRP deliberately left clear (baseHeight 260 / maximumHeight 700). That is
// what pushed the vista bookmark to 1.14x.
//
// This reconstructs world position from depth and integrates an exponential height-density fog
// analytically along the view ray, which is the same model HDRP's fog used. Sun in-scatter tints
// the haze toward the sun so looking into it glows rather than flattening to grey.
Shader "Tarsiege/HeightFog"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "HeightFog"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float4 _FogColor;
            float4 _FogSunColor;
            float4 _FogSunDir;
            float  _FogDensity;      // extinction at the reference height (1 / mean free path)
            float  _FogBaseHeight;   // full density at or below this altitude
            float  _FogFalloff;      // e-fold distance in metres for the vertical falloff
            float  _FogMaxOpacity;
            float  _FogStartDistance;
            // Sky pixels have no depth, so they take a nominal long distance. Even with the
            // height falloff bounding the integral, a zenith ray still accumulates a full
            // falloff-length of dense air, which reads as far too much haze straight overhead.
            // This scales fog on sky pixels only, leaving terrain untouched.
            float  _FogSkyStrength;

            // Analytic integral of exp(-(y - base)/falloff) along a ray. Doing this in closed form
            // rather than marching is why the pass costs almost nothing.
            float IntegrateHeightFog (float3 ro, float3 rd, float dist)
            {
                float k = 1.0 / max(1.0, _FogFalloff);
                float originDensity = exp(-max(0.0, ro.y - _FogBaseHeight) * k);
                float vertical = rd.y * k;

                // Near-horizontal rays: the exponential term degenerates, integral is linear.
                if (abs(vertical) < 1e-4)
                    return originDensity * dist;

                return originDensity * (1.0 - exp(-vertical * dist)) / vertical;
            }

            half4 frag (Varyings IN) : SV_Target
            {
                float2 uv = IN.texcoord;
                half4 src = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);

                float rawDepth = SampleSceneDepth(uv);
                float3 posWS = ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP);
                float3 camWS = GetCameraPositionWS();

                float3 toPixel = posWS - camWS;
                float dist = length(toPixel);
                float3 rd = toPixel / max(dist, 1e-4);

                // Skybox: depth is at the far plane. Give it a long but finite distance so the
                // horizon still receives haze and meets the fogged terrain seamlessly.
            #if UNITY_REVERSED_Z
                bool isSky = rawDepth <= 1e-6;
            #else
                bool isSky = rawDepth >= 1.0 - 1e-6;
            #endif
                if (isSky) dist = 12000.0;

                dist = max(0.0, dist - _FogStartDistance);
                float optical = IntegrateHeightFog(camWS, rd, dist) * _FogDensity;
                float fog = 1.0 - exp(-optical);
                fog = saturate(fog) * _FogMaxOpacity;
                if (isSky) fog *= _FogSkyStrength;

                // In-scatter: haze picks up sun colour when looking toward it.
                float cosA = saturate(dot(rd, normalize(_FogSunDir.xyz)));
                float3 fogCol = lerp(_FogColor.rgb, _FogSunColor.rgb, pow(cosA, 6.0) * 0.7);

                return half4(lerp(src.rgb, fogCol, fog), src.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
