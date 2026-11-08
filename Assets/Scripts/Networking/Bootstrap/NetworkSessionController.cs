using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Multiplayer.Tools.NetworkSimulator.Runtime;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;


namespace Tarsiege.Networking
{
    /// <summary>
    /// Small direct-connect session facade around NGO. It deliberately contains no
    /// Lobby/Relay dependency: local host, client, and dedicated-server operation must
    /// work before cloud services are introduced.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkManager))]
    [RequireComponent(typeof(UnityTransport))]
    public sealed class NetworkSessionController : MonoBehaviour, IAuthoritativeCompletedTickObserver, IServerOverrunActionSink
    {
        public enum SessionState
        {
            Offline,
            Starting,
            Connected,
            Failed,
            ShuttingDown
        }

        public enum SessionRole
        {
            None,
            Host,
            Client,
            Server
        }

        public const string DefaultAddress = LaunchConfig.DefaultAddress;

        public const int AuthoritativeTickRate = 60;
        // A fresh transport driver gets a new UDP endpoint. Bounded retries protect
        // command-line clients from rare local/OS endpoint failures without turning
        // ordinary UI disconnects into surprise reconnections.
        const int CommandLineConnectTimeoutMs = 1000;
        const int CommandLineMaxConnectAttempts = 8;
        const int CommandLineInitialRetryLimit = 2;
        const float CommandLineInitialRetryDelaySeconds = 0.5f;

public const ushort DefaultPort = LaunchConfig.DefaultPort;

        [Header("Direct connection")]
        [SerializeField] string address = DefaultAddress;
        [SerializeField] ushort port = DefaultPort;
        [SerializeField] string serverListenAddress = "0.0.0.0";

        [Header("Lifecycle")]
        [SerializeField] bool persistAcrossScenes = true;
        [SerializeField] bool autoStartServerInBatchMode = false;

        NetworkManager _manager;
        UnityTransport _transport;
        NetworkTraceRecorder _traceRecorder;
        LaunchConfig _launchConfig;
        Coroutine _initialClientRetryRoutine;
        Coroutine _shutdownRoutine;
        int _initialClientRetryCount;
        bool _hasEverConnected;
        bool _explicitShutdown;
        SimulationContentManifest _sessionContentManifest;
        byte[] _connectionApprovalPayload;
        bool _logicalSessionTerminal = true;
        bool _terminalFinalizerPending;


        SimulationHost _serverOverrunSource;
        IAuthoritativeMatchTermination _serverMatchTermination;
        IServerNonessentialWorkControl _serverNonessentialWork;
        ServerOverrunRuntime _serverOverrun;

        LateJoinAdmission _lateJoinAdmission = new LateJoinAdmission();
        readonly HashSet<ulong> _contentApprovedClients = new HashSet<ulong>();
        SimTick _lastAuthoritativeCompletedTick;
        bool _sceneSynchronizationSubscribed;
bool _serverOverrunShutdownPending;



        public SessionState State { get; private set; } = SessionState.Offline;
        public SessionRole Role { get; private set; } = SessionRole.None;
        public LaunchRole ConfiguredRole => _launchConfig.Role;
        public LaunchRole EffectiveRole { get; private set; } = LaunchRole.None;
        public string LastError { get; private set; } = "";

        /// <summary>
        /// The registered §C13 code from the most recent approval refusal this server
        /// issued, or empty. A code, never a sentence — an operator counting refusals
        /// needs a value that aggregates.
        /// </summary>
        public string LastRejectionReasonCode { get; private set; } = "";
        public ServerOverrunState ServerOverrunState =>
            _serverOverrun != null ? _serverOverrun.State : ServerOverrunState.Healthy;

        // §C2 is zero-tolerance about *reporting* overruns; ADR-0010 makes the ladder's
        // trigger a sliding window instead of a lifetime count, because a lifetime count
        // means one transient startup hiccup closes a community server to late joiners for
        // the rest of its life (D-9 native matrix: RefuseAdmissions at overrun_count 2, on a
        // 2-tick backlog, 2.4 s after start). All five values are windowed-overrun counts
        // over the last OverrunWindowTicks completed logical ticks. They are operational
        // policy, not Simulation protocol constants, and are emitted with every action.
        //
        //   window  600 ticks = 10 s at 60 Hz — "is the server unhealthy *now*"
        //   shed      6 (1% of the window)  — more than a blip; drop telemetry/replay
        //   refuse  150 (25% of the window) — a quarter of the last 10 s ran late: add no load
        //   reopen   30 (5% of the window)  — hysteresis; guaranteed reachable within one
        //                                     clean window, so recovery is bounded at 10 s
        //   abort   300 (50% of the window) — half of the last 10 s ran late while already
        //                                     refusing: the match cannot be served
        public static ulong OverrunWindowTicks => 600UL;
        public static ulong ShedAtWindowedOverruns => 6UL;
        public static ulong RefuseAdmissionAtWindowedOverruns => 150UL;
        public static ulong ReopenAdmissionAtWindowedOverruns => 30UL;
        public static ulong AbortAtWindowedOverruns => 300UL;

