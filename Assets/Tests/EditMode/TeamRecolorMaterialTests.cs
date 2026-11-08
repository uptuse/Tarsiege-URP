using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.Tests
{
    public class TeamRecolorMaterialTests
    {
        const string ShaderName = "Tarsiege/TeamRecolor";

        static readonly string[] VehicleMaterials =
        {
            "Assets/SF_Fighter/Materials/SciFi_Fighters-Fleet.mat",
            "Assets/Sparrow_Fighter/Meshes/Materials/Sparrow_blue.mat",
            "Assets/F3_Corvette/Meshes/Materials/F3_Grey.mat",
            "Assets/R35/Meshes/Materials/R35.mat",
        };

        [Test]
        public void GaleAndForgePalette_MatchesTheBrandBible()
        {
            AssertColor(new Color32(0x07, 0x3D, 0x2A, 0xFF),
                TeamUtil.BodyPaintColor(Team.Alpha), "Gale deep pine");
            AssertColor(new Color32(0xE8, 0xEF, 0xE7, 0xFF),
                TeamUtil.BodySecondaryPaintColor(Team.Alpha), "Gale mineral white");
            AssertColor(new Color32(0x25, 0xD9, 0x82, 0xFF),
                TeamUtil.AccentColor(Team.Alpha), "Gale velocity green");
            AssertColor(new Color32(0x51, 0x23, 0x14, 0xFF),
                TeamUtil.BodyPaintColor(Team.Beta), "Forge burnt umber");
            AssertColor(new Color32(0xFF, 0xF1, 0xD5, 0xFF),
                TeamUtil.BodySecondaryPaintColor(Team.Beta), "Forge hot ivory");
            AssertColor(new Color32(0xFF, 0x6B, 0x2C, 0xFF),
                TeamUtil.AccentColor(Team.Beta), "Forge signal orange");
        }

        [Test]
        public void VehicleHullMaterials_PreserveAuthoredMapsAndExposeTeamKeys()
        {
            Assert.IsNotNull(Shader.Find(ShaderName));
            foreach (string path in VehicleMaterials)
            {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                Assert.IsNotNull(material, path);
                Assert.AreEqual(ShaderName, material.shader.name, path);
                Assert.IsNotNull(material.GetTexture("_BaseMap"), path + " albedo");
                Assert.IsNotNull(material.GetTexture("_BumpMap"), path + " normal");
                Assert.IsTrue(material.HasProperty("_TeamPrimary"), path);
                Assert.IsTrue(material.HasProperty("_TeamSecondary"), path);
                Assert.IsTrue(material.HasProperty("_TeamAccent"), path);
                Assert.Greater(material.GetFloat("_KeyAStrength"), 0f, path);
            }
        }

        [Test]
        public void Chaingun_RemainsTheUnrecolouredAuthoredPbrBenchmark()
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Content/Weapons/LockedModels/Replacements/Materials/" +
                "M_HeavyAssaultRifle.mat");
            Assert.IsNotNull(material);
            Assert.AreEqual("Universal Render Pipeline/Lit", material.shader.name);
            Assert.IsNotNull(material.GetTexture("_BaseMap"));
            Assert.IsNotNull(material.GetTexture("_BumpMap"));
            Assert.IsNotNull(material.GetTexture("_MetallicGlossMap"));
        }

        [Test]
        public void AuthoredMortarLaserAndBlaster_BakePaletteIntoTheirOwnUvTextures()
        {
            string[] paths =
            {
                "Assets/Content/Weapons/LockedModels/Replacements/Materials/" +
                    "M_CybertronCannon.mat",
                "Assets/Content/Weapons/LockedModels/Replacements/Materials/" +
                    "M_NemesisSniperRifle.mat",
                "Assets/Content/Weapons/LockedModels/Swaps/PlasmaRifle/" +
                    "PlasmaRifle/plasma-rifle/materials/M_PlasmaRifle_Body.mat",
            };
            foreach (string path in paths)
            {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                Assert.IsNotNull(material, path);
                Assert.AreEqual("Universal Render Pipeline/Lit", material.shader.name, path);
                Assert.IsNotNull(material.GetTexture("_BaseMap"), path);
                string basePath = AssetDatabase.GetAssetPath(material.GetTexture("_BaseMap"));
                StringAssert.Contains("AuthoredBaseColor", basePath, path);
                Assert.IsFalse(material.HasProperty("_KeyAStrength"), path);
                Assert.IsFalse(material.HasProperty("_TeamPrimary"), path);
            }
        }

        [Test]
        public void GrenadeLauncher_UsesTheSharedSurfaceFamilyInsteadOfFlatDonorColours()
        {
            GameObject arms = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab");
            Assert.IsNotNull(arms);
            Transform[] grenades = arms.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name == "VM_gun_grenade").ToArray();
            Assert.AreEqual(3, grenades.Length);
            foreach (Transform grenade in grenades)
            {
                Material[] materials = grenade.GetComponentsInChildren<Renderer>(true)
                    .SelectMany(r => r.sharedMaterials)
                    .Where(m => m != null).ToArray();
                Assert.IsTrue(materials.All(m =>
                    m.shader.name == "Tarsiege/WeaponFamily"));
                Assert.GreaterOrEqual(materials.Select(m => m.name).Distinct().Count(), 4);
                Assert.IsTrue(materials.Any(m => m.name == "M_WF_FieldPaint"));
                Assert.IsTrue(materials.Any(m => m.name == "M_WF_Graphite"));
                Assert.IsTrue(materials.Any(m => m.name == "M_WF_Ceramic"));
                Assert.IsTrue(materials.Any(m => m.name == "M_WF_AccentOchre"));
                Assert.IsTrue(materials.All(m => m.GetTexture("_NormalMap") != null &&
                                                 m.GetTexture("_MaskMap") != null));
            }
        }

        [Test]
        public void VehicleRoot_AppliesTeamPaletteThroughIndexedPropertyBlocks()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Resources/Prefabs/Vehicles/Vehicle_Shrike.prefab");
            GameObject instance = Object.Instantiate(prefab);
            try
            {
                Health health = instance.GetComponent<Health>();
                VehicleRoot root = instance.GetComponent<VehicleRoot>();
                health.team = Team.Beta;
                MethodInfo refresh = typeof(VehicleRoot).GetMethod("RefreshTeamVisual",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsNotNull(refresh);
                refresh.Invoke(root, new object[] { true });

                Renderer hull = instance.GetComponentsInChildren<Renderer>(true)
                    .First(r => r.name == "ShipVisual");
                int slot = System.Array.FindIndex(hull.sharedMaterials,
                    m => m != null && m.HasProperty("_TeamPrimary"));
                Assert.GreaterOrEqual(slot, 0);
                var block = new MaterialPropertyBlock();
                hull.GetPropertyBlock(block, slot);
                AssertColor(TeamUtil.BodyPaintColor(Team.Beta),
                    block.GetColor(Shader.PropertyToID("_TeamPrimary")),
                    "vehicle primary");
                AssertColor(TeamUtil.AccentColor(Team.Beta),
                    block.GetColor(Shader.PropertyToID("_TeamAccent")),
                    "vehicle accent");
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        static void AssertColor(Color expected, Color actual, string label)
        {
            Assert.Less(Vector4.Distance(expected, actual), .002f, label);
        }
    }
}
