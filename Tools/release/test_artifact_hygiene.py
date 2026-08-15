from __future__ import annotations

import os
import tempfile
import unittest
from pathlib import Path

import artifact_hygiene as ah


class ArtifactHygieneTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)

    def test_secret_and_account_fields_are_named_without_echoing_value(self):
        path = self.root / "trace.json"
        planted = "ghp_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
        path.write_text('{"account_id":"player-1234","value":"' + planted + '"}')
        findings = ah.scan([path], self.root, set())
        self.assertTrue(any("github-token" in item for item in findings))
        self.assertTrue(any("account-field" in item for item in findings))
        self.assertFalse(any(planted in item for item in findings))

    def test_exact_allowlist_is_consumed(self):
        path = self.root / "fixture.py"
        path.write_text('value = "ghp_' + 'A' * 32 + '"')
        self.assertEqual(ah.scan([path], self.root, {("fixture.py", "github-token")}), [])

    def test_stale_allowlist_fails(self):
        path = self.root / "fixture.py"
        path.write_text("clean")
        findings = ah.scan([path], self.root, {("fixture.py", "github-token")})
        self.assertTrue(any("stale allowlist" in item for item in findings))

    def test_symlinked_artifact_refused(self):
        artifacts = self.root / "Artifacts"
        artifacts.mkdir()
        target = self.root / "target"
        target.write_text("clean")
        os.symlink(target, artifacts / "trace.log")
        with self.assertRaises(ah.CannotRun):
            ah.artifact_files(artifacts)

    def write_policy(self, cap: int = 1000) -> Path:
        policy = self.root / "policy.tsv"
        policy.write_text(
            "glob\tmax_age_days\tmin_keep\tmax_total_bytes\n"
            f"Artifacts/**\t1\t1\t{cap}\n", encoding="utf-8")
        return policy

    def test_retention_classifies_and_reports_expired_without_deleting(self):
        artifacts = self.root / "Artifacts"
        artifacts.mkdir()
        newest = artifacts / "new.log"
        old = artifacts / "old.log"
        newest.write_text("new")
        old.write_text("old")
        os.utime(newest, (200000, 200000))
        os.utime(old, (1, 1))
        findings, report = ah.retention_findings(artifacts, self.write_policy(), now=300000)
        self.assertEqual(findings, [])
        self.assertEqual(report["expired"], 1)
        self.assertTrue(old.exists())

    def test_retention_cap_fails(self):
        artifacts = self.root / "Artifacts"
        artifacts.mkdir()
        (artifacts / "big.log").write_bytes(b"x" * 20)
        findings, _ = ah.retention_findings(artifacts, self.write_policy(cap=10), now=0)
        self.assertTrue(any("exceeds retention cap" in item for item in findings))


if __name__ == "__main__":
    unittest.main()
