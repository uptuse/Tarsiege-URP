using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Receipt proving the authority — and only the authority — put the participants back
    /// on their spawn points for a new match.
    ///
    /// <para>Shaped after <see cref="MatchAbortReceipt"/> for the same reason that one is
    /// shaped the way it is: the caller lives one assembly below the act and cannot observe
    /// the result any other way, so the act reports what it did rather than logging it.
    /// <see cref="Skipped"/> is carried because "nobody was repositioned" and "there was
    /// nobody to reposition" are different facts and §C13 wants every degradation named.</para>
    /// </summary>
    public readonly struct MatchRespawnReceipt
    {
        /// <summary>The spawn epoch the reset had just seeded (§C7).</summary>
        public readonly ulong MatchSeed;

        public readonly string ReasonCode;

        /// <summary>Participants the authority actually re-placed and revived.</summary>
        public readonly int Repositioned;

        /// <summary>
        /// Roster entries the authority could not act on — a connection with no player
        /// object yet, or a player object mid-despawn. Never a silent zero.
        /// </summary>
        public readonly int Skipped;

        /// <summary>
        /// True when the authority performed the act. False is a REFUSAL, not an empty
        /// result: a peer that is not the server, a torn-down session, or a blank reason.
        /// </summary>
        public readonly bool Performed;

        public MatchRespawnReceipt(
            ulong matchSeed,
            string reasonCode,
            int repositioned,
            int skipped,
            bool performed)
        {
            MatchSeed = matchSeed;
            ReasonCode = reasonCode ?? string.Empty;
            Repositioned = repositioned;
            Skipped = skipped;
            Performed = performed;
        }

        public override string ToString() =>
            $"respawn[{ReasonCode}] seed:{MatchSeed:X} moved:{Repositioned} " +
            $"skipped:{Skipped} performed:{Performed}";
    }

    /// <summary>
    /// THE MATCH-START RESPAWN SEAM. Runtime asks; the session layer performs.
    ///
    /// <para><b>Why it exists.</b> <see cref="MatchWorldReset"/> heals the base, clears the
    /// minefield and reseeds the spawn epoch, and then used to stop — because the one thing
    /// left to do, moving the bodies, is something §C11 forbids it to do in a session.
    /// Presentation may not teleport a networked avatar. So match two began with a healed
    /// map and every player standing exactly where the horn caught them: a defender in the
    /// enemy flag room, a carrier mid-flight, half the roster out of position before the
    /// clock started.</para>
    ///
    /// <para><b>Why an interface and not a call.</b> <c>Tarsiege.Runtime</c> may not
    /// reference <c>Tarsiege.Networking</c> (see <see cref="IMatchAuthority"/>'s header —
    /// this is the same boundary and the same shape). The seam is declared here, the session
    /// layer installs an implementation through <see cref="AuthoritativeMatchRespawn.Set"/>,
    /// and no reference ever points the wrong way.</para>
    ///
    /// <para><b>Why it is a RESPAWN and not a teleport.</b> A networked death already has an
    /// authoritative server-side respawn — place at a <c>SpawnPoints</c> pick, re-apply the
    /// loadout, <c>Health.Repair</c> to raise <c>Revived</c>, clear external input — and the
    /// owner reconciles it through the correction channel that runs at 60 Hz regardless.
    /// Match start is semantically that same act for everyone at once, so the implementation
    /// rides the existing path rather than inventing a second one. A teleport with no revive
    /// would leave corpses standing on spawn points.</para>
    ///
    /// <para><b>Zero protocol atoms.</b> No message, no enum, no <c>SimulationConfig</c>
    /// field. The server observes the match restart it already decided, moves bodies it
    /// already owns, and the result reaches clients on the transform, correction and baseline
    /// channels that already existed. A client cannot ask for this, so there is nothing to
    /// authorise.</para>
    /// </summary>
    public interface IAuthoritativeMatchRespawn
    {
        /// <summary>
        /// Reposition and revive every roster participant for the match seeded with
        /// <paramref name="matchSeed"/>.
        ///
        /// <para>Idempotent and reason-bearing, exactly like
        /// <see cref="IAuthoritativeMatchTermination.TryAbort"/>: calling it twice for one
        /// restart re-places everyone on the same epoch rather than erroring, and a blank
        /// reason is refused so an unlabelled mass teleport cannot reach the world.</para>
        /// </summary>
        /// <returns>False means REFUSED — read <see cref="MatchRespawnReceipt.Performed"/>.</returns>
        bool TryRespawnAll(ulong matchSeed, string reasonCode, out MatchRespawnReceipt receipt);
    }

    /// <summary>
    /// No session installed. Refuses, and says so — the offline default, where the local
    /// spawn handler owns the single avatar and there is nothing authoritative to ask.
    ///
    /// <para>A refusing implementation rather than a null holder, for the same reason
    /// <c>NullSessionControl</c> exists: every call site gets an honest answer instead of a
    /// null check, and "nothing is installed" cannot be mistaken for "the act was performed
    /// and moved nobody".</para>
    /// </summary>
    public sealed class NullAuthoritativeMatchRespawn : IAuthoritativeMatchRespawn
    {
        public bool TryRespawnAll(ulong matchSeed, string reasonCode, out MatchRespawnReceipt receipt)
        {
            receipt = new MatchRespawnReceipt(matchSeed, reasonCode, 0, 0, performed: false);
            return false;
        }
    }

    /// <summary>
    /// Process-wide holder. Defaults to the refusing implementation; the networking assembly
    /// swaps in a live one when a session starts and releases it when the session ends —
    /// the same install/release shape <see cref="MatchAuthority"/> and <c>SessionControl</c>
    /// already use, installed from the same place.
    /// </summary>
    public static class AuthoritativeMatchRespawn
    {
        /// <summary>
        /// The one reason code this project's own callers use. A const rather than a literal
        /// at the call site so the trace, the receipt and the test all spell it identically —
        /// the registered-string-wins discipline the networking traces already follow.
        /// </summary>
        public const string MatchStartReason = "match_start";

        static IAuthoritativeMatchRespawn _current = new NullAuthoritativeMatchRespawn();

        /// <summary>
        /// Domain reload is disabled, so an implementation installed by one play session
        /// would otherwise be handed a dead <c>NetworkManager</c> by the next one. Same
        /// contract as <see cref="MatchAuthority.ResetStatics"/>.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Set(null);

        public static IAuthoritativeMatchRespawn Current => _current;

        /// <summary>
        /// False while the refusing default is in place. Read by diagnostics that want to
        /// distinguish "offline, nothing to install" from "a session that forgot to".
        /// </summary>
        public static bool IsInstalled => !(_current is NullAuthoritativeMatchRespawn);

        /// <summary>Null restores the refusing default rather than leaving a hole.</summary>
        public static void Set(IAuthoritativeMatchRespawn respawn) =>
            _current = respawn ?? new NullAuthoritativeMatchRespawn();

        /// <summary>
        /// Release <paramref name="respawn"/> if it is the installed one. Ignores a stale
        /// caller, so teardown order between two session objects cannot blank a live one —
        /// the reason <c>SessionControl.Clear</c> takes an argument too.
        /// </summary>
        public static void Clear(IAuthoritativeMatchRespawn respawn)
        {
            if (!ReferenceEquals(_current, respawn)) return;
            Set(null);
        }

        public static void Reset() => Set(null);

        public static bool TryRespawnAll(
            ulong matchSeed, string reasonCode, out MatchRespawnReceipt receipt) =>
            _current.TryRespawnAll(matchSeed, reasonCode, out receipt);
    }
}
