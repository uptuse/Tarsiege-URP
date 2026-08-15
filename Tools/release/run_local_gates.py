#!/usr/bin/env python3
"""Execute every adopted, unblocked, verdict-bearing local-provable release gate.

Commands are read from the closed ledger and deduplicated exactly. This is the command
used by release-gates.yml; adding a ready local gate therefore adds CI work without a
second hand-maintained command list.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import shlex
import subprocess
import sys
import tempfile
import time
from datetime import datetime, timezone
from pathlib import Path
from typing import Sequence

import gate_ledger as gl


HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
WORKFLOW = ROOT / ".github/workflows/release-gates.yml"
STAGE_WORKFLOW = ROOT / ".github/workflows/release.yml"
CI_INVOCATION = "python3 Tools/release/run_local_gates.py --ci"


class CannotRun(Exception):
    pass


def selected(ledger: gl.Ledger) -> dict[str, list[str]]:
    commands: dict[str, list[str]] = {}
    for gate in ledger.gates:
        if (gate.evidence_class == gl.LOCAL_PROVABLE
                and gate.status in gl.ADOPTED_STATUSES
                and not gate.is_blocked and gate.has_verdict):
            commands.setdefault(gate.runner, []).append(gate.gate_id)
    return commands


def workflow_findings(path: Path = WORKFLOW) -> list[str]:
    try:
        text = path.read_text(encoding="utf-8")
    except (OSError, UnicodeError) as exc:
        raise CannotRun(f"cannot read release workflow {path}: {exc}") from exc
    findings: list[str] = []
    required = {
        "push trigger": "  push:",
        "pull-request trigger": "  pull_request:",
        "read-only contents": "contents: read",
        "closed local-gate runner": CI_INVOCATION,
    }
    lowered = text.lower()
    for label, needle in required.items():
        if needle.lower() not in lowered:
            findings.append(f"R9-030 {label} missing from {path}")
    # A path filter means this is not every change, which is the entire ci.enforced claim.
    trigger_end = text.find("\njobs:")
    trigger = text[:trigger_end] if trigger_end >= 0 else text
    if "paths:" in trigger or "paths-ignore:" in trigger:
        findings.append("R9-031 release workflow has a path filter")
    if "continue-on-error: true" in text:
        findings.append("R9-032 release workflow contains continue-on-error")
    return findings


def stage_workflow_findings(path: Path = STAGE_WORKFLOW) -> list[str]:
    try:
        text = path.read_text(encoding="utf-8")
    except (OSError, UnicodeError) as exc:
        raise CannotRun(f"cannot read staging workflow {path}: {exc}") from exc
    findings: list[str] = []
    required = {
        "manual-only trigger": "workflow_dispatch:",
        "artifact hygiene": "Tools/release/artifact_hygiene.py",
        "ELF strip verification": "Tools/release/verify-server-elf.sh",
        "attested image runner": "Tools/release/stage_image.py",
        "managed strip receipt": "--buildreport-receipt",
        "native strip receipt": "--elf-receipt",
        "image evidence": "--evidence Artifacts/release-stage-image.json",
        "staged artifact": "name: tarsiege-release-stage",
    }
    for label, needle in required.items():
        if needle not in text:
            findings.append(f"R9-040 {label} missing from {path}")
    lowered = text.lower()
    forbidden = ("docker push", "kubectl ", "helm ", "aws ecs", "gcloud run deploy")
    for token in forbidden:
        if token in lowered:
            findings.append(f"R9-041 staging workflow performs external deployment: {token.strip()}")
    if "continue-on-error: true" in text:
        findings.append("R9-042 staging workflow contains continue-on-error")
    return findings


def _digest(text: str) -> str:
    return hashlib.sha256(text.encode("utf-8")).hexdigest()


def _write_report(path: Path, payload: dict) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    rendered = json.dumps(payload, indent=2, sort_keys=True) + "\n"
    with tempfile.NamedTemporaryFile(
            "w", encoding="utf-8", dir=path.parent, prefix=f".{path.name}.",
            delete=False) as handle:
        temporary = Path(handle.name)
        handle.write(rendered)
        handle.flush()
        os.fsync(handle.fileno())
    os.replace(temporary, path)


def run_commands(commands: dict[str, list[str]], root: Path,
                 report_path: Path | None = None) -> int:
    environment = os.environ.copy()
    environment["PYTHONDONTWRITEBYTECODE"] = "1"
    failures = 0
    cannot_run = 0
    results: list[dict] = []
    started_at = datetime.now(timezone.utc)
    for command, gates in commands.items():
        print(f"\n== {', '.join(gates)}")
        print(f"$ {command}")
        command_started = time.monotonic()
        try:
            words = shlex.split(command)
            result = subprocess.run(
                words, cwd=root, env=environment, check=False,
                capture_output=True, text=True)
        except (OSError, ValueError) as exc:
            error = f"RULE COULD NOT RUN: {command}: {exc}"
            print(error, file=sys.stderr)
            cannot_run += 1
            results.append({
                "command": command,
                "duration_seconds": round(time.monotonic() - command_started, 6),
                "exit_code": 2,
                "gates": gates,
                "outcome": "cannot-run",
                "stderr": error + "\n",
                "stderr_sha256": _digest(error + "\n"),
                "stdout": "",
                "stdout_sha256": _digest(""),
            })
            continue
        if result.stdout:
            print(result.stdout, end="" if result.stdout.endswith("\n") else "\n")
        if result.stderr:
            print(result.stderr, file=sys.stderr,
                  end="" if result.stderr.endswith("\n") else "\n")
        outcome = "pass" if result.returncode == 0 else (
            "fail" if result.returncode == 1 else "cannot-run")
        results.append({
            "command": command,
            "duration_seconds": round(time.monotonic() - command_started, 6),
            "exit_code": result.returncode,
            "gates": gates,
            "outcome": outcome,
            "stderr": result.stderr,
            "stderr_bytes": len(result.stderr.encode("utf-8")),
            "stderr_sha256": _digest(result.stderr),
            "stdout": result.stdout,
            "stdout_bytes": len(result.stdout.encode("utf-8")),
            "stdout_sha256": _digest(result.stdout),
        })
        if result.returncode == 0:
            continue
        if result.returncode == 1:
            failures += 1
        else:
            cannot_run += 1
    print(f"\nlocal release gates: {len(commands)} unique commands; "
          f"{failures} findings; {cannot_run} unable")
    if report_path is not None:
        resolved_report = report_path if report_path.is_absolute() else root / report_path
        _write_report(resolved_report, {
            "gate_id": "audit.local-gates",
            "recorded_at": datetime.now(timezone.utc).isoformat(timespec="microseconds").replace(
                "+00:00", "Z"),
            "started_at": started_at.isoformat(timespec="microseconds").replace("+00:00", "Z"),
            "runner": "python3 Tools/release/run_local_gates.py --ci",
            "results": results,
            "summary": {
                "commands": len(commands),
                "findings": failures,
                "unable": cannot_run,
                "verdict": "pass" if failures == 0 and cannot_run == 0 else (
                    "cannot-run" if cannot_run else "fail"),
            },
        })
    return 2 if cannot_run else (1 if failures else 0)


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ci", action="store_true", help="execute the ledger-selected gates")
    parser.add_argument("--check-workflow", action="store_true")
    parser.add_argument("--check-stage-workflow", action="store_true")
    parser.add_argument("--ledger", type=Path, default=gl.DEFAULT_LEDGER)
    parser.add_argument("--workflow", type=Path, default=WORKFLOW)
    parser.add_argument("--root", type=Path, default=ROOT)
    parser.add_argument("--report", type=Path,
                        help="with --ci, atomically write a digestable JSON execution report")
    args = parser.parse_args(argv)
    if sum((args.ci, args.check_workflow, args.check_stage_workflow)) != 1:
        parser.error("choose exactly one of --ci, --check-workflow, or --check-stage-workflow")
    if args.report is not None and not args.ci:
        parser.error("--report is only valid with --ci")
    if args.check_workflow or args.check_stage_workflow:
        try:
            findings = (workflow_findings(args.workflow) if args.check_workflow
                        else stage_workflow_findings(STAGE_WORKFLOW))
        except CannotRun as exc:
            print(f"RULE COULD NOT RUN: {exc}", file=sys.stderr)
            return 2
        if findings:
            print("\n".join(findings), file=sys.stderr)
            return 1
        print("release CI workflow covers every push and pull request" if args.check_workflow
              else "release staging workflow is local-only and contract-complete")
        return 0
    try:
        ledger = gl.load(args.ledger)
    except gl.CannotRun as exc:
        print(f"RULE COULD NOT RUN: {exc}", file=sys.stderr)
        return 2
    findings = gl.check(ledger)
    if findings:
        print("RULE COULD NOT RUN: release ledger is not closed", file=sys.stderr)
        return 2
    return run_commands(selected(ledger), args.root, args.report)


if __name__ == "__main__":
    raise SystemExit(main())
