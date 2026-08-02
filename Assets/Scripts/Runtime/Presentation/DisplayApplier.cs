using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Single live owner of resolution, fullscreen mode, vsync and the framerate cap,
    /// driven by <see cref="SettingsStore"/>. DisplayBootstrap still forces the
    /// native-fullscreen boot default before the splash; this takes over from the
    /// first scene load onward and re-applies on every settings change.
    ///
    /// Inert in batch mode and under -benchmark: headless runs must not touch the
    /// screen, and FrameBudgetMonitor owns presentation during a benchmark.
    /// </summary>
    public static class DisplayApplier
    {
        static bool _hooked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => _hooked = false;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Hook()
        {
            if (_hooked || Application.isBatchMode || HasBenchmarkFlag()) return;
            _hooked = true;
            SettingsStore.Changed += Apply;
            Apply(SettingsStore.Current);
        }

        public static void Apply(SettingsData s)
        {
            if (s == null || Application.isBatchMode || HasBenchmarkFlag()) return;

            int w = s.resolutionWidth > 0 ? s.resolutionWidth : Display.main.systemWidth;
            int h = s.resolutionHeight > 0 ? s.resolutionHeight : Display.main.systemHeight;
            var mode = s.fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
            if (Screen.width != w || Screen.height != h || Screen.fullScreenMode != mode)
                Screen.SetResolution(w, h, mode);

            QualitySettings.vSyncCount = s.vsync ? 1 : 0;
            Application.targetFrameRate = s.fpsCap <= 0 ? -1 : s.fpsCap;
        }

        static bool HasBenchmarkFlag()
        {
            foreach (string a in Environment.GetCommandLineArgs())
                if (string.Equals(a, "-benchmark", StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }
    }
}
