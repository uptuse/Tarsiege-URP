using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Rebuilds FX_Explosion_S/M/L as the Broadside-style layered explosion
    /// (reference study: Artifacts/reference/broadside-pat6/ANALYSIS.md):
    /// ① Flash — anamorphic starburst core (star_burst bake), ② Filaments —
    /// electric tendril shell eroding rim-in (Tarsiege/FilamentErode),
    /// ③ Tendrils — stretched radial ropes, ④ Shockwave — warm Vefects disc on
    /// the hit plane (two back-to-back copies; the ring mesh is single-sided),
    /// ⑤ Sparks, ⑥ Smoke — scene-lit neutral puffs, ⑦ GlowDecal — fading warm
    /// scorch via DecalProjector. Ownership split with the runtime: THIS forge
    /// owns structure, materials, textures and renderer modes;
    /// ExplosionVfxController owns timings, curves and colors (it rewrites
    /// module settings on Configure, so anything tuned here in those modules is
    /// deliberately provisional).
    ///
    /// Chained from the tail of PrefabForge.Run (the wipe rule) right after
    /// VfxSwapForge.Run — PrefabForge rebuilds the FX prefabs from primitives on
    /// every run, so this forge must re-apply or its output silently dies.
    /// Pooled-FX contract: the root (FxAutoReturn, audio, controller, name) and
    /// the Light child survive; every particle system is play-on-awake,
    /// non-looping, StopAction.None, with FIXED random seeds so FxGauntlet
    /// captures are byte-reproducible. WarFX is a gitignored refetchable pack:
    /// every WarFX texture lookup degrades to a baked texture with a warning,
    /// never a throw. Vefects is committed and may be relied on.
    /// </summary>
    internal static class ExplosionFxForge
    {
        const string FxDir = "Assets/Resources/Prefabs/FX/";
        const string MatDir = "Assets/Materials/";
        const string BakedTexDir = "Assets/ThirdParty/Textures/VFX/";
        const string WarFxRoot = "Assets/JMO Assets";
        const string VFX_SW = "Assets/Vefects/Easy Shockwaves VFX URP/VFX/";

        class SizeClass
        {
            public string fx;          // prefab name under Resources/Prefabs/FX
            public float scale;        // matches ExplosionVfxController.ApplyProfile
            public string shockwave;   // Vefects white ring prefab (project path)
            public string distortion;  // Vefects distortion twin
            public float shockScale;   // measured Vefects multipliers (see VfxSwapForge note)
            public float decalSize;    // metres across
            public Tarsiege.ExplosionVfxController.Scale controllerScale;
            public int styleIndex;
            public float aftermath = 1f;
        }

        static readonly SizeClass[] Sizes =
        {
            new SizeClass { fx = "FX_Explosion_S", scale = 0.62f,
                shockwave = VFX_SW + "Shockwaves/Particles/VFX_Shockwave_01_White_Small_500ms.prefab",
                distortion = VFX_SW + "Shockwaves Distortion/Particles/VFX_Shockwave_01_Distortion_Small_500ms.prefab",
                shockScale = 3f, decalSize = 2.2f,
                controllerScale = Tarsiege.ExplosionVfxController.Scale.Small },
            new SizeClass { fx = "FX_Explosion_M", scale = 1f,
                shockwave = VFX_SW + "Shockwaves/Particles/VFX_Shockwave_01_White_500ms.prefab",
                distortion = VFX_SW + "Shockwaves Distortion/Particles/VFX_Shockwave_01_Distortion_500ms.prefab",
                shockScale = 5f, decalSize = 3.6f,
                controllerScale = Tarsiege.ExplosionVfxController.Scale.Medium },
            new SizeClass { fx = "FX_Explosion_L", scale = 1.55f,
                shockwave = VFX_SW + "Shockwaves/Particles/VFX_Shockwave_01_White_Big_500ms.prefab",
                distortion = VFX_SW + "Shockwaves Distortion/Particles/VFX_Shockwave_01_Distortion_Big_500ms.prefab",
                shockScale = 7.5f, decalSize = 5.5f, styleIndex = 1,
                controllerScale = Tarsiege.ExplosionVfxController.Scale.Large },
            new SizeClass { fx = "FX_Explosion_Grenade", scale = 1f,
                shockwave = VFX_SW + "Shockwaves/Particles/VFX_Shockwave_01_White_500ms.prefab",
                distortion = VFX_SW + "Shockwaves Distortion/Particles/VFX_Shockwave_01_Distortion_500ms.prefab",
                shockScale = 5f, decalSize = 3.6f, aftermath = 2.25f,
                controllerScale = Tarsiege.ExplosionVfxController.Scale.Medium },
            new SizeClass { fx = "FX_Explosion_Mortar", scale = 6.8f,
                shockwave = VFX_SW + "Shockwaves/Particles/VFX_Shockwave_01_White_Big_500ms.prefab",
                distortion = VFX_SW + "Shockwaves Distortion/Particles/VFX_Shockwave_01_Distortion_Big_500ms.prefab",
                shockScale = 32f, decalSize = 24f, styleIndex = 1, aftermath = 1.35f,
                controllerScale = Tarsiege.ExplosionVfxController.Scale.Mortar },
        };

        internal static void Run()
        {
            EnsureDerivedPrefab("FX_Explosion_Grenade", "FX_Explosion_M");
            EnsureDerivedPrefab("FX_Explosion_Mortar", "FX_Explosion_L");
            Material flashMat = ParticleMat("M_ExplosionFlash", "star_burst", null, additive: true);
            Material tendrilMat = ParticleMat("M_ExplosionTendril", "spark", null, additive: true);
            Material ringMat = ParticleMat("M_ExplosionRing", "boom_ring", null, additive: true);
            Material sparkMat = ParticleMat("M_ExplosionSpark", "spark",
                "WFX_T_Sparks Metal A8", additive: true);
            Material decalMat = ScorchDecalMat();

            var shellMats = new Material[4];
            var smokeMats = new Material[4];
            var chunkMats = new Material[4];
            for (int i = 0; i < 4; i++)
            {
                shellMats[i] = CombustionSmokeMat(i, shell: true);
                smokeMats[i] = CombustionSmokeMat(i, shell: false);
                chunkMats[i] = ParticleMat("M_ExplosionChunk_" + i,
                    "shard_" + i, null, additive: false);
            }
            Material arcsMat = FilamentMat(0);

            int done = 0;
            foreach (SizeClass size in Sizes)
                if (Build(size, flashMat, shellMats, arcsMat, tendrilMat,
                        ringMat, sparkMat, smokeMats, chunkMats, decalMat))
                    done++;

            // Style variants off the same template (M size), one prefab per
            // non-default style — the differentiation reel the owner reviews.
            int variants = 0;
            SizeClass medium = Sizes[1];
            for (int i = 1; i < Tarsiege.ExplosionVfxController.Styles.Length; i++)
                if (BuildVariant(i, Tarsiege.ExplosionVfxController.Styles[i].name,
                        medium, flashMat, shellMats, arcsMat, tendrilMat,
                        ringMat, sparkMat, smokeMats, chunkMats, decalMat))
                    variants++;

            AssetDatabase.SaveAssets();
            Forge.Ok("ExplosionFx: " + done + "/" + Sizes.Length + " rebuilt, " +
                     variants + " style variants");
        }

        static bool Build(SizeClass size, Material flashMat, Material[] billowMats,
            Material arcsMat, Material tendrilMat, Material ringMat,
            Material sparkMat, Material[] smokeMats, Material[] chunkMats,
            Material decalMat)
        {
            string fxPath = FxDir + size.fx + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(fxPath) == null)
            {
                Debug.LogWarning("[ExplosionFx] missing FX prefab " + fxPath);
                return false;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(fxPath);
            try
            {
                // Same idempotence rule as VfxSwapForge: children WITHOUT a Light die
                // (old swap payloads AND this forge's previous layers together); the
                // Light child survives for the controller's pulse.
                var kill = new List<GameObject>();
                foreach (Transform c in root.transform)
                    if (c.GetComponentInChildren<Light>(true) == null) kill.Add(c.gameObject);
                foreach (var k in kill) UnityEngine.Object.DestroyImmediate(k);
                foreach (var ps in root.GetComponents<ParticleSystem>())
                    UnityEngine.Object.DestroyImmediate(ps);

                var controller = root.GetComponent<Tarsiege.ExplosionVfxController>();
                if (controller == null)
                    controller = root.AddComponent<Tarsiege.ExplosionVfxController>();
                // Production weapon-class mapping: plasma/disc impacts retain the
                // cool Ion family; mortar/bomb scale uses the heavier Solar family.
                controller.styleIndex = size.styleIndex;
                controller.aftermathDurationMultiplier = size.aftermath;
                controller.Configure(size.controllerScale);

                AddLayers(root, size, flashMat, billowMats, arcsMat, tendrilMat,
                    ringMat, sparkMat, smokeMats, chunkMats, decalMat);
                SeedDeterministically(root);

                PrefabUtility.SaveAsPrefabAsset(root, fxPath, out bool ok);
                if (ok) Forge.Ok(size.fx + " <- layered explosion (variant silhouettes + debris)");
                return ok;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static void EnsureDerivedPrefab(string name, string source)
        {
            string destination = FxDir + name + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(destination) != null) return;
            if (!AssetDatabase.CopyAsset(FxDir + source + ".prefab", destination))
                throw new InvalidOperationException(
                    "[ExplosionFx] could not derive " + name + " from " + source);
            AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);
        }

        /// <summary>The template body: the seven layers, shared by the S/M/L
        /// rebuilds and the style-variant prefabs.</summary>
        static void AddLayers(GameObject root, SizeClass size, Material flashMat,
            Material[] billowMats, Material arcsMat, Material tendrilMat,
            Material ringMat, Material sparkMat, Material[] smokeMats,
            Material[] chunkMats, Material decalMat)
        {
            float s = size.scale;

            // ① Core flash: one big starburst billboard + two small companions.
            var flash = Layer(root, "Flash", flashMat,
                burst: 3, life: 0.07f, speed: 0f, particleSize: 3.5f * s,
                render: ParticleSystemRenderMode.Billboard);

            // ② Colored billow shell (owner: smoke billows, NOT energy) — the
            // shaded billow texture tinted by the style family at runtime.
            for (int i = 0; i < billowMats.Length; i++)
            {
                var filaments = Layer(root, "Filaments_" + (char)('A' + i), billowMats[i],
                    burst: 4, life: 0.20f, speed: 3.2f * s, particleSize: 2.5f * s,
                    render: ParticleSystemRenderMode.Billboard);
                var fShape = filaments.shape;
                fShape.enabled = true;
                fShape.shapeType = ParticleSystemShapeType.Sphere;
                fShape.radius = 0.5f * s;
                fShape.radiusThickness = 0.2f;
            }

            // ②b Arcs: the electricity, back by owner request — SUBTLE. A few
            // small eroding filament sprites crackling inside the billow shell
            // (additive FilamentErode material, low count, short life).
            Layer(root, "Arcs", arcsMat,
                burst: 5, life: 0.14f, speed: 3f * s, particleSize: 1.4f * s,
                render: ParticleSystemRenderMode.Billboard);

            // ③ Tendrils: fast stretched ropes carrying the spiky silhouette.
            var tendrils = Layer(root, "Tendrils", tendrilMat,
                burst: 24, life: 0.15f, speed: 16f * s, particleSize: 0.35f * s,
                render: ParticleSystemRenderMode.Stretch);

            // ④ Shockwave disc on the hit plane. Prefab +Z is the outward hit
            // normal (ImpactPresentation passes LookRotation(normal)); the Vefects
            // ring lies in local XZ with its face along +Y, so X+90 lays it onto
            // the surface. Single-sided by design: from behind, the camera-facing
            // SonicRing carries the boom (a mirrored twin was tried and read as
            // giant grey arcs from below).
            VefectsChild(root, "Shockwave", size.shockwave,
                new Vector3(90f, 0f, 0f), size.shockScale);
            VefectsChild(root, "ShockwaveDistortion", size.distortion,
                new Vector3(90f, 0f, 0f), size.shockScale);

            // ④b The clear camera-facing sonic ring (controller sizes it).
            Layer(root, "SonicRing", ringMat,
                burst: 1, life: 0.35f, speed: 0f, particleSize: 1f,
                render: ParticleSystemRenderMode.Billboard);

            // ⑤ Sparks: warm ballistic embers (controller retunes).
            Layer(root, "Sparks", sparkMat,
                burst: 12, life: 0.8f, speed: 12f * s, particleSize: 0.08f * s,
                render: ParticleSystemRenderMode.Stretch);

            // Low-count irregular plates give ordnance a physical breakup layer.
            // Four distinct silhouettes prevent the repeated-card look.
            for (int i = 0; i < chunkMats.Length; i++)
                Layer(root, "Chunks_" + (char)('A' + i), chunkMats[i],
                    burst: 1, life: 0.75f, speed: 10f * s, particleSize: 0.28f * s,
                    render: ParticleSystemRenderMode.Stretch);

            // ⑥a Colored wash: the instant family-tinted low-alpha mist that
            // fills the space with the blast (reference 5518). Controller tints.
            var wash = Layer(root, "SmokeWash", smokeMats[0],
                burst: 3, life: 0.45f, speed: 2f * s, particleSize: 6f * s,
                render: ParticleSystemRenderMode.Billboard);

            // ⑥b Smoke: four genuinely different neutral lobe silhouettes.
            for (int i = 0; i < smokeMats.Length; i++)
                Layer(root, "Smoke_" + (char)('A' + i), smokeMats[i],
                    burst: 5, life: 2.2f, speed: 1.5f * s, particleSize: 2f * s,
                    render: ParticleSystemRenderMode.Billboard);

            // ⑦ Residual glow decal projecting back into the hit surface.
            if (decalMat != null)
            {
                var decalGo = new GameObject("GlowDecal");
                decalGo.transform.SetParent(root.transform, false);
                decalGo.transform.localPosition = new Vector3(0f, 0f, 0.05f);
                // Prefab +Z points OUT of the surface; the projector projects
                // along its own +Z, so flip it to look back into the wall/ground.
                decalGo.transform.localEulerAngles = new Vector3(0f, 180f, 0f);
                var proj = decalGo.AddComponent<DecalProjector>();
                proj.material = decalMat;
                proj.size = new Vector3(size.decalSize, size.decalSize, 1.2f);
                proj.pivot = new Vector3(0f, 0f, 0.5f);
                proj.fadeFactor = 1f;
            }

        }

        /// <summary>
        /// Style-variant review prefab (FX_Explosion_M_&lt;Style&gt;): same
        /// 7-layer template, controller styleIndex baked, built fresh (these
        /// have no legacy prefab to load). Weapons can adopt one later by
        /// referencing its name — the FxUtil name contract already covers it.
        /// </summary>
        static bool BuildVariant(int styleIndex, string styleName, SizeClass size,
            Material flashMat, Material[] billowMats, Material arcsMat,
            Material tendrilMat, Material ringMat, Material sparkMat,
            Material[] smokeMats, Material[] chunkMats, Material decalMat)
        {
            string fxName = size.fx + "_" + styleName;
            var root = new GameObject(fxName);
            try
            {
                root.AddComponent<Tarsiege.FxAutoReturn>().lifetime = 3.2f;
                var controller = root.AddComponent<Tarsiege.ExplosionVfxController>();
                controller.styleIndex = styleIndex;

                var light = new GameObject("Light");
                light.transform.SetParent(root.transform, false);
                light.transform.localPosition = new Vector3(0f, 0f, 0.5f);
                var l = light.AddComponent<Light>();
                l.type = LightType.Point;
                l.intensity = 500f;
                l.range = 12f;
                l.shadows = LightShadows.None;

                AddLayers(root, size, flashMat, billowMats, arcsMat, tendrilMat,
                    ringMat, sparkMat, smokeMats, chunkMats, decalMat);
                SeedDeterministically(root);

                PrefabUtility.SaveAsPrefabAsset(root, FxDir + fxName + ".prefab",
                    out bool ok);
                if (ok) Forge.Ok(fxName + " <- style variant");
                return ok;
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        // ------------------------------------------------------------------ layers

        static ParticleSystem Layer(GameObject root, string name, Material mat,
            int burst, float life, float speed, float particleSize,
            ParticleSystemRenderMode render)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            var ps = go.AddComponent<ParticleSystem>();

            var main = ps.main;
            main.duration = Mathf.Max(0.5f, life);
            main.loop = false;
            main.playOnAwake = true;
            main.stopAction = ParticleSystemStopAction.None;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.7f, life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.5f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(particleSize * 0.6f, particleSize);
            main.startColor = Color.white;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 128;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)burst) });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.15f;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = mat;
            renderer.renderMode = render;
            if (render == ParticleSystemRenderMode.Stretch)
            {
                renderer.velocityScale = 0.05f;
                renderer.lengthScale = 3f;
            }
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return ps;
        }

        static void VefectsChild(GameObject root, string name, string sourcePath,
            Vector3 euler, float scale)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            if (src == null)
            {
                // The 500ms variants are preferred for punch; fall back to 1s.
                string fallback = sourcePath.Replace("_500ms", "_1s");
                src = AssetDatabase.LoadAssetAtPath<GameObject>(fallback);
                if (src == null)
                {
                    Debug.LogWarning("[ExplosionFx] missing Vefects source " + sourcePath);
                    return;
                }
            }

            var payload = (GameObject)PrefabUtility.InstantiatePrefab(src);
            PrefabUtility.UnpackPrefabInstance(payload, PrefabUnpackMode.Completely,
                InteractionMode.AutomatedAction);
            payload.name = name;
            payload.transform.SetParent(root.transform, false);
            payload.transform.localPosition = Vector3.zero;
            payload.transform.localEulerAngles = euler;
            payload.transform.localScale = Vector3.one * scale;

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
                if (r != null)
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        /// <summary>
        /// Fixed per-system seeds (name hash) so two forge runs produce identical
        /// prefabs and two FxGauntlet captures produce identical frames.
        /// </summary>
        static void SeedDeterministically(GameObject root)
        {
            foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true))
            {
                ps.useAutoRandomSeed = false;
                uint seed = 2166136261u;
                string key = ps.gameObject.name;
                for (int i = 0; i < key.Length; i++)
                    seed = (seed ^ key[i]) * 16777619u;
                ps.randomSeed = seed == 0 ? 1u : seed;
            }
        }

        // --------------------------------------------------------------- materials

        /// <summary>Additive particle material on Tarsiege/TeamParticle, with an
        /// optional WarFX texture upgrade over the baked fallback.</summary>
        static Material ParticleMat(string matName, string bakedTex, string warFxTex,
            bool additive)
        {
            Shader shader = Shader.Find("Tarsiege/TeamParticle");
            if (shader == null) shader = UrpShaders.Find(UrpShaders.ParticlesUnlit);
            if (shader == null)
                throw new InvalidOperationException("[ExplosionFx] no particle shader found.");
            var mat = new Material(shader) { name = matName };
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", additive
                ? (float)UnityEngine.Rendering.BlendMode.One
                : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

            Texture2D tex = FindWarFxTexture(warFxTex);
            if (tex == null)
                tex = AssetDatabase.LoadAssetAtPath<Texture2D>(BakedTexDir + bakedTex + ".png");
            if (tex != null && mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            return Forge.CreateAsset(mat, MatDir + matName + ".mat");
        }

        static Material FilamentMat(int variant)
        {
            Shader shader = Shader.Find("Tarsiege/FilamentErode");
            if (shader == null)
                throw new InvalidOperationException(
                    "[ExplosionFx] Tarsiege/FilamentErode shader not found.");
            string matName = "M_ExplosionFilament_" + variant;
            var mat = new Material(shader) { name = matName };
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(
                BakedTexDir + "filament_ball_" + variant + ".png");
            if (tex != null) mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", Color.white);
            // Iter 1: 4 read as grey smoke at 12 m against the daylight exposure;
            // 9 puts the ropes into bloom range like the reference shell.
            mat.SetFloat("_EmissionBoost", 2.6f);
            return Forge.CreateAsset(mat, MatDir + matName + ".mat");
        }

        /// <summary>Premultiplied temperature/density smoke. The shell uses the
        /// same physical material at a higher heat fraction; the long tail keeps
        /// only a faint transmitted-color fringe before resolving to soot.</summary>
        static Material CombustionSmokeMat(int variant, bool shell)
        {
            Shader shader = Shader.Find("Tarsiege/CombustionSmoke");
            if (shader == null)
                throw new InvalidOperationException("[ExplosionFx] combustion smoke shader missing.");
            string matName = shell
                ? "M_ExplosionCombustion_" + variant
                : "M_ExplosionSmoke_Lit_" + variant;
            var mat = new Material(shader) { name = matName };
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetColor("_SootColor", shell
                ? new Color(0.105f, 0.094f, 0.078f, 1f)
                : new Color(0.115f, 0.108f, 0.098f, 1f));
            mat.SetFloat("_Heat", shell ? 0.40f : 0.055f);
            mat.SetFloat("_EmissionBoost", shell ? 0.88f : 0.12f);
            mat.SetFloat("_EdgeHeat", shell ? 1.45f : 0.28f);
            mat.SetFloat("_CoreHeat", shell ? 0.34f : 0.05f);
            mat.SetFloat("_AmbientFloor", shell ? 0.18f : 0.16f);
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(
                BakedTexDir + "billow_" + variant + ".png");
            if (tex == null)
                tex = AssetDatabase.LoadAssetAtPath<Texture2D>(BakedTexDir + "smoke_puff.png");
            if (tex != null) mat.SetTexture("_BaseMap", tex);
            return Forge.CreateAsset(mat, MatDir + matName + ".mat");
        }

        static Material ScorchDecalMat()
        {
            Shader decal = UrpShaders.Find(UrpShaders.Decal);
            if (decal == null)
            {
                Debug.LogWarning("[ExplosionFx] Decal shader not found; GlowDecal skipped.");
                return null;
            }
            var mat = new Material(decal) { name = "D_ScorchGlow" };
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(BakedTexDir + "scorch_glow.png");
            if (tex != null)
            {
                // URP's bundled decal graph exposes "Base_Map"; Lit-style shaders
                // use "_BaseMap" (same drift DecalAtlasBaker handles).
                if (mat.HasProperty("Base_Map")) mat.SetTexture("Base_Map", tex);
                else if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            }
            if (mat.HasProperty("_DecalBlend")) mat.SetFloat("_DecalBlend", 0.9f);
            MaterialForge.Validate(mat);
            return Forge.CreateAsset(mat, MatDir + "D_ScorchGlow.mat");
        }

        static Texture2D FindWarFxTexture(string texName)
        {
            if (string.IsNullOrEmpty(texName)) return null;
            if (!AssetDatabase.IsValidFolder(WarFxRoot))
            {
                Debug.LogWarning("[ExplosionFx] WarFX pack absent (" + WarFxRoot +
                    ") — degrading '" + texName + "' to baked texture.");
                return null;
            }
            string[] guids = AssetDatabase.FindAssets(texName + " t:Texture2D",
                new[] { WarFxRoot });
            if (guids.Length == 0)
            {
                Debug.LogWarning("[ExplosionFx] WarFX texture '" + texName +
                    "' not found — degrading to baked texture.");
                return null;
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(
                AssetDatabase.GUIDToAssetPath(guids[0]));
        }
    }
}
