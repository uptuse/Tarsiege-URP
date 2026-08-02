using System;

namespace Tarsiege.Simulation
{
    /// <summary>One validated input intent; commands never carry displacement or hit results.</summary>
    public readonly struct SimPlayerCommand
    {
        [SimField(SimFieldClass.SimState)]

public readonly EntityId Entity;
        [SimField(SimFieldClass.SimState)]

public readonly uint Sequence;
        [SimField(SimFieldClass.SimState)]

public readonly float MoveX;
        [SimField(SimFieldClass.SimState)]

public readonly float MoveY;
        [SimField(SimFieldClass.SimState)]

public readonly float YawDegrees;
        [SimField(SimFieldClass.SimState)]

public readonly float PitchDegrees;
        [SimField(SimFieldClass.SimState)]

public readonly bool SpaceHeld;
        [SimField(SimFieldClass.SimState)]

public readonly bool SkiHeld;
        [SimField(SimFieldClass.SimState)]

public readonly bool FireHeld;

        public SimPlayerCommand(
            EntityId entity,
            uint sequence,
            float moveX,
            float moveY,
            float yawDegrees,
            float pitchDegrees,
            bool spaceHeld,
            bool skiHeld,
            bool fireHeld)
        {
            Entity = entity;
            Sequence = sequence;
            MoveX = moveX;
            MoveY = moveY;
            YawDegrees = yawDegrees;
            PitchDegrees = pitchDegrees;
            SpaceHeld = spaceHeld;
            SkiHeld = skiHeld;
            FireHeld = fireHeld;
        }
    }

    public readonly struct SimCommandEnqueueResult
    {
        public readonly bool Accepted;
        public readonly bool DroppedOldest;
        public readonly string Code;

        public SimCommandEnqueueResult(bool accepted, bool droppedOldest, string code)
        {
            Accepted = accepted;
            DroppedOldest = droppedOldest;
            Code = code ?? string.Empty;
        }
    }

    public enum SimCommandQueueResetReason : byte
    {
        SessionEnded = 1,
        ReconnectBaseline = 2,
        HardSnap = 3
    }

    public readonly struct SimCommandQueueResetResult
    {
        public readonly SimCommandQueueResetReason Reason;
        public readonly int DiscardedCommandCount;

        public SimCommandQueueResetResult(
            SimCommandQueueResetReason reason,
            int discardedCommandCount)
        {
            Reason = reason;
            DiscardedCommandCount = discardedCommandCount;
        }
    }

    public interface ISimCommandApplier
    {
        void ApplyCommand(in SimPlayerCommand command);
    }

    /// <summary>
    /// Thread-safe bounded ingress ring. Enqueue never mutates live simulation state.
    /// Only <see cref="SimCommandIngestSystem"/> can drain it, at the named acceptance stage.
    /// </summary>
    public sealed class SimCommandQueue
    {
        public static readonly string CodeAccepted = string.Empty;
        public static readonly string CodeDuplicateOrOutOfOrder = "command.duplicate_or_out_of_order";
        public static readonly string CodeCapacityOverflow = "command.capacity_overflow";
        public static readonly string CodeReservedEntity = "command.reserved_entity";

        // Pending commands can cross a tick boundary and affect the next tick, so they are
        // SimState. Calling this TickScratch would be convenient and false.
        [SimField(SimFieldClass.SimState)]
        readonly SimPlayerCommand[] _ring;
        [SimField(SimFieldClass.TickScratch)]
        readonly SimPlayerCommand[] _drainScratch;
        [SimField(SimFieldClass.DerivedCache)]
        readonly object _gate = new object();
        [SimField(SimFieldClass.SimState)]
        int _head;
        [SimField(SimFieldClass.SimState)]
        int _count;
        [SimField(SimFieldClass.Presentation)]
        long _droppedOldest;
        [SimField(SimFieldClass.Presentation)]
        long _duplicates;
        [SimField(SimFieldClass.Presentation)]
        long _applied;

        public int Capacity => _ring.Length;
        public int Count { get { lock (_gate) return _count; } }
        public long DroppedOldestCount { get { lock (_gate) return _droppedOldest; } }
        public long DuplicateCount { get { lock (_gate) return _duplicates; } }
        public long AppliedCount { get { lock (_gate) return _applied; } }

        public SimCommandQueue(int capacity)
        {
            if (capacity < 1)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            _ring = new SimPlayerCommand[capacity];
            _drainScratch = new SimPlayerCommand[capacity];
        }

