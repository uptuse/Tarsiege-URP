using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Runtime-side mirror of the networking session state machine.
    ///
    /// Deliberately NOT an alias of Unity.Netcode types, and deliberately NOT named
    /// SessionState/SessionRole: NetworkSessionController already declares nested enums
    /// with those names, and two identically-named types in the same namespace tree
    /// resolve in ways people misread.
    /// </summary>
    public enum SessionStatus { Offline, Starting, Connected, Failed, ShuttingDown }

    public enum SessionRoleKind { None, Host, Client, Server }

    /// <summary>
    /// Direct-connect session control as Tarsiege.Runtime sees it.
    ///
    /// Tarsiege.Runtime must not depend on Tarsiege.Networking (IMatchAuthority.cs:8-13),
    /// so MultiplayerScreen talks to this seam and the networking assembly installs the
    /// real implementation through SessionControl.Set — exactly the shape MatchAuthority
    /// uses. No reference ever points from Runtime into Networking.
    /// </summary>
    public interface ISessionControl
    {
        SessionStatus Status { get; }
        SessionRoleKind Role { get; }

        /// <summary>Empty when there is no error. Never null.</summary>
        string LastError { get; }

        /// <summary>Last configured endpoint, so the UI can repopulate its fields.</summary>
        string Address { get; }
        ushort Port { get; }

        /// <summary>What the UI should show before the user types anything.</summary>
        string DefaultAddress { get; }
        ushort DefaultPort { get; }

        /// <summary>
        /// False when no networking implementation is installed. The UI shows an honest
        /// "unavailable" state rather than a fake Offline that looks actionable.
        /// </summary>
        bool IsSupported { get; }

        event Action<SessionStatus, SessionRoleKind> StatusChanged;

        /// <summary>False means the attempt was rejected outright; read LastError.</summary>
        bool StartHost(ushort port);
        bool StartClient(string address, ushort port);
        void Shutdown();
    }

    /// <summary>
    /// No networking assembly present, or no session object in the scene. Returns a
    /// stable, honest "offline and unavailable" rather than null, so every call site can
    /// skip its null check.
    /// </summary>
    public sealed class NullSessionControl : ISessionControl
    {
        public SessionStatus Status => SessionStatus.Offline;
        public SessionRoleKind Role => SessionRoleKind.None;
        public string LastError => "Networking is not available in this build.";
        public string Address => "127.0.0.1";
        public ushort Port => 7979;
        public string DefaultAddress => "127.0.0.1";
        public ushort DefaultPort => 7979;
        public bool IsSupported => false;

        public event Action<SessionStatus, SessionRoleKind> StatusChanged
        {
            add { }
            remove { }
        }

        public bool StartHost(ushort port) => false;
        public bool StartClient(string address, ushort port) => false;
        public void Shutdown() { }
    }

    /// <summary>
    /// Process-wide session-control holder. Defaults to the null implementation; the
    /// networking assembly swaps in a live one on enable and releases it on disable.
    /// </summary>
    public static class SessionControl
    {
        static ISessionControl _current = new NullSessionControl();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            // Only the domain-reload hook clears subscribers. Doing it inside Set(null)
            // would silently unsubscribe an open screen every time a session tore down.
            StatusChanged = null;
            Set(null);
        }

        public static ISessionControl Current => _current;

        public static SessionStatus Status => _current.Status;
        public static SessionRoleKind Role => _current.Role;
        public static string LastError => _current.LastError;
        public static bool IsSupported => _current.IsSupported;

        /// <summary>
        /// Re-broadcast of the installed implementation's event. Subscribers bind HERE,
        /// not to Current.StatusChanged — Set() rewires the inner subscription, so a
        /// screen that outlives a session swap keeps receiving without re-binding.
        /// </summary>
        public static event Action<SessionStatus, SessionRoleKind> StatusChanged;

        /// <summary>Null restores the null default rather than leaving a hole.</summary>
        public static void Set(ISessionControl control)
        {
            var next = control ?? new NullSessionControl();
            if (ReferenceEquals(next, _current)) return;

            if (_current != null) _current.StatusChanged -= Forward;
            _current = next;
            _current.StatusChanged += Forward;

            // New owner: resync listeners immediately so a screen bound before the swap
            // does not sit on a stale status until the next transition.
            Forward(_current.Status, _current.Role);
        }

        /// <summary>
        /// Release <paramref name="control"/> if it is the installed one. Ignores a stale
        /// caller, so teardown order between two session objects cannot blank a live one.
        /// </summary>
        public static void Clear(ISessionControl control)
        {
            if (!ReferenceEquals(_current, control)) return;
            Set(null);
        }

        public static void Reset() => Set(null);

        public static bool StartHost(ushort port) => _current.StartHost(port);
        public static bool StartClient(string address, ushort port) => _current.StartClient(address, port);
        public static void Shutdown() => _current.Shutdown();

        static void Forward(SessionStatus status, SessionRoleKind role) =>
            StatusChanged?.Invoke(status, role);
    }
}
