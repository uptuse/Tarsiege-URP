using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>Receipt proving the authoritative match ended before transport shutdown.</summary>
    public readonly struct MatchAbortReceipt
    {
        public readonly SimTick CompletedTick;
        public readonly string ReasonCode;
        public readonly bool MatchWasActive;
        public readonly bool MatchEnded;

        public MatchAbortReceipt(
            SimTick completedTick,
            string reasonCode,
            bool matchWasActive,
            bool matchEnded)
        {
            CompletedTick = completedTick;
            ReasonCode = reasonCode ?? string.Empty;
            MatchWasActive = matchWasActive;
            MatchEnded = matchEnded;
        }
    }

    /// <summary>Reason-bearing, idempotent server-side match termination seam.</summary>
    public interface IAuthoritativeMatchTermination
    {
        bool TryAbort(
            SimTick completedTick,
            string reasonCode,
            out MatchAbortReceipt receipt);
    }
}