        public NetworkManager Manager => _manager;
        public LaunchConfig LaunchConfiguration => _launchConfig;
        NetworkTraceRecorder TraceRecorder =>
            _traceRecorder != null
                ? _traceRecorder
                : (_traceRecorder = GetComponent<NetworkTraceRecorder>());

        public event Action<SessionState, SessionRole> StateChanged;
        public event Action<ulong> ClientConnected;
        public event Action<ulong, string> ClientDisconnected;

        void Awake()
        {
            _manager = GetComponent<NetworkManager>();
            _transport = GetComponent<UnityTransport>();
            _traceRecorder = GetComponent<NetworkTraceRecorder>();

            _launchConfig = LaunchConfigProvider.Current;
            IReadOnlyList<string> diagnostics = LaunchConfigProvider.Diagnostics;

            address = _launchConfig.Address;
            port = _launchConfig.Port;
            serverListenAddress = _launchConfig.ListenAddress;

            for (int i = 0; i < diagnostics.Count; i++)
                Debug.LogWarning($"[NetworkSession] launch argument ignored: {diagnostics[i]}", this);

            if (_manager.NetworkConfig.NetworkTransport == null)
                _manager.NetworkConfig.NetworkTransport = _transport;

            _manager.NetworkConfig.TickRate = AuthoritativeTickRate;
_manager.NetworkConfig.ProtocolVersion = TarsiegeProtocol.Version;

            // Discovery rides on the session object rather than the scene, so no forge
            // output changes and there is nothing to re-emit. It is inert without
            // -registryUrl: see ServerHeartbeat, which is off by default and silent.
            if (GetComponent<ServerHeartbeat>() == null) gameObject.AddComponent<ServerHeartbeat>();

            if (persistAcrossScenes)
                DontDestroyOnLoad(gameObject);
        }

        void OnEnable()
        {
            _manager.OnServerStarted += OnServerStarted;
            _manager.OnClientConnectedCallback += OnClientConnected;
            _manager.OnClientDisconnectCallback += OnClientDisconnected;
        }

        void Start()
        {
            ApplyNetworkImpairment();

            LaunchRole requested = _launchConfig.Role;
#if UNITY_SERVER
            if (requested != LaunchRole.None && requested != LaunchRole.Server)
                Debug.LogWarning(
                    $"[NetworkSession] UNITY_SERVER forces role Server; ignoring {requested}.", this);
            requested = LaunchRole.Server;
#else
            if (requested == LaunchRole.None && Application.isBatchMode && !Application.isEditor &&
                autoStartServerInBatchMode)
                requested = LaunchRole.Server;
#endif
            EffectiveRole = requested;

            switch (requested)
            {
                case LaunchRole.Host:
                    StartHost();
                    break;
                case LaunchRole.Client:
                    StartClient();
                    break;
                case LaunchRole.Server:
                    StartServer();
                    break;
                default:
                    if (EnsureSessionContentOwnership()) RecordCandidateBind();
                    break;
            }
        }

