using System;
using System.Collections.Generic;
using System.Globalization;

namespace Tarsiege.Networking
{
    /// <summary>
    /// How this process should take part in a session.
    /// </summary>
    public enum LaunchRole
    {
        /// <summary>No session requested — the process boots into its normal offline flow.</summary>
        None = 0,

        /// <summary>Server and local player in one process.</summary>
        Host = 1,

        /// <summary>Connects to <see cref="LaunchConfig.Address"/>.</summary>
        Client = 2,

        /// <summary>Dedicated server: authority with no local player.</summary>
        Server = 3,
    }

    /// <summary>
    /// The command-line launch request, fully resolved: every field either holds a value
    /// the operator supplied or the documented default, never a half-parsed intermediate.
    ///
    /// This lives under Tarsiege.Runtime rather than the networking assembly on purpose.
    /// It is a pure value type — no UnityEngine, no Netcode, no environment access — so
    /// tests and tools can reason about a launch request without standing up a session,
    /// and Runtime picks up no dependency on Tarsiege.Networking (see IMatchAuthority for
    /// the same boundary stated from the other side). The namespace records where the
    /// type belongs conceptually; the assembly records what it is allowed to touch.
    /// </summary>
    /// <remarks>
    /// <c>default(LaunchConfig)</c> is not the same as <see cref="Default"/>: the string
    /// fields fall back correctly, but <see cref="Port"/> reads 0. Prefer
    /// <see cref="Default"/> or a value returned by <see cref="LaunchArgs.Parse(IReadOnlyList{string})"/>.
    /// </remarks>
    public readonly struct LaunchConfig : IEquatable<LaunchConfig>
    {
        /// <summary>Loopback: the only address that is useful without an operator saying otherwise.</summary>
        public const string DefaultAddress = "127.0.0.1";

        /// <summary>Tarsiege's default UDP port.</summary>
        public const ushort DefaultPort = 7979;

        /// <summary>Bind to every interface — the usual server default.</summary>
        public const string DefaultListenAddress = "0.0.0.0";

        /// <summary>Empty means "do not write a trace".</summary>
        public const string DefaultTracePath = "";

        /// <summary>Zero means "run until asked to stop".</summary>
        public const int DefaultAutoQuitSeconds = 0;

        /// <summary>No artificial transport delay.</summary>
        public const int DefaultSimulatedDelayMs = 0;

        /// <summary>No artificial transport jitter.</summary>
        public const int DefaultSimulatedJitterMs = 0;

        /// <summary>No artificial packet loss.</summary>
        public const int DefaultSimulatedLossPercent = 0;

        /// <summary>Zero lets the simulator choose its normal loss cadence.</summary>
        public const int DefaultSimulatedLossInterval = 0;

        /// <summary>No role requested.</summary>
        public const LaunchRole DefaultRole = LaunchRole.None;

        // Backing fields exist so the getters can coalesce: a `default(LaunchConfig)`
        // that hands out null strings would push a null check into every caller.
        readonly string _address;
        readonly string _listenAddress;
        readonly string _tracePath;

        public LaunchConfig(
            LaunchRole role,
            string address,
            ushort port,
            string listenAddress,
            string tracePath,
            int autoQuitSeconds,
            int simulatedDelayMs = DefaultSimulatedDelayMs,
            int simulatedJitterMs = DefaultSimulatedJitterMs,
            int simulatedLossPercent = DefaultSimulatedLossPercent,
            int simulatedLossInterval = DefaultSimulatedLossInterval)
        {
            Role = role;
            _address = address;
            Port = port;
            _listenAddress = listenAddress;
            _tracePath = tracePath;
            AutoQuitSeconds = autoQuitSeconds;
            SimulatedDelayMs = simulatedDelayMs;
            SimulatedJitterMs = simulatedJitterMs;
            SimulatedLossPercent = simulatedLossPercent;
            SimulatedLossInterval = simulatedLossInterval;
        }

        /// <summary>What this process was asked to be.</summary>
        public LaunchRole Role { get; }

        /// <summary>Remote endpoint a client connects to. Never null.</summary>
        public string Address => _address ?? DefaultAddress;

        /// <summary>Port used for both connecting and listening.</summary>
        public ushort Port { get; }

        /// <summary>Local interface a host/server binds. Never null.</summary>
        public string ListenAddress => _listenAddress ?? DefaultListenAddress;

        /// <summary>NDJSON trace destination, or empty when tracing is off. Never null.</summary>
        public string TracePath => _tracePath ?? DefaultTracePath;

        /// <summary>Seconds before the process should quit itself, or 0 to stay up.</summary>
        public int AutoQuitSeconds { get; }

        /// <summary>Artificial one-way packet delay applied by the transport simulator.</summary>
        public int SimulatedDelayMs { get; }

        /// <summary>Artificial delay variation applied by the transport simulator.</summary>
        public int SimulatedJitterMs { get; }

        /// <summary>Artificial packet loss percentage in the inclusive range 0..100.</summary>
        public int SimulatedLossPercent { get; }

        /// <summary>Simulator loss interval; zero uses the simulator default.</summary>
        public int SimulatedLossInterval { get; }

        public bool HasNetworkImpairment =>
            SimulatedDelayMs > 0 || SimulatedJitterMs > 0 ||
            SimulatedLossPercent > 0 || SimulatedLossInterval > 0;

        /// <summary>True when a trace destination was requested.</summary>
        public bool IsTracing => TracePath.Length > 0;

        /// <summary>The config an empty command line produces.</summary>
        public static LaunchConfig Default => new LaunchConfig(
            DefaultRole, DefaultAddress, DefaultPort, DefaultListenAddress, DefaultTracePath, DefaultAutoQuitSeconds);

        public bool Equals(LaunchConfig other) =>
            Role == other.Role
            && Port == other.Port
            && AutoQuitSeconds == other.AutoQuitSeconds
            && SimulatedDelayMs == other.SimulatedDelayMs
            && SimulatedJitterMs == other.SimulatedJitterMs
            && SimulatedLossPercent == other.SimulatedLossPercent
            && SimulatedLossInterval == other.SimulatedLossInterval
            && string.Equals(Address, other.Address, StringComparison.Ordinal)
            && string.Equals(ListenAddress, other.ListenAddress, StringComparison.Ordinal)
            && string.Equals(TracePath, other.TracePath, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is LaunchConfig other && Equals(other);

        public override int GetHashCode()
        {
            // Hand-rolled rather than HashCode.Combine: this type has to compile against
            // the lower API compatibility levels too.
            unchecked
            {
                int hash = 17;
                hash = (hash * 31) + (int)Role;
                hash = (hash * 31) + Port;
                hash = (hash * 31) + AutoQuitSeconds;
                hash = (hash * 31) + SimulatedDelayMs;
                hash = (hash * 31) + SimulatedJitterMs;
                hash = (hash * 31) + SimulatedLossPercent;
                hash = (hash * 31) + SimulatedLossInterval;
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(Address);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(ListenAddress);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(TracePath);
                return hash;
            }
        }

        public static bool operator ==(LaunchConfig left, LaunchConfig right) => left.Equals(right);

        public static bool operator !=(LaunchConfig left, LaunchConfig right) => !left.Equals(right);

        public override string ToString() => string.Format(
            CultureInfo.InvariantCulture,
            "LaunchConfig(role={0}, address={1}, port={2}, listen={3}, tracePath='{4}', autoQuitSeconds={5}, " +
            "simDelayMs={6}, simJitterMs={7}, simLossPercent={8}, simLossInterval={9})",
            Role, Address, Port, ListenAddress, TracePath, AutoQuitSeconds,
            SimulatedDelayMs, SimulatedJitterMs, SimulatedLossPercent, SimulatedLossInterval);
    }

    /// <summary>
    /// Turns a raw argv into a <see cref="LaunchConfig"/>.
    ///
    /// The rules, in full:
    /// <list type="bullet">
    /// <item>Both <c>-role server</c> and <c>-role=server</c> are accepted, as are
    /// <c>--role</c>, and any casing of the flag name and of enum-like values.</item>
    /// <item>Unknown flags are ignored, along with the bare tokens that follow them.
    /// That is what makes this safe against Unity's own argv, which arrives full of
    /// <c>-batchmode</c>, <c>-projectPath &lt;path&gt;</c> and an argv[0] executable path.</item>
    /// <item>The last occurrence of a flag wins.</item>
    /// <item>A recognised flag with an unusable value falls back to that field's default
    /// and appends exactly one diagnostic. It does not keep an earlier valid value:
    /// "last one wins" has to hold even when the last one is wrong, or an operator's
    /// typo would silently resurrect a value they had overwritten.</item>
    /// <item>Nothing throws. A launcher that dies parsing its own command line is worse
    /// than one that boots with defaults and reports what it did not understand, so
    /// null argv, null elements and dangling flags are all data, not exceptions.</item>
    /// </list>
    ///
    /// No UnityEngine, no <c>Debug</c>, no <c>Environment</c>: the caller supplies argv
    /// and decides how to surface the diagnostics, which is what keeps this testable in
    /// a plain edit-mode test with no player loop running.
    /// </summary>
    public static class LaunchArgs
    {
        const string RoleFlag = "role";
        const string AddressFlag = "address";
        const string PortFlag = "port";
        const string ListenFlag = "listen";
        const string TracePathFlag = "tracePath";
        const string AutoQuitSecondsFlag = "autoQuitSeconds";
        const string SimDelayMsFlag = "simDelayMs";
        const string SimJitterMsFlag = "simJitterMs";
        const string SimLossPercentFlag = "simLossPercent";
        const string SimLossIntervalFlag = "simLossInterval";

        const ushort MinPort = 1;
        const ushort MaxPort = 65535;
        const int MaxSimulatorDelayMs = 5000;
        const int MaxSimulatorLossInterval = 1000000;

        /// <summary>Parses argv, discarding any diagnostics.</summary>
        public static LaunchConfig Parse(IReadOnlyList<string> args) => Parse(args, out _);

        /// <summary>
        /// Parses argv and reports every value it could not use. <paramref name="diagnostics"/>
        /// is never null and is empty when the command line was fully understood; the order
        /// matches the order the offending arguments appeared in.
        /// </summary>
        public static LaunchConfig Parse(IReadOnlyList<string> args, out IReadOnlyList<string> diagnostics)
        {
            var role = LaunchConfig.DefaultRole;
            var address = LaunchConfig.DefaultAddress;
            var port = LaunchConfig.DefaultPort;
            var listenAddress = LaunchConfig.DefaultListenAddress;
            var tracePath = LaunchConfig.DefaultTracePath;
            var autoQuitSeconds = LaunchConfig.DefaultAutoQuitSeconds;
            var simulatedDelayMs = LaunchConfig.DefaultSimulatedDelayMs;
            var simulatedJitterMs = LaunchConfig.DefaultSimulatedJitterMs;
            var simulatedLossPercent = LaunchConfig.DefaultSimulatedLossPercent;
            var simulatedLossInterval = LaunchConfig.DefaultSimulatedLossInterval;

            List<string> found = null;
            int count = args?.Count ?? 0;

            for (int i = 0; i < count; i++)
            {
                if (!TryReadFlag(args[i], out string name, out string value, out bool hasValue)) continue;
                if (!hasValue) hasValue = TryTakeValue(args, count, ref i, out value);

                switch (name)
                {
                    case RoleFlag:
                        if (!hasValue)
                        {
                            role = LaunchConfig.DefaultRole;
                            Report(ref found, Missing(RoleFlag, "'none'"));
                        }
                        else if (TryParseRole(value, out var parsedRole))
                        {
                            role = parsedRole;
                        }
                        else
                        {
                            role = LaunchConfig.DefaultRole;
                            Report(ref found, Invalid(RoleFlag, value, "expected none, host, client or server", "'none'"));
                        }

                        break;

                    case AddressFlag:
                        if (!hasValue)
                        {
                            address = LaunchConfig.DefaultAddress;
                            Report(ref found, Missing(AddressFlag, Quoted(LaunchConfig.DefaultAddress)));
                        }
                        else if (IsUsableEndpoint(value))
                        {
                            address = value;
                        }
                        else
                        {
                            address = LaunchConfig.DefaultAddress;
                            Report(ref found, Invalid(AddressFlag, value, "expected a non-empty host name or IP address",
                                Quoted(LaunchConfig.DefaultAddress)));
                        }

                        break;

                    case PortFlag:
                        if (!hasValue)
                        {
                            port = LaunchConfig.DefaultPort;
                            Report(ref found, Missing(PortFlag, PortText(LaunchConfig.DefaultPort)));
                        }
                        else if (TryParsePort(value, out var parsedPort))
                        {
                            port = parsedPort;
                        }
                        else
                        {
                            port = LaunchConfig.DefaultPort;
                            Report(ref found, Invalid(PortFlag, value,
                                "expected an integer in " + PortText(MinPort) + "-" + PortText(MaxPort),
                                PortText(LaunchConfig.DefaultPort)));
                        }

                        break;

                    case ListenFlag:
                        if (!hasValue)
                        {
                            listenAddress = LaunchConfig.DefaultListenAddress;
                            Report(ref found, Missing(ListenFlag, Quoted(LaunchConfig.DefaultListenAddress)));
                        }
                        else if (IsUsableEndpoint(value))
                        {
                            listenAddress = value;
                        }
                        else
                        {
                            listenAddress = LaunchConfig.DefaultListenAddress;
                            Report(ref found, Invalid(ListenFlag, value, "expected a non-empty host name or IP address",
                                Quoted(LaunchConfig.DefaultListenAddress)));
                        }

                        break;

                    case TracePathFlag:
                        // An explicitly empty path is legal and means "no trace" — the same
                        // thing the default means — so it is not a diagnostic. Only a flag
                        // with no value at all is a mistake worth reporting.
                        if (!hasValue)
                        {
                            tracePath = LaunchConfig.DefaultTracePath;
                            Report(ref found, Missing(TracePathFlag, Quoted(LaunchConfig.DefaultTracePath)));
                        }
                        else
                        {
                            tracePath = value;
                        }

                        break;

                    case AutoQuitSecondsFlag:
                        if (!hasValue)
                        {
                            autoQuitSeconds = LaunchConfig.DefaultAutoQuitSeconds;
                            Report(ref found, Missing(AutoQuitSecondsFlag, SecondsText(LaunchConfig.DefaultAutoQuitSeconds)));
                        }
                        else if (TryParseAutoQuitSeconds(value, out int parsedSeconds))
                        {
                            autoQuitSeconds = parsedSeconds;
                        }
                        else
                        {
                            autoQuitSeconds = LaunchConfig.DefaultAutoQuitSeconds;
                            Report(ref found, Invalid(AutoQuitSecondsFlag, value, "expected a non-negative integer",
                                SecondsText(LaunchConfig.DefaultAutoQuitSeconds)));
                        }

                        break;

                    case SimDelayMsFlag:
                        simulatedDelayMs = ParseBoundedNonNegative(
                            SimDelayMsFlag, value, hasValue, LaunchConfig.DefaultSimulatedDelayMs,
                            MaxSimulatorDelayMs, ref found);
                        break;

                    case SimJitterMsFlag:
                        simulatedJitterMs = ParseBoundedNonNegative(
                            SimJitterMsFlag, value, hasValue, LaunchConfig.DefaultSimulatedJitterMs,
                            MaxSimulatorDelayMs, ref found);
                        break;

                    case SimLossPercentFlag:
                        simulatedLossPercent = ParseBoundedNonNegative(
                            SimLossPercentFlag, value, hasValue, LaunchConfig.DefaultSimulatedLossPercent,
                            100, ref found);
                        break;

                    case SimLossIntervalFlag:
                        simulatedLossInterval = ParseBoundedNonNegative(
                            SimLossIntervalFlag, value, hasValue, LaunchConfig.DefaultSimulatedLossInterval,
                            MaxSimulatorLossInterval, ref found);
                        break;
                }
            }

            if (simulatedLossPercent > 0 && simulatedLossInterval > 0)
            {
                simulatedLossInterval = LaunchConfig.DefaultSimulatedLossInterval;
                Report(ref found,
                    "-" + SimLossPercentFlag + " and -" + SimLossIntervalFlag +
                    " are mutually exclusive; percentage loss was kept and interval loss reset to 0");
            }

            
diagnostics = found != null ? (IReadOnlyList<string>)found.ToArray() : Array.Empty<string>();
            return new LaunchConfig(role, address, port, listenAddress, tracePath, autoQuitSeconds,
                simulatedDelayMs, simulatedJitterMs, simulatedLossPercent, simulatedLossInterval);
        }

        /// <summary>
        /// Recognises "-name", "--name", "-name=value" and "--name=value", case-insensitively,
        /// and reports the canonical spelling of the flag. Unknown and non-flag tokens return
        /// false and are skipped by the caller.
        /// </summary>
        static bool TryReadFlag(string token, out string name, out string value, out bool hasValue)
        {
            name = null;
            value = null;
            hasValue = false;

            if (!LooksLikeFlag(token)) return false;

            int start = token[1] == '-' ? 2 : 1;
            int equals = token.IndexOf('=', start);
            string raw = equals >= 0 ? token.Substring(start, equals - start) : token.Substring(start);

            if (!TryCanonicalName(raw, out name)) return false;

            if (equals >= 0)
            {
                // "-port=" supplies an empty value, which is a value the field can reject.
                // That is deliberately different from a dangling "-port", which supplies none.
                value = token.Substring(equals + 1);
                hasValue = true;
            }

            return true;
        }

        /// <summary>
        /// A token is a flag when it starts with one or two dashes followed by a letter.
        /// Requiring the letter is what lets "-autoQuitSeconds -5" read -5 as a value
        /// while "-port -role client" still refuses to swallow the next flag.
        /// </summary>
        static bool LooksLikeFlag(string token)
        {
            if (token == null || token.Length < 2 || token[0] != '-') return false;
            int start = token[1] == '-' ? 2 : 1;
            return start < token.Length && char.IsLetter(token[start]);
        }

        /// <summary>Consumes the following token as this flag's value, if there is a usable one.</summary>
        static bool TryTakeValue(IReadOnlyList<string> args, int count, ref int index, out string value)
        {
            int next = index + 1;
            if (next < count)
            {
                string candidate = args[next];
                if (candidate != null && !LooksLikeFlag(candidate))
                {
                    index = next;
                    value = candidate;
                    return true;
                }
            }

            value = null;
            return false;
        }

        static bool TryCanonicalName(string raw, out string name)
        {
            // OrdinalIgnoreCase, never ToLower(): under tr-TR "LISTEN".ToLower() is
            // "lısten" and the flag would stop being recognised on an operator's machine.
            if (Matches(raw, RoleFlag)) { name = RoleFlag; return true; }
            if (Matches(raw, AddressFlag)) { name = AddressFlag; return true; }
            if (Matches(raw, PortFlag)) { name = PortFlag; return true; }
            if (Matches(raw, ListenFlag)) { name = ListenFlag; return true; }
            if (Matches(raw, TracePathFlag)) { name = TracePathFlag; return true; }
            if (Matches(raw, AutoQuitSecondsFlag)) { name = AutoQuitSecondsFlag; return true; }
            if (Matches(raw, SimDelayMsFlag)) { name = SimDelayMsFlag; return true; }
            if (Matches(raw, SimJitterMsFlag)) { name = SimJitterMsFlag; return true; }
            if (Matches(raw, SimLossPercentFlag)) { name = SimLossPercentFlag; return true; }
            if (Matches(raw, SimLossIntervalFlag)) { name = SimLossIntervalFlag; return true; }

            name = null;
            return false;
        }

        static bool Matches(string raw, string flag) => string.Equals(raw, flag, StringComparison.OrdinalIgnoreCase);

        static bool TryParseRole(string value, out LaunchRole role)
        {
            string text = value.Trim();

            if (string.Equals(text, "none", StringComparison.OrdinalIgnoreCase)) { role = LaunchRole.None; return true; }
            if (string.Equals(text, "host", StringComparison.OrdinalIgnoreCase)) { role = LaunchRole.Host; return true; }
            if (string.Equals(text, "client", StringComparison.OrdinalIgnoreCase)) { role = LaunchRole.Client; return true; }
            if (string.Equals(text, "server", StringComparison.OrdinalIgnoreCase)) { role = LaunchRole.Server; return true; }

            // Deliberately not Enum.TryParse: that also accepts "3" and any future member,
            // so the accepted vocabulary would drift every time the enum grows.
            role = LaunchConfig.DefaultRole;
            return false;
        }

        static bool TryParsePort(string value, out ushort port)
        {
            port = LaunchConfig.DefaultPort;

            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)) return false;
            if (parsed < MinPort || parsed > MaxPort) return false;

            port = (ushort)parsed;
            return true;
        }

