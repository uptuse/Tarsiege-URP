#!/usr/bin/env python3
"""Tests for the scale report.

The gate this file defends, verbatim from E9: "The report fills the
`MULTIPLAYER_PLAN.md` budget table from artifacts, with a named source for each cell and
an explicit `not measured` for each cell without one. No cell is ever computed by
arithmetic from another cell."

`test_no_cell_is_derived_from_another` is the direct test of the last sentence: it
supplies exactly one metric at a time and asserts that every other cell stays
`not-measured`. A report that back-filled a sibling — an upstream figure from a
downstream one, a p99 from a p95 — fails it.
"""

from __future__ import annotations

import json
import sys
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
if str(HERE) not in sys.path:
    sys.path.insert(0, str(HERE))

import envelope as ev  # noqa: E402
import manifest as mf  # noqa: E402
import registry as reg  # noqa: E402
import scale_report as sr  # noqa: E402
from test_manifest import schema1, schema2  # noqa: E402
from test_registry import budget_row, totals, tsv  # noqa: E402

REPO_ROOT = HERE.parent.parent
RESIDUAL = sr.RESIDUAL_KEY


def ledger(*extra_rows) -> reg.BudgetLedger:
    rows = list(totals()) + list(extra_rows or (budget_row(),))
    return reg.load_bandwidth_budget(tsv(reg.BANDWIDTH_BUDGET_HEADER, *rows))


def cell_input(value, unit, source="runs/64-01/server.ndjson"):
    return {"value": value, "unit": unit, "source": source}


def report(inputs=None, manifest_record=None) -> sr.ScaleReport:
    record = schema2() if manifest_record is None else manifest_record
    return sr.build("scale-64-test", mf.RunManifest(record), ledger(), inputs or {})


def cells_of(built: sr.ScaleReport) -> dict[str, ev.Cell]:
    return {line.metric.key: line.cell for line in built.metrics}


class TableShape(unittest.TestCase):
    def test_every_plan_row_is_present(self):
        # The row labels are quoted from MULTIPLAYER_PLAN.md's "Budgets and gates"
        # table. If the plan's table changes, this list is what notices.
        expected = {
            "Per-client downstream / upstream", "Total server ingress/egress",
            "Packets/sec, MTU fragmentation rate, serialization CPU",
            "Server frame @ 64 (full frame, 16.67 ms tick)", "Server tick overrun",
            "Client prediction + net", "Client render, 63 remotes, 1080p High",
            "Soft corrections (blended, under hard threshold)", "Hard snaps",
            "Concurrent projectiles",
        }
        self.assertEqual({metric.row for metric in sr.PLAN_METRICS}, expected)

    def test_compound_rows_are_split_into_one_metric_per_number(self):
        by_row: dict[str, int] = {}
        for metric in sr.PLAN_METRICS:
            by_row[metric.row] = by_row.get(metric.row, 0) + 1
        self.assertEqual(by_row["Per-client downstream / upstream"], 2)
        self.assertEqual(by_row["Total server ingress/egress"], 2)
        self.assertEqual(by_row["Packets/sec, MTU fragmentation rate, serialization CPU"], 3)
        self.assertEqual(by_row["Server frame @ 64 (full frame, 16.67 ms tick)"], 2)

    def test_metric_keys_are_unique(self):
        keys = [metric.key for metric in sr.PLAN_METRICS]
        self.assertEqual(len(keys), len(set(keys)))

    def test_thresholds_match_the_plans_gate_text(self):
        thresholds = {m.key: (m.op, m.bound) for m in sr.PLAN_METRICS}
        self.assertEqual(thresholds["server_frame_ms_p95"], ("<=", 8.0))
        self.assertEqual(thresholds["server_frame_ms_p99"], ("<=", 12.0))
        self.assertEqual(thresholds["server_tick_overruns"], ("==", 0.0))
        self.assertEqual(thresholds["client_prediction_net_ms_p95"], ("<=", 3.0))
        self.assertEqual(thresholds["client_render_ms_p95"], ("<=", 16.67))
        self.assertEqual(thresholds["soft_corrections_per_s"], ("<", 2.0))
        self.assertEqual(thresholds["hard_snaps_per_10_player_minutes"], ("<", 1.0))
        self.assertEqual(thresholds["concurrent_projectiles_max"], (">=", 200.0))


