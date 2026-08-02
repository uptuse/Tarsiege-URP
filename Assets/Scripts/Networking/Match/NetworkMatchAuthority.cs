using Unity.Netcode;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Session-backed IMatchAuthority.
    ///
    /// Reads the manager live rather than snapshotting a bool at construction:
    /// NetworkManager.Shutdown() is not instantaneous, and a cached value would report a
    /// stale role for a frame after teardown — long enough for MatchDirector to refuse a
    /// mutation it should have allowed.
    /// </summary>
    public sealed class NetworkMatchAuthority : IMatchAuthority
    {
        readonly NetworkManager _manager;

        public NetworkMatchAuthority(NetworkManager manager) => _manager = manager;

        public bool IsNetworked => _manager != null && _manager.IsListening;

        /// <summary>
        /// Degrades to the offline answer (true) when nothing is listening, so a torn-down
        /// session can never leave MatchDirector permanently unable to mutate anything.
        /// </summary>
        public bool IsAuthority => !IsNetworked || _manager.IsServer;
    }
}
