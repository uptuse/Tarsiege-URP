using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Imports and captures real material options without changing the approved runtime set.
    /// </summary>
    internal static class MediumHeadColorwayReviewTool
    {
        const string PlayerPath = "Assets/Resources/Prefabs/Player/Player.prefab";
        const string CanonicalMaterialPath =
            "Assets/Materials/Character/Approved/Medium/M_Roamer_Medium_Head.mat";
        const string TextureRoot =
            "Assets/Textures/Character/Review/RoamerMediumHeadColorways";
        const string MaterialRoot =
            "Assets/Materials/Character/Review/MediumHeadColorways";
        const string Output =
            "Artifacts/review/armor-materials-20260826/medium-head-colorways";
        const string DecalTextureRoot =
            "Assets/Textures/Character/Review/RoamerMediumHeadDecals";
        const string DecalMaterialRoot =
            "Assets/Materials/Character/Review/MediumHeadDecals";
        const string DecalOutput =
            "Artifacts/review/armor-materials-20260827/medium-head-decals";
        const int Width = 900;
        const int Height = 900;

        static readonly string[] Slugs = { "Aerospace", "Frontier", "Sovereign" };
        static readonly string[] DecalSlugs =
        {
            "CrestShield", "CrestPillar", "CrestHex", "CrestCapsule", "CrestSplit",
            "CrownBlock", "OffsetCrest", "LowerCrest", "CrestBrow", "CrestDisc",
            "Dome", "SplitDome", "KeyBlock", "CrownArch", "OffsetMonolith",
            "HammerBlock", "SteppedFortress", "TwinBlocks", "TwinEclipse", "BroadMask"
        };
        static bool decalMode;

        [MenuItem("Let Gravity Wait/Armor/Capture Medium Head Decal Review")]
        internal static void RunDecals()
        {
            decalMode = true;
            try { Run(); }
            finally { decalMode = false; }
        }

        [MenuItem("Let Gravity Wait/Armor/Capture Medium Head Colorway Review")]
        internal static void Run()
        {
            string[] slugs = decalMode ? DecalSlugs : Slugs;
            string output = decalMode ? DecalOutput : Output;
            Material[] options = decalMode
                ? CreateOrUpdateDecalMaterials()
                : CreateOrUpdateReviewMaterials();
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            if (prefab == null) throw new InvalidOperationException("Missing " + PlayerPath);

            Directory.CreateDirectory(output);
            GameObject player = UnityEngine.Object.Instantiate(prefab);
            player.name = "MediumHeadColorwayReviewPlayer";
            player.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            GameObject cameraGo = new GameObject("MediumHeadColorwayReviewCamera");
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 34f;
            camera.aspect = 1f;
            camera.nearClipPlane = .025f;
            camera.farClipPlane = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.024f, .032f, .045f);
            camera.allowHDR = true;

            GameObject key = CreateDirectional(
                "MediumHeadReviewKey", 1.55f, new Color(1f, .96f, .91f),
                new Vector3(30f, -35f, 0f));
            GameObject fill = CreateDirectional(
                "MediumHeadReviewFill", .68f, new Color(.51f, .68f, 1f),
                new Vector3(18f, 142f, 0f));
            GameObject rim = CreateDirectional(
                "MediumHeadReviewRim", 1.05f, new Color(.62f, .85f, 1f),
                new Vector3(24f, 202f, 0f));

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "MediumHeadColorwayReviewGround";
            ground.transform.localScale = Vector3.one * 4f;
            Material groundMaterial = new Material(
                Shader.Find("Universal Render Pipeline/Lit"));
            groundMaterial.SetColor("_BaseColor", new Color(.055f, .064f, .078f));
            groundMaterial.SetFloat("_Smoothness", .18f);
            ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;

            AmbientMode oldMode = RenderSettings.ambientMode;
            Color oldLight = RenderSettings.ambientLight;
            float oldIntensity = RenderSettings.ambientIntensity;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.19f, .21f, .25f);
            RenderSettings.ambientIntensity = .70f;

            try
            {
                foreach (Camera embedded in player.GetComponentsInChildren<Camera>(true))
                    embedded.enabled = false;
                Transform fpRoot = Find(player.transform, "FirstPersonRig");
                Transform tpRoot = Find(player.transform, "ThirdPersonBody");
                if (fpRoot == null || tpRoot == null)
                    throw new InvalidOperationException("Player presentation roots missing");
                fpRoot.gameObject.SetActive(false);
                tpRoot.gameObject.SetActive(true);

                PlayerAvatar avatar = player.GetComponent<PlayerAvatar>();
                ArmorVisualController controller = player.GetComponent<ArmorVisualController>();
                if (avatar != null) avatar.team = Team.Alpha;
                if (controller != null) controller.ApplyTeamPaint();

                Transform tier = ActivateMedium(tpRoot);
                foreach (Renderer renderer in player.GetComponentsInChildren<Renderer>(true))
                    renderer.enabled = renderer.transform.IsChildOf(tier);
                HideWeapons(tier);
                SampleIdle(tier);

                var headRenderers = new List<Renderer>();
                var headSlots = new List<int>();
                foreach (Renderer renderer in tier.GetComponentsInChildren<Renderer>(true))
                    for (int index = 0; index < renderer.sharedMaterials.Length; index++)
                    {
                        Material material = renderer.sharedMaterials[index];
                        if (material != null && material.name == "M_Roamer_Medium_Head")
                        {
                            headRenderers.Add(renderer);
                            headSlots.Add(index);
                        }
                    }
                if (headRenderers.Count == 0)
                    throw new InvalidOperationException("No Medium head material slots found");

                Bounds bounds = EnabledBounds(player);
                Vector3 target = bounds.center + Vector3.up * bounds.extents.y * .75f;
                float distance = FrameDistance(bounds) * .265f;

                for (int optionIndex = 0; optionIndex < options.Length; optionIndex++)
                {
                    for (int slotIndex = 0; slotIndex < headRenderers.Count; slotIndex++)
                    {
                        Renderer renderer = headRenderers[slotIndex];
                        Material[] materials = renderer.sharedMaterials;
                        materials[headSlots[slotIndex]] = options[optionIndex];
                        renderer.sharedMaterials = materials;
                        renderer.SetPropertyBlock(null, headSlots[slotIndex]);
                    }

                    string optionOutput = Path.Combine(
                        output, (optionIndex + 1) + "_" + slugs[optionIndex].ToLowerInvariant());
                    Directory.CreateDirectory(optionOutput);
                    PoseCamera(camera, bounds, 0f, distance, target);
                    Capture(camera, Path.Combine(optionOutput, "front.png"));
                    PoseCamera(camera, bounds, 38f, distance, target);
                    Capture(camera, Path.Combine(optionOutput, "threequarter.png"));
                    PoseCamera(camera, bounds, 90f, distance, target);
                    Capture(camera, Path.Combine(optionOutput, "profile.png"));
                    if (decalMode)
                    {
                        PoseCameraElevated(camera, bounds, 38f, distance, target);
                        Capture(camera, Path.Combine(optionOutput, "elevated.png"));
                    }
                }
            }
            finally
            {
                RenderSettings.ambientMode = oldMode;
                RenderSettings.ambientLight = oldLight;
                RenderSettings.ambientIntensity = oldIntensity;
                UnityEngine.Object.DestroyImmediate(player);
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(key);
                UnityEngine.Object.DestroyImmediate(fill);
                UnityEngine.Object.DestroyImmediate(rim);
                UnityEngine.Object.DestroyImmediate(groundMaterial);
                UnityEngine.Object.DestroyImmediate(ground);
            }

            AssetDatabase.Refresh();
            Debug.Log("[MediumHeadReview] captured " +
                      (options.Length * (decalMode ? 4 : 3)) +
                      " real Unity review frames to " + output);
        }

        static Material[] CreateOrUpdateReviewMaterials()
        {
            EnsureFolder("Assets/Materials/Character/Review");
            EnsureFolder(MaterialRoot);
            Material canonical = AssetDatabase.LoadAssetAtPath<Material>(
                CanonicalMaterialPath);
            if (canonical == null)
                throw new InvalidOperationException("Missing " + CanonicalMaterialPath);

            ConfigureTexture(TextureRoot + "/T_Roamer_Medium_Head_Review_NormalGL.png",
                false, true);
            ConfigureTexture(
                TextureRoot + "/T_Roamer_Medium_Head_Review_MetallicSmoothness.png",
                false, false);
            ConfigureTexture(TextureRoot + "/T_Roamer_Medium_Head_Review_AO.png",
                false, false);
            var materials = new Material[Slugs.Length];
            for (int index = 0; index < Slugs.Length; index++)
            {
                string slug = Slugs[index];
                string basePath = TextureRoot + "/T_Roamer_Medium_Head_" +
                                  slug + "_BaseColor.png";
                string emissionPath = TextureRoot + "/T_Roamer_Medium_Head_" +
                                      slug + "_Emissive.png";
                ConfigureTexture(basePath, true, false);
                ConfigureTexture(emissionPath, true, false);
                string path = MaterialRoot + "/M_Roamer_Medium_Head_Review_" +
                              slug + ".mat";
                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null)
                {
                    material = new Material(canonical);
                    AssetDatabase.CreateAsset(material, path);
                }
                else material.CopyPropertiesFromMaterial(canonical);
                material.name = "M_Roamer_Medium_Head_Review_" + slug;
                material.SetColor("_BaseColor", Color.white);
                material.SetTexture("_BaseMap", RequiredTexture(basePath));
                material.SetTexture("_MainTex", RequiredTexture(basePath));
                material.SetTexture("_BumpMap", RequiredTexture(
                    TextureRoot + "/T_Roamer_Medium_Head_Review_NormalGL.png"));
                material.SetTexture("_MetallicGlossMap", RequiredTexture(
                    TextureRoot +
                    "/T_Roamer_Medium_Head_Review_MetallicSmoothness.png"));
                material.SetTexture("_OcclusionMap", RequiredTexture(
                    TextureRoot + "/T_Roamer_Medium_Head_Review_AO.png"));
                material.SetTexture("_EmissionMap", RequiredTexture(emissionPath));
                material.SetColor("_EmissionColor", Color.white);
                material.SetFloat("_Metallic", 1f);
                material.SetFloat("_Smoothness", 1f);
                material.SetFloat("_OcclusionStrength", 1f);
                material.globalIlluminationFlags =
                    MaterialGlobalIlluminationFlags.RealtimeEmissive;
                foreach (string keyword in new[]
                         { "_NORMALMAP", "_METALLICSPECGLOSSMAP", "_OCCLUSIONMAP", "_EMISSION" })
                    material.EnableKeyword(keyword);
                EditorUtility.SetDirty(material);
                materials[index] = material;
            }
            AssetDatabase.SaveAssets();
            return materials;
        }

        static Material[] CreateOrUpdateDecalMaterials()
        {
            EnsureFolder("Assets/Materials/Character/Review");
            EnsureFolder(DecalMaterialRoot);
            Material canonical = AssetDatabase.LoadAssetAtPath<Material>(
                CanonicalMaterialPath);
            if (canonical == null)
                throw new InvalidOperationException("Missing " + CanonicalMaterialPath);
            var materials = new Material[DecalSlugs.Length];
            for (int index = 0; index < DecalSlugs.Length; index++)
            {
                string slug = DecalSlugs[index];
                string basePath = DecalTextureRoot +
                    "/T_Roamer_Medium_Head_Decal_" + slug + "_BaseColor.png";
                string msPath = DecalTextureRoot +
                    "/T_Roamer_Medium_Head_Decal_" +
                    slug + "_MetallicSmoothness.png";
                ConfigureTexture(basePath, true, false);
                ConfigureTexture(msPath, false, false);
                string path = DecalMaterialRoot +
                    "/M_Roamer_Medium_Head_Decal_" + slug + ".mat";
                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null)
                {
                    material = new Material(canonical);
                    AssetDatabase.CreateAsset(material, path);
                }
                else material.CopyPropertiesFromMaterial(canonical);
                material.name = "M_Roamer_Medium_Head_Decal_" + slug;
                material.SetColor("_BaseColor", Color.white);
                material.SetTexture("_BaseMap", RequiredTexture(basePath));
                material.SetTexture("_MainTex", RequiredTexture(basePath));
                material.SetTexture("_MetallicGlossMap", RequiredTexture(msPath));
                material.SetFloat("_Metallic", 1f);
                material.SetFloat("_Smoothness", 1f);
                material.SetFloat("_OcclusionStrength", 1f);
                material.SetColor("_EmissionColor", Color.white);
                material.globalIlluminationFlags =
                    MaterialGlobalIlluminationFlags.RealtimeEmissive;
                foreach (string keyword in new[]
                         { "_NORMALMAP", "_METALLICSPECGLOSSMAP", "_OCCLUSIONMAP", "_EMISSION" })
                    material.EnableKeyword(keyword);
                EditorUtility.SetDirty(material);
                materials[index] = material;
            }
            AssetDatabase.SaveAssets();
            return materials;
        }

        static Texture2D RequiredTexture(string path)
        {
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null) throw new InvalidOperationException("Missing " + path);
            return texture;
        }

        static void ConfigureTexture(string path, bool srgb, bool normal)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) throw new InvalidOperationException("Missing " + path);
            importer.maxTextureSize = 2048;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = true;
            importer.sRGBTexture = srgb;
            importer.textureType = normal
                ? TextureImporterType.NormalMap
                : TextureImporterType.Default;
            importer.SaveAndReimport();
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static GameObject CreateDirectional(string name, float intensity, Color color,
            Vector3 rotation)
        {
            GameObject go = new GameObject(name);
            Light light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = intensity;
            light.color = color;
            light.shadows = LightShadows.Soft;
            go.transform.rotation = Quaternion.Euler(rotation);
            return go;
        }

        static Transform ActivateMedium(Transform root)
        {
            Transform selected = null;
            foreach (Transform child in root)
                if (child.name.StartsWith("TIER_", StringComparison.Ordinal))
                {
                    bool active = child.name == "TIER_Medium";
                    child.gameObject.SetActive(active);
                    if (active) selected = child;
                }
            return selected ?? throw new InvalidOperationException("Missing TIER_Medium");
        }

        static void HideWeapons(Transform tier)
        {
            Transform socket = Find(tier, "WeaponSocket_R");
            if (socket == null) return;
            foreach (Transform child in socket)
                if (child.name.StartsWith("W3P_", StringComparison.Ordinal))
                    child.gameObject.SetActive(false);
        }

        static void SampleIdle(Transform tier)
        {
            Animator animator = tier.GetComponentInChildren<Animator>(true);
            if (animator == null || !animator.gameObject.activeInHierarchy) return;
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(
                    CharacterPaths.TpClipDir + "Stand--Idle.anim.fbx")
                .OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
            if (clip == null) return;
            clip.SampleAnimation(animator.gameObject, 0f);
            animator.Update(0f);
        }

        static Transform Find(Transform root, string name)
        {
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
                if (transform.name == name) return transform;
            return null;
        }

        static Bounds EnabledBounds(GameObject player)
        {
            Renderer[] renderers = player.GetComponentsInChildren<Renderer>(true)
                .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy)
                .ToArray();
            if (renderers.Length == 0)
                throw new InvalidOperationException("Review capture has no renderers");
            Bounds bounds = renderers[0].bounds;
            for (int index = 1; index < renderers.Length; index++)
                bounds.Encapsulate(renderers[index].bounds);
            return bounds;
        }

        static float FrameDistance(Bounds bounds)
        {
            float halfSpan = Mathf.Max(bounds.extents.y, bounds.extents.x);
            return halfSpan * 1.12f / Mathf.Tan(17f * Mathf.Deg2Rad);
        }

        static void PoseCamera(Camera camera, Bounds bounds, float azimuth,
            float distance, Vector3 target)
        {
            Vector3 radial = Quaternion.Euler(0f, azimuth, 0f) * Vector3.forward;
            camera.transform.position = target + radial * distance +
                                        Vector3.up * (.045f * bounds.size.y);
            camera.transform.LookAt(target);
        }

        static void PoseCameraElevated(Camera camera, Bounds bounds, float azimuth,
            float distance, Vector3 target)
        {
            Vector3 radial = Quaternion.Euler(0f, azimuth, 0f) * Vector3.forward;
            camera.transform.position = target + radial * (distance * .88f) +
                                        Vector3.up * (distance * .58f);
            camera.transform.LookAt(target);
        }

        static void Capture(Camera camera, string path)
        {
            RenderTexture target = new RenderTexture(
                Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            Texture2D texture = new Texture2D(
                Width, Height, TextureFormat.RGB24, false);
            RenderTexture old = RenderTexture.active;
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            camera.targetTexture = null;
            RenderTexture.active = old;
            UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(target);
        }
    }
}
