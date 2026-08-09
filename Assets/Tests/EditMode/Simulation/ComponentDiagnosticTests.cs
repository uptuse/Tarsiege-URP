using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// §C13 / §C6: a correction carries <i>"state-hash mismatch <b>by component</b>"</i>, and
    /// diagnostics report <i>"the first differing component and its typed error values"</i> —
    /// because <i>"a bare mismatch is undiagnosable at 60 Hz"</i>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// These tests inject a ONE-BIT difference into exactly one component and require the
    /// report to name that component. A whole-aggregate digest passes a weaker version of this
    /// test — it notices the bit — while telling an operator nothing they can act on. The
    /// distinction is the entire point of the requirement.
    /// </para>
    /// <para>
    /// No diagnostic code is added here. <c>SimDiagnosticCode.StateHashMismatchByComponent</c>
    /// has existed since D-0 with a registered wire string and no emitter; the vocabulary is
    /// fixed (D-3 OQ-6) and this reuses it.
    /// </para>
    /// </remarks>
    public sealed class ComponentDiagnosticTests
    {
        GameObject _avatar;

        [SetUp]
        public void SetUp()
        {
            _avatar = new GameObject("ComponentDiagnosticTestsAvatar");
            _avatar.AddComponent<CharacterController>();
            _avatar.AddComponent<GroundProbe>();
            _avatar.AddComponent<EnergyPool>();
            _avatar.AddComponent<Health>();
            _avatar.AddComponent<AmmoInventory>();
            _avatar.AddComponent<WeaponController>();
            _avatar.AddComponent<PackController>();
            _avatar.AddComponent<PlayerMotor>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_avatar != null) UnityEngine.Object.DestroyImmediate(_avatar);
            _avatar = null;
        }

        /// <summary>
        /// The named test of C6 Part B: perturb one component by one bit and assert the report
        /// names THAT component, with the typed value each side observed.
        /// </summary>
        [Test]
        public void FirstDifferingComponentIsNamed()
        {
            AvatarStateAdapterSet set = AvatarStateAdapterSet.Build(_avatar);
            ComposedStateAdapterRegistry registry = set.Registry;

            Health health = _avatar.GetComponent<Health>();
            // Half health, not full: SetHealth clamps to [0, maxHealth], so a one-ulp step
            // above the ceiling is clamped straight back and the "one-bit difference" is
            // silently no difference at all. That is exactly the kind of setup error this
            // whole harness exists to separate from a real result, and it caught this test
            // first.
            health.SetHealth(50f);

            ulong[] observed = registry.PerComponentExactDigests();
            ComponentTypeId[] componentTypes = registry.ComponentTypes();

            ComponentDivergence none;
            Assert.IsFalse(
                registry.TryFindFirstDivergingComponent(
                    registry.PerComponentExactDigests(), observed, out none),
                "a registry disagreed with its own digests, so nothing below can be trusted");

            // ONE BIT, literally: the next representable float above 100. No rounding, no
            // epsilon judgement call.
            //
            // Compared against the EXACT digests on purpose. The diagnostic digest is
            // quantized to each field's comparison band (§C6) and would — correctly — call
            // these two sides equal; asserting the report over the diagnostic view would
            // therefore be asserting that quantization is broken. The exact view is the one
            // that answers "which component drifted in its low bits", and the sibling test
            // below covers the diagnostic view with a difference big enough to matter.
            float oneBitHigher = NextFloatUp(50f);
            Assert.AreNotEqual(50f, oneBitHigher);
            health.SetHealth(oneBitHigher);
            Assert.AreEqual(oneBitHigher, health.Current,
                "SetHealth did not store the perturbed value, so nothing was injected");

            ComponentDivergence divergence;
            Assert.IsTrue(
                registry.TryFindFirstDivergingComponent(
                    registry.PerComponentExactDigests(), observed, out divergence),
                "a one-bit change in one component did not register as a divergence at all");

            uint healthComponentId = ComponentIdOf<HealthStateAdapter>(set);
            Assert.AreEqual(healthComponentId, divergence.Component.Value,
                "the report named component " + divergence.Component.Value +
                " but the bit was flipped in Health (" + healthComponentId + ")");
            Assert.AreEqual(SimDiagnosticCode.StateHashMismatchByComponent, divergence.Code);
            Assert.AreEqual(componentTypes[divergence.Index].Value, divergence.Component.Value,
                "the reported index and component id disagree, so the index cannot be used to " +
                "look the component up on the other side");

            // Typed expected/observed, not merely "they differed".
            Assert.AreNotEqual(divergence.Expected, divergence.Observed);
            Assert.AreEqual(observed[divergence.Index], divergence.Observed);
            Assert.AreEqual(registry.PerComponentExactDigests()[divergence.Index], divergence.Expected);
            Assert.AreNotEqual(0, divergence.SchemaVersion,
                "a component reported with schema version zero cannot be looked up: zero is reserved");

            // Every OTHER component still agrees. Without this the test passes on a report
            // that names the first component unconditionally.
            ulong[] after = registry.PerComponentExactDigests();
            for (int i = 0; i < after.Length; i++)
            {
                if (i == divergence.Index) continue;
                Assert.AreEqual(observed[i], after[i],
                    "component " + componentTypes[i].Value + " changed too, so the injected " +
                    "difference was not confined to one component");
            }
        }

        /// <summary>
        /// "First" means first in the sealed schedule order, not "any". Two disagreements must
        /// report the lower-indexed one, or two operators reading the same trace disagree about
        /// where to look.
        /// </summary>
        [Test]
        public void TheFirstOfTwoDifferencesIsTheOneReported()
        {
            AvatarStateAdapterSet set = AvatarStateAdapterSet.Build(_avatar);
            ComposedStateAdapterRegistry registry = set.Registry;

            ulong[] observed = registry.PerComponentDiagnosticDigests();

            _avatar.GetComponent<Health>().SetHealth(37f);
            _avatar.GetComponent<AmmoInventory>().AddGrenades(2);

            ComponentDivergence divergence;
            Assert.IsTrue(registry.TryFindFirstDivergingComponent(observed, out divergence));

            uint healthId = ComponentIdOf<HealthStateAdapter>(set);
            uint ammoId = ComponentIdOf<AmmoInventoryStateAdapter>(set);
            uint expected = Math.Min(healthId, ammoId);
            Assert.AreEqual(expected, divergence.Component.Value,
                "two components disagreed and the report named the higher-ordered one");
        }

        /// <summary>
        /// A short digest list is a truncated trace, not a clean run. Reporting "no divergence"
        /// for a file that ended early is the single most dangerous false green this harness
        /// can produce.
        /// </summary>
        [Test]
        public void ATruncatedObservationIsADivergenceRatherThanAgreement()
        {
            AvatarStateAdapterSet set = AvatarStateAdapterSet.Build(_avatar);
            ComposedStateAdapterRegistry registry = set.Registry;

            ulong[] full = registry.PerComponentDiagnosticDigests();
            var truncated = new List<ulong>(full);
            truncated.RemoveAt(truncated.Count - 1);

            ComponentDivergence divergence;
            Assert.IsTrue(registry.TryFindFirstDivergingComponent(truncated, out divergence),
                "a trace missing its last component read as full agreement");
            Assert.AreEqual(truncated.Count, divergence.Index);
        }

        static uint ComponentIdOf<T>(AvatarStateAdapterSet set) where T : IComponentStateAdapter
        {
            for (int i = 0; i < set.Adapters.Count; i++)
                if (set.Adapters[i] is T) return set.Adapters[i].ComponentType.Value;
            throw new InvalidOperationException("no " + typeof(T).Name + " in the avatar layout");
        }

        /// <summary>The next representable float above <paramref name="value"/>, for positive finite values.</summary>
        static float NextFloatUp(float value)
        {
            byte[] bits = BitConverter.GetBytes(value);
            int asInt = BitConverter.ToInt32(bits, 0);
            return BitConverter.ToSingle(BitConverter.GetBytes(asInt + 1), 0);
        }
    }
}
