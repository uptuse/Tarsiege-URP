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
        PlayerAvatar _avatar;

        public bool IsSeeded => _seeded;
        public int BufferedSampleCount => _buffer.Count;

        /// <summary>
        /// The most recently APPLIED aim pitch in degrees, or 0 before the first sample.
        /// Telemetry and test surface; the authoritative copy lives on the avatar.
        /// </summary>
        public float AppliedPitchDegrees { get; private set; }

        /// <summary>True once this presenter has posed a remote aim from a v13 pitch.</summary>
        public bool HasAppliedPitch { get; private set; }

        public RemoteSnapshotInsertResult Publish(
            uint tick,
            SimVec3 position,
            float headingDegrees,
            float pitchDegrees = 0f)
        {
            var sample =
                new RemoteTransformSample(tick, position, headingDegrees, pitchDegrees);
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

            ApplyAimPitch(sample.PitchDegrees);
        }

        /// <summary>
        /// v13 CONSUMPTION. The body's YAW is this transform's rotation, above; the aim PITCH is
        /// not — pitching the root would tip the capsule, the collider and the movement frame,
        /// which is a simulation change, not a cue.
        ///
        /// <para>It goes to <c>PlayerAvatar</c> instead, which is the documented single writer of
        /// <c>cameraRig.localRotation</c> on every other composition (the local look path in
        /// <c>Update</c>, and <c>SetExternalInput</c> on the server). Writing the rig from here
        /// would make two writers race inside one frame — <c>PlayerAvatar.Update</c> re-pins the
        /// rig to its own pitch every frame, so a second writer would win or lose by script
        /// order. Handing the value to the existing owner has no such ambiguity.</para>
        ///
        /// <para>ONE seam, three consumers. The camera rig carries the muzzle
        /// (<c>PrefabForge</c> parents <c>Muzzle</c> under <c>CameraRig</c>), so posing it fixes
        /// the 3P aim posture (<c>PlayerAnimationDriver.AimPitch01</c> and
        /// <c>AimWeaponSocket</c>), the replicated beam line, and the replicated tracer at once,
        /// rather than each of them reconstructing a direction of its own.</para>
        ///
        /// <para>Degrades to the pre-v13 behaviour: no avatar, or no camera rig on it, and this
        /// is a no-op — the proxy stays yaw-only, exactly as it was.</para>
        /// </summary>
        void ApplyAimPitch(float pitchDegrees)
        {
            if (_avatar == null) _avatar = GetComponent<PlayerAvatar>();
            if (_avatar == null) return;

            AppliedPitchDegrees = pitchDegrees;
            HasAppliedPitch = true;
            _avatar.SetReplicatedAimPitch(pitchDegrees);
        }




void Awake()
        {
            _networkObject = GetComponent<NetworkObject>();
            _avatar = GetComponent<PlayerAvatar>();
        }

        /// <summary>
        /// Hands the aim back. This component is the ONLY thing that ever poses a proxy's pitch,
        /// so when it stops — despawn, teardown, or a proxy promoted to a locally driven avatar —
        /// the flag has to come off with it. Left latched, a stale elevation would outlive the
        /// player it came from and the avatar would refuse its own look input forever.
        /// </summary>
        void OnDisable()
        {
            HasAppliedPitch = false;
            if (_avatar != null) _avatar.ClearReplicatedAimPitch();
        }
}
}
