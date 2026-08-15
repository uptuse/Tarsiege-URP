#!/usr/bin/env python3
from __future__ import annotations

import hashlib
import importlib.util
import json
import subprocess
import tempfile
import unittest
from pathlib import Path

import model_v11


PROPOSAL = Path(__file__).resolve().parents[1]
REPO = PROPOSAL.parents[2]
BUILDER = PROPOSAL / "tests/model_v11.py"
APPLY = PROPOSAL / "apply-v12-proposed.py"
MATRIX = PROPOSAL / "orchestrate-matrix-proposed.py"

MATRIX_SPEC = importlib.util.spec_from_file_location("d9_v12_matrix", MATRIX)
assert MATRIX_SPEC is not None and MATRIX_SPEC.loader is not None
MATRIX_MODULE = importlib.util.module_from_spec(MATRIX_SPEC)
MATRIX_SPEC.loader.exec_module(MATRIX_MODULE)


def snapshot(root: Path) -> dict[str, str]:
    return {
        str(path.relative_to(root)): hashlib.sha256(path.read_bytes()).hexdigest()
        for path in sorted(root.rglob("*"))
        if path.is_file()
    }


def run(*args: str, check: bool = False) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        ["python3", *args],
        cwd=REPO,
        check=check,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        text=True,
    )


