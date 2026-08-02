#!/usr/bin/env python3
"""Reproduction checks for the frozen B1 result.

E3's test line: "Percentile identity: the library reproduces every number in
`MULTIPLAYER_B1_RESULT.md` from the archived `analysis.json`." This file does that and
one step better, in three layers of increasing strength:

    1. doc ↔ analysis      every number in the result table equals the archived
                           analysis.json value. Catches documentation drift.
    2. traces ↔ analysis    the same numbers, recomputed from the per-run NDJSON using
                           only `envelope.percentile` and counting. Catches an analyzer
                           whose recorded output no longer follows from its input.
    3. fixture              the identical extraction over a committed miniature matrix,
                           so layers 1 and 2 skipping on a fresh clone cannot leave this
                           file testing nothing.

Everything about `Artifacts/multiplayer-b1-final-20260801-r7` is READ-ONLY here. The
frozen matrix is opened, never written; `analysis.json` is compared against, never
regenerated; and the recorded verdict — failed, on `impaired-150` — is asserted rather
than re-derived. E3's migration of `Tools/analyze-b1.py` onto this library is a separate
change, and this file is the check that migration has to keep passing.

The extraction below deliberately lives in the test rather than in the library. It is a
reproduction harness for one frozen experiment, not a general analyzer, and putting it
in `envelope.py` would make the library look like it owns B1's scenario semantics.
"""

from __future__ import annotations

import json
import math
import re
import sys
import unittest
from collections import defaultdict
from pathlib import Path

HERE = Path(__file__).resolve().parent
if str(HERE) not in sys.path:
    sys.path.insert(0, str(HERE))

import envelope as ev  # noqa: E402
import manifest as mf  # noqa: E402

REPO_ROOT = HERE.parent.parent
R7 = REPO_ROOT / "Artifacts" / "multiplayer-b1-final-20260801-r7"
RESULT_DOC = REPO_ROOT / "docs" / "MULTIPLAYER_B1_RESULT.md"
MINI = HERE / "fixtures" / "b1-mini"

CONDITIONS = ("clean-20", "impaired-20", "clean-50", "impaired-50",
              "clean-100", "impaired-100", "clean-150", "impaired-150")


# --------------------------------------------------------------- extraction (read-only)

def read_trace(path: Path) -> list[dict]:
    return [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines()
            if line.strip()]


def counted_runs(root: Path) -> list[tuple[str, dict, Path]]:
    runs = []
    for run_json in sorted((root / "runs").glob("*/run.json")):
        metadata = json.loads(run_json.read_text(encoding="utf-8"))
        if metadata.get("class") == "counted":
            runs.append((run_json.parent.name, metadata, run_json.parent))
    return runs


def input_to_motion_ms(server: list[dict], index: int) -> float | None:
    """Milliseconds from the first moving command to the first authoritative motion.

    Mirrors the frozen analyzer's definition exactly, including its 0.1 move-magnitude
    threshold, its 0.1 speed / 0.05 displacement motion test, and its clamp at zero.
    Reproducing a number means reproducing its definition, not an improvement on it.
    """
    accepted = [e for e in server
                if e["ev"] == "command_accepted" and e.get("client_index") == index]
    first_input = next((e for e in accepted if e.get("phase") == 1 and
                        math.hypot(float(e.get("move_x", 0)),
                                   float(e.get("move_y", 0))) > 0.1), None)
    setup = next((e for e in server if e["ev"] == "b1_course_setup"
                  and e.get("client_index") == index), None)
    if first_input is None or setup is None:
        return None
    samples = phase_samples(server, index)
    motion = next((e for e in samples if float(e["speed"]) > 0.1 or
                   math.hypot(float(e["x"]) - float(setup["x"]),
                              float(e["z"]) - float(setup["z"])) > 0.05), None)
    if motion is None:
        return None
    return max(0.0, (float(motion["t"]) - float(first_input["t"])) * 1000.0)


def phase_samples(server: list[dict], index: int, phase: int = 1) -> list[dict]:
    return [e for e in server if e["ev"] == "b1_authoritative_sample"
            and e.get("client_index") == index and e.get("phase") == phase]


