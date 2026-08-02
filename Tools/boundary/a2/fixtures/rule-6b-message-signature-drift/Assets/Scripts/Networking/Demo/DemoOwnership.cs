// PLANTED VIOLATION (A2-006 + A2-007): SubmitDemoRpc gains a parameter. The signature
// is the schema, so its derived fingerprint moves: the declared fingerprint no longer
// matches it (A2-007) and the surface no longer matches the recorded version (A2-006).
// The declared 64-byte maximum still covers 12 bytes of payload plus 48 of framing, so
// nothing else fires — the two codes are the whole consequence of one added word.
using Unity.Netcode;

namespace Tarsiege.Networking
{
    public class DemoOwnership : NetworkBehaviour
    {
        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
        void SubmitDemoRpc(uint sequence, float value, byte lane)
        {
            // server applies the command
        }

        [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
        void AckDemoRpc(uint sequence)
        {
            // owner records the acknowledgement
        }
    }
}
