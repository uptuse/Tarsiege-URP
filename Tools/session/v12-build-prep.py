#!/usr/bin/env python3
"""Fail-closed preparation helpers for the protocol-v12 native A/B build inputs.

This tool never invokes Unity and never edits Heavy.asset. Unity MCP owns builds and
the 130 -> 131 -> 130 mutation. This helper reserves exact paths, seals immutable
identity observations, copies one completed Unity report, writes a plain tar archive,
and prints the Linux-container execution command without running it.
"""

from __future__ import annotations

import argparse
from datetime import datetime, timezone
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re
import shlex
import shutil
import subprocess
import sys
import tarfile
import tempfile
from typing import Any


REPO = Path(__file__).resolve().parents[2]
SCHEMA = "tarsiege-v12-build-prep@1"
IDENTITY_SCHEMA = "tarsiege-v12-build-identity@1"
PROTOCOL_VERSION = 12
HEX64 = re.compile(r"^[0-9a-f]{64}$")
HEX68 = re.compile(r"^[0-9a-f]{68}$")
RUN_ID = re.compile(r"^v12-[a-z0-9][a-z0-9._-]{7,95}$")
HEAVY_RELATIVE = Path("Assets/Resources/Data/Armors/Heavy.asset")


class Refusal(RuntimeError):
    pass


def approval_payload_hex(content_hash: str) -> str:
    """Encode the display-form ContentHash256 as the v12 wire payload.

    ContentHash256.ToString() prints four 64-bit words in big-endian hex notation.
    ConnectionApprovalGate writes each word as a little-endian ulong, so reversing
    the entire 32-byte string (or appending the display text verbatim) is wrong.
    """
    if not HEX64.fullmatch(content_hash):
        raise Refusal("content hash must be exactly 64 lowercase hex digits")
    words = (content_hash[offset:offset + 16] for offset in range(0, 64, 16))
    return "0c00" + "".join(bytes.fromhex(word)[::-1].hex() for word in words)


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def canonical(path: Path) -> Path:
    return Path(os.path.abspath(os.fspath(path)))


def inside(root: Path, candidate: Path) -> bool:
    try:
        candidate.relative_to(root)
        return True
    except ValueError:
        return False


def refuse_linked_ancestor(path: Path, label: str) -> None:
    cursor = canonical(path)
    while True:
        if cursor.exists() and cursor.is_symlink():
            raise Refusal(f"{label} traverses a symlink: {cursor}")
        parent = cursor.parent
        if parent == cursor:
            return
        cursor = parent


def require_regular(path: Path, label: str, executable: bool = False) -> Path:
    path = canonical(path)
    refuse_linked_ancestor(path, label)
    if path.is_symlink() or not path.is_file():
        raise Refusal(f"{label} must be a regular non-symlink file: {path}")
    if executable and not os.access(path, os.X_OK):
        raise Refusal(f"{label} is not executable: {path}")
    return path


def require_new(path: Path, label: str) -> Path:
    path = canonical(path)
    refuse_linked_ancestor(path.parent, label)
    if path.exists() or path.is_symlink():
        raise Refusal(f"{label} already exists: {path}")
    if not path.parent.is_dir():
        raise Refusal(f"{label} parent does not exist: {path.parent}")
    return path


def require_external_root(repo: Path, path: Path, label: str) -> Path:
    repo = canonical(repo)
    path = canonical(path)
    refuse_linked_ancestor(path.parent if not path.exists() else path, label)
    if path == Path(path.anchor) or inside(repo, path):
        raise Refusal(f"{label} must be outside the repository and not a filesystem root")
    return path


def json_print(value: Any) -> None:
    print(json.dumps(value, indent=2, sort_keys=True))