        static bool TryParseAutoQuitSeconds(string value, out int seconds)
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds) || seconds < 0)
            {
                seconds = LaunchConfig.DefaultAutoQuitSeconds;
                return false;
            }

            return true;
        }

        static int ParseBoundedNonNegative(string flag, string value, bool hasValue,
                                           int defaultValue, int maximum,
                                           ref List<string> diagnostics)
        {
            if (!hasValue)
            {
                Report(ref diagnostics, Missing(flag, defaultValue.ToString(CultureInfo.InvariantCulture)));
                return defaultValue;
            }

            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) &&
                parsed >= 0 && parsed <= maximum)
                return parsed;

            Report(ref diagnostics, Invalid(flag, value,
                "expected an integer in 0-" + maximum.ToString(CultureInfo.InvariantCulture),
                defaultValue.ToString(CultureInfo.InvariantCulture)));
            return defaultValue;
        }

        static bool IsUsableEndpoint(string value) => !string.IsNullOrWhiteSpace(value);

        static string PortText(int port) => port.ToString(CultureInfo.InvariantCulture);

        static string SecondsText(int seconds) => seconds.ToString(CultureInfo.InvariantCulture);

        static string Quoted(string value) => "'" + value + "'";

        static void Report(ref List<string> found, string diagnostic)
        {
            if (found == null) found = new List<string>();
            found.Add(diagnostic);
        }

        static string Missing(string flag, string defaultText) =>
            "-" + flag + ": missing value; using default " + defaultText;

        static string Invalid(string flag, string value, string expectation, string defaultText) =>
            "-" + flag + ": invalid value '" + value + "' (" + expectation + "); using default " + defaultText;
    }
}
