#!/usr/bin/env python3

from __future__ import annotations

import json
import os
import tarfile
import tempfile
import unittest
from pathlib import Path

import stage_release as sr
import version_gate as vg


class StageFixture(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.server = self.root / "server"
        self.server.mkdir()
        executable = self.server / "LetGravityWaitServer"
        executable.write_bytes(b"ELF fixture")
        executable.chmod(0o755)
        data = self.server / "LetGravityWaitServer_Data"
        data.mkdir()
        (data / "globalgamemanagers").write_bytes(b"data")
        self.dockerfile = self.root / "Dockerfile"
        self.dockerfile.write_text("FROM scratch\n", encoding="utf-8")
        self.candidate = self.root / "candidate.tsv"
        self.fleet = self.root / "fleet.tsv"
        self.output = self.root / "staged"
        self.unity_contract_report = self.root / "g1-g2.xml"
        self.write_unity_contract_report()
        h1, h2, content = "1" * 16, "2" * 16, "a" * 64
        candidate_row = "\t".join((
            "build-1", "10", h1, h2, content,
            str(executable), "recorded"))
        self.candidate.write_text(
            "\t".join(vg.CANDIDATE_HEADER) + "\n" + candidate_row + "\n",
            encoding="utf-8")
        fleet_rows = []
        for role in ("server", "client"):
            fleet_rows.append("\t".join((
                "prod", role, "build-1", "10", h1, h2, content,
                str(executable), "none", "2026-08-14T00:00:00Z", "recorded", "fixture")))
        self.fleet.write_text(
            "\t".join(vg.FLEET_HEADER) + "\n" + "\n".join(fleet_rows) + "\n",
            encoding="utf-8")

    def stage(self):
        return sr.stage(self.server, self.candidate, self.fleet,
                        self.dockerfile, self.unity_contract_report,
                        self.output, self.root)

    def write_unity_contract_report(self, identity_result="Passed"):
        self.unity_contract_report.write_text(
            "<test-run><test-suite>"
            "<test-case fullname=\"Tarsiege.Tests.Networking.DiscoveryProtocolTests.RoundTrip\" result=\"Passed\" />"
            "<test-case fullname=\"Tarsiege.Tests.Networking.IdentityApprovalTests.Slots\" result=\""
            + identity_result + "\" />"
            "</test-suite></test-run>\n",
            encoding="utf-8")

    def test_stages_validated_candidate_and_manifest(self):
        manifest = self.stage()
        self.assertFalse(manifest["external_deployment_performed"])
        self.assertEqual(manifest["build_id"], "build-1")
        self.assertTrue((self.output / "server.tar.gz").is_file())
        recorded = json.loads((self.output / "stage-manifest.json").read_text())
        self.assertEqual(recorded, manifest)
        with tarfile.open(self.output / "server.tar.gz", "r:gz") as archive:
            self.assertEqual(
                archive.getnames(),
                ["server/LetGravityWaitServer", "server/LetGravityWaitServer_Data/globalgamemanagers"])

    def test_archive_is_reproducible(self):
        first = self.stage()["server_archive_sha256"]
        second_output = self.root / "staged-two"
        second = sr.stage(self.server, self.candidate, self.fleet,
                          self.dockerfile, self.unity_contract_report,
                          second_output, self.root)
        self.assertEqual(first, second["server_archive_sha256"])

    def test_refuses_overwrite(self):
        self.output.mkdir()
        with self.assertRaisesRegex(sr.StageError, "overwrite"):
            self.stage()

    def test_refuses_non_executable_server(self):
        (self.server / "LetGravityWaitServer").chmod(0o644)
        with self.assertRaisesRegex(sr.StageError, "executable"):
            self.stage()

    def test_refuses_symlink_in_bundle(self):
        os.symlink(self.server / "LetGravityWaitServer", self.server / "alias")
        with self.assertRaisesRegex(sr.StageError, "symlink"):
            self.stage()

    def test_incompatible_candidate_creates_no_partial_output(self):
        text = self.candidate.read_text(encoding="utf-8").replace("\t10\t", "\t11\t")
        self.candidate.write_text(text, encoding="utf-8")
        with self.assertRaisesRegex(sr.StageError, "incompatible"):
            self.stage()
        self.assertFalse(self.output.exists())

    def test_refuses_missing_g1_g2_unity_report(self):
        self.unity_contract_report.unlink()
        with self.assertRaisesRegex(sr.StageError, "report is missing"):
            self.stage()
        self.assertFalse(self.output.exists())

    def test_refuses_red_identity_contract(self):
        self.write_unity_contract_report(identity_result="Failed")
        with self.assertRaisesRegex(sr.StageError, "not green"):
            self.stage()
        self.assertFalse(self.output.exists())


if __name__ == "__main__":
    unittest.main()
