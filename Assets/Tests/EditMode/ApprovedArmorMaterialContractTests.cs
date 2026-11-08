using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class ApprovedArmorMaterialContractTests
    {
        const string ApprovedRoot = "Assets/Materials/Character/Approved";

        [Test]
        public void BreakerEmissive_RemainsEnabledForRuntimePropertyBlocks()
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(
                ApprovedRoot + "/Heavy/M_Breaker_Heavy_Armor.mat");

            Assert.That(material, Is.Not.Null);
            Assert.That(material.globalIlluminationFlags,
                Is.EqualTo(MaterialGlobalIlluminationFlags.RealtimeEmissive));
            Assert.That(material.IsKeywordEnabled("_EMISSION"), Is.True);
            Assert.That(material.GetTexture("_EmissionMap"), Is.Not.Null);
        }

[Test]
        public void RoamerBodyUsesRoleScalarsAndHeadUsesFullPbr()
        {
            Material[] materials = AssetDatabase.FindAssets(
                    "t:Material", new[] { ApprovedRoot + "/Medium" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<Material>)
                .Where(material => material != null)
                .ToArray();

            Assert.That(materials, Has.Length.EqualTo(7));
            foreach (Material material in materials)
            {
                bool head = material.name == "M_Roamer_Medium_Head";
                Assert.That(material.GetTexture("_MetallicGlossMap"),
                    head ? Is.Not.Null : Is.Null, material.name);
                Assert.That(material.IsKeywordEnabled("_METALLICSPECGLOSSMAP"),
                    Is.EqualTo(head), material.name);
            }
        }

        [Test]
        public void RoamerMedium_SelectedVanguardAndWardenShipThroughRuntimeShader()
        {
            const string shaderName = "Tarsiege/Character/MediumLivery";
            Material[] materials = AssetDatabase.FindAssets(
                    "t:Material", new[] { ApprovedRoot + "/Medium" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<Material>)
                .Where(material => material != null &&
                    material.name != "M_Roamer_Medium_Head" &&
                    material.name != "M_Roamer_Medium_Line")
                .ToArray();
            Assert.That(materials, Has.Length.EqualTo(5));
            foreach (Material material in materials)
                Assert.That(material.shader.name, Is.EqualTo(shaderName),
                    material.name);

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Resources/Prefabs/Player/Player.prefab");
            GameObject instance = Object.Instantiate(prefab);
            try
            {
                PlayerAvatar avatar = instance.GetComponent<PlayerAvatar>();
                ArmorVisualController controller =
                    instance.GetComponent<ArmorVisualController>();
                Renderer chest = instance.GetComponentsInChildren<Renderer>(true)
                    .First(renderer => renderer.name.Contains("ChestPlate") &&
                        renderer.sharedMaterials.Any(material => material != null &&
                            material.shader.name == shaderName));
                int slot = System.Array.FindIndex(chest.sharedMaterials,
                    material => material != null && material.shader.name == shaderName);
                var block = new MaterialPropertyBlock();
                int patternId = Shader.PropertyToID("_Pattern");
                int markingId = Shader.PropertyToID("_Marking");
                int primaryId = Shader.PropertyToID("_Primary");

                avatar.team = Team.Alpha;
                controller.ApplyTeamPaint();
                chest.GetPropertyBlock(block, slot);
                Assert.That(block.GetFloat(patternId), Is.EqualTo(18f));
                Assert.That(block.GetFloat(markingId), Is.EqualTo(5f));
                Assert.That(block.GetColor(primaryId).r, Is.EqualTo(.67f).Within(.001f));

                block.Clear();
                avatar.team = Team.Beta;
                controller.ApplyTeamPaint();
                chest.GetPropertyBlock(block, slot);
                Assert.That(block.GetFloat(patternId), Is.EqualTo(19f));
                Assert.That(block.GetFloat(markingId), Is.EqualTo(4f));
                Assert.That(block.GetColor(primaryId).r,
                    Is.EqualTo(.083f).Within(.001f));
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

[Test]
        public void TierMaterials_KeepUpgradeProofGlossMapScale()
        {
            Material[] materials = AssetDatabase.FindAssets(
                    "t:Material", new[] { ApprovedRoot })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<Material>)
                .Where(material => material != null &&
                                   material.name != "M_Kite_Light_ReviewFloor")
                .ToArray();

            Assert.That(materials, Has.Length.EqualTo(55));
            foreach (Material material in materials)
                Assert.That(material.GetFloat("_GlossMapScale"), Is.EqualTo(1f),
                    material.name);
        }
    

[Test]
        public void RoamerLine_ReceivesRestrainedFactionEmissionThroughItsPropertyBlock()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Resources/Prefabs/Player/Player.prefab");
            GameObject instance = Object.Instantiate(prefab);
            try
            {
                PlayerAvatar avatar = instance.GetComponent<PlayerAvatar>();
                ArmorVisualController controller =
                    instance.GetComponent<ArmorVisualController>();
                avatar.team = Team.Alpha;
                controller.ApplyTeamPaint();

                int emissionId = Shader.PropertyToID("_EmissionColor");
                int checkedSlots = 0;
                var block = new MaterialPropertyBlock();
                foreach (Renderer renderer in
                         instance.GetComponentsInChildren<Renderer>(true))
                {
                    for (int index = 0; index < renderer.sharedMaterials.Length; index++)
                    {
                        Material material = renderer.sharedMaterials[index];
                        if (material == null ||
                            material.name != "M_Roamer_Medium_Line") continue;
                        block.Clear();
                        renderer.GetPropertyBlock(block, index);
                        Assert.That(block.GetColor(emissionId).maxColorComponent,
                            Is.InRange(.40f, .55f), renderer.name);
                        checkedSlots++;
                    }
                }
                Assert.That(checkedSlots, Is.GreaterThan(0));
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }


[Test]
        public void CanonicalArmorMaterials_ShareTheApprovedMicroNormal()
        {
            Texture2D micro = AssetDatabase.LoadAssetAtPath<Texture2D>(
                "Assets/Textures/Character/T_ArmorPaint_MicroNormal.png");
            Material[] materials = AssetDatabase.FindAssets(
                    "t:Material", new[] { ApprovedRoot })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<Material>)
                .Where(material => material != null &&
                    !material.name.EndsWith("_Gale") &&
                    !material.name.EndsWith("_Forge") &&
                    material.name != "M_Kite_Light_ReviewFloor" &&
                    !material.name.Contains("Helmet_Visor"))
                .ToArray();

            Assert.That(materials, Has.Length.EqualTo(20));
            foreach (Material material in materials)
            {
                Assert.That(material.GetTexture("_DetailNormalMap"), Is.SameAs(micro),
                    material.name);
                Assert.That(material.IsKeywordEnabled("_DETAIL_MULX2"), Is.True,
                    material.name);
            }
        }


[Test]
        public void KiteOpaqueHelmetMaterials_UseThePackedMaskAtFullSmoothnessScale()
        {
            const string texturePath =
                "Assets/Resources/Textures/Character/KiteLightApproved/" +
                "T_Kite_Light_Helmet_MetallicSmoothness.png";
            Texture2D packed = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            Assert.That(packed, Is.Not.Null);
            TextureImporter importer = AssetImporter.GetAtPath(texturePath) as TextureImporter;
            Assert.That(importer, Is.Not.Null);
            Assert.That(importer.sRGBTexture, Is.False);
            Assert.That(importer.maxTextureSize, Is.EqualTo(2048));
            Assert.That(importer.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));

            foreach (string role in new[]
                     { "Crown", "Face", "Lower", "Snout", "Temple" })
            {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(
                    ApprovedRoot + "/Light/M_Kite_Light_Helmet_" + role + ".mat");
                Assert.That(material.GetTexture("_MetallicGlossMap"), Is.SameAs(packed),
                    material.name);
                Assert.That(material.GetFloat("_Smoothness"), Is.EqualTo(1f),
                    material.name);
                Assert.That(material.IsKeywordEnabled("_METALLICSPECGLOSSMAP"),
                    Is.True, material.name);
            }
        }

        [Test]
        public void ArcticVsEmberPalette_KeepsNeutralValueSplitAndStrongAccents()
        {
            ArtDirectionProfile profile = AssetDatabase.LoadAssetAtPath<ArtDirectionProfile>(
                "Assets/Resources/Data/Presentation/ArtDirection.asset");
            Assert.That(profile, Is.Not.Null);
            Assert.That(profile.alphaArmorBase.grayscale,
                Is.GreaterThan(profile.betaArmorBase.grayscale + .45f));
            Assert.That(profile.alphaArmorTeamPanel.g,
                Is.GreaterThan(profile.alphaArmorTeamPanel.r * 2.5f));
            Assert.That(profile.betaArmorTeamPanel.r,
                Is.GreaterThan(profile.betaArmorTeamPanel.g * 1.75f));
            Assert.That(profile.alphaArmorAccent.maxColorComponent,
                Is.GreaterThan(.9f));
            Assert.That(profile.betaArmorAccent.maxColorComponent,
                Is.EqualTo(1f).Within(.001f));
        }

        [Test]
        public void KiteLight_NeckIsCompressedWithoutSquashingTheHelmet()
        {
            const string path =
                "Assets/Resources/Prefabs/Character/Approved/Light/" +
                "PF_Kite_Light_Runtime_v1.prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Transform neck = root.GetComponentsInChildren<Transform>(true)
                    .Single(transform => transform.name == "neck.x");
                Transform head = root.GetComponentsInChildren<Transform>(true)
                    .Single(transform => transform.name == "head.x");
                Assert.That(neck.localScale.y, Is.EqualTo(.35f).Within(.001f));
                Assert.That(neck.localScale.y * head.localScale.y,
                    Is.EqualTo(1f).Within(.002f));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        [Test]
        public void KiteLightOriginalHelmet_IsActiveWithFactionSegmentPalette()
        {
            foreach (var entry in new[]
                     {
                         new
                         {
                             Prefab = "PF_Kite_Light_Gale_v1.prefab",
                             Faction = "Gale"
                         },
                         new
                         {
                             Prefab = "PF_Kite_Light_Forge_v1.prefab",
                             Faction = "Forge"
                         }
                     })
            {
                string path =
                    "Assets/Resources/Prefabs/Character/Approved/Light/" +
                    entry.Prefab;
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    Assert.That(root
                        .GetComponentsInChildren<Transform>(true)
                        .Any(transform =>
                            transform.name == "KiteLightPredatorHead"),
                        Is.False, "Experimental head must not ship in prefab");

                    Transform[] original = root
                        .GetComponentsInChildren<Transform>(true)
                        .Where(transform => transform.name.StartsWith(
                            "LFM_V3_Meshy_"))
                        .ToArray();
                    Assert.That(original, Has.Length.EqualTo(10));
                    Assert.That(original.All(transform =>
                        transform.gameObject.activeSelf), Is.True);
                    foreach (Material material in original
                                 .SelectMany(transform => transform
                                     .GetComponents<Renderer>())
                                 .SelectMany(renderer =>
                                     renderer.sharedMaterials))
                    {
                        Assert.That(material, Is.Not.Null);
                        Assert.That(material.name,
                            Does.StartWith("M_Kite_Light_Helmet_"));
                        Assert.That(material.name,
                            Does.EndWith("_" + entry.Faction));
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
        }

[Test]
        public void RoamerMediumHelmet_KeepsWeldedShellRigAndHeadPbrContract()
        {
            const string path =
                "Assets/Resources/Prefabs/Character/Approved/Medium/" +
                "PF_Roamer_Medium_Runtime_v1.prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                SkinnedMeshRenderer helmet = root
                    .GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Single(renderer => renderer.name == "MEDIUM_BaseBody");
                Mesh mesh = helmet.sharedMesh;
                Assert.That(mesh, Is.Not.Null);
                Assert.That(mesh.subMeshCount, Is.EqualTo(2));
                Assert.That(mesh.GetIndexCount(0), Is.EqualTo(3960));
                Assert.That(mesh.GetIndexCount(1), Is.EqualTo(40614));
                Assert.That(helmet.bones, Has.Length.EqualTo(71));
                Assert.That(helmet.sharedMaterials[0].name,
                    Is.EqualTo("M_Roamer_Medium_Head"));
                Assert.That(helmet.sharedMaterials[1].name,
                    Is.EqualTo("M_Roamer_Medium_Secondary"));

                foreach (string name in new[]
                         {
                             "MEDIUM_MediumFang_CentralKeel",
                             "MEDIUM_MediumFang_Intake_L",
                             "MEDIUM_MediumFang_Intake_R"
                         })
                {
                    SkinnedMeshRenderer mouth = root
                        .GetComponentsInChildren<SkinnedMeshRenderer>(true)
                        .Single(renderer => renderer.name == name);
                    Assert.That(mouth.sharedMesh.subMeshCount, Is.EqualTo(1), name);
                    Assert.That(mouth.sharedMaterials, Has.Length.EqualTo(1), name);
                    Assert.That(mouth.sharedMaterial.name,
                        Is.EqualTo("M_Roamer_Medium_Head"), name);
                    Assert.That(mouth.bones, Has.Length.EqualTo(71), name);
                }

                string[] forbidden = {
                    "MEDIUM_HelmetTempleFill_L",
                    "MEDIUM_HelmetTempleFill_R"
                };
                Assert.That(root.GetComponentsInChildren<Transform>(true)
                    .Any(transform => forbidden.Contains(transform.name)), Is.False);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

[Test]
        public void RoamerMediumHead_UsesHeavyParityTextureContract()
        {
            const string textureRoot =
                "Assets/Resources/Textures/Character/RoamerMediumApproved/";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(
                ApprovedRoot + "/Medium/M_Roamer_Medium_Head.mat");
            Assert.That(material, Is.Not.Null);
            Assert.That(material.GetTexture("_BaseMap").name,
                Is.EqualTo("T_Roamer_Medium_Head_Gale_BaseColor"));
            Assert.That(material.GetTexture("_BumpMap").name,
                Is.EqualTo("T_Roamer_Medium_Head_NormalGL"));
            Assert.That(material.GetTexture("_MetallicGlossMap").name,
                Is.EqualTo("T_Roamer_Medium_Head_Gale_MetallicSmoothness"));
            Assert.That(material.GetTexture("_OcclusionMap").name,
                Is.EqualTo("T_Roamer_Medium_Head_AO"));
            Assert.That(material.GetTexture("_EmissionMap").name,
                Is.EqualTo("T_Roamer_Medium_Head_Gale_Emissive"));
            Assert.That(material.GetFloat("_Metallic"), Is.EqualTo(1f));
            Assert.That(material.GetFloat("_Smoothness"), Is.EqualTo(1f));
            Assert.That(material.globalIlluminationFlags,
                Is.EqualTo(MaterialGlobalIlluminationFlags.RealtimeEmissive));
            foreach (string keyword in new[]
                     { "_EMISSION", "_NORMALMAP", "_METALLICSPECGLOSSMAP", "_OCCLUSIONMAP" })
                Assert.That(material.IsKeywordEnabled(keyword), Is.True, keyword);

            string[] textureNames =
            {
                "T_Roamer_Medium_Head_Gale_BaseColor.png",
                "T_Roamer_Medium_Head_Forge_BaseColor.png",
                "T_Roamer_Medium_Head_Gale_MetallicSmoothness.png",
                "T_Roamer_Medium_Head_Forge_MetallicSmoothness.png",
                "T_Roamer_Medium_Head_Gale_Emissive.png",
                "T_Roamer_Medium_Head_Forge_Emissive.png",
                "T_Roamer_Medium_Head_NormalGL.png",
                "T_Roamer_Medium_Head_AO.png"
            };
            foreach (string textureName in textureNames)
            {
                TextureImporter importer = AssetImporter.GetAtPath(
                    textureRoot + textureName) as TextureImporter;
                Assert.That(importer, Is.Not.Null, textureName);
                Assert.That(importer.maxTextureSize, Is.EqualTo(2048), textureName);
                Assert.That(importer.wrapMode, Is.EqualTo(TextureWrapMode.Clamp),
                    textureName);
                bool colorTexture = textureName.Contains("BaseColor") ||
                                    textureName.Contains("Emissive");
                Assert.That(importer.sRGBTexture, Is.EqualTo(colorTexture), textureName);
            }
        }


}
}
