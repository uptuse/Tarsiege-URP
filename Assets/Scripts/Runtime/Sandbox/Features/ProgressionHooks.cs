using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Central XP awarder: listens to kill/power events for combat XP (turret 50,
    /// generator 100, base raid 150, patrol Shrike 75) and exposes Award() for
    /// systems with their own triggers (course PB 100, supply crate 25, event
    /// participation 25, decoy survival 15). Persists to ProfileStore and raises
    /// GameEvents.XpGained / LevelUp toasts.
    /// </summary>
    public class ProgressionHooks : MonoBehaviour
    {
        public static ProgressionHooks Instance { get; private set; }

        bool _raidAwardedThisSession;

        void Awake() => Instance = this;

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void OnEnable()
        {
            GameEvents.ObjectDestroyed += OnObjectDestroyed;
            GameEvents.PowerChanged += OnPowerChanged;
        }

        void OnDisable()
        {
            GameEvents.ObjectDestroyed -= OnObjectDestroyed;
            GameEvents.PowerChanged -= OnPowerChanged;
        }

        /// <summary>Static convenience: routes to the live instance (no-op without one).</summary>
        public static void Award(int amount, string reason)
        {
            if (Instance != null) Instance.AwardXp(amount, reason);
        }

        public void AwardXp(int amount, string reason)
        {
            if (amount <= 0) return;
            var profile = ProfileStore.Current;
            int levelBefore = Progression.Level(profile.xp);
            profile.xp += amount;
            int levelAfter = Progression.Level(profile.xp);
            ProfileStore.Save(profile);

            GameEvents.RaiseXpGained(amount, reason);
            if (levelAfter > levelBefore)
            {
                // HudScreen handles the toast/banner off LevelUp; we only add unlock lines.
                GameEvents.RaiseLevelUp(levelAfter);
                AnnounceUnlocks(levelAfter);
            }
        }

        void AnnounceUnlocks(int level)
        {
            foreach (UnlockId unlock in System.Enum.GetValues(typeof(UnlockId)))
                if (Progression.RequiredLevel(unlock) == level)
                    GameEvents.Notify("UNLOCKED — " + UnlockLabel(unlock));
        }

        static string UnlockLabel(UnlockId unlock) => unlock switch
        {
            UnlockId.SkiTrailCyan => "Cyan ski trail",
            UnlockId.ArmorTints => "Armor tints",
            UnlockId.ExtraPresetSlot => "Extra loadout preset slot",
            UnlockId.SkiTrailGold => "Gold ski trail",
            UnlockId.DroneSkins => "Drone skins",
            _ => unlock.ToString()
        };

        void OnObjectDestroyed(Health victim, DamageInfo info)
        {
            if (victim == null || info.sourceTeam != Team.Alpha) return;
            if (!IsPlayerKill(info)) return;
            if (victim.team != Team.Beta) return;

            string name = victim.displayName ?? "";
            if (victim.category == HealthCategory.BaseObject)
            {
                if (name.IndexOf("Turret", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    AwardXp(50, "Turret destroyed");
                else if (name.IndexOf("Generator", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    AwardXp(100, "Generator destroyed");
                else if (name.IndexOf("Sensor", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    AwardXp(25, "Sensor destroyed");
            }
            else if (victim.category == HealthCategory.Vehicle &&
                     name.IndexOf("Shrike", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                AwardXp(75, "Patrol Shrike destroyed");
            }
        }

        static bool IsPlayerKill(in DamageInfo info)
        {
            if (info.source == null) return false;
            if (info.source.GetComponentInParent<PlayerAvatar>() != null) return true;
            var avatars = RegistryOf<PlayerAvatar>.Items;
            for (int i = 0; i < avatars.Count; i++)
            {
                var a = avatars[i];
                if (a != null && a.transform.root == info.source.transform.root) return true;
            }
            return false;
        }

        void OnPowerChanged(Team team, bool powered)
        {
            if (team != Team.Beta || powered || _raidAwardedThisSession) return;
            _raidAwardedThisSession = true;
            AwardXp(150, "Beta base raided");
        }
    }
}
