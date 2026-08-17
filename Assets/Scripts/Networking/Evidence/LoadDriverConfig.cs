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
        public const string QuietProfile = "quiet-v1";
        public const string TraversalProfile = "traversal-v1";

        public LoadDriverConfig(
            bool enabled, string profile, string condition, ulong seed, byte clientIndex)
        {
            Enabled = enabled;
            Profile = profile ?? "";
            Condition = condition ?? "";
            Seed = seed;
            ClientIndex = clientIndex;
        }

        public bool Enabled { get; }
        public string Profile { get; }
        public string Condition { get; }
        public ulong Seed { get; }
        public byte ClientIndex { get; }

        public static LoadDriverConfig Disabled =>
            new LoadDriverConfig(false, "", "", 0UL, 0);

        public static bool TryParse(
            IReadOnlyList<string> arguments,
            out LoadDriverConfig config,
            out string error)
        {
            string profile = null;
            string condition = null;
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
                else if (string.Equals(name, "loadCondition", StringComparison.OrdinalIgnoreCase))
                    condition = hasValue ? value : null;
                else if (string.Equals(name, "loadSeed", StringComparison.OrdinalIgnoreCase))
                    seedText = hasValue ? value : null;
                else if (string.Equals(name, "loadClientIndex", StringComparison.OrdinalIgnoreCase))
                    clientIndexText = hasValue ? value : null;
                else if (string.Equals(name, "b1Scenario", StringComparison.OrdinalIgnoreCase))
                    legacyScenario = hasValue ? value : "";
            }

            if (profile == null && condition == null && seedText == null && clientIndexText == null)
            {
                config = Disabled;
                error = null;
                return true;
            }

            if (!string.IsNullOrEmpty(legacyScenario))
                return Fail(
                    "loadProfile cannot run beside the legacy b1Scenario producer.",
                    out config, out error);

            if (!TryCanonicalProfile(profile, out string canonicalProfile))
                return Fail(
                    "loadProfile must be one of '" + ScaleProfile + "', '" + QuietProfile +
                    "', or '" + TraversalProfile + "'.", out config, out error);
            if (!IsDeclaredCondition(canonicalProfile, condition))
                return Fail(
                    "loadCondition is not declared for loadProfile '" + canonicalProfile + "'.",
                    out config, out error);
            if (!ulong.TryParse(
                    seedText, NumberStyles.None, CultureInfo.InvariantCulture, out ulong seed))
                return Fail("loadSeed must be an unsigned 64-bit integer.", out config, out error);
            if (!byte.TryParse(
                    clientIndexText, NumberStyles.None, CultureInfo.InvariantCulture,
                    out byte clientIndex) || clientIndex == 0)
                return Fail("loadClientIndex must be an integer in 1..255.", out config, out error);

            config = new LoadDriverConfig(
                true, canonicalProfile, condition, seed, clientIndex);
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
            string.Equals(name, "loadCondition", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "loadSeed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "loadClientIndex", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "b1Scenario", StringComparison.OrdinalIgnoreCase);

        static bool LooksLikeFlag(string token) =>
            !string.IsNullOrEmpty(token) && token[0] == '-';

        static bool TryCanonicalProfile(string profile, out string canonical)
        {
            foreach (string candidate in new[] { ScaleProfile, QuietProfile, TraversalProfile })
            {
                if (!string.Equals(profile, candidate, StringComparison.OrdinalIgnoreCase))
                    continue;
                canonical = candidate;
                return true;
            }
            canonical = null;
            return false;
        }

        static bool IsDeclaredCondition(string profile, string condition)
        {
            if (string.Equals(profile, QuietProfile, StringComparison.Ordinal))
                return string.Equals(condition, "quiet-c01", StringComparison.Ordinal);
            if (string.Equals(profile, TraversalProfile, StringComparison.Ordinal))
                return string.Equals(condition, "traversal-c64", StringComparison.Ordinal);
            if (string.Equals(condition, "soak-64-wrap", StringComparison.Ordinal))
                return true;

            if (string.IsNullOrEmpty(condition) ||
                !condition.StartsWith("rtt-", StringComparison.Ordinal))
                return false;
            string[] fields = condition.Split('-');
            if (fields.Length != 3 ||
                (fields[1] != "50" && fields[1] != "100"))
                return false;
            // The eight release scale cells (ADR-0004's 64-player design point).
            if (fields[2] == "c08" || fields[2] == "c16" ||
                fields[2] == "c32" || fields[2] == "c64")
                return true;

            // ENGINEERING-ONLY ceiling-probe cells, ABOVE the design point. They exist
            // so a target build can be asked "where do you break past 64?" and are never
            // release evidence — Tools/infra/CEILING_PROBE.md, and the host-side halves
            // are the `ceiling` rows in Tools/scale/topology.tsv plus
            // native_load_driver.py's --ceiling-probe flag. Only rtt-50 is declared:
            // the probe varies headcount, not latency, so that the answer is not
            // confounded. Note that ClientIndex is a byte parsed 1..255 above, so no
            // condition beyond c255 can ever be driven through this path.
            return fields[1] == "50" && (fields[2] == "c96" || fields[2] == "c128");
        }
    }
}
