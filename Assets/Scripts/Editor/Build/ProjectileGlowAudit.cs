using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Renders projectiles IN FRAME at gameplay distances and reports how much of the
    /// screen they blow out.
    ///
    /// This exists because the first pass at the emissive audit measured only static base
    /// dressing and concluded bloom was negligible. That was measured on frames where
    /// nothing was badly clipped, so it proved nothing about the frames that hurt: the
    /// projectile materials run exposureWeight 0, which bypasses scene exposure entirely
    /// and puts a 30,000-nit emissive on screen at roughly four orders of magnitude above
    /// white. With anamorphic bloom enabled, one such dot becomes a screen-wide streak.
    /// Any change to bloom or emissive levels has to be judged against THIS view.
    /// </summary>
    internal static class ProjectileGlowAudit
    {
        const int Width = 1000;
        const int Height = 620;

        internal static readonly string[] Projectiles =
        {
            "Assets/Resources/Prefabs/Projectiles/Proj_TurretPlasma.prefab",
            "Assets/Resources/Prefabs/Projectiles/Proj_TurretAA.prefab",
            "Assets/Resources/Prefabs/Projectiles/Proj_Disc.prefab"
        };

        /// <summary>Distances a projectile is actually read at in play.</summary>
        static readonly float[] Distances = { 12f, 40f };

        internal struct Stat
        {
            public string Variant, Projectile;
            public float Distance;
            public float ClippedPercent;   // any channel >= 0.99
            public float BloomedPercent;   // luminance >= 0.5 — the halo's real footprint
            public float MeanLuminance;
        }

        internal static List<Stat> Capture(string outDir, string variant)
        {
            Directory.CreateDirectory(outDir);
            var stats = new List<Stat>();

            // Somewhere with clear sky behind so the halo is unambiguous, on the terrain
            // so exposure sees a normal daylight scene.
            Vector3 eye = new Vector3(930f, 195f, 950f);
            Vector3 look = new Vector3(0f, 0f, 1f);

            var camGo = new GameObject("__ProjAudit_Cam");
            var cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.fieldOfView = 75f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 3000f;
            cam.transform.position = eye;
            cam.transform.rotation = Quaternion.LookRotation(look, Vector3.up);

            try
            {
                foreach (string path in Projectiles)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null) continue;
                    string shortName = Path.GetFileNameWithoutExtension(path);

                    foreach (float d in Distances)
                    {
                        var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                        inst.transform.position = eye + look * d;
                        // Projectile prefabs carry movement/collision logic that must not
                        // run here; only their renderers matter.
                        foreach (var mb in inst.GetComponentsInChildren<MonoBehaviour>(true))
                            mb.enabled = false;
                        foreach (var col in inst.GetComponentsInChildren<Collider>(true))
                            col.enabled = false;

                        try
                        {
                            stats.Add(Shoot(cam, outDir,
                                variant + "_" + shortName + "_" + d.ToString("F0") + "m",
                                variant, shortName, d));
                        }
                        finally
                        {
                            Object.DestroyImmediate(inst);
                        }
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(camGo);
            }

            return stats;
        }

        static Stat Shoot(Camera cam, string outDir, string fileName,
                          string variant, string projectile, float distance)
        {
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

            File.WriteAllBytes(Path.Combine(outDir, fileName + ".png"), tex.EncodeToPNG());

            Color[] px = tex.GetPixels();
            int clipped = 0, bloomed = 0;
            double sum = 0d;
            foreach (Color c in px)
            {
                if (c.r >= 0.99f || c.g >= 0.99f || c.b >= 0.99f) clipped++;
                float lum = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
                if (lum >= 0.5f) bloomed++;
                sum += lum;
            }

            Object.DestroyImmediate(tex);
            rt.Release();
            Object.DestroyImmediate(rt);

            return new Stat
            {
                Variant = variant,
                Projectile = projectile,
                Distance = distance,
                ClippedPercent = 100f * clipped / px.Length,
                BloomedPercent = 100f * bloomed / px.Length,
                MeanLuminance = (float)(sum / px.Length)
            };
        }

        internal static string Format(IEnumerable<Stat> stats)
        {
            var sb = new StringBuilder();
            sb.AppendLine("VARIANT         PROJECTILE         DIST  CLIPPED%  BLOOMED%  MEANLUM");
            foreach (Stat s in stats)
                sb.AppendLine($"{s.Variant,-15} {s.Projectile,-18} {s.Distance,4:F0}  " +
                              $"{s.ClippedPercent,7:F2}  {s.BloomedPercent,7:F2}  {s.MeanLuminance,7:F3}");
            return sb.ToString();
        }
    }
}
