using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Places the Fab hero rocks into the sandbox scene: Paradise pinnacle cliffs
    /// (94x128x125 m, scaled 1.2-1.8x -> 150-230 m) anchoring the valley rims and
    /// skylines, Red Echo mesa slabs (40 m) in clusters flanking the primary
    /// routes as cover / jump features. Deliberately DENSE and LARGE per art
    /// direction: hero pieces over 100 m, clusters not singles, nothing under
    /// 10 m, compositions verified from player-level bookmark captures rather
    /// than editor top-down.
    ///
    /// Deterministic (fixed seed), idempotent (deletes + rebuilds the HeroRocks
    /// root), terrain-conforming (bases sunk 8-18% so silhouettes ground).
    /// Also raises Terrain.basemapDistance so distant hills keep their splat
    /// detail instead of collapsing into the low-res clay-colored basemap.
    /// </summary>
    internal static class HeroRockForge
    {
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";
        const string CliffPrefab = "Assets/ThirdParty/Fab/Paradise_island/Prefabs/SM_high_cliff_01.prefab";
        const string MesaPrefab = "Assets/ThirdParty/Fab/Red_Echo/Prefabs/SM_rock_01.prefab";
        const string RootName = "HeroRocks";
        const float BasemapDistance = 2500f;

        // Alpha->Beta base frame (mirrors SceneForge.Frame/ScreenshotTool).
        static readonly Vector2 SiteA = new Vector2(900f, 1000f);
        static readonly Vector2 SiteB = new Vector2(3200f, 3100f);
        static readonly Vector2 Fwd = (SiteB - SiteA).normalized;
        static readonly Vector2 Right = new Vector2(Fwd.y, -Fwd.x);

        static Vector2 At(float rightOff, float fwdOff) => SiteA + Right * rightOff + Fwd * fwdOff;

        class Placement
        {
            public string prefab;
            public Vector2 xz;       // world XZ
            public float scale;      // uniform multiplier
            public float yaw;        // degrees
            public float pitch;      // degrees off-vertical (X)
            public float roll;       // degrees off-vertical (Z)
            public float sink01;     // fraction of height buried
        }

        static List<Placement> Build()
        {
            var list = new List<Placement>();
            var rng = new System.Random(7331);
            float Jit(float r) => (float)(rng.NextDouble() * 2.0 - 1.0) * r;

            // ---- skyline cliffs along both valley rims (visible from vista/base_wide).
            // Lateral rim offsets ~+-450-650 m off the A->B axis, spread down-valley.
            // Wider rhythm (every ~430 m, alternating rims skip beats) + strong size
            // variance + a few degrees off-vertical so no two silhouettes repeat.
            float[] fwdSteps = { 150f, 580f, 1010f, 1440f, 1870f, 2300f, 2730f };
            int beat = 0;
            foreach (float f in fwdSteps)
            {
                if (beat++ % 3 != 2)
                    list.Add(new Placement { prefab = CliffPrefab, xz = At(-560f + Jit(120f), f + Jit(150f)),
                        scale = 1.15f + (float)rng.NextDouble() * 1.05f, yaw = Jit(180f),
                        pitch = Jit(7f), roll = Jit(7f), sink01 = 0.14f });
                if (beat % 4 != 1)
                    list.Add(new Placement { prefab = CliffPrefab, xz = At(600f + Jit(120f), f + Jit(150f)),
                        scale = 1.15f + (float)rng.NextDouble() * 1.05f, yaw = Jit(180f),
                        pitch = Jit(7f), roll = Jit(7f), sink01 = 0.14f });
            }
            // ---- backdrop cliffs behind each base (frames base_wide / vista shots).
            list.Add(new Placement { prefab = CliffPrefab, xz = At(-160f, -420f), scale = 1.7f, yaw = 25f, sink01 = 0.12f });
            list.Add(new Placement { prefab = CliffPrefab, xz = At(180f, -520f), scale = 1.45f, yaw = -70f, sink01 = 0.15f });
            list.Add(new Placement { prefab = CliffPrefab, xz = At(120f, 3480f), scale = 1.65f, yaw = 140f, sink01 = 0.12f });
            list.Add(new Placement { prefab = CliffPrefab, xz = At(-220f, 3560f), scale = 1.4f, yaw = -30f, sink01 = 0.15f });

            // ---- midfield landmark cluster: twin cliffs framing the route at the
            // valley midpoint, offset so the ski line stays open.
            list.Add(new Placement { prefab = CliffPrefab, xz = At(-300f, 1500f), scale = 1.55f, yaw = 60f, sink01 = 0.10f });
            list.Add(new Placement { prefab = CliffPrefab, xz = At(330f, 1650f), scale = 1.5f, yaw = -115f, sink01 = 0.10f });

            // ---- mesa clusters flanking the primary route (cover + jump features).
            // Sparser, spread-out slab groups with big size variance and real lean:
            // wider lateral offsets, looser inner spread, 2-3 per group.
            float[][] clusters =
            {
                new[] { -130f, 320f }, new[] { 160f, 620f },
                new[] { -170f, 980f }, new[] { 120f, 1340f },
                new[] { -110f, 1720f }, new[] { 180f, 2080f },
                new[] { -150f, 2440f }, new[] { 130f, 2820f },
            };
            foreach (float[] c in clusters)
            {
                int n = 2 + rng.Next(2); // 2-3 slabs, breathing room
                for (int i = 0; i < n; i++)
                {
                    list.Add(new Placement
                    {
                        prefab = MesaPrefab,
                        xz = At(c[0] + Jit(85f), c[1] + Jit(110f)),
                        scale = 0.9f + (float)rng.NextDouble() * 1.9f,
                        yaw = Jit(180f),
                        pitch = Jit(13f), roll = Jit(13f),
                        sink01 = 0.14f + (float)rng.NextDouble() * 0.12f,
                    });
                }
            }
            return list;
        }

        internal static void Run()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath)
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null)
                throw new InvalidOperationException("[HeroRockForge] no active terrain");
            terrain.basemapDistance = BasemapDistance;
            EditorUtility.SetDirty(terrain);

            GameObject old = GameObject.Find(RootName);
            if (old != null) UnityEngine.Object.DestroyImmediate(old);
            var root = new GameObject(RootName);
            var rootStatic = StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic |
                             StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ContributeGI;

            int i = 0, placed = 0;
            foreach (Placement p in Build())
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(p.prefab);
                if (prefab == null)
                {
                    Debug.LogWarning("[HeroRockForge] missing prefab " + p.prefab);
                    continue;
                }
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                go.name = System.IO.Path.GetFileNameWithoutExtension(p.prefab) + "_" + i++;
                go.transform.SetParent(root.transform, true);
                go.transform.localScale = Vector3.one * p.scale;

                // measure scaled height to compute the sink
                var b = new Bounds(Vector3.zero, Vector3.zero);
                bool first = true;
                foreach (var r in go.GetComponentsInChildren<Renderer>())
                {
                    if (first) { b = r.bounds; first = false; }
                    else b.Encapsulate(r.bounds);
                }
                float height = Mathf.Max(b.size.y, 1f) * p.scale;

                float y = terrain.SampleHeight(new Vector3(p.xz.x, 0f, p.xz.y)) +
                          terrain.transform.position.y - height * p.sink01;
                go.transform.position = new Vector3(p.xz.x, y, p.xz.y);
                go.transform.rotation = Quaternion.Euler(p.pitch, p.yaw, p.roll);
                foreach (var tr in go.GetComponentsInChildren<Transform>(true))
                    GameObjectUtility.SetStaticEditorFlags(tr.gameObject, rootStatic);
                placed++;
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Forge.Ok("HeroRocks: " + placed + " pieces placed, basemapDistance=" + BasemapDistance);
        }
    }
}
