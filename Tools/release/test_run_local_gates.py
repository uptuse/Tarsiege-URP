from __future__ import annotations

import tempfile
import unittest
import json
from pathlib import Path

import gate_ledger as gl
import run_local_gates as runner


def gate(gate_id: str, *, status="ready", evidence_class="local-provable",
         blocked="none", command="python3 check.py") -> gl.Gate:
    return gl.Gate(gate_id, "R9", "title", evidence_class, status, command,
                   "exit-code", blocked, "-", "R9", "note", 1)


class LocalGateRunnerTests(unittest.TestCase):
    def test_selects_only_adopted_unblocked_local_claims_and_deduplicates(self):
        ledger = gl.Ledger([
            gate("one.gate"), gate("two.gate"),
            gate("three.gate", status="proposed"),
            gate("four.gate", blocked="no-server-build"),
            gate("five.gate", evidence_class="not-evidence"),
        ])
        self.assertEqual(runner.selected(ledger), {
            "python3 check.py": ["one.gate", "two.gate"]})

    def test_current_workflow_has_unfiltered_enforcement(self):
        self.assertEqual(runner.workflow_findings(), [])

    def test_current_staging_workflow_is_local_only_and_complete(self):
        self.assertEqual(runner.stage_workflow_findings(), [])

    def test_path_filter_and_continue_on_error_fail(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        path = Path(temporary.name) / "workflow.yml"
        path.write_text(
            "on:\n  push:\n    paths: [Tools/**]\n  pull_request:\n"
            "jobs:\n  gate:\n    permissions:\n      contents: read\n"
            "    continue-on-error: true\n    run: " + runner.CI_INVOCATION + "\n")
        findings = runner.workflow_findings(path)
        self.assertTrue(any("path filter" in item for item in findings))
        self.assertTrue(any("continue-on-error" in item for item in findings))

    def test_execution_report_binds_each_gate_to_command_and_output_digest(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        root = Path(temporary.name)
        report = root / "report.json"
        result = runner.run_commands(
            {"python3 -c 'print(42)'": ["one.gate", "two.gate"]},
            root,
            report,
        )
        self.assertEqual(result, 0)
        payload = json.loads(report.read_text(encoding="utf-8"))
        self.assertEqual(payload["summary"], {
            "commands": 1, "findings": 0, "unable": 0, "verdict": "pass"})
        self.assertEqual(payload["results"][0]["gates"], ["one.gate", "two.gate"])
        self.assertEqual(payload["results"][0]["exit_code"], 0)
        self.assertEqual(payload["results"][0]["stdout_bytes"], 3)


if __name__ == "__main__":
    unittest.main()
