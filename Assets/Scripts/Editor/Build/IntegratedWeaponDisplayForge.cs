using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Installs static Blender-authored display modules into the seven locked first-person
    /// weapons. Geometry comes only from imported FBX assets; this forge creates no primitives.
    /// Housing and trim reuse materials already present on each receiving weapon.
    /// </summary>
    internal static class IntegratedWeaponDisplayForge
    {
        const string Root = "Assets/Content/Weapons/DisplayModules/";
        const string MaterialRoot = Root + "Materials/";
        const string AtlasPath = Root + "T_WeaponDisplayDigits.png";
        const string ScreenSource = "Assets/Materials/M_Screen_Alpha.mat";
        const string PanelFallback =
            "Assets/Content/Weapons/FamilyMaterials/Materials/M_WF_PanelNavy.mat";

        readonly struct Layout
        {
            public readonly string asset;
            public readonly float x;
            public readonly float y;
            public readonly float z;
            public readonly float length;
            public readonly Vector3 euler;

            public Layout(string asset, float x, float y, float z, float length,
                Vector3 euler)
            {
                this.asset = asset;
                this.x = x;
                this.y = y;
                this.z = z;
                this.length = length;
                this.euler = euler;
            }
        }

        internal static void Apply(string id, string weaponId, Transform node, Transform model)
        {
            if (!TryLayout(id, out Layout layout)) return;

            Transform stale = node.Find("IntegratedDisplay");
            if (stale != null) UnityEngine.Object.DestroyImmediate(stale.gameObject);

            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(Root + layout.asset);
            if (source == null)
            {
                Debug.LogWarning("[WeaponDisplay] missing static module " + layout.asset);
                return;
            }

            if (!TryBounds(node, model, out Bounds weaponBounds)) return;

            GameObject module = (GameObject)PrefabUtility.InstantiatePrefab(source);
            PrefabUtility.UnpackPrefabInstance(module, PrefabUnpackMode.Completely,
                InteractionMode.AutomatedAction);
            module.name = "IntegratedDisplay";
            module.transform.SetParent(node, false);
            module.transform.localPosition = Vector3.zero;
            module.transform.localRotation = Quaternion.identity;
            module.transform.localScale = Vector3.one;
            SetLayerRecursive(module.transform, node.gameObject.layer);

            if (!TryBounds(node, module.transform, out Bounds moduleBounds) ||
                moduleBounds.size.y <= 0.00001f)
            {
                UnityEngine.Object.DestroyImmediate(module);
                Debug.LogWarning("[WeaponDisplay] imported module has no usable bounds for " + id);
                return;
            }

            float scale = weaponBounds.size.z * layout.length / moduleBounds.size.y;
            // Keep the authored silhouette, but fit its cross-section to the receiving
            // receiver. Long, narrow rifles must not inherit an ordnance-width enclosure.
            float naturalWidth = moduleBounds.size.x * scale;
            float naturalHeight = moduleBounds.size.z * scale;
            float widthLimit = Mathf.Max(weaponBounds.size.x * .88f,
                weaponBounds.size.z * .095f);
            float heightLimit = Mathf.Max(weaponBounds.size.y * .52f,
                weaponBounds.size.z * .095f);
            float widthFit = naturalWidth > 0f
                ? Mathf.Min(1f, widthLimit / naturalWidth) : 1f;
            float heightFit = naturalHeight > 0f
                ? Mathf.Min(1f, heightLimit / naturalHeight) : 1f;
            module.transform.localScale =
                new Vector3(scale * widthFit, scale * heightFit, scale);
            module.transform.localRotation = Quaternion.Euler(layout.euler);
            module.transform.localPosition = new Vector3(
                weaponBounds.center.x + weaponBounds.size.x * layout.x,
                Mathf.Lerp(weaponBounds.min.y, weaponBounds.max.y, layout.y),
                Mathf.Lerp(weaponBounds.min.z, weaponBounds.max.z, layout.z));

            Material housing = SelectDonorMaterial(model, null);
            Material trim = SelectDonorMaterial(model, housing);
            if (housing == null)
                housing = AssetDatabase.LoadAssetAtPath<Material>(PanelFallback);
            if (trim == null)
                trim = AssetDatabase.LoadAssetAtPath<Material>(PanelFallback) ?? housing;

            
            bool overlayOnly = id == "gun_blaster" || id == "gun_plasma";
EnsureDisplayMaterials(out Material screen, out Material digit,
                out Material readiness);

            var digitRenderers = new List<Renderer>(3);
            var tickRenderers = new List<Renderer>(5);
            foreach (Renderer renderer in module.GetComponentsInChildren<Renderer>(true))
            {
                string n = renderer.name;
                if (overlayOnly &&
                    n.IndexOf("_Digit_", StringComparison.OrdinalIgnoreCase) < 0 &&
                    n.IndexOf("_Ready_", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    renderer.enabled = false;
                    continue;
                }
                if (n.IndexOf("_Digit_", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    renderer.sharedMaterial = digit;
                    digitRenderers.Add(renderer);
                }
                else if (n.IndexOf("_Ready_", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    renderer.sharedMaterial = readiness;
                    tickRenderers.Add(renderer);
                }
                else if (n.IndexOf("ScreenGlass", StringComparison.OrdinalIgnoreCase) >= 0)
                    renderer.sharedMaterial = screen;
                else if (n.IndexOf("_Housing", StringComparison.OrdinalIgnoreCase) >= 0)
                    renderer.sharedMaterial = housing;
                else
                    renderer.sharedMaterial = trim;

                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            digitRenderers.Sort((a, b) =>
                string.CompareOrdinal(a.name, b.name));
            tickRenderers.Sort((a, b) =>
                string.CompareOrdinal(a.name, b.name));

            WeaponIntegratedDisplay driver =
                node.GetComponent<WeaponIntegratedDisplay>();
            if (driver == null) driver = node.gameObject.AddComponent<WeaponIntegratedDisplay>();
            driver.Configure(weaponId, PreviewValue(weaponId),
                digitRenderers.ToArray(), tickRenderers.ToArray());

            Debug.Log("[WeaponDisplay] " + id + " <- " + layout.asset +
                " housing=" + (housing != null ? housing.name : "none") +
                " trim=" + (trim != null ? trim.name : "none"));
        }

static bool TryLayout(string id, out Layout layout)
        {
            switch (id)
            {
                case "gun_spinfusor":
                    layout = new Layout("Display_Rail.fbx", -.275f, .645f, .338f, .040f,
                        new Vector3(278.1f, 10.0f, 30.0f));
                    return true;
                case "gun_grenade":
                    layout = new Layout("Display_Heavy.fbx", -.311f, .777f, .551f, .050f,
                        new Vector3(318.7f, 145.0f, 342.9f));
                    return true;
                case "gun_plasma":
                    layout = new Layout("Display_Energy.fbx", -.414f, .836f, .272f, .042f,
                        new Vector3(276.7f, 60.0f, 7.3f));
                    return true;
                case "gun_laser":
                    layout = new Layout("Display_Rail.fbx", .600f, 1.000f, .180f, .100f,
                        new Vector3(283.5f, 347.4f, 163.0f));
                    return true;
                case "gun_mortar":
                    layout = new Layout("Display_Inset.fbx", -.150f, 1.280f, .523f, .014f,
                        new Vector3(276.5f, 23.6f, 2.7f));
                    return true;
                case "gun_chaingun":
                    layout = new Layout("Display_Rail.fbx", 1.300f, -.350f, .160f, .200f,
                        new Vector3(280.0f, 17.0f, 165.0f));
                    return true;
                case "gun_blaster":
                    layout = new Layout("Display_Energy.fbx", -.560f, .963f, .251f, .040f,
                        new Vector3(280.0f, 17.1f, 330.0f));
                    return true;
                default:
                    layout = default;
                    return false;
            }
        }

        static int PreviewValue(string weaponId)
        {
            switch (weaponId)
            {
                case "Spinfusor": return 20;
                case "GrenadeLauncher": return 15;
                case "Plasma": return 30;
                case "LaserRifle": return 100;
                case "Mortar": return 10;
                case "Chaingun": return 200;
                case "Blaster": return 100;
                default: return 0;
            }
        }

        static Material SelectDonorMaterial(Transform model, Material exclude)
        {
            var candidates = new List<(Material material, float score)>();
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                Vector3 s = renderer.bounds.size;
                float volume = Mathf.Max(0.000001f, s.x * s.y * s.z);
                foreach (Material material in renderer.sharedMaterials)
                {
                    if (material == null || material == exclude ||
                        IsEffectMaterial(material.name))
                        continue;
                    float score = volume;
                    string n = material.name;
                    if (n.IndexOf("Body", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Metal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Panel", StringComparison.OrdinalIgnoreCase) >= 0)
                        score *= 1.4f;
                    candidates.Add((material, score));
                }
            }
            return candidates.OrderByDescending(c => c.score)
                .Select(c => c.material).FirstOrDefault();
        }

        static bool IsEffectMaterial(string name)
        {
            return name.IndexOf("Glow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Emiss", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Screen", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Decal", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static void EnsureDisplayMaterials(out Material screen, out Material digit,
            out Material readiness)
        {
            if (!AssetDatabase.IsValidFolder(MaterialRoot.TrimEnd('/')))
                AssetDatabase.CreateFolder(Root.TrimEnd('/'), "Materials");

            Material source = AssetDatabase.LoadAssetAtPath<Material>(ScreenSource);
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");

            screen = LoadOrCreate(MaterialRoot + "M_WeaponDisplayScreen.mat", source, lit);
            screen.SetColor("_BaseColor", new Color(.002f, .009f, .012f, 1f));
            screen.SetFloat("_Metallic", .42f);
            screen.SetFloat("_Smoothness", .82f);
            screen.SetColor("_EmissionColor", new Color(0f, .028f, .035f, 1f));
            screen.EnableKeyword("_EMISSION");

            Texture2D atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(AtlasPath);
            if (AssetImporter.GetAtPath(AtlasPath) is TextureImporter importer)
            {
                bool changed = importer.mipmapEnabled ||
                    importer.textureCompression != TextureImporterCompression.Uncompressed ||
                    importer.filterMode != FilterMode.Point ||
                    importer.wrapMode != TextureWrapMode.Clamp;
                importer.mipmapEnabled = false;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.filterMode = FilterMode.Point;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                if (changed) importer.SaveAndReimport();
                atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(AtlasPath);
            }

            digit = LoadOrCreate(MaterialRoot + "M_WeaponDisplayDigits.mat", source, lit);
            digit.SetTexture("_BaseMap", atlas);
            digit.SetTexture("_EmissionMap", atlas);
            digit.SetColor("_BaseColor", Color.white);
            digit.SetColor("_EmissionColor", new Color(.03f, 2.5f, 3.2f, 1f));
            digit.SetFloat("_AlphaClip", 1f);
            digit.SetFloat("_Cutoff", .38f);
            digit.EnableKeyword("_ALPHATEST_ON");
            digit.EnableKeyword("_EMISSION");
            digit.SetOverrideTag("RenderType", "TransparentCutout");
            digit.renderQueue = (int)RenderQueue.AlphaTest;

            readiness = LoadOrCreate(MaterialRoot + "M_WeaponDisplayReadiness.mat",
                source, lit);
            readiness.SetTexture("_BaseMap", null);
            readiness.SetTexture("_EmissionMap", null);
            readiness.SetColor("_BaseColor", new Color(.03f, .86f, 1f, 1f));
            readiness.SetColor("_EmissionColor", new Color(.05f, 2.2f, 2.8f, 1f));
            readiness.EnableKeyword("_EMISSION");

            EditorUtility.SetDirty(screen);
            EditorUtility.SetDirty(digit);
            EditorUtility.SetDirty(readiness);
        }

        static Material LoadOrCreate(string path, Material source, Shader fallback)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = source != null ? new Material(source) : new Material(fallback);
            material.name = System.IO.Path.GetFileNameWithoutExtension(path);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        static bool TryBounds(Transform node, Transform root, out Bounds bounds)
        {
            bounds = default;
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return false;
            Vector3 min = Vector3.one * float.MaxValue;
            Vector3 max = Vector3.one * float.MinValue;
            foreach (Renderer renderer in renderers)
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = new Vector3(
                        (i & 1) == 0 ? renderer.bounds.min.x : renderer.bounds.max.x,
                        (i & 2) == 0 ? renderer.bounds.min.y : renderer.bounds.max.y,
                        (i & 4) == 0 ? renderer.bounds.min.z : renderer.bounds.max.z);
                    Vector3 local = node.InverseTransformPoint(corner);
                    min = Vector3.Min(min, local);
                    max = Vector3.Max(max, local);
                }
            bounds.SetMinMax(min, max);
            return true;
        }

        static void SetLayerRecursive(Transform root, int layer)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = layer;
        }
    }
}
