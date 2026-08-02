using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class C3EnergyPoolTests
    {
        GameObject _owner;

        [TearDown]
        public void TearDown()
        {
            if (_owner != null) Object.DestroyImmediate(_owner);
        }

        [Test]
        public void RegenDelayExpiresOnTheExactConfiguredTick()
        {
            EnergyPool pool = Create();
            pool.regenPerSecond = 60f;
            pool.drainRegenDelay = 0.2f;
            pool.Configure(60);
            pool.ForceDrain(20f);

            pool.Step(new SimTick(11), 1f / 60f);
            Assert.That(pool.Value, Is.EqualTo(80f).Within(0.0001f));
            pool.Step(new SimTick(12), 1f / 60f);
            Assert.That(pool.Value, Is.EqualTo(81f).Within(0.0001f));
        }

        [Test]
        public void UnmanagedCompatibilityClockUsesTheSameFixedTicks()
        {
            EnergyPool pool = Create();
            pool.regenPerSecond = 60f;
            pool.drainRegenDelay = 0.2f;
            pool.Configure(60);
            pool.ForceDrain(20f);

            pool.AdvanceUnmanaged(12f / 60f);
            Assert.That(pool.Value, Is.EqualTo(81f).Within(0.0001f));
            EnergyPoolState state = pool.CaptureSimulationState();
            Assert.That(state.CurrentTick, Is.EqualTo(12));
            Assert.That(state.HasStepped, Is.True);
        }

        [Test]
        public void AdapterRestoresClockDeadlineAndAccumulatorWithoutNotification()
        {
            EnergyPool pool = Create();
            pool.regenPerSecond = 30f;
            pool.Configure(60);
            pool.ForceDrain(25f);
            pool.AdvanceUnmanaged(0.1f);
            var adapter = new EnergyPoolStateAdapter(pool);
            byte[] captured = adapter.Capture();
            var before = new StateHashBuilder();
            adapter.AppendExactState(ref before);

            int notifications = 0;
            pool.Changed += (_, _) => notifications++;
            pool.AdvanceUnmanaged(0.5f);
            pool.ForceDrain(10f);
            int beforeRestore = notifications;
            adapter.Restore(captured);
            var after = new StateHashBuilder();
            adapter.AppendExactState(ref after);

            Assert.That(notifications, Is.EqualTo(beforeRestore));
            Assert.That(after.Value, Is.EqualTo(before.Value));
            Assert.That(adapter.Validate().IsValid, Is.True);
            Assert.That(adapter.ComponentType.Value, Is.EqualTo(3));
        }

        [Test]
        public void DuplicateOrRegressingTicksFailClosed()
        {
            EnergyPool pool = Create();
            pool.Step(new SimTick(5), 1f / 60f);
            Assert.Throws<System.InvalidOperationException>(
                () => pool.Step(new SimTick(5), 1f / 60f));
            Assert.Throws<System.InvalidOperationException>(
                () => pool.Step(new SimTick(4), 1f / 60f));
        }

        EnergyPool Create()
        {
            _owner = new GameObject("C3EnergyPool");
            EnergyPool pool = _owner.AddComponent<EnergyPool>();
            pool.capacity = 100f;
            pool.SetFull();
            return pool;
        }
    }
}
