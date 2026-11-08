#!/usr/bin/env python3

from __future__ import annotations

import argparse
import json
import tempfile
import unittest
from pathlib import Path
from unittest import mock

import stage_image as si
import version_gate as vg


class StageImageTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.server_root = self.root / "server"
        self.server_root.mkdir()
        self.server = self.server_root / "LetGravityWaitServer"
        self.server.write_bytes(b"ELF candidate")
        self.server.chmod(0o755)
        (self.server_root / "data").write_bytes(b"payload")
        self.build_guid = "build-guid-1"
        self.buildreport = self.root / "strip.buildreport.json"
        self.elf = self.root / "strip.elf.json"
        server_sha = si.digest(self.server)
        self.buildreport.write_text(json.dumps({
            "gate_id": "strip.buildreport", "outcome": "pass",
            "build_guid": self.build_guid,
            "managed_closure": {"forbidden_live_artifacts": 0},
            "inputs": {"server": {"sha256": server_sha}},
        }), encoding="utf-8")
        self.elf.write_text(json.dumps({
            "gate_id": "strip.elf", "outcome": "pass", "build_guid": self.build_guid,
            "execution": {"forbidden_library_findings": 0},
            "binary": {"sha256": server_sha},
        }), encoding="utf-8")
        self.candidate = self.root / "candidate.tsv"
        self.fleet = self.root / "fleet.tsv"
        h1, h2, content = "1" * 16, "2" * 16, "a" * 64
        self.candidate.write_text(
            "\t".join(vg.CANDIDATE_HEADER) + "\n" + "\t".join((
                self.build_guid, "12", h1, h2, content, str(self.server), "recorded")) + "\n",
            encoding="utf-8")
        fleet_rows = ["\t".join((
            "preflight", role, self.build_guid, "12", h1, h2, content,
            str(self.server), "none", "2026-08-14T00:00:00Z", "recorded", "fixture"))
            for role in ("server", "client")]
        self.fleet.write_text(
            "\t".join(vg.FLEET_HEADER) + "\n" + "\n".join(fleet_rows) + "\n",
            encoding="utf-8")
        self.contract = self.root / "contracts.xml"
        self.contract.write_text(
            '<test-run><test-case fullname="Tarsiege.Tests.Networking.DiscoveryProtocolTests.A" result="Passed" />'
            '<test-case fullname="Tarsiege.Tests.Networking.IdentityApprovalTests.B" result="Passed" /></test-run>',
            encoding="utf-8")
        self.dockerfile = self.root / "Dockerfile"
        self.dockerfile.write_text("FROM scratch\nCOPY server /server\n", encoding="utf-8")
        self.output = self.root / "stage"

    def args(self):
        return argparse.Namespace(
            server_root=self.server_root, candidate=self.candidate, fleet=self.fleet,
            unity_contract_report=self.contract, buildreport_receipt=self.buildreport,
            elf_receipt=self.elf, dockerfile=self.dockerfile, output=self.output,
            tag="tarsiege:test", docker="docker", evidence=None, project_root=self.root)

    def docker_result(self, command, cwd):
        if command[1] == "build":
            return mock.Mock(returncode=0, stdout="", stderr="")
        if command[-2:] == ["{{.Id}}", "tarsiege:test"]:
            return mock.Mock(returncode=0, stdout="sha256:image\n", stderr="")
        label = command[-2].split('"')[1]
        key = si.LABELS[label]
        manifest = json.loads((self.output / "stage-manifest.json").read_text())
        return mock.Mock(returncode=0, stdout=str(manifest[key]) + "\n", stderr="")

    def test_builds_and_verifies_digest_bound_image(self):
        with mock.patch.object(si, "run", side_effect=self.docker_result):
            receipt = si.execute(self.args())
        self.assertEqual("pass", receipt["outcome"])
        self.assertEqual(self.build_guid, receipt["build_guid"])
        self.assertEqual("sha256:image", receipt["image"]["id"])
        self.assertTrue((self.output / "server/LetGravityWaitServer").is_file())
        self.assertIn("no push or deployment", receipt["scope_note"])

    def test_refuses_candidate_not_bound_to_strip_receipts(self):
        self.candidate.write_text(
            self.candidate.read_text(encoding="utf-8").replace(self.build_guid, "other-build"),
            encoding="utf-8")
        with self.assertRaisesRegex(si.CannotRun, "does not match strip GUID"):
            si.validate_strip_receipts(
                self.buildreport, self.elf, self.server_root, self.candidate)

    def test_refuses_changed_server_bytes(self):
        self.server.write_bytes(b"changed")
        with self.assertRaisesRegex(si.CannotRun, "do not match both strip receipts"):
            si.validate_strip_receipts(
                self.buildreport, self.elf, self.server_root, self.candidate)

    def test_refuses_nonzero_managed_payload(self):
        payload = json.loads(self.buildreport.read_text())
        payload["managed_closure"]["forbidden_live_artifacts"] = 1
        self.buildreport.write_text(json.dumps(payload), encoding="utf-8")
        with self.assertRaisesRegex(si.CannotRun, "zero forbidden payload"):
            si.validate_strip_receipts(
                self.buildreport, self.elf, self.server_root, self.candidate)


if __name__ == "__main__":
    unittest.main()
