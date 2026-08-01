using System;
using System.IO;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>Player-tunable options persisted to settings.json.</summary>
    [Serializable]
    public class SettingsData
    {
        public float fov = 75f;               // 60..100
        public float mouseSensitivity = 0.12f; // 0.02..0.40
        public float masterVolume = 1f;        // 0..1
        public float sfxVolume = 1f;           // 0..1
        public float musicVolume = 1f;         // 0..1
        public float todSpeed = 0f;            // sun degrees/min, 0..8; 0 = frozen forged look
        public bool thirdPersonDefault = false;
        public bool hitMarkers = true;
        public bool damageNumbers = true;
        // First-launch presentation should reflect the authored target. This remains
        // fully user-adjustable and existing settings files keep the player's choice.
        public int visualQuality = (int)VisualQualityTier.Showcase;

        // Match rules. Zero means "unlimited" on both; both unlimited is a legal
        // Endless match. In a network session these become server-owned and the
        // setup screen requests rather than sets.
        public int matchCapTarget = 3;
        public float matchTimeLimitMinutes = 0f;

        public SettingsData Clone() => (SettingsData)MemberwiseClone();

        /// <summary>Rules as the match core wants them (minutes -> seconds).</summary>
        public MatchRules ToMatchRules() => new MatchRules
        {
            capTarget = matchCapTarget,
            timeLimitSeconds = matchTimeLimitMinutes * 60f
        }.Clamped();

        public void SetMatchRules(MatchRules rules)
        {
            MatchRules c = rules.Clamped();
            matchCapTarget = c.capTarget;
            matchTimeLimitMinutes = c.timeLimitSeconds / 60f;
        }

        public void Clamp()
        {
            fov = Mathf.Clamp(fov, 60f, 100f);
            mouseSensitivity = Mathf.Clamp(mouseSensitivity, 0.02f, 0.40f);
            masterVolume = Mathf.Clamp01(masterVolume);
            sfxVolume = Mathf.Clamp01(sfxVolume);
            musicVolume = Mathf.Clamp01(musicVolume);
            todSpeed = Mathf.Clamp(todSpeed, 0f, 8f);
            visualQuality = Mathf.Clamp(visualQuality, 0, 2);
            matchCapTarget = Mathf.Clamp(matchCapTarget, 0, MatchRules.MaxCapTarget);
            matchTimeLimitMinutes = Mathf.Clamp(
                matchTimeLimitMinutes, 0f, MatchRules.MaxTimeLimitSeconds / 60f);
        }
    }

    /// <summary>
    /// JSON persistence for SettingsData (LoadoutStore pattern) plus a live Changed
    /// event. Current is lazily loaded on first access; Save clamps, persists and
    /// notifies subscribers (SoundMixer, TimeOfDaySystem, CameraDirector appliers, HUD).
    /// </summary>
    public static class SettingsStore
    {
        /// <summary>Test hook: when set, load/save use this absolute path instead.</summary>
        internal static string OverridePath;

        static SettingsData _current;

        static string FilePath => string.IsNullOrEmpty(OverridePath)
            ? Path.Combine(Application.persistentDataPath, "settings.json")
            : OverridePath;

        public static event Action<SettingsData> Changed;

        public static SettingsData Current
        {
            get
            {
                if (_current == null) _current = Load();
                return _current;
            }
        }

        public static void Save(SettingsData data)
        {
            if (data == null) return;
            data.Clamp();
            _current = data;
            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(data, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SettingsStore] Save failed: " + e.Message);
            }
            Changed?.Invoke(data);
        }

        /// <summary>Re-broadcasts Current (used after programmatic edits to Current).</summary>
        public static void NotifyChanged() => Changed?.Invoke(Current);

        /// <summary>Returns the saved settings, or defaults if missing/corrupt.</summary>
        public static SettingsData Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var data = JsonUtility.FromJson<SettingsData>(File.ReadAllText(FilePath));
                    if (data != null)
                    {
                        data.Clamp();
                        return data;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SettingsStore] Load failed: " + e.Message);
            }
            return new SettingsData();
        }

        /// <summary>Test hook: drops the cached instance so the next access reloads.</summary>
        internal static void ResetCache() => _current = null;
    }
}
