from __future__ import annotations

import unittest

import gate_ledger as gl
import phase_g_audit as audit
import ship_gap_report as report


def gate(gate_id: str, *, evidence_class=gl.LOCAL_PROVABLE, status=gl.READY,
         blocked=gl.NO_BLOCKER) -> gl.Gate:
    return gl.Gate(gate_id, "R9", "title", evidence_class, status, "python3",
                   "none" if status == gl.REPORTING or evidence_class == gl.EXTERNAL
                   else "exit-code",
                   blocked, "provider account" if evidence_class == gl.EXTERNAL else "-",
                   "R9", "note", 1)


def receipt(gate_id: str, outcome="pass") -> audit.Receipt:
    return audit.Receipt(gate_id, outcome, "proof", "0" * 64,
                         "2026-08-14T00:00:00Z", "local-run", "proof", 1)


class ShipGapReportTests(unittest.TestCase):
    def test_groups_every_non_pass_without_including_pass_or_not_evidence(self):
        ledger = gl.Ledger([
            gate("pass.gate"),
            gate("missing.gate"),
            gate("blocked.gate", blocked="no-server-build"),
            gate("report.gate", status=gl.REPORTING),
            gate("external.gate", evidence_class=gl.EXTERNAL,
                 status=gl.PROPOSED, blocked="provider:hosting"),
            gate("fixture.gate", evidence_class=gl.NOT_EVIDENCE,
                 status=gl.REPORTING),
        ])
        grouped = report.gaps(ledger, [receipt("pass.gate")])
        self.assertEqual(
            [item["gate_id"] for item in grouped["locally_actionable"]],
            ["missing.gate", "blocked.gate", "report.gate"])
        self.assertEqual(
            [item["gate_id"] for item in grouped["external"]],
            ["external.gate"])
        self.assertEqual(grouped["locally_actionable"][1]["reasons"],
                         ["blocked:no-server-build", "missing-receipt"])


if __name__ == "__main__":
    unittest.main()
