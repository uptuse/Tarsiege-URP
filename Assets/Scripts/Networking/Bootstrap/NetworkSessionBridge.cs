using System;
using Unity.Netcode;
using UnityEngine;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Adapter from NetworkSessionController (netcode) to the Runtime-side ISessionControl
    /// seam, and the installer for NetworkMatchAuthority.
    ///
    /// Registers itself exactly the way MatchAuthority.Set is used
    /// (Runtime/Match/IMatchAuthority.cs): Tarsiege.Runtime owns the seam and binds its UI
    /// to it, Tarsiege.Networking pushes an implementation in, and no reference ever points
    /// from Runtime into Networking. That is what lets MultiplayerScreen live in
    /// Tarsiege.Runtime and still be compiled and tested by assemblies that cannot see
    /// Unity.Netcode at all.
    ///
    /// An adapter rather than making NetworkSessionController implement ISessionControl
    /// directly: the controller's ConfigureDirectConnection THROWS while a session is live,
    /// and a UI button handler must not be able to throw. The translation happens here.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkSessionController))]
    public sealed class NetworkSessionBridge : MonoBehaviour, ISessionControl
    {
        NetworkSessionController _session;
        NetworkManager _manager;
        NetworkMatchAuthority _authority;

        public SessionStatus Status { get; private set; } = SessionStatus.Offline;
        public SessionRoleKind Role { get; private set; } = SessionRoleKind.None;
        public string LastError { get; private set; } = "";

        public string Address { get; private set; } = NetworkSessionController.DefaultAddress;
        public ushort Port { get; private set; } = NetworkSessionController.DefaultPort;

        public string DefaultAddress => NetworkSessionController.DefaultAddress;
        public ushort DefaultPort => NetworkSessionController.DefaultPort;

        public bool IsSupported => _session != null;

        public event Action<SessionStatus, SessionRoleKind> StatusChanged;

        void Awake()
        {
            _session = GetComponent<NetworkSessionController>();
            _manager = GetComponent<NetworkManager>();
        }

        void OnEnable()
        {
            if (_session != null) _session.StateChanged += OnSessionStateChanged;
            SessionControl.Set(this);
        }

        void OnDisable()
        {
            if (_session != null) _session.StateChanged -= OnSessionStateChanged;
            SessionControl.Clear(this);
            UninstallAuthority();
        }

        // ----------------------------------------------------------- ISessionControl

        public bool StartHost(ushort port)
        {
            if (!Configure(DefaultAddress, port)) return false;
            InstallAuthority();
            bool ok = _session.StartHost();
            if (!ok) SyncFromSession();
            return ok;
        }

        public bool StartClient(string address, ushort port)
        {
            if (!Configure(address, port)) return false;
            InstallAuthority();
            bool ok = _session.StartClient();
            if (!ok) SyncFromSession();
            return ok;
        }

        public void Shutdown()
        {
            if (_session == null) return;
            _session.Shutdown();
            UninstallAuthority();
        }

        // ------------------------------------------------------------------ internals

        /// <summary>
        /// Swallows the controller's InvalidOperationException and reports it as a refusal
        /// instead. Reconfiguring mid-session is a UI mistake, not an exceptional condition.
        /// </summary>
        bool Configure(string address, ushort port)
        {
            if (_session == null)
            {
                LastError = "No network session controller in the scene.";
                Publish(SessionStatus.Failed, SessionRoleKind.None);
                return false;
            }

            try
            {
                _session.ConfigureDirectConnection(address, port);
                Address = string.IsNullOrWhiteSpace(address) ? DefaultAddress : address.Trim();
                Port = port == 0 ? DefaultPort : port;
                LastError = "";
                return true;
            }
            catch (InvalidOperationException e)
            {
                LastError = e.Message;
                Publish(SessionStatus.Failed, Role);
                return false;
            }
        }

        void InstallAuthority()
        {
            if (_manager == null) return;
            if (_authority == null) _authority = new NetworkMatchAuthority(_manager);
            MatchAuthority.Set(_authority);
        }

        void UninstallAuthority()
        {
            if (_authority == null) return;
            if (ReferenceEquals(MatchAuthority.Current, _authority)) MatchAuthority.Reset();
        }

        void OnSessionStateChanged(NetworkSessionController.SessionState state,
                                   NetworkSessionController.SessionRole role)
        {
            LastError = _session != null ? _session.LastError : LastError;
            Publish(Translate(state), Translate(role));

            // The authority must go the moment the session does, or MatchDirector keeps
            // deferring to a dead NetworkManager.
            if (state == NetworkSessionController.SessionState.Offline ||
                state == NetworkSessionController.SessionState.Failed)
                UninstallAuthority();
        }

        void SyncFromSession()
        {
            if (_session == null) return;
            LastError = _session.LastError;
            Publish(Translate(_session.State), Translate(_session.Role));
        }

        void Publish(SessionStatus status, SessionRoleKind role)
        {
            Status = status;
            Role = role;
            StatusChanged?.Invoke(Status, Role);
        }

        static SessionStatus Translate(NetworkSessionController.SessionState state)
        {
            switch (state)
            {
                case NetworkSessionController.SessionState.Starting: return SessionStatus.Starting;
                case NetworkSessionController.SessionState.Connected: return SessionStatus.Connected;
                case NetworkSessionController.SessionState.Failed: return SessionStatus.Failed;
                case NetworkSessionController.SessionState.ShuttingDown: return SessionStatus.ShuttingDown;
                default: return SessionStatus.Offline;
            }
        }

        static SessionRoleKind Translate(NetworkSessionController.SessionRole role)
        {
            switch (role)
            {
                case NetworkSessionController.SessionRole.Host: return SessionRoleKind.Host;
                case NetworkSessionController.SessionRole.Client: return SessionRoleKind.Client;
                case NetworkSessionController.SessionRole.Server: return SessionRoleKind.Server;
                default: return SessionRoleKind.None;
            }
        }
    }
}
