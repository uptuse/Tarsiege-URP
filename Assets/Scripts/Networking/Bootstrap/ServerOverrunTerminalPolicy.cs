using System;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>Latched degradation state for §C2's ordered server-overrun terminal path.</summary>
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
        AbortMatch = 3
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
        public readonly ulong ObservedOverrunTicks;

        internal ServerOverrunDecision(
            SimTick completedTick,
            ServerOverrunState state,
            ServerOverrunAction action,
            string reasonCode,
            ulong observedOverrunTicks)
        {
            CompletedTick = completedTick;
            State = state;
            Action = action;
            DiagnosticCode = action == ServerOverrunAction.None
                ? SimDiagnosticCode.None
                : SimDiagnosticCode.ServerTickOverrun;
            ReasonCode = reasonCode ?? string.Empty;
            ObservedOverrunTicks = observedOverrunTicks;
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
    /// States latch, so recovery cannot silently re-enable work during the same match.
    /// </summary>
    public sealed class ServerOverrunTerminalPolicy
    {
        public const string ShedReasonCode = "server_overrun_shed_nonessential";
        public const string RefusedAdmissionReasonCode =
            "server_overrun_refused_admission";
        public const string MatchAbortedReasonCode = "server_overrun_match_aborted";

        readonly ulong _refuseAdmissionAtOverrunTick;
        readonly ulong _abortAtOverrunTick;
        bool _hasLastTick;
        SimTick _lastTick;
        ulong _observedOverrunTicks;
        ServerOverrunState _state;

        /// <param name="refuseAdmissionAtOverrunTick">
        /// One-based observed-overrun count at which admission closes. Must leave the first
        /// overrun exclusively for shedding, so it is at least two.
        /// </param>
        /// <param name="abortAtOverrunTick">
        /// One-based observed-overrun count at which the match aborts. Must be strictly after
        /// refusal so no single observation can collapse the ordered ladder.
        /// </param>
        public ServerOverrunTerminalPolicy(
            ulong refuseAdmissionAtOverrunTick,
            ulong abortAtOverrunTick)
        {
            if (refuseAdmissionAtOverrunTick < 2UL)
                throw new ArgumentOutOfRangeException(
                    nameof(refuseAdmissionAtOverrunTick));
            if (abortAtOverrunTick <= refuseAdmissionAtOverrunTick)
                throw new ArgumentOutOfRangeException(nameof(abortAtOverrunTick));

            _refuseAdmissionAtOverrunTick = refuseAdmissionAtOverrunTick;
            _abortAtOverrunTick = abortAtOverrunTick;
            _state = ServerOverrunState.Healthy;
        }

        public ServerOverrunState State => _state;
        public ulong ObservedOverrunTicks => _observedOverrunTicks;
        public ulong RefuseAdmissionAtOverrunTick => _refuseAdmissionAtOverrunTick;
        public ulong AbortAtOverrunTick => _abortAtOverrunTick;
        public bool NonessentialWorkEnabled => _state == ServerOverrunState.Healthy;
        public bool AdmissionsAllowed => _state < ServerOverrunState.AdmissionsRefused;
        public bool ShouldAbortMatch => _state == ServerOverrunState.MatchAborted;

        /// <summary>
        /// Observes exactly one already-completed logical tick. Calls must be contiguous;
        /// duplicates and gaps throw before mutation. That invariant prevents this policy from
        /// becoming a second, accidental authority for dropping accumulated simulation time.
        /// </summary>
        public ServerOverrunDecision ObserveCompletedLogicalTick(
            SimTick completedTick,
            bool overranBudget)
        {
            if (_hasLastTick && completedTick != _lastTick.Next())
                throw new InvalidOperationException(
                    "Server overrun policy requires every completed logical tick in order; " +
                    "expected " + _lastTick.Next() + ", received " + completedTick + ".");

            ServerOverrunAction action = ServerOverrunAction.None;
            string reason = string.Empty;

            if (overranBudget && _state != ServerOverrunState.MatchAborted)
            {
                _observedOverrunTicks++;
                if (_state == ServerOverrunState.Healthy)
                {
                    _state = ServerOverrunState.NonessentialWorkShed;
                    action = ServerOverrunAction.ShedNonessentialWork;
                    reason = ShedReasonCode;
                }
                else if (_state == ServerOverrunState.NonessentialWorkShed &&
                         _observedOverrunTicks >= _refuseAdmissionAtOverrunTick)
                {
                    _state = ServerOverrunState.AdmissionsRefused;
                    action = ServerOverrunAction.RefuseAdmissions;
                    reason = RefusedAdmissionReasonCode;
                }
                else if (_state == ServerOverrunState.AdmissionsRefused &&
                         _observedOverrunTicks >= _abortAtOverrunTick)
                {
                    _state = ServerOverrunState.MatchAborted;
                    action = ServerOverrunAction.AbortMatch;
                    reason = MatchAbortedReasonCode;
                }
            }

            _lastTick = completedTick;
            _hasLastTick = true;
            return new ServerOverrunDecision(
                completedTick, _state, action, reason, _observedOverrunTicks);
        }
    }
}
