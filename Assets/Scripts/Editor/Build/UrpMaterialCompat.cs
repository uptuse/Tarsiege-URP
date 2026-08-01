using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Translates the HDRP material vocabulary the forges are written in into URP/Lit.
    /// Kept as a shim rather than rewriting every call site so the forges stay diffable
    /// against the HDRP project while the port settles.
    ///
    /// Two mappings are lossy and deliberately called out:
    ///  - HDRP packs metallic/AO/detail/smoothness into one _MaskMap (R/G/B/A). URP splits
    ///    this into _MetallicGlossMap (R metallic, A smoothness — same channels, so the
    ///    texture drops straight in) and _OcclusionMap (reads G — also the same channel).
    ///    The one texture is therefore bound to both slots.
    ///  - HDRP emission is physical (nits, exposure-relative). URP emission is an arbitrary
    ///    linear HDR colour with no exposure to divide it back out, so nits are scaled by
    ///    <see cref="EmissiveNitsToUrp"/>. NEEDS ART DIRECTION.
    /// </summary>
    internal static class UrpMaterialCompat
    {
        // Names live in UrpShaders (runtime) so forges and gameplay agree on one source.
        internal const string LitShader = UrpShaders.Lit;
        internal const string TerrainLitShader = UrpShaders.TerrainLit;
        internal const string UnlitShader = UrpShaders.Unlit;

        /// <summary>
        /// Divisor turning HDRP nits into a URP emission multiplier. HDRP authored emissives
        /// against roughly EV13 daylight; URP has no exposure stage, so raw nits blow out.
        /// Tune against the base_closeup and interior_hall bookmarks.
        /// </summary>
        internal const float EmissiveNitsToUrp = 1f / 4000f;

        static readonly Dictionary<string, string> Map = new()
        {
            ["_BaseColorMap"] = "_BaseMap",
            ["_NormalMap"] = "_BumpMap",
            ["_NormalScale"] = "_BumpScale",
            ["_MaskMap"] = "_MetallicGlossMap",
            ["_EmissiveColor"] = "_EmissionColor",
            ["_EmissiveColorLDR"] = "_EmissionColor",
            ["_SurfaceType"] = "_Surface",
            ["_BlendMode"] = "_Blend",
            // Identical in URP/Lit: _BaseColor, _Metallic, _Smoothness, _Cutoff.
        };

        /// <summary>HDRP-only properties that have no URP counterpart and are dropped.</summary>
        static readonly HashSet<string> Unsupported = new()
        {
            "_UseEmissiveIntensity", "_EmissiveIntensity", "_EmissiveExposureWeight",
            "_EnableBlendModePreserveSpecularLighting", "_EnableHeightBlend",
            "_HeightTransition", "_SupportDecals", "_ReceivesSSR", "_RayTracing",
        };

        internal static string Translate(string prop) =>
            Map.TryGetValue(prop, out string urp) ? urp : prop;

        internal static bool IsUnsupported(string prop) => Unsupported.Contains(prop);

        internal static void SetTexture(Material m, string hdrpProp, Texture t)
        {
            if (t == null || m == null) return;
            if (IsUnsupported(hdrpProp)) return;
            string prop = Translate(hdrpProp);
            if (m.HasProperty(prop)) m.SetTexture(prop, t);

            if (hdrpProp == "_MaskMap")
            {
                // Same texture, second slot: URP reads AO from G exactly as HDRP's mask does.
                if (m.HasProperty("_OcclusionMap")) m.SetTexture("_OcclusionMap", t);
                m.EnableKeyword("_METALLICSPECGLOSSMAP");
                m.EnableKeyword("_OCCLUSIONMAP");
                // URP defaults smoothness to the albedo alpha; the mask carries it in alpha.
                if (m.HasProperty("_SmoothnessTextureChannel"))
                    m.SetFloat("_SmoothnessTextureChannel", 0f);
            }
            else if (hdrpProp == "_NormalMap")
            {
                m.EnableKeyword("_NORMALMAP");
            }
        }

        internal static void SetFloat(Material m, string hdrpProp, float v)
        {
            if (m == null || IsUnsupported(hdrpProp)) return;
            string prop = Translate(hdrpProp);
            if (m.HasProperty(prop)) m.SetFloat(prop, v);
        }

        internal static void SetColor(Material m, string hdrpProp, Color c)
        {
            if (m == null || IsUnsupported(hdrpProp)) return;
            string prop = Translate(hdrpProp);
            if (!m.HasProperty(prop)) return;
            if (prop == "_EmissionColor")
            {
                m.SetColor(prop, c * EmissiveNitsToUrp);
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                return;
            }
            m.SetColor(prop, c);
        }

        internal static void SetTextureScale(Material m, string hdrpProp, Vector2 scale)
        {
            if (m == null) return;
            string prop = Translate(hdrpProp);
            if (m.HasProperty(prop)) m.SetTextureScale(prop, scale);
        }

        /// <summary>
        /// Emission in HDRP nits → URP, for forges that set _EmissionColor directly instead of
        /// going through <see cref="SetColor"/>. Without this the raw nits (400-4200 in the
        /// character and weapon forges) land unscaled and read as pure white.
        /// </summary>
        internal static void SetEmissive(Material m, Color colorLinear, float nits)
        {
            if (m == null || !m.HasProperty("_EmissionColor")) return;
            m.SetColor("_EmissionColor", colorLinear * (nits * EmissiveNitsToUrp));
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }

        /// <summary>
        /// Alpha clipping in URP is keyword-driven: setting _AlphaClip alone does nothing, so
        /// cutout materials rendered as fully opaque quads. The queue and RenderType tag have to
        /// move with it or the cutout sorts as solid geometry.
        /// </summary>
        internal static void SetAlphaClip(Material m, float cutoff)
        {
            if (m == null) return;
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 1f);
            if (m.HasProperty("_Cutoff")) m.SetFloat("_Cutoff", cutoff);
            m.EnableKeyword("_ALPHATEST_ON");
            m.SetOverrideTag("RenderType", "TransparentCutout");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        }

        /// <summary>
        /// URP equivalent of HDMaterial.ValidateMaterial: URP drives surface type through
        /// render-state floats plus keywords rather than a validation call.
        /// </summary>
        internal static void Validate(Material mat)
        {
            if (mat == null) return;
            bool transparent = mat.HasProperty("_Surface") && mat.GetFloat("_Surface") > 0.5f;
            if (transparent)
            {
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            else
            {
                mat.SetOverrideTag("RenderType", "Opaque");
                mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
                mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
                mat.SetFloat("_ZWrite", 1f);
                mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
            }
        }
    }
}
