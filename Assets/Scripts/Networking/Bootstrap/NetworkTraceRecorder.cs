
using System.Collections.Generic;
using System;
using System.IO;
using System.Text;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Phase A1 process trace. It observes the existing session facade and NGO clock; it
    /// does not participate in authority, simulation, spawning, or transport callbacks.
    /// Enabled only when -tracePath is supplied.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkSessionController))]
    [RequireComponent(typeof(NetworkManager))]
    public sealed class NetworkTraceRecorder : MonoBehaviour
    {
        NetworkSessionController _session;
        NetworkManager _manager;
        UnityTransport _transport;
        NetworkTickSystem _tickSystem;
        StreamWriter _writer;
        LaunchConfig _config;

        double _processStartedAt;
        bool _traceInitialized;
        bool _traceUnavailable;
        bool _tickSubscribed;
        bool _everConnected;
        bool _sawClientConnection;
        bool _quitAfterClientDisconnect;
        bool _ended;
        bool _sawShuttingDown;
        bool _candidateBindRecorded;

        readonly HashSet<ulong> _everRemoteClientIds = new HashSet<ulong>();
        readonly HashSet<ulong> _completedRemoteClientIds = new HashSet<ulong>();
        int _expectedRemoteClients;
        int _clientDisconnectExitCode;
        string _clientDisconnectReason = "client_completed";
readonly HashSet<ulong> _remoteClientIds = new HashSet<ulong>();
        long _tickSample;
        double _nextFlushAt;

        const double FlushIntervalSeconds = 0.25d;

        /// <summary>
        /// Evidence arguments must work in an older scene or a stripped build as well as the
        /// current forged scene. AfterSceneLoad runs after scene Awake and before Start, so the
        /// recorder can subscribe before NetworkSessionController dispatches the requested role.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void InstallForEvidenceRun()
        {
            LaunchConfig config = LaunchConfigProvider.Current;

            if (!config.IsTracing && config.AutoQuitSeconds <= 0) return;

            var session = FindAnyObjectByType<NetworkSessionController>();
            if (session == null)
            {
                Debug.LogError("[NetworkTrace] Evidence run requested but no NetworkSessionController exists.");
                if (Application.isBatchMode) Application.Quit(3);
                return;
            }

            if (session.GetComponent<NetworkTraceRecorder>() == null)
                session.gameObject.AddComponent<NetworkTraceRecorder>();
        }

        void Awake()
        {
            _session = GetComponent<NetworkSessionController>();
            _manager = GetComponent<NetworkManager>();
            _transport = GetComponent<UnityTransport>();
            _processStartedAt = Time.realtimeSinceStartupAsDouble;
        }

        void OnEnable()
        {
            if (_session != null)
            {
                _session.StateChanged += OnStateChanged;
                _session.ClientConnected += OnClientConnected;
                _session.ClientDisconnected += OnClientDisconnected;
            }

            SimulationDiagnostics.TickOverrun += OnTickOverrun;
            Application.quitting += OnApplicationQuitting;
        }

        void OnDisable()
        {
            if (_session != null)
            {
                _session.StateChanged -= OnStateChanged;
                _session.ClientConnected -= OnClientConnected;
                _session.ClientDisconnected -= OnClientDisconnected;
            }

            SimulationDiagnostics.TickOverrun -= OnTickOverrun;
            Application.quitting -= OnApplicationQuitting;
            UnsubscribeTick();
            if (!_ended && _writer != null) End("component_disabled");
            DisposeWriter();
        }

void Update()
        {
            EnsureTraceInitialized();
            TrySubscribeTick();

            if (_ended) return;
            if (_quitAfterClientDisconnect)
            {
                EndAndQuit(_clientDisconnectReason, _clientDisconnectExitCode);
                return;
            }
            if (_config.AutoQuitSeconds <= 0) return;
            if (Now < _config.AutoQuitSeconds) return;

            bool roleMissing = _session.EffectiveRole == LaunchRole.None;
            bool startFailed = !roleMissing && !_everConnected;
            bool expectedClientsIncomplete =
                _session.EffectiveRole == LaunchRole.Server &&
                _expectedRemoteClients > 0 &&
                (_everRemoteClientIds.Count < _expectedRemoteClients ||
                 _completedRemoteClientIds.Count < _expectedRemoteClients);
            string reason = expectedClientsIncomplete ? "server_clients_incomplete" :
                startFailed ? _session.EffectiveRole.ToString().ToLowerInvariant() + "_never_connected" :
                roleMissing ? "role_missing" : "auto_quit";
            int exitCode = roleMissing ? 64 : startFailed ? 2 : expectedClientsIncomplete ? 6 : 0;
            EndAndQuit(reason, exitCode);
        }

        void OnStateChanged(NetworkSessionController.SessionState state,
                            NetworkSessionController.SessionRole role)
        {
            if (state == NetworkSessionController.SessionState.Connected)
                _everConnected = true;
            if (state == NetworkSessionController.SessionState.ShuttingDown)
                _sawShuttingDown = true;

            Write("session_state",
                ("state", state.ToString()),
                ("role", role.ToString()));

            if (state == NetworkSessionController.SessionState.Connected &&
                role == NetworkSessionController.SessionRole.Server)
                Write("server_started");

            if (state == NetworkSessionController.SessionState.Offline && _sawShuttingDown)
            {
                End("session_shutdown");
                UnsubscribeTick();
                DisposeWriter();
                // End() latches _ended, and Update() returns on `if (_ended) return;` ABOVE
                // the AutoQuitSeconds branch — so once the session has ended, the auto-quit
                // timer can never fire and an evidence run idles until something kills it.
                // A client refused at content approval takes exactly this path: it records
                // its rejection, tears the session down, and then never exits. The D-9
                // matrix requires a refused client to exit zero, and run 31883724866 spent
                // its whole AB budget waiting for one that could not.
                if (ShouldQuitAfterSessionShutdown(_config.AutoQuitSeconds))
                    Application.Quit(0);
            }
            else
            {
                TrySubscribeTick();
            }
        }

void OnClientConnected(ulong clientId)
        {
            _sawClientConnection = true;
            if (_manager != null && _manager.IsServer && clientId != NetworkManager.ServerClientId)
            {
                _remoteClientIds.Add(clientId);
                _everRemoteClientIds.Add(clientId);
            }
            Write("client_connected", ("cid", clientId));
        }

void OnClientDisconnected(ulong clientId, string reason)
        {
            Write("client_disconnected",
                ("cid", clientId),
                ("reason", reason ?? ""));

            if (_manager != null && _manager.IsServer && clientId != NetworkManager.ServerClientId)
                _remoteClientIds.Remove(clientId);

            if (_session.EffectiveRole != LaunchRole.Server || _config.AutoQuitSeconds <= 0 ||
                !_sawClientConnection || _remoteClientIds.Count != 0)
                return;

            bool strictComplete = _expectedRemoteClients > 0 &&
                _everRemoteClientIds.Count >= _expectedRemoteClients &&
                _completedRemoteClientIds.Count >= _expectedRemoteClients;
            bool legacyComplete = _expectedRemoteClients <= 0;
            _clientDisconnectReason = strictComplete || legacyComplete
                ? "client_completed" : "client_incomplete";
            _clientDisconnectExitCode = strictComplete || legacyComplete ? 0 : 6;
            _quitAfterClientDisconnect = true;
        }

void OnTickOverrun(int backlogTicks)
        {
            Write("tick_overrun",
                ("backlog_ticks", backlogTicks),
                ("reporter_instance_id", SimulationDiagnostics.LastReporterInstanceId),
                ("reporter_name", SimulationDiagnostics.LastReporterName));
        }

        void TrySubscribeTick()
        {
            if (_ended || _tickSubscribed || _manager == null || !_manager.IsListening) return;
            _tickSystem = _manager.NetworkTickSystem;
            if (_tickSystem == null) return;
            _tickSystem.Tick += OnNetworkTick;
            _tickSubscribed = true;
        }

        void UnsubscribeTick()
        {
            if (!_tickSubscribed || _tickSystem == null) return;
            _tickSystem.Tick -= OnNetworkTick;
            _tickSubscribed = false;
            _tickSystem = null;
        }

void OnNetworkTick()
        {
            if (_manager == null || _manager.NetworkTickSystem == null) return;
            NetworkTime local = _manager.NetworkTickSystem.LocalTime;
            NetworkTime server = _manager.NetworkTickSystem.ServerTime;
            _tickSample++;
            Write("tick",
                ("sample", _tickSample),
                ("n", local.Tick),
                ("t_local", local.Time),
                ("t_server", server.Time));

            DrainCommitTolerances();

            if (local.Tick % 30 != 0 || _transport == null) return;
            if (_manager.IsClient)
            {
                Write("net_metric",
                    ("cid", NetworkManager.ServerClientId),
                    ("n", local.Tick),
                    ("rtt_ms", _transport.GetCurrentRtt(NetworkManager.ServerClientId)));
                return;
            }

            if (_manager.IsServer)
            {
                foreach (ulong clientId in _remoteClientIds)
                    Write("net_metric",
                        ("cid", clientId),
                        ("n", local.Tick),
                        ("rtt_ms", _transport.GetCurrentRtt(clientId)));
            }
        }

        /// <summary>
        /// Writes the <c>commit_tolerated</c> carrier for every retired-victim tolerance the
        /// commit drain staged since the last tick.
        ///
        /// <para><b>THE GAP THIS CLOSES, measured.</b> D-2.5 registered <c>commit_tolerated</c> and
        /// the <c>commit_victim_retired</c> code that names it as its carrier, and shipped nothing
        /// that wrote either. Across 49 B1 matrix runs the count read 0 — and would have read 0
        /// however many tolerances fired, because the number never left the process. A registered
        /// carrier nobody emits is the same defect as the <c>protocol_version == 1</c> pin D-2.5
        /// repaired: a check-shaped thing that cannot report.</para>
        ///
        /// <para><b>SERVER ONLY, and the drain is unconditional.</b> The queue is drained even
        /// when this is not the server, because a queue that fills is a queue that starts dropping
        /// (<see cref="HealthTombstones.ReportsDroppedCount"/>) — the write is what is gated, not
        /// the take. <c>cid</c> is <c>ServerClientId</c> because the tolerance belongs to the
        /// session's commit drain and not to any one client; the victim is named by
        /// <c>entity</c>, which is the field a reader correlates on.</para>
        /// </summary>
        void DrainCommitTolerances()
        {
            bool write = _manager != null && _manager.IsServer;
            while (HealthTombstones.TryTakeToleratedReport(out ulong entity, out ulong tick))
            {
                if (!write) continue;
                Write("commit_tolerated",
                    ("cid", NetworkManager.ServerClientId),
                    ("entity", entity),
                    // REGISTERED-STRING-WINS, the same discipline command_missing follows: the
                    // spelling is resolved from its single declaration, never retyped here.
                    // It is a const on HealthTombstones rather than a SimDiagnosticCode member
                    // because an enum member under Assets/Scripts/Simulation/ is a protocol atom.
                    ("reason", HealthTombstones.RetiredReasonCode),
                    ("tick", tick));
            }
        }

        void OnApplicationQuitting()
        {
            End("application_quit");
        }

        /// <summary>
        /// Whether a process whose session has ended should quit itself.
        /// <para>
        /// True exactly when this is an evidence run — `-autoQuitSeconds` above zero is what
        /// marks one. An interactive session must never be quit out from under a player just
        /// because a connection dropped, and a run that was told to quit after N seconds has
        /// nothing left to do once its session is over.
        /// </para>
        /// </summary>
        internal static bool ShouldQuitAfterSessionShutdown(int autoQuitSeconds) =>
            autoQuitSeconds > 0;

        void EndAndQuit(string reason, int exitCode)
        {
            End(reason);
            if (_session != null) _session.Shutdown();
            DisposeWriter();
            Application.Quit(exitCode);
        }

        void End(string reason)
        {
            if (_ended) return;
            Write("session_end", ("reason", reason ?? ""));
            _writer?.Flush();
            _ended = true;
        }

        void Write(string eventName, params (string Key, object Value)[] fields)
        {
            if (_ended || !EnsureTraceInitialized()) return;

            try
            {
                _writer.WriteLine(NdjsonTrace.Line(Now, eventName, fields));
                if (Now >= _nextFlushAt)
                {
                    _writer.Flush();
                    _nextFlushAt = Now + FlushIntervalSeconds;
                }
            }
            catch (Exception e)
            {
                _traceUnavailable = true;
                Debug.LogError($"[NetworkTrace] Failed to write '{_config.TracePath}': {e}", this);
                DisposeWriter();
                if (Application.isBatchMode) Application.Quit(3);
            }
        }

        bool EnsureTraceInitialized()
        {
            if (_traceInitialized) return _writer != null;
            if (_traceUnavailable || _session == null) return false;

            _config = _session.LaunchConfiguration;
            if (string.IsNullOrWhiteSpace(_config.TracePath))
            {
                _traceUnavailable = true;
                return false;
            }

            try
            {
                string path = Path.GetFullPath(_config.TracePath);
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536);
                _writer = new StreamWriter(stream, new UTF8Encoding(false), 65536)
                {
                    AutoFlush = false,
                    NewLine = "\n"
                };
                _traceInitialized = true;
                _nextFlushAt = Now + FlushIntervalSeconds;

                _writer.WriteLine(NdjsonTrace.Line(Now, "session_start",
                    ("trace_schema", TarsiegeProtocol.TraceSchemaVersion),
                    ("protocol_version", TarsiegeProtocol.Version),
                    ("role", _session.EffectiveRole.ToString().ToLowerInvariant()),
                    ("role_requested", _session.ConfiguredRole.ToString().ToLowerInvariant()),
                    ("role_effective", _session.EffectiveRole.ToString().ToLowerInvariant()),
                    ("addr", _config.Address),
                    ("port", _config.Port),
                    ("listen", _config.ListenAddress),
                    ("sim_delay_ms", _config.SimulatedDelayMs),
                    ("sim_jitter_ms", _config.SimulatedJitterMs),
                    ("sim_loss_percent", _config.SimulatedLossPercent),
                    ("sim_loss_interval", _config.SimulatedLossInterval)));
                return true;
            }
            catch (Exception e)
            {
                _traceUnavailable = true;
                Debug.LogError($"[NetworkTrace] Cannot open '{_config.TracePath}': {e}", this);
                if (Application.isBatchMode) Application.Quit(3);
                return false;
            }
        }

        void DisposeWriter()
        {
            if (_writer == null) return;
            _writer.Dispose();
            _writer = null;
        }

        double Now => Time.realtimeSinceStartupAsDouble - _processStartedAt;


