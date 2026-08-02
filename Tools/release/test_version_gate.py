#!/usr/bin/env python3
"""Planted R3 tests: provenance, compatibility, matrix, and rollback closure."""

from __future__ import annotations

import json
import subprocess
import sys
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory

import version_gate as vg


FLEET_HEADER = "\t".join(vg.FLEET_HEADER)
CANDIDATE_HEADER = "\t".join(vg.CANDIDATE_HEADER)
H1 = "1" * 16
H2 = "2" * 16
H3 = "3" * 16
C1 = "a" * 64
C2 = "b" * 64


class VersionFixture(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = TemporaryDirectory()
        self.addCleanup(self._tmp.cleanup)
        self.root = Path(self._tmp.name)
        self.fleet = self.root / "fleet.tsv"
        self.candidate = self.root / "candidate.tsv"
        self.old = self.root / "old.bin"
        self.new = self.root / "new.bin"
        self.old.write_bytes(b"old")
        self.new.write_bytes(b"new")

    def fleet_row(self, deployment: str, role: str, build: str, *, protocol: str = "1",
                  surface: str = H1, registry: str = H2, content: str = C1,
                  artifact: str | None = None, rollback: str = "none",
                  at: str = "2026-01-01T00:00:00Z", provenance: str = "recorded") -> str:
        return "\t".join((deployment, role, build, protocol, surface, registry, content,
                          artifact or str(self.old), rollback, at, provenance, "fixture"))

    def write_fleet(self, *rows: str) -> None:
        self.fleet.write_text(FLEET_HEADER + "\n" + "\n".join(rows) + "\n",
                              encoding="utf-8")

    def write_candidate(self, *, build: str = "candidate", protocol: str = "1",
                        surface: str = H1, registry: str = H2, content: str = C1,
                        artifact: str | None = None, provenance: str = "recorded") -> None:
        row = "\t".join((build, protocol, surface, registry, content,
                         artifact or str(self.new), provenance))
        self.candidate.write_text(CANDIDATE_HEADER + "\n" + row + "\n", encoding="utf-8")

    def recorded_pair(self) -> None:
        self.write_fleet(
            self.fleet_row("prod", "server", "old"),
            self.fleet_row("prod", "client", "old"))

    def test_missing_table_cannot_run(self):
        with self.assertRaises(vg.CannotRun):
            vg.load_fleet(self.root / "absent.tsv")

    def test_header_drift_cannot_run(self):
        self.fleet.write_text("deployment\trole\n", encoding="utf-8")
        with self.assertRaises(vg.CannotRun):
            vg.load_fleet(self.fleet)

    def test_recorded_content_hash_may_not_be_sentinel(self):
        self.write_fleet(self.fleet_row("prod", "server", "old", content="not-recorded"))
        with self.assertRaises(vg.CannotRun):
            vg.load_fleet(self.fleet)

    def test_duplicate_deployment_role_cannot_run(self):
        self.write_fleet(self.fleet_row("prod", "server", "a"),
                         self.fleet_row("prod", "server", "b"))
        with self.assertRaises(vg.CannotRun):
            vg.load_fleet(self.fleet)

    def test_same_build_id_cannot_carry_two_version_tuples(self):
        self.write_fleet(self.fleet_row("one", "server", "same"),
                         self.fleet_row("two", "client", "same", content=C2))
        with self.assertRaises(vg.CannotRun):
            vg.load_fleet(self.fleet)

    def test_example_table_validates_shape_without_a_verdict(self):
        self.write_fleet(self.fleet_row("example", "server", "shape",
                                        content="not-recorded", provenance="example"))
        result = subprocess.run(
            [sys.executable, str(Path(vg.__file__)), "--fleet", str(self.fleet), "--validate"],
            text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, check=False)
        self.assertEqual(result.returncode, 0, result.stdout)
        self.assertIn(vg.NO_VERDICT_MARKER, result.stdout)

    def test_example_table_refuses_candidate_verdict(self):
        self.write_fleet(self.fleet_row("example", "server", "shape",
                                        content="not-recorded", provenance="example"))
        self.write_candidate()
        with self.assertRaises(vg.CannotRun):
            vg.candidate_findings(vg.load_candidate(self.candidate),
                                  vg.load_fleet(self.fleet), self.root)

    def test_matching_candidate_passes(self):
        self.recorded_pair()
        self.write_candidate()
        findings = vg.candidate_findings(vg.load_candidate(self.candidate),
                                         vg.load_fleet(self.fleet), self.root)
        self.assertEqual(findings, [])

    def test_matching_candidate_json_is_one_valid_document(self):
        self.recorded_pair()
        self.write_candidate()
        result = subprocess.run(
            [sys.executable, str(Path(vg.__file__)), "--fleet", str(self.fleet),
             "--candidate", str(self.candidate), "--root", str(self.root),
             "--format", "json"],
            text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, check=False)
        self.assertEqual(result.returncode, 0, result.stdout)
        self.assertEqual(json.loads(result.stdout), [])

    def test_protocol_mismatch_fails(self):
        self.recorded_pair()
        self.write_candidate(protocol="2")
        findings = vg.candidate_findings(vg.load_candidate(self.candidate),
                                         vg.load_fleet(self.fleet), self.root)
        self.assertEqual({f.code for f in findings}, {"R3-001"})
        self.assertIn("protocol_version", findings[0].message)

    def test_content_mismatch_fails(self):
        self.recorded_pair()
        self.write_candidate(content=C2)
        findings = vg.candidate_findings(vg.load_candidate(self.candidate),
                                         vg.load_fleet(self.fleet), self.root)
        self.assertTrue(findings)
        self.assertIn("content_hash", findings[0].message)

    def test_missing_candidate_artifact_cannot_run(self):
        self.recorded_pair()
        self.write_candidate(artifact=str(self.root / "absent"))
        with self.assertRaises(vg.CannotRun):
            vg.candidate_findings(vg.load_candidate(self.candidate),
                                  vg.load_fleet(self.fleet), self.root)

    def test_matrix_declares_every_client_server_cell(self):
        self.write_fleet(
            self.fleet_row("s1", "server", "s1"),
            self.fleet_row("s2", "server", "s2", content=C2),
            self.fleet_row("c1", "client", "c1"),
            self.fleet_row("c2", "client", "c2", content=C2))
        cells = vg.compatibility_matrix(vg.load_fleet(self.fleet))
        self.assertEqual(len(cells), 4)
        self.assertEqual(sum(c["decision"] == "allow" for c in cells), 2)
        self.assertEqual(sum(c["decision"] == "reject" for c in cells), 2)

    def test_matrix_requires_both_roles(self):
        self.write_fleet(self.fleet_row("prod", "server", "old"))
        with self.assertRaises(vg.CannotRun):
            vg.compatibility_matrix(vg.load_fleet(self.fleet))

    def test_rollback_chain_passes_when_reachable_and_compatible(self):
        self.write_fleet(
            self.fleet_row("old", "server", "old", artifact=str(self.old)),
            self.fleet_row("new", "server", "new", artifact=str(self.new),
                           rollback="old", at="2026-01-02T00:00:00Z"))
        self.assertEqual(vg.rollback_findings(vg.load_fleet(self.fleet), self.root), [])

    def test_missing_rollback_target_fails(self):
        self.write_fleet(self.fleet_row("new", "server", "new",
                                        artifact=str(self.new), rollback="absent"))
        findings = vg.rollback_findings(vg.load_fleet(self.fleet), self.root)
        self.assertEqual({f.code for f in findings}, {"R3-005"})

    def test_rollback_may_not_cross_content_hash(self):
        self.write_fleet(
            self.fleet_row("old", "server", "old", content=C2),
            self.fleet_row("new", "server", "new", artifact=str(self.new),
                           rollback="old", at="2026-01-02T00:00:00Z"))
        findings = vg.rollback_findings(vg.load_fleet(self.fleet), self.root)
        self.assertEqual({f.code for f in findings}, {"R3-006"})

    def test_rollback_cycle_fails(self):
        self.write_fleet(
            self.fleet_row("a", "server", "a", rollback="b",
                           at="2026-01-02T00:00:00Z"),
            self.fleet_row("b", "server", "b", artifact=str(self.new), rollback="a",
                           at="2026-01-01T00:00:00Z"))
        findings = vg.rollback_findings(vg.load_fleet(self.fleet), self.root)
        self.assertIn("R3-004", {f.code for f in findings})

    def test_remote_artifact_is_not_locally_proven(self):
        self.write_fleet(self.fleet_row("prod", "server", "old",
                                        artifact="https://example.invalid/old"))
        with self.assertRaises(vg.CannotRun):
            vg.rollback_findings(vg.load_fleet(self.fleet), self.root)


if __name__ == "__main__":
    unittest.main()
