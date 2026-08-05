using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// The layer-2b sink for a SERVER-AUTHORITY session. Authority never predicts (§C11),
    /// so a speculative local cue can never legitimately be raised here — and the pump
    /// still has to be given a sink, because <c>SessionCapabilitiesInstaller</c> refuses
    /// to invent a silent one.
    ///
    /// <para>So this sink is READY and REFUSES BY NAME. It is not a null object: a null
    /// object would swallow a cue that should never have existed and leave no trace. A
    /// named refusal surfaces as a rejection code in the pump's outcome, which is how a
    /// composition bug becomes visible instead of becoming a missing explosion.</para>
    ///
    /// <para>A predicting client composes a real presentation sink instead; that is C5
    /// work and deliberately not faked here.</para>
    /// </summary>
    public sealed class ServerAuthorityCueSink : ILocalCueSink
    {
        public const string RefusalCode = "cue.server_authority_never_predicts";

        public bool IsReady => true;

        public bool TryPlay(in SimulationEvent cue, out string rejectionCode)
        {
            rejectionCode = RefusalCode;
            return false;
        }
    }
}
