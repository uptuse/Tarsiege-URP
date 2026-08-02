using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Replaces heavyweight mesh colliders with smooth decimated proxies, map-wide.
    ///
    /// The problem: imported hero meshes (Fab cliffs/mesas, base dress kits) ship with
    /// MeshColliders pointing at their full render meshes — the sandbox carried 12.9M
    /// collision triangles on the hero rocks alone. Rendering never sees that cost;
    /// PhysX does: every bot line-of-sight ray, ground probe and hitscan walks it, on
    /// the CPU, and the dedicated server inherits all of it with no GPU to hide behind.
    ///
    /// The fix: SCAN prefabs under the configured roots for colliders above budget,
    /// bake one decimated collision proxy per source model (single Blender boot, job
    /// manifest -> Tools/blender/bake_collision_proxies.py), then replace each heavy
    /// prefab's colliders with ONE root MeshCollider holding the proxy. Render meshes
    /// are untouched — the visuals stay byte-identical. Skiing gets smoother, not
    /// rougher: the proxy is still dense at player scale (~2-4% of source, metres-long
    /// triangles) minus the micro-pockets that kicked skiers around.
    ///
    /// Scalable by design: point Roots at any future map kit and re-run. Discovery is
    /// threshold-driven, proxies rebake only when the source model is newer (delete
    /// the _Collision folder to force), and the whole step is idempotent.
    /// </summary>
    internal static class CollisionProxyForge
    {
        /// <summary>Prefab roots swept for heavy colliders. Extend per map/kit.</summary>
        static readonly string[] Roots =
        {
            "Assets/ThirdParty/Fab",
        };

        /// <summary>Colliders at or below this many triangles are left alone.</summary>
        const int TriBudget = 32_000;

        /// <summary>Proxy target: ~2.5% of source, clamped to a sane band.</summary>
        static int ProxyBudget(long sourceTris) =>
            (int)Math.Clamp(sourceTris / 40L, 2_000L, 16_000L);

        const string BlenderScript = "Tools/blender/bake_collision_proxies.py";

        internal static void Run()
        {
            // ---- 1. discover prefabs whose collision exceeds budget ----------------
            var heavy = new List<(string prefabPath, string modelPath, long colTris)>();
            foreach (string root in Roots)
            {
                if (!AssetDatabase.IsValidFolder(root)) continue;
                foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { root }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null) continue;

                    long colTris = 0;
                    string modelPath = null;
                    foreach (var mc in prefab.GetComponentsInChildren<MeshCollider>(true))
                    {
                        if (mc.sharedMesh == null) continue;
                        colTris += TriCount(mc.sharedMesh);
                        string mp = AssetDatabase.GetAssetPath(mc.sharedMesh);
                        if (!string.IsNullOrEmpty(mp) && !mp.EndsWith("_COL.fbx", StringComparison.OrdinalIgnoreCase))
                            modelPath ??= mp;
                    }
                    if (colTris > TriBudget && modelPath != null)
                        heavy.Add((path, modelPath, colTris));
                }
            }

            if (heavy.Count == 0)
            {
                Debug.Log("[CollisionProxy] nothing above budget — all clean.");
                return;
            }

            // ---- 2. bake proxies for every distinct source model (one Blender boot) --
            var jobs = new List<(string src, string outAsset)>();
            foreach (string modelPath in heavy.Select(h => h.modelPath).Distinct())
            {
                string dir = Path.GetDirectoryName(modelPath)!.Replace('\\', '/');
                string name = Path.GetFileNameWithoutExtension(modelPath) + "_COL";
                string outAsset = dir + "/_Collision/" + name + ".fbx";

                string srcAbs = Forge.ToAbsolute(modelPath);
                string outAbs = Forge.ToAbsolute(outAsset);
                if (!File.Exists(outAbs) ||
                    File.GetLastWriteTimeUtc(outAbs) < File.GetLastWriteTimeUtc(srcAbs))
                    jobs.Add((srcAbs, outAsset));
            }

            if (jobs.Count > 0)
            {
                if (!BakeProxies(jobs, heavy)) return; // errors already logged
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                foreach ((_, string outAsset) in jobs) ConfigureProxyImport(outAsset);
            }

            // ---- 3. swap prefab colliders to the proxy -----------------------------
            long before = 0, after = 0;
            var report = new StringBuilder();
            foreach ((string prefabPath, string modelPath, long colTris) in heavy)
            {
                string dir = Path.GetDirectoryName(modelPath)!.Replace('\\', '/');
                string proxyPath = dir + "/_Collision/"
                    + Path.GetFileNameWithoutExtension(modelPath) + "_COL.fbx";
                Mesh proxy = AssetDatabase.LoadAllAssetsAtPath(proxyPath)
                    .OfType<Mesh>().FirstOrDefault();
                if (proxy == null)
                {
                    Debug.LogWarning("[CollisionProxy] no proxy mesh for " + prefabPath
                                     + " (bake failed?) — prefab left unchanged.");
                    continue;
                }

                GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
                try
                {
                    foreach (var mc in root.GetComponentsInChildren<MeshCollider>(true))
                        UnityEngine.Object.DestroyImmediate(mc);
                    var rootCollider = root.AddComponent<MeshCollider>();
                    rootCollider.sharedMesh = proxy;
                    PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }

                long proxyTris = TriCount(proxy);
                before += colTris;
                after += proxyTris;
                report.AppendLine($"  {Path.GetFileNameWithoutExtension(prefabPath)}: " +
                                  $"{colTris:N0} -> {proxyTris:N0} col tris");
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[CollisionProxy] {heavy.Count} prefab(s): {before:N0} -> {after:N0} " +
                      $"collision tris ({(before > 0 ? 100.0 * after / before : 0):0.#}%).\n" + report);
        }

        static long TriCount(Mesh mesh)
        {
            long t = 0;
            for (int s = 0; s < mesh.subMeshCount; s++)
                if (mesh.GetTopology(s) == MeshTopology.Triangles)
                    t += mesh.GetIndexCount(s) / 3;
            return t;
        }

        /// <summary>Proxy FBXs are collision-only: no materials, no renderers kept.</summary>
        static void ConfigureProxyImport(string assetPath)
        {
            if (!(AssetImporter.GetAtPath(assetPath) is ModelImporter mi)) return;
            mi.materialImportMode = ModelImporterMaterialImportMode.None;
            mi.animationType = ModelImporterAnimationType.None;
            mi.importAnimation = false;
            mi.importCameras = false;
            mi.importLights = false;
            mi.isReadable = false;
            mi.SaveAndReimport();
        }

        /// <summary>
        /// One headless Blender run over a job manifest. Absolute-path probing, not
        /// PATH: the editor is launched from the Hub/Finder and does not inherit the
        /// shell profile (same reasoning as WeaponImportForge's 7-Zip probe).
        /// </summary>
        static bool BakeProxies(List<(string src, string outAsset)> jobs,
                                List<(string prefabPath, string modelPath, long colTris)> heavy)
        {
            string blender = new[]
            {
                "/opt/homebrew/bin/blender", "/usr/local/bin/blender",
                "/Applications/Blender.app/Contents/MacOS/Blender",
            }.FirstOrDefault(File.Exists);
            if (blender == null)
            {
                Debug.LogError("[CollisionProxy] no Blender binary found — install Blender " +
                               "or add its path to the probe list.");
                return false;
            }

            long TrisForModel(string modelAssetPath) => heavy
                .Where(h => h.modelPath == modelAssetPath)
                .Select(h => h.colTris).DefaultIfEmpty(0).Max();

            string manifest = Forge.ToAbsolute("Artifacts/collision_proxy_jobs.json");
            Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
            var json = new StringBuilder("[");
            for (int i = 0; i < jobs.Count; i++)
            {
                string srcAssetPath = jobs[i].src.Substring(Forge.ProjectRoot.Length + 1)
                    .Replace('\\', '/');
                int budget = ProxyBudget(TrisForModel(srcAssetPath));
                if (i > 0) json.Append(',');
                json.Append("{\"src\":").Append(Quote(jobs[i].src))
                    .Append(",\"out\":").Append(Quote(Forge.ToAbsolute(jobs[i].outAsset)))
                    .Append(",\"budget\":").Append(budget).Append('}');
            }
            json.Append(']');
            File.WriteAllText(manifest, json.ToString());

            var psi = new System.Diagnostics.ProcessStartInfo(blender)
            {
                Arguments = "--background --python "
                    + Quote(Forge.ToAbsolute(BlenderScript)) + " -- --jobs " + Quote(manifest),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using var p = System.Diagnostics.Process.Start(psi);
            if (p == null)
            {
                Debug.LogError("[CollisionProxy] failed to start Blender.");
                return false;
            }
            string stdout = p.StandardOutput.ReadToEnd();
            string stderr = p.StandardError.ReadToEnd();
            if (!p.WaitForExit(600_000))
            {
                try { p.Kill(); } catch { /* already gone */ }
                Debug.LogError("[CollisionProxy] Blender bake timed out (10 min).");
                return false;
            }

            foreach (string line in stdout.Split('\n'))
                if (line.Contains("[collision_proxy]"))
                    Debug.Log(line.Trim());
            bool anyFail = stdout.Contains("[collision_proxy] FAIL") || p.ExitCode != 0;
            if (anyFail)
                Debug.LogError("[CollisionProxy] bake reported failures (exit "
                               + p.ExitCode + ").\n" + stderr);
            return !anyFail;
        }

        static string Quote(string s) => "\"" + s + "\"";
    }
}
