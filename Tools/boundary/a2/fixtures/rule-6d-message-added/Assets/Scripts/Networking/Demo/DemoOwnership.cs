// PLANTED VIOLATION (A2-006 + A2-007): a third RPC appears. It has no row in
// protocol-messages.tsv and no golden schema row, and the protocol surface grew a
// message while SimulationProtocol.Version stood still.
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

        [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
        void AckDemoRpc(uint sequence)
        {
            // owner records the acknowledgement
        }

        [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
        void ResyncDemoRpc(uint sequence)
        {
            // server re-sends the authoritative state
        }
    }
}
