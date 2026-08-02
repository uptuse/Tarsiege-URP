using NUnit.Framework;
using Tarsiege.Networking;

namespace Tarsiege.Tests.Networking
{
    public sealed class B1ScenarioTimelineTests
    {
        [Test]
        public void TryAdvance_BeforeSharedStart_DoesNotStart()
        {
            var timeline = new B1ScenarioTimeline();

            Assert.That(timeline.TryAdvance(100d, 99.5d, out double elapsed), Is.False);
            Assert.That(elapsed, Is.EqualTo(-1d));
        }

        [Test]
        public void TryAdvance_RegressiveServerTime_NeverRegressesElapsedOrPhase()
        {
            var timeline = new B1ScenarioTimeline();

            Assert.That(timeline.TryAdvance(100d, 105.25d, out double first), Is.True);
            Assert.That(timeline.Phase, Is.EqualTo(B1ScenarioTimeline.CoursePhase));
            Assert.That(timeline.TryAdvance(100d, 104.25d, out double regressed), Is.True);

            Assert.That(regressed, Is.EqualTo(first));
            Assert.That(timeline.Phase, Is.EqualTo(B1ScenarioTimeline.CoursePhase));
        }

        [Test]
        public void TryAdvance_AcrossEveryBoundary_PhaseOnlyMovesForward()
        {
            var timeline = new B1ScenarioTimeline();
            double[] observations = { 100d, 105d, 130d, 150d, 129d, 104d };
            byte[] expected =
            {
                B1ScenarioTimeline.WarmupPhase,
                B1ScenarioTimeline.CoursePhase,
                B1ScenarioTimeline.CombatPhase,
                B1ScenarioTimeline.CompletePhase,
                B1ScenarioTimeline.CompletePhase,
                B1ScenarioTimeline.CompletePhase
            };

            for (int i = 0; i < observations.Length; i++)
            {
                Assert.That(timeline.TryAdvance(100d, observations[i], out _), Is.True);
                Assert.That(timeline.Phase, Is.EqualTo(expected[i]), "sample " + i);
            }
        }

        [Test]
        public void TryAdvance_NewAuthoritativeStart_ResetsTimeline()
        {
            var timeline = new B1ScenarioTimeline();
            Assert.That(timeline.TryAdvance(100d, 150d, out _), Is.True);
            Assert.That(timeline.Phase, Is.EqualTo(B1ScenarioTimeline.CompletePhase));

            Assert.That(timeline.TryAdvance(200d, 199d, out _), Is.False);
            Assert.That(timeline.TryAdvance(200d, 200d, out double elapsed), Is.True);
            Assert.That(elapsed, Is.Zero);
            Assert.That(timeline.Phase, Is.EqualTo(B1ScenarioTimeline.WarmupPhase));
        }

        [TestCase(0, 0, true)]
        [TestCase(0, 3, true)]
        [TestCase(1, 2, true)]
        [TestCase(2, 1, false)]
        [TestCase(3, 0, false)]
        [TestCase(3, 4, false)]
        public void IsMonotonicPhase_RejectsRegressionAndUnknownValues(
            byte committed, byte candidate, bool expected)
        {
            Assert.That(B1ScenarioTimeline.IsMonotonicPhase(committed, candidate),
                        Is.EqualTo(expected));
        }
    }
}
