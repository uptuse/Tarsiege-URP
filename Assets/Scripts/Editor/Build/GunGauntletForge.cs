using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Feel-test gauntlet for externally sourced guns. Where WeaponImportForge only
    /// TRIAGES a download (measure + licence, no gameplay wiring), this forge makes
    /// every staged gun actually holdable: it copies the model and its texture set out
    /// of ThirdPartyStaging/Weapons, builds URP Lit materials from the loose Sketchfab
    /// texture naming (baseColor/albedo/diffuse, normal, metallicRoughness/ORM packs,
    /// emissive), imports whatever animation clips the file carries into a generated
    /// AnimatorController (default idle loop + a "Fire" trigger state when a clip looks
    /// like a shot), and emits a grip-normalised prefab (long axis rotated to +Z-muzzle
    /// weapon space, scaled to a per-gun target length, MuzzleVisual marker at the bore)
    /// under a Resources folder. GunFeelTestDirector then injects those prefabs into the
    /// live viewmodel sockets at runtime — nothing here touches the character prefabs,
    /// the weapon registry, or the simulation content tables, because the whole batch is
    /// disposable: the user shoots each one and culls.
    ///
    /// Everything lands under Assets/ThirdParty/Weapons (gitignored): recipe committed,
    /// binaries reproducible from staging.
    /// </summary>
    internal static class GunGauntletForge
    {
        const string StagingRoot = "ThirdPartyStaging/Weapons";
        const string DestRoot = "Assets/ThirdParty/Weapons";
        const string PrefabRoot = DestRoot + "/_FeelTest/Resources/FeelTestGuns";
        const string ReportPath = "FEELTEST_GUNS.md";

        /// <summary>
        /// Tarsiege runs bigger than real-world scale: the Terraformer body measures
        /// ~2.5 m and the stock viewmodels 0.9–1.5 m (spinfusor ~1.5 m diagonal), so
        /// real-world gun lengths read "quite small" in hand — the user flagged
        /// exactly that on the first pass. The per-gun Length table keeps real-world
        /// PROPORTIONS between guns; this factor lifts them all into world scale.
        /// </summary>
        const float WorldScale = 1.45f;

        /// <summary>
        /// One row per gun in the gauntlet. length = target longest-axis metres for a
        /// held weapon of that silhouette; preEuler fixes models whose authored axes
        /// defeat the long-axis auto-rotation; flipZ turns a gun found facing the
        /// shooter. Overrides get filled in from the visual pass, not guessed harder.
        /// </summary>
        sealed class Gun
        {
            public string Slug;
            public string Display;
            public float Length = 0.9f;
            public Vector3 PreEuler = Vector3.zero;
            public bool FlipZ;
            public float Roll;
            public float GripBack = 0.30f;   // fraction of length behind the origin
            public float BarrelY = 0.04f;    // barrel line height above the grip

            public Gun(string slug, string display, float length)
            {
                Slug = slug; Display = display; Length = length;
            }
        }

        static readonly Gun[] Guns =
        {
            new Gun("sci-fi-plasma-gun-manny-ruiz", "Sci-Fi Plasma Gun (Manny Ruiz)", 0.55f)
            {
                FlipZ = true,
                Roll = 180f,
            },
            new Gun("sci-fi-gun", "Sci-Fi Gun", 0.9f),
            new Gun("sci-fi-gun-2", "Sci-Fi Gun II", 0.9f),
            new Gun("sci-fi-gun-3", "Sci-Fi Gun III", 0.9f),
            new Gun("amk-48-lazer-gun", "AMK-48 Lazer", 0.95f),
            new Gun("futuristic-sub-machine-gun", "Futuristic SMG", 0.65f),
            new Gun("rifle-gun", "Rifle (TSR)", 1.15f),
            new Gun("sci-fi-m254-gun-high-poly", "M254", 1.1f),
            new Gun("glorious-blaze-krm", "Glorious Blaze KRM", 0.95f),
            new Gun("vesper-burst-fire-machine-gun-marine-edition", "Vesper Burst", 1.0f),
            new Gun("renegade-rail-gun", "Renegade Rail Gun", 1.25f),
            new Gun("nexus-rail-gun", "Nexus Rail Gun", 1.25f),
            new Gun("viperfang-blaster-gun", "Viperfang Blaster", 0.8f),
            new Gun("sci-fi-fusion-plasma-gun", "Fusion Plasma Gun", 1.0f),
            new Gun("gun-fs-9-cranium", "FS-9 Cranium", 0.9f),
            new Gun("free-fire-cobra-mp40-gun", "Cobra MP40", 0.75f),
            new Gun("taitanfall2-gun", "Titanfall-style Rifle", 0.95f),
            new Gun("rail-gun", "Rail Gun", 1.25f),
            new Gun("gun-repulzer", "Repulzer", 0.85f),
            new Gun("sci-fi-weapon-gameready-gun-rifle", "Game-Ready Sci-Fi Rifle", 0.95f),
            new Gun("launcher-x", "Launcher X", 1.1f),
            new Gun("bloodsport-gun", "Bloodsport", 0.95f),
            new Gun("tech-gun", "Tech Gun", 0.9f),
            new Gun("gun12", "Gun 12", 0.9f),
            new Gun("retro-proj", "Retro Projector", 0.85f),
            new Gun("minigun-m-134", "Minigun M-134", 1.05f),
            // Survivors of the previous triage batch that are actually guns.
            new Gun("heavy-assault-rifle", "Heavy Assault Rifle", 1.05f),
            new Gun("jawbone-scifi-submachine-gun-game-model-study", "Jawbone SMG", 0.7f),
            new Gun("sci-fi-sniper-rifle", "Sci-Fi Sniper (TSR)", 1.3f),
            new Gun("scifi-futuristic-gun-weapon-3d-model", "Scifi Futuristic Gun", 0.9f),
            new Gun("semi-sci-fi-assault-rifle-free", "Semi Sci-Fi AR", 0.95f),
        };

        // ---------------------------------------------------------------- entry point

        [MenuItem("Let Gravity Wait/Weapons/Forge Feel-Test Gun Gauntlet")]
        internal static void RunFromMenu() => Run();

        internal static void Run()
        {
            string stagingAbs = Path.Combine(Forge.ProjectRoot, StagingRoot);
            if (!Directory.Exists(stagingAbs))
                throw new InvalidOperationException("[GunGauntlet] staging missing: " + stagingAbs);

            var rows = new List<string>();
            int ok = 0;
            foreach (Gun gun in Guns)
            {
                try
                {
                    string note = Build(gun, stagingAbs);
                    rows.Add(note);
                    if (!note.Contains("SKIPPED")) ok++;
                }
                catch (Exception e)
                {
                    rows.Add($"| {gun.Slug} | — | — | — | FAILED: {e.Message} |");
                    Debug.LogError("[GunGauntlet] " + gun.Slug + ": " + e);
                }
            }

            WriteReport(rows);
            AssetDatabase.SaveAssets();
            Debug.Log($"[GunGauntlet] {ok}/{Guns.Length} guns forged -> {PrefabRoot}");
        }

        // ------------------------------------------------------------------- per gun

        static string Build(Gun gun, string stagingAbs)
        {
            string gunStaging = Path.Combine(stagingAbs, gun.Slug);
            if (!Directory.Exists(gunStaging))
                return $"| {gun.Slug} | — | — | — | SKIPPED: not staged |";

            string modelSrc = PickModel(gunStaging);
            if (modelSrc == null)
                return $"| {gun.Slug} | — | — | — | SKIPPED: no importable model |";

            string outDir = DestRoot + "/" + gun.Slug;
            Forge.EnsureFolder(outDir);
            Forge.EnsureFolder(outDir + "/Textures");

            // ---- model ----
            string modelOut = outDir + "/" + Path.GetFileName(modelSrc);
            File.Copy(modelSrc, Forge.ToAbsolute(modelOut), overwrite: true);
            AssetDatabase.ImportAsset(modelOut, ImportAssetOptions.ForceSynchronousImport);
            ConfigureModel(modelOut);

            // ---- textures ----
            Dictionary<string, TexSet> sets = ImportTextures(gunStaging, outDir);
            var materials = new Dictionary<string, Material>();
            foreach (var kv in sets)
            {
                Material m = BuildMaterial(gun, kv.Value, outDir);
                if (m != null) materials[kv.Key] = m;
            }

            // ---- animation ----
            AnimationClip[] clips = AssetDatabase.LoadAllAssetsAtPath(modelOut)
                .OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal))
                .ToArray();
            AnimatorController controller = clips.Length > 0
                ? BuildController(gun, clips, outDir, out string defaultState, out string fireState)
                : NullController(out defaultState, out fireState);

            // ---- prefab ----
            int tris = BuildPrefab(gun, modelOut, materials, controller,
                                   clips, defaultState, fireState);

            string anims = clips.Length == 0 ? "none"
                : string.Join(", ", clips.Select(c => c.name));
            return $"| {gun.Slug} | {Path.GetFileName(modelSrc)} | {materials.Count} | "
                 + $"{tris:N0} | {anims} |";
        }

        static AnimatorController NullController(out string defaultState, out string fireState)
        {
            defaultState = ""; fireState = "";
            return null;
        }

        /// <summary>
        /// fbx > obj > dae, Blender-converted output first (staging pre-pass converts
        /// .blend/.glb to converted/<slug>.fbx precisely so Unity never needs Blender).
        /// Shortest path wins inside a rank so top-level models beat LOD siblings.
        /// </summary>
        static string PickModel(string gunStaging)
        {
            string[] ranked = { ".fbx", ".obj", ".dae" };
            foreach (string ext in ranked)
            {
                string hit = Directory
                    .GetFiles(gunStaging, "*" + ext, SearchOption.AllDirectories)
                    .Where(p => !p.EndsWith(".orig", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(p => p.Contains("/converted/") || p.Contains("\\converted\\"))
                    .ThenBy(p => p.Length)
                    .FirstOrDefault();
                if (hit != null) return hit;
            }
            return null;
        }

        static void ConfigureModel(string assetPath)
        {
            if (!(AssetImporter.GetAtPath(assetPath) is ModelImporter mi)) return;

            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.importCameras = false;
            mi.importLights = false;
            mi.useFileScale = true;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.CalculateMikk;
            mi.isReadable = false;

            // Animation: keep whatever the file carries, and loop every clip — the
            // feel test parks on states, so a one-shot authored clip should cycle.
            mi.animationType = ModelImporterAnimationType.Generic;
            mi.importAnimation = true;
            ModelImporterClipAnimation[] defaults = mi.defaultClipAnimations;
            if (defaults != null && defaults.Length > 0)
            {
                foreach (ModelImporterClipAnimation c in defaults) c.loopTime = true;
                mi.clipAnimations = defaults;
            }
            mi.SaveAndReimport();
        }

        // ------------------------------------------------------------------ textures

        sealed class TexSet
        {
            public string Key;
            public string Base, Normal, PackedMR, Metal, Rough, Gloss, AO, Emissive;
            public long BaseBytes;
        }

        enum Channel { Skip, Base, PlainBase, Normal, PackedMR, Metal, Rough, Gloss, AO, Emissive }

        /// <summary>
        /// Sweep every image in the staged gun folder, classify by filename, group into
        /// sets, and import the winners under <outDir>/Textures. The dedicated
        /// textures/ download beats a same-named copy from inside the source archive
        /// (Sketchfab's texture download is the full-resolution one).
        /// </summary>
        static Dictionary<string, TexSet> ImportTextures(string gunStaging, string outDir)
        {
            var sets = new Dictionary<string, TexSet>();
            var chosen = new Dictionary<string, string>(); // out name -> src abs

            IEnumerable<string> images = Directory
                .GetFiles(gunStaging, "*.*", SearchOption.AllDirectories)
                .Where(f =>
                {
                    string e = Path.GetExtension(f).ToLowerInvariant();
                    return e is ".png" or ".jpg" or ".jpeg" or ".tga";
                })
                // textures/ dir first so it wins name collisions.
                .OrderByDescending(f => f.Replace('\\', '/').Contains("/textures/"));

            // Two passes: suffixed/keyword channels first, PlainBase candidates after —
            // a plain "<gun>.jpg" only becomes an albedo when the download shipped no
            // real one (single-texture OBJ guns), never alongside proper sets.
            var plains = new List<string>();
            foreach (string src in images)
            {
                string name = Path.GetFileNameWithoutExtension(src);
                Channel ch = ClassifyChannel(name, out string key);
                if (ch == Channel.Skip) continue;
                if (ch == Channel.PlainBase) { plains.Add(src); continue; }

                if (!sets.TryGetValue(key, out TexSet set))
                    sets[key] = set = new TexSet { Key = key };

                long bytes = new FileInfo(src).Length;
                string outName = Sanitize(name) + Path.GetExtension(src).ToLowerInvariant();
                string assetPath = outDir + "/Textures/" + outName;

                bool take = ch switch
                {
                    Channel.Base => set.Base == null || bytes > set.BaseBytes,
                    Channel.Normal => set.Normal == null,
                    Channel.PackedMR => set.PackedMR == null,
                    Channel.Metal => set.Metal == null,
                    Channel.Rough => set.Rough == null,
                    Channel.Gloss => set.Gloss == null,
                    Channel.AO => set.AO == null,
                    Channel.Emissive => set.Emissive == null,
                    _ => false,
                };
                if (!take) continue;

                chosen[assetPath] = src;
                switch (ch)
                {
                    case Channel.Base: set.Base = assetPath; set.BaseBytes = bytes; break;
                    case Channel.Normal: set.Normal = assetPath; break;
                    case Channel.PackedMR: set.PackedMR = assetPath; break;
                    case Channel.Metal: set.Metal = assetPath; break;
                    case Channel.Rough: set.Rough = assetPath; break;
                    case Channel.Gloss: set.Gloss = assetPath; break;
                    case Channel.AO: set.AO = assetPath; break;
                    case Channel.Emissive: set.Emissive = assetPath; break;
                }
            }

            // Drop base-less sets; without an albedo there is nothing to anchor a
            // material to, and stray normal/rough singles just make noise.
            foreach (string k in sets.Keys.Where(k => sets[k].Base == null).ToList())
                sets.Remove(k);

            if (sets.Count == 0)
            {
                foreach (string src in plains)
                {
                    ClassifyChannel(Path.GetFileNameWithoutExtension(src), out string key);
                    if (!sets.TryGetValue(key, out TexSet set))
                        sets[key] = set = new TexSet { Key = key };
                    long bytes = new FileInfo(src).Length;
                    if (set.Base != null && bytes <= set.BaseBytes) continue;
                    string assetPath = outDir + "/Textures/"
                        + Sanitize(Path.GetFileNameWithoutExtension(src))
                        + Path.GetExtension(src).ToLowerInvariant();
                    chosen[assetPath] = src;
                    set.Base = assetPath;
                    set.BaseBytes = bytes;
                }
            }

            foreach (var kv in chosen)
            {
                bool referenced = sets.Values.Any(s =>
                    kv.Key == s.Base || kv.Key == s.Normal || kv.Key == s.PackedMR ||
                    kv.Key == s.Metal || kv.Key == s.Rough || kv.Key == s.Gloss ||
                    kv.Key == s.AO || kv.Key == s.Emissive);
                if (!referenced) continue;
                File.Copy(kv.Value, Forge.ToAbsolute(kv.Key), overwrite: true);
                AssetDatabase.ImportAsset(kv.Key, ImportAssetOptions.ForceSynchronousImport);
            }

            foreach (TexSet s in sets.Values)
            {
                ConfigureTexture(s.Base, sRGB: true, normal: false, readable: false);
                ConfigureTexture(s.Normal, sRGB: false, normal: true, readable: false);
                // Channel-packed sources stay readable until the bake pass reads them.
                ConfigureTexture(s.PackedMR, sRGB: false, normal: false, readable: true);
                ConfigureTexture(s.Metal, sRGB: false, normal: false, readable: true);
                ConfigureTexture(s.Rough, sRGB: false, normal: false, readable: true);
                ConfigureTexture(s.Gloss, sRGB: false, normal: false, readable: true);
                ConfigureTexture(s.AO, sRGB: false, normal: false, readable: false);
                ConfigureTexture(s.Emissive, sRGB: true, normal: false, readable: false);
            }
            return sets;
        }

        static void ConfigureTexture(string assetPath, bool sRGB, bool normal, bool readable)
        {
            if (assetPath == null) return;
            if (!(AssetImporter.GetAtPath(assetPath) is TextureImporter ti)) return;
            ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            ti.sRGBTexture = sRGB;
            ti.isReadable = readable;
            ti.mipmapEnabled = true;
            ti.streamingMipmaps = true;
            ti.maxTextureSize = 2048;
            ti.SaveAndReimport();
        }

        /// <summary>
        /// Filename -> texture channel + set key. Suffix checks run on the raw name,
        /// keyword checks on a squashed (alphanumeric-only) form so "Base Color",
        /// "base_color" and "BaseColor" all land together. The set key is what remains
        /// after the channel token is removed — it is matched against the model's
        /// material slot names later.
        /// </summary>
        static Channel ClassifyChannel(string rawName, out string key)
        {
            // Texture-conversion downloads often preserve the original extension in
            // names such as `Weapon_BaseColor.tga.png`. Path.GetFileNameWithoutExtension
            // removes only `.png`; strip the residual image suffix as well so the base,
            // normal, metal, roughness, AO and emissive maps stay in one material set.
            rawName = Regex.Replace(rawName, @"\.(tga|png|jpe?g)$", "",
                                    RegexOptions.IgnoreCase);
            string raw = rawName.ToLowerInvariant();
            string squashed = Squash(raw);
            key = "main";

            string[] skip =
            {
                "preview", "thumb", "screenshot", "render", "icon", "wireframe",
                "uvlayout", "matid", "curvature", "cavity", "height", "displacement",
                "opacity", "alpha", "specular", "reflection", "position",
            };
            if (skip.Any(squashed.Contains)) return Channel.Skip;

            Channel ch;
            string token;
            if (Has(squashed, out token, "metallicroughness", "metalroughness",
                    "roughnessmetallic", "occlusionroughnessmetallic"))
                ch = Channel.PackedMR;
            else if (squashed.EndsWith("orm") || squashed.EndsWith("rma") ||
                     squashed.EndsWith("mra") ||
                     (squashed.EndsWith("arm") && !squashed.Contains("forearm")))
            { ch = Channel.PackedMR; token = squashed.Substring(squashed.Length - 3); }
            else if (Has(squashed, out token, "basecolor", "basecolour", "albedo",
                         "diffuse", "basemap"))
                ch = Channel.Base;
            else if (Has(squashed, out token, "normal", "nrm", "bump"))
                ch = Channel.Normal;
            else if (Has(squashed, out token, "emissive", "emission", "emiss", "glow"))
                ch = Channel.Emissive;
            else if (Has(squashed, out token, "ambientocclusion", "occlusion"))
                ch = Channel.AO;
            else if (squashed.EndsWith("ao"))
            { ch = Channel.AO; token = "ao"; }
            else if (Has(squashed, out token, "roughness", "rough"))
                ch = Channel.Rough;
            else if (Has(squashed, out token, "glossiness", "gloss", "smoothness"))
                ch = Channel.Gloss;
            else if (Has(squashed, out token, "metallic", "metalness", "metal"))
                ch = Channel.Metal;
            else if (raw.EndsWith("_d") || raw.EndsWith("_c") || raw.EndsWith("_col"))
            { ch = Channel.Base; token = ""; }
            else if (raw.EndsWith("_n"))
            { ch = Channel.Normal; token = ""; }
            else if (raw.EndsWith("_e"))
            { ch = Channel.Emissive; token = ""; }
            else if (raw.EndsWith("_ao"))
            { ch = Channel.AO; token = ""; }
            else if (raw.EndsWith("_r"))
            { ch = Channel.Rough; token = ""; }
            else if (raw.EndsWith("_m"))
            { ch = Channel.Metal; token = ""; }
            else if (raw.EndsWith("_g"))
            { ch = Channel.Gloss; token = ""; }
            else if (raw.EndsWith("_s") || raw.EndsWith("_o") || raw.EndsWith("_h"))
            {
                // Specular / opacity / height — nothing URP Lit consumes here, and the
                // first sweep proved a bright "_R" or "_S" mistaken for albedo paints
                // the whole gun white via longest-key slot matching.
                return Channel.Skip;
            }
            else
            {
                // No channel token at all. A plain "<gun>.jpg" is the albedo of a
                // single-material model — but only when the gun has no real, suffixed
                // albedo anywhere. ImportTextures demotes these when proper sets exist.
                key = squashed.Length == 0 ? "main" : squashed;
                return Channel.PlainBase;
            }

            string k = token.Length > 0 ? squashed.Replace(token, "") : Squash(
                raw.Substring(0, raw.LastIndexOf('_') < 0 ? raw.Length : raw.LastIndexOf('_')));
            k = k.Trim('0'); // lone trailing zeroes from "..._0" exports
            key = k.Length == 0 ? "main" : k;
            return ch;
        }

        static bool Has(string squashed, out string token, params string[] candidates)
        {
            foreach (string c in candidates)
                if (squashed.Contains(c)) { token = c; return true; }
            token = "";
            return false;
        }

        static string Squash(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", "");

        static string Sanitize(string s) => Regex.Replace(s, @"[^A-Za-z0-9_\-]", "_");

        // ----------------------------------------------------------------- materials

        static Material BuildMaterial(Gun gun, TexSet set, string outDir)
        {
            Shader lit = Shader.Find(Tarsiege.UrpShaders.Lit);
            if (lit == null) throw new InvalidOperationException("URP Lit shader missing");

            var mat = new Material(lit) { name = "M_FT_" + gun.Slug + "_" + set.Key };
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(set.Base));

            if (set.Normal != null)
            {
                mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(set.Normal));
                mat.EnableKeyword("_NORMALMAP");
            }

            string ms = BakeMetallicSmoothness(set, outDir);
            if (ms != null)
            {
                mat.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(ms));
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                mat.SetFloat("_Smoothness", 1f);
            }
            else
            {
                mat.SetFloat("_Metallic", 0.25f);
                mat.SetFloat("_Smoothness", 0.4f);
            }

            if (set.AO != null)
            {
                mat.SetTexture("_OcclusionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(set.AO));
                mat.EnableKeyword("_OCCLUSIONMAP");
            }

            if (set.Emissive != null)
            {
                mat.SetTexture("_EmissionMap",
                    AssetDatabase.LoadAssetAtPath<Texture2D>(set.Emissive));
                mat.SetColor("_EmissionColor", Color.white * 1.6f);
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }

            return Forge.CreateAsset(mat, outDir + "/M_FT_" + set.Key + ".mat");
        }

        /// <summary>
        /// URP wants metallic in R and smoothness in A of one map. Sources arrive as
        /// glTF metallicRoughness packs (G=roughness, B=metallic), separate
        /// metal/rough/gloss maps, or nothing. Reads the imported (readable) textures
        /// so every format Unity can decode is fair game, then flips them non-readable.
        /// </summary>
        static string BakeMetallicSmoothness(TexSet set, string outDir)
        {
            Texture2D packed = set.PackedMR != null
                ? AssetDatabase.LoadAssetAtPath<Texture2D>(set.PackedMR) : null;
            Texture2D metal = set.Metal != null
                ? AssetDatabase.LoadAssetAtPath<Texture2D>(set.Metal) : null;
            Texture2D rough = set.Rough != null
                ? AssetDatabase.LoadAssetAtPath<Texture2D>(set.Rough) : null;
            Texture2D gloss = set.Gloss != null
                ? AssetDatabase.LoadAssetAtPath<Texture2D>(set.Gloss) : null;

            if (packed == null && metal == null && rough == null && gloss == null)
                return null;

            try
            {
                Color32[] px;
                int w, h;
                // Smoothness is capped: the sandbox has no local reflection probes, so
                // a glossy metal viewmodel mirrors nothing but skybox and reads as a
                // milky chrome blob (the first sweep's white minigun/jawbone).
                const byte SmoothCap = 150;
                if (packed != null && packed.isReadable)
                {
                    w = packed.width; h = packed.height;
                    Color32[] src = packed.GetPixels32();
                    px = new Color32[src.Length];
                    for (int i = 0; i < src.Length; i++)
                        px[i] = new Color32(src[i].b, src[i].b, src[i].b,
                                            (byte)Mathf.Min(SmoothCap, 255 - src[i].g));
                }
                else
                {
                    Texture2D size = metal ?? rough ?? gloss;
                    if (size == null || !size.isReadable) return null;
                    w = size.width; h = size.height;
                    Color32[] m = Readable(metal, w, h);
                    Color32[] r = Readable(rough, w, h);
                    Color32[] g = Readable(gloss, w, h);
                    px = new Color32[w * h];
                    for (int i = 0; i < px.Length; i++)
                    {
                        byte metallic = m != null ? m[i].r : (byte)0;
                        byte smooth = r != null ? (byte)(255 - r[i].r)
                                    : g != null ? g[i].r : (byte)115;
                        px[i] = new Color32(metallic, metallic, metallic,
                                            (byte)Mathf.Min(SmoothCap, smooth));
                    }
                }

                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.SetPixels32(px);
                tex.Apply();
                string path = outDir + "/Textures/Baked_" + set.Key + "_MS.png";
                Forge.WritePngAndImport(path, tex);
                UnityEngine.Object.DestroyImmediate(tex);
                ConfigureTexture(path, sRGB: false, normal: false, readable: false);
                return path;
            }
            finally
            {
                // Bake done: no reason to keep CPU copies of the source channels.
                ConfigureTexture(set.PackedMR, sRGB: false, normal: false, readable: false);
                ConfigureTexture(set.Metal, sRGB: false, normal: false, readable: false);
                ConfigureTexture(set.Rough, sRGB: false, normal: false, readable: false);
                ConfigureTexture(set.Gloss, sRGB: false, normal: false, readable: false);
            }
        }

        static Color32[] Readable(Texture2D t, int w, int h)
        {
            if (t == null || !t.isReadable || t.width != w || t.height != h) return null;
            return t.GetPixels32();
        }

        // ----------------------------------------------------------------- animation

        static AnimatorController BuildController(Gun gun, AnimationClip[] clips,
            string outDir, out string defaultState, out string fireState)
        {
            string path = outDir + "/AC_FT_" + gun.Slug + ".controller";
            AssetDatabase.DeleteAsset(path);
            AnimatorController ac = AnimatorController.CreateAnimatorControllerAtPath(path);
            AnimatorStateMachine sm = ac.layers[0].stateMachine;

            AnimationClip idle = clips.FirstOrDefault(c =>
                    c.name.ToLowerInvariant().Contains("idle"))
                ?? clips.OrderByDescending(c => c.length).First();
            AnimationClip fire = clips.FirstOrDefault(c =>
            {
                string n = c.name.ToLowerInvariant();
                return n.Contains("fire") || n.Contains("shoot") || n.Contains("shot")
                    || n.Contains("attack") || n.Contains("recoil");
            });

            var states = new Dictionary<AnimationClip, AnimatorState>();
            foreach (AnimationClip clip in clips)
                states[clip] = sm.AddState(Sanitize(clip.name));

            sm.defaultState = states[idle];
            defaultState = states[idle].name;
            fireState = "";

            if (fire != null && fire != idle)
            {
                ac.AddParameter(FeelTestGunInfo.FireTrigger,
                    AnimatorControllerParameterType.Trigger);
                AnimatorStateTransition toFire = sm.AddAnyStateTransition(states[fire]);
                toFire.AddCondition(AnimatorConditionMode.If, 0f, FeelTestGunInfo.FireTrigger);
                toFire.duration = 0.02f;
                toFire.canTransitionToSelf = true; // re-trigger on every shot

                AnimatorStateTransition back = states[fire].AddTransition(states[idle]);
                back.hasExitTime = true;
                back.exitTime = 0.98f;
                back.duration = 0.05f;
                fireState = states[fire].name;
            }

            Forge.Ok(path);
            return ac;
        }

        // -------------------------------------------------------------------- prefab

        static int BuildPrefab(Gun gun, string modelPath,
            Dictionary<string, Material> materials, AnimatorController controller,
            AnimationClip[] clips, string defaultState, string fireState)
        {
            var srcGo = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (srcGo == null)
                throw new InvalidOperationException("import produced no GameObject");

            var root = new GameObject("FT_" + gun.Slug);
            int tris = 0;
            try
            {
                GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(srcGo);
                model.name = "Model";
                model.transform.SetParent(root.transform, false);
                model.transform.localEulerAngles = gun.PreEuler;

                tris = RemapMaterials(gun, model, materials);

                // ---- normalise: long axis -> +Z, target length, grip at origin ----
                Bounds b = RendererBounds(root);
                Vector3 size = b.size;
                if (size.x >= size.y && size.x >= size.z)
                    model.transform.localRotation =
                        Quaternion.Euler(0f, -90f, 0f) * model.transform.localRotation;
                else if (size.y >= size.x && size.y >= size.z)
                    model.transform.localRotation =
                        Quaternion.Euler(90f, 0f, 0f) * model.transform.localRotation;
                if (gun.FlipZ)
                    model.transform.localRotation =
                        Quaternion.Euler(0f, 180f, 0f) * model.transform.localRotation;
                if (!Mathf.Approximately(gun.Roll, 0f))
                    model.transform.localRotation =
                        Quaternion.Euler(0f, 0f, gun.Roll) * model.transform.localRotation;

                b = RendererBounds(root);
                float longest = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                if (longest < 0.0001f)
                    throw new InvalidOperationException("degenerate bounds");
                float s = gun.Length * WorldScale / longest;
                model.transform.localScale = Vector3.one * s;

                b = RendererBounds(root);
                Vector3 shift = new Vector3(
                    -b.center.x,
                    gun.BarrelY - b.center.y,
                    -b.min.z - gun.GripBack * gun.Length * WorldScale);
                model.transform.localPosition += shift;

                b = RendererBounds(root);
                var muzzle = new GameObject("MuzzleVisual");
                muzzle.transform.SetParent(root.transform, false);
                muzzle.transform.localPosition = new Vector3(0f, b.center.y, b.max.z);

                if (controller != null)
                {
                    Animator animator = model.GetComponentInChildren<Animator>();
                    if (animator == null) animator = model.AddComponent<Animator>();
                    animator.runtimeAnimatorController = controller;
                    animator.applyRootMotion = false;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }

                FeelTestGunInfo info = root.AddComponent<FeelTestGunInfo>();
                info.slug = gun.Slug;
                info.displayName = gun.Display;
                info.animStates = clips.Select(c => Sanitize(c.name)).ToArray();
                info.defaultState = defaultState;
                info.fireState = fireState;

                Forge.EnsureFolder(PrefabRoot);
                string prefabPath = PrefabRoot + "/FT_" + gun.Slug + ".prefab";
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool okSave);
                if (okSave) Forge.Ok(prefabPath);
                else Debug.LogWarning("[GunGauntlet] failed prefab save " + prefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
            return tris;
        }

        static int RemapMaterials(Gun gun, GameObject model,
                                  Dictionary<string, Material> materials)
        {
            Material fallback = materials.Values
                .OrderByDescending(m =>
                {
                    var t = m.GetTexture("_BaseMap") as Texture2D;
                    return t != null ? (long)t.width * t.height : 0L;
                })
                .FirstOrDefault();
            if (fallback == null)
            {
                Shader lit = Shader.Find(Tarsiege.UrpShaders.Lit);
                var gray = new Material(lit) { name = "M_FT_" + gun.Slug + "_flat" };
                gray.SetColor("_BaseColor", new Color(0.42f, 0.44f, 0.47f));
                gray.SetFloat("_Metallic", 0.35f);
                gray.SetFloat("_Smoothness", 0.45f);
                fallback = Forge.CreateAsset(gray,
                    DestRoot + "/" + gun.Slug + "/M_FT_flat.mat");
            }

            int tris = 0;
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    string slot = Squash(mats[i] != null ? mats[i].name : "");
                    Material mapped = null;
                    int best = -1;
                    foreach (var kv in materials)
                        if ((slot.Contains(kv.Key) || kv.Key.Contains(slot)) &&
                            kv.Key.Length > best)
                        { mapped = kv.Value; best = kv.Key.Length; }
                    mats[i] = mapped != null ? mapped : fallback;
                }
                r.sharedMaterials = mats;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

                var mf = r.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh
                    : r is SkinnedMeshRenderer smr ? smr.sharedMesh : null;
                if (mesh != null)
                    for (int sub = 0; sub < mesh.subMeshCount; sub++)
                        if (mesh.GetTopology(sub) == MeshTopology.Triangles)
                            tris += (int)(mesh.GetIndexCount(sub) / 3);
            }
            return tris;
        }

        /// <summary>
        /// Prefab-local bounds from MESH data, not Renderer.bounds. Renderer bounds
        /// lie at forge time (skinned meshes report authored localBounds, nothing has
        /// rendered yet), which shipped a 1 cm fusion-plasma gun. Each mesh's local
        /// AABB corners go through localToWorldMatrix; the temp root sits at origin
        /// with identity rotation, so world == prefab-local here.
        ///
        /// Scatter rejection: some downloads are exploded parts displays. When a model
        /// has enough parts to judge, parts whose centre sits far from the median
        /// centre (relative to the median part size) are excluded from the bounds so
        /// the grip/scale normalisation anchors on the assembled body.
        /// </summary>
        static Bounds RendererBounds(GameObject root)
        {
            var entries = new List<(Vector3 center, Bounds b)>();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh
                    : r.GetComponent<MeshFilter>() != null ? r.GetComponent<MeshFilter>().sharedMesh
                    : null;
                if (mesh == null) continue;
                Bounds local = mesh.bounds;
                Matrix4x4 m = r.transform.localToWorldMatrix;
                Vector3 min = local.min, max = local.max;
                var world = new Bounds(m.MultiplyPoint3x4(min), Vector3.zero);
                for (int i = 1; i < 8; i++)
                {
                    var c = new Vector3(
                        (i & 1) == 0 ? min.x : max.x,
                        (i & 2) == 0 ? min.y : max.y,
                        (i & 4) == 0 ? min.z : max.z);
                    world.Encapsulate(m.MultiplyPoint3x4(c));
                }
                entries.Add((world.center, world));
            }
            if (entries.Count == 0) return new Bounds(Vector3.zero, Vector3.zero);

            IEnumerable<(Vector3 center, Bounds b)> kept = entries;
            if (entries.Count >= 8)
            {
                Vector3 median = new Vector3(
                    Median(entries.Select(e => e.center.x)),
                    Median(entries.Select(e => e.center.y)),
                    Median(entries.Select(e => e.center.z)));
                float medianSize = Median(entries.Select(e => e.b.size.magnitude));
                float limit = Mathf.Max(medianSize * 6f, 0.05f);
                var inliers = entries.Where(e => (e.center - median).magnitude <= limit).ToList();
                if (inliers.Count >= entries.Count / 2) kept = inliers;
            }

            Bounds outB = kept.First().b;
            foreach (var e in kept) outB.Encapsulate(e.b);
            return outB;
        }

        static float Median(IEnumerable<float> values)
        {
            var list = values.OrderBy(v => v).ToList();
            return list.Count == 0 ? 0f : list[list.Count / 2];
        }

        // -------------------------------------------------------------------- report

        static void WriteReport(List<string> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Feel-test gun gauntlet");
            sb.AppendLine();
            sb.AppendLine("<!-- GENERATED by Tarsiege.EditorBuild.GunGauntletForge -->");
            sb.AppendLine();
            sb.AppendLine("Prefabs in `" + PrefabRoot + "` (gitignored, re-forgeable). " +
                          "In the sandbox: `]`/`[` cycle guns, `\\` stock, `P` steps " +
                          "animation states. The 1P mount is live-tunable and persisted — " +
                          "`-`/`=` forward/back, `↑`/`↓` pitch, `←`/`→` yaw, `,`/`.` roll, " +
                          "`0` reset; hold any of them to sweep. The settled numbers are " +
                          "logged as a pasteable `PreEuler` line for the Gun table above.");
            sb.AppendLine();
            sb.AppendLine("The harness is dev-gated (playtest F0002: its banner leaked " +
                          "into the player HUD): set `TARSIEGE_DEV_HUD=1` (or launch " +
                          "with `-devhud`) or GunFeelTestDirector never spawns.");
            sb.AppendLine();
            sb.AppendLine("| Gun | Model | Materials | Tris | Animations |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (string row in rows) sb.AppendLine(row);
            File.WriteAllText(Path.Combine(Forge.ProjectRoot, ReportPath), sb.ToString());
            Debug.Log("[Forge] OK " + ReportPath);
        }
    }
}
