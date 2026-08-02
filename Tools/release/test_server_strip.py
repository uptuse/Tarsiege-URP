#!/usr/bin/env python3
"""Planted tests for the §C1 source/asmdef/ELF release gate."""

from __future__ import annotations

import json
import os
import subprocess
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory


HERE = Path(__file__).resolve().parent
SOURCE_GATE = HERE / "check-server-strip.sh"
ELF_GATE = HERE / "verify-server-elf.sh"

POLICY_HEADER = "rule_id\tkind\tsubject\tvalue\tseverity\tcontract\tnote\n"
BASELINE_HEADER = "rule_id\tsubject\tfile\tmax_count\n"


class StripFixture(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = TemporaryDirectory()
        self.addCleanup(self._tmp.cleanup)
        self.root = Path(self._tmp.name)
        self.assets = self.root / "Assets"
        self.assets.mkdir()
        self.policy = self.root / "policy.tsv"
        self.baseline = self.root / "baseline.tsv"
        self.baseline.write_text(BASELINE_HEADER, encoding="utf-8")
        self._asm("Net", "Net", [])
        self._asm("Simulation", "Simulation", [])
        (self.assets / "Net" / "Use.cs").write_text(
            "public sealed class Use { }\n", encoding="utf-8")
        self._write_policy()

    def _asm(self, directory: str, name: str, refs: list[str]) -> Path:
        folder = self.assets / directory
        folder.mkdir(parents=True, exist_ok=True)
        path = folder / f"{name}.asmdef"
        path.write_text(json.dumps({"name": name, "references": refs}), encoding="utf-8")
        return folder

    def _write_policy(self, symbol: str = r"\bCinemachine[A-Za-z]*\b") -> None:
        rows = [
            "T-REF\tforbidden-ref\tNet\tDirect\tfail\t§C1\tfixture",
            "T-TRN\tforbidden-transitive\tNet\tPresentation\tfail\t§C1\tfixture",
            f"T-SYM\tforbidden-symbol\tNet\t{symbol}\tfail\t§C1\tfixture",
            "T-ELF\telf-forbidden-lib\tserver\tlibGL\tfail\t§C1\tfixture",
        ]
        self.policy.write_text(POLICY_HEADER + "\n".join(rows) + "\n", encoding="utf-8")

    def _plant_three(self) -> None:
        self._asm("Direct", "Direct", [])
        self._asm("Presentation", "Presentation", [])
        self._asm("Bridge", "Bridge", ["Presentation"])
        net = self.assets / "Net" / "Net.asmdef"
        net.write_text(json.dumps({"name": "Net", "references": ["Direct", "Bridge"]}),
                       encoding="utf-8")
        (self.assets / "Net" / "Use.cs").write_text(
            "public sealed class Use { CinemachineCamera Camera; }\n", encoding="utf-8")

    def run_source(self, *args: str) -> subprocess.CompletedProcess[str]:
        env = dict(os.environ, PYTHONDONTWRITEBYTECODE="1")
        return subprocess.run(
            ["/bin/bash", str(SOURCE_GATE), "--root", str(self.root),
             "--policy", str(self.policy), "--baseline", str(self.baseline), *args],
            text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, env=env,
            check=False)

    def test_clean_no_baseline_is_zero_violation_proof(self):
        result = self.run_source("--no-baseline")
        self.assertEqual(result.returncode, 0, result.stdout)
        self.assertIn("ZERO-VIOLATION PROOF", result.stdout)

    def test_three_independent_violations_are_found(self):
        self._plant_three()
        result = self.run_source("--no-baseline")
        self.assertEqual(result.returncode, 1, result.stdout)
        self.assertIn("violations in tree:        3", result.stdout)
        for code in ("T-REF", "T-TRN", "T-SYM"):
            self.assertIn(code, result.stdout)

    def test_missing_default_baseline_cannot_run(self):
        self.baseline.unlink()
        result = self.run_source()
        self.assertEqual(result.returncode, 2, result.stdout)
        self.assertIn("RULE COULD NOT RUN", result.stdout)

    def test_ratchet_pass_is_not_zero_violation_proof(self):
        self._plant_three()
        generated = self.run_source("--write-baseline")
        self.assertEqual(generated.returncode, 0, generated.stdout)
        self.baseline.write_text(generated.stdout, encoding="utf-8")
        result = self.run_source()
        self.assertEqual(result.returncode, 0, result.stdout)
        self.assertIn("RATCHET PASS", result.stdout)
        self.assertIn("NOT ZERO-VIOLATION PROOF: 3", result.stdout)

    def test_new_debt_above_baseline_fails(self):
        self._plant_three()
        generated = self.run_source("--write-baseline")
        self.baseline.write_text(generated.stdout, encoding="utf-8")
        with (self.assets / "Net" / "Use.cs").open("a", encoding="utf-8") as stream:
            stream.write("public sealed class More { CinemachineCamera Camera; }\n")
        result = self.run_source()
        self.assertEqual(result.returncode, 1, result.stdout)
        self.assertIn("1 violation(s) above the baseline", result.stdout)

    def test_malformed_policy_cannot_run(self):
        self.policy.write_text("wrong\theader\n", encoding="utf-8")
        result = self.run_source("--no-baseline")
        self.assertEqual(result.returncode, 2, result.stdout)

    def test_invalid_symbol_regex_cannot_run(self):
        self._write_policy("[")
        result = self.run_source("--no-baseline", "--symbols")
        self.assertEqual(result.returncode, 2, result.stdout)
        self.assertIn("regex will not compile", result.stdout)

    def test_duplicate_assembly_name_cannot_run(self):
        self._asm("Other", "Net", [])
        result = self.run_source("--no-baseline", "--assemblies")
        self.assertEqual(result.returncode, 2, result.stdout)
        self.assertIn("duplicate assembly name", result.stdout)

    def test_unresolved_guid_reference_cannot_run(self):
        net = self.assets / "Net" / "Net.asmdef"
        net.write_text(json.dumps({"name": "Net", "references": ["GUID:missing"]}),
                       encoding="utf-8")
        result = self.run_source("--no-baseline", "--assemblies")
        self.assertEqual(result.returncode, 2, result.stdout)
        self.assertIn("unresolved asmdef GUID", result.stdout)


class ElfFixture(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = TemporaryDirectory()
        self.addCleanup(self._tmp.cleanup)
        self.root = Path(self._tmp.name)
        self.bin = self.root / "server"
        self.bin.write_bytes(b"\x7fELFfixture")
        self.policy = self.root / "policy.tsv"
        self.policy.write_text(
            POLICY_HEADER +
            "T-ELF\telf-forbidden-lib\tserver\tlibGL\tfail\t§C1\tfixture\n",
            encoding="utf-8")
        self.tools = self.root / "bin"
        self.tools.mkdir()

    def _tool(self, name: str, body: str) -> None:
        path = self.tools / name
        path.write_text("#!/bin/sh\n" + body + "\n", encoding="utf-8")
        path.chmod(0o755)

    def run_elf(self, *, linux: bool, forbidden: bool) -> subprocess.CompletedProcess[str]:
        self._tool("uname", "echo Linux" if linux else "echo Darwin")
        self._tool("file", "echo 'ELF 64-bit LSB executable'")
        lib = "libGL.so.1" if forbidden else "libc.so.6"
        self._tool("ldd", f"echo '{lib} => /lib/{lib}'")
        self._tool("readelf", f"echo 'NEEDED Shared library: [{lib}]'")
        env = dict(os.environ, PATH=str(self.tools) + os.pathsep + os.environ.get("PATH", ""))
        return subprocess.run(
            ["/bin/bash", str(ELF_GATE), "--server", str(self.bin),
             "--policy", str(self.policy)], text=True, stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT, env=env, check=False)

    def test_non_linux_host_refuses_even_with_tools(self):
        result = self.run_elf(linux=False, forbidden=False)
        self.assertEqual(result.returncode, 2, result.stdout)
        self.assertIn("not native/Linux release evidence", result.stdout)

    def test_linux_clean_fixture_passes(self):
        result = self.run_elf(linux=True, forbidden=False)
        self.assertEqual(result.returncode, 0, result.stdout)
        self.assertIn("forbidden-library findings: 0", result.stdout)

    def test_linux_forbidden_dependency_fails(self):
        result = self.run_elf(linux=True, forbidden=True)
        self.assertEqual(result.returncode, 1, result.stdout)
        self.assertIn("T-ELF", result.stdout)

    def test_linux_unknown_policy_kind_cannot_run(self):
        self.policy.write_text(
            POLICY_HEADER +
            "T-ELF\tunknown-kind\tserver\tlibGL\tfail\t§C1\tfixture\n" +
            "T-ELF-2\telf-forbidden-lib\tserver\tlibX11\tfail\t§C1\tfixture\n",
            encoding="utf-8")
        result = self.run_elf(linux=True, forbidden=False)
        self.assertEqual(result.returncode, 2, result.stdout)
        self.assertIn("bad kind", result.stdout)


if __name__ == "__main__":
    unittest.main()
