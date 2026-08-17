using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>What kind of thing occupies a roster seat. Bots never write the human profile.</summary>
    public enum ParticipantKind : byte
    {
        Human = 0,
        Bot = 1
    }

    /// <summary>
    /// One participant's place in the match. Immutable: a team change is a release plus a
    /// fresh admission, so "who was on what team when" is never half-applied.
    /// </summary>
    public readonly struct RosterSeat
    {
        /// <summary>
        /// Stable per-participant key. For a networked player this is NGO's
        /// <c>OwnerClientId</c>; for a bot it is the director's own bot id, offset so the
        /// two spaces cannot collide (<see cref="TeamRoster.BotParticipantId"/>).
        /// </summary>
        public readonly ulong ParticipantId;

        public readonly Team Team;

        /// <summary>0 for the first participant admitted since the last reset, then 1, 2, …</summary>
        public readonly int JoinOrdinal;

        public readonly ParticipantKind Kind;

        public RosterSeat(ulong participantId, Team team, int joinOrdinal, ParticipantKind kind)
        {
            ParticipantId = participantId;
            Team = team;
            JoinOrdinal = joinOrdinal;
            Kind = kind;
        }

        /// <summary>A default-constructed seat is the "no such participant" answer.</summary>
        public bool IsOccupied => Team != Team.Neutral;

        public override string ToString() =>
            $"seat #{JoinOrdinal} {Kind} {ParticipantId} → {Team}";
    }

    /// <summary>
    /// THE authority-owned team roster — BOT_PLAN.md T1.4's "single declared source of truth
    /// for team".
    ///
    /// <para><b>What it replaces.</b> Team was previously decided in three unrelated places
    /// with three unrelated rules: <c>NetworkPlayerOwnership.OnNetworkSpawn</c> derived it
    /// from <c>OwnerClientId</c> parity <i>on every peer independently</i>,
    /// <c>RespawnManager.playerTeam</c> was a serialized field pinned to Alpha, and
    /// <c>OfflineBotDirector</c> filled both sides from authored counts. Nothing reconciled
    /// them, nothing could rebalance after a disconnect, and no peer could be told a team it
    /// could not already guess.</para>
    ///
    /// <para><b>Zero protocol atoms, deliberately.</b> This roster is server state and is not
    /// serialized. Team reaches a client on the carrier that already exists:
    /// <c>HealthState.Team</c> is a <c>SimState</c> byte inside baseline component 3, captured
    /// by <c>Health.CaptureSimulationState</c> and restored by <c>Health.RestoreSimulationState</c>
    /// on every full and every masked delta, for owners and remote proxies alike. The authority
    /// decides here, writes it through <see cref="PlayerAvatar.SetTeam"/>, and the existing
    /// D-6 state channel carries it. See <c>Health.TeamChanged</c> for the client-side fan-out
    /// that stops <c>PlayerAvatar.team</c> / <c>TargetableEntity.team</c> from disagreeing with
    /// the replicated <c>Health.team</c>.</para>
    ///
    /// <para><b>Determinism.</b> <see cref="Admit"/> is a pure function of the sequence of
    /// admissions and releases — no clock, no randomness, no scene scan. Two processes fed the
    /// same join order produce the same roster, which is what makes an unattended match
    /// replayable.</para>
    ///
    /// <para><b>§C6 classification.</b> The seat list is <b>SimState</b> — it advances the join
    /// ordinal and decides team, so a replay must restore it. It lives as a static for the same
    /// interim reason <c>SpawnAllocator</c>'s counters do: the per-match <c>SimulationConfig</c>
    /// and session-scoped world that should own it are Phase A2 work. When they land this
    /// becomes an instance hanging off the session and the API does not change.</para>
    /// </summary>
    public static class TeamRoster
    {
        /// <summary>
        /// Bot participant ids start here so a bot and an NGO client id can never collide in
        /// one key space. NGO client ids are small and monotonic; this is far above any of them.
        /// </summary>
        public const ulong BotParticipantId = 0x8000_0000_0000_0000UL;

        /// <summary>
        /// The offline local human's seat key. Deliberately in the same low id space NGO uses
        /// rather than a parallel one: the offline sandbox and a networked session never share
        /// a process roster (<c>RespawnManager</c> refuses outright when
        /// <c>MatchAuthority.IsNetworked</c>), and inventing a second key space would only
        /// create a way for the two to disagree about who holds seat zero.
        /// </summary>
        public const ulong LocalHumanParticipantId = 0UL;

        // --- SimState (§C6): decides team and advances the join ordinal.
        static readonly List<RosterSeat> Seats = new List<RosterSeat>(64);
        static int _nextJoinOrdinal;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Seats.Clear();
            _nextJoinOrdinal = 0;
        }

        /// <summary>Every occupied seat, in admission order. Read-only; admit and release to change it.</summary>
        public static IReadOnlyList<RosterSeat> Occupied => Seats;

        public static int Count => Seats.Count;

        public static int CountOf(Team team)
        {
            int n = 0;
            for (int i = 0; i < Seats.Count; i++)
                if (Seats[i].Team == team) n++;
            return n;
        }

        public static int CountOf(ParticipantKind kind)
        {
            int n = 0;
            for (int i = 0; i < Seats.Count; i++)
                if (Seats[i].Kind == kind) n++;
            return n;
        }

        /// <summary>
        /// True when at least one human occupies a seat. The zero-human policy hangs off this:
        /// an unattended run may start and complete a match (T1.6) but may not write the human
        /// profile or award progression (T1.7).
        /// </summary>
        public static bool HasHuman => CountOf(ParticipantKind.Human) > 0;

        /// <summary>
        /// THE BALANCE RULE, as a pure function so it can be asserted without a roster.
        ///
        /// <para>Smaller side wins; Alpha breaks the tie. Sequential joins from an empty
        /// roster therefore alternate Alpha, Beta, Alpha, … — identical to the
        /// <c>OwnerClientId &amp; 1</c> stopgap for the case that stopgap got right, and
        /// unlike it, correct after a disconnect: releasing an Alpha seat makes the next
        /// admission Alpha again rather than leaving the sides permanently uneven.</para>
        /// </summary>
        public static Team BalancedTeamFor(int alphaCount, int betaCount) =>
            betaCount < alphaCount ? Team.Beta : Team.Alpha;

        /// <summary>The team the next balanced admission would receive, without admitting anyone.</summary>
        public static Team NextBalancedTeam() =>
            BalancedTeamFor(CountOf(Team.Alpha), CountOf(Team.Beta));

        /// <summary>
        /// Admits a participant to the balanced side.
        ///
        /// <para>Idempotent: re-admitting an id that already holds a seat returns that seat's
        /// team and changes nothing. A network spawn that runs twice, or a respawn, must not
        /// move a player across the map mid-match.</para>
        /// </summary>
        public static Team Admit(ulong participantId, ParticipantKind kind) =>
            AdmitAs(participantId, kind, NextBalancedTeam());

        /// <summary>
        /// Admits a participant to a team the caller already decided — the authored bot
        /// roster, a scenario fixture, or (later) an accepted team-switch request.
        ///
        /// <para>Still goes through the roster rather than around it: the roster is what makes
        /// <see cref="HasHuman"/>, <see cref="CountOf(Team)"/> and the balance rule agree with
        /// the world. A path that writes <c>avatar.team</c> without admitting is the defect
        /// this type exists to remove.</para>
        ///
        /// <para><paramref name="team"/> may not be <see cref="Team.Neutral"/> — Neutral is the
        /// "no seat" answer, and admitting one would make an occupied seat indistinguishable
        /// from an empty one.</para>
        /// </summary>
        public static Team AdmitAs(ulong participantId, ParticipantKind kind, Team team)
        {
            if (team == Team.Neutral)
                throw new ArgumentOutOfRangeException(
                    nameof(team), "Neutral is the empty-seat answer; a participant cannot hold it.");

            int existing = IndexOf(participantId);
            if (existing >= 0) return Seats[existing].Team;

            var seat = new RosterSeat(participantId, team, _nextJoinOrdinal, kind);
            _nextJoinOrdinal++;
            Seats.Add(seat);

            // Zero-human match start (T1.6). The director gates itself on authority and on
            // autoStart; calling it here rather than raising an event keeps the one match-start
            // trigger next to the one admission path, and keeps a new static event bus out of a
            // §C9 simulation-classified file.
            MatchDirector.Instance?.NotifyParticipantAdmitted();

            return seat.Team;
        }

        /// <summary>
        /// Admits and applies in one act — BOT_PLAN T1.4's "applied before activation".
        ///
        /// <para><see cref="PlayerAvatar.SetTeam"/> is the existing fan-out seam: it writes the
        /// avatar, health, targetable and (through <c>WeaponController.Initialize</c>) the
        /// weapon controller and missile lock. Calling it here is what makes the roster the
        /// source rather than a fourth opinion.</para>
        /// </summary>
        public static Team AdmitAndApply(ulong participantId, ParticipantKind kind, PlayerAvatar avatar)
        {
            Team team = Admit(participantId, kind);
            if (avatar != null) avatar.SetTeam(team);
            return team;
        }

        /// <inheritdoc cref="AdmitAndApply(ulong,ParticipantKind,PlayerAvatar)"/>
        public static Team AdmitAndApplyAs(
            ulong participantId, ParticipantKind kind, Team team, PlayerAvatar avatar)
        {
            Team assigned = AdmitAs(participantId, kind, team);
            if (avatar != null) avatar.SetTeam(assigned);
            return assigned;
        }

        public static bool TryGet(ulong participantId, out RosterSeat seat)
        {
            int i = IndexOf(participantId);
            if (i < 0)
            {
                seat = default;
                return false;
            }
            seat = Seats[i];
            return true;
        }

        /// <summary>The participant's team, or <see cref="Team.Neutral"/> when it holds no seat.</summary>
        public static Team TeamOf(ulong participantId)
        {
            int i = IndexOf(participantId);
            return i < 0 ? Team.Neutral : Seats[i].Team;
        }

        /// <summary>
        /// Frees a seat. Returns false when the id held none — an ordinary case on a despawn
        /// that races a reset, not a failure.
        ///
        /// <para>The join ordinal is NOT rewound. Ordinals are identity, not an index: reusing
        /// one would make two different participants in one match indistinguishable in a
        /// trace.</para>
        /// </summary>
        public static bool Release(ulong participantId)
        {
            int i = IndexOf(participantId);
            if (i < 0) return false;
            Seats.RemoveAt(i);
            return true;
        }

        /// <summary>Clears the roster for a fresh match. Ordinals restart, as the seats do.</summary>
        public static void Reset()
        {
            Seats.Clear();
            _nextJoinOrdinal = 0;
        }

        static int IndexOf(ulong participantId)
        {
            for (int i = 0; i < Seats.Count; i++)
                if (Seats[i].ParticipantId == participantId) return i;
            return -1;
        }
    }
}
