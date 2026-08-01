using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    public class SpinfusorVisualPlayModeTests
    {
        [UnityTest]
        public IEnumerator CanonicalVisuals_InstantiateEnableAndAnimateWithoutErrors()
        {
            LogAssert.ignoreFailingMessages = false;
            foreach (string resource in new[]
            {
                "Weapons/Spinfusors/SpinfusorAlphaVisual",
                "Weapons/Spinfusors/SpinfusorBloodEagleVisual"
            })
            {
                var prefab = Resources.Load<GameObject>(resource);
                Assert.IsNotNull(prefab, resource);
                var instance = Object.Instantiate(prefab);
                instance.SetActive(true);
                yield return null;
                yield return null;
                Assert.IsNotNull(instance.GetComponent<LODGroup>(), resource);
                Assert.IsNotNull(FindDeep(instance.transform, "MuzzleVisual"), resource);
                Object.Destroy(instance);
                yield return null;
            }
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
