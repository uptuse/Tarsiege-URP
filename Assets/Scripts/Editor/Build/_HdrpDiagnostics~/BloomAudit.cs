using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// A/B harness for the emissive-glow look: renders fixed viewpoints of a base under
    /// a set of Bloom / emissive-exposure variants and reports how much of the frame is
    /// actually CLIPPED, so "the bloom is oppressive" becomes a number instead of a
    /// matter of taste.
    ///
    /// Why clipped-pixel share is the metric: bloom itself is only 0.12 intensity here.
    /// What makes it read as a wall of light is how many pixels arrive at the bloom pass
    /// already above white — those are the ones that bleed. A panel that lands at 0.7
    /// exposed is a lit fixture; the same panel at 1.8 is a light source with a halo.
    /// </summary>
    internal static class BloomAudit
    {
        const int Width = 900;
        const int Height = 560;

        /// <summary>Emissive materials that dress the bases (not projectiles).</summary>
        static readonly string[] PanelMaterials =
        {
            "M_Emissive_Alpha", "M_Emissive_Beta",
            "M_Screen_Alpha", "M_Screen_Beta",
            "M_Trim_Alpha", "M_Trim_Beta",
            "M_TrimInterior_Alpha", "M_TrimInterior_Beta"
        };

        internal struct View
        {
            public string Name;
            public Vector3 Eye;
            public Vector3 Target;
            public float Fov;
        }

        /// <summary>Alpha base: one wide establishing view, one up-close trim view.</summary>
        internal static View[] Views()
        {
            return new[]
            {
                new View { Name = "base_wide", Eye = new Vector3(900f, 196f, 1120f),
                           Target = new Vector3(900f, 186f, 1000f), Fov = 60f },
                new View { Name = "trim_close", Eye = new Vector3(893f, 187f, 1075f),
                           Target = new Vector3(893f, 186f, 1050f), Fov = 70f }
            };
        }

        internal struct Stat
        {
            public string Variant;
            public string ViewName;
            public float ClippedPercent;   // any channel >= 0.99
            public float HotPercent;       // luminance >= 0.85
            public float MeanLuminance;
        }

        /// <summary>
        /// Renders every view under the named variant and returns its stats. The caller
        /// is responsible for having applied the variant's settings first.
        /// </summary>
        internal static List<Stat> Capture(string outDir, string variant)
        {
            Directory.CreateDirectory(outDir);
            var stats = new List<Stat>();

            var camGo = new GameObject("__BloomAudit_Cam");
            var cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 3000f;

            try
            {
                foreach (View v in Views())
                {
                    cam.fieldOfView = v.Fov;
                    cam.transform.position = v.Eye;
                    cam.transform.rotation =
                        Quaternion.LookRotation(v.Target - v.Eye, Vector3.up);

                    var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
                    cam.targetTexture = rt;
                    cam.Render();
                    cam.targetTexture = null;

                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    var tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
                    tex.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0);
                    tex.Apply();
                    RenderTexture.active = prev;

                    File.WriteAllBytes(Path.Combine(outDir, variant + "_" + v.Name + ".png"),
                                       tex.EncodeToPNG());
                    stats.Add(Analyse(tex, variant, v.Name));

                    UnityEngine.Object.DestroyImmediate(tex);
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camGo);
            }

            return stats;
        }

        static Stat Analyse(Texture2D tex, string variant, string viewName)
        {
            Color[] px = tex.GetPixels();
            int clipped = 0, hot = 0;
            double sum = 0d;
            foreach (Color c in px)
            {
                if (c.r >= 0.99f || c.g >= 0.99f || c.b >= 0.99f) clipped++;
                float lum = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
                if (lum >= 0.85f) hot++;
                sum += lum;
            }
            return new Stat
            {
                Variant = variant,
                ViewName = viewName,
                ClippedPercent = 100f * clipped / px.Length,
                HotPercent = 100f * hot / px.Length,
                MeanLuminance = (float)(sum / px.Length)
            };
        }

        // ------------------------------------------------------------------- variants

        internal const string GameProfile = "Assets/Settings/TarsiegeVolumeProfile.asset";

        internal static T Component<T>() where T : VolumeComponent
        {
            var prof = AssetDatabase.LoadAssetAtPath<VolumeProfile>(GameProfile);
            if (prof == null) return null;
            foreach (VolumeComponent c in prof.components)
                if (c is T t) return t;
            return null;
        }

        /// <summary>Reads the current bloom knobs so a run can be restored exactly.</summary>
        internal static string DescribeBloom()
        {
            var b = Component<UnityEngine.Rendering.HighDefinition.Bloom>();
            if (b == null) return "no Bloom override on " + GameProfile;
            return $"threshold={b.threshold.value:F2} intensity={b.intensity.value:F3} " +
                   $"scatter={b.scatter.value:F2} anamorphic={b.anamorphic.value}";
        }

        internal static void SetBloom(float? threshold, float? intensity,
                                     float? scatter, bool? anamorphic)
        {
            var b = Component<UnityEngine.Rendering.HighDefinition.Bloom>();
            if (b == null) return;
            if (threshold.HasValue) b.threshold.value = threshold.Value;
            if (intensity.HasValue) b.intensity.value = intensity.Value;
            if (scatter.HasValue) b.scatter.value = scatter.Value;
            if (anamorphic.HasValue) b.anamorphic.value = anamorphic.Value;
            EditorUtility.SetDirty(AssetDatabase.LoadAssetAtPath<VolumeProfile>(GameProfile));
        }

        /// <summary>
        /// Sets _EmissiveExposureWeight on the base-dressing emissives. Weight 1 makes a
        /// panel obey the scene exposure (a 5-6k nit panel then lands BELOW white under
        /// the profile's fixed EV 13, i.e. a lit fixture); lower weights let it bypass
        /// exposure and exceed white, which is what feeds the halo. Projectile materials
        /// are deliberately untouched — a disc in flight is meant to clip.
        /// </summary>
        internal static string SetPanelExposureWeight(float weight)
        {
            var sb = new StringBuilder();
            foreach (string name in PanelMaterials)
            {
                foreach (string guid in AssetDatabase.FindAssets(name + " t:Material"))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (Path.GetFileNameWithoutExtension(path) != name) continue;
                    var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (m == null || !m.HasProperty("_EmissiveExposureWeight")) continue;
                    m.SetFloat("_EmissiveExposureWeight", weight);
                    EditorUtility.SetDirty(m);
                    sb.Append(name).Append(' ');
                }
            }
            return sb.ToString();
        }

        internal static string Format(IEnumerable<Stat> stats)
        {
            var sb = new StringBuilder();
            sb.AppendLine("VARIANT              VIEW         CLIPPED%   HOT%   MEANLUM");
            foreach (Stat s in stats)
                sb.AppendLine($"{s.Variant,-20} {s.ViewName,-12} {s.ClippedPercent,7:F2} " +
                              $"{s.HotPercent,6:F2} {s.MeanLuminance,9:F3}");
            return sb.ToString();
        }
    }
}
