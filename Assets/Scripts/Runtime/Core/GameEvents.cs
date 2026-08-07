using System;
using UnityEngine;
using Tarsiege.Simulation;

namespace Tarsiege
{
    public static class GameEvents
    {
        static void RequireOutsideSimulationTick()
        {
#if UNITY_EDITOR
            // The CommitConfirmedEffects window is the sanctioned §C5 crossing: the
            // commit adapter and cue pump open it while translating confirmed events
            // and speculative cues into presentation. Everything earlier in the tick
            // (layers 1/2a) still throws.
            if (SimTickScope.IsInsideTick && !SimTickScope.IsCommitWindowOpen)
                throw new InvalidOperationException(
                    "GameEvents may only be raised by presentation/commit code outside a simulation tick.");
#endif
        }

        /// <summary>
        /// Drops every subscriber when play starts.
        ///
        /// The project runs with domain reload disabled, so these delegates survive from
        /// one play session into the next. A subscriber that unhooks in <c>OnDisable</c> is
        /// fine; one that is torn down without it — anything destroyed while its
        /// GameObject was already inactive, and every static subscriber — stays wired to a
        /// dead object. The result is the next session raising events into last session's
        /// scene: doubled HUD lines, doubled XP, and MissingReferenceException storms
        /// whose stack traces point at objects that no longer exist.
        ///
        /// Clearing here rather than asking every subscriber to be perfect, because "every
        /// subscriber is perfect" is not a property anyone can maintain, and the cost of
        /// being wrong is invisible until it is baffling.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            ObjectDestroyed = null;
            ObjectDestroyedRetired = null;
            PowerChanged = null;
            PlayerSpawned = null;
            Notification = null;
            DamageDealt = null;
            XpGained = null;
            LevelUp = null;
            MatchStageChanged = null;
            FlagStateChanged = null;
            MatchEnded = null;
            NotificationsMuted = false;
        }

        /// <summary>(victim, killing blow). Fired by Health on death.</summary>
        public static event Action<Health, DamageInfo> ObjectDestroyed;
        /// <summary>(team, isPowered). Fired by PowerNetwork.</summary>
        public static event Action<Team, bool> PowerChanged;
        /// <summary>Fired when the local player avatar spawns.</summary>
        public static event Action<GameObject> PlayerSpawned;
        /// <summary>Free-form HUD kill-feed / notification line.</summary>
        public static event Action<string> Notification;
        /// <summary>
        /// (worldPos, amount, lethal). Fired by Health for damage dealt by the local
        /// player (post-multiplier amount, self-damage excluded). HUD hit markers +
        /// floating damage numbers.
        /// </summary>
        public static event Action<Vector3, float, bool> DamageDealt;
        /// <summary>(amount, reason). Fired by ProgressionHooks; HUD XP toast.</summary>
        public static event Action<int, string> XpGained;
        /// <summary>(newLevel). Fired by ProgressionHooks when the level increases.</summary>
        public static event Action<int> LevelUp;

        // --- Match presentation.
        //
        // These are LOCAL PRESENTATION beats only — one-shot cues for the HUD to react
        // to. Authoritative match state is queryable on MatchDirector instead, because
        // docs/MULTIPLAYER_DESIGN.md §C5 forbids simulation from calling this static bus:
        // rollback would re-fire every beat. Simulation records domain events; a commit
        // adapter replays confirmed ones here. Do not add continuous state here.

        /// <summary>(team, newStage). That team's objective changed.</summary>
        public static event Action<Team, RaidStage> MatchStageChanged;
        /// <summary>(flagTeam, state). A flag was taken, dropped, or returned home.</summary>
        public static event Action<Team, FlagCarryState> FlagStateChanged;
        /// <summary>(outcome). The match resolved.</summary>
        public static event Action<MatchOutcome> MatchEnded;

        public static void RaiseObjectDestroyed(Health victim, DamageInfo info)
        {
            RequireOutsideSimulationTick();
            ObjectDestroyed?.Invoke(victim, info);
        }

