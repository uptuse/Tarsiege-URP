#!/usr/bin/env python3
"""Fail-closed tests for the protocol-v12 native compatibility matrix runner."""

from __future__ import annotations

import copy
import importlib.util
import json
import os
import shutil
import subprocess
import sys
import tarfile
import tempfile
import time
import unittest
from pathlib import Path
from typing import Any


TOOLS = Path(__file__).resolve().parent
SCRIPT = TOOLS / "v12-native-matrix.py"
FIXTURES = TOOLS / "v12/fixtures/native-matrix"
SPEC = importlib.util.spec_from_file_location("v12_native_matrix", SCRIPT)
assert SPEC and SPEC.loader
matrix = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(matrix)


class NativeMatrixTests(unittest.TestCase):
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
        self.root = Path(self.temporary.name).resolve()
        self.repo = self.root / "repo"
        self.repo.mkdir()
        heavy = self.repo / matrix.HEAVY_PATH
        heavy.parent.mkdir(parents=True)
        heavy.write_text("%YAML 1.1\nArmor:\n  mass: 130\n", encoding="utf-8")
        self.heavy_sha = matrix.sha256_file(heavy)
        self.artifacts = self.root / "artifacts"
        self.artifacts.mkdir()
        self.manifest = self._manifest()
        self.manifest_path = self.root / "builds.json"
        self._write_manifest()

    def tearDown(self) -> None:
        self.temporary.cleanup()

    def _artifact(self, family: str, target: str) -> dict[str, str]:
        guid_digit = {
            ("A", "server"): "1", ("A", "client"): "2",
            ("B", "server"): "3", ("B", "client"): "4",
        }[(family, target)]
        build_guid = guid_digit * 32
        executable = self.artifacts / f"{family}-{target}"
        header = bytearray(64)
        header[:6] = b"\x7fELF\x02\x01"
        header[16:18] = (2).to_bytes(2, "little")
        header[18:20] = (62).to_bytes(2, "little")
        executable.write_bytes(bytes(header) + f"{family}-{target}\n".encode())
        executable.chmod(0o755)
        data = self.artifacts / f"{family}-{target}.data"
        data.write_bytes(f"{family}-{target}-content\n".encode())
        archive = self.artifacts / f"{family}-{target}.tar"
        with tarfile.open(archive, "w") as bundle:
            bundle.add(executable, arcname=executable.name)
            bundle.add(data, arcname=data.name)
        report = self.artifacts / f"{family}-{target}-report.tsv"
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
            f"summary\toutput_path\t{executable}\n"
            f"summary\tbuild_guid\t{build_guid}\n"
            "summary\tstarted_utc\t2026-08-14T00:00:00Z\n"
            "summary\tended_utc\t2026-08-14T00:01:00Z\n"
            "summary\ttotal_errors\t0\n"
            "summary\ttotal_warnings\t0\n"
            f"summary\ttotal_size_bytes\t{executable.stat().st_size + data.stat().st_size}\n"
            f"build_file\tExecutable\t{executable.stat().st_size}\t{executable}\n"
            f"artifact\t{executable.stat().st_size}\t{executable.name}\n"
            f"artifact\t{data.stat().st_size}\t{data.name}\n",
            encoding="utf-8",
        )
        return {
            "path": str(executable),
            "sha256": matrix.sha256_file(executable),
            "build_guid": build_guid,
            "artifact_path": str(archive),
            "artifact_sha256": matrix.sha256_file(archive),
            "artifact_executable_member": executable.name,
            "build_report_path": str(report),
            "build_report_sha256": matrix.sha256_file(report),
        }

    def _manifest(self) -> dict[str, object]:
        a_hash = "11" * 32
        b_hash = "22" * 32
        return {
            "schema": matrix.SCHEMA,
            "candidate": dict(matrix.CANDIDATE),
            "negative_control": {
                "asset_path": matrix.HEAVY_PATH,
                "baseline_mass": 130,
                "mutant_mass": 131,
                "restored_mass": 130,
                "baseline_asset_sha256": self.heavy_sha,
                "mutant_asset_sha256": "33" * 32,
                "restored_asset_sha256": self.heavy_sha,
                "restored_content_hash": a_hash,
                "restored_payload_hex": "0c00" + a_hash,
            },
            "builds": {
                "A": {
                    "manifest_format_version": 1,
                    "manifest_entry_count": 7,
                    "content_hash": a_hash,
                    "payload_hex": "0c00" + a_hash,
                    "mutation": "none",
                    "provenance": "fixture A",
                    "server": self._artifact("A", "server"),
                    "client": self._artifact("A", "client"),
                },
                "B": {
                    "manifest_format_version": 1,
                    "manifest_entry_count": 7,
                    "content_hash": b_hash,
                    "payload_hex": "0c00" + b_hash,
                    "mutation": matrix.HEAVY_MUTATION,
                    "provenance": "fixture B",
                    "server": self._artifact("B", "server"),
                    "client": self._artifact("B", "client"),
                },
            },
        }

    def _write_manifest(self) -> None:
        self.manifest_path.write_text(
            json.dumps(self.manifest, indent=2) + "\n", encoding="utf-8"
        )

    def _load(self) -> dict[str, object]:
        return matrix.load_manifest(
            self.manifest_path, self.repo, verify_files=True, require_live=False
        )

    def _plan(self, case_id: str) -> dict[str, object]:
        manifest = self._load()
        case = next(case for case in matrix.load_cases() if case["case_id"] == case_id)
        return matrix.commands(manifest, case, self.root / "run", 18420, 12)

    def _copy(self, fixture: str, destination: Path) -> None:
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(FIXTURES / fixture, destination)

    def _bind_trace(
        self, path: Path, binding: dict[str, str], role: str
    ) -> None:
        tail = path.read_text(encoding="utf-8") if path.exists() else ""
        prefix = (
            json.dumps({"ev": "session_start", "t": 0.0, "protocol_version": 12})
            + "\n"
            + json.dumps({
                "ev": "candidate_bind", "t": 0.01, "role": role,
                "family_id": binding["family_id"],
                "build_guid": binding[role + "_build_guid"],
                "executable_sha256": binding[role + "_executable_sha256"],
                "protocol_version": 12,
                "manifest_format_version": binding["manifest_format_version"],
                "manifest_entry_count": binding["manifest_entry_count"],
                "content_hash": binding["content_hash"],
                "payload_hex": binding["payload_hex"],
            })
            + "\n"
        )
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(prefix + tail, encoding="utf-8")

    def _bind_required_traces(self, plan: dict[str, object]) -> None:
        case = plan["case"]
        bindings = plan["bindings"]
        out = Path(plan["out"])
        self._bind_trace(out / "server.ndjson", bindings[case["server_build"]], "server")
        self._bind_trace(
            out / "incumbent-client.ndjson",
            bindings[case["incumbent_build"]], "client",
        )
        self._bind_trace(
            out / "first-client.ndjson", bindings[case["first_client_build"]], "client"
        )
        if case["recovery_client_build"] != "-":
            self._bind_trace(
                out / "recovery-client.ndjson",
                bindings[case["recovery_client_build"]], "client",
            )

    def test_exact_candidate_payload_artifacts_and_four_plans_are_bound(self) -> None:
        loaded = self._load()
        tuples = matrix.candidate_tuples(loaded)
        self.assertEqual(set(tuples), {"A", "B"})
        self.assertEqual(tuples["A"]["protocol_version"], 12)
        self.assertEqual(tuples["A"]["a2_fingerprint"], "1520346cb6c3708c")
        self.assertEqual(tuples["A"]["e1_fingerprint"], "18c56576ac53447d")
        self.assertEqual(tuples["A"]["payload_hex"], "0c00" + "11" * 32)
        cases = matrix.load_cases()
        self.assertEqual([case["case_id"] for case in cases], ["AA", "AB", "BA", "BB"])
        plans = [
            matrix.commands(loaded, case, self.root / "run", 18420 + index, 12)
            for index, case in enumerate(cases)
        ]
        self.assertEqual([plan["case"]["server_build"] for plan in plans], ["A", "A", "B", "B"])
        self.assertIsNone(plans[0]["recovery"])
        self.assertIsNotNone(plans[1]["recovery"])

    def test_live_gate_requires_v12_34_bytes_and_single_emitted_reason(self) -> None:
        primitives = self.repo / "Assets/Scripts/Simulation/SimulationPrimitives.cs"
        gate = self.repo / "Assets/Scripts/Networking/Bootstrap/ConnectionApprovalGate.cs"
        reasons = self.repo / "Tools/boundary/a2/reason-codes.tsv"
        a2_history = self.repo / "Tools/boundary/a2/protocol-history.tsv"
        e1_history = self.repo / "Tools/wire/schema/registry-history.tsv"
        a2_tool = self.repo / "Tools/check-simulation-boundary.sh"
        e1_tool = self.repo / "Tools/wire/schema.py"
        primitives.parent.mkdir(parents=True, exist_ok=True)
        gate.parent.mkdir(parents=True, exist_ok=True)
        reasons.parent.mkdir(parents=True, exist_ok=True)
        primitives.write_text("public const ushort Version = 12;\n", encoding="utf-8")
        gate.write_text(
            "public const int HashOffset = 2;\n"
            "public const int PayloadBytes = HashOffset + 32;\n",
            encoding="utf-8",
        )
        reasons.write_text(
            "content_hash_mismatch\tcompatibility\tsource\tfailure\temitted\t"
            "connection_approval_rejected\tdetail\n",
            encoding="utf-8",
        )
        a2_history.write_text(
            "protocol_version\tsurface_fingerprint\tgolden_sha256\tnote\n"
            "12\t1520346cb6c3708c\t"
            "a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98\tfixture\n",
            encoding="utf-8",
        )
        e1_history.parent.mkdir(parents=True, exist_ok=True)
        e1_history.write_text(
            "protocol_version\tregistry_fingerprint\tnote\n"
            "12\t18c56576ac53447d\tfixture\n",
            encoding="utf-8",
        )
        a2_tool.write_text(
            "#!/bin/sh\n"
            "printf 'protocol_version\\t12\\nsurface_fingerprint\\t1520346cb6c3708c\\n'\n"
            "printf 'golden_sha256\\ta7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98\\n'\n",
            encoding="utf-8",
        )
        a2_tool.chmod(0o755)
        e1_tool.write_text("print('18c56576ac53447d')\n", encoding="utf-8")
        matrix.require_live_v12(self.repo)
        primitives.write_text("public const ushort Version = 11;\n", encoding="utf-8")
        with self.assertRaisesRegex(matrix.Refusal, "not finalized v12"):
            matrix.require_live_v12(self.repo)

    def test_payload_must_be_exact_little_endian_v12_plus_hash(self) -> None:
        self.manifest["builds"]["A"]["payload_hex"] = "0c00" + "22" * 32
        self._write_manifest()
        with self.assertRaisesRegex(matrix.Refusal, "exact four little-endian"):
            self._load()

    def test_payload_reverses_each_hash_word_not_the_display_string(self) -> None:
        self.assertEqual(
            matrix.approval_payload_hex(self.ADVERSARIAL_HASH),
            self.ADVERSARIAL_PAYLOAD,
        )
        self.manifest["builds"]["A"]["content_hash"] = self.ADVERSARIAL_HASH
        self.manifest["builds"]["A"]["payload_hex"] = (
            "0c00" + self.ADVERSARIAL_HASH
        )
        self._write_manifest()
        with self.assertRaisesRegex(matrix.Refusal, "four little-endian"):
            self._load()

    def test_executable_and_build_report_digests_are_verified(self) -> None:
        executable = Path(self.manifest["builds"]["A"]["server"]["path"])
        executable.write_bytes(b"tampered\n")
        with self.assertRaisesRegex(matrix.Refusal, "executable digest mismatch"):
            self._load()
        self.manifest = self._manifest()
        self._write_manifest()
        report = Path(self.manifest["builds"]["B"]["client"]["build_report_path"])
        report.write_text("tampered\n", encoding="utf-8")
        with self.assertRaisesRegex(matrix.Refusal, "build-report digest mismatch"):
            self._load()

    def test_script_or_wrong_build_report_cannot_impersonate_native_artifact(self) -> None:
        executable = Path(self.manifest["builds"]["A"]["client"]["path"])
        executable.write_text("#!/bin/sh\nexit 0\n", encoding="utf-8")
        executable.chmod(0o755)
        self.manifest["builds"]["A"]["client"]["sha256"] = matrix.sha256_file(executable)
        self._write_manifest()
        with self.assertRaisesRegex(matrix.Refusal, "not an ELF"):
            self._load()

        self.manifest = self._manifest()
        report = Path(self.manifest["builds"]["B"]["client"]["build_report_path"])
        report.write_text(
            report.read_text(encoding="utf-8").replace(
                "summary\tresult\tSucceeded", "summary\tresult\tFailed"
            ),
            encoding="utf-8",
        )
        self.manifest["builds"]["B"]["client"]["build_report_sha256"] = (
            matrix.sha256_file(report)
        )
        self._write_manifest()
        with self.assertRaisesRegex(matrix.Refusal, "not a successful"):
            self._load()

    def test_restoration_requires_exact_asset_sha_mass_and_a_b_a(self) -> None:
        self._load()
        self.manifest["negative_control"]["restored_asset_sha256"] = "44" * 32
        self._write_manifest()
        with self.assertRaisesRegex(matrix.Refusal, "A -> B -> A"):
            self._load()
        self.manifest = self._manifest()
        self._write_manifest()
        heavy = self.repo / matrix.HEAVY_PATH
        heavy.write_text("%YAML 1.1\nArmor:\n  mass: 131\n", encoding="utf-8")
        with self.assertRaisesRegex(matrix.Refusal, "restored preimage"):
            self._load()

    def test_positive_fixture_requires_incumbent_then_nonempty_truth_activation(self) -> None:
        plan = self._plan("AA")
        out = Path(plan["out"])
        self._copy("positive-server.ndjson", out / "server.ndjson")
        self._copy("positive-client.ndjson", out / "first-client.ndjson")
        self._bind_required_traces(plan)
        verdict = matrix.validate_case(plan, 0, None, 0, -15, True, True)
        self.assertEqual(verdict["full_baseline_tick"], 8)
        self.assertEqual(verdict["full_baseline_entity_count"], 1)
        self.assertEqual(verdict["activations"], 2)

    def test_cross_fixture_requires_exact_mismatch_then_matching_recovery(self) -> None:
        plan = self._plan("AB")
        out = Path(plan["out"])
        self._copy("cross-server.ndjson", out / "server.ndjson")
        self._copy("rejected-client.ndjson", out / "first-client.ndjson")
        self._copy("recovery-client.ndjson", out / "recovery-client.ndjson")
        self._bind_required_traces(plan)
        verdict = matrix.validate_case(plan, 0, 0, 0, -15, True, True)
        self.assertEqual(verdict["rejections"], 1)
        self.assertEqual(verdict["truth_cid"], 12)
        self.assertEqual(verdict["full_baseline_tick"], 12)

    def test_all_four_exact_cells_have_a_passing_fixture_path(self) -> None:
        for case_id in ("AA", "AB", "BA", "BB"):
            with self.subTest(case_id=case_id):
                plan = self._plan(case_id)
                out = Path(plan["out"])
                cross = case_id in ("AB", "BA")
                self._copy(
                    "cross-server.ndjson" if cross else "positive-server.ndjson",
                    out / "server.ndjson",
                )
                self._copy(
                    "rejected-client.ndjson" if cross else "positive-client.ndjson",
                    out / "first-client.ndjson",
                )
                if cross:
                    self._copy(
                        "recovery-client.ndjson", out / "recovery-client.ndjson"
                    )
                self._bind_required_traces(plan)
                verdict = matrix.validate_case(
                    plan, 0, 0 if cross else None, 0, -15, True, True
                )
                self.assertEqual(verdict["case_id"], case_id)
                self.assertEqual(verdict["result"], "passed")

    def test_empty_visible_source_cannot_satisfy_positive_cell(self) -> None:
        plan = self._plan("BB")
        out = Path(plan["out"])
        self._copy("positive-server.ndjson", out / "server.ndjson")
        self._copy("empty-client.ndjson", out / "first-client.ndjson")
        self._bind_required_traces(plan)
        with self.assertRaisesRegex(matrix.Refusal, "empty visible-source set"):
            matrix.validate_case(plan, 0, None, 0, -15, True, True)

    def test_owner_baseline_cannot_impersonate_visible_matching_incumbent(self) -> None:
        plan = self._plan("AA")
        out = Path(plan["out"])
        self._copy("positive-server.ndjson", out / "server.ndjson")
        client = (FIXTURES / "positive-client.ndjson").read_text(encoding="utf-8")
        (out / "first-client.ndjson").write_text(
            client.replace('"owner":false', '"owner":true'), encoding="utf-8"
        )
        self._bind_required_traces(plan)
        with self.assertRaisesRegex(matrix.Refusal, "full remote baseline"):
            matrix.validate_case(plan, 0, None, 0, -15, True, True)

    def test_activation_cannot_precede_current_full_baseline_tick(self) -> None:
        plan = self._plan("AA")
        out = Path(plan["out"])
        server = (FIXTURES / "positive-server.ndjson").read_text(encoding="utf-8")
        (out / "server.ndjson").parent.mkdir(parents=True)
        (out / "server.ndjson").write_text(
            server.replace('"completed_tick":9', '"completed_tick":7'), encoding="utf-8"
        )
        self._copy("positive-client.ndjson", out / "first-client.ndjson")
        self._bind_required_traces(plan)
        with self.assertRaisesRegex(matrix.Refusal, "activation precedes"):
            matrix.validate_case(plan, 0, None, 0, -15, True, True)

    def test_rejected_client_cannot_cross_truth_seam(self) -> None:
        plan = self._plan("BA")
        out = Path(plan["out"])
        self._copy("cross-server.ndjson", out / "server.ndjson")
        self._copy("positive-client.ndjson", out / "first-client.ndjson")
        self._copy("recovery-client.ndjson", out / "recovery-client.ndjson")
        self._bind_required_traces(plan)
        with self.assertRaisesRegex(matrix.Refusal, "rejected client crossed"):
            matrix.validate_case(plan, 0, 0, 0, -15, True, True)

    def test_runtime_bind_and_rejected_cid_server_absence_are_mandatory(self) -> None:
        plan = self._plan("AB")
        out = Path(plan["out"])
        self._copy("cross-server.ndjson", out / "server.ndjson")
        self._copy("rejected-client.ndjson", out / "first-client.ndjson")
        self._copy("recovery-client.ndjson", out / "recovery-client.ndjson")
        self._bind_required_traces(plan)
        first = out / "first-client.ndjson"
        first.write_text(
            first.read_text(encoding="utf-8").replace("22" * 32, "44" * 32),
            encoding="utf-8",
        )
        with self.assertRaisesRegex(matrix.Refusal, "runtime candidate identity"):
            matrix.validate_case(plan, 0, 0, 0, -15, True, True)

        plan = self._plan("BA")
        out = Path(plan["out"])
        self._copy("cross-server.ndjson", out / "server.ndjson")
        self._copy("rejected-client.ndjson", out / "first-client.ndjson")
        self._copy("recovery-client.ndjson", out / "recovery-client.ndjson")
        self._bind_required_traces(plan)
        server = out / "server.ndjson"
        server.write_text(
            server.read_text(encoding="utf-8")
            + '{"ev":"connection_approval_accepted","t":5.0,"cid":11}\n',
            encoding="utf-8",
        )
        with self.assertRaisesRegex(matrix.Refusal, "rejected cid crossed server"):
            matrix.validate_case(plan, 0, 0, 0, -15, True, True)

    def test_evidence_inventory_binds_every_nonempty_log_and_trace_hash(self) -> None:
        out = self.root / "evidence"
        names = [
            "server.ndjson", "server.log", "incumbent-client.ndjson",
            "incumbent-client.log", "first-client.ndjson", "first-client.log",
            "recovery-client.ndjson", "recovery-client.log",
        ]
        out.mkdir()
        for name in names:
            (out / name).write_text(name + "\n", encoding="utf-8")
        inventory = matrix.evidence_inventory(out, True)
        self.assertEqual(set(inventory), set(names))
        self.assertTrue(all(item["bytes"] > 0 for item in inventory.values()))
        (out / "first-client.log").write_text("", encoding="utf-8")
        with self.assertRaisesRegex(matrix.Refusal, "empty"):
            matrix.evidence_inventory(out, True)

    def test_unknown_manifest_key_and_matrix_drift_fail_closed(self) -> None:
        self.manifest["unexpected"] = True
        self._write_manifest()
        with self.assertRaisesRegex(matrix.Refusal, "unexpected"):
            self._load()
        cases = self.root / "cases.tsv"
        shutil.copyfile(matrix.CASES_PATH, cases)
        cases.write_text(
            cases.read_text(encoding="utf-8").replace("BB\tB\tB\tB", "BB\tB\tB\tA"),
            encoding="utf-8",
        )
        with self.assertRaisesRegex(matrix.Refusal, "exact A/A"):
            matrix.load_cases(cases)

    def _truth_trace(self, events: list[dict[str, Any]]) -> Path:
        path = self.root / "truth.ndjson"
        path.write_text(
            "".join(
                json.dumps({"t": round(0.1 * (index + 1), 4), **event}) + "\n"
                for index, event in enumerate(events)
            ),
            encoding="utf-8",
        )
        return path

    @staticmethod
    def _recv(tick: int, full: bool = True) -> dict[str, Any]:
        return {"ev": "baseline_received", "full": full, "tick": tick}

    @staticmethod
    def _apply(tick: int, entity: int = 1, owner: bool = False) -> dict[str, Any]:
        return {
            "ev": "baseline_applied", "entity": entity, "full": True,
            "owner": owner, "remote_writer": not owner, "tick": tick,
        }

    def test_a_player_that_never_exits_refuses_by_name_and_expectation(self) -> None:
        """"AB: process timed out" named neither the process nor what it owed.

        The real case: a client refused at content approval records its rejection, tears
        down its session, and then idles forever. The refusal has to say which player and
        what was expected of it, or the next reader re-derives it from the traces.
        """
        idle = self._spawn("import time; time.sleep(60)")
        with self.assertRaises(matrix.Refusal) as caught:
            matrix.wait_for_exit(
                idle, "AB: first client", 1, "a client refused at content approval must "
                "still exit zero, not idle after tearing down its session"
            )
        message = str(caught.exception)
        self.assertIn("AB: first client", message)
        self.assertIn("refused at content approval", message)
        self.assertNotIn("process timed out", message)

    def test_wait_for_exit_returns_the_status_of_a_player_that_does_quit(self) -> None:
        quick = self._spawn("raise SystemExit(3)")
        self.assertEqual(matrix.wait_for_exit(quick, "AA: first client", 30, "quits"), 3)

    def _server_trace(self, events: list[dict[str, Any]]) -> Path:
        path = self.root / "server.ndjson"
        path.write_text(
            "".join(
                json.dumps({"t": round(0.016 * (i + 1), 4), **e}) + "\n"
                for i, e in enumerate(events)
            ),
            encoding="utf-8",
        )
        return path

    def test_startup_overruns_are_waited_out_not_charged_to_the_match(self) -> None:
        """The scene-load hitch must not spend a zero-tolerance match budget.

        E8 refuses admissions at the SECOND overrun ever and never decays the count. In run
        31896113150 both overruns landed 1 ms apart during scene load, so the server refused
        a client that arrived 5.8s later. Settling first is what a real deployment does.
        """
        alive = self._spawn("import time; time.sleep(60)")
        events = [{"ev": "server_started"}]
        events += [{"ev": "tick", "n": i} for i in range(5)]
        events += [{"ev": "tick_overrun", "backlog_ticks": 10}]
        events += [{"ev": "tick", "n": 5 + i} for i in range(130)]
        settle = matrix.wait_for_server_quiet(self._server_trace(events), alive, 120, 20)
        self.assertEqual(settle["startup_overruns"], 1)
        self.assertGreaterEqual(settle["quiet_ticks"], 120)

    def test_a_host_that_cannot_hold_the_tick_rate_refuses(self) -> None:
        """Settling must not become an infinite grace period for a bad host."""
        alive = self._spawn("import time; time.sleep(60)")
        events: list[dict[str, Any]] = [{"ev": "server_started"}]
        for i in range(40):  # an overrun every 10 ticks, forever — never quiet
            events += [{"ev": "tick", "n": i * 10 + j} for j in range(10)]
            events += [{"ev": "tick_overrun", "backlog_ticks": 4}]
        with self.assertRaisesRegex(matrix.Refusal, "cannot sustain the authoritative tick rate"):
            matrix.wait_for_server_quiet(self._server_trace(events), alive, 120, 2)

    def test_settling_refuses_at_once_if_the_server_dies(self) -> None:
        dead = self._spawn("raise SystemExit(4)")
        self.assertIsNotNone(dead.wait(timeout=30))
        with self.assertRaisesRegex(matrix.Refusal, "server exited before reaching steady state"):
            matrix.wait_for_server_quiet(self._server_trace([{"ev": "server_started"}]), dead, 120, 20)

    def test_tick_distance_wraps_like_tickmath(self) -> None:
        self.assertEqual(matrix.tick_distance(1598, 1582), 16)
        self.assertEqual(matrix.tick_distance(1582, 1598), -16)
        self.assertEqual(matrix.tick_distance(5, 5), 0)
        # across the uint32 boundary, exactly as unchecked((int)(a - b)) does
        self.assertEqual(matrix.tick_distance(2, 0xFFFFFFFE), 4)
        self.assertEqual(matrix.tick_distance(0xFFFFFFFE, 2), -4)

    def test_delta_merged_full_apply_is_accepted(self) -> None:
        """The refusal that stalled the lane: a full apply carrying merged deltas.

        Run 31882877373's truth client received its full at tick 1582, staged eight deltas
        (1584..1598) within 7 ms, then applied at 1598. baseline_received.tick is the
        message AuthoritativeTick; baseline_applied.tick is the snapshot LastStateTick,
        which those deltas legitimately advance. Demanding equality measured the wrong
        quantity, so this trace is the planted failure for the old predicate.
        """
        path = self._truth_trace(
            [self._recv(1582)]
            + [self._recv(tick, full=False) for tick in range(1584, 1600, 2)]
            + [self._apply(1598)]
        )
        verdict = matrix.require_full_baseline_truth(path, "AA")
        self.assertEqual(verdict["tick"], 1582)
        self.assertEqual(verdict["applied_tick"], 1598)
        self.assertEqual(verdict["merged_delta_ticks"], 16)
        self.assertEqual(verdict["entity_count"], 1)

    def test_apply_behind_its_own_baseline_still_refuses(self) -> None:
        """New strictness: a snapshot older than the full it claims to apply is a defect."""
        path = self._truth_trace([self._recv(1582), self._apply(1570)])
        with self.assertRaisesRegex(matrix.Refusal, "behind the tick"):
            matrix.require_full_baseline_truth(path, "AA")

    def test_a_later_fulls_apply_cannot_satisfy_an_earlier_full(self) -> None:
        """New strictness: each full baseline's window closes at the next one.

        Without the bound, an unapplied full followed by a second full that IS applied
        would credit the first — which is precisely the confusion this predicate exists
        to prevent.
        """
        path = self._truth_trace(
            [self._recv(1000), self._recv(2000), self._apply(2000)]
        )
        verdict = matrix.require_full_baseline_truth(path, "AA")
        self.assertEqual(verdict["tick"], 2000, "the apply belongs to the second full")

    def test_owner_only_or_rejected_baselines_still_refuse(self) -> None:
        owner_only = self._truth_trace([self._recv(1582), self._apply(1598, owner=True)])
        with self.assertRaisesRegex(matrix.Refusal, "empty visible-source set"):
            matrix.require_full_baseline_truth(owner_only, "AA")
        rejected = self._truth_trace(
            [self._recv(1582), {"ev": "baseline_rejected", "full": True, "tick": 1582,
                                "reason": "baseline_invalid"}, self._apply(1598)]
        )
        with self.assertRaisesRegex(matrix.Refusal, "baseline_rejected"):
            matrix.require_full_baseline_truth(rejected, "AA")

    def test_every_process_runs_headless(self) -> None:
        """-nographics is correct for all three roles and must stay.

        The Linux player's startup crash is not caused by -nographics; it is caused by no
        NAMED window backend (probe 31895796527: SDL_VIDEODRIVER=dummy exits 64 WITH
        -nographics, while an unnamed backend exits 139). Dropping -nographics would make
        every client render for no reason and would not scale to a 64-client fleet.
        """
        plan = self._plan("AB")
        for label in ("incumbent", "first", "server"):
            self.assertIn("-nographics", plan[label], f"{label} must run headless")
            self.assertIn("-batchmode", plan[label])

    def test_clients_are_given_a_named_window_backend(self) -> None:
        """Without this the Linux client strcasecmps a null backend name and dies."""
        environment = matrix.client_environment()
        self.assertEqual(environment["SDL_VIDEODRIVER"], "dummy")
        self.assertEqual(matrix.HEADLESS_VIDEO_DRIVER, "dummy")
        # it must EXTEND the ambient environment, not replace it — the players still need
        # HOME, PATH and the loader variables to start at all
        for key in os.environ:
            self.assertIn(key, environment, f"{key} was dropped from the client environment")

    def test_describe_exit_names_the_signal_that_killed_a_player(self) -> None:
        self.assertEqual(matrix.describe_exit(0), "0")
        self.assertEqual(matrix.describe_exit(2), "2")
        self.assertIn("SIGSEGV", matrix.describe_exit(-11))
        self.assertIn("SIGABRT", matrix.describe_exit(-6))
        self.assertIn("-11", matrix.describe_exit(-11))

    def _spawn(self, source: str) -> subprocess.Popen[Any]:
        process = subprocess.Popen([sys.executable, "-c", source])
        self.addCleanup(matrix.stop, process)
        return process

    def test_dead_client_refuses_by_cause_not_by_a_missing_event(self) -> None:
        """The regression that cost a session: a crashed client read as a D-7 bug.

        Run 31881381094 waited its whole budget and refused with "timed out waiting for
        late_join_activated count 1" while the incumbent client had already died on
        SIGSEGV. Without the watch argument this test is the planted failure: the wait
        burns the full timeout and refuses naming the event instead of the corpse.
        """
        trace = self.root / "server.ndjson"
        server = self._spawn("import time; time.sleep(60)")
        client = self._spawn("import os, signal; os.kill(os.getpid(), signal.SIGSEGV)")
        self.assertIsNotNone(client.wait(timeout=30))

        started = time.monotonic()
        with self.assertRaises(matrix.Refusal) as caught:
            matrix.wait_for_event_count(
                trace, "late_join_activated", 1, server, 30, {"AA: incumbent client": client}
            )
        elapsed = time.monotonic() - started

        message = str(caught.exception)
        self.assertIn("AA: incumbent client", message)
        self.assertIn("SIGSEGV", message)
        self.assertNotIn("timed out", message)
        self.assertLess(elapsed, 10, "a dead client must refuse at once, not at the deadline")

    def test_watch_does_not_mask_an_event_that_does_arrive(self) -> None:
        trace = self.root / "server.ndjson"
        trace.write_text(
            json.dumps({"t": 0.5, "ev": "late_join_activated", "cid": 1}) + "\n",
            encoding="utf-8",
        )
        server = self._spawn("import time; time.sleep(60)")
        client = self._spawn("import time; time.sleep(60)")
        matrix.wait_for_event_count(
            trace, "late_join_activated", 1, server, 5, {"AA: incumbent client": client}
        )

    def test_checked_in_template_cannot_be_mistaken_for_evidence(self) -> None:
        template = TOOLS / "v12/matrix-builds.template.json"
        with self.assertRaises(matrix.Refusal):
            matrix.load_manifest(
                template, self.repo, verify_files=False, require_live=False
            )


if __name__ == "__main__":
    unittest.main()
