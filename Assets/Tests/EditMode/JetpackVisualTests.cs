using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class JetpackVisualTests
    {
        GameObject _player;

        [SetUp]
        public void SetUp()
        {
            var prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.IsNotNull(prefab, "Player prefab missing — run ForgePrefabs.");
            _player = Object.Instantiate(prefab);
        }

        [TearDown]
        public void TearDown()
        {
            if (_player != null) Object.DestroyImmediate(_player);
        }

        [Test]
        public void PlayerHasFourPodIntegratedJetpack()
        {
            var controller = _player.GetComponent<JetpackVisualController>();
            Assert.IsNotNull(controller);
            Assert.AreEqual(4, controller.PodCount);
            Assert.GreaterOrEqual(controller.PaintedPanelCount, 15);
            Assert.GreaterOrEqual(controller.SmokeLifetime, 3f);

            Transform root = FindDeep(_player.transform, "Jetpack_X");
            Assert.IsNotNull(root);
            Assert.IsNotNull(FindDeep(root, "JetPivot_UL"));
            Assert.IsNotNull(FindDeep(root, "JetPivot_UR"));
            Assert.IsNotNull(FindDeep(root, "JetPivot_LL"));
            Assert.IsNotNull(FindDeep(root, "JetPivot_LR"));
            Assert.AreEqual(4, root.GetComponentsInChildren<TrailRenderer>(true).Length / 2);
            Assert.AreEqual(8, root.GetComponentsInChildren<ParticleSystem>(true).Length);
        }

        [Test]
        public void ArmorSwapFitsDistinctModelBetweenShoulderBlades()
        {
            var controller = _player.GetComponent<JetpackVisualController>();
            var light = Resources.Load<ArmorDefinition>("Data/Armors/Light");
            var medium = Resources.Load<ArmorDefinition>("Data/Armors/Medium");
            var heavy = Resources.Load<ArmorDefinition>("Data/Armors/Heavy");
            Assert.IsNotNull(light);
            Assert.IsNotNull(medium);
            Assert.IsNotNull(heavy);

            controller.ApplyArmorProfile(light);
            Assert.AreEqual("Light", controller.ArmorTier);
            AssertActiveModel(controller.JetpackRoot, "Light");
            Vector3 lightPosition = _player.transform.InverseTransformPoint(
                controller.JetpackRoot.position);
            float lightScale = controller.JetpackRoot.lossyScale.x;

            controller.ApplyArmorProfile(medium);
            Assert.AreEqual("Medium", controller.ArmorTier);
            AssertActiveModel(controller.JetpackRoot, "Medium");
            Vector3 mediumPosition = _player.transform.InverseTransformPoint(
                controller.JetpackRoot.position);
            float mediumScale = controller.JetpackRoot.lossyScale.x;

            controller.ApplyArmorProfile(heavy);
            Assert.AreEqual("Heavy", controller.ArmorTier);
            AssertActiveModel(controller.JetpackRoot, "Heavy");
            Vector3 heavyPosition = _player.transform.InverseTransformPoint(
                controller.JetpackRoot.position);
            float heavyScale = controller.JetpackRoot.lossyScale.x;

            Assert.Less(lightPosition.y, mediumPosition.y);
            Assert.Less(mediumPosition.y, heavyPosition.y);
            Assert.Greater(lightPosition.y, 1.2f, "Light pack slipped below upper back.");
            Assert.Greater(heavyPosition.y, 1.55f, "Heavy pack slipped below shoulder blades.");
            Assert.Greater(mediumScale, lightScale);
            Assert.Greater(heavyScale, mediumScale);
            Assert.Greater(-heavyPosition.z, -mediumPosition.z);
            Assert.Greater(-mediumPosition.z, -lightPosition.z);
        }

        [Test]
        public void StowedPostureFoldsNozzlesInboard()
        {
            var set = Resources.Load<JetpackPostureSet>(
                "Data/Presentation/JetpackPostures");
            Assert.IsNotNull(set);
            Assert.IsTrue(set.TryGetPosture(
                JetpackPosture.Stowed, out JetpackPostureSet.Posture stowed));

            Vector3 ul = stowed.pods[0].restRotation * Vector3.down;
            Vector3 ur = stowed.pods[1].restRotation * Vector3.down;
            Vector3 ll = stowed.pods[2].restRotation * Vector3.down;
            Vector3 lr = stowed.pods[3].restRotation * Vector3.down;

            Assert.Less(ul.y, -0.5f);
            Assert.Less(ur.y, -0.5f);
            Assert.Less(ll.y, -0.5f);
            Assert.Less(lr.y, -0.5f);
            Assert.Greater(ul.x, 0.45f,
                "Stowed upper-left nozzle should fold inboard.");
            Assert.Less(ur.x, -0.45f,
                "Stowed upper-right nozzle should fold inboard.");
            Assert.Greater(ll.x, 0.45f,
                "Stowed lower-left nozzle should fold inboard.");
            Assert.Less(lr.x, -0.45f,
                "Stowed lower-right nozzle should fold inboard.");
        }

        [Test]
        public void PostureSetDefinesElasticXAndBoundedSocketTravel()
        {
            var controller = _player.GetComponent<JetpackVisualController>();
            var set = Resources.Load<JetpackPostureSet>(
                "Data/Presentation/JetpackPostures");
            Assert.IsNotNull(set);
            Assert.IsTrue(set.TryGetPosture(
                JetpackPosture.Armed, out JetpackPostureSet.Posture armed));

            Vector3 ul = armed.pods[0].restRotation * Vector3.down;
            Vector3 ur = armed.pods[1].restRotation * Vector3.down;
            Vector3 ll = armed.pods[2].restRotation * Vector3.down;
            Vector3 lr = armed.pods[3].restRotation * Vector3.down;
            Assert.Greater(ul.y, 0.6f); Assert.Less(ul.x, -0.6f);
            Assert.Greater(ur.y, 0.6f); Assert.Greater(ur.x, 0.6f);
            Assert.Less(ll.y, -0.6f); Assert.Less(ll.x, -0.6f);
            Assert.Less(lr.y, -0.6f); Assert.Greater(lr.x, 0.6f);

            Transform root = FindDeep(_player.transform, "Jetpack_X");
            Transform[] pivots =
            {
                FindDeep(root, "JetPivot_UL"), FindDeep(root, "JetPivot_UR"),
                FindDeep(root, "JetPivot_LL"), FindDeep(root, "JetPivot_LR")
            };
            Vector3[] authored = new Vector3[pivots.Length];
            for (int i = 0; i < pivots.Length; i++)
                authored[i] = pivots[i].localPosition;

            typeof(JetpackVisualController).GetMethod(
                "CacheRestPose", System.Reflection.BindingFlags.Instance |
                                 System.Reflection.BindingFlags.NonPublic)
                .Invoke(controller, null);
            for (int i = 0; i < pivots.Length; i++)
                Assert.AreEqual(authored[i], pivots[i].localPosition,
                    "Caching the authored rest pose moved socket " + i + ".");

            foreach (JetpackPosture posture in System.Enum.GetValues(
                         typeof(JetpackPosture)))
            {
                Assert.IsTrue(set.TryGetPosture(
                    posture, out JetpackPostureSet.Posture entry));
                for (int i = 0; i < entry.pods.Length; i++)
                {
                    Vector3 offset = entry.pods[i].socketOffset;
                    Assert.LessOrEqual(
                        Mathf.Abs(offset.x),
                        JetpackPoleSolver.MaxSocketTravel);
                    Assert.LessOrEqual(
                        Mathf.Abs(offset.y),
                        JetpackPoleSolver.MaxSocketTravel);
                    Assert.LessOrEqual(
                        Mathf.Abs(offset.z),
                        JetpackPoleSolver.MaxSocketTravel);
                }
            }
        }

        [Test]
        public void ClanPaintIsBlueRedAndWhiteOnPbrShells()
        {
            var controller = _player.GetComponent<JetpackVisualController>();
            var avatar = _player.GetComponent<PlayerAvatar>();
            Renderer shell = null;
            foreach (Renderer renderer in controller.JetpackRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.sharedMaterial != null &&
                    renderer.sharedMaterial.name == "M_JetpackArmor")
                {
                    shell = renderer;
                    break;
                }
            }
            Assert.IsNotNull(shell, "No PBR jetpack paint shell found.");

            var block = new MaterialPropertyBlock();
            avatar.team = Team.Alpha;
            controller.RefreshTeamMaterials();
            shell.GetPropertyBlock(block);
            Color blue = block.GetColor("_BaseColor");

            avatar.team = Team.Beta;
            controller.RefreshTeamMaterials();
            shell.GetPropertyBlock(block);
            Color red = block.GetColor("_BaseColor");

            avatar.team = Team.Neutral;
            controller.RefreshTeamMaterials();
            shell.GetPropertyBlock(block);
            Color white = block.GetColor("_BaseColor");

            Assert.Greater(blue.b, blue.r * 4f);
            Assert.Greater(red.r, red.b * 4f);
            Assert.Greater(white.r, 0.75f);
            Assert.Greater(white.g, 0.75f);
            Assert.Greater(white.b, 0.75f);
        }

        static void AssertActiveModel(Transform root, string tier)
        {
            int active = 0;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith("JetVisual_")) continue;
                if (t.gameObject.activeSelf)
                {
                    active++;
                    StringAssert.StartsWith("JetVisual_" + tier + "_", t.name);
                }
            }
            Assert.AreEqual(5, active, "Expected one base and four active pod models.");
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