        /// <summary>
        /// The victim was destroyed and is ALREADY GONE — the commit drain arrived after the
        /// removal, which R27 §1 ruled is the designed case rather than a fault.
        ///
        /// <para>A SEPARATE CHANNEL, not a null <c>Health</c> on the existing one. Both kill-feed
        /// consumers <c>return</c> on <c>victim == null</c> and would have to be taught to
        /// distinguish "no victim" from "a victim I can describe but not point at" — and a null
        /// that means two different things is exactly the conflation this project keeps
        /// splitting. Subscribers that only care about live victims need no change at all.</para>
        ///
        /// <para><b>EVERY FIELD OF <paramref name="victim"/> COMES FROM THE TOMBSTONE CACHED AT
        /// UNBIND, NEVER FROM A WIRE PAYLOAD</b> (R27bis boundary). The payload's team field is
        /// the ATTACKER's, and R27 §2 rejected adding the victim's own display data to the
        /// protocol — so if this data did not survive locally, it does not exist.</para>
        /// </summary>
        [field: SimField(SimFieldClass.Presentation)]
        public static event Action<RetiredEntity, DamageInfo> ObjectDestroyedRetired;

        public static void RaiseObjectDestroyedRetired(in RetiredEntity victim, DamageInfo info)
        {
            RequireOutsideSimulationTick();
            ObjectDestroyedRetired?.Invoke(victim, info);
        }

        public static void RaisePowerChanged(Team team, bool powered)
        {
            RequireOutsideSimulationTick();
            PowerChanged?.Invoke(team, powered);
        }

        public static void RaisePlayerSpawned(GameObject player)
        {
            RequireOutsideSimulationTick();
            PlayerSpawned?.Invoke(player);
        }

        /// <summary>
        /// While set, <see cref="Notify"/> drops its message instead of raising it.
        ///
        /// §C5 requires that mutation notifications be suppressible, for exactly this
        /// shape of problem: a match world reset repairs every base object, and each
        /// repair legitimately announces "back online" — correct during play, pure noise
        /// when the cause was the player pressing restart. Suppression is scoped to the
        /// bulk operation rather than removed from the announcing components, so ordinary
        /// repairs keep announcing. Prefer <see cref="SuppressNotifications"/> over
        /// setting this directly, so an exception cannot leave the bus muted.
        /// </summary>
        public static bool NotificationsMuted { get; set; }

        /// <summary>Scoped mute. <c>using (GameEvents.SuppressNotifications()) { ... }</c></summary>
        public static NotificationMute SuppressNotifications() => new NotificationMute(true);

        public readonly struct NotificationMute : IDisposable
        {
            readonly bool _previous;

            internal NotificationMute(bool mute)
            {
                _previous = NotificationsMuted;
                NotificationsMuted = mute;
            }

            public void Dispose() => NotificationsMuted = _previous;
        }

        public static void Notify(string message)
        {
            RequireOutsideSimulationTick();
            if (NotificationsMuted) return;
            Notification?.Invoke(message);
        }

        public static void RaiseDamageDealt(Vector3 worldPos, float amount, bool lethal)
        {
            RequireOutsideSimulationTick();
            DamageDealt?.Invoke(worldPos, amount, lethal);
        }

        public static void RaiseXpGained(int amount, string reason)
        {
            RequireOutsideSimulationTick();
            XpGained?.Invoke(amount, reason);
        }

        public static void RaiseLevelUp(int newLevel)
        {
            RequireOutsideSimulationTick();
            LevelUp?.Invoke(newLevel);
        }

        public static void RaiseMatchStageChanged(Team team, RaidStage stage)
        {
            RequireOutsideSimulationTick();
            MatchStageChanged?.Invoke(team, stage);
        }

        public static void RaiseFlagStateChanged(Team flagTeam, FlagCarryState state)
        {
            RequireOutsideSimulationTick();
            FlagStateChanged?.Invoke(flagTeam, state);
        }

        public static void RaiseMatchEnded(MatchOutcome outcome)
        {
            RequireOutsideSimulationTick();
            MatchEnded?.Invoke(outcome);
        }
    }
}
