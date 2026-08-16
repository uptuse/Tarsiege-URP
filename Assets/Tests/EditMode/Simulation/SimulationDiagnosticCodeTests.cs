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

            // WHAT USED TO BE HERE, and why the list is now three rather than four.
            //
            // Registering a code means choosing a severity and an owning emitter, which only
            // the bundle that BUILDS the rejection path can do; a guess would be permanent,
            // because the registry is append-only and a code is never reused. So D-6
            // (baselines, recovery), D-7 (late join), D-3 (rollback depth) and D-8 (despawn
            // ordering) each held a member here until they built their path, and each has now
            // left on the same precedent:
            //
            //   RollbackDepthExceeded    — D-3 M3, once its correction ladder emitted it.
            //   LateJoinNotReady         — D-7, once fixed-capacity tick-deadlined admission
            //                              emitted it at four sites (LateJoinAdmission ×3,
            //                              NetworkSessionController ×1).
            //   DespawnOrderingViolation — D-8, HERE. SimulationDamageEgress reports the code
            //                              through ISimDiagnostics at all three Require* seams
            //                              and then throws, so the refusal is countable instead
            //                              of living only in an exception message.
            //                              reason-codes.tsv carries `despawn_ordering_violation`
            //                              as a session-category failure owned by D-8 and bound
            //                              to the `lifecycle_ordering_violation` trace event.
            //                              The row is `planned` because nothing writes that LINE
            //                              into a trace yet — the same shape rollback_depth_exceeded
            //                              has carried since D-3 — and `planned` is a statement
            //                              about the trace writer, never about the mapping this
            //                              fixture guards.
            //
            // A refusal a trace cannot name is a refusal nobody can count. NOTHING IS RESERVED
            // HERE ANY MORE: the three entries above are structurally unmappable — one is not
            // a rejection, two are one member against several registered codes — and no bundle
            // is going to arrive and map them. A member appended in future joins this list only
            // with a reason of that kind, or with a registry row.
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
            Assert.That(names.Length, Is.EqualTo(31),
                "the member count is protocol-visible; a change here is a version bump, " +
                "not a refactor. 28 -> 31 at D-3 M3: CorrectionSequenceMismatch, " +
                "RollbackHistoryExhausted, PredictionHistoryOverflow, pre-declared in " +
                "docs/proposed/phase-d-prediction/FINGERPRINT_LEDGER.md row 3 (cap: N <= 6)");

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
            for (ushort v = 0; v <= 30; v++)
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

            // 27 -> 28 at D-8: DespawnOrderingViolation gained `despawn_ordering_violation`,
            // and the declared-unmapped set shrank by exactly the same one member. The two
            // numbers move together or the map has grown a member from somewhere else.
            Assert.That(mapped, Is.EqualTo(28), "the mapped set is 28 of 31 members today");
            Assert.That(DeclaredUnmapped.Length, Is.EqualTo(3));
            Assert.That(mapped + DeclaredUnmapped.Length,
                Is.EqualTo(Enum.GetNames(typeof(SimDiagnosticCode)).Length),
                "every member is on exactly one side, and the two counts must add to the enum");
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

            Assert.That(checkedCodes, Is.EqualTo(28), "a filter matching nothing is a false green");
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

        /// <summary>
        /// D-8's mapping, pinned by spelling and by registry row rather than by "it is in the
        /// switch". THE REGISTERED STRING WINS: the member is <c>DespawnOrderingViolation</c>
        /// and the code is <c>despawn_ordering_violation</c>, which is the prefix
        /// <c>PooledEntityLifecycleBackend</c> has composed into its lifecycle rejection
        /// strings since the guard landed — this bundle registered the spelling the tree
        /// already wrote instead of minting a synonym, and a synonym is what would split one
        /// condition across two counters forever.
        ///
        /// <para>The row's `status` is deliberately NOT asserted here. Status is a claim about
        /// the NDJSON writer and it will flip to `emitted` the day one exists; pinning it in
        /// this fixture would make that change look like a mapping regression.</para>
        /// </summary>
        [Test]
        public void TheDespawnOrderingCodeIsMappedAndRegistered()
        {
            Assert.That(
                SimDiagnosticCodes.TryGetRegisteredCode(
                    SimDiagnosticCode.DespawnOrderingViolation, out string registered),
                Is.True,
                "D-8 built the rejection path, so the member may no longer be unmapped");
            Assert.That(registered, Is.EqualTo("despawn_ordering_violation"));
            Assert.That(
                SimDiagnosticCodes.ToRegisteredCode(SimDiagnosticCode.DespawnOrderingViolation),
                Is.EqualTo("despawn_ordering_violation"));
            Assert.That((int)SimDiagnosticCode.DespawnOrderingViolation, Is.EqualTo(26),
                "member 26 since v7 — this bundle registers a string, it appends no atom");
            Assert.That(SimDiagnosticCodes.IsCommandCategory(
                SimDiagnosticCode.DespawnOrderingViolation), Is.False);

            Dictionary<string, string> categoryByCode = LoadRegistry();
            Assert.That(categoryByCode.ContainsKey("despawn_ordering_violation"), Is.True,
                "the map may not name a code " + ReasonCodesPath + " never declared");
            Assert.That(categoryByCode["despawn_ordering_violation"], Is.EqualTo("session"));
        }

        [Test]
        public void TheRewiredRefusalSitesNameTheCodeInsteadOfItsSpelling()
        {
            // D-1 UPDATE, and the assertion is unchanged in substance: a refusal names its
            // DIAGNOSTIC and derives the wire spelling from it, instead of retyping the
            // string beside it. What moved is WHERE. D-1 put the wire command behind
            // PlayerCommandIngress, so the sender-mismatch refusal is raised there and the
            // MonoBehaviour only resolves the code it is handed. The other two refusals are
            // GONE ENTIRELY rather than relocated, and that is a stronger outcome than the
            // rewiring this test was written for:
            //
            //   * CommandNonFinite is UNREACHABLE — every wire field is an integer now, and
            //     no bit pattern of an sbyte, ushort or short is NaN or infinity.
            //   * CommandRangeInvalid moved into PlayerCommand.ValidateFields, a pure
            //     function the codec fuzzer exercises without a session.
            string source = File.ReadAllText(Path.Combine(RepoRoot, OwnershipPath));
            string ingress = File.ReadAllText(Path.Combine(
                RepoRoot, "Assets/Scripts/Networking/Players/PlayerCommandIngress.cs"));

            foreach (string retyped in new[]
                     { "RejectCommand(sequence, \"sender_mismatch\")",
                       "RejectCommand(sequence, \"non_finite\")",
                       "RejectCommand(sequence, \"range\")" })
            {
                Assert.That(source.Contains(retyped), Is.False,
                    "the refusal still retypes the registered string: " + retyped);
            }

            // The MonoBehaviour keeps the typed overload — it is what turns every code the
            // ingress path reports into its registered spelling — and it must still exist.
            // D-2 widened it with the Q7 `delta`; the CLAIM is unchanged and is about the first
            // two parameters, so the assertion is narrowed to the prefix rather than pinned to a
            // parameter list that the next instrument will widen again.
            Assert.That(
                source.Contains("void RejectCommand(ushort sequence, SimDiagnosticCode code"),
                Is.True,
                "the typed refusal overload is gone; the wire spelling would have to be retyped");
            Assert.That(source.Contains("SimDiagnosticCodes.ToRegisteredCode(code)"), Is.True,
                "the registered spelling must still be DERIVED from the code, never retyped");

            // The sender-mismatch refusal, at its D-1 site, still names the code.
            Assert.That(
                ingress.Contains("report?.Invoke(SimDiagnosticCode.CommandSenderMismatch, 0"),
                Is.True,
                "the sender-mismatch refusal must name SimDiagnosticCode.CommandSenderMismatch");

            // duplicate_or_out_of_order was RETIRED by D-1 — the change that split it into
            // CommandDuplicate and CommandStale, which is the only change its own registry row
            // permitted. D-0 was required NOT to retire it early; D-1 was required to retire
            // it here and nowhere else. This assertion flipped for that reason and for no
            // other, and it now guards the opposite mistake: writing a retired code again,
            // which registry.py turns into a hard error.
            Assert.That(source.Contains("\"duplicate_or_out_of_order\""), Is.False,
                "duplicate_or_out_of_order is RETIRED at D-1 and must not be written again");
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
