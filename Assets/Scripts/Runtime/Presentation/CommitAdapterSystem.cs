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
    ///
    /// <para><b>D-3 M4 made the first sentence true (C-D3-2).</b> Until then this doc claimed
    /// self-confirmation and the code only computed it LOCALLY — <c>acknowledged</c> was
    /// derived per tick and never written back — so <see cref="ConfirmationFrontier"/> sat at
    /// its <c>ResetTo(0)</c> baseline forever in an offline server session. Nothing in the
    /// tree ever called <see cref="ConfirmationFrontier.AdvanceTo"/>. Every other reader of
    /// the frontier therefore read 0, and <c>DeathStateCommitSystem</c>'s despawn commit —
    /// which refuses <c>death.ahead_of_frontier</c> for any death later than the frontier —
    /// could never fire: measured <c>deathTick=9 commitTick=0 committed=0</c>. The doc and
    /// the tree disagreed and the tree won silently. Now the server writes the frontier it
    /// already computed, and <c>frontier-0-is-unusable</c> STAYS the reader-side discipline:
    /// self-confirmation makes 0 rare, not impossible, and a reader that starts treating 0
    /// as tick zero re-opens the same hole from the other side.</para>
    /// </summary>
    public sealed class CommitAdapterSystem : ISimSystem
    {
        public const uint SystemId = 30;

        [SimField(SimFieldClass.Presentation)]
        readonly CommittedEventLog _log;
        [SimField(SimFieldClass.Presentation)]
        readonly IConfirmationFrontier _frontier;

        /// <summary>
        /// The same frontier, when it is one this system may WRITE (C-D3-2/C-D3-8).
        ///
        /// <para><see cref="IConfirmationFrontier"/> is deliberately read-only:
        /// <see cref="ConfirmationFrontier.AdvanceTo"/> is not on it, so no reader — least of
        /// all a predicting client's — can advance an acknowledgement it did not receive. A
        /// server session's frontier IS a concrete <see cref="ConfirmationFrontier"/> (there
        /// is one construction site, <c>SimulationSessionCapabilities</c>), so the cast
        /// succeeds exactly where self-confirmation is legitimate and yields null everywhere
        /// else — a transport-fed or test-fake frontier is simply never written.</para>
        /// </summary>
        [SimField(SimFieldClass.Presentation)]
        readonly ConfirmationFrontier _selfConfirming;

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
            _selfConfirming = frontier as ConfirmationFrontier;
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

            // SELF-CONFIRMATION (C-D3-2), and it happens HERE — after the drain — because
            // "this tick is confirmed" and "this tick's committed effects have been applied"
            // are the same claim. A handler that threw above leaves the frontier where it
            // was, which is the fail-closed answer: an unapplied tick has not been confirmed.
            //
            // Server only. A predicting peer's frontier is fed by the transport and by
            // nothing else — advancing it locally would let a client commit its own
            // despawns, a server-authority violation dressed as a convenience (C-D3-8).
            //
            // Guarded rather than unconditional: AdvanceTo THROWS on a non-monotonic input,
            // and the frontier is one of the few places where "refuse to move backwards"
            // must not become "latch fatal because the tick did".
            if (_selfConfirming != null &&
                context.Authority == SimulationAuthority.Server &&
                acknowledged > _selfConfirming.LastAcknowledgedTick)
                _selfConfirming.AdvanceTo(acknowledged);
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
