from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path

import security_scope as ss


class SecurityScopeTests(unittest.TestCase):
    def temp_file(self, text: str) -> Path:
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        path = Path(directory.name) / "input.tsv"
        path.write_text(text, encoding="utf-8")
        return path

    def test_real_scope_is_closed(self):
        self.assertEqual(ss.scope_findings(), [])

    def test_commercial_client_anticheat_is_not_in_the_adr0009_launch_scope(self):
        rows = ss.rows(
            ss.SCOPE,
            ("surface", "classification", "threat", "control", "verification"),
        )
        anticheat = [row for row, _ in rows if row["surface"] == "client-anticheat"]
        self.assertEqual(len(anticheat), 1)
        self.assertEqual(anticheat[0]["classification"], "out-of-scope")
        self.assertEqual(anticheat[0]["verification"], "adr0009")

    def test_placeholder_and_missing_class_fail(self):
        path = self.temp_file(
            "surface\tclassification\tthreat\tcontrol\tverification\n"
            "one\tcovered\ttodo\tcontrol\tcheck\n")
        findings = ss.scope_findings(path)
        self.assertTrue(any("placeholder" in item for item in findings))
        self.assertTrue(any("external" in item for item in findings))

    def test_real_direct_dependencies_are_closed(self):
        self.assertEqual(ss.dependency_findings(), [])

    def test_unrecorded_dependency_fails(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        root = Path(directory.name)
        manifest = root / "manifest.json"
        manifest.write_text(json.dumps({"dependencies": {"org.example.unknown": "1.0.0"}}))
        third = root / "THIRD_PARTY.md"
        third.write_text("Unity Technologies", encoding="utf-8")
        findings = ss.dependency_findings(ss.DEPENDENCIES, manifest, third)
        self.assertTrue(any("matched 0" in item for item in findings))

    def test_unpinned_git_dependency_fails(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        root = Path(directory.name)
        manifest = root / "manifest.json"
        manifest.write_text(json.dumps({"dependencies": {
            "com.coplaydev.unity-mcp": "https://github.com/CoplayDev/unity-mcp.git"
        }}))
        third = root / "THIRD_PARTY.md"
        third.write_text("x", encoding="utf-8")
        findings = ss.dependency_findings(ss.DEPENDENCIES, manifest, third)
        self.assertTrue(any("revision-pinned" in item for item in findings))


if __name__ == "__main__":
    unittest.main()