def confirm_latencies_ms(client: list[dict]) -> list[float]:
    sent = {int(e["seq"]): float(e["t"]) for e in client
            if e["ev"] == "command_sent" and isinstance(e.get("seq"), int)}
    latencies = []
    for event in client:
        if event["ev"] != "hit_confirmed":
            continue
        sequence = event.get("seq")
        if isinstance(sequence, int) and sequence in sent:
            latencies.append(max(0.0, (float(event["t"]) - sent[sequence]) * 1000.0))
    return latencies


def max_unexpected_discontinuity_m(samples: list[dict]) -> float:
    """The frozen allowance: distance beyond `preceding speed × dt + 0.5 m`."""
    excesses = []
    for before, after in zip(samples, samples[1:]):
        dt = float(after["server_time"]) - float(before["server_time"])
        if dt <= 0 or dt > 0.1:
            continue
        distance = math.sqrt(sum((float(after[axis]) - float(before[axis])) ** 2
                                 for axis in ("x", "y", "z")))
        permitted = max(0.0, float(before["speed"])) * dt + 0.5
        excesses.append(max(0.0, distance - permitted))
    return max(excesses) if excesses else 0.0


class ConditionTotals:
    def __init__(self) -> None:
        self.input_latencies: list[float] = []
        self.confirmations: list[float] = []
        self.fired = 0
        self.hits = 0


def extract(root: Path) -> dict[str, ConditionTotals]:
    """Per-condition sample sets, recomputed from the raw traces. Reads only."""
    totals: dict[str, ConditionTotals] = defaultdict(ConditionTotals)
    for _, metadata, directory in counted_runs(root):
        condition = str(metadata["condition"])
        entry = totals[condition]
        server = read_trace(directory / "server.ndjson")
        for index in (1, 2):
            latency = input_to_motion_ms(server, index)
            if latency is not None:
                entry.input_latencies.append(latency)
            entry.confirmations.extend(
                confirm_latencies_ms(read_trace(directory / f"client-{index}.ndjson")))
            entry.fired += sum(1 for e in server if e["ev"] == "b1_shot_fired"
                               and e.get("client_index") == index)
            entry.hits += sum(max(1, int(e.get("hits", 1))) for e in server
                              if e["ev"] == "b1_target_hit"
                              and e.get("client_index") == index)
    return dict(totals)


def overruns(server: list[dict]) -> tuple[int, int]:
    records = [e for e in server if e["ev"] == "tick_overrun"]
    return len(records), max((int(e["backlog_ticks"]) for e in records), default=0)


# ------------------------------------------------------------------- the result table

_ROW = re.compile(
    r"^\|\s*(?P<condition>[a-z]+-\d+)\s*\|\s*(?P<result>\*{0,2}\w+\*{0,2})\s*\|"
    r"\s*(?P<input_ms>[\d.]+) ms\s*\|\s*(?P<confirm_ms>[\d.]+) ms\s*\|"
    r"\s*(?P<hits>\d+) / (?P<fired>\d+)\s*\|")


def parse_result_table(path: Path) -> dict[str, dict]:
    rows: dict[str, dict] = {}
    for line in path.read_text(encoding="utf-8").splitlines():
        match = _ROW.match(line.strip())
        if match is None:
            continue
        rows[match["condition"]] = {
            "result": match["result"].strip("*"),
            "input_motion_latency_p95_ms": float(match["input_ms"]),
            "hit_confirm_latency_p95_ms": float(match["confirm_ms"]),
            "hit_rounds": int(match["hits"]),
            "server_fired_rounds": int(match["fired"]),
        }
    return rows


# ------------------------------------------------------------------------- the tests

class ResultTableParsing(unittest.TestCase):
    """The parser itself, so a silently-empty parse cannot pass the layers below."""

    def test_it_reads_a_pass_row_and_a_bold_fail_row(self):
        sample = (
            "| clean-20 | pass | 25.034 ms | 66.221 ms | 743 / 743 | all gates passed |\n"
            "| impaired-150 | **fail** | 25.204 ms | 228.595 ms | 722 / 722 | overruns |\n"
            "| Condition | Result | Input-to-motion p95 | Hit-confirm p95 | x | y |\n")
        path = HERE / "fixtures" / "_parser-sample.md"
        path.write_text(sample, encoding="utf-8")
        try:
            rows = parse_result_table(path)
        finally:
            path.unlink()
        self.assertEqual(set(rows), {"clean-20", "impaired-150"})
        self.assertEqual(rows["impaired-150"]["result"], "fail")
        self.assertEqual(rows["clean-20"]["input_motion_latency_p95_ms"], 25.034)
        self.assertEqual(rows["impaired-150"]["hit_rounds"], 722)


