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
        const string VFX_SW = "Assets/Vefects/Easy Shockwaves VFX URP/VFX/";

        class Swap
        {
            public string fx;        // FX_* prefab name
            public string source;    // project path of the imported effect prefab
            public string distortion; // optional second layer (distortion ring)
            public float scale = 1f;
            public float lifetime = 3f;
            // Pack rings lie in the XZ plane (normal +Y). Spawners that pass a
            // LookRotation want the ring facing +Z instead, so those rows tilt it.
            public Vector3 euler = Vector3.zero;
        }

        static readonly Swap[] Swaps =
        {
            // FX_Explosion_S/M/L are OWNED BY ExplosionFxForge now (the layered
            // Broadside build, chained right after this forge in PrefabForge.Run) —
            // rows here would be overwritten anyway and dual ownership is how the
            // old Flash/Sparks/Smoke children got silently deleted.
            //
            // Scale note (still true for the rows below): the Vefects ring meshes
            // emit at startSize 0.5, so these multipliers are NOT interchangeable
            // with the old WarFX/ParticlePack ones — reusing those (1.2/1.5/1.7)
            // produced ~1 m rings. Measured against a 2 m reference: scale 5 gives
            // an ~11 m ring.
            // Vertical, not flat. A ground-plane ring is edge-on to the chase camera
            // (~3 m up, 6 m back) and effectively invisible to the player who made it;
            // the vertical burst reads from that angle. Base stays 1 — PlayerMotor
            // multiplies by landing force.
            new Swap { fx = "FX_GroundPound",
                source = VFX_SW + "Shockwaves/Particles/VFX_Shockwave_Vertical_01_White_1s.prefab",
                distortion = VFX_SW + "Shockwaves Distortion/Particles/VFX_Shockwave_Vertical_01_Distortion_1s.prefab",
                scale = 1f, lifetime = 2f },
            // Mach ring. The flat Shockwave_01 mesh is single-sided and vanishes when
            // rotated edge-on or viewed from behind, so use the pack's purpose-built
            // Vertical variant at identity rather than tilting the horizontal one.
            new Swap { fx = "FX_SonicBoom",
                source = VFX_SW + "Shockwaves/Particles/VFX_Shockwave_Vertical_01_White_Small_500ms.prefab",
                distortion = VFX_SW + "Shockwaves Distortion/Particles/VFX_Shockwave_Vertical_01_Distortion_Small_500ms.prefab",
                scale = 6f, lifetime = 1f },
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
                // The source is authored for a world-scale rifle showcase. At
                // 1.1 it filled most of the first-person frame and drove exposure
                // dark long enough to hide the projectile and impact. Keep the
                // layered flame shape, but confine it to the actual barrel tip.
                scale = 0.025f, lifetime = 0.11f },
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
                // Strip old visual children. Keep only a DIRECT forged Light child.
                // Testing GetComponentInChildren<Light> here also kept imported Payload
                // roots that happened to contain a light, so every re-forge appended a
                // second complete muzzle flash. That multiplication was the exposure
                // blowout seen in the live first-person reel.
                var kill = new List<GameObject>();
                foreach (Transform c in root.transform)
                    if (c.GetComponent<Light>() == null) kill.Add(c.gameObject);
                foreach (var k in kill) UnityEngine.Object.DestroyImmediate(k);
                foreach (var ps in root.GetComponents<ParticleSystem>())
                    UnityEngine.Object.DestroyImmediate(ps);

                var payload = (GameObject)PrefabUtility.InstantiatePrefab(src);
                PrefabUtility.UnpackPrefabInstance(payload, PrefabUnpackMode.Completely,
                    InteractionMode.AutomatedAction);
                payload.name = "Payload";
                payload.transform.SetParent(root.transform, false);
                payload.transform.localPosition = Vector3.zero;
                payload.transform.localEulerAngles = s.euler;
                payload.transform.localScale = Vector3.one * s.scale;

                StripAndConfigure(payload);
                if (s.fx == "FX_MuzzleFlash")
                {
                    foreach (Light importedLight in payload.GetComponentsInChildren<Light>(true))
                        UnityEngine.Object.DestroyImmediate(importedLight);
                    Light authoredLight = root.GetComponentInChildren<Light>(true);
                    if (authoredLight != null)
                    {
                        // First-person sockets sit only centimetres from the camera.
                        // A showcase-strength point light forces the exposure stack
                        // to crush the entire shot, even when the particle geometry
                        // itself is small. Keep only a tight local glint.
                        authoredLight.intensity = 4f;
                        authoredLight.range = 0.35f;
                    }
                }

                // Optional distortion layer (heat-haze ring alongside the visible shockwave).
                if (!string.IsNullOrEmpty(s.distortion))
                {
                    var distSrc = AssetDatabase.LoadAssetAtPath<GameObject>(s.distortion);
                    if (distSrc != null)
                    {
                        var dist = (GameObject)PrefabUtility.InstantiatePrefab(distSrc);
                        PrefabUtility.UnpackPrefabInstance(dist, PrefabUnpackMode.Completely,
                            InteractionMode.AutomatedAction);
                        dist.name = "Distortion";
                        dist.transform.SetParent(root.transform, false);
                        dist.transform.localPosition = Vector3.zero;
                        dist.transform.localEulerAngles = s.euler;
                        dist.transform.localScale = Vector3.one * s.scale;
                        StripAndConfigure(dist);
                    }
                    else
                        Debug.LogWarning("[VfxSwap] missing distortion source " + s.distortion);
                }

                var ret = root.GetComponent<Tarsiege.FxAutoReturn>();
                if (ret != null)
                    ret.lifetime = s.fx == "FX_MuzzleFlash"
                        ? s.lifetime
                        : Mathf.Max(ret.lifetime, s.lifetime);

                PrefabUtility.SaveAsPrefabAsset(root, fxPath, out bool ok);
                if (ok) Forge.Ok(s.fx + " <- " + System.IO.Path.GetFileNameWithoutExtension(s.source));
                return ok;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static void StripAndConfigure(GameObject payload)
        {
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
        }
    }
}
