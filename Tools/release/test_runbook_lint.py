from __future__ import annotations

import tempfile
import unittest
from pathlib import Path

import gate_ledger as gl
import runbook_lint as rl


class RunbookLintTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        (self.root / "Tools/release").mkdir(parents=True)
        self.ledger = self.root / "ledger.tsv"
        self.ledger.write_text(
            "\t".join(gl.HEADER) + "\n" +
            "one.gate\tR8\tGate\tlocal-provable\tready\tpython3\t"
            "exit-code\tnone\t-\tR8\tnote\n", encoding="utf-8")

    def write(self, gate="one.gate", command="python3",
              response="Stop on any non-zero exit.") -> Path:
        path = self.root / "runbook.md"
        path.write_text(
            "| Gate | Command | Response |\n|---|---|---|\n"
            f"| `{gate}` | `{command}` | {response} |\n", encoding="utf-8")
        return path

    def test_valid_step_and_coverage(self):
        self.assertEqual(rl.lint(self.write(), self.ledger, self.root, True), [])

    def test_unknown_gate_and_missing_command_fail(self):
        findings = rl.lint(self.write("bad.gate", "Tools/missing.sh"),
                           self.ledger, self.root, False)
        self.assertTrue(any("unknown gate" in item for item in findings))
        self.assertTrue(any("does not exist" in item for item in findings))

    def test_runner_drift_fails(self):
        findings = rl.lint(self.write(command="python3 --version"),
                           self.ledger, self.root, False)
        self.assertTrue(any("command drift" in item for item in findings))

    def test_missing_adopted_gate_fails_coverage(self):
        path = self.root / "runbook.md"
        path.write_text("| Gate | Command | Response |\n", encoding="utf-8")
        with self.assertRaises(rl.CannotRun):
            rl.lint(path, self.ledger, self.root, True)


if __name__ == "__main__":
    unittest.main()
