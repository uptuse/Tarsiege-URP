using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// The refusal-reason presentation map (PLAN_PRESSURE_TEST F9). Pure function,
    /// no UI: what is guarded here is that every reason a SERVER can put in front of
    /// a player has player-readable text, that no token is invented, and that an
    /// unmapped code degrades to "here is the code, ask your host" rather than to a
    /// blank label or a thrown exception.
    ///
    /// <para>This fixture is the seam between three assemblies on purpose.
    /// <c>SessionRefusalText</c> lives in Tarsiege.Runtime and may not reference
    /// Tarsiege.Networking, so its tokens are string literals; EditMode sees both, so
    /// the literals are pinned against the constants that actually produce them here.
    /// A token renamed on the producing side and not here fails this fixture instead
    /// of silently degrading every player's error message to the unknown-code
    /// path.</para>
    /// </summary>
    [TestFixture]
    public sealed class SessionRefusalTextTests
    {
        const string RegistryPath = "Tools/boundary/a2/reason-codes.tsv";

        /// <summary>
        /// Every refusal a client can receive, and the line that writes it. Approval
        /// refusals become NGO's DisconnectReason via ConnectionApprovalResponse.Reason
        /// (NetworkSessionController.OnConnectionApproval); late-join refusal arrives
        /// through DisconnectClient(clientId, reason) in RejectLateJoin.
        /// </summary>
        static IEnumerable<string> ClientReachableCodes()
        {
            yield return SimDiagnosticCodes.ToRegisteredCode(
                SimDiagnosticCode.ContentHashMismatch);
            yield return ConnectionApprovalGate.ProtocolVersionMismatch;
            yield return ConnectionApprovalGate.ApprovalPayloadMalformed;
            yield return SimDiagnosticCodes.ToRegisteredCode(
                SimDiagnosticCode.LateJoinNotReady);
            yield return ServerOverrunTerminalPolicy.RefusedAdmissionReasonCode;
            yield return ServerOverrunTerminalPolicy.MatchAbortedReasonCode;
        }

        static Dictionary<string, string> RegisteredCodes()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            var codes = new Dictionary<string, string>();
            foreach (string raw in File.ReadAllLines(Path.Combine(root, RegistryPath)))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] fields = raw.Split('\t');
                if (fields.Length < 2) continue;
                string code = fields[0].Trim();
                if (code.Length == 0 || code == "code") continue;
                codes[code] = fields[1].Trim();
            }
            return codes;
        }

        // ------------------------------------------------------ the reachable set

        [Test]
        public void EveryRefusalAServerCanSendHasAHeadlineAndARemedy()
        {
            foreach (string code in ClientReachableCodes())
            {
                SessionRefusalText.Refusal refusal = SessionRefusalText.Describe(code);

                Assert.That(refusal.Recognised, Is.True,
                    code + " can reach a player and this build cannot name it — they "
                    + "would be shown the raw token, which is exactly the launch-day "
                    + "support event F9 names");
                Assert.That(refusal.Headline, Is.Not.Empty, code + " has no headline");
                Assert.That(refusal.Remedy, Is.Not.Empty,
                    code + " tells the player what happened but not what to do");
                Assert.That(refusal.Token, Is.EqualTo(code),
                    "the raw code must survive to the screen for support");
                Assert.That(refusal.Headline, Does.Not.Contain("_"),
                    code + "'s headline still reads like a machine token");
            }
        }

        [Test]
        public void WrongBuildRefusalNamesTheOneThingThePlayerHasToDo()
        {
            // The single most likely launch-day support event. Pinned by meaning, not
            // by wording: a remedy that does not say "re-download" is not a remedy.
            foreach (string code in new[] { "content_hash_mismatch",
                                            "protocol_version_mismatch",
                                            "approval_payload_malformed" })
                Assert.That(SessionRefusalText.Describe(code).Remedy.ToLowerInvariant(),
                    Does.Contain("re-download"),
                    code + " is a wrong-build refusal; the remedy is always the same "
                    + "and the player must be told it");
        }

        [Test]
        public void BusyServerRefusalsTellThePlayerItIsNotTheirFault()
        {
            foreach (string code in new[] { "late_join_not_ready",
                                            "server_overrun_refused_admission" })
                Assert.That(SessionRefusalText.Describe(code).Remedy.ToLowerInvariant(),
                    Does.Contain("again"),
                    code + " is transient; the player should be told to retry rather "
                    + "than sent looking for a broken download");
        }

        // ------------------------------------------------- against the §C13 registry

        [Test]
        public void NoMappedTokenIsInvented()
        {
            Dictionary<string, string> registered = RegisteredCodes();
            Assert.That(registered.Count, Is.GreaterThan(40),
                "reason-codes.tsv did not parse — the rest of this fixture would be "
                + "vacuously green");

            foreach (string token in SessionRefusalText.MappedTokens)
                Assert.That(registered.ContainsKey(token), Is.True,
                    token + " has player text but is not in " + RegistryPath
                    + "; presentation may not invent a reason code");
        }

        [Test]
        public void EveryRegisteredReasonCodeFallsThroughGracefully()
        {
            // Most of the registry is trace-side and will never reach a client. The
            // requirement is not that they are all translated — it is that if one ever
            // does arrive, the player gets a sentence and the code, never a blank box.
            foreach (KeyValuePair<string, string> entry in RegisteredCodes())
            {
                SessionRefusalText.Refusal refusal =
                    SessionRefusalText.Describe(entry.Key);

                Assert.That(refusal.Headline, Is.Not.Empty, entry.Key);
                Assert.That(refusal.Remedy, Is.Not.Empty, entry.Key);
                Assert.That(refusal.Token, Is.EqualTo(entry.Key),
                    entry.Key + " lost its code on the way to the screen");
            }
        }

        [Test]
        public void EveryCompatibilityRefusalIsMapped()
        {
            // The compatibility category IS the join-time refusal category: every code
            // in it is decided by ConnectionApprovalGate and handed straight to a
            // stranger's screen. A new one arriving unmapped is the regression.
            foreach (KeyValuePair<string, string> entry in RegisteredCodes())
            {
                if (entry.Value != "compatibility") continue;
                Assert.That(SessionRefusalText.Describe(entry.Key).Recognised, Is.True,
                    entry.Key + " is a compatibility refusal — it reaches a player at "
                    + "join time and needs player text in SessionRefusalText");
            }
        }

        // ------------------------------------------------------------ the fallbacks

        [Test]
        public void AnUnknownTokenKeepsTheCodeAndStillOffersAWayForward()
        {
            SessionRefusalText.Refusal refusal =
                SessionRefusalText.Describe("some_future_reason");

            Assert.That(refusal.Recognised, Is.False);
            Assert.That(refusal.Token, Is.EqualTo("some_future_reason"),
                "an unmapped code must still reach the screen verbatim, or the host "
                + "has nothing to go on");
            Assert.That(refusal.Headline, Is.Not.Empty);
            Assert.That(refusal.Remedy, Is.Not.Empty);
        }

        [Test]
        public void AlreadyHumanTextIsPassedThroughAndNotCalledAReasonCode()
        {
            // SessionControl's own local failures are English sentences, not tokens.
            const string sentence = "The previous network session is still shutting down.";
            SessionRefusalText.Refusal refusal = SessionRefusalText.Describe(sentence);

            Assert.That(refusal.Headline, Is.EqualTo(sentence));
            Assert.That(refusal.HasToken, Is.False,
                "prose is not a reason code and must not be labelled as one");
            Assert.That(refusal.Remedy, Is.Empty,
                "a sentence that already explains itself gets no invented remedy");
        }

        [Test]
        public void NothingAtAllIsStillActionable()
        {
            foreach (string empty in new[] { null, "", "   " })
            {
                SessionRefusalText.Refusal refusal = SessionRefusalText.Describe(empty);
                Assert.That(refusal.Headline, Is.Not.Empty);
                Assert.That(refusal.Remedy, Is.Not.Empty);
                Assert.That(refusal.HasToken, Is.False);
            }
        }

        [Test]
        public void TokenShapeIsTheRegistrysOwnRule()
        {
            Assert.That(SessionRefusalText.IsReasonToken("content_hash_mismatch"), Is.True);
            Assert.That(SessionRefusalText.IsReasonToken("late_join_not_ready"), Is.True);

            Assert.That(SessionRefusalText.IsReasonToken("Connection timed out"), Is.False);
            Assert.That(SessionRefusalText.IsReasonToken("Disconnected."), Is.False);
            Assert.That(SessionRefusalText.IsReasonToken("9lives"), Is.False);
            Assert.That(SessionRefusalText.IsReasonToken("Content_Hash"), Is.False);
            Assert.That(SessionRefusalText.IsReasonToken(""), Is.False);
            Assert.That(SessionRefusalText.IsReasonToken(null), Is.False);
        }
    }
}
