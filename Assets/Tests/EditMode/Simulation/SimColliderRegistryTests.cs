using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class SimColliderRegistryTests
    {
        GameObject _firstOwner;
        GameObject _secondOwner;

        [TearDown]
        public void TearDown()
        {
            if (_firstOwner != null) Object.DestroyImmediate(_firstOwner);
            if (_secondOwner != null) Object.DestroyImmediate(_secondOwner);
        }

        [Test]
        public void MissingAndDuplicateIdsFailClosed()
        {
            Collider missing = Create(ref _firstOwner, "missing", 0);
            Assert.Throws<SimColliderRegistryException>(
                () => SimColliderRegistry.Build(new[] { missing }, uint.MaxValue));

            Collider first = Create(ref _firstOwner, "first", 7);
            Collider second = Create(ref _secondOwner, "second", 7);
            SimColliderRegistryException exception =
                Assert.Throws<SimColliderRegistryException>(
                    () => SimColliderRegistry.Build(
                        new[] { first, second }, uint.MaxValue));
            StringAssert.Contains("StableColliderId 7", exception.Message);
        }

        [Test]
        public void UnknownColliderIsNamedNotSentinel()
        {
            Collider known = Create(ref _firstOwner, "known", 1);
            Collider unknown = Create(ref _secondOwner, "unknown", 2);
            var diagnostics = new CountingSimDiagnostics();
            SimColliderRegistry registry = SimColliderRegistry.Build(
                new[] { known }, uint.MaxValue);

            Assert.Throws<SimWorldQueryException>(
                () => registry.ResolveOrThrow(unknown, diagnostics));
            Assert.That(
                diagnostics.Total(SimQueryMetrics.UnknownColliderHit),
                Is.EqualTo(1));
        }

        static Collider Create(
            ref GameObject owner,
            string name,
            uint id)
        {
            owner = new GameObject(name);
            BoxCollider collider = owner.AddComponent<BoxCollider>();
            owner.AddComponent<SimColliderAuthoring>().Configure(
                id, 0, SimColliderClass.StaticLevel);
            return collider;
        }
    }
}
