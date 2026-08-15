#!/usr/bin/env python3
from __future__ import annotations

import hashlib
import importlib.util
import json
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path


REPO = Path(__file__).resolve().parents[2]
SCRIPT = REPO / "Tools/session/apply-v12-history.py"
WRAPPER = REPO / "Tools/session/apply-v12-history.sh"
sys.dont_write_bytecode = True
SPEC = importlib.util.spec_from_file_location("tarsiege_apply_v12_history", SCRIPT)
assert SPEC is not None and SPEC.loader is not None
TX = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(TX)


def digest(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def snapshot(root: Path, paths: list[str]) -> dict[str, str]:
    return {relative: digest(root / relative) for relative in sorted(paths)}


class V12PromotionTransactionTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory(prefix="tarsiege-v12-transaction-")
        self.root = Path(self.temporary.name) / "model"
        pins = TX.load_pin_manifest(REPO)
        copied = list(pins)
        copied += [
            "Tools/session/v12/live-v11-pins.tsv",
            "Tools/session/v12/overlay-pins.sha256",
        ]
        for row in (REPO / "Tools/session/v12/overlay-pins.sha256").read_text(
                encoding="utf-8").splitlines():
            _, relative = row.split("\t", 1)
            copied.append(relative)
        for relative in copied:
            source = REPO / relative
            target = self.root / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(source, target)
        script_copy = self.root / "Tools/session/apply-v12-history.py"
        script_copy.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(SCRIPT, script_copy)
        (self.root / TX.MODEL_MARKER).write_text(
            "version=11\nsource=transaction-test\n", encoding="utf-8")
        surface = subprocess.run(
            [str(REPO / "Tools/check-simulation-boundary.sh"), "--print-surface"],
            cwd=REPO, check=True, stdout=subprocess.PIPE,
        ).stdout
        model_surface = self.root / "Model/a2-surface.txt"
        model_surface.parent.mkdir(parents=True, exist_ok=True)
        model_surface.write_bytes(surface)
        self.watched = sorted(set(copied + ["Model/a2-surface.txt", TX.MODEL_MARKER]))

    def tearDown(self) -> None:
        self.temporary.cleanup()

    def test_dry_run_is_non_mutating_and_names_live_v11(self) -> None:
        before = snapshot(self.root, self.watched)
        verdict = TX.transact(self.root, apply=False, model=True)
        self.assertEqual(verdict["verdict"], "ready")
        self.assertEqual(verdict["version"], 11)
        self.assertEqual(verdict["a2_fingerprint"], "ecd1edf1bf541ac5")
        self.assertEqual(verdict["e1_fingerprint"], "c1476b95fa28e0c2")
        self.assertEqual(snapshot(self.root, self.watched), before)

    def test_model_apply_reproduces_exact_v12_postconditions_and_preserves_v11(self) -> None:
        a2_before = (self.root / "Tools/boundary/a2/protocol-history.tsv").read_bytes()
        e1_before = (self.root / "Tools/wire/schema/registry-history.tsv").read_bytes()
        verdict = TX.transact(self.root, apply=True, model=True)
        self.assertEqual(verdict["verdict"], "pending-external-validation")
        self.assertEqual(verdict["a2_fingerprint"], "1520346cb6c3708c")
        self.assertEqual(verdict["e1_fingerprint"], "18c56576ac53447d")
        self.assertEqual(
            verdict["golden_sha256"],
            "a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98",
        )
        self.assertTrue(
            (self.root / "Tools/boundary/a2/protocol-history.tsv").read_bytes().startswith(a2_before))
        self.assertTrue(
            (self.root / "Tools/wire/schema/registry-history.tsv").read_bytes().startswith(e1_before))
        final = TX.resolve_journal(self.root, verdict["token"], finalize=True)
        self.assertEqual(final["verdict"], "finalized-v12")
        with self.assertRaisesRegex(TX.Refusal, "already terminal"):
            TX.resolve_journal(self.root, verdict["token"], finalize=True)

    def test_one_byte_pin_drift_refuses_without_writes(self) -> None:
        target = self.root / "Tools/wire/schema/framing.tsv"
        target.write_bytes(target.read_bytes() + b"# drift\n")
        before = snapshot(self.root, self.watched)
        with self.assertRaisesRegex(TX.Refusal, "pinned live-v11 input moved"):
            TX.transact(self.root, apply=True, model=True)
        self.assertEqual(snapshot(self.root, self.watched), before)

    def test_postcondition_failure_rolls_back_every_mutated_byte(self) -> None:
        before = snapshot(self.root, self.watched)
        with self.assertRaisesRegex(TX.Refusal, "simulated postcondition failure"):
            TX.transact(self.root, apply=True, model=True, simulate_failure=True)
        self.assertEqual(snapshot(self.root, self.watched), before)

    def test_pending_external_validation_can_restore_exact_v11_once(self) -> None:
        before = snapshot(self.root, self.watched)
        verdict = TX.transact(self.root, apply=True, model=True)
        rolled_back = TX.resolve_journal(self.root, verdict["token"], finalize=False)
        self.assertEqual(rolled_back["verdict"], "rolled-back-v12")
        self.assertEqual(snapshot(self.root, self.watched), before)
        with self.assertRaisesRegex(TX.Refusal, "already terminal"):
            TX.resolve_journal(self.root, verdict["token"], finalize=False)

    def test_journal_refuses_target_or_backup_drift(self) -> None:
        verdict = TX.transact(self.root, apply=True, model=True)
        target = self.root / "Assets/Scripts/Simulation/SimulationPrimitives.cs"
        target.write_bytes(target.read_bytes() + b"// drift\n")
        with self.assertRaisesRegex(TX.Refusal, "target drifted"):
            TX.resolve_journal(self.root, verdict["token"], finalize=False)

    def test_reapply_refuses_and_preserves_completed_tree(self) -> None:
        TX.transact(self.root, apply=True, model=True)
        before = snapshot(self.root, self.watched)
        with self.assertRaisesRegex(TX.Refusal, "already applied"):
            TX.transact(self.root, apply=True, model=True)
        self.assertEqual(snapshot(self.root, self.watched), before)

    def test_symlinked_input_refuses_before_writes(self) -> None:
        target = self.root / "Tools/wire/schema/messages.tsv"
        target.unlink()
        target.symlink_to(REPO / "Tools/wire/schema/messages.tsv")
        live_before = digest(REPO / "Tools/wire/schema/messages.tsv")
        with self.assertRaisesRegex(TX.Refusal, "symlink/reparse"):
            TX.transact(self.root, apply=True, model=True)
        self.assertEqual(digest(REPO / "Tools/wire/schema/messages.tsv"), live_before)

    def test_symlinked_overlay_manifest_refuses_before_hash_or_parse(self) -> None:
        target = self.root / "Tools/session/v12/overlay-pins.sha256"
        target.unlink()
        target.symlink_to(REPO / "Tools/session/v12/overlay-pins.sha256")
        with self.assertRaisesRegex(TX.Refusal, "symlink/reparse"):
            TX.transact(self.root, apply=False, model=True)

    def test_symlinked_live_pin_manifest_refuses_before_hash_or_parse(self) -> None:
        target = self.root / "Tools/session/v12/live-v11-pins.tsv"
        target.unlink()
        target.symlink_to(REPO / "Tools/session/v12/live-v11-pins.tsv")
        with self.assertRaisesRegex(TX.Refusal, "symlink/reparse"):
            TX.transact(self.root, apply=False, model=True)

    def test_production_guard_refuses_filesystem_root_model_and_symlinked_script(self) -> None:
        with self.assertRaisesRegex(TX.Refusal, "filesystem root"):
            TX.ensure_production_root(Path("/"), SCRIPT)
        with self.assertRaisesRegex(TX.Refusal, "model root"):
            TX.ensure_production_root(self.root, self.root / "Tools/session/apply-v12-history.py")
        linked = self.root / "linked-apply.py"
        linked.symlink_to(self.root / "Tools/session/apply-v12-history.py")
        with self.assertRaisesRegex(TX.Refusal, "symlinked transaction"):
            TX.ensure_production_root(self.root, linked)

    def test_production_cli_has_no_root_or_test_failure_escape_hatch(self) -> None:
        result = subprocess.run(
            ["python3", str(SCRIPT), "--check", "--root", str(self.root)],
            cwd=REPO, check=False, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("unrecognized arguments", result.stderr)
        result = subprocess.run(
            ["python3", str(SCRIPT), "--apply", "--simulate-postcondition-failure"],
            cwd=REPO, check=False, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("unrecognized arguments", result.stderr)

    def test_authenticated_operator_wrapper_check_passes(self) -> None:
        result = subprocess.run(
            ["bash", str(WRAPPER), "--check"], cwd=REPO, check=False,
            stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        self.assertEqual(result.returncode, 0, result.stderr)
        verdict = json.loads(result.stdout)
        self.assertEqual(verdict["verdict"], "ready")
        self.assertEqual(verdict["pinned_inputs"], 68)

    def test_authenticated_operator_wrapper_refuses_symlink_entrypoint(self) -> None:
        linked = self.root / "linked-operator.sh"
        linked.symlink_to(WRAPPER)
        result = subprocess.run(
            ["bash", str(linked), "--check"], cwd=REPO, check=False,
            stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        self.assertEqual(result.returncode, 2)
        self.assertIn("symlinked operator entrypoint", result.stderr)


if __name__ == "__main__":
    unittest.main()