def layout(repo: Path, input_root: Path, result_root: Path, run_id: str) -> dict[str, Any]:
    repo = canonical(repo)
    if not repo.is_dir() or not (repo / HEAVY_RELATIVE).is_file():
        raise Refusal(f"repository is not a Tarsiege checkout: {repo}")
    if not RUN_ID.fullmatch(run_id):
        raise Refusal("run-id must match v12-[a-z0-9][a-z0-9._-]{7,95}")
    input_root = require_external_root(repo, input_root, "input root")
    result_root = require_external_root(repo, result_root, "result root")
    if input_root == result_root or inside(input_root, result_root) or inside(result_root, input_root):
        raise Refusal("input and result roots must be disjoint")
    run = input_root / run_id
    results = result_root / run_id
    if run.exists() or run.is_symlink() or results.exists() or results.is_symlink():
        raise Refusal("run input/result path already exists")

    families: dict[str, Any] = {}
    for family in ("A", "B"):
        base = run / "families" / family
        families[family] = {
            "identity": str(base / "identity.json"),
            "server": {
                "output_root": str(base / "server"),
                "executable": str(base / "server" / "TarsiegeServer"),
                "report": str(base / "reports" / "server-buildreport.tsv"),
                "archive": str(base / "server.tar"),
                "record": str(base / "server-target.json"),
            },
            "client": {
                "output_root": str(base / "client"),
                "executable": str(base / "client" / "TarsiegeClient"),
                "report": str(base / "reports" / "client-buildreport.tsv"),
                "archive": str(base / "client.tar"),
                "record": str(base / "client-target.json"),
            },
        }
    return {
        "schema": SCHEMA,
        "repo": str(repo),
        "run_id": run_id,
        "input_root": str(run),
        "result_root": str(results),
        "heavy": str(repo / HEAVY_RELATIVE),
        "plan": str(run / "plan.json"),
        "restored_identity": str(run / "restored-identity.json"),
        "matrix_manifest": str(run / "matrix-builds.json"),
        "families": families,
    }


def initialize_layout(
    repo: Path, input_root: Path, result_root: Path, run_id: str
) -> dict[str, Any]:
    value = layout(repo, input_root, result_root, run_id)
    run = Path(value["input_root"])
    if not run.parent.is_dir() or not Path(value["result_root"]).parent.is_dir():
        raise Refusal("input and result parent directories must already exist")
    temporary = run.with_name(run.name + ".tmp")
    if temporary.exists() or temporary.is_symlink():
        raise Refusal(f"layout temporary already exists: {temporary}")
    try:
        temporary.mkdir()
        for family in ("A", "B"):
            (temporary / "families" / family / "reports").mkdir(parents=True)
        (temporary / "plan.json").write_text(
            json.dumps(value, indent=2, sort_keys=True) + "\n", encoding="utf-8"
        )
        os.replace(temporary, run)
    finally:
        if temporary.exists():
            shutil.rmtree(temporary)
    return value


def write_new_json(path: Path, value: dict[str, Any]) -> None:
    path = require_new(path, "identity output")
    temporary = path.with_name(path.name + ".tmp")
    if temporary.exists() or temporary.is_symlink():
        raise Refusal(f"temporary output already exists: {temporary}")
    data = (json.dumps(value, indent=2, sort_keys=True) + "\n").encode("utf-8")
    try:
        with temporary.open("xb") as stream:
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temporary, path)
    finally:
        if temporary.exists():
            temporary.unlink()


