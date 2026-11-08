using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class RibbonTrailTests
    {
        const BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic;

        [Test]
        public void ValueNoiseIsDeterministicAndAnalyticDerivativeMatchesFiniteDifference()
        {
            Vector3 p = new Vector3(1.234f, -5.678f, 9.1011f);
            NoiseUtil.Sample sample = NoiseUtil.ValueWithDerivative(p, 42u);
            Assert.AreEqual(sample.value, NoiseUtil.Value3D(p, 42u));
            Assert.AreNotEqual(sample.value, NoiseUtil.Value3D(p, 43u));

            const float epsilon = 0.001f;
            Vector3 finite = new Vector3(
                (NoiseUtil.Value3D(p + Vector3.right * epsilon, 42u) -
                 NoiseUtil.Value3D(p - Vector3.right * epsilon, 42u)) / (2f * epsilon),
                (NoiseUtil.Value3D(p + Vector3.up * epsilon, 42u) -
                 NoiseUtil.Value3D(p - Vector3.up * epsilon, 42u)) / (2f * epsilon),
                (NoiseUtil.Value3D(p + Vector3.forward * epsilon, 42u) -
                 NoiseUtil.Value3D(p - Vector3.forward * epsilon, 42u)) / (2f * epsilon));
            Assert.That(Vector3.Distance(sample.derivative, finite), Is.LessThan(0.003f));
        }

        [Test]
        public void CurlFieldIsNumericallyDivergenceFree()
        {
            Vector3 p = new Vector3(3.14f, 2.72f, -1.41f);
            const float epsilon = 0.002f;
            float divergence =
                (NoiseUtil.CurlNoise(p + Vector3.right * epsilon, 9u).x -
                 NoiseUtil.CurlNoise(p - Vector3.right * epsilon, 9u).x +
                 NoiseUtil.CurlNoise(p + Vector3.up * epsilon, 9u).y -
                 NoiseUtil.CurlNoise(p - Vector3.up * epsilon, 9u).y +
                 NoiseUtil.CurlNoise(p + Vector3.forward * epsilon, 9u).z -
                 NoiseUtil.CurlNoise(p - Vector3.forward * epsilon, 9u).z) /
                (2f * epsilon);
            Assert.That(Mathf.Abs(divergence), Is.LessThan(0.02f));
        }

        [Test]
        public void CoreAndEnvelopeShareCentersAndRecolorLiveWithSpeed()
        {
            var root = new GameObject("RibbonTest");
            try
            {
                root.transform.position = new Vector3(3f, 2f, -4f);
                root.transform.rotation = Quaternion.Euler(17f, 38f, -11f);
                root.transform.localScale = new Vector3(0.8f, 1.2f, 0.9f);
                var envelopeFilter = root.AddComponent<MeshFilter>();
                var envelopeRenderer = root.AddComponent<MeshRenderer>();
                var coreObject = new GameObject("Core");
                coreObject.transform.SetParent(root.transform, false);
                var coreFilter = coreObject.AddComponent<MeshFilter>();
                var coreRenderer = coreObject.AddComponent<MeshRenderer>();
                var ribbon = root.AddComponent<RibbonTrail>();
                ribbon.Configure(
                    envelopeFilter, envelopeRenderer, coreFilter, coreRenderer);
                ribbon.ConfigureMainExhaust();
                // Displacement off: this test pins the raw spine->mesh pipeline
                // (registration, subdivision, colors); turbulence has its own test.
                SetFloat(ribbon, "turbulenceAmplitude", 0f);
                SetFloat(ribbon, "swayAmplitude", 0f);
                // Pinned so the retirement step below expires exactly one point
                // whatever the shipped trail length is tuned to.
                SetFloat(ribbon, "lifetime", 5f);

                Invoke(ribbon, "EnsureMeshes");
                ribbon.SetTeamColor(new Color(0.05f, 4.5f, 6f));
                ribbon.SetMotion(0f, Vector3.zero);
                Vector3[] points =
                {
                    root.transform.TransformPoint(new Vector3(0f, 0f, 0f)),
                    root.transform.TransformPoint(new Vector3(0f, 0f, 0.5f)),
                    root.transform.TransformPoint(new Vector3(0.2f, 0.1f, 1f)),
                };
                Invoke(ribbon, "Append", points[0], 0f);
                Invoke(ribbon, "Append", points[1], 1f);
                Invoke(ribbon, "Append", points[2], 2f);
                Invoke(ribbon, "BuildMeshes", 2f);

                Vector3[] envelope = ribbon.EnvelopeMesh.vertices;
                Vector3[] core = ribbon.CoreMesh.vertices;
                int renderedPointCount =
                    (points.Length - 1) * ribbon.CurveSubdivisions + 1;
                Assert.AreEqual(renderedPointCount * 2, envelope.Length);
                Assert.AreEqual(envelope.Length, core.Length);
                for (int i = 0; i < envelope.Length; i += 2)
                {
                    Vector3 envelopeCenter =
                        (envelope[i] + envelope[i + 1]) * 0.5f;
                    Vector3 coreCenter = (core[i] + core[i + 1]) * 0.5f;
                    Assert.That(Vector3.Distance(envelopeCenter, coreCenter),
                        Is.LessThan(0.00001f));
                }
                for (int pointIndex = 0; pointIndex < points.Length; pointIndex++)
                {
                    int vertex = pointIndex == points.Length - 1
                        ? envelope.Length - 2
                        : pointIndex * ribbon.CurveSubdivisions * 2;
                    Vector3 center =
                        (envelope[vertex] + envelope[vertex + 1]) * 0.5f;
                    Assert.That(Vector3.Distance(
                        root.transform.TransformPoint(center), points[pointIndex]),
                        Is.LessThan(0.0001f),
                        "World-space point was transformed by the emitter twice.");
                }

                float maxCornerAngle = 0f;
                Vector3 previousDirection = Vector3.zero;
                for (int i = 2; i < envelope.Length; i += 2)
                {
                    Vector3 previousCenter =
                        (envelope[i - 2] + envelope[i - 1]) * 0.5f;
                    Vector3 center = (envelope[i] + envelope[i + 1]) * 0.5f;
                    Vector3 direction = (center - previousCenter).normalized;
                    if (previousDirection.sqrMagnitude > 0f)
                        maxCornerAngle = Mathf.Max(maxCornerAngle,
                            Vector3.Angle(previousDirection, direction));
                    previousDirection = direction;
                }
                Assert.That(maxCornerAngle, Is.LessThan(8f),
                    "Rendered ribbon contains a visible polyline corner.");

                Color[] lowSpeed = ribbon.EnvelopeMesh.colors;
                Assert.That(ColorDistance(lowSpeed[0], lowSpeed[lowSpeed.Length - 2]),
                    Is.LessThan(0.001f));
                ribbon.SetMotion(1f, Vector3.zero);
                Invoke(ribbon, "BuildMeshes", 4.25f);
                Color[] highSpeed = ribbon.EnvelopeMesh.colors;
                Assert.That(ColorDistance(highSpeed[0], highSpeed[1]), Is.GreaterThan(0.01f));
                Assert.That(ColorDistance(
                    highSpeed[0], highSpeed[highSpeed.Length - 2]), Is.GreaterThan(0.05f));
                Assert.Greater(ribbon.EnvelopeMesh.bounds.size.magnitude, 0.9f);

                // Expiring the oldest point shrinks every vertex channel and the
                // retained triangle buffer coherently (Unity validates this order).
                Invoke(ribbon, "RetireExpired", 5.5f);
                Invoke(ribbon, "BuildMeshes", 5.5f);
                int remainingVertexCount = (ribbon.CurveSubdivisions + 1) * 2;
                Assert.AreEqual(remainingVertexCount, ribbon.EnvelopeMesh.vertexCount);
                Assert.AreEqual(remainingVertexCount, ribbon.CoreMesh.vertexCount);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void EmitsAlongFlatRearwardHeadingWithWiderLayersAndNoUpwardBias()
        {
            var root = new GameObject("RibbonHeadingTest");
            try
            {
                root.transform.rotation = Quaternion.Euler(23f, -41f, 17f);
                var envelopeFilter = root.AddComponent<MeshFilter>();
                var envelopeRenderer = root.AddComponent<MeshRenderer>();
                var coreObject = new GameObject("Core");
                coreObject.transform.SetParent(root.transform, false);
                var coreFilter = coreObject.AddComponent<MeshFilter>();
                var coreRenderer = coreObject.AddComponent<MeshRenderer>();
                var ribbon = root.AddComponent<RibbonTrail>();
                ribbon.Configure(
                    envelopeFilter, envelopeRenderer, coreFilter, coreRenderer);
                ribbon.ConfigureMainExhaust();

                Vector3 inheritedVelocity = new Vector3(2f, -3f, 5f);
                Vector3 flatRearward = new Vector3(-0.6f, 0f, -0.8f);
                ribbon.SetMotion(0.5f, inheritedVelocity, flatRearward);
                Invoke(ribbon, "EnsureMeshes");
                Invoke(ribbon, "Append", root.transform.position, 0f);

                var points = (RibbonTrail.Point[])typeof(RibbonTrail)
                    .GetField("_points", PrivateInstance).GetValue(ribbon);
                Vector3 nozzleRelativeVelocity = points[0].emitVelocity;
                Assert.That(nozzleRelativeVelocity.magnitude,
                    Is.EqualTo(ribbon.ExhaustSpeed).Within(0.0001f));
                Assert.That(Vector3.Angle(
                    flatRearward, nozzleRelativeVelocity),
                    Is.EqualTo(0f).Within(0.001f));
                Assert.That(nozzleRelativeVelocity.y, Is.EqualTo(0f).Within(0.0001f));
                Assert.That(ribbon.Buoyancy, Is.EqualTo(0f).Within(0.0001f));
                Assert.That(ribbon.Lifetime, Is.EqualTo(4.8f).Within(0.0001f));
                Assert.That(ribbon.EnvelopeWidth, Is.EqualTo(1.15f).Within(0.0001f));
                Assert.That(ribbon.CoreWidth, Is.EqualTo(0.18f).Within(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void MainWakePairsUseOpposedHelixPhasesForFourFourTwoRigs()
        {
            var expected = new[]
            {
                ("RibbonTrail_UL", 0f),
                ("RibbonTrail_UR", 180f),
                ("RibbonTrail_LL", 90f),
                ("RibbonTrail_LR", 270f),
                ("RibbonTrail_L", 0f),
                ("RibbonTrail_R", 180f),
            };
            foreach (var row in expected)
            {
                var root = new GameObject(row.Item1);
                try
                {
                    var ribbon = root.AddComponent<RibbonTrail>();
                    ribbon.ConfigureMainExhaust();
                    Assert.That(ribbon.BraidPhaseDegrees,
                        Is.EqualTo(row.Item2).Within(0.001f), row.Item1);
                    Assert.That(ribbon.Lifetime, Is.GreaterThanOrEqualTo(4.5f),
                        row.Item1 + " must retain the approved long Wake.");
                }
                finally
                {
                    Object.DestroyImmediate(root);
                }
            }
        }

        /// <summary>
        /// The trail must trail. A climbing player is decelerating every frame
        /// (gravity), and the earlier model advected live points by the emitter's
        /// current velocity — so the tail outran the head and the streams drew
        /// upward, ahead of a player flying up. Exhaust speed is zeroed here to
        /// isolate the inherited carrier, which is the term that inverted.
        /// </summary>
        [Test]
        public void ExhaustFallsBehindAClimbingEmitterInsteadOfLeadingIt()
        {
            var root = new GameObject("RibbonClimbTest");
            try
            {
                var envelopeFilter = root.AddComponent<MeshFilter>();
                var envelopeRenderer = root.AddComponent<MeshRenderer>();
                var coreObject = new GameObject("Core");
                coreObject.transform.SetParent(root.transform, false);
                var coreFilter = coreObject.AddComponent<MeshFilter>();
                var coreRenderer = coreObject.AddComponent<MeshRenderer>();
                var ribbon = root.AddComponent<RibbonTrail>();
                ribbon.Configure(
                    envelopeFilter, envelopeRenderer, coreFilter, coreRenderer);
                SetFloat(ribbon, "exhaustSpeed", 0f);
                Invoke(ribbon, "EnsureMeshes");

                Vector3 position = new Vector3(0f, 60f, 0f);
                Vector3 velocity = new Vector3(0f, 32f, 0f);
                const float dt = 1f / 60f;
                for (int step = 0; step < 90; step++)
                {
                    float now = step * dt;
                    ribbon.SetMotion(0.5f, velocity, Vector3.down);
                    Invoke(ribbon, "RetireExpired", now);
                    Invoke(ribbon, "Advect", now, dt);
                    Invoke(ribbon, "Append", position, now);
                    velocity.y -= 9.81f * dt;
                    position += velocity * dt;
                }

                Assert.Greater(ribbon.LivePointCount, 2);
                var points = (RibbonTrail.Point[])typeof(RibbonTrail)
                    .GetField("_points", PrivateInstance).GetValue(ribbon);
                float lowest = float.PositiveInfinity;
                foreach (RibbonTrail.Point point in points)
                {
                    if (point.birthTime <= 0f && point.worldPos == Vector3.zero)
                        continue;
                    Assert.LessOrEqual(point.worldPos.y, position.y + 0.001f,
                        "A live point overtook the climbing nozzle: the stream is " +
                        "leading the player instead of trailing.");
                    lowest = Mathf.Min(lowest, point.worldPos.y);
                }
                Assert.Less(lowest, position.y - 5f,
                    "The tail is glued to the nozzle — it must lag in world space.");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TurbulenceDisplacementIsBoundedSmoothAndDeterministic()
        {
            var root = new GameObject("RibbonTurbulenceTest");
            try
            {
                var envelopeFilter = root.AddComponent<MeshFilter>();
                var envelopeRenderer = root.AddComponent<MeshRenderer>();
                var coreObject = new GameObject("Core");
                coreObject.transform.SetParent(root.transform, false);
                var coreFilter = coreObject.AddComponent<MeshFilter>();
                var coreRenderer = coreObject.AddComponent<MeshRenderer>();
                var ribbon = root.AddComponent<RibbonTrail>();
                ribbon.Configure(
                    envelopeFilter, envelopeRenderer, coreFilter, coreRenderer, 7u);
                ribbon.ConfigureMainExhaust();

                Invoke(ribbon, "EnsureMeshes");
                ribbon.SetMotion(0f, Vector3.zero, Vector3.forward);
                // Straight spine along +Z, high above any scene ground colliders.
                for (int i = 0; i < 9; i++)
                    Invoke(ribbon, "Append",
                        new Vector3(0f, 40f, i * 0.5f), i * 0.45f);
                Invoke(ribbon, "BuildMeshes", 4.05f);

                float bound = GetFloat(ribbon, "turbulenceAmplitude") +
                              GetFloat(ribbon, "swayAmplitude") + 0.05f;
                Vector3[] envelope = ribbon.EnvelopeMesh.vertices;
                float maxLateral = 0f;
                for (int i = 0; i < envelope.Length; i += 2)
                {
                    Vector3 center = (envelope[i] + envelope[i + 1]) * 0.5f;
                    Vector2 lateral = new Vector2(center.x, center.y - 40f);
                    maxLateral = Mathf.Max(maxLateral, lateral.magnitude);
                }
                Assert.That(maxLateral, Is.LessThan(bound),
                    "Displacement must stay inside its amplitude bound.");
                Assert.That(maxLateral, Is.GreaterThan(0.02f),
                    "Turbulence displacement is not being applied at all.");

                float maxCornerAngle = 0f;
                Vector3 previousDirection = Vector3.zero;
                for (int i = 2; i < envelope.Length; i += 2)
                {
                    Vector3 previousCenter =
                        (envelope[i - 2] + envelope[i - 1]) * 0.5f;
                    Vector3 center = (envelope[i] + envelope[i + 1]) * 0.5f;
                    Vector3 direction = (center - previousCenter).normalized;
                    if (previousDirection.sqrMagnitude > 0f)
                        maxCornerAngle = Mathf.Max(maxCornerAngle,
                            Vector3.Angle(previousDirection, direction));
                    previousDirection = direction;
                }
                Assert.That(maxCornerAngle, Is.LessThan(12f),
                    "Displaced ribbon contains a visible polyline corner.");

                Invoke(ribbon, "BuildMeshes", 4.05f);
                Vector3[] second = ribbon.EnvelopeMesh.vertices;
                for (int i = 0; i < envelope.Length; i++)
                    Assert.That(Vector3.Distance(envelope[i], second[i]),
                        Is.LessThan(0.00001f),
                        "Displacement must be deterministic at a fixed time.");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        static void Invoke(object target, string method, params object[] arguments)
        {
            MethodInfo info = target.GetType().GetMethod(method, PrivateInstance);
            Assert.IsNotNull(info, "Missing test target method " + method);
            info.Invoke(target, arguments);
        }

        static void SetFloat(object target, string field, float value)
        {
            FieldInfo info = target.GetType().GetField(field, PrivateInstance);
            Assert.IsNotNull(info, "Missing test target field " + field);
            info.SetValue(target, value);
        }

        static float GetFloat(object target, string field)
        {
            FieldInfo info = target.GetType().GetField(field, PrivateInstance);
            Assert.IsNotNull(info, "Missing test target field " + field);
            return (float)info.GetValue(target);
        }

        static float ColorDistance(Color a, Color b)
        {
            Vector3 av = new Vector3(a.r, a.g, a.b);
            Vector3 bv = new Vector3(b.r, b.g, b.b);
            return Vector3.Distance(av, bv);
        }
    }
}
