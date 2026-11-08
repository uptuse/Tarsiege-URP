import importlib.util
import io
import json
from pathlib import Path
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout


SCRIPT = Path(__file__).with_name("validate-server-payload-roots.py")
SPEC = importlib.util.spec_from_file_location("validate_server_payload_roots", SCRIPT)
MODULE = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(MODULE)


class ValidateServerPayloadRootsTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        release = self.root / "Tools/release"
        release.mkdir(parents=True)
        (release / "parse-build-report.py").write_text(
            Path(__file__).with_name("parse-build-report.py").read_text(encoding="utf-8"),
            encoding="utf-8")
        session = self.root / "Tools/session"
        session.mkdir(parents=True)
        self.pinned = "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs"
        (session / "apply-v11-history.sh").write_text(
            f"PINNED='{self.pinned}'\n", encoding="utf-8")
        pinned_path = self.root / self.pinned
        pinned_path.parent.mkdir(parents=True)
        pinned_path.write_text("PIN_ROOT\n", encoding="utf-8")
        self.unpinned = "Assets/Scripts/Runtime/Tarsiege.Runtime.asmdef"
        unpinned_path = self.root / self.unpinned
        unpinned_path.parent.mkdir(parents=True)
        unpinned_path.write_text("UNPINNED_ROOT\n", encoding="utf-8")

        self.output = self.root / "Builds/Linux64/LetGravityWaitServer"
        self.output.parent.mkdir(parents=True)
        self.output.write_bytes(b"ELF")
        self.managed = self.output.parent / "LetGravityWaitServer_Data/Managed"
        self.managed.mkdir(parents=True)
        self.report = self.root / "Builds/Logs/linux-server-buildreport.tsv"
        self.report.parent.mkdir(parents=True)
        self.attribution = release / "server-payload-roots.tsv"
        self.write_attribution()
        self.write_report(MODULE.EXPECTED_PAYLOADS)

    def tearDown(self):
        self.temp.cleanup()

    def write_attribution(self):
        rows = ["\t".join(MODULE.EXPECTED_COLUMNS)]
        for payload in sorted(MODULE.EXPECTED_PAYLOADS):
            rows.append(
                f"{payload}\tpinned\tsource\tTarsiege.Networking\t{self.pinned}"
                "\tPIN_ROOT\tTarsiege.Networking->payload")
            rows.append(
                f"{payload}\tunpinned\tasmdef\tTarsiege.Runtime\t{self.unpinned}"
                "\tUNPINNED_ROOT\tTarsiege.Runtime->payload")
        self.attribution.write_text("\n".join(rows) + "\n", encoding="utf-8")

    def write_report(self, payloads, total_errors=0):
        runtime = self.managed / "Tarsiege.Runtime.dll"
        runtime.write_bytes(b"runtime")
        artifacts = [self.output, runtime]
        for payload in payloads:
            path = self.managed / payload
            path.write_bytes(payload.encode("utf-8"))
            artifacts.append(path)
        rows = [
            "schema\ttarsiege.server-build-report.v1",
            "summary\tresult\tSucceeded",
            "summary\tplatform\tStandaloneLinux64",
            "summary\tsubtarget\tServer",
            f"summary\toutput_path\t{self.output}",
            "summary\tbuild_guid\treceipt-test",
            "summary\tstarted_utc\t2026-08-14T00:00:00.0000000Z",
            "summary\tended_utc\t2026-08-14T00:01:00.0000000Z",
            f"summary\ttotal_errors\t{total_errors}",
            "summary\ttotal_warnings\t0",
            "summary\ttotal_size_bytes\t100",
            "build_file\tManagedLibrary\t7\tTarsiege.Runtime.dll",
        ]
        for payload in payloads:
            path = self.managed / payload
            rows.append(f"build_file\tManagedLibrary\t{path.stat().st_size}\t{path}")
        for path in artifacts:
            relative = path.relative_to(self.output.parent).as_posix()
            rows.append(f"artifact\t{path.stat().st_size}\t{relative}")
        self.report.write_text("\n".join(rows) + "\n", encoding="utf-8")

    def run_main(self):
        stdout, stderr = io.StringIO(), io.StringIO()
        with redirect_stdout(stdout), redirect_stderr(stderr):
            code = MODULE.main([
                "--root", str(self.root),
                "--report", str(self.report),
                "--attribution", str(self.attribution),
            ])
        return code, stdout.getvalue(), stderr.getvalue()

    def test_exact_report_and_live_roots_pass(self):
        code, output, _ = self.run_main()
        self.assertEqual(0, code)
        self.assertIn("PASS", output)

    def test_clean_report_requires_and_accepts_empty_attribution(self):
        for payload in MODULE.EXPECTED_PAYLOADS:
            (self.managed / payload).unlink(missing_ok=True)
        self.write_report(set())
        self.attribution.write_text(
            "\t".join(MODULE.EXPECTED_COLUMNS) + "\n", encoding="utf-8")
        code, output, _ = self.run_main()
        self.assertEqual(0, code)
        self.assertIn("no forbidden payload remains", output)

    def test_unpinned_only_roots_pass_after_freeze_closure(self):
        lines = self.attribution.read_text(encoding="utf-8").splitlines()
        self.attribution.write_text(
            "\n".join(line for line in lines if "\tpinned\t" not in line) + "\n",
            encoding="utf-8")
        code, output, _ = self.run_main()
        self.assertEqual(0, code)
        self.assertIn("live project-owned roots", output)

    def test_missing_pinned_governance_fails(self):
        (self.root / "Tools/session/apply-v11-history.sh").write_text(
            "PINNED=''\n", encoding="utf-8")
        code, _, error = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("not governed by v11 freeze", error)

    def test_unattributed_forbidden_payload_fails(self):
        payloads = set(MODULE.EXPECTED_PAYLOADS)
        payloads.add("UnityEngine.DSPGraphModule.dll")
        self.write_report(payloads)
        code, _, error = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("differs from receipt", error)

    def test_report_with_build_errors_is_unavailable(self):
        self.write_report(MODULE.EXPECTED_PAYLOADS, total_errors=1)
        code, _, error = self.run_main()
        self.assertEqual(2, code)
        self.assertIn("records build errors", error)

    def test_package_root_resolves_from_locked_package_cache(self):
        package = (
            self.root / "Library/PackageCache/com.unity.demo@abc/Runtime/Demo.asmdef")
        package.parent.mkdir(parents=True)
        package.write_text("PACKAGE_ROOT\n", encoding="utf-8")
        payload = sorted(MODULE.EXPECTED_PAYLOADS)[0]
        with self.attribution.open("a", encoding="utf-8") as stream:
            stream.write(
                f"{payload}\tpackage\tpackage_asmdef\tDemo\t"
                "package:com.unity.demo/Runtime/Demo.asmdef\tPACKAGE_ROOT\tDemo->payload\n")
        code, output, _ = self.run_main()
        self.assertEqual(0, code)
        self.assertIn("PASS", output)

    def test_success_can_write_digest_bound_evidence(self):
        evidence = self.root / "Tools/release/evidence/strip.payload-roots.json"
        stdout, stderr = io.StringIO(), io.StringIO()
        with redirect_stdout(stdout), redirect_stderr(stderr):
            code = MODULE.main([
                "--root", str(self.root),
                "--report", str(self.report),
                "--attribution", str(self.attribution),
                "--evidence", str(evidence),
            ])
        self.assertEqual(0, code)
        receipt = json.loads(evidence.read_text(encoding="utf-8"))
        self.assertEqual("strip.payload-roots", receipt["gate_id"])
        self.assertEqual("remaining-debt-attributed-not-strip-clean", receipt["meaning"])
        self.assertEqual(4, len(receipt["payloads"]))
        self.assertEqual(8, receipt["root_rows"])
        self.assertEqual(MODULE.sha256_file(self.report), receipt["report"]["sha256"])
        self.assertEqual(
            MODULE.sha256_file(self.attribution), receipt["attribution"]["sha256"])


if __name__ == "__main__":
    unittest.main()
