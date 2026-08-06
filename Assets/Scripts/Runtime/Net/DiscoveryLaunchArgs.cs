using System;
using System.Collections.Generic;
using System.Globalization;

namespace Tarsiege.Networking
{
    /// <summary>
    /// What this process was told about server discovery. A pure value type, like
    /// <see cref="LaunchConfig"/> and for the same reason: no UnityEngine, no
    /// environment, so the whole parse is an EditMode test.
    ///
    /// <para><see cref="RegistryUrl"/> empty means DO NOT ADVERTISE, exactly as
    /// <c>DefaultTracePath</c> empty means do not write a trace. That is the entire
    /// "private server" mechanism: a server with no registry URL is invisible because it
    /// never speaks, not because a flag asked a registry to keep a secret.</para>
    /// </summary>
    public readonly struct DiscoveryConfig : IEquatable<DiscoveryConfig>
    {
        /// <summary>Empty means "do not advertise".</summary>
        public const string DefaultRegistryUrl = "";

        public const string DefaultServerId = "";
        public const string DefaultServerName = "";
        public const string DefaultPublicAddress = "";

        /// <summary>Self-declared and unverified by anyone; §11 says so out loud.</summary>
        public const string DefaultRegion = "unknown";

        readonly string _registryUrl;
        readonly string _serverId;
        readonly string _serverName;
        readonly string _publicAddress;
        readonly string _region;

        public DiscoveryConfig(
            string registryUrl,
            string serverId,
            string serverName,
            string publicAddress,
            string region)
        {
            _registryUrl = registryUrl;
            _serverId = serverId;
            _serverName = serverName;
            _publicAddress = publicAddress;
            _region = region;
        }

        public string RegistryUrl => _registryUrl ?? DefaultRegistryUrl;
        public string ServerId => _serverId ?? DefaultServerId;
        public string ServerName => _serverName ?? DefaultServerName;

        /// <summary>
        /// The address other machines dial. The operator supplies it because the process
        /// cannot know it — it binds `0.0.0.0` and has no idea what NAT put in front.
        /// </summary>
        public string PublicAddress => _publicAddress ?? DefaultPublicAddress;

        public string Region => _region ?? DefaultRegion;

        /// <summary>True only when an operator asked for advertising AND supplied the
        /// two facts the process cannot invent.</summary>
        public bool WantsToAdvertise =>
            RegistryUrl.Length > 0 && ServerId.Length > 0 && PublicAddress.Length > 0;

        /// <summary>A registry URL with nothing to say — worth one honest warning.</summary>
        public bool IsIncomplete =>
            RegistryUrl.Length > 0 && (ServerId.Length == 0 || PublicAddress.Length == 0);

        public static DiscoveryConfig Default => new DiscoveryConfig(
            DefaultRegistryUrl, DefaultServerId, DefaultServerName,
            DefaultPublicAddress, DefaultRegion);

        public bool Equals(DiscoveryConfig other) =>
            string.Equals(RegistryUrl, other.RegistryUrl, StringComparison.Ordinal) &&
            string.Equals(ServerId, other.ServerId, StringComparison.Ordinal) &&
            string.Equals(ServerName, other.ServerName, StringComparison.Ordinal) &&
            string.Equals(PublicAddress, other.PublicAddress, StringComparison.Ordinal) &&
            string.Equals(Region, other.Region, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is DiscoveryConfig other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(RegistryUrl);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(ServerId);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(ServerName);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(PublicAddress);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(Region);
                return hash;
            }
        }

