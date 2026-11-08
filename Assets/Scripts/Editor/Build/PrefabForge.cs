using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Unity.Cinemachine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Builds every runtime-loaded prefab under Assets/Resources/Prefabs/ (player rig,
    /// projectiles, FX, deployables, base objects, vehicles, sandbox props) from the
    /// generated meshes/materials/audio, then runs a reflection-based null-wiring
    /// validation pass + Resources-name resolution pass. Throws on hard failures.
    /// </summary>
    internal static class PrefabForge
    {
        const string Res = "Assets/Resources/";
        const string MeshDir = "Assets/Meshes/";
        const string MatDir = "Assets/Materials/";
        const string ArmorFamilyMatDir =
            "Assets/Content/Weapons/FamilyMaterials/Materials/";
        const string AudioDir = "Assets/Audio/Generated/";
        const string JetHardwareV3Dir = "Assets/Meshes/JetHardwareV3/";
        // Explicit visual-version seam. Runtime motion, particles and emitter
        // ownership remain unchanged on either side of this switch.
        static readonly bool UseApprovedJetHardwareV3 = true;

        // SmokeRunner's reusable drive-through clearance contract. The 8.6 m width
        // covers the Shrike's 8.2 m wing collider with margin; the bay itself keeps
        // 12.6 m clear between its structural walls.
        internal static readonly Vector3 VehicleBayClearHalfExtents =
            new Vector3(4.3f, 2.2f, 1.5f);
        internal static readonly Vector3 VehicleBayTraverseStartLocal =
            new Vector3(0f, 3f, -12f);
        internal static readonly Vector3 VehicleBayTraverseEndLocal =
            new Vector3(0f, 3f, 12f);

        static readonly Dictionary<PrimitiveType, Mesh> PrimitiveCache =
            new Dictionary<PrimitiveType, Mesh>();

        internal static void Run()
        {
            PrimitiveCache.Clear();
            ConfigureJetHardwareV3Importers();
            AestheticForge.ForgeWakePresentation();
            ForgeParticleMaterials();
            ForgeFx();
            ForgeProjectiles();
            ForgePlayer();
            JetpackThrowAnimationForge.Run();

            ForgeDeployables();
            ForgeBaseObjects();
            ForgeVehicles();
            ForgeSandbox();
            ForgeFeatureProps();
            AssignMuzzleFlashes();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Validate();

            // Imported-content re-application, chained INSIDE Run rather than at a
            // call site: this method rebuilds the FX and vehicle prefabs from
            // primitives, so the imported ship hulls and Particle-Pack/War-FX
            // payloads are destroyed on every re-forge. Chaining it in Pipeline.cs
            // alone was not enough — PipelineSteps.Table (the live-editor path)
            // calls PrefabForge.Run directly and silently bypassed it, which is how
            // the FX payloads were lost. Order follows Tools/forge-graph.tsv:
            // ship visuals → VFX swap → exhaust flames.
            ShipVisualForge.Run();
            VfxSwapForge.Run();
            // Layered Broadside explosions AFTER the swap: VfxSwapForge no longer
            // owns FX_Explosion_* (rows removed), ExplosionFxForge does.
            ExplosionFxForge.Run();
            ExhaustFxForge.Run();
            // Same rule for the base objects: ForgeBaseObjects above rebuilds Generator and
            // BaseTurret from primitives, so the imported shield generator and turret rig
            // have to be re-fitted here or they last exactly until the next re-forge.
            BaseVisualForge.Run();

            // Last, because ShipVisualForge clones Vehicle_R35 / Vehicle_Sparrow off
            // the Shrike above and they carry entity policies too. Stamping the §C11
            // policy from the a2 ledger is what stops it being a hand-edit this method
            // destroys on every run (F0053).
            NetworkPolicyForge.Run();
        }

        [MenuItem("Let Gravity Wait/VFX/Forge Projectile Flight FX")]
        internal static void ForgeProjectileFlightFx()
        {
            PrimitiveCache.Clear();
            ForgeProjectiles();
            // ForgeProjectiles recreates the prefab documents. Restore the ledger-owned
            // §C11 policy exactly as the full production pass does at the end of Run.
            NetworkPolicyForge.Run();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Validate();
            Debug.Log("[PrefabForge] Distinct projectile flight FX forged.");
        }

        [MenuItem("Let Gravity Wait/VFX/Forge Weapon Fire Feedback")]
        internal static void ForgeWeaponFireFeedback()
        {
            PrimitiveCache.Clear();
            ForgeParticleMaterials();
            ForgeMuzzleAuxiliaryFx();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[PrefabForge] Weapon muzzle smoke, sparks and ion FX forged.");
        }

        [MenuItem("Let Gravity Wait/Frame Flight/Forge Approved Flight Assembly")]
        internal static void ForgeApprovedProductionJetpack()
        {
            // Targeted production pass: update only the shared jetpack materials,
            // posture asset, generated meshes and Player prefab.
            // This avoids rebuilding unrelated game data, character meshes, vehicles,
            // structures, FX and sandbox content in Run(). Character animation assets
            // are intentionally preserved: their dedicated forge owns the additive
            // throw layer, while this pass keeps its runtime binding on the Player.
            PrimitiveCache.Clear();
            ConfigureJetHardwareV3Importers();
            AestheticForge.ForgeWakePresentation();
            AssetForge.ForgeJetpackPostures();
            ForgeJetpackMaterials();
            ForgePlayer();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[PrefabForge] Approved two-stage X-jet integrated into Player.prefab.");
        }

[MenuItem("Let Gravity Wait/Armor/Wire Hunter Light Into Player")]
        internal static void ForgeHunterLightIntoPlayer()
        {
            // Targeted armor integration: CharacterForge owns the nested body prefab;
            // this refreshes only Player.prefab so ArmorVisualController receives the
            // Gale/Forge control and tattoo-normal maps without rebuilding unrelated
            // vehicles, structures, projectiles, or world content.  Project-wide
            // validation is intentionally not invoked here because it includes
            // independently owned vehicle prefabs.
            PrimitiveCache.Clear();
            ForgePlayer();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[PrefabForge] Human Hunter Light and team PBR maps wired into Player.prefab.");
        }


        [MenuItem("Let Gravity Wait/Frame Flight/Forge Light Turbine Variant")]
        internal static void ForgeLightTurbineVariant()
        {
            const string prefabPath =
                "Assets/Content/MaterialVariants/Wings/Prefabs/Light/" +
                "Wings_Light_Turbine_Field.prefab";

            PrimitiveCache.Clear();
            Forge.EnsureFolder(
                "Assets/Content/MaterialVariants/Wings/Prefabs/Light");

            var container = new GameObject("LightTurbineVariantForgeRoot");
            try
            {
                JetpackRigBuild build = BuildLightTurbineJetpackRig(container);
                GameObject rig = build.binding.rigRoot.gameObject;
                rig.name = "Wings_Light_Turbine_Field";
                rig.transform.localPosition = Vector3.zero;
                rig.transform.localRotation = Quaternion.identity;
                rig.transform.localScale = Vector3.one;
                rig.SetActive(true);
                SwapLightTurbineToFieldMaterials(rig);
                PrefabUtility.SaveAsPrefabAsset(rig, prefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(container);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            MaterialVariantForge.RenderNamedPrefab(
                prefabPath, "Wings_Light_Turbine_Field");
            Debug.Log(
                "[PrefabForge] Built four-pod telescoping Light turbine variant.");
        }

        // ==================================================================== helpers

        static Mesh LoadMesh(string meshName)
        {
            var m = AssetDatabase.LoadAssetAtPath<Mesh>(MeshDir + meshName + ".asset");
            if (m == null)
                throw new InvalidOperationException("[PrefabForge] Missing mesh " + MeshDir + meshName +
                                                    ".asset — run ForgeMeshes first.");
            return m;
        }

        /// <summary>Null-tolerant mesh load for meshes authored by parallel forges.</summary>
        static Mesh TryLoadMesh(string meshName)
        {
            var m = AssetDatabase.LoadAssetAtPath<Mesh>(MeshDir + meshName + ".asset");
            if (m == null)
                Debug.LogWarning("[Forge] Optional mesh missing (fallback used): " +
                                 MeshDir + meshName + ".asset");
            return m;
        }

        static Transform FindDeep(Transform t, string childName)
        {
            for (int i = 0; i < t.childCount; i++)
            {
                Transform c = t.GetChild(i);
                if (c.name == childName) return c;
                Transform found = FindDeep(c, childName);
                if (found != null) return found;
            }
            return null;
        }

        static Material LoadMat(string matName)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MatDir + matName + ".mat");
            if (m == null)
                throw new InvalidOperationException("[PrefabForge] Missing material " + MatDir + matName +
                                                    ".mat — run ForgeMaterials first.");
            return m;
        }

        static Material LoadArmorFamilyMat(string matName)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(
                ArmorFamilyMatDir + matName + ".mat");
            if (m == null)
                throw new InvalidOperationException(
                    "[PrefabForge] Missing armor-family material " +
                    ArmorFamilyMatDir + matName + ".mat.");
            return m;
        }

        static AudioClip LoadClip(string clipName)
        {
            var c = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioDir + clipName + ".wav");
            if (c == null)
                Debug.LogWarning("[Forge] AudioClip missing: " + AudioDir + clipName + ".wav");
            return c;
        }

        static AudioClip LoadClipAtPath(string assetPath)
        {
            var c = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (c == null)
                Debug.LogWarning("[Forge] AudioClip missing: " + assetPath);
            return c;
        }

        static Mesh Primitive(PrimitiveType type)
        {
            if (PrimitiveCache.TryGetValue(type, out Mesh cached) && cached != null)
                return cached;
            GameObject temp = GameObject.CreatePrimitive(type);
            Mesh mesh = temp.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.DestroyImmediate(temp);
            PrimitiveCache[type] = mesh;
            return mesh;
        }

        static GameObject Child(GameObject parent, string childName, Vector3 localPos,
            Vector3? localEuler = null, Vector3? localScale = null)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = localPos;
            if (localEuler.HasValue) go.transform.localEulerAngles = localEuler.Value;
            if (localScale.HasValue) go.transform.localScale = localScale.Value;
            go.layer = parent.layer;
            return go;
        }

        static MeshRenderer AddMesh(GameObject go, Mesh mesh, Material mat)
        {
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return mr;
        }

        static MeshRenderer AddMesh(GameObject go, Mesh mesh, Material[] materials)
        {
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = materials;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return mr;
        }

        static string JetHardwareV3Path(string tier) =>
            JetHardwareV3Dir + "JetHardwareV3_" + tier + ".fbx";

        static Mesh LoadJetHardwareV3Mesh(string tier, string meshName)
        {
            string path = JetHardwareV3Path(tier);
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
                if (asset is Mesh mesh && mesh.name == meshName)
                    return mesh;
            throw new InvalidOperationException(
                "[PrefabForge] Authored jet hardware mesh missing: " +
                path + " :: " + meshName);
        }

        static void ConfigureJetHardwareV3Importers()
        {
            if (!UseApprovedJetHardwareV3) return;
            foreach (string tier in new[] { "Light", "Medium", "Heavy" })
            {
                string path = JetHardwareV3Path(tier);
                if (!(AssetImporter.GetAtPath(path) is ModelImporter importer))
                    throw new InvalidOperationException(
                        "[PrefabForge] Missing authored jet hardware FBX: " + path);
                bool dirty = false;
                if (importer.materialImportMode != ModelImporterMaterialImportMode.None)
                { importer.materialImportMode = ModelImporterMaterialImportMode.None; dirty = true; }
                if (importer.animationType != ModelImporterAnimationType.None)
                { importer.animationType = ModelImporterAnimationType.None; dirty = true; }
                if (importer.importNormals != ModelImporterNormals.Import)
                { importer.importNormals = ModelImporterNormals.Import; dirty = true; }
                if (importer.importTangents != ModelImporterTangents.CalculateMikk)
                { importer.importTangents = ModelImporterTangents.CalculateMikk; dirty = true; }
                if (importer.meshCompression != ModelImporterMeshCompression.Off)
                { importer.meshCompression = ModelImporterMeshCompression.Off; dirty = true; }
                if (importer.importBlendShapes)
                { importer.importBlendShapes = false; dirty = true; }
                if (importer.importCameras)
                { importer.importCameras = false; dirty = true; }
                if (importer.importLights)
                { importer.importLights = false; dirty = true; }
                // The presentation validation suite reads imported triangle/UV data
                // directly. Keep CPU access deterministic for forge-time audits.
                if (!importer.isReadable)
                { importer.isReadable = true; dirty = true; }
                if (!dirty) continue;
                importer.SaveAndReimport();
            }
        }

        static GameObject MeshChild(GameObject parent, string childName, string meshName, string matName,
            Vector3 localPos, Vector3? localEuler = null, Vector3? localScale = null)
        {
            var go = Child(parent, childName, localPos, localEuler, localScale);
            AddMesh(go, LoadMesh(meshName), LoadMat(matName));
            return go;
        }

        static GameObject PrimChild(GameObject parent, string childName, PrimitiveType type, string matName,
            Vector3 localPos, Vector3 localScale, Vector3? localEuler = null)
        {
            var go = Child(parent, childName, localPos, localEuler, localScale);
            AddMesh(go, Primitive(type), LoadMat(matName));
            return go;
        }

        static AudioSource Audio(GameObject go, string clipName, bool loop, bool playOnAwake,
            float spatialBlend = 1f, float volume = 1f, float maxDistance = 250f,
            bool sfxTag = true)
        {
            var src = go.AddComponent<AudioSource>();
            src.clip = LoadClip(clipName);
            src.loop = loop;
            src.playOnAwake = playOnAwake;
            src.spatialBlend = spatialBlend;
            src.volume = volume;
            src.maxDistance = maxDistance;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.dopplerLevel = 0.3f;
            // Every forge-baked source registers on the SFX bucket at runtime, so the
            // SFX volume slider actually reaches weapons/explosions/vehicles/turrets.
            // Sources driven per-spawn by OneShotVariants opt OUT (sfxTag: false):
            // they recompute volume every spawn and fold the slider in themselves.
            if (sfxTag && go.GetComponent<SfxSourceTag>() == null)
                go.AddComponent<SfxSourceTag>();
            return src;
        }

        /// <summary>AudioForge base clip plus its _v1.._v3 variants (quiet on missing variants).</summary>
        static AudioClip[] LoadClipVariants(string clipName)
        {
            var list = new System.Collections.Generic.List<AudioClip>();
            var baseClip = LoadClip(clipName);
            if (baseClip != null) list.Add(baseClip);
            for (int i = 1; i <= 3; i++)
            {
                var v = AssetDatabase.LoadAssetAtPath<AudioClip>(
                    AudioDir + clipName + "_v" + i + ".wav");
                if (v != null) list.Add(v);
            }
            return list.ToArray();
        }

        static AudioClip LoadClipQuiet(string clipName) =>
            AssetDatabase.LoadAssetAtPath<AudioClip>(AudioDir + clipName + ".wav");

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform t in go.transform)
                SetLayerRecursive(t.gameObject, layer);
        }

        static GameObject Save(GameObject go, string resourcesDir, string prefabName)
        {
            string path = Res + resourcesDir + prefabName + ".prefab";
            Forge.EnsureFolder(System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/'));
            // Overwrite in place (keeps the GUID stable for scene references).
            GameObject asset = PrefabUtility.SaveAsPrefabAsset(go, path, out bool success);
            UnityEngine.Object.DestroyImmediate(go);
            if (!success || asset == null)
                throw new InvalidOperationException("[PrefabForge] Failed saving prefab " + path);
            Forge.Ok(path);
            return asset;
        }

        static T DataAsset<T>(string resourcesDir, string assetName) where T : UnityEngine.Object
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(Res + resourcesDir + assetName + ".asset");
            if (a == null)
                throw new InvalidOperationException("[PrefabForge] Missing data asset " + Res +
                    resourcesDir + assetName + ".asset — run ForgeGameAssets first.");
            return a;
        }

        // ========================================================= particle materials

        static Material ParticleMaterial(string matName, Color color, bool additive)
        {
            Shader shader = Shader.Find("Tarsiege/TeamParticle");
            if (shader == null) shader = UrpShaders.Find(UrpShaders.Unlit);
            if (shader == null)
                throw new InvalidOperationException("[PrefabForge] URP Unlit shader not found.");
            var mat = new Material(shader) { name = matName };
            mat.SetFloat("_Surface", 1f); // transparent
            // URP _Blend: 0 Alpha, 1 Premultiply, 2 Additive, 3 Multiply (HDRP used 1 for additive).
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", additive ? 2f : 0f);
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", additive
                ? (float)UnityEngine.Rendering.BlendMode.One
                : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            // The dedicated particle shader multiplies this with the per-particle /
            // per-trail vertex colour. Keep it white so runtime team tint survives.
            mat.SetColor("_BaseColor", Color.white);
            string textureName = additive ? "soft_circle" : "smoke_puff";
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(
                "Assets/ThirdParty/Textures/VFX/" + textureName + ".png");
            if (tex != null && mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (tex != null && mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            MaterialForge.Validate(mat);
            // The generic URP validator normalizes transparent materials back to
            // alpha blending. Restore the authored particle blend after validation.
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", additive
                ? (float)UnityEngine.Rendering.BlendMode.One
                : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            return Forge.CreateAsset(mat, MatDir + matName + ".mat");
        }

        static Material RibbonMaterial(string matName, bool additive)
        {
            Shader shader = Shader.Find("Tarsiege/Ribbon");
            if (shader == null)
                throw new InvalidOperationException(
                    "[PrefabForge] Tarsiege/Ribbon shader not found.");
            var mat = new Material(shader) { name = matName };
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_EmissionBoost", additive ? 6.5f : 0.85f);
            mat.SetFloat("_RimStrength", additive ? 0.45f : 0.8f);
            mat.SetFloat("_RimPower", additive ? 2.8f : 1.8f);
            mat.SetFloat("_SoftParticleDistance", additive ? 0.32f : 0.85f);
            mat.SetFloat("_FlowStrength", additive ? 0.40f : 0.55f);
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", additive
                ? (float)UnityEngine.Rendering.BlendMode.One
                : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return Forge.CreateAsset(mat, MatDir + matName + ".mat");
        }

        static Material HeatDistortionMaterial(string matName)
        {
            Shader shader = Shader.Find("Tarsiege/HeatDistortion");
            if (shader == null)
                throw new InvalidOperationException(
                    "[PrefabForge] Tarsiege/HeatDistortion shader not found.");
            var mat = new Material(shader) { name = matName };
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 100;
            return Forge.CreateAsset(mat, MatDir + matName + ".mat");
        }

        static Material VaporShellMaterial(string matName)
        {
            Shader shader = Shader.Find("Tarsiege/VaporShell");
            if (shader == null)
                throw new InvalidOperationException(
                    "[PrefabForge] Tarsiege/VaporShell shader not found.");
            var mat = new Material(shader) { name = matName };
            // Colour/rim are driven by vertex colour in the shader; no material tint.
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return Forge.CreateAsset(mat, MatDir + matName + ".mat");
        }

        static Material PlasmaOrbMaterial(string matName, Color core, Color rim,
            float emission, float rimPower, float coreWeight, float noise, float alpha)
        {
            Shader shader = Shader.Find("Tarsiege/PlasmaOrb");
            if (shader == null)
                throw new InvalidOperationException(
                    "[PrefabForge] Tarsiege/PlasmaOrb shader not found.");
            var mat = new Material(shader) { name = matName };
            mat.SetColor("_BaseColor", core);
            mat.SetColor("_RimColor", rim);
            mat.SetFloat("_Emission", emission);
            mat.SetFloat("_RimPower", rimPower);
            mat.SetFloat("_CoreWeight", coreWeight);
            mat.SetFloat("_NoiseAmount", noise);
            mat.SetFloat("_NoiseScale", 11f);
            mat.SetFloat("_Speed", 2.4f);
            mat.SetFloat("_Alpha", alpha);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return Forge.CreateAsset(mat, MatDir + matName + ".mat");
        }

        static void ForgeProjectileVfxMaterials()
        {
            PlasmaOrbMaterial("M_PlasmaOrbCore",
                new Color(1.4f, 2.5f, 1.65f), new Color(0.28f, 1.15f, 0.62f),
                2.8f, 1.4f, 1.45f, 0.24f, 0.90f);
            PlasmaOrbMaterial("M_PlasmaOrbShell",
                new Color(0.18f, 0.72f, 0.36f), new Color(0.12f, 1.25f, 0.72f),
                1.65f, 3.8f, 0.18f, 0.62f, 0.52f);
            PlasmaOrbMaterial("M_BlasterCore",
                new Color(1.6f, 1.45f, 2.4f), new Color(0.72f, 0.44f, 1.4f),
                2.2f, 1.8f, 1.35f, 0.18f, 0.85f);
            PlasmaOrbMaterial("M_BlasterShell",
                new Color(0.32f, 0.20f, 0.58f), new Color(0.82f, 0.52f, 1.65f),
                1.35f, 4.2f, 0.10f, 0.42f, 0.36f);
        }

        static void ForgeParticleMaterials()
        {
            ParticleMaterial("M_Particle_Add", Color.white, additive: true);
            ParticleMaterial("M_Particle_Smoke", Color.white, additive: false);
            RibbonMaterial("M_JetRibbon_Core", additive: true);
            RibbonMaterial("M_JetRibbon_Envelope", additive: false);
            HeatDistortionMaterial("M_JetRibbon_Distortion");
            VaporShellMaterial("M_VaporShell");
            ForgeJetpackMaterials();
        }

        static void ForgeJetpackMaterials()
        {
            ForgeJetpackTierMaterial(
                "Light",
                new Color(0.110f, 0.160f, 0.220f));
            ForgeJetpackTierMaterial(
                "Medium",
                new Color(0.170f, 0.120f, 0.060f));
            ForgeJetpackTierMaterial(
                "Heavy",
                new Color(0.150f, 0.070f, 0.180f));

            // Compatibility aliases remain stable for older generated props. The
            // production jetpack rigs bind the class-specific materials above.
            // Their meshes carry no bake channels, so the vertex-history response
            // is explicitly zeroed on the alias copies.
            var armor = new Material(LoadMat("M_JetpackMediumArmor"))
                { name = "M_JetpackArmor" };
            ZeroSurfaceHistory(armor);
            Forge.CreateAsset(armor, MatDir + "M_JetpackArmor.mat");
            var trim = new Material(LoadMat("M_JetpackMediumTrim"))
                { name = "M_JetpackArmorTrim" };
            ZeroSurfaceHistory(trim);
            Forge.CreateAsset(trim, MatDir + "M_JetpackArmorTrim.mat");

            // The visible armor kits already establish the project's surface
            // language through the WeaponFamily projected materials. Reusing those
            // sources keeps scale, grain and lighting response continuous across the
            // body/jetpack seam and avoids exposing UV packing on the hardware.
            var mechanical = new Material(LoadArmorFamilyMat("M_WF_Graphite"))
                { name = "M_JetpackMechanical" };
            mechanical.enableInstancing = true;
            MaterialForge.Validate(mechanical);
            Forge.CreateAsset(mechanical, MatDir + "M_JetpackMechanical.mat");

            // Primary wing skin: the near-black textured surface is the visual basis
            // of every tier. Armor and trim variants clone this or the restrained
            // mechanical material instead of exposing the bright authored alloy.
            var dark = new Material(LoadArmorFamilyMat("M_WF_Graphite"))
                { name = "M_JetpackDark" };
            SetJetpackColor(dark, "_BaseColor", new Color(.018f, .022f, .027f, 1f));
            dark.enableInstancing = true;
            MaterialForge.Validate(dark);
            Forge.CreateAsset(dark, MatDir + "M_JetpackDark.mat");

            // Wing-only powered-system material. Keeping this separate from the
            // global cyan emissive prevents props and weapons from inheriting the
            // restrained, low-luminance jetpack signal treatment.
            var signal = new Material(LoadArmorFamilyMat("M_WF_GlowCyan"))
                { name = "M_JetpackSignal" };
            SetJetpackColor(signal, "_BaseColor", new Color(0.026f, 0.042f, 0.062f, 1f));
            SetJetpackColor(signal, "_EmissionColor", new Color(0.14f, 0.24f, 0.38f, 1f));
            SetJetpackFloat(signal, "_EmissionStrength", 0.72f);
            signal.globalIlluminationFlags =
                UnityEngine.MaterialGlobalIlluminationFlags.None;
            signal.enableInstancing = true;
            MaterialForge.Validate(signal);
            Forge.CreateAsset(signal, MatDir + "M_JetpackSignal.mat");

            // V3-only clones with the surface-history vertex response enabled.
            // The base materials above stay untouched: MaterialVariantForge and
            // ReferenceJetpackForge derive from them onto meshes that carry no
            // bake channels, so the response must never ride the shared assets.
            // Clone from the saved assets — Forge.CreateAsset copy-serializes and
            // destroys the in-memory source object it was handed.
            var mechanicalV3 = new Material(LoadMat("M_JetpackMechanical"))
                { name = "M_JetpackMechanicalV3" };
            SetSurfaceHistory(mechanicalV3, .9f, .85f, .7f, .5f);
            // The greeble parts are 3-6 cm; at the inherited tiling the projected
            // texture's features are larger than the parts and everything read as
            // one flat gray. Densify, deepen the normal, and let the procedural
            // machining band segment small cylinders for free.
            SetJetpackFloat(mechanicalV3, "_Tiling", 20f);
            SetJetpackFloat(mechanicalV3, "_NormalScale", .85f);
            SetJetpackFloat(mechanicalV3, "_BandStrength", .30f);
            MaterialForge.Validate(mechanicalV3);
            Forge.CreateAsset(mechanicalV3, MatDir + "M_JetpackMechanicalV3.mat");
            var darkV3 = new Material(LoadMat("M_JetpackDark"))
                { name = "M_JetpackDarkV3" };
            SetSurfaceHistory(darkV3, .9f, .85f, .7f, .5f);
            SetJetpackFloat(darkV3, "_Tiling", 16f);
            SetJetpackFloat(darkV3, "_NormalScale", .9f);
            MaterialForge.Validate(darkV3);
            Forge.CreateAsset(darkV3, MatDir + "M_JetpackDarkV3.mat");
            // Machined copper for collars, keys, and the nozzle lip — the warm
            // metal accent that breaks the graphite monotone, straight from the
            // armor family so wear and scorch response stay continuous.
            var copperV3 = new Material(LoadArmorFamilyMat("M_WF_Copper"))
                { name = "M_JetpackCopperV3" };
            SetSurfaceHistory(copperV3, .9f, .9f, .75f, .45f);
            SetJetpackFloat(copperV3, "_Tiling", 16f);
            copperV3.enableInstancing = true;
            MaterialForge.Validate(copperV3);
            Forge.CreateAsset(copperV3, MatDir + "M_JetpackCopperV3.mat");
            // The signal clone additionally reads the baked alpha as an emission
            // gain: the nozzle throat glows hottest at core and falls off toward
            // the rim, while flat running-light strips keep gain 1 and are
            // unchanged. Scorch/wear stay off — the plume is not weathered metal.
            var signalV3 = new Material(LoadMat("M_JetpackSignal"))
                { name = "M_JetpackSignalV3" };
            SetJetpackFloat(signalV3, "_VertexBakeStrength", .55f);
            SetJetpackFloat(signalV3, "_EmissionVertexGain", 1f);
            // The recessed throat receives no bounce light; it needs more
            // absolute energy than the surface strips to cross bloom threshold
            // under the runtime glow multiplier.
            SetJetpackFloat(signalV3, "_EmissionStrength", 1.5f);
            // Uniform emitter: the inherited projected glow pattern can land a
            // dark cell on the recessed throat disc. V3 signal shapes its glow
            // with the baked radial vertex gain instead of the triplanar map.
            // Must be a saved asset — Texture2D.whiteTexture serializes to None,
            // and this shader's _EmissionMap default is black (emission dies).
            const string whitePath = "Assets/Textures/T_JetpackSignalFlat.png";
            var flatWhite = AssetDatabase.LoadAssetAtPath<Texture2D>(whitePath);
            if (flatWhite == null)
            {
                Forge.WritePngAndImport(whitePath, Forge.SolidTexture(Color.white, 8));
                flatWhite = AssetDatabase.LoadAssetAtPath<Texture2D>(whitePath);
            }
            SetJetpackTexture(signalV3, "_EmissionMap", flatWhite);
            MaterialForge.Validate(signalV3);
            Forge.CreateAsset(signalV3, MatDir + "M_JetpackSignalV3.mat");

            // Actuator piston rods: polished hydraulic steel. Chrome pistons are
            // the one place the pack is allowed a mirror finish — it is what
            // sells the actuators as machines rather than painted sticks.
            var piston = new Material(LoadArmorFamilyMat("M_WF_Metal"))
                { name = "M_JetpackPiston" };
            SetJetpackColor(piston, "_BaseColor", new Color(.62f, .65f, .70f, 1f));
            SetJetpackFloat(piston, "_Metallic", 1f);
            SetJetpackFloat(piston, "_Smoothness", .86f);
            piston.enableInstancing = true;
            MaterialForge.Validate(piston);
            Forge.CreateAsset(piston, MatDir + "M_JetpackPiston.mat");

            // Rotor-blur surface for the ski board: an additive streak disc the
            // electric field drives between the spinning rails and the ground.
            // Two rails alone can never read as a platform at any frame rate.
            Texture2D streak = WriteSkiRotorStreakTexture();
            Material rotorDisc = ParticleMaterial(
                "M_SkiRotorDisc", Color.white, additive: true);
            SetJetpackTexture(rotorDisc, "_BaseMap", streak);
            SetJetpackTexture(rotorDisc, "_MainTex", streak);

            // V2 geometry uses freely packed production UVs, not the panel-layout UV
            // authored for the retired procedural shells. Bind a restrained, flat
            // PBR field so silhouette and material ownership remain readable instead
            // of sampling the old atlas as high-frequency stained-glass noise.
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null)
                throw new InvalidOperationException("Missing URP/Lit shader for V2 hardware.");
            foreach (string tier in new[] { "Light", "Medium", "Heavy" })
            {
                Color neutral = tier == "Light"
                    ? new Color(.075f, .105f, .145f, 1f)
                    : tier == "Medium"
                        ? new Color(.115f, .095f, .060f, 1f)
                        : new Color(.105f, .060f, .120f, 1f);
                var authored = new Material(lit)
                    { name = "M_JetpackV2" + tier + "Armor" };
                authored.SetColor("_BaseColor", neutral);
                authored.SetFloat("_Metallic", tier == "Heavy" ? .72f : .58f);
                authored.SetFloat("_Smoothness", tier == "Light" ? .42f : .34f);
                authored.enableInstancing = true;
                MaterialForge.Validate(authored);
                Forge.CreateAsset(authored, MatDir + authored.name + ".mat");
            }
        }

        static void ForgeJetpackTierMaterial(
            string tier,
            Color neutral)
        {
            // Clone the exact field-paint material that is already visible on the
            // armor kits. Its projected texture stack is intentionally left intact:
            // no jetpack atlas, box UVs, or procedural texture scaling is introduced.
            var armor = new Material(LoadArmorFamilyMat("M_WF_FieldPaint"))
                { name = "M_Jetpack" + tier + "Armor" };
            SetJetpackColor(armor, "_BaseColor", neutral);
            // Preserve the armor family's projected normal/mask stack, but match the
            // character shell's authored 0.58 paint roughness. The weapon default is
            // mirror-smooth and blows broad back panels into white marbling.
            SetJetpackFloat(armor, "_Tiling", 12f);
            SetJetpackFloat(armor, "_Metallic", .52f);
            SetJetpackFloat(armor, "_Smoothness", .42f);
            SetJetpackFloat(armor, "_NormalScale", .56f);
            SetJetpackFloat(armor, "_BandStrength", 0f);
            // Surface-history response: the V3 FBX hardware carries baked vertex
            // channels; the Unity-side backplate loft carries neutral channels
            // from MeshBuilder, so enabling these on the shared tier material is
            // safe for every mesh that binds it.
            SetJetpackFloat(armor, "_VertexBakeStrength", .9f);
            SetJetpackFloat(armor, "_ScorchStrength", .85f);
            SetJetpackFloat(armor, "_WearStrength", .6f);
            SetJetpackFloat(armor, "_GrimeStrength", .45f);
            armor.enableInstancing = true;
            MaterialForge.Validate(armor);
            armor = Forge.CreateAsset(
                armor, MatDir + armor.name + ".mat");

            var tierTrim = new Material(LoadArmorFamilyMat("M_WF_Ceramic"))
                { name = "M_Jetpack" + tier + "Trim" };
            SetJetpackColor(tierTrim, "_BaseColor",
                tier == "Heavy" ? new Color(.095f, .070f, .045f, 1f)
                                : new Color(.105f, .080f, .050f, 1f));
            tierTrim.enableInstancing = true;
            MaterialForge.Validate(tierTrim);
            Forge.CreateAsset(tierTrim, MatDir + tierTrim.name + ".mat");
        }

        /// <summary>
        /// Tangential motion-blur streaks in polar space: u is the angle (the
        /// disc mesh wraps it three times, so the u seam is cross-faded), v is
        /// the radius with a bright band toward the rim. Grayscale in both color
        /// and alpha for the additive particle shader.
        /// </summary>
        static Texture2D WriteSkiRotorStreakTexture()
        {
            const string path = "Assets/Textures/T_SkiRotorStreak.png";
            const int size = 128;
            const int seamFade = 20;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)(size - 1);
                float rim = Mathf.Exp(-Mathf.Pow((v - 0.86f) / 0.09f, 2f));
                float body = Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, v * 1.6f)) * 0.5f;
                for (int x = 0; x < size; x++)
                {
                    float streakSample = Mathf.PerlinNoise(x * 0.045f, y * 0.5f);
                    if (x >= size - seamFade)
                    {
                        float t = (x - (size - seamFade)) / (float)seamFade;
                        streakSample = Mathf.Lerp(
                            streakSample,
                            Mathf.PerlinNoise((x - size) * 0.045f, y * 0.5f), t);
                    }
                    float value = Mathf.Clamp01(
                        (body + rim) * (0.42f + 0.58f * streakSample));
                    byte b = (byte)(value * 255f);
                    pixels[y * size + x] = new Color32(b, b, b, b);
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            Forge.WritePngAndImport(path, texture);
            UnityEngine.Object.DestroyImmediate(texture);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.mipmapEnabled = true;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Texture2D LoadJetpackAuthoredTexture(
            string path, bool normalMap, bool sRgb)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
                throw new InvalidOperationException(
                    "[PrefabForge] Missing authored jetpack PBR map: " + path);
            importer.textureType = normalMap
                ? TextureImporterType.NormalMap
                : TextureImporterType.Default;
            importer.sRGBTexture = sRgb;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 8;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null)
                throw new InvalidOperationException(
                    "[PrefabForge] Failed to import authored jetpack PBR map: " + path);
            return texture;
        }

        static Texture2D WriteIntegratedJetpackMap(
            string sourcePath,
            string outputPath,
            Color substrate,
            bool invertMask,
            bool sRgb)
        {
            if (!System.IO.File.Exists(sourcePath))
                throw new InvalidOperationException(
                    "[PrefabForge] Missing authored jetpack source map: " + sourcePath);

            byte[] sourceBytes = System.IO.File.ReadAllBytes(sourcePath);
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false, !sRgb);
            if (!ImageConversion.LoadImage(source, sourceBytes, false))
                throw new InvalidOperationException(
                    "[PrefabForge] Could not decode authored jetpack map: " + sourcePath);
            Color32[] input = source.GetPixels32();
            var output = new Texture2D(
                source.width, source.height, TextureFormat.RGBA32, false, !sRgb);
            var pixels = new Color32[input.Length];
            for (int i = 0; i < input.Length; i++)
            {
                Color sample = input[i];
                float luminance = sample.r * .2126f + sample.g * .7152f + sample.b * .0722f;
                Color value;
                if (invertMask)
                {
                    // The authored board marked recesses as paint. The armor model's
                    // convention is the opposite: broad shell faces own team paint.
                    float mask = 1f - Mathf.SmoothStep(.24f, .76f, luminance);
                    value = new Color(mask, mask, mask, 1f);
                }
                else
                {
                    float panel = Mathf.Lerp(.56f, 1.32f,
                        Mathf.SmoothStep(.18f, .92f, luminance));
                    value = substrate * panel;
                    value.a = 1f;
                }
                pixels[i] = value;
            }
            output.SetPixels32(pixels);
            output.Apply(false, false);
            Forge.EnsureFolder(System.IO.Path.GetDirectoryName(outputPath)?.Replace('\\', '/'));
            System.IO.File.WriteAllBytes(outputPath, output.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(source);
            UnityEngine.Object.DestroyImmediate(output);
            AssetDatabase.ImportAsset(outputPath, ImportAssetOptions.ForceSynchronousImport);
            return LoadJetpackAuthoredTexture(outputPath, false, sRgb);
        }

        static Texture2D WriteJetpackTexture(
            string path,
            string tier,
            int seed,
            Color baseColor,
            string kind)
        {
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float noise = Mathf.PerlinNoise(
                        (x + seed * 7) * 0.075f,
                        (y + seed * 11) * 0.075f);
                    bool seam = x % 32 <= 1 || y % 24 <= 1;
                    bool stripe = Mathf.Abs((x - y * 2 + seed * 3) % 64) < 3;
                    Color value;
                    if (kind == "normal")
                    {
                        float nx = Mathf.PerlinNoise((x + 1 + seed) * .09f, y * .09f) -
                                   Mathf.PerlinNoise((x - 1 + seed) * .09f, y * .09f);
                        float ny = Mathf.PerlinNoise(x * .09f, (y + 1 + seed) * .09f) -
                                   Mathf.PerlinNoise(x * .09f, (y - 1 + seed) * .09f);
                        Vector3 n = new Vector3(-nx * 1.6f, -ny * 1.6f, 1f).normalized;
                        value = new Color(n.x * .5f + .5f, n.y * .5f + .5f,
                            n.z * .5f + .5f, 1f);
                    }
                    else if (kind == "rma")
                    {
                        value = new Color(
                            Mathf.Clamp01(baseColor.r + (noise - .5f) * .16f),
                            Mathf.Clamp01(baseColor.g + (seam ? -.18f : 0f)),
                            seam ? .72f : baseColor.b, 1f);
                    }
                    else if (kind == "paint")
                    {
                        value = seam
                            ? new Color(.08f, .02f, 0f, 1f)
                            : stripe
                                ? new Color(.52f, .86f, .18f, 1f)
                                : new Color(.96f, .10f, .02f, 1f);
                    }
                    else if (kind == "emissive")
                    {
                        float on = stripe && !seam ? 0.78f : 0f;
                        value = baseColor * on;
                        value.a = 1f;
                    }
                    else if (kind == "control")
                    {
                        value = new Color(seam ? .92f : noise * .24f,
                            stripe ? .78f : .12f, seam ? .35f : .05f, 1f);
                    }
                    else
                    {
                        float shade = .86f + (noise - .5f) * .16f - (seam ? .24f : 0f);
                        value = baseColor * shade;
                        if (stripe) value = Color.Lerp(value, Color.white, .12f);
                        value.a = 1f;
                    }
                    pixels[y * size + x] = value;
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            Forge.WritePngAndImport(path, texture);
            UnityEngine.Object.DestroyImmediate(texture);

            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = kind == "normal"
                    ? TextureImporterType.NormalMap
                    : TextureImporterType.Default;
                importer.sRGBTexture = kind == "albedo" || kind == "emissive";
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Bilinear;
                importer.mipmapEnabled = true;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static void SetSurfaceHistory(
            Material material, float bake, float scorch, float wear, float grime)
        {
            SetJetpackFloat(material, "_VertexBakeStrength", bake);
            SetJetpackFloat(material, "_ScorchStrength", scorch);
            SetJetpackFloat(material, "_WearStrength", wear);
            SetJetpackFloat(material, "_GrimeStrength", grime);
        }

        static void ZeroSurfaceHistory(Material material)
        {
            SetSurfaceHistory(material, 0f, 0f, 0f, 0f);
            SetJetpackFloat(material, "_EmissionVertexGain", 0f);
        }

        static void SetJetpackTexture(Material material, string property, Texture value)
        {
            if (material.HasProperty(property)) material.SetTexture(property, value);
        }

        static void SetJetpackColor(Material material, string property, Color value)
        {
            if (material.HasProperty(property)) material.SetColor(property, value);
        }

        static void SetJetpackFloat(Material material, string property, float value)
        {
            if (material.HasProperty(property)) material.SetFloat(property, value);
        }

        static ParticleSystem Ps(GameObject parent, string psName, string matName,
            Color colorA, Color colorB, int burst, float rate, float speed, float size,
            float particleLife, float duration, bool loop, bool playOnAwake = true,
            float coneAngle = -1f)
        {
            var go = Child(parent, psName, Vector3.zero);
            var ps = go.AddComponent<ParticleSystem>();

            var main = ps.main;
            main.duration = duration;
            main.loop = loop;
            main.playOnAwake = playOnAwake;
            main.startLifetime = new ParticleSystem.MinMaxCurve(particleLife * 0.6f, particleLife);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.5f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size);
            main.startColor = new ParticleSystem.MinMaxGradient(colorA, colorB);
            main.gravityModifier = 0f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 256;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = rate;
            if (burst > 0)
                emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)burst) });

            var shape = ps.shape;
            shape.enabled = true;
            if (coneAngle >= 0f)
            {
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = coneAngle;
                shape.radius = 0.08f;
            }
            else
            {
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.15f;
            }

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = LoadMat(matName);
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return ps;
        }

        // ========================================================================= FX

        static void ForgeFx()
        {
            // Light intensities match ExplosionVfxController._peakLumens, which is the
            // runtime authority; keep the two in step.
            ExplosionFx("FX_Explosion_S", burst: 14, speed: 8f, size: 1.2f,
                lightIntensity: 250f, lightRange: 7f, life: 2.8f, clip: "explosion_small");
            ExplosionFx("FX_Explosion_M", burst: 26, speed: 15f, size: 2.2f,
                lightIntensity: 500f, lightRange: 12f, life: 3.2f, clip: "explosion_medium");
            ExplosionFx("FX_Explosion_L", burst: 44, speed: 25f, size: 3.5f,
                lightIntensity: 900f, lightRange: 20f, life: 3.8f, clip: "explosion_large");
            ExplosionFx("FX_Explosion_Grenade", burst: 28, speed: 15f, size: 2.2f,
                lightIntensity: 500f, lightRange: 12f, life: 5.4f, clip: "explosion_medium");
            ExplosionFx("FX_Explosion_Mortar", burst: 64, speed: 32f, size: 8f,
                lightIntensity: 1850f, lightRange: 52f, life: 6.2f, clip: "explosion_large");

            // Looping damage sparks — RepairableSwitch Instantiates + Destroys this
            // directly (not pooled), so the huge FxAutoReturn lifetime never fires.
            var sparks = new GameObject("FX_Sparks");
            sparks.AddComponent<FxAutoReturn>().lifetime = 9999f;
            Ps(sparks, "Sparks", "M_Particle_Add",
                new Color(1f, 0.9f, 0.3f), new Color(1f, 0.6f, 0.1f),
                burst: 0, rate: 40f, speed: 2.5f, size: 0.08f, particleLife: 0.5f,
                duration: 1f, loop: true, coneAngle: 30f);
            Save(sparks, TarsiegePaths.FxPrefabDir, "FX_Sparks");

            // Tracer: 1 m emissive sliver on the ROOT — HitscanWeaponDef stretches
            // root localScale.z to the hit distance, so base scale must be (x, y, 1).
            var tracer = new GameObject("FX_Tracer");
            AddMesh(tracer, Primitive(PrimitiveType.Cube), LoadMat("M_ProjDisc"));
            tracer.GetComponent<MeshRenderer>().shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;
            tracer.transform.localScale = new Vector3(0.02f, 0.02f, 1f);
            tracer.AddComponent<FxAutoReturn>().lifetime = 0.1f;
            Save(tracer, TarsiegePaths.FxPrefabDir, "FX_Tracer");

            // Flag transition burst — the objective's exclamation mark. Team-neutral
            // colours (cyan core, amber sparks) so one prefab serves both flags.
            var flagBurst = new GameObject("FX_FlagBurst");
            flagBurst.AddComponent<FxAutoReturn>().lifetime = 2f;
            Ps(flagBurst, "Ring", "M_Particle_Add",
                new Color(0.25f, 0.85f, 1f), new Color(1f, 0.62f, 0.12f),
                burst: 40, rate: 0f, speed: 9f, size: 0.35f, particleLife: 0.7f,
                duration: 0.8f, loop: false, coneAngle: 85f);
            Ps(flagBurst, "Sparks", "M_Particle_Add",
                new Color(1f, 1f, 0.9f), new Color(1f, 0.8f, 0.3f),
                burst: 18, rate: 0f, speed: 14f, size: 0.12f, particleLife: 0.5f,
                duration: 0.6f, loop: false);
            Save(flagBurst, TarsiegePaths.FxPrefabDir, "FX_FlagBurst");

            var impact = new GameObject("FX_Impact");
            impact.AddComponent<FxAutoReturn>().lifetime = 1.5f;
            Ps(impact, "Burst", "M_Particle_Add",
                new Color(1f, 0.9f, 0.7f), new Color(0.8f, 0.8f, 0.8f),
                burst: 10, rate: 0f, speed: 4f, size: 0.12f, particleLife: 0.5f,
                duration: 0.6f, loop: false);
            Ps(impact, "Dust", "M_Particle_Smoke",
                new Color(0.5f, 0.48f, 0.45f, 0.5f), new Color(0.35f, 0.34f, 0.32f, 0.4f),
                burst: 5, rate: 0f, speed: 1.5f, size: 0.5f, particleLife: 0.9f,
                duration: 1f, loop: false);
            Save(impact, TarsiegePaths.FxPrefabDir, "FX_Impact");
            SurfaceImpactFx("FX_Impact_Soil",
                new Color(0.48f, 0.36f, 0.22f), new Color(0.25f, 0.22f, 0.18f),
                burst: 14, speed: 3.2f, dustSize: 0.8f);
            SurfaceImpactFx("FX_Impact_Rock",
                new Color(0.72f, 0.68f, 0.58f), new Color(0.34f, 0.34f, 0.32f),
                burst: 18, speed: 6f, dustSize: 0.55f);
            SurfaceImpactFx("FX_Impact_Armor",
                new Color(1f, 0.76f, 0.28f), new Color(0.45f, 0.42f, 0.38f),
                burst: 24, speed: 9f, dustSize: 0.35f);
            SurfaceImpactFx("FX_Impact_Shield",
                new Color(0.20f, 0.85f, 1f), new Color(0.05f, 0.35f, 0.65f),
                burst: 20, speed: 7f, dustSize: 0.45f);

            // Countermeasure flare (FlareDispenser rents this from the FX dir).
            var flare = new GameObject("Flare");
            AddMesh(flare, LoadMesh("flare_mesh"), LoadMat("M_Emissive_Beta"));
            var flareComp = flare.AddComponent<Flare>();
            flareComp.lifetime = 3f;
            flareComp.gravityFactor = 0.3f;
            flareComp.drag = 0.8f;
            flare.AddComponent<FxAutoReturn>().lifetime = 3.5f;
            var flareLight = Child(flare, "Light", Vector3.zero).AddComponent<Light>();
            flareLight.type = LightType.Point;
            flareLight.color = new Color(1f, 0.62f, 0.15f);
            flareLight.intensity = 20000f;
            flareLight.range = 20f;
            flareLight.shadows = LightShadows.None;
            Save(flare, TarsiegePaths.FxPrefabDir, "Flare");

            var muzzle = new GameObject("FX_MuzzleFlash");
            muzzle.AddComponent<FxAutoReturn>().lifetime = 0.15f;
            Ps(muzzle, "Flash", "M_Particle_Add",
                new Color(1f, 0.85f, 0.4f), new Color(1f, 0.6f, 0.2f),
                burst: 6, rate: 0f, speed: 2f, size: 0.18f, particleLife: 0.12f,
                duration: 0.15f, loop: false, coneAngle: 25f);
            var mLight = Child(muzzle, "Light", Vector3.zero).AddComponent<Light>();
            mLight.type = LightType.Point;
            mLight.color = new Color(1f, 0.8f, 0.4f);
            // Bloom 0.45 makes the old 5k/4m flash flood the foreground and wash
            // the lower HUD. Keep the transient readable but tightly localized.
            //
            // 600 -> 210. Playtest: "for many guns, the shots are too bright and it
            // blinds the player / hides the gun in light." The flash is SHARED by every
            // weapon, so this is the one knob that reaches all of them; per-weapon
            // variants can come later if a specific gun still reads wrong. Range comes
            // in with it so the pool of light stays around the barrel instead of
            // washing the whole viewmodel.
            mLight.intensity = 210f;
            mLight.range = 1.6f;
            mLight.shadows = LightShadows.None;
            Save(muzzle, TarsiegePaths.FxPrefabDir, "FX_MuzzleFlash");
            ForgeMuzzleAuxiliaryFx();

            // Ground-pound shockwave — scaled at runtime by landing impact force.
            // VfxSwapForge replaces the placeholder particle with a Vefects shockwave.
            const string VefectsAudio = "Assets/Vefects/Easy Shockwaves VFX URP/Audio/WAV/";
            var gp = new GameObject("FX_GroundPound");
            gp.AddComponent<FxAutoReturn>().lifetime = 2f;
            Ps(gp, "Ring", "M_Particle_Add", Color.white, Color.white,
                burst: 1, rate: 0f, speed: 0f, size: 1f, particleLife: 1f,
                duration: 1f, loop: false);
            var gpLight = Child(gp, "Light", Vector3.up * 0.3f).AddComponent<Light>();
            gpLight.type = LightType.Point;
            gpLight.color = new Color(1f, 0.96f, 0.92f);
            // 450 washed the ground white in a live match; halved after seeing it there.
            gpLight.intensity = 220f;
            gpLight.range = 10f;
            gpLight.shadows = LightShadows.None;
            var gpAudio = gp.AddComponent<AudioSource>();
            gpAudio.clip = LoadClipAtPath(VefectsAudio + "SFX_Vefects_Shockwave_03_1s.wav");
            gpAudio.loop = false;
            gpAudio.playOnAwake = true;
            gpAudio.spatialBlend = 1f;
            gpAudio.volume = 0.8f;
            gpAudio.maxDistance = 300f;
            gpAudio.rolloffMode = AudioRolloffMode.Logarithmic;
            gpAudio.dopplerLevel = 0.3f;
            if (gp.GetComponent<SfxSourceTag>() == null) gp.AddComponent<SfxSourceTag>();
            Save(gp, TarsiegePaths.FxPrefabDir, "FX_GroundPound");

            // Sonic boom — fired when a jetpacking player crosses the vapor-snap threshold.
            var sb = new GameObject("FX_SonicBoom");
            sb.AddComponent<FxAutoReturn>().lifetime = 1f;
            Ps(sb, "Ring", "M_Particle_Add", Color.white, Color.white,
                burst: 1, rate: 0f, speed: 0f, size: 1f, particleLife: 0.5f,
                duration: 0.5f, loop: false);
            var sbAudio = sb.AddComponent<AudioSource>();
            sbAudio.clip = LoadClipAtPath(VefectsAudio + "SFX_Vefects_Shockwave_01_500ms.wav");
            sbAudio.loop = false;
            sbAudio.playOnAwake = true;
            sbAudio.spatialBlend = 1f;
            sbAudio.volume = 0.6f;
            sbAudio.maxDistance = 400f;
            sbAudio.rolloffMode = AudioRolloffMode.Logarithmic;
            sbAudio.dopplerLevel = 0.3f;
            if (sb.GetComponent<SfxSourceTag>() == null) sb.AddComponent<SfxSourceTag>();
            Save(sb, TarsiegePaths.FxPrefabDir, "FX_SonicBoom");
        }

        static void ForgeMuzzleAuxiliaryFx()
        {
            var chainFlash = new GameObject("FX_MuzzleFlash_Chaingun");
            chainFlash.AddComponent<FxAutoReturn>().lifetime = 0.13f;
            Ps(chainFlash, "WhiteHotCore", "M_Particle_Add",
                new Color(2.2f, 2.0f, 1.55f, 1f), new Color(1.3f, 0.62f, 0.12f, 0.75f),
                burst: 2, rate: 0f, speed: 2.2f, size: 0.10f,
                particleLife: 0.055f, duration: 0.08f, loop: false, coneAngle: 5f);
            ParticleSystem chainFlare = Ps(chainFlash, "PowderFlare", "M_Particle_Add",
                new Color(1.5f, 0.72f, 0.16f, 0.85f), new Color(0.85f, 0.17f, 0.025f, 0.18f),
                burst: 4, rate: 0f, speed: 4.5f, size: 0.045f,
                particleLife: 0.09f, duration: 0.10f, loop: false, coneAngle: 18f);
            chainFlare.GetComponent<ParticleSystemRenderer>().renderMode =
                ParticleSystemRenderMode.Stretch;
            chainFlare.GetComponent<ParticleSystemRenderer>().lengthScale = 1.8f;
            var chainLight = Child(chainFlash, "Light", Vector3.zero).AddComponent<Light>();
            chainLight.type = LightType.Point;
            chainLight.color = new Color(1f, 0.56f, 0.20f);
            chainLight.intensity = 18f;
            chainLight.range = 0.9f;
            chainLight.shadows = LightShadows.None;
            Save(chainFlash, TarsiegePaths.FxPrefabDir, "FX_MuzzleFlash_Chaingun");

            var smoke = new GameObject("FX_MuzzleSmoke");
            smoke.AddComponent<FxAutoReturn>().lifetime = 0.65f;
            Ps(smoke, "Smoke", "M_Particle_Smoke",
                new Color(0.34f, 0.31f, 0.28f, 0.34f),
                new Color(0.16f, 0.18f, 0.20f, 0.08f),
                burst: 3, rate: 0f, speed: 0.55f, size: 0.12f,
                particleLife: 0.48f, duration: 0.5f, loop: false, coneAngle: 12f);
            Save(smoke, TarsiegePaths.FxPrefabDir, "FX_MuzzleSmoke");

            var sparks = new GameObject("FX_MuzzleSparks");
            sparks.AddComponent<FxAutoReturn>().lifetime = 0.35f;
            ParticleSystem sparkSystem = Ps(sparks, "Sparks", "M_Particle_Add",
                new Color(1f, 0.92f, 0.55f), new Color(1f, 0.30f, 0.04f, 0.25f),
                burst: 5, rate: 0f, speed: 3.4f, size: 0.026f,
                particleLife: 0.22f, duration: 0.25f, loop: false, coneAngle: 22f);
            var sparkTrails = sparkSystem.trails;
            sparkTrails.enabled = true;
            sparkTrails.ratio = 0.65f;
            sparkTrails.lifetime = 0.08f;
            sparkSystem.GetComponent<ParticleSystemRenderer>().trailMaterial =
                LoadMat("M_Particle_Add");
            Save(sparks, TarsiegePaths.FxPrefabDir, "FX_MuzzleSparks");

            var ion = new GameObject("FX_MuzzleIon");
            ion.AddComponent<FxAutoReturn>().lifetime = 0.4f;
            Ps(ion, "IonMotes", "M_Particle_Add",
                new Color(0.58f, 0.96f, 1f), new Color(0.12f, 0.42f, 1f, 0.15f),
                burst: 8, rate: 0f, speed: 1.8f, size: 0.052f,
                particleLife: 0.28f, duration: 0.32f, loop: false, coneAngle: 32f);
            Save(ion, TarsiegePaths.FxPrefabDir, "FX_MuzzleIon");
        }

        static void SurfaceImpactFx(string name, Color hot, Color smoke, int burst,
            float speed, float dustSize)
        {
            var go = new GameObject(name);
            go.AddComponent<FxAutoReturn>().lifetime = 2.2f;
            Ps(go, "Primary", "M_Particle_Add", hot, Color.white,
                burst: burst, rate: 0f, speed: speed, size: 0.10f,
                particleLife: 0.45f, duration: 0.6f, loop: false,
                coneAngle: 42f);
            Ps(go, "Aftermath", "M_Particle_Smoke", smoke,
                new Color(smoke.r * 0.65f, smoke.g * 0.65f, smoke.b * 0.65f, 0.1f),
                burst: Mathf.Max(4, burst / 3), rate: 0f, speed: speed * 0.18f,
                size: dustSize, particleLife: 1.35f, duration: 1.4f, loop: false,
                coneAngle: 65f);
            Save(go, TarsiegePaths.FxPrefabDir, name);
        }

        static void ExplosionFx(string fxName, int burst, float speed, float size,
            float lightIntensity, float lightRange, float life, string clip)
        {
            var go = new GameObject(fxName);
            go.AddComponent<FxAutoReturn>().lifetime = life;
            var controller = go.AddComponent<ExplosionVfxController>();
            controller.Configure(fxName == "FX_Explosion_Mortar"
                ? ExplosionVfxController.Scale.Mortar
                : fxName.EndsWith("_S") ? ExplosionVfxController.Scale.Small
                : fxName.EndsWith("_L") ? ExplosionVfxController.Scale.Large
                : ExplosionVfxController.Scale.Medium);

            Ps(go, "Flash", "M_Particle_Add",
                new Color(1f, 0.75f, 0.3f), new Color(1f, 0.45f, 0.1f),
                burst: burst, rate: 0f, speed: speed, size: size, particleLife: 0.45f,
                duration: 0.6f, loop: false);
            Ps(go, "Sparks", "M_Particle_Add",
                new Color(1f, 0.9f, 0.5f), new Color(1f, 0.6f, 0.15f),
                burst: burst / 2, rate: 0f, speed: speed * 1.6f, size: size * 0.15f,
                particleLife: 0.7f, duration: 0.8f, loop: false);
            Ps(go, "Smoke", "M_Particle_Smoke",
                new Color(0.3f, 0.29f, 0.28f, 0.55f), new Color(0.15f, 0.15f, 0.15f, 0.45f),
                burst: burst / 2, rate: 0f, speed: speed * 0.35f, size: size * 1.6f,
                particleLife: 1.8f, duration: 2f, loop: false);

            var light = Child(go, "Light", Vector3.up * 0.5f).AddComponent<Light>();
            light.type = LightType.Point;
            // Cool white, matching the shockwave aesthetic — not the old fireball amber.
            light.color = new Color(1f, 0.96f, 0.92f);
            light.intensity = lightIntensity;
            light.range = lightRange;
            light.shadows = LightShadows.None;

            // Spawn-time variant pick + near/far timbre crossfade lives in
            // OneShotVariants (it also plays the source, hence playOnAwake: false).
            Audio(go, clip, loop: false, playOnAwake: false, spatialBlend: 1f, volume: 1f,
                maxDistance: 400f, sfxTag: false);
            var oneShot = go.AddComponent<OneShotVariants>();
            oneShot.clips = LoadClipVariants(clip);
            oneShot.farClip = LoadClipQuiet(clip + "_far");
            Save(go, TarsiegePaths.FxPrefabDir, fxName);
        }

        // ================================================================ projectiles

        static void ForgeProjectiles()
        {
            ForgeProjectileVfxMaterials();
            // Spinfusor disc: physical rotation plus two rim-offset trails makes the spin
            // readable in silhouette. The short ember wake is elemental energy, not smoke.
            // THE PROJECTILE EXEMPLAR — the first projectile
            // with a §C11 ledger row, so SaveProjectile gives it network identity,
            // NGO registration and a NetworkTransform; every other projectile below takes
            // the identical call and stays local-only until it gets a row of its own.
            var disc = NewProjectile("Proj_Disc", "FX_Explosion_M");
            var discVis = Child(disc, "Visual", Vector3.zero, new Vector3(90f, 0f, 0f));
            // Keep the metal body below bloom so the player can actually see it rotate;
            // emission belongs to the hub/rim layers, not every square centimetre.
            AddMesh(discVis, LoadMesh("disc_projectile"), LoadMat("M_BE_Red"));
            PrimChild(discVis, "ElementalHub", PrimitiveType.Sphere, "M_ProjDisc_BE",
                Vector3.zero, Vector3.one * 0.085f);
            // A straight centre wake establishes the flight vector; rim particles
            // establish rotation. Orbiting TrailRenderers made the whole disc read as
            // a wobbling corkscrew instead of a stable frisbee.
            AddTrail(disc, new Color(1f, 0.045f, 0.018f, 0.88f), 0.22f, 0.055f);
            AddDiscRimEmbers(discVis);
            var discFx = disc.AddComponent<Tarsiege.ProjectileFlightFx>();
            discFx.spinTarget = discVis.transform;
            discFx.spinAxis = Vector3.up;
            discFx.spinDegreesPerSecond = 1560f;
            SaveProjectile(disc, "Proj_Disc");

            var plasma = NewProjectile("Proj_Plasma", "FX_Explosion_S");
            var plasmaVis = Child(plasma, "Visual", Vector3.zero);
            var plasmaCore = PrimChild(plasmaVis, "PlasmaCore", PrimitiveType.Sphere,
                "M_PlasmaOrbCore", Vector3.zero, Vector3.one * 0.24f);
            var plasmaShell = PrimChild(plasmaVis, "PlasmaShell", PrimitiveType.Sphere,
                "M_PlasmaOrbShell", Vector3.zero, Vector3.one * 0.36f);
            var plasmaFx = plasma.AddComponent<Tarsiege.ProjectileFlightFx>();
            plasmaFx.pulseTarget = plasmaShell.transform;
            plasmaFx.pulseAmount = 0.035f;
            plasmaFx.pulseFrequency = 3.2f;
            SaveProjectile(plasma, "Proj_Plasma");

            var grenade = NewProjectile("Proj_Grenade", "FX_Explosion_Grenade");
            var grenadeVis = PrimChild(grenade, "Visual", PrimitiveType.Sphere, "M_Dark",
                Vector3.zero, Vector3.one * 0.25f);
            PrimChild(grenadeVis, "FuseGlow", PrimitiveType.Sphere, "M_ProjDisc_BE",
                new Vector3(0f, 0.18f, 0f), Vector3.one * 0.075f);
            AddProjectileStream(grenade, "BrokenSoot", "M_Particle_Smoke",
                new Color(0.24f, 0.21f, 0.18f, 0.46f), new Color(0.08f, 0.075f, 0.07f, 0.25f),
                6f, 0.42f, 0.92f, 0.12f, 0.32f, 0.10f, 0.48f, 24f, 0.06f,
                smoke: true, noiseStrength: 0.28f);
            AddProjectileStream(grenade, "FuseSparks", "M_Particle_Add",
                new Color(1f, 0.62f, 0.12f, 0.9f), new Color(1f, 0.14f, 0.03f, 0.6f),
                4f, 0.15f, 0.34f, 0.025f, 0.065f, 0.25f, 1.2f, 34f, 0.02f,
                smoke: false, noiseStrength: 0.06f);
            var grenadeFx = grenade.AddComponent<Tarsiege.ProjectileFlightFx>();
            grenadeFx.tumbleTarget = grenadeVis.transform;
            grenadeFx.tumbleDegreesPerSecond = 620f;
            SaveProjectile(grenade, "Proj_Grenade");

            var mortar = NewProjectile("Proj_Mortar", "FX_Explosion_Mortar");
            var mortarVis = MeshChild(mortar, "Visual", "mortar_shell", "M_Dark", Vector3.zero);
            PrimChild(mortarVis, "T1GreenCore", PrimitiveType.Sphere, "M_ProjPlasma",
                new Vector3(0f, 0f, -0.26f), Vector3.one * 0.16f);
            AddTrail(mortar, new Color(0.28f, 0.74f, 0.07f, 0.42f), 0.42f, 0.10f);
            AddMortarFlightProfile(mortar, 1f);
            var mortarFx = mortar.AddComponent<Tarsiege.ProjectileFlightFx>();
            mortarFx.tumbleTarget = mortarVis.transform;
            mortarFx.tumbleAxis = Vector3.forward;
            mortarFx.tumbleDegreesPerSecond = 420f;
            SaveProjectile(mortar, "Proj_Mortar");

            // Homing missile: HomingMissile instead of Projectile.
            var missileGo = new GameObject("Proj_Missile") { layer = GameLayers.Projectile };
            var homing = missileGo.AddComponent<HomingMissile>();
            homing.explosionFxName = "FX_Explosion_M";
            var missileVis = MeshChild(missileGo, "Visual", "missile", "M_Dark", Vector3.zero);
            PrimChild(missileVis, "WhiteHotMotor", PrimitiveType.Sphere, "M_ProjDisc",
                new Vector3(0f, 0f, -0.42f), new Vector3(0.11f, 0.11f, 0.20f));
            AddTrail(missileGo, new Color(1f, 0.72f, 0.28f, 0.9f), 0.20f, 0.095f);
            AddProjectileStream(missileGo, "RocketSmoke", "M_Particle_Smoke",
                new Color(0.50f, 0.48f, 0.44f, 0.62f), new Color(0.13f, 0.14f, 0.15f, 0.38f),
                30f, 0.45f, 1.0f, 0.18f, 0.46f, 0.8f, 2.1f, 11f, 0.08f,
                smoke: true, noiseStrength: 0.32f);
            AddProjectileStream(missileGo, "MotorFlecks", "M_Particle_Add",
                new Color(1f, 0.92f, 0.68f, 1f), new Color(1f, 0.25f, 0.04f, 0.7f),
                20f, 0.08f, 0.22f, 0.025f, 0.07f, 1.4f, 3.5f, 9f, 0.04f,
                smoke: false, noiseStrength: 0.04f);
            missileGo.AddComponent<Tarsiege.ProjectileFlightFx>();
            SaveProjectile(missileGo, "Proj_Missile");

            var bolt = NewProjectile("Proj_Blaster", "FX_Impact");
            var boltVis = Child(bolt, "Visual", Vector3.zero);
            PrimChild(boltVis, "CondensedCore", PrimitiveType.Capsule, "M_BlasterCore",
                Vector3.zero, new Vector3(0.07f, 0.18f, 0.07f), new Vector3(90f, 0f, 0f));
            var boltShell = PrimChild(boltVis, "FieldShell", PrimitiveType.Sphere,
                "M_BlasterShell", Vector3.zero, Vector3.one * 0.13f);
            var boltFx = bolt.AddComponent<Tarsiege.ProjectileFlightFx>();
            boltFx.pulseTarget = boltShell.transform;
            boltFx.pulseAmount = 0.025f;
            boltFx.pulseFrequency = 9f;
            SaveProjectile(bolt, "Proj_Blaster");

            var aa = NewProjectile("Proj_TurretAA", "FX_Explosion_S");
            PrimChild(aa, "Visual", PrimitiveType.Sphere, "M_ProjDisc",
                Vector3.zero, Vector3.one * 0.2f);
            AddTrail(aa, new Color(0.4f, 0.9f, 1f), 0.15f, 0.06f);
            SaveProjectile(aa, "Proj_TurretAA");

            var tp = NewProjectile("Proj_TurretPlasma", "FX_Explosion_S");
            var tpVis = PrimChild(tp, "Visual", PrimitiveType.Sphere, "M_ProjPlasma",
                Vector3.zero, Vector3.one * 0.34f);
            AddTrail(tp, new Color(0.24f, 1f, 0.48f, 0.8f), 0.30f, 0.20f);
            AddProjectileStream(tp, "IonWake", "M_Particle_Add",
                new Color(0.35f, 1f, 0.55f, 0.68f), new Color(0.08f, 0.82f, 1f, 0.34f),
                26f, 0.16f, 0.36f, 0.08f, 0.22f, 0.2f, 1.1f, 14f, 0.08f,
                smoke: false, noiseStrength: 0.12f);
            var tpFx = tp.AddComponent<Tarsiege.ProjectileFlightFx>();
            tpFx.pulseTarget = tpVis.transform;
            tpFx.pulseAmount = 0.10f;
            tpFx.pulseFrequency = 6f;
            SaveProjectile(tp, "Proj_TurretPlasma");

            var tm = NewProjectile("Proj_TurretMortar", "FX_Explosion_L");
            var tmVis = MeshChild(tm, "Visual", "mortar_shell", "M_Dark", Vector3.zero);
            PrimChild(tmVis, "T1GreenCore", PrimitiveType.Sphere, "M_ProjPlasma",
                new Vector3(0f, 0f, -0.26f), Vector3.one * 0.14f);
            AddTrail(tm, new Color(0.34f, 1f, 0.08f, 0.65f), 0.52f, 0.13f);
            AddMortarFlightProfile(tm, 0.82f);
            var tmFx = tm.AddComponent<Tarsiege.ProjectileFlightFx>();
            tmFx.tumbleTarget = tmVis.transform;
            tmFx.tumbleAxis = Vector3.forward;
            tmFx.tumbleDegreesPerSecond = 360f;
            SaveProjectile(tm, "Proj_TurretMortar");

            var bomb = NewProjectile("Proj_Bomb", "FX_Explosion_L");
            MeshChild(bomb, "Visual", "mortar_shell", "M_Dark", Vector3.zero,
                localScale: Vector3.one * 1.5f);
            SaveProjectile(bomb, "Proj_Bomb");
        }

        static GameObject NewProjectile(string projName, string explosionFx)
        {
            var go = new GameObject(projName) { layer = GameLayers.Projectile };
            go.AddComponent<Projectile>().explosionFxName = explosionFx;
            return go;
        }

        /// <summary>
        /// THE ONE SAVE SITE FOR PROJECTILES, and the whole repeat recipe for the
        /// remaining seven: a projectile becomes multiplayer-visible by gaining a row in
        /// <c>Tools/boundary/a2/network-prefabs.tsv</c> and nothing else. No forge edit,
        /// no second code path — this method already asks the ledger.
        ///
        /// <para><b>Why the identity is added BEFORE the save rather than after.</b>
        /// <see cref="NetworkIdentityForge.EnsureDeclared"/> alone would work (it reopens
        /// the saved asset), but <c>NetworkTransform</c> is a <c>NetworkBehaviour</c> and
        /// belongs on the same document as the <c>NetworkObject</c> that owns it; adding
        /// both to the in-memory root writes one coherent prefab instead of three
        /// rewrites. <c>EnsureDeclared</c> still runs afterwards for the registration half
        /// and is idempotent about the identity.</para>
        ///
        /// <para><b>The ledger gate is load-bearing, not defensive.</b> NGO's
        /// <c>NetworkPrefabProcessor</c> auto-appends ANY imported prefab carrying a
        /// NetworkObject to <c>DefaultNetworkPrefabs</c> while
        /// <c>GenerateDefaultNetworkPrefabs</c> is on — which it is. Giving the other nine
        /// projectiles a "harmless" NetworkObject would register all nine behind our back
        /// and turn A2-003 red on the next import, because none of them has a §C11 row or
        /// a §C14 DoD record yet.</para>
        /// </summary>
        static GameObject SaveProjectile(GameObject go, string prefabName)
        {
            string path = Res + TarsiegePaths.ProjectilePrefabDir + prefabName + ".prefab";
            if (NetworkIdentityForge.IsDeclared(path))
            {
                NetworkIdentityForge.EnsureIdentity(go);
                AddProjectileTransformSync(go);
                AddRemoteImpactCue(go);
            }

            GameObject asset = Save(go, TarsiegePaths.ProjectilePrefabDir, prefabName);
            NetworkIdentityForge.EnsureDeclared(asset);
            return asset;
        }

        /// <summary>
        /// The replication half of a networked projectile: a server-authoritative
        /// <c>NetworkTransform</c>, interpolating.
        ///
        /// <para><b>Why NetworkTransform here when the PLAYER does not use one.</b> The
        /// avatar's position rides Tarsiege's own v12 baseline/delta channel because it
        /// has to survive rollback, correction and late join. A projectile has none of
        /// those needs and — per the launch plan — must add ZERO protocol surface: v12 is
        /// frozen. NetworkTransform is engine traffic outside our message table, so the
        /// disc replicates without one new byte of Tarsiege protocol. When D-5 predicts
        /// projectiles, this component is what it replaces.</para>
        ///
        /// <para><b>The settings are all budget, not taste.</b> Scale never changes on a
        /// projectile, so its three axes are off — a disc that shipped scale would pay for
        /// it 200 times over. Rotation IS synchronised: <c>Projectile</c> aims the
        /// transform down the velocity vector every tick, and for the mortar and grenade
        /// repeats that arc is the read. Half-float precision and quaternion
        /// synchronisation stay off deliberately: the disc travels hundreds of metres from
        /// the origin at speed and half-float position error grows with distance, which is
        /// the one artefact a fast small object cannot hide.</para>
        ///
        /// <para>Inert offline: with no listening NetworkManager the NetworkObject never
        /// spawns, so this NetworkBehaviour is never initialised and
        /// <c>OfflineBotDirector</c>'s pooled projectiles behave exactly as before.</para>
        /// </summary>
        static void AddProjectileTransformSync(GameObject go)
        {
            var sync = go.GetComponent<Unity.Netcode.Components.NetworkTransform>();
            if (sync == null)
                sync = go.AddComponent<Unity.Netcode.Components.NetworkTransform>();

            sync.InLocalSpace = false;
            sync.Interpolate = true;
            sync.SlerpPosition = false;
            sync.UseQuaternionSynchronization = false;
            sync.UseHalfFloatPrecision = false;
            sync.SyncPositionX = true;
            sync.SyncPositionY = true;
            sync.SyncPositionZ = true;
            sync.SyncRotAngleX = true;
            sync.SyncRotAngleY = true;
            sync.SyncRotAngleZ = true;
            sync.SyncScaleX = false;
            sync.SyncScaleY = false;
            sync.SyncScaleZ = false;
        }

        /// <summary>
        /// The PRESENTATION half of a networked projectile: the explosion a peer that did
        /// not detonate it gets to see.
        ///
        /// <para><b>Why it is needed at all.</b> <c>Projectile.DetonateBound</c> calls
        /// <c>SpawnImpactCue</c> inline, on the peer running the authoritative tick. On a
        /// listen host that peer also renders, which is why the hole never showed in
        /// host-mode play; on a DEDICATED server it renders nothing, so in a real match
        /// the blast happened where nobody could see it. <c>ReplicatedImpactCue</c> reads
        /// the despawn NGO already sends and draws the projectile's own
        /// <c>explosionFxName</c> at its last replicated position — no NetworkVariable, no
        /// RPC, no new byte of Tarsiege protocol.</para>
        ///
        /// <para><b>Ledger-gated for the same reason the identity is.</b> This sits inside
        /// <see cref="SaveProjectile"/>'s declared branch, so it lands on exactly the
        /// projectiles that have a §C11 row and are actually spawned through NGO. An
        /// unledgered projectile never despawns over the network, so the component would
        /// be dead weight on it — and it would also drag a NetworkBehaviour onto a prefab
        /// with no NetworkObject, which NGO logs about at runtime.</para>
        ///
        /// <para><b>Classified PRESENTATION, not composition.</b>
        /// <c>NetworkPrefabCanonicalizer</c> lists it in <c>PresentationComponentTypes</c>
        /// rather than beside <c>NetworkTransform</c> in the composition-only set,
        /// deliberately: NetworkTransform's PRESENCE is a fact peers must agree about
        /// ("this prefab replicates its transform"), while an explosion cue decides
        /// nothing a peer could disagree with. It therefore does not move the D-9 canonical
        /// digest, and adding it does not reopen content approval.</para>
        /// </summary>
        static void AddRemoteImpactCue(GameObject go)
        {
            if (go.GetComponent<Tarsiege.Networking.ReplicatedImpactCue>() == null)
                go.AddComponent<Tarsiege.Networking.ReplicatedImpactCue>();
        }

        static void AddTrail(GameObject go, Color color, float time, float width)
        {
            var trail = go.AddComponent<TrailRenderer>();
            trail.time = time;
            trail.startWidth = width;
            trail.endWidth = 0.01f;
            trail.startColor = color;
            trail.endColor = new Color(color.r, color.g, color.b, 0f);
            trail.sharedMaterial = LoadMat("M_Particle_Add");
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.minVertexDistance = 0.2f;
        }

        static void AddOrbitTrail(GameObject parent, string name, Vector3 localPosition,
            Color color, float time, float width)
        {
            GameObject anchor = Child(parent, name, localPosition);
            AddTrail(anchor, color, time, width);
            TrailRenderer trail = anchor.GetComponent<TrailRenderer>();
            trail.endWidth = 0f;
            trail.minVertexDistance = 0.035f;
            trail.textureMode = LineTextureMode.Stretch;
            trail.widthCurve = new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.68f, 0.72f),
                new Keyframe(1f, 0f));
        }

        static void AddDiscRimEmbers(GameObject discVisual)
        {
            GameObject go = Child(discVisual, "ElementalRim", Vector3.zero);
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.playOnAwake = true;
            main.duration = 1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.30f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.85f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.065f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.35f, 0.18f, 0.035f, 0.98f),
                new Color(0.72f, 0.015f, 0.008f, 0.78f));
            main.maxParticles = 80;

            var emission = ps.emission;
            emission.rateOverTime = 58f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Donut;
            shape.radius = 0.30f;
            shape.donutRadius = 0.035f;
            shape.arcMode = ParticleSystemShapeMultiModeValue.Random;

            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = FadeGradient(Color.white);

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.7f),
                new Keyframe(0.28f, 1.15f),
                new Keyframe(1f, 0f)));

            var noise = ps.noise;
            noise.enabled = true;
            noise.quality = ParticleSystemNoiseQuality.Medium;
            noise.strength = 0.10f;
            noise.frequency = 1.4f;
            noise.scrollSpeed = 0.35f;

            ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = LoadMat("M_Particle_Add");
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.lengthScale = 0.42f;
            renderer.velocityScale = 0.08f;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.sortMode = ParticleSystemSortMode.YoungestInFront;
        }

        static void AddMortarFlightProfile(GameObject mortar, float scale)
        {
            // T1 read: a dense soot column whose inner volume catches acid-green light.
            // The second smoke layer is deliberately translucent so the result remains
            // black ordnance smoke with green highlights, not a flat green ribbon.
            AddProjectileStream(mortar, "HeavySoot", "M_Particle_Smoke",
                new Color(0.17f, 0.18f, 0.145f, 0.82f), new Color(0.022f, 0.029f, 0.021f, 0.64f),
                92f * scale, 0.82f, 2.35f, 0.42f * scale, 1.05f * scale,
                0.38f, 1.15f, 16f, 0.16f * scale, smoke: true, noiseStrength: 0.52f);
            // Combustion smoke keeps green in thinning optical-density seams,
            // reading as a chemical/specular catch instead of a flat green ribbon.
            AddProjectileStream(mortar, "GreenSpecularSmoke", "M_ExplosionCombustion_1",
                new Color(0.92f, 1f, 0.82f, 0.58f), new Color(0.36f, 0.48f, 0.28f, 0.32f),
                36f * scale, 0.55f, 1.55f, 0.28f * scale, 0.72f * scale,
                0.28f, 0.82f, 12f, 0.11f * scale, smoke: true, noiseStrength: 0.38f);
            AddProjectileStream(mortar, "GreenEmberWake", "M_Particle_Add",
                new Color(0.72f, 1f, 0.16f, 1f), new Color(0.12f, 1f, 0.025f, 0.70f),
                24f * scale, 0.12f, 0.38f, 0.025f * scale, 0.075f * scale,
                0.7f, 2.4f, 18f, 0.055f * scale, smoke: false, noiseStrength: 0.08f);
        }

        static void AddProjectileStream(GameObject parent, string name, string materialName,
            Color colorA, Color colorB, float rate, float lifeMin, float lifeMax,
            float sizeMin, float sizeMax, float speedMin, float speedMax,
            float coneAngle, float radius, bool smoke, float noiseStrength)
        {
            // Projectiles face +Z; rotate the emitter so its cone points into the wake.
            GameObject go = Child(parent, name, Vector3.zero, new Vector3(0f, 180f, 0f));
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.playOnAwake = true;
            main.duration = 1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startColor = new ParticleSystem.MinMaxGradient(colorA, colorB);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            main.maxParticles = smoke ? 220 : 120;

            var emission = ps.emission;
            emission.rateOverTime = rate;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = coneAngle;
            shape.radius = radius;
            shape.length = 0.04f;

            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = FadeGradient(Color.white);

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, smoke
                ? new AnimationCurve(
                    new Keyframe(0f, 0.42f),
                    new Keyframe(0.32f, 1f),
                    new Keyframe(1f, 1.75f))
                : new AnimationCurve(
                    new Keyframe(0f, 1f),
                    new Keyframe(0.45f, 0.72f),
                    new Keyframe(1f, 0f)));

            if (noiseStrength > 0f)
            {
                var noise = ps.noise;
                noise.enabled = true;
                noise.quality = ParticleSystemNoiseQuality.Medium;
                noise.strength = noiseStrength;
                noise.frequency = smoke ? 0.55f : 1.4f;
                noise.scrollSpeed = smoke ? 0.24f : 0.65f;
            }

            ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = LoadMat(materialName);
            renderer.renderMode = smoke
                ? ParticleSystemRenderMode.Billboard
                : ParticleSystemRenderMode.Stretch;
            renderer.lengthScale = smoke ? 0f : 0.48f;
            renderer.velocityScale = smoke ? 0f : 0.10f;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.sortMode = smoke
                ? ParticleSystemSortMode.OldestInFront
                : ParticleSystemSortMode.YoungestInFront;
        }

        static Gradient FadeGradient(Color tint)
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(tint, 0f),
                    new GradientColorKey(tint, 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(1f, 0.08f),
                    new GradientAlphaKey(0.72f, 0.55f),
                    new GradientAlphaKey(0f, 1f)
                });
            return gradient;
        }

        // ===================================================================== player

        static void ForgePlayer()
        {
            var go = new GameObject("Player") { layer = GameLayers.Player };

            var controller = go.AddComponent<CharacterController>();
            controller.radius = 0.45f;
            controller.height = 2f;
            controller.center = new Vector3(0f, 1f, 0f);
            controller.stepOffset = 0.45f;
            controller.slopeLimit = 90f;
            controller.skinWidth = 0.06f;
            controller.minMoveDistance = 0f;

            go.AddComponent<GroundProbe>();
            var energy = go.AddComponent<EnergyPool>();
            energy.capacity = 90f;
            energy.regenPerSecond = 18f;

            var health = go.AddComponent<Health>();
            health.maxHealth = 150f;
            health.team = Team.Alpha;
            health.category = HealthCategory.Player;
            health.displayName = "Rider";
            health.destroyOnDeath = false; // RespawnManager keeps the corpse then respawns

            var motor = go.AddComponent<PlayerMotor>();
            motor.armor = DataAsset<ArmorDefinition>(TarsiegePaths.ArmorDir, "Medium");
            // Interior ski-glue, ON for the owner's live feel test. Runtime-classified
            // tunable (SimConfig), zero protocol surface; with the flag on, behaviour
            // diverges from the shipped motor ONLY on InteriorSkiable(16) surfaces —
            // terrain skiing is byte-identical either way (SkiGlueTests
            // OffFlag_BitIdentity_Replay is the measurement).
            motor.experimentalSkiGlue = true;

            go.AddComponent<PlayerInputRelay>();
            var avatar = go.AddComponent<PlayerAvatar>();
            avatar.team = Team.Alpha;
            var weapons = go.AddComponent<WeaponController>();
            go.AddComponent<PackController>();
            go.AddComponent<AmmoInventory>();
            go.AddComponent<InteractionProbe>();

            var targetable = go.AddComponent<TargetableEntity>();
            targetable.team = Team.Alpha;
            targetable.kind = TargetKind.Infantry;
            targetable.aimOffset = new Vector3(0f, 1.2f, 0f);

            // 2D source: doubles as the fire-sound channel (WeaponController.PlayOneShot).
            Audio(go, "jet_loop", loop: true, playOnAwake: false, spatialBlend: 0f, volume: 0.7f);

            var capsuleBody = PrimChild(go, "Body", PrimitiveType.Capsule, "M_HullAlpha",
                new Vector3(0f, 1f, 0f), new Vector3(0.9f, 1f, 0.9f));

            var rig = Child(go, "CameraRig", new Vector3(0f, 1.7f, 0f));
            var director = rig.AddComponent<CameraDirector>();
            director.motor = motor;

            var camGo = Child(rig, "FpsCamera", Vector3.zero);
            var fpsCam = camGo.AddComponent<CinemachineCamera>();
            fpsCam.Priority = 20;
            fpsCam.Lens.FieldOfView = 75f;
            director.fpsCamera = fpsCam;

            // Weapon feel: shot impulses + spring recoil, reading the authored
            // WeaponPresentationProfile assets. The listener extension is what makes
            // the fps vcam actually respond to impulses.
            camGo.AddComponent<CinemachineImpulseListener>();
            var feel = rig.AddComponent<WeaponFeelController>();
            feel.fpsCamera = fpsCam;
            // Whole-viewmodel handling stays visual-only: inertia, locomotion response,
            // landing, equip and wall avoidance offset the active ViewmodelSocket after
            // authored placement without changing the gameplay muzzle or aim camera.
            rig.AddComponent<FirstPersonWeaponMotion>();

            // Camera-space weapon lighting: use the same warm key, cool fill, and cool
            // rear rim directions/intensities as the approved weapon proof renders.
            // Player-only culling keeps the rig from changing terrain or architecture.
            var weaponLighting = rig.AddComponent<FirstPersonWeaponLighting>();
            weaponLighting.Configure(
                WeaponPresentationLight(rig, "WeaponKey",
                    new Vector3(28f, -42f, 0f),
                    new Color(1f, .94f, .84f), 2.6f),
                WeaponPresentationLight(rig, "WeaponFill",
                    new Vector3(12f, 138f, 0f),
                    new Color(.48f, .70f, 1f), 1.35f),
                WeaponPresentationLight(rig, "WeaponRim",
                    new Vector3(-25f, 72f, 8f),
                    new Color(.30f, .52f, 1f), .95f));

            var muzzle = Child(rig, "Muzzle", new Vector3(0f, -0.15f, 0.3f));
            weapons.muzzle = muzzle.transform;

            avatar.cameraRig = rig.transform;

            Child(go, "PackAnchor", new Vector3(0f, 1.25f, -0.3f));

            BuildCharacterVisuals(go, rig, capsuleBody);
            BuildJetpackVisuals(go);
            // First-person flight feel (lean / burn rumble / energy sputter)
            // reads the same motion snapshot the jetpack presentation uses —
            // wired here because BuildJetpackVisuals owns the component.
            director.motionState = go.GetComponent<JetpackMotionState>();
            AddNetworkComponents(go);

            var saved = Save(go, TarsiegePaths.PlayerPrefabDir, "Player");
            // Registered unconditionally rather than through EnsureDeclared: the player
            // is the one prefab whose absence from the list makes a session pointless,
            // so it must not depend on a tool-side ledger file being readable.
            NetworkIdentityForge.Register(saved);
        }

        static Light WeaponPresentationLight(GameObject parent, string name,
            Vector3 localEulerAngles, Color color, float intensity)
        {
            var light = Child(parent, name, Vector3.zero).AddComponent<Light>();
            light.transform.localRotation = Quaternion.Euler(localEulerAngles);
            light.type = LightType.Directional;
            light.color = color;
            light.intensity = intensity;
            light.shadows = LightShadows.None;
            light.renderMode = LightRenderMode.ForcePixel;
            light.cullingMask = 1 << GameLayers.Player;
            light.bounceIntensity = 0f;
            return light;
        }

        /// <summary>
        /// Movement authority for the two-player spike.
        ///
        /// SERVER-authoritative, deliberately, and it is worth knowing why the obvious
        /// alternative is wrong here. Owner authority would feel better during bring-up —
        /// the owner never eats RTT on their own movement — but docs/MULTIPLAYER_PLAN.md
        /// Phase 0 exists precisely to answer "how bad is skiing at 100 ms UNPREDICTED?",
        /// and under owner authority that number cannot be measured at all. Feeling the
        /// latency is the deliverable, not a defect.
        ///
        /// Flip to true only for a bring-up session where you are debugging connection and
        /// ownership rather than movement feel. NetworkPlayerOwnership logs a permanent
        /// server-side warning whenever it is true.
        /// </summary>

        /// <summary>
        /// Makes the SAME prefab valid both offline and in a session. NetworkObject and
        /// NetworkPlayerOwnership are inert with no live
        /// NetworkManager (NetworkPlayerOwnership.Awake already pre-gates for this), so a
        /// separate network variant would only double the GlobalObjectIdHash surface and
        /// give SmokeRunner/ArmorTierTests a second prefab to disagree about.
        ///
        /// The NetworkObject half lives in NetworkIdentityForge, shared with the vehicles;
        /// only the two player-specific behaviours are added here. NetworkPlayerOwnership
        /// carries [RequireComponent(typeof(NetworkObject))], so identity must come first.
        /// </summary>
        static void AddNetworkComponents(GameObject go)
        {
            NetworkIdentityForge.EnsureIdentity(go);

            go.AddComponent<Tarsiege.Networking.NetworkPlayerOwnership>();
            go.AddComponent<Tarsiege.Networking.Presentation.NetworkOwnerPresentationGate>();
        }

        sealed class JetpackRigBuild
        {
            public JetpackRigBinding binding;
        }

        /// <summary>
        /// Three class-specific articulated movement rigs. The root lives under
        /// ThirdPersonBody so first-person renderer suppression includes every tier.
        /// </summary>
        static void BuildJetpackVisuals(GameObject player)
        {
            // This directory is forge-owned. Clearing it first is what makes the
            // generated mesh output deterministic and prevents retired vane/surfboard
            // assets from surviving beside the accepted telescoping rails.
            DeleteAssetsOfType<Mesh>(MeshDir + "Jetpack");
            Transform thirdPersonBody = FindDeep(player.transform, "ThirdPersonBody");
            GameObject parent = thirdPersonBody != null
                ? thirdPersonBody.gameObject
                : player;
            // Medium's measured rest-pose fallback. At runtime the controller follows
            // the active humanoid's upper-chest -> neck frame, so the pack remains
            // between the shoulder blades throughout locomotion and dive animations.
            var root = Child(parent, "Jetpack_X", new Vector3(0f, 1.442f, -0.312f));
            root.transform.localScale = Vector3.one * 0.88f;

            JetpackRigBuild light = BuildLightTurbineJetpackRig(root);
            JetpackRigBuild medium = BuildMediumJetpackRig(root);
            JetpackRigBuild heavy = BuildHeavyJetpackRig(root);

            // Procedural vapor particles are retired in favour of the pooled
            // FX_SonicBoom shockwave. Keep the controller binding null so the active
            // pack contains exactly its nozzle particle systems.
            ParticleSystem snapPs = null;

            var motionState = player.AddComponent<JetpackMotionState>();
            motionState.Configure(root.transform, medium.binding.nozzleTransforms);

            var postures = AssetDatabase.LoadAssetAtPath<JetpackPostureSet>(
                "Assets/Resources/Data/Presentation/JetpackPostures.asset");
            if (postures == null)
                throw new InvalidOperationException(
                    "[PrefabForge] Missing JetpackPostures.asset — run ForgeGameAssets.");

            var controller = player.AddComponent<JetpackVisualController>();
            controller.Configure(
                root.transform,
                new[] { light.binding, medium.binding, heavy.binding },
                motionState, postures,
                AssetDatabase.LoadAssetAtPath<ArtDirectionProfile>(
                    "Assets/Resources/Data/Presentation/ArtDirection.asset"),
                AssetDatabase.LoadAssetAtPath<WakePresentationProfile>(
                    "Assets/Resources/Data/Presentation/WakePresentation.asset"));
            controller.SetVaporSnap(snapPs);
            if (player.GetComponent<JetpackThrowAction>() == null)
                player.AddComponent<JetpackThrowAction>();
            var electricFieldGo = Child(player, "SkiElectricField", Vector3.zero);
            var electricField = electricFieldGo.AddComponent<JetpackSkiElectricField>();
            electricField.Configure(controller, LoadMat("M_JetRibbon_Core"),
                LoadMat("M_SkiRotorDisc"));
        }

        static void DeleteAssetsOfType<T>(string folder) where T : UnityEngine.Object
        {
            if (!AssetDatabase.IsValidFolder(folder)) return;
            string[] guids = AssetDatabase.FindAssets("t:" + typeof(T).Name,
                new[] { folder });
            Array.Sort(guids, StringComparer.Ordinal);
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrEmpty(path)) AssetDatabase.DeleteAsset(path);
            }
        }

        static JetpackRigBuild BuildLightJetpackRig(GameObject root) =>
            AssembleJetpackTierRig(
                root, JetpackArmorTier.Light,
                new[] { "UL", "UR", "LL", "LR" },
                new[]
                {
                    new Vector3(-0.108f, 0.135f, -0.038f),
                    new Vector3( 0.108f, 0.135f, -0.038f),
                    new Vector3(-0.086f,-0.025f, -0.035f),
                    new Vector3( 0.086f,-0.025f, -0.035f),
                },
                new[] { 8f, -8f, 3f, -3f },
                new[] { 0.64f, 0.64f, 0.48f, 0.48f },
                new[] { false, false, true, true });

        static JetpackRigBuild BuildLightTurbineJetpackRig(GameObject root) =>
            AssembleJetpackTierRig(
                root, JetpackArmorTier.Light,
                new[] { "UL", "UR", "LL", "LR" },
                new[]
                {
                    new Vector3(-0.125f, 0.100f, -0.035f),
                    new Vector3( 0.125f, 0.100f, -0.035f),
                    new Vector3(-0.135f,-0.040f, -0.035f),
                    new Vector3( 0.135f,-0.040f, -0.035f),
                },
                new[] { 5f, -5f, -8f, 8f },
                new[] { 0.347f, 0.347f, 0.298f, 0.298f },
                new[] { false, false, true, true },
                lightTurbineStyle: true);

        static JetpackRigBuild BuildMediumJetpackRig(GameObject root) =>
            AssembleJetpackTierRig(
                root, JetpackArmorTier.Medium,
                new[] { "UL", "UR", "LL", "LR" },
                new[]
                {
                    new Vector3(-0.150f, 0.120f, -0.035f),
                    new Vector3( 0.150f, 0.120f, -0.035f),
                    new Vector3(-0.145f,-0.040f, -0.035f),
                    new Vector3( 0.145f,-0.040f, -0.035f),
                },
                new[] { 1f, -1f, -8f, 8f },
                new[] { 0.255f, 0.255f, 0.332f, 0.332f },
                new[] { false, false, true, true });

        static JetpackRigBuild BuildHeavyJetpackRig(GameObject root) =>
            AssembleJetpackTierRig(
                root, JetpackArmorTier.Heavy,
                new[] { "L", "R" },
                new[]
                {
                    new Vector3(-0.205f, 0.175f, -0.035f),
                    new Vector3( 0.205f, 0.175f, -0.035f),
                },
                new[] { -7f, 7f },
                new[] { 0.566f, 0.566f },
                new[] { true, true });

        static JetpackRigBuild AssembleJetpackTierRig(
            GameObject root,
            JetpackArmorTier tier,
            string[] names,
            Vector3[] pivotPositions,
            float[] stowedAngles,
            float[] railLengths,
            bool[] skiRotor,
            bool lightTurbineStyle = false)
        {
            string tierName = tier.ToString();
            var rigRoot = Child(root, "JetRig_" + tierName, Vector3.zero);
            rigRoot.SetActive(tier == JetpackArmorTier.Medium);
            int count = names.Length;
            var pivots = new Transform[count];
            var wingRolls = new Transform[count];
            var nozzles = new Transform[count];
            var telescopingStages = new Transform[count];
            var smoke = new ParticleSystem[count];
            var heat = new ParticleSystem[count];
            var wash = new ParticleSystem[count];
            var ribbons = new RibbonTrail[count];
            var vortices = new RibbonTrail[count];
            var paint = new List<Renderer>(count * 4);
            var accents = new List<Renderer>(count * 3);
            var glows = new List<Renderer>(count);
            var skiElements = new List<Transform>(count);
            var tips = new List<Transform>(count);
            var anchorsByKey = new Dictionary<string, Transform>();
            var attachesByKey = new Dictionary<string, Transform>();
            var barrelsByKey = new Dictionary<string, Transform>();
            var pistonsByKey = new Dictionary<string, Transform>();

            BuildJetpackBaseModel(
                rigRoot, tierName, names, pivotPositions, paint,
                anchorsByKey, barrelsByKey, pistonsByKey);

            for (int i = 0; i < count; i++)
            {
                // Conform each pod to the curved back shell: the torso is not a
                // flat plane, so laterally-offset pods are pushed forward onto a
                // vertical cylinder (radius in pack-local metres) and yawed to
                // face along its surface normal. The wrap lives on this STATIC
                // parent — the runtime pole solver owns the pivot's rotation and
                // would stomp a yaw authored there.
                const float backWrapRadius = 0.34f;
                float px = pivotPositions[i].x;
                float clamped = Mathf.Clamp(px, -backWrapRadius * 0.9f,
                    backWrapRadius * 0.9f);
                float wrapZ = backWrapRadius - Mathf.Sqrt(
                    backWrapRadius * backWrapRadius - clamped * clamped);
                float wrapYaw = -Mathf.Asin(clamped / backWrapRadius) *
                    Mathf.Rad2Deg;
                var conform = Child(rigRoot,
                    "Conform_" + tierName + "_" + names[i],
                    pivotPositions[i] + new Vector3(0f, 0f, wrapZ),
                    new Vector3(0f, wrapYaw, 0f));
                var pivot = Child(conform, "JetPivot_" + tierName + "_" + names[i],
                    Vector3.zero, new Vector3(0f, 0f, stowedAngles[i]));
                pivots[i] = pivot.transform;
                GameObject deployment;
                Transform tip;
                float emitterY;
                float emitterZ;
                if (UseApprovedJetHardwareV3)
                {
                    var roll = Child(pivot,
                        "WingRoll_" + tierName + "_" + names[i], Vector3.zero);
                    wingRolls[i] = roll.transform;
                    deployment = Child(roll, "SkiDeploy_" + names[i], Vector3.zero);
                    BuildApprovedJetHardwareV3Pod(
                        deployment, tierName, names[i], railLengths[i],
                        paint, accents, glows, attachesByKey,
                        out tip, out emitterY, out emitterZ);
                }
                else if (tier == JetpackArmorTier.Heavy)
                {
                    BuildHeavyMacroPodModel(
                        pivot, names[i], railLengths[i], paint, accents, glows,
                        attachesByKey,
                        out deployment, out tip, out emitterY, out emitterZ);
                }
                else
                {
                    deployment = Child(pivot, "SkiDeploy_" + names[i], Vector3.zero);
                    if (tier == JetpackArmorTier.Light)
                    {
                        if (lightTurbineStyle)
                            BuildLightTurbinePodModel(
                                deployment, names[i], railLengths[i],
                                paint, accents, glows, attachesByKey,
                                out tip, out emitterY, out emitterZ);
                        else
                            BuildLightRailModel(
                                deployment, names[i], railLengths[i],
                                paint, accents, glows, attachesByKey,
                                out tip, out emitterY, out emitterZ);
                    }
                    else
                        BuildMediumRailModel(deployment, names[i], railLengths[i],
                            paint, accents, glows, attachesByKey,
                            out tip, out emitterY, out emitterZ);
                }
                tips.Add(tip);
                telescopingStages[i] = tip != null ? tip.parent : null;
                if (skiRotor[i]) skiElements.Add(deployment.transform);

                // Particle systems emit along +Z; +90 X maps them to local -Y.
                var emitter = Child(deployment, "JetEmitter_" + names[i],
                    new Vector3(0f, emitterY, emitterZ), new Vector3(90f, 0f, 0f));
                nozzles[i] = emitter.transform;
                smoke[i] = BuildJetParticles(emitter, "SmokeWisps", true);
                heat[i] = BuildJetParticles(emitter, "HeatCore", false);
                wash[i] = BuildGroundWashParticles(emitter, names[i]);
                ribbons[i] = BuildJetRibbon(emitter, names[i]);
                vortices[i] = BuildJetRibbon(emitter, "Vortex_" + names[i]);
                vortices[i].ConfigureWingtipVortex();
            }

            string[] keys = new string[anchorsByKey.Count];
            anchorsByKey.Keys.CopyTo(keys, 0);
            Array.Sort(keys, StringComparer.Ordinal);
            Transform[] anchors = ResolveActuatorTransforms(keys, anchorsByKey, "anchor");
            Transform[] attaches = ResolveActuatorTransforms(keys, attachesByKey, "attach");
            Transform[] barrels = ResolveActuatorTransforms(keys, barrelsByKey, "barrel");
            Transform[] pistons = ResolveActuatorTransforms(keys, pistonsByKey, "piston");
            LayoutActuators(anchors, attaches, barrels, pistons, rigRoot.transform);

            return new JetpackRigBuild
            {
                binding = new JetpackRigBinding
                {
                    tier = tier,
                    rigRoot = rigRoot.transform,
                    podPivots = pivots,
                    wingRolls = wingRolls,
                    nozzleTransforms = nozzles,
                    telescopingStages = telescopingStages,
                    skiElements = skiElements.ToArray(),
                    retractableTips = tips.ToArray(),
                    smokeParticles = smoke,
                    heatParticles = heat,
                    groundWashParticles = wash,
                    ribbons = ribbons,
                    wingtipVortices = vortices,
                    teamPaint = paint.ToArray(),
                    teamAccents = accents.ToArray(),
                    nozzleGlows = glows.ToArray(),
                    actuatorAnchors = anchors,
                    actuatorAttaches = attaches,
                    actuatorBarrels = barrels,
                    actuatorPistons = pistons,
                },
            };
        }

        static VaporRing BuildVaporRing(GameObject parent)
        {
            var go = Child(parent, "VaporRing", Vector3.zero);
            var filter = go.AddComponent<MeshFilter>();
            var renderer = go.AddComponent<MeshRenderer>();
            // Dedicated rim-lit vapour shell; disabled until the cone is fired.
            renderer.sharedMaterial = LoadMat("M_VaporShell");
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
            var ring = go.AddComponent<VaporRing>();
            ring.Configure(filter, renderer);
            return ring;
        }

        static Material[] JetHardwareV3RestMaterials(string tier, Mesh mesh)
        {
            // Submesh slots authored by the exporter: 0 graphite structure,
            // 1 dark rubber/utility, 2 machined copper collars and keys.
            var source = new[]
            {
                LoadMat("M_JetpackMechanicalV3"),
                LoadMat("M_JetpackDarkV3"),
                LoadMat("M_JetpackCopperV3"),
            };
            var result = new Material[Mathf.Max(1, mesh.subMeshCount)];
            for (int i = 0; i < result.Length; i++)
                result[i] = source[Mathf.Min(i, source.Length - 1)];
            return result;
        }

        static Renderer[] AddJetHardwareV3Section(
            GameObject parent, string tier, string section, int lod,
            List<Renderer> paint, List<Renderer> accents,
            List<Renderer> nozzleGlows, bool stage)
        {
            string prefix = tier + "_" + section;
            Mesh armorMesh = LoadJetHardwareV3Mesh(
                tier, prefix + "Armor_LOD" + lod);
            Mesh restMesh = LoadJetHardwareV3Mesh(
                tier, prefix + "Rest_LOD" + lod);
            Mesh signalMesh = LoadJetHardwareV3Mesh(
                tier, prefix + "Signal_LOD" + lod);

            var armorGo = Child(parent, section + "Armor_LOD" + lod, Vector3.zero);
            Renderer armor = AddMesh(
                armorGo, armorMesh, LoadMat(ApprovedJetHardwareArmorMaterial(tier)));
            paint.Add(armor);

            var restGo = Child(parent, section + "Rest_LOD" + lod, Vector3.zero);
            Renderer rest = AddMesh(
                restGo, restMesh, JetHardwareV3RestMaterials(tier, restMesh));

            var signalGo = Child(parent, section + "Signal_LOD" + lod, Vector3.zero);
            Renderer signal = AddMesh(signalGo, signalMesh, LoadMat("M_JetpackSignalV3"));
            accents.Add(signal);
            // Runtime and tests require exactly one authoritative nozzle-glow renderer
            // per physical wing. Near LOD owns the glow pulse; all LOD signals still
            // receive the shared team-accent property block.
            if (stage && lod == 0 && nozzleGlows != null)
                nozzleGlows.Add(signal);
            return new[] { armor, rest, signal };
        }

        static void ConfigureJetHardwareV3Lods(
            GameObject owner, Renderer[][] renderers)
        {
            var group = owner.AddComponent<LODGroup>();
            group.fadeMode = LODFadeMode.CrossFade;
            group.animateCrossFading = true;
            group.SetLODs(new[]
            {
                new LOD(0.56f, renderers[0]),
                new LOD(0.24f, renderers[1]),
                new LOD(0.075f, renderers[2]),
            });
            group.RecalculateBounds();
        }

        static void BuildApprovedJetHardwareV3Base(
            GameObject root, string tier, string[] corners,
            Vector3[] pivotPositions, List<Renderer> paint,
            Dictionary<string, Transform> actuatorAnchors,
            Dictionary<string, Transform> actuatorBarrels,
            Dictionary<string, Transform> actuatorPistons)
        {
            var model = Child(root, "JetVisual_" + tier + "_Base_V3", Vector3.zero);
            // Preserve the semantic Heavy rail landmark used by ski recovery and
            // prefab audits. It owns no extra visual ribbon or arbitrary hardware.
            if (tier == "Heavy")
                Child(model, "HeavyInnerRail", new Vector3(0f, -0.045f, -0.012f));
            var lodRenderers = new Renderer[3][];
            for (int lod = 0; lod < 3; lod++)
            {
                var lodRoot = Child(model, "Base_LOD" + lod, Vector3.zero);
                lodRenderers[lod] = AddIntegratedJetHardwareV3BaseSection(
                    lodRoot, tier, lod, paint);
            }
            ConfigureJetHardwareV3Lods(model, lodRenderers);

            float cupRadius = tier == "Light" ? 0.043f :
                tier == "Heavy" ? 0.058f : 0.049f;
            Mesh barrelMesh = BuildActuatorSegmentMesh(
                "jetpack_v2_" + tier.ToLowerInvariant() + "_actuator_barrel",
                0.0085f, 8);
            Mesh pistonMesh = BuildActuatorSegmentMesh(
                "jetpack_v2_" + tier.ToLowerInvariant() + "_actuator_piston",
                0.0052f, 8);
            for (int i = 0; i < corners.Length; i++)
            {
                for (int rail = 0; rail < 2; rail++)
                {
                    string suffix = rail == 0 ? "A" : "B";
                    string key = tier + "_" + corners[i] + "_" + suffix;
                    float side = rail == 0 ? -1f : 1f;
                    Vector3 anchorPosition = new Vector3(
                        pivotPositions[i].x + side * cupRadius * 0.82f,
                        pivotPositions[i].y + (i < 2 ? 0.032f : -0.026f),
                        -0.018f);
                    var anchor = Child(model,
                        tier + "ActuatorAnchor_" + corners[i] + "_" + suffix,
                        anchorPosition);
                    var barrel = Child(anchor,
                        tier + "ActuatorBarrel_" + corners[i] + "_" + suffix,
                        Vector3.zero);
                    AddMesh(barrel, barrelMesh, LoadMat("M_JetpackMechanicalV3"));
                    var piston = Child(anchor,
                        tier + "ActuatorPiston_" + corners[i] + "_" + suffix,
                        Vector3.zero);
                    AddMesh(piston, pistonMesh, LoadMat("M_JetpackPiston"));
                    actuatorAnchors.Add(key, anchor.transform);
                    actuatorBarrels.Add(key, barrel.transform);
                    actuatorPistons.Add(key, piston.transform);
                }
            }
        }

        static Renderer[] AddIntegratedJetHardwareV3BaseSection(
            GameObject parent, string tier, int lod, List<Renderer> paint)
        {
            // The imported V3 base shell was an assembly of disconnected beveled
            // boxes. Keep its genuine sockets, actuators and signal hardware, but
            // replace the cosmetic slab with two thin formed scapular panels that
            // follow the back and preserve a central service channel.
            Mesh armorMesh = BuildIntegratedJetHardwareBackplateMesh(tier, lod);
            Mesh restMesh = LoadJetHardwareV3Mesh(
                tier, tier + "_BaseRest_LOD" + lod);
            Mesh signalMesh = LoadJetHardwareV3Mesh(
                tier, tier + "_BaseSignal_LOD" + lod);

            var armorGo = Child(parent, "BaseArmor_LOD" + lod, Vector3.zero);
            Renderer armor = AddMesh(
                armorGo, armorMesh, LoadMat(ApprovedJetHardwareArmorMaterial(tier)));
            paint.Add(armor);

            // Backplate greeble: the loft predates the hardware detail pass and
            // was the plainest surface left on the pack. Each scapular spine
            // gets a recessed louver vent and a copper intake lip; LOD2 skips
            // them (subpixel at that range).
            Renderer vents = null;
            Renderer intakes = null;
            if (lod < 2)
            {
                var ventGo = Child(parent, "BaseVents_LOD" + lod, Vector3.zero);
                vents = AddMesh(ventGo,
                    BuildBackplateVentMesh(tier, lod, false),
                    LoadMat("M_JetpackMechanicalV3"));
                var intakeGo = Child(parent, "BaseIntakes_LOD" + lod, Vector3.zero);
                intakes = AddMesh(intakeGo,
                    BuildBackplateVentMesh(tier, lod, true),
                    LoadMat("M_JetpackCopperV3"));
            }

            var restGo = Child(parent, "BaseRest_LOD" + lod, Vector3.zero);
            float depthScale = tier == "Light" ? 0.68f :
                tier == "Heavy" ? 0.80f : 0.74f;
            restGo.transform.localScale = new Vector3(1f, 1f, depthScale);
            restGo.transform.localPosition = new Vector3(0f, 0f, 0.004f);
            Renderer rest = AddMesh(
                restGo, restMesh, JetHardwareV3RestMaterials(tier, restMesh));

            var signalGo = Child(parent, "BaseSignal_LOD" + lod, Vector3.zero);
            Renderer signal = AddMesh(
                signalGo, signalMesh, LoadMat("M_JetpackSignalV3"));
            // Every renderer must ride the LODGroup list — an unlisted renderer
            // draws at every LOD simultaneously and z-fights its own copies.
            return vents != null
                ? new[] { armor, rest, signal, vents, intakes }
                : new[] { armor, rest, signal };
        }

        static Mesh BuildIntegratedJetHardwareBackplateMesh(string tier, int lod)
        {
            float halfHeight;
            float profileX;
            float profileZ;
            Vector2[] stations;
            float[] z;
            float[] scaleX;
            float[] scaleZ;
            float[] roll;

            if (tier == "Light")
            {
                halfHeight = 0.125f;
                profileX = 0.052f;
                profileZ = 0.012f;
                stations = new[]
                {
                    new Vector2(.070f,  1.00f),
                    new Vector2(.077f,  .73f),
                    new Vector2(.091f,  .38f),
                    new Vector2(.105f,  .00f),
                    new Vector2(.100f, -.36f),
                    new Vector2(.084f, -.72f),
                    new Vector2(.065f, -1.00f),
                };
                z = new[] { .008f, .005f, .003f, .002f, .004f, .007f, .010f };
                scaleX = new[] { .34f, .58f, .84f, 1.00f, .88f, .62f, .28f };
                scaleZ = new[] { .55f, .74f, .92f, 1.00f, .90f, .70f, .42f };
                roll = new[] { -10f, -8f, -4f, 0f, 3f, 7f, 12f };
            }
            else if (tier == "Heavy")
            {
                halfHeight = 0.170f;
                profileX = 0.090f;
                profileZ = 0.019f;
                stations = new[]
                {
                    // Keep the opening tangent nearly vertical so the transported
                    // loft frame stays aligned to the back plane on this broad tier.
                    new Vector2(.135f,  1.00f),
                    new Vector2(.145f,  .75f),
                    new Vector2(.158f,  .40f),
                    new Vector2(.170f,  .00f),
                    new Vector2(.163f, -.36f),
                    new Vector2(.135f, -.72f),
                    new Vector2(.100f, -1.00f),
                };
                z = new[] { .012f, .008f, .003f, .000f, .003f, .008f, .014f };
                scaleX = new[] { .42f, .66f, .90f, 1.00f, .91f, .68f, .36f };
                scaleZ = new[] { .72f, .84f, .96f, 1.00f, .94f, .78f, .58f };
                roll = new[] { -5f, -4f, -2f, 0f, 2f, 4f, 7f };
            }
            else
            {
                halfHeight = 0.145f;
                profileX = 0.062f;
                profileZ = 0.015f;
                stations = new[]
                {
                    new Vector2(.078f,  1.00f),
                    new Vector2(.090f,  .73f),
                    new Vector2(.112f,  .38f),
                    new Vector2(.130f,  .00f),
                    new Vector2(.122f, -.36f),
                    new Vector2(.100f, -.72f),
                    new Vector2(.075f, -1.00f),
                };
                z = new[] { .010f, .006f, .003f, .001f, .003f, .007f, .012f };
                scaleX = new[] { .38f, .62f, .86f, 1.00f, .89f, .64f, .32f };
                scaleZ = new[] { .64f, .78f, .94f, 1.00f, .91f, .74f, .50f };
                roll = new[] { -7f, -5f, -3f, 0f, 2f, 5f, 9f };
            }

            var b = new MeshBuilder();
            for (int side = -1; side <= 1; side += 2)
            {
                var spine = new Vector3[stations.Length];
                var sideRoll = new float[roll.Length];
                for (int i = 0; i < stations.Length; i++)
                {
                    spine[i] = new Vector3(
                        side * stations[i].x,
                        halfHeight * stations[i].y,
                        z[i]);
                    sideRoll[i] = side * roll[i];
                }
                b.LoftRolledEnds(
                    spine,
                    ChamferedBackplateProfile(profileX, profileZ),
                    lod == 0 ? .0030f : .0020f,
                    scaleX, scaleZ, sideRoll);
            }

            string assetName = "jetpack_v3_" + tier.ToLowerInvariant() +
                               "_integrated_backplate_lod" + lod;
            return Forge.CreateAsset(
                b.Build(assetName, 24f),
                MeshDir + "Jetpack/" + assetName + ".asset");
        }

        /// <summary>
        /// Louver vents (mechanical) or intake lips (copper) mounted on the
        /// rear face of both scapular spines. Sized from the same tier tables
        /// as the backplate loft so they sit on the shell across classes.
        /// </summary>
        static Mesh BuildBackplateVentMesh(string tier, int lod, bool intakes)
        {
            float halfHeight = tier == "Light" ? 0.125f :
                tier == "Heavy" ? 0.170f : 0.145f;
            float spineX = tier == "Light" ? 0.105f :
                tier == "Heavy" ? 0.170f : 0.130f;
            float profileZ = tier == "Light" ? 0.012f :
                tier == "Heavy" ? 0.019f : 0.015f;
            float rearZ = -(profileZ + 0.004f);
            float unit = tier == "Heavy" ? 1.25f : tier == "Light" ? 0.95f : 1f;

            var builder = new MeshBuilder();
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * spineX * 0.92f;
                if (intakes)
                {
                    // Forward-raked intake lip near the shoulder line.
                    Matrix4x4 lip = Matrix4x4.TRS(
                        new Vector3(x, halfHeight * 0.62f, rearZ - 0.006f),
                        Quaternion.Euler(24f, 0f, side * 6f),
                        Vector3.one);
                    builder.ChamferBox(lip,
                        new Vector3(0.040f, 0.016f, 0.014f) * unit, 0.003f);
                    continue;
                }

                // Recessed louver frame with three angled slats mid-spine.
                Matrix4x4 frame = Matrix4x4.TRS(
                    new Vector3(x, halfHeight * 0.08f, rearZ),
                    Quaternion.Euler(0f, 0f, side * 4f),
                    Vector3.one);
                builder.ChamferBox(frame,
                    new Vector3(0.046f, 0.058f, 0.008f) * unit, 0.002f);
                int slats = lod == 0 ? 3 : 2;
                for (int slat = 0; slat < slats; slat++)
                {
                    float y = halfHeight * 0.08f +
                        (slat - (slats - 1) * 0.5f) * 0.017f * unit;
                    Matrix4x4 louver = Matrix4x4.TRS(
                        new Vector3(x, y, rearZ - 0.006f),
                        Quaternion.Euler(38f, 0f, side * 4f),
                        Vector3.one);
                    builder.Box(louver,
                        new Vector3(0.040f, 0.012f, 0.0025f) * unit);
                }
            }
            string assetName = "jetpack_v3_" + tier.ToLowerInvariant() +
                (intakes ? "_backplate_intakes_lod" : "_backplate_vents_lod") + lod;
            return Forge.CreateAsset(
                builder.Build(assetName, 40f),
                MeshDir + "Jetpack/" + assetName + ".asset");
        }

        static Vector2[] ChamferedBackplateProfile(
            float halfWidth, float halfDepth)
        {
            float widthBevel = halfWidth * .14f;
            float depthBevel = halfDepth * .46f;
            return new[]
            {
                new Vector2(-halfWidth + widthBevel, -halfDepth),
                new Vector2( halfWidth - widthBevel, -halfDepth),
                new Vector2( halfWidth, -halfDepth + depthBevel),
                new Vector2( halfWidth,  halfDepth - depthBevel),
                new Vector2( halfWidth - widthBevel,  halfDepth),
                new Vector2(-halfWidth + widthBevel,  halfDepth),
                new Vector2(-halfWidth,  halfDepth - depthBevel),
                new Vector2(-halfWidth, -halfDepth + depthBevel),
            };
        }

        static void BuildApprovedJetHardwareV3Pod(
            GameObject deployment, string tier, string corner, float length,
            List<Renderer> paint, List<Renderer> accents,
            List<Renderer> nozzleGlows,
            Dictionary<string, Transform> actuatorAttaches,
            out Transform tip, out float emitterY, out float emitterZ)
        {
            string section = tier == "Heavy"
                ? "Wing"
                : corner.StartsWith("U", StringComparison.Ordinal)
                    ? "WingUpper"
                    : "WingLower";
            var model = Child(deployment,
                "JetVisual_" + tier + "_WingV3_" + corner, Vector3.zero);
            var stage = Child(model, tier + "TelescopingStage",
                Vector3.zero);
            var lodRenderers = new Renderer[3][];
            for (int lod = 0; lod < 3; lod++)
            {
                var lodRoot = Child(stage, section + "_LOD" + lod, Vector3.zero);
                lodRenderers[lod] = AddJetHardwareV3Section(
                    lodRoot, tier, section, lod,
                    paint, accents, nozzleGlows, true);
            }
            ConfigureJetHardwareV3Lods(model, lodRenderers);

            float rootHalf = tier == "Light" ? 0.052f :
                tier == "Heavy" ? 0.142f : 0.082f;
            for (int rail = 0; rail < 2; rail++)
            {
                string suffix = rail == 0 ? "A" : "B";
                float side = rail == 0 ? -1f : 1f;
                var attach = Child(model,
                    tier + "ActuatorAttach_" + corner + "_" + suffix,
                    new Vector3(side * rootHalf * 0.78f,
                        -length * 0.18f, -0.006f));
                actuatorAttaches.Add(
                    tier + "_" + corner + "_" + suffix, attach.transform);
            }

            var tipObject = Child(stage, "RetractableTip_" + corner,
                new Vector3(0f, -length, 0f));
            tip = tipObject.transform;
            emitterY = -length;
            emitterZ = 0f;
        }

        [MenuItem("Let Gravity Wait/Frame Flight/Validate Approved V3 Mesh Library")]
        internal static void ValidateApprovedJetHardwareV3Library()
        {
            ConfigureJetHardwareV3Importers();
            foreach (string tier in new[] { "Light", "Medium", "Heavy" })
            {
                int[] triangles = new int[3];
                string[] sections = tier == "Heavy"
                    ? new[] { "Base", "Wing" }
                    : new[] { "Base", "WingUpper", "WingLower" };
                foreach (string section in sections)
                    foreach (string zone in new[] { "Armor", "Rest", "Signal" })
                        for (int lod = 0; lod < 3; lod++)
                        {
                            Mesh mesh = LoadJetHardwareV3Mesh(
                                tier, tier + "_" + section + zone + "_LOD" + lod);
                            if (mesh.uv == null || mesh.uv.Length != mesh.vertexCount)
                                throw new InvalidOperationException(
                                    "[JetHardwareV3] Missing UV0: " + mesh.name);
                            triangles[lod] += mesh.triangles.Length / 3;
                        }
                Debug.Log("[JetHardwareV3] " + tier +
                    " approved library triangles LOD0/1/2 = " +
                    triangles[0] + "/" + triangles[1] + "/" + triangles[2]);
            }
        }

        static void BuildJetpackBaseModel(
            GameObject root, string tier, string[] corners,
            Vector3[] pivotPositions, List<Renderer> paint,
            Dictionary<string, Transform> actuatorAnchors,
            Dictionary<string, Transform> actuatorBarrels,
            Dictionary<string, Transform> actuatorPistons)
        {
            if (UseApprovedJetHardwareV3)
            {
                BuildApprovedJetHardwareV3Base(
                    root, tier, corners, pivotPositions, paint,
                    actuatorAnchors, actuatorBarrels, actuatorPistons);
                return;
            }
            var model = Child(root, "JetVisual_" + tier + "_Base", Vector3.zero);

            // Compound-curved scapular chassis copied from the accepted reference
            // assembly.  A dark structural shell cups the back; a smaller armor inset,
            // transverse ribs and a segmented power spine stop it reading as a pair
            // of featureless vertical planks.
            float width = tier == "Light" ? 0.064f : tier == "Heavy" ? 0.108f : 0.072f;
            float height = tier == "Light" ? 0.280f : tier == "Heavy" ? 0.340f : 0.310f;
            float depth = tier == "Light" ? 0.023f : tier == "Heavy" ? 0.034f : 0.028f;
            float centerX = tier == "Light" ? 0.052f : tier == "Heavy" ? 0.086f : 0.062f;

            for (int side = -1; side <= 1; side += 2)
            {
                string suffix = side < 0 ? "L" : "R";
                Mesh fairing = BuildScapularFairingMesh(
                    "jetpack_" + tier.ToLowerInvariant() + "_fairing_" + suffix.ToLowerInvariant(),
                    side, centerX, width, height, depth);
                var shell = Child(model, tier + "ScapularFairing" + suffix, Vector3.zero);
                AddMesh(shell, fairing, LoadMat("M_JetpackMechanical"));

                Mesh inset = BuildScapularFairingMesh(
                    "jetpack_" + tier.ToLowerInvariant() + "_fairing_inset_" + suffix.ToLowerInvariant(),
                    side, centerX, width * .66f, height * .88f, depth * .62f);
                var insetGo = Child(model, tier + "ScapularArmorInset" + suffix,
                    new Vector3(0f, 0f, -depth * .58f));
                paint.Add(AddMesh(insetGo, inset, LoadMat(JetpackArmorMaterial(tier))));

                float[] ribY = { .115f, .035f, -.055f };
                for (int rib = 0; rib < ribY.Length; rib++)
                {
                    float z = -depth * .92f;
                    PrimChild(model, tier + "BackRib" + suffix + rib,
                        PrimitiveType.Cube, JetpackTrimMaterial(tier),
                        new Vector3(side * (centerX + ribY[rib] * .055f), ribY[rib], z),
                        new Vector3(width * .62f, .014f, .010f),
                        new Vector3(0f, 0f, side * (8f - rib * 7f)));
                    Mesh fastener = BuildHemisphereMesh(
                        "jetpack_" + tier.ToLowerInvariant() + "_back_fastener_" +
                        suffix.ToLowerInvariant() + rib, .0055f, 6);
                    var fastenerGo = Child(model,
                        tier + "BackFastener" + suffix + rib,
                        new Vector3(side * (centerX + width * .21f), ribY[rib], z - .006f),
                        new Vector3(-90f, 0f, 0f), new Vector3(1f, .46f, 1f));
                    AddMesh(fastenerGo, fastener, LoadMat("M_JetpackMechanical"));
                }
            }

            float[] bridgeY = { .125f, .045f, -.050f };
            for (int i = 0; i < bridgeY.Length; i++)
            {
                float bridgeWidth = centerX * (i == 1 ? 1.42f : 1.18f);
                PrimChild(model, tier + "BackBridge" + i, PrimitiveType.Cube,
                    "M_JetpackMechanical", new Vector3(0f, bridgeY[i], .002f),
                    new Vector3(bridgeWidth, .018f, .018f));
                PrimChild(model, tier + "PowerSpine" + i, PrimitiveType.Cube,
                    i == 1 ? "M_JetpackSignal" : JetpackTrimMaterial(tier),
                    new Vector3(0f, .100f - i * .065f, -.016f),
                    new Vector3(.018f, .043f, .010f));
            }

            // Shallow socket cups remain fixed to the fairings while their
            // circular inner collars rotate. Keeping the cups almost flush is what
            // gives the connector its recessed, integrated profile from above.
            float cupRadius = tier == "Light" ? 0.043f : tier == "Heavy" ? 0.058f : 0.049f;
            float cupDepth = tier == "Heavy" ? 0.008f : 0.006f;
            Mesh barrelMesh = BuildActuatorSegmentMesh(
                "jetpack_" + tier.ToLowerInvariant() + "_actuator_barrel", 0.0085f, 8);
            Mesh pistonMesh = BuildActuatorSegmentMesh(
                "jetpack_" + tier.ToLowerInvariant() + "_actuator_piston", 0.0052f, 8);
            for (int i = 0; i < corners.Length; i++)
            {
                PrimChild(model, tier + "RecessCup" + i, PrimitiveType.Cylinder,
                    "M_JetpackMechanical", new Vector3(
                        pivotPositions[i].x, pivotPositions[i].y, -0.025f),
                    new Vector3(cupRadius, cupDepth, cupRadius), new Vector3(90f, 0f, 0f));

                for (int rail = 0; rail < 2; rail++)
                {
                    string suffix = rail == 0 ? "A" : "B";
                    string key = tier + "_" + corners[i] + "_" + suffix;
                    float side = rail == 0 ? -1f : 1f;
                    Vector3 anchorPosition = new Vector3(
                        pivotPositions[i].x + side * cupRadius * 0.82f,
                        pivotPositions[i].y + (i < 2 ? 0.032f : -0.026f),
                        -0.018f);
                    var anchor = Child(model,
                        tier + "ActuatorAnchor_" + corners[i] + "_" + suffix,
                        anchorPosition);
                    var barrel = Child(anchor,
                        tier + "ActuatorBarrel_" + corners[i] + "_" + suffix,
                        Vector3.zero);
                    AddMesh(barrel, barrelMesh, LoadMat("M_JetpackMechanicalV3"));
                    var piston = Child(anchor,
                        tier + "ActuatorPiston_" + corners[i] + "_" + suffix,
                        Vector3.zero);
                    AddMesh(piston, pistonMesh, LoadMat("M_JetpackPiston"));
                    actuatorAnchors.Add(key, anchor.transform);
                    actuatorBarrels.Add(key, barrel.transform);
                    actuatorPistons.Add(key, piston.transform);
                }
            }
        }

        static Mesh BuildScapularFairingMesh(
            string assetName, int side, float centerX, float width, float height, float depth)
        {
            float half = height * 0.5f;
            var spine = new[]
            {
                new Vector3(side * (centerX * 0.76f),  half,        0.012f),
                new Vector3(side * (centerX * 0.92f),  half * .45f, 0.006f),
                new Vector3(side * (centerX * 1.08f), -half * .30f, 0.003f),
                new Vector3(side * (centerX * 0.82f), -half,        0.010f),
            };
            var b = new MeshBuilder();
            b.LoftRolledEnds(spine,
                MeshBuilder.SuperEllipsePoints(12, width, depth, 3.6f), 0.002f,
                new[] { .50f, 1f, .92f, .42f },
                new[] { .72f, 1f, .92f, .66f });
            return Forge.CreateAsset(b.Build(assetName, 35f),
                MeshDir + "Jetpack/" + assetName + ".asset");
        }

        static string JetpackArmorMaterial(string tier) =>
            "M_Jetpack" + tier + "Armor";

        static string ApprovedJetHardwareArmorMaterial(string tier) =>
            // The formed hardware uses the same armor-family shader, authored PBR
            // maps, paint mask, wear, roughness, and team property-block contract as
            // the class model. The retired V2 flat URP coating is intentionally not
            // part of the production path.
            "M_Jetpack" + tier + "Armor";

        static string JetpackTrimMaterial(string tier) =>
            "M_Jetpack" + tier + "Trim";

        static Transform BuildRetractableJetpackTip(
            GameObject parent,
            string tier,
            string corner,
            float length,
            float localY)
        {
            string assetName = "jetpack_" + tier.ToLowerInvariant() +
                               "_retractable_tip_" + corner.ToLowerInvariant();
            var b = new MeshBuilder();
            var spine = new[]
            {
                Vector3.zero,
                new Vector3(0f, -length * 0.62f, 0.006f),
                new Vector3(0f, -length, 0.002f),
            };
            b.LoftRolledEnds(
                spine,
                MeshBuilder.SuperEllipsePoints(8, 0.027f, 0.014f, 3.2f),
                0.001f,
                new[] { 1f, 0.58f, 0.025f },
                new[] { 1f, 0.72f, 0.04f });
            Mesh mesh = SaveJetpackMesh(assetName, b);
            var tip = Child(parent, "RetractableTip_" + corner,
                new Vector3(0f, localY, -0.018f));
            AddMesh(tip, mesh, LoadMat(JetpackTrimMaterial(tier)));
            return tip.transform;
        }

        static void BuildLightRailModel(
            GameObject deployment, string corner, float length,
            List<Renderer> paint, List<Renderer> accents,
            List<Renderer> nozzleGlows,
            Dictionary<string, Transform> actuatorAttaches,
            out Transform tip, out float emitterY, out float emitterZ)
        {
            BuildTelescopingRailModel(
                deployment, "Light", corner, length, .105f, .34f,
                paint, accents, nozzleGlows, actuatorAttaches,
                out tip, out emitterY, out emitterZ);
        }

        static void BuildLightTurbinePodModel(
            GameObject deployment, string corner, float length,
            List<Renderer> paint, List<Renderer> accents,
            List<Renderer> nozzleGlows,
            Dictionary<string, Transform> actuatorAttaches,
            out Transform tip, out float emitterY, out float emitterZ)
        {
            const string tier = "Light";
            const float radius = .052f;
            const float receiverStart = -.080f;
            float receiverLength = length * .46f;
            float stageLength = length * .54f;

            var model = Child(deployment,
                "JetVisual_Light_Turbine_" + corner, Vector3.zero);
            BuildRailJointHardware(model, tier, corner, radius * 2f, false);
            Transform exposedBall = model.transform.Find(corner + "_BallSocket");
            if (exposedBall != null)
            {
                MeshRenderer ballRenderer = exposedBall.GetComponent<MeshRenderer>();
                MeshFilter ballFilter = exposedBall.GetComponent<MeshFilter>();
                if (ballRenderer != null)
                    UnityEngine.Object.DestroyImmediate(ballRenderer);
                if (ballFilter != null)
                    UnityEngine.Object.DestroyImmediate(ballFilter);
                exposedBall.gameObject.SetActive(false);
            }
            PrimChild(model, corner + "_TurbineMountStud",
                PrimitiveType.Cylinder, "M_JetpackMechanical",
                new Vector3(0f, .004f, 0f),
                new Vector3(radius * .46f, .015f, radius * .46f));
            PrimChild(model, corner + "_TurbineTopCowl",
                PrimitiveType.Cylinder, "M_JetpackDark",
                new Vector3(0f, -.035f, 0f),
                new Vector3(radius * 2.10f, .025f, radius * 2.10f));
            PrimChild(model, corner + "_TurbineTopCap",
                PrimitiveType.Cylinder, "M_JetpackLightTrim",
                new Vector3(0f, -.008f, 0f),
                new Vector3(radius * 1.92f, .005f, radius * 1.92f));

            Mesh receiverMesh = BuildLightTurbineShellMesh(
                "jetpack_light_turbine_receiver_" + corner.ToLowerInvariant(),
                receiverStart, receiverLength, radius, radius * .93f);
            var receiver = Child(model, "LightTurbineReceiver", Vector3.zero);
            paint.Add(AddMesh(receiver, receiverMesh,
                LoadMat("M_JetpackLightArmor")));

            float receiverCenter = receiverStart - receiverLength * .50f;
            for (int band = 0; band < 5; band++)
            {
                float y = receiverStart - receiverLength * (.08f + band * .205f);
                PrimChild(model, corner + "_TurbineBand_" + band,
                    PrimitiveType.Cylinder, "M_JetpackLightTrim",
                    new Vector3(0f, y, 0f),
                    new Vector3(radius * 2.08f, .006f, radius * 2.08f));
            }

            for (int rib = 0; rib < 8; rib++)
            {
                float angle = rib * 45f;
                float radians = angle * Mathf.Deg2Rad;
                PrimChild(model, corner + "_TurbineRib_" + rib,
                    PrimitiveType.Cube, "M_JetpackDark",
                    new Vector3(
                        Mathf.Sin(radians) * radius,
                        receiverCenter,
                        Mathf.Cos(radians) * radius),
                    new Vector3(.010f, receiverLength * .74f, .008f),
                    new Vector3(0f, angle, 0f));
            }

            var receiverEnergy = PrimChild(model,
                corner + "_TurbinePowerSpine", PrimitiveType.Cube,
                "M_JetpackSignal",
                new Vector3(0f, receiverCenter, -radius - .006f),
                new Vector3(.016f, receiverLength * .44f, .006f));
            accents.Add(receiverEnergy.GetComponent<MeshRenderer>());

            for (int rail = 0; rail < 2; rail++)
            {
                string suffix = rail == 0 ? "A" : "B";
                float side = rail == 0 ? -1f : 1f;
                var attach = Child(model,
                    tier + "ActuatorAttach_" + corner + "_" + suffix,
                    new Vector3(
                        side * radius * .82f, receiverCenter, -radius * .18f));
                actuatorAttaches.Add(
                    tier + "_" + corner + "_" + suffix, attach.transform);
            }

            float stageStart = receiverStart - receiverLength;
            var stage = Child(model, "LightTelescopingStage", Vector3.zero);
            Mesh stageMesh = BuildLightTurbineShellMesh(
                "jetpack_light_turbine_stage_" + corner.ToLowerInvariant(),
                stageStart, stageLength, radius * .88f, radius * .58f);
            paint.Add(AddMesh(stage, stageMesh,
                LoadMat("M_JetpackLightArmor")));

            float stageCenter = stageStart - stageLength * .50f;
            for (int band = 0; band < 4; band++)
            {
                float y = stageStart - stageLength * (.10f + band * .235f);
                PrimChild(stage, corner + "_StageBand_" + band,
                    PrimitiveType.Cylinder,
                    band == 3 ? "M_JetpackDark" : "M_JetpackLightTrim",
                    new Vector3(0f, y, 0f),
                    new Vector3(radius * 1.84f, .005f, radius * 1.84f));
            }

            for (int petal = 0; petal < 8; petal++)
            {
                float angle = petal * 45f;
                float radians = angle * Mathf.Deg2Rad;
                PrimChild(stage, corner + "_ExhaustPetal_" + petal,
                    PrimitiveType.Cube, "M_JetpackDark",
                    new Vector3(
                        Mathf.Sin(radians) * radius * .78f,
                        stageCenter - stageLength * .06f,
                        Mathf.Cos(radians) * radius * .78f),
                    new Vector3(.008f, stageLength * .66f, .007f),
                    new Vector3(0f, angle, 0f));
            }

            var stageEnergy = PrimChild(stage,
                corner + "_StagePowerSpine", PrimitiveType.Cube,
                "M_JetpackSignal",
                new Vector3(0f, stageCenter, -radius * .84f),
                new Vector3(.012f, stageLength * .38f, .005f));
            accents.Add(stageEnergy.GetComponent<MeshRenderer>());

            float tipY = stageStart - stageLength - .012f;
            var tipObject = Child(stage, "RetractableTip_" + corner,
                new Vector3(0f, tipY, 0f));
            PrimChild(tipObject, corner + "_TurbineTipCollar",
                PrimitiveType.Cylinder, "M_JetpackLightTrim", Vector3.zero,
                new Vector3(radius * 1.10f, .008f, radius * 1.10f));
            tip = tipObject.transform;

            emitterY = tipY - .017f;
            emitterZ = 0f;
            PrimChild(stage, corner + "_TurbineNozzleCavity",
                PrimitiveType.Cylinder, "M_JetpackDark",
                new Vector3(0f, emitterY, 0f),
                new Vector3(radius * 1.02f, .007f, radius * 1.02f));
            var glow = PrimChild(stage, corner + "_TurbineNozzleGlow",
                PrimitiveType.Cylinder, "M_JetpackSignal",
                new Vector3(0f, emitterY - .002f, 0f),
                new Vector3(radius * .62f, .005f, radius * .62f));
            Renderer glowRenderer = glow.GetComponent<MeshRenderer>();
            accents.Add(glowRenderer);
            nozzleGlows.Add(glowRenderer);

            BatchStaticPodRenderers(
                model, tier, corner, paint, accents, nozzleGlows);
        }

        static Mesh BuildLightTurbineShellMesh(
            string assetName,
            float startY,
            float length,
            float topRadius,
            float bottomRadius)
        {
            var builder = new MeshBuilder();
            var spine = new[]
            {
                new Vector3(0f, startY, 0f),
                new Vector3(0f, startY - length * .48f, 0f),
                new Vector3(0f, startY - length, 0f),
            };
            float bottomScale = bottomRadius / Mathf.Max(.0001f, topRadius);
            builder.LoftRolledEnds(
                spine,
                MeshBuilder.SuperEllipsePoints(16, topRadius, topRadius, 2f),
                .003f,
                new[] { 1f, .985f, bottomScale },
                new[] { 1f, .985f, bottomScale });
            return Forge.CreateAsset(
                builder.Build(assetName, 48f),
                MeshDir + "JetpackVariants/LightTurbine/" + assetName + ".asset");
        }

        static void SwapLightTurbineToFieldMaterials(GameObject root)
        {
            const string fieldRoot =
                "Assets/Content/MaterialVariants/Wings/Materials/Field/";
            foreach (Renderer renderer in
                     root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material current = materials[i];
                    if (current == null) continue;
                    Material field = AssetDatabase.LoadAssetAtPath<Material>(
                        fieldRoot + current.name + "_Field.mat");
                    if (field == null) continue;
                    materials[i] = field;
                    changed = true;
                }
                if (changed) renderer.sharedMaterials = materials;
            }
        }

        static void BuildMediumRailModel(
            GameObject deployment, string corner, float length,
            List<Renderer> paint, List<Renderer> accents,
            List<Renderer> nozzleGlows,
            Dictionary<string, Transform> actuatorAttaches,
            out Transform tip, out float emitterY, out float emitterZ)
        {
            BuildTelescopingRailModel(
                deployment, "Medium", corner, length, .115f, .47f,
                paint, accents, nozzleGlows, actuatorAttaches,
                out tip, out emitterY, out emitterZ);
        }

        static void BuildHeavyMacroPodModel(
            GameObject pivot, string corner, float length,
            List<Renderer> paint, List<Renderer> accents,
            List<Renderer> nozzleGlows,
            Dictionary<string, Transform> actuatorAttaches,
            out GameObject deployment, out Transform tip,
            out float emitterY, out float emitterZ)
        {
            const string tier = "Heavy";
            const float width = .158f;
            const float depthFactor = .46f;
            float depth = width * depthFactor;
            var model = Child(pivot, "JetVisual_Heavy_Pod_" + corner, Vector3.zero);
            BuildRailJointHardware(model, tier, corner, width, true);

            // The fixed receiver is just under half the deployed length; the longer
            // inner rail nests inside it so the parked silhouette reads at 1:2.
            float receiverLength = length * .46f;
            Mesh receiver = BuildProductionRailShell(
                "jetpack_heavy_macro_receiver_" + corner.ToLowerInvariant(),
                -.080f, receiverLength, width, width * .72f, depth);
            var shell = Child(model, "HeavyMacroHousing", Vector3.zero);
            paint.Add(AddMesh(shell, receiver, LoadMat(JetpackArmorMaterial(tier))));
            BuildRailReceiverDetails(model, tier, corner, receiverLength, width, depth,
                paint, accents, actuatorAttaches, heavy: true);

            // The load-bearing macro housing remains bolted to the armor in Ski.
            // Only this nested inner rail magnetically ejects to form the rotor.
            deployment = Child(model, "SkiDeploy_" + corner, Vector3.zero);
            float stageLength = length * .54f;
            BuildRailStage(deployment, tier, corner,
                -.080f - receiverLength, stageLength, width, depth,
                paint, accents, nozzleGlows,
                out tip, out emitterY, out emitterZ, "HeavyInnerRail");
            BatchStaticPodRenderers(model, tier, corner, paint, accents, nozzleGlows);
        }

        static void BuildTelescopingRailModel(
            GameObject deployment, string tier, string corner,
            float length, float width, float depthFactor,
            List<Renderer> paint, List<Renderer> accents,
            List<Renderer> nozzleGlows,
            Dictionary<string, Transform> actuatorAttaches,
            out Transform tip, out float emitterY, out float emitterZ)
        {
            float depth = width * depthFactor;
            var model = Child(deployment,
                "JetVisual_" + tier + "_Rail_" + corner, Vector3.zero);
            BuildRailJointHardware(model, tier, corner, width, false);
            // A 46/54 receiver-stage split makes the real parked silhouette half
            // the deployed length once the inner stage is fully nested.
            float receiverLength = length * .46f;
            Mesh receiver = BuildProductionRailShell(
                "jetpack_" + tier.ToLowerInvariant() + "_receiver_" + corner.ToLowerInvariant(),
                -.080f, receiverLength, width * .94f, width * .72f, depth * .92f);
            var shell = Child(model, tier + "ReceiverShell", Vector3.zero);
            paint.Add(AddMesh(shell, receiver, LoadMat(JetpackArmorMaterial(tier))));
            BuildRailReceiverDetails(model, tier, corner, receiverLength, width, depth,
                paint, accents, actuatorAttaches, heavy: false);
            BuildRailStage(model, tier, corner,
                -.080f - receiverLength, length * .54f, width, depth,
                paint, accents, nozzleGlows,
                out tip, out emitterY, out emitterZ, tier + "TelescopingStage");
            BatchStaticPodRenderers(model, tier, corner, paint, accents, nozzleGlows);
        }

        static void BuildRailJointHardware(
            GameObject model, string tier, string corner, float width, bool heavy)
        {
            float socketRadius = width * .34f;
            if (tier == "Medium")
            {
                // Medium owns the presentation-distance reference tier. Its socket
                // keeps a fully round high-resolution ball while Light is faceted for
                // weight and Heavy buries its lower-poly ball inside the torque cup.
                PrimChild(model, corner + "_BallSocket", PrimitiveType.Sphere,
                    "M_JetpackDark", new Vector3(0f, -.005f, -.004f),
                    new Vector3(socketRadius, socketRadius * .72f, socketRadius));
            }
            else
            {
                Mesh ball = BuildHemisphereMesh(
                    "jetpack_" + tier.ToLowerInvariant() + "_ball_socket_" +
                    corner.ToLowerInvariant(), socketRadius, 8);
                var ballGo = Child(model, corner + "_BallSocket",
                    new Vector3(0f, -.005f, -.004f), new Vector3(-90f, 0f, 0f),
                    new Vector3(1f, .72f, 1f));
                AddMesh(ballGo, ball, LoadMat("M_JetpackDark"));
            }
            Mesh bearing = BuildRolledCollarMesh(
                "jetpack_" + tier.ToLowerInvariant() + "_bearing", socketRadius * 1.10f,
                .018f, 12);
            var bearingGo = Child(model, corner + "_Bearing",
                new Vector3(0f, -.018f, -.006f), new Vector3(90f, 0f, 0f));
            AddMesh(bearingGo, bearing, LoadMat(JetpackTrimMaterial(tier)));
            if (heavy)
            {
                Mesh torque = BuildRolledCollarMesh(
                    "jetpack_heavy_load_torque_collar", socketRadius * 1.42f, .026f, 14);
                var torqueGo = Child(model, corner + "_LoadTorqueCollar",
                    new Vector3(0f, -.027f, -.002f), new Vector3(90f, 0f, 0f));
                AddMesh(torqueGo, torque, LoadMat("M_JetpackMechanical"));
            }
            PrimChild(model, corner + "_Neck", PrimitiveType.Cylinder,
                "M_JetpackMechanical", new Vector3(0f, -.055f, 0f),
                new Vector3(width * .25f, .040f, width * .25f));
            for (int i = 0; i < 3; i++)
            {
                float y = -.032f - i * .020f;
                Mesh ring = BuildRolledCollarMesh(
                    "jetpack_" + tier.ToLowerInvariant() + "_neck_ring_" + i,
                    width * .30f, width * .055f, 10);
                var ringGo = Child(model, corner + "_NeckRing_" + i,
                    new Vector3(0f, y, 0f));
                AddMesh(ringGo, ring, LoadMat(JetpackTrimMaterial(tier)));
            }
        }

        static void BuildRailReceiverDetails(
            GameObject model, string tier, string corner,
            float receiverLength, float width, float depth,
            List<Renderer> paint, List<Renderer> accents,
            Dictionary<string, Transform> actuatorAttaches, bool heavy)
        {
            float center = -.080f - receiverLength * .50f;
            PrimChild(model, corner + "_RecessedChannel", PrimitiveType.Cube, "M_JetpackDark",
                new Vector3(0f, center - receiverLength * .02f, -depth * .50f),
                new Vector3(width * .54f, receiverLength * .68f, depth * .075f));
            for (int side = -1; side <= 1; side += 2)
            {
                PrimChild(model, corner + "_AngularArmorCheek_" + side,
                    PrimitiveType.Cube, JetpackArmorMaterial(tier),
                    new Vector3(side * width * .34f, center, -depth * .08f),
                    new Vector3(width * .27f, receiverLength * .78f, depth * .96f),
                    new Vector3(0f, 0f, side * 3f));
                PrimChild(model, corner + "_EdgeTrim_" + side,
                    PrimitiveType.Cube, JetpackTrimMaterial(tier),
                    new Vector3(side * width * .49f, center + receiverLength * .03f,
                        -depth * .24f),
                    new Vector3(width * .065f, receiverLength * .72f, depth * .18f));
                if (heavy)
                    PrimChild(model, corner + "_LoadBearingRail_" + side,
                        PrimitiveType.Cube, "M_JetpackMechanical",
                        new Vector3(side * width * .34f, center, -depth * .48f),
                        new Vector3(width * .105f, receiverLength * .82f, depth * .14f),
                        new Vector3(0f, 0f, side * 1.5f));
            }
            var energy = PrimChild(model, corner + "_PowerChannel", PrimitiveType.Cube,
                "M_JetpackSignal",
                new Vector3(0f, center - receiverLength * .04f, -depth * .555f),
                new Vector3(width * .16f, receiverLength * .46f, depth * .09f));
            Renderer energyRenderer = energy.GetComponent<MeshRenderer>();
            accents.Add(energyRenderer);
            for (int station = -1; station <= 1; station += 2)
                PrimChild(model, corner + "_CrossBrace_" + station,
                    PrimitiveType.Cube, JetpackTrimMaterial(tier),
                    new Vector3(0f, center + receiverLength * station * .28f,
                        -depth * .54f),
                    new Vector3(width * .84f, width * .050f, depth * .10f));
            if (heavy)
                for (int band = -1; band <= 1; band++)
                    PrimChild(model, corner + "_LoadBand_" + band,
                        PrimitiveType.Cube, JetpackTrimMaterial(tier),
                        new Vector3(0f, center + receiverLength * band * .39f,
                            -depth * .57f),
                        new Vector3(width * .94f, width * .065f, depth * .12f));
            if (tier == "Medium")
            {
                // Six recessed fasteners give the reference tier readable authored
                // panel cadence and keep its production mesh density in the approved
                // 10–12k active range without changing the rail silhouette.
                for (int side = -1; side <= 1; side += 2)
                    for (int station = -1; station <= 1; station++)
                        PrimChild(model,
                            corner + "_PanelFastener_" + side + "_" + station,
                            PrimitiveType.Cylinder, "M_JetpackMechanical",
                            new Vector3(side * width * .32f,
                                center + station * receiverLength * .25f,
                                -depth * .51f),
                            new Vector3(width * .025f, depth * .035f,
                                width * .025f),
                            new Vector3(90f, 0f, 0f));
            }
            for (int rail = 0; rail < 2; rail++)
            {
                string suffix = rail == 0 ? "A" : "B";
                float side = rail == 0 ? -1f : 1f;
                var attach = Child(model,
                    tier + "ActuatorAttach_" + corner + "_" + suffix,
                    new Vector3(side * width * .38f, center, -depth * .18f));
                actuatorAttaches.Add(tier + "_" + corner + "_" + suffix,
                    attach.transform);
            }
        }

        static void BuildRailStage(
            GameObject parent, string tier, string corner,
            float startY, float stageLength, float width, float depth,
            List<Renderer> paint, List<Renderer> accents,
            List<Renderer> nozzleGlows,
            out Transform tip, out float emitterY, out float emitterZ,
            string stageName)
        {
            var stage = Child(parent, stageName, Vector3.zero);
            Mesh stageMesh = BuildProductionRailShell(
                "jetpack_" + tier.ToLowerInvariant() + "_stage_" + corner.ToLowerInvariant(),
                startY, stageLength, width * .70f, width * .38f, depth * .68f);
            paint.Add(AddMesh(stage, stageMesh, LoadMat(JetpackArmorMaterial(tier))));
            float center = startY - stageLength * .48f;
            PrimChild(stage, corner + "_StageRecess", PrimitiveType.Cube, "M_JetpackDark",
                new Vector3(0f, center, -depth * .405f),
                new Vector3(width * .36f, stageLength * .72f, depth * .075f));
            for (int side = -1; side <= 1; side += 2)
                PrimChild(stage, corner + "_StageShell_" + side,
                    PrimitiveType.Cube, JetpackArmorMaterial(tier),
                    new Vector3(side * width * .31f, center, -depth * .04f),
                    new Vector3(width * .09f, stageLength * .90f, depth * .78f));
            var energy = PrimChild(stage, corner + "_StageEnergy", PrimitiveType.Cube,
                "M_JetpackSignal", new Vector3(0f, center - stageLength * .04f,
                    -depth * .45f),
                new Vector3(width * .12f, stageLength * .54f, depth * .08f));
            accents.Add(energy.GetComponent<MeshRenderer>());

            float tipY = startY - stageLength - width * .16f;
            tip = BuildProductionRetractableTip(
                stage, tier, corner, width * .50f, depth * .58f,
                width * .28f, tipY);
            emitterY = tipY - width * .12f;
            emitterZ = -depth * .02f;
            Mesh cavityMesh = BuildHemisphereMesh(
                "jetpack_" + tier.ToLowerInvariant() + "_nozzle_cavity_" +
                corner.ToLowerInvariant(), width * .16f, 8, upper: false);
            var cavity = Child(stage, corner + "_NozzleCavity",
                new Vector3(0f, emitterY, emitterZ), null,
                new Vector3(1f, .62f, 1f));
            AddMesh(cavity, cavityMesh, LoadMat("M_JetpackDark"));
            Mesh glowMesh = BuildHemisphereMesh(
                "jetpack_" + tier.ToLowerInvariant() + "_nozzle_glow_" +
                corner.ToLowerInvariant(), width * .10f, 8, upper: false);
            var glow = Child(stage, corner + "_NozzleGlow",
                new Vector3(0f, emitterY, emitterZ), null,
                new Vector3(1f, 2.2f, 1f));
            Renderer glowRenderer = AddMesh(
                glow, glowMesh, LoadMat("M_JetpackSignal"));
            accents.Add(glowRenderer);
            nozzleGlows.Add(glowRenderer);
        }

        static Transform BuildProductionRetractableTip(
            GameObject parent, string tier, string corner,
            float width, float depth, float length, float localY)
        {
            var b = new MeshBuilder();
            b.TrapezoidPrism(
                Matrix4x4.TRS(new Vector3(0f, -length * .5f, 0f),
                    Quaternion.identity, Vector3.one),
                new Vector2(width, depth), new Vector2(width * .22f, depth * .22f),
                length);
            string assetName = "jetpack_" + tier.ToLowerInvariant() +
                               "_production_tip_" + corner.ToLowerInvariant();
            var go = Child(parent, "RetractableTip_" + corner,
                new Vector3(0f, localY, -depth * .04f));
            AddMesh(go, SaveJetpackMesh(assetName, b),
                LoadMat(JetpackTrimMaterial(tier)));
            return go.transform;
        }

        static Mesh BuildProductionRailShell(
            string assetName, float startY, float length,
            float nearWidth, float farWidth, float depth)
        {
            var b = new MeshBuilder();
            var spine = new[]
            {
                new Vector3(0f, startY, 0f),
                new Vector3(0f, startY - length * .10f, -.002f),
                new Vector3(0f, startY - length * .48f, -.004f),
                new Vector3(0f, startY - length * .84f, .001f),
                new Vector3(0f, startY - length, .004f),
            };
            float farScale = farWidth / Mathf.Max(.0001f, nearWidth);
            b.LoftRolledEnds(
                spine, MeshBuilder.SuperEllipsePoints(10, nearWidth * .5f,
                    depth * .5f, 4.2f), .0015f,
                new[] { .76f, 1f, .96f, Mathf.Lerp(1f, farScale, .72f), farScale },
                new[] { .80f, 1f, .96f, .84f, .70f },
                new[] { 0f, -2f, 1f, 3f, 0f });
            return SaveJetpackMesh(assetName, b);
        }

        static Mesh BuildVaneHousingMesh(string assetName, float width, float length, float depth)
        {
            // Two separately capped lofts in one mesh preserve the receiver/lance
            // construction without adding a renderer. The pronounced waist and much
            // thinner second stage are the key shape read at gameplay distance.
            var primarySpine = new[]
            {
                new Vector3(0f, -0.025f,  0.003f),
                new Vector3(0f, -length * .12f, 0.000f),
                new Vector3(0f, -length * .27f, -0.006f),
                new Vector3(0f, -length * .42f, -0.002f),
                new Vector3(0f, -length * .50f, 0.006f),
            };
            var secondarySpine = new[]
            {
                new Vector3(0f, -length * .49f, 0.008f),
                new Vector3(0f, -length * .58f, 0.018f),
                new Vector3(0f, -length * .73f, 0.026f),
                new Vector3(0f, -length * .88f, 0.021f),
                new Vector3(0f, -length, 0.013f),
            };
            var b = new MeshBuilder();
            b.LoftRolledEnds(primarySpine,
                MeshBuilder.SuperEllipsePoints(12, width * .5f, depth * .5f, 4.2f),
                0.002f,
                new[] { .38f, .76f, 1.08f, .84f, .26f },
                new[] { .64f, .90f, 1f, .86f, .42f },
                new[] { 0f, -3f, -7f, -1f, 7f });
            b.LoftRolledEnds(secondarySpine,
                MeshBuilder.SuperEllipsePoints(10, width * .30f, depth * .32f, 3.8f),
                0.002f,
                new[] { .42f, .86f, 1f, .48f, .025f },
                new[] { .58f, 1f, .76f, .40f, .05f },
                new[] { 8f, 11f, 8f, 3f, 0f });
            return Forge.CreateAsset(b.Build(assetName, 35f),
                MeshDir + "Jetpack/" + assetName + ".asset");
        }

        static void BatchStaticPodRenderers(
            GameObject model, string tier, string corner,
            List<Renderer> paint, List<Renderer> accents,
            List<Renderer> nozzleGlows)
        {
            var tracked = new HashSet<Renderer>();
            foreach (Renderer r in paint) if (r != null) tracked.Add(r);
            foreach (Renderer r in accents) if (r != null) tracked.Add(r);
            foreach (Renderer r in nozzleGlows) if (r != null) tracked.Add(r);

            var groups = new Dictionary<Material, List<MeshRenderer>>();
            foreach (MeshRenderer renderer in model.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer == null || tracked.Contains(renderer) ||
                    renderer.sharedMaterial == null)
                    continue;
                // A telescoping stage must remain a separately moving island.
                // Never bake its detail meshes into the fixed receiver batches.
                // Heavy also nests the whole moving rail below SkiDeploy.
                bool underNestedDeployment = false;
                for (Transform t = renderer.transform;
                     t != null && t != model.transform; t = t.parent)
                {
                    if (t.name.StartsWith("SkiDeploy_", StringComparison.Ordinal) ||
                        t.name.EndsWith("TelescopingStage", StringComparison.Ordinal) ||
                        t.name.Equals("HeavyInnerRail", StringComparison.Ordinal))
                    {
                        underNestedDeployment = true;
                        break;
                    }
                }
                if (underNestedDeployment) continue;
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                if (!groups.TryGetValue(renderer.sharedMaterial, out List<MeshRenderer> group))
                {
                    group = new List<MeshRenderer>();
                    groups.Add(renderer.sharedMaterial, group);
                }
                group.Add(renderer);
            }

            foreach (KeyValuePair<Material, List<MeshRenderer>> pair in groups)
            {
                if (pair.Value.Count < 2) continue;
                var combine = new CombineInstance[pair.Value.Count];
                for (int i = 0; i < pair.Value.Count; i++)
                {
                    MeshFilter filter = pair.Value[i].GetComponent<MeshFilter>();
                    combine[i] = new CombineInstance
                    {
                        mesh = filter.sharedMesh,
                        transform = model.transform.worldToLocalMatrix *
                                    filter.transform.localToWorldMatrix,
                    };
                }

                string materialKey = pair.Key.name.Replace("M_", "").Replace(" ", "_").ToLowerInvariant();
                string assetName = "jetpack_" + tier.ToLowerInvariant() + "_" +
                                   corner.ToLowerInvariant() + "_batch_" + materialKey;
                var mesh = new Mesh
                {
                    name = assetName,
                    indexFormat = UnityEngine.Rendering.IndexFormat.UInt32,
                };
                mesh.CombineMeshes(combine, true, true, false);
                mesh.RecalculateBounds();
                mesh = Forge.CreateAsset(mesh,
                    MeshDir + "Jetpack/" + assetName + ".asset");

                GameObject batch = Child(model,
                    tier + "Batched" + pair.Key.name.Replace("M_", ""), Vector3.zero);
                AddMesh(batch, mesh, pair.Key);

                foreach (MeshRenderer renderer in pair.Value)
                {
                    MeshFilter filter = renderer.GetComponent<MeshFilter>();
                    UnityEngine.Object.DestroyImmediate(renderer);
                    if (filter != null) UnityEngine.Object.DestroyImmediate(filter);
                }
            }
        }

        static Mesh BuildVaneArmorOverlayMesh(
            string assetName, float width, float length, float depth)
        {
            var b = new MeshBuilder();
            float rear = -depth * .565f;
            float plateDepth = depth * .12f;
            float chamfer = Mathf.Min(width, length) * .035f;

            b.ChamferBox(Matrix4x4.TRS(
                    new Vector3(0f, -length * .17f, rear),
                    Quaternion.identity, Vector3.one),
                new Vector3(width * .76f, length * .20f, plateDepth), chamfer);

            for (int side = -1; side <= 1; side += 2)
            {
                b.ChamferBox(Matrix4x4.TRS(
                        new Vector3(side * width * .245f, -length * .37f, rear),
                        Quaternion.Euler(0f, 0f, -side * 4f), Vector3.one),
                    new Vector3(width * .41f, length * .19f, plateDepth * .88f),
                    chamfer * .72f);
            }

            // Narrow yoke marks the mechanical hand-off to the bare lance.
            b.ChamferBox(Matrix4x4.TRS(
                    new Vector3(0f, -length * .49f, rear),
                    Quaternion.identity, Vector3.one),
                new Vector3(width * .48f, length * .075f, plateDepth * .82f),
                chamfer * .65f);
            return SaveJetpackMesh(assetName, b);
        }

        static Mesh SaveJetpackMesh(string assetName, MeshBuilder builder) =>
            Forge.CreateAsset(builder.Build(assetName, 35f),
                MeshDir + "Jetpack/" + assetName + ".asset");

        static Mesh BuildActuatorSegmentMesh(
            string assetName, float radius, int segments)
        {
            var b = new MeshBuilder();
            b.Cylinder(Matrix4x4.TRS(Vector3.zero,
                Quaternion.Euler(90f, 0f, 0f), Vector3.one),
                radius, 1f, segments, true);
            return SaveJetpackMesh(assetName, b);
        }

        static Mesh BuildHemisphereMesh(
            string assetName, float radius, int segments, bool upper = true)
        {
            var b = new MeshBuilder();
            b.Hemisphere(Matrix4x4.identity, radius, segments, 2, upper, true);
            return SaveJetpackMesh(assetName, b);
        }

        static Mesh BuildCapsuleMesh(
            string assetName, float radius, float cylinderHeight, int segments)
        {
            var b = new MeshBuilder();
            b.Capsule(Matrix4x4.identity, radius, cylinderHeight, segments, 2);
            return SaveJetpackMesh(assetName, b);
        }

        static Mesh BuildRolledCollarMesh(
            string assetName, float radius, float height, int segments)
        {
            float half = height * 0.5f;
            float bevel = Mathf.Min(0.002f, Mathf.Min(radius, height) * 0.22f);
            var b = new MeshBuilder();
            b.Lathe(Matrix4x4.identity, new[]
            {
                new Vector2(0f, -half),
                new Vector2(radius - bevel, -half),
                new Vector2(radius, -half + bevel),
                new Vector2(radius, half - bevel),
                new Vector2(radius - bevel, half),
                new Vector2(0f, half),
            }, segments);
            return SaveJetpackMesh(assetName, b);
        }

        static Mesh BuildVanePanelLineMesh(
            string assetName, float width, float length, float depth)
        {
            var b = new MeshBuilder();
            float rear = -depth * .635f;
            float[] y = { -length * .24f, -length * .39f, -length * .49f };
            for (int i = 0; i < y.Length; i++)
                b.Box(Matrix4x4.TRS(
                        new Vector3(0f, y[i], rear),
                        Quaternion.identity, Vector3.one),
                    new Vector3(width * (.64f - i * .08f), 0.006f, 0.004f));

            // Longitudinal receiver seam and recessed vent slots.
            b.Box(Matrix4x4.TRS(
                    new Vector3(0f, -length * .34f, rear),
                    Quaternion.identity, Vector3.one),
                new Vector3(width * .035f, length * .30f, depth * .035f));
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 3; i++)
                {
                    b.Box(Matrix4x4.TRS(
                            new Vector3(side * width * .30f,
                                -length * (.29f + i * .075f), rear - depth * .012f),
                            Quaternion.Euler(0f, 0f, side * 8f), Vector3.one),
                        new Vector3(width * .18f, length * .040f, depth * .045f));
                }
            }

            // Dark cavity under the exposed power-ring hardware.
            b.Cylinder(Matrix4x4.TRS(
                    new Vector3(0f, -length * .27f, rear - depth * .018f),
                    Quaternion.Euler(90f, 0f, 0f), Vector3.one),
                width * .22f, depth * .045f, 10, true);

            // Six recessed fasteners keep the detailing readable at gameplay range.
            float[] boltY = { -.15f, -.33f, -.47f };
            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < boltY.Length; i++)
                    b.Cylinder(Matrix4x4.TRS(
                            new Vector3(side * width * .38f,
                                length * boltY[i], rear - depth * .022f),
                            Quaternion.Euler(90f, 0f, 0f), Vector3.one),
                        width * .018f, depth * .052f, 6, true);
            return SaveJetpackMesh(assetName, b);
        }

        static Mesh BuildVaneCoolingFinMesh(
            string assetName, float width, float length, float depth)
        {
            var b = new MeshBuilder();
            float rear = -depth * .69f;
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 2; i++)
                {
                    float y = -length * (.22f + i * .14f);
                    b.Box(Matrix4x4.TRS(
                            new Vector3(side * width * .47f, y, depth * .05f),
                            Quaternion.identity, Vector3.one),
                        new Vector3(width * .10f, length * .052f, depth * .62f));
                }

                // Rails stop at the articulation waist so the clean secondary blade
                // keeps the approved tapered silhouette instead of reading as a gun.
                b.ChamferBox(Matrix4x4.TRS(
                        new Vector3(side * width * .37f, -length * .30f, rear),
                        Quaternion.identity, Vector3.one),
                    new Vector3(width * .070f, length * .31f, depth * .09f),
                    width * .015f);
            }

            // Exposed circular power hardware, backed by the dark cavity authored in
            // BuildVanePanelLineMesh. Two cross braces tie it into the side rails.
            Matrix4x4 ring = Matrix4x4.TRS(
                new Vector3(0f, -length * .27f, rear - depth * .025f),
                Quaternion.Euler(90f, 0f, 0f), Vector3.one);
            b.Torus(ring, width * .25f, width * .055f, 12, 4);
            b.Cylinder(ring, width * .105f, depth * .10f, 10, true);
            foreach (float y in new[] { -length * .20f, -length * .41f })
                b.ChamferBox(Matrix4x4.TRS(
                        new Vector3(0f, y, rear), Quaternion.identity, Vector3.one),
                    new Vector3(width * .76f, length * .035f, depth * .09f),
                    width * .012f);
            return SaveJetpackMesh(assetName, b);
        }

        static Mesh BuildVaneEnergyCircuitMesh(
            string assetName, float width, float length, float depth)
        {
            var b = new MeshBuilder();
            float rear = -depth * .755f;

            b.Torus(Matrix4x4.TRS(
                    new Vector3(0f, -length * .27f, rear),
                    Quaternion.Euler(90f, 0f, 0f), Vector3.one),
                width * .25f, width * .024f, 12, 4);
            b.ChamferBox(Matrix4x4.TRS(
                    new Vector3(0f, -length * .39f, rear),
                    Quaternion.identity, Vector3.one),
                new Vector3(width * .055f, length * .20f, depth * .035f),
                width * .012f);

            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < 2; i++)
                    b.Cylinder(Matrix4x4.TRS(
                            new Vector3(side * width * .34f,
                                -length * (.35f + i * .10f), rear),
                            Quaternion.Euler(90f, 0f, 0f), Vector3.one),
                        width * .027f, depth * .04f, 8, true);
            return SaveJetpackMesh(assetName, b);
        }

        static Mesh BuildNozzleBellMesh(
            string assetName, float radius, float length)
        {
            var b = new MeshBuilder();
            b.Lathe(Matrix4x4.identity, new[]
            {
                new Vector2(radius * .52f, 0f),
                new Vector2(radius * .60f, -length * .16f),
                new Vector2(radius * .82f, -length * .62f),
                new Vector2(radius, -length),
            }, 10);
            b.Torus(Matrix4x4.TRS(new Vector3(0f, -length, 0f),
                    Quaternion.identity, Vector3.one),
                radius * .94f, radius * .075f, 10, 4);

            for (int i = 0; i < 6; i++)
            {
                Quaternion rotation = Quaternion.Euler(0f, i * 60f + 18f, 0f);
                b.Box(Matrix4x4.TRS(
                        new Vector3(0f, -length * .48f, 0f) +
                        rotation * new Vector3(radius * .36f, 0f, 0f),
                        rotation, Vector3.one),
                    new Vector3(radius * .62f, length * .055f, radius * .075f));
            }
            for (int i = 0; i < 6; i++)
            {
                float angle = i / 6f * Mathf.PI * 2f;
                Vector3 position = new Vector3(
                    Mathf.Cos(angle) * radius * .80f,
                    -length * .92f,
                    Mathf.Sin(angle) * radius * .80f);
                b.Cylinder(Matrix4x4.TRS(position,
                        Quaternion.identity, Vector3.one),
                    radius * .052f, length * .065f, 6, true);
            }
            return SaveJetpackMesh(assetName, b);
        }

        static Mesh BuildNozzleCavityMesh(string assetName, float radius)
        {
            var b = new MeshBuilder();
            b.Lathe(Matrix4x4.identity, new[]
            {
                new Vector2(0f, 0.026f),
                new Vector2(radius * .82f, 0.012f),
                new Vector2(radius, 0f),
                new Vector2(0f, 0f),
            }, 10);
            return SaveJetpackMesh(assetName, b);
        }

        static Transform[] ResolveActuatorTransforms(
            string[] keys,
            Dictionary<string, Transform> source,
            string role)
        {
            var result = new Transform[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                if (!source.TryGetValue(keys[i], out result[i]) || result[i] == null)
                    throw new InvalidOperationException(
                        "[PrefabForge] Missing jetpack actuator " + role + " for " + keys[i]);
            }
            return result;
        }

        static void LayoutActuators(
            Transform[] anchors,
            Transform[] attaches,
            Transform[] barrels,
            Transform[] pistons,
            Transform root)
        {
            for (int i = 0; i < anchors.Length; i++)
            {
                Vector3 anchor = anchors[i].position;
                Vector3 attach = attaches[i].position;
                PlaceActuatorSegment(barrels[i], anchor,
                    Vector3.Lerp(anchor, attach, 0.58f), root.up);
                PlaceActuatorSegment(pistons[i],
                    Vector3.Lerp(anchor, attach, 0.42f), attach, root.up);
            }
        }

        static void PlaceActuatorSegment(
            Transform segment, Vector3 start, Vector3 end, Vector3 up)
        {
            Vector3 delta = end - start;
            float length = delta.magnitude;
            if (length < 0.0001f) return;
            segment.SetPositionAndRotation(
                (start + end) * 0.5f,
                Quaternion.LookRotation(delta / length, up));
            Vector3 scale = segment.localScale;
            float parentScale = segment.parent != null
                ? Mathf.Max(0.0001f, segment.parent.lossyScale.z)
                : 1f;
            scale.z = length / parentScale;
            segment.localScale = scale;
        }

        static ParticleSystem BuildJetParticles(GameObject parent, string name, bool smoke)
        {
            var go = Child(parent, name, Vector3.zero);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 1f;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = smoke ? 480 : 160;
            main.startLifetime = smoke
                ? new ParticleSystem.MinMaxCurve(2.2f, 3.4f)
                : new ParticleSystem.MinMaxCurve(0.10f, 0.20f);
            // Real exhaust: ejected FAST, then drag-braked into a billowing
            // cone (limit-velocity below) instead of drifting out lazily.
            main.startSpeed = smoke
                ? new ParticleSystem.MinMaxCurve(2.6f, 4.8f)
                : new ParticleSystem.MinMaxCurve(3.5f, 6.5f);
            main.startSize = smoke
                ? new ParticleSystem.MinMaxCurve(0.20f, 0.46f)
                : new ParticleSystem.MinMaxCurve(0.055f, 0.095f);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);

            var emission = ps.emission;
            emission.rateOverTime = smoke ? 42f : 52f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = smoke ? 13f : 4f;
            shape.radius = smoke ? 0.04f : 0.025f;

            var color = ps.colorOverLifetime;
            color.enabled = true;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, smoke
                ? new AnimationCurve(
                    new Keyframe(0f, 0.50f),
                    new Keyframe(0.12f, 1.2f),
                    new Keyframe(0.40f, 3.0f),
                    new Keyframe(0.70f, 4.5f),
                    new Keyframe(1f, 5.0f))
                : AnimationCurve.EaseInOut(0f, 1f, 1f, 0.25f));

            if (smoke)
            {
                var noise = ps.noise;
                noise.enabled = true;
                noise.quality = ParticleSystemNoiseQuality.High;
                noise.strength = new ParticleSystem.MinMaxCurve(0.42f, 1.05f);
                noise.frequency = 0.44f;
                noise.scrollSpeed = 0.22f;
                noise.damping = true;

                var velocity = ps.velocityOverLifetime;
                velocity.enabled = true;
                velocity.space = ParticleSystemSimulationSpace.World;
                // All three axes must use the same MinMaxCurve mode in Unity 6.
                velocity.x = new ParticleSystem.MinMaxCurve(0f, 0f);
                velocity.y = new ParticleSystem.MinMaxCurve(0.08f, 0.38f);
                velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);

                // The drag that turns a fast jet into a billowing column: high
                // ejection speed dies within the first third of the lifetime.
                var limit = ps.limitVelocityOverLifetime;
                limit.enabled = true;
                limit.drag = 2.4f;
                limit.multiplyDragByParticleSize = false;
                limit.multiplyDragByParticleVelocity = true;

                var rotation = ps.rotationOverLifetime;
                rotation.enabled = true;
                rotation.z = new ParticleSystem.MinMaxCurve(
                    -0.7f, 0.7f);
            }

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = LoadMat(smoke ? "M_Particle_Smoke" : "M_Particle_Add");
            renderer.renderMode = smoke
                ? ParticleSystemRenderMode.Billboard
                : ParticleSystemRenderMode.Stretch;
            renderer.sortMode = smoke
                ? ParticleSystemSortMode.OldestInFront
                : ParticleSystemSortMode.YoungestInFront;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (!smoke)
            {
                renderer.lengthScale = 2.5f;
                renderer.velocityScale = 0.18f;
            }
            return ps;
        }

        static ParticleSystem BuildGroundWashParticles(
            GameObject parent, string suffix)
        {
            var go = Child(parent, "GroundWash_" + suffix, Vector3.zero);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 1f;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 96;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.7f, 2.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.28f);
            main.gravityModifier = 0.12f;

            var emission = ps.emission;
            emission.rateOverTime = 0f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 78f;
            shape.radius = 0.12f;

            var color = ps.colorOverLifetime;
            color.enabled = true;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f,
                new AnimationCurve(
                    new Keyframe(0f, 0.35f),
                    new Keyframe(0.20f, 1f),
                    new Keyframe(1f, 0f)));

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = LoadMat("M_Particle_Add");
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sortMode = ParticleSystemSortMode.OldestInFront;
            renderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;
            return ps;
        }

        static ParticleSystem BuildVaporSnapParticles(GameObject parent)
        {
            var go = Child(parent, "VaporSnap", Vector3.zero);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.15f;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 48;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.45f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(35f, 65f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.4f, 0.9f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 1f, 1f, 0.85f),
                new Color(0.85f, 0.92f, 1f, 0.7f));
            main.gravityModifier = 0f;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0f, 32, 40, 1, 0.01f)
            });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 87f;
            shape.radius = 0.25f;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f,
                new AnimationCurve(
                    new Keyframe(0f, 0.3f),
                    new Keyframe(0.15f, 1f),
                    new Keyframe(0.5f, 2.5f),
                    new Keyframe(1f, 3.5f)));

            var color = ps.colorOverLifetime;
            color.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(new Color(0.8f, 0.88f, 1f), 0.4f),
                    new GradientColorKey(new Color(0.6f, 0.7f, 0.85f), 1f),
                },
                new[]
                {
                    new GradientAlphaKey(0.9f, 0f),
                    new GradientAlphaKey(0.55f, 0.3f),
                    new GradientAlphaKey(0f, 1f),
                });
            color.color = new ParticleSystem.MinMaxGradient(grad);

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = LoadMat("M_Particle_Add");
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sortMode = ParticleSystemSortMode.YoungestInFront;
            renderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;
            return ps;
        }

        static RibbonTrail BuildJetRibbon(GameObject parent, string suffix)
        {
            var go = Child(parent, "RibbonTrail_" + suffix, Vector3.zero);
            var envelopeFilter = go.AddComponent<MeshFilter>();
            var envelopeRenderer = go.AddComponent<MeshRenderer>();
            envelopeRenderer.sharedMaterial = LoadMat("M_JetRibbon_Envelope");
            envelopeRenderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;
            envelopeRenderer.receiveShadows = false;

            var core = Child(go, "Core", Vector3.zero);
            var coreFilter = core.AddComponent<MeshFilter>();
            var coreRenderer = core.AddComponent<MeshRenderer>();
            coreRenderer.sharedMaterial = LoadMat("M_JetRibbon_Core");
            coreRenderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;
            coreRenderer.receiveShadows = false;
            coreRenderer.sortingOrder = 1;

            MeshFilter distortionFilterComp = null;
            MeshRenderer distortionRendererComp = null;
            if (suffix.StartsWith("Vortex_", StringComparison.Ordinal))
            {
                var distortion = Child(go, "Distortion", Vector3.zero);
                distortionFilterComp = distortion.AddComponent<MeshFilter>();
                distortionRendererComp = distortion.AddComponent<MeshRenderer>();
                distortionRendererComp.sharedMaterial = LoadMat("M_JetRibbon_Distortion");
                distortionRendererComp.shadowCastingMode =
                    UnityEngine.Rendering.ShadowCastingMode.Off;
                distortionRendererComp.receiveShadows = false;
            }

            var ribbon = go.AddComponent<RibbonTrail>();
            uint seed = suffix == "UL" ? 0x1f123bb5u :
                        suffix == "UR" ? 0x5a71c3e9u :
                        suffix == "LL" ? 0x9d482ac7u : 0xd3468f21u;
            ribbon.Configure(
                envelopeFilter, envelopeRenderer, coreFilter, coreRenderer, seed);
            if (distortionFilterComp != null && distortionRendererComp != null)
                ribbon.ConfigureDistortion(distortionFilterComp, distortionRendererComp);
            ribbon.ConfigureMainExhaust();
            ribbon.SetEmitting(false, true);
            return ribbon;
        }

        /// <summary>
        /// The character's own Animator, identified by its humanoid avatar rather than
        /// by hierarchy order — the weapon viewmodels parented under the sockets are
        /// model prefabs and bring their own generic, avatar-less Animators along.
        /// </summary>
        static Animator CharacterAnimator(GameObject root)
        {
            foreach (var a in root.GetComponentsInChildren<Animator>(true))
                if (a.avatar != null && a.avatar.isHuman) return a;
            Debug.LogWarning("[Forge] No humanoid Animator under '" + root.name +
                             "' — PlayerAnimationDriver left unwired for it.");
            return null;
        }

        /// <summary>
        /// Character visuals (body/arms from CharacterForge) + the camera/animation/
        /// viewmodel drivers, chase cam and ski trail. Degrades gracefully: with no
        /// character prefabs (fetch failed) the capsule Body stays and the drivers
        /// self-no-op (their fields stay null-allowlisted).
        /// </summary>
        static void BuildCharacterVisuals(GameObject player, GameObject cameraRig,
            GameObject capsuleBody)
        {
            var animDriver = player.AddComponent<PlayerAnimationDriver>();
            var camMode = player.AddComponent<CameraModeController>();
            var viewmodel = player.AddComponent<ViewmodelController>();
            var armorVisuals = player.AddComponent<ArmorVisualController>();
            armorVisuals.ConfigureArmorPresentation(
                AssetDatabase.LoadAssetAtPath<ArtDirectionProfile>(
                    "Assets/Resources/Data/Presentation/ArtDirection.asset"),
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    "Assets/Textures/Character/T_Hunter_ArmorControl.png"),
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    "Assets/Textures/Character/T_Tactical_ArmorControl.png"),
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    "Assets/Textures/Character/T_Exterminator_ArmorControl.png"),
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    "Assets/Textures/Character/T_Hunter_ArmorControl_Gale.png"),
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    "Assets/Textures/Character/T_Hunter_ArmorControl_Forge.png"),
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    "Assets/Textures/Character/T_Hunter_NormalGL_GaleTattoo.png"),
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    "Assets/Textures/Character/T_Hunter_NormalGL_ForgeTattoo.png"));

            // --- 3P body (nested prefab instance so CharacterForge updates propagate).
            var bodyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterForge.BodyPrefabPath);
            bool hasBody = bodyPrefab != null;
            if (hasBody)
            {
                var body = (GameObject)PrefabUtility.InstantiatePrefab(bodyPrefab);
                body.name = "ThirdPersonBody";
                body.transform.SetParent(player.transform, false);
                body.transform.localPosition = Vector3.zero;
                body.transform.localRotation = Quaternion.identity;
                body.transform.localScale = Vector3.one;
                SetLayerRecursive(body, player.layer);

                camMode.thirdPersonBody = body.transform;

                // The body holds one TIER_* child per armor class with exactly one
                // active. Both lookups below include inactive objects, so search under
                // the ACTIVE tier or they bind whichever tier happens to sort first.
                // ArmorVisualController re-resolves both at runtime on every swap; this
                // just makes the serialized prefab right to begin with.
                Transform activeTier = null;
                foreach (Transform t in body.transform)
                    if (t.name.StartsWith("TIER_", StringComparison.Ordinal) && t.gameObject.activeSelf)
                    { activeTier = t; break; }
                Transform search = activeTier != null ? activeTier : body.transform;

                animDriver.thirdPersonAnimator = CharacterAnimator(search.gameObject);
                Transform socket3P = FindDeep(search, "WeaponSocket_R");
                if (socket3P != null) viewmodel.weaponSocket3P = socket3P;
            }
            else
            {
                Debug.LogWarning("[Forge] Character body prefab missing at " +
                                 CharacterForge.BodyPrefabPath + " — keeping capsule body.");
            }

            // --- 1P arms under the camera rig.
            var armsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterForge.ArmsPrefabPath);
            if (armsPrefab != null)
            {
                var arms = (GameObject)PrefabUtility.InstantiatePrefab(armsPrefab);
                arms.name = "FirstPersonRig";
                arms.transform.SetParent(cameraRig.transform, false);
                // The retargeted rig is authored around its head. At unit scale its
                // sliced shoulder and weapon bounds intersect the near plane, filling
                // most of the view at spawn. A shared viewmodel scale and lower-right
                // framing keeps both hands readable without camera clipping at 60–100°.
                arms.transform.localPosition = new Vector3(0.18f, -0.38f, 0.24f);
                arms.transform.localRotation = Quaternion.identity;
                arms.transform.localScale = Vector3.one * 0.68f;
                SetLayerRecursive(arms, player.layer);

                camMode.firstPersonRig = arms.transform;
                viewmodel.firstPersonRig = arms.transform;
                Transform activeFirstPersonTier = null;
                foreach (Transform t in arms.transform)
                    if (t.name.StartsWith("TIER_", StringComparison.Ordinal) &&
                        t.gameObject.activeSelf)
                    { activeFirstPersonTier = t; break; }
                Transform firstPersonSearch = activeFirstPersonTier != null
                    ? activeFirstPersonTier
                    : arms.transform;
                animDriver.firstPersonAnimator = CharacterAnimator(firstPersonSearch.gameObject);
                Transform socket1P = FindDeep(firstPersonSearch, "ViewmodelSocket");
                if (socket1P != null) viewmodel.viewmodelSocket = socket1P;
            }
            else
            {
                Debug.LogWarning("[Forge] Character arms prefab missing at " +
                                 CharacterForge.ArmsPrefabPath + " — no 1P viewmodel rig.");
            }

            // Capsule stand-in only needed while the real body is absent.
            if (hasBody && capsuleBody != null)
                UnityEngine.Object.DestroyImmediate(capsuleBody);

            // --- 3P chase camera (same pattern as the vehicle ChaseCam helper):
            // priority 0 + inactive; CameraModeController activates and boosts to 25.
            // Centred directly BEHIND the player (x = 0 — the old 0.6 right-shoulder
            // offset put the body in front of the crosshair) and aimed at chest height
            // so the reticle reads. Distance is live-driven by CameraModeController's
            // zoom, which rewrites FollowOffset as (0, chaseHeight, -chaseDistance):
            // the two must agree or the camera jumps on the first frame.
            // These are PUBLIC fields, so whatever is set here is serialized into the
            // prefab and BEATS the C# field initialisers — changing a default in
            // CameraModeController alone silently does nothing. Set every tuned value
            // explicitly here, or it does not ship.
            camMode.chaseHeight = 1.85f;
            camMode.chaseDistance = 4.05f;   // 50% farther than the prior 2.7 m framing
            camMode.chaseHeightBoost = 0.105f; // 30% of the old speed-height pinch
            camMode.chaseHeightBoostSpeed = 80f;
            camMode.chaseHeightBoostDamping = 4f;
            camMode.chaseSpeedPullIn = 0.075f; // 30% of the old speed pull-in
            camMode.chaseDistanceMin = 1.2f; // must stay below chaseDistance (Start clamps)
            camMode.toggleBlendSeconds = 0.27f; // Tribes 1 dollied at CAM_SPEED 15
            camMode.chaseCam = ChaseCam(player,
                new Vector3(0f, camMode.chaseHeight, -camMode.chaseDistance),
                "PlayerChaseCam", lookAtHeight: 1.5f);
            var playerChaseFollow = camMode.chaseCam.GetComponent<CinemachineFollow>();
            if (playerChaseFollow != null)
            {
                playerChaseFollow.TrackerSettings.BindingMode =
                    Unity.Cinemachine.TargetTracking.BindingMode.LockToTarget;
                // Ski terrain-follow feeds every bump straight into the boom at
                // near-zero damping and the 3P view jittered at speed. Y gets the
                // most smoothing (vertical chatter); XZ stay tight enough that aim
                // doesn't lag the body.
                //
                // THESE ARE THE ONLY damping numbers now. Until 2026-09-03 this
                // helper wrote (0.18, 0.40, 0.18) / (0, 0.15, 0) and
                // CameraModeController.Resolve() overwrote them on every spawn with
                // the values below, so the forge tuning never shipped — the
                // ThirdPersonChaseFraming PlayMode test pins what actually plays.
                playerChaseFollow.TrackerSettings.PositionDamping =
                    new Vector3(0.09f, 0.15f, 0.09f);
                playerChaseFollow.TrackerSettings.RotationDamping =
                    new Vector3(0f, 0.075f, 0f);
                playerChaseFollow.TrackerSettings.QuaternionDamping = 0.3f;
            }

            // Tight carved interiors need both line-of-sight correction and a final
            // overlap escape. Without these, a 2 m chase boom can sit through a wall or
            // leave the building while the player follows a concave ski surface.
            int cameraObstacleMask = GameLayers.GroundMask |
                                     (1 << GameLayers.ForceField);
            var deoccluder = camMode.chaseCam.gameObject.AddComponent<CinemachineDeoccluder>();
            deoccluder.CollideAgainst = cameraObstacleMask;
            deoccluder.MinimumDistanceFromTarget = 0.25f;
            deoccluder.AvoidObstacles = new CinemachineDeoccluder.ObstacleAvoidance
            {
                Enabled = true,
                DistanceLimit = 0f,
                // PreserveCameraDistance ORBITED the boom around obstacles: ski
                // past a boulder field and the camera swung sideways into the
                // rocks with the player nowhere on screen (playtested 2026-09-02).
                // PullCameraForward instead dollies IN along the boom, so the
                // player never leaves frame — the shot just gets briefly closer.
                // With that gentler correction a quick 0.15 s trigger feels
                // right; terrain lips still mostly self-resolve under it.
                MinimumOcclusionTime = 0.15f,
                CameraRadius = 0.3f,
                Strategy = CinemachineDeoccluder.ObstacleAvoidance.ResolutionStrategy.PullCameraForward,
                MaximumEffort = 6,
                SmoothingTime = 0.25f,
                Damping = 0.7f,
                DampingWhenOccluded = 0.35f
            };

            var decollider = camMode.chaseCam.gameObject.AddComponent<CinemachineDecollider>();
            decollider.CameraRadius = 0.3f;
            decollider.Decollision = new CinemachineDecollider.DecollisionSettings
            {
                Enabled = true,
                ObstacleLayers = cameraObstacleMask,
                Damping = 0.7f,
                SmoothingTime = 0.2f
            };
            decollider.TerrainResolution = new CinemachineDecollider.TerrainSettings
            {
                Enabled = true,
                TerrainLayers = 1 << GameLayers.Terrain,
                MaximumRaycast = 12f,
                // Heavier than the old 0.50: while carving a bowl the terrain
                // push-up fired every frame and pumped the boom — part of the
                // 3P ski jitter.
                Damping = 0.85f
            };

            // --- Ski trail (progression cosmetic; SkiTrailController finds it by name).
            // Must be unable to render at spawn: emitting=false serializes as
            // m_Emitting 0 and TrailRenderer positions are never serialized, so a
            // fresh instance is point-free. Clear() is belt-and-braces against any
            // points picked up while the authoring instance exists in this session.
            var trailGo = Child(player, "SkiTrail", new Vector3(0f, 0.15f, -0.4f));
            var trail = trailGo.AddComponent<TrailRenderer>();
            trail.time = 0.7f;
            trail.startWidth = 0.5f;
            trail.endWidth = 0.05f;
            trail.minVertexDistance = 0.3f;
            trail.emitting = false; // enabled by SkiTrailController above 30 m/s
            trail.Clear();
            trail.sharedMaterial = LoadMat("M_Particle_Add");
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // ================================================================ deployables

        static void ForgeDeployables()
        {
            // --- Mini inventory station.
            var inv = new GameObject("Dep_InvStation") { layer = GameLayers.Deployable };
            var invHealth = AddHealth(inv, 120f, HealthCategory.Deployable, Team.Alpha,
                "Field Cache", destroyOnDeath: true);
            var invStation = inv.AddComponent<InventoryStation>();
            invStation.team = Team.Alpha;
            AddTargetable(inv, TargetKind.Deployable, Team.Alpha, Vector3.up);
            MeshChild(inv, "Visual", "inv_station", "M_Floor", Vector3.zero,
                localScale: Vector3.one * 0.8f);
            var invSolid = inv.AddComponent<BoxCollider>();
            invSolid.center = new Vector3(0f, 1.1f, 0.68f);
            invSolid.size = new Vector3(0.6f, 2.1f, 0.4f);
            var invPad = Child(inv, "PadTrigger", new Vector3(0f, 0.9f, 0f));
            var invTrig = invPad.AddComponent<BoxCollider>();
            invTrig.isTrigger = true;
            invTrig.size = new Vector3(2f, 1.8f, 2f);
            invStation.padTrigger = invTrig;
            _ = invHealth;
            SaveDeployable(inv, "Dep_InvStation");

            // --- Clamp turret: standalone BaseTurret+TurretBrain, no PoweredObject
            // (BaseTurret null-guards power/switch, so it runs on its own EnergyPool).
            var turret = new GameObject("Dep_Turret") { layer = GameLayers.Deployable };
            AddHealth(turret, 80f, HealthCategory.Deployable, Team.Alpha, "Field Sentry", true);
            var tEnergy = turret.AddComponent<EnergyPool>();
            tEnergy.capacity = 40f;
            tEnergy.regenPerSecond = 8f;
            var baseTurret = turret.AddComponent<BaseTurret>();
            baseTurret.team = Team.Alpha; // deployer is always the player in this sandbox
            baseTurret.barrel = DataAsset<TurretBarrelDef>(TarsiegePaths.TurretDir, "ClampBarrel");
            turret.AddComponent<TurretBrain>().idleScanSpeed = 40f;
            AddTargetable(turret, TargetKind.Deployable, Team.Alpha, Vector3.up * 0.5f);
            MeshChild(turret, "Base", "turret_base", "M_HullAlpha", Vector3.zero,
                localScale: Vector3.one * 0.5f);
            var tCol = turret.AddComponent<SphereCollider>();
            tCol.center = new Vector3(0f, 0.4f, 0f);
            tCol.radius = 0.6f;
            var tYaw = Child(turret, "Yaw", new Vector3(0f, 0.58f, 0f));
            MeshChild(tYaw, "Yoke", "turret_yoke", "M_HullAlpha", Vector3.zero,
                localScale: Vector3.one * 0.5f);
            var tPitch = Child(tYaw, "Pitch", new Vector3(0f, 0.23f, 0f));
            MeshChild(tPitch, "Barrel", "turret_barrel_aa", "M_HullAlpha", Vector3.zero,
                localScale: Vector3.one * 0.5f);
            var tMuzzle = Child(tPitch, "Muzzle", new Vector3(0f, 0f, 1.0f));
            baseTurret.yawPivot = tYaw.transform;
            baseTurret.pitchPivot = tPitch.transform;
            baseTurret.muzzle = tMuzzle.transform;
            SaveDeployable(turret, "Dep_Turret");

            // --- Pulse sensor.
            var pulse = new GameObject("Dep_PulseSensor") { layer = GameLayers.Deployable };
            AddHealth(pulse, 60f, HealthCategory.Deployable, Team.Alpha, "Pulse Beacon", true);
            var pulseSensor = pulse.AddComponent<PulseSensor>();
            pulseSensor.radius = 120f;
            pulseSensor.team = Team.Alpha;
            pulseSensor.motionOnly = false;
            AddTargetable(pulse, TargetKind.Deployable, Team.Alpha, Vector3.up);
            MeshChild(pulse, "Visual", "sensor_mast", "M_HullAlpha", Vector3.zero,
                localScale: Vector3.one * 0.35f);
            var pCol = pulse.AddComponent<BoxCollider>();
            pCol.center = new Vector3(0f, 1.2f, 0f);
            pCol.size = new Vector3(0.35f, 2.4f, 0.35f);
            var pDish = PrimChild(pulse, "Dish", PrimitiveType.Cube, "M_HullAlpha",
                new Vector3(0f, 2.4f, 0f), new Vector3(0.6f, 0.05f, 0.6f));
            pulseSensor.dish = pDish.transform;
            SaveDeployable(pulse, "Dep_PulseSensor");

            // --- Motion sensor: sees fast movers, even cloaked.
            var motion = new GameObject("Dep_MotionSensor") { layer = GameLayers.Deployable };
            AddHealth(motion, 60f, HealthCategory.Deployable, Team.Alpha, "Trip Sensor", true);
            var motionSensor = motion.AddComponent<PulseSensor>();
            motionSensor.radius = 30f;
            motionSensor.team = Team.Alpha;
            motionSensor.motionOnly = true;
            motionSensor.motionThreshold = 4f;
            AddTargetable(motion, TargetKind.Deployable, Team.Alpha, Vector3.up * 0.3f);
            PrimChild(motion, "Body", PrimitiveType.Cube, "M_Dark",
                new Vector3(0f, 0.25f, 0f), new Vector3(0.4f, 0.5f, 0.4f));
            PrimChild(motion, "Eye", PrimitiveType.Sphere, "M_Emissive_Alpha",
                new Vector3(0f, 0.55f, 0f), Vector3.one * 0.18f);
            var mCol = motion.AddComponent<BoxCollider>();
            mCol.center = new Vector3(0f, 0.3f, 0f);
            mCol.size = new Vector3(0.45f, 0.65f, 0.45f);
            SaveDeployable(motion, "Dep_MotionSensor");

            // --- Satchel charge: PackController tracks the instance and detonates it.
            var satchel = new GameObject("Dep_Satchel") { layer = GameLayers.Deployable };
            AddHealth(satchel, 40f, HealthCategory.Deployable, Team.Alpha, "Breach Charge", true);
            AddTargetable(satchel, TargetKind.Deployable, Team.Alpha, Vector3.up * 0.15f);
            PrimChild(satchel, "Body", PrimitiveType.Cube, "M_Dark",
                new Vector3(0f, 0.15f, 0f), new Vector3(0.5f, 0.3f, 0.5f));
            PrimChild(satchel, "Lamp", PrimitiveType.Sphere, "M_Emissive_Beta",
                new Vector3(0f, 0.33f, 0f), Vector3.one * 0.1f);
            var sCol = satchel.AddComponent<BoxCollider>();
            sCol.center = new Vector3(0f, 0.18f, 0f);
            sCol.size = new Vector3(0.55f, 0.36f, 0.55f);
            SaveDeployable(satchel, "Dep_Satchel");

            // --- Proximity mine.
            var mine = new GameObject("Dep_Mine") { layer = GameLayers.Deployable };
            AddHealth(mine, 40f, HealthCategory.Deployable, Team.Alpha, "Grip Mine", true);
            var mineComp = mine.AddComponent<DeployableMine>();
            mineComp.armSeconds = 2f;
            mineComp.triggerRadius = 2.5f;
            mineComp.damage = 90f;
            mineComp.splashRadius = 5f;
            mineComp.impulseNs = 1600f;
            mineComp.explosionFxName = "FX_Explosion_M";
            PrimChild(mine, "Body", PrimitiveType.Cylinder, "M_Dark",
                new Vector3(0f, 0.05f, 0f), new Vector3(0.3f, 0.05f, 0.3f));
            var mnCol = mine.AddComponent<BoxCollider>();
            mnCol.center = new Vector3(0f, 0.06f, 0f);
            mnCol.size = new Vector3(0.32f, 0.12f, 0.32f);
            SaveDeployable(mine, "Dep_Mine");
        }

        /// <summary>
        /// THE ONE SAVE SITE FOR DEPLOYABLES, and the same recipe
        /// <see cref="SaveProjectile"/> is for projectiles: a deployable becomes
        /// multiplayer-visible by gaining a row in
        /// <c>Tools/boundary/a2/network-prefabs.tsv</c> and nothing else. As of the
        /// deployables-breadth wave ALL SIX have rows — Dep_Turret 7013, Dep_Mine 7014,
        /// Dep_InvStation 7015, Dep_PulseSensor 7016, Dep_MotionSensor 7017, Dep_Satchel
        /// 7018 — so this method's fork is now uniform. It is deliberately left as a fork
        /// rather than collapsed: an unledgered deployable must still get NO component and
        /// NO list entry, because it would fail A2-003 the moment one existed and NGO's
        /// <c>NetworkPrefabProcessor</c> would auto-register it behind our back on the next
        /// import. The next deployable someone adds arrives unledgered, and this is the
        /// branch that keeps it out until its row is written.
        ///
        /// <para><b>A row is necessary but was never sufficient.</b> Four of the six needed
        /// something the ledger cannot express first: a replicated prefab whose behaviour
        /// still runs on every peer simulates itself once per client. Dep_Mine got
        /// <c>DeployableMine</c>'s authority gate, Dep_Turret got <c>TurretBrain</c>'s, and
        /// Dep_InvStation got <c>InventoryStation</c>'s pad gate in the breadth wave. The
        /// two sensors and the satchel needed none, for reasons stated in their ledger
        /// notes rather than assumed here — a sensor mutates nothing, and every part of a
        /// satchel that does anything lives in <c>PackController</c>, which only the server
        /// runs.</para>
        ///
        /// <para><b>Why there is no NetworkTransform here when a projectile gets one.</b> A
        /// deployable's ROOT does not move: it is placed once, on a ground probe, and stays
        /// there until it dies. <c>NetworkObject.SynchronizeTransform</c> already puts the
        /// placement in the spawn message, so a NetworkTransform would add a per-tick
        /// stream that carries nothing — and 7013's own bandwidth row says so out loud.
        /// The visible cost is stated rather than hidden: a deployed turret's YAW and PITCH
        /// pivots do move, and nothing replicates them, so a remote client sees the turret
        /// where it is with a barrel that never turns. Replicating the traverse is a
        /// deliberate later piece with a measured cost, not a free component. The breadth
        /// wave's four are all genuinely static after placement — a pad, two masts and a
        /// charge — so the argument holds for them without an asterisk.</para>
        ///
        /// <para>The <c>NetworkPolicyForge</c> post-pass would stamp the identity anyway —
        /// it runs last over exactly the ledgered set — but a forge that produces a
        /// ledgered prefab is supposed to declare it at its own save site, so a reader of
        /// this method can see which deployables are network-relevant without cross
        /// referencing a later pass.</para>
        /// </summary>
        static GameObject SaveDeployable(GameObject go, string prefabName)
        {
            string path = Res + TarsiegePaths.DeployablePrefabDir + prefabName + ".prefab";
            if (NetworkIdentityForge.IsDeclared(path))
                NetworkIdentityForge.EnsureIdentity(go);

            GameObject asset = Save(go, TarsiegePaths.DeployablePrefabDir, prefabName);
            NetworkIdentityForge.EnsureDeclared(asset);
            return asset;
        }

        static Health AddHealth(GameObject go, float hp, HealthCategory category, Team team,
            string display, bool destroyOnDeath)
        {
            var h = go.AddComponent<Health>();
            h.maxHealth = hp;
            h.category = category;
            h.team = team;
            h.displayName = display;
            h.destroyOnDeath = destroyOnDeath;
            return h;
        }

        static TargetableEntity AddTargetable(GameObject go, TargetKind kind, Team team, Vector3 aimOffset)
        {
            var t = go.AddComponent<TargetableEntity>();
            t.kind = kind;
            t.team = team;
            t.aimOffset = aimOffset;
            return t;
        }

        // =============================================================== base objects

        static void ForgeBaseObjects()
        {
            // --- Generator.
            var gen = new GameObject("Generator") { layer = GameLayers.BaseObject };
            AddHealth(gen, 300f, HealthCategory.BaseObject, Team.Alpha, "Generator",
                destroyOnDeath: false);
            gen.AddComponent<Generator>();
            var genPowered = gen.AddComponent<PoweredObject>();
            gen.AddComponent<RepairableSwitch>();
            AddTargetable(gen, TargetKind.BaseStructure, Team.Alpha, Vector3.up * 2.6f);
            var genCol = gen.AddComponent<BoxCollider>();
            genCol.center = new Vector3(0f, 2.6f, 0f);
            genCol.size = new Vector3(7.2f, 5.4f, 7.2f);
            genPowered.hum = Audio(gen, "generator_hum_loop", loop: true, playOnAwake: true,
                spatialBlend: 1f, volume: 0.8f, maxDistance: 60f);
            // Hull plate (not floor plate): dense diamond tiling on the lathe profile
            // read as wicker basket; blue plate + emissive ring reads as machinery.
            MeshChild(gen, "Core", "generator_core", "M_BaseHullAlpha", Vector3.zero);
            PrimChild(gen, "Trim", PrimitiveType.Cylinder, "M_Emissive_Alpha",
                new Vector3(0f, 4.1f, 0f), new Vector3(4.4f, 0.12f, 4.4f));
            PrimChild(gen, "Foundation", PrimitiveType.Cylinder, "M_Floor",
                new Vector3(0f, 0.05f, 0f), new Vector3(3.6f, 0.05f, 3.6f));
            Save(gen, TarsiegePaths.BasePrefabDir, "Generator");

            // --- Inventory station.
            var inv = new GameObject("InventoryStation") { layer = GameLayers.BaseObject };
            AddHealth(inv, 150f, HealthCategory.BaseObject, Team.Alpha, "Armory", false);
            var invStation = inv.AddComponent<InventoryStation>();
            invStation.team = Team.Alpha;
            inv.AddComponent<PoweredObject>();
            inv.AddComponent<RepairableSwitch>();
            AddTargetable(inv, TargetKind.BaseStructure, Team.Alpha, Vector3.up * 1.2f);
            MeshChild(inv, "Visual", "inv_station", "M_Floor", Vector3.zero);
            PrimChild(inv, "Trim", PrimitiveType.Cube, "M_Emissive_Alpha",
                new Vector3(0f, 2.64f, 0.35f), new Vector3(2f, 0.05f, 1.2f));
            var invPillar = inv.AddComponent<BoxCollider>();
            invPillar.center = new Vector3(0f, 1.4f, 0.85f);
            invPillar.size = new Vector3(0.7f, 2.5f, 0.4f);
            // ONE collider per GameObject: a stable collider id addresses an object,
            // so two solid shapes on the same object cannot be told apart by a hit
            // (SimColliderRegistry rejects it). The child sits at local origin and
            // inherits the layer, so the shape is world-identical to before.
            var invPadGo = Child(inv, "PadCollider", Vector3.zero);
            var invPad = invPadGo.AddComponent<BoxCollider>();
            invPad.center = new Vector3(0f, 0.1f, 0f);
            invPad.size = new Vector3(2f, 0.2f, 2f);
            var invTrigGo = Child(inv, "PadTrigger", new Vector3(0f, 1.1f, 0f));
            var invTrig = invTrigGo.AddComponent<BoxCollider>();
            invTrig.isTrigger = true;
            invTrig.size = new Vector3(2f, 1.8f, 2f);
            invStation.padTrigger = invTrig;
            Save(inv, TarsiegePaths.BasePrefabDir, "InventoryStation");

            // Kept as a targeted sub-forge so a vehicle-bay art iteration does not
            // rebuild Generator/BaseTurret and erase their imported visual fittings.
            ForgeVehicleStation();

            // --- Base turret (barrel def + visible barrel picked per-instance by SceneForge).
            var turret = new GameObject("BaseTurret") { layer = GameLayers.BaseObject };
            AddHealth(turret, 250f, HealthCategory.BaseObject, Team.Beta, "Sentry", false);
            var tEnergy = turret.AddComponent<EnergyPool>();
            tEnergy.capacity = 40f;
            tEnergy.regenPerSecond = 10f;
            var bt = turret.AddComponent<BaseTurret>();
            bt.team = Team.Beta;
            bt.barrel = DataAsset<TurretBarrelDef>(TarsiegePaths.TurretDir, "PlasmaBarrel"); // default
            turret.AddComponent<TurretBrain>();
            turret.AddComponent<PoweredObject>();
            turret.AddComponent<RepairableSwitch>();
            AddTargetable(turret, TargetKind.BaseStructure, Team.Beta, Vector3.up * 1.2f);
            Audio(turret, "turret_fire", loop: false, playOnAwake: false, spatialBlend: 1f,
                volume: 0.9f, maxDistance: 300f);
            MeshChild(turret, "Base", "turret_base", "M_BaseHullBeta", Vector3.zero);
            var baseCol = turret.AddComponent<BoxCollider>();
            baseCol.center = new Vector3(0f, 0.6f, 0f);
            baseCol.size = new Vector3(2.5f, 1.2f, 2.5f);
            var yaw = Child(turret, "Yaw", new Vector3(0f, 1.12f, 0f));
            MeshChild(yaw, "Yoke", "turret_yoke", "M_BaseHullBeta", Vector3.zero);
            var pitch = Child(yaw, "Pitch", new Vector3(0f, 0.45f, 0f));
            MeshChild(pitch, "Barrel_AA", "turret_barrel_aa", "M_BaseHullBeta", Vector3.zero)
                .SetActive(false);
            MeshChild(pitch, "Barrel_Plasma", "turret_barrel_plasma", "M_BaseHullBeta", Vector3.zero)
                .SetActive(false);
            MeshChild(pitch, "Barrel_Mortar", "turret_barrel_mortar", "M_BaseHullBeta", Vector3.zero)
                .SetActive(false);
            MeshChild(pitch, "Barrel_Missile", "turret_barrel_missile", "M_BaseHullBeta", Vector3.zero)
                .SetActive(false);
            var tm = Child(pitch, "Muzzle", new Vector3(0f, 0f, 2f));
            bt.yawPivot = yaw.transform;
            bt.pitchPivot = pitch.transform;
            bt.muzzle = tm.transform;
            Save(turret, TarsiegePaths.BasePrefabDir, "BaseTurret");

            // --- Pulse sensor mast (base sensor, r=300).
            var mast = new GameObject("PulseSensorMast") { layer = GameLayers.BaseObject };
            AddHealth(mast, 100f, HealthCategory.BaseObject, Team.Alpha, "Pulse Sensor", false);
            var mastSensor = mast.AddComponent<PulseSensor>();
            mastSensor.radius = 300f;
            mastSensor.team = Team.Alpha;
            mast.AddComponent<PoweredObject>();
            mast.AddComponent<RepairableSwitch>();
            AddTargetable(mast, TargetKind.BaseStructure, Team.Alpha, Vector3.up * 5f);
            MeshChild(mast, "Mast", "sensor_mast", "M_HullAlpha", Vector3.zero);
            var mastDish = PrimChild(mast, "Dish", PrimitiveType.Cube, "M_HullAlpha",
                new Vector3(0f, 6.75f, 0f), new Vector3(1.1f, 0.06f, 1.1f));
            mastSensor.dish = mastDish.transform;
            var mastCol = mast.AddComponent<BoxCollider>();
            mastCol.center = new Vector3(0f, 3.3f, 0f);
            mastCol.size = new Vector3(0.5f, 6.6f, 0.5f);
            Save(mast, TarsiegePaths.BasePrefabDir, "PulseSensorMast");

            // --- Force field. Carries a Health so ForceFieldTeamProbe can read a team
            // for friendly projectile pass-through (field itself is on the ForceField
            // layer, outside DamageableMask, so only direct-fire chips it).
            var ff = new GameObject("ForceField") { layer = GameLayers.ForceField };
            AddHealth(ff, 1000f, HealthCategory.BaseObject, Team.Alpha, "Field Gate", false);
            var field = ff.AddComponent<ForceField>();
            field.team = Team.Alpha;
            field.pushSpeed = 8f;
            ff.AddComponent<PoweredObject>();
            // Field pane FIRST: ForceField toggles/pulses GetComponentInChildren<Renderer>().
            PrimChild(ff, "FieldPane", PrimitiveType.Cube, "M_Glass",
                new Vector3(0f, 1.85f, 0f), new Vector3(4.4f, 3.4f, 0.08f));
            MeshChild(ff, "Frame", "forcefield_frame", "M_Floor", Vector3.zero);
            var solid = ff.AddComponent<BoxCollider>();
            solid.center = new Vector3(0f, 1.85f, 0f);
            solid.size = new Vector3(4.4f, 3.4f, 0.25f);
            var trig = ff.AddComponent<BoxCollider>();
            trig.isTrigger = true;
            trig.center = new Vector3(0f, 1.9f, 0f);
            trig.size = new Vector3(4.8f, 3.9f, 1.4f);
            field.solidCollider = solid;
            field.triggerCollider = trig;
            Save(ff, TarsiegePaths.BasePrefabDir, "ForceField");
        }

        static void ForgeVehicleStation()
        {
            var vs = new GameObject("VehicleStation") { layer = GameLayers.BaseObject };
            AddHealth(vs, 200f, HealthCategory.BaseObject, Team.Alpha, "Hangar", false);
            var vStation = vs.AddComponent<VehicleStation>();
            vStation.team = Team.Alpha;
            vs.AddComponent<PoweredObject>();
            vs.AddComponent<RepairableSwitch>();
            AddTargetable(vs, TargetKind.BaseStructure, Team.Alpha, Vector3.up);
            MeshChild(vs, "Pad", "vehicle_pad", "M_Floor", Vector3.zero);
            var bay = Child(vs, "VehicleBay", Vector3.zero);
            // Match the bunker palette exactly: its exterior is M_BaseHullAlpha and
            // its structural edge treatment is M_Trim_Alpha. Keeping those names on
            // the reusable prefab also lets SceneForge faction-swap the complete bay.
            MeshChild(bay, "Shell", "vehicle_bay_shell", "M_BaseHullAlpha", Vector3.zero);
            MeshChild(bay, "Frame", "vehicle_bay_frame", "M_Trim_Alpha", Vector3.zero);
            MeshChild(bay, "ClearanceGlow", "vehicle_bay_glow", "M_Emissive_Alpha", Vector3.zero);

            // Collision stays deliberately simpler than the visual exoskeleton. The
            // three boxes exactly protect the ceiling and side-wall envelopes while
            // leaving local +/-Z completely open for drive-through traffic.
            var roofColGo = Child(bay, "BayRoofCollider", Vector3.zero);
            var roofCol = roofColGo.AddComponent<BoxCollider>();
            roofCol.center = new Vector3(0f, 7.9f, 0f);
            roofCol.size = new Vector3(14f, 0.8f, 18f);
            foreach (float x in new[] { -6.65f, 6.65f })
            {
                var wallColGo = Child(bay, x < 0f ? "BayWallLCollider" : "BayWallRCollider",
                    Vector3.zero);
                var wallCol = wallColGo.AddComponent<BoxCollider>();
                wallCol.center = new Vector3(x, 3.8f, 0f);
                wallCol.size = new Vector3(0.7f, 7.6f, 18f);
            }
            // Team landing chevrons — legible at 300 m, replaces invisible pad at range.
            PrimChild(vs, "PadMark_C", PrimitiveType.Cube, "M_Emissive_Alpha",
                new Vector3(0f, 0.32f, 0f), new Vector3(5f, 0.04f, 0.18f));
            PrimChild(vs, "PadMark_L", PrimitiveType.Cube, "M_Emissive_Alpha",
                new Vector3(-2.2f, 0.32f, 4.2f), new Vector3(1.6f, 0.04f, 0.14f));
            PrimChild(vs, "PadMark_R", PrimitiveType.Cube, "M_Emissive_Alpha",
                new Vector3(2.2f, 0.32f, 4.2f), new Vector3(1.6f, 0.04f, 0.14f));
            var pillar = PrimChild(vs, "ControlPillar", PrimitiveType.Cube, "M_BaseHullAlpha",
                new Vector3(5.9f, 1.2f, -4.8f), new Vector3(0.7f, 2.4f, 0.7f));
            PrimChild(pillar, "Screen", PrimitiveType.Cube, "M_Screen_Alpha",
                new Vector3(0f, 0.35f, -0.51f), new Vector3(0.8f, 0.25f, 0.05f));
            var padCol = vs.AddComponent<BoxCollider>();
            padCol.center = new Vector3(0f, 0.15f, 0f);
            padCol.size = new Vector3(8f, 0.3f, 12f);
            // One collider per GameObject — see the inventory station above.
            var pillarColGo = Child(vs, "PillarCollider", Vector3.zero);
            var pillarCol = pillarColGo.AddComponent<BoxCollider>();
            pillarCol.center = new Vector3(5.9f, 1.2f, -4.8f);
            pillarCol.size = new Vector3(0.7f, 2.4f, 0.7f);
            var anchor = Child(vs, "SpawnAnchor", new Vector3(0f, 3f, 6f));
            vStation.spawnAnchor = anchor.transform;
            Save(vs, TarsiegePaths.BasePrefabDir, "VehicleStation");
        }

        // =================================================================== vehicles

        /// <summary>
        /// Builds the two hand-forged vehicle rigs. Vehicle_Sparrow and Vehicle_R35 are
        /// NOT built here — ShipVisualForge clones them off the Shrike later in
        /// PrefabForge.Run, which is also where their network identity is applied.
        ///
        /// Both rigs finish with NetworkIdentityForge.EnsureDeclared. Today that is a
        /// deliberate no-op for Shrike and Havoc: neither has a row in
        /// Tools/boundary/a2/network-prefabs.tsv, so neither gets a NetworkObject nor a
        /// DefaultNetworkPrefabs entry, and NGO's auto-registering AssetPostprocessor
        /// has nothing to latch onto. The day they earn ledger rows + §C14 DoD records,
        /// that one line starts doing the work with no forge change.
        /// </summary>
        static void ForgeVehicles()
        {
            var blasterDef = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(
                Res + TarsiegePaths.WeaponDir + "VehicleBlaster.asset");
            var bombDef = AssetDatabase.LoadAssetAtPath<ProjectileWeaponDef>(
                Res + TarsiegePaths.WeaponDir + "HavocBomb.asset");
            var shrikeDef = DataAsset<VehicleDefinition>(TarsiegePaths.VehicleDir, "Shrike");
            var havocDef = DataAsset<VehicleDefinition>(TarsiegePaths.VehicleDir, "Havoc");
            if (blasterDef == null || bombDef == null)
                throw new InvalidOperationException("[PrefabForge] Vehicle weapon defs missing.");

            // ------------------------------------------------------------- Shrike
            var shrike = new GameObject("Vehicle_Shrike") { layer = GameLayers.Vehicle };
            var srb = shrike.AddComponent<Rigidbody>();
            srb.mass = 900f;
            srb.interpolation = RigidbodyInterpolation.Interpolate;
            srb.angularDamping = 2f;
            srb.linearDamping = 0f;
            srb.useGravity = true;

            Box(shrike, new Vector3(0f, -0.3f, 0f), new Vector3(2f, 1.4f, 7.4f));   // fuselage
            Box(shrike, new Vector3(0f, 0.1f, -0.6f), new Vector3(8.2f, 0.3f, 1.9f)); // wings
            Box(shrike, new Vector3(0f, 0.9f, -3f), new Vector3(0.25f, 1.2f, 1.3f)); // tail

            AddHealth(shrike, 300f, HealthCategory.Vehicle, Team.Alpha, "Dart",
                destroyOnDeath: true);
            var sEnergy = shrike.AddComponent<EnergyPool>();
            sEnergy.capacity = 100f;
            sEnergy.regenPerSecond = 20f;
            var sMotor = shrike.AddComponent<FlyerMotor>();
            sMotor.def = shrikeDef;
            var sRoot = shrike.AddComponent<VehicleRoot>();
            sRoot.def = shrikeDef;
            var sFlares = shrike.AddComponent<FlareDispenser>();
            AddTargetable(shrike, TargetKind.Flyer, Team.Alpha, Vector3.up * 0.5f);
            Audio(shrike, "vehicle_engine_loop", loop: true, playOnAwake: true,
                spatialBlend: 1f, volume: 0.8f, maxDistance: 300f);

            MeshChild(shrike, "Hull", "shrike_hull", "M_VehicleTribalHull", Vector3.zero);
            MeshChild(shrike, "Cockpit", "shrike_cockpit", "M_VehicleTribalInterior", Vector3.zero);
            MeshChild(shrike, "Canopy", "shrike_canopy", "M_Glass", Vector3.zero);
            var sSeatAnchor = Child(shrike, "SeatAnchor", new Vector3(0f, 0.5f, 0.9f));
            var sExits = Child(shrike, "ExitPoints", Vector3.zero);
            Transform[] shrikeExits =
            {
                Child(sExits, "ExitL", new Vector3(-3.6f, 0.3f, 0f)).transform,
                Child(sExits, "ExitR", new Vector3(3.6f, 0.3f, 0f)).transform,
                Child(sExits, "ExitRear", new Vector3(0f, 0.3f, -4.8f)).transform,
                Child(sExits, "ExitTop", new Vector3(0f, 2.6f, 0f)).transform,
            };
            var muzzleL = Child(shrike, "MuzzleL", new Vector3(-1.4f, -0.15f, 2.3f));
            var muzzleR = Child(shrike, "MuzzleR", new Vector3(1.4f, -0.15f, 2.3f));
            var sDrop = Child(shrike, "FlareDrop", new Vector3(0f, -1f, -3f));
            sFlares.dropPoint = sDrop.transform;
            ThrustFx(shrike, "FX_ThrustL", new Vector3(-1.4f, -0.15f, -2.2f));
            ThrustFx(shrike, "FX_ThrustR", new Vector3(1.4f, -0.15f, -2.2f));
            shrike.AddComponent<Tarsiege.VehicleJetRig>();

            var sCam = ChaseCam(shrike, new Vector3(0f, 3.5f, -9f));

            // Pilot seat on the ROOT so InteractionProbe hits on the hull colliders
            // resolve the seat via GetComponentInParent.
            var sSeat = shrike.AddComponent<VehicleSeat>();
            sSeat.role = SeatRole.Pilot;
            sSeat.seatAnchor = sSeatAnchor.transform;
            sSeat.exitPoints = shrikeExits;
            sSeat.seatCamera = sCam;
            sSeat.seatWeapons = new WeaponDefinition[] { blasterDef, blasterDef };
            sSeat.seatMuzzles = new[] { muzzleL.transform, muzzleR.transform };
            sSeat.fireInterval = 0.125f;
            sSeat.bombBay = null;
            sSeat.bombDef = null;
            NetworkIdentityForge.EnsureDeclared(
                Save(shrike, TarsiegePaths.VehiclePrefabDir, "Vehicle_Shrike"));

            // -------------------------------------------------------------- Havoc
            var havoc = new GameObject("Vehicle_Havoc") { layer = GameLayers.Vehicle };
            var hrb = havoc.AddComponent<Rigidbody>();
            hrb.mass = 3500f;
            hrb.interpolation = RigidbodyInterpolation.Interpolate;
            hrb.angularDamping = 2f;
            hrb.linearDamping = 0f;
            hrb.useGravity = true;

            Box(havoc, new Vector3(0f, 1.5f, 0f), new Vector3(7.4f, 3f, 13f));       // hull
            Box(havoc, new Vector3(0f, 3.3f, 4.4f), new Vector3(2.4f, 1f, 2f));      // cockpit
            Box(havoc, new Vector3(0f, 3.6f, -6f), new Vector3(0.3f, 1.7f, 2f));     // tail
            Box(havoc, new Vector3(-3.6f, 0.7f, 0f), new Vector3(1.5f, 1.5f, 11f));  // nacelles L
            Box(havoc, new Vector3(3.6f, 0.7f, 0f), new Vector3(1.5f, 1.5f, 11f));   // nacelles R

            AddHealth(havoc, 900f, HealthCategory.Vehicle, Team.Alpha, "Rook",
                destroyOnDeath: true);
            var hEnergy = havoc.AddComponent<EnergyPool>();
            hEnergy.capacity = 100f;
            hEnergy.regenPerSecond = 20f;
            var hMotor = havoc.AddComponent<FlyerMotor>();
            hMotor.def = havocDef;
            var hRoot = havoc.AddComponent<VehicleRoot>();
            hRoot.def = havocDef;
            var hFlares = havoc.AddComponent<FlareDispenser>();
            AddTargetable(havoc, TargetKind.Flyer, Team.Alpha, Vector3.up * 1.5f);
            Audio(havoc, "vehicle_engine_loop", loop: true, playOnAwake: true,
                spatialBlend: 1f, volume: 0.9f, maxDistance: 400f);

            MeshChild(havoc, "Hull", "havoc_hull", "M_VehicleTribalHull", Vector3.zero);
            MeshChild(havoc, "Cockpit", "havoc_cockpit", "M_VehicleTribalInterior", Vector3.zero);
            var hSeatAnchor = Child(havoc, "SeatAnchor", new Vector3(0f, 3.3f, 4.4f));
            var hExits = Child(havoc, "ExitPoints", Vector3.zero);
            Transform[] havocExits =
            {
                Child(hExits, "ExitL", new Vector3(-5.4f, 0.4f, 0f)).transform,
                Child(hExits, "ExitR", new Vector3(5.4f, 0.4f, 0f)).transform,
                Child(hExits, "ExitRear", new Vector3(0f, 0.4f, -8.4f)).transform,
                Child(hExits, "ExitTop", new Vector3(0f, 4.6f, 0f)).transform,
            };
            var hDrop = Child(havoc, "FlareDrop", new Vector3(0f, -0.6f, -7f));
            hFlares.dropPoint = hDrop.transform;
            var bombBay = Child(havoc, "BombBay", new Vector3(0f, -0.7f, 0f));
            var liftJetRotation = new Vector3(90f, 180f, 0f);
            ThrustFx(havoc, "FX_ThrustFL", new Vector3(-3.6f, 0f, 4.8f), liftJetRotation);
            ThrustFx(havoc, "FX_ThrustFR", new Vector3(3.6f, 0f, 4.8f), liftJetRotation);
            ThrustFx(havoc, "FX_ThrustRL", new Vector3(-3.6f, 0f, -4.8f), liftJetRotation);
            ThrustFx(havoc, "FX_ThrustRR", new Vector3(3.6f, 0f, -4.8f), liftJetRotation);
            havoc.AddComponent<Tarsiege.VehicleJetRig>();

            var hCam = ChaseCam(havoc, new Vector3(0f, 6f, -16f));

            var hSeat = havoc.AddComponent<VehicleSeat>();
            hSeat.role = SeatRole.Pilot;
            hSeat.seatAnchor = hSeatAnchor.transform;
            hSeat.exitPoints = havocExits;
            hSeat.seatCamera = hCam;
            hSeat.seatWeapons = new WeaponDefinition[0];
            hSeat.seatMuzzles = new Transform[0];
            hSeat.bombBay = bombBay.transform;
            hSeat.bombDef = bombDef;
            hSeat.bombInterval = 0.6f;

            for (int i = 0; i < 2; i++)
            {
                float x = i == 0 ? -2.4f : 2.4f;
                var seatGo = Child(havoc, "SeatPassenger" + (i + 1), new Vector3(x, 3.1f, 0f));
                seatGo.layer = GameLayers.Interactable;
                var trig = seatGo.AddComponent<SphereCollider>();
                trig.isTrigger = true;
                trig.radius = 0.7f;
                var pax = seatGo.AddComponent<VehicleSeat>();
                pax.role = SeatRole.Passenger;
                pax.seatAnchor = Child(seatGo, "Anchor", Vector3.zero).transform;
                pax.exitPoints = havocExits;
                pax.seatCamera = hCam;
                pax.seatWeapons = new WeaponDefinition[0];
                pax.seatMuzzles = new Transform[0];
                pax.bombBay = null;
                pax.bombDef = null;
            }
            NetworkIdentityForge.EnsureDeclared(
                Save(havoc, TarsiegePaths.VehiclePrefabDir, "Vehicle_Havoc"));
        }

        static void Box(GameObject go, Vector3 center, Vector3 size)
        {
            var c = go.AddComponent<BoxCollider>();
            c.center = center;
            c.size = size;
        }

        static void ThrustFx(GameObject parent, string fxName, Vector3 pos,
            Vector3? localEuler = null)
        {
            // Nozzle and particle cones are authored along +Z. Shrike engines exhaust
            // aft; Havoc's four articulated lift pods exhaust down.
            var anchor = Child(parent, fxName, pos,
                localEuler ?? new Vector3(0f, 180f, 0f));
            MeshChild(anchor, "GimballedNozzle", "vehicle_jet_nozzle",
                "M_VehicleTribalDark", Vector3.zero);
            Ps(anchor, "FlameCore", "M_Particle_Add",
                new Color(0.72f, 0.92f, 1f), new Color(0.15f, 0.55f, 1f),
                burst: 0, rate: 42f, speed: 9f, size: 0.16f, particleLife: 0.22f,
                duration: 1f, loop: true, playOnAwake: true, coneAngle: 4f);
            Ps(anchor, "FirePlume", "M_Particle_Add",
                new Color(1f, 0.80f, 0.24f), new Color(1f, 0.16f, 0.025f),
                burst: 0, rate: 28f, speed: 6.5f, size: 0.34f, particleLife: 0.38f,
                duration: 1f, loop: true, playOnAwake: true, coneAngle: 11f);
            Ps(anchor, "HeatSmoke", "M_Particle_Smoke",
                new Color(0.12f, 0.12f, 0.13f, 0.20f),
                new Color(0.30f, 0.27f, 0.23f, 0.05f),
                burst: 0, rate: 9f, speed: 3.2f, size: 0.42f, particleLife: 0.75f,
                duration: 1f, loop: true, playOnAwake: true, coneAngle: 15f);
        }

        /// <summary>
        /// Chase camera behind <paramref name="root"/>. <paramref name="camName"/> must
        /// be unique per camera *role* — CinemachineBrain custom blends are matched by
        /// GameObject name, so the player's cam is "PlayerChaseCam" while the vehicles
        /// keep "ChaseCam" (see CameraModeController.InstallToggleBlend).
        /// <paramref name="lookAtHeight"/> > 0 aims at a marker that high above the
        /// pivot instead of at the pivot itself (keeps the crosshair off the feet).
        /// </summary>
        static CinemachineCamera ChaseCam(GameObject root, Vector3 offset,
            string camName = "ChaseCam", float lookAtHeight = 0f)
        {
            var go = Child(root, camName, offset);
            var cam = go.AddComponent<CinemachineCamera>();
            cam.Priority = 0;
            cam.Lens.FieldOfView = 65f;
            cam.Follow = root.transform;
            cam.LookAt = lookAtHeight > 0f
                ? Child(root, camName + "_LookTarget", new Vector3(0f, lookAtHeight, 0f)).transform
                : root.transform;
            var follow = go.AddComponent<CinemachineFollow>();
            follow.FollowOffset = offset;
            // TrackerSettings.Default is BindingMode.WorldSpace: the -Z offset would sit
            // at world -Z forever, so the camera ends up beside/in front of the player
            // the moment they turn. LockToTargetWithWorldUp applies the offset in the
            // target's yawed frame (tilt/roll zeroed) — a classic trailing chase cam.
            follow.TrackerSettings.BindingMode = Unity.Cinemachine.TargetTracking.BindingMode.LockToTargetWithWorldUp;
            // Snappy yaw-follow: default 1s-per-axis rotation damping lets the camera
            // swing wide off-axis during turns.
            follow.TrackerSettings.PositionDamping = new Vector3(0.3f, 0.5f, 0.3f);
            follow.TrackerSettings.RotationDamping = new Vector3(0f, 0.25f, 0f);
            go.AddComponent<CinemachineHardLookAt>();
            go.SetActive(false); // CameraDirector.EnterVehicleCamera activates + boosts priority
            return cam;
        }

        // ==================================================================== sandbox

        static void ForgeSandbox()
        {
            // TargetDummy: Awake forces team/category/destroyOnDeath; wire them anyway.
            var dummy = new GameObject("TargetDummy") { layer = GameLayers.Deployable };
            AddHealth(dummy, 100f, HealthCategory.Dummy, Team.Beta, "Target Dummy", false);
            dummy.AddComponent<TargetDummy>().patrolPoints = new Transform[0];
            AddTargetable(dummy, TargetKind.Infantry, Team.Beta, Vector3.up * 2f);
            bool robotDummy = RobotDummyVisual(dummy);
            if (!robotDummy)
                MeshChild(dummy, "Visual", "dummy_target", "M_Dummy", Vector3.zero);

            // The lozenge capsule floats from y 0.6 to 3.2. A 1.82 m robot needs a
            // humanoid one or the hitbox stops matching what you are shooting at.
            var cap = dummy.AddComponent<CapsuleCollider>();
            cap.center = new Vector3(0f, robotDummy ? 0.95f : 1.9f, 0f);
            cap.radius = robotDummy ? 0.45f : 0.55f;
            cap.height = robotDummy ? 1.9f : 2.6f;
            Save(dummy, TarsiegePaths.SandboxPrefabDir, "TargetDummy");

            // CourseGate: trigger on the ROOT — PracticeCourse.Start attaches CourseGate
            // to the same GameObject, so OnTriggerEnter must land there.
            var gate = new GameObject("CourseGate");
            var gateTrig = gate.AddComponent<BoxCollider>();
            gateTrig.isTrigger = true;
            gateTrig.center = new Vector3(0f, 5f, 0f);
            gateTrig.size = new Vector3(12f, 10f, 2f);
            PrimChild(gate, "PillarL", PrimitiveType.Cube, "M_HullAlpha",
                new Vector3(-6f, 5f, 0f), new Vector3(0.7f, 10f, 0.7f));
            PrimChild(gate, "PillarR", PrimitiveType.Cube, "M_HullAlpha",
                new Vector3(6f, 5f, 0f), new Vector3(0.7f, 10f, 0.7f));
            PrimChild(gate, "TopBar", PrimitiveType.Cube, "M_Emissive_Alpha",
                new Vector3(0f, 10.2f, 0f), new Vector3(12.7f, 0.7f, 0.7f));
            Save(gate, TarsiegePaths.SandboxPrefabDir, "CourseGate");

            var wp = new GameObject("WaypointMarker");
            wp.AddComponent<Waypoint>().label = "Waypoint";
            PrimChild(wp, "Pole", PrimitiveType.Cube, "M_Emissive_Alpha",
                new Vector3(0f, 3f, 0f), new Vector3(0.25f, 6f, 0.25f));
            Save(wp, TarsiegePaths.SandboxPrefabDir, "WaypointMarker");
        }

        /// <summary>
        /// Dresses the target dummy as a Beta-red robot instead of an orange lozenge.
        /// Uses UtilityBot deliberately: it is the one pack character NOT used as an
        /// armor tier, so a dummy can never be mistaken for a player at a glance.
        /// (This tracks the tier roster — Hunter held this job until its humanized
        /// derivative became LIGHT, which put UtilityBot back on dummy duty.)
        ///
        /// This is a scene prop with no PlayerAvatar, so it takes the Beta colour as a
        /// MATERIAL rather than the runtime paint the player bodies use — hence
        /// TeamUtil.BodyColorName rather than BodyPaintColor.
        ///
        /// Returns false (and the caller keeps the old lozenge) if the pack is absent
        /// or the rig will not map, so a project without the pack still forges.
        /// </summary>
        static bool RobotDummyVisual(GameObject dummy)
        {
            const string Character = "UtilityBot";

            string fbxPath = RobotPaths.Fbx(Character);
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (fbx == null) return false;

            // Humanoid so the pack's own pose clips play; without it the dummy stands
            // in bind pose with its arms out.
            Avatar avatar = CharacterForge.EnsureRobotImport(fbxPath);

            var visual = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
            visual.name = "Visual";
            visual.transform.SetParent(dummy.transform, false);

            var mat = AssetDatabase.LoadAssetAtPath<Material>(
                RobotPaths.Mat(Character, TeamUtil.BodyColorName(Team.Beta)));
            if (mat != null)
                foreach (var r in visual.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                    r.sharedMaterials = mats;
                }

            var animator = visual.GetComponentInChildren<Animator>();
            if (animator == null) animator = visual.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.applyRootMotion = false;
            var pose = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                RobotPaths.AnimDir + "AC_" + Character + "Pose_RifleHold.controller");
            if (pose == null)
                pose = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                    RobotPaths.AnimDir + "AC_" + Character + "Pose_Idle.controller");
            if (pose != null) animator.runtimeAnimatorController = pose;

            Forge.Ok("TargetDummy visual <- " + Character + " (" +
                     TeamUtil.BodyColorName(Team.Beta) + ")");
            return true;
        }

        // ============================================================== feature props

        /// <summary>
        /// Wave-2 feature prefabs (Resources/Prefabs/Sandbox/): the parachuted
        /// SupplyCrate + Havoc flyover visual (SupplyDropEvent) and the companion
        /// Drone (CompanionDroneManager). drone_body / supply_chute meshes are
        /// authored by the parallel mesh forge — primitives stand in when absent.
        /// </summary>
        static void ForgeFeatureProps()
        {
            // --- Supply crate: drag-heavy parachute fall, E-interact restock.
            var crate = new GameObject("SupplyCrate") { layer = GameLayers.Interactable };
            var crateRb = crate.AddComponent<Rigidbody>();
            crateRb.mass = 120f;
            crateRb.linearDamping = 2.5f; // ~8 m/s terminal fall
            crateRb.interpolation = RigidbodyInterpolation.Interpolate;
            MeshChild(crate, "Visual", "crate", "M_Floor", Vector3.zero,
                localScale: Vector3.one * 1.4f);
            PrimChild(crate, "Lamp", PrimitiveType.Sphere, "M_Emissive_Alpha",
                new Vector3(0f, 1.35f, 0f), Vector3.one * 0.16f);

            // Chute child MUST be named exactly "Chute" (SupplyCrate drops it on landing).
            Mesh chuteMesh = TryLoadMesh("supply_chute");
            if (chuteMesh != null)
            {
                var chute = Child(crate, "Chute", new Vector3(0f, 2.2f, 0f));
                AddMesh(chute, chuteMesh, LoadMat("M_HullAlpha"));
            }
            else
            {
                PrimChild(crate, "Chute", PrimitiveType.Sphere, "M_HullAlpha",
                    new Vector3(0f, 2.6f, 0f), new Vector3(2.6f, 1.4f, 2.6f));
            }

            var crateSolid = crate.AddComponent<BoxCollider>();
            crateSolid.center = new Vector3(0f, 0.65f, 0f);
            crateSolid.size = new Vector3(1.5f, 1.3f, 1.5f);
            var crateTrig = crate.AddComponent<SphereCollider>();
            crateTrig.isTrigger = true;
            crateTrig.center = Vector3.up * 0.6f;
            crateTrig.radius = 1.8f;
            crate.AddComponent<SupplyCrate>();
            Save(crate, TarsiegePaths.SandboxPrefabDir, "SupplyCrate");

            // --- Companion drone.
            var drone = new GameObject("Drone") { layer = GameLayers.Deployable };
            AddHealth(drone, 60f, HealthCategory.Deployable, Team.Alpha, "Companion Drone",
                destroyOnDeath: true);
            AddTargetable(drone, TargetKind.Deployable, Team.Alpha, Vector3.zero);
            Mesh droneMesh = TryLoadMesh("drone_body");
            if (droneMesh != null)
            {
                var body = Child(drone, "Body", Vector3.zero);
                AddMesh(body, droneMesh, LoadMat("M_HullAlpha"));
            }
            else
            {
                PrimChild(drone, "Body", PrimitiveType.Sphere, "M_HullAlpha",
                    Vector3.zero, Vector3.one * 0.5f);
            }
            PrimChild(drone, "Eye", PrimitiveType.Sphere, "M_Emissive_Alpha",
                new Vector3(0f, 0.02f, 0.24f), Vector3.one * 0.12f);
            var droneCol = drone.AddComponent<SphereCollider>();
            droneCol.radius = 0.35f;
            Audio(drone, "drone_hum", loop: true, playOnAwake: true, spatialBlend: 1f,
                volume: 0.5f, maxDistance: 40f);
            drone.AddComponent<CompanionDrone>();
            Save(drone, TarsiegePaths.SandboxPrefabDir, "Drone");

            // --- Supply flyover visual: havoc hull silhouette, no physics/components
            // (SupplyDropEvent strips whatever slips through anyway).
            var flyover = new GameObject("SupplyFlyover");
            MeshChild(flyover, "Hull", "havoc_hull", "M_HullAlpha", Vector3.zero);
            ThrustFx(flyover, "FX_ThrustL", new Vector3(-3.6f, 0f, -4.8f));
            ThrustFx(flyover, "FX_ThrustR", new Vector3(3.6f, 0f, -4.8f));
            Save(flyover, TarsiegePaths.SandboxPrefabDir, "SupplyFlyover");
        }

        // ========================================================== muzzle flash pass

        /// <summary>Runs after FX prefabs exist: assign the muzzle flash to weapon defs.</summary>
        static void AssignMuzzleFlashes()
        {
            var flash = AssetDatabase.LoadAssetAtPath<GameObject>(
                Res + TarsiegePaths.FxPrefabDir + "FX_MuzzleFlash.prefab");
            var chaingunFlash = AssetDatabase.LoadAssetAtPath<GameObject>(
                Res + TarsiegePaths.FxPrefabDir + "FX_MuzzleFlash_Chaingun.prefab");
            if (flash == null)
            {
                Debug.LogWarning("[Forge] FX_MuzzleFlash missing; weapon muzzle flashes skipped.");
                return;
            }
            string[] weaponNames =
            {
                "Spinfusor", "Chaingun", "Blaster", "Plasma", "GrenadeLauncher",
                "LaserRifle", "Mortar", "MissileLauncher", "Shocklance", "VehicleBlaster"
            };
            foreach (string w in weaponNames)
            {
                var def = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(
                    Res + TarsiegePaths.WeaponDir + w + ".asset");
                if (def == null) continue;
                def.muzzleFlashPrefab = w == "Chaingun" && chaingunFlash != null
                    ? chaingunFlash : flash;
                EditorUtility.SetDirty(def);
            }
            Forge.Ok("weapon defs (muzzleFlashPrefab)");
        }

        // ================================================================= validation

        /// <summary>
        /// Fields that legitimately stay null on the prefab (runtime-wired or optional).
        /// Keyed "TypeName.fieldName".
        /// </summary>
        static readonly HashSet<string> NullAllowlist = new HashSet<string>
        {
            "InteractionProbe.viewOrigin",   // wired by PlayerAvatar.Awake
            "PoweredObject.hum",             // optional hum
            "PulseSensor.dish",              // optional rotating dish
            "VehicleSeat.bombBay",           // pilot/passenger seats without bombs
            "VehicleSeat.bombDef",
            "MissileLock.aimTransform",      // runtime-wired by WeaponController
            // Character visuals degrade to the capsule when the fetch failed; the
            // drivers self-resolve by name and null-check every path.
            "PlayerAnimationDriver.thirdPersonAnimator",
            "PlayerAnimationDriver.firstPersonAnimator",
            "CameraModeController.thirdPersonBody",
            "CameraModeController.firstPersonRig",
            "CameraModeController.chaseCam",
            "ViewmodelController.viewmodelSocket",
            "ViewmodelController.weaponSocket3P",
            // Optional 1P pose override: LockedGunForge only assigns it on VM_ (first-
            // person) nodes and ApplyTo is null-guarded; W3P rack nodes never carry one.
            "WeaponPresentation.firstPersonRecipe",
        };

        static void Validate()
        {
            var failures = new List<string>();

            string[] prefabPaths =
            {
                Res + TarsiegePaths.PlayerPrefabDir + "Player.prefab",
                Res + TarsiegePaths.ProjectilePrefabDir + "Proj_Disc.prefab",
                Res + TarsiegePaths.ProjectilePrefabDir + "Proj_Plasma.prefab",
                Res + TarsiegePaths.ProjectilePrefabDir + "Proj_Grenade.prefab",
                Res + TarsiegePaths.ProjectilePrefabDir + "Proj_Mortar.prefab",
                Res + TarsiegePaths.ProjectilePrefabDir + "Proj_Missile.prefab",
                Res + TarsiegePaths.ProjectilePrefabDir + "Proj_Blaster.prefab",
                Res + TarsiegePaths.ProjectilePrefabDir + "Proj_TurretAA.prefab",
                Res + TarsiegePaths.ProjectilePrefabDir + "Proj_TurretPlasma.prefab",
                Res + TarsiegePaths.ProjectilePrefabDir + "Proj_TurretMortar.prefab",
                Res + TarsiegePaths.ProjectilePrefabDir + "Proj_Bomb.prefab",
                Res + TarsiegePaths.FxPrefabDir + "FX_Explosion_S.prefab",
                Res + TarsiegePaths.FxPrefabDir + "FX_Explosion_M.prefab",
                Res + TarsiegePaths.FxPrefabDir + "FX_Explosion_L.prefab",
                Res + TarsiegePaths.FxPrefabDir + "FX_Sparks.prefab",
                Res + TarsiegePaths.FxPrefabDir + "FX_Tracer.prefab",
                Res + TarsiegePaths.FxPrefabDir + "FX_Impact.prefab",
                Res + TarsiegePaths.FxPrefabDir + "Flare.prefab",
                Res + TarsiegePaths.FxPrefabDir + "FX_MuzzleFlash.prefab",
                Res + TarsiegePaths.DeployablePrefabDir + "Dep_InvStation.prefab",
                Res + TarsiegePaths.DeployablePrefabDir + "Dep_Turret.prefab",
                Res + TarsiegePaths.DeployablePrefabDir + "Dep_PulseSensor.prefab",
                Res + TarsiegePaths.DeployablePrefabDir + "Dep_MotionSensor.prefab",
                Res + TarsiegePaths.DeployablePrefabDir + "Dep_Satchel.prefab",
                Res + TarsiegePaths.DeployablePrefabDir + "Dep_Mine.prefab",
                Res + TarsiegePaths.BasePrefabDir + "Generator.prefab",
                Res + TarsiegePaths.BasePrefabDir + "InventoryStation.prefab",
                Res + TarsiegePaths.BasePrefabDir + "VehicleStation.prefab",
                Res + TarsiegePaths.BasePrefabDir + "BaseTurret.prefab",
                Res + TarsiegePaths.BasePrefabDir + "PulseSensorMast.prefab",
                Res + TarsiegePaths.BasePrefabDir + "ForceField.prefab",
                Res + TarsiegePaths.VehiclePrefabDir + "Vehicle_Shrike.prefab",
                Res + TarsiegePaths.VehiclePrefabDir + "Vehicle_Havoc.prefab",
                Res + TarsiegePaths.SandboxPrefabDir + "TargetDummy.prefab",
                Res + TarsiegePaths.SandboxPrefabDir + "CourseGate.prefab",
                Res + TarsiegePaths.SandboxPrefabDir + "WaypointMarker.prefab",
                Res + TarsiegePaths.SandboxPrefabDir + "SupplyCrate.prefab",
                Res + TarsiegePaths.SandboxPrefabDir + "Drone.prefab",
                Res + TarsiegePaths.SandboxPrefabDir + "SupplyFlyover.prefab",
            };

            foreach (string path in prefabPaths)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                {
                    failures.Add("Missing prefab: " + path);
                    continue;
                }
                ValidatePrefabWiring(prefab, path, failures);
            }

            ValidateDataReferences(failures);

            if (failures.Count > 0)
            {
                foreach (string f in failures)
                    Debug.LogError("[Forge] VALIDATION: " + f);
                throw new InvalidOperationException(
                    "[PrefabForge] Validation failed with " + failures.Count + " error(s).");
            }
            Forge.Ok("PrefabForge validation (" + prefabPaths.Length + " prefabs, all wiring resolved)");
        }

        static void ValidatePrefabWiring(GameObject prefab, string path, List<string> failures)
        {
            foreach (var mb in prefab.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null)
                {
                    failures.Add(path + ": missing script on a child object");
                    continue;
                }
                Type type = mb.GetType();
                foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (field.IsDefined(typeof(NonSerializedAttribute), true)) continue;
                    if (field.IsDefined(typeof(HideInInspector), true)) continue;
                    string key = type.Name + "." + field.Name;
                    if (NullAllowlist.Contains(key)) continue;

                    if (typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType))
                    {
                        var value = (UnityEngine.Object)field.GetValue(mb);
                        if (value == null)
                            failures.Add(path + ": " + key + " is null on '" + mb.gameObject.name + "'");
                    }
                    else if (field.FieldType.IsArray &&
                             typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType.GetElementType()))
                    {
                        var arr = (Array)field.GetValue(mb);
                        if (arr == null)
                        {
                            failures.Add(path + ": " + key + " array is null on '" + mb.gameObject.name + "'");
                            continue;
                        }
                        for (int i = 0; i < arr.Length; i++)
                        {
                            var el = (UnityEngine.Object)arr.GetValue(i);
                            if (el == null)
                                failures.Add(path + ": " + key + "[" + i + "] is null on '" +
                                             mb.gameObject.name + "'");
                        }
                    }
                }
            }
        }

        static void ValidateDataReferences(List<string> failures)
        {
            // Every prefab-name string set on data assets must resolve via Resources.
            foreach (string guid in AssetDatabase.FindAssets("t:WeaponDefinition",
                         new[] { "Assets/Resources/Data" }))
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                var def = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(assetPath);
                if (def == null) continue;

                if (def is ProjectileWeaponDef proj)
                {
                    if (string.IsNullOrEmpty(proj.projectilePrefabName))
                        failures.Add(assetPath + ": empty projectilePrefabName");
                    else if (Resources.Load<GameObject>(
                                 TarsiegePaths.ProjectilePrefabDir + proj.projectilePrefabName) == null)
                        failures.Add(assetPath + ": projectile prefab '" + proj.projectilePrefabName +
                                     "' not found in Resources/" + TarsiegePaths.ProjectilePrefabDir);
                }
                if (def is DeployableWeaponDef dep)
                {
                    if (string.IsNullOrEmpty(dep.deployPrefabName))
                        failures.Add(assetPath + ": empty deployPrefabName");
                    else if (Resources.Load<GameObject>(
                                 TarsiegePaths.DeployablePrefabDir + dep.deployPrefabName) == null)
                        failures.Add(assetPath + ": deploy prefab '" + dep.deployPrefabName +
                                     "' not found");
                }
                if (def is HitscanWeaponDef hs)
                {
                    if (!string.IsNullOrEmpty(hs.tracerFxName) &&
                        Resources.Load<GameObject>(TarsiegePaths.FxPrefabDir + hs.tracerFxName) == null)
                        failures.Add(assetPath + ": tracer FX '" + hs.tracerFxName + "' not found");
                    if (Resources.Load<GameObject>(TarsiegePaths.FxPrefabDir + hs.impactFxName) == null)
                        failures.Add(assetPath + ": impact FX '" + hs.impactFxName + "' not found");
                }
            }

            foreach (string guid in AssetDatabase.FindAssets("t:PackDefinition",
                         new[] { "Assets/Resources/Data" }))
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                var pack = AssetDatabase.LoadAssetAtPath<PackDefinition>(assetPath);
                if (pack == null || pack.kind != PackKind.Deployable) continue;
                if (string.IsNullOrEmpty(pack.deployPrefabName))
                    failures.Add(assetPath + ": deployable pack with empty deployPrefabName");
                else if (Resources.Load<GameObject>(
                             TarsiegePaths.DeployablePrefabDir + pack.deployPrefabName) == null)
                    failures.Add(assetPath + ": deploy prefab '" + pack.deployPrefabName + "' not found");
            }

            foreach (string guid in AssetDatabase.FindAssets("t:VehicleDefinition",
                         new[] { "Assets/Resources/Data" }))
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                var v = AssetDatabase.LoadAssetAtPath<VehicleDefinition>(assetPath);
                if (v == null) continue;
                if (Resources.Load<GameObject>(TarsiegePaths.VehiclePrefabDir + v.prefabName) == null)
                    failures.Add(assetPath + ": vehicle prefab '" + v.prefabName + "' not found");
            }

            foreach (string guid in AssetDatabase.FindAssets("t:TurretBarrelDef",
                         new[] { "Assets/Resources/Data" }))
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                var b = AssetDatabase.LoadAssetAtPath<TurretBarrelDef>(assetPath);
                if (b != null && b.projectile == null)
                    failures.Add(assetPath + ": barrel def has null projectile");
            }

            // FX names referenced from runtime code + prefab components.
            string[] requiredFx =
            {
                "FX_Explosion_S", "FX_Explosion_M", "FX_Explosion_L",
                "FX_Sparks", "FX_Tracer", "FX_Impact", "Flare", "FX_MuzzleFlash",
                "FX_MuzzleFlash_Chaingun", "FX_Explosion_Grenade", "FX_Explosion_Mortar"
            };
            foreach (string fx in requiredFx)
                if (Resources.Load<GameObject>(TarsiegePaths.FxPrefabDir + fx) == null)
                    failures.Add("Required FX prefab '" + fx + "' not found in Resources/" +
                                 TarsiegePaths.FxPrefabDir);

            // explosionFxName strings baked into projectile/mine prefabs.
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab",
                         new[] { "Assets/Resources/Prefabs" }))
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                if (prefab == null) continue;
                foreach (var p in prefab.GetComponentsInChildren<Projectile>(true))
                    CheckFxName(assetPath, p.explosionFxName, failures);
                foreach (var m in prefab.GetComponentsInChildren<HomingMissile>(true))
                    CheckFxName(assetPath, m.explosionFxName, failures);
                foreach (var m in prefab.GetComponentsInChildren<DeployableMine>(true))
                    CheckFxName(assetPath, m.explosionFxName, failures);
            }
        }

        static void CheckFxName(string owner, string fxName, List<string> failures)
        {
            if (string.IsNullOrEmpty(fxName)) return;
            if (Resources.Load<GameObject>(TarsiegePaths.FxPrefabDir + fxName) == null)
                failures.Add(owner + ": explosionFxName '" + fxName + "' not found");
        }
    }
}
