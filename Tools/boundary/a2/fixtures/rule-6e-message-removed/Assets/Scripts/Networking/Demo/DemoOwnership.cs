// PLANTED VIOLATION (A2-006 + A2-007): AckDemoRpc is deleted. Removing a message is a
// §C8 schema change, not a deletion from one file: the table still declares it
// (A2-007), the goldens still freeze its schema and the surface lost a message while
// SimulationProtocol.Version stood still (A2-006).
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

    }
}