        void ApplyNetworkImpairment()
        {
            if (!_launchConfig.HasNetworkImpairment) return;

            var simulator = GetComponent<NetworkSimulator>();
            if (simulator == null) simulator = gameObject.AddComponent<NetworkSimulator>();
            var preset = NetworkSimulatorPreset.Create(
                "Let Gravity Wait command line",
                "Deterministic Phase A1 evidence condition",
                _launchConfig.SimulatedDelayMs,
                _launchConfig.SimulatedJitterMs,
                _launchConfig.SimulatedLossInterval,
                _launchConfig.SimulatedLossPercent);
            simulator.ChangeConnectionPreset(preset);
            Debug.Log(
                $"[NetworkSession] simulator delay={_launchConfig.SimulatedDelayMs}ms " +
                $"jitter={_launchConfig.SimulatedJitterMs}ms " +
                $"loss={_launchConfig.SimulatedLossPercent}% " +
                $"interval={_launchConfig.SimulatedLossInterval}", this);
        }

void OnDisable()
        {
            if (_initialClientRetryRoutine != null)
            {
                StopCoroutine(_initialClientRetryRoutine);
                _initialClientRetryRoutine = null;
            }

            if (_shutdownRoutine != null)
            {
                StopCoroutine(_shutdownRoutine);
                _shutdownRoutine = null;
            }

            if (_manager != null)
            {
                UnsubscribeSceneSynchronization();
                _manager.OnServerStarted -= OnServerStarted;
                _manager.OnClientConnectedCallback -= OnClientConnected;
                _manager.OnClientDisconnectCallback -= OnClientDisconnected;

                if (!_logicalSessionTerminal)
                {
                    ClearConnectionApprovalReferences();
                    if (_manager.IsListening || _manager.ShutdownInProgress)
                        _manager.Shutdown(true);
                }
            }

            CompleteTerminalWhenNgoStops(SessionState.Offline, "");
        }

void OnDestroy()
        {
            if (_manager != null && !_logicalSessionTerminal &&
                (_manager.IsListening || _manager.ShutdownInProgress))
            {
                ClearConnectionApprovalReferences();
                _manager.Shutdown(true);
            }

            CompleteTerminalWhenNgoStops(SessionState.Offline, "");
        }

        public void ConfigureDirectConnection(string newAddress, ushort newPort)
        {
            if (_manager != null && _manager.IsListening)
                throw new InvalidOperationException("Connection data cannot change while a session is active.");

            address = string.IsNullOrWhiteSpace(newAddress) ? DefaultAddress : newAddress.Trim();
            port = newPort == 0 ? DefaultPort : newPort;
        }

public void ConfigureAuthoritativeOverrun(
            SimulationHost source,
            IAuthoritativeMatchTermination matchTermination,
            IServerNonessentialWorkControl nonessentialWork = null)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (matchTermination == null)
                throw new ArgumentNullException(nameof(matchTermination));
            if (_serverOverrunSource != null && _serverOverrunSource != source)
                throw new InvalidOperationException(
                    "A network session may bind exactly one authoritative simulation host.");

            _serverOverrunSource = source;
            _serverMatchTermination = matchTermination;
            _serverNonessentialWork = nonessentialWork ?? new NoNonessentialServerWork();
            source.BindCompletedTickObserver(this);

            if (Role == SessionRole.Host || Role == SessionRole.Server)
                ArmServerOverrun();
        }

void ArmServerOverrun()
        {
            if (_serverOverrunSource == null)
                return;
            _serverOverrun = new ServerOverrunRuntime(
                _serverOverrunSource.SessionGeneration,
                OverrunWindowTicks,
                ShedAtWindowedOverruns,
                RefuseAdmissionAtWindowedOverruns,
                ReopenAdmissionAtWindowedOverruns,
                AbortAtWindowedOverruns,
                _serverNonessentialWork,
                _serverMatchTermination,
                this);
            _serverOverrunShutdownPending = false;
        }

public bool TryGetServerOverrunAdmissionRefusal(out string reasonCode)
        {
            if (_serverOverrun != null && !_serverOverrun.AdmissionsAllowed)
            {
                reasonCode =
                    ServerOverrunTerminalPolicy.RefusedAdmissionReasonCode;
                return true;
            }

            reasonCode = string.Empty;
            return false;
        }




        public bool StartHost()
        {
            if (!CanStart(SessionRole.Host)) return false;
            ApplyEndpoint(listenOnAllInterfaces: true);
            ApplyConnectionApproval();
            return CompleteStart(_manager.StartHost(), "NGO failed to start the host.");
        }

public bool StartClient()
        {
            if (!CanStart(SessionRole.Client)) return false;

            _explicitShutdown = false;
            ApplyEndpoint(listenOnAllInterfaces: false);
            ApplyConnectionApproval();
            ApplyCommandLineClientConnectionPolicy();
            return CompleteStart(_manager.StartClient(), "NGO failed to start the client.");
        }

        public bool StartServer()
        {
            if (!CanStart(SessionRole.Server)) return false;
            ApplyEndpoint(listenOnAllInterfaces: true);
            ApplyConnectionApproval();
            return CompleteStart(_manager.StartServer(), "NGO failed to start the server.");
        }

