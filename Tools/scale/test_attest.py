from __future__ import annotations

import argparse
import os
import tempfile
import unittest
from pathlib import Path

import attest
from contract import validate_build_attestation


class BuildAttestationTests(unittest.TestCase):
    def test_fixture_attestation_round_trips_the_scale_contract(self):
        with tempfile.TemporaryDirectory() as raw:
            root = Path(raw)
            server = self.executable(root / "server")
            client = self.executable(root / "client")
            driver = self.executable(root / "driver")
            build = self.file(root / "build.log", "build\n")
            tests = self.file(root / "tests.json", "{}\n")
            console = self.file(root / "console.json", "{}\n")
            manifest = self.file(root / "content.tsv", "id\tvalue\n")
            wire = root / "wire"
            wire.mkdir()
            self.file(wire / "types.tsv", "type\tcodec\n")
            out = root / "attestation.json"
            args = argparse.Namespace(
                server=server, client=client, load_driver=driver,
                build_log=build, test_report=tests, console_report=console,
                content_manifest=manifest, wire_registry=wire, out=out,
                server_target="fixture", client_target="fixture",
                driver_target="fixture", build_exit_code=0, tests_exit_code=0,
                console_clean=True, compressed_counters=False,
                fixture_test_only=True)
            document = attest.create(args)
            out.write_text(__import__("json").dumps(document) + "\n", encoding="utf-8")
            validated = validate_build_attestation(
                out, server, client, driver, fixture_mode=True)
            self.assertTrue(validated.fixture)
            self.assertFalse(validated.native)

    def test_registry_digest_binds_names_and_bytes(self):
        with tempfile.TemporaryDirectory() as raw:
            root = Path(raw)
            self.file(root / "a.tsv", "one\n")
            before = attest.wire_registry_sha256(root)
            self.file(root / "a.tsv", "two\n")
            self.assertNotEqual(attest.wire_registry_sha256(root), before)

    @staticmethod
    def file(path: Path, text: str) -> Path:
        path.write_text(text, encoding="utf-8")
        return path

    @staticmethod
    def executable(path: Path) -> Path:
        path.write_text("#!/bin/sh\nexit 0\n", encoding="utf-8")
        path.chmod(path.stat().st_mode | 0o111)
        return path


if __name__ == "__main__":
    unittest.main()