def capture_identity(
    repo: Path,
    family: str,
    heavy: Path,
    mass: int,
    manifest_format_version: int,
    manifest_entry_count: int,
    content_hash: str,
    payload_hex: str,
    output: Path,
) -> dict[str, Any]:
    if family not in ("A", "B", "restored"):
        raise Refusal("identity family must be A, B, or restored")
    expected_mass = {"A": 130, "B": 131, "restored": 130}[family]
    if mass != expected_mass:
        raise Refusal(f"{family} identity requires Heavy.mass={expected_mass}")
    if manifest_format_version != 1:
        raise Refusal("manifest format version must be exactly 1")
    if isinstance(manifest_entry_count, bool) or manifest_entry_count <= 0:
        raise Refusal("manifest entry count must be a positive integer")
    expected_payload = approval_payload_hex(content_hash)
    if not HEX68.fullmatch(payload_hex) or payload_hex != expected_payload:
        raise Refusal(
            "payload must be exact v12 0c00 header plus four little-endian "
            "ContentHash256 words"
        )
    repo = canonical(repo)
    heavy = require_regular(heavy, "Heavy.asset")
    expected = canonical(repo / HEAVY_RELATIVE)
    if heavy != expected:
        raise Refusal(f"Heavy.asset must be the canonical negative control: {expected}")
    masses = re.findall(
        r"^\s*mass:\s*(-?\d+(?:\.\d+)?)\s*$",
        heavy.read_text(encoding="utf-8"),
        re.MULTILINE,
    )
    if masses != [str(mass)]:
        raise Refusal(f"serialized Heavy.asset does not contain exactly mass: {mass}")
    value = {
        "schema": IDENTITY_SCHEMA,
        "family": family,
        "recorded_at": datetime.now(timezone.utc).isoformat().replace("+00:00", "Z"),
        "protocol_version": PROTOCOL_VERSION,
        "manifest_format_version": manifest_format_version,
        "manifest_entry_count": manifest_entry_count,
        "heavy": {
            "path": str(heavy),
            "mass": mass,
            "sha256": sha256_file(heavy),
        },
        "content_hash": content_hash,
        "payload_hex": payload_hex,
    }
    write_new_json(output, value)
    return value


def load_identity(path: Path, family: str) -> dict[str, Any]:
    path = require_regular(path, f"{family} identity")
    try:
        value = json.loads(path.read_text(encoding="utf-8"))
    except json.JSONDecodeError as exc:
        raise Refusal(f"{family} identity is invalid JSON: {exc}") from exc
    expected_keys = {
        "schema", "family", "recorded_at", "protocol_version", "heavy",
        "manifest_format_version", "manifest_entry_count", "content_hash", "payload_hex",
    }
    if not isinstance(value, dict) or set(value) != expected_keys:
        raise Refusal(f"{family} identity keys moved")
    if value["schema"] != IDENTITY_SCHEMA or value["family"] != family:
        raise Refusal(f"{family} identity label/schema moved")
    heavy = value["heavy"]
    if not isinstance(heavy, dict) or set(heavy) != {"path", "mass", "sha256"}:
        raise Refusal(f"{family} Heavy identity keys moved")
    expected_mass = {"A": 130, "B": 131, "restored": 130}[family]
    if heavy["mass"] != expected_mass:
        raise Refusal(f"{family} recorded mass moved")
    if value["protocol_version"] != PROTOCOL_VERSION:
        raise Refusal(f"{family} protocol moved")
    if value["manifest_format_version"] != 1:
        raise Refusal(f"{family} manifest format moved")
    if (
        isinstance(value["manifest_entry_count"], bool)
        or not isinstance(value["manifest_entry_count"], int)
        or value["manifest_entry_count"] <= 0
    ):
        raise Refusal(f"{family} manifest entry count moved")
    if not HEX64.fullmatch(str(heavy["sha256"])) or not HEX64.fullmatch(
        str(value["content_hash"])
    ):
        raise Refusal(f"{family} digest width moved")
    if value["payload_hex"] != approval_payload_hex(value["content_hash"]):
        raise Refusal(f"{family} payload moved")
    return value