        public void Shutdown()
        {
            _explicitShutdown = true;
            if (_initialClientRetryRoutine != null)
            {
                StopCoroutine(_initialClientRetryRoutine);
                _initialClientRetryRoutine = null;
            }

            if (State == SessionState.Offline &&
                (_manager == null || (!_manager.IsListening && !_manager.ShutdownInProgress)))
            {
                CompleteTerminalSession(SessionState.Offline, "");
                return;
            }

            SetState(SessionState.ShuttingDown, Role);
            if (_manager != null && _manager.IsListening && !_manager.ShutdownInProgress)
                _manager.Shutdown();
            EnsureShutdownCompletion();
        }

        bool CanStart(SessionRole requestedRole)
        {
            if (_manager == null || _transport == null)
            {
                Fail("NetworkManager or UnityTransport is missing.");
                return false;
            }

            if (_manager.ShutdownInProgress || State == SessionState.ShuttingDown)
            {
                LastError = "The previous network session is still shutting down.";
                return false;
            }

            if (_manager.IsListening || State == SessionState.Starting)
            {
                Fail("A network session is already active or starting.");
                return false;
            }

            if (!EnsureSessionContentOwnership())
                return false;

            LastError = "";
            LastRejectionReasonCode = "";
            _explicitShutdown = false;
            EffectiveRole = ToLaunchRole(requestedRole);
            RecordCandidateBind();
            if (requestedRole == SessionRole.Host || requestedRole == SessionRole.Server)
                ArmServerOverrun();

            SetState(SessionState.Starting, requestedRole);
            return true;
        }

        bool CompleteStart(bool started, string error)
        {
            if (started) return true;

            Debug.LogError($"[NetworkSession] {error}", this);
            if (_manager != null &&
                (_manager.IsListening || _manager.ShutdownInProgress))
            {
                ClearConnectionApprovalReferences();
                if (!_manager.ShutdownInProgress)
                    _manager.Shutdown(true);
            }

            CompleteTerminalWhenNgoStops(SessionState.Failed, error);
            return false;
        }

        void ApplyEndpoint(bool listenOnAllInterfaces)
        {
            _transport.SetConnectionData(
                address,
                port,
                listenOnAllInterfaces ? serverListenAddress : null);

            // UTP's default MaxPacketQueueSize (128) saturates at the 64-player design
            // point: in the first native c64 run the server's baseline/spawn traffic
            // filled the queue ~9s in, "send queue full" errors flooded (507+ on single
            // connections), and the last 13 of 64 handshakes starved forever — c08/c16
            // passed untouched. 4096 covers 64 clients x 30Hz snapshots with headroom
            // for spawn bursts, at ~6MB of preallocated queue — nothing on a server.
            // Send queue likewise, for the same burst profile. Transport config only:
            // zero protocol bytes, zero behavior change below saturation.
            _transport.MaxPacketQueueSize = 4096;
            _transport.MaxSendQueueSize = 4096 * 1400;
        }

        /// <summary>
        /// Step 4-minimal: §C8 connection approval on PROTOCOL VERSION. Both halves are
        /// installed on every role — a host is a server with a local client, and the
        /// local client's payload has to satisfy the same gate as anyone else's, or the
        /// check would be one that only ever runs against strangers.
        ///
        /// <para>This touches no <c>[Rpc]</c>, no <c>NetworkVariable</c> and no message
        /// struct: <c>NetworkConfig.ConnectionData</c> is NGO's own client-supplied blob
        /// on the existing connect handshake, so the Tarsiege message surface — and with
        /// it the A2-006 fingerprint — is unmoved. That was verified by diffing
        /// <c>--print-surface</c> across this change, not assumed.</para>
        /// </summary>
        void ApplyConnectionApproval()
        {
            if (_connectionApprovalPayload == null ||
                _connectionApprovalPayload.Length != ConnectionApprovalGate.PayloadBytes)
                throw new InvalidOperationException(
                    "Connection approval cannot be applied without the logical session payload.");

            _manager.NetworkConfig.ConnectionApproval = true;
            _manager.NetworkConfig.ConnectionData = _connectionApprovalPayload;
            _manager.ConnectionApprovalCallback = OnConnectionApproval;
        }

