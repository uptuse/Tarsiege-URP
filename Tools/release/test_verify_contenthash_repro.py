from __future__ import annotations

from contextlib import redirect_stderr, redirect_stdout
import copy
import importlib.util
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


SCRIPT = Path(__file__).with_name("verify-contenthash-repro.py")
SPEC = importlib.util.spec_from_file_location("verify_contenthash_repro", SCRIPT)
MODULE = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
sys.modules[SPEC.name] = MODULE
SPEC.loader.exec_module(MODULE)
FIXTURES = Path(__file__).with_name("fixtures") / "contenthash"


class VerifyContentHashReproTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.left = json.loads((FIXTURES / "clean-a.json").read_text(encoding="utf-8"))
        self.right = json.loads((FIXTURES / "clean-b.json").read_text(encoding="utf-8"))

    def tearDown(self):
        self.temp.cleanup()

    def write(self, name: str, value: dict) -> Path:
        path = self.root / name
        path.write_text(json.dumps(value, indent=2) + "\n", encoding="utf-8")
        return path

    def run_main(self, left: Path, right: Path, *extra: str):
        stdout, stderr = io.StringIO(), io.StringIO()
        with redirect_stdout(stdout), redirect_stderr(stderr):
            code = MODULE.main([
                "--left", str(left), "--right", str(right), *extra,
            ])
        return code, stdout.getvalue(), stderr.getvalue()

    def fixture_pair(self):
        return self.write("left.json", self.left), self.write("right.json", self.right)

    def test_closed_fixture_pair_passes_without_evidence_claim(self):
        left, right = self.fixture_pair()
        code, output, error = self.run_main(left, right, "--fixture-test-only")
        self.assertEqual(0, code, error)
        self.assertIn("fixture-only", output)

    def test_fixture_pair_is_ineligible_for_production(self):
        left, right = self.fixture_pair()
        code, _, error = self.run_main(left, right)
        self.assertEqual(2, code)
        self.assertIn("fixture emissions cannot support", error)

    def test_fixture_mode_cannot_write_release_evidence(self):
        left, right = self.fixture_pair()
        evidence = self.root / "evidence.json"
        code, _, error = self.run_main(
            left, right, "--fixture-test-only", "--evidence", str(evidence))
        self.assertEqual(2, code)
        self.assertIn("cannot write release evidence", error)
        self.assertFalse(evidence.exists())

    def test_unknown_or_missing_schema_field_is_unavailable(self):
        for mutation in ("unknown", "missing"):
            with self.subTest(mutation=mutation):
                left = copy.deepcopy(self.left)
                if mutation == "unknown":
                    left["surprise"] = True
                else:
                    del left["manifest"]["entry_count"]
                code, _, error = self.run_main(
                    self.write(f"{mutation}-left.json", left),
                    self.write(f"{mutation}-right.json", self.right),
                    "--fixture-test-only",
                )
                self.assertEqual(2, code)
                self.assertIn("fields are not closed", error)

    def test_every_comparison_dimension_must_match(self):
        changes = {
            "commit": ("checkout", "commit", "1" * 40),
            "tree": ("checkout", "tree", "2" * 40),
            "unity": (None, "unity_version", "6000.5.4f1"),
            "format": ("manifest", "format_version", 2),
            "count": ("manifest", "entry_count", 43),
            "hash": ("manifest", "content_hash", "b" * 64),
        }
        for label, (parent, key, value) in changes.items():
            with self.subTest(label=label):
                right = copy.deepcopy(self.right)
                target = right if parent is None else right[parent]
                target[key] = value
                left_path = self.write(f"{label}-left.json", self.left)
                right_path = self.write(f"{label}-right.json", right)
                code, _, error = self.run_main(
                    left_path, right_path, "--fixture-test-only")
                self.assertEqual(1, code)
                self.assertIn("mismatch", error)

    def test_same_root_or_run_is_not_independent(self):
        changes = {
            "root": ("checkout", "root", self.left["checkout"]["root"]),
            "run": (None, "run_id", self.left["run_id"]),
        }
        for label, (parent, key, value) in changes.items():
            with self.subTest(label=label):
                right = copy.deepcopy(self.right)
                target = right if parent is None else right[parent]
                target[key] = value
                code, _, error = self.run_main(
                    self.write(f"same-{label}-left.json", self.left),
                    self.write(f"same-{label}-right.json", right),
                    "--fixture-test-only",
                )
                self.assertEqual(1, code)
                self.assertIn("same", error)

    def test_dirty_declaration_fails(self):
        right = copy.deepcopy(self.right)
        right["checkout"]["clean"] = False
        code, _, error = self.run_main(
            self.write("clean-left.json", self.left),
            self.write("dirty-right.json", right),
            "--fixture-test-only",
        )
        self.assertEqual(1, code)
        self.assertIn("clean=true", error)

    def git(self, root: Path, *args: str, env=None) -> str:
        result = subprocess.run(
            ["git", "-C", str(root), *args], check=True, capture_output=True,
            text=True, env=env,
        )
        return result.stdout.strip()

    def production_pair(self):
        first = self.root / "checkout-a"
        second = self.root / "checkout-b"
        first.mkdir()
        self.git(first, "init", "-q")
        self.git(first, "config", "user.name", "Content Hash Test")
        self.git(first, "config", "user.email", "contenthash@example.invalid")
        (first / "seed.txt").write_text("same tracked tree\n", encoding="utf-8")
        self.git(first, "add", "seed.txt")
        environment = dict(os.environ)
        environment.update({
            "GIT_AUTHOR_DATE": "2026-08-14T00:00:00Z",
            "GIT_COMMITTER_DATE": "2026-08-14T00:00:00Z",
        })
        self.git(first, "commit", "-q", "-m", "fixture tree", env=environment)
        subprocess.run(
            ["git", "clone", "-q", "--no-hardlinks", str(first), str(second)],
            check=True,
        )
        commit = self.git(first, "rev-parse", "HEAD")
        tree = self.git(first, "rev-parse", "HEAD^{tree}")

        left = copy.deepcopy(self.left)
        right = copy.deepcopy(self.right)
        for document, root in ((left, first), (right, second)):
            document["fixture"] = False
            document["checkout"]["root"] = str(root.resolve())
            document["checkout"]["commit"] = commit
            document["checkout"]["tree"] = tree
        return self.write("production-a.json", left), self.write("production-b.json", right), first

    def test_two_live_clean_git_roots_can_write_digest_bound_evidence(self):
        left, right, _ = self.production_pair()
        evidence = self.root / "version.contenthash.json"
        code, output, error = self.run_main(
            left, right, "--evidence", str(evidence))
        self.assertEqual(0, code, error)
        self.assertIn("version.contenthash PASS", output)
        receipt = json.loads(evidence.read_text(encoding="utf-8"))
        self.assertEqual("version.contenthash", receipt["gate_id"])
        self.assertEqual("pass", receipt["outcome"])
        self.assertEqual(2, len(receipt["emissions"]))
        self.assertEqual(MODULE.sha256_file(left), receipt["emissions"][0]["sha256"])
        self.assertNotEqual(
            receipt["emissions"][0]["checkout_root"],
            receipt["emissions"][1]["checkout_root"],
        )

    def test_live_dirty_root_fails_even_if_emission_claims_clean(self):
        left, right, first = self.production_pair()
        (first / "untracked.txt").write_text("dirty\n", encoding="utf-8")
        code, _, error = self.run_main(left, right)
        self.assertEqual(1, code)
        self.assertIn("checkout is not clean", error)

    def test_missing_emission_is_unavailable(self):
        right = self.write("right.json", self.right)
        code, _, error = self.run_main(
            self.root / "absent.json", right, "--fixture-test-only")
        self.assertEqual(2, code)
        self.assertIn("does not exist", error)


if __name__ == "__main__":
    unittest.main()
