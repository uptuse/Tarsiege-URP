using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>Repeatable Unity proof renders for the production Hunter derivative.</summary>
    internal static class HunterHumanScreenshotTool
    {
        // Review-only derivative. Production remains wired to SK_Hunter_PBRGate
        // until the pelvis checkpoint is explicitly approved.
        const string ModelPath = "Assets/Meshes/Character/SK_Hunter_PelvisParity.fbx";
        const string MaterialPath = "Assets/Materials/Character/M_Hunter_Body.mat";
        const string GaleControlPath =
            "Assets/Textures/Character/T_Hunter_ArmorControl_Gale.png";
        const string ForgeControlPath =
            "Assets/Textures/Character/T_Hunter_ArmorControl_Forge.png";
        const string GaleNormalPath =
            "Assets/Textures/Character/T_Hunter_NormalGL_GaleTattoo.png";
        const string ForgeNormalPath =
            "Assets/Textures/Character/T_Hunter_NormalGL_ForgeTattoo.png";
        const string GaleBasePaintPath =
            "Assets/Resources/Textures/Character/TeamArmor/" +
            "T_Hunter_BaseColor_GalePaint_AuthoredV2.png";
        const string ForgeBasePaintPath =
            "Assets/Resources/Textures/Character/TeamArmor/" +
            "T_Hunter_BaseColor_ForgePaint_AuthoredV2.png";
        const string PanelRoot =
            "Assets/Resources/Textures/Character/TeamArmor/T_Hunter_Panels_";
        const string PosePath =
            "Assets/FaxLab3D/SciFiRobotCharactersPack/Animation/ANM_Hunter_Poses.fbx";
        const string Output =
            "Artifacts/concepts/light-hunter-rescue/pelvis-final-unity";
        const int Width = 900;
        const int Height = 900;

        [MenuItem("Let Gravity Wait/Armor/Capture Human Hunter Mesh")]
        internal static void Run()
        {
            RunInternal(false);
        }

        [MenuItem("Let Gravity Wait/Armor/Capture Human Hunter Clay")]
        internal static void RunClay()
        {
            RunInternal(true);
        }

        static void RunInternal(bool clay)
        {
            ConfigureTextureImport(GaleControlPath, false);
            ConfigureTextureImport(ForgeControlPath, false);
            ConfigureTextureImport(GaleNormalPath, true);
            ConfigureTextureImport(ForgeNormalPath, true);
            ConfigurePanelTextureImport(PanelRoot + "Gale_BaseColor.png", false, true);
            ConfigurePanelTextureImport(PanelRoot + "Forge_BaseColor.png", false, true);
            ConfigurePanelTextureImport(PanelRoot + "Gale_NormalGL.png", true, false);
            ConfigurePanelTextureImport(PanelRoot + "Forge_NormalGL.png", true, false);
            ConfigurePanelTextureImport(
                PanelRoot + "Gale_MetallicSmoothness.png", false, false);
            ConfigurePanelTextureImport(
                PanelRoot + "Forge_MetallicSmoothness.png", false, false);
            ConfigurePanelTextureImport(PanelRoot + "Gale_Occlusion.png", false, false);
            ConfigurePanelTextureImport(PanelRoot + "Forge_Occlusion.png", false, false);

            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            Material bodyMaterial = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            Texture2D galeControl = AssetDatabase.LoadAssetAtPath<Texture2D>(GaleControlPath);
            Texture2D forgeControl = AssetDatabase.LoadAssetAtPath<Texture2D>(ForgeControlPath);
            Texture2D galeNormal = AssetDatabase.LoadAssetAtPath<Texture2D>(GaleNormalPath);
            Texture2D forgeNormal = AssetDatabase.LoadAssetAtPath<Texture2D>(ForgeNormalPath);
            Texture2D galeBasePaint =
                AssetDatabase.LoadAssetAtPath<Texture2D>(GaleBasePaintPath);
            Texture2D forgeBasePaint =
                AssetDatabase.LoadAssetAtPath<Texture2D>(ForgeBasePaintPath);
            Texture2D galePanelBase = AssetDatabase.LoadAssetAtPath<Texture2D>(
                PanelRoot + "Gale_BaseColor.png");
            Texture2D forgePanelBase = AssetDatabase.LoadAssetAtPath<Texture2D>(
                PanelRoot + "Forge_BaseColor.png");
            Texture2D galePanelNormal = AssetDatabase.LoadAssetAtPath<Texture2D>(
                PanelRoot + "Gale_NormalGL.png");
            Texture2D forgePanelNormal = AssetDatabase.LoadAssetAtPath<Texture2D>(
                PanelRoot + "Forge_NormalGL.png");
            Texture2D galePanelMetal = AssetDatabase.LoadAssetAtPath<Texture2D>(
                PanelRoot + "Gale_MetallicSmoothness.png");
            Texture2D forgePanelMetal = AssetDatabase.LoadAssetAtPath<Texture2D>(
                PanelRoot + "Forge_MetallicSmoothness.png");
            Texture2D galePanelAo = AssetDatabase.LoadAssetAtPath<Texture2D>(
                PanelRoot + "Gale_Occlusion.png");
            Texture2D forgePanelAo = AssetDatabase.LoadAssetAtPath<Texture2D>(
                PanelRoot + "Forge_Occlusion.png");
            ArtDirectionProfile art = Resources.Load<ArtDirectionProfile>(
                "Data/Presentation/ArtDirection");
            if (model == null || bodyMaterial == null || art == null ||
                galeControl == null || forgeControl == null ||
                galeNormal == null || forgeNormal == null ||
                galeBasePaint == null || forgeBasePaint == null ||
                galePanelBase == null || forgePanelBase == null ||
                galePanelNormal == null || forgePanelNormal == null ||
                galePanelMetal == null || forgePanelMetal == null ||
                galePanelAo == null || forgePanelAo == null)
                throw new InvalidOperationException(
                    "Human Hunter capture inputs are missing.");

            Directory.CreateDirectory(Output);
            GameObject hunter = UnityEngine.Object.Instantiate(model);
            hunter.name = "HunterHumanMeshProof";
            hunter.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            Material beltMaterial = new Material(
                Shader.Find("Universal Render Pipeline/Lit"));
            beltMaterial.name = "Hunter_Belt_Proof";
            beltMaterial.SetColor("_BaseColor", new Color(.055f, .075f, .085f, 1f));
            beltMaterial.SetFloat("_Metallic", .42f);
            beltMaterial.SetFloat("_Smoothness", .48f);
            Material panelMaterial = new Material(
                Shader.Find("Universal Render Pipeline/Lit"));
            panelMaterial.name = "Hunter_Panel_Proof";
            panelMaterial.SetFloat("_Metallic", .08f);
            panelMaterial.SetFloat("_Smoothness", .38f);
            panelMaterial.EnableKeyword("_NORMALMAP");
            panelMaterial.EnableKeyword("_METALLICSPECGLOSSMAP");
            panelMaterial.EnableKeyword("_OCCLUSIONMAP");
            Material shoulderPanelMaterial = new Material(
                Shader.Find("Universal Render Pipeline/Lit"));
            shoulderPanelMaterial.name = "Hunter_ShoulderPanel_Proof";
            shoulderPanelMaterial.SetFloat("_Metallic", .08f);
            shoulderPanelMaterial.SetFloat("_Smoothness", .38f);
            shoulderPanelMaterial.EnableKeyword("_METALLICSPECGLOSSMAP");
            shoulderPanelMaterial.EnableKeyword("_OCCLUSIONMAP");
            Material seamMaterial = new Material(
                Shader.Find("Universal Render Pipeline/Lit"));
            seamMaterial.name = "Hunter_Seam_Proof";
            seamMaterial.SetColor("_BaseColor", new Color(.022f, .030f, .036f, 1f));
            seamMaterial.SetFloat("_Metallic", .18f);
            seamMaterial.SetFloat("_Smoothness", .27f);
            Material clayMaterial = new Material(
                Shader.Find("Universal Render Pipeline/Lit"));
            clayMaterial.name = "Hunter_Clay_Proof";
            clayMaterial.SetColor("_BaseColor", new Color(.43f, .47f, .51f, 1f));
            clayMaterial.SetFloat("_Metallic", 0f);
            clayMaterial.SetFloat("_Smoothness", .22f);
            foreach (LODGroup lod in hunter.GetComponentsInChildren<LODGroup>(true))
                lod.ForceLOD(0);
            foreach (Renderer renderer in hunter.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                for (int index = 0; index < materials.Length; index++)
                {
                    bool belt = materials[index] != null && materials[index].name.IndexOf(
                        "HunterBelt", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool panel = materials[index] != null && materials[index].name.IndexOf(
                        "HunterPanel", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool shoulderPanel = materials[index] != null &&
                        materials[index].name.IndexOf(
                            "HunterShoulderPanel",
                            StringComparison.OrdinalIgnoreCase) >= 0;
                    bool seam = materials[index] != null && materials[index].name.IndexOf(
                        "HunterSeam", StringComparison.OrdinalIgnoreCase) >= 0;
                    materials[index] = clay ? clayMaterial :
                        belt ? beltMaterial : seam ? seamMaterial :
                        shoulderPanel ? shoulderPanelMaterial :
                        panel ? panelMaterial : bodyMaterial;
                }
                renderer.sharedMaterials = materials;
            }

            GameObject cameraGo = new GameObject("HunterHumanProofCamera");
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 34f;
            camera.aspect = 1f;
            camera.nearClipPlane = .025f;
            camera.farClipPlane = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.025f, .034f, .050f);
            camera.allowHDR = true;
            camera.cullingMask = ~0;

            GameObject keyGo = CreateDirectional(
                "HunterHumanKey", 1.75f, Color.white, new Vector3(30f, -36f, 0f));
            GameObject fillGo = CreateDirectional(
                "HunterHumanFill", .62f, new Color(.50f, .68f, 1f),
                new Vector3(16f, 138f, 0f));
            GameObject rimGo = CreateDirectional(
                "HunterHumanRim", 1.05f, new Color(.50f, .86f, 1f),
                new Vector3(20f, 205f, 0f));

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "HunterHumanGround";
            ground.transform.localScale = Vector3.one * 4f;
            Material groundMaterial = new Material(
                Shader.Find("Universal Render Pipeline/Lit"));
            groundMaterial.SetColor("_BaseColor", new Color(.055f, .066f, .082f));
            groundMaterial.SetFloat("_Smoothness", .18f);
            ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;

            AmbientMode oldAmbientMode = RenderSettings.ambientMode;
            Color oldAmbientLight = RenderSettings.ambientLight;
            float oldAmbientIntensity = RenderSettings.ambientIntensity;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.19f, .22f, .27f);
            RenderSettings.ambientIntensity = .75f;

            try
            {
                SampleIdle(hunter);
                if (clay)
                {
                    string clayOutput = Path.Combine(Output, "clay");
                    Directory.CreateDirectory(clayOutput);
                    for (int lod = 0; lod < 3; lod++)
                    {
                        foreach (LODGroup group in
                            hunter.GetComponentsInChildren<LODGroup>(true))
                            group.ForceLOD(lod);
                        string lodOutput = Path.Combine(
                            clayOutput, "lod" + lod);
                        Directory.CreateDirectory(lodOutput);
                        CaptureTurnaround(camera, lodOutput);
                    }
                    // Keep the established path as the canonical LOD0 proof for
                    // silhouette tools and review links.
                    foreach (LODGroup group in
                        hunter.GetComponentsInChildren<LODGroup>(true))
                        group.ForceLOD(0);
                    CaptureTurnaround(camera, clayOutput);
                    CapturePelvisTurnaround(camera, clayOutput);
                    return;
                }
                foreach (Team team in new[] { Team.Alpha, Team.Beta })
                {
                    bool gale = team == Team.Alpha;
                    ApplyTeam(hunter, art, team,
                        gale ? galeControl : forgeControl,
                        gale ? galeNormal : forgeNormal,
                        gale ? galeBasePaint : forgeBasePaint,
                        gale ? galePanelBase : forgePanelBase,
                        gale ? galePanelNormal : forgePanelNormal,
                        gale ? galePanelMetal : forgePanelMetal,
                        gale ? galePanelAo : forgePanelAo);
                    // The previous faction's animation QA leaves the shared proof
                    // instance in its final ski pose.  Restore the same authored
                    // idle before every faction turnaround so material comparisons
                    // remain pose-identical.
                    SampleIdle(hunter);
                    string teamName = team == Team.Alpha ? "gale" : "forge";
                    string output = Path.Combine(Output, teamName);
                    Directory.CreateDirectory(output);

                    CaptureTurnaround(camera, output);
                    CapturePelvisTurnaround(camera, output);

                    // Deformation acceptance is part of the asset proof, not a
                    // separate assumption.  Sample the actual production humanoid
                    // clips at their highest-articulation phases and capture both
                    // depth-bearing views so hidden gaps, stretched seams, and belt
                    // collisions cannot pass behind a clean bind-pose turnaround.
                    string animationOutput = Path.Combine(output, "animation");
                    Directory.CreateDirectory(animationOutput);
                    CaptureAnimationPose(hunter, camera, animationOutput,
                        "run", "Locomotion--Run_N", .42f);
                    CaptureAnimationPose(hunter, camera, animationOutput,
                        "jump", "Jump--StandToJump", .58f);
                    CaptureAnimationPose(hunter, camera, animationOutput,
                        "ski", "Jump--InAir_Sprint", .50f);
                }
            }
            finally
            {
                RenderSettings.ambientMode = oldAmbientMode;
                RenderSettings.ambientLight = oldAmbientLight;
                RenderSettings.ambientIntensity = oldAmbientIntensity;
                UnityEngine.Object.DestroyImmediate(hunter);
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(keyGo);
                UnityEngine.Object.DestroyImmediate(fillGo);
                UnityEngine.Object.DestroyImmediate(rimGo);
                UnityEngine.Object.DestroyImmediate(beltMaterial);
                UnityEngine.Object.DestroyImmediate(panelMaterial);
                UnityEngine.Object.DestroyImmediate(shoulderPanelMaterial);
                UnityEngine.Object.DestroyImmediate(seamMaterial);
                UnityEngine.Object.DestroyImmediate(clayMaterial);
                UnityEngine.Object.DestroyImmediate(groundMaterial);
                UnityEngine.Object.DestroyImmediate(ground);
            }

            AssetDatabase.Refresh();
            Debug.Log("[HunterHuman] captured turnarounds and production animation " +
                      "deformation proofs to " + Output);
        }

        static void CaptureTurnaround(Camera camera, string output)
        {
            PoseCamera(camera, new Vector3(0f, 1.42f, 3.18f),
                new Vector3(0f, .92f, 0f));
            Capture(camera, Path.Combine(output, "front.png"));

            PoseCamera(camera, new Vector3(1.55f, 1.48f, 2.85f),
                new Vector3(0f, .94f, 0f));
            Capture(camera, Path.Combine(output, "threequarter.png"));

            PoseCamera(camera, new Vector3(3.18f, 1.45f, 0f),
                new Vector3(0f, .93f, 0f));
            Capture(camera, Path.Combine(output, "side.png"));

            PoseCamera(camera, new Vector3(-1.40f, 1.48f, -2.85f),
                new Vector3(0f, .94f, 0f));
            Capture(camera, Path.Combine(output, "back.png"));
        }

        static void CapturePelvisTurnaround(Camera camera, string output)
        {
            PoseCamera(camera, new Vector3(0f, 1.04f, 1.34f),
                new Vector3(0f, .94f, 0f));
            Capture(camera, Path.Combine(output, "pelvis_front.png"));

            PoseCamera(camera, new Vector3(.72f, 1.06f, 1.18f),
                new Vector3(0f, .94f, 0f));
            Capture(camera, Path.Combine(output, "pelvis_threequarter.png"));

            PoseCamera(camera, new Vector3(1.34f, 1.04f, 0f),
                new Vector3(0f, .94f, 0f));
            Capture(camera, Path.Combine(output, "pelvis_side.png"));

            PoseCamera(camera, new Vector3(-.72f, 1.06f, -1.18f),
                new Vector3(0f, .94f, 0f));
            Capture(camera, Path.Combine(output, "pelvis_back.png"));
        }

        static void CaptureAnimationPose(GameObject hunter, Camera camera,
            string output, string stem, string clipName, float normalizedTime)
        {
            Animator animator = hunter.GetComponentsInChildren<Animator>(true)
                .FirstOrDefault(candidate => candidate.avatar != null &&
                                             candidate.avatar.isHuman);
            if (animator == null)
                throw new InvalidOperationException("Hunter humanoid Animator missing");
            string path = CharacterPaths.TpClipDir + clipName + ".anim.fbx";
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(path)
                .OfType<AnimationClip>()
                .FirstOrDefault(candidate =>
                    !candidate.name.StartsWith("__preview__", StringComparison.Ordinal));
            if (clip == null)
                throw new InvalidOperationException("Missing Hunter QA clip: " + path);

            hunter.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            clip.SampleAnimation(animator.gameObject,
                Mathf.Clamp01(normalizedTime) * clip.length);
            animator.Update(0f);

            PoseCamera(camera, new Vector3(1.95f, 1.55f, 3.02f),
                new Vector3(0f, .96f, 0f));
            Capture(camera, Path.Combine(output, stem + "_threequarter.png"));
            PoseCamera(camera, new Vector3(3.25f, 1.50f, 0f),
                new Vector3(0f, .94f, 0f));
            Capture(camera, Path.Combine(output, stem + "_side.png"));
        }

        static void ApplyTeam(GameObject hunter, ArtDirectionProfile art, Team team,
            Texture2D control, Texture2D tattooNormal, Texture2D basePaint,
            Texture2D panelBase, Texture2D panelNormal, Texture2D panelMetal,
            Texture2D panelAo)
        {
            Color emissive = art.ArmorEmissive(team) * art.armorAccentEmissive;
            emissive.a = 1f;
            var block = new MaterialPropertyBlock();
            foreach (Renderer renderer in hunter.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                for (int index = 0; index < materials.Length; index++)
                {
                    block.Clear();
                    block.SetColor("_PaintColor", art.ArmorPrimary(team));
                    block.SetColor("_SecondaryPaintColor", art.ArmorSecondary(team));
                    block.SetColor("_MarkingColor", art.ArmorMarking(team));
                    bool panel = materials[index] != null &&
                        materials[index].name.IndexOf("Hunter_Panel_Proof",
                            StringComparison.OrdinalIgnoreCase) >= 0;
                    bool shoulderPanel = materials[index] != null &&
                        materials[index].name.IndexOf(
                            "Hunter_ShoulderPanel_Proof",
                            StringComparison.OrdinalIgnoreCase) >= 0;
                    bool seam = materials[index] != null &&
                        materials[index].name.IndexOf("Hunter_Seam_Proof",
                            StringComparison.OrdinalIgnoreCase) >= 0;
                    if (panel || shoulderPanel)
                    {
                        block.SetColor("_BaseColor", shoulderPanel
                            ? Color.Lerp(Color.white, art.ArmorPrimary(team), .55f)
                            : Color.white);
                        block.SetTexture("_BaseMap", panelBase);
                        if (!shoulderPanel)
                            block.SetTexture("_BumpMap", panelNormal);
                        block.SetTexture("_MetallicGlossMap", panelMetal);
                        block.SetTexture("_OcclusionMap", panelAo);
                    }
                    else if (seam)
                    {
                        block.SetColor("_BaseColor",
                            new Color(.022f, .030f, .036f, 1f));
                    }
                    block.SetColor("_EmissiveColor", emissive);
                    block.SetTexture("_ArmorControl", control);
                    block.SetTexture("_Normal", tattooNormal);
                    block.SetTexture("_BaseColorMap", basePaint);
                    block.SetFloat("_WearAmount", art.ArmorWear(team));
                    block.SetFloat("_DirtAmount", art.ArmorDirt(team));
                    block.SetFloat("_PaintRoughness", art.ArmorPaintRoughness(team));
                    renderer.SetPropertyBlock(block, index);
                }
            }
        }

        static void ConfigureTextureImport(string path, bool normalMap)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
                throw new InvalidOperationException("Missing texture importer: " + path);

            bool changed = importer.sRGBTexture ||
                           importer.textureType != (normalMap
                               ? TextureImporterType.NormalMap
                               : TextureImporterType.Default) ||
                           importer.maxTextureSize != (normalMap ? 4096 : 2048) ||
                           importer.textureCompression !=
                               TextureImporterCompression.CompressedHQ ||
                           importer.wrapMode != TextureWrapMode.Repeat;
            importer.sRGBTexture = false;
            importer.textureType = normalMap
                ? TextureImporterType.NormalMap
                : TextureImporterType.Default;
            importer.maxTextureSize = normalMap ? 4096 : 2048;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.wrapMode = TextureWrapMode.Repeat;
            if (changed) importer.SaveAndReimport();
        }

        static void ConfigurePanelTextureImport(
            string path, bool normalMap, bool srgb)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
                throw new InvalidOperationException("Missing panel texture importer: " + path);
            TextureImporterType wanted = normalMap
                ? TextureImporterType.NormalMap : TextureImporterType.Default;
            bool changed = importer.sRGBTexture != srgb || importer.textureType != wanted ||
                           importer.maxTextureSize != 2048 || !importer.mipmapEnabled ||
                           importer.wrapMode != TextureWrapMode.Clamp;
            importer.sRGBTexture = srgb;
            importer.textureType = wanted;
            importer.maxTextureSize = 2048;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            if (changed) importer.SaveAndReimport();
        }

        static void SampleIdle(GameObject hunter)
        {
            Animator animator = hunter.GetComponentInChildren<Animator>(true);
            if (animator == null) return;
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(PosePath)
                .OfType<AnimationClip>()
                .FirstOrDefault(candidate => candidate.name == "root|IdlePose");
            if (clip != null) clip.SampleAnimation(animator.gameObject, 0f);
        }

        static GameObject CreateDirectional(
            string name, float intensity, Color color, Vector3 rotation)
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

        static void PoseCamera(Camera camera, Vector3 position, Vector3 target)
        {
            camera.transform.position = position;
            camera.transform.LookAt(target);
        }

        static void Capture(Camera camera, string path)
        {
            RenderTexture rt = new RenderTexture(
                Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            Texture2D texture = new Texture2D(
                Width, Height, TextureFormat.RGB24, false);
            RenderTexture old = RenderTexture.active;
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            camera.targetTexture = null;
            RenderTexture.active = old;
            UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(rt);
        }
    }
}
