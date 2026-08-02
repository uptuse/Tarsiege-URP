using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class C3HealthStateAdapterTests
    {
        GameObject _owner;

        [TearDown]
        public void TearDown()
        {
            if (_owner != null) Object.DestroyImmediate(_owner);
        }

        [Test]
        public void RestoreReturnsExactStateWithoutPresentationNotifications()
        {
            Health health = Create();
            health.SetHealth(75f);
            health.team = Team.Alpha;
            var adapter = new HealthStateAdapter(health);
            byte[] captured = adapter.Capture();
            var before = new StateHashBuilder();
            adapter.AppendExactState(ref before);

            int notifications = 0;
            health.Changed += (_, _) => notifications++;
            health.SetHealth(10f);
            health.team = Team.Beta;
            int beforeRestore = notifications;
            adapter.Restore(captured);
            var after = new StateHashBuilder();
            adapter.AppendExactState(ref after);

            Assert.That(notifications, Is.EqualTo(beforeRestore));
            Assert.That(health.Current, Is.EqualTo(75f));
            Assert.That(health.team, Is.EqualTo(Team.Alpha));
            Assert.That(after.Value, Is.EqualTo(before.Value));
            Assert.That(adapter.ComponentType.Value, Is.EqualTo(4));
        }

        [Test]
        public void RestoreRejectsDifferentFrozenMaximum()
        {
            Health health = Create();
            byte[] captured = new HealthStateAdapter(health).Capture();
            health.maxHealth = 200f;
            Assert.Throws<System.InvalidOperationException>(
                () => new HealthStateAdapter(health).Restore(captured));
        }

        [Test]
        public void InvalidStateIsRejectedBeforeMutation()
        {
            Health health = Create();
            float before = health.Current;
            var invalid = new HealthState
            {
                Current = -1f,
                Team = (byte)Team.Alpha,
                MaxHealthAtCapture = health.maxHealth
            };
            Assert.Throws<System.ArgumentException>(
                () => health.RestoreSimulationState(invalid));
            Assert.That(health.Current, Is.EqualTo(before));
        }

        Health Create()
        {
            _owner = new GameObject("C3Health");
            Health health = _owner.AddComponent<Health>();
            health.maxHealth = 100f;
            health.SetHealth(100f);
            return health;
        }
    }
}
