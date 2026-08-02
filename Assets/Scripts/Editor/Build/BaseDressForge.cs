using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Dresses both bases with the SF_Brutalist_city kit: corner watch towers on
    /// the wall ring, entrance pillars, roof vents/pipes on the bunker, approach
    /// lamps, flanking structures, and a LARGE background skyline behind each
    /// base — per art direction, denser and taller than instinct so a base reads
    /// as a place rather than a lone bunker. Every piece is auto-scaled from its
    /// own bounds to an authored target height and sunk slightly for ground
    /// contact. Deterministic, idempotent (rebuilds the BaseDress root), scene
    /// saved at the end.
    /// </summary>
    internal static class BaseDressForge
    {
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";
        const string Kit = "Assets/ThirdParty/Fab/SF_Brutalist_city/Prefabs/";
        const string RootName = "BaseDress";

        static readonly Vector2 SiteA = new Vector2(900f, 1000f);
        static readonly Vector2 SiteB = new Vector2(3200f, 3100f);

        class Piece
        {
            public string prefab;       // kit prefab basename
            public Vector2 local;       // (right, fwd) offset in base frame
            public float targetHeight;  // meters after scaling
            public float yawLocal;      // yaw relative to base fwd
            public float sink = 0.25f;
        }

        // One base's dressing in its local frame (+fwd = toward the enemy base).
        static readonly Piece[] Dressing =
        {
            // Corner watch towers on the wall ring diagonals.
            new Piece { prefab = "SM_circular_tower_01", local = new Vector2(-70f, -62f), targetHeight = 26f },
            new Piece { prefab = "SM_circular_tower_02", local = new Vector2(72f, -58f), targetHeight = 30f },
            new Piece { prefab = "SM_circular_tower_03", local = new Vector2(-68f, 64f), targetHeight = 24f },
            new Piece { prefab = "SM_circular_tower_04", local = new Vector2(70f, 66f), targetHeight = 28f },
            // (No gate arch: both kit gate pieces are authored lying flat and read
            // as barriers when height-normalized; the forged door + forcefield
            // already own the entrance.)
            // Roof clutter: vents + pipes on/behind the bunker hall.
            new Piece { prefab = "SM_pipe_01", local = new Vector2(-18f, 26f), targetHeight = 7f, yawLocal = 15f },
            new Piece { prefab = "SM_pipe_03", local = new Vector2(20f, 30f), targetHeight = 9f, yawLocal = -40f },
            new Piece { prefab = "SM_pipe_05", local = new Vector2(2f, 38f), targetHeight = 6f, yawLocal = 90f },
            // (Floor lamps cut: like the gate pieces they're authored flat and
            // height-normalizing turns them into runway slabs; the emissive base
            // trims already carry the approach lighting.)
            // Flanking structures beside the wall ring: the base gains a skyline.
            new Piece { prefab = "SM_building_06", local = new Vector2(-126f, 8f), targetHeight = 34f, yawLocal = 90f },
            new Piece { prefab = "SM_building_01", local = new Vector2(128f, -6f), targetHeight = 30f, yawLocal = -90f },
            new Piece { prefab = "SM_building_small_01", local = new Vector2(118f, 58f), targetHeight = 16f, yawLocal = 180f },
            // LARGE background skyline behind the base (away from the valley).
            new Piece { prefab = "SM_background_building_01", local = new Vector2(-95f, -215f), targetHeight = 66f },
            new Piece { prefab = "SM_background_building_02", local = new Vector2(-10f, -260f), targetHeight = 84f },
            new Piece { prefab = "SM_background_building_03", local = new Vector2(85f, -225f), targetHeight = 58f },
            new Piece { prefab = "SM_building_tall_01", local = new Vector2(40f, -185f), targetHeight = 48f },
            new Piece { prefab = "SM_background_building_04", local = new Vector2(-160f, -180f), targetHeight = 44f },
        };

        internal static void Run()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath)
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null) throw new InvalidOperationException("[BaseDressForge] no terrain");

            GameObject old = GameObject.Find(RootName);
            if (old != null) UnityEngine.Object.DestroyImmediate(old);
            var root = new GameObject(RootName);
            var flags = StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic |
                        StaticEditorFlags.ContributeGI;

            int placed = 0;
            placed += DressBase(root, terrain, SiteA, (SiteB - SiteA).normalized, "Alpha", flags);
            placed += DressBase(root, terrain, SiteB, (SiteA - SiteB).normalized, "Beta", flags);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Forge.Ok("BaseDress: " + placed + " pieces across both bases");
        }

        static int DressBase(GameObject root, Terrain terrain, Vector2 site, Vector2 fwd,
                             string label, StaticEditorFlags flags)
        {
            Vector2 right = new Vector2(fwd.y, -fwd.x);
            float baseYaw = Mathf.Atan2(fwd.x, fwd.y) * Mathf.Rad2Deg;
            int placed = 0;
            foreach (Piece p in Dressing)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Kit + p.prefab + ".prefab");
                if (prefab == null)
                {
                    Debug.LogWarning("[BaseDressForge] missing " + p.prefab);
                    continue;
                }
                Vector2 xz = site + right * p.local.x + fwd * p.local.y;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                go.name = label + "_" + p.prefab + "_" + placed;
                go.transform.SetParent(root.transform, true);

                // measure & scale to target height
                var rs = go.GetComponentsInChildren<Renderer>();
                Bounds b = rs.Length > 0 ? rs[0].bounds : new Bounds(Vector3.zero, Vector3.one);
                for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
                float h = Mathf.Max(b.size.y, 0.01f);
                float s = p.targetHeight / h;
                go.transform.localScale = Vector3.one * s;

                float y = terrain.SampleHeight(new Vector3(xz.x, 0f, xz.y)) +
                          terrain.transform.position.y - p.sink;
                go.transform.position = new Vector3(xz.x, y, xz.y);
                go.transform.rotation = Quaternion.Euler(0f, baseYaw + p.yawLocal, 0f);

                foreach (var tr in go.GetComponentsInChildren<Transform>(true))
                    GameObjectUtility.SetStaticEditorFlags(tr.gameObject, flags);
                // Solid collision for gameplay-scale pieces.
                foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
                    if (mf.GetComponent<MeshCollider>() == null && mf.sharedMesh != null)
                    {
                        var mc = mf.gameObject.AddComponent<MeshCollider>();
                        mc.sharedMesh = mf.sharedMesh;
                    }
                placed++;
            }
            return placed;
        }
    }
}
