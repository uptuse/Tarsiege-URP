#!/usr/bin/env python3
"""Fail-closed E2 byte-rate analysis for a native quiet capture."""

from __future__ import annotations

import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
WIRE = HERE.parent / "wire"
if str(WIRE) not in sys.path:
    sys.path.insert(0, str(WIRE))

import attribute  # noqa: E402
from contract import ContractError, require_mapping, sha256_file  # noqa: E402


def validated_report(ledger, provenance: dict | None, minimum_seconds: float, *,
                     server_port: int) -> dict:
    allowed, reason = attribute.verdict(ledger, provenance)
    if not allowed:
        raise ContractError("quiet capture cannot support evidence: " + reason)
    collector = require_mapping(
        provenance.get("collector") if provenance is not None else None,
        "quiet capture provenance.collector")
    expected_collector = {
        "tool": "tcpdump",
        "interface": "any",
        "bpf": f"udp port {server_port}",
        "capture_point": "dedicated-server-host",
    }
    for name, expected in expected_collector.items():
        if collector.get(name) != expected:
            raise ContractError(
                f"quiet capture collector.{name} must be {expected!r}")
    report = ledger.as_dict()
    if report["findings"]:
        raise ContractError("quiet capture decoder/attribution has findings")
    reconciliation = report["reconciliation"]
    if not reconciliation.get("balanced"):
        raise ContractError("quiet capture byte attribution is not exactly balanced")
    duration = report["rates"]["duration_seconds"]
    if not isinstance(duration, (int, float)) or duration < minimum_seconds:
        raise ContractError(
            f"quiet capture interval is {duration}, requires >= {minimum_seconds} seconds")
    if report["packets"] <= 0:
        raise ContractError("quiet capture contains no packets")
    directions = report["directions"]
    if directions["unknown"] != 0:
        raise ContractError("quiet capture has bytes with unknown direction")
    return report


def measure_ledger(ledger, provenance: dict | None, minimum_seconds: float, *,
                   server_port: int) -> dict:
    report = validated_report(
        ledger, provenance, minimum_seconds, server_port=server_port)
    reconciliation = report["reconciliation"]
    duration = report["rates"]["duration_seconds"]
    directions = report["directions"]
    directional = directions["ingress"] + directions["egress"]
    return {
        "bytes_per_s": directional / duration,
        "duration_seconds": duration,
        "packets": report["packets"],
        "ingress_bytes": directions["ingress"],
        "egress_bytes": directions["egress"],
        "attributed_bytes": reconciliation["attributed_bytes"],
        "unattributed_bytes": reconciliation["unattributed_bytes"],
        "accounted_bytes": reconciliation["accounted_bytes"],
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
