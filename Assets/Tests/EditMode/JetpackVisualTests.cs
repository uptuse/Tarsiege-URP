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
            var cameraMode = _player.GetComponent<CameraModeController>();
            Assert.IsNotNull(cameraMode);
            Assert.That(cameraMode.chaseDistance, Is.EqualTo(4.2f).Within(0.001f));
            Assert.AreEqual(4, controller.PodCount);
            Assert.AreEqual(24, controller.ActuatorCount,
                "Expected two forged actuators per pole for all three armor tiers.");
            Assert.AreEqual(4, controller.GroundWashCount);
            Assert.AreEqual(4, controller.WingtipVortexCount);
            Assert.AreEqual(12, controller.NozzleGlowCount);
            Assert.That(controller.MaxRibbonDistance, Is.EqualTo(90f).Within(0.001f));
            Assert.GreaterOrEqual(controller.PaintedPanelCount, 15);
            Assert.GreaterOrEqual(controller.SmokeLifetime, 3f);

            Transform root = FindDeep(_player.transform, "Jetpack_X");
            Assert.IsNotNull(root);
            Assert.IsNotNull(FindDeep(root, "JetPivot_UL"));
            Assert.IsNotNull(FindDeep(root, "JetPivot_UR"));
            Assert.IsNotNull(FindDeep(root, "JetPivot_LL"));
            Assert.IsNotNull(FindDeep(root, "JetPivot_LR"));
            Assert.AreEqual(0, root.GetComponentsInChildren<TrailRenderer>(true).Length,
                "Legacy jet TrailRenderers should be fully replaced.");
            RibbonTrail[] ribbons = root.GetComponentsInChildren<RibbonTrail>(true);
            Assert.AreEqual(8, ribbons.Length);
            int exhaustRibbonCount = 0;
            int vortexCount = 0;
            foreach (RibbonTrail ribbon in ribbons)
            {
                if (ribbon.VortexMode)
                {
                    vortexCount++;
                    Assert.Less(ribbon.Lifetime, 1.5f);
                    Assert.Less(ribbon.EnvelopeWidth, 0.1f);
                    continue;
                }
                exhaustRibbonCount++;
                // Exhaust is left in the world, so lifetime is trail length.
                Assert.That(ribbon.Lifetime, Is.EqualTo(1.8f).Within(0.001f));
                Assert.That(ribbon.EnvelopeWidth, Is.EqualTo(0.51f).Within(0.0001f));
                Assert.That(ribbon.CoreWidth, Is.EqualTo(0.0825f).Within(0.0001f));
                Assert.That(ribbon.Buoyancy, Is.EqualTo(0f).Within(0.0001f));
                Assert.AreEqual(192, ribbon.MaxPoints,
                    "Main ribbons should use the fixed FPS-budgeted ring capacity.");
                Assert.That(ribbon.RollDegrees, Is.EqualTo(0f).Within(0.001f),
                    "Main ribbons must not twist into bow-tie tail flips.");
                Assert.LessOrEqual(ribbon.CurveSubdivisions, 6,
                    "Hermite smoothing should stay inside the bounded ribbon budget.");
                Assert.AreEqual(2, ribbon.GetComponentsInChildren<MeshFilter>(true).Length,
                    "Each shared point buffer should drive envelope and core meshes.");
            }
            Assert.AreEqual(4, exhaustRibbonCount);
            Assert.AreEqual(4, vortexCount);
            Assert.AreEqual(12, root.GetComponentsInChildren<ParticleSystem>(true).Length);
        }

        [Test]
        public void PhaseFourGroundSignalsAndSkiSequenceAreBoundedAndAsymmetric()
        {
            var motion = _player.GetComponent<JetpackMotionState>();
            Assert.IsNotNull(motion);
            Assert.That(motion.GroundEffectDistance, Is.EqualTo(4f).Within(0.001f));

            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "JetpackGroundProbeTestFloor";
            floor.transform.position = new Vector3(0f, -0.05f, 0f);
            floor.transform.localScale = new Vector3(60f, 0.1f, 20f);
            var nozzles = new Transform[4];
            float[] heights = { 1f, 2f, 3f, 5f };
            try
            {
                for (int i = 0; i < nozzles.Length; i++)
                {
                    var nozzle = new GameObject("ProbeNozzle_" + i);
                    nozzle.transform.SetParent(_player.transform, false);
                    nozzle.transform.position = new Vector3(-12f + i * 8f, heights[i], 0f);
                    nozzles[i] = nozzle.transform;
                }
                motion.ConfigureNozzles(nozzles);
                Physics.SyncTransforms();
                motion.SampleGroundEffect();
                JetpackMotionState.Snapshot snapshot = motion.Current;
                Assert.That(snapshot.nozzleGroundProx[0], Is.EqualTo(0.75f).Within(0.015f));
                Assert.That(snapshot.nozzleGroundProx[1], Is.EqualTo(0.50f).Within(0.015f));
                Assert.That(snapshot.nozzleGroundProx[2], Is.EqualTo(0.25f).Within(0.015f));
                Assert.That(snapshot.nozzleGroundProx[3], Is.EqualTo(0f).Within(0.001f));
                Assert.IsTrue(snapshot.nozzleGroundHits[0]);
                Assert.IsFalse(snapshot.nozzleGroundHits[3]);
            }
            finally
            {
                Object.DestroyImmediate(floor);
            }

            Assert.That(JetpackPoleSolver.SkiTransitionDuration,
                Is.EqualTo(0.55f).Within(0.001f));
            Assert.That(JetpackPoleSolver.SkiRotation01(0.17f, 2), Is.EqualTo(0f));
            Assert.That(JetpackPoleSolver.SkiRotation01(0.30f, 2), Is.InRange(0.45f, 0.50f));
            Assert.That(JetpackPoleSolver.SkiRotation01(0.30f, 0),
                Is.LessThan(JetpackPoleSolver.SkiRotation01(0.30f, 2)));
            Assert.That(JetpackPoleSolver.SkiRotation01(0.48f, 0), Is.EqualTo(1f));

            float rightInboard = JetpackVisualController.GroundGlowMultiplier(0.6f, 1f, 1);
            float leftOutboard = JetpackVisualController.GroundGlowMultiplier(0.6f, 1f, 0);
            Assert.Greater(rightInboard, leftOutboard,
                "The inboard nozzle must narrate a right carve with harder glow.");
        }

        [Test]
        public void DetailPassUsesSplitNormalsAndSevenKTriangleBudget()
        {
            var controller = _player.GetComponent<JetpackVisualController>();
            Transform root = controller.JetpackRoot;
            int triangles = 0;
            int activeActuatorBarrels = 0;
            Mesh vane = null;

            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(false))
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null) continue;
                triangles += mesh.triangles.Length / 3;
                Assert.AreNotEqual("Sphere", mesh.name,
                    "Jetpack still uses the high-density primitive sphere.");
                Assert.AreNotEqual("Capsule", mesh.name,
                    "Jetpack still uses the high-density primitive capsule.");
                if (filter.name.Contains("ActuatorBarrel")) activeActuatorBarrels++;
                if (filter.name == "MediumVaneHousing") vane = mesh;
            }

            Assert.That(triangles, Is.InRange(6000, 8000),
                "Active jetpack triangle budget should be rebalanced onto its silhouette.");
            Assert.AreEqual(8, activeActuatorBarrels,
                "The active armor tier should expose two actuator barrels per pole.");
            Assert.IsNotNull(vane);
            Assert.IsTrue(HasHardNormalSplit(vane, 30f),
                "The rolled vane has no visible hard/soft normal boundary.");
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
        public void ClanPaintMatchesArtDirectionOnPbrShells()
        {
            var controller = _player.GetComponent<JetpackVisualController>();
            var avatar = _player.GetComponent<PlayerAvatar>();
            var profile = Resources.Load<ArtDirectionProfile>(
                "Data/Presentation/ArtDirection");
            Assert.IsNotNull(profile);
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

            AssertColor(profile.ArmorPrimary(Team.Alpha), blue);
            AssertColor(profile.ArmorPrimary(Team.Beta), red);
            AssertColor(profile.ArmorPrimary(Team.Neutral), white);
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

        static void AssertColor(Color expected, Color actual)
        {
            Assert.That(actual.r, Is.EqualTo(expected.r).Within(0.0001f));
            Assert.That(actual.g, Is.EqualTo(expected.g).Within(0.0001f));
            Assert.That(actual.b, Is.EqualTo(expected.b).Within(0.0001f));
        }

        static bool HasHardNormalSplit(Mesh mesh, float minimumAngle)
        {
            Vector3[] vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;
            for (int i = 0; i < vertices.Length; i++)
            {
                for (int j = i + 1; j < vertices.Length; j++)
                {
                    if ((vertices[i] - vertices[j]).sqrMagnitude > 0.0000000001f)
                        continue;
                    if (Vector3.Angle(normals[i], normals[j]) >= minimumAngle)
                        return true;
                }
            }
            return false;
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
