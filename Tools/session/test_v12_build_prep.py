#!/usr/bin/env python3
"""Tests for the protocol-v12 native build-preparation helper."""

from __future__ import annotations

import importlib.util
import json
import os
from pathlib import Path
import tarfile
import tempfile
import unittest


HERE = Path(__file__).resolve().parent
SPEC = importlib.util.spec_from_file_location(
    "v12_build_prep", HERE / "v12-build-prep.py"
)
assert SPEC and SPEC.loader
prep = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(prep)


class V12BuildPrepTests(unittest.TestCase):
    ADVERSARIAL_HASH = (
        "5f1722914d7dabd265a5c18b18bf72ba"
        "b1338674dfdc4b9bc6b864ecd8a109f0"
    )
    ADVERSARIAL_PAYLOAD = (
        "0c00d2ab7d4d9122175fba72bf188bc1a565"
        "9b4bdcdf748633b1f009a1d8ec64b8c6"
    )

    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory()
        # macOS exposes /var as a symlink to /private/var. Resolve the test root so
        # the production ancestor-link refusal tests the fixture, not that OS alias.
        self.root = Path(self.temporary.name).resolve()
        self.repo = self.root / "repo"
        heavy = self.repo / prep.HEAVY_RELATIVE
        heavy.parent.mkdir(parents=True)
        heavy.write_text("Armor:\n  mass: 130\n", encoding="utf-8")
        parser = self.repo / "Tools/release/parse-build-report.py"
        parser.parent.mkdir(parents=True)
        parser.write_text("#!/usr/bin/env python3\nprint('PASS')\n", encoding="utf-8")
        parser.chmod(0o755)
        self.input_parent = self.root / "inputs"
        self.result_parent = self.root / "results"
        self.input_parent.mkdir()
        self.result_parent.mkdir()

    def tearDown(self) -> None:
        self.temporary.cleanup()

    def _build(self, target: str) -> tuple[Path, Path, Path]:
        root = self.root / target
        root.mkdir()
        executable = root / ("TarsiegeServer" if target == "server" else "TarsiegeClient")
        header = bytearray(64)
        header[:6] = b"\x7fELF\x02\x01"
        header[18:20] = (62).to_bytes(2, "little")
        executable.write_bytes(bytes(header) + target.encode())
        executable.chmod(0o755)
        data = root / (executable.name + "_Data")
        data.mkdir()
        (data / "payload").write_text("payload\n", encoding="utf-8")
        report = self.root / f"{target}.tsv"
        subtarget = "Server" if target == "server" else "Player"
        schema = (
            "tarsiege.server-build-report.v1"
            if target == "server"
            else "tarsiege.client-build-report.v1"
        )
        report.write_text(
            f"schema\t{schema}\n"
            "summary\tresult\tSucceeded\n"
            "summary\tplatform\tStandaloneLinux64\n"
            f"summary\tsubtarget\t{subtarget}\n"
            f"summary\toutput_path\t{executable.resolve()}\n"
            f"summary\tbuild_guid\t"
            f"{'a' * 32 if target == 'server' else 'b' * 32}\n"
            "summary\tstarted_utc\t2026-08-15T00:00:00Z\n"
            "summary\tended_utc\t2026-08-15T00:01:00Z\n"
            "summary\ttotal_errors\t0\n"
            "summary\ttotal_warnings\t0\n"
            "summary\ttotal_size_bytes\t100\n"
            f"artifact\t{executable.stat().st_size}\t{executable.name}\n"
            f"artifact\t{(data / 'payload').stat().st_size}\t"
            f"{data.name}/payload\n",
            encoding="utf-8",
        )
        # Reports must close after the artifact mtimes.
        os.utime(report, None)
        return root, executable, report

    def test_plan_is_absolute_disjoint_and_refuses_existing_run(self) -> None:
        value = prep.layout(
            self.repo, self.input_parent, self.result_parent, "v12-fixture-run"
        )
        self.assertEqual(value["families"]["A"]["server"]["executable"],
                         str(self.input_parent / "v12-fixture-run/families/A/server/TarsiegeServer"))
        (self.input_parent / "v12-fixture-run").mkdir()
        with self.assertRaisesRegex(prep.Refusal, "already exists"):
            prep.layout(
                self.repo, self.input_parent, self.result_parent, "v12-fixture-run"
            )

    def test_init_atomically_materializes_only_metadata_parents(self) -> None:
        value = prep.initialize_layout(
            self.repo, self.input_parent, self.result_parent, "v12-initialized-run"
        )
        run = Path(value["input_root"])
        self.assertTrue((run / "plan.json").is_file())
        self.assertTrue((run / "families/A/reports").is_dir())
        self.assertFalse((run / "families/A/server").exists())
        self.assertFalse(Path(value["result_root"]).exists())

    def test_identity_cycle_is_exact_and_fail_closed(self) -> None:
        run = self.input_parent / "v12-fixture-run"
        run.mkdir()
        heavy = self.repo / prep.HEAVY_RELATIVE
        a = run / "a.json"
        prep.capture_identity(
            self.repo, "A", heavy, 130, 1, 47,
            "11" * 32, "0c00" + "11" * 32, a
        )
        heavy.write_text("Armor:\n  mass: 131\n", encoding="utf-8")
        b = run / "b.json"
        prep.capture_identity(
            self.repo, "B", heavy, 131, 1, 47,
            "22" * 32, "0c00" + "22" * 32, b
        )
        heavy.write_text("Armor:\n  mass: 130\n", encoding="utf-8")
        restored = run / "restored.json"
        prep.capture_identity(
            self.repo, "restored", heavy, 130, 1, 47,
            "11" * 32, "0c00" + "11" * 32, restored,
        )
        verdict = prep.verify_cycle(a, b, restored)
        self.assertEqual(verdict["cycle"], "130 -> 131 -> 130")
        value = json.loads(restored.read_text(encoding="utf-8"))
        value["content_hash"] = "33" * 32
        value["payload_hex"] = "0c00" + "33" * 32
        restored.write_text(json.dumps(value), encoding="utf-8")
        with self.assertRaisesRegex(prep.Refusal, "restored content hash"):
            prep.verify_cycle(a, b, restored)

    def test_payload_encodes_each_display_hash_word_little_endian(self) -> None:
        self.assertEqual(
            prep.approval_payload_hex(self.ADVERSARIAL_HASH),
            self.ADVERSARIAL_PAYLOAD,
        )
        self.assertNotEqual(
            prep.approval_payload_hex(self.ADVERSARIAL_HASH),
            "0c00" + self.ADVERSARIAL_HASH,
        )
        heavy = self.repo / prep.HEAVY_RELATIVE
        with self.assertRaisesRegex(prep.Refusal, "four little-endian"):
            prep.capture_identity(
                self.repo, "A", heavy, 130, 1, 47,
                self.ADVERSARIAL_HASH, "0c00" + self.ADVERSARIAL_HASH,
                self.input_parent / "wrong-endian.json",
            )

    def test_capture_target_writes_plain_safe_tar_and_exact_report_copy(self) -> None:
        build, executable, report = self._build("client")
        out = self.input_parent / "capture"
        out.mkdir()
        copied = out / "client.tsv"
        archive = out / "client.tar"
        record = out / "client-target.json"
        value = prep.capture_target(
            self.repo, "client", build, executable, report, copied, archive, record
        )
        self.assertEqual(value["artifact_executable_member"], executable.name)
        self.assertEqual(copied.read_bytes(), report.read_bytes())
        with tarfile.open(archive, "r:") as bundle:
            members = bundle.getmembers()
            self.assertIn(executable.name, [member.name for member in members])
            self.assertTrue(all(member.isfile() or member.isdir() for member in members))
        with self.assertRaisesRegex(prep.Refusal, "already exists"):
            prep.capture_target(
                self.repo, "client", build, executable, report, copied, archive, record
            )

    def test_capture_refuses_symlinked_build_member(self) -> None:
        build, executable, report = self._build("client")
        os.symlink(executable, build / "linked")
        out = self.input_parent / "capture"
        out.mkdir()
        with self.assertRaisesRegex(prep.Refusal, "symlink"):
            prep.capture_target(
                self.repo, "client", build, executable, report,
                out / "client.tsv", out / "client.tar", out / "client-target.json",
            )

    def test_docker_command_preserves_absolute_paths_and_read_only_inputs(self) -> None:
        run = self.input_parent / "v12-fixture-run"
        run.mkdir()
        manifest = run / "matrix.json"
        manifest.write_text("{}\n", encoding="utf-8")
        result = self.result_parent / "v12-fixture-run"
        command = prep.docker_command(self.repo, run, result, manifest, "execute")
        rendered = " ".join(command)
        self.assertIn(f"{self.repo}:{self.repo}:ro", rendered)
        self.assertIn(f"{run}:{run}:ro", rendered)
        self.assertIn(str(result), command)
        self.assertEqual(command[-1], "--execute")


if __name__ == "__main__":
    unittest.main()
