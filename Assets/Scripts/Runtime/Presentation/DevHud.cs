using System;

namespace Tarsiege
{
    /// <summary>
    /// Single gate for developer-facing overlays (perf readout, gun feel-test
    /// harness, ...). OFF by default so normal play and the main menu show only the
    /// player HUD (playtest F0002: dev UI leaked over the speedometer). Enable with
    /// env var TARSIEGE_DEV_HUD=1 (same convention as TARSIEGE_PLAY_BRIDGE) or the
    /// -devhud command-line flag.
    /// </summary>
    public static class DevHud
    {
        static bool? _enabled;

        public static bool Enabled
        {
            get
            {
                _enabled ??= Resolve();
                return _enabled.Value;
            }
        }

        static bool Resolve()
        {
            if (Environment.GetEnvironmentVariable("TARSIEGE_DEV_HUD") == "1") return true;
            foreach (string arg in Environment.GetCommandLineArgs())
                if (string.Equals(arg, "-devhud", StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        // Domain reload is disabled; without this the cached answer survives into
        // the next play session (StaticResetTests).
        [UnityEngine.RuntimeInitializeOnLoadMethod(
            UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => _enabled = null;
    }
}
