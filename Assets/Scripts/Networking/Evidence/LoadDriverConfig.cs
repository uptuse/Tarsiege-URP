using System;
using System.Collections.Generic;
using System.Globalization;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Immutable command-line selection for the E4 target-build command producer.
    /// Absence means human input. A present but malformed selection fails closed.
    /// </summary>
    public readonly struct LoadDriverConfig
    {
        public const string ScaleProfile = "scale-v1";

        public LoadDriverConfig(bool enabled, string profile, ulong seed, byte clientIndex)
        {
            Enabled = enabled;
            Profile = profile ?? "";
            Seed = seed;
            ClientIndex = clientIndex;
        }

        public bool Enabled { get; }
        public string Profile { get; }
        public ulong Seed { get; }
        public byte ClientIndex { get; }

        public static LoadDriverConfig Disabled =>
            new LoadDriverConfig(false, "", 0UL, 0);

        public static bool TryParse(
            IReadOnlyList<string> arguments,
            out LoadDriverConfig config,
            out string error)
        {
            string profile = null;
            string seedText = null;
            string clientIndexText = null;
            string legacyScenario = null;
            int count = arguments?.Count ?? 0;

            for (int i = 0; i < count; i++)
            {
                if (!TryRead(arguments[i], out string name, out string value, out bool hasValue))
                    continue;

                if (!hasValue && i + 1 < count && !LooksLikeFlag(arguments[i + 1]))
                {
                    value = arguments[++i];
                    hasValue = true;
                }

                if (string.Equals(name, "loadProfile", StringComparison.OrdinalIgnoreCase))
                    profile = hasValue ? value : null;
                else if (string.Equals(name, "loadSeed", StringComparison.OrdinalIgnoreCase))
                    seedText = hasValue ? value : null;
                else if (string.Equals(name, "loadClientIndex", StringComparison.OrdinalIgnoreCase))
                    clientIndexText = hasValue ? value : null;
                else if (string.Equals(name, "b1Scenario", StringComparison.OrdinalIgnoreCase))
                    legacyScenario = hasValue ? value : "";
            }

            if (profile == null && seedText == null && clientIndexText == null)
            {
                config = Disabled;
                error = null;
                return true;
            }

            if (!string.IsNullOrEmpty(legacyScenario))
                return Fail(
                    "loadProfile cannot run beside the legacy b1Scenario producer.",
                    out config, out error);

            if (!string.Equals(profile, ScaleProfile, StringComparison.OrdinalIgnoreCase))
                return Fail("loadProfile must be '" + ScaleProfile + "'.", out config, out error);
            if (!ulong.TryParse(
                    seedText, NumberStyles.None, CultureInfo.InvariantCulture, out ulong seed))
                return Fail("loadSeed must be an unsigned 64-bit integer.", out config, out error);
            if (!byte.TryParse(
                    clientIndexText, NumberStyles.None, CultureInfo.InvariantCulture,
                    out byte clientIndex) || clientIndex == 0)
                return Fail("loadClientIndex must be an integer in 1..255.", out config, out error);

            config = new LoadDriverConfig(true, ScaleProfile, seed, clientIndex);
            error = null;
            return true;
        }

        static bool Fail(
            string message, out LoadDriverConfig config, out string error)
        {
            config = Disabled;
            error = message;
            return false;
        }

        static bool TryRead(
            string token, out string name, out string value, out bool hasValue)
        {
            name = null;
            value = null;
            hasValue = false;
            if (string.IsNullOrWhiteSpace(token)) return false;

            int prefix = token.StartsWith("--", StringComparison.Ordinal) ? 2 :
                         token.StartsWith("-", StringComparison.Ordinal) ? 1 : 0;
            if (prefix == 0 || token.Length == prefix) return false;

            int equals = token.IndexOf('=', prefix);
            if (equals < 0)
            {
                name = token.Substring(prefix);
                return IsKnown(name);
            }

            name = token.Substring(prefix, equals - prefix);
            if (!IsKnown(name)) return false;
            value = token.Substring(equals + 1);
            hasValue = true;
            return true;
        }

        static bool IsKnown(string name) =>
            string.Equals(name, "loadProfile", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "loadSeed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "loadClientIndex", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "b1Scenario", StringComparison.OrdinalIgnoreCase);

        static bool LooksLikeFlag(string token) =>
            !string.IsNullOrEmpty(token) && token[0] == '-';
    }
}