class NotMeasuredRatherThanDerived(unittest.TestCase):
    def test_an_empty_run_reports_every_cell_as_not_measured(self):
        built = report()
        for key, cell in cells_of(built).items():
            with self.subTest(metric=key):
                self.assertEqual(cell.state, ev.CELL_NOT_MEASURED)
                self.assertIsNone(cell.value)
                self.assertTrue(cell.reason)

    def test_an_unmeasured_cell_names_what_would_have_supplied_it(self):
        cell = cells_of(report())["server_frame_ms_p95"]
        self.assertIn("E5", cell.reason)

    def test_no_cell_is_derived_from_another(self):
        # One metric at a time; everything else must stay not-measured. This is the
        # mechanical form of E9's "No cell is ever computed by arithmetic from another
        # cell" — a report that filled upstream from downstream, or a p99 from a p95,
        # would light up a second cell here.
        for metric in sr.PLAN_METRICS:
            built = report({metric.key: cell_input(1.0, metric.unit)})
            measured = [key for key, cell in cells_of(built).items()
                        if cell.state == ev.CELL_MEASURED]
            with self.subTest(metric=metric.key):
                self.assertEqual(measured, [metric.key])

    def test_a_gate_the_report_cannot_state_is_unable_never_a_pass(self):
        built = report()
        verdicts = {line.metric.key: line.verdict for line in built.metrics}
        self.assertEqual(verdicts["server_frame_ms_p95"], "unable")
        self.assertEqual(verdicts["server_tick_overruns"], "unable")
        self.assertFalse(built.passed)

    def test_the_unattributed_residual_is_an_input_never_a_subtraction(self):
        built = report({"per_client_downstream_bytes_per_s": cell_input(20000.0, "B/s")})
        self.assertEqual(built.residual.state, ev.CELL_NOT_MEASURED)
        self.assertIn("never", built.residual.reason)

        supplied = report({RESIDUAL: cell_input(31.0, "B/s")})
        self.assertEqual(supplied.residual.state, ev.CELL_MEASURED)
        self.assertEqual(supplied.residual.value, 31.0)

    def test_a_report_only_metric_is_never_a_pass_or_a_fail(self):
        built = report({"packets_per_s": cell_input(900.0, "pkt/s")})
        line = next(l for l in built.metrics if l.metric.key == "packets_per_s")
        self.assertEqual(line.verdict, "report-only")

    def test_an_unmeasured_report_only_metric_is_unable_not_quietly_satisfied(self):
        # §7.1 and §7.3 make reporting these the gate, so "no threshold" is not
        # "nothing to prove".
        line = next(l for l in report().metrics if l.metric.key == "packets_per_s")
        self.assertEqual(line.verdict, "unable")


class GateEvaluation(unittest.TestCase):
    def test_a_measured_metric_inside_its_bound_passes(self):
        built = report({"server_frame_ms_p95": cell_input(7.9, "ms")})
        line = next(l for l in built.metrics if l.metric.key == "server_frame_ms_p95")
        self.assertEqual(line.verdict, "pass")

    def test_a_measured_metric_outside_its_bound_fails_with_the_numbers(self):
        built = report({"server_frame_ms_p95": cell_input(8.1, "ms")})
        line = next(l for l in built.metrics if l.metric.key == "server_frame_ms_p95")
        self.assertEqual(line.verdict, "fail")
        self.assertIn("8.1", line.detail)
        self.assertFalse(built.passed)

    def test_one_tick_overrun_fails_because_zero_is_tolerated(self):
        built = report({"server_tick_overruns": cell_input(1.0, "overruns")})
        line = next(l for l in built.metrics if l.metric.key == "server_tick_overruns")
        self.assertEqual(line.verdict, "fail")

    def test_strict_and_non_strict_bounds_are_distinguished(self):
        at_bound = report({"soft_corrections_per_s": cell_input(2.0, "/s")})
        line = next(l for l in at_bound.metrics
                    if l.metric.key == "soft_corrections_per_s")
        self.assertEqual(line.verdict, "fail")  # the plan says "< 2 / sec", not "<= 2"

    def test_a_unit_mismatch_is_unable_not_a_silent_conversion(self):
        built = report({"server_frame_ms_p95": cell_input(0.0079, "s")})
        line = next(l for l in built.metrics if l.metric.key == "server_frame_ms_p95")
        self.assertEqual(line.verdict, "unable")
        self.assertIn("unit mismatch", line.cell.reason)


