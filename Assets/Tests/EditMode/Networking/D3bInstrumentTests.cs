using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// D-3b M7 — the instrument residue, pinned (OQ-B9, site-then-schema).
    ///
    /// <para>The D-1 regression this milestone exists to make unrepeatable was SILENT twice
    /// over: the <c>command_accepted</c> field list shrank with no announcement, and the
    /// registry's <c>required_fields</c> never required the fields the analyzers measure off —
    /// so <c>input_motion_latency</c> and <c>scheduled_fire_acceptance</c> became nulls, not
    /// failures, in every condition of every B1 matrix. These pins close both silences: the
    /// registry now DECLARES every field the analyzers read (schema 4, all fields required),
    /// and the declaration is held against both the registry row and the emitting source.</para>
    ///
    /// <para>Source reads, per the precedent <c>CommandIngressDisciplineTests</c> set: the
    /// emitter needs a live NGO session to exercise, and the regression that actually happened
    /// was a field list quietly shrinking — a shape a source pin catches and a behavioural
    /// test on a stub does not.</para>
    /// </summary>
    public sealed class D3bInstrumentTests
    {
        /// <summary>
        /// Schema 4's full field set. `ev` and `t` are recorder-supplied
        /// (<c>NdjsonTrace.EventKey</c>/<c>TimeKey</c>); the other thirteen are the emitter's.
        /// </summary>
        static readonly string[] RequiredFields =
        {
            "cid", "client_index", "delta", "ev", "fire", "move_x", "move_y",
            "phase", "seq", "ski", "space", "t", "x", "y", "z",
        };

        /// <summary>
        /// Every field the analyzers read off <c>command_accepted</c> events, with provenance:
        /// analyze-b1.py `client_metrics` (cid, client_index, phase, move_x, move_y, fire, t —
        /// input latency off move_*, fire windows off fire) and analyze-d3-prediction.py
        /// `input_motion_latency` / `run_integrity` (the same minus fire). Kept honest below by
        /// asserting each name appears in the analyzer sources, so this list cannot pin fields
        /// nothing reads.
        /// </summary>
        static readonly string[] AnalyzerReads =
        {
            "cid", "client_index", "ev", "fire", "move_x", "move_y", "phase", "t",
        };

        static string RepoRoot => Path.GetDirectoryName(Application.dataPath) ?? ".";

        static Dictionary<string, string> TraceEventRow(string eventName)
        {
            string path = Path.Combine(RepoRoot, "Tools/boundary/a2/trace-events.tsv");
            Assert.That(File.Exists(path), Is.True, path);

            // Same TSV dialect as registry.py and check-simulation-boundary.sh: `#` lines and
            // blanks ignored, first surviving line is the header.
            var lines = File.ReadAllLines(path)
                .Where(line => !line.StartsWith("#", StringComparison.Ordinal) &&
                               line.Trim().Length != 0)
                .ToList();
            string[] header = lines[0].Split('\t');
            foreach (string line in lines.Skip(1))
            {
                string[] cells = line.Split('\t');
                Assert.That(cells.Length, Is.EqualTo(header.Length),
                    "trace-events.tsv row width drifted from its header");
                if (cells[0] != eventName) continue;
                var row = new Dictionary<string, string>();
                for (int i = 0; i < header.Length; i++) row[header[i]] = cells[i];
                return row;
            }

            Assert.Fail("trace-events.tsv has no row for " + eventName);
            return null;
        }

        /// <summary>
        /// THE REQUIRED-FIELDS PIN. The registry row must declare, as REQUIRED, every field the
        /// analyzers read — and exactly the schema-4 set, so a field quietly leaving either the
        /// declaration or the analyzers is a red test, never a null measurement. This is the
        /// recurrence guard the D-1 regression lacked (OQ-B9's own words), and it is legal to
        /// have only because the site was fixed first — see the tick-boundary pin below.
        /// </summary>
        [Test]
        public void CommandAcceptedDeclaresEveryFieldTheAnalyzerReads()
        {
            Dictionary<string, string> row = TraceEventRow("command_accepted");

            Assert.That(int.Parse(row["schema_version"]), Is.GreaterThanOrEqualTo(4),
                "schema 4 is the version that made the payload fields required; " +
                "a smaller number is the D-1 shape back again");
            Assert.That(row["status"], Is.EqualTo("emitted"));

            var declared = row["required_fields"]
                .Split(',').Select(name => name.Trim()).ToArray();
            Assert.That(declared, Is.EquivalentTo(RequiredFields),
                "command_accepted's required_fields must be exactly the schema-4 set — " +
                "a missing field re-opens the silent-null path, and an extra one is a " +
                "declaration nothing emits");

            foreach (string field in AnalyzerReads)
                Assert.That(declared, Does.Contain(field),
                    "the analyzers read '" + field + "' off command_accepted; a declaration " +
                    "that does not require it lets the D-1 regression recur as a null");

            // Keep AnalyzerReads honest: every claimed read must exist in an analyzer source.
            string analyzers =
                File.ReadAllText(Path.Combine(RepoRoot, "Tools/analyze-b1.py")) +
                File.ReadAllText(Path.Combine(RepoRoot, "Tools/analyze-d3-prediction.py"));
            foreach (string field in AnalyzerReads.Except(new[] { "ev", "t" }))
                Assert.That(analyzers.Contains("\"" + field + "\""), Is.True,
                    "AnalyzerReads claims the analyzers read '" + field +
                    "' but neither analyzer source mentions it — prune the pin");

            // And the emitter must write every declared field except the recorder-supplied
            // pair, so the registry cannot drift ahead of the code.
            string source = File.ReadAllText(Path.Combine(
                RepoRoot, "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs"));
            int drain = source.IndexOf("void ReportAcceptedCommands()", StringComparison.Ordinal);
            Assert.That(drain, Is.GreaterThan(0), "the command_accepted drain moved");
            string body = source.Substring(drain);
            foreach (string field in RequiredFields.Except(new[] { "ev", "t" }))
                Assert.That(body.Contains("(\"" + field + "\""), Is.True,
                    "ReportAcceptedCommands must emit '" + field +
                    "' — required_fields declares it");
        }

        /// <summary>
        /// THE SITE HALF of OQ-B9's site-then-schema order, pinned so the schema pin above
        /// stays legal. The transport callback's report arm STAGES the acceptance and reads no
        /// transform; the position is sampled at the LateUpdate drain, after the ingress commit
        /// — the tick boundary as seen from a MonoBehaviour. Making the fields required while
        /// the read sat in the callback proper was the forbidden resolution.
        /// </summary>
        [Test]
        public void TheAcceptedRecordSamplesPositionAtTheTickBoundaryNotInTheCallback()
        {
            string source = File.ReadAllText(Path.Combine(
                RepoRoot, "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs"));

            int stage = source.IndexOf(
                "void RecordAcceptedCommand(", StringComparison.Ordinal);
            Assert.That(stage, Is.GreaterThan(0), "the acceptance staging arm moved");
            int stageEnd = source.IndexOf(
                "struct StagedAcceptedRecord", stage, StringComparison.Ordinal);
            Assert.That(stageEnd, Is.GreaterThan(stage), "could not bound the staging arm");
            string stagingBody = source.Substring(stage, stageEnd - stage);

            Assert.That(stagingBody.Contains("transform.position"), Is.False,
                "RecordAcceptedCommand runs inside the transport callback " +
                "(Submit's report delegate fires inline) — a transform read here is the " +
                "exact §C16 residue the SCHEMA 2 note recorded closing");
            Assert.That(stagingBody.Contains("RecordEvidence("), Is.False,
                "the callback arm stages; the tick-boundary drain is the only emitter");

            int lateUpdate = source.IndexOf("void LateUpdate()", StringComparison.Ordinal);
            Assert.That(lateUpdate, Is.GreaterThan(0), "LateUpdate moved");
            int lateUpdateEnd = source.IndexOf(
                "void ReportMissingCommands()", lateUpdate, StringComparison.Ordinal);
            Assert.That(lateUpdateEnd, Is.GreaterThan(lateUpdate),
                "could not bound LateUpdate");
            string lateUpdateBody = source.Substring(lateUpdate, lateUpdateEnd - lateUpdate);

            int commit = lateUpdateBody.IndexOf("TryCommit", StringComparison.Ordinal);
            int drain = lateUpdateBody.IndexOf(
                "ReportAcceptedCommands()", StringComparison.Ordinal);
            Assert.That(commit, Is.GreaterThan(0),
                "LateUpdate no longer commits the staged ingress bookkeeping");
            Assert.That(drain, Is.GreaterThan(commit),
                "the drain must run AFTER the ingress commit, so each record carries the " +
                "scenario phase/index committed from the packet that carried it");
        }

        /// <summary>
        /// The regression pin on <c>056c0af</c>'s first non-zero: <c>commit_tolerated</c> is
        /// still written from Assets, drained from <c>HealthTombstones</c>' staged reports.
        /// D-2.5 registered the carrier and shipped nothing that wrote it — 49 B1 matrix runs
        /// read 0 and would have read 0 at any true rate. A registered carrier nobody emits is
        /// a check-shaped thing that cannot report, and nothing but this pin notices it
        /// leaving.
        /// </summary>
        [Test]
        public void TheCommitTolerantCarrierIsStillEmittedFromAssets()
        {
            string source = File.ReadAllText(Path.Combine(
                RepoRoot, "Assets/Scripts/Networking/Bootstrap/NetworkTraceRecorder.cs"));

            Assert.That(source.Contains("Write(\"commit_tolerated\""), Is.True,
                "NetworkTraceRecorder no longer writes commit_tolerated — the D-2.5 " +
                "registered-but-never-emitted defect is back");
            Assert.That(source.Contains("HealthTombstones.TryTakeToleratedReport"), Is.True,
                "the carrier must drain HealthTombstones' staged tolerance reports; an " +
                "emission from anywhere else is a second write path");

            Dictionary<string, string> row = TraceEventRow("commit_tolerated");
            Assert.That(row["status"], Is.EqualTo("emitted"),
                "the registry must agree the carrier is live");
        }

        // ------------------------------------------------ row 11: the estimator instruments

        /// <summary>
        /// Row 11 (BUNDLE_PLAN §18) — the M7 field-exactness discipline applied to the three
        /// instrument events: each registry row declares EXACTLY the fields its emitter
        /// writes (both directions), each event has exactly one emission site, the branch
        /// drain lives in the Networking assembly (the Runtime controller stages, never
        /// emits), and the clock sample reads no wall-clock API.
        /// </summary>
        [Test]
        public void Row11InstrumentEventsDeclareExactlyWhatTheirEmittersWrite()
        {
            string ownershipSource = File.ReadAllText(Path.Combine(
                RepoRoot, "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs"));

            var events = new (string Name, string[] Required)[]
            {
                ("estimator_sample", new[]
                {
                    "ev", "lead", "observed", "rtt_ms", "seeded", "seq",
                    "slew", "slew_total", "stamp", "t",
                }),
                ("clock_phase_sample", new[]
                {
                    "estimator_last", "ev", "network_time_tick", "sample",
                    "server_time_tick", "sim_tick", "t",
                }),
                ("prediction_branch_sample", new[]
                {
                    "attached", "ev", "replayed", "t", "tick",
                }),
            };

            foreach ((string name, string[] required) in events)
            {
                Dictionary<string, string> row = TraceEventRow(name);
                Assert.That(row["status"], Is.EqualTo("emitted"), name);

                var declared = row["required_fields"]
                    .Split(',').Select(field => field.Trim()).ToArray();
                Assert.That(declared, Is.EquivalentTo(required),
                    name + ": required_fields must be exactly the emitter's set — a missing " +
                    "field re-opens the silent-null path, an extra one is a declaration " +
                    "nothing emits");

                Assert.That(CountOccurrences(ownershipSource, "\"" + name + "\""),
                    Is.EqualTo(1),
                    name + " must have exactly one emission site, in NetworkPlayerOwnership");

                foreach (string field in required.Except(new[] { "ev", "t" }))
                    Assert.That(ownershipSource.Contains("(\"" + field + "\""), Is.True,
                        name + " declares '" + field + "' but the emitter never writes it");
            }

            // The drain-site pin: the Runtime controller STAGES branch samples and never
            // emits — Tarsiege.Runtime sits below the trace assembly, and a second write
            // path would let the streams drift.
            string controllerSource = File.ReadAllText(Path.Combine(
                RepoRoot, "Assets/Scripts/Runtime/Simulation/OwnerPredictionController.cs"));
            Assert.That(controllerSource.Contains("\"prediction_branch_sample\""), Is.False,
                "the controller must stage, never emit — the drain is " +
                "NetworkPlayerOwnership's");
            int drain = ownershipSource.IndexOf("void ReportOwnerPrediction()",
                StringComparison.Ordinal);
            Assert.That(drain, Is.GreaterThan(0), "the owner-prediction drain moved — re-pin");
            Assert.That(
                ownershipSource.IndexOf("\"prediction_branch_sample\"", StringComparison.Ordinal),
                Is.GreaterThan(drain),
                "the branch drain must live inside ReportOwnerPrediction (LateUpdate, after " +
                "the ingress commit — M7's site discipline)");

            // The clock sample orders by a monotone index, not a wall clock: Time.frameCount
            // in this file would be a new SIM001-classed read (§18's pre-landing amendment).
            int clock = ownershipSource.IndexOf("void RecordClockPhaseSample()",
                StringComparison.Ordinal);
            Assert.That(clock, Is.GreaterThan(0), "the clock-phase sampler moved — re-pin");
            Assert.That(ownershipSource.Contains("Time.frameCount"), Is.False,
                "clock_phase_sample must not read Time.frameCount — the monotone `sample` " +
                "index is the ordering key");
        }

        // Row 12's paired-call SITE pin lived here between its landing and its R6 refutation
        // (2026-08-13, MULTIPLAYER_D3_ESTIMATOR_FIX_RESULT.md); row 13 (BUNDLE_PLAN §20)
        // returns the paired call BEHIND the observation deadband, and the pins below hold
        // both halves. The TYPE-level pin
        // (ClientTickEstimatorTests.ThePairedAdvanceThenEstimateSequenceConvergesADeficit…)
        // stands throughout.

        /// <summary>
        /// Row 13 (BUNDLE_PLAN §20) — the deadband's algebra, driven with the MEASURED
        /// process shape (R5/R6, ~39k mints: increments only {0, +1, +2}, every excursion
        /// reverting on the next mint) and with the two planted real-shift shapes the healthy
        /// data never contains. Under measured jitter the fed stream must be PERFECTLY
        /// smooth — that is the whole row: a smooth fed stream is zero estimator slew is
        /// zero stamp jitter, R6's defect dead by construction.
        /// </summary>
        [Test]
        public void TheObservationDeadbandSmoothsMeasuredJitterAndPassesRealShifts()
        {
            // Measured healthy jitter: isolated 0 / +2 excursions, next-mint reversion.
            var deadband = new Tarsiege.Networking.NetworkPlayerOwnership.ObservationDeadband();
            // Increments: +1 +1 0 +2 +1 +2 0 +1 0 +2 +1 +1 +2 0 +1 +1 0 +2 +1 — every 0/+2
            // excursion REVERTS (the measured property), so the cumulative raw-vs-nominal
            // deviation stays in {−1, 0} throughout. An unreverted +2 would be a genuine
            // 1-tick drift, which is the PLANTED shape below, not this fixture's.
            uint[] raw =
            {
                1000, 1001, 1002, 1002, 1004, 1005, 1007, 1007, 1008, 1008,
                1010, 1011, 1012, 1014, 1014, 1015, 1016, 1016, 1018, 1019,
            };
            uint fed = deadband.Feed(raw[0]);
            Assert.That(fed, Is.EqualTo(1000u), "the first observation seeds");
            for (int i = 1; i < raw.Length; i++)
            {
                uint previous = fed;
                fed = deadband.Feed(raw[i]);
                Assert.That(fed, Is.EqualTo(unchecked(previous + 1u)),
                    "under the measured jitter process the fed stream is PERFECTLY smooth " +
                    "(+1 per mint) — mint " + i + " fed " + fed);
            }

            // A planted 3-tick step (a discontinuity ≥ the deadband) passes through raw at
            // the very next mint.
            var step = new Tarsiege.Networking.NetworkPlayerOwnership.ObservationDeadband();
            step.Feed(2000u);
            step.Feed(2001u);
            Assert.That(step.Feed(2005u), Is.EqualTo(2005u),
                "a 3-tick step is a real shift and must pass through raw immediately");

            // A planted monotone drift (persistent +2/mint) passes through within 2 mints:
            // the first +2 smooths (cumulative +1), the second reaches the ±2 band.
            var drift = new Tarsiege.Networking.NetworkPlayerOwnership.ObservationDeadband();
            drift.Feed(3000u);
            uint d1 = drift.Feed(3002u);
            Assert.That(d1, Is.EqualTo(3001u), "one +2 excursion alone is measured jitter");
            uint d2 = drift.Feed(3004u);
            Assert.That(d2, Is.EqualTo(3004u),
                "persistent drift reaches the ±2 cumulative band on the second mint and " +
                "passes through — the estimator's own slew ramps it from here");
        }

        /// <summary>
        /// Row 13's site pin: the mint site feeds the DEADBANDED observation to the paired
        /// sequence — exactly one <c>AdvanceOneTick</c>, before <c>EstimateSendTick</c>, and
        /// the estimate consumes <c>fed</c>, never the raw observation (feeding raw is row
        /// 12's refuted shape back again).
        /// </summary>
        [Test]
        public void TheMintSiteFeedsTheDeadbandedObservationToThePairedSequence()
        {
            string source = File.ReadAllText(Path.Combine(
                RepoRoot, "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs"));

            Assert.That(CountOccurrences(source, "AdvanceOneTick()"), Is.EqualTo(1),
                "exactly one AdvanceOneTick call site — zero is D-11b's saturation, two is " +
                "a double advance per mint");

            int mint = source.IndexOf("uint NextCommandTick()", StringComparison.Ordinal);
            Assert.That(mint, Is.GreaterThan(0), "the mint site moved — re-pin");
            int feed = source.IndexOf("_observationDeadband.Feed(observed)",
                StringComparison.Ordinal);
            int advance = source.IndexOf("AdvanceOneTick()", StringComparison.Ordinal);
            int estimate = source.IndexOf("EstimateSendTick(fed", StringComparison.Ordinal);
            Assert.That(feed, Is.GreaterThan(mint), "the deadband feeds inside the mint site");
            Assert.That(advance, Is.GreaterThan(feed),
                "the paired call runs on the fed stream's mint");
            Assert.That(estimate, Is.GreaterThan(advance),
                "AdvanceOneTick before EstimateSendTick, and the estimate consumes `fed` — " +
                "raw observation into the estimator is row 12's refuted shape");
            Assert.That(source.Contains("EstimateSendTick(observed"), Is.False,
                "no call path may feed the RAW observation to the estimator");
        }

        static int CountOccurrences(string haystack, string needle)
        {
            int count = 0;
            int index = 0;
            while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }
    }
}
