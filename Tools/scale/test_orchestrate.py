from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path

import orchestrate
from test_support import fixture_bundle


HERE = Path(__file__).resolve().parent


class OrchestrationTests(unittest.TestCase):
    def arguments(self, root: Path, bundle: dict[str, Path], out: Path) -> list[str]:
        return [
            "scale", "--topology", str(HERE / "topology.tsv"),
            "--condition", "rtt-50-c64",
            "--server", str(bundle["server"]), "--client", str(bundle["client"]),
            "--load-driver", str(bundle["driver"]),
            "--build-attestation", str(bundle["attestation"]),
            "--preregistration", str(bundle["prereg"]),
            "--hardware", str(bundle["hardware"]), "--out", str(out),
            "--fixture-test-only", "--fixture-duration", "1",
            "--fixture-repetitions", "1", "--startup-timeout", "5",
        ]

    def test_64_client_fixture_has_65_traces_and_no_gate_claim(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            bundle = fixture_bundle(root)
            out = root / "scale-fixture"
            self.assertEqual(orchestrate.main(self.arguments(root, bundle, out)), 0)
            matrix = json.loads((out / "matrix.json").read_text(encoding="utf-8"))
            self.assertEqual(matrix["status"], "fixture-only")
            self.assertFalse(matrix["evidence_claim"])
            self.assertEqual(matrix["gate_verdict"], "not-measured")
            self.assertEqual(len(matrix["runs"]), 1)
            run = out / "runs" / "rtt-50-c64-r01"
            self.assertEqual(len(list(run.glob("*.ndjson"))), 65)
            manifest = json.loads((run / "manifest.json").read_text(encoding="utf-8"))
            self.assertFalse(manifest["evidence_claim"])
            self.assertEqual(manifest["gate_verdict"], "not-measured")
            self.assertTrue(all(cell["state"] == "not-measured"
                                for cell in matrix["cells"].values()))

    def test_missing_native_evidence_invalidates_collection(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            bundle = fixture_bundle(root, driver_text="#!/bin/sh\nexit 0\n")
            out = root / "missing-evidence"
            self.assertEqual(orchestrate.main(self.arguments(root, bundle, out)), 2)
            matrix = json.loads((out / "matrix.json").read_text(encoding="utf-8"))
            self.assertEqual(matrix["status"], "invalid")
            self.assertIn("native-evidence.json", matrix["error"])

    def test_fixture_soak_forces_both_wraps_and_runs_drift_without_claim(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            bundle = fixture_bundle(root, compressed_counters=True)
            out = root / "soak-fixture"
            args = self.arguments(root, bundle, out)
            args[0] = "soak"
            condition_index = args.index("--condition") + 1
            args[condition_index] = "soak-64-wrap"
            self.assertEqual(orchestrate.main(args), 0)
            matrix = json.loads((out / "matrix.json").read_text(encoding="utf-8"))
            self.assertEqual(matrix["status"], "fixture-only")
            result = matrix["runs"][0]
            report = json.loads(Path(result["drift_report"]).read_text(encoding="utf-8"))
            self.assertEqual(report["gate_verdict"], "fixture-only")
            self.assertFalse(report["evidence_claim"])
            self.assertEqual(report["cells"]["tick_wrap_count"]["verdict"], "pass")
            self.assertEqual(report["cells"]["sequence_wrap_count"]["verdict"], "pass")

    def test_quiet_capture_uses_distinct_profile_and_topology(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            bundle = fixture_bundle(root)
            out = root / "quiet-fixture"
            args = self.arguments(root, bundle, out)
            args[0] = "capture"
            args[args.index("--condition") + 1] = "quiet-c01"
            self.assertEqual(orchestrate.main(args), 0)
            native = json.loads((out / "runs/quiet-c01-r01/native-evidence.json").read_text())
            self.assertEqual("quiet-v1", native["load_profile"]["id"])
            matrix = json.loads((out / "matrix.json").read_text())
            self.assertEqual(["quiet-c01"], matrix["conditions"])
            self.assertFalse(matrix["evidence_claim"])

    def test_traversal_capture_uses_distinct_profile_and_64_clients(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            bundle = fixture_bundle(root)
            out = root / "traversal-fixture"
            args = self.arguments(root, bundle, out)
            args[0] = "traversal"
            args[args.index("--condition") + 1] = "traversal-c64"
            self.assertEqual(orchestrate.main(args), 0)
            native = json.loads(
                (out / "runs/traversal-c64-r01/native-evidence.json").read_text())
            self.assertEqual("traversal-v1", native["load_profile"]["id"])
            self.assertEqual(64, native["topology"]["client_count"])
            matrix = json.loads((out / "matrix.json").read_text())
            self.assertEqual(["traversal-c64"], matrix["conditions"])
            self.assertFalse(matrix["evidence_claim"])

    def test_attestation_hash_mismatch_fails_before_driver_launch(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            bundle = fixture_bundle(root)
            bundle["server"].write_text("changed after attestation\n", encoding="utf-8")
            bundle["server"].chmod(0o755)
            out = root / "hash-mismatch"
            self.assertEqual(orchestrate.main(self.arguments(root, bundle, out)), 2)
            self.assertFalse(out.exists())

    def test_retention_only_removes_marked_sessions(self):
        with tempfile.TemporaryDirectory() as temporary:
            parent = Path(temporary)
            current = parent / "current"
            current.mkdir()
            (current / orchestrate.SESSION_MARKER).write_text(
                "tarsiege-scale-session-v1\n", encoding="utf-8")
            for name in ("old-a", "old-b", "old-c"):
                path = parent / name
                path.mkdir()
                (path / orchestrate.SESSION_MARKER).write_text(
                    "tarsiege-scale-session-v1\n", encoding="utf-8")
            unrelated = parent / "do-not-touch"
            unrelated.mkdir()
            removed = orchestrate.prune_sessions(parent, current, keep_sessions=2)
            self.assertEqual(len(removed), 2)
            self.assertTrue(unrelated.exists())
            self.assertTrue(current.exists())


if __name__ == "__main__":
    unittest.main()