/// <summary>
        /// Adds a typed evidence event to the same ordered process trace. Callers must keep
        /// event schemas versioned alongside TarsiegeProtocol.TraceSchemaVersion.
        /// </summary>
        public void RecordEvidence(string eventName, params (string Key, object Value)[] fields)
        {
            if (string.IsNullOrWhiteSpace(eventName)) return;
            Write(eventName, fields);
        }

        internal void RecordCandidateBind(
            SimulationContentManifest manifest,
            byte[] payload,
            LaunchRole role)
        {
            if (_candidateBindRecorded) return;
            if (!EnsureTraceInitialized()) return;
            try
            {
                string buildGuid = Application.buildGUID;
                if (Application.isEditor && string.IsNullOrWhiteSpace(buildGuid))
                    buildGuid = "editor";
                RuntimeCandidateIdentity identity =
                    RuntimeCandidateAttestation.CaptureCurrentProcess(
                        manifest, payload, role, buildGuid);
                Write("candidate_bind",
                    ("role", identity.Role),
                    ("family_id", identity.FamilyId),
                    ("build_guid", identity.BuildGuid),
                    ("protocol_version", identity.ProtocolVersion),
                    ("manifest_format_version", identity.ManifestFormatVersion),
                    ("manifest_entry_count", identity.ManifestEntryCount),
                    ("content_hash", identity.ContentHash),
                    ("payload_hex", identity.PayloadHex),
                    ("executable_sha256", identity.ExecutableSha256));
                _candidateBindRecorded = true;
            }
            catch (Exception exception)
            {
                _traceUnavailable = true;
                Debug.LogError(
                    "[NetworkTrace] Cannot attest runtime candidate: " + exception,
                    this);
                DisposeWriter();
                if (Application.isBatchMode) Application.Quit(3);
            }
        }

public void MarkRemoteClientCompleted(ulong clientId)
        {
            if (_manager == null || !_manager.IsServer || clientId == NetworkManager.ServerClientId)
                return;
            if (_completedRemoteClientIds.Add(clientId))
                Write("client_scenario_completed",
                    ("cid", clientId),
                    ("completed", _completedRemoteClientIds.Count),
                    ("expected", _expectedRemoteClients));
        }


public void ConfigureExpectedRemoteClients(int count)
        {
            _expectedRemoteClients = Mathf.Max(0, count);
            Write("expected_clients_configured", ("count", _expectedRemoteClients));
        }

}
}
