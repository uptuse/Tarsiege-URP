using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Who is allowed to change match state, and whether a network session is live.
    ///
    /// docs/MULTIPLAYER_DESIGN.md puts "team assignment, match clock, score,
    /// objectives, and win state" under server authority, and forbids Tarsiege.Runtime
    /// from depending on Tarsiege.Networking. This interface is that boundary: the
    /// match simulation lives here in Runtime and asks a seam whether it may mutate,
    /// and Tarsiege.Networking later supplies a session-backed implementation without
    /// a single reference pointing the wrong way.
    /// </summary>
    public interface IMatchAuthority
    {
        /// <summary>True offline, and on the host/server. False on a remote client.</summary>
        bool IsAuthority { get; }

        /// <summary>
        /// True while a network session is running. Presentation uses this to refuse
        /// things that are only legal in a single process — freezing time being the
        /// obvious one.
        /// </summary>
        bool IsNetworked { get; }
    }

    /// <summary>Offline default: this process owns the match and nothing is networked.</summary>
    public sealed class LocalMatchAuthority : IMatchAuthority
    {
        public bool IsAuthority => true;
        public bool IsNetworked => false;
    }

    /// <summary>
    /// Process-wide authority holder. Defaults to offline; the networking assembly
    /// replaces it on session start and restores it on session end.
    /// </summary>
    public static class MatchAuthority
    {
        static IMatchAuthority _current = new LocalMatchAuthority();

        /// <summary>
        /// Raised whenever the authority is swapped. RespawnManager listens so it can
        /// retire the offline avatar the moment a session takes over — script execution
        /// order between GameBootstrap.Start and the session object's Start is undefined,
        /// and the player can also press HOST mid-session, so reacting to the transition
        /// covers every ordering instead of one.
        /// </summary>
        public static event Action<IMatchAuthority> Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            // Drop subscribers before restoring the default. With domain reload disabled
            // the delegate survives into the next play session and would fire into dead
            // objects. Same contract as LocalPlayerContext.Reset().
            Changed = null;
            _current = new LocalMatchAuthority();
        }

        public static IMatchAuthority Current => _current;

        public static bool IsAuthority => _current.IsAuthority;
        public static bool IsNetworked => _current.IsNetworked;

        /// <summary>Null restores the offline default rather than leaving a hole.</summary>
        public static void Set(IMatchAuthority authority)
        {
            var next = authority ?? new LocalMatchAuthority();
            if (ReferenceEquals(next, _current)) return;
            _current = next;
            Changed?.Invoke(_current);
        }

        /// <summary>
        /// Restore the offline default. Always allocates and therefore always fires
        /// Changed: a session shutdown must be observable, or RespawnManager never
        /// learns it may spawn locally again.
        /// </summary>
        public static void Reset() => Set(new LocalMatchAuthority());
    }
}
