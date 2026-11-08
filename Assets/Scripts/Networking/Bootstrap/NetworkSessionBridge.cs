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
        NetworkMatchRespawn _respawn;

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

        /// <summary>
        /// Installs BOTH Runtime-side session seams: who may mutate match state
        /// (<see cref="MatchAuthority"/>) and who may reposition bodies for a new match
        /// (<see cref="AuthoritativeMatchRespawn"/>). They install and release together
        /// because they answer the same question about the same session, and a process that
        /// held one without the other would be able to decide a restart it could not carry
        /// out — which is precisely the state that left match two's players standing where
        /// the horn caught them.
        ///
        /// <para>Idempotent: re-installing the same instances is a no-op in both holders.</para>
        /// </summary>
        void InstallAuthority()
        {
            if (_manager == null) return;
            if (_authority == null) _authority = new NetworkMatchAuthority(_manager);
            MatchAuthority.Set(_authority);
            if (_respawn == null) _respawn = new NetworkMatchRespawn(_manager);
            AuthoritativeMatchRespawn.Set(_respawn);
        }

        void UninstallAuthority()
        {
            // Released first and independently of the authority: Clear ignores a stale caller,
            // so an early return below must not be able to strand a live respawn seam pointing
            // at a dead NetworkManager.
            if (_respawn != null) AuthoritativeMatchRespawn.Clear(_respawn);

            if (_authority == null) return;
            if (ReferenceEquals(MatchAuthority.Current, _authority)) MatchAuthority.Reset();
        }

        void OnSessionStateChanged(NetworkSessionController.SessionState state,
                                   NetworkSessionController.SessionRole role)
        {
            // ── THE LAUNCH-CONFIG PATH INSTALLS HERE, AND THAT IS A DEFECT FIX ──────────────
            //
            // InstallAuthority used to be reachable only from StartHost/StartClient on this
            // bridge — the MULTIPLAYER SCREEN's buttons. A command-line session never touches
            // them: NetworkSessionController.Start reads the launch role and calls its OWN
            // StartServer/StartHost/StartClient. So every headless server, every dispatched
            // client and every -role host ran a whole session with the OFFLINE default
            // authority still installed — IsNetworked false, IsAuthority true on a pure
            // client — and nothing said so, because the offline default answers every
            // question plausibly.
            //
            // The consequences were not cosmetic. MatchWorldReset's §C11 refusal is keyed on
            // IsNetworked, so on a dedicated server it did not fire: match two fell through to
            // the OFFLINE local-avatar path and instantiated an unowned player rig on the
            // server, which bound LocalPlayerContext, made MatchDirector.HasLocalHuman true,
            // and by doing so stopped the unattended loop from ever scheduling match three.
            //
            // Reacting to the session's own state covers every starter — the UI, the launch
            // config, and a client's automatic retry — instead of the one that happened to be
            // written first. Starting rather than Connected, so the authority is live for the
            // same window the UI path already gave it: SetState(Starting) fires immediately
            // before NGO is asked to start, which is exactly where StartHost installs it.
            if (state == NetworkSessionController.SessionState.Starting ||
                state == NetworkSessionController.SessionState.Connected)
            {
                InstallAuthority();

                // ── AND THE SIMULATION COMPOSITION INSTALLS HERE, FOR THE SAME REASON ────────
                //
                // The block above fixed "who may mutate match state" for starters that never
                // touch this bridge's buttons. This fixes the mirror defect one layer down:
                // WHICH SIMULATION this process composed. SandboxSimulationSessionInstaller
                // decides that once, at scene load, from the immutable argv launch role — so a
                // player who double-clicks the shipped build and joins from the MULTIPLAYER
                // screen is LaunchRole.None, composes SimulationAuthority.Server, and gets a
                // null prediction path AND a null baseline applier. Their avatar then keeps the
                // position NGO instantiated it at, at 0 m/s, for the whole session, while the
                // server has them correctly on a spawn marker and every packet flows.
                //
                // Reacting to the session's own role covers every starter — the UI, the launch
                // config, and a client's automatic retry — exactly as the authority install
                // above does. Only Client recomposes: every other role already composes the
                // authority §C11 assigns it, and the call is idempotent for a -role client
                // process that reaches this seam already composed correctly.
                if (role == NetworkSessionController.SessionRole.Client)
                    SandboxSimulationSessionInstaller.EnsureComposedAsPredictingOwner();
            }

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
