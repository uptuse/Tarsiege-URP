import importlib.util
import io
from pathlib import Path
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout


SCRIPT = Path(__file__).with_name("parse-build-report.py")
SPEC = importlib.util.spec_from_file_location("parse_build_report", SCRIPT)
MODULE = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(MODULE)


class ParseBuildReportTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.output = self.root / "Builds/Linux64/LetGravityWaitServer"
        self.output.parent.mkdir(parents=True)
        self.output.write_bytes(b"ELF")
        self.managed = self.output.parent / "LetGravityWaitServer_Data/Managed"
        self.managed.mkdir(parents=True)
        (self.managed / "Tarsiege.Runtime.dll").write_bytes(b"runtime")
        self.report = self.root / "Builds/Logs/linux-server-buildreport.tsv"
        self.report.parent.mkdir(parents=True)

    def tearDown(self):
        self.temp.cleanup()

    def write_report(self, modules=(), extra_artifacts=(), result="Succeeded"):
        artifacts = [self.output, self.managed / "Tarsiege.Runtime.dll", *extra_artifacts]
        rows = [
            "schema\ttarsiege.server-build-report.v1",
            f"summary\tresult\t{result}",
            "summary\tplatform\tStandaloneLinux64",
            "summary\tsubtarget\tServer",
            f"summary\toutput_path\t{self.output}",
            "summary\tbuild_guid\tdeadbeef",
            "summary\tstarted_utc\t2026-08-14T00:00:00.0000000Z",
            "summary\tended_utc\t2026-08-14T00:01:00.0000000Z",
            "summary\ttotal_errors\t0",
            "summary\ttotal_warnings\t0",
            "summary\ttotal_size_bytes\t100",
            *(f"module\t{module}" for module in modules),
            "build_file\tManagedLibrary\t7\tTarsiege.Runtime.dll",
        ]
        for path in artifacts:
            rows.append(
                f"artifact\t{path.stat().st_size}\t{path.relative_to(self.output.parent).as_posix()}")
        self.report.write_text("\n".join(rows) + "\n", encoding="utf-8")

    def run_main(self):
        stdout, stderr = io.StringIO(), io.StringIO()
        with redirect_stdout(stdout), redirect_stderr(stderr):
            code = MODULE.main(["--report", str(self.report)])
        return code, stdout.getvalue(), stderr.getvalue()

    def append_prune_provenance(self, names=None):
        names = names or sorted(MODULE.EXPECTED_DELETED_CLOSURE)
        parent = self.output.parent / "LetGravityWaitServer_Data/Managed"
        rows = []
        for name in names:
            path = parent / name
            rows.append(f"emitted_pruned_build_file\tManagedLibrary\t10\t{path}")
        for name in names:
            path = parent / name
            rows.append(
                "pruned_managed_file\tunreachable_closed_component\t" + str(path))
        rows.append(
            "retained_closure_file\tcompatibility_facade\t" +
            str(parent / "UnityEngine.dll"))
        with self.report.open("a", encoding="utf-8") as handle:
            handle.write("\n".join(rows) + "\n")

    def test_clean_complete_report_passes(self):
        self.write_report()
        code, output, _ = self.run_main()
        self.assertEqual(0, code)
        self.assertIn("PASS", output)

    def test_exact_emitted_then_pruned_closure_passes(self):
        self.write_report()
        self.append_prune_provenance()
        code, output, _ = self.run_main()
        self.assertEqual(0, code)
        self.assertIn("emitted then pruned:   6", output)
        self.assertIn("retained facade:       1", output)

    def test_incomplete_prune_provenance_is_unavailable(self):
        self.write_report()
        names = sorted(MODULE.EXPECTED_DELETED_CLOSURE)[:-1]
        self.append_prune_provenance(names)
        code, _, error = self.run_main()
        self.assertEqual(2, code)
        self.assertIn("exact six deleted assemblies", error)

    def test_unproven_missing_build_file_is_unavailable(self):
        self.write_report()
        with self.report.open("a", encoding="utf-8") as handle:
            handle.write("missing_build_file\tManagedLibrary\t10\tmissing.dll\n")
        code, _, error = self.run_main()
        self.assertEqual(2, code)
        self.assertIn("without prune provenance", error)

    def test_audio_module_fails(self):
        self.write_report(modules=("Physics", "Audio"))
        code, output, _ = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("module: Audio", output)

    def test_urp_artifact_fails_even_when_build_file_inventory_omits_it(self):
        urp = self.managed / "Unity.RenderPipelines.Universal.Runtime.dll"
        urp.write_bytes(b"urp")
        self.write_report(extra_artifacts=(urp,))
        code, output, _ = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("Unity.RenderPipelines.Universal.Runtime.dll", output)

    def test_missing_report_is_unavailable(self):
        code, _, error = self.run_main()
        self.assertEqual(2, code)
        self.assertIn("does not exist", error)

    def test_wrong_subtarget_is_unavailable(self):
        self.write_report()
        text = self.report.read_text(encoding="utf-8").replace(
            "summary\tsubtarget\tServer", "summary\tsubtarget\tPlayer")
        self.report.write_text(text, encoding="utf-8")
        code, _, error = self.run_main()
        self.assertEqual(2, code)
        self.assertIn("not Server", error)

    def test_artifact_newer_than_report_is_unavailable(self):
        self.write_report()
        stat = self.report.stat()
        newer = stat.st_mtime_ns + 1_000_000_000
        os_path = self.managed / "Tarsiege.Runtime.dll"
        import os
        os.utime(os_path, ns=(newer, newer))
        code, _, error = self.run_main()
        self.assertEqual(2, code)
        self.assertIn("newer than", error)


if __name__ == "__main__":
    unittest.main()
