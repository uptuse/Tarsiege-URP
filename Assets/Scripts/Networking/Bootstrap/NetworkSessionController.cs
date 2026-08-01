using System;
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

        public const string DefaultAddress = "127.0.0.1";
        public const ushort DefaultPort = 7979;

        [Header("Direct connection")]
        [SerializeField] string address = DefaultAddress;
        [SerializeField] ushort port = DefaultPort;
        [SerializeField] string serverListenAddress = "0.0.0.0";

        [Header("Lifecycle")]
        [SerializeField] bool persistAcrossScenes = true;
        [SerializeField] bool autoStartServerInBatchMode = true;

        NetworkManager _manager;
        UnityTransport _transport;

        public SessionState State { get; private set; } = SessionState.Offline;
        public SessionRole Role { get; private set; } = SessionRole.None;
        public string LastError { get; private set; } = "";
        public NetworkManager Manager => _manager;

        public event Action<SessionState, SessionRole> StateChanged;
        public event Action<ulong> ClientConnected;
        public event Action<ulong, string> ClientDisconnected;

        void Awake()
        {
            _manager = GetComponent<NetworkManager>();
            _transport = GetComponent<UnityTransport>();

            if (_manager.NetworkConfig.NetworkTransport == null)
                _manager.NetworkConfig.NetworkTransport = _transport;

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
#if UNITY_SERVER
            if (autoStartServerInBatchMode) StartServer();
#else
            if (Application.isBatchMode && autoStartServerInBatchMode) StartServer();
#endif
        }

        void OnDisable()
        {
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
            ApplyEndpoint(listenOnAllInterfaces: false);
            return CompleteStart(_manager.StartClient(), "NGO failed to start the client.");
        }

        public bool StartServer()
        {
            if (!CanStart(SessionRole.Server)) return false;
            ApplyCommandLineOverrides();
            ApplyEndpoint(listenOnAllInterfaces: true);
            return CompleteStart(_manager.StartServer(), "NGO failed to start the server.");
        }

        public void Shutdown()
        {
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

        void ApplyCommandLineOverrides()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg.StartsWith("-port=", StringComparison.OrdinalIgnoreCase) &&
                    ushort.TryParse(arg.Substring("-port=".Length), out ushort parsedPort) &&
                    parsedPort != 0)
                {
                    port = parsedPort;
                }
                else if (arg.StartsWith("-address=", StringComparison.OrdinalIgnoreCase))
                {
                    string parsedAddress = arg.Substring("-address=".Length).Trim();
                    if (!string.IsNullOrEmpty(parsedAddress)) address = parsedAddress;
                }
            }
        }

        void OnServerStarted()
        {
            if (Role == SessionRole.Server)
                SetState(SessionState.Connected, Role);
        }

        void OnClientConnected(ulong clientId)
        {
            if (clientId == _manager.LocalClientId)
                SetState(SessionState.Connected, Role);
            ClientConnected?.Invoke(clientId);
        }

        void OnClientDisconnected(ulong clientId)
        {
            string reason = _manager != null ? _manager.DisconnectReason : "";
            ClientDisconnected?.Invoke(clientId, reason);

            if (_manager != null && clientId == _manager.LocalClientId)
            {
                LastError = reason ?? "";
                SetState(SessionState.Offline, SessionRole.None);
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
    }
}
