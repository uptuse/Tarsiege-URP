using System;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Shared deterministic energy pool for avatars, vehicles, and turrets.
    /// Predicted avatars advance it from their simulation tick; temporarily
    /// server-authoritative owners call <see cref="AdvanceUnmanaged"/> until their
    /// Phase F simulation systems are migrated.
    /// </summary>
    public class EnergyPool : MonoBehaviour
    {
        public const float StarvedEpsilon = 0.01f;

        [SimField(SimFieldClass.SimState)]
        public float capacity = 100f;

        [SimField(SimFieldClass.SimConfig)]
        public float regenPerSecond = 20f;

        [Tooltip("Seconds of no regen after the pool is fully emptied.")]
        [SimField(SimFieldClass.SimConfig)]
        public float emptyRegenDelay = 0.35f;

        [Tooltip("Seconds of no regen after any drain.")]
        [SimField(SimFieldClass.SimConfig)]
        public float drainRegenDelay = 0.2f;

        [Tooltip("Energy Pack sets 1.35.")]
        [SimField(SimFieldClass.SimState)]
        public float regenMultiplier = 1f;

        [field: SimField(SimFieldClass.SimState)]
        public float Value { get; private set; }

        public float Fraction => capacity > 0f ? Value / capacity : 0f;
        public bool IsStarved => Value <= StarvedEpsilon;

        [field: SimField(SimFieldClass.Presentation)]
        public event Action<float, float> Changed;

        [SimField(SimFieldClass.SimState)]
        SimTick _regenBlockedUntilTick;



        [SimField(SimFieldClass.SimState)]
        bool _hasStepped;
        [SimField(SimFieldClass.SimState)]
        SimTick _tick;

        [SimField(SimFieldClass.SimState)]
        double _unmanagedAccumulatorSeconds;

        [SimField(SimFieldClass.DerivedCache)]
        uint _drainBlockTicks;

        [SimField(SimFieldClass.DerivedCache)]
        uint _emptyBlockTicks;

        [SimField(SimFieldClass.DerivedCache)]
        ushort _tickRate = SimulationProtocol.AuthoritativeTickRate;

        [SimField(SimFieldClass.Presentation)]
        bool _suppressNotifications;

        public bool NotificationsSuppressed => _suppressNotifications;

        void Awake()
        {
            Value = capacity;
            Configure(_tickRate);
        }

        public void Configure(ushort tickRate)
        {
            if (tickRate == 0) throw new ArgumentOutOfRangeException(nameof(tickRate));
            _tickRate = tickRate;
            _drainBlockTicks = SimDuration.TicksFromSeconds(
                Mathf.Max(0f, drainRegenDelay), tickRate);
            _emptyBlockTicks = SimDuration.TicksFromSeconds(
                Mathf.Max(0f, emptyRegenDelay), tickRate);
        }

        public void SuppressNotifications(bool suppress)
        {
            _suppressNotifications = suppress;
        }

        /// <summary>Advances this pool exactly once for a named simulation tick.</summary>
        public void Step(SimTick tick, float deltaSeconds)
        {
            if (float.IsNaN(deltaSeconds) || float.IsInfinity(deltaSeconds) ||
                deltaSeconds < 0f)
                throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            if (_hasStepped && tick <= _tick)
                throw new InvalidOperationException(
                    $"Energy tick did not advance beyond {_tick.Value}: {tick.Value}.");

            _tick = tick;
            _hasStepped = true;
            if (deltaSeconds == 0f || Value >= capacity ||
                !SimDuration.HasExpired(tick, _regenBlockedUntilTick))
                return;

            Value = Mathf.Min(
                capacity,
                Value + regenPerSecond * regenMultiplier * deltaSeconds);
            Notify();
        }

        /// <summary>
        /// Compatibility clock for non-predicted vehicle/turret owners that have not
        /// yet moved into their Phase F systems. The owner supplies frame duration;
        /// this component never reads Unity wall-clock state.
        /// </summary>
        public void AdvanceUnmanaged(float elapsedSeconds)
        {
            if (float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) ||
                elapsedSeconds < 0f)
                throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
            if (elapsedSeconds == 0f) return;

            _unmanagedAccumulatorSeconds += elapsedSeconds;
            double tickSeconds = 1.0 / _tickRate;
            while (_unmanagedAccumulatorSeconds >= tickSeconds)
            {
                Step(_tick.Next(), (float)tickSeconds);
                _unmanagedAccumulatorSeconds -= tickSeconds;
            }
        }

        public bool TryDrain(float amount)
        {
            if (Value < amount) return false;
            Value -= amount;
            BlockRegen(_drainBlockTicks);
            if (Value <= StarvedEpsilon) MarkEmptied();
            Notify();
            return true;
        }

        public float DrainUpTo(float amount)
        {
            if (amount <= 0f) return 1f;
            float drained = Mathf.Min(Value, amount);
            // An empty pool drains nothing, so it must not re-block regen: a held
            // beam/jet at zero energy would otherwise re-arm the drain delay every
            // tick and starve the pool forever ("no regen after any drain" — and
            // zero drain is not a drain).
            if (drained <= 0f) return 0f;
            Value -= drained;
            BlockRegen(_drainBlockTicks);
            if (Value <= StarvedEpsilon) MarkEmptied();
            Notify();
            return drained / amount;
        }

        public void ForceDrain(float amount)
        {
            Value = Mathf.Clamp(Value - amount, 0f, capacity);
            if (amount > 0f) BlockRegen(_drainBlockTicks);
            if (Value <= StarvedEpsilon) MarkEmptied();
            Notify();
        }

        public void SetFull()
        {
            Value = capacity;
            Notify();
        }

        public EnergyPoolState CaptureSimulationState()
        {
            return new EnergyPoolState
            {
                Value = Value,
                Capacity = capacity,
                RegenMultiplier = regenMultiplier,
                RegenBlockedUntilTick = _regenBlockedUntilTick.Value,
                CurrentTick = _tick.Value,
                HasStepped = _hasStepped,
                UnmanagedAccumulatorSeconds = _unmanagedAccumulatorSeconds
            };
        }

        public void RestoreSimulationState(in EnergyPoolState state)
        {
            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                throw new ArgumentException(
                    $"Invalid energy state: {validation.Code}", nameof(state));

            Value = state.Value;
            capacity = state.Capacity;
            regenMultiplier = state.RegenMultiplier;
            _regenBlockedUntilTick = new SimTick(state.RegenBlockedUntilTick);
            _tick = new SimTick(state.CurrentTick);
            _hasStepped = state.HasStepped;
            _unmanagedAccumulatorSeconds = state.UnmanagedAccumulatorSeconds;
        }

        void BlockRegen(uint ticks)
        {
            _regenBlockedUntilTick = SimDuration.Later(
                _regenBlockedUntilTick,
                SimDuration.Deadline(_tick, ticks));
        }

        void MarkEmptied()
        {
            Value = 0f;
            _regenBlockedUntilTick = SimDuration.Deadline(_tick, _emptyBlockTicks);
        }

        void Notify()
        {
            if (!_suppressNotifications)
                Changed?.Invoke(Value, capacity);
        }
    }
}
