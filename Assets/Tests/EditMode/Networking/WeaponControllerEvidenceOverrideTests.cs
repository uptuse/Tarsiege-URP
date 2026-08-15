using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests.Networking
{
    public sealed class WeaponControllerEvidenceOverrideTests
    {
        [Test]
        public void DeterministicSpreadOverride_CanBeAppliedAndClearedWithoutMutatingDefinition()
        {
            var gameObject = new GameObject("weapon-controller-test");
            var definition = ScriptableObject.CreateInstance<HitscanWeaponDef>();
            try
            {
                definition.weaponId = "Blaster";
                definition.spreadDegrees = 2.5f;
                definition.maxSpreadDegrees = 5f;
                WeaponController controller = gameObject.AddComponent<WeaponController>();
                controller.SetLoadout(new List<WeaponDefinition> { definition });

                Assert.That(controller.CurrentSpreadDegrees, Is.EqualTo(2.5f).Within(0.0001f));

                controller.SetDeterministicSpreadOverrideForTests(0f);
                Assert.That(controller.CurrentSpreadDegrees, Is.Zero);
                Assert.That(definition.spreadDegrees, Is.EqualTo(2.5f));

                controller.SetDeterministicSpreadOverrideForTests(-1f);
                Assert.That(controller.CurrentSpreadDegrees, Is.EqualTo(2.5f).Within(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
                Object.DestroyImmediate(definition);
            }
        }
    }
}
