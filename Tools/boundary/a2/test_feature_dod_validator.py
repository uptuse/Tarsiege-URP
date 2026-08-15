#!/usr/bin/env python3
"""Fixtures for the standalone §C14 feature record validator."""

from __future__ import annotations

import csv
import shutil
import sys
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
if str(HERE) not in sys.path:
    sys.path.insert(0, str(HERE))

import feature_dod_validator as dod  # noqa: E402


FIXTURE = HERE / "fixtures" / "feature-dod"


class FeatureDodFixture(unittest.TestCase):
    def setUp(self) -> None:
        self._temp = tempfile.TemporaryDirectory()
        self.addCleanup(self._temp.cleanup)
        self.root = Path(self._temp.name)
        for name in ("feature-dod.tsv", "network-prefabs.tsv", "content-manifest.tsv"):
            shutil.copy2(FIXTURE / name, self.root / name)

    @property
    def table(self) -> Path:
        return self.root / "feature-dod.tsv"

    def findings(self) -> list[dod.Finding]:
        return dod.validate(
            self.table,
            self.root / "network-prefabs.tsv",
            self.root / "content-manifest.tsv",
        )

    def rows(self) -> list[list[str]]:
        with self.table.open(newline="", encoding="utf-8") as stream:
            return list(csv.reader(stream, delimiter="\t"))

    def write_rows(self, rows: list[list[str]]) -> None:
        with self.table.open("w", newline="", encoding="utf-8") as stream:
            csv.writer(stream, delimiter="\t", lineterminator="\n").writerows(rows)

    def set_cell(self, data_row: int, column: str, value: str) -> None:
        rows = self.rows()
        rows[data_row][rows[0].index(column)] = value
        self.write_rows(rows)

    def codes(self) -> set[str]:
        return {finding.code for finding in self.findings()}

    def test_complete_fixture_passes(self) -> None:
        self.assertEqual(self.findings(), [])

    def test_blank_answer_fails(self) -> None:
        self.set_cell(1, "answer_07_randomness", "")
        self.assertIn("F1-DOD-001", self.codes())

    def test_invalid_status_fails(self) -> None:
        self.set_cell(1, "status", "done")
        self.assertIn("F1-DOD-003", self.codes())

    def test_stable_id_missing_from_both_authorities_fails(self) -> None:
        self.set_cell(1, "stable_id", "9999")
        self.assertIn("F1-DOD-004", self.codes())

    def test_network_prefab_without_active_matching_row_fails(self) -> None:
        rows = self.rows()
        self.write_rows(rows[:2])
        findings = self.findings()
        self.assertTrue(any(
            finding.code == "F1-DOD-006" and finding.subject == "7002"
            for finding in findings))

    def test_network_prefab_path_mismatch_fails(self) -> None:
        self.set_cell(1, "source_path", "Assets/Wrong.prefab")
        self.assertIn("F1-DOD-006", self.codes())

    def test_local_only_requires_all_five_substantive_answers(self) -> None:
        self.set_cell(1, "classification", "Local-only")
        self.assertIn("F1-DOD-005", self.codes())

        for column in dod.LOCAL_COLUMNS:
            self.set_cell(1, column, "proof:test-or-static-analysis")
        self.assertNotIn("F1-DOD-005", self.codes())

    def test_non_local_rows_cannot_carry_partial_local_exemptions(self) -> None:
        self.set_cell(1, "server_stripped", "some test")
        self.assertIn("F1-DOD-005", self.codes())

    def test_unknown_classification_fails(self) -> None:
        self.set_cell(1, "classification", "SometimesNetworked")
        self.assertIn("F1-DOD-003", self.codes())

    def test_header_drift_is_cannot_run(self) -> None:
        rows = self.rows()
        rows[0][0] = "feature"
        self.write_rows(rows)
        with self.assertRaises(dod.InputError):
            self.findings()


class RepositoryRecord(unittest.TestCase):
    def test_repository_record_covers_the_live_network_prefab_inventory(self) -> None:
        self.assertEqual(dod.validate(
            HERE / "feature-dod.tsv",
            HERE / "network-prefabs.tsv",
            HERE / "content-manifest.tsv",
        ), [])


if __name__ == "__main__":
    unittest.main()
