using System;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Authority lookup for recovery ingress. A false result covers unknown client/entity and
    /// non-observers; every one is the same BaselineInvalid refusal at this boundary.
    /// </summary>
    public interface IBaselineRecoveryAuthority
    {
        bool TryGetObservedGeneration(ulong clientId, EntityId entityId, out uint generation);
    }

    /// <summary>Coded recovery admission; coalesced requests never trigger another full build.</summary>
    public readonly struct BaselineRecoveryResult
    {
        public readonly bool Accepted;
        public readonly bool ShouldSendFull;
        public readonly bool Coalesced;
        public readonly SimDiagnosticCode Code;

        BaselineRecoveryResult(
            bool accepted,
            bool shouldSendFull,
            bool coalesced,
            SimDiagnosticCode code)
        {
            Accepted = accepted;
            ShouldSendFull = shouldSendFull;
            Coalesced = coalesced;
            Code = code;
        }

        internal static BaselineRecoveryResult Admit() =>
            new BaselineRecoveryResult(true, true, false, SimDiagnosticCode.None);

        internal static BaselineRecoveryResult Coalesce() =>
            new BaselineRecoveryResult(true, false, true, SimDiagnosticCode.None);

        internal static BaselineRecoveryResult Reject(SimDiagnosticCode code) =>
            new BaselineRecoveryResult(false, false, false, code);
    }

    /// <summary>
    /// Fixed-slot, tick-based recovery limiter. Its defaults declare D-6's initial two requests
    /// per 120-tick policy; constructor injection keeps evidence-driven retuning out of protocol.
    /// </summary>
    public sealed class BaselineRecoveryLimiter
    {
        struct RequestKey
        {
            public EntityId EntityId;
            public uint Generation;
            public bool Occupied;
        }

        sealed class ClientSlot
        {
            public bool Occupied;
            public ulong ClientId;
            public uint WindowStartTick;
            public uint LastSeenTick;
            public int AdmittedCount;
            public readonly RequestKey[] Keys;

            public ClientSlot(int maxRequestsPerWindow)
            {
                Keys = new RequestKey[maxRequestsPerWindow];
            }
        }

        public const int DefaultMaxRequestsPerWindow = 2;
        public const uint DefaultWindowTicks = 120;

        readonly ClientSlot[] _clients;
        readonly IBaselineRecoveryAuthority _authority;
        readonly int _maxRequestsPerWindow;
        readonly uint _windowTicks;

        public BaselineRecoveryLimiter(
            int clientCapacity,
            IBaselineRecoveryAuthority authority,
            int maxRequestsPerWindow = DefaultMaxRequestsPerWindow,
            uint windowTicks = DefaultWindowTicks)
        {
            if (clientCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(clientCapacity));
            if (authority == null) throw new ArgumentNullException(nameof(authority));
            if (maxRequestsPerWindow <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxRequestsPerWindow));
            if (windowTicks == 0 || windowTicks > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(windowTicks));

            _authority = authority;
            _maxRequestsPerWindow = maxRequestsPerWindow;
            _windowTicks = windowTicks;
            _clients = new ClientSlot[clientCapacity];
            for (int i = 0; i < _clients.Length; i++)
                _clients[i] = new ClientSlot(maxRequestsPerWindow);
        }

        public int ClientCapacity => _clients.Length;
        public int MaxRequestsPerWindow => _maxRequestsPerWindow;
        public uint WindowTicks => _windowTicks;

        public BaselineRecoveryResult TryAdmit(
            ulong clientId,
            EntityId entityId,
            uint generation,
            uint currentTick)
        {
            if (entityId.Value == 0 || generation == 0 ||
                !_authority.TryGetObservedGeneration(clientId, entityId, out uint observedGeneration) ||
                observedGeneration != generation)
                return BaselineRecoveryResult.Reject(SimDiagnosticCode.BaselineInvalid);

            int slotIndex = FindClient(clientId);
            if (slotIndex < 0)
            {
                slotIndex = FindEmpty();
                if (slotIndex < 0)
                    return BaselineRecoveryResult.Reject(
                        SimDiagnosticCode.BaselineRecoveryRateExceeded);
                Initialize(_clients[slotIndex], clientId, currentTick);
            }

            ClientSlot slot = _clients[slotIndex];
            int sinceLast = TickMath.Distance(currentTick, slot.LastSeenTick);
            if (sinceLast == int.MinValue || sinceLast < 0)
                return BaselineRecoveryResult.Reject(SimDiagnosticCode.BaselineInvalid);

            int sinceWindowStart = TickMath.Distance(currentTick, slot.WindowStartTick);
            if (sinceWindowStart == int.MinValue || sinceWindowStart < 0)
                return BaselineRecoveryResult.Reject(SimDiagnosticCode.BaselineInvalid);
            if ((uint)sinceWindowStart >= _windowTicks)
                ResetWindow(slot, currentTick);

            slot.LastSeenTick = currentTick;

            for (int i = 0; i < slot.Keys.Length; i++)
            {
                if (slot.Keys[i].Occupied && slot.Keys[i].EntityId == entityId &&
                    slot.Keys[i].Generation == generation)
                    return BaselineRecoveryResult.Coalesce();
            }

            if (slot.AdmittedCount >= _maxRequestsPerWindow)
                return BaselineRecoveryResult.Reject(
                    SimDiagnosticCode.BaselineRecoveryRateExceeded);

            slot.Keys[slot.AdmittedCount] = new RequestKey
            {
                EntityId = entityId,
                Generation = generation,
                Occupied = true
            };
            slot.AdmittedCount++;
            return BaselineRecoveryResult.Admit();
        }

        int FindClient(ulong clientId)
        {
            for (int i = 0; i < _clients.Length; i++)
                if (_clients[i].Occupied && _clients[i].ClientId == clientId) return i;
            return -1;
        }

        int FindEmpty()
        {
            for (int i = 0; i < _clients.Length; i++)
                if (!_clients[i].Occupied) return i;
            return -1;
        }

        static void Initialize(ClientSlot slot, ulong clientId, uint currentTick)
        {
            slot.Occupied = true;
            slot.ClientId = clientId;
            slot.WindowStartTick = currentTick;
            slot.LastSeenTick = currentTick;
            slot.AdmittedCount = 0;
            Array.Clear(slot.Keys, 0, slot.Keys.Length);
        }

        static void ResetWindow(ClientSlot slot, uint currentTick)
        {
            slot.WindowStartTick = currentTick;
            slot.AdmittedCount = 0;
            Array.Clear(slot.Keys, 0, slot.Keys.Length);
        }
    }
}
