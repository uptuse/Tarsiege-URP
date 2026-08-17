using System.Collections.Generic;
using Unity.Netcode;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Session-backed <see cref="IAuthoritativeMatchRespawn"/> — the server side of the
    /// match-start respawn.
    ///
    /// <para><b>It performs nothing itself.</b> Every participant is handed to
    /// <c>NetworkPlayerOwnership.ServerRespawnForMatchStart</c>, which is the SAME place, the
    /// same order and the same calls the server-owned DEATH respawn already used: a
    /// <c>SpawnPoints</c> pick off the freshly reseeded epoch, a motor teleport that discards
    /// the frame's delta, <c>ApplyLoadout</c> for ammo and grenades, and <c>Health.Repair</c>
    /// so <c>Revived</c> fires and presentation stops thinking the player is dead. Match start
    /// IS a respawn — everyone's, at once — so writing a second placement path here would be
    /// two spellings of one act, drifting apart on the first tuning change.</para>
    ///
    /// <para><b>Why the client list and not a static registry.</b> <c>ConnectedClientsList</c>
    /// is the authority's own roster of peers with player objects, kept by NGO across
    /// connects and disconnects. A parallel static list of live components would be one more
    /// thing to reset between play sessions and one more way to hold a despawned object.
    /// It is also server-only by contract — NGO throws for anyone else — which is why the
    /// authority check below happens BEFORE the list is touched.</para>
    ///
    /// <para><b>Why a snapshot before acting.</b> Reviving raises <c>Revived</c>, and a
    /// handler that despawned anything would mutate <c>ConnectedClientsList</c> while it was
    /// being walked. The same mutation-during-iteration bug <c>MatchWorldReset</c>'s own
    /// buffer exists to avoid.</para>
    ///
    /// <para><b>Prediction.</b> A forced server-side respawn is not fought by owner
    /// prediction, because it does not compete with it: <c>OwnerCorrectionSendSystem</c>
    /// publishes the authoritative movement state of every owner every tick at 60 Hz
    /// unconditionally (§C2, ruling OQ-B1), and a cross-map placement is far past every
    /// <c>CorrectionThresholds</c> rung, so the owner takes the ladder's hard snap — exactly
    /// what it already does for a death respawn. No new reconciliation, no new message.</para>
    ///
    /// <para><b>Zero protocol atoms.</b> A sealed class in <c>Tarsiege.Networking</c>, no
    /// message, no enum, no <c>SimulationConfig</c> field, no change to any delivery or max
    /// size. The result reaches clients on the transform, correction and baseline channels
    /// that already carried a death respawn.</para>
    /// </summary>
    public sealed class NetworkMatchRespawn : IAuthoritativeMatchRespawn
    {
        readonly NetworkManager _manager;

        /// <summary>
        /// Snapshot buffer, sized for the declared 64-player ceiling (ADR-0004) so a full
        /// server's restart allocates nothing. An instance field, not a static — this object's
        /// lifetime is the session's.
        /// </summary>
        readonly List<NetworkPlayerOwnership> _buffer = new List<NetworkPlayerOwnership>(64);

        public NetworkMatchRespawn(NetworkManager manager) => _manager = manager;

        public bool TryRespawnAll(ulong matchSeed, string reasonCode, out MatchRespawnReceipt receipt)
        {
            // §C11, fail closed and BEFORE any list is read. "Not the server" covers a pure
            // client and a torn-down session alike; a blank reason is refused for the same
            // reason MatchDirector.TryAbort refuses one — an unlabelled mass reposition has
            // nothing to say for itself in a trace.
            if (_manager == null || !_manager.IsListening || !_manager.IsServer ||
                string.IsNullOrWhiteSpace(reasonCode))
            {
                receipt = new MatchRespawnReceipt(matchSeed, reasonCode, 0, 0, performed: false);
                return false;
            }

            int skipped = 0;

            _buffer.Clear();
            IReadOnlyList<NetworkClient> clients = _manager.ConnectedClientsList;
            for (int i = 0; i < clients.Count; i++)
            {
                NetworkClient client = clients[i];
                NetworkObject player = client != null ? client.PlayerObject : null;
                if (player == null)
                {
                    // A connection approved but not yet carrying a player object. Ordinary
                    // during a join, and counted rather than ignored.
                    skipped++;
                    continue;
                }

                var ownership = player.GetComponent<NetworkPlayerOwnership>();
                if (ownership == null) { skipped++; continue; }
                _buffer.Add(ownership);
            }

            int repositioned = 0;
            for (int i = 0; i < _buffer.Count; i++)
            {
                NetworkPlayerOwnership ownership = _buffer[i];
                if (ownership != null && ownership.ServerRespawnForMatchStart()) repositioned++;
                else skipped++;
            }
            _buffer.Clear();

            receipt = new MatchRespawnReceipt(
                matchSeed, reasonCode, repositioned, skipped, performed: true);
            return true;
        }
    }
}
