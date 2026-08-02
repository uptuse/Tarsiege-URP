using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// One handler owns every presentation/telemetry output for a committed event type.
    /// Unknown types and partial handlers fail closed.
    /// </summary>
    public interface ICommittedEventHandler
    {
        ushort EventType { get; }
        bool IsReady { get; }
        bool TryApply(in SimulationEvent simulationEvent, out string rejectionCode);
    }

    public interface IConfirmationFrontier
    {
        SimTick LastAcknowledgedTick { get; }
    }

    /// <summary>Monotonic acknowledgement frontier; reconnect/hard snap uses ResetTo.</summary>
    public sealed class ConfirmationFrontier : IConfirmationFrontier
    {
        [SimField(SimFieldClass.Presentation)]
        SimTick _lastAcknowledgedTick;

        public SimTick LastAcknowledgedTick => _lastAcknowledgedTick;

        public void AdvanceTo(SimTick tick)
        {
            if (tick < _lastAcknowledgedTick)
                throw new InvalidOperationException(
                    "The confirmation frontier is monotonic; use ResetTo for a new baseline.");
            _lastAcknowledgedTick = tick;
        }

        public void ResetTo(SimTick baseline) =>
            _lastAcknowledgedTick = baseline;
    }

    /// <summary>
    /// Drains confirmed layer-3 events exactly once at CommitConfirmedEffects.
    /// Server ticks confirm themselves; predicting peers use the injected acknowledgement frontier.
    /// </summary>
    public sealed class CommitAdapterSystem : ISimSystem
    {
        public const uint SystemId = 30;

        [SimField(SimFieldClass.Presentation)]
        readonly CommittedEventLog _log;
        [SimField(SimFieldClass.Presentation)]
        readonly IConfirmationFrontier _frontier;
        [SimField(SimFieldClass.Presentation)]
        readonly ICommittedEventHandler[] _handlers;

        public uint StableSystemId => SystemId;
        public SimStage Stage => SimStage.CommitConfirmedEffects;
        public short OrderWithinStage => 0;

        public CommitAdapterSystem(
            CommittedEventLog log,
            IConfirmationFrontier frontier,
            params ICommittedEventHandler[] handlers)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _frontier = frontier ?? throw new ArgumentNullException(nameof(frontier));
            if (handlers == null) throw new ArgumentNullException(nameof(handlers));

            _handlers = new ICommittedEventHandler[handlers.Length];
            Array.Copy(handlers, _handlers, handlers.Length);
            Array.Sort(_handlers, (left, right) =>
                left.EventType.CompareTo(right.EventType));

            for (int i = 0; i < _handlers.Length; i++)
            {
                ICommittedEventHandler handler = _handlers[i];
                if (handler == null || !handler.IsReady || handler.EventType == 0)
                    throw new InvalidOperationException(
                        "Every committed-event handler must be non-null, ready, and typed.");
                if (i > 0 && _handlers[i - 1].EventType == handler.EventType)
                    throw new InvalidOperationException(
                        $"Duplicate committed-event handler {handler.EventType}.");
            }

            // A ctor local rather than a static table: StaticResetTests forbids a static
            // readonly array's mutable interior from carrying state across play sessions,
            // and this set is read exactly once, here.
            ushort[] requiredEventTypes =
            {
                SimulationEventType.DamageDealt,
                SimulationEventType.ObjectDestroyed,
                SimulationEventType.EntityDespawned,
                SimulationEventType.ScoreAwarded,
                SimulationEventType.ObjectiveStateChanged
            };
            for (int i = 0; i < requiredEventTypes.Length; i++)
                if (FindHandler(requiredEventTypes[i]) == null)
                    throw new InvalidOperationException(
                        $"Missing committed-event handler {requiredEventTypes[i]}.");
        }

        public void Tick(in SimContext context)
        {
            if (context.IsReplay) return;

            SimTick acknowledged = context.Authority == SimulationAuthority.Server
                ? context.Time.Tick
                : _frontier.LastAcknowledgedTick;
            if (acknowledged > context.Time.Tick)
                throw new InvalidOperationException(
                    "The acknowledged frontier cannot exceed the local simulation tick.");

            _log.AdvanceFrontier(acknowledged);
            using (SimTickScope.EnterCommitWindow())
            {
                while (_log.TryDequeueCommitted(out SimulationEvent simulationEvent))
                {
                    ICommittedEventHandler handler = FindHandler(simulationEvent.EventType);
                    if (handler == null)
                        throw new InvalidOperationException(
                            $"No committed-event handler for type {simulationEvent.EventType}.");

                    if (!handler.TryApply(simulationEvent, out string code))
                        throw new InvalidOperationException(
                            string.IsNullOrEmpty(code)
                                ? $"Committed-event handler {simulationEvent.EventType} failed."
                                : code);
                }
            }
        }

        ICommittedEventHandler FindHandler(ushort eventType)
        {
            int low = 0;
            int high = _handlers.Length - 1;
            while (low <= high)
            {
                int middle = low + ((high - low) >> 1);
                ushort candidate = _handlers[middle].EventType;
                if (candidate == eventType) return _handlers[middle];
                if (candidate < eventType) low = middle + 1;
                else high = middle - 1;
            }
            return null;
        }
    }
}
