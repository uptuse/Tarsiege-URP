using Tarsiege.Simulation;
using Unity.Netcode;
using UnityEngine;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Presentation-only remote writer. The first authoritative sample seeds the bounded
    /// buffer; this component is the sole transform writer for a remote proxy.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RemoteSnapshotPresenter : MonoBehaviour
    {
        readonly RemoteSnapshotBuffer _buffer = new RemoteSnapshotBuffer(32);
        bool _seeded;
        NetworkObject _networkObject;

        public bool IsSeeded => _seeded;
        public int BufferedSampleCount => _buffer.Count;

        public RemoteSnapshotInsertResult Publish(
            uint tick,
            SimVec3 position,
            float headingDegrees)
        {
            var sample = new RemoteTransformSample(tick, position, headingDegrees);
            RemoteSnapshotInsertResult result = _buffer.TryInsert(sample);
            if (result.Published && !_seeded)
                _seeded = true;
            return result;
        }



void LateUpdate()
        {
            if (!_seeded || _networkObject == null) return;
            var tickSystem = _networkObject.NetworkManager?.NetworkTickSystem;
            if (tickSystem == null) return;

            uint serverTick = unchecked((uint)tickSystem.ServerTime.Tick);
            if (!_buffer.TrySample(serverTick, out RemoteSnapshotSampleResult sample)) return;

            transform.SetPositionAndRotation(
                new Vector3(sample.Position.X, sample.Position.Y, sample.Position.Z),
                Quaternion.Euler(0f, sample.HeadingDegrees, 0f));
        }


    

void Awake()
        {
            _networkObject = GetComponent<NetworkObject>();
        }
}
}
