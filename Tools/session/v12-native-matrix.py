#!/usr/bin/env python3
"""Fail-closed native A/A, A/B, B/A, B/B evidence runner for protocol v12.

This tool never builds players and never edits canonical content. The operator supplies
four already-built, content-addressed native artifacts plus proof that Heavy.mass was
restored from the preregistered 130 -> 131 -> 130 negative control.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import os
import platform
import re
import shutil
import signal
import subprocess
import sys
import tarfile
import time
from pathlib import Path
from typing import Any


REPO = Path(__file__).resolve().parents[2]
CASES_PATH = Path(__file__).resolve().parent / "v12/matrix-cases.tsv"
SCHEMA = "tarsiege-v12-native-matrix@1"
CANDIDATE = {
    "protocol_version": 12,
    "a2_fingerprint": "1520346cb6c3708c",
    "e1_fingerprint": "18c56576ac53447d",
    "golden_sha256": "a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98",
}
HEAVY_PATH = "Assets/Resources/Data/Armors/Heavy.asset"
HEAVY_MUTATION = f"{HEAVY_PATH}: mass 130 -> 131"
HEX64 = re.compile(r"^[0-9a-f]{64}$")
HEX68 = re.compile(r"^[0-9a-f]{68}$")
HEX32 = re.compile(r"^[0-9a-f]{32}$")


class Refusal(RuntimeError):
    pass


def approval_payload_hex(content_hash: str) -> str:
    """Return header + four per-word little-endian ContentHash256 values."""
    if not HEX64.fullmatch(content_hash):
        raise Refusal("content hash must be exactly 64 lowercase hex digits")
    words = (content_hash[offset:offset + 16] for offset in range(0, 64, 16))
    return "0c00" + "".join(bytes.fromhex(word)[::-1].hex() for word in words)


def require_linux_amd64_host() -> None:
    if sys.platform != "linux" or platform.machine().lower() not in ("x86_64", "amd64"):
        raise Refusal("native matrix execution requires a linux/amd64 host")


HEADLESS_VIDEO_DRIVER = "dummy"


def client_environment() -> dict[str, str]:
    """The environment a Linux client must have to survive its own startup.

    Unity 6000.5.3f1's Linux player crashes during startup when no window backend is
    selected: it calls strcasecmp on the backend name it did not get. gdb puts the fault at
    `__strcasecmp_l_avx2` directly under `PlayerMain` inside UnityPlayer.so, and one log
    line tracks it exactly across every probe variant of runs 31895559409/31895796527 —

        "Selected window backend: (null)"   bare / -role / SDL_VIDEODRIVER=offscreen -> 139
        "Selected window backend: dummy"    SDL_VIDEODRIVER=dummy                    ->  64
        "Selected window backend: x11"      under Xvfb                               ->  64

    Naming ANY backend avoids it. `dummy` is the one to name: it needs no display server,
    and it leaves `-nographics` in force, so the client still reports `Forcing GfxDevice:
    Null` and renders nothing. Xvfb also worked but paid for a real llvmpipe context per
    client, which does not scale to E5's 64-client fleet.

    This is an engine defect, not a project one — no project C# reaches that code path.
    """
    return {**os.environ, "SDL_VIDEODRIVER": HEADLESS_VIDEO_DRIVER}


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for block in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def exact_keys(value: dict[str, Any], expected: set[str], label: str) -> None:
    actual = set(value)
    if actual != expected:
        raise Refusal(
            f"{label} keys moved: missing={sorted(expected - actual)} "
            f"unexpected={sorted(actual - expected)}"
        )


def require_object(value: Any, label: str) -> dict[str, Any]:
    if not isinstance(value, dict):
        raise Refusal(f"{label} must be an object")
    return value


def require_hex(value: Any, pattern: re.Pattern[str], label: str) -> str:
    text = str(value)
    if not pattern.fullmatch(text):
        raise Refusal(f"{label} has the wrong lowercase-hex width")
    return text


def require_regular(path: Path, label: str, executable: bool = False) -> None:
    if not path.is_absolute():
        raise Refusal(f"{label} must be absolute")
    if path.is_symlink() or not path.is_file():
        raise Refusal(f"{label} must be a regular non-symlink file: {path}")
    if executable and not os.access(path, os.X_OK):
        raise Refusal(f"{label} is not executable: {path}")


def validate_linux_amd64_elf(path: Path, label: str) -> None:
    header = path.read_bytes()[:64]
    if len(header) < 20 or header[:4] != b"\x7fELF":
        raise Refusal(f"{label} is not an ELF executable")
    if header[4] != 2 or header[5] != 1:
        raise Refusal(f"{label} is not ELF64 little-endian")
    if int.from_bytes(header[18:20], "little") != 62:
        raise Refusal(f"{label} is not linux/amd64 (ELF e_machine x86-64)")


def validate_archive(
    path: Path, member_name: str, executable_sha: str, label: str
) -> None:
    if Path(member_name).is_absolute() or ".." in Path(member_name).parts:
        raise Refusal(f"{label}.artifact_executable_member is unsafe")
    try:
        with tarfile.open(path, "r:*") as archive:
            members = archive.getmembers()
            names = [member.name for member in members]
            if len(names) != len(set(names)):
                raise Refusal(f"{label} archive has duplicate member names")
            if any(
                Path(name).is_absolute() or ".." in Path(name).parts for name in names
            ):
                raise Refusal(f"{label} archive has an unsafe member path")
            if any(not member.isfile() and not member.isdir() for member in members):
                raise Refusal(f"{label} archive contains links or special files")
            regular = [member for member in members if member.isfile()]
            if len(regular) < 2:
                raise Refusal(f"{label} archive is not a whole native build")
            matches = [member for member in regular if member.name == member_name]
            if len(matches) != 1:
                raise Refusal(f"{label} archive does not contain its exact executable member")
            stream = archive.extractfile(matches[0])
            if stream is None:
                raise Refusal(f"{label} archive executable member is unreadable")
            digest = hashlib.sha256(stream.read()).hexdigest()
            if digest != executable_sha:
                raise Refusal(f"{label} archive executable digest mismatch")
    except (OSError, tarfile.TarError) as exc:
        raise Refusal(f"{label} artifact archive is unreadable: {exc}") from exc


def validate_build_report(
    path: Path, executable: Path, target: str, build_guid: str, label: str
) -> None:
    summary: dict[str, str] = {}
    schema = None
    artifacts: list[tuple[int, str]] = []
    for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        cells = line.split("\t")
        if len(cells) == 2 and cells[0] == "schema":
            if schema is not None:
                raise Refusal(f"{label} has duplicate schema rows")
            schema = cells[1]
        elif len(cells) == 3 and cells[0] == "summary":
            if cells[1] in summary:
                raise Refusal(f"{label} has duplicate summary key {cells[1]}")
            summary[cells[1]] = cells[2]
        elif len(cells) == 3 and cells[0] == "artifact":
            try:
                artifacts.append((int(cells[1]), cells[2]))
            except ValueError as exc:
                raise Refusal(f"{label}:{number}: invalid artifact size") from exc
    expected_schema = (
        "tarsiege.server-build-report.v1"
        if target == "server"
        else "tarsiege.client-build-report.v1"
    )
    if schema != expected_schema:
        raise Refusal(f"{label} schema must be {expected_schema}")
    required_summary = {
        "result", "platform", "subtarget", "output_path", "build_guid",
        "started_utc", "ended_utc", "total_errors", "total_warnings",
        "total_size_bytes",
    }
    if set(summary) != required_summary:
        raise Refusal(f"{label} BuildReport summary fields are not closed")
    expected_subtarget = "Server" if target == "server" else "Player"
    if (
        summary.get("result") != "Succeeded"
        or summary.get("platform") != "StandaloneLinux64"
        or summary.get("subtarget") != expected_subtarget
        or summary.get("total_errors") != "0"
    ):
        raise Refusal(f"{label} is not a successful error-free Linux {target} build")
    if summary.get("build_guid") != build_guid:
        raise Refusal(f"{label} BuildReport GUID disagrees with the artifact manifest")
    reported_output = Path(summary.get("output_path", ""))
    if not reported_output.is_absolute() or reported_output.resolve() != executable.resolve():
        raise Refusal(f"{label} does not bind the launched executable")
    output_root = executable.parent.resolve()
    executable_relative = executable.resolve().relative_to(output_root).as_posix()
    artifact_paths: set[str] = set()
    for size, relative in artifacts:
        if relative in artifact_paths or size <= 0:
            raise Refusal(f"{label} has duplicate or empty artifact inventory rows")
        artifact_paths.add(relative)
        unresolved = output_root / relative
        if unresolved.is_symlink():
            raise Refusal(f"{label} artifact inventory contains a symlink")
        candidate = unresolved.resolve()
        try:
            candidate.relative_to(output_root)
        except ValueError as exc:
            raise Refusal(f"{label} artifact inventory escapes its output root") from exc
        if not candidate.is_file() or candidate.stat().st_size != size:
            raise Refusal(f"{label} artifact inventory disagrees with the live build")
        if candidate.stat().st_mtime_ns > path.stat().st_mtime_ns:
            raise Refusal(f"{label} artifact is newer than its BuildReport")
    if artifacts.count((executable.stat().st_size, executable_relative)) != 1:
        raise Refusal(f"{label} artifact inventory does not bind the launched executable")
    if target == "server":
        parser = REPO / "Tools/release/parse-build-report.py"
        require_regular(parser, "server BuildReport parser")
        try:
            checked = subprocess.run(
                [sys.executable, str(parser), "--report", str(path)],
                cwd=REPO,
                check=False,
                capture_output=True,
                text=True,
                timeout=60,
            )
        except (OSError, subprocess.TimeoutExpired) as exc:
            raise Refusal(f"{label} parser could not run: {exc}") from exc
        if checked.returncode != 0 or "PASS" not in checked.stdout:
            raise Refusal(f"{label} failed the adopted server BuildReport parser")


def validate_artifact(
    value: Any, label: str, target: str, verify_files: bool
) -> dict[str, str]:
    artifact = require_object(value, label)
    exact_keys(
        artifact,
        {
            "path", "sha256", "build_guid", "artifact_path", "artifact_sha256",
            "artifact_executable_member", "build_report_path", "build_report_sha256",
        },
        label,
    )
    result = {key: str(artifact[key]) for key in artifact}
    require_hex(result["sha256"], HEX64, f"{label}.sha256")
    require_hex(
        result["build_report_sha256"], HEX64, f"{label}.build_report_sha256"
    )
    require_hex(result["artifact_sha256"], HEX64, f"{label}.artifact_sha256")
    require_hex(result["build_guid"], HEX32, f"{label}.build_guid")
    executable = Path(result["path"])
    archive = Path(result["artifact_path"])
    report = Path(result["build_report_path"])
    if not executable.is_absolute() or not archive.is_absolute() or not report.is_absolute():
        raise Refusal(f"{label} paths must be absolute")
    if verify_files:
        require_regular(executable, f"{label}.path", executable=True)
        require_regular(archive, f"{label}.artifact_path")
        require_regular(report, f"{label}.build_report_path")
        if sha256_file(executable) != result["sha256"]:
            raise Refusal(f"{label} executable digest mismatch")
        validate_linux_amd64_elf(executable, f"{label}.path")
        if sha256_file(archive) != result["artifact_sha256"]:
            raise Refusal(f"{label} whole-build artifact digest mismatch")
        validate_archive(
            archive, result["artifact_executable_member"], result["sha256"], label
        )
        if sha256_file(report) != result["build_report_sha256"]:
            raise Refusal(f"{label} build-report digest mismatch")
        validate_build_report(report, executable, target, result["build_guid"], label)
    return result


def load_cases(path: Path = CASES_PATH) -> list[dict[str, str]]:
    rows = path.read_text(encoding="utf-8").splitlines()
    expected_header = [
        "case_id",
        "server_build",
        "incumbent_build",
        "first_client_build",
        "expect_first",
        "recovery_client_build",
        "expect_recovery",
    ]
    if not rows or rows[0].split("\t") != expected_header:
        raise Refusal("matrix-cases.tsv header moved")
    cases = []
    for number, row in enumerate(rows[1:], 2):
        cells = row.split("\t")
        if len(cells) != len(expected_header):
            raise Refusal(f"matrix-cases.tsv:{number}: wrong column count")
        cases.append(dict(zip(expected_header, cells, strict=True)))
    expected = [
        ("AA", "A", "A", "A", "approved", "-", "-"),
        ("AB", "A", "A", "B", "content_hash_mismatch", "A", "approved"),
        ("BA", "B", "B", "A", "content_hash_mismatch", "B", "approved"),
        ("BB", "B", "B", "B", "approved", "-", "-"),
    ]
    if [tuple(case[key] for key in expected_header) for case in cases] != expected:
        raise Refusal("matrix is not the exact A/A, A/B, B/A, B/B contract")
    return cases


def require_live_v12(repo: Path) -> None:
    primitives = repo / "Assets/Scripts/Simulation/SimulationPrimitives.cs"
    gate = repo / "Assets/Scripts/Networking/Bootstrap/ConnectionApprovalGate.cs"
    reasons = repo / "Tools/boundary/a2/reason-codes.tsv"
    a2_history = repo / "Tools/boundary/a2/protocol-history.tsv"
    e1_history = repo / "Tools/wire/schema/registry-history.tsv"
    a2_tool = repo / "Tools/check-simulation-boundary.sh"
    e1_tool = repo / "Tools/wire/schema.py"
    for path in (primitives, gate, reasons, a2_history, e1_history):
        if path.is_symlink() or not path.is_file():
            raise Refusal(f"live-v12 prerequisite missing or symlinked: {path}")
    if not re.search(r"public const ushort Version\s*=\s*12\s*;", primitives.read_text()):
        raise Refusal("live protocol is not finalized v12")
    gate_text = gate.read_text(encoding="utf-8")
    literal_payload = re.search(
        r"public const int PayloadBytes\s*=\s*34\s*;", gate_text
    )
    derived_payload = (
        re.search(r"public const int HashOffset\s*=\s*2\s*;", gate_text)
        and re.search(
            r"public const int PayloadBytes\s*=\s*HashOffset\s*\+\s*32\s*;",
            gate_text,
        )
    )
    if not literal_payload and not derived_payload:
        raise Refusal("live approval payload is not the sole 34-byte production path")
    emitted = [
        row for row in reasons.read_text(encoding="utf-8").splitlines()
        if row.startswith("content_hash_mismatch\t")
    ]
    if len(emitted) != 1 or "\temitted\tconnection_approval_rejected\t" not in emitted[0]:
        raise Refusal("content_hash_mismatch is not exactly one emitted reason row")
    protocol_rows = [
        row for row in a2_history.read_text(encoding="utf-8").splitlines()
        if row.startswith("12\t")
    ]
    if (
        len(protocol_rows) != 1
        or not protocol_rows[0].startswith(
            "12\t1520346cb6c3708c\t"
            "a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98\t"
        )
    ):
        raise Refusal("live v12 A2/golden history tuple is not exact")
    registry_rows = [
        row for row in e1_history.read_text(encoding="utf-8").splitlines()
        if row.startswith("12\t")
    ]
    if len(registry_rows) != 1 or not registry_rows[0].startswith(
        "12\t18c56576ac53447d\t"
    ):
        raise Refusal("live v12 E1 history tuple is not exact")

    require_regular(a2_tool, "A2 fingerprint tool", executable=True)
    require_regular(e1_tool, "E1 fingerprint tool")
    try:
        a2_run = subprocess.run(
            [str(a2_tool), "--root", str(repo), "--print-fingerprint"],
            cwd=repo,
            check=False,
            capture_output=True,
            text=True,
            timeout=60,
        )
        e1_run = subprocess.run(
            [sys.executable, str(e1_tool), "--root", str(repo), "--print-fingerprint"],
            cwd=repo,
            check=False,
            capture_output=True,
            text=True,
            timeout=60,
        )
    except (OSError, subprocess.TimeoutExpired) as exc:
        raise Refusal(f"could not derive live v12 fingerprints: {exc}") from exc
    if a2_run.returncode != 0 or e1_run.returncode != 0:
        raise Refusal(
            "live v12 fingerprint derivation failed: "
            f"A2={a2_run.returncode} E1={e1_run.returncode}"
        )
    a2_lines = {}
    for line in a2_run.stdout.splitlines():
        cells = line.split("\t")
        if len(cells) != 2 or cells[0] in a2_lines:
            raise Refusal("A2 fingerprint output schema moved")
        a2_lines[cells[0]] = cells[1]
    if a2_lines != {
        "protocol_version": "12",
        "surface_fingerprint": CANDIDATE["a2_fingerprint"],
        "golden_sha256": CANDIDATE["golden_sha256"],
    }:
        raise Refusal("derived live A2/golden tuple moved from the candidate")
    if e1_run.stdout.strip() != CANDIDATE["e1_fingerprint"]:
        raise Refusal("derived live E1 fingerprint moved from the candidate")


def validate_restoration(
    negative: dict[str, Any], builds: dict[str, Any], repo: Path, verify_repo: bool
) -> dict[str, Any]:
    exact_keys(
        negative,
        {
            "asset_path",
            "baseline_mass",
            "mutant_mass",
            "restored_mass",
            "baseline_asset_sha256",
            "mutant_asset_sha256",
            "restored_asset_sha256",
            "restored_content_hash",
            "restored_payload_hex",
        },
        "negative_control",
    )
    if negative["asset_path"] != HEAVY_PATH:
        raise Refusal("negative control is not the exact Heavy.asset path")
    if (
        negative["baseline_mass"],
        negative["mutant_mass"],
        negative["restored_mass"],
    ) != (130, 131, 130):
        raise Refusal("negative control is not exactly Heavy.mass 130 -> 131 -> 130")
    baseline_sha = require_hex(
        negative["baseline_asset_sha256"], HEX64, "baseline Heavy.asset SHA"
    )
    mutant_sha = require_hex(
        negative["mutant_asset_sha256"], HEX64, "mutant Heavy.asset SHA"
    )
    restored_sha = require_hex(
        negative["restored_asset_sha256"], HEX64, "restored Heavy.asset SHA"
    )
    if baseline_sha != restored_sha or mutant_sha in (baseline_sha, restored_sha):
        raise Refusal("Heavy.asset restoration digests do not prove A -> B -> A")
    if negative["restored_content_hash"] != builds["A"]["content_hash"]:
        raise Refusal("restored content hash does not equal build A")
    if negative["restored_payload_hex"] != builds["A"]["payload_hex"]:
        raise Refusal("restored payload does not equal build A")
    if verify_repo:
        heavy = repo / HEAVY_PATH
        require_regular(heavy, "restored Heavy.asset")
        try:
            heavy.resolve().relative_to(repo.resolve())
        except ValueError as exc:
            raise Refusal("restored Heavy.asset escapes the repository") from exc
        if sha256_file(heavy) != restored_sha:
            raise Refusal("live Heavy.asset does not equal the recorded restored preimage")
        masses = re.findall(
            r"^\s*mass:\s*(-?\d+)\s*$", heavy.read_text(encoding="utf-8"), re.MULTILINE
        )
        if masses != ["130"]:
            raise Refusal("live Heavy.asset is not exactly restored mass 130")
    return dict(negative)


def load_manifest(
    path: Path,
    repo: Path = REPO,
    *,
    verify_files: bool = True,
    require_live: bool = True,
) -> dict[str, Any]:
    if path.is_symlink() or not path.is_file():
        raise Refusal(f"manifest must be a regular non-symlink file: {path}")
    try:
        manifest = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        raise Refusal(f"manifest unreadable: {exc}") from exc
    manifest = require_object(manifest, "manifest")
    exact_keys(manifest, {"schema", "candidate", "negative_control", "builds"}, "manifest")
    if manifest["schema"] != SCHEMA:
        raise Refusal(f"manifest schema must be {SCHEMA}")
    candidate = require_object(manifest["candidate"], "candidate")
    if candidate != CANDIDATE:
        raise Refusal("candidate tuple moved from the exact reviewed v12 values")
    builds_value = require_object(manifest["builds"], "builds")
    if set(builds_value) != {"A", "B"}:
        raise Refusal("manifest must contain exactly build families A and B")
    builds: dict[str, dict[str, Any]] = {}
    for family in ("A", "B"):
        build = require_object(builds_value[family], f"builds.{family}")
        exact_keys(
            build,
            {
                "manifest_format_version", "manifest_entry_count", "content_hash",
                "payload_hex", "mutation", "provenance", "server", "client",
            },
            f"builds.{family}",
        )
        content_hash = require_hex(
            build["content_hash"], HEX64, f"builds.{family}.content_hash"
        )
        payload = require_hex(build["payload_hex"], HEX68, f"builds.{family}.payload_hex")
        if payload != approval_payload_hex(content_hash):
            raise Refusal(
                f"builds.{family}.payload_hex is not the v12 header plus its exact "
                "four little-endian hash words"
            )
        expected_mutation = "none" if family == "A" else HEAVY_MUTATION
        if build["mutation"] != expected_mutation:
            raise Refusal(f"builds.{family}.mutation moved")
        if not isinstance(build["provenance"], str) or not build["provenance"].strip():
            raise Refusal(f"builds.{family}.provenance is empty")
        builds[family] = {
            "family_id": "v12-" + content_hash,
            "manifest_format_version": build["manifest_format_version"],
            "manifest_entry_count": build["manifest_entry_count"],
            "content_hash": content_hash,
            "payload_hex": payload,
            "mutation": build["mutation"],
            "provenance": build["provenance"],
            "server": validate_artifact(
                build["server"], f"builds.{family}.server", "server", verify_files
            ),
            "client": validate_artifact(
                build["client"], f"builds.{family}.client", "client", verify_files
            ),
        }
        if build["manifest_format_version"] != 1:
            raise Refusal(f"builds.{family}.manifest_format_version must be 1")
        if (
            isinstance(build["manifest_entry_count"], bool)
            or not isinstance(build["manifest_entry_count"], int)
            or build["manifest_entry_count"] <= 0
        ):
            raise Refusal(f"builds.{family}.manifest_entry_count must be positive")
    build_guids = {
        builds[family][target]["build_guid"]
        for family in ("A", "B") for target in ("server", "client")
    }
    if len(build_guids) != 4:
        raise Refusal("all four target BuildReport GUIDs must be distinct")
    if builds["A"]["content_hash"] == builds["B"]["content_hash"]:
        raise Refusal("A and B content hashes must differ")
    if builds["A"]["payload_hex"] == builds["B"]["payload_hex"]:
        raise Refusal("A and B payloads must differ")
    negative = validate_restoration(
        require_object(manifest["negative_control"], "negative_control"),
        builds,
        repo,
        verify_repo=verify_files,
    )
    if require_live:
        require_live_v12(repo)
    return {
        "schema": SCHEMA,
        "candidate": dict(CANDIDATE),
        "negative_control": negative,
        "builds": builds,
    }


def commands(
    manifest: dict[str, Any], case: dict[str, str], out: Path, port: int, seconds: int
) -> dict[str, Any]:
    builds = manifest["builds"]
    case_out = out / case["case_id"]

    def client(label: str, family: str, lifetime: int) -> list[str]:
        # -nographics is correct and stays. What the Linux player cannot survive is having
        # no NAMED window backend, which is a different thing: it strcasecmps the backend
        # name it did not get. client_environment() names `dummy`, so the client is fully
        # headless (Forcing GfxDevice: Null, no display server, nothing rendered) AND does
        # not crash. Every client Popen must use that environment.
        return [
            builds[family]["client"]["path"],
            "-batchmode",
            "-nographics",
            "-role=client",
            "-address=127.0.0.1",
            f"-port={port}",
            f"-tracePath={case_out / (label + '.ndjson')}",
            f"-autoQuitSeconds={lifetime}",
            "-logFile",
            str(case_out / (label + ".log")),
        ]

    server = [
        builds[case["server_build"]]["server"]["path"],
        "-batchmode",
        "-nographics",
        "-role=server",
        "-address=127.0.0.1",
        "-listen=0.0.0.0",
        f"-port={port}",
        f"-tracePath={case_out / 'server.ndjson'}",
        f"-autoQuitSeconds={seconds * 3 + 25}",
        "-logFile",
        str(case_out / "server.log"),
    ]
    recovery = None
    if case["recovery_client_build"] != "-":
        recovery = client("recovery-client", case["recovery_client_build"], seconds)
    return {
        "case": dict(case),
        "bindings": {
            family: {
                "family_id": build["family_id"],
                "manifest_format_version": build["manifest_format_version"],
                "manifest_entry_count": build["manifest_entry_count"],
                "content_hash": build["content_hash"],
                "payload_hex": build["payload_hex"],
                "server_build_guid": build["server"]["build_guid"],
                "server_executable_sha256": build["server"]["sha256"],
                "client_build_guid": build["client"]["build_guid"],
                "client_executable_sha256": build["client"]["sha256"],
            }
            for family, build in builds.items()
        },
        "out": str(case_out),
        "server": server,
        "incumbent": client(
            "incumbent-client", case["incumbent_build"], seconds * 3 + 20
        ),
        "first": client("first-client", case["first_client_build"], seconds),
        "recovery": recovery,
    }


def read_events(path: Path) -> list[dict[str, Any]]:
    if path.is_symlink() or not path.is_file() or path.stat().st_size == 0:
        raise Refusal(f"missing, empty, or symlinked trace: {path}")
    events = []
    for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        try:
            event = json.loads(line)
        except json.JSONDecodeError as exc:
            raise Refusal(f"{path}:{number}: invalid NDJSON: {exc}") from exc
        if not isinstance(event, dict) or not isinstance(event.get("ev"), str):
            raise Refusal(f"{path}:{number}: invalid trace event")
        timestamp = event.get("t")
        if (
            isinstance(timestamp, bool)
            or not isinstance(timestamp, (int, float))
            or not math.isfinite(float(timestamp))
            or timestamp < 0
        ):
            raise Refusal(f"{path}:{number}: invalid event timestamp")
        events.append(event)
    return events


def describe_exit(status: int) -> str:
    """Render a Popen returncode, naming the signal when one killed the process.

    A native player that dies on SIGSEGV reports -11, and "-11" alone reads like an
    ordinary nonzero exit. Naming it is the difference between "the client crashed"
    and a refusal that points at whatever event failed to arrive because of it.
    """
    if status < 0:
        number = -status
        try:
            name = signal.Signals(number).name
        except ValueError:
            name = "unknown signal"
        return f"{status} ({name})"
    return str(status)


def wait_for_event_count(
    path: Path,
    name: str,
    count: int,
    process: subprocess.Popen[Any],
    timeout: int,
    watch: dict[str, subprocess.Popen[Any] | None] | None = None,
) -> None:
    """Block until `path` holds `count` occurrences of event `name`.

    `watch` names the other processes whose death makes the wait pointless — a client
    that segfaults during scene load never connects, so no server event it was supposed
    to trigger can ever arrive. Refusing by the true cause matters more than it sounds:
    run 31881381094 waited out its full budget and refused with "timed out waiting for
    late_join_activated count 1" while the incumbent client had been dead for 47 seconds,
    which read as a D-7 admission bug and was a client crash.
    """
    deadline = time.monotonic() + timeout
    needle = f'"ev":"{name}"'
    while time.monotonic() < deadline:
        if path.is_file():
            text = path.read_text(encoding="utf-8", errors="replace").replace(" ", "")
            if text.count(needle) >= count:
                return
        if process.poll() is not None:
            raise Refusal(
                f"process exited before {name} count {count}: "
                f"{describe_exit(process.returncode)}"
            )
        for label, watched in (watch or {}).items():
            if watched is not None and watched.poll() is not None:
                raise Refusal(
                    f"{label} exited before {name} count {count}: "
                    f"{describe_exit(watched.returncode)}"
                )
        time.sleep(0.2)
    raise Refusal(f"timed out waiting for {name} count {count}")


def wait_for_exit(
    process: subprocess.Popen[Any], label: str, timeout: int, expectation: str
) -> int:
    """Wait for a player to exit, refusing by WHICH player and what it owed.

    `subprocess.TimeoutExpired` caught at the top of a case says only "process timed out",
    which names neither the process nor what it was supposed to do. Run 31883724866 spent
    its AB case that way: the refused client had already recorded its rejection and torn
    down its session, then idled forever because NetworkTraceRecorder.Update returns early
    once `_ended` is set and never reaches the auto-quit branch. The refusal should say so.
    """
    try:
        return process.wait(timeout=timeout)
    except subprocess.TimeoutExpired as exc:
        raise Refusal(
            f"{label} did not exit within {timeout}s; {expectation}"
        ) from exc


def wait_for_server_quiet(
    path: Path, process: subprocess.Popen[Any], quiet_ticks: int, timeout: int
) -> dict[str, int]:
    """Let the server reach steady state before any client is launched.

    E8's ladder is a ZERO-TOLERANCE gate and that is deliberate: shed at 1 overrun tick,
    refuse admissions at 2, abort at 3, with healthy ticks never decaying the count
    (`ProductionBudgetIsShortestNonCollapsedZeroToleranceLadder`,
    `HealthyTicksDoNotSpendBudget_AndDegradationLatches`). Nothing here may soften it.

    What this fixes is WHEN the budget starts being spent. `server_started` is emitted while
    the scene is still loading, and the load hitch lands a tick or two later — so the match's
    overrun budget was being spent before any match existed. In run 31896113150 the server
    overran twice 1 ms apart at t≈2.45s, latched into AdmissionsRefused, and refused the
    incumbent 5.8s later, long after the transient. A real deployment comes up, settles, and
    then takes players; the matrix now does the same.

    This does NOT weaken the gate. Overruns during the case still escalate and still refuse —
    the case simply stops charging scene-load hitches to the match, which is what E8's own
    "an overloaded server enters a death spiral" (§C) is about.
    """
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if process.poll() is not None:
            raise Refusal(
                f"server exited before reaching steady state: "
                f"{describe_exit(process.returncode)}"
            )
        # Counted by POSITION in the trace, not by change between polls: a single read that
        # happens to see an overrun and the ticks after it must reach the same answer as two
        # reads that saw them separately, or the result depends on poll timing.
        overruns = 0
        since = 0
        if path.is_file():
            for line in path.read_text(encoding="utf-8", errors="replace").splitlines():
                compact = line.replace(" ", "")
                if '"ev":"tick_overrun"' in compact:
                    overruns += 1
                    since = 0
                elif '"ev":"tick"' in compact:
                    since += 1
        if since >= quiet_ticks:
            return {"quiet_ticks": since, "startup_overruns": overruns}
        time.sleep(0.2)
    raise Refusal(
        f"server never produced {quiet_ticks} consecutive ticks without an overrun; "
        "this host cannot sustain the authoritative tick rate"
    )


def stop(process: subprocess.Popen[Any] | None) -> int | None:
    if process is None:
        return None
    status = process.poll()
    if status is not None:
        return status
    process.terminate()
    try:
        return process.wait(timeout=3)
    except subprocess.TimeoutExpired:
        process.kill()
        return process.wait(timeout=3)


def tick_distance(candidate: int, baseline: int) -> int:
    """Signed 32-bit wrap distance — the exact shape of TickMath.Distance."""
    return ((candidate - baseline + 0x80000000) & 0xFFFFFFFF) - 0x80000000


def require_full_baseline_truth(path: Path, label: str) -> dict[str, int]:
    """Prove the truth client received a current full remote baseline and applied it.

    THE APPLY TICK IS NOT THE RECEIVE TICK, and demanding equality was a measurement
    defect, not a strictness. The two fields are different quantities in the production
    code: `baseline_received.tick` is the message's `AuthoritativeTick`
    (NetworkPlayerOwnership.BaselineFullRpc), while `baseline_applied.tick` is the stored
    snapshot's `LastStateTick` (BaselineApplySystem.Apply). EntityBaselineStore stages a
    full with `LastStateTick = AuthoritativeTick`, then every delta merged before the apply
    system next runs advances `LastStateTick` while leaving `FullBaselineTick` alone.

    Run 31882877373 shows exactly that: the truth client's full arrives at tick 1582, eight
    deltas (1584..1598) stage within the next 7 ms, and the apply reports 1598 — correctly
    flagged full, carrying strictly MORE current state than the full alone. Equality only
    held when an apply happened to beat the first delta, as the incumbent's 1608 did.

    So the window, not the equality, is what identifies the apply: the first full apply
    after the receive, at a tick at or ahead of it, bounded by the NEXT full receive so a
    later baseline's apply cannot be credited to this one. Every other condition — a full
    apply, non-owner, remote writer, a non-empty entity set, no `baseline_rejected`
    anywhere — is unchanged, and the upper bound is new strictness this predicate did not
    previously have.
    """
    events = read_events(path)
    if any(event["ev"] == "baseline_rejected" for event in events):
        raise Refusal(f"{label}: truth client recorded baseline_rejected")

    full_receives = [
        index
        for index, event in enumerate(events)
        if event["ev"] == "baseline_received"
        and event.get("full") is True
        and isinstance(event.get("tick"), int)
        and not isinstance(event.get("tick"), bool)
        and event["tick"] >= 0
    ]
    for order, received_index in enumerate(full_receives):
        tick = events[received_index]["tick"]
        # A later full baseline opens a new window; its applies are not this one's.
        limit = (
            full_receives[order + 1]
            if order + 1 < len(full_receives)
            else len(events)
        )
        entities = set()
        first_apply = None
        applied_tick = None
        for applied_index in range(received_index + 1, limit):
            applied = events[applied_index]
            if not (
                applied["ev"] == "baseline_applied"
                and applied.get("full") is True
                and applied.get("owner") is False
                and applied.get("remote_writer") is True
            ):
                continue
            candidate = applied.get("tick")
            if isinstance(candidate, bool) or not isinstance(candidate, int):
                continue
            # At or ahead of the full it carries: deltas may have advanced it, but a
            # snapshot older than the baseline it claims to apply is a real defect.
            if tick_distance(candidate, tick) < 0:
                raise Refusal(
                    f"{label}: full baseline applied at tick {candidate}, behind the "
                    f"tick {tick} it was received at"
                )
            entity = applied.get("entity")
            if isinstance(entity, int) and not isinstance(entity, bool) and entity >= 0:
                entities.add(entity)
                if first_apply is None:
                    first_apply = applied_index
                    applied_tick = candidate
        if entities:
            return {
                "tick": tick,
                "applied_tick": int(applied_tick),
                "merged_delta_ticks": tick_distance(int(applied_tick), tick),
                "received_index": received_index,
                "applied_index": int(first_apply),
                "entity_count": len(entities),
            }
    raise Refusal(
        f"{label}: empty visible-source set, or no current full remote baseline was "
        "received and then applied at or ahead of its own tick"
    )


def require_candidate_bind(
    path: Path, build: dict[str, Any], role: str, label: str
) -> list[dict[str, Any]]:
    events = read_events(path)
    starts = [event for event in events if event["ev"] == "session_start"]
    binds = [event for event in events if event["ev"] == "candidate_bind"]
    if len(starts) != 1 or starts[0].get("protocol_version") != 12:
        raise Refusal(f"{label}: missing exact runtime v12 session_start")
    if len(binds) != 1:
        raise Refusal(f"{label}: expected exactly one runtime candidate_bind")
    bind = binds[0]
    expected = {
        "role": role,
        "family_id": build["family_id"],
        "build_guid": build[role + "_build_guid"],
        "executable_sha256": build[role + "_executable_sha256"],
        "protocol_version": 12,
        "manifest_format_version": build["manifest_format_version"],
        "manifest_entry_count": build["manifest_entry_count"],
        "content_hash": build["content_hash"],
        "payload_hex": build["payload_hex"],
    }
    if any(bind.get(key) != value for key, value in expected.items()):
        raise Refusal(f"{label}: runtime candidate identity disagrees with its artifact")
    if events.index(starts[0]) > events.index(bind):
        raise Refusal(f"{label}: candidate_bind preceded session_start")
    return events


def require_server_activation_chain(
    events: list[dict[str, Any]], activation: dict[str, Any], label: str
) -> dict[str, Any]:
    cid = activation.get("cid")
    approvals = [
        event for event in events
        if event["ev"] == "connection_approval_accepted" and event.get("cid") == cid
    ]
    spawns = [
        event for event in events
        if event["ev"] == "player_spawned" and event.get("cid") == cid
    ]
    if len(approvals) != 1 or len(spawns) != 1:
        raise Refusal(f"{label}: activation lacks one approval and one player spawn")
    if not events.index(approvals[0]) < events.index(spawns[0]) < events.index(activation):
        raise Refusal(f"{label}: approval -> player_spawn -> activation order moved")
    entity = spawns[0].get("entity")
    if isinstance(entity, bool) or not isinstance(entity, int) or entity < 0:
        raise Refusal(f"{label}: player spawn has no canonical entity id")
    return spawns[0]


def validate_case(
    plan: dict[str, Any],
    first_status: int,
    recovery_status: int | None,
    server_status: int,
    incumbent_status: int,
    incumbent_activated_before_first: bool,
    incumbent_alive_through_truth: bool,
) -> dict[str, Any]:
    case = plan["case"]
    out = Path(plan["out"])
    bindings = plan["bindings"]
    events = require_candidate_bind(
        out / "server.ndjson", bindings[case["server_build"]],
        "server", case["case_id"] + " server",
    )
    require_candidate_bind(
        out / "incumbent-client.ndjson",
        bindings[case["incumbent_build"]], "client",
        case["case_id"] + " incumbent",
    )
    require_candidate_bind(
        out / "first-client.ndjson", bindings[case["first_client_build"]],
        "client", case["case_id"] + " first client",
    )
    if case["recovery_client_build"] != "-":
        require_candidate_bind(
            out / "recovery-client.ndjson",
            bindings[case["recovery_client_build"]], "client",
            case["case_id"] + " recovery client",
        )
    rejections = [event for event in events if event["ev"] == "connection_approval_rejected"]
    activations = [event for event in events if event["ev"] == "late_join_activated"]
    if not incumbent_activated_before_first or not incumbent_alive_through_truth:
        raise Refusal(f"{case['case_id']}: matching incumbent was not live through truth")
    if len(activations) != 2:
        raise Refusal(f"{case['case_id']}: expected incumbent plus truth activation")
    incumbent_activation, truth_activation = activations
    if incumbent_activation.get("cid") == truth_activation.get("cid"):
        raise Refusal(f"{case['case_id']}: incumbent and truth client reused a cid")
    incumbent_index = events.index(incumbent_activation)
    truth_index = events.index(truth_activation)
    incumbent_spawn = require_server_activation_chain(
        events, incumbent_activation, case["case_id"] + " incumbent"
    )
    require_server_activation_chain(
        events, truth_activation, case["case_id"] + " truth client"
    )
    truth_trace = out / (
        "first-client.ndjson"
        if case["expect_first"] == "approved"
        else "recovery-client.ndjson"
    )
    baseline = require_full_baseline_truth(truth_trace, case["case_id"])
    sent = [
        event for event in events
        if event["ev"] == "baseline_full_sent"
        and event.get("cid") == truth_activation.get("cid")
        and event.get("full") is True
        and event.get("tick") == baseline["tick"]
        and event.get("entity") == incumbent_spawn.get("entity")
    ]
    if len(sent) != 1 or not events.index(sent[0]) < truth_index:
        raise Refusal(
            f"{case['case_id']}: truth baseline is not the server-sent incumbent entity"
        )
    activation_tick = truth_activation.get("completed_tick")
    if (
        isinstance(activation_tick, bool)
        or not isinstance(activation_tick, int)
        or activation_tick < baseline["tick"]
    ):
        raise Refusal(f"{case['case_id']}: activation precedes the acknowledged full baseline")
    if first_status != 0 or server_status != 0:
        raise Refusal(f"{case['case_id']}: first/server process did not exit zero")
    if case["expect_first"] == "approved":
        if recovery_status is not None or rejections:
            raise Refusal(f"{case['case_id']}: positive cell did not approve cleanly")
        if not incumbent_index < truth_index:
            raise Refusal(f"{case['case_id']}: truth activation preceded incumbent")
    else:
        if recovery_status != 0:
            raise Refusal(f"{case['case_id']}: matching recovery did not exit zero")
        if len(rejections) != 1 or rejections[0].get("reason") != "content_hash_mismatch":
            raise Refusal(f"{case['case_id']}: mismatch reason is not exact")
        rejection_index = events.index(rejections[0])
        if not incumbent_index < rejection_index < truth_index:
            raise Refusal(f"{case['case_id']}: incumbent -> mismatch -> recovery order moved")
        rejected_cid = rejections[0].get("cid")
        if rejected_cid in (incumbent_activation.get("cid"), truth_activation.get("cid")):
            raise Refusal(f"{case['case_id']}: rejected cid was activated")
        rejected_events = read_events(out / "first-client.ndjson")
        forbidden = {"baseline_received", "baseline_applied", "late_join_activated"}
        if any(event["ev"] in forbidden for event in rejected_events):
            raise Refusal(f"{case['case_id']}: rejected client crossed the D7 truth seam")
        forbidden_server = {
            "connection_approval_accepted", "baseline_full_sent", "player_spawned",
            "late_join_activated",
        }
        if any(
            event["ev"] in forbidden_server and event.get("cid") == rejected_cid
            for event in events
        ):
            raise Refusal(
                f"{case['case_id']}: rejected cid crossed server approval/baseline/spawn"
            )
    return {
        "case_id": case["case_id"],
        "result": "passed",
        "process_exits": {
            "server": server_status,
            "incumbent": incumbent_status,
            "first": first_status,
            "recovery": recovery_status,
        },
        "rejections": len(rejections),
        "activations": len(activations),
        "incumbent_cid": incumbent_activation.get("cid"),
        "truth_cid": truth_activation.get("cid"),
        "full_baseline_tick": baseline["tick"],
        "full_baseline_entity_count": baseline["entity_count"],
        "activation_tick": activation_tick,
    }


def evidence_inventory(out: Path, has_recovery: bool) -> dict[str, dict[str, Any]]:
    names = [
        "server.ndjson",
        "server.log",
        "incumbent-client.ndjson",
        "incumbent-client.log",
        "first-client.ndjson",
        "first-client.log",
    ]
    if has_recovery:
        names.extend(["recovery-client.ndjson", "recovery-client.log"])
    inventory = {}
    for name in names:
        path = out / name
        if path.is_symlink() or not path.is_file() or path.stat().st_size == 0:
            raise Refusal(f"missing, empty, or symlinked evidence file: {path}")
        inventory[name] = {"sha256": sha256_file(path), "bytes": path.stat().st_size}
    return inventory


def execute_case(plan: dict[str, Any], seconds: int) -> dict[str, Any]:
    out = Path(plan["out"])
    if out.exists():
        raise Refusal(f"case output already exists: {out}")
    out.mkdir(parents=True)
    server = incumbent = first = recovery = None
    try:
        server = subprocess.Popen(plan["server"])
        wait_for_event_count(out / "server.ndjson", "server_started", 1, server, seconds + 15)
        settle = wait_for_server_quiet(out / "server.ndjson", server, 120, seconds + 30)
        incumbent = subprocess.Popen(plan["incumbent"], env=client_environment())
        wait_for_event_count(
            out / "server.ndjson",
            "late_join_activated",
            1,
            server,
            seconds + 20,
            {f"{plan['case']['case_id']}: incumbent client": incumbent},
        )
        if incumbent.poll() is not None:
            raise Refusal(f"{plan['case']['case_id']}: incumbent exited after activation")
        first = subprocess.Popen(plan["first"], env=client_environment())
        expectation = (
            "an approved client must run its lifetime and quit"
            if plan["case"]["expect_first"] == "approved"
            else "a client refused at content approval must still exit zero, not idle "
            "after tearing down its session"
        )
        first_status = wait_for_exit(
            first,
            f"{plan['case']['case_id']}: first client",
            seconds + 20,
            expectation,
        )
        if incumbent.poll() is not None:
            raise Refusal(f"{plan['case']['case_id']}: incumbent exited during first client")
        recovery_status = None
        if plan["recovery"] is not None:
            recovery = subprocess.Popen(plan["recovery"], env=client_environment())
            recovery_status = wait_for_exit(
                recovery,
                f"{plan['case']['case_id']}: recovery client",
                seconds + 20,
                "the matching recovery client must reconnect and quit",
            )
        wait_for_event_count(
            out / "server.ndjson",
            "late_join_activated",
            2,
            server,
            seconds + 20,
            {f"{plan['case']['case_id']}: incumbent client": incumbent},
        )
        if incumbent.poll() is not None:
            raise Refusal(f"{plan['case']['case_id']}: incumbent exited before truth activation")
        incumbent_status = stop(incumbent)
        incumbent = None
        if incumbent_status is None:
            raise Refusal(f"{plan['case']['case_id']}: incumbent exit was not observed")
        server_status = wait_for_exit(
            server,
            f"{plan['case']['case_id']}: server",
            seconds + 35,
            "the server quits once its expected clients have completed",
        )
        verdict = validate_case(
            plan,
            first_status,
            recovery_status,
            server_status,
            incumbent_status,
            True,
            True,
        )
        # Recorded, not hidden: how many overruns the host spent before the match began is
        # a property of the host, and a reader should see it next to the result.
        verdict["server_settle"] = settle
        verdict["evidence"] = evidence_inventory(out, plan["recovery"] is not None)
        return verdict
    except subprocess.TimeoutExpired as exc:
        raise Refusal(f"{plan['case']['case_id']}: process timed out") from exc
    finally:
        stop(recovery)
        stop(first)
        stop(incumbent)
        stop(server)


def candidate_tuples(manifest: dict[str, Any]) -> dict[str, dict[str, Any]]:
    return {
        family: {
            **manifest["candidate"],
            "family_id": build["family_id"],
            "manifest_format_version": build["manifest_format_version"],
            "manifest_entry_count": build["manifest_entry_count"],
            "content_hash": build["content_hash"],
            "payload_hex": build["payload_hex"],
            "server_sha256": build["server"]["sha256"],
            "client_sha256": build["client"]["sha256"],
            "server_artifact_sha256": build["server"]["artifact_sha256"],
            "client_artifact_sha256": build["client"]["artifact_sha256"],
            "server_build_guid": build["server"]["build_guid"],
            "client_build_guid": build["client"]["build_guid"],
            "server_build_report_sha256": build["server"]["build_report_sha256"],
            "client_build_report_sha256": build["client"]["build_report_sha256"],
        }
        for family, build in manifest["builds"].items()
    }


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--manifest", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    parser.add_argument("--port-base", type=int, default=18420)
    parser.add_argument("--seconds", type=int, default=12)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--check", action="store_true")
    mode.add_argument("--execute", action="store_true")
    args = parser.parse_args()
    try:
        if not 1 <= args.port_base <= 65532 or args.seconds < 8:
            raise Refusal("port-base must leave four ports; seconds must be at least 8")
        manifest_path = args.manifest.resolve()
        out = args.out.resolve()
        manifest = load_manifest(manifest_path)
        cases = load_cases()
        plans = [
            commands(manifest, case, out, args.port_base + index, args.seconds)
            for index, case in enumerate(cases)
        ]
        preflight = {
            "schema": SCHEMA,
            "verdict": "matrix-ready",
            "manifest_sha256": sha256_file(manifest_path),
            "candidate_tuples": candidate_tuples(manifest),
            "negative_control": manifest["negative_control"],
            "plans": plans,
        }
        if args.check:
            print(json.dumps(preflight, indent=2, sort_keys=True))
            return 0
        require_linux_amd64_host()
        if out.exists():
            raise Refusal("matrix output root already exists; evidence is never overwritten")
        out.mkdir(parents=True)
        shutil.copyfile(manifest_path, out / "input-manifest.json")
        (out / "preflight.json").write_text(
            json.dumps(preflight, indent=2, sort_keys=True) + "\n", encoding="utf-8"
        )
        results = [execute_case(plan, args.seconds) for plan in plans]
        summary = {
            "schema": SCHEMA,
            "verdict": "passed",
            "manifest_sha256": preflight["manifest_sha256"],
            "candidate_tuples": preflight["candidate_tuples"],
            "negative_control": manifest["negative_control"],
            "cases": results,
        }
        temporary = out / ".summary.json.tmp"
        temporary.write_text(
            json.dumps(summary, indent=2, sort_keys=True) + "\n", encoding="utf-8"
        )
        temporary.replace(out / "summary.json")
        print(json.dumps(summary, sort_keys=True))
        return 0
    except (Refusal, OSError, ValueError) as exc:
        print(
            json.dumps({"verdict": "refused", "message": str(exc)}, sort_keys=True),
            file=sys.stderr,
        )
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
