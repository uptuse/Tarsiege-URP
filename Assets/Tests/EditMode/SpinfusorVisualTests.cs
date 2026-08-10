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

        static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
