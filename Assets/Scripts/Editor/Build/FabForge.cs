using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Imports curated Fab-export content from ThirdPartyStaging/Fab into
    /// Assets/ThirdParty/Fab: copies the FBX + D/N/AORM texture sets, bakes the
    /// Unreal AORM pack (R=AO, G=roughness, B=metallic) into URP's layout — a
    /// metallic(R)/smoothness(A) map plus a G-channel occlusion map — builds one
    /// URP Lit material per texture set, and wraps each mesh in a static,
    /// mesh-collided prefab with materials mapped by FBX slot name.
    ///
    /// Wave 1 is the ROCK kit (Paradise cliffs + Red Echo mesas) that the
    /// placement pass consumes; building/interior kits extend the same tables.
    /// Deterministic and idempotent (Forge.CreateAsset delete-then-create; texture
    /// bakes overwrite in place).
    /// </summary>
    internal static class FabForge
    {
        const string StagingRoot = "ThirdPartyStaging/Fab";
        const string OutRoot = "Assets/ThirdParty/Fab";

        class TexSet
        {
            public string key;      // material-name fragment to match FBX slots (e.g. "cliff")
            public string dir;      // staging dir holding <name>_D/_N/_AORM.png
            public string name;     // texture base name (T_cliff)
        }

        class Pack
        {
            public string pack;             // staging + output folder name
            public string[] meshes;         // explicit staging-relative FBX paths...
            public string meshDir;          // ...or a dir to scan recursively for *.fbx
            public string excludeRegex;     // scan-mode skip filter (lowercase match)
            public TexSet[] sets;           // explicit sets; null = auto-discover
            public string fallbackKey;      // set used when no slot name matches
        }

        static readonly Pack[] Packs =
        {
            new Pack
            {
                pack = "Paradise_island",
                meshes = new[]
                {
                    "Meshes/rocks/SM_high_cliff_01.fbx",
                    "Meshes/rocks/SM_rock_01.fbx",
                    "Meshes/rocks/SM_rock_02.fbx",
                },
                sets = new[]
                {
                    new TexSet { key = "cliff", dir = "Textures/T_cliff", name = "T_cliff" },
                    new TexSet { key = "rock_01", dir = "Textures/T_rock_01", name = "T_rock_01" },
                    new TexSet { key = "rock_02", dir = "Textures/T_rock_02", name = "T_rock_02" },
                },
                fallbackKey = "cliff",
            },
            new Pack
            {
                pack = "Red_Echo",
                meshes = new[]
                {
                    "Meshes/Rock/SM_rock_01.fbx",
                },
                sets = new[]
                {
                    new TexSet { key = "rock", dir = "Textures/T_rock_01", name = "T_rock_01" },
                    new TexSet { key = "scifi", dir = "Textures/T_rock_scifi", name = "T_rock_scifi" },
                },
                fallbackKey = "rock",
            },
            // ---- Wave 2: full kits, auto-discovered texture sets ----
            new Pack
            {
                pack = "SF_Brutalist_city",
                meshDir = "Meshes",
                excludeRegex = "skysphere|tree|flag|speeder|petal",
                fallbackKey = "trim",
            },
            new Pack
            {
                pack = "Sci-Fi_Flying_Cargo_Ship",
                meshDir = "Meshes",
                excludeRegex = "skysphere|water_plane",
                fallbackKey = "metal",
            },
            new Pack
            {
                pack = "Asteroid_base",
                meshDir = "Meshes",
                excludeRegex = "skysphere|planet|ring",
                fallbackKey = "trim",
            },
            new Pack
            {
                pack = "Scifi_Hideout",
                meshDir = "Meshes",
                excludeRegex = "grass|palm|scanned_tree|jug|vase|plate|recipient|tray|stool|smoke",
                fallbackKey = "props",
            },
        };

        internal static void Run()
        {
            string stagingAbs = Path.Combine(Forge.ProjectRoot, StagingRoot);
            if (!Directory.Exists(stagingAbs))
                throw new InvalidOperationException("[FabForge] staging missing: " + stagingAbs);

            foreach (Pack p in Packs)
                ImportPack(p, stagingAbs);
            AssetDatabase.SaveAssets();
        }

        static void ImportPack(Pack p, string stagingAbs)
        {
            string packStaging = Path.Combine(stagingAbs, p.pack);
            string outDir = OutRoot + "/" + p.pack;
            Forge.EnsureFolder(outDir);
            Forge.EnsureFolder(outDir + "/Textures");
            Forge.EnsureFolder(outDir + "/Meshes");
            Forge.EnsureFolder(outDir + "/Materials");
            Forge.EnsureFolder(outDir + "/Prefabs");

            // ---- textures + materials ----
            TexSet[] sets = p.sets ?? DiscoverSets(packStaging);
            var matBySet = new Dictionary<string, Material>();
            foreach (TexSet set in sets)
            {
                Material m = BuildSetMaterial(p, set, packStaging, outDir);
                if (m != null) matBySet[set.key] = m;
            }
            if (matBySet.Count == 0)
            {
                Debug.LogWarning("[FabForge] " + p.pack + ": no texture sets imported; skipped.");
                return;
            }

            // ---- meshes -> prefabs ----
            foreach (string rel in ResolveMeshes(p, packStaging))
            {
                string src = Path.Combine(packStaging, rel);
                if (!File.Exists(src))
                {
                    Debug.LogWarning("[FabForge] missing mesh " + src);
                    continue;
                }
                string meshOut = outDir + "/Meshes/" + Path.GetFileName(rel);
                File.Copy(src, Path.Combine(Forge.ProjectRoot, meshOut), overwrite: true);
                AssetDatabase.ImportAsset(meshOut, ImportAssetOptions.ForceSynchronousImport);
                ConfigureModel(meshOut);
                BuildPrefab(p, meshOut, outDir, matBySet);
            }
        }

        /// <summary>
        /// Auto-discover texture sets: every Textures/T_x dir holding a T_x_D map
        /// becomes a set keyed "x" (lowercase). FBX slots named MI_x match by
        /// substring in either direction, so MI_trim_01 finds "trim" and
        /// MI_container_blue finds "container".
        /// </summary>
        static TexSet[] DiscoverSets(string packStaging)
        {
            var sets = new List<TexSet>();
            string texRoot = Path.Combine(packStaging, "Textures");
            if (!Directory.Exists(texRoot)) return sets.ToArray();
            foreach (string dirAbs in Directory.GetDirectories(texRoot))
            {
                string dirName = Path.GetFileName(dirAbs);
                // A dir can hold several distinct sets (T_trim/ ships T_trim_01_D
                // AND T_Architecture_trim_01_D), and set base names rarely equal the
                // dir name — enumerate every *_D.* base found.
                var bases = new HashSet<string>();
                foreach (string f in Directory.GetFiles(dirAbs))
                {
                    string fn = Path.GetFileName(f);
                    int idx = fn.IndexOf("_D.", StringComparison.OrdinalIgnoreCase);
                    if (idx > 0) bases.Add(fn.Substring(0, idx));
                }
                foreach (string b in bases)
                {
                    string key = b.ToLowerInvariant();
                    if (key.StartsWith("t_")) key = key.Substring(2);
                    sets.Add(new TexSet { key = key, dir = "Textures/" + dirName, name = b });
                }
            }
            return sets.ToArray();
        }

        static IEnumerable<string> ResolveMeshes(Pack p, string packStaging)
        {
            if (p.meshes != null)
            {
                foreach (string rel in p.meshes) yield return rel;
                yield break;
            }
            if (p.meshDir == null) yield break;
            string root = Path.Combine(packStaging, p.meshDir);
            if (!Directory.Exists(root)) yield break;
            var exclude = p.excludeRegex != null
                ? new System.Text.RegularExpressions.Regex(p.excludeRegex)
                : null;
            var seen = new HashSet<string>();
            foreach (string abs in Directory.GetFiles(root, "*.fbx", SearchOption.AllDirectories))
            {
                string file = Path.GetFileName(abs).ToLowerInvariant();
                if (exclude != null && exclude.IsMatch(file)) continue;
                if (!seen.Add(file)) continue; // duplicate basenames ship in some packs
                yield return Path.Combine(p.meshDir,
                    abs.Substring(root.Length + 1)).Replace('\\', '/');
            }
        }

        /// <summary>Copy D/N/AORM, bake MS + AO conversions, build the URP Lit material.</summary>
        static Material BuildSetMaterial(Pack p, TexSet set, string packStaging, string outDir)
        {
            string setDir = Path.Combine(packStaging, set.dir);
            string d = FindTex(setDir, set.name + "_D");
            string n = FindTex(setDir, set.name + "_N");
            string aorm = FindTex(setDir, set.name + "_AORM");
            if (d == null)
            {
                Debug.LogWarning("[FabForge] " + p.pack + "/" + set.name + ": no albedo; set skipped.");
                return null;
            }

            string texDir = outDir + "/Textures/";
            string dOut = CopyTexture(d, texDir + set.name + "_D.png", sRGB: true, normal: false);
            string nOut = n != null ? CopyTexture(n, texDir + set.name + "_N.png", sRGB: false, normal: true) : null;

            string msOut = null, aoOut = null;
            if (aorm != null)
            {
                Color32[] px = DecodePng(aorm, out int w, out int h);
                if (px != null)
                {
                    var ms = new Color32[px.Length];
                    var ao = new Color32[px.Length];
                    for (int i = 0; i < px.Length; i++)
                    {
                        // AORM: R=AO, G=roughness, B=metallic  ->  URP:
                        // metallic map R=metallic, A=smoothness (1-roughness);
                        // occlusion map read from G.
                        byte smooth = (byte)(255 - px[i].g);
                        ms[i] = new Color32(px[i].b, px[i].b, px[i].b, smooth);
                        ao[i] = new Color32(px[i].r, px[i].r, px[i].r, 255);
                    }
                    msOut = WriteBaked(ms, w, h, texDir + set.name + "_MS.png", sRGB: false);
                    aoOut = WriteBaked(ao, w, h, texDir + set.name + "_AO.png", sRGB: false);
                }
            }

            Shader lit = UnityEngine.Shader.Find(Tarsiege.UrpShaders.Lit);
            if (lit == null) throw new InvalidOperationException("URP Lit shader missing");
            var mat = new Material(lit) { name = "M_Fab_" + p.pack + "_" + set.name };
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dOut));
            if (nOut != null)
            {
                mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(nOut));
                mat.EnableKeyword("_NORMALMAP");
            }
            if (msOut != null)
            {
                mat.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(msOut));
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                mat.SetFloat("_Smoothness", 1f); // map alpha carries the value
            }
            else
            {
                mat.SetFloat("_Metallic", 0f);
                mat.SetFloat("_Smoothness", 0.25f);
            }
            if (aoOut != null)
            {
                mat.SetTexture("_OcclusionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(aoOut));
                mat.EnableKeyword("_OCCLUSIONMAP");
            }
            Forge.CreateAsset(mat, outDir + "/Materials/M_" + set.name + ".mat");
            return AssetDatabase.LoadAssetAtPath<Material>(outDir + "/Materials/M_" + set.name + ".mat");
        }

        static string FindTex(string dir, string baseName)
        {
            if (!Directory.Exists(dir)) return null;
            foreach (string ext in new[] { ".png", ".PNG", ".tga", ".jpg" })
            {
                string path = Path.Combine(dir, baseName + ext);
                if (File.Exists(path)) return path;
            }
            return null;
        }

        static string CopyTexture(string srcAbs, string assetPath, bool sRGB, bool normal)
        {
            File.Copy(srcAbs, Path.Combine(Forge.ProjectRoot, assetPath), overwrite: true);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(assetPath) is TextureImporter ti)
            {
                ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                ti.sRGBTexture = sRGB;
                ti.mipmapEnabled = true;
                ti.streamingMipmaps = true;
                ti.maxTextureSize = 4096;
                ti.SaveAndReimport();
            }
            return assetPath;
        }

        static Color32[] DecodePng(string absPath, out int w, out int h)
        {
            w = h = 0;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!tex.LoadImage(File.ReadAllBytes(absPath), markNonReadable: false))
                {
                    Debug.LogWarning("[FabForge] could not decode " + absPath);
                    return null;
                }
                w = tex.width;
                h = tex.height;
                return tex.GetPixels32();
            }
            finally { UnityEngine.Object.DestroyImmediate(tex); }
        }

        static string WriteBaked(Color32[] px, int w, int h, string assetPath, bool sRGB)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels32(px);
            tex.Apply();
            Forge.WritePngAndImport(assetPath, tex);
            UnityEngine.Object.DestroyImmediate(tex);
            if (AssetImporter.GetAtPath(assetPath) is TextureImporter ti)
            {
                ti.sRGBTexture = sRGB;
                ti.streamingMipmaps = true;
                ti.maxTextureSize = 4096;
                ti.SaveAndReimport();
            }
            return assetPath;
        }

        static void ConfigureModel(string assetPath)
        {
            if (!(AssetImporter.GetAtPath(assetPath) is ModelImporter mi)) return;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.animationType = ModelImporterAnimationType.None;
            mi.importAnimation = false;
            mi.isReadable = false;
            mi.SaveAndReimport();
        }

        /// <summary>
        /// Static, collidable prefab with slot-name-mapped URP materials. Packs that
        /// ship authored _LODn sub-objects get a wired LODGroup: without one, Unity
        /// draws EVERY LOD copy stacked (the hero cliffs rendered 583k tris where
        /// LOD0's 311k suffice) and always at full detail regardless of distance.
        /// Colliders only ever come from LOD0/unsuffixed geometry — collision on a
        /// lower LOD copy is a duplicate shell PhysX walks for nothing.
        /// </summary>
        static void BuildPrefab(Pack p, string meshAssetPath, string outDir,
                                Dictionary<string, Material> matBySet)
        {
            var srcGo = AssetDatabase.LoadAssetAtPath<GameObject>(meshAssetPath);
            if (srcGo == null)
            {
                Debug.LogWarning("[FabForge] import produced no GameObject for " + meshAssetPath);
                return;
            }
            GameObject inst = UnityEngine.Object.Instantiate(srcGo);
            try
            {
                inst.name = Path.GetFileNameWithoutExtension(meshAssetPath);
                var lodRegex = new System.Text.RegularExpressions.Regex(
                    @"_LOD(\d)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var byLevel = new SortedDictionary<int, List<Renderer>>();

                foreach (var r in inst.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        string slot = mats[i] != null ? mats[i].name.ToLowerInvariant() : "";
                        if (slot.StartsWith("mi_")) slot = slot.Substring(3);
                        // Longest matching key wins so "rock_scifi" beats "rock".
                        Material mapped = null;
                        int best = -1;
                        foreach (var kv in matBySet)
                            if ((slot.Contains(kv.Key) || kv.Key.Contains(slot)) &&
                                kv.Key.Length > best)
                            { mapped = kv.Value; best = kv.Key.Length; }
                        if (mapped == null) matBySet.TryGetValue(p.fallbackKey, out mapped);
                        if (mapped != null) mats[i] = mapped;
                    }
                    r.sharedMaterials = mats;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

                    var match = lodRegex.Match(r.gameObject.name);
                    int level = match.Success ? int.Parse(match.Groups[1].Value) : 0;
                    if (!byLevel.TryGetValue(level, out var list))
                        byLevel[level] = list = new List<Renderer>();
                    list.Add(r);

                    var mf = r.GetComponent<MeshFilter>();
                    if (level == 0 && mf != null && mf.sharedMesh != null &&
                        r.GetComponent<MeshCollider>() == null)
                    {
                        var mc = r.gameObject.AddComponent<MeshCollider>();
                        mc.sharedMesh = mf.sharedMesh;
                    }
                    GameObjectUtility.SetStaticEditorFlags(r.gameObject,
                        StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic |
                        StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ContributeGI);
                }

                if (byLevel.Count > 1) WireLodGroup(inst, byLevel);

                string prefabPath = outDir + "/Prefabs/" + inst.name + ".prefab";
                PrefabUtility.SaveAsPrefabAsset(inst, prefabPath, out bool ok);
                if (ok) Forge.Ok(prefabPath);
                else Debug.LogWarning("[FabForge] failed prefab save " + prefabPath);
            }
            finally { UnityEngine.Object.DestroyImmediate(inst); }
        }

        /// <summary>
        /// Screen-relative switch heights tuned for hero-scale rocks: full detail
        /// until the piece drops under ~25% of screen height, mid until ~8%, last
        /// authored LOD down to 1%, then cull. A 200 m cliff crosses 25% around
        /// ~700 m out and never reaches the cull band from inside the valley, so
        /// skylines persist while close-range vertex load falls to the authored LOD0.
        /// </summary>
        static void WireLodGroup(GameObject root, SortedDictionary<int, List<Renderer>> byLevel)
        {
            float[] heights = { 0.25f, 0.08f, 0.03f, 0.01f };
            var lods = new List<LOD>();
            int index = 0;
            foreach (var kv in byLevel)
            {
                float h = index < byLevel.Count - 1
                    ? heights[Mathf.Min(index, heights.Length - 2)]
                    : 0.01f; // last level: keep until 1% then cull
                lods.Add(new LOD(h, kv.Value.ToArray()));
                index++;
            }
            var group = root.GetComponent<LODGroup>();
            if (group == null) group = root.AddComponent<LODGroup>();
            group.fadeMode = LODFadeMode.CrossFade;
            group.animateCrossFading = true;
            group.SetLODs(lods.ToArray());
            group.RecalculateBounds();
        }
    }
}