        void OnConnectionApproval(
            NetworkManager.ConnectionApprovalRequest request,
            NetworkManager.ConnectionApprovalResponse response)
        {
            if (TryGetServerOverrunAdmissionRefusal(out string overrunReason))
            {
                _contentApprovedClients.Remove(request.ClientNetworkId);
                response.Approved = false;
                response.CreatePlayerObject = false;
                response.Pending = false;
                response.Reason = overrunReason;
                LastRejectionReasonCode = overrunReason;
                if (TraceRecorder != null)
                    TraceRecorder.RecordEvidence(
                        "connection_approval_rejected",
                        ("cid", request.ClientNetworkId),
                        ("reason", LastRejectionReasonCode));
                return;
            }

            ApprovalDecision decision = ConnectionApprovalGate.Decide(
                request.Payload, _sessionContentManifest.Hash);
            response.Approved = decision.Approved;
            // D7 owns activation. Approval creates a connected observer with no player
            // object; the player is spawned only after scene, content and baseline proof.
            response.CreatePlayerObject = false;
            response.Pending = false;
            if (decision.Approved)
            {
                _contentApprovedClients.Add(request.ClientNetworkId);
                TraceRecorder?.RecordEvidence(
                    "connection_approval_accepted",
                    ("cid", request.ClientNetworkId));
                return;
            }

            _contentApprovedClients.Remove(request.ClientNetworkId);
            response.Reason = decision.ReasonCode;
            LastRejectionReasonCode = decision.ReasonCode;
            if (TraceRecorder != null)
                TraceRecorder.RecordEvidence(
                    "connection_approval_rejected",
                    ("cid", request.ClientNetworkId),
                    ("reason", decision.ReasonCode));
        }

        void OnServerStarted()
        {
            SubscribeSceneSynchronization();
            if (Role == SessionRole.Server)
                SetState(SessionState.Connected, Role);
        }

        void OnClientConnected(ulong clientId)
        {
            if (_manager != null && _manager.IsServer)
            {
                // THE ADMISSION-TABLE CEILING. Begin's result is read, not discarded:
                // past LateJoinAdmission.ClientCapacity there is no slot, so no
                // acknowledgement deadline can ever run for this client. The disconnect
                // is deliberately NOT issued here — every refusal leaves the session
                // through the one named path in ProcessLateJoinAdmissions, which
                // Evaluate now reports the same refusal to on the very next tick, and
                // nothing disconnects from inside NGO's own connect callback.
                LateJoinAdmissionDecision admitted =
                    _lateJoinAdmission.Begin(clientId, _lastAuthoritativeCompletedTick);
                if (admitted.CapacityExhausted)
                {
                    ClientConnected?.Invoke(clientId);
                    return;
                }

                if (_contentApprovedClients.Contains(clientId))
                    _lateJoinAdmission.Acknowledge(
                        clientId,
                        LateJoinAcknowledgement.ContentCompatible,
                        _lastAuthoritativeCompletedTick);

                if (clientId == NetworkManager.ServerClientId ||
                    !_manager.NetworkConfig.EnableSceneManagement)
                    _lateJoinAdmission.Acknowledge(
                        clientId,
                        LateJoinAcknowledgement.SceneReady,
                        _lastAuthoritativeCompletedTick);

                // The server/host's local process already owns the authoritative world;
                // it has no remote baseline transport to acknowledge.
                if (clientId == NetworkManager.ServerClientId)
                    _lateJoinAdmission.Acknowledge(
                        clientId,
                        LateJoinAcknowledgement.BaselineApplied,
                        _lastAuthoritativeCompletedTick);
            }

            if (clientId == _manager.LocalClientId)
            {
                _hasEverConnected = true;
                _initialClientRetryCount = 0;
                _initialClientRetryRoutine = null;
                SetState(SessionState.Connected, Role);
            }

            ClientConnected?.Invoke(clientId);
        }

        void OnClientDisconnected(ulong clientId)
        {
            _contentApprovedClients.Remove(clientId);
            _lateJoinAdmission.Remove(clientId);

            string reason = _manager != null ? _manager.DisconnectReason : "";
            ClientDisconnected?.Invoke(clientId, reason);

            if (_manager == null || clientId != _manager.LocalClientId) return;

            if (_explicitShutdown || State == SessionState.ShuttingDown)
            {
                EnsureShutdownCompletion();
                return;
            }

            LastError = reason ?? "";
            bool shouldRetry = IsInitialCommandLineRetryEligible(
                _launchConfig.Role,
                _hasEverConnected,
                _explicitShutdown,
                _initialClientRetryCount,
                LastError);

            if (shouldRetry)
            {
                SetState(SessionState.Offline, SessionRole.None);
                if (_initialClientRetryRoutine == null)
                    _initialClientRetryRoutine =
                        StartCoroutine(RetryInitialClientConnection());
                return;
            }

            SessionRole disconnectedRole = Role;
            SetState(SessionState.ShuttingDown, disconnectedRole);
            if (_manager.IsListening && !_manager.ShutdownInProgress)
                _manager.Shutdown();
            EnsureShutdownCompletion();
        }

