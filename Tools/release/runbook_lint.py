#!/usr/bin/env python3
"""Fail-closed R8 release-runbook command and ledger-coverage lint."""

from __future__ import annotations

import argparse
import re
import shlex
import shutil
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Sequence

import gate_ledger as gl


HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
DEFAULT_RUNBOOK = ROOT / "docs/MULTIPLAYER_RELEASE_RUNBOOK.md"
ROW = re.compile(r"^\|\s*`([^`]+)`\s*\|\s*`([^`]+)`\s*\|\s*([^|]+?)\s*\|$")


class CannotRun(Exception):
    pass


@dataclass(frozen=True)
class Step:
    gate_id: str
    command: str
    response: str
    line: int


def parse(path: Path) -> list[Step]:
    try:
        text = path.read_text(encoding="utf-8")
    except (OSError, UnicodeError) as exc:
        raise CannotRun(f"cannot read runbook {path}: {exc}") from exc
    steps: list[Step] = []
    for line, raw in enumerate(text.splitlines(), 1):
        match = ROW.fullmatch(raw.strip())
        if match:
            steps.append(Step(match.group(1), match.group(2), match.group(3).strip(), line))
    if not steps:
        raise CannotRun(f"{path}: no release-step table rows")
    return steps


def command_findings(step: Step, root: Path) -> list[str]:
    try:
        words = shlex.split(step.command)
    except ValueError as exc:
        return [f"R8-010 line {step.line}: invalid command: {exc}"]
    if not words:
        return [f"R8-010 line {step.line}: empty command"]
    findings: list[str] = []
    command = words[0]
    if "/" in command:
        path = Path(command)
        path = path if path.is_absolute() else root / path
        if not path.exists():
            findings.append(f"R8-011 line {step.line}: command path does not exist: {command}")
    elif shutil.which(command) is None:
        findings.append(f"R8-011 line {step.line}: command is not on PATH: {command}")
    for word in words[1:]:
        if word.startswith(("Tools/", "docs/", ".github/")):
            path_text = word.rstrip(".,:;")
            if not (root / path_text).exists():
                findings.append(f"R8-012 line {step.line}: input path does not exist: {path_text}")
    if step.response in {"", "-", "todo", "tbd"}:
        findings.append(f"R8-013 line {step.line}: response is missing")
    return findings


def lint(runbook: Path, ledger_path: Path, root: Path, gates: bool) -> list[str]:
    steps = parse(runbook)
    try:
        ledger = gl.load(ledger_path)
    except gl.CannotRun as exc:
        raise CannotRun(str(exc)) from exc
    ledger_findings = gl.check(ledger)
    if ledger_findings:
        raise CannotRun("release ledger is not closed")
    findings: list[str] = []
    seen: set[str] = set()
    for step in steps:
        findings.extend(command_findings(step, root))
        gate = ledger.by_id(step.gate_id)
        if gate is None:
            findings.append(f"R8-014 line {step.line}: unknown gate {step.gate_id}")
            continue
        if step.gate_id in seen:
            findings.append(f"R8-015 line {step.line}: duplicate gate step {step.gate_id}")
        seen.add(step.gate_id)
        if step.command != gate.runner:
            findings.append(
                f"R8-016 line {step.line}: command drift for {step.gate_id}; ledger runner differs")
    if gates:
        required = {
            gate.gate_id for gate in ledger.gates
            if gate.evidence_class == gl.LOCAL_PROVABLE and gate.status in gl.ADOPTED_STATUSES
            and gate.has_verdict
        }
        for missing in sorted(required - seen):
            findings.append(f"R8-017 {missing}: adopted local-provable gate has no runbook step")
        for extra in sorted(seen - required):
            gate = ledger.by_id(extra)
            if gate is not None and (gate.evidence_class != gl.LOCAL_PROVABLE
                                     or gate.status not in gl.ADOPTED_STATUSES):
                findings.append(f"R8-018 {extra}: runbook step is not an adopted local-provable gate")
    return findings


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--gates", action="store_true")
    parser.add_argument("--runbook", type=Path, default=DEFAULT_RUNBOOK)
    parser.add_argument("--ledger", type=Path, default=gl.DEFAULT_LEDGER)
    parser.add_argument("--root", type=Path, default=ROOT)
    args = parser.parse_args(argv)
    try:
        findings = lint(args.runbook, args.ledger, args.root, args.gates)
    except CannotRun as exc:
        print(f"RULE COULD NOT RUN: {exc}", file=sys.stderr)
        return 2
    if findings:
        print("\n".join(findings), file=sys.stderr)
        return 1
    print("release runbook commands and gate coverage OK" if args.gates
          else "release runbook commands OK")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
