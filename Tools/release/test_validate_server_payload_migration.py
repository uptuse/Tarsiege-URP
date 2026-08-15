import csv
import importlib.util
import io
from pathlib import Path
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout


SCRIPT = Path(__file__).with_name("validate-server-payload-migration.py")
SPEC = importlib.util.spec_from_file_location("validate_server_payload_migration", SCRIPT)
MODULE = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(MODULE)


class ValidateServerPayloadMigrationTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        docs = self.root / "Tools/release/docs"
        docs.mkdir(parents=True)
        self.attribution = self.root / "Tools/release/server-payload-roots.tsv"
        self.manifest = docs / "server-payload-post-freeze-migration.tsv"
        self.source = "Assets/Scripts/Runtime/Demo.cs"
        self.payload = "UnityEngine.AudioModule.dll"
        self.write_attribution()
        self.write_manifest()

    def tearDown(self):
        self.temp.cleanup()

    def write_rows(self, path, columns, rows):
        with path.open("w", encoding="utf-8", newline="") as stream:
            writer = csv.DictWriter(stream, fieldnames=columns, delimiter="\t")
            writer.writeheader()
            writer.writerows(rows)

    def write_attribution(self, include_second=False):
        rows = [{
            "payload": self.payload,
            "freeze_state": "unpinned",
            "root_kind": "source",
            "owner": "Tarsiege.Runtime",
            "path": self.source,
            "needle": "AudioSource",
            "dependency_chain": "Tarsiege.Runtime->UnityEngine.AudioModule",
        }]
        if include_second:
            rows.append({**rows[0], "path": "Assets/Scripts/Runtime/Second.cs"})
        self.write_rows(self.attribution, MODULE.ATTRIBUTION_COLUMNS, rows)

    def manifest_row(self):
        return {
            "source_path": self.source,
            "freeze_state": "unpinned",
            "migration_kind": "core-contract-extraction",
            "core_destination": self.source,
            "presentation_or_integration_destination":
                "Assets/Scripts/Presentation/DemoPresenter.cs",
            "contract_direction": "Runtime publishes state; Presentation consumes it",
            "expected_payloads": self.payload,
            "prerequisite": "post-freeze-batch",
            "implementation_note": "Move presentation behavior only.",
        }

    def write_manifest(self, rows=None):
        self.write_rows(
            self.manifest, MODULE.MANIFEST_COLUMNS,
            rows if rows is not None else [self.manifest_row()])

    def run_main(self):
        stdout, stderr = io.StringIO(), io.StringIO()
        with redirect_stdout(stdout), redirect_stderr(stderr):
            code = MODULE.main([
                "--root", str(self.root),
                "--attribution", str(self.attribution),
                "--manifest", str(self.manifest),
            ])
        return code, stdout.getvalue(), stderr.getvalue()

    def test_exact_coverage_passes(self):
        code, output, _ = self.run_main()
        self.assertEqual(0, code)
        self.assertIn("PASS", output)

    def test_missing_root_fails(self):
        self.write_attribution(include_second=True)
        code, _, error = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("coverage drift", error)

    def test_payload_drift_fails(self):
        row = self.manifest_row()
        row["expected_payloads"] = "Unity.RenderPipelines.Universal.Runtime.dll"
        self.write_manifest([row])
        code, _, error = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("payload set drift", error)

    def test_presentation_destination_must_be_client_owned(self):
        row = self.manifest_row()
        row["presentation_or_integration_destination"] = self.source
        self.write_manifest([row])
        code, _, error = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("not Presentation-owned", error)


if __name__ == "__main__":
    unittest.main()
