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
        public void JetpackPostureSetLoadsFiveNormalizedFourPodPoses()
        {
            var set = Resources.Load<JetpackPostureSet>(
                "Data/Presentation/JetpackPostures");
            Assert.IsNotNull(set);
            Assert.AreEqual(JetpackPostureSet.PostureCount, set.Count);

            foreach (JetpackPosture posture in System.Enum.GetValues(
                         typeof(JetpackPosture)))
            {
                Assert.IsTrue(set.TryGetPosture(
                    posture, out JetpackPostureSet.Posture entry));
                Assert.AreEqual(JetpackPostureSet.PodCount, entry.pods.Length);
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
                var pivots = new Transform[JetpackPostureSet.PodCount];
                var rest = new Vector3[JetpackPostureSet.PodCount];
                for (int i = 0; i < pivots.Length; i++)
                {
                    var pod = new GameObject("Pod" + i);
                    pod.transform.SetParent(root.transform, false);
                    pivots[i] = pod.transform;
                    pivots[i].localRotation =
                        set.GetPose(JetpackPosture.Stowed, i).restRotation;
                }

                Quaternion[] stowed = new Quaternion[pivots.Length];
                for (int i = 0; i < pivots.Length; i++)
                    stowed[i] = pivots[i].localRotation;

                var solver = new JetpackPoleSolver();
                solver.Configure(root.transform, pivots, set, rest);
                var snapshot = new JetpackMotionState.Snapshot
                {
                    posture = JetpackPosture.Armed,
                    postureBlend = 0f,
                    nozzleGroundProx = new float[4],
                };

                for (int frame = 0; frame < 3; frame++)
                    solver.Step(snapshot, 1f, frame * 0.02f, 0.02f);

                float upperTravel =
                    Quaternion.Angle(stowed[0], pivots[0].localRotation) +
                    Quaternion.Angle(stowed[1], pivots[1].localRotation);
                float lowerTravel =
                    Quaternion.Angle(stowed[2], pivots[2].localRotation) +
                    Quaternion.Angle(stowed[3], pivots[3].localRotation);
                Assert.Greater(lowerTravel, upperTravel + 0.5f,
                    "Lower pair should visibly lead the delayed upper pair.");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