class EvidenceGrading(unittest.TestCase):
    def test_a_run_with_no_envelope_blocks_every_cell(self):
        built = sr.build("legacy", mf.RunManifest(schema1()), ledger(),
                         {"server_frame_ms_p95": cell_input(1.0, "ms")})
        self.assertFalse(built.manifest_grade["quotable"])
        for cell in cells_of(built).values():
            self.assertEqual(cell.state, ev.CELL_UNABLE)
        self.assertFalse(built.passed)

    def test_a_missing_manifest_blocks_every_cell(self):
        built = sr.build("no-manifest", None, ledger(),
                         {"server_frame_ms_p95": cell_input(1.0, "ms")},
                         manifest_error="manifest.json is absent")
        self.assertIn("absent", " ".join(built.manifest_grade["deficiencies"]))
        self.assertEqual(cells_of(built)["server_frame_ms_p95"].state, ev.CELL_UNABLE)

    def test_a_co_tenanted_host_cannot_state_a_client_render_percentile(self):
        record = schema2()
        record["reference_hardware"]["co_tenanted"] = True
        built = sr.build("co-tenanted", mf.RunManifest(record), ledger(),
                         {"client_render_ms_p95": cell_input(12.0, "ms"),
                          "server_frame_ms_p95": cell_input(7.0, "ms")})
        cells = cells_of(built)
        self.assertEqual(cells["client_render_ms_p95"].state, ev.CELL_UNABLE)
        self.assertIn("co-tenanted", cells["client_render_ms_p95"].reason)
        # E5 is explicit that co-tenancy confounds the render gate and not the server
        # one, so the server cell must survive.
        self.assertEqual(cells["server_frame_ms_p95"].state, ev.CELL_MEASURED)


class Inputs(unittest.TestCase):
    def _write(self, payload) -> Path:
        handle = tempfile.NamedTemporaryFile("w", suffix=".json", delete=False)
        handle.write(json.dumps(payload) if not isinstance(payload, str) else payload)
        handle.close()
        return Path(handle.name)

    def test_an_unknown_metric_is_an_error_not_an_ignored_extra(self):
        path = self._write({"schema": 1,
                            "cells": {"server_frame_ms_p50": cell_input(1.0, "ms")}})
        with self.assertRaises(sr.ScaleReportError) as caught:
            sr.load_inputs(path)
        self.assertIn("unknown metric", str(caught.exception))

    def test_a_value_without_a_source_is_refused(self):
        path = self._write({"schema": 1, "cells": {
            "server_frame_ms_p95": {"value": 1.0, "unit": "ms", "source": "  "}}})
        with self.assertRaises(sr.ScaleReportError) as caught:
            sr.load_inputs(path)
        self.assertIn("no source", str(caught.exception))

    def test_a_missing_field_is_refused(self):
        path = self._write({"schema": 1,
                            "cells": {"server_frame_ms_p95": {"value": 1.0}}})
        with self.assertRaises(sr.ScaleReportError):
            sr.load_inputs(path)

    def test_the_wrong_schema_is_refused(self):
        with self.assertRaises(sr.ScaleReportError):
            sr.load_inputs(self._write({"schema": 99, "cells": {}}))

    def test_malformed_json_fails_closed(self):
        with self.assertRaises(sr.ScaleReportError):
            sr.load_inputs(self._write("{not json"))
        with self.assertRaises(sr.ScaleReportError):
            sr.load_inputs(Path("/nonexistent/scale-inputs.json"))

    def test_ledger_measurement_keys_are_accepted(self):
        path = self._write({"schema": 1, "cells": {
            "ledger_measured_bytes_per_s:entity_type:7001":
                cell_input(400.0, "B/s")}})
        self.assertIn("ledger_measured_bytes_per_s:entity_type:7001",
                      sr.load_inputs(path))

    def test_unknown_top_level_and_cell_fields_fail_closed(self):
        for payload in (
            {"schema": 1, "cells": {}, "derived": True},
            {"schema": 1, "cells": {
                "server_frame_ms_p95": {
                    **cell_input(7.0, "ms"), "estimated": True}}},
        ):
            with self.subTest(payload=payload), self.assertRaises(sr.ScaleReportError):
                sr.load_inputs(self._write(payload))


