using System.Collections.Generic;

namespace Tarsiege
{
    /// <summary>
    /// One refusal, in words a player can act on. Presentation only — it decides
    /// nothing, sends nothing, and no gameplay or session code reads it.
    ///
    /// <para>The server refuses with a MACHINE code (`content_hash_mismatch`,
    /// `late_join_not_ready`, …) because §C13 requires every rejection to be
    /// machine-readable and diagnosable. That contract is not weakened here:
    /// SessionControl.LastError keeps carrying the raw token, the trace keeps
    /// recording it, and this type only decides what a human is shown next to it.
    /// Wrong-build refusal is the single most likely launch-day support event
    /// (docs/proposed/PLAN_PRESSURE_TEST.md F9), and "content_hash_mismatch" in an
    /// 11px label is not an answer anybody can act on.</para>
    ///
    /// <para>Deliberately string-literal, not a reference to
    /// <c>ConnectionApprovalGate</c> or <c>SimDiagnosticCodes</c>: Tarsiege.Runtime
    /// does not reference Tarsiege.Networking, and this screen must build with no
    /// networking assembly present at all. The literals are pinned against the
    /// producing constants by SessionRefusalTextTests, which sees both assemblies.</para>
    /// </summary>
    public static class SessionRefusalText
    {
        /// <summary>
        /// A headline, a remedy sentence, and the raw token for support. Token is
        /// empty when the message was already a human sentence.
        /// </summary>
        public readonly struct Refusal
        {
            public readonly string Headline;
            public readonly string Remedy;
            public readonly string Token;
            /// <summary>True when the token was one this build knows by name.</summary>
            public readonly bool Recognised;

            public Refusal(string headline, string remedy, string token, bool recognised)
            {
                Headline = headline ?? "";
                Remedy = remedy ?? "";
                Token = token ?? "";
                Recognised = recognised;
            }

            public bool HasToken => Token.Length > 0;
        }

        /// <summary>
        /// Every refusal reason the SERVER can put in front of a client, with the
        /// one place each is written.
        ///
        /// <para>Approval refusals arrive as NGO's <c>DisconnectReason</c>, set from
        /// <c>ConnectionApprovalResponse.Reason</c> in
        /// <c>NetworkSessionController.OnConnectionApproval</c>. `late_join_not_ready`
        /// arrives from <c>DisconnectClient(clientId, reason)</c> in
        /// <c>RejectLateJoin</c>. Nothing else in the tree writes a reason a client
        /// can read — the rest of `Tools/boundary/a2/reason-codes.tsv` is trace-side,
        /// and falls through to the unknown-token path below rather than being
        /// mistranslated.</para>
        /// </summary>
        static readonly Dictionary<string, Refusal> Known = new Dictionary<string, Refusal>
        {
            // ConnectionApprovalGate.Decide -> content hash lanes disagreed.
            ["content_hash_mismatch"] = new Refusal(
                "Your game doesn't match this server.",
                "You and the server are running different builds. Re-download the latest "
                + "build from the link your host shared, unzip it fresh, and delete the old "
                + "copy so you don't open it by mistake.",
                "content_hash_mismatch", true),

            // ConnectionApprovalGate.Decide -> claimed protocol version != local.
            ["protocol_version_mismatch"] = new Refusal(
                "Your game is a different version to this server.",
                "Same fix as a mismatched build: re-download from the link your host "
                + "shared. If you just updated and they haven't, tell them — one of you is "
                + "on the older copy.",
                "protocol_version_mismatch", true),

            // ConnectionApprovalGate.Decide -> payload wrong length / absent.
            ["approval_payload_malformed"] = new Refusal(
                "The server couldn't read what your game sent.",
                "Usually a half-unzipped or modified copy. Delete the folder, re-download "
                + "from your host's link, and unzip it again before opening it.",
                "approval_payload_malformed", true),

            // LateJoinAdmission -> the acknowledgement deadline ran out.
            ["late_join_not_ready"] = new Refusal(
                "The server is busy admitting players.",
                "It ran out of time getting you into the match — nothing is wrong with your "
                + "copy. Wait a few seconds and press JOIN again.",
                "late_join_not_ready", true),

            // ServerOverrunTerminalPolicy -> the ladder is refusing admissions.
            ["server_overrun_refused_admission"] = new Refusal(
                "The server is overloaded and isn't taking new players right now.",
                "Nothing is wrong with your copy. Wait a minute and press JOIN again — it "
                + "reopens by itself once the server catches up.",
                "server_overrun_refused_admission", true),

            // ServerOverrunTerminalPolicy -> terminal rung; the match is over.
            ["server_overrun_match_aborted"] = new Refusal(
                "The server ended the match because it fell behind.",
                "Nothing is wrong with your copy. Wait for your host to say it's back up, "
                + "then press JOIN again.",
                "server_overrun_match_aborted", true),
        };

        /// <summary>
        /// True when <paramref name="text"/> is shaped like a registered reason code
        /// — the <c>[a-z][a-z0-9_]*</c> rule that `Tools/boundary/a2/reason-codes.tsv`
        /// enforces on every code. Anything else is already a human sentence
        /// (SessionControl's own local errors are English) and is passed through
        /// untouched rather than being called a "reason code" it is not.
        /// </summary>
        public static bool IsReasonToken(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 64) return false;
            char first = text[0];
            if (first < 'a' || first > 'z') return false;
            for (int i = 1; i < text.Length; i++)
            {
                char c = text[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
                if (!ok) return false;
            }
            return true;
        }

        /// <summary>
        /// Turn whatever the session layer last reported into something a player can
        /// act on. Never throws, never returns an empty headline, and never loses the
        /// token: an unmapped code still reaches the screen verbatim so a host can be
        /// asked about it.
        /// </summary>
        public static Refusal Describe(string rawError)
        {
            string text = rawError == null ? "" : rawError.Trim();

            if (text.Length == 0)
                return new Refusal(
                    "The connection ended without a reason.",
                    "The server may be down, restarting, or unreachable from your network. "
                    + "Check the address and port with your host, then try again.",
                    "", false);

            if (!IsReasonToken(text))
                return new Refusal(text, "", "", false);

            if (Known.TryGetValue(text, out Refusal known)) return known;

            return new Refusal(
                "The server turned you away.",
                "Send your host the reason code below. If in doubt, re-download the game "
                + "from their link first — a mismatched download is the usual cause.",
                text, false);
        }

        /// <summary>The codes this build can name, for tests and support tooling.</summary>
        public static IEnumerable<string> MappedTokens => Known.Keys;
    }
}
