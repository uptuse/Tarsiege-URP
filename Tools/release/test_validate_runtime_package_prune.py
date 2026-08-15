import importlib.util
import json
from pathlib import Path
import tempfile
import unittest


SCRIPT = Path(__file__).with_name("validate-runtime-package-prune.py")
SPEC = importlib.util.spec_from_file_location("validate_runtime_package_prune", SCRIPT)
MODULE = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(MODULE)


class ValidateRuntimePackagePruneTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        runtime = self.root / "Assets/Scripts/Runtime"
        presentation = self.root / "Assets/Scripts/Presentation"
        networking = self.root / "Assets/Scripts/Networking"
        runtime.mkdir(parents=True)
        presentation.mkdir(parents=True)
        networking.mkdir(parents=True)
        self.write_asmdef(runtime / "Tarsiege.Runtime.asmdef", MODULE.PRUNE_REFS)
        self.write_asmdef(presentation / "Tarsiege.Presentation.asmdef", MODULE.PRUNE_REFS)
        self.write_asmdef(networking / "Tarsiege.Networking.asmdef", {"Tarsiege.Runtime"})
        (runtime / "CameraThing.cs").write_text(
            "using Unity.Cinemachine; class CameraThing { CinemachineCamera c; }\n",
            encoding="utf-8")
        (runtime / "Caller.cs").write_text(
            "class Caller { CameraThing camera; }\n", encoding="utf-8")
        self.census = self.root / "Tools/release/census.tsv"
        self.census.parent.mkdir(parents=True)
        self.census.write_text(
            "\t".join(MODULE.COLUMNS) + "\n" +
            "Assets/Scripts/Runtime/CameraThing.cs\tCinemachine\tpresentation-move\t"
            "Assets/Scripts/Presentation/CameraThing.cs\tstandalone\tmove\n" +
            "Assets/Scripts/Runtime/Caller.cs\t-\tcore-retarget\t"
            "Assets/Scripts/Runtime/ICameraThing.cs\tcontract-first\tretarget\n",
            encoding="utf-8")

    def tearDown(self):
        self.temp.cleanup()

    @staticmethod
    def write_asmdef(path, references):
        path.write_text(json.dumps({"name": path.stem, "references": sorted(references)}),
                        encoding="utf-8")

    def test_exact_census_passes(self):
        self.assertEqual((2, 1, 1), MODULE.validate(self.root, self.census))

    def test_unclassified_package_symbol_fails(self):
        source = self.root / "Assets/Scripts/Runtime/NewInput.cs"
        source.write_text(
            "using UnityEngine.InputSystem; class NewInput { InputAction action; }\n",
            encoding="utf-8")
        with self.assertRaisesRegex(MODULE.CensusError, "unclassified Runtime package symbols"):
            MODULE.validate(self.root, self.census)

    def test_comment_and_string_tokens_are_not_live_symbols(self):
        source = self.root / "Assets/Scripts/Runtime/RecordedNames.cs"
        source.write_text(
            '// UnityEngine.InputSystem Keyboard.current\n'
            'class RecordedNames { string name = "Unity.Cinemachine.CinemachineCamera"; }\n',
            encoding="utf-8")
        self.assertEqual((2, 1, 1), MODULE.validate(self.root, self.census))

    def test_package_set_drift_fails(self):
        source = self.root / "Assets/Scripts/Runtime/CameraThing.cs"
        source.write_text(
            "using Unity.Cinemachine; using UnityEngine.InputSystem; "
            "class CameraThing { CinemachineCamera c; InputAction a; }\n",
            encoding="utf-8")
        with self.assertRaisesRegex(MODULE.CensusError, "package symbol drift"):
            MODULE.validate(self.root, self.census)

    def test_unclassified_caller_of_moved_type_fails(self):
        source = self.root / "Assets/Scripts/Runtime/AnotherCaller.cs"
        source.write_text("class AnotherCaller { CameraThing c; }\n", encoding="utf-8")
        with self.assertRaisesRegex(MODULE.CensusError, "unclassified Runtime caller"):
            MODULE.validate(self.root, self.census)

    def test_prune_ref_missing_fails(self):
        runtime = self.root / "Assets/Scripts/Runtime/Tarsiege.Runtime.asmdef"
        self.write_asmdef(runtime, MODULE.PRUNE_REFS - {"Unity.InputSystem"})
        with self.assertRaisesRegex(MODULE.CensusError, "preflight package refs drifted"):
            MODULE.validate(self.root, self.census)

    def test_move_target_must_preserve_filename(self):
        text = self.census.read_text(encoding="utf-8")
        self.census.write_text(text.replace(
            "Assets/Scripts/Presentation/CameraThing.cs",
            "Assets/Scripts/Presentation/RenamedCameraThing.cs"), encoding="utf-8")
        with self.assertRaisesRegex(MODULE.CensusError, "filename/GUID seam"):
            MODULE.validate(self.root, self.census)

    def test_evidence_binds_transaction_inputs(self):
        evidence = self.root / "Tools/release/evidence/preflight.json"
        rows, direct, moves = MODULE.validate(self.root, self.census)
        MODULE.write_evidence(evidence, self.root, self.census, rows, direct, moves, "preflight")
        receipt = json.loads(evidence.read_text(encoding="utf-8"))
        self.assertEqual("strip.runtime-prune-preflight", receipt["gate_id"])
        self.assertEqual("transaction-classified-not-pruned", receipt["meaning"])
        self.assertEqual(2, receipt["census_rows"])
        self.assertEqual(MODULE.sha256_file(self.census),
                         receipt["inputs"]["census"]["sha256"])

    def test_clean_transaction_requires_moved_asset_contract_and_pruned_refs(self):
        source = self.root / "Assets/Scripts/Runtime/CameraThing.cs"
        destination = self.root / "Assets/Scripts/Presentation/CameraThing.cs"
        source.replace(destination)
        (self.root / "Assets/Scripts/Runtime/ICameraThing.cs").write_text(
            "interface ICameraThing {}\n", encoding="utf-8")
        self.write_asmdef(
            self.root / "Assets/Scripts/Runtime/Tarsiege.Runtime.asmdef", set())
        self.assertEqual((2, 1, 1),
                         MODULE.validate(self.root, self.census, "clean"))

    def test_clean_transaction_rejects_runtime_package_ref(self):
        source = self.root / "Assets/Scripts/Runtime/CameraThing.cs"
        destination = self.root / "Assets/Scripts/Presentation/CameraThing.cs"
        source.replace(destination)
        (self.root / "Assets/Scripts/Runtime/ICameraThing.cs").write_text(
            "interface ICameraThing {}\n", encoding="utf-8")
        with self.assertRaisesRegex(MODULE.CensusError, "Runtime still owns pruned refs"):
            MODULE.validate(self.root, self.census, "clean")


if __name__ == "__main__":
    unittest.main()
