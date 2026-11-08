using Unity.Cinemachine;
using UnityEditor.SceneManagement;
using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class PresentationTests
    {
        [Test]
        public void SurfaceResponse_UsesExactMatchThenDefault()
        {
            var profile = ScriptableObject.CreateInstance<SurfaceResponseProfile>();
            profile.effects = new[]
            {
                new SurfaceEffectSet { surface = SurfaceKind.Default, lightFx = "default" },
                new SurfaceEffectSet { surface = SurfaceKind.Rock, lightFx = "rock" }
            };

            Assert.AreEqual("rock", profile.Resolve(SurfaceKind.Rock).lightFx);
            Assert.AreEqual("default", profile.Resolve(SurfaceKind.Soil).lightFx);
            Object.DestroyImmediate(profile);
        }

        [Test]
        public void ImpactContext_NormalizesInputs()
        {
            var context = new ImpactContext(Vector3.one, Vector3.up * 4f,
                Vector3.forward, -10f, Team.Alpha, SurfaceKind.Armor, null);

            Assert.AreEqual(Vector3.up, context.normal);
            Assert.AreEqual(0f, context.energy);
        }

        [Test]
        public void VisualProfiles_HaveMonotonicBudgets()
        {
            var performance = Resources.Load<VisualQualityProfile>(
                "Data/Presentation/VisualQuality_Performance");
            var high = Resources.Load<VisualQualityProfile>(
                "Data/Presentation/VisualQuality_High");
            var showcase = Resources.Load<VisualQualityProfile>(
                "Data/Presentation/VisualQuality_Showcase");

            if (performance == null || high == null || showcase == null)
                Assert.Ignore("Run Pipeline.ForgeAesthetics before asset-budget validation.");

            Assert.Less(performance.grassDistance, high.grassDistance);
            Assert.Less(high.grassDistance, showcase.grassDistance);
            Assert.Less(performance.maxPooledFx, high.maxPooledFx);
            Assert.Less(high.maxPooledFx, showcase.maxPooledFx);
        }
        [Test]
        public void ThirdPersonCamera_UsesRenderClockAndDeterministicLateOrder()
        {
            var order = (DefaultExecutionOrder)System.Attribute.GetCustomAttribute(
                typeof(CameraModeController), typeof(DefaultExecutionOrder));
            Assert.IsNotNull(order, "CameraModeController must have an explicit execution order.");
            Assert.Less(order.order, 0,
                "The 3P target writer must run before CinemachineBrain.LateUpdate.");

            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/TarsiegeSandbox.unity");
            try
            {
                CinemachineBrain brain = null;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    brain = root.GetComponentInChildren<CinemachineBrain>(true);
                    if (brain != null)
                    {
                        break;
                    }
                }

                Assert.IsNotNull(brain, "The shipping scene must contain a CinemachineBrain.");
                Assert.AreEqual(CinemachineBrain.UpdateMethods.LateUpdate, brain.UpdateMethod,
                    "The shipping camera must follow the render clock, not SmartUpdate's target classification.");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [Test]
        public void LocalCameraChain_PublishesInLateUpdateBeforeTheBrain()
        {
            // CinemachineBrain reads the live vcam in LateUpdate at order 0. Everything
            // that writes what it reads must sit earlier in the SAME phase, in
            // dependency order: mode/zoom target -> lens (FOV, Dutch) -> recoil offset.
            // Unpinned scripts share order 0 with the brain and Unity leaves that
            // unordered, which is a silent one-frame lag whenever the coin lands wrong.
            int mode = ExecutionOrder(typeof(CameraModeController));
            int director = ExecutionOrder(typeof(CameraDirector));
            int feel = ExecutionOrder(typeof(WeaponFeelController));
            Assert.Less(mode, director,
                "the zoom offset must be published before CameraDirector reads it");
            Assert.Less(director, feel, "lens before the recoil pushback");
            Assert.Less(feel, 0,
                "the recoil pushback must land before CinemachineBrain.LateUpdate");

            const System.Reflection.BindingFlags Priv =
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic;
            Assert.IsNotNull(typeof(CameraDirector).GetMethod("LateUpdate", Priv),
                "CameraDirector must drive the lens from LateUpdate so aim zoom and " +
                "the flight lean respond in the frame they were asked for.");
            Assert.IsNull(typeof(CameraDirector).GetMethod("Update", Priv),
                "an Update-phase lens write reads last frame's zoom target and last " +
                "frame's motion snapshot — the one-frame lag this test exists to keep out");
        }

        static int ExecutionOrder(System.Type type)
        {
            var attr = (DefaultExecutionOrder)System.Attribute.GetCustomAttribute(
                type, typeof(DefaultExecutionOrder));
            Assert.IsNotNull(attr, type.Name + " must declare an explicit execution order.");
            return attr.order;
        }

        [Test]
        public void DeathCameraPresentationShowsBodyAndSuppressesFirstPersonRigImmediately()
        {
            GameObject prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.IsNotNull(prefab, "forged Player prefab missing");
            GameObject player = Object.Instantiate(prefab);
            try
            {
                PlayerAvatar avatar = player.GetComponent<PlayerAvatar>();
                CameraModeController mode = player.GetComponent<CameraModeController>();
                Assert.IsNotNull(avatar);
                Assert.IsNotNull(mode);

                mode.Resolve();
                mode.RefreshRenderers();
                var blendDone = typeof(CameraModeController).GetField(
                    "_blendDoneTime", System.Reflection.BindingFlags.Instance |
                                      System.Reflection.BindingFlags.NonPublic);
                Assert.IsNotNull(blendDone);
                blendDone.SetValue(mode, Time.time + 10f);
                mode.SetMode(false);

                avatar.PrepareForDeathCamera();

                Assert.IsTrue(mode.IsThirdPerson,
                    "the death-camera subject must use the third-person visibility contract");
                int activeBodyRenderers = 0;
                foreach (Renderer renderer in mode.thirdPersonBody
                             .GetComponentsInChildren<Renderer>(true))
                {
                    if (!renderer.gameObject.activeInHierarchy) continue;
                    activeBodyRenderers++;
                    Assert.IsTrue(renderer.enabled,
                        renderer.name + " stayed disabled for the death camera");
                    Assert.AreEqual(UnityEngine.Rendering.ShadowCastingMode.On,
                        renderer.shadowCastingMode,
                        renderer.name + " remained shadows-only for the death camera");
                }
                Assert.Greater(activeBodyRenderers, 0,
                    "the real player prefab has no active third-person renderers");

                foreach (Renderer renderer in mode.firstPersonRig
                             .GetComponentsInChildren<Renderer>(true))
                    Assert.IsFalse(renderer.enabled,
                        renderer.name + " leaked into the death camera");
            }
            finally
            {
                Object.DestroyImmediate(player);
            }
        }


    }
}