        public override string ToString() => string.Format(
            CultureInfo.InvariantCulture,
            "DiscoveryConfig(registryUrl='{0}', serverId='{1}', serverName='{2}', " +
            "publicAddress='{3}', region='{4}')",
            RegistryUrl, ServerId, ServerName, PublicAddress, Region);
    }

    /// <summary>
    /// Reads the discovery flags out of the same argv <see cref="LaunchArgs"/> reads.
    ///
    /// <para>A SECOND parser over one command line is the established pattern here, not a
    /// new one: <see cref="LaunchArgs"/>'s own contract is "unknown flags are ignored,
    /// along with the bare tokens that follow them", which is what makes it safe against
    /// Unity's argv — and makes these flags invisible to it. Keeping discovery out of
    /// <see cref="LaunchConfig"/> keeps the session value type, and the fifty tests
    /// pinning it, exactly as they are. The syntax is deliberately identical:
    /// <c>-flag value</c>, <c>-flag=value</c>, <c>--flag</c>, case-insensitive, last
    /// occurrence wins, nothing throws.</para>
    /// </summary>
    public static class DiscoveryLaunchArgs
    {
        const string RegistryUrlFlag = "registryUrl";
        const string ServerIdFlag = "serverId";
        const string ServerNameFlag = "serverName";
        const string PublicAddressFlag = "publicAddress";
        const string RegionFlag = "region";

        public static DiscoveryConfig Parse(IReadOnlyList<string> args) => Parse(args, out _);

        public static DiscoveryConfig Parse(IReadOnlyList<string> args, out IReadOnlyList<string> diagnostics)
        {
            string registryUrl = DiscoveryConfig.DefaultRegistryUrl;
            string serverId = DiscoveryConfig.DefaultServerId;
            string serverName = DiscoveryConfig.DefaultServerName;
            string publicAddress = DiscoveryConfig.DefaultPublicAddress;
            string region = DiscoveryConfig.DefaultRegion;

            List<string> found = null;
            int count = args?.Count ?? 0;

            for (int i = 0; i < count; i++)
            {
                if (!TryReadFlag(args[i], out string name, out string value, out bool hasValue)) continue;
                if (!hasValue) hasValue = TryTakeValue(args, count, ref i, out value);

                switch (name)
                {
                    case RegistryUrlFlag:
                        registryUrl = Take(ref found, RegistryUrlFlag, value, hasValue,
                            DiscoveryConfig.DefaultRegistryUrl);
                        break;
                    case ServerIdFlag:
                        serverId = Take(ref found, ServerIdFlag, value, hasValue,
                            DiscoveryConfig.DefaultServerId);
                        break;
                    case ServerNameFlag:
                        serverName = Take(ref found, ServerNameFlag, value, hasValue,
                            DiscoveryConfig.DefaultServerName);
                        break;
                    case PublicAddressFlag:
                        publicAddress = Take(ref found, PublicAddressFlag, value, hasValue,
                            DiscoveryConfig.DefaultPublicAddress);
                        break;
                    case RegionFlag:
                        region = Take(ref found, RegionFlag, value, hasValue,
                            DiscoveryConfig.DefaultRegion);
                        break;
                }
            }

            diagnostics = (IReadOnlyList<string>)found ?? Array.Empty<string>();
            return new DiscoveryConfig(registryUrl, serverId, serverName, publicAddress, region);
        }

        /// <summary>
        /// A dangling flag falls back to the default and reports once — the same rule
        /// LaunchArgs states: "last one wins" has to hold even when the last one is wrong.
        /// </summary>
        static string Take(ref List<string> found, string flag, string value, bool hasValue, string fallback)
        {
            if (!hasValue || string.IsNullOrWhiteSpace(value))
            {
                Report(ref found, "-" + flag + " had no usable value; using '" + fallback + "'");
                return fallback;
            }
            return value.Trim();
        }

        static void Report(ref List<string> found, string message)
        {
            found ??= new List<string>();
            found.Add(message);
        }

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
                value = token.Substring(equals + 1);
                hasValue = true;
            }
            return true;
        }

        static bool LooksLikeFlag(string token)
        {
            if (token == null || token.Length < 2 || token[0] != '-') return false;
            int start = token[1] == '-' ? 2 : 1;
            return start < token.Length && char.IsLetter(token[start]);
        }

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
            // OrdinalIgnoreCase, never ToLower(), for the reason LaunchArgs gives: under
            // tr-TR a ToLower()'d flag name stops matching on an operator's machine.
            if (Matches(raw, RegistryUrlFlag)) { name = RegistryUrlFlag; return true; }
            if (Matches(raw, ServerIdFlag)) { name = ServerIdFlag; return true; }
            if (Matches(raw, ServerNameFlag)) { name = ServerNameFlag; return true; }
            if (Matches(raw, PublicAddressFlag)) { name = PublicAddressFlag; return true; }
            if (Matches(raw, RegionFlag)) { name = RegionFlag; return true; }
            name = null;
            return false;
        }

        static bool Matches(string raw, string flag) =>
            string.Equals(raw, flag, StringComparison.OrdinalIgnoreCase);
    }
}