        void SubscribeSceneSynchronization()
        {
            if (_sceneSynchronizationSubscribed || _manager == null ||
                !_manager.IsServer || !_manager.NetworkConfig.EnableSceneManagement ||
                _manager.SceneManager == null)
                return;
            _manager.SceneManager.OnSynchronizeComplete +=
                OnSceneSynchronizationComplete;
            _sceneSynchronizationSubscribed = true;
        }

        void UnsubscribeSceneSynchronization()
        {
            if (!_sceneSynchronizationSubscribed)
                return;
            if (_manager != null && _manager.SceneManager != null)
                _manager.SceneManager.OnSynchronizeComplete -=
                    OnSceneSynchronizationComplete;
            _sceneSynchronizationSubscribed = false;
        }

        void OnSceneSynchronizationComplete(ulong clientId)
        {
            if (_manager == null || !_manager.IsServer)
                return;
            _lateJoinAdmission.Acknowledge(
                clientId,
                LateJoinAcknowledgement.SceneReady,
                _lastAuthoritativeCompletedTick);
        }

        void ProcessLateJoinAdmissions(SimTick completedTick)
        {
            if (_manager == null || !_manager.IsServer)
                return;

            IReadOnlyList<ulong> connected = _manager.ConnectedClientsIds;
            for (int i = connected.Count - 1; i >= 0; i--)
            {
                ulong clientId = connected[i];
                if (clientId != NetworkManager.ServerClientId)
                {
                    BaselineSnapshotSendSystem sender =
                        SandboxSimulationSessionInstaller.BaselineSender;
                    if (sender != null &&
                        sender.IsLateJoinBaselineComplete(clientId))
                        _lateJoinAdmission.Acknowledge(
                            clientId,
                            LateJoinAcknowledgement.BaselineApplied,
                            completedTick);
                }

                LateJoinAdmissionDecision decision =
                    _lateJoinAdmission.Evaluate(clientId, completedTick);
                if (decision.ShouldDisconnect)
                {
                    RejectLateJoin(clientId, decision);
                    continue;
                }
                if (decision.IsActivatable && !decision.Activated)
                    ActivateLateJoin(clientId, completedTick);
            }
        }

        void RejectLateJoin(
            ulong clientId,
            in LateJoinAdmissionDecision decision)
        {
            string reason = SimDiagnosticCodes.ToRegisteredCode(
                SimDiagnosticCode.LateJoinNotReady);
            LastRejectionReasonCode = reason;
            TraceRecorder?.RecordEvidence(
                "late_join_rejected",
                ("cid", clientId),
                ("missing", (byte)decision.Missing),
                ("reason", reason));
            _manager.DisconnectClient(clientId, reason);
        }

        void ActivateLateJoin(ulong clientId, SimTick completedTick)
        {
            if (!_manager.ConnectedClients.TryGetValue(
                    clientId, out NetworkClient client))
                return;

            if (client.PlayerObject == null)
            {
                GameObject prefab = _manager.NetworkConfig.PlayerPrefab;
                NetworkObject prefabNetworkObject =
                    prefab != null ? prefab.GetComponent<NetworkObject>() : null;
                if (prefabNetworkObject == null)
                {
                    RejectLateJoin(
                        clientId,
                        _lateJoinAdmission.Evaluate(clientId, completedTick));
                    return;
                }

                GameObject instance = Instantiate(
                    prefab, prefab.transform.position, prefab.transform.rotation);
                NetworkObject networkObject = instance.GetComponent<NetworkObject>();
                try
                {
                    networkObject.SpawnAsPlayerObject(clientId, false);
                    TraceRecorder?.RecordEvidence(
                        "player_spawned",
                        ("cid", clientId),
                        ("entity", networkObject.NetworkObjectId));
                }
                catch
                {
                    Destroy(instance);
                    throw;
                }
            }

            LateJoinAdmissionDecision activated =
                _lateJoinAdmission.Activate(clientId, completedTick);
            if (!activated.Activated)
                throw new InvalidOperationException(
                    "D7 player spawn completed without an active admission decision.");

            TraceRecorder?.RecordEvidence(
                "late_join_activated",
                ("cid", clientId),
                ("completed_tick", completedTick.Value));
        }


        void EnsureShutdownCompletion()
        {
            if (_shutdownRoutine != null || State == SessionState.Offline)
                return;

            if (_manager == null || (!_manager.IsListening && !_manager.ShutdownInProgress))
            {
                CompleteSessionShutdown();
                return;
            }

            _shutdownRoutine = StartCoroutine(CompleteShutdownWhenNgoStops());
        }

