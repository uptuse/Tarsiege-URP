using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// First-boot quality probe: after a short warmup it samples average frametime at
    /// the authored Showcase default and steps the tier down if the machine cannot
    /// carry it. Runs exactly once (latched in settings), never upgrades, never
    /// overrides a choice the player has already made, and stays out of batch,
    /// benchmark and networked contexts.
    /// </summary>
    public class AutoQualityProbe : MonoBehaviour
    {
        const int WarmupFrames = 150;
        const int SampleFrames = 240;

        int _frames;
        float _accum;
        bool _armed;

        void Start()
        {
            var s = SettingsStore.Current;
            _armed = !Application.isBatchMode && !s.autoQualityDone &&
                     s.visualQuality == (int)VisualQualityTier.Showcase &&
                     !HasFlag("-benchmark") && !HasFlag("-perfhud");
            if (!_armed) enabled = false;
        }

        void Update()
        {
            _frames++;
            if (_frames <= WarmupFrames) return;
            _accum += Time.unscaledDeltaTime;
            if (_frames < WarmupFrames + SampleFrames) return;

            float avgMs = _accum / SampleFrames * 1000f;
            var tier = avgMs <= 13.5f ? VisualQualityTier.Showcase
                     : avgMs <= 22f ? VisualQualityTier.High
                     : VisualQualityTier.Performance;

            var s = SettingsStore.Current;
            s.autoQualityDone = true;
            if (tier != VisualQualityTier.Showcase)
            {
                s.visualQuality = (int)tier;
                UIRouter.Instance?.Hud?.ShowAlert(
                    "Graphics preset set to " + tier + " for this machine — change it in OPTIONS.",
                    5f, Styles.Accent);
            }
            SettingsStore.Save(s);   // persists the latch either way and live-applies
            enabled = false;
        }

        static bool HasFlag(string flag)
        {
            foreach (string a in System.Environment.GetCommandLineArgs())
                if (string.Equals(a, flag, System.StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }
    }
}
