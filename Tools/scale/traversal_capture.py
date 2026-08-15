#!/usr/bin/env python3
"""Fail-closed E2 per-message byte rates for one native traversal capture."""

from __future__ import annotations

import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
WIRE = HERE.parent / "wire"
if str(WIRE) not in sys.path:
    sys.path.insert(0, str(WIRE))

import attribute  # noqa: E402
from contract import ContractError, sha256_file  # noqa: E402
from quiet_capture import validated_report  # noqa: E402


def measure_ledger(ledger, provenance: dict | None, minimum_seconds: float, *,
                   server_port: int) -> dict:
    report = validated_report(
        ledger, provenance, minimum_seconds, server_port=server_port)
    reconciliation = report["reconciliation"]
    if reconciliation["unattributed_bytes"] != 0:
        raise ContractError(
            "traversal capture requires zero unattributed bytes for complete type attribution")
    by_type = report["by_message_type"]
    if not isinstance(by_type, dict) or not by_type:
        raise ContractError("traversal capture contains no attributed message types")
    duration = report["rates"]["duration_seconds"]
    totals: dict[str, dict] = {}
    gross_sum = 0
    for name, raw in sorted(by_type.items()):
        if not isinstance(name, str) or not name or not isinstance(raw, dict):
            raise ContractError("traversal message-type attribution is malformed")
        values = {}
        for field in ("gross_bytes", "net_bytes", "retransmitted_bytes", "count"):
            value = raw.get(field)
            if isinstance(value, bool) or not isinstance(value, int) or value < 0:
                raise ContractError(
                    f"traversal attribution {name}.{field} must be a non-negative integer")
            values[field] = value
        if values["count"] == 0 or values["gross_bytes"] == 0:
            raise ContractError(f"traversal attribution {name} has no observed messages")
        if values["gross_bytes"] != (
                values["net_bytes"] + values["retransmitted_bytes"]):
            raise ContractError(f"traversal attribution {name} does not reconcile")
        gross_sum += values["gross_bytes"]
        totals[name] = {
            **values,
            "gross_bytes_per_s": values["gross_bytes"] / duration,
            "net_bytes_per_s": values["net_bytes"] / duration,
        }
    if gross_sum != reconciliation["attributed_bytes"]:
        raise ContractError(
            "traversal per-type bytes do not equal the ledger's attributed total")
    return {
        "duration_seconds": duration,
        "packets": report["packets"],
        "message_types": totals,
        "attributed_bytes": gross_sum,
        "overhead_bytes": reconciliation["overhead_bytes"],
        "capture_file_bytes": reconciliation["file_bytes"],
    }


def analyze(capture: Path, *, server_port: int, minimum_seconds: float) -> dict:
    try:
        ledger = attribute.build(capture, attribute.REPO_ROOT, server_port=server_port)
        provenance = attribute.read_provenance(capture)
    except attribute.CannotRun as exc:
        raise ContractError(str(exc)) from exc
    result = measure_ledger(
        ledger, provenance, minimum_seconds, server_port=server_port)
    sidecar = capture.with_suffix(capture.suffix + attribute.PROVENANCE_SUFFIX)
    result["capture"] = {
        "path": str(capture), "sha256": sha256_file(capture),
        "provenance_path": str(sidecar), "provenance_sha256": sha256_file(sidecar),
    }
    return result


def summarize_repetitions(repetitions: list[dict]) -> dict:
    if len(repetitions) != 3:
        raise ContractError("traversal byte rates require exactly three repetitions")
    type_sets = [set(item.get("message_types", {})) for item in repetitions]
    if not type_sets[0] or any(types != type_sets[0] for types in type_sets[1:]):
        raise ContractError(
            "traversal repetitions do not contain the same complete message-type set")
    summary = {}
    for name in sorted(type_sets[0]):
        summary[name] = {}
        for metric in ("gross_bytes_per_s", "net_bytes_per_s"):
            values = [item["message_types"][name][metric] for item in repetitions]
            summary[name][metric + "_mean"] = sum(values) / 3
            summary[name][metric + "_peak"] = max(values)
    return summary
