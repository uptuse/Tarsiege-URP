using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>
    /// D-3b M3 — §C16's ingress half for the owner-correction channel, and it is a separate
    /// type for the same reason <see cref="PlayerCommandIngress"/> is: <i>"the RPC body is one
    /// delegated call into the facade."</i>
    ///
    /// <para><b>WHAT §C16 PERMITS IN A TRANSPORT CALLBACK, verbatim:</b> <i>"Network callbacks
    /// only validate, parse, and enqueue bounded data. Simulation consumes it at named §C3 tick
    /// boundaries… An incoming owner correction enters a reconciliation queue, consumed at
    /// `accept commands`."</i> Validate, parse, enqueue. This type is all three and nothing
    /// else — it holds no state, touches no motor, and cannot: it has no reference to one.</para>
    ///
    /// <para><b>The parse already happened</b>, inside
    /// <see cref="OwnerCorrectionMessage.NetworkSerialize{T}"/>, which cannot refuse a
    /// malformed payload: <c>INetworkSerializable</c> has no failure channel, and throwing on
    /// the transport path is the denial-of-service primitive §C16 exists to avoid. So the
    /// failure arrives as DATA and this is the caller that must not treat a
    /// default-constructed correction as a real one — a <see cref="OwnerCorrectionMessage.DecodeCode"/> other than
    /// <see cref="SimDiagnosticCode.None"/> NEVER reaches the slot.</para>
    ///
    /// <para><b>The queue is depth-1 latest-wins</b> (ruling OQ-B6) and lives on the controller,
    /// not here — a queue in the transport layer would be a second place for a correction to
    /// wait, and §C16's whole point is that there is one.</para>
    ///
    /// <para>Zero protocol atoms: a static class in <c>Tarsiege.Networking</c>, no const, no
    /// enum, no message row.</para>
    /// </summary>
    public static class OwnerCorrectionIngress
    {
        /// <summary>
        /// Validate → enqueue. Returns whether the payload reached the controller's slot.
        ///
        /// <para><c>false</c> means one of exactly two things and the caller can tell them
        /// apart from the message itself: the payload failed to decode
        /// (<see cref="OwnerCorrectionMessage.DecodeCode"/> is set), or this process carries no
        /// prediction path to enqueue into — which is the normal state of a host, a dedicated
        /// server and the offline sandbox, all of which §C11 marks ❌.</para>
        /// </summary>
        public static bool Accept(
            in OwnerCorrectionMessage message,
            OwnerPredictionController controller)
        {
            if (message.DecodeCode != SimDiagnosticCode.None) return false;
            if (controller == null) return false;

            controller.EnqueueCorrection(message.Correction);
            return true;
        }
    }
}
