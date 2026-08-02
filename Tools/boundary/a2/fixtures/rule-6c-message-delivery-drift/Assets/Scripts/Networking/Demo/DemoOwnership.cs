// PLANTED VIOLATION (A2-006 + A2-007): AckDemoRpc is downgraded from Reliable to
// Unreliable. Delivery is part of the wire contract a peer relies on, so it is part of
// the canonical schema: the fingerprint moves (A2-006) and the code now disagrees with
// the delivery the message table declares (A2-007).
using Unity.Netcode;

namespace Tarsiege.Networking
{
    public class DemoOwnership : NetworkBehaviour
    {
        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
        void SubmitDemoRpc(uint sequence, float value)
        {
            // server applies the command
        }

        [Rpc(SendTo.Owner, Delivery = RpcDelivery.Unreliable)]
        void AckDemoRpc(uint sequence)
        {
            // owner records the acknowledgement
        }
    }
}