        IEnumerator CompleteShutdownWhenNgoStops()
        {
            while (_manager != null && (_manager.IsListening || _manager.ShutdownInProgress))
                yield return null;

            _shutdownRoutine = null;
            CompleteSessionShutdown();
        }

        void CompleteSessionShutdown()
        {
            CompleteTerminalSession(SessionState.Offline, "");
        }

void CompleteTerminalSession(SessionState finalState, string error)
        {
            CompleteLogicalSessionContent();
            UnsubscribeSceneSynchronization();
            _contentApprovedClients.Clear();
            _lateJoinAdmission = new LateJoinAdmission();
            _lastAuthoritativeCompletedTick = default;
            _initialClientRetryRoutine = null;
            _shutdownRoutine = null;
            _initialClientRetryCount = 0;
            _hasEverConnected = false;
            _serverOverrun = null;
            _serverOverrunSource = null;
            _serverMatchTermination = null;
            _serverNonessentialWork = null;
            _serverOverrunShutdownPending = false;
            _terminalFinalizerPending = false;
            _explicitShutdown = false;
            EffectiveRole = LaunchRole.None;
            LastError = error ?? "";
            LastRejectionReasonCode = "";
            SimulationDiagnostics.ResetSessionObservations();
            SetState(finalState, SessionRole.None);
        }

        static LaunchRole ToLaunchRole(SessionRole role)
        {
            switch (role)
            {
                case SessionRole.Host:
                    return LaunchRole.Host;
                case SessionRole.Client:
                    return LaunchRole.Client;
                case SessionRole.Server:
                    return LaunchRole.Server;
                default:
                    return LaunchRole.None;
            }
        }

        void Fail(string error)
        {
            LastError = error ?? "";
            Debug.LogError($"[NetworkSession] {LastError}", this);
            SetState(SessionState.Failed, SessionRole.None);
        }

        void SetState(SessionState state, SessionRole role)
        {
            if (State == state && Role == role) return;
            State = state;
            Role = role;
            StateChanged?.Invoke(State, Role);
        }


void ApplyCommandLineClientConnectionPolicy()
        {
            if (_launchConfig.Role != LaunchRole.Client) return;

            _transport.ConnectTimeoutMS = CommandLineConnectTimeoutMs;
            _transport.MaxConnectAttempts = CommandLineMaxConnectAttempts;
        }

        IEnumerator RetryInitialClientConnection()
        {
            _initialClientRetryCount++;
            int retryNumber = _initialClientRetryCount;
            Debug.LogWarning(
                $"[NetworkSession] initial connection failed; retrying with a fresh transport " +
                $"endpoint ({retryNumber}/{CommandLineInitialRetryLimit}).",
                this);

            // The disconnect callback occurs inside NGO's network update. Defer teardown
            // until the next frame, then wait for the old driver to be fully gone.
            yield return null;
            if (_manager != null && (_manager.IsListening || _manager.ShutdownInProgress))
                _manager.Shutdown();

            while (_manager != null && _manager.ShutdownInProgress)
                yield return null;

            yield return new WaitForSecondsRealtime(CommandLineInitialRetryDelaySeconds);
            _initialClientRetryRoutine = null;
            if (_manager == null || _explicitShutdown || _hasEverConnected)
                yield break;

            ApplyEndpoint(listenOnAllInterfaces: false);
            ApplyConnectionApproval();
            ApplyCommandLineClientConnectionPolicy();
            SetState(SessionState.Starting, SessionRole.Client);
            CompleteStart(_manager.StartClient(), "NGO failed to restart the client.");
        }

        static bool IsInitialCommandLineRetryEligible(
            LaunchRole configuredRole,
            bool hasEverConnected,
            bool explicitShutdown,
            int retryCount,
            string reason)
        {
            return configuredRole == LaunchRole.Client &&
                   !hasEverConnected &&
                   !explicitShutdown &&
                   retryCount < CommandLineInitialRetryLimit &&
                   !string.IsNullOrEmpty(reason) &&
                   reason.IndexOf("MaxConnectionAttempts", StringComparison.Ordinal) >= 0;
        }


void LateUpdate()
        {
            if (!_serverOverrunShutdownPending) return;
            _serverOverrunShutdownPending = false;
            Shutdown();
        }


public void Record(
            in ServerOverrunDecision decision,
            int backlogTicks,
            ulong sessionGeneration)
        {
            if (TraceRecorder != null)
                TraceRecorder.RecordEvidence(
                    "server_overrun_action",
                    ("action", decision.Action.ToString()),
                    ("backlog_ticks", backlogTicks),
                    ("completed_tick", decision.CompletedTick.Value),
                    ("overrun_count", decision.ObservedOverrunTicks),
                    ("reason", decision.ReasonCode),
                    ("session_generation", sessionGeneration));
        }


