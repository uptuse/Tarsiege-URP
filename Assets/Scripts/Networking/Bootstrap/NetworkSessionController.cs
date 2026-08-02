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
        LaunchConfig _launchConfig;
        Coroutine _initialClientRetryRoutine;
        int _initialClientRetryCount;
        bool _hasEverConnected;
        bool _explicitShutdown;


        public SessionState State { get; private set; } = SessionState.Offline;
        public SessionRole Role { get; private set; } = SessionRole.None;
        public LaunchRole ConfiguredRole => _launchConfig.Role;
        public LaunchRole EffectiveRole { get; private set; } = LaunchRole.None;
        public string LastError { get; private set; } = "";
        public NetworkManager Manager => _manager;
        public LaunchConfig LaunchConfiguration => _launchConfig;

        public event Action<SessionState, SessionRole> StateChanged;
        public event Action<ulong> ClientConnected;
        public event Action<ulong, string> ClientDisconnected;

        void Awake()
        {
            _manager = GetComponent<NetworkManager>();
            _transport = GetComponent<UnityTransport>();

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
            return CompleteStart(_manager.StartHost(), "NGO failed to start the host.");
        }

public bool StartClient()
        {
            if (!CanStart(SessionRole.Client)) return false;

            _explicitShutdown = false;
            ApplyEndpoint(listenOnAllInterfaces: false);
            ApplyCommandLineClientConnectionPolicy();
            return CompleteStart(_manager.StartClient(), "NGO failed to start the client.");
        }

        public bool StartServer()
        {
            if (!CanStart(SessionRole.Server)) return false;
            ApplyEndpoint(listenOnAllInterfaces: true);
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

            if (_manager == null || !_manager.IsListening)
            {
                SetState(SessionState.Offline, SessionRole.None);
                return;
            }

            SetState(SessionState.ShuttingDown, Role);
            _manager.Shutdown();
            SetState(SessionState.Offline, SessionRole.None);
        }

        bool CanStart(SessionRole requestedRole)
        {
            if (_manager == null || _transport == null)
            {
                Fail("NetworkManager or UnityTransport is missing.");
                return false;
            }

            if (_manager.IsListening || State == SessionState.Starting)
            {
                Fail("A network session is already active or starting.");
                return false;
            }

            LastError = "";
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
