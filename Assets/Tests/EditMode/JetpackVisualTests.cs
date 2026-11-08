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
            Assert.That(controller.MaxRibbonDistance, Is.EqualTo(180f).Within(0.001f));
            Assert.IsNotNull(controller.WakeProfile,
                "Forged Player must own the canonical Wake presentation profile.");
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
            // Count the active LOD0 silhouette plus the dynamically scaled actuator
            // rods. LODGroup stores all three meshes in the prefab, but Unity renders
            // only one; summing all three produced a fictitious frame cost and drove
            // the failed exporter to decimate the approved near silhouette.
            // 2026-08-24 formed-nozzle pass added the lip/bell/petal engines and
            // emissive throats; 2026-08-26 hardware pass added knurled socket
            // collars, key bolts, and the utility conduit (three-tone submesh
            // split costs no triangles). Measured 10956/11116/6260 at LOD0.
            AssertTriangleBudget(controller, "Light", 10300, 11700, 8);
            AssertTriangleBudget(controller, "Medium", 10500, 11900, 8);
            AssertTriangleBudget(controller, "Heavy", 5800, 6900, 4);
        }

        [Test]
        public void TierArmorUsesTheVisibleArmorFamilyProjectedPbrSurfaceStack()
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
                Assert.AreEqual("Tarsiege/WeaponFamily", material.shader.name,
                    "Production hardware must use the same projected PBR family as the visible armor kit.");
                Assert.IsTrue(material.enableInstancing);
                AssertMap(material, "_BaseMap");
                AssertMap(material, "_NormalMap");
                AssertMap(material, "_MaskMap");
            }
        }

        [Test]
        public void IntegratedMountsAreThinClassSpecificFormedBackplates()
        {
            var controller = _player.GetComponent<JetpackVisualController>();
            AssertMountBounds(controller, "Light",
                new Vector2(.28f, .34f), .275f, .035f);
            AssertMountBounds(controller, "Medium",
                new Vector2(.35f, .41f), .320f, .045f);
            AssertMountBounds(controller, "Heavy",
                new Vector2(.48f, .55f), .380f, .060f);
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

            // 1.442 base + the 3P-prominence vertical offsets (0.25/0.27/0.30):
            // pods must crest the shoulder line from the chase cam. See the fit
            // comments in JetpackVisualController.
            Assert.That(lightPosition.y, Is.EqualTo(1.562f).Within(0.002f));
            Assert.That(mediumPosition.y, Is.EqualTo(1.582f).Within(0.002f));
            Assert.That(heavyPosition.y, Is.EqualTo(1.612f).Within(0.002f));
            // The pack's WORLD scale is the contract: the mechanism is held at
            // its 3P-prominence size while the 0.01 FBX armature scale is
            // cancelled.
            Assert.That(lightScale, Is.EqualTo(1.75f).Within(0.02f));
            Assert.That(mediumScale, Is.EqualTo(1.75f).Within(0.02f));
            Assert.That(heavyScale, Is.EqualTo(1.65f).Within(0.02f));
            // Same-tier re-apply (respawn, re-picking the same armor) must not
            // compound the scale correction.
            ApplyTier(controller, "Heavy");
            Assert.That(controller.JetpackRoot.lossyScale.x,
                Is.EqualTo(1.65f).Within(0.02f));
            Assert.That(controller.ArmorDepth, Is.EqualTo(0.440f).Within(0.0001f));
            Assert.That(controller.ArmorScale, Is.EqualTo(1.65f).Within(0.0001f));
            Assert.That(controller.ArmorVerticalOffset, Is.EqualTo(0.170f).Within(0.0001f));
            Assert.That(controller.SkiUpperLift, Is.EqualTo(0.13f).Within(0.0001f));
            AssertActiveRig(controller.JetpackRoot, "Heavy");
        }

[Test]
        public void EveryVisibleStreamIsMountedAtItsPhysicalNozzle()
        {
            var controller = _player.GetComponent<JetpackVisualController>();
            string[] tiers = { "Light", "Medium", "Heavy" };
            int[] expectedMainStreams = { 4, 4, 2 };

            for (int tierIndex = 0; tierIndex < tiers.Length; tierIndex++)
            {
                ApplyTier(controller, tiers[tierIndex]);
                RibbonTrail[] all = controller.JetpackRoot
                    .GetComponentsInChildren<RibbonTrail>(false);
                var main = new System.Collections.Generic.List<RibbonTrail>();
                foreach (RibbonTrail stream in all)
                    if (stream != null && !stream.VortexMode) main.Add(stream);

                Assert.AreEqual(expectedMainStreams[tierIndex], main.Count,
                    tiers[tierIndex] + " must expose one visible stream per exhaust.");
                foreach (RibbonTrail stream in main)
                {
                    Assert.IsNotNull(stream.transform.parent);
                    StringAssert.StartsWith("JetEmitter_",
                        stream.transform.parent.name);
                    Assert.That(stream.transform.localPosition,
                        Is.EqualTo(Vector3.zero));
                    Assert.That(Quaternion.Angle(
                        stream.transform.localRotation, Quaternion.identity),
                        Is.LessThan(0.001f));
                    Assert.That(stream.transform.localScale,
                        Is.EqualTo(Vector3.one));
                }
            }

            ApplyTier(controller, "Medium");
            RibbonTrail displaced = null;
            foreach (RibbonTrail stream in controller.JetpackRoot
                         .GetComponentsInChildren<RibbonTrail>(false))
                if (!stream.VortexMode)
                {
                    displaced = stream;
                    break;
                }
            Assert.IsNotNull(displaced);
            displaced.transform.SetParent(controller.JetpackRoot, true);
            ApplyTier(controller, "Medium");
            StringAssert.StartsWith("JetEmitter_", displaced.transform.parent.name);
            Assert.That(displaced.transform.localPosition, Is.EqualTo(Vector3.zero));
        }

