using System;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;

namespace Tarsiege.Networking
{
    public readonly struct NonessentialWorkShedReceipt
    {
        public readonly SimTick CompletedTick;
        public readonly string ReasonCode;
        public readonly bool TelemetryStoppedOrAbsent;
        public readonly bool ReplayStoppedOrAbsent;

        public NonessentialWorkShedReceipt(
            SimTick completedTick,
            string reasonCode,
            bool telemetryStoppedOrAbsent,
            bool replayStoppedOrAbsent)
        {
            CompletedTick = completedTick;
            ReasonCode = reasonCode ?? string.Empty;
            TelemetryStoppedOrAbsent = telemetryStoppedOrAbsent;
            ReplayStoppedOrAbsent = replayStoppedOrAbsent;
        }

        public bool Complete => TelemetryStoppedOrAbsent && ReplayStoppedOrAbsent;
    }

    public interface IServerNonessentialWorkControl
    {
        bool TryShed(
            SimTick completedTick,
            string reasonCode,
            out NonessentialWorkShedReceipt receipt);
    }

    /// <summary>
    /// Current production inventory: no telemetry batcher and no replay recorder are composed.
    /// This explicit receipt replaces scene scanning and remains swappable when either service lands.
    /// The essential NDJSON terminal-action trace is deliberately not classed as sheddable work.
    /// </summary>
    public sealed class NoNonessentialServerWork : IServerNonessentialWorkControl
    {
        bool _shed;
        NonessentialWorkShedReceipt _receipt;

        public bool TryShed(
            SimTick completedTick,
            string reasonCode,
            out NonessentialWorkShedReceipt receipt)
        {
            if (!_shed)
            {
                _receipt = new NonessentialWorkShedReceipt(
                    completedTick,
                    reasonCode,
                    telemetryStoppedOrAbsent: true,
                    replayStoppedOrAbsent: true);
                _shed = true;
            }

            receipt = _receipt;
            return receipt.Complete;
        }
    }

    public interface IServerOverrunActionSink
    {
        void Record(in ServerOverrunDecision decision, int backlogTicks, ulong sessionGeneration);
    }

    /// <summary>
    /// Production coordinator for §C2's ordered terminal ladder. It consumes only the typed
    /// serial-host callback; legacy PlayerMotor overrun diagnostics have no route into this type.
    /// The ladder's thresholds are windowed overrun counts (ADR-0010), so this type also owns the
    /// one asymmetry the window introduces: admissions come back on recovery, the shed receipt
    /// and the abort receipt do not.
    /// </summary>
    public sealed class ServerOverrunRuntime : IAuthoritativeCompletedTickObserver
    {
        readonly ulong _sessionGeneration;
        readonly ServerOverrunTerminalPolicy _policy;
        readonly IServerNonessentialWorkControl _nonessentialWork;
        readonly IAuthoritativeMatchTermination _matchTermination;
        readonly IServerOverrunActionSink _sink;

        bool _shedReceiptConfirmed;
        bool _abortReceiptConfirmed;
        MatchAbortReceipt _abortReceipt;

        public ServerOverrunRuntime(
            ulong sessionGeneration,
            ulong overrunWindowTicks,
            ulong shedAtWindowedOverruns,
            ulong refuseAdmissionAtWindowedOverruns,
            ulong reopenAdmissionAtWindowedOverruns,
            ulong abortAtWindowedOverruns,
            IServerNonessentialWorkControl nonessentialWork,
            IAuthoritativeMatchTermination matchTermination,
            IServerOverrunActionSink sink)
        {
            if (sessionGeneration == 0UL)
                throw new ArgumentOutOfRangeException(nameof(sessionGeneration));
            _sessionGeneration = sessionGeneration;
            _policy = new ServerOverrunTerminalPolicy(
                overrunWindowTicks,
                shedAtWindowedOverruns,
                refuseAdmissionAtWindowedOverruns,
                reopenAdmissionAtWindowedOverruns,
                abortAtWindowedOverruns);
            _nonessentialWork = nonessentialWork ??
                throw new ArgumentNullException(nameof(nonessentialWork));
            _matchTermination = matchTermination ??
                throw new ArgumentNullException(nameof(matchTermination));
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        }

