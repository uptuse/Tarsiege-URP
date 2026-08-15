import csv
import importlib.util
import io
from pathlib import Path
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout


SCRIPT = Path(__file__).with_name("validate-server-payload-assembly-dag.py")
SPEC = importlib.util.spec_from_file_location("validate_server_payload_assembly_dag", SCRIPT)
MODULE = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(MODULE)


class ValidateServerPayloadAssemblyDagTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        docs = self.root / "Tools/release/docs"
        docs.mkdir(parents=True)
        self.dag = docs / "server-payload-assembly-dag.tsv"
        self.closure = docs / "server-payload-companion-closure.tsv"
        self.trigger = "Assets/Scripts/Runtime/Trigger.cs"
        self.blocker = "Assets/Scripts/Runtime/Blocker.cs"
        for relative in (self.trigger, self.blocker):
            path = self.root / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text("class Demo {}\n", encoding="utf-8")
        self.write_dag()
        self.write_closure()

    def tearDown(self):
        self.temp.cleanup()

    @staticmethod
    def write_rows(path, columns, rows):
        with path.open("w", encoding="utf-8", newline="") as stream:
            writer = csv.DictWriter(stream, fieldnames=columns, delimiter="\t")
            writer.writeheader()
            writer.writerows(rows)

    def dag_rows(self):
        return [
            {"assembly": "Tarsiege.Simulation", "define_constraints": "-",
             "references": "-", "rationale": "leaf"},
            {"assembly": "Tarsiege.Runtime", "define_constraints": "-",
             "references": "Tarsiege.Simulation", "rationale": "core"},
            {"assembly": "Tarsiege.Presentation", "define_constraints": "!UNITY_SERVER",
             "references": "Tarsiege.Runtime", "rationale": "client"},
        ]

    def write_dag(self, rows=None):
        self.write_rows(self.dag, MODULE.DAG_COLUMNS, rows or self.dag_rows())

    def closure_rows(self):
        base = {
            "trigger_root": self.trigger,
            "compile_blocker_path": self.blocker,
            "symbol": "Demo",
            "required_destination_or_contract": "Assets/Scripts/Presentation/Demo.cs",
            "reason": "direct reference",
        }
        return [
            {**base, "resolution_kind": "additional-move"},
            {**base, "symbol": "IDemo", "resolution_kind": "core-contract",
             "required_destination_or_contract": "Assets/Scripts/Runtime/IDemo.cs"},
        ]

    def write_closure(self, rows=None):
        self.write_rows(self.closure, MODULE.CLOSURE_COLUMNS, rows or self.closure_rows())

    def run_main(self):
        stdout, stderr = io.StringIO(), io.StringIO()
        with redirect_stdout(stdout), redirect_stderr(stderr):
            code = MODULE.main([
                "--root", str(self.root), "--dag", str(self.dag),
                "--closure", str(self.closure),
            ])
        return code, stdout.getvalue(), stderr.getvalue()

    def test_acyclic_inward_graph_passes(self):
        code, output, _ = self.run_main()
        self.assertEqual(0, code)
        self.assertIn("PASS", output)

    def test_cycle_fails(self):
        rows = self.dag_rows()
        rows[0]["references"] = "Tarsiege.Presentation"
        self.write_dag(rows)
        code, _, error = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("core assembly references client", error)

    def test_client_without_server_exclusion_fails(self):
        rows = self.dag_rows()
        rows[2]["define_constraints"] = "-"
        self.write_dag(rows)
        code, _, error = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("not server-excluded", error)

    def test_missing_closure_source_fails(self):
        rows = self.closure_rows()
        rows[0]["compile_blocker_path"] = "Assets/Scripts/Runtime/Missing.cs"
        self.write_closure(rows)
        code, _, error = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("closure source is missing", error)


if __name__ == "__main__":
    unittest.main()
