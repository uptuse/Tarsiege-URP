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
    }
}
