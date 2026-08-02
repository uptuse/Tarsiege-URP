from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path

import drift
from contract import ContractError


def sample(index: int, *, fixture: bool = True, rss_step: int = 100,
           tick_ms: float = 5.0, integrity_errors: int = 0) -> dict:
    return {
        "schema": 1, "fixture": fixture, "t": float(index * 10),
        "rss_bytes": 100_000_000 + index * rss_step,
        "alloc_bytes_per_s": 1000.0, "tick_ms": tick_ms,
        "live_ids": 100, "id_capacity": 1000,
        "dedup_keys": 50, "dedup_capacity": 1000,
        "tick_counter": index, "sequence_counter": index,
        "tick_wrap_count": 1 if index >= 2 else 0,
        "sequence_wrap_count": 1 if index >= 3 else 0,
        "integrity_errors": integrity_errors,
    }


class DriftTests(unittest.TestCase):
    def write(self, rows: list[dict]) -> Path:
        handle = tempfile.NamedTemporaryFile("w", suffix=".ndjson", delete=False)
        for row in rows:
            handle.write(json.dumps(row) + "\n")
        handle.close()
        return Path(handle.name)

    def test_fixture_exercises_rules_but_never_claims_evidence(self):
        path = self.write([sample(i) for i in range(12)])
        report, status = drift.analyze_path(
            path, fixture_mode=True, evidence_claim=False)
        self.assertEqual(status, 0)
        self.assertEqual(report["gate_verdict"], "fixture-only")
        self.assertFalse(report["evidence_claim"])
        self.assertTrue(all(cell["state"] == "measured"
                            for cell in report["cells"].values()))

    def test_leak_and_integrity_failures_are_independent_cells(self):
        rows = [sample(i, rss_step=5_000_000,
                       integrity_errors=1 if i == 8 else 0) for i in range(12)]
        report, status = drift.analyze_path(
            self.write(rows), fixture_mode=True, evidence_claim=False)
        self.assertEqual(status, 1)
        self.assertIn("rss_slope_bytes_per_minute", report["failed_cells"])
        self.assertIn("integrity_errors", report["failed_cells"])

    def test_missing_field_and_fixture_mismatch_are_unable(self):
        row = sample(0)
        del row["dedup_capacity"]
        with self.assertRaises(ContractError):
            drift.read_samples(self.write([row]), fixture_mode=True)
        with self.assertRaises(ContractError):
            drift.read_samples(self.write([sample(0, fixture=False)]), fixture_mode=True)

    def test_production_requires_multi_hour_span(self):
        rows = [sample(i, fixture=False) for i in range(130)]
        with self.assertRaises(ContractError) as caught:
            drift.analyze_path(self.write(rows), fixture_mode=False, evidence_claim=True)
        self.assertIn("14400", str(caught.exception))

    def test_production_cli_requires_manifest_and_native_evidence(self):
        path = self.write([sample(i, fixture=False) for i in range(12)])
        with tempfile.NamedTemporaryFile(suffix=".json") as output:
            self.assertEqual(drift.main([str(path), "--out", output.name]), 2)
            report = json.loads(Path(output.name).read_text(encoding="utf-8"))
        self.assertEqual(report["gate_verdict"], "unable")
        self.assertFalse(report["evidence_claim"])

    def test_counter_regression_without_wrap_is_invalid(self):
        rows = [sample(i) for i in range(6)]
        rows[4]["tick_counter"] = 0
        rows[4]["tick_wrap_count"] = rows[3]["tick_wrap_count"]
        with self.assertRaises(ContractError) as caught:
            drift.read_samples(self.write(rows), fixture_mode=True)
        self.assertIn("regressed without a wrap", str(caught.exception))


if __name__ == "__main__":
    unittest.main()
