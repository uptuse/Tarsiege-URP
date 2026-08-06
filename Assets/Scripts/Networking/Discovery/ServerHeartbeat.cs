using System.Collections;
using System.Text;
using Tarsiege.Simulation;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Networking;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Advertises this dedicated server to a registry: `POST /v1/heartbeat` every
    /// `heartbeat_interval_ms`, and nothing else. `docs/DISCOVERY_PROTOCOL.md` §12 is
    /// the contract; this is its server half. Delisting is the TTL's job — see
    /// <see cref="OnDisable"/> for why the graceful deregister is not attempted.
    ///
    /// <para>OFF BY DEFAULT AND SILENT. With no `-registryUrl` the component starts, sees
    /// nothing to do, and stops — no request is made, no address is resolved, nothing
    /// phones home. That absence IS the private-server mechanism: a server nobody can
    /// find is one that never announced itself, not one that asked a registry to keep a
    /// secret.</para>
    ///
    /// <para>DEDICATED SERVERS ONLY (§C11: "host is test-only and never ships"). A listen
    /// host is refused here by name rather than by the registry's
    /// `DISCOVERY_NOT_DEDICATED`, so the operator learns it from their own log.</para>
    ///
    /// <para>THE REGISTRY IS NEVER LOAD-BEARING. Every failure is logged once and
    /// retried quietly on the next beat. A server that cannot reach the registry must
    /// keep serving the players already on it — losing a match because a listing service
    /// went down would be the worst possible trade.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ServerHeartbeat : MonoBehaviour
    {
        /// <summary>The registry advertises its own cadence; this is the documented default.</summary>
        public const float HeartbeatIntervalSeconds = 30f;

        /// <summary>Long enough for a slow VPS, short enough not to stack up beats.</summary>
        public const int TimeoutSeconds = 10;

        public const string MapId = "sandbox.01";

        DiscoveryConfig _config;
        Coroutine _loop;
        bool _warned;
        bool _registered;

        /// <summary>Beats the registry accepted. Read by the live check; zero is a fact.</summary>
        public int AcceptedBeats { get; private set; }

        /// <summary>Empty until something goes wrong; then the last reason, verbatim.</summary>
        public string LastError { get; private set; } = "";

        void Awake() => _config = LaunchConfigProvider.Discovery;

        void OnEnable()
        {
            if (_config.IsIncomplete)
                Debug.LogWarning(
                    "[ServerHeartbeat] -registryUrl was given without -serverId and/or " +
                    "-publicAddress, so this server will NOT advertise. The process cannot " +
                    "invent either: the id is the operator's name for this box and the " +
                    "public address is the one NAT presents, which a bound socket cannot see.",
                    this);

            if (!_config.WantsToAdvertise) return;

            if (LaunchConfigProvider.Current.Role != LaunchRole.Server)
            {
                Debug.LogWarning(
                    "[ServerHeartbeat] Only -role=server advertises. §C11 makes listen-host " +
                    "mode test-only, and a public registry that lists one is advertising a " +
                    "configuration the design says does not exist.", this);
                return;
            }

            if (!DiscoveryProtocol.ValidateHeartbeatConfig(
                    _config.ServerId, _config.PublicAddress, _config.ServerName, out string error))
            {
                Debug.LogWarning("[ServerHeartbeat] Not advertising: " + error, this);
                return;
            }

            _loop = StartCoroutine(HeartbeatLoop());
        }

        /// <summary>
        /// DELISTING IS THE TTL'S JOB, not this method's, and that is a correction the
        /// live check made: an earlier version tried to `POST /v1/deregister` from here
        /// and Unity answered "Coroutine couldn't be started because the game object
        /// 'NetworkSession' is inactive" — at process exit the object is already down and
        /// there are no more frames for a request to complete in. A coroutine that cannot
        /// run is worse than no coroutine: it logs an error on every clean shutdown and
        /// delists nothing.
        ///
        /// <para>The protocol already answers this. DISCOVERY_PROTOCOL.md §3 makes
        /// deregister OPTIONAL and names the TTL "the backstop for a server that dies
        /// without saying so" — and a killed process, a crashed VPS and a pulled network
        /// cable all take that path anyway, so it is the path that has to work. A stopped
        /// server disappears from the browser within `ttl_ms` (90 s).</para>
        /// </summary>
        void OnDisable()
        {
            if (_loop != null)
            {
                StopCoroutine(_loop);
                _loop = null;
            }
            _registered = false;
        }

        IEnumerator HeartbeatLoop()
        {
            var wait = new WaitForSecondsRealtime(HeartbeatIntervalSeconds);
            while (true)
            {
                // Only advertise while actually listening. Advertising a server that has
                // not started is how a browser fills with rows that refuse every join.
                if (IsListening()) yield return Beat();
                yield return wait;
            }
        }

        bool IsListening()
        {
            NetworkManager manager = NetworkManager.Singleton;
            return manager != null && manager.IsListening && manager.IsServer;
        }

        IEnumerator Beat()
        {
            string body = DiscoveryProtocol.BuildHeartbeat(
                _config.ServerId,
                _config.PublicAddress,
                LaunchConfigProvider.Current.Port,
                TarsiegeProtocol.Version,
                ContentHash(),
                DiscoveryProtocol.SanitizeForDisplay(
                    _config.ServerName.Length > 0 ? _config.ServerName : _config.ServerId),
                _config.Region,
                MapId,
                Application.version,
                PlayerCount(),
                MaxPlayers,
                passworded: false,
                dedicated: true);

            yield return Post(DiscoveryProtocol.HeartbeatPath, body, accepted =>
            {
                if (accepted)
                {
                    AcceptedBeats++;
                    _registered = true;
                    _warned = false;
                    LastError = "";
                }
            });
        }

        IEnumerator Post(string path, string body, System.Action<bool> onDone)
        {
            string endpoint = DiscoveryProtocol.Endpoint(_config.RegistryUrl, path);
            using (var request = new UnityWebRequest(endpoint, UnityWebRequest.kHttpVerbPOST))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.timeout = TimeoutSeconds;

                yield return request.SendWebRequest();

                bool ok = request.result == UnityWebRequest.Result.Success;
                if (!ok)
                {
                    string text = request.downloadHandler != null ? request.downloadHandler.text : "";
                    LastError = DiscoveryProtocol.TryParseRejection(text, out DiscoveryRejection rejection)
                        ? rejection.reason_code + ": " + rejection.detail
                        : request.error;

                    // Once, then quietly. A registry that is down for an hour must not
                    // produce an hour of identical log lines on a running match server.
                    if (!_warned)
                    {
                        _warned = true;
                        Debug.LogWarning(
                            "[ServerHeartbeat] " + path + " failed: " + LastError +
                            " — the match is unaffected; retrying every " +
                            HeartbeatIntervalSeconds + "s without logging again.", this);
                    }
                }
                onDone?.Invoke(ok);
            }
        }

        /// <summary>
        /// The real current content hash. It is DATA here, not a gate: the browser asks
        /// with `compatibility: "any"`, so the registry annotates rather than filters, and
        /// POSTURE.md's "the content hash must not gate a live connection" is untouched.
        /// Sixty-four zeroes when the manifest is not built — a shape the registry accepts
        /// and a value that is obviously not a real hash.
        /// </summary>
        static string ContentHash()
        {
            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            if (host != null && host.IsSessionBound && host.ContentHashHex.Length ==
                DiscoveryProtocol.ContentHashHexLength)
                return host.ContentHashHex;
            return new string('0', DiscoveryProtocol.ContentHashHexLength);
        }

        const int MaxPlayers = 64;

        static int PlayerCount()
        {
            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsServer) return 0;
            return Mathf.Clamp(manager.ConnectedClientsIds.Count, 0, DiscoveryProtocol.MaxPlayersCeiling);
        }
    }
}
