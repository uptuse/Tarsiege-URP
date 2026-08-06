using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Tarsiege.Networking
{
    /// <summary>
    /// One row as the registry describes it. Field names are the wire names because
    /// <see cref="JsonUtility"/> maps by field name — renaming any of these to C# casing
    /// silently produces a row of zeroes, which reads as an empty registry rather than a
    /// parse bug.
    /// </summary>
    [Serializable]
    public class DiscoveryServerRow
    {
        public string server_id = "";
        public string address = "";
        public int port;
        public string name = "";
        public string region = "";
        public string map_id = "";
        public string build_id = "";
        public int protocol_version;
        public string content_hash = "";
        public int player_count;
        public int max_players;
        public bool passworded;
        public bool dedicated;
        public bool compatible;

        /// <summary>
        /// Always <c>"unverified"</c> today. DISCOVERY_PROTOCOL.md §9: nothing in the
        /// service has dialled the address it publishes, and omitting the field would let
        /// a client infer reachability from presence — which is precisely the bug.
        /// </summary>
        public string reachability = "";

        public long last_heartbeat_ms;
        public long expires_at_ms;
        public long age_ms;

        public ushort PortValue => (ushort)Mathf.Clamp(port, 1, 65535);
    }

    /// <summary>JsonUtility cannot parse a bare array at the root.</summary>
    [Serializable]
    public class DiscoveryListResponse
    {
        public int schema;
        public bool ok;
        public long now_ms;
        public string compatibility = "";
        public int count;
        public bool truncated;
        public string next_cursor = "";
        public List<DiscoveryServerRow> servers = new List<DiscoveryServerRow>();
    }

    [Serializable]
    public class DiscoveryRejection
    {
        public int schema;
        public bool ok;
        public string reason_code = "";
        public string detail = "";
    }

    /// <summary>
    /// The client half of `docs/DISCOVERY_PROTOCOL.md`, as pure logic: builds the two
    /// request bodies, parses the two responses, and answers "may I join this row".
    ///
    /// <para>No <c>UnityWebRequest</c>, no sockets, no coroutines — so every bound and
    /// every rejection path is an ordinary EditMode test. The transports live in
    /// <see cref="RegistryBrowserClient"/> (Runtime, drives the browser) and
    /// <c>ServerHeartbeat</c> (Networking, drives the server).</para>
    ///
    /// <para>WHY THIS IS RUNTIME AND NOT <c>Networking/Discovery/</c> as §12 sketches:
    /// the server browser is <c>MultiplayerScreen</c>, which is Runtime, and the asmdef
    /// ladder forbids Runtime → Networking. The list client therefore has to be on this
    /// side of the ladder. The namespace still says <c>Tarsiege.Networking</c> because
    /// that is where the type belongs conceptually — the same split LaunchConfig already
    /// makes, and its comment already explains.</para>
    ///
    /// <para>This code NEVER decides compatibility for the connection. §C8 approval on
    /// the server is the authority; a greyed row is a courtesy so the browser is not a
    /// list of rows that all fail to join.</para>
    /// </summary>
    public static class DiscoveryProtocol
    {
        public const int SchemaVersion = 1;

        /// <summary>Mirrors `DISCOVERY_PROTOCOL.md` §4. Kept as constants so a bad
        /// config is refused here rather than by a 400 from a machine on the internet.</summary>
        public const int MinServerIdLength = 8;
        public const int MaxServerIdLength = 64;
        public const int MaxAddressLength = 255;
        public const int MaxNameLength = 48;
        public const int MaxRegionLength = 16;
        public const int MaxMapIdLength = 32;
        public const int MaxBuildIdLength = 32;
        public const int MaxPlayersCeiling = 255;
        public const int ContentHashHexLength = 64;
        public const int DefaultListLimit = 100;
        public const int MaxListLimit = 200;

        /// <summary>
        /// "any", never "strict". Strict filters on the content hash, and POSTURE.md is
        /// explicit that the content hash is not §C8-complete and must not gate — under
        /// "any" the registry annotates instead of filtering, the browser greys the rows
        /// it cannot join, and the hash rides along as data.
        /// </summary>
        public const string CompatibilityAny = "any";

        public const string HeartbeatPath = "/v1/heartbeat";
        public const string ListPath = "/v1/list";
        public const string DeregisterPath = "/v1/deregister";

        // ------------------------------------------------------------------ requests

        /// <summary>
        /// The heartbeat body. Exactly the documented field set — the registry REJECTS
        /// unknown fields by design (§4), so "send a bit extra" is a 400, not a courtesy.
        /// </summary>
        public static string BuildHeartbeat(
            string serverId,
            string publicAddress,
            ushort port,
            int protocolVersion,
            string contentHash,
            string name,
            string region,
            string mapId,
            string buildId,
            int playerCount,
            int maxPlayers,
            bool passworded,
            bool dedicated)
        {
            var sb = new StringBuilder(512);
            sb.Append('{');
            AppendInt(sb, "schema", SchemaVersion, first: true);
            AppendString(sb, "server_id", serverId);
            AppendString(sb, "address", publicAddress);
            AppendInt(sb, "port", port);
            AppendInt(sb, "protocol_version", protocolVersion);
            AppendString(sb, "content_hash", contentHash);
            AppendString(sb, "name", name);
            AppendString(sb, "region", region);
            AppendString(sb, "map_id", mapId);
            AppendString(sb, "build_id", buildId);
            AppendInt(sb, "player_count", Mathf.Clamp(playerCount, 0, MaxPlayersCeiling));
            AppendInt(sb, "max_players", Mathf.Clamp(maxPlayers, 0, MaxPlayersCeiling));
            AppendBool(sb, "passworded", passworded);
            AppendBool(sb, "dedicated", dedicated);
            sb.Append('}');
            return sb.ToString();
        }

        public static string BuildDeregister(string serverId)
        {
            var sb = new StringBuilder(96);
            sb.Append('{');
            AppendInt(sb, "schema", SchemaVersion, first: true);
            AppendString(sb, "server_id", serverId);
            sb.Append('}');
            return sb.ToString();
        }

        /// <summary>
        /// The browser query. <paramref name="cursor"/> null or empty is sent as JSON
        /// null, which is what "first page" means on the wire.
        /// </summary>
        public static string BuildListQuery(
            int protocolVersion, string contentHash, int limit = DefaultListLimit, string cursor = null)
        {
            var sb = new StringBuilder(256);
            sb.Append('{');
            AppendInt(sb, "schema", SchemaVersion, first: true);
            AppendInt(sb, "protocol_version", protocolVersion);
            AppendString(sb, "content_hash", contentHash);
            AppendString(sb, "compatibility", CompatibilityAny);
            AppendInt(sb, "limit", Mathf.Clamp(limit, 1, MaxListLimit));
            sb.Append(",\"cursor\":");
            if (string.IsNullOrEmpty(cursor)) sb.Append("null");
            else AppendQuoted(sb, cursor);
            sb.Append('}');
            return sb.ToString();
        }

        public static string Endpoint(string registryUrl, string path)
        {
            if (string.IsNullOrWhiteSpace(registryUrl)) return "";
            string trimmed = registryUrl.Trim();
            while (trimmed.EndsWith("/", StringComparison.Ordinal))
                trimmed = trimmed.Substring(0, trimmed.Length - 1);
            return trimmed + path;
        }

        // ----------------------------------------------------------------- responses

        /// <summary>
        /// Parses a `/v1/list` response. Returns false — never throws, never a half-built
        /// list — for anything that is not a well-formed successful response, so a browser
        /// showing rows is a browser that got rows.
        /// </summary>
        public static bool TryParseList(string json, out DiscoveryListResponse response, out string error)
        {
            response = null;
            error = "";
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "empty response";
                return false;
            }

            DiscoveryListResponse parsed;
            try
            {
                parsed = JsonUtility.FromJson<DiscoveryListResponse>(json);
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }

            if (parsed == null)
            {
                error = "response was not a JSON object";
                return false;
            }
            if (!parsed.ok)
            {
                error = TryParseRejection(json, out DiscoveryRejection rejection)
                    ? rejection.reason_code
                    : "registry refused the query";
                return false;
            }
            if (parsed.schema != SchemaVersion)
            {
                error = "DISCOVERY_SCHEMA_UNSUPPORTED";
                return false;
            }

            if (parsed.servers == null) parsed.servers = new List<DiscoveryServerRow>();
            response = parsed;
            return true;
        }

        public static bool TryParseRejection(string json, out DiscoveryRejection rejection)
        {
            rejection = null;
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                var parsed = JsonUtility.FromJson<DiscoveryRejection>(json);
                if (parsed == null || string.IsNullOrEmpty(parsed.reason_code)) return false;
                rejection = parsed;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ------------------------------------------------------------------ policy

        /// <summary>
        /// Whether this build could join that row. PROTOCOL VERSION ONLY, deliberately:
        /// step-4-minimal compares the version and nothing else at approval, so greying a
        /// row on anything stricter would hide servers a client can actually join.
        /// </summary>
        public static bool IsJoinable(DiscoveryServerRow row, int localProtocolVersion) =>
            row != null && row.protocol_version == localProtocolVersion;

        /// <summary>
        /// Defence in depth for a string that came off the internet and is about to be a
        /// UI label. The service already bounds `name` to printable ASCII, but a browser
        /// that trusts that bound is one service bug away from rendering a control
        /// character; this is the client-side rule §12 asks for, stated in code.
        /// </summary>
        public static string SanitizeForDisplay(string value, int maxLength = MaxNameLength)
        {
            if (string.IsNullOrEmpty(value)) return "";
            var sb = new StringBuilder(Math.Min(value.Length, maxLength));
            for (int i = 0; i < value.Length && sb.Length < maxLength; i++)
            {
                char c = value[i];
                if (c < 0x20 || c > 0x7E) continue;
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Refuses a heartbeat this registry would reject anyway, by name, before it
        /// leaves the process. A server operator reading "serverId must be 8-64 chars"
        /// out of their own log is better served than one reading HTTP 400.
        /// </summary>
        public static bool ValidateHeartbeatConfig(
            string serverId, string publicAddress, string name, out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(serverId) ||
                serverId.Length < MinServerIdLength || serverId.Length > MaxServerIdLength)
            {
                error = $"serverId must be {MinServerIdLength}-{MaxServerIdLength} characters";
                return false;
            }
            for (int i = 0; i < serverId.Length; i++)
            {
                if (!IsIdentifierChar(serverId[i]))
                {
                    error = "serverId accepts letters, digits, dot, underscore and hyphen only";
                    return false;
                }
            }

            if (string.IsNullOrWhiteSpace(publicAddress) || publicAddress.Length > MaxAddressLength)
            {
                error = "publicAddress is required and must be at most " +
                        MaxAddressLength + " characters";
                return false;
            }
            if (IsBindAddress(publicAddress))
            {
                error = "publicAddress is a BIND address (" + publicAddress +
                        "); the registry needs the address other machines dial, and " +
                        "this process cannot discover it — pass -publicAddress";
                return false;
            }

            if (name != null && name.Length > MaxNameLength)
            {
                error = "serverName must be at most " + MaxNameLength + " characters";
                return false;
            }
            return true;
        }

        /// <summary>`0.0.0.0`, `::` and `[::]` are what you bind, never what you dial.</summary>
        public static bool IsBindAddress(string address)
        {
            if (string.IsNullOrWhiteSpace(address)) return true;
            string trimmed = address.Trim();
            return trimmed == "0.0.0.0" || trimmed == "::" || trimmed == "[::]";
        }

        static bool IsIdentifierChar(char c) =>
            (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') ||
            c == '.' || c == '_' || c == '-';

        // ------------------------------------------------------------------ writing

        static void AppendInt(StringBuilder sb, string key, int value, bool first = false)
        {
            if (!first) sb.Append(',');
            AppendQuoted(sb, key);
            sb.Append(':').Append(value.ToString(CultureInfo.InvariantCulture));
        }

        static void AppendBool(StringBuilder sb, string key, bool value)
        {
            sb.Append(',');
            AppendQuoted(sb, key);
            sb.Append(':').Append(value ? "true" : "false");
        }

        static void AppendString(StringBuilder sb, string key, string value)
        {
            sb.Append(',');
            AppendQuoted(sb, key);
            sb.Append(':');
            AppendQuoted(sb, value ?? "");
        }

        static void AppendQuoted(StringBuilder sb, string value)
        {
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || c > 0x7E)
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
