using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>
    /// D-3b row 17: resolves correction acknowledgements to locally minted command stamps,
    /// projects the newest resolved stamp forward from correction receipt, and removes the
    /// measured one-tick correction-boundary phase before the client tick estimator consumes it.
    ///
    /// <para>The ring is command history, not packet redundancy. Its capacity comes from the
    /// existing simulation contract and is allocated once. No operation on the mint/receipt path
    /// allocates.</para>
    /// </summary>
    public sealed class CorrectionAuthorityProjector
    {
        struct Slot
        {
            public bool Occupied;
            public ushort Sequence;
            public uint Stamp;
        }

        readonly Slot[] _sent = new Slot[SimulationProtocol.CommandHistoryTicks];
        int _next;
        int _count;

        bool _hasPending;
        uint _pendingAnchor;
        bool _active;
        uint _anchor;
        uint _age;

        bool _filterSeeded;
        uint _lastFed;

        public int Capacity => _sent.Length;
        public int Count => _count;
        public bool IsActive => _active;
        public uint Age => _age;

        public void RecordSent(ushort sequence, uint stamp)
        {
            _sent[_next] = new Slot
            {
                Occupied = true,
                Sequence = sequence,
                Stamp = stamp,
            };
            _next = (_next + 1) % _sent.Length;
            if (_count < _sent.Length) _count++;
        }

        public bool TryStageCorrection(ushort sequence)
        {
            for (int offset = 1; offset <= _count; offset++)
            {
                int index = _next - offset;
                if (index < 0) index += _sent.Length;
                Slot slot = _sent[index];
                if (!slot.Occupied || slot.Sequence != sequence) continue;
                _pendingAnchor = slot.Stamp;
                _hasPending = true;
                return true;
            }
            return false;
        }

        public bool TryProject(out uint raw, out uint fed)
        {
            if (_hasPending)
            {
                _anchor = _pendingAnchor;
                _age = 0u;
                _active = true;
                _hasPending = false;
            }

            if (!_active)
            {
                raw = 0u;
                fed = 0u;
                return false;
            }

            raw = unchecked(_anchor + _age);
            _age = unchecked(_age + 1u);

            if (!_filterSeeded)
            {
                _filterSeeded = true;
                _lastFed = raw;
                fed = raw;
                return true;
            }

            uint expected = unchecked(_lastFed + 1u);
            int deviation = TickMath.Distance(raw, expected);
            fed = deviation > -2 && deviation < 2 ? expected : raw;
            _lastFed = fed;
            return true;
        }

        public void Reset()
        {
            _next = 0;
            _count = 0;
            _hasPending = false;
            _pendingAnchor = 0u;
            _active = false;
            _anchor = 0u;
            _age = 0u;
            _filterSeeded = false;
            _lastFed = 0u;
        }
    }
}
