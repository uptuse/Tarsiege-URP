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
        // Glides the clock to midnight and holds it there (NightModeController). Ignored
        // while todSpeed > 0 — a running clock owns the time of day.
        public bool nightMode = false;
        public bool thirdPersonDefault = false;

        // Third-person add-ons. All default OFF: stock V is Starsiege: Tribes (1998)
        // exactly — camera rigidly behind on body yaw + view pitch, no orbit, no
        // reticle, no zoom. Each toggle below re-enables something Tribes 1 refused,
        // and none of them changes what the server sees.
        public bool tpFreeLook = false;   // Tribes 2 hold-Z view swing, +/-171.9 deg
        public bool tpOrbitCamera = false; // Shift+Z latched free orbit, unclamped
        public bool tpCrosshair = false;  // T1 hid the reticle outside first person
        public bool tpZoom = false;       // T1 forced FOV 90 and refused sniper zoom

        public bool hitMarkers = true;
        public bool damageNumbers = true;
        // First-launch presentation should reflect the authored target. This remains
        // fully user-adjustable and existing settings files keep the player's choice.
        public int visualQuality = (int)VisualQualityTier.Showcase;

        // Display. 0×0 resolution means "native" — resolved at apply time so a
        // settings file moved between machines never pins a stale mode. vsync
        // defaults off to preserve the game's historical low-latency behaviour.
        public bool fullscreen = true;
        public int resolutionWidth = 0;
        public int resolutionHeight = 0;
        public bool vsync = false;
        public int fpsCap = 120;               // 0 = uncapped

        // Input.
        public bool invertY = false;
        public float padLookSensitivity = 180f; // deg/sec at full stick, 60..360
        public bool skiToggle = false;          // false = hold to ski (classic)

        // First-boot auto-quality probe latch.
        public bool autoQualityDone = false;

        // Guided first-raid objective chain (DemoDirector); auto-skips once xp > 0.
        public bool guidedIntro = true;

        // Match rules. Zero means "unlimited" on both; both unlimited is a legal
        // Endless match. In a network session these become server-owned and the
        // setup screen requests rather than sets. Ten minutes is the demo default:
        // a bounded raid with a real loss condition (existing settings files keep
        // whatever the player chose).
        public int matchCapTarget = 3;
        public float matchTimeLimitMinutes = 10f;

        public SettingsData Clone() => (SettingsData)MemberwiseClone();

        /// <summary>
        /// Rules as the match core wants them (minutes -> seconds). Offline raids are
        /// asymmetric — the player attacks, Beta holds — so clock expiry goes to the
        /// defence: capture out before the timer or lose. A symmetric networked mode
        /// builds its own rules and leaves the flag off.
        /// </summary>
        public MatchRules ToMatchRules() => new MatchRules
        {
            capTarget = matchCapTarget,
            timeLimitSeconds = matchTimeLimitMinutes * 60f,
            timeoutFavorsDefender = true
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
            resolutionWidth = Mathf.Max(0, resolutionWidth);
            resolutionHeight = Mathf.Max(0, resolutionHeight);
            fpsCap = fpsCap <= 0 ? 0 : Mathf.Clamp(fpsCap, 30, 480);
            padLookSensitivity = Mathf.Clamp(padLookSensitivity, 60f, 360f);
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

        /// <summary>
        /// Domain reload is disabled, so all three statics survive a play session.
        /// <see cref="Changed"/> keeps last session's appliers (SoundMixer,
        /// TimeOfDaySystem, CameraDirector, HUD) subscribed against destroyed objects;
        /// <see cref="OverridePath"/> would silently redirect a real session's settings to
        /// a test's temp file; and dropping the cache costs one JSON read and guarantees
        /// the session starts from what is actually on disk.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Changed = null;
            OverridePath = null;
            _current = null;
        }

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