def verify_cycle(a_path: Path, b_path: Path, restored_path: Path) -> dict[str, Any]:
    a = load_identity(a_path, "A")
    b = load_identity(b_path, "B")
    restored = load_identity(restored_path, "restored")
    if len({a["heavy"]["path"], b["heavy"]["path"], restored["heavy"]["path"]}) != 1:
        raise Refusal("A/B/restored observations do not name one Heavy.asset")
    if a["heavy"]["sha256"] != restored["heavy"]["sha256"]:
        raise Refusal("restored Heavy.asset SHA does not equal family A")
    if a["content_hash"] != restored["content_hash"]:
        raise Refusal("restored content hash does not equal family A")
    if a["payload_hex"] != restored["payload_hex"]:
        raise Refusal("restored payload does not equal family A")
    if b["heavy"]["sha256"] == a["heavy"]["sha256"]:
        raise Refusal("family B Heavy.asset SHA did not move")
    if b["content_hash"] == a["content_hash"] or b["payload_hex"] == a["payload_hex"]:
        raise Refusal("family B content identity did not move")
    if not (
        a["manifest_format_version"]
        == b["manifest_format_version"]
        == restored["manifest_format_version"]
        == 1
    ):
        raise Refusal("manifest format moved during A -> B -> A")
    if not (
        a["manifest_entry_count"]
        == b["manifest_entry_count"]
        == restored["manifest_entry_count"]
    ):
        raise Refusal("manifest entry count moved during A -> B -> A")
    return {
        "verdict": "pass",
        "cycle": "130 -> 131 -> 130",
        "baseline_asset_sha256": a["heavy"]["sha256"],
        "mutant_asset_sha256": b["heavy"]["sha256"],
        "restored_asset_sha256": restored["heavy"]["sha256"],
        "a_content_hash": a["content_hash"],
        "b_content_hash": b["content_hash"],
        "restored_content_hash": restored["content_hash"],
        "manifest_format_version": 1,
        "manifest_entry_count": a["manifest_entry_count"],
    }


def parse_report(path: Path, executable: Path, target: str) -> dict[str, str]:
    path = require_regular(path, f"{target} source BuildReport")
    summary: dict[str, str] = {}
    schema = None
    artifacts: list[tuple[int, str]] = []
    for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        cells = line.split("\t")
        if len(cells) == 2 and cells[0] == "schema":
            if schema is not None:
                raise Refusal(f"{target} BuildReport has duplicate schema rows")
            schema = cells[1]
        elif len(cells) == 3 and cells[0] == "summary":
            if cells[1] in summary:
                raise Refusal(f"{target} BuildReport duplicates {cells[1]}")
            summary[cells[1]] = cells[2]
        elif len(cells) == 3 and cells[0] == "artifact":
            try:
                artifacts.append((int(cells[1]), cells[2]))
            except ValueError as exc:
                raise Refusal(f"{target} BuildReport line {number} has invalid size") from exc
    expected_schema = (
        "tarsiege.server-build-report.v1"
        if target == "server"
        else "tarsiege.client-build-report.v1"
    )
    required = {
        "result", "platform", "subtarget", "output_path", "build_guid",
        "started_utc", "ended_utc", "total_errors", "total_warnings",
        "total_size_bytes",
    }
    if schema != expected_schema or set(summary) != required:
        raise Refusal(f"{target} BuildReport schema/summary is not closed")
    subtarget = "Server" if target == "server" else "Player"
    if (
        summary["result"] != "Succeeded"
        or summary["platform"] != "StandaloneLinux64"
        or summary["subtarget"] != subtarget
        or summary["total_errors"] != "0"
    ):
        raise Refusal(f"{target} BuildReport is not a successful error-free Linux build")
    if not re.fullmatch(r"[0-9a-f]{32}", summary["build_guid"]):
        raise Refusal(f"{target} BuildReport build GUID is not 32 lowercase hex digits")
    if canonical(Path(summary["output_path"])) != executable:
        raise Refusal(f"{target} BuildReport does not bind the exact executable")
    root = executable.parent
    relative_executable = executable.relative_to(root).as_posix()
    seen: set[str] = set()
    for size, relative in artifacts:
        if relative in seen or size <= 0:
            raise Refusal(f"{target} BuildReport has duplicate/empty artifacts")
        seen.add(relative)
        unresolved = root / relative
        if unresolved.is_symlink():
            raise Refusal(f"{target} BuildReport records a symlink")
        resolved = canonical(unresolved)
        if not inside(root, resolved) or not resolved.is_file() or resolved.stat().st_size != size:
            raise Refusal(f"{target} BuildReport artifact inventory moved: {relative}")
        if resolved.stat().st_mtime_ns > path.stat().st_mtime_ns:
            raise Refusal(f"{target} artifact is newer than its BuildReport: {relative}")
    if artifacts.count((executable.stat().st_size, relative_executable)) != 1:
        raise Refusal(f"{target} BuildReport does not inventory its executable exactly once")
    return summary


