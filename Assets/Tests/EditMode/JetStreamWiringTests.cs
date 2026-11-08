using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class JetStreamWiringTests
    {
        const string PlayerPath = "Assets/Resources/Prefabs/Player/Player.prefab";
        static readonly BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic;

        [Test]
        public void EveryArmorRigOwnsExactlyOneCompleteStreamSetPerPhysicalEmitter()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            Assert.That(prefab, Is.Not.Null, "Production Player prefab missing.");
            JetpackVisualController controller =
                prefab.GetComponent<JetpackVisualController>();
            Assert.That(controller, Is.Not.Null);
            var rigs = (JetpackRigBinding[])typeof(JetpackVisualController)
                .GetField("armorRigs", PrivateInstance).GetValue(controller);
            Assert.That(rigs, Is.Not.Null);

            foreach (JetpackArmorTier tier in Enum.GetValues(typeof(JetpackArmorTier)))
            {
                JetpackRigBinding rig = rigs.Single(value => value.tier == tier);
                int expected = tier == JetpackArmorTier.Heavy ? 2 : 4;
                AssertComplete(rig.nozzleTransforms, expected, tier, "emitters");
                AssertComplete(rig.ribbons, expected, tier, "main ribbons");
                AssertComplete(rig.wingtipVortices, expected, tier, "vortices");
                AssertComplete(rig.smokeParticles, expected, tier, "smoke");
                AssertComplete(rig.heatParticles, expected, tier, "heat");
                AssertComplete(rig.groundWashParticles, expected, tier, "ground wash");

                for (int i = 0; i < expected; i++)
                {
                    Transform emitter = rig.nozzleTransforms[i];
                    Assert.That(emitter.name, Does.StartWith("JetEmitter_"),
                        $"{tier} emitter {i} is arbitrary rather than physical.");
                    AssertOwned(rig.ribbons[i].transform, emitter, tier, i, "main ribbon");
                    AssertOwned(rig.wingtipVortices[i].transform, emitter, tier, i, "vortex");
                    AssertOwned(rig.smokeParticles[i].transform, emitter, tier, i, "smoke");
                    AssertOwned(rig.heatParticles[i].transform, emitter, tier, i, "heat");
                    AssertOwned(rig.groundWashParticles[i].transform, emitter, tier, i,
                        "ground wash");
                }
            }
        }

        static void AssertComplete<T>(T[] values, int expected,
            JetpackArmorTier tier, string label) where T : UnityEngine.Object
        {
            Assert.That(values, Is.Not.Null, $"{tier} {label} array missing.");
            Assert.That(values.Length, Is.EqualTo(expected),
                $"{tier} {label} count must match physical emitter count.");
            Assert.That(values.All(value => value != null), Is.True,
                $"{tier} {label} contains a null binding.");
        }

        static void AssertOwned(Transform stream, Transform emitter,
            JetpackArmorTier tier, int index, string label)
        {
            Assert.That(stream == emitter || stream.IsChildOf(emitter), Is.True,
                $"{tier} {label} {index} must descend from {emitter.name}.");
        }
    }
}
