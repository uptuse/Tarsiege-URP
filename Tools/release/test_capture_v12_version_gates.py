from __future__ import annotations

import importlib.util
import hashlib
import json
import tempfile
import unittest
from pathlib import Path


HERE = Path(__file__).resolve().parent
SPEC = importlib.util.spec_from_file_location(
    "capture_v12_version_gates", HERE / "capture_v12_version_gates.py")
MOD = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(MOD)


class V12VersionReceiptTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        (self.root / "Artifacts/session/v12-promotion/token").mkdir(parents=True)
        (self.root / "Tools/boundary/a2/golden").mkdir(parents=True)
        (self.root / "Tools/wire/schema").mkdir(parents=True)

    def test_rejects_non_digest_token_before_commands(self):
        with self.assertRaisesRegex(MOD.CannotRun, "64 lowercase"):
            MOD.capture(self.root, "token")

    def test_refuses_valid_production_journal_until_finalized(self):
        document = {
            "schema": 1, "operation": "tarsiege-v12-promotion",
            "model": False, "entries": [],
        }
        raw = (json.dumps(document, sort_keys=True) + "\n").encode("utf-8")
        token = hashlib.sha256(raw).hexdigest()
        journal_dir = self.root / "Artifacts/session/v12-promotion" / token
        journal_dir.mkdir(parents=True)
        (journal_dir / "journal.json").write_bytes(raw)
        (journal_dir / "state").write_text("promoted\n", encoding="utf-8")
        with self.assertRaisesRegex(MOD.CannotRun, "expected 'finalized'"):
            MOD.capture(self.root, token)

    def test_history_tail_requires_one_exact_v12_row(self):
        path = self.root / "history.tsv"
        path.write_text("protocol_version\tfingerprint\tnote\n12\tabc\tnote\n",
                        encoding="utf-8")
        MOD.require_history_tail(path, fingerprint="abc", golden=None)
        path.write_text("12\tabc\tnote\n12\tabc\tnote\n", encoding="utf-8")
        with self.assertRaisesRegex(MOD.CannotRun, "exactly one"):
            MOD.require_history_tail(path, fingerprint="abc", golden=None)

    def test_atomic_writer_round_trips(self):
        path = self.root / "evidence/receipt.json"
        MOD.write_atomic(path, {"outcome": "pass"})
        self.assertEqual({"outcome": "pass"}, json.loads(path.read_text()))


if __name__ == "__main__":
    unittest.main()