def tree_entries(root: Path) -> list[Path]:
    root = canonical(root)
    refuse_linked_ancestor(root, "build root")
    if root.is_symlink() or not root.is_dir():
        raise Refusal(f"build root must be a regular directory: {root}")
    entries = sorted(root.rglob("*"), key=lambda item: item.relative_to(root).as_posix())
    if not entries:
        raise Refusal("build root is empty")
    for entry in entries:
        if entry.is_symlink():
            raise Refusal(f"build tree contains a symlink: {entry}")
        if not entry.is_file() and not entry.is_dir():
            raise Refusal(f"build tree contains a special file: {entry}")
    return entries


def create_plain_tar(root: Path, output: Path) -> None:
    entries = tree_entries(root)
    output = require_new(output, "archive output")
    if inside(root, output):
        raise Refusal("archive output must be outside its build root")
    temporary = output.with_name(output.name + ".tmp")
    if temporary.exists() or temporary.is_symlink():
        raise Refusal(f"archive temporary already exists: {temporary}")
    try:
        with tarfile.open(temporary, "x:") as archive:
            for entry in entries:
                archive.add(
                    entry,
                    arcname=entry.relative_to(root).as_posix(),
                    recursive=False,
                )
        with tarfile.open(temporary, "r:") as archive:
            members = archive.getmembers()
            if any(not member.isfile() and not member.isdir() for member in members):
                raise Refusal("plain archive unexpectedly contains a link or special member")
        os.replace(temporary, output)
    finally:
        if temporary.exists():
            temporary.unlink()


def capture_target(
    repo: Path,
    target: str,
    build_root: Path,
    executable: Path,
    source_report: Path,
    report_output: Path,
    archive_output: Path,
    record_output: Path,
) -> dict[str, Any]:
    if target not in ("server", "client"):
        raise Refusal("target must be server or client")
    repo = canonical(repo)
    build_root = canonical(build_root)
    executable = require_regular(executable, f"{target} executable", executable=True)
    if executable.parent != build_root:
        raise Refusal(f"{target} executable must be an immediate child of its build root")
    source_report = require_regular(source_report, f"{target} source BuildReport")
    summary = parse_report(source_report, executable, target)
    report_output = require_new(report_output, f"{target} report copy")
    archive_output = require_new(archive_output, f"{target} archive")
    record_output = require_new(record_output, f"{target} record")
    if len({report_output, archive_output, record_output}) != 3:
        raise Refusal("report, archive, and record outputs collide")

    # The adopted server parser is an additional independent closure check.
    if target == "server":
        parser = require_regular(repo / "Tools/release/parse-build-report.py", "server parser")
        checked = subprocess.run(
            [sys.executable, str(parser), "--report", str(source_report)],
            cwd=repo,
            check=False,
            capture_output=True,
            text=True,
            timeout=60,
        )
        if checked.returncode != 0 or "PASS" not in checked.stdout:
            raise Refusal("server BuildReport failed the adopted parser")

    report_tmp = report_output.with_name(report_output.name + ".tmp")
    archive_tmp = archive_output.with_name(archive_output.name + ".tmp")
    if report_tmp.exists() or archive_tmp.exists():
        raise Refusal("capture temporary already exists")
    try:
        shutil.copyfile(source_report, report_tmp)
        with report_tmp.open("rb") as stream:
            os.fsync(stream.fileno())
        # Build the archive at its temporary final sibling, then revalidate it.
        entries = tree_entries(build_root)
        with tarfile.open(archive_tmp, "x:") as archive:
            for entry in entries:
                archive.add(
                    entry,
                    arcname=entry.relative_to(build_root).as_posix(),
                    recursive=False,
                )
        with tarfile.open(archive_tmp, "r:") as archive:
            members = archive.getmembers()
            if any(not member.isfile() and not member.isdir() for member in members):
                raise Refusal("plain archive contains a link or special member")
            matches = [
                member for member in members
                if member.isfile() and member.name == executable.name
            ]
            if len(matches) != 1:
                raise Refusal("plain archive does not contain the exact executable member")
            stream = archive.extractfile(matches[0])
            if stream is None or hashlib.sha256(stream.read()).hexdigest() != sha256_file(executable):
                raise Refusal("archived executable bytes moved")
        os.replace(report_tmp, report_output)
        os.replace(archive_tmp, archive_output)
    finally:
        if report_tmp.exists():
            report_tmp.unlink()
        if archive_tmp.exists():
            archive_tmp.unlink()
    value = {
        "path": str(executable),
        "sha256": sha256_file(executable),
        "build_guid": summary["build_guid"],
        "artifact_path": str(archive_output),
        "artifact_sha256": sha256_file(archive_output),
        "artifact_executable_member": executable.name,
        "build_report_path": str(report_output),
        "build_report_sha256": sha256_file(report_output),
    }
    write_new_json(record_output, value)
    return value