class MiniatureFixture(unittest.TestCase):
    """The extraction path, exercised on every checkout.

    Expected values are the ones `fixtures/make-b1-mini.py` was authored to produce, not
    values read back out of the extraction. Nearest-rank p95 over the fixture's four
    per-condition input latencies is the largest of them; over its twenty confirmation
    latencies it is the nineteenth smallest.
    """

    @classmethod
    def setUpClass(cls):
        cls.totals = extract(MINI)

    def test_the_fixture_is_present_and_complete(self):
        self.assertEqual(set(self.totals), {"clean-20", "impaired-150"})
        for condition, entry in self.totals.items():
            with self.subTest(condition=condition):
                self.assertEqual(len(entry.input_latencies), 4)
                self.assertEqual(len(entry.confirmations), 20)

    def test_input_to_motion_p95_is_the_worst_client(self):
        self.assertEqual(
            ev.rounded(ev.percentile(self.totals["clean-20"].input_latencies, 0.95)), 18.0)
        self.assertEqual(
            ev.rounded(ev.percentile(self.totals["impaired-150"].input_latencies, 0.95)),
            28.0)

    def test_hit_confirm_p95_is_the_nineteenth_of_twenty(self):
        self.assertEqual(
            ev.rounded(ev.percentile(self.totals["clean-20"].confirmations, 0.95)), 50.0)
        self.assertEqual(
            ev.rounded(ev.percentile(self.totals["impaired-150"].confirmations, 0.95)),
            210.0)

    def test_shot_and_hit_counts_are_exact(self):
        for condition, entry in self.totals.items():
            with self.subTest(condition=condition):
                self.assertEqual(entry.fired, 20)
                self.assertEqual(entry.hits, 20)

    def test_planted_tick_overruns_are_counted_and_their_backlog_read(self):
        clean = read_trace(MINI / "runs" / "impaired-150-01" / "server.ndjson")
        planted = read_trace(MINI / "runs" / "impaired-150-02" / "server.ndjson")
        self.assertEqual(overruns(clean), (0, 0))
        self.assertEqual(overruns(planted), (3, 11))

    def test_the_planted_discontinuity_is_found_and_the_clean_run_stays_quiet(self):
        planted = read_trace(MINI / "runs" / "impaired-150-02" / "server.ndjson")
        clean = read_trace(MINI / "runs" / "impaired-150-01" / "server.ndjson")
        excess = max_unexpected_discontinuity_m(phase_samples(planted, 1))
        # A 4 m vertical jump against a 0.32 m step and a 0.82 m allowance. The exact
        # value is a golden number; the assertion that matters for the gate is that it
        # clears the frozen 2.0 m allowance, which the clean run never does.
        self.assertEqual(ev.rounded(excess), 3.193)
        self.assertGreater(excess, 2.0)
        self.assertLess(max_unexpected_discontinuity_m(phase_samples(clean, 1)), 2.0)
        # Client 2 shares the run and must stay clean: a per-run maximum would hide this.
        self.assertLess(max_unexpected_discontinuity_m(phase_samples(planted, 2)), 2.0)

    def test_the_fixture_manifest_is_valid_and_declares_no_envelope(self):
        subject = mf.load_manifest(MINI / "manifest.json")
        self.assertEqual(subject.schema, 1)
        self.assertFalse(subject.envelope_declared)


@unittest.skipUnless(R7.is_dir(),
                     f"archived B1 matrix not present at {R7} (untracked artifact)")
