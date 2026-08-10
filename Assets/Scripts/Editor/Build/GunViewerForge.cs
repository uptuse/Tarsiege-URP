using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Turntable contact sheet for every gun model in the project.
    ///
    /// Deliberately NOT a three.js/GLB viewer: exporting 42 prefabs to glTF needs a
    /// package this project does not carry, and an inlined WebGL library blows the
    /// artifact size budget. A pre-rendered turntable gives the same three affordances
    /// the user asked for -- rotate, zoom, fullscreen -- from static PNGs and ~120
    /// lines of vanilla JS, and it renders with the project's own URP materials so the
    /// guns look the way they look in game.
    ///
    /// Emits, under Tools/gun-viewer/ (gitignored frame build output):
    ///   frames/&lt;slug&gt;/00.png .. NN.png   one Y-rotation step each
    ///   manifest.json                         name, source, frame count, real length
    /// The HTML shell is Tools/gun-viewer/index.html, hand-written and committed --
    /// it reads manifest.json, so adding guns never means touching the page.
    ///
    /// This writes nothing into Assets/ and mutates no scene: it builds a scratch
    /// scene, renders, and lets batchmode drop it. That is why it is not chained from
    /// any *Forge.Run tail -- it produces no scene or prefab content to be eaten.
    /// Needs graphics (gpu=1 in forge-graph.tsv); with -nographics every frame is blank.
    /// </summary>
    internal static class GunViewerForge
    {
        const string FeelTestDir = "Assets/ThirdParty/Weapons/_FeelTest/Resources/FeelTestGuns";
        const string ForgedDir = "Assets/Resources/Weapons";
        // Keep frames beside index.html: Safari allows a double-clicked page to
        // load neighbouring files, but can block the old external Artifacts path.
        const string OutRoot = "Tools/gun-viewer";
        const string BrowserManifest = "Tools/gun-viewer/manifest.js";

        const int Frames = 24;      // 15 degrees per step -- smooth enough to read as rotation
        const int Size = 512;
        const int Super = Size * 2;   // rendered at 2x and box-filtered down (MSAA is unusable here)
        const float Elevation = 18f;   // degrees above the horizon; a hero angle, not a plan view

        sealed class Entry
        {
            public string Slug;
            public string Display;
            public string Source;    // "feel-test" | "forged"
            public string Category;  // "donor" | "in-game" | "generated-part"
            public string Style;
            public string[] Parts;
            public string ScaleStatus; // "ok" | "review"
            public string Path;
            public float LengthM;
            public int Frames;
        }

        public static void Run()
        {
            var repo = Directory.GetParent(Application.dataPath)!.FullName;
            var outRoot = Path.Combine(repo, OutRoot);
            var framesRoot = Path.Combine(outRoot, "frames");
            if (Directory.Exists(framesRoot)) Directory.Delete(framesRoot, true);
            Directory.CreateDirectory(framesRoot);

            var paths = new List<(string path, string source)>();
            foreach (var p in AssetDatabase.FindAssets("t:Prefab", new[] { FeelTestDir })
                         .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p))
                paths.Add((p, "feel-test"));
            foreach (var p in AssetDatabase.FindAssets("t:Prefab", new[] { ForgedDir })
                         .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p))
                paths.Add((p, "forged"));

            if (paths.Count == 0)
            {
                Debug.LogError("[GunViewerForge] no gun prefabs found. " +
                               "Run ForgeGunGauntlet / the weapon forges first.");
                return;
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.32f, 0.34f, 0.40f);

            var keyGo = new GameObject("Key");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.6f;
            key.color = new Color(1f, 0.97f, 0.92f);
            keyGo.transform.rotation = Quaternion.Euler(40f, 145f, 0f);

            var fillGo = new GameObject("Fill");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.55f;
            fill.color = new Color(0.75f, 0.82f, 1f);
            fillGo.transform.rotation = Quaternion.Euler(15f, -40f, 0f);

            var camGo = new GameObject("PreviewCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.fieldOfView = 32f;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 200f;
            cam.allowHDR = false;
            // MSAA off, deliberately. With a multisampled target URP resolves
            // BlitFinalToBackBuffer against the back buffer instead of our texture
            // ("created with 4 samples but 8 samples were requested") and every frame
            // reads back empty. Supersampling below buys the same edge quality safely.
            cam.allowMSAA = false;

            var rt = new RenderTexture(Super, Super, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 1
            };
            cam.targetTexture = rt;
            var readback = new Texture2D(Super, Super, TextureFormat.RGBA32, false, true);

            var entries = new List<Entry>();
            for (var i = 0; i < paths.Count; i++)
            {
                var (path, source) = paths[i];
                EditorUtility.DisplayProgressBar("Gun viewer", path, (float)i / paths.Count);
                try
                {
                    var e = RenderOne(path, source, cam, rt, readback, framesRoot);
                    if (e != null) entries.Add(e);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[GunViewerForge] skipped {path}: {ex.Message}");
                }
            }
            EditorUtility.ClearProgressBar();

            cam.targetTexture = null;
            RenderTexture.active = null;
            UnityEngine.Object.DestroyImmediate(readback);
            if (_small != null) { UnityEngine.Object.DestroyImmediate(_small); _small = null; }
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);

            var manifest = BuildManifest(entries);
            File.WriteAllText(Path.Combine(outRoot, "manifest.json"), manifest);
            // Safari deliberately blocks fetch() for file:// pages. A local script is
            // allowed, so keep a browser-ready copy beside index.html. The viewer can
            // therefore be opened by double-clicking it — no development server needed.
            File.WriteAllText(Path.Combine(repo, BrowserManifest),
                "window.TarsiegeGunViewerManifest = " + manifest + ";\n");
            Debug.Log($"[GunViewerForge] {entries.Count} guns x {Frames} frames -> {OutRoot}");
        }

        static Entry RenderOne(string path, string source, Camera cam, RenderTexture rt,
                               Texture2D readback, string framesRoot)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) return null;

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            try
            {
                inst.transform.position = Vector3.zero;
                inst.transform.rotation = Quaternion.identity;

                // Bounds from renderers only -- colliders and empty markers would
                // otherwise pad the frame and shrink every gun to a speck.
                var rends = inst.GetComponentsInChildren<Renderer>()
                                .Where(r => r.enabled && !(r is ParticleSystemRenderer)).ToArray();
                if (rends.Length == 0) return null;

                var b = rends[0].bounds;
                foreach (var r in rends) b.Encapsulate(r.bounds);
                var radius = Mathf.Max(b.extents.magnitude, 0.05f);

                var slug = Path.GetFileNameWithoutExtension(path);
                var dir = Path.Combine(framesRoot, slug);
                Directory.CreateDirectory(dir);

                // Frame so the bounding sphere fills ~78% of the vertical FOV at every
                // yaw -- using the sphere, not the box, keeps the gun from breathing as
                // it turns.
                var dist = radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / 0.78f;

                for (var f = 0; f < Frames; f++)
                {
                    var yaw = f * (360f / Frames);
                    var rot = Quaternion.Euler(Elevation, yaw, 0f);
                    cam.transform.position = b.center + rot * (Vector3.back * dist);
                    cam.transform.rotation = rot;

                    cam.Render();
                    RenderTexture.active = rt;
                    readback.ReadPixels(new Rect(0, 0, Super, Super), 0, 0);
                    readback.Apply(false);
                    RenderTexture.active = null;

                    File.WriteAllBytes(Path.Combine(dir, $"{f:00}.png"),
                                       Downsample(readback).EncodeToPNG());
                }

                return new Entry
                {
                    Slug = slug,
                    Display = Prettify(slug),
                    Source = source,
                    Category = CategoryFor(slug, source),
                    Style = StyleFor(slug),
                    Parts = PartsFor(slug),
                    // A kitbash donor must be believable at held-weapon scale. This does
                    // not mutate a source asset; it makes bad bounds visible to review.
                    ScaleStatus = LengthStatus(Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z))),
                    Path = path,
                    LengthM = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)),
                    Frames = Frames,
                };
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        static Texture2D _small;

        /// <summary>
        /// 2x box filter, reusing one scratch texture across ~1000 frames. Colour is
        /// averaged WEIGHTED BY ALPHA: the background is transparent black, so a plain
        /// mean would drag every silhouette edge toward black and fringe the guns.
        /// </summary>
        static Texture2D Downsample(Texture2D src)
        {
            _small ??= new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);
            var s = src.GetPixels();
            var d = new Color[Size * Size];
            for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                float a = 0f; var rgb = Vector3.zero;
                for (var dy = 0; dy < 2; dy++)
                for (var dx = 0; dx < 2; dx++)
                {
                    var p = s[(y * 2 + dy) * Super + (x * 2 + dx)];
                    a += p.a;
                    rgb += new Vector3(p.r, p.g, p.b) * p.a;
                }
                d[y * Size + x] = a > 0.0001f
                    ? new Color(rgb.x / a, rgb.y / a, rgb.z / a, a / 4f)
                    : new Color(0f, 0f, 0f, 0f);
            }
            _small.SetPixels(d);
            _small.Apply(false);
            return _small;
        }

        /// <summary>"FT_nexus-rail-gun" -> "Nexus Rail Gun"; "SpinfusorMk3Visual" -> "Spinfusor Mk3".</summary>
        static string Prettify(string slug)
        {
            var s = slug;
            if (s.StartsWith("FT_", StringComparison.Ordinal)) s = s.Substring(3);
            if (s.EndsWith("Visual", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 6);
            s = s.Replace('-', ' ').Replace('_', ' ');
            var sb = new StringBuilder();
            for (var i = 0; i < s.Length; i++)
            {
                if (i > 0 && char.IsUpper(s[i]) && !char.IsUpper(s[i - 1]) && s[i - 1] != ' ')
                    sb.Append(' ');
                sb.Append(s[i]);
            }
            var words = sb.ToString().Split(' ').Where(w => w.Length > 0)
                          .Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1));
            return string.Join(" ", words);
        }

        static string CategoryFor(string slug, string source)
        {
            if (source == "feel-test") return "donor";
            if (slug.StartsWith("Jetpack", StringComparison.Ordinal) ||
                slug.StartsWith("BenchTest", StringComparison.Ordinal)) return "generated-part";
            return "in-game";
        }

        static string StyleFor(string slug)
        {
            var s = slug.ToLowerInvariant();
            if (s.Contains("rail") || s.Contains("nexus")) return "energy / rail";
            if (s.Contains("mini")) return "rotary / heavy";
            if (s.Contains("sniper")) return "long-range";
            if (s.Contains("launcher") || s.Contains("proj")) return "launcher";
            if (s.Contains("smg") || s.Contains("mp40") || s.Contains("sub-machine")) return "compact / smg";
            if (s.Contains("spinfusor")) return "disc launcher";
            return "industrial sci-fi";
        }

        static string[] PartsFor(string slug)
        {
            var s = slug.ToLowerInvariant();
            if (s.Contains("minigun")) return new[] { "receiver", "rotary barrel", "grip", "ammo housing" };
            if (s.Contains("rail") || s.Contains("nexus")) return new[] { "receiver", "barrel", "energy rails", "stock" };
            if (s.Contains("launcher") || s.Contains("proj") || s.Contains("spinfusor")) return new[] { "receiver", "launch tube", "grip", "muzzle" };
            if (s.Contains("jetpack")) return new[] { "mechanical module", "coil", "tank" };
            return new[] { "receiver", "barrel", "grip", "stock" };
        }

        static string LengthStatus(float length)
        {
            // Most handheld candidates land around 0.65–1.85m in the gauntlet.
            // Anything outside this broad band is retained, but must be reviewed
            // before a Blender kitbash inherits its scale.
            return length < 0.35f || length > 2.5f ? "review" : "ok";
        }

        static string BuildManifest(List<Entry> entries)
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"guns\": [\n");
            for (var i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                sb.Append("    {");
                sb.Append($"\"slug\": {Json(e.Slug)}, ");
                sb.Append($"\"name\": {Json(e.Display)}, ");
                sb.Append($"\"source\": {Json(e.Source)}, ");
                sb.Append($"\"category\": {Json(e.Category)}, ");
                sb.Append($"\"style\": {Json(e.Style)}, ");
                sb.Append($"\"parts\": {JsonArray(e.Parts)}, ");
                sb.Append($"\"scaleStatus\": {Json(e.ScaleStatus)}, ");
                sb.Append($"\"path\": {Json(e.Path)}, ");
                sb.Append($"\"lengthM\": {e.LengthM.ToString("0.###", CultureInfo.InvariantCulture)}, ");
                sb.Append($"\"frames\": {e.Frames}");
                sb.Append(i == entries.Count - 1 ? "}\n" : "},\n");
            }
            sb.Append("  ]\n}\n");
            return sb.ToString();
        }

        static string Json(string s) =>
            "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        static string JsonArray(IEnumerable<string> values) =>
            "[" + string.Join(", ", values.Select(Json)) + "]";
    }
}