def load_target(path: Path, repo: Path, target: str) -> dict[str, str]:
    path = require_regular(path, f"{target} target record")
    try:
        value = json.loads(path.read_text(encoding="utf-8"))
    except json.JSONDecodeError as exc:
        raise Refusal(f"{target} target record is invalid JSON: {exc}") from exc
    expected = {
        "path", "sha256", "build_guid", "artifact_path", "artifact_sha256",
        "artifact_executable_member", "build_report_path", "build_report_sha256",
    }
    if not isinstance(value, dict) or set(value) != expected:
        raise Refusal(f"{target} target record keys moved")
    for key in ("sha256", "artifact_sha256", "build_report_sha256"):
        if not HEX64.fullmatch(str(value[key])):
            raise Refusal(f"{target} target {key} moved")
    if not re.fullmatch(r"[0-9a-f]{32}", str(value["build_guid"])):
        raise Refusal(f"{target} target build_guid moved")
    executable = require_regular(Path(value["path"]), f"{target} recorded executable", True)
    archive = require_regular(Path(value["artifact_path"]), f"{target} recorded archive")
    report = require_regular(Path(value["build_report_path"]), f"{target} recorded report")
    if sha256_file(executable) != value["sha256"]:
        raise Refusal(f"{target} executable digest moved")
    if sha256_file(archive) != value["artifact_sha256"]:
        raise Refusal(f"{target} archive digest moved")
    if sha256_file(report) != value["build_report_sha256"]:
        raise Refusal(f"{target} report digest moved")
    summary = parse_report(report, executable, target)
    if summary["build_guid"] != value["build_guid"]:
        raise Refusal(f"{target} report build GUID moved")
    return {key: str(value[key]) for key in expected}


