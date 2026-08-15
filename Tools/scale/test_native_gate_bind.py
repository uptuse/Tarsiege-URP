from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path

import candidate_bind as binding
import run_native_gate as native_gate
from contract import ContractError, sha256_file


class NativeGateBindingTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.server = self.executable("server")
        self.client = self.executable("client")
        self.driver = self.executable("driver")
        self.build_id = "v12-build"
        self.content = "a" * 64
        self.candidate = self.root / "candidate.tsv"
        self.fleet = self.root / "fleet.tsv"
        self.attestation = self.root / "attestation.json"
        self.buildreport = self.root / "strip.buildreport.json"
        self.elf = self.root / "strip.elf.json"
        self.write_bundle()

    def executable(self, name: str) -> Path:
        path = self.root / name
        path.write_text("#!/bin/sh\nexit 0\n", encoding="utf-8")
        path.chmod(0o755)
        return path

    def write_bundle(self, protocol: int = 12) -> None:
        h1, h2 = "1" * 16, "2" * 16
        self.candidate.write_text(
            "build_id\tprotocol_version\tsurface_fingerprint\tregistry_fingerprint\tcontent_hash\tartifact\tprovenance\n"
            f"{self.build_id}\t{protocol}\t{h1}\t{h2}\t{self.content}\t{self.server}\trecorded\n",
            encoding="utf-8")
        header = ("deployment\trole\tbuild_id\tprotocol_version\tsurface_fingerprint\t"
                  "registry_fingerprint\tcontent_hash\tartifact\trollback_target\t"
                  "recorded_at\tprovenance\tnote\n")
        rows = [
            f"local\tserver\t{self.build_id}\t{protocol}\t{h1}\t{h2}\t{self.content}\t{self.server}\tnone\t2026-08-14T00:00:00Z\trecorded\ttest",
            f"local\tclient\t{self.build_id}\t{protocol}\t{h1}\t{h2}\t{self.content}\t{self.client}\tnone\t2026-08-14T00:00:00Z\trecorded\ttest",
        ]
        self.fleet.write_text(header + "\n".join(rows) + "\n", encoding="utf-8")
        artifacts = {}
        for name in ("build.log", "tests.xml", "console.json"):
            path = self.root / name
            path.write_text(name + "\n", encoding="utf-8")
            artifacts[name] = path
        self.attestation.write_text(json.dumps({
            "schema": 1, "fixture": False, "native": True, "commit": "abc123",
            "dirty": False, "unity": "6000.1", "os": "linux", "compressed_counters": False,
            "server": {"path": str(self.server), "sha256": sha256_file(self.server),
                       "kind": "dedicated-server", "target": "Linux64Server"},
            "client": {"path": str(self.client), "sha256": sha256_file(self.client),
                       "kind": "standalone-client", "target": "Linux64Client"},
            "load_driver": {"path": str(self.driver), "sha256": sha256_file(self.driver),
                            "kind": "load-driver", "target": "native"},
            "build_log": {"path": str(artifacts["build.log"]),
                          "sha256": sha256_file(artifacts["build.log"])},
            "test_report": {"path": str(artifacts["tests.xml"]),
                            "sha256": sha256_file(artifacts["tests.xml"])},
            "console_report": {"path": str(artifacts["console.json"]),
                               "sha256": sha256_file(artifacts["console.json"])},
            "build_exit_code": 0, "tests_exit_code": 0, "console_clean": True,
            "content_manifest_sha256": "3" * 64, "wire_registry_sha256": "4" * 64,
        }), encoding="utf-8")
        server_sha = sha256_file(self.server)
        self.buildreport.write_text(json.dumps({
            "gate_id": "strip.buildreport", "outcome": "pass",
            "build_guid": self.build_id,
            "managed_closure": {"forbidden_live_artifacts": 0},
            "inputs": {"server": {"sha256": server_sha}},
        }), encoding="utf-8")
        self.elf.write_text(json.dumps({
            "gate_id": "strip.elf", "outcome": "pass", "build_guid": self.build_id,
            "execution": {"forbidden_library_findings": 0},
            "binary": {"sha256": server_sha},
        }), encoding="utf-8")

    def bind(self):
        return binding.bind(
            candidate_path=self.candidate, fleet_path=self.fleet,
            attestation_path=self.attestation, server=self.server, client=self.client,
            load_driver=self.driver, buildreport_receipt=self.buildreport,
            elf_receipt=self.elf, project_root=self.root)

    def test_binds_one_recorded_v12_client_server_bundle(self):
        result = self.bind()
        self.assertEqual(self.build_id, result.build_id)
        self.assertEqual(12, result.protocol_version)

    def test_refuses_v11_preflight_as_release_evidence(self):
        self.write_bundle(protocol=11)
        with self.assertRaisesRegex(ContractError, "post-v12"):
            self.bind()

    def test_refuses_client_not_recorded_in_compatible_fleet(self):
        other = self.executable("other-client")
        with self.assertRaisesRegex(ContractError, "no compatible client"):
            binding.bind(
                candidate_path=self.candidate, fleet_path=self.fleet,
                attestation_path=self.attestation, server=self.server, client=other,
                load_driver=self.driver, buildreport_receipt=self.buildreport,
                elf_receipt=self.elf, project_root=self.root)

    def test_connect_matrix_requires_every_native_cell_and_repetition(self):
        path = self.root / "matrix.json"
        path.write_text(json.dumps({
            "fixture": False, "collection_grade": "native-validated",
            "status": "collected", "runs": [
                {"collection_grade": "native-validated"} for _ in range(24)]}),
            encoding="utf-8")
        self.assertEqual("collected", native_gate.validate_connect_matrix(path)["status"])
        payload = json.loads(path.read_text())
        payload["runs"].pop()
        path.write_text(json.dumps(payload), encoding="utf-8")
        with self.assertRaisesRegex(ContractError, "8 topology cells"):
            native_gate.validate_connect_matrix(path)

    def test_capture_matrix_requires_exact_topology_and_all_repetitions(self):
        matrix = {
            "fixture": False, "collection_grade": "native-validated",
            "status": "collected", "runs": [
                {"condition": "traversal-c64", "client_count": 64,
                 "repetition": repetition, "collection_grade": "native-validated"}
                for repetition in range(1, 4)
            ],
        }
        native_gate.validate_capture_matrix(
            matrix, condition="traversal-c64", client_count=64)
        matrix["runs"][2]["client_count"] = 63
        with self.assertRaisesRegex(ContractError, "every exact"):
            native_gate.validate_capture_matrix(
                matrix, condition="traversal-c64", client_count=64)


if __name__ == "__main__":
    unittest.main()
