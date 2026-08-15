#!/usr/bin/env python3
"""Create the fail-closed build attestation consumed by scale/orchestrate.py."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import platform
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent


class AttestationError(Exception):
    pass


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def wire_registry_sha256(directory: Path) -> str:
    files = sorted(path for path in directory.glob("*.tsv") if path.is_file())
    if not files:
        raise AttestationError(f"wire registry has no TSV files: {directory}")
    digest = hashlib.sha256()
    for path in files:
        digest.update(path.name.encode("utf-8"))
        digest.update(b"\0")
        digest.update(path.read_bytes())
        digest.update(b"\0")
    return digest.hexdigest()


def require_file(path: Path, label: str, executable: bool = False) -> Path:
    resolved = path.resolve()
    if not resolved.is_file():
        raise AttestationError(f"{label} is missing: {resolved}")
    if executable and not os.access(resolved, os.X_OK):
        raise AttestationError(f"{label} is not executable: {resolved}")
    return resolved


def git_value(*args: str) -> str:
    completed = subprocess.run(
        ["git", *args], cwd=ROOT, check=False, text=True,
        stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if completed.returncode != 0:
        raise AttestationError(completed.stderr.strip() or "git command failed")
    return completed.stdout.strip()


def project_unity_version() -> str:
    path = ROOT / "ProjectSettings" / "ProjectVersion.txt"
    for line in path.read_text(encoding="utf-8").splitlines():
        if line.startswith("m_EditorVersion:"):
            version = line.split(":", 1)[1].strip()
            if version:
                return version
    raise AttestationError(f"{path} has no m_EditorVersion")


def artifact(path: Path, label: str, kind: str | None = None,
             target: str | None = None) -> dict[str, str]:
    block = {"path": str(path), "sha256": sha256_file(path)}
    if kind is not None:
        block["kind"] = kind
    if target is not None:
        block["target"] = target
    return block


def create(args: argparse.Namespace) -> dict:
    server = require_file(args.server, "server", executable=True)
    client = require_file(args.client, "client", executable=True)
    driver = require_file(args.load_driver, "load driver", executable=True)
    build_log = require_file(args.build_log, "build log")
    test_report = require_file(args.test_report, "test report")
    console_report = require_file(args.console_report, "console report")
    manifest = require_file(args.content_manifest, "content manifest")
    wire_dir = args.wire_registry.resolve()
    if not wire_dir.is_dir():
        raise AttestationError(f"wire registry directory is missing: {wire_dir}")

    commit = git_value("rev-parse", "HEAD")
    dirty = bool(git_value("status", "--porcelain", "--untracked-files=no"))
    native = not args.fixture_test_only
    if native and dirty:
        raise AttestationError("native attestation refused: tracked worktree is dirty")
    if native and (args.build_exit_code != 0 or args.tests_exit_code != 0):
        raise AttestationError("native attestation refused: build/tests did not pass")
    if native and not args.console_clean:
        raise AttestationError("native attestation refused: console is not declared clean")

    return {
        "schema": 1,
        "fixture": bool(args.fixture_test_only),
        "native": native,
        "commit": commit,
        "dirty": dirty,
        "unity": project_unity_version(),
        "os": platform.platform(),
        "compressed_counters": bool(args.compressed_counters),
        "server": artifact(server, "server", "dedicated-server", args.server_target),
        "client": artifact(client, "client", "standalone-client", args.client_target),
        "load_driver": artifact(driver, "load_driver", "load-driver", args.driver_target),
        "build_log": artifact(build_log, "build_log"),
        "test_report": artifact(test_report, "test_report"),
        "console_report": artifact(console_report, "console_report"),
        "build_exit_code": args.build_exit_code,
        "tests_exit_code": args.tests_exit_code,
        "console_clean": bool(args.console_clean),
        "content_manifest_sha256": sha256_file(manifest),
        "wire_registry_sha256": wire_registry_sha256(wire_dir),
    }


def parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--server", type=Path, required=True)
    p.add_argument("--client", type=Path, required=True)
    p.add_argument("--load-driver", type=Path, required=True)
    p.add_argument("--build-log", type=Path, required=True)
    p.add_argument("--test-report", type=Path, required=True)
    p.add_argument("--console-report", type=Path, required=True)
    p.add_argument("--content-manifest", type=Path,
                   default=ROOT / "Tools/boundary/a2/content-manifest.tsv")
    p.add_argument("--wire-registry", type=Path,
                   default=ROOT / "Tools/wire/schema")
    p.add_argument("--out", type=Path, required=True)
    p.add_argument("--server-target", default="Linux64")
    p.add_argument("--client-target", default="Linux64Client")
    p.add_argument("--driver-target", default="native")
    p.add_argument("--build-exit-code", type=int, default=0)
    p.add_argument("--tests-exit-code", type=int, default=0)
    p.add_argument("--console-clean", action="store_true")
    p.add_argument("--compressed-counters", action="store_true")
    p.add_argument("--fixture-test-only", action="store_true")
    return p


def main(argv: list[str]) -> int:
    args = parser().parse_args(argv)
    try:
        document = create(args)
        args.out.resolve().parent.mkdir(parents=True, exist_ok=True)
        args.out.write_text(json.dumps(document, indent=2, sort_keys=True) + "\n",
                            encoding="utf-8")
        print(args.out)
        return 0
    except (AttestationError, OSError, ValueError) as exc:
        print(f"build attestation failed: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