def assemble_manifest(
    repo: Path,
    a_identity_path: Path,
    b_identity_path: Path,
    restored_identity_path: Path,
    a_server_path: Path,
    a_client_path: Path,
    b_server_path: Path,
    b_client_path: Path,
    provenance_a: str,
    provenance_b: str,
    output: Path,
) -> dict[str, Any]:
    repo = canonical(repo)
    cycle = verify_cycle(a_identity_path, b_identity_path, restored_identity_path)
    a = load_identity(a_identity_path, "A")
    b = load_identity(b_identity_path, "B")
    restored = load_identity(restored_identity_path, "restored")
    if not provenance_a.strip() or not provenance_b.strip():
        raise Refusal("both family provenance strings must be nonempty")
    value = {
        "schema": "tarsiege-v12-native-matrix@1",
        "candidate": {
            "protocol_version": 12,
            "a2_fingerprint": "1520346cb6c3708c",
            "e1_fingerprint": "18c56576ac53447d",
            "golden_sha256":
                "a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98",
        },
        "negative_control": {
            "asset_path": HEAVY_RELATIVE.as_posix(),
            "baseline_mass": 130,
            "mutant_mass": 131,
            "restored_mass": 130,
            "baseline_asset_sha256": cycle["baseline_asset_sha256"],
            "mutant_asset_sha256": cycle["mutant_asset_sha256"],
            "restored_asset_sha256": cycle["restored_asset_sha256"],
            "restored_content_hash": restored["content_hash"],
            "restored_payload_hex": restored["payload_hex"],
        },
        "builds": {
            "A": {
                "manifest_format_version": a["manifest_format_version"],
                "manifest_entry_count": a["manifest_entry_count"],
                "content_hash": a["content_hash"],
                "payload_hex": a["payload_hex"],
                "mutation": "none",
                "provenance": provenance_a,
                "server": load_target(a_server_path, repo, "server"),
                "client": load_target(a_client_path, repo, "client"),
            },
            "B": {
                "manifest_format_version": b["manifest_format_version"],
                "manifest_entry_count": b["manifest_entry_count"],
                "content_hash": b["content_hash"],
                "payload_hex": b["payload_hex"],
                "mutation":
                    "Assets/Resources/Data/Armors/Heavy.asset: mass 130 -> 131",
                "provenance": provenance_b,
                "server": load_target(b_server_path, repo, "server"),
                "client": load_target(b_client_path, repo, "client"),
            },
        },
    }
    output = require_new(output, "matrix manifest")
    temporary = output.with_name(output.name + ".tmp")
    temporary.write_text(json.dumps(value, indent=2) + "\n", encoding="utf-8")
    try:
        runner_path = require_regular(
            repo / "Tools/session/v12-native-matrix.py", "native matrix runner"
        )
        sys.dont_write_bytecode = True
        spec = importlib.util.spec_from_file_location("v12_native_matrix", runner_path)
        if spec is None or spec.loader is None:
            raise Refusal("cannot import native matrix runner")
        runner = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(runner)
        runner.load_manifest(temporary, repo, verify_files=True, require_live=True)
        os.replace(temporary, output)
    finally:
        if temporary.exists():
            temporary.unlink()
    return value


def docker_command(
    repo: Path,
    input_root: Path,
    result_root: Path,
    manifest: Path,
    mode: str,
) -> list[str]:
    if mode not in ("check", "execute"):
        raise Refusal("docker mode must be check or execute")
    repo = canonical(repo)
    input_root = require_external_root(repo, input_root, "input run root")
    result_root = require_external_root(repo, result_root, "result run root")
    manifest = require_regular(manifest, "matrix manifest")
    if not inside(input_root, manifest):
        raise Refusal("matrix manifest must be inside the read-only input run root")
    if not result_root.parent.is_dir() or result_root.exists() or result_root.is_symlink():
        raise Refusal("matrix result path must be a new child of an existing parent")
    return [
        "docker", "run", "--rm", "--platform", "linux/amd64",
        "-v", f"{repo}:{repo}:ro",
        "-v", f"{input_root}:{input_root}:ro",
        "-v", f"{result_root.parent}:{result_root.parent}:rw",
        "-w", str(repo),
        "python:3.13-bookworm",
        "python3", "Tools/session/v12-native-matrix.py",
        "--manifest", str(manifest),
        "--out", str(result_root),
        "--port-base", "18420",
        "--seconds", "12",
        "--" + mode,
    ]


