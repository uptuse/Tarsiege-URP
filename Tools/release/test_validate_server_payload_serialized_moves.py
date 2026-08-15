import csv
import importlib.util
import io
from pathlib import Path
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout


SCRIPT = Path(__file__).with_name("validate-server-payload-serialized-moves.py")
SPEC = importlib.util.spec_from_file_location("validate_server_payload_serialized_moves", SCRIPT)
MODULE = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(MODULE)


class ValidateServerPayloadSerializedMovesTests(unittest.TestCase):
    GUID = "0123456789abcdef0123456789abcdef"

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        docs = self.root / "Tools/release/docs"
        docs.mkdir(parents=True)
        self.moves = docs / "server-payload-serialized-moves.tsv"
        self.dependencies = docs / "server-payload-editor-type-dependencies.tsv"
        self.source = "Assets/Scripts/Runtime/Demo.cs"
        self.destination = "Assets/Scripts/Presentation/Demo.cs"
        source = self.root / self.source
        source.parent.mkdir(parents=True)
        source.write_text("class Demo {}\n", encoding="utf-8")
        Path(str(source) + ".meta").write_text(
            f"fileFormatVersion: 2\nguid: {self.GUID}\n", encoding="utf-8")
        self.asset = "Assets/Scenes/Demo.unity"
        asset = self.root / self.asset
        asset.parent.mkdir(parents=True)
        asset.write_text(f"m_Script: {{guid: {self.GUID}}}\n", encoding="utf-8")
        self.editor = "Assets/Scripts/Editor/DemoForge.cs"
        editor = self.root / self.editor
        editor.parent.mkdir(parents=True)
        editor.write_text("class DemoForge { Demo value; }\n", encoding="utf-8")
        self.write_manifests()

    def tearDown(self):
        self.temp.cleanup()

    @staticmethod
    def write_rows(path, columns, rows):
        with path.open("w", encoding="utf-8", newline="") as stream:
            writer = csv.DictWriter(stream, fieldnames=columns, delimiter="\t")
            writer.writeheader()
            writer.writerows(rows)

    def move_row(self):
        return {
            "source_path": self.source,
            "destination_path": self.destination,
            "meta_guid": self.GUID,
            "serialized_reference_assets": self.asset,
        }

    def dependency_row(self):
        return {
            "source_path": self.source,
            "type_name": "Demo",
            "active_editor_sources": self.editor,
            "active_test_sources": "-",
        }

    def write_manifests(self, move_rows=None, dependency_rows=None):
        self.write_rows(
            self.moves, MODULE.MOVE_COLUMNS,
            move_rows if move_rows is not None else [self.move_row()])
        self.write_rows(
            self.dependencies, MODULE.DEPENDENCY_COLUMNS,
            dependency_rows if dependency_rows is not None else [self.dependency_row()])

    def run_main(self):
        stdout, stderr = io.StringIO(), io.StringIO()
        with redirect_stdout(stdout), redirect_stderr(stderr):
            code = MODULE.main([
                "--root", str(self.root), "--moves", str(self.moves),
                "--dependencies", str(self.dependencies),
            ])
        return code, stdout.getvalue(), stderr.getvalue()

    def test_live_guid_and_consumer_pass(self):
        code, output, _ = self.run_main()
        self.assertEqual(0, code)
        self.assertIn("PASS", output)

    def test_guid_drift_fails(self):
        row = self.move_row()
        row["meta_guid"] = "f" * 32
        self.write_manifests([row])
        code, _, error = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("GUID drift", error)

    def test_copy_instead_of_move_fails(self):
        destination = self.root / self.destination
        destination.parent.mkdir(parents=True)
        destination.write_text("class Demo {}\n", encoding="utf-8")
        Path(str(destination) + ".meta").write_text(
            f"guid: {self.GUID}\n", encoding="utf-8")
        code, _, error = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("exactly one source/destination", error)

    def test_editor_literal_old_path_fails(self):
        (self.root / self.editor).write_text(
            f'class DemoForge {{ string p = "{self.source}"; Demo value; }}\n',
            encoding="utf-8")
        code, _, error = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("hardcodes old script path", error)


if __name__ == "__main__":
    unittest.main()