        public void OnAuthoritativeCompletedTick(
            SimTick completedTick,
            int backlogTicks,
            SimulationAuthority authority,
            SimulationExecutionMode executionMode,
            ulong sessionGeneration)
        {
            _lastAuthoritativeCompletedTick = completedTick;
            ProcessLateJoinAdmissions(completedTick);

            if (_serverOverrun == null)
                throw new InvalidOperationException(
                    "A live network server tick arrived before E8 was armed.");
            _serverOverrun.OnAuthoritativeCompletedTick(
                completedTick,
                backlogTicks,
                authority,
                executionMode,
                sessionGeneration);
            if (_serverOverrun.ShutdownRequested)
                _serverOverrunShutdownPending = true;
        }


        void CompleteLogicalSessionContent()
        {
            if (_logicalSessionTerminal)
                return;

            SimulationContentManifest expected = _sessionContentManifest;
            if (expected == null ||
                !ReferenceEquals(SessionContentSnapshot.Current, expected))
                throw new InvalidOperationException(
                    "A stale logical-session controller cannot touch current session content.");

            SimulationContentManifest bound =
                SandboxSimulationSessionInstaller.BoundContentManifest;
            if (bound != null && !ReferenceEquals(bound, expected))
                throw new InvalidOperationException(
                    "A stale logical-session controller cannot tear down the current host.");

            _logicalSessionTerminal = true;
            ClearConnectionApprovalReferences();
            SandboxSimulationSessionInstaller.Teardown();
            SessionContentSnapshot.Release(expected);
            _sessionContentManifest = null;
            _connectionApprovalPayload = null;
        }

        void ClearConnectionApprovalReferences()
        {
            if (_manager == null)
                return;

            _manager.ConnectionApprovalCallback = null;
            _manager.NetworkConfig.ConnectionData = Array.Empty<byte>();
            _manager.NetworkConfig.ConnectionApproval = false;
        }

        bool EnsureSessionContentOwnership()
        {
            if (_sessionContentManifest != null && _connectionApprovalPayload != null)
                return true;
            if (!_logicalSessionTerminal)
                throw new InvalidOperationException(
                    "A live logical session has incomplete canonical-content ownership.");

            SimulationContentManifest manifest = null;
            try
            {
                manifest = SessionContentSnapshot.GetOrFreeze();
                byte[] payload =
                    ConnectionApprovalGate.BuildLocalPayload(manifest.Hash);
                if (payload == null || payload.Length != ConnectionApprovalGate.PayloadBytes)
                    throw new InvalidOperationException(
                        "The version-and-content approval payload has an invalid size.");

                _sessionContentManifest = manifest;
                _connectionApprovalPayload = payload;
                _logicalSessionTerminal = false;
                return true;
            }
            catch (Exception exception)
            {
                if (manifest != null &&
                    ReferenceEquals(SessionContentSnapshot.Current, manifest))
                {
                    SimulationContentManifest bound =
                        SandboxSimulationSessionInstaller.BoundContentManifest;
                    if (bound == null || ReferenceEquals(bound, manifest))
                    {
                        SandboxSimulationSessionInstaller.Teardown();
                        SessionContentSnapshot.Release(manifest);
                    }
                }

                Fail("Canonical session content unavailable: " + exception.Message);
                return false;
            }
        }

        void RecordCandidateBind()
        {
            if (_sessionContentManifest == null || _connectionApprovalPayload == null)
                throw new InvalidOperationException(
                    "Runtime candidate binding requires owned frozen session content.");
            TraceRecorder?.RecordCandidateBind(
                _sessionContentManifest,
                _connectionApprovalPayload,
                EffectiveRole);
        }


void CompleteTerminalWhenNgoStops(SessionState finalState, string error)
        {
            if (_terminalFinalizerPending)
                return;

            if (_manager == null ||
                (!_manager.IsListening && !_manager.ShutdownInProgress))
            {
                CompleteTerminalSession(finalState, error);
                return;
            }

            _terminalFinalizerPending = true;
            SetState(SessionState.ShuttingDown, Role);
            NetworkSessionTerminalFinalizer.Schedule(
                _manager,
                () =>
                {
                    _terminalFinalizerPending = false;
                    CompleteTerminalSession(finalState, error);
                });
        }
}
}
