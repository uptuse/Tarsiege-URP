using System;
using UnityEngine;

namespace Tarsiege
{
    public sealed class VisualQualityController : MonoBehaviour
    {
        public VisualQualityProfile performance;
        public VisualQualityProfile high;
        public VisualQualityProfile showcase;
        public VisualQualityTier initialTier = VisualQualityTier.Showcase;

        public VisualQualityProfile Active { get; private set; }

        /// <summary>Tier currently applied, for perf logs. "?" before the first Apply.</summary>
        public static string ActiveTierName { get; private set; } = "?";

        static bool _cliParsed;
        static VisualQualityTier? _cliTier;

        /// <summary>
        /// Domain reload is disabled, so the command-line tier is parsed once per Editor
        /// launch rather than once per play session — and then pinned for every subsequent
        /// session, which makes the quality tier stick to whatever the first run resolved.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            ActiveTierName = "?";
            _cliParsed = false;
            _cliTier = null;
        }

        void Start()
        {
            if (Active == null) Apply(initialTier);
        }

        public void Apply(VisualQualityTier tier)
        {
            // A -tier benchmark flag outranks the persisted setting, otherwise SettingsScreen's
            // boot-time ApplyToScene(SettingsStore.Current) silently reverts the requested tier.
            if (!_cliParsed)
            {
                _cliParsed = true;
                _cliTier = TierFromCommandLine();
            }
            if (_cliTier.HasValue) tier = _cliTier.Value;

            Active = tier switch
            {
                VisualQualityTier.Performance => performance,
                VisualQualityTier.Showcase => showcase,
                _ => high
            };
            ActiveTierName = tier.ToString();
            if (Active != null) Active.Apply();
        }

        /// <summary>
        /// Lets a benchmark run pick a tier without a rebuild: -tier performance|high|showcase.
        /// </summary>
        static VisualQualityTier? TierFromCommandLine()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (!args[i].Equals("-tier", StringComparison.OrdinalIgnoreCase)) continue;
                if (Enum.TryParse(args[i + 1], true, out VisualQualityTier parsed))
                {
                    Debug.Log($"[VisualQuality] -tier {parsed} pinned from command line");
                    return parsed;
                }
                Debug.LogWarning($"[VisualQuality] unrecognised -tier '{args[i + 1]}'");
            }
            return null;
        }
    }
}
