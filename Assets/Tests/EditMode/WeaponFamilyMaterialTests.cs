using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.Tests
{
    public class WeaponFamilyMaterialTests
    {
        const string ArmsPath =
            "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab";
        const string BodyPath =
            "Assets/Resources/Prefabs/Character/TerraformerBody_3P.prefab";
        const string MaterialRoot =
            "Assets/Content/Weapons/FamilyMaterials/Materials/";
        const string TextureRoot =
            "Assets/Content/Weapons/FamilyMaterials/Textures/";
        const string FamilyShader = "Tarsiege/WeaponFamily";

        static readonly string[] WeaponIds =
        {
            "gun_spinfusor", "gun_grenade", "gun_blaster", "gun_plasma",
            "gun_chaingun", "gun_targeting", "gun_mortar", "gun_laser",
            "gun_repair",
        };

        static readonly string[] MaterialNames =
        {
            "M_WF_TeamPaint", "M_WF_Ceramic", "M_WF_PanelNavy",
            "M_WF_FieldOlive", "M_WF_Graphite", "M_WF_Metal",
            "M_WF_HeatMetal", "M_WF_Copper", "M_WF_DiscOrange", "M_WF_AccentOchre",
            "M_WF_GlowCyan", "M_WF_GlowTarget", "M_WF_GlowRepair",
        };

        static readonly string[] TextureFamilies =
        {
            "Ceramic", "Graphite", "Metal", "HeatMetal", "Disc", "Glow",
        };

        [Test]
        public void SharedLibrary_HasCompletePbrAssetsAndCorrectImportSettings()
        {
            Shader shader = Shader.Find(FamilyShader);
            Assert.IsNotNull(shader, FamilyShader);

            foreach (string name in MaterialNames)
            {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(
                    MaterialRoot + name + ".mat");
                Assert.IsNotNull(material, name);
                Assert.AreEqual(FamilyShader, material.shader.name, name);
                Assert.IsNotNull(material.GetTexture("_BaseMap"), name + " albedo");
                Assert.IsNotNull(material.GetTexture("_NormalMap"), name + " normal");
                Assert.IsNotNull(material.GetTexture("_MaskMap"), name + " packed PBR mask");
                Assert.IsTrue(material.HasProperty("_BandColor"), name + " band color");
                Assert.IsTrue(material.HasProperty("_BandScale"), name + " band scale");
                Assert.IsTrue(material.HasProperty("_BandWidth"), name + " band width");
                Assert.IsTrue(material.HasProperty("_BandStrength"), name + " band strength");

                bool glow = name.StartsWith("M_WF_Glow");
                if (glow)
                {
                    Assert.AreEqual(0f, material.GetFloat("_BandStrength"), .0001f,
                        name + " emissive identity must not be striped");
                }
                else
                {
                    Assert.Greater(material.GetFloat("_BandStrength"), .5f,
                        name + " must visibly break up single-slot meshes");
                    Assert.Greater(Vector4.Distance(material.GetColor("_BaseColor"),
                        material.GetColor("_BandColor")), .18f,
                        name + " band must read as a second surface color");
                }
            }

            foreach (string family in TextureFamilies)
            {
                AssertTexture(family, "BaseColor", TextureImporterType.Default, true);
                AssertTexture(family, "Normal", TextureImporterType.NormalMap, false);
                AssertTexture(family, "Mask", TextureImporterType.Default, false);
            }
            AssertTexture("Glow", "Emission", TextureImporterType.Default, true);
        }

        [Test]
        public void AllNineWeapons_UseOnlyTheCohesiveFamilyShader()
        {
            ValidatePrefab(ArmsPath, "VM_");
            ValidatePrefab(BodyPath, "W3P_");
        }

        [Test]
        public void Spinfusor_HasTeamPaintAndASeparateReadableDiscSurface()
        {
            ValidateSpinfusor(ArmsPath, "VM_gun_spinfusor");
            ValidateSpinfusor(BodyPath, "W3P_gun_spinfusor");

            Material paint = LoadMaterial("M_WF_TeamPaint");
            Material disc = LoadMaterial("M_WF_DiscOrange");
            Color paintColor = paint.GetColor("_BaseColor");
            Color discColor = disc.GetColor("_BaseColor");
            Assert.Greater(Mathf.Abs(RgbToHue(paintColor) - RgbToHue(discColor)), .12f,
                "Disc must remain hue-separated from the team-painted chassis");
            Assert.Greater(discColor.r, discColor.b * 5f,
                "Disc must retain its high-read burnt-orange identity");
        }

        [Test]
        public void UtilityWeapons_HaveDistinctFunctionEmissions()
        {
            ValidateRequiredMaterial(ArmsPath, "VM_gun_targeting", "M_WF_GlowTarget");
            ValidateRequiredMaterial(ArmsPath, "VM_gun_repair", "M_WF_GlowRepair");
            ValidateRequiredMaterial(BodyPath, "W3P_gun_targeting", "M_WF_GlowTarget");
            ValidateRequiredMaterial(BodyPath, "W3P_gun_repair", "M_WF_GlowRepair");

            // Reviewer ruling: targeting is GREEN, repair is RED — the reverse of the
            // original contract. "Target laser ... have the circle on the side of the gun
            // radiate green. Have fire a green line" / "Repair gun ... The circle should
            // be red. Have fire a red line." These two share a source model AND (since
            // the anchor pass) a first-person placement, so this emissive is the only
            // thing distinguishing them in the hand. It must also agree with each
            // weapon's beamColor in AssetForge, which is asserted separately below.
            Color target = LoadMaterial("M_WF_GlowTarget").GetColor("_EmissionColor");
            Color repair = LoadMaterial("M_WF_GlowRepair").GetColor("_EmissionColor");
            Assert.Greater(target.g, target.r * 5f, "Targeting laser should read green");
            Assert.Greater(target.g, target.b * 5f, "Targeting laser should not read cyan");
            Assert.Greater(repair.r, repair.g * 5f, "Repair gun should read red");

            // The ring and the beam must not disagree — swapping one without the other
            // is exactly the state this change corrected.
            Color targetBeam = LoadWeaponBeamColor("TargetingLaser");
            Color repairBeam = LoadWeaponBeamColor("RepairTool");
            Assert.Greater(targetBeam.g, targetBeam.r * 2f,
                "Targeting beam must match its green ring");
            Assert.Greater(repairBeam.r, repairBeam.g * 2f,
                "Repair beam must match its red ring");
        }

        [Test]
        public void SpinfusorTeamPaint_UsesPerSlotOverridesAndLeavesDiscUntinted()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmsPath);
            GameObject instance = Object.Instantiate(prefab);
            try
            {
                Transform spinfusor = instance.GetComponentsInChildren<Transform>(true)
                    .First(t => t.name == "VM_gun_spinfusor");
                Renderer teamRenderer = null;
                int teamSlot = -1;
                Renderer discRenderer = null;
                int discSlot = -1;
                foreach (Renderer renderer in spinfusor.GetComponentsInChildren<Renderer>(true))
                for (int slot = 0; slot < renderer.sharedMaterials.Length; slot++)
                {
                    string name = renderer.sharedMaterials[slot].name;
                    if (name == "M_WF_TeamPaint")
                    {
                        teamRenderer = renderer;
                        teamSlot = slot;
                    }
                    if (name == "M_WF_DiscOrange")
                    {
                        discRenderer = renderer;
                        discSlot = slot;
                    }
                }
                Assert.IsNotNull(teamRenderer);
                Assert.IsNotNull(discRenderer);

                int colorId = Shader.PropertyToID("_BaseColor");
                Color beta = TeamUtil.BodyPaintColor(Team.Beta);
                var input = new MaterialPropertyBlock();
                input.SetColor(colorId, beta);
                MethodInfo apply = typeof(ViewmodelController).GetMethod(
                    "ApplyTeamWeaponPaint", BindingFlags.NonPublic | BindingFlags.Static);
                Assert.IsNotNull(apply);
                apply.Invoke(null, new object[] { spinfusor, input });

                var actual = new MaterialPropertyBlock();
                teamRenderer.GetPropertyBlock(actual, teamSlot);
                Assert.Less(Vector4.Distance(actual.GetColor(colorId), beta), .0001f);
                discRenderer.GetPropertyBlock(actual, discSlot);
                Assert.IsTrue(actual.isEmpty, "Orange disc must not inherit team paint");
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        static void ValidatePrefab(string path, string prefix)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.IsNotNull(prefab, path);
            foreach (string id in WeaponIds)
            {
                Transform[] nodes = prefab.GetComponentsInChildren<Transform>(true)
                    .Where(t => t.name == prefix + id).ToArray();
                Assert.AreEqual(3, nodes.Length, path + " / " + id + " tier count");
                foreach (Transform node in nodes)
                foreach (Renderer renderer in node.GetComponentsInChildren<Renderer>(true))
                foreach (Material material in renderer.sharedMaterials)
                {
                    Assert.IsNotNull(material, node.name + " / " + renderer.name);
                    Assert.AreEqual(FamilyShader, material.shader.name,
                        node.name + " / " + renderer.name + " / " + material.name);
                }
            }
        }

        static void ValidateSpinfusor(string path, string nodeName)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Transform[] nodes = prefab.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name == nodeName).ToArray();
            Assert.AreEqual(3, nodes.Length, path);
            foreach (Transform node in nodes)
            {
                HashSet<string> materials = node.GetComponentsInChildren<Renderer>(true)
                    .SelectMany(r => r.sharedMaterials).Where(m => m != null)
                    .Select(m => m.name).ToHashSet();
                CollectionAssert.Contains(materials, "M_WF_TeamPaint", node.name);
                CollectionAssert.Contains(materials, "M_WF_DiscOrange", node.name);
            }
        }

        static void ValidateRequiredMaterial(string path, string nodeName,
                                             string materialName)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Transform[] nodes = prefab.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name == nodeName).ToArray();
            Assert.AreEqual(3, nodes.Length, path + " / " + nodeName);
            foreach (Transform node in nodes)
                Assert.IsTrue(node.GetComponentsInChildren<Renderer>(true)
                    .SelectMany(r => r.sharedMaterials).Any(m => m != null &&
                        m.name == materialName), node.name + " / " + materialName);
        }

        static Material LoadMaterial(string name)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(
                MaterialRoot + name + ".mat");
            Assert.IsNotNull(material, name);
            return material;
        }

        /// <summary>
        /// The forged beam colour for a weapon, so the emissive ring and the beam can be
        /// asserted against each other rather than drifting apart independently.
        /// </summary>
        static Color LoadWeaponBeamColor(string weaponId)
        {
            var def = Resources.Load<BeamWeaponDef>(
                TarsiegePaths.WeaponDir + weaponId);
            Assert.IsNotNull(def, weaponId + " beam definition");
            return def.beamColor;
        }

        static void AssertTexture(string family, string suffix,
                                  TextureImporterType type, bool srgb)
        {
            string path = TextureRoot + "WF_" + family + "_" + suffix + ".png";
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.IsNotNull(texture, path);
            Assert.AreEqual(512, texture.width, path);
            Assert.AreEqual(512, texture.height, path);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsNotNull(importer, path);
            Assert.AreEqual(type, importer.textureType, path);
            Assert.AreEqual(srgb, importer.sRGBTexture, path);
            Assert.IsTrue(importer.mipmapEnabled, path);
            Assert.AreEqual(TextureWrapMode.Repeat, importer.wrapMode, path);
        }

        static float RgbToHue(Color color)
        {
            Color.RGBToHSV(color, out float hue, out _, out _);
            return hue;
        }
    }
}