        public SimCommandEnqueueResult TryEnqueue(in SimPlayerCommand command)
        {
            if (command.Entity.Value == 0UL)
                return new SimCommandEnqueueResult(false, false, CodeReservedEntity);

            lock (_gate)
            {
                for (int i = 0; i < _count; i++)
                {
                    SimPlayerCommand pending = _ring[Index(i)];
                    if (pending.Entity.Value != command.Entity.Value) continue;
                    if (IsSequenceNewer(command.Sequence, pending.Sequence)) continue;

                    _duplicates++;
                    return new SimCommandEnqueueResult(
                        false, false, CodeDuplicateOrOutOfOrder);
                }

                bool droppedOldest = false;
                if (_count == _ring.Length)
                {
                    _ring[_head] = default;
                    _head = _head + 1 == _ring.Length ? 0 : _head + 1;
                    _count--;
                    _droppedOldest++;
                    droppedOldest = true;
                }

                _ring[Index(_count)] = command;
                _count++;
                return new SimCommandEnqueueResult(
                    true,
                    droppedOldest,
                    droppedOldest ? CodeCapacityOverflow : CodeAccepted);
            }
        }

        internal int DrainAtAcceptance(
            in SimContext context,
            ISimCommandApplier applier)
        {
            if (context.Stage != SimStage.AcceptAndValidateCommands)
                throw new InvalidOperationException(
                    "Commands may be drained only at AcceptAndValidateCommands.");
            if (applier == null) throw new ArgumentNullException(nameof(applier));

            int pendingCount = 0;
            lock (_gate)
            {
                for (int i = 0; i < _count; i++)
                {
                    SimPlayerCommand command = _ring[Index(i)];
                    int existing = -1;
                    for (int j = 0; j < pendingCount; j++)
                    {
                        if (_drainScratch[j].Entity.Value != command.Entity.Value) continue;
                        existing = j;
                        break;
                    }

                    if (existing < 0)
                        _drainScratch[pendingCount++] = command;
                    else
                        _drainScratch[existing] = command;
                }

                Array.Clear(_ring, 0, _ring.Length);
                _head = 0;
                _count = 0;
            }

            for (int i = 1; i < pendingCount; i++)
            {
                SimPlayerCommand key = _drainScratch[i];
                int j = i - 1;
                while (j >= 0 && _drainScratch[j].Entity.Value > key.Entity.Value)
                {
                    _drainScratch[j + 1] = _drainScratch[j];
                    j--;
                }
                _drainScratch[j + 1] = key;
            }

            for (int i = 0; i < pendingCount; i++)
            {
                SimPlayerCommand command = _drainScratch[i];
                _drainScratch[i] = default;
                applier.ApplyCommand(command);
            }

            lock (_gate) _applied += pendingCount;
            return pendingCount;
        }

public SimCommandQueueResetResult Reset(SimCommandQueueResetReason reason)
        {
            if (!Enum.IsDefined(typeof(SimCommandQueueResetReason), reason))
                throw new ArgumentOutOfRangeException(nameof(reason));

            lock (_gate)
            {
                int discarded = _count;
                Array.Clear(_ring, 0, _ring.Length);
                _head = 0;
                _count = 0;
                return new SimCommandQueueResetResult(reason, discarded);
            }
        }

        public static bool IsSequenceNewer(uint candidate, uint baseline) =>
            unchecked((int)(candidate - baseline)) > 0;

        int Index(int offset)
        {
            int index = _head + offset;
            return index >= _ring.Length ? index - _ring.Length : index;
        }
    }

    /// <summary>The queue's sole drain point, fixed to the acceptance stage.</summary>
    public sealed class SimCommandIngestSystem : ISimSystem
    {
        [SimField(SimFieldClass.SimConfig)]
        readonly SimCommandQueue _queue;
        [SimField(SimFieldClass.SimConfig)]
        readonly ISimCommandApplier _applier;
        [SimField(SimFieldClass.SimConfig)]
        readonly uint _stableSystemId;

        public uint StableSystemId => _stableSystemId;
        public SimStage Stage => SimStage.AcceptAndValidateCommands;
        public short OrderWithinStage => 0;

        public SimCommandIngestSystem(
            uint stableSystemId,
            SimCommandQueue queue,
            ISimCommandApplier applier)
        {
            if (stableSystemId == 0)
                throw new ArgumentOutOfRangeException(nameof(stableSystemId));
            _stableSystemId = stableSystemId;
            _queue = queue ?? throw new ArgumentNullException(nameof(queue));
            _applier = applier ?? throw new ArgumentNullException(nameof(applier));
        }

        public void Tick(in SimContext context) =>
            _queue.DrainAtAcceptance(context, _applier);
    }
}