class LedgerSection(unittest.TestCase):
    def test_an_unallocated_row_is_unable_never_a_pass(self):
        built = report()
        entity = next(line for line in built.ledger if line.scope == "entity_type")
        self.assertEqual(entity.verdict, "unable")
        self.assertEqual(entity.allocation.state, ev.CELL_NOT_MEASURED)
        self.assertFalse(built.passed)

    def test_an_unallocated_budget_reads_as_not_allocated_not_as_not_measured(self):
        # An allocation is a decision nobody has made, not a measurement nobody took.
        entity = next(line for line in report().ledger if line.scope == "entity_type")
        self.assertEqual(entity.allocation.render(), "not allocated")

    def test_a_measured_row_over_its_allocation_fails(self):
        rows = list(totals()) + [budget_row(key="7001", alloc="500")]
        built = sr.build("scale", mf.RunManifest(schema2()),
                         reg.load_bandwidth_budget(tsv(reg.BANDWIDTH_BUDGET_HEADER, *rows)),
                         {"ledger_measured_bytes_per_s:entity_type:7001":
                          cell_input(900.0, "B/s")})
        entity = next(line for line in built.ledger if line.scope == "entity_type")
        self.assertEqual(entity.verdict, "fail")
        self.assertIn("900", entity.detail)
        self.assertFalse(built.passed)

    def test_the_sum_check_travels_with_the_report(self):
        self.assertEqual(report().sum_check["verdict"], "unable")

    def test_ledger_and_residual_units_are_never_silently_coerced(self):
        rows = list(totals()) + [budget_row(key="7001", alloc="500")]
        built = sr.build(
            "scale", mf.RunManifest(schema2()),
            reg.load_bandwidth_budget(tsv(reg.BANDWIDTH_BUDGET_HEADER, *rows)),
            {
                "ledger_measured_bytes_per_s:entity_type:7001":
                    cell_input(10.0, "KiB/s"),
                sr.RESIDUAL_KEY: cell_input(0.0, "bytes/frame"),
            })
        entity = next(line for line in built.ledger if line.scope == "entity_type")
        self.assertEqual(entity.measured.state, ev.CELL_UNABLE)
        self.assertEqual(built.residual.state, ev.CELL_UNABLE)
        self.assertFalse(built.passed)

    def test_boolean_measurements_do_not_become_one(self):
        with self.assertRaises(ev.EvidenceError):
            ev.Cell.measured("metric", True, "B/s", "capture.pcap")


class Rendering(unittest.TestCase):
    def test_markdown_says_not_measured_in_words(self):
        text = sr.render_markdown(report())
        self.assertIn("not measured", text)
        self.assertIn("## Budgets and gates", text)
        self.assertIn("## Per-type ledger (§C11)", text)
        self.assertIn("Unattributed residual", text)

    def test_json_round_trips(self):
        payload = json.loads(ev.dumps(report().to_dict()))
        self.assertEqual(payload["schema"], sr.REPORT_SCHEMA)
        self.assertFalse(payload["overall_pass"])
        self.assertEqual(len(payload["metrics"]), len(sr.PLAN_METRICS))

    def test_a_measured_cell_prints_its_source_and_an_unmeasured_one_its_reason(self):
        text = sr.render_markdown(report({"server_frame_ms_p95":
                                          cell_input(7.0, "ms", "runs/64-01/server.ndjson")}))
        self.assertIn("runs/64-01/server.ndjson", text)
        self.assertIn("*no artifact supplied it", text)


class TheShippedLedger(unittest.TestCase):
    """The report against the real bandwidth-budget.tsv, with no measurements at all."""

    def test_it_builds_and_reports_everything_as_unmeasured(self):
        built = sr.build(
            "today", mf.RunManifest(schema2()),
            reg.load_bandwidth_budget(REPO_ROOT / reg.BANDWIDTH_BUDGET_TSV), {})
        self.assertFalse(built.passed)
        self.assertEqual(built.counts["pass"], 0)
        self.assertTrue(all(line.verdict == "unable" for line in built.ledger))
        self.assertEqual(built.sum_check["verdict"], "unable")
        text = sr.render_markdown(built)
        self.assertIn("not measured", text)
        self.assertNotIn("| 0.0 ", text)  # nothing became a zero on the way out


if __name__ == "__main__":
    unittest.main()