class ProposedV12TransactionTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory(prefix="d9-v12-proposal-")
        self.root = Path(self.temporary.name) / "model"
        result = run(str(BUILDER), "--root", str(self.root))
        self.assertEqual(result.returncode, 0, result.stderr)

    def tearDown(self) -> None:
        self.temporary.cleanup()

    def test_check_is_non_mutating_and_reports_exact_v11_predecessor(self) -> None:
        before = snapshot(self.root)
        result = run(str(APPLY), "--root", str(self.root), "--check")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(snapshot(self.root), before)
        verdict = json.loads(result.stdout)
        self.assertEqual(verdict["verdict"], "ready")
        self.assertEqual(verdict["pre_a2_fingerprint"], "ecd1edf1bf541ac5")
        self.assertEqual(verdict["pre_e1_fingerprint"], "c1476b95fa28e0c2")
        self.assertEqual(
            verdict["pre_golden_sha256"],
            "1d5a3098a6a8424db28e2cca888e59442c4c25b7ce37f83f8bbcb8435c56b8d7",
        )

    def test_apply_reproduces_every_frozen_candidate(self) -> None:
        result = run(str(APPLY), "--root", str(self.root), "--apply")
        self.assertEqual(result.returncode, 0, result.stderr)
        verdict = json.loads(result.stdout)
        self.assertEqual(
            verdict,
            {
                "a2_fingerprint": "1520346cb6c3708c",
                "e1_findings": [],
                "e1_fingerprint": "18c56576ac53447d",
                "golden_sha256": "a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98",
                "sentinel_hex": "34120102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f20",
                "surface_lines": 451,
                "surface_sha256": "1520346cb6c3708c31165ec8c3a7fd38b3e23f09ce4be6780110ae28dedb75d9",
                "verdict": "modeled-v12",
            },
        )
        self.assertEqual(
            (self.root / ".d9-v12-transaction-model").read_text(encoding="utf-8"),
            "version=12\nsource=isolated-proposal\n",
        )

    def test_one_pinned_byte_of_predecessor_drift_refuses_without_writes(self) -> None:
        surface = self.root / "Model/a2-surface.txt"
        surface.write_text(surface.read_text(encoding="utf-8") + "drift\n", encoding="utf-8")
        before = snapshot(self.root)
        result = run(str(APPLY), "--root", str(self.root), "--apply")
        self.assertEqual(result.returncode, 2)
        self.assertIn("pinned input moved", result.stderr)
        self.assertEqual(snapshot(self.root), before)

    def test_simulated_postcondition_failure_rolls_back_every_byte(self) -> None:
        before = snapshot(self.root)
        result = run(
            str(APPLY),
            "--root",
            str(self.root),
            "--apply",
            "--simulate-postcondition-failure",
        )
        self.assertEqual(result.returncode, 2)
        self.assertIn("simulated postcondition failure", result.stderr)
        self.assertEqual(snapshot(self.root), before)

    def test_reapplication_refuses_and_preserves_completed_model(self) -> None:
        first = run(str(APPLY), "--root", str(self.root), "--apply")
        self.assertEqual(first.returncode, 0, first.stderr)
        before = snapshot(self.root)
        second = run(str(APPLY), "--root", str(self.root), "--apply")
        self.assertEqual(second.returncode, 2)
        self.assertIn("already applied", second.stderr)
        self.assertEqual(snapshot(self.root), before)

    def test_live_repository_is_an_explicit_refusal(self) -> None:
        watched = [
            REPO / "Assets/Scripts/Simulation/SimulationPrimitives.cs",
            REPO / "Tools/boundary/a2/golden/protocol-vectors.tsv",
            REPO / "Tools/wire/schema.py",
            REPO / "Tools/wire/schema/messages.tsv",
        ]
        before = {str(path): hashlib.sha256(path.read_bytes()).hexdigest() for path in watched}
        result = run(str(APPLY), "--root", str(REPO), "--apply")
        self.assertEqual(result.returncode, 2)
        self.assertIn("refuses the live repository root", result.stderr)
        after = {str(path): hashlib.sha256(path.read_bytes()).hexdigest() for path in watched}
        self.assertEqual(after, before)

    def test_symlinked_input_is_refused_before_any_write(self) -> None:
        modeled = self.root / "Tools/wire/schema/messages.tsv"
        modeled.unlink()
        modeled.symlink_to(REPO / "Tools/wire/schema/messages.tsv")
        before_live = hashlib.sha256((REPO / "Tools/wire/schema/messages.tsv").read_bytes()).hexdigest()
        result = run(str(APPLY), "--root", str(self.root), "--apply")
        self.assertEqual(result.returncode, 2)
        self.assertIn("escapes the isolated model", result.stderr)
        after_live = hashlib.sha256((REPO / "Tools/wire/schema/messages.tsv").read_bytes()).hexdigest()
        self.assertEqual(after_live, before_live)

    def test_overlay_rows_are_exactly_single_purpose(self) -> None:
        self.assertEqual(
            len((PROPOSAL / "overlays/messages.append.tsv").read_text(encoding="utf-8").splitlines()),
            1,
        )
        self.assertEqual(
            len((PROPOSAL / "overlays/fields.append.tsv").read_text(encoding="utf-8").splitlines()),
            2,
        )
        self.assertEqual(
            len((PROPOSAL / "overlays/vectors.append.tsv").read_text(encoding="utf-8").splitlines()),
            2,
        )
        self.assertEqual(
            len((PROPOSAL / "overlays/golden.append.tsv").read_text(encoding="utf-8").splitlines()),
            1,
        )
        self.assertEqual(
            len((PROPOSAL / "overlays/protocol-history.append.tsv").read_text(encoding="utf-8").splitlines()),
            1,
        )
        self.assertEqual(
            len((PROPOSAL / "overlays/registry-history.append.tsv").read_text(encoding="utf-8").splitlines()),
            1,
        )


class ProposedNativeMatrixTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory(prefix="d9-v12-matrix-")
        self.root = Path(self.temporary.name)
        self.manifest = self.root / "builds.json"
        self.data = {
            "schema": 1,
            "protocol_version": 12,
            "a2_fingerprint": "1520346cb6c3708c",
            "e1_fingerprint": "18c56576ac53447d",
            "golden_sha256": "a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98",
            "builds": {
                "A": {
                    "server_executable": "/tmp/d9-v12-A-server",
                    "client_executable": "/tmp/d9-v12-A-client",
                    "content_hash": "01" * 32,
                    "payload_hex": "0c00" + "01" * 32,
                    "provenance": "A test provenance",
                    "mutation": "none",
                },
                "B": {
                    "server_executable": "/tmp/d9-v12-B-server",
                    "client_executable": "/tmp/d9-v12-B-client",
                    "content_hash": "02" * 32,
                    "payload_hex": "0c00" + "02" * 32,
                    "provenance": "B test provenance",
                    "mutation": "Assets/Resources/Data/Armors/Heavy.asset: mass 130 -> 131",
                },
            },
        }

    def tearDown(self) -> None:
        self.temporary.cleanup()

    def write_manifest(self) -> None:
        self.manifest.write_text(json.dumps(self.data), encoding="utf-8")

    def test_matrix_preflight_emits_exact_four_cells_and_recoveries(self) -> None:
        self.write_manifest()
        result = run(
            str(MATRIX), "--manifest", str(self.manifest),
            "--out", str(self.root / "evidence"), "--check",
        )
        self.assertEqual(result.returncode, 0, result.stderr)
        verdict = json.loads(result.stdout)
        self.assertEqual(verdict["verdict"], "matrix-ready")
        plans = verdict["plans"]
        self.assertEqual([plan["case"]["case_id"] for plan in plans], ["AA", "AB", "BA", "BB"])
        self.assertTrue(all(plan["incumbent"] is not None for plan in plans))
        self.assertIn("d9-v12-A-client", plans[0]["incumbent"][0])
        self.assertIn("d9-v12-A-client", plans[1]["incumbent"][0])
        self.assertIn("d9-v12-B-client", plans[2]["incumbent"][0])
        self.assertIn("d9-v12-B-client", plans[3]["incumbent"][0])
        self.assertIsNone(plans[0]["recovery"])
        self.assertIn("d9-v12-A-client", plans[1]["recovery"][0])
        self.assertIn("d9-v12-B-client", plans[2]["recovery"][0])
        self.assertIsNone(plans[3]["recovery"])

    def test_matrix_refuses_a_non_mutant_hash(self) -> None:
        self.data["builds"]["B"]["content_hash"] = self.data["builds"]["A"]["content_hash"]
        self.write_manifest()
        result = run(
            str(MATRIX), "--manifest", str(self.manifest),
            "--out", str(self.root / "evidence"), "--check",
        )
        self.assertEqual(result.returncode, 2)
        self.assertIn("content hashes must differ", result.stderr)

    def plan(self, case_id: str) -> dict:
        case = next(
            case for case in MATRIX_MODULE.load_cases()
            if case["case_id"] == case_id
        )
        return MATRIX_MODULE.commands(
            self.data, case, self.root / "evidence", 18420, 12
        )

    @staticmethod
    def write_events(path: Path, events: list[dict]) -> None:
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(
            "".join(json.dumps(event, separators=(",", ":")) + "\n" for event in events),
            encoding="utf-8",
        )

    def test_positive_cell_requires_nonempty_full_baseline_truth_before_activation(self) -> None:
        plan = self.plan("AA")
        out = Path(plan["out"])
        self.write_events(out / "server.ndjson", [
            {"ev": "server_started"},
            {"ev": "late_join_activated", "cid": 1, "completed_tick": 3},
            {"ev": "late_join_activated", "cid": 2, "completed_tick": 9},
        ])
        self.write_events(out / "first-client.ndjson", [
            {"ev": "baseline_received", "full": True, "tick": 8},
            {"ev": "baseline_applied", "full": True, "tick": 8, "entity": 41},
        ])

        verdict = MATRIX_MODULE.validate_case(plan, 0, None, 0, True, True)
        self.assertEqual(verdict["full_baseline_tick"], 8)
        self.assertEqual(verdict["visible_source_count_minimum"], 1)
        self.assertEqual(verdict["incumbent_cid"], 1)
        self.assertEqual(verdict["truth_cid"], 2)

        self.write_events(out / "first-client.ndjson", [
            {"ev": "session_started"},
        ])
        with self.assertRaisesRegex(MATRIX_MODULE.Refusal, "empty visible-source set"):
            MATRIX_MODULE.validate_case(plan, 0, None, 0, True, True)

    def test_cross_cell_requires_incumbent_then_mismatch_then_recovery_truth(self) -> None:
        plan = self.plan("AB")
        out = Path(plan["out"])
        self.write_events(out / "server.ndjson", [
            {"ev": "server_started"},
            {"ev": "late_join_activated", "cid": 10, "completed_tick": 3},
            {"ev": "connection_approval_rejected", "cid": 11,
             "reason": "content_hash_mismatch"},
            {"ev": "late_join_activated", "cid": 12, "completed_tick": 14},
        ])
        self.write_events(out / "first-client.ndjson", [
            {"ev": "session_started"},
            {"ev": "connection_closed", "reason": "content_hash_mismatch"},
        ])
        self.write_events(out / "recovery-client.ndjson", [
            {"ev": "baseline_received", "full": True, "tick": 12},
            {"ev": "baseline_applied", "full": True, "tick": 12, "entity": 77},
        ])

        verdict = MATRIX_MODULE.validate_case(plan, 0, 0, 0, True, True)
        self.assertEqual(verdict["rejections"], 1)
        self.assertEqual(verdict["activations"], 2)
        self.assertEqual(verdict["full_baseline_tick"], 12)

        self.write_events(out / "first-client.ndjson", [
            {"ev": "baseline_received", "full": True, "tick": 11},
        ])
        with self.assertRaisesRegex(MATRIX_MODULE.Refusal, "crossed the D7 truth seam"):
            MATRIX_MODULE.validate_case(plan, 0, 0, 0, True, True)
        self.write_events(out / "first-client.ndjson", [
            {"ev": "session_started"},
            {"ev": "connection_closed", "reason": "content_hash_mismatch"},
        ])

        self.write_events(out / "server.ndjson", [
            {"ev": "server_started"},
            {"ev": "connection_approval_rejected", "cid": 11,
             "reason": "content_hash_mismatch"},
            {"ev": "late_join_activated", "cid": 10, "completed_tick": 3},
            {"ev": "late_join_activated", "cid": 12, "completed_tick": 14},
        ])
        with self.assertRaisesRegex(MATRIX_MODULE.Refusal, "required incumbent"):
            MATRIX_MODULE.validate_case(plan, 0, 0, 0, True, True)

    def test_truth_refuses_apply_without_prior_matching_full_receipt(self) -> None:
        plan = self.plan("BB")
        out = Path(plan["out"])
        self.write_events(out / "server.ndjson", [
            {"ev": "server_started"},
            {"ev": "late_join_activated", "cid": 20, "completed_tick": 2},
            {"ev": "late_join_activated", "cid": 21, "completed_tick": 7},
        ])
        self.write_events(out / "first-client.ndjson", [
            {"ev": "baseline_applied", "full": True, "tick": 6, "entity": 88},
            {"ev": "baseline_received", "full": True, "tick": 6},
        ])

        with self.assertRaisesRegex(MATRIX_MODULE.Refusal, "received-then-applied"):
            MATRIX_MODULE.validate_case(plan, 0, None, 0, True, True)

    def test_truth_refuses_incumbent_lifecycle_claim_without_live_process(self) -> None:
        plan = self.plan("AA")
        out = Path(plan["out"])
        self.write_events(out / "server.ndjson", [
            {"ev": "server_started"},
            {"ev": "late_join_activated", "cid": 30, "completed_tick": 2},
            {"ev": "late_join_activated", "cid": 31, "completed_tick": 7},
        ])
        self.write_events(out / "first-client.ndjson", [
            {"ev": "baseline_received", "full": True, "tick": 6},
            {"ev": "baseline_applied", "full": True, "tick": 6, "entity": 89},
        ])

        with self.assertRaisesRegex(MATRIX_MODULE.Refusal, "matching incumbent"):
            MATRIX_MODULE.validate_case(plan, 0, None, 0, True, False)


if __name__ == "__main__":
    unittest.main()
