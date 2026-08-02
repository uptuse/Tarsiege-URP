using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    public interface ILocalCueSink
    {
        bool IsReady { get; }
        bool TryPlay(in SimulationEvent cue, out string rejectionCode);
    }

    public enum LocalCueDecision : byte
    {
        Played = 1,
        DuplicateSuppressed = 2,
        ReplaySuppressed = 3,
        ConfirmationSuppressed = 4,
        RejectedWrongLayer = 5,
        RejectedInvalidKey = 6,
        RejectedCapacity = 7,
        SinkFailedConsumed = 8
    }

    public readonly struct LocalCueOutcome
    {
        public readonly LocalCueDecision Decision;
        public readonly string Code;

        public LocalCueOutcome(LocalCueDecision decision, string code)
        {
            Decision = decision;
            Code = code ?? string.Empty;
        }
    }

    /// <summary>
    /// Bounded layer-2b at-most-once policy. Cues are never replayed and confirmation never repeats
    /// them. A sink failure is consumed because audio, haptics, and rendered frames are irreversible.
    /// </summary>
    public sealed class LocalCuePolicy
    {
        struct Entry
        {
            public bool Used;
            public SimulationEventKey Key;
        }

        [SimField(SimFieldClass.Presentation)]
        readonly ILocalCueSink _sink;
        [SimField(SimFieldClass.Presentation)]
        readonly Entry[] _history;
        [SimField(SimFieldClass.SimConfig)]
        readonly ushort _retentionTicks;
        [SimField(SimFieldClass.Presentation)]
        int _count;

        public LocalCuePolicy(
            ILocalCueSink sink,
            ushort capacity,
            ushort retentionTicks)
        {
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            if (!sink.IsReady)
                throw new InvalidOperationException("The local-cue sink is not ready.");
            if (capacity == 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            if (retentionTicks == 0)
                throw new ArgumentOutOfRangeException(nameof(retentionTicks));
            _history = new Entry[capacity];
            _retentionTicks = retentionTicks;
        }

        public int RetainedCount => _count;

        public LocalCueOutcome TryPlay(
            in SimulationEvent cue,
            SimTick currentTick,
            SimulationExecutionMode mode,
            bool isConfirmation = false)
        {
            if (cue.Layer != SimulationEffectLayer.SpeculativeLocalCue)
                return new LocalCueOutcome(
                    LocalCueDecision.RejectedWrongLayer,
                    "cue.wrong_layer");
            if (!SimulationEventKeys.Validate(cue.Key, out _, out string keyCode))
                return new LocalCueOutcome(
                    LocalCueDecision.RejectedInvalidKey,
                    keyCode);

            Trim(currentTick);
            if (Contains(cue.Key))
                return new LocalCueOutcome(
                    isConfirmation
                        ? LocalCueDecision.ConfirmationSuppressed
                        : LocalCueDecision.DuplicateSuppressed,
                    isConfirmation
                        ? "cue.confirmation_suppressed"
                        : "cue.duplicate_suppressed");
            if (mode == SimulationExecutionMode.Replay)
                return new LocalCueOutcome(
                    LocalCueDecision.ReplaySuppressed,
                    "cue.replay_suppressed");
            if (isConfirmation)
                return new LocalCueOutcome(
                    LocalCueDecision.ConfirmationSuppressed,
                    "cue.confirmation_suppressed");

            int free = FindFree();
            if (free < 0)
                return new LocalCueOutcome(
                    LocalCueDecision.RejectedCapacity,
                    "cue.history_capacity");

            _history[free].Used = true;
            _history[free].Key = cue.Key;
            _count++;

            if (!_sink.TryPlay(cue, out string rejectionCode))
                return new LocalCueOutcome(
                    LocalCueDecision.SinkFailedConsumed,
                    string.IsNullOrEmpty(rejectionCode)
                        ? "cue.sink_failed_consumed"
                        : rejectionCode);

            return new LocalCueOutcome(LocalCueDecision.Played, string.Empty);
        }

        public void ResetToBaseline(SimTick baseline)
        {
            for (int i = 0; i < _history.Length; i++)
            {
                if (!_history[i].Used ||
                    _history[i].Key.Tick >= baseline)
                    continue;
                _history[i] = default;
                _count--;
            }
        }

        void Trim(SimTick currentTick)
        {
            for (int i = 0; i < _history.Length; i++)
            {
                if (!_history[i].Used) continue;
                ulong tick = _history[i].Key.Tick.Value;
                if (tick >= currentTick.Value ||
                    currentTick.Value - tick <= _retentionTicks)
                    continue;
                _history[i] = default;
                _count--;
            }
        }

        bool Contains(in SimulationEventKey key)
        {
            for (int i = 0; i < _history.Length; i++)
                if (_history[i].Used && _history[i].Key.Equals(key))
                    return true;
            return false;
        }

        int FindFree()
        {
            for (int i = 0; i < _history.Length; i++)
                if (!_history[i].Used) return i;
            return -1;
        }
    }
}