class ArchivedMatrix(unittest.TestCase):
    """Layers 1 and 2, against the frozen artifact. Nothing here writes to it."""

    @classmethod
    def setUpClass(cls):
        cls.analysis = json.loads((R7 / "analysis.json").read_text(encoding="utf-8"))
        cls.doc = parse_result_table(RESULT_DOC)
        cls.totals = extract(R7)

    # -- layer 1: the document says what the artifact says ------------------------

    def test_the_result_table_has_all_eight_conditions(self):
        self.assertEqual(set(self.doc), set(CONDITIONS))

    def test_every_number_in_the_result_table_matches_the_archived_analysis(self):
        for condition in CONDITIONS:
            recorded = self.analysis["conditions"][condition]["metrics"]
            stated = self.doc[condition]
            for key in ("input_motion_latency_p95_ms", "hit_confirm_latency_p95_ms",
                        "hit_rounds", "server_fired_rounds"):
                with self.subTest(condition=condition, metric=key):
                    self.assertEqual(stated[key], recorded[key])

    def test_the_stated_verdicts_match_the_recorded_gates(self):
        for condition in CONDITIONS:
            with self.subTest(condition=condition):
                self.assertEqual(self.doc[condition]["result"],
                                 "pass" if self.analysis["conditions"][condition]["pass"]
                                 else "fail")

    def test_the_recorded_verdict_is_a_counted_failure_at_impaired_150(self):
        self.assertFalse(self.analysis["overall_pass"])
        self.assertEqual(self.doc["impaired-150"]["result"], "fail")
        failed = [c for c in CONDITIONS if not self.analysis["conditions"][c]["pass"]]
        self.assertEqual(failed, ["impaired-150"])
        gates = self.analysis["conditions"]["impaired-150"]["gates"]
        self.assertFalse(gates["zero_tick_overruns"])
        self.assertFalse(gates["authoritative_discontinuity"])
        # The failure was not a combat or latency failure, exactly as the doc states.
        self.assertTrue(gates["hit_confirm_latency"])
        self.assertTrue(gates["input_motion_latency"])
        self.assertTrue(gates["stationary_target_hits"])

    def test_the_analysis_declares_the_percentile_method_this_library_implements(self):
        self.assertEqual(self.analysis["percentile_method"], ev.PERCENTILE_NEAREST_RANK)
        self.assertEqual(self.analysis["analysis_kind"], "counted_matrix")

    # -- layer 2: the artifact's numbers follow from its own traces ---------------

    def test_hit_confirm_p95_is_reproduced_from_the_raw_traces(self):
        for condition in CONDITIONS:
            with self.subTest(condition=condition):
                self.assertEqual(
                    ev.rounded(ev.percentile(self.totals[condition].confirmations, 0.95)),
                    self.analysis["conditions"][condition]["metrics"]
                                 ["hit_confirm_latency_p95_ms"])

    def test_input_to_motion_p95_is_reproduced_from_the_raw_traces(self):
        for condition in CONDITIONS:
            with self.subTest(condition=condition):
                self.assertEqual(
                    ev.rounded(ev.percentile(self.totals[condition].input_latencies, 0.95)),
                    self.analysis["conditions"][condition]["metrics"]
                                 ["input_motion_latency_p95_ms"])

    def test_shot_and_hit_counts_are_reproduced_from_the_raw_traces(self):
        for condition in CONDITIONS:
            recorded = self.analysis["conditions"][condition]["metrics"]
            with self.subTest(condition=condition):
                self.assertEqual(self.totals[condition].fired,
                                 recorded["server_fired_rounds"])
                self.assertEqual(self.totals[condition].hits, recorded["hit_rounds"])

    def test_every_condition_contributed_six_client_samples(self):
        for condition in CONDITIONS:
            with self.subTest(condition=condition):
                self.assertEqual(len(self.totals[condition].input_latencies), 6)

    def test_the_matrix_shape_the_result_document_describes(self):
        # "three zero-impairment calibration repetitions and 24 counted repetitions:
        #  … 48 counted client-condition samples" and "all 5,910 actual server-fired
        #  rounds hit".
        self.assertEqual(len(self.analysis["runs"]), 27)
        counted = [r for r in self.analysis["runs"] if r["class"] == "counted"]
        calibration = [r for r in self.analysis["runs"] if r["class"] == "calibration"]
        self.assertEqual(len(counted), 24)
        self.assertEqual(len(calibration), 3)
        self.assertEqual(len(counted) * 2, 48)
        self.assertEqual(sum(t.fired for t in self.totals.values()), 5910)
        self.assertEqual(sum(t.hits for t in self.totals.values()), 5910)

    def test_the_calibration_facts_the_result_document_quotes(self):
        calibration = self.analysis["calibration"]
        self.assertTrue(calibration["valid"])
        self.assertEqual(calibration["completion_ratio_min"], 1.0)
        self.assertEqual(calibration["reference_samples"], {"1": 1498, "2": 1498})

    # -- the failure itself, reproduced ------------------------------------------

    def test_the_impaired_150_overrun_clusters_are_reproduced(self):
        # "The trace contains 10 and 40 tick_overrun records respectively … the
        #  underlying backlogs are real and ranged as high as 38 ticks."
        expected = {"impaired-150-01": 10, "impaired-150-02": 0, "impaired-150-03": 40}
        backlogs = []
        for name, count in expected.items():
            server = read_trace(R7 / "runs" / name / "server.ndjson")
            records, worst = overruns(server)
            with self.subTest(run=name):
                self.assertEqual(records, count)
            backlogs.append(worst)
        self.assertEqual(max(backlogs), 38)

    def test_the_impaired_150_discontinuities_are_reproduced(self):
        # "maximum unexpected authoritative discontinuities of 4.432 m and 5.851 m,
        #  above the frozen 2.0 m allowance … impaired-150-02 passed with zero overruns
        #  and a maximum discontinuity of 0.102 m."
        expected = {("impaired-150-01", 1): 4.432, ("impaired-150-01", 2): 4.142,
                    ("impaired-150-02", 1): 0.1, ("impaired-150-02", 2): 0.102,
                    ("impaired-150-03", 1): 5.851, ("impaired-150-03", 2): 5.844}
        for (name, index), value in expected.items():
            server = read_trace(R7 / "runs" / name / "server.ndjson")
            with self.subTest(run=name, client=index):
                self.assertEqual(
                    ev.rounded(max_unexpected_discontinuity_m(phase_samples(server, index))),
                    value)
        self.assertGreater(expected[("impaired-150-01", 1)], 2.0)
        self.assertLess(expected[("impaired-150-02", 2)], 2.0)

    def test_one_passing_repetition_cannot_rescue_the_condition(self):
        # The preregistration requires all three repetitions to pass, so the gate is
        # the conjunction across runs and not a percentile over them.
        runs = [r for r in self.analysis["runs"] if r["condition"] == "impaired-150"]
        self.assertEqual(len(runs), 3)
        self.assertEqual(sum(1 for r in runs if r["basic_pass"]), 1)
        self.assertFalse(self.analysis["conditions"]["impaired-150"]["pass"])

    # -- the doctrine, demonstrated rather than described --------------------------

    def test_no_envelope_can_be_built_for_this_run_without_inventing_hardware(self):
        """Layer 2 uses `envelope.percentile`, the kernel — and it has to.

        `Envelope.reduce` is the reported path and it needs a `ReferenceHardware` with
        all ten names filled. The r7 manifest carries one string — "Apple Mac mini
        Mac16,10; Apple M4 10-core; 24 GB" — and no GPU, driver, power mode, build type,
        scene or quality settings. Producing an envelope here would mean inventing six
        facts about a machine, which is exactly what this lane exists to stop. The
        reproduction therefore quotes the kernel and says so, and schema 2 is what makes
        the reported path available to future runs.
        """
        subject = mf.load_manifest(R7 / "manifest.json")
        self.assertFalse(subject.envelope_declared)
        with self.assertRaises(mf.ManifestError):
            _ = subject.envelope
        with self.assertRaises(ev.EvidenceError):
            ev.ReferenceHardware.from_dict({"cpu": subject.hardware_text})

    def test_the_archived_analysis_is_not_rewritten_by_reading_it(self):
        before = (R7 / "analysis.json").stat()
        json.loads((R7 / "analysis.json").read_text(encoding="utf-8"))
        after = (R7 / "analysis.json").stat()
        self.assertEqual((before.st_size, before.st_mtime_ns),
                         (after.st_size, after.st_mtime_ns))


if __name__ == "__main__":
    unittest.main()
