using System;
using UnityEngine;

namespace Tarsiege
{
    public static class GameEvents
    {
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
        // docs/MULTIPLAYER_DESIGN.md is explicit that network state must not be
        // broadcast through ambiguous static events. Do not add continuous state here.

        /// <summary>(team, newStage). That team's objective changed.</summary>
        public static event Action<Team, RaidStage> MatchStageChanged;
        /// <summary>(flagTeam, state). A flag was taken, dropped, or returned home.</summary>
        public static event Action<Team, FlagCarryState> FlagStateChanged;
        /// <summary>(outcome). The match resolved.</summary>
        public static event Action<MatchOutcome> MatchEnded;

        public static void RaiseObjectDestroyed(Health victim, DamageInfo info) =>
            ObjectDestroyed?.Invoke(victim, info);

        public static void RaisePowerChanged(Team team, bool powered) =>
            PowerChanged?.Invoke(team, powered);

        public static void RaisePlayerSpawned(GameObject player) =>
            PlayerSpawned?.Invoke(player);

        public static void Notify(string message) =>
            Notification?.Invoke(message);

        public static void RaiseDamageDealt(Vector3 worldPos, float amount, bool lethal) =>
            DamageDealt?.Invoke(worldPos, amount, lethal);

        public static void RaiseXpGained(int amount, string reason) =>
            XpGained?.Invoke(amount, reason);

        public static void RaiseLevelUp(int newLevel) =>
            LevelUp?.Invoke(newLevel);

        public static void RaiseMatchStageChanged(Team team, RaidStage stage) =>
            MatchStageChanged?.Invoke(team, stage);

        public static void RaiseFlagStateChanged(Team flagTeam, FlagCarryState state) =>
            FlagStateChanged?.Invoke(flagTeam, state);

        public static void RaiseMatchEnded(MatchOutcome outcome) =>
            MatchEnded?.Invoke(outcome);
    }
}
