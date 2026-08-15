from __future__ import annotations

import tempfile
import unittest
from pathlib import Path

import boundary_rule as br


class BoundaryRuleTests(unittest.TestCase):
    def script(self, body: str) -> tuple[Path, Path]:
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        root = Path(temporary.name)
        path = root / "boundary.sh"
        path.write_text("#!/usr/bin/env bash\n" + body, encoding="utf-8")
        return path, root

    def test_target_passes_while_another_rule_has_findings(self):
        path, root = self.script(
            "if [[ \"$1\" == --list-rules ]]; then printf 'A2-001\\tone\\nA2-009\\tnine\\n'; exit 0; fi\n"
            "printf 'A2-001\\tfile\\t1\\tfinding\\n'; exit 1\n")
        status, _ = br.run("A2-009", path, root)
        self.assertEqual(status, 0)

    def test_target_finding_fails(self):
        path, root = self.script(
            "if [[ \"$1\" == --list-rules ]]; then printf 'A2-009\\tnine\\n'; exit 0; fi\n"
            "printf 'A2-009\\tfile\\t1\\tfinding\\n'; exit 1\n")
        status, output = br.run("A2-009", path, root)
        self.assertEqual(status, 1)
        self.assertIn("finding", output)

    def test_aggregate_unable_is_never_promoted(self):
        path, root = self.script(
            "if [[ \"$1\" == --list-rules ]]; then printf 'A2-009\\tnine\\n'; exit 0; fi\n"
            "echo broken >&2; exit 2\n")
        status, output = br.run("A2-009", path, root)
        self.assertEqual(status, 2)
        self.assertIn("COULD NOT RUN", output)

    def test_unknown_rule_is_unable(self):
        path, root = self.script("printf 'A2-009\\tnine\\n'; exit 0\n")
        status, _ = br.run("A2-999", path, root)
        self.assertEqual(status, 2)


if __name__ == "__main__":
    unittest.main()
