using System;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>Degradation state for §C2's ordered server-overrun terminal path.</summary>
    public enum ServerOverrunState : byte
    {
        Healthy = 0,
        NonessentialWorkShed = 1,
        AdmissionsRefused = 2,
        MatchAborted = 3
    }

    /// <summary>The one transition emitted by a completed logical tick, if any.</summary>
    public enum ServerOverrunAction : byte
    {
        None = 0,
        ShedNonessentialWork = 1,
        RefuseAdmissions = 2,
        AbortMatch = 3,

        /// <summary>
        /// The inverse of <see cref="RefuseAdmissions"/>: the sliding window drained back below
        /// the reopen threshold, so a recovered server admits players again (ADR-0010).
        /// </summary>
        ReopenAdmissions = 4
    }

    /// <summary>
    /// Pure decision returned after a logical tick has already run. The policy never returns a
    /// catch-up count or a permission to skip; its only outputs degrade non-gameplay work and,
    /// at the terminal state, tell the owner to end the match.
    /// </summary>
    public readonly struct ServerOverrunDecision
    {
        public readonly SimTick CompletedTick;
        public readonly ServerOverrunState State;
        public readonly ServerOverrunAction Action;
        public readonly SimDiagnosticCode DiagnosticCode;
        public readonly string ReasonCode;

        /// <summary>
        /// Lifetime overrun ticks this policy has observed. Evidence only — since ADR-0010 it is
        /// never a trigger. It is what the `overrun_count` trace field carries.
        /// </summary>
        public readonly ulong ObservedOverrunTicks;

        /// <summary>
        /// Overrun ticks inside the sliding window that ends at <see cref="CompletedTick"/>.
        /// This is the value every ladder threshold is compared against.
        /// </summary>
        public readonly ulong WindowedOverrunTicks;

        internal ServerOverrunDecision(
            SimTick completedTick,
            ServerOverrunState state,
            ServerOverrunAction action,
            string reasonCode,
            ulong observedOverrunTicks,
            ulong windowedOverrunTicks)
        {
            CompletedTick = completedTick;
            State = state;
            Action = action;
            DiagnosticCode = action == ServerOverrunAction.None
                ? SimDiagnosticCode.None
                : SimDiagnosticCode.ServerTickOverrun;
            ReasonCode = reasonCode ?? string.Empty;
            ObservedOverrunTicks = observedOverrunTicks;
            WindowedOverrunTicks = windowedOverrunTicks;
        }

        public bool NonessentialWorkEnabled =>
            State == ServerOverrunState.Healthy;

        public bool AdmissionsAllowed =>
            State < ServerOverrunState.AdmissionsRefused;

        public bool ShouldAbortMatch =>
            State == ServerOverrunState.MatchAborted;

        public bool EmittedAction => Action != ServerOverrunAction.None;
    }

    /// <summary>
    /// Deterministic, tick-driven §C2 terminal policy. The caller reports every completed
    /// logical tick after emitting the ordinary overrun metric. Overrun observations spend a
    /// bounded budget: first shed telemetry/replay, later refuse admission, finally abort.
    ///
    /// <para><b>ADR-0010 — windowed decay.</b> The budget is spent inside a <i>sliding window of
    /// completed logical ticks</i>, not over the server's whole life. An overrun stops counting
    /// once it falls out of the window, so a server that recovers walks back down: admissions
    /// reopen when the windowed count drains to the reopen threshold. Sustained overload still
    /// walks the whole ladder, because a window that keeps refilling never drains. Before
    /// ADR-0010 the counter was cumulative and every state latched, so two adjacent startup
    /// overruns closed a live server to late joiners for the rest of its life (D-9 native
    /// matrix, run 31896113150).</para>
    ///
    /// <para>Two things still latch on purpose. <see cref="ServerOverrunState.NonessentialWorkShed"/>
    /// is the floor once entered — re-enabling telemetry batching and replay recording mid-match
    /// would emit a half-recorded replay, which is a bigger design act than this policy owns.
    /// <see cref="ServerOverrunState.MatchAborted"/> is terminal: the match already ended, so the
    /// policy stops accounting entirely and every later observation is idempotent.</para>
    ///
    /// <para>The observe path is O(1), allocation-free, and integer-only. The single allocation is
    /// the window's occupancy buffer, taken once in the constructor.</para>
    /// </summary>
    public sealed class ServerOverrunTerminalPolicy
    {
        public const string ShedReasonCode = "server_overrun_shed_nonessential";
        public const string RefusedAdmissionReasonCode =
            "server_overrun_refused_admission";
        public const string ReopenedAdmissionReasonCode =
            "server_overrun_admissions_reopened";
        public const string MatchAbortedReasonCode = "server_overrun_match_aborted";

        /// <summary>
        /// Ten minutes of authoritative ticks. A window is an occupancy buffer, so the ceiling
        /// keeps a misconfiguration from allocating an unbounded one; it is not a policy claim.
        /// </summary>
        public const ulong MaxWindowTicks = 36000UL;

        readonly bool[] _windowOccupancy;
        readonly ulong _windowTicks;
        readonly ulong _shedAtWindowedOverruns;
        readonly ulong _refuseAdmissionAtWindowedOverruns;
        readonly ulong _reopenAdmissionAtWindowedOverruns;
        readonly ulong _abortAtWindowedOverruns;

        bool _hasLastTick;
        SimTick _lastTick;
        ulong _observationCursor;
        ulong _windowedOverrunTicks;
        ulong _observedOverrunTicks;
        ServerOverrunState _state;

        /// <param name="windowTicks">
        /// Length of the sliding window, in completed logical ticks. Must be at least
        /// <paramref name="abortAtWindowedOverruns"/> — a window shorter than a threshold could
        /// never reach it — and no more than <see cref="MaxWindowTicks"/>.
        /// </param>
        /// <param name="shedAtWindowedOverruns">
        /// Windowed overrun count at which telemetry/replay are shed. At least one, and strictly
        /// below refusal so no single observation can collapse the ordered ladder.
        /// </param>
        /// <param name="refuseAdmissionAtWindowedOverruns">
        /// Windowed overrun count at which admission closes. Must leave room for shedding first,
        /// so it is strictly above <paramref name="shedAtWindowedOverruns"/>.
        /// </param>
        /// <param name="reopenAdmissionAtWindowedOverruns">
        /// Windowed overrun count at or below which a refusing server admits again. Strictly
        /// below refusal, which is what makes it hysteresis rather than a flap; zero means
        /// "only once the window is completely clean".
        /// </param>
        /// <param name="abortAtWindowedOverruns">
        /// Windowed overrun count at which the match aborts. Strictly after refusal.
        /// </param>
        public ServerOverrunTerminalPolicy(
            ulong windowTicks,
            ulong shedAtWindowedOverruns,
            ulong refuseAdmissionAtWindowedOverruns,
            ulong reopenAdmissionAtWindowedOverruns,
            ulong abortAtWindowedOverruns)
        {
            if (shedAtWindowedOverruns < 1UL)
                throw new ArgumentOutOfRangeException(nameof(shedAtWindowedOverruns));
            if (refuseAdmissionAtWindowedOverruns <= shedAtWindowedOverruns)
                throw new ArgumentOutOfRangeException(
                    nameof(refuseAdmissionAtWindowedOverruns));
            if (reopenAdmissionAtWindowedOverruns >= refuseAdmissionAtWindowedOverruns)
                throw new ArgumentOutOfRangeException(
                    nameof(reopenAdmissionAtWindowedOverruns));
            if (abortAtWindowedOverruns <= refuseAdmissionAtWindowedOverruns)
                throw new ArgumentOutOfRangeException(nameof(abortAtWindowedOverruns));
            if (windowTicks < abortAtWindowedOverruns || windowTicks > MaxWindowTicks)
                throw new ArgumentOutOfRangeException(nameof(windowTicks));

            _windowTicks = windowTicks;
            _windowOccupancy = new bool[(int)windowTicks];
            _shedAtWindowedOverruns = shedAtWindowedOverruns;
            _refuseAdmissionAtWindowedOverruns = refuseAdmissionAtWindowedOverruns;
            _reopenAdmissionAtWindowedOverruns = reopenAdmissionAtWindowedOverruns;
            _abortAtWindowedOverruns = abortAtWindowedOverruns;
            _state = ServerOverrunState.Healthy;
        }

        public ServerOverrunState State => _state;

        /// <summary>Lifetime overrun ticks. Evidence only; never a trigger (ADR-0010).</summary>
        public ulong ObservedOverrunTicks => _observedOverrunTicks;

        /// <summary>Overrun ticks inside the window ending at the last observed tick.</summary>
        public ulong WindowedOverrunTicks => _windowedOverrunTicks;

        public ulong WindowTicks => _windowTicks;
        public ulong ShedAtWindowedOverruns => _shedAtWindowedOverruns;
        public ulong RefuseAdmissionAtWindowedOverruns =>
            _refuseAdmissionAtWindowedOverruns;
        public ulong ReopenAdmissionAtWindowedOverruns =>
            _reopenAdmissionAtWindowedOverruns;
        public ulong AbortAtWindowedOverruns => _abortAtWindowedOverruns;

        public bool NonessentialWorkEnabled => _state == ServerOverrunState.Healthy;
        public bool AdmissionsAllowed => _state < ServerOverrunState.AdmissionsRefused;
        public bool ShouldAbortMatch => _state == ServerOverrunState.MatchAborted;

        /// <summary>
        /// Observes exactly one already-completed logical tick. Calls must be contiguous;
        /// duplicates and gaps throw before mutation. That invariant prevents this policy from
        /// becoming a second, accidental authority for dropping accumulated simulation time —
        /// and, since ADR-0010, it is also what makes the window a true tick window: one
        /// observation is one tick of window travel, with no wall-clock input anywhere.
        /// </summary>
        public ServerOverrunDecision ObserveCompletedLogicalTick(
            SimTick completedTick,
            bool overranBudget)
        {
            if (_hasLastTick && completedTick != _lastTick.Next())
                throw new InvalidOperationException(
                    "Server overrun policy requires every completed logical tick in order; " +
                    "expected " + _lastTick.Next() + ", received " + completedTick + ".");

            _lastTick = completedTick;
            _hasLastTick = true;

            // The match already ended. Accounting stops so repeat observations are idempotent
            // and a terminated match can never be talked back down the ladder.
            if (_state == ServerOverrunState.MatchAborted)
                return new ServerOverrunDecision(
                    completedTick,
                    _state,
                    ServerOverrunAction.None,
                    string.Empty,
                    _observedOverrunTicks,
                    _windowedOverrunTicks);

            AdvanceWindow(overranBudget);

            ServerOverrunAction action = ServerOverrunAction.None;
            string reason = string.Empty;

            // Exactly one transition per completed tick, so no observation can skip a rung.
            // The windowed count moves by at most one per tick, up on an overrun and down only
            // as an old overrun leaves the window, so the ladder is walked, never jumped.
            switch (_state)
            {
                case ServerOverrunState.Healthy:
                    if (_windowedOverrunTicks >= _shedAtWindowedOverruns)
                    {
                        _state = ServerOverrunState.NonessentialWorkShed;
                        action = ServerOverrunAction.ShedNonessentialWork;
                        reason = ShedReasonCode;
                    }

                    break;

                case ServerOverrunState.NonessentialWorkShed:
                    if (_windowedOverrunTicks >= _refuseAdmissionAtWindowedOverruns)
                    {
                        _state = ServerOverrunState.AdmissionsRefused;
                        action = ServerOverrunAction.RefuseAdmissions;
                        reason = RefusedAdmissionReasonCode;
                    }

                    break;

                case ServerOverrunState.AdmissionsRefused:
                    if (_windowedOverrunTicks >= _abortAtWindowedOverruns)
                    {
                        _state = ServerOverrunState.MatchAborted;
                        action = ServerOverrunAction.AbortMatch;
                        reason = MatchAbortedReasonCode;
                    }
                    else if (_windowedOverrunTicks <= _reopenAdmissionAtWindowedOverruns)
                    {
                        _state = ServerOverrunState.NonessentialWorkShed;
                        action = ServerOverrunAction.ReopenAdmissions;
                        reason = ReopenedAdmissionReasonCode;
                    }

                    break;
            }

            return new ServerOverrunDecision(
                completedTick,
                _state,
                action,
                reason,
                _observedOverrunTicks,
                _windowedOverrunTicks);
        }

        /// <summary>
        /// Slides the window forward by one tick. The occupancy ring is indexed by observation
        /// count rather than tick value, so it stays exact across the tick counter's wrap.
        /// </summary>
        void AdvanceWindow(bool overranBudget)
        {
            int slot = (int)(_observationCursor % _windowTicks);
            if (_windowOccupancy[slot])
                _windowedOverrunTicks--;

            _windowOccupancy[slot] = overranBudget;
            if (overranBudget)
            {
                _windowedOverrunTicks++;
                _observedOverrunTicks++;
            }

            _observationCursor++;
        }
    }
}
