using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// Seconds-to-tick conversion and deadline arithmetic for §C2's 60 Hz timebase.
    ///
    /// **Rounding is CEILING, deliberately.** Every authored duration in the migrated set is a
    /// *minimum* enforced delay — `EnergyPool.drainRegenDelay`, `emptyRegenDelay`,
    /// `WeaponDefinition.fireInterval`. Truncation turns a 0.008 s authored interval into zero
    /// ticks and an unbounded fire rate; ceiling turns it into one tick. A gate that rounds toward
    /// "more permissive" is a gate that can be tuned into non-existence by accident.
    ///
    /// The conversion is applied ONCE, at match start, from the frozen `SimulationConfig` tick rate
    /// (§C8) — never per tick from a live float. That is what makes the tick count part of the
    /// content hash rather than a per-machine rounding artifact.
    /// </summary>
    public static class SimDuration
    {
        /// <summary>
        /// Ticks that cover <paramref name="seconds"/> at <paramref name="tickRate"/>, rounded up.
        /// Zero seconds is zero ticks (no delay); a positive duration is never zero ticks.
        /// </summary>
public static uint TicksFromSeconds(double seconds, ushort tickRate)
        {
            if (tickRate == 0) throw new ArgumentOutOfRangeException(nameof(tickRate));
            if (double.IsNaN(seconds) || double.IsInfinity(seconds))
                throw new ArgumentOutOfRangeException(
                    nameof(seconds), "Duration must be finite.");
            if (seconds < 0.0)
                throw new ArgumentOutOfRangeException(
                    nameof(seconds), "Duration must not be negative.");

            double unrounded = seconds * tickRate;
            const double FloatAuthoredTickTolerance = 0.000001;
            double ticks = Math.Ceiling(
                Math.Max(0.0, unrounded - FloatAuthoredTickTolerance));
            if (seconds > 0.0 && ticks < 1.0) ticks = 1.0;
            if (ticks > uint.MaxValue)
                throw new ArgumentOutOfRangeException(
                    nameof(seconds), "Duration overflows a tick count.");
            return (uint)ticks;
        }

        /// <summary>
        /// <paramref name="now"/> + <paramref name="ticks"/>, saturating at
        /// <see cref="ulong.MaxValue"/> rather than wrapping. A wrapped deadline reads as
        /// "already expired", which silently removes the delay it was meant to enforce.
        /// </summary>
        public static SimTick Deadline(SimTick now, uint ticks)
        {
            ulong remaining = ulong.MaxValue - now.Value;
            return new SimTick(remaining < ticks ? ulong.MaxValue : now.Value + ticks);
        }

        /// <summary>
        /// True once <paramref name="now"/> has reached <paramref name="deadline"/>.
        /// Deadline semantics are inclusive — `now == deadline` is expired — matching the
        /// `Time.time >= _regenBlockedUntil` and `Time.time >= _nextFireTime` comparisons being
        /// replaced, so the migration does not quietly add a tick of latency.
        /// </summary>
        public static bool HasExpired(SimTick now, SimTick deadline) => now >= deadline;

        /// <summary>Later of two deadlines — replaces `Mathf.Max(_regenBlockedUntil, ...)`.</summary>
        public static SimTick Later(SimTick left, SimTick right) =>
            left >= right ? left : right;

        /// <summary>
        /// A deadline that is always expired. This is the correct initial value for every migrated
        /// timer: the wall-clock originals initialise to `0f` and are compared against a
        /// monotonically increasing `Time.time`, so "unset" means "expired", not "blocked forever".
        /// </summary>
        public static SimTick Expired => new SimTick(0UL);
    }
}
