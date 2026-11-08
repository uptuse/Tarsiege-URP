using System;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorTools
{
    /// <summary>
    /// Editor-side switch for the runtime <see cref="Tarsiege.DevHud"/> gate.
    ///
    /// DevHud resolves from the TARSIEGE_DEV_HUD env var or a -devhud command-line
    /// flag, which is right for builds and headless runs but unreachable from a
    /// normal workflow: the editor is launched from the Hub/Finder, inherits no
    /// shell profile, and its command line cannot be changed without relaunching.
    /// That left the dev overlays (perf readout, gun feel-test harness) impossible
    /// to switch on while working — you had to quit and relaunch Unity.
    ///
    /// This sets the variable INSIDE the editor process, which every play session
    /// then inherits, and persists the choice in EditorPrefs so it survives domain
    /// reloads and editor restarts. DevHud.cs itself is deliberately untouched: the
    /// gate keeps its shipping semantics (off unless explicitly asked for), this
    /// only supplies the ask.
    /// </summary>
    [InitializeOnLoad]
    internal static class DevHudToggle
    {
        const string MenuPath = "Let Gravity Wait/Dev/Dev HUD (perf + gun feel test)";
        const string PrefKey = "Tarsiege.DevHud.Enabled";
        const string EnvVar = "TARSIEGE_DEV_HUD";

        static DevHudToggle() => Apply(EditorPrefs.GetBool(PrefKey, false));

        [MenuItem(MenuPath, priority = 100)]
        static void Toggle()
        {
            bool next = !EditorPrefs.GetBool(PrefKey, false);
            EditorPrefs.SetBool(PrefKey, next);
            Apply(next);
            Debug.Log("[DevHud] " + (next
                ? "ON — perf readout + gun feel test appear on the next Play. " +
                  "In the sandbox: ] and [ cycle guns, \\ restores stock."
                : "OFF — dev overlays hidden (shipping default)."));
        }

        [MenuItem(MenuPath, validate = true)]
        static bool ToggleValidate()
        {
            Menu.SetChecked(MenuPath, EditorPrefs.GetBool(PrefKey, false));
            return true;
        }

        static void Apply(bool enabled)
        {
            // Process scope: play sessions read it through Environment, and the
            // value dies with the editor — nothing leaks into a build or CI.
            Environment.SetEnvironmentVariable(EnvVar, enabled ? "1" : null);
        }
    }
}
