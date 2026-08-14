using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Multiplayer.Tools.NetworkSimulator.Runtime;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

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
    public sealed class NetworkSessionController : MonoBehaviour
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
        public NetworkManager Manager => _manager;
        public LaunchConfig LaunchConfiguration => _launchConfig;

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
            }
        }

        void ApplyNetworkImpairment()
        {
            if (!_launchConfig.HasNetworkImpairment) return;

            var simulator = GetComponent<NetworkSimulator>();
            if (simulator == null) simulator = gameObject.AddComponent<NetworkSimulator>();
            var preset = NetworkSimulatorPreset.Create(
                "Tarsiege command line",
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

            if (_manager == null) return;
            _manager.OnServerStarted -= OnServerStarted;
            _manager.OnClientConnectedCallback -= OnClientConnected;
            _manager.OnClientDisconnectCallback -= OnClientDisconnected;
        }

        public void ConfigureDirectConnection(string newAddress, ushort newPort)
        {
            if (_manager != null && _manager.IsListening)
                throw new InvalidOperationException("Connection data cannot change while a session is active.");

            address = string.IsNullOrWhiteSpace(newAddress) ? DefaultAddress : newAddress.Trim();
            port = newPort == 0 ? DefaultPort : newPort;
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
            if (State == SessionState.Offline &&
                (_manager == null || (!_manager.IsListening && !_manager.ShutdownInProgress)))
                return;

            _explicitShutdown = true;
            if (_initialClientRetryRoutine != null)
            {
                StopCoroutine(_initialClientRetryRoutine);
                _initialClientRetryRoutine = null;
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

            LastError = "";
            LastRejectionReasonCode = "";
            _explicitShutdown = false;
            EffectiveRole = ToLaunchRole(requestedRole);
            SetState(SessionState.Starting, requestedRole);
            return true;
        }

        bool CompleteStart(bool started, string error)
        {
            if (started) return true;
            Fail(error);
            return false;
        }

        void ApplyEndpoint(bool listenOnAllInterfaces)
        {
            _transport.SetConnectionData(
                address,
                port,
                listenOnAllInterfaces ? serverListenAddress : null);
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
            _manager.NetworkConfig.ConnectionApproval = true;
            _manager.NetworkConfig.ConnectionData = ConnectionApprovalGate.BuildLocalPayload();
            _manager.ConnectionApprovalCallback = OnConnectionApproval;
        }

        void OnConnectionApproval(
            NetworkManager.ConnectionApprovalRequest request,
            NetworkManager.ConnectionApprovalResponse response)
        {
            ApprovalDecision decision = ConnectionApprovalGate.Decide(request.Payload);
            response.Approved = decision.Approved;
            response.CreatePlayerObject = decision.Approved;
            response.Pending = false;
            if (decision.Approved) return;

            // The disconnect reason IS the registered §C13 code, not a sentence about it:
            // an aggregator counts codes, and a peer that was refused should be able to
            // say why in the same vocabulary the trace uses.
            response.Reason = decision.ReasonCode;
            LastRejectionReasonCode = decision.ReasonCode;
            if (_traceRecorder != null)
                _traceRecorder.RecordEvidence(
                    "connection_approval_rejected", ("reason", decision.ReasonCode));
        }

        void OnServerStarted()
        {
            if (Role == SessionRole.Server)
                SetState(SessionState.Connected, Role);
        }

void OnClientConnected(ulong clientId)
        {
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
            SetState(SessionState.Offline, SessionRole.None);

            if (shouldRetry && _initialClientRetryRoutine == null)
                _initialClientRetryRoutine = StartCoroutine(RetryInitialClientConnection());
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
            _initialClientRetryRoutine = null;
            _initialClientRetryCount = 0;
            _hasEverConnected = false;
            _explicitShutdown = false;
            EffectiveRole = LaunchRole.None;
            LastError = "";
            LastRejectionReasonCode = "";
            SimulationDiagnostics.ResetSessionObservations();
            NetworkPlayerOwnership.ResetSessionDiagnostics();
            SetState(SessionState.Offline, SessionRole.None);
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
}
}
