#!/usr/bin/env python3
"""Emit every remaining ship gap, grouped into local work and external authority."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import tempfile
from datetime import datetime, timezone
from pathlib import Path
from typing import Sequence

import gate_ledger as gl
import phase_g_audit as audit


HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
DEFAULT_OUTPUT = HERE / "evidence/g8.ship-gaps.json"


def digest(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def gaps(ledger: gl.Ledger, receipts: Sequence[audit.Receipt]) -> dict[str, list[dict]]:
    by_id = {receipt.gate_id: receipt for receipt in receipts}
    grouped: dict[str, list[dict]] = {"locally_actionable": [], "external": []}
    for gate in ledger.gates:
        if gate.status == gl.RETIRED or gate.evidence_class == gl.NOT_EVIDENCE:
            continue
        receipt = by_id.get(gate.gate_id)
        reasons: list[str] = []
        if gate.status == gl.REPORTING:
            reasons.append("reporting-only")
        if gate.is_blocked:
            reasons.append(f"blocked:{gate.blocked_by}")
        if receipt is None:
            reasons.append("missing-receipt")
        elif receipt.outcome != "pass":
            reasons.append(f"receipt:{receipt.outcome}")
        if not reasons:
            continue
        item = {
            "gate_id": gate.gate_id,
            "evidence_class": gate.evidence_class,
            "reasons": reasons,
        }
        if gate.is_blocked:
            item["blocked_by"] = gate.blocked_by
        key = "external" if gate.evidence_class == gl.EXTERNAL else "locally_actionable"
        grouped[key].append(item)
    return grouped


def render(ledger_path: Path, evidence_path: Path) -> dict:
    ledger = gl.load(ledger_path)
    receipts = audit.load_receipts(evidence_path)
    findings = audit.class_findings(ledger, receipts, ROOT)
    if findings:
        raise audit.CannotRun("evidence class audit is not closed: " + findings[0])
    grouped = gaps(ledger, receipts)
    return {
        "audit": "g8.ship-gaps",
        "recorded_at": datetime.now(timezone.utc).isoformat(timespec="microseconds").replace(
            "+00:00", "Z"),
        "ship_verdict": "fail" if any(grouped.values()) else "pass",
        "inputs": {
            "ledger": str(ledger_path.relative_to(ROOT)),
            "ledger_sha256": digest(ledger_path),
            "receipts": str(evidence_path.relative_to(ROOT)),
            "receipts_sha256": digest(evidence_path),
        },
        "summary": {key: len(value) for key, value in grouped.items()},
        "gaps": grouped,
    }


def write_atomic(path: Path, payload: dict) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(
            "w", encoding="utf-8", dir=path.parent, prefix=f".{path.name}.",
            delete=False) as handle:
        temporary = Path(handle.name)
        json.dump(payload, handle, indent=2, sort_keys=True)
        handle.write("\n")
        handle.flush()
        os.fsync(handle.fileno())
    os.replace(temporary, path)


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ledger", type=Path, default=gl.DEFAULT_LEDGER)
    parser.add_argument("--evidence", type=Path, default=audit.DEFAULT_EVIDENCE)
    parser.add_argument("--output", type=Path, default=DEFAULT_OUTPUT)
    args = parser.parse_args(argv)
    try:
        payload = render(args.ledger.resolve(), args.evidence.resolve())
        write_atomic(args.output.resolve(), payload)
    except (gl.CannotRun, audit.CannotRun, OSError, ValueError) as exc:
        print(f"RULE COULD NOT RUN: {exc}")
        return 2
    print(json.dumps({
        "ship_verdict": payload["ship_verdict"],
        "locally_actionable": payload["summary"]["locally_actionable"],
        "external": payload["summary"]["external"],
        "output": str(args.output),
    }, sort_keys=True))
    return 1 if payload["ship_verdict"] == "fail" else 0


if __name__ == "__main__":
    raise SystemExit(main())
