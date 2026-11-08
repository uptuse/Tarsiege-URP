using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    public class SpinfusorVisualPlayModeTests
    {
        [UnityTest]
        public IEnumerator CanonicalVisual_InstantiatesAndEnablesWithoutErrors()
        {
            var prefab = Resources.Load<GameObject>(
                "Prefabs/Character/TerraformerArms_1P");
            Assert.IsNotNull(prefab);
            var instance = Object.Instantiate(prefab);
            Transform spinfusor = FindDeep(instance.transform, "VM_gun_spinfusor");
            Assert.IsNotNull(spinfusor);
            spinfusor.gameObject.SetActive(true);
            yield return null;
            yield return null;
            Assert.Greater(spinfusor.GetComponentsInChildren<Renderer>(true).Length, 0);
            Assert.IsNotNull(FindDeep(spinfusor, "DiscProjectile"));
            Assert.IsNotNull(FindDeep(spinfusor, "MuzzleVisual"));
            Assert.IsNull(FindDeep(instance.transform, "VM_weapon_spinfusor_be"));
            Object.Destroy(instance);
            yield return null;
        }

        [UnityTest]
        public IEnumerator CosmeticController_SwapsChassisAndRetainsMotionContract()
        {
            var prefab = Resources.Load<GameObject>("Prefabs/Character/TerraformerArms_1P");
            Assert.IsNotNull(prefab);
            var instance = Object.Instantiate(prefab);
            var cosmetics = instance.AddComponent<SpinfusorCosmeticController>();
            cosmetics.Apply(new Loadout { spinfusorChassis = 49, spinfusorColorway = 8 });
            yield return null;

            Transform weapon = FindDeep(instance.transform, "VM_gun_spinfusor");
            Transform model = FindDeep(instance.transform,
                "Model_SpinfusorCosmetic_MeridianBreaker");
            Assert.IsNotNull(weapon);
            Assert.IsNotNull(model);
            Assert.IsNotNull(FindDeep(model, "DiscProjectile"));
            Assert.IsNotNull(FindDeep(model, "DiscTopRailRecoil"));
            var motion = weapon.GetComponent<WeaponMechanicalAnimator>();
            Assert.IsNotNull(motion);
            Assert.AreEqual(FindDeep(model, "DiscProjectile"), motion.primaryPart);
            Assert.AreEqual(FindDeep(model, "DiscTopRailRecoil"), motion.secondaryPart);
            Assert.IsTrue(motion.HasReadableContract);

            Object.Destroy(instance);
            yield return null;
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
