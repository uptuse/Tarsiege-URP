using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.Tests
{
    public class SpinfusorVisualTests
    {
        const string Model = "Assets/Content/Weapons/LockedModels/spinfusor.fbx";
        const string Arms = "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab";

        [Test]
        public void CanonicalModel_IsTheEditedDiscLauncher()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Model);
            Assert.IsNotNull(model);
            Assert.Greater(model.GetComponentsInChildren<Renderer>(true).Length, 0);
            Assert.IsNotNull(FindDeep(model.transform, "DiscProjectile"));
            Assert.Greater(AssetDatabase.LoadAllAssetsAtPath(Model).OfType<AnimationClip>().Count(), 0);
        }

        [Test]
        public void CharacterPrefab_HasExactlyOneSpinfusorViewmodel()
        {
            var arms = AssetDatabase.LoadAssetAtPath<GameObject>(Arms);
            Assert.IsNotNull(arms);
            Transform socket = FindDeep(arms.transform, "ViewmodelSocket");
            Assert.IsNotNull(socket);
            Assert.AreEqual(1, socket.Cast<Transform>().Count(t => t.name == "VM_gun_spinfusor"));
            Assert.IsNull(socket.Find("VM_weapon_spinfusor"));
            Assert.IsNull(socket.Find("VM_weapon_spinfusor_be"));
            Assert.IsNotNull(FindDeep(socket.Find("VM_gun_spinfusor"), "MuzzleVisual"));
        }

        [Test]
        public void Resources_ExposeOneSpinfusorWeaponDefinition()
        {
            var definitions = Resources.LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir)
                .Where(def => def.weaponId.StartsWith("Spinfusor")).ToArray();
            Assert.AreEqual(1, definitions.Length);
            Assert.AreEqual("Spinfusor", definitions[0].weaponId);
            Assert.AreEqual("gun_spinfusor", definitions[0].viewmodelId);
        }

        [Test]
        public void CustomizationCatalog_ExposesFiftyUnityReadyChassis()
        {
            Assert.AreEqual(50, SpinfusorCustomizationCatalog.ChassisNames.Length);
            Assert.AreEqual(50, SpinfusorCustomizationCatalog.ChassisSlugs.Length);
            Assert.AreEqual(10, SpinfusorCustomizationCatalog.ColorwayNames.Length);

            foreach (string slug in SpinfusorCustomizationCatalog.ChassisSlugs)
            {
                var model = Resources.Load<GameObject>(
                    "Weapons/SpinfusorCustomization/Models/SpinfusorModel_" + slug);
                Assert.IsNotNull(model, slug);
                Assert.IsNotNull(FindDeep(model.transform, "DiscProjectile"), slug);
                Assert.IsNotNull(FindDeep(model.transform, "DiscTopRailRecoil"), slug);
                Assert.Greater(model.GetComponentsInChildren<Renderer>(true).Length, 0, slug);
            }
        }

        [Test]
        public void LoadoutClone_PreservesDiscLauncherCustomization()
        {
            var source = new Loadout { spinfusorChassis = 8, spinfusorColorway = 6 };
            Loadout clone = source.Clone();
            Assert.AreEqual(8, clone.spinfusorChassis);
            Assert.AreEqual(6, clone.spinfusorColorway);
            Assert.AreEqual(0, SpinfusorCustomizationCatalog.ClampChassis(-12));
            Assert.AreEqual(49, SpinfusorCustomizationCatalog.ClampChassis(80));
            Assert.AreEqual(0, SpinfusorCustomizationCatalog.ClampColorway(-12));
            Assert.AreEqual(9, SpinfusorCustomizationCatalog.ClampColorway(40));
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
