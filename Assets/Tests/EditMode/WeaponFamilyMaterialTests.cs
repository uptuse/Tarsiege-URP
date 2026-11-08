using System.Collections.Generic;
using System.Linq;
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
        const string FamilyShader = "Tarsiege/WeaponFamily";

        static readonly string[] WeaponIds =
        {
            "gun_spinfusor", "gun_grenade", "gun_blaster", "gun_plasma",
            "gun_chaingun", "gun_targeting", "gun_mortar", "gun_laser",
            "gun_repair",
        };

        static readonly string[] MaterialNames =
        {
            "M_WF_FieldPaint", "M_WF_Ceramic", "M_WF_PanelNavy",
            "M_WF_FieldOlive", "M_WF_Graphite", "M_WF_Metal",
            "M_WF_HeatMetal", "M_WF_Copper", "M_WF_DiscOrange", "M_WF_AccentOchre",
            "M_WF_GlowCyan", "M_WF_GlowTarget", "M_WF_GlowRepair",
        };

        [Test]
        public void SharedLibrary_UsesAuthoredPbrMapsWithoutProceduralPaintBands()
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

                Assert.AreEqual(0f, material.GetFloat("_BandStrength"), .0001f,
                    name + " paint layout must come from named model parts");

                string basePath = AssetDatabase.GetAssetPath(material.GetTexture("_BaseMap"));
                Assert.IsTrue(basePath.Contains("/CC0/ambientCG/Generated/") ||
                              name.StartsWith("M_WF_Glow"),
                    name + " must use an authored surface source, not generated noise");
            }
        }

        [Test]
        public void AllNineWeapons_UseApprovedPbrSurfaceShaders()
        {
            ValidatePrefab(ArmsPath, "VM_");
            ValidatePrefab(BodyPath, "W3P_");
        }

        [Test]
        public void Spinfusor_HasFieldPaintAndASeparateReadableDiscSurface()
        {
            ValidateSpinfusor(ArmsPath, "VM_gun_spinfusor");
            ValidateSpinfusor(BodyPath, "W3P_gun_spinfusor");

            Material paint = LoadMaterial("M_WF_FieldPaint");
            Material disc = LoadMaterial("M_WF_DiscOrange");
            Color paintColor = paint.GetColor("_BaseColor");
            Color discColor = disc.GetColor("_BaseColor");
            Assert.Greater(Mathf.Abs(RgbToHue(paintColor) - RgbToHue(discColor)), .12f,
                "Disc must remain hue-separated from the field-painted chassis");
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
        public void WeaponFamily_HasNoRuntimeFactionColourProperties()
        {
            foreach (string name in MaterialNames)
            {
                Material material = LoadMaterial(name);
                Assert.IsFalse(material.HasProperty("_TeamPrimary"), name);
                Assert.IsFalse(material.HasProperty("_TeamSecondary"), name);
                Assert.IsFalse(material.HasProperty("_TeamAccent"), name);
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
                    string shader = material.shader.name;
                    Assert.IsTrue(shader == FamilyShader ||
                                  shader == "Universal Render Pipeline/Lit",
                        node.name + " / " + renderer.name + " / " + material.name +
                        " uses " + shader);
                    if (shader == FamilyShader)
                    {
                        Assert.IsNotNull(material.GetTexture("_BaseMap"), material.name);
                        Assert.IsNotNull(material.GetTexture("_NormalMap"), material.name);
                        Assert.IsNotNull(material.GetTexture("_MaskMap"), material.name);
                    }
                    else
                    {
                        Assert.IsNotNull(material.GetTexture("_BaseMap"), material.name);
                    }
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
                CollectionAssert.Contains(materials, "M_WF_FieldPaint", node.name);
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

        static float RgbToHue(Color color)
        {
            Color.RGBToHSV(color, out float hue, out _, out _);
            return hue;
        }
    }
}