def parser() -> argparse.ArgumentParser:
    result = argparse.ArgumentParser()
    sub = result.add_subparsers(dest="command", required=True)
    planned = sub.add_parser("plan")
    planned.add_argument("--repo", type=Path, default=REPO)
    planned.add_argument("--input-root", type=Path, required=True)
    planned.add_argument("--result-root", type=Path, required=True)
    planned.add_argument("--run-id", required=True)

    initialized = sub.add_parser("init")
    initialized.add_argument("--repo", type=Path, default=REPO)
    initialized.add_argument("--input-root", type=Path, required=True)
    initialized.add_argument("--result-root", type=Path, required=True)
    initialized.add_argument("--run-id", required=True)

    identity = sub.add_parser("capture-identity")
    identity.add_argument("--repo", type=Path, default=REPO)
    identity.add_argument("--family", choices=("A", "B", "restored"), required=True)
    identity.add_argument("--heavy", type=Path, required=True)
    identity.add_argument("--mass", type=int, required=True)
    identity.add_argument("--manifest-format-version", type=int, required=True)
    identity.add_argument("--manifest-entry-count", type=int, required=True)
    identity.add_argument("--content-hash", required=True)
    identity.add_argument("--payload-hex", required=True)
    identity.add_argument("--out", type=Path, required=True)

    cycle = sub.add_parser("verify-cycle")
    cycle.add_argument("--a", type=Path, required=True)
    cycle.add_argument("--b", type=Path, required=True)
    cycle.add_argument("--restored", type=Path, required=True)

    target = sub.add_parser("capture-target")
    target.add_argument("--repo", type=Path, default=REPO)
    target.add_argument("--target", choices=("server", "client"), required=True)
    target.add_argument("--build-root", type=Path, required=True)
    target.add_argument("--executable", type=Path, required=True)
    target.add_argument("--source-report", type=Path, required=True)
    target.add_argument("--report-out", type=Path, required=True)
    target.add_argument("--archive-out", type=Path, required=True)
    target.add_argument("--record-out", type=Path, required=True)

    manifest = sub.add_parser("assemble-manifest")
    manifest.add_argument("--repo", type=Path, default=REPO)
    manifest.add_argument("--a-identity", type=Path, required=True)
    manifest.add_argument("--b-identity", type=Path, required=True)
    manifest.add_argument("--restored-identity", type=Path, required=True)
    manifest.add_argument("--a-server", type=Path, required=True)
    manifest.add_argument("--a-client", type=Path, required=True)
    manifest.add_argument("--b-server", type=Path, required=True)
    manifest.add_argument("--b-client", type=Path, required=True)
    manifest.add_argument("--provenance-a", required=True)
    manifest.add_argument("--provenance-b", required=True)
    manifest.add_argument("--out", type=Path, required=True)

    docker = sub.add_parser("docker-command")
    docker.add_argument("--repo", type=Path, default=REPO)
    docker.add_argument("--input-root", type=Path, required=True)
    docker.add_argument("--result-root", type=Path, required=True)
    docker.add_argument("--manifest", type=Path, required=True)
    docker.add_argument("--mode", choices=("check", "execute"), required=True)
    return result


def main(argv: list[str] | None = None) -> int:
    args = parser().parse_args(argv)
    try:
        if args.command == "plan":
            value = layout(args.repo, args.input_root, args.result_root, args.run_id)
        elif args.command == "init":
            value = initialize_layout(
                args.repo, args.input_root, args.result_root, args.run_id
            )
        elif args.command == "capture-identity":
            value = capture_identity(
                args.repo, args.family, args.heavy, args.mass,
                args.manifest_format_version, args.manifest_entry_count,
                args.content_hash, args.payload_hex, args.out,
            )
        elif args.command == "verify-cycle":
            value = verify_cycle(args.a, args.b, args.restored)
        elif args.command == "capture-target":
            value = capture_target(
                args.repo, args.target, args.build_root, args.executable,
                args.source_report, args.report_out, args.archive_out,
                args.record_out,
            )
        elif args.command == "assemble-manifest":
            value = assemble_manifest(
                args.repo, args.a_identity, args.b_identity, args.restored_identity,
                args.a_server, args.a_client, args.b_server, args.b_client,
                args.provenance_a, args.provenance_b, args.out,
            )
        else:
            value = {
                "command": docker_command(
                    args.repo, args.input_root, args.result_root, args.manifest,
                    args.mode,
                ),
            }
        json_print(value)
        return 0
    except (OSError, Refusal, subprocess.SubprocessError, tarfile.TarError) as exc:
        print(f"REFUSED — {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