        public ServerOverrunState State => _policy.State;
        public bool AdmissionsAllowed =>
            _shedReceiptConfirmed && _policy.AdmissionsAllowed ||
            _policy.State == ServerOverrunState.Healthy;
        public bool ShutdownRequested => _abortReceiptConfirmed;
        public MatchAbortReceipt AbortReceipt => _abortReceipt;
        public ulong OverrunWindowTicks => _policy.WindowTicks;
        public ulong ShedAtWindowedOverruns => _policy.ShedAtWindowedOverruns;
        public ulong RefuseAdmissionAtWindowedOverruns =>
            _policy.RefuseAdmissionAtWindowedOverruns;
        public ulong ReopenAdmissionAtWindowedOverruns =>
            _policy.ReopenAdmissionAtWindowedOverruns;
        public ulong AbortAtWindowedOverruns => _policy.AbortAtWindowedOverruns;
        public ulong WindowedOverrunTicks => _policy.WindowedOverrunTicks;

        public void OnAuthoritativeCompletedTick(
            SimTick completedTick,
            int backlogTicks,
            SimulationAuthority authority,
            SimulationExecutionMode executionMode,
            ulong sessionGeneration)
        {
            if (sessionGeneration != _sessionGeneration)
                throw new InvalidOperationException(
                    "A stale simulation session reported an authoritative overrun tick.");
            if (authority != SimulationAuthority.Server ||
                executionMode != SimulationExecutionMode.Live)
                throw new InvalidOperationException(
                    "Only a live server may drive the terminal overrun policy.");
            if (backlogTicks < 0)
                throw new ArgumentOutOfRangeException(nameof(backlogTicks));

            ServerOverrunDecision decision =
                _policy.ObserveCompletedLogicalTick(completedTick, backlogTicks > 0);
            if (!decision.EmittedAction) return;

            switch (decision.Action)
            {
                case ServerOverrunAction.ShedNonessentialWork:
                    if (!_nonessentialWork.TryShed(
                            completedTick,
                            decision.ReasonCode,
                            out NonessentialWorkShedReceipt shed) ||
                        !shed.Complete ||
                        shed.CompletedTick != completedTick ||
                        shed.ReasonCode != decision.ReasonCode)
                        throw new InvalidOperationException(
                            "The server overrun ladder could not prove nonessential work shed.");
                    _shedReceiptConfirmed = true;
                    break;

                case ServerOverrunAction.RefuseAdmissions:
                    if (!_shedReceiptConfirmed)
                        throw new InvalidOperationException(
                            "Admissions may not close before nonessential work is shed.");
                    break;

                // ADR-0010: the window drained, so a recovered server admits again. Nonessential
                // work stays shed — reopening admissions is reversible, restarting a replay
                // recording mid-match is not.
                case ServerOverrunAction.ReopenAdmissions:
                    if (!_shedReceiptConfirmed)
                        throw new InvalidOperationException(
                            "Admissions cannot reopen on a server that never shed or refused.");
                    if (_abortReceiptConfirmed)
                        throw new InvalidOperationException(
                            "An aborted match may not reopen admissions.");
                    break;

                case ServerOverrunAction.AbortMatch:
                    if (!_shedReceiptConfirmed)
                        throw new InvalidOperationException(
                            "A match may not abort before nonessential work is shed.");
                    if (!_matchTermination.TryAbort(
                            completedTick,
                            decision.ReasonCode,
                            out _abortReceipt) ||
                        !_abortReceipt.MatchEnded ||
                        _abortReceipt.CompletedTick != completedTick ||
                        _abortReceipt.ReasonCode != decision.ReasonCode)
                        throw new InvalidOperationException(
                            "The authoritative match did not return a valid abort receipt.");
                    _abortReceiptConfirmed = true;
                    break;

                default:
                    throw new InvalidOperationException(
                        "The server overrun policy emitted an unknown action.");
            }

            _sink.Record(decision, backlogTicks, sessionGeneration);
        }
    }
}
