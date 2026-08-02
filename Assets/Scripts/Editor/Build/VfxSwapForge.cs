using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Swaps the visual payloads of the pooled FX prefabs for Unity Particle Pack
    /// (realistic lit smoke, big fire) and War FX (punchy impacts, muzzle
    /// flashes) effects, keeping the game's own pooling/routing contract: the
    /// root object, its FxAutoReturn/audio components and its name survive; only
    /// the particle children change. Imported effect scripts (auto-destructors,
    /// sound spawners) are stripped — pooled FX must never destroy themselves —
    /// and every particle system is forced to play on enable so pool reuse
    /// replays cleanly. Shield/armor/spinfusor effects stay bespoke.
    /// </summary>
    internal static class VfxSwapForge
    {
        const string FxDir = "Assets/Resources/Prefabs/FX/";
        const string PP = "Assets/UnityTechnologies/ParticlePack/EffectExamples/";
        const string WFX = "Assets/JMO Assets/WarFX/_Effects/";

        class Swap
        {
            public string fx;        // FX_* prefab name
            public string source;    // project path of the imported effect prefab
            public float scale = 1f;
            public float lifetime = 3f;
        }

        static readonly Swap[] Swaps =
        {
            new Swap { fx = "FX_Explosion_L",
                source = PP + "Fire & Explosion Effects/Prefabs/BigExplosion.prefab",
                scale = 1.7f, lifetime = 5f },
            new Swap { fx = "FX_Explosion_M",
                source = PP + "Fire & Explosion Effects/Prefabs/SmallExplosion.prefab",
                scale = 1.5f, lifetime = 4f },
            new Swap { fx = "FX_Explosion_S",
                source = WFX + "Explosions/WFX_Explosion Small.prefab",
                scale = 1.2f, lifetime = 3f },
            new Swap { fx = "FX_Impact_Soil",
                source = WFX + "Bullet Impacts/WFX_BImpact Dirt.prefab",
                scale = 1.3f, lifetime = 2f },
            new Swap { fx = "FX_Impact_Rock",
                source = WFX + "Bullet Impacts/WFX_BImpact Concrete NoCollision.prefab",
                scale = 1.3f, lifetime = 2f },
            new Swap { fx = "FX_Impact",
                source = WFX + "Bullet Impacts/WFX_BImpact Metal.prefab",
                scale = 1.2f, lifetime = 2f },
            new Swap { fx = "FX_MuzzleFlash",
                source = WFX + "MuzzleFlashes/4Planes/WFX_MF 4P RIFLE1.prefab",
                scale = 1.1f, lifetime = 0.5f },
        };

        internal static void Run()
        {
            int done = 0;
            foreach (Swap s in Swaps)
                if (Apply(s)) done++;
            AssetDatabase.SaveAssets();
            Forge.Ok("VfxSwap: " + done + "/" + Swaps.Length + " FX payloads swapped");
        }

        static bool Apply(Swap s)
        {
            string fxPath = FxDir + s.fx + ".prefab";
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(s.source);
            if (src == null)
            {
                Debug.LogWarning("[VfxSwap] missing source " + s.source);
                return false;
            }
            if (AssetDatabase.LoadAssetAtPath<GameObject>(fxPath) == null)
            {
                Debug.LogWarning("[VfxSwap] missing FX prefab " + fxPath);
                return false;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(fxPath);
            try
            {
                // Strip old visual children (audio/light/logic live on the root).
                var kill = new List<GameObject>();
                foreach (Transform c in root.transform) kill.Add(c.gameObject);
                foreach (var k in kill) UnityEngine.Object.DestroyImmediate(k);
                foreach (var ps in root.GetComponents<ParticleSystem>())
                    UnityEngine.Object.DestroyImmediate(ps);

                var payload = (GameObject)PrefabUtility.InstantiatePrefab(src);
                PrefabUtility.UnpackPrefabInstance(payload, PrefabUnpackMode.Completely,
                    InteractionMode.AutomatedAction);
                payload.name = "Payload";
                payload.transform.SetParent(root.transform, false);
                payload.transform.localPosition = Vector3.zero;
                payload.transform.localScale = Vector3.one * s.scale;

                // Pooled FX contract: no self-destruction, no foreign behaviours.
                foreach (var mb in payload.GetComponentsInChildren<MonoBehaviour>(true))
                    if (mb != null) UnityEngine.Object.DestroyImmediate(mb);
                foreach (var col in payload.GetComponentsInChildren<Collider>(true))
                    UnityEngine.Object.DestroyImmediate(col);
                foreach (var rb in payload.GetComponentsInChildren<Rigidbody>(true))
                    UnityEngine.Object.DestroyImmediate(rb);

                foreach (var ps in payload.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = ps.main;
                    main.playOnAwake = true;
                    main.loop = false;
                    main.stopAction = ParticleSystemStopAction.None;
                    var r = ps.GetComponent<ParticleSystemRenderer>();
                    if (r != null) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }

                var ret = root.GetComponent<Tarsiege.FxAutoReturn>();
                if (ret != null) ret.lifetime = Mathf.Max(ret.lifetime, s.lifetime);

                PrefabUtility.SaveAsPrefabAsset(root, fxPath, out bool ok);
                if (ok) Forge.Ok(s.fx + " <- " + System.IO.Path.GetFileNameWithoutExtension(s.source));
                return ok;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }
}
