#!/usr/bin/env python3
"""R9 evidence-class audit and fail-closed multiplayer ship verdict."""

from __future__ import annotations

import argparse
import hashlib
import re
import sys
from dataclasses import dataclass
from datetime import datetime
from pathlib import Path
from typing import Sequence
from urllib.parse import urlparse

import gate_ledger as gl


HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
DEFAULT_EVIDENCE = HERE / "release-evidence.tsv"
HEADER = ("gate_id", "outcome", "evidence", "sha256", "recorded_at", "provenance", "note")
HEX64 = re.compile(r"[0-9a-f]{64}\Z")


class CannotRun(Exception):
    pass


@dataclass(frozen=True)
class Receipt:
    gate_id: str
    outcome: str
    evidence: str
    sha256: str
    recorded_at: str
    provenance: str
    note: str
    line: int


def load_receipts(path: Path) -> list[Receipt]:
    try:
        text = path.read_text(encoding="utf-8")
    except (OSError, UnicodeError) as exc:
        raise CannotRun(f"cannot read evidence ledger {path}: {exc}") from exc
    out: list[Receipt] = []
    seen_header = False
    for line, raw in enumerate(text.splitlines(), 1):
        if not raw.strip() or raw.lstrip().startswith("#"):
            continue
        cells = raw.split("\t")
        if not seen_header:
            if tuple(cells) != HEADER:
                raise CannotRun(f"{path}:{line}: header drifted")
            seen_header = True
            continue
        if len(cells) != len(HEADER) or any(not cell for cell in cells):
            raise CannotRun(f"{path}:{line}: malformed evidence row")
        out.append(Receipt(*cells, line))
    if not seen_header:
        raise CannotRun(f"{path}: no header")
    return out


def digest(path: Path) -> str:
    result = hashlib.sha256()
    with path.open("rb") as handle:
        for block in iter(lambda: handle.read(1024 * 1024), b""):
            result.update(block)
    return result.hexdigest()


def class_findings(ledger: gl.Ledger, receipts: Sequence[Receipt], root: Path) -> list[str]:
    findings = [f"{item.rule} {item.gate_id}: {item.message}" for item in gl.check(ledger)]
    seen: set[str] = set()
    for receipt in receipts:
        gate = ledger.by_id(receipt.gate_id)
        if gate is None:
            findings.append(f"R9-001 line {receipt.line}: unknown gate {receipt.gate_id}")
            continue
        if receipt.gate_id in seen:
            findings.append(f"R9-002 line {receipt.line}: duplicate receipt {receipt.gate_id}")
        seen.add(receipt.gate_id)
        if receipt.outcome not in {"pass", "fail", "cannot-run"}:
            findings.append(f"R9-003 line {receipt.line}: invalid outcome {receipt.outcome}")
        if not HEX64.fullmatch(receipt.sha256):
            findings.append(f"R9-004 line {receipt.line}: sha256 is not 64 lowercase hex")
        try:
            if not receipt.recorded_at.endswith("Z"):
                raise ValueError
            datetime.fromisoformat(receipt.recorded_at[:-1] + "+00:00")
        except ValueError:
            findings.append(f"R9-005 line {receipt.line}: recorded_at is not UTC ISO-8601")
        if gate.evidence_class == gl.NOT_EVIDENCE:
            findings.append(f"R9-006 {receipt.gate_id}: not-evidence gate has a receipt")
            continue
        parsed = urlparse(receipt.evidence)
        if gate.evidence_class == gl.EXTERNAL:
            if receipt.provenance != "external-attested" or parsed.scheme != "https":
                findings.append(
                    f"R9-007 {receipt.gate_id}: external evidence must be HTTPS and external-attested")
        else:
            if receipt.provenance != "local-run" or parsed.scheme:
                findings.append(
                    f"R9-008 {receipt.gate_id}: local evidence must be a local-run repository path")
                continue
            path = Path(receipt.evidence)
            path = path if path.is_absolute() else root / path
            if not path.is_file():
                findings.append(f"R9-009 {receipt.gate_id}: evidence file missing: {path}")
            elif HEX64.fullmatch(receipt.sha256) and digest(path) != receipt.sha256:
                findings.append(f"R9-010 {receipt.gate_id}: evidence digest mismatch")
        if receipt.note in {"-", "todo", "tbd", "unknown"}:
            findings.append(f"R9-011 {receipt.gate_id}: receipt note is a placeholder")
    return findings


def ship_findings(ledger: gl.Ledger, receipts: Sequence[Receipt]) -> list[str]:
    by_id = {receipt.gate_id: receipt for receipt in receipts}
    findings: list[str] = []
    for gate in ledger.gates:
        if gate.status == gl.RETIRED or gate.evidence_class == gl.NOT_EVIDENCE:
            continue
        if gate.status == gl.REPORTING:
            findings.append(f"R9-020 {gate.gate_id}: reporting-only gate cannot support ship")
            continue
        if gate.is_blocked:
            findings.append(f"R9-021 {gate.gate_id}: blocked by {gate.blocked_by}")
        receipt = by_id.get(gate.gate_id)
        if receipt is None:
            findings.append(f"R9-022 {gate.gate_id}: no evidence receipt")
        elif receipt.outcome != "pass":
            findings.append(f"R9-023 {gate.gate_id}: outcome is {receipt.outcome}, not pass")
    return findings


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ship", action="store_true")
    parser.add_argument("--ledger", type=Path, default=gl.DEFAULT_LEDGER)
    parser.add_argument("--evidence", type=Path, default=DEFAULT_EVIDENCE)
    parser.add_argument("--root", type=Path, default=ROOT)
    args = parser.parse_args(argv)
    try:
        ledger = gl.load(args.ledger)
        receipts = load_receipts(args.evidence)
        findings = class_findings(ledger, receipts, args.root)
    except (gl.CannotRun, CannotRun, OSError) as exc:
        print(f"RULE COULD NOT RUN: {exc}", file=sys.stderr)
        return 2
    if args.ship and not findings:
        findings.extend(ship_findings(ledger, receipts))
    if findings:
        print("\n".join(findings), file=sys.stderr)
        return 1
    print("SHIP — every required gate has in-class pass evidence" if args.ship
          else "Phase G evidence classes OK")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
