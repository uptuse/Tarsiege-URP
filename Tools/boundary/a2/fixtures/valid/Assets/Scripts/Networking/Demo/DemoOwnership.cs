// A fixture networking behaviour: two RPCs, so A2-007 has real wire members to hold
// the message table to, and A2-004 has two message IDs that must stay distinct.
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
    }
}
