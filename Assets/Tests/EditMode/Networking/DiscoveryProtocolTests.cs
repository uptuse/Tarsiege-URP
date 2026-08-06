using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// The client half of `docs/DISCOVERY_PROTOCOL.md`, tested where it is pure. Nothing
    /// here binds a socket or needs a registry: the payload builders, the response
    /// parser, the version filter and the display sanitizer are all ordinary functions,
    /// which is the whole reason they live apart from the UnityWebRequest transports.
    ///
    /// <para>The bounds asserted here are the doc's §4 bounds. If the service ever
    /// disagrees with these numbers, the Python side's own DocumentContractTests fails
    /// too — two independent readings of one table.</para>
    /// </summary>
    [TestFixture]
    public sealed class DiscoveryProtocolTests
    {
        const string Hash64 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        static string Heartbeat(string serverId = "tarsiege-eu-01", string address = "203.0.113.10",
                                string name = "Ember Ridge") =>
            DiscoveryProtocol.BuildHeartbeat(
                serverId, address, 7979, 5, Hash64, name, "eu-west", "sandbox.01",
                "2026.08.06-1", 3, 64, false, true);

        [Test]
        public void HeartbeatCarriesExactlyTheDocumentedFieldSet()
        {
            string body = Heartbeat();

            // The registry REJECTS unknown fields (§4). "Send a bit extra" is a 400, so
            // the field set is a contract, not a suggestion.
            foreach (string key in new[]
                     {
                         "schema", "server_id", "address", "port", "protocol_version",
                         "content_hash", "name", "region", "map_id", "build_id",
                         "player_count", "max_players", "passworded", "dedicated"
                     })
                Assert.That(body, Does.Contain("\"" + key + "\":"), key + " is missing");

            Assert.That(CountOf(body, "\":"), Is.EqualTo(14),
                "exactly fourteen fields — an extra one is DISCOVERY_FIELD_UNKNOWN");
            Assert.That(body, Does.StartWith("{\"schema\":1,"));
            Assert.That(body, Does.Contain("\"dedicated\":true"));
            Assert.That(body, Does.Contain("\"passworded\":false"),
                "bool must be spelled JSON-style, not .NET-style");
            Assert.That(body, Does.Not.Contain("True"));
        }

        [Test]
        public void PlayerCountsAreClampedRatherThanSentOutOfBounds()
        {
            string body = DiscoveryProtocol.BuildHeartbeat(
                "tarsiege-eu-01", "203.0.113.10", 7979, 5, Hash64, "n", "eu", "m", "b",
                playerCount: 9999, maxPlayers: -3, passworded: false, dedicated: true);

            Assert.That(body, Does.Contain("\"player_count\":255"));
            Assert.That(body, Does.Contain("\"max_players\":0"));
        }

        [Test]
        public void AControlCharacterInANameCannotEscapeTheJsonString()
        {
            string body = Heartbeat(name: "Ember\"\n\aRidge");

            Assert.That(body, Does.Contain("\\\""));
            Assert.That(body, Does.Contain("\\n"));
            Assert.That(body, Does.Contain("\\u0007"));
            Assert.That(body.Split('\n').Length, Is.EqualTo(1),
                "a newline in a value must never be able to forge a second line");
        }

        [Test]
        public void TheListQueryAsksForAnnotationNotFiltering()
        {
            string body = DiscoveryProtocol.BuildListQuery(5, Hash64);

            // "any", never "strict": strict filters on the content hash, and POSTURE.md
            // forbids the hash from gating. Annotate, then grey client-side.
            Assert.That(body, Does.Contain("\"compatibility\":\"any\""));
            Assert.That(body, Does.Contain("\"protocol_version\":5"));
            Assert.That(body, Does.Contain("\"cursor\":null"), "first page is a null cursor");
            Assert.That(body, Does.Contain("\"limit\":100"));

            Assert.That(DiscoveryProtocol.BuildListQuery(5, Hash64, limit: 9999),
                Does.Contain("\"limit\":200"), "limit is clamped to MAX_LIST_LIMIT");
        }

        [Test]
        public void EndpointJoiningToleratesTrailingSlashesAndRefusesAnEmptyUrl()
        {
            Assert.That(DiscoveryProtocol.Endpoint("http://h:8080", "/v1/list"),
                Is.EqualTo("http://h:8080/v1/list"));
            Assert.That(DiscoveryProtocol.Endpoint("http://h:8080///", "/v1/list"),
                Is.EqualTo("http://h:8080/v1/list"));
            Assert.That(DiscoveryProtocol.Endpoint("  ", "/v1/list"), Is.Empty);
        }

        [Test]
        public void ASuccessfulListParsesIntoRows()
        {
            string json =
                "{\"schema\":1,\"ok\":true,\"now_ms\":1700000000000,\"compatibility\":\"any\"," +
                "\"count\":1,\"truncated\":false,\"next_cursor\":null,\"servers\":[{" +
                "\"server_id\":\"tarsiege-eu-01\",\"address\":\"203.0.113.10\",\"port\":7979," +
                "\"name\":\"Ember Ridge\",\"region\":\"eu-west\",\"map_id\":\"sandbox.01\"," +
                "\"build_id\":\"b\",\"protocol_version\":5,\"content_hash\":\"" + Hash64 + "\"," +
                "\"player_count\":3,\"max_players\":64,\"passworded\":false,\"dedicated\":true," +
                "\"compatible\":true,\"reachability\":\"unverified\",\"verified_at_ms\":null," +
                "\"last_heartbeat_ms\":1,\"expires_at_ms\":2,\"age_ms\":0}]}";

            Assert.That(DiscoveryProtocol.TryParseList(json, out var response, out string error),
                Is.True, error);
            Assert.That(response.servers, Has.Count.EqualTo(1));

            DiscoveryServerRow row = response.servers[0];
            Assert.That(row.address, Is.EqualTo("203.0.113.10"));
            Assert.That(row.PortValue, Is.EqualTo((ushort)7979));
            Assert.That(row.protocol_version, Is.EqualTo(5));
            Assert.That(row.reachability, Is.EqualTo("unverified"),
                "§9: every row is an unverified claim and says so");
        }

        [Test]
        public void ARejectionIsNeverMistakenForAnEmptyRegistry()
        {
            string json = "{\"schema\":1,\"ok\":false,\"reason_code\":\"DISCOVERY_RATE_LIMITED\"," +
                          "\"detail\":\"next heartbeat accepted in 4990 ms\"}";

            Assert.That(DiscoveryProtocol.TryParseList(json, out var response, out string error),
                Is.False, "ok:false must not parse as a successful empty list");
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("DISCOVERY_RATE_LIMITED"));

            Assert.That(DiscoveryProtocol.TryParseRejection(json, out var rejection), Is.True);
            Assert.That(rejection.detail, Does.Contain("4990"));
        }

        [Test]
        public void GarbageAndAWrongSchemaFailClosedWithoutThrowing()
        {
            foreach (string json in new[] { "", "   ", "not json at all", "[]" })
                Assert.That(DiscoveryProtocol.TryParseList(json, out _, out _), Is.False, json);

            Assert.That(
                DiscoveryProtocol.TryParseList(
                    "{\"schema\":99,\"ok\":true,\"servers\":[]}", out _, out string error),
                Is.False);
            Assert.That(error, Is.EqualTo("DISCOVERY_SCHEMA_UNSUPPORTED"));
        }

        [Test]
        public void JoinableIsProtocolVersionOnly()
        {
            var same = new DiscoveryServerRow { protocol_version = 5, content_hash = Hash64 };
            var older = new DiscoveryServerRow { protocol_version = 4, content_hash = Hash64 };
            var sameVersionOtherContent =
                new DiscoveryServerRow { protocol_version = 5, content_hash = new string('f', 64) };

            Assert.That(DiscoveryProtocol.IsJoinable(same, 5), Is.True);
            Assert.That(DiscoveryProtocol.IsJoinable(older, 5), Is.False);

            // The content hash must NOT gate: step-4-minimal compares the version only at
            // approval, so greying on the hash would hide servers a client can join.
            Assert.That(DiscoveryProtocol.IsJoinable(sameVersionOtherContent, 5), Is.True);
            Assert.That(DiscoveryProtocol.IsJoinable(null, 5), Is.False);
        }

        [Test]
        public void DisplaySanitizationStripsControlCharactersAndCapsLength()
        {
            Assert.That(DiscoveryProtocol.SanitizeForDisplay("Ember\tRidge"),
                Is.EqualTo("EmberRidge"), "a tab is a control character, not a space");
            Assert.That(DiscoveryProtocol.SanitizeForDisplay("Ember Ridge"),
                Is.EqualTo("Ember Ridge"), "0x20 is printable and must survive");
            Assert.That(DiscoveryProtocol.SanitizeForDisplay("héllo"), Is.EqualTo("hllo"),
                "printable ASCII only, per the doc's display-text class");
            Assert.That(DiscoveryProtocol.SanitizeForDisplay(new string('x', 400)).Length,
                Is.EqualTo(DiscoveryProtocol.MaxNameLength));
            Assert.That(DiscoveryProtocol.SanitizeForDisplay(null), Is.Empty);
        }

        [Test]
        public void ABindAddressIsRefusedBeforeItReachesTheRegistry()
        {
            foreach (string bind in new[] { "0.0.0.0", "::", "[::]", "", "   " })
                Assert.That(DiscoveryProtocol.IsBindAddress(bind), Is.True, bind);
            Assert.That(DiscoveryProtocol.IsBindAddress("203.0.113.10"), Is.False);

            Assert.That(
                DiscoveryProtocol.ValidateHeartbeatConfig(
                    "tarsiege-eu-01", "0.0.0.0", "n", out string error),
                Is.False);
            Assert.That(error, Does.Contain("BIND address"));
            Assert.That(error, Does.Contain("-publicAddress"),
                "the message must name the flag that fixes it");
        }

        [Test]
        public void ServerIdBoundsAreRefusedLocallyRatherThanByAnHttp400()
        {
            Assert.That(DiscoveryProtocol.ValidateHeartbeatConfig("short", "1.2.3.4", "n", out _),
                Is.False, "under MIN_SERVER_ID_LEN");
            Assert.That(
                DiscoveryProtocol.ValidateHeartbeatConfig(new string('a', 65), "1.2.3.4", "n", out _),
                Is.False, "over MAX_SERVER_ID_LEN");
            Assert.That(
                DiscoveryProtocol.ValidateHeartbeatConfig("has/slash!", "1.2.3.4", "n", out string error),
                Is.False);
            Assert.That(error, Does.Contain("letters, digits"));

            Assert.That(
                DiscoveryProtocol.ValidateHeartbeatConfig("tarsiege-eu-01", "1.2.3.4", "n", out _),
                Is.True);
        }

        // ------------------------------------------------------------- launch args

        [Test]
        public void NoRegistryUrlMeansThisProcessAdvertisesNowhere()
        {
            DiscoveryConfig config = DiscoveryLaunchArgs.Parse(new List<string>());

            Assert.That(config.RegistryUrl, Is.Empty);
            Assert.That(config.WantsToAdvertise, Is.False,
                "silence is the default; nothing phones home unconfigured");
            Assert.That(config.IsIncomplete, Is.False);
            Assert.That(config.Region, Is.EqualTo("unknown"));
            Assert.That(config, Is.EqualTo(DiscoveryConfig.Default));
        }

        [Test]
        public void BothFlagSyntaxesAndAnyCasingProduceTheSameConfig()
        {
            DiscoveryConfig equals = DiscoveryLaunchArgs.Parse(new List<string>
            {
                "-registryUrl=http://h:8080", "--SERVERID=tarsiege-eu-01",
                "-serverName=Ember Ridge", "-publicAddress=203.0.113.10", "-region=eu-west"
            });
            DiscoveryConfig spaced = DiscoveryLaunchArgs.Parse(new List<string>
            {
                "-RegistryUrl", "http://h:8080", "-serverId", "tarsiege-eu-01",
                "-servername", "Ember Ridge", "--publicAddress", "203.0.113.10",
                "-region", "eu-west"
            });

            Assert.That(spaced, Is.EqualTo(equals));
            Assert.That(equals.WantsToAdvertise, Is.True);
            Assert.That(equals.ServerName, Is.EqualTo("Ember Ridge"));
        }

        [Test]
        public void UnityOwnArgvIsIgnoredAndTheLastOccurrenceWins()
        {
            DiscoveryConfig config = DiscoveryLaunchArgs.Parse(new List<string>
            {
                "/path/to/Tarsiege", "-batchmode", "-nographics", "-projectPath", "/x/y",
                "-role=server", "-registryUrl=http://first:8080", "-registryUrl=http://last:8080"
            });

            Assert.That(config.RegistryUrl, Is.EqualTo("http://last:8080"));
            Assert.That(config.ServerId, Is.Empty);
            Assert.That(config.IsIncomplete, Is.True,
                "a registry URL with nothing to say is worth one warning, not a heartbeat");
            Assert.That(config.WantsToAdvertise, Is.False);
        }

        [Test]
        public void ADanglingFlagFallsBackAndReportsExactlyOnce()
        {
            DiscoveryConfig config = DiscoveryLaunchArgs.Parse(
                new List<string> { "-serverId=tarsiege-eu-01", "-registryUrl" },
                out IReadOnlyList<string> diagnostics);

            Assert.That(config.RegistryUrl, Is.Empty);
            Assert.That(diagnostics, Has.Count.EqualTo(1));
            Assert.That(diagnostics[0], Does.Contain("-registryUrl"));
            Assert.That(config.ServerId, Is.EqualTo("tarsiege-eu-01"),
                "one bad flag must not discard a good one");
        }

        [Test]
        public void ParsingNeverThrowsOnHostileArgv()
        {
            Assert.DoesNotThrow(() => DiscoveryLaunchArgs.Parse(null));
            Assert.DoesNotThrow(() => DiscoveryLaunchArgs.Parse(new List<string> { null, "", "-" }));
            Assert.That(DiscoveryLaunchArgs.Parse(null), Is.EqualTo(DiscoveryConfig.Default));
        }

        static int CountOf(string haystack, string needle)
        {
            int count = 0;
            for (int i = haystack.IndexOf(needle, System.StringComparison.Ordinal); i >= 0;
                 i = haystack.IndexOf(needle, i + needle.Length, System.StringComparison.Ordinal))
                count++;
            return count;
        }
    }
}
