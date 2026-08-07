using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// D-0 — the §C13 diagnostics spine.
    ///
    /// <para><b>What is actually at risk here, and it is not "the enum compiles".</b> Two
    /// registries already govern this vocabulary and neither one is the C# enum: the members
    /// below are protocol-visible NUMBERS (A2-006 fails any change to them without a version
    /// bump), and <c>Tools/boundary/a2/reason-codes.tsv</c> holds the STRINGS that go on the
    /// wire and into every archived trace. The failure mode this fixture exists to prevent is
    /// the two drifting apart quietly: a member added with no registered string, a string
    /// renamed to "match" a member, or a mapping that names a code the registry never
    /// declared. Each of those looks fine in a diff and reclassifies history in an
    /// analyzer.</para>
    ///
    /// <para><b>The uniqueness test is deliberately named for the zero.</b> The map's original
    /// <c>DiagnosticCodes_AreUniqueAndNonZero</c> would have rejected <c>None = 0</c>, and
    /// rejecting it buys nothing: <c>default(SimDiagnosticCode)</c> is 0 whether or not a
    /// member claims it, so an unnamed zero is not an unreachable zero — only an unnamed
    /// one.</para>
    /// </summary>
    public sealed class SimulationDiagnosticCodeTests
    {
        const string ReasonCodesPath = "Tools/boundary/a2/reason-codes.tsv";
        const string OwnershipPath = "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs";

        /// <summary>
        /// Members with no 1:1 registered string, each with the reason it has none. A member
        /// that is neither mapped nor listed here fails the closure test below — which is the
        /// point: the next executor to append a code must make a DECISION, not an omission.
        /// </summary>
        static readonly SimDiagnosticCode[] DeclaredUnmapped =
        {
            // Not a rejection; it has no wire name by construction.
            SimDiagnosticCode.None,

            // ONE member, SEVERAL registered codes. A function cannot pick, and collapsing
            // them would destroy the distinction the gates measure (E7 bounds promotions and
            // demotions separately; §C2's shed → refuse → abort order IS the overrun gate).
            SimDiagnosticCode.RelevanceTransition,
            SimDiagnosticCode.ServerTickOverrun,

            // No registered code yet. Registering one means choosing a severity and an owning
            // emitter, which D-6 (baselines, recovery), D-3 (rollback depth), D-7 (late join)
            // and D-8 (despawn ordering) decide when they build those paths. A guess here
            // would be permanent: the registry is append-only and a code is never reused.
            SimDiagnosticCode.BaselineMissing,
            SimDiagnosticCode.BaselineInvalid,
            SimDiagnosticCode.BaselineRecoveryRateExceeded,
            SimDiagnosticCode.RollbackDepthExceeded,
            SimDiagnosticCode.LateJoinNotReady,
            SimDiagnosticCode.DespawnOrderingViolation
        };

        static string RepoRoot => Path.GetDirectoryName(Application.dataPath) ?? ".";

        static IEnumerable<SimDiagnosticCode> AllCodes()
        {
            foreach (SimDiagnosticCode value in Enum.GetValues(typeof(SimDiagnosticCode)))
                yield return value;
        }

        [Test]
        public void DiagnosticCodes_AreUnique_AndOnlyNoneIsZero()
        {
            string[] names = Enum.GetNames(typeof(SimDiagnosticCode));
            Assert.That(names.Length, Is.EqualTo(28),
                "the member count is protocol-visible; a change here is a version bump, " +
                "not a refactor");

            var byValue = new Dictionary<ushort, string>();
            foreach (string name in names)
            {
                var code = (SimDiagnosticCode)Enum.Parse(typeof(SimDiagnosticCode), name);
                ushort value = (ushort)code;

                Assert.That(byValue.ContainsKey(value), Is.False,
                    "value " + value + " is claimed by both " + name + " and " +
                    (byValue.ContainsKey(value) ? byValue[value] : "?") +
                    " — protocol-visible numbering is append-only and never duplicated");
                byValue[value] = name;

                if (value == 0)
                    Assert.That(name, Is.EqualTo("None"), "only None may be zero");
                else
                    Assert.That(name, Is.Not.EqualTo("None"));
            }

            // Append-only means the numbering is dense from 0 with no reservation gaps yet;
            // a future retirement may open one, and that day this assertion is the place the
            // retirement gets recorded rather than absorbed.
            for (ushort v = 0; v <= 27; v++)
                Assert.That(byValue.ContainsKey(v), Is.True, "no member claims value " + v);
        }

        [Test]
        public void DiagnosticCodes_CoverEverySectionC13Reason()
        {
            // §C13's bullets, verbatim from the reason-codes.tsv header quote, paired with
            // the member that names each. A new bullet with no code fails here.
            var bullets = new (string Bullet, SimDiagnosticCode Code)[]
            {
                ("state-hash mismatch BY COMPONENT", SimDiagnosticCode.StateHashMismatchByComponent),
                ("position threshold", SimDiagnosticCode.PositionThreshold),
                ("velocity threshold", SimDiagnosticCode.VelocityThreshold),
                ("attachment threshold", SimDiagnosticCode.AttachmentThreshold),
                ("command missing", SimDiagnosticCode.CommandMissing),
                ("command duplicate", SimDiagnosticCode.CommandDuplicate),
                ("command stale", SimDiagnosticCode.CommandStale),
                ("command future", SimDiagnosticCode.CommandFuture),
                ("command rate-excessive", SimDiagnosticCode.CommandRateExcessive),
                ("content mismatch", SimDiagnosticCode.ContentHashMismatch),
                ("protocol mismatch", SimDiagnosticCode.ProtocolVersionMismatch),
                ("predicted-artifact merge timeout", SimDiagnosticCode.PredictedArtifactMergeTimeout),
                ("predicted-artifact cancel timeout", SimDiagnosticCode.PredictedArtifactCancelled),
                ("event duplicate suppression", SimDiagnosticCode.EventDuplicateSuppressed),
                ("relevance transition", SimDiagnosticCode.RelevanceTransition),
                ("server overrun", SimDiagnosticCode.ServerTickOverrun)
            };

            foreach ((string bullet, SimDiagnosticCode code) in bullets)
                Assert.That(code, Is.Not.EqualTo(SimDiagnosticCode.None),
                    "§C13 bullet '" + bullet + "' has no diagnostic code");

            // THE ONE BULLET WITH NO MEMBER, recorded rather than papered over. §C13's last
            // bullet is "bytes and serialization time by message and entity type" — a
            // MEASUREMENT against a budget, emitted by the evidence tooling, not a refusal
            // any simulation path returns. Its three registered codes
            // (bandwidth_allocation_exceeded, bandwidth_unattributed_residual,
            // serialization_time_exceeded) therefore have no SimDiagnosticCode member, and
            // the map's own D-0 list does not contain one either. Inventing a member to make
            // a "one code per bullet" sentence literally true would spend a protocol atom on
            // a category no rejection uses.
            foreach (SimDiagnosticCode code in AllCodes())
            {
                if (!SimDiagnosticCodes.TryGetRegisteredCode(code, out string registered))
                    continue;
                Assert.That(registered.StartsWith("bandwidth_", StringComparison.Ordinal),
                    Is.False, "no member maps into the bandwidth category");
                Assert.That(registered, Is.Not.EqualTo("serialization_time_exceeded"));
            }
        }

        [Test]
        public void EveryMemberIsEitherMappedOrDeclaredUnmapped()
        {
            var declared = new HashSet<SimDiagnosticCode>(DeclaredUnmapped);
            int mapped = 0;

            foreach (SimDiagnosticCode code in AllCodes())
            {
                bool hasString = SimDiagnosticCodes.TryGetRegisteredCode(code, out string registered);
                if (hasString)
                {
                    mapped++;
                    Assert.That(declared.Contains(code), Is.False,
                        code + " is both mapped and declared unmapped");
                    Assert.That(registered, Is.Not.Null.And.Not.Empty);
                }
                else
                {
                    Assert.That(declared.Contains(code), Is.True,
                        code + " has no registered code and is not in DeclaredUnmapped — " +
                        "a new member needs a decision recorded, not an omission");
                }
            }

            Assert.That(mapped, Is.EqualTo(19), "the mapped set is 19 of 28 members today");
            Assert.That(DeclaredUnmapped.Length, Is.EqualTo(9));
        }

        [Test]
        public void EveryMappedStringIsRegisteredInReasonCodesTsv()
        {
            Dictionary<string, string> categoryByCode = LoadRegistry();
            Assert.That(categoryByCode.Count, Is.GreaterThan(40),
                "the registry parse found almost nothing — the reader, not the registry, is wrong");

            int checkedCodes = 0;
            foreach (SimDiagnosticCode code in AllCodes())
            {
                if (!SimDiagnosticCodes.TryGetRegisteredCode(code, out string registered))
                    continue;

                checkedCodes++;
                Assert.That(categoryByCode.ContainsKey(registered), Is.True,
                    code + " maps to '" + registered + "', which is not registered in " +
                    ReasonCodesPath + " — the map may not invent a code");

                if (SimDiagnosticCodes.IsCommandCategory(code))
                {
                    Assert.That(categoryByCode[registered], Is.EqualTo("command"),
                        registered + " is mapped as a command-category code but the registry " +
                        "files it under '" + categoryByCode[registered] + "'");
                }
            }

            Assert.That(checkedCodes, Is.EqualTo(19), "a filter matching nothing is a false green");
        }

        [Test]
        public void CommandCategoryIsExactlyTheCommandMembers()
        {
            var expected = new HashSet<SimDiagnosticCode>
            {
                SimDiagnosticCode.CommandMissing,
                SimDiagnosticCode.CommandDuplicate,
                SimDiagnosticCode.CommandStale,
                SimDiagnosticCode.CommandFuture,
                SimDiagnosticCode.CommandRateExcessive,
                SimDiagnosticCode.CommandByteLimit,
                SimDiagnosticCode.CommandRangeInvalid,
                SimDiagnosticCode.CommandSenderMismatch,
                SimDiagnosticCode.CommandNonFinite,
                SimDiagnosticCode.CommandQueueOverflow
            };

            foreach (SimDiagnosticCode code in AllCodes())
            {
                Assert.That(SimDiagnosticCodes.IsCommandCategory(code),
                    Is.EqualTo(expected.Contains(code)),
                    code + " is on the wrong side of the command-category predicate");
            }

            Assert.That(expected.Count, Is.EqualTo(10));
        }

        [Test]
        public void ToRegisteredCodeThrowsRatherThanInventingAFallback()
        {
            // A fallback string would put a well-formed-looking reason into a trace for a
            // code nobody registered — the exact failure the registry exists to make loud.
            foreach (SimDiagnosticCode code in DeclaredUnmapped)
            {
                Assert.Throws<ArgumentOutOfRangeException>(
                    () => SimDiagnosticCodes.ToRegisteredCode(code),
                    "ToRegisteredCode(" + code + ") must throw, not guess");
            }

            Assert.That(SimDiagnosticCodes.ToRegisteredCode(SimDiagnosticCode.CommandStale),
                Is.EqualTo("command_stale"));
        }

        [Test]
        public void TheThreeAlreadyEmittedCodesKeepTheirArchivedSpelling()
        {
            // Every archived B1 trace carries these three strings. Renaming one to match its
            // C# member is precisely the "reused code" the registry forbids: an analyzer that
            // stops recognising `sender_mismatch` silently reclassifies history. The member
            // keeps the map's name; THE REGISTERED STRING WINS.
            Assert.That(SimDiagnosticCodes.ToRegisteredCode(SimDiagnosticCode.CommandSenderMismatch),
                Is.EqualTo("sender_mismatch"));
            Assert.That(SimDiagnosticCodes.ToRegisteredCode(SimDiagnosticCode.CommandNonFinite),
                Is.EqualTo("non_finite"));
            Assert.That(SimDiagnosticCodes.ToRegisteredCode(SimDiagnosticCode.CommandRangeInvalid),
                Is.EqualTo("range"));
        }

        [Test]
        public void TheRewiredRefusalSitesNameTheCodeInsteadOfItsSpelling()
        {
            // The three sites above are inside an [Rpc] on a NetworkBehaviour, so there is no
            // unit seam to call. What IS checkable, and what the bundle actually claims, is
            // that the call sites no longer retype the wire spelling — while the four
            // refusals whose registered code has no enum member still legitimately do.
            string source = File.ReadAllText(Path.Combine(RepoRoot, OwnershipPath));

            foreach (string retyped in new[]
                     { "RejectCommand(sequence, \"sender_mismatch\")",
                       "RejectCommand(sequence, \"non_finite\")",
                       "RejectCommand(sequence, \"range\")" })
            {
                Assert.That(source.Contains(retyped), Is.False,
                    "the refusal still retypes the registered string: " + retyped);
            }

            foreach (string typed in new[]
                     { "RejectCommand(sequence, SimDiagnosticCode.CommandSenderMismatch)",
                       "RejectCommand(sequence, SimDiagnosticCode.CommandNonFinite)",
                       "RejectCommand(sequence, SimDiagnosticCode.CommandRangeInvalid)" })
            {
                Assert.That(source.Contains(typed), Is.True,
                    "the typed refusal is missing: " + typed);
            }

            // duplicate_or_out_of_order is RETIRED by the change that splits it into
            // CommandDuplicate and CommandStale — D-1, not this bundle. Retiring it early
            // leaves a real rejection with no name; leaving it after the split leaves the
            // registry describing a code nothing writes. It stays a string until then.
            Assert.That(source.Contains("RejectCommand(sequence, \"duplicate_or_out_of_order\")"),
                Is.True, "D-0 must not retire duplicate_or_out_of_order early");
        }

        static Dictionary<string, string> LoadRegistry()
        {
            string path = Path.Combine(RepoRoot, ReasonCodesPath);
            Assert.That(File.Exists(path), Is.True, "registry missing: " + path);

            var byCode = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] cols = line.Split('\t');
                if (cols.Length < 7) continue;
                if (cols[0] == "code") continue;   // the header row
                byCode[cols[0]] = cols[1];
            }

            return byCode;
        }
    }
}
