using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>Persistent player progression + cosmetic choices.</summary>
    [Serializable]
    public class PlayerProfile
    {
        public int xp;
        public float bestCourseTime = -1f;
        /// <summary>
        /// Best effective time for a completed raid, in seconds; -1 = none yet.
        /// Only recorded on the default ruleset and only offline — a best time across
        /// arbitrary player-set rules, or against other players, compares nothing.
        /// </summary>
        public float bestRaidSeconds = -1f;
        public int raidsCompleted;
        public int trailColorIndex;
        public int armorTintIndex;
        public int droneSkinIndex;
        public List<Loadout> extraPresets = new List<Loadout>();
    }

    /// <summary>
    /// JSON persistence for PlayerProfile at profile.json (LoadoutStore pattern),
    /// with an OverridePath test hook and a cached Current instance.
    /// </summary>
    public static class ProfileStore
    {
        /// <summary>Test hook: when set, load/save use this absolute path instead.</summary>
        internal static string OverridePath;

        static PlayerProfile _current;

        static string FilePath => string.IsNullOrEmpty(OverridePath)
            ? Path.Combine(Application.persistentDataPath, "profile.json")
            : OverridePath;

        /// <summary>
        /// Domain reload is disabled, so both statics survive a play session. The
        /// dangerous one is <see cref="OverridePath"/>: left set, a real session writes the
        /// player's XP and personal bests into a test's temp file. Dropping the cache costs
        /// one JSON read.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            OverridePath = null;
            _current = null;
        }

        public static PlayerProfile Current
        {
            get
            {
                if (_current == null) _current = Load();
                return _current;
            }
        }

        public static void Save(PlayerProfile profile)
        {
            if (profile == null) return;
            _current = profile;
            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(profile, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ProfileStore] Save failed: " + e.Message);
            }
        }

        /// <summary>Returns the saved profile, or defaults if missing/corrupt.</summary>
        public static PlayerProfile Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var profile = JsonUtility.FromJson<PlayerProfile>(File.ReadAllText(FilePath));
                    if (profile != null)
                    {
                        profile.extraPresets ??= new List<Loadout>();
                        return profile;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ProfileStore] Load failed: " + e.Message);
            }
            return new PlayerProfile();
        }

        /// <summary>Test hook: drops the cached instance so the next access reloads.</summary>
        internal static void ResetCache() => _current = null;
    }
}