[Test]
        public void FiringHardwareShowsEveryNozzleStreamBeforeWakeSpeed()
        {
            var controller = _player.GetComponent<JetpackVisualController>();
            ApplyTier(controller, "Medium");

            var motionField = typeof(JetpackVisualController).GetField(
                "motionState",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic);
            var emissionMethod = typeof(JetpackVisualController).GetMethod(
                "SetEmission",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic);
            Assert.IsNotNull(motionField);
            Assert.IsNotNull(emissionMethod);
            object originalMotion = motionField.GetValue(controller);

            try
            {
                // With no motion snapshot, speed is zero. Hardware thrust must still
                // make all four physical exhaust streams visible immediately.
                motionField.SetValue(controller, null);
                emissionMethod.Invoke(controller, new object[] { true, true });

                int visible = 0;
                foreach (RibbonTrail stream in controller.JetpackRoot
                             .GetComponentsInChildren<RibbonTrail>(false))
                    if (!stream.VortexMode && stream.Emitting) visible++;
                Assert.AreEqual(4, visible,
                    "Low-speed thrust must be visible at every Medium exhaust port.");
            }
            finally
            {
                motionField.SetValue(controller, originalMotion);
            }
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
        public void ClanPaintMatchesApprovedArmorAndKeepsCompatibilityChannels()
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
            Color secondary = block.GetColor("_SecondaryPaintColor");
            Color marking = block.GetColor("_MarkingColor");
            var profile = Resources.Load<ArtDirectionProfile>(
                "Data/Presentation/ArtDirection");
            AssertColorClose(baseColor, new Color(.40f, .075f, .020f, 1f));
            Assert.Greater(Vector4.Distance(baseColor, paintColor), .05f,
                "Approved armor color and legacy masked paint remain separate roles.");
            Assert.Less(paintColor.r, 0.5f,
                "The broad field channel should remain a restrained burnt-umber mix.");
            AssertColorClose(secondary, profile.ArmorSecondary(Team.Beta));
            AssertColorClose(marking, profile.ArmorMarking(Team.Beta));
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
                if (filter.name.Contains("_LOD") &&
                    !filter.name.EndsWith("_LOD0", System.StringComparison.Ordinal))
                    continue;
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

        static void AssertMountBounds(
            JetpackVisualController controller, string tier,
            Vector2 widthRange, float maxHeight, float maxDepth)
        {
            Transform rig = FindDeep(controller.JetpackRoot, "JetRig_" + tier);
            Assert.IsNotNull(rig, "Missing " + tier + " production rig.");
            Transform mount = FindDeep(rig, "BaseArmor_LOD0");
            Assert.IsNotNull(mount, "Missing " + tier + " integrated mount.");
            MeshFilter filter = mount.GetComponent<MeshFilter>();
            Assert.IsNotNull(filter);
            Vector3 size = filter.sharedMesh.bounds.size;
            Assert.That(size.x, Is.InRange(widthRange.x, widthRange.y),
                tier + " mount width lost its class silhouette.");
            Assert.LessOrEqual(size.y, maxHeight,
                tier + " mount has regressed into a tall back slab.");
            Assert.LessOrEqual(size.z, maxDepth,
                tier + " mount has regressed into a thick back slab.");
            Assert.AreEqual(1, filter.sharedMesh.subMeshCount,
                tier + " formed skin should be one continuous material region.");

            Transform functional = FindDeep(rig, "BaseRest_LOD0");
            Assert.IsNotNull(functional);
            Assert.Less(functional.localScale.z, 0.85f,
                tier + " functional base hardware should remain fitted to the back.");
        }

        static void AssertColorClose(Color actual, Color expected)
        {
            Assert.That(actual.r, Is.EqualTo(expected.r).Within(0.0001f));
            Assert.That(actual.g, Is.EqualTo(expected.g).Within(0.0001f));
            Assert.That(actual.b, Is.EqualTo(expected.b).Within(0.0001f));
            Assert.That(actual.a, Is.EqualTo(expected.a).Within(0.0001f));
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
