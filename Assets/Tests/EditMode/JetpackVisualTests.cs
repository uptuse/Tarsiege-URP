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
            Assert.IsNotNull(prefab, "Player prefab missing — run the targeted jetpack forge.");
            _player = Object.Instantiate(prefab);
        }

        [TearDown]
        public void TearDown()
        {
            if (_player != null) Object.DestroyImmediate(_player);
        }

        [Test]
        public void PlayerOwnsIndependentFourFourTwoProductionRigs()
        {
            var controller = _player.GetComponent<JetpackVisualController>();
            Assert.IsNotNull(controller);
            Assert.AreSame(FindDeep(_player.transform, "Jetpack_X"),
                controller.ThirdPersonJetpackRoot);
            Assert.AreEqual(0,
                controller.JetpackRoot.GetComponentsInChildren<TrailRenderer>(true).Length,
                "Legacy TrailRenderers must stay retired.");
            var electricField = _player.GetComponentInChildren<JetpackSkiElectricField>(true);
            Assert.IsNotNull(electricField,
                "The production ski electricity field must be prefab-bound.");
            // Range raised from (6,10). The old 8 Hz reseeded the WHOLE field on a beat
            // slow enough for the eye to lock onto, which is most of why the reviewer
            // called the arcs fake. The readable-beside-the-rotor concern is still real,
            // so this stays bounded rather than becoming per-frame.
            //
            // NOTE: this whole effect is slated for replacement with particle ribbons
            // ("I detest the electricity"), so treat this bound as provisional — it
            // guards the current implementation, it does not bless it.
            Assert.That(electricField.RefreshHz, Is.InRange(6f, 30f),
                "Electricity must update slowly enough to remain readable beside the rotor.");

            AssertTier(controller, "Light", 4, 2, 8, 4);
            Assert.IsNotNull(FindDeep(controller.JetpackRoot, "JetPivot_Light_UL"));
            Assert.IsNotNull(FindDeep(controller.JetpackRoot, "JetPivot_Light_LL"));

            AssertTier(controller, "Medium", 4, 2, 8, 4);
            Assert.IsNotNull(FindDeep(controller.JetpackRoot, "JetPivot_Medium_UL"));
            Assert.IsNotNull(FindDeep(controller.JetpackRoot, "JetPivot_Medium_LR"));

            AssertTier(controller, "Heavy", 2, 2, 4, 2);
            Assert.IsNotNull(FindDeep(controller.JetpackRoot, "JetPivot_Heavy_L"));
            Assert.IsNotNull(FindDeep(controller.JetpackRoot, "HeavyInnerRail"));
            Assert.That(controller.MaxRibbonDistance, Is.EqualTo(90f).Within(0.001f));
            Assert.GreaterOrEqual(controller.SmokeLifetime, 3f);
        }

        [Test]
        public void GroundProbeBuffersResizeWithActiveNozzleCollection()
        {
            var motion = _player.GetComponent<JetpackMotionState>();
            Assert.IsNotNull(motion);
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = new Vector3(0f, -0.05f, 0f);
            floor.transform.localScale = new Vector3(80f, 0.1f, 20f);
            var nozzles = new Transform[6];
            float[] heights = { 1f, 2f, 3f, 5f, 1.5f, 2.5f };
            try
            {
                for (int i = 0; i < nozzles.Length; i++)
                {
                    var nozzle = new GameObject("ProbeNozzle_" + i);
                    nozzle.transform.SetParent(_player.transform, false);
                    nozzle.transform.position = new Vector3(-20f + i * 8f, heights[i], 0f);
                    nozzles[i] = nozzle.transform;
                }
                motion.ConfigureNozzles(nozzles);
                Physics.SyncTransforms();
                motion.SampleGroundEffect();
                JetpackMotionState.Snapshot snapshot = motion.Current;
                Assert.AreEqual(6, snapshot.nozzleGroundProx.Length);
                Assert.AreEqual(6, snapshot.nozzleGroundHits.Length);
                Assert.That(snapshot.nozzleGroundProx[0], Is.EqualTo(0.75f).Within(0.015f));
                Assert.That(snapshot.nozzleGroundProx[1], Is.EqualTo(0.50f).Within(0.015f));
                Assert.That(snapshot.nozzleGroundProx[2], Is.EqualTo(0.25f).Within(0.015f));
                Assert.That(snapshot.nozzleGroundProx[3], Is.EqualTo(0f).Within(0.001f));
                Assert.IsTrue(snapshot.nozzleGroundHits[4]);
            }
            finally
            {
                Object.DestroyImmediate(floor);
            }
        }

        [Test]
        public void EachTierStaysInsideItsSilhouetteTriangleBudget()
        {
            var controller = _player.GetComponent<JetpackVisualController>();
            AssertTriangleBudget(controller, "Light", 5000, 12000, 8);
            AssertTriangleBudget(controller, "Medium", 10000, 12000, 8);
            AssertTriangleBudget(controller, "Heavy", 3000, 15000, 4);
        }

        [Test]
        public void TierArmorUsesMidnightNavyPbrSkinWithCompleteUrpMaps()
        {
            var controller = _player.GetComponent<JetpackVisualController>();
            foreach (string tier in new[] { "Light", "Medium", "Heavy" })
            {
                ApplyTier(controller, tier);
                string materialName = "M_Jetpack" + tier + "Armor";
                Material material = null;
                foreach (Renderer renderer in controller.JetpackRoot
                             .GetComponentsInChildren<Renderer>(false))
                    if (renderer.sharedMaterial != null &&
                        renderer.sharedMaterial.name == materialName)
                    {
                        material = renderer.sharedMaterial;
                        break;
                    }
                Assert.IsNotNull(material, "Missing active " + materialName + ".");
                Assert.AreEqual("Universal Render Pipeline/Lit",
                    material.shader.name);
                AssertMap(material, "_BaseMap");
                AssertMap(material, "_BumpMap");
                AssertMap(material, "_MetallicGlossMap");
                AssertMap(material, "_OcclusionMap");
                Color baseColor = material.GetColor("_BaseColor");
                Assert.Less(Mathf.Max(baseColor.r,
                    Mathf.Max(baseColor.g, baseColor.b)), .12f,
                    tier + " armor must remain a dark military coating.");
                Assert.Greater(baseColor.b, baseColor.g,
                    tier + " armor must preserve the approved midnight-navy bias.");
                Assert.Greater(baseColor.g, baseColor.r,
                    tier + " armor must not drift toward purple or warm black.");
            }
        }

        [Test]
        public void ArmorSwapPreservesReviewedFitAndRebindsCompleteRig()
        {
            var controller = _player.GetComponent<JetpackVisualController>();
            ApplyTier(controller, "Light");
            Vector3 lightPosition = _player.transform.InverseTransformPoint(
                controller.JetpackRoot.position);
            float lightScale = controller.JetpackRoot.lossyScale.x;

            ApplyTier(controller, "Medium");
            Vector3 mediumPosition = _player.transform.InverseTransformPoint(
                controller.JetpackRoot.position);
            float mediumScale = controller.JetpackRoot.lossyScale.x;

            ApplyTier(controller, "Heavy");
            Vector3 heavyPosition = _player.transform.InverseTransformPoint(
                controller.JetpackRoot.position);
            float heavyScale = controller.JetpackRoot.lossyScale.x;

            Assert.Less(lightPosition.y, mediumPosition.y);
            Assert.Less(mediumPosition.y, heavyPosition.y);
            Assert.That(lightScale, Is.GreaterThan(mediumScale));
            Assert.Greater(heavyScale, mediumScale);
            Assert.That(controller.ArmorDepth, Is.EqualTo(0.322f).Within(0.0001f));
            Assert.That(controller.ArmorScale, Is.EqualTo(1.452f).Within(0.0001f));
            Assert.That(controller.ArmorVerticalOffset, Is.EqualTo(0.25f).Within(0.0001f));
            Assert.That(controller.SkiUpperLift, Is.EqualTo(0.13f).Within(0.0001f));
            AssertActiveRig(controller.JetpackRoot, "Heavy");
        }

        [Test]
        public void TierPosturesAreMirroredCompactAndRoleComplete()
        {
            var set = Resources.Load<JetpackPostureSet>(
                "Data/Presentation/JetpackPostures");
            Assert.IsNotNull(set);
            foreach (JetpackArmorTier tier in System.Enum.GetValues(
                         typeof(JetpackArmorTier)))
            {
                Assert.IsTrue(set.TryGetTier(tier, out JetpackPostureSet.TierSet tierSet));
                Assert.IsTrue(set.TryGetPosture(
                    tier, JetpackPosture.Stowed, out JetpackPostureSet.Posture stowed));
                Assert.AreEqual(tierSet.roles.Length, stowed.pods.Length);
                for (int i = 0; i < stowed.pods.Length; i += 2)
                {
                    Vector3 left = stowed.pods[i].restRotation * Vector3.down;
                    Vector3 right = stowed.pods[i + 1].restRotation * Vector3.down;
                    Assert.Less(left.y, -0.5f, tier + " stowed left pod is not compact.");
                    Assert.That(left.x, Is.EqualTo(-right.x).Within(0.0001f));
                    Assert.That(left.y, Is.EqualTo(right.y).Within(0.0001f));
                    Assert.AreEqual(JetpackPodSide.Left, tierSet.roles[i].side);
                    Assert.AreEqual(JetpackPodSide.Right, tierSet.roles[i + 1].side);
                }
            }
        }

        [Test]
        public void SkiTopologyLeavesAuthorityOnLightAndMediumBack()
        {
            var set = Resources.Load<JetpackPostureSet>(
                "Data/Presentation/JetpackPostures");
            Assert.AreEqual(2, CountFunction(set, JetpackArmorTier.Light,
                JetpackPodFunction.BackAuthority));
            Assert.AreEqual(2, CountFunction(set, JetpackArmorTier.Light,
                JetpackPodFunction.SkiRotor));
            Assert.AreEqual(2, CountFunction(set, JetpackArmorTier.Medium,
                JetpackPodFunction.BackAuthority));
            Assert.AreEqual(2, CountFunction(set, JetpackArmorTier.Medium,
                JetpackPodFunction.SkiRotor));
            Assert.AreEqual(2, CountFunction(set, JetpackArmorTier.Heavy,
                JetpackPodFunction.InnerSkiRail));
        }

        [Test]
        public void ClanPaintWritesBothUrpAndArmorShaderProperties()
        {
            var controller = _player.GetComponent<JetpackVisualController>();
            var avatar = _player.GetComponent<PlayerAvatar>();
            ApplyTier(controller, "Medium");
            Renderer shell = FindMaterialRenderer(
                controller.JetpackRoot, "M_JetpackMediumArmor");
            Assert.IsNotNull(shell);
            var block = new MaterialPropertyBlock();
            avatar.team = Team.Beta;
            controller.RefreshTeamMaterials();
            shell.GetPropertyBlock(block);
            Color baseColor = block.GetColor("_BaseColor");
            Color paintColor = block.GetColor("_PaintColor");
            Assert.That(baseColor.r, Is.EqualTo(paintColor.r).Within(0.0001f));
            Assert.That(baseColor.g, Is.EqualTo(paintColor.g).Within(0.0001f));
            Assert.That(baseColor.b, Is.EqualTo(paintColor.b).Within(0.0001f));
        }

        [Test]
        public void SkiSurfaceFitClearsAllContactsAndClampsExtremeSlopes()
        {
            Vector3 rawNormal = Quaternion.AngleAxis(52f, Vector3.forward) *
                                Vector3.up;
            Vector3 normal = JetpackVisualController.ConstrainSurfaceNormal(
                rawNormal, 34f);
            Assert.That(Vector3.Angle(Vector3.up, normal),
                Is.EqualTo(34f).Within(0.01f));

            Vector3[] contacts =
            {
                new Vector3(-0.5f, 0.10f, 0f),
                new Vector3(0.5f, 0.45f, 0f),
                new Vector3(0f, 0.28f, 0.5f),
                new Vector3(0f, 0.25f, -0.5f),
            };
            Vector3 center = JetpackVisualController.FitSkiBoardCenter(
                new Vector3(0f, 0.2f, 0f), normal,
                contacts, contacts.Length, 0.10f);
            for (int i = 0; i < contacts.Length; i++)
                Assert.GreaterOrEqual(
                    Vector3.Dot(center - contacts[i], normal), 0.0999f,
                    "The fitted ski plane may not enter any sampled terrain point.");

            Vector3 alreadyClear = center + Vector3.up * 0.5f;
            Assert.That(JetpackVisualController.EnsureSkiBoardClearance(
                    alreadyClear, normal, contacts, contacts.Length, 0.10f),
                Is.EqualTo(alreadyClear),
                "Terrain suspension may descend smoothly but must correct upward instantly.");
        }

        [Test]
        public void SkiRecoveryPassesBehindBodyBeforeExactLatch()
        {
            Vector3 release = new Vector3(0f, 0.1f, 0f);
            Vector3 behind = new Vector3(0.18f, 0.9f, -0.72f);
            Vector3 latch = new Vector3(0.16f, 1.35f, -0.32f);
            Vector3 waypoint = JetpackVisualController.EvaluateSkiRecoveryPosition(
                release, behind, latch, 0.65f);
            Vector3 late = JetpackVisualController.EvaluateSkiRecoveryPosition(
                release, behind, latch, 0.80f);
            Vector3 seated = JetpackVisualController.EvaluateSkiRecoveryPosition(
                release, behind, latch, 1f);

            Assert.That(waypoint.z, Is.EqualTo(behind.z).Within(0.001f));
            Assert.Less(late.z, latch.z,
                "The recovery must stay behind the latch plane until final approach.");
            Assert.That(seated, Is.EqualTo(latch));
        }

        static void AssertTier(
            JetpackVisualController controller,
            string tier,
            int pods,
            int rotor,
            int actuators,
            int nozzles)
        {
            ApplyTier(controller, tier);
            Assert.AreEqual(tier, controller.ArmorTier);
            Assert.AreEqual(pods, controller.PodCount);
            Assert.AreEqual(rotor, controller.SkiRotorCount);
            Assert.AreEqual(actuators, controller.ActuatorCount);
            Assert.AreEqual(nozzles, controller.GroundWashCount);
            Assert.AreEqual(nozzles, controller.WingtipVortexCount);
            Assert.AreEqual(nozzles, controller.NozzleGlowCount);
            Assert.AreEqual(nozzles * 2,
                controller.JetpackRoot.GetComponentsInChildren<RibbonTrail>(false).Length);
            Assert.AreEqual(nozzles * 3,
                controller.JetpackRoot.GetComponentsInChildren<ParticleSystem>(false).Length);
            AssertActiveRig(controller.JetpackRoot, tier);
        }

        static void AssertTriangleBudget(
            JetpackVisualController controller,
            string tier,
            int minimum,
            int maximum,
            int actuatorBarrels)
        {
            ApplyTier(controller, tier);
            int triangles = 0;
            int barrels = 0;
            foreach (MeshFilter filter in controller.JetpackRoot
                         .GetComponentsInChildren<MeshFilter>(false))
            {
                if (filter.sharedMesh == null) continue;
                triangles += filter.sharedMesh.triangles.Length / 3;
                if (filter.name.Contains("ActuatorBarrel")) barrels++;
            }
            Assert.That(triangles, Is.InRange(minimum, maximum),
                tier + " exceeded its active silhouette budget.");
            Assert.AreEqual(actuatorBarrels, barrels);
        }

        static int CountFunction(
            JetpackPostureSet set,
            JetpackArmorTier tier,
            JetpackPodFunction function)
        {
            Assert.IsTrue(set.TryGetTier(tier, out JetpackPostureSet.TierSet value));
            int count = 0;
            foreach (JetpackPostureSet.PodRole role in value.roles)
                if (role.function == function) count++;
            return count;
        }

        static void AssertMap(Material material, string property)
        {
            Texture texture = material.GetTexture(property);
            Assert.IsNotNull(texture, material.name + " lacks " + property + ".");
        }

        static void ApplyTier(JetpackVisualController controller, string tier)
        {
            var armor = Resources.Load<ArmorDefinition>("Data/Armors/" + tier);
            Assert.IsNotNull(armor);
            controller.ApplyArmorProfile(armor);
        }

        static void AssertActiveRig(Transform root, string tier)
        {
            int active = 0;
            foreach (Transform child in root)
            {
                if (!child.name.StartsWith("JetRig_")) continue;
                if (!child.gameObject.activeSelf) continue;
                active++;
                Assert.AreEqual("JetRig_" + tier, child.name);
            }
            Assert.AreEqual(1, active);
        }

        static Renderer FindMaterialRenderer(Transform root, string material)
        {
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(false))
                if (renderer.sharedMaterial != null &&
                    renderer.sharedMaterial.name == material)
                    return renderer;
            return null;
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
