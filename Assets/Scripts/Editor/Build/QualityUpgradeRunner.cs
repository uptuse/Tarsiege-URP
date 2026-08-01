using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Tarsiege.EditorBuild
{
    /// <summary>Applies presentation upgrades to an already-forged sandbox scene.</summary>
    internal static class QualityUpgradeRunner
    {
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";

        [MenuItem("Tarsiege/Pipeline/Apply Quality Upgrades")]
        public static void Run()
        {
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            UpgradeReflectionProbes();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[QualityUpgrade] Reflection probe layout upgraded.");
        }

        public static void BakeApvL2()
        {
            ApvForge.Run();
        }

        public static void InstallSsr()
        {
            const string path = "Assets/Settings/URP_Showcase_Renderer.asset";
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
            if (renderer == null)
                throw new System.InvalidOperationException("Missing " + path);

            for (int i = renderer.rendererFeatures.Count - 1; i >= 0; i--)
            {
                if (renderer.rendererFeatures[i] is not TarsiegeScreenSpaceReflectionsFeature old)
                    continue;
                renderer.rendererFeatures.RemoveAt(i);
                Object.DestroyImmediate(old, true);
            }

            var feature = ScriptableObject.CreateInstance<TarsiegeScreenSpaceReflectionsFeature>();
            feature.name = "TarsiegeScreenSpaceReflections";
            feature.hideFlags = HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(feature, renderer);
            renderer.rendererFeatures.Add(feature);

            var serialized = new SerializedObject(feature);
            SerializedProperty shaderProperty = serialized.FindProperty("shader");
            if (shaderProperty != null)
                shaderProperty.objectReferenceValue =
                    Shader.Find("Tarsiege/ScreenSpaceReflections");
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(renderer);
            AssetDatabase.SaveAssets();
            Debug.Log("[QualityUpgrade] Showcase SSR renderer feature installed.");
        }

        public static void ApplyMaterialMicroDetail()
        {
            const string texturePath = "Assets/Textures/Detail/T_MicroSurface_Normal.png";
            AssetDatabase.ImportAsset(texturePath, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(texturePath) is TextureImporter importer)
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 8;
                importer.mipmapEnabled = true;
                importer.maxTextureSize = 2048;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.SaveAndReimport();
            }

            Texture2D detail = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            if (detail == null)
                throw new System.InvalidOperationException("Failed to import " + texturePath);

            int upgraded = 0;
            string[] folders = { "Assets/Materials", "Assets/Resources/BES" };
            foreach (string guid in AssetDatabase.FindAssets("t:Material", folders))
            {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(
                    AssetDatabase.GUIDToAssetPath(guid));
                if (!ShouldReceiveMicroDetail(material)) continue;
                material.SetTexture("_DetailNormalMap", detail);
                material.SetTextureScale("_DetailNormalMap", new Vector2(14f, 14f));
                material.SetFloat("_DetailNormalMapScale", 0.32f);
                material.EnableKeyword("_DETAIL_MULX2");
                EditorUtility.SetDirty(material);
                upgraded++;
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[QualityUpgrade] Applied micro-detail normal to {upgraded} materials.");
        }

        internal static bool ShouldReceiveMicroDetail(Material material)
        {
            if (material == null || material.shader == null ||
                material.shader.name != "Universal Render Pipeline/Lit" ||
                !material.HasProperty("_DetailNormalMap"))
                return false;

            string name = material.name.ToLowerInvariant();
            string[] excluded =
            {
                "grass", "terrain", "rock", "cliff", "glass", "screen", "emissive",
                "glow", "particle", "ghost", "projectile", "moon", "cloud", "aurora"
            };
            foreach (string token in excluded)
                if (name.Contains(token)) return false;
            return true;
        }

        public static void CaptureShowcasePreview()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            VisualQualityProfile showcase = Resources.Load<VisualQualityProfile>(
                "Data/Presentation/VisualQuality_Showcase");
            showcase?.Apply();
            SkyDirector sky = Object.FindAnyObjectByType<SkyDirector>();
            if (sky != null)
            {
                sky.TimeOfDay01 = sky.bootTimeOfDay01;
                sky.StormWeight01 = 0f;
                sky.ApplyImmediate();
            }

            Camera camera = Camera.main;
            if (camera == null)
                throw new System.InvalidOperationException("Main camera missing");

            const int width = 1920;
            const int height = 1080;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf);
            var pixels = new Texture2D(width, height, TextureFormat.RGBA32, false);
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            try
            {
                camera.targetTexture = target;
                for (int i = 0; i < 8; i++) camera.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                pixels.Apply();
                System.IO.File.WriteAllBytes("/tmp/tarsiege-showcase-quality.png",
                    pixels.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(pixels);
            }
            Debug.Log("[QualityUpgrade] Showcase preview captured.");
        }

        public static void CaptureBenchmark()
        {
            ScreenshotTool.Run();
        }

        static void UpgradeReflectionProbes()
        {
            foreach (ReflectionProbe probe in Object.FindObjectsByType<ReflectionProbe>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(probe.gameObject);

            CreateBaseProbe("Alpha Base Reflection Probe", GameObject.Find("AlphaBase"));
            CreateInteriorProbe("Alpha Interior Reflection Probe", GameObject.Find("Alpha Bunker"));
            CreateBaseProbe("Beta Base Reflection Probe", GameObject.Find("BetaBase"));
            CreateInteriorProbe("Beta Interior Reflection Probe", GameObject.Find("Beta Bunker"));
        }

        static void CreateBaseProbe(string name, GameObject target)
        {
            if (target == null)
            {
                Debug.LogWarning("[QualityUpgrade] Missing target for " + name);
                return;
            }
            Bounds bounds = RendererBounds(target);
            Vector3 size = bounds.size;
            size.x = Mathf.Max(size.x, 190f);
            size.y = Mathf.Clamp(size.y + 10f, 40f, 70f);
            size.z = Mathf.Max(size.z, 190f);
            CreateProbe(name, bounds.center + Vector3.up * 3f, size, 12f, 1);
        }

        static void CreateInteriorProbe(string name, GameObject target)
        {
            if (target == null)
            {
                Debug.LogWarning("[QualityUpgrade] Missing target for " + name);
                return;
            }
            Bounds bounds = RendererBounds(target);
            Vector3 size = bounds.size;
            size.x = Mathf.Clamp(size.x - 8f, 50f, 86f);
            size.y = Mathf.Clamp(size.y - 2f, 12f, 24f);
            size.z = Mathf.Clamp(size.z - 8f, 36f, 58f);
            CreateProbe(name, bounds.center, size, 6f, 2);
        }

        static void CreateProbe(string name, Vector3 position, Vector3 size,
            float blendDistance, int importance)
        {
            var go = new GameObject(name);
            go.transform.position = position;
            var probe = go.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Baked;
            probe.size = size;
            probe.resolution = 256;
            probe.hdr = true;
            probe.boxProjection = true;
            probe.blendDistance = blendDistance;
            probe.importance = importance;
        }

        static Bounds RendererBounds(GameObject root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return new Bounds(root.transform.position, Vector3.one);
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            return bounds;
        }
    }
}
