using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class JetpackMotionTests
    {
        [Test]
        public void SpringDampConvergesAndUnderdampedResponseOvershoots()
        {
            float current = 0f;
            float velocity = 0f;
            float maximum = current;

            for (int i = 0; i < 300; i++)
            {
                current = MathsUtil.SpringDamp(
                    current, 1f, ref velocity, 4f, 0.55f, 1f / 60f);
                maximum = Mathf.Max(maximum, current);
            }

            Assert.Greater(maximum, 1.001f,
                "An underdamped spring must overshoot its target.");
            Assert.That(current, Is.EqualTo(1f).Within(0.001f));
            Assert.That(velocity, Is.EqualTo(0f).Within(0.001f));
        }

        [Test]
        public void SpringDampNeverProducesNaNOnOneSecondHitch()
        {
            float scalarVelocity = 250f;
            float scalar = MathsUtil.SpringDamp(
                -30f, 50f, ref scalarVelocity, 12f, 0.6f, 1f);

            Vector3 vectorVelocity = new Vector3(100f, -200f, 300f);
            Vector3 vector = MathsUtil.SpringDamp(
                new Vector3(-10f, 4f, 2f), new Vector3(9f, -3f, 7f),
                ref vectorVelocity, 12f, 0.6f, 1f);

            Vector3 angularVelocity = new Vector3(10f, -5f, 20f);
            Quaternion rotation = MathsUtil.SpringDamp(
                Quaternion.Euler(10f, 20f, 30f),
                Quaternion.Euler(-80f, 120f, 45f),
                ref angularVelocity, 12f, 0.6f, 1f);

            AssertFinite(scalar);
            AssertFinite(scalarVelocity);
            AssertFinite(vector);
            AssertFinite(vectorVelocity);
            AssertFinite(rotation);
            AssertFinite(angularVelocity);
        }

        [TestCase(120f)]
        [TestCase(110f)]
        [TestCase(100f)]
        public void MotionStateNormalizesSpeedToArmorCap(float speedCap)
        {
            var player = new GameObject("MotionStateTest");
            try
            {
                player.AddComponent<CharacterController>();
                var motor = player.AddComponent<PlayerMotor>();
                var armor = ScriptableObject.CreateInstance<ArmorDefinition>();
                armor.absoluteSpeedCap = speedCap;
                motor.armor = armor;
                motor.SetVelocity(Vector3.forward * (speedCap * 0.5f));

                var motion = player.AddComponent<JetpackMotionState>();
                motion.Configure(player.transform);
                motion.Sample(1f / 60f);

                Assert.That(motion.Current.speed01, Is.EqualTo(0.5f).Within(0.0001f));
                Object.DestroyImmediate(armor);
            }
            finally
            {
                Object.DestroyImmediate(player);
            }
        }

        static void AssertFinite(float value)
        {
            Assert.IsFalse(float.IsNaN(value) || float.IsInfinity(value));
        }

        static void AssertFinite(Vector3 value)
        {
            AssertFinite(value.x);
            AssertFinite(value.y);
            AssertFinite(value.z);
        }

        static void AssertFinite(Quaternion value)
        {
            AssertFinite(value.x);
            AssertFinite(value.y);
            AssertFinite(value.z);
            AssertFinite(value.w);
        }

        [Test]
        public void JetpackPostureSetLoadsFiveNormalizedTierPoses()
        {
            var set = Resources.Load<JetpackPostureSet>(
                "Data/Presentation/JetpackPostures");
            Assert.IsNotNull(set);
            Assert.AreEqual(3, set.Count);

            foreach (JetpackArmorTier tier in System.Enum.GetValues(
                         typeof(JetpackArmorTier)))
            {
                int expected = tier == JetpackArmorTier.Light ? 6 :
                               tier == JetpackArmorTier.Heavy ? 2 : 4;
                Assert.AreEqual(expected, set.GetPodCount(tier));
                foreach (JetpackPosture posture in System.Enum.GetValues(
                             typeof(JetpackPosture)))
                {
                    Assert.IsTrue(set.TryGetPosture(
                        tier, posture, out JetpackPostureSet.Posture entry));
                    Assert.AreEqual(expected, entry.pods.Length);
                    for (int i = 0; i < entry.pods.Length; i++)
                    {
                        Quaternion rotation = entry.pods[i].restRotation;
                        float magnitude = Mathf.Sqrt(
                            rotation.x * rotation.x + rotation.y * rotation.y +
                            rotation.z * rotation.z + rotation.w * rotation.w);
                        Assert.That(magnitude, Is.EqualTo(1f).Within(0.0001f));
                    }
                }
            }
        }

        [Test]
        public void ElasticXSoftKneeNeverExceedsHardMaximum()
        {
            Assert.AreEqual(
                JetpackPoleSolver.SoftKneeDegrees,
                JetpackPoleSolver.SoftCompressAngle(
                    JetpackPoleSolver.SoftKneeDegrees));

            float previous = 0f;
            for (int angle = 0; angle <= 720; angle++)
            {
                float compressed = JetpackPoleSolver.SoftCompressAngle(angle);
                Assert.GreaterOrEqual(compressed, previous);
                Assert.LessOrEqual(
                    compressed, JetpackPoleSolver.HardMaxDegrees + 0.0001f);
                previous = compressed;
            }
        }

        [Test]
        public void PoleDeploymentStaggersLowerPairAheadOfUpperPair()
        {
            var set = Resources.Load<JetpackPostureSet>(
                "Data/Presentation/JetpackPostures");
            Assert.IsNotNull(set);
            var root = new GameObject("PoleSolverTest");
            try
            {
                int count = set.GetPodCount(JetpackArmorTier.Medium);
                var pivots = new Transform[count];
                var rest = new Vector3[count];
                for (int i = 0; i < pivots.Length; i++)
                {
                    var pod = new GameObject("Pod" + i);
                    pod.transform.SetParent(root.transform, false);
                    pivots[i] = pod.transform;
                    pivots[i].localRotation =
                        set.GetPose(JetpackArmorTier.Medium,
                            JetpackPosture.Stowed, i).restRotation;
                }

                Quaternion[] stowed = new Quaternion[pivots.Length];
                for (int i = 0; i < pivots.Length; i++)
                    stowed[i] = pivots[i].localRotation;

                var solver = new JetpackPoleSolver();
                solver.Configure(root.transform, pivots, set, rest,
                    JetpackArmorTier.Medium);
                var snapshot = new JetpackMotionState.Snapshot
                {
                    posture = JetpackPosture.Armed,
                    postureBlend = 0f,
                    nozzleGroundProx = new float[4],
                };

                for (int frame = 0; frame < 3; frame++)
                    solver.Step(snapshot, 1f, frame * 0.02f, 0.02f);

                float upperProgress = 0f;
                float lowerProgress = 0f;
                for (int i = 0; i < pivots.Length; i++)
                {
                    Quaternion target = set.GetPose(
                        JetpackArmorTier.Medium, JetpackPosture.Armed, i).restRotation;
                    float total = Quaternion.Angle(stowed[i], target);
                    float progress = total > .001f
                        ? Quaternion.Angle(stowed[i], pivots[i].localRotation) / total
                        : 1f;
                    if (i < 2) upperProgress += progress;
                    else lowerProgress += progress;
                }
                Assert.Greater(lowerProgress, upperProgress + 0.005f,
                    "Lower pair should lead as a normalized share of its accepted travel.");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PoleSolverTransitionsEveryPostureAtTwoFourAndSixPods()
        {
            var set = Resources.Load<JetpackPostureSet>(
                "Data/Presentation/JetpackPostures");
            Assert.IsNotNull(set);
            foreach (JetpackArmorTier tier in System.Enum.GetValues(
                         typeof(JetpackArmorTier)))
            {
                var root = new GameObject("VariablePoleSolver_" + tier);
                try
                {
                    int count = set.GetPodCount(tier);
                    var pivots = new Transform[count];
                    var rest = new Vector3[count];
                    for (int i = 0; i < count; i++)
                    {
                        var pod = new GameObject(tier + "Pod" + i);
                        pod.transform.SetParent(root.transform, false);
                        pivots[i] = pod.transform;
                        pivots[i].localRotation = set.GetPose(
                            tier, JetpackPosture.Stowed, i).restRotation;
                    }
                    var solver = new JetpackPoleSolver();
                    solver.Configure(root.transform, pivots, set, rest, tier);
                    foreach (JetpackPosture posture in System.Enum.GetValues(
                                 typeof(JetpackPosture)))
                    {
                        var snapshot = new JetpackMotionState.Snapshot
                        {
                            posture = posture,
                            postureBlend = 1f,
                            nozzleGroundProx = new float[count],
                        };
                        for (int frame = 0; frame < 40; frame++)
                            solver.Step(snapshot, 1f, frame / 60f, 1f / 60f);
                        for (int i = 0; i < count; i++)
                        {
                            AssertFinite(pivots[i].localPosition);
                            AssertFinite(pivots[i].localRotation);
                            Assert.LessOrEqual(
                                pivots[i].localPosition.magnitude,
                                JetpackPoleSolver.MaxSocketTravel * 2f + 0.001f);
                        }
                    }
                }
                finally
                {
                    Object.DestroyImmediate(root);
                }
            }
        }

        [Test]
        public void AirborneBallSocketsReactInRotationAndTranslation()
        {
            var set = Resources.Load<JetpackPostureSet>(
                "Data/Presentation/JetpackPostures");
            Assert.IsNotNull(set);
            var groundedRoot = new GameObject("GroundedJetpackPhysics");
            var airborneRoot = new GameObject("AirborneJetpackPhysics");
            try
            {
                Quaternion groundedRotation = SolvePhysicsResponse(
                    groundedRoot.transform, set, true, out Vector3 groundedPosition);
                Quaternion airborneRotation = SolvePhysicsResponse(
                    airborneRoot.transform, set, false, out Vector3 airbornePosition);

                Assert.Greater(Quaternion.Angle(groundedRotation, airborneRotation), 2f,
                    "Airborne inertial deflection should remain visible over thrust aim.");
                Assert.Greater((airbornePosition - groundedPosition).magnitude, 0.001f,
                    "The ball socket should translate under airborne load as well as rotate.");
                Assert.LessOrEqual(
                    airbornePosition.magnitude,
                    JetpackPoleSolver.MaxSocketTravel * 2f + 0.001f);
            }
            finally
            {
                Object.DestroyImmediate(groundedRoot);
                Object.DestroyImmediate(airborneRoot);
            }
        }

        static Quaternion SolvePhysicsResponse(
            Transform root,
            JetpackPostureSet set,
            bool grounded,
            out Vector3 position)
        {
            int count = set.GetPodCount(JetpackArmorTier.Medium);
            var pivots = new Transform[count];
            var rest = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                var pod = new GameObject("PhysicsPod" + i);
                pod.transform.SetParent(root, false);
                pivots[i] = pod.transform;
                pivots[i].localRotation = set.GetPose(
                    JetpackArmorTier.Medium,
                    JetpackPosture.Armed, i).restRotation;
            }

            var solver = new JetpackPoleSolver();
            solver.Configure(root, pivots, set, rest, JetpackArmorTier.Medium);
            var snapshot = new JetpackMotionState.Snapshot
            {
                posture = JetpackPosture.Armed,
                postureBlend = 1f,
                grounded = grounded,
                localAccel = new Vector3(25f, -12f, 35f),
                localVelocity = new Vector3(18f, 7f, 28f),
                jerk = new Vector3(70f, -20f, 45f),
                speed01 = 0.75f,
                nozzleGroundProx = new float[count],
            };
            for (int frame = 0; frame < 90; frame++)
                solver.Step(snapshot, 1f, frame / 60f, 1f / 60f);
            position = pivots[0].localPosition;
            return pivots[0].localRotation;
        }
    }
}
