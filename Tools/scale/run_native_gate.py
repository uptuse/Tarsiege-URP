#!/usr/bin/env python3
"""Run an adopted native scale gate from one fail-closed candidate bundle."""

from __future__ import annotations

import argparse
import json
import os
import tempfile
from datetime import datetime, timezone
from pathlib import Path
from typing import Sequence

import orchestrate
from candidate_bind import bind
from contract import ContractError, load_json, sha256_file
from quiet_capture import analyze as analyze_quiet
from traversal_capture import analyze as analyze_traversal, summarize_repetitions


HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent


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


def validate_connect_matrix(path: Path) -> dict:
    matrix = dict(load_json(path, "scale matrix"))
    if matrix.get("fixture") is not False or matrix.get("collection_grade") != "native-validated":
        raise ContractError("scale.connect refuses fixture or non-native collection")
    if matrix.get("status") != "collected":
        raise ContractError("scale.connect matrix is not completely collected")
    runs = matrix.get("runs")
    if not isinstance(runs, list) or len(runs) != 24:
        raise ContractError("scale.connect requires all 8 topology cells x 3 repetitions")
    if any(run.get("collection_grade") != "native-validated" for run in runs):
        raise ContractError("scale.connect contains a non-native run")
    return matrix


def validate_capture_matrix(matrix: dict, *, condition: str,
                            client_count: int) -> None:
    if (matrix.get("status") != "collected" or matrix.get("fixture") is not False or
            matrix.get("collection_grade") != "native-validated"):
        raise ContractError("capture matrix is not a complete native collection")
    runs = matrix.get("runs")
    if not isinstance(runs, list) or len(runs) != 3:
        raise ContractError("capture matrix requires exactly three repetitions")
    expected = {(condition, client_count, repetition) for repetition in range(1, 4)}
    actual = {
        (run.get("condition"), run.get("client_count"), run.get("repetition"))
        for run in runs if isinstance(run, dict) and
        run.get("collection_grade") == "native-validated"
    }
    if actual != expected or len(actual) != len(runs):
        raise ContractError(
            "capture matrix does not contain every exact native topology repetition")


def execute(args: argparse.Namespace) -> dict:
    bundle = bind(
        candidate_path=args.candidate, fleet_path=args.fleet,
        attestation_path=args.build_attestation, server=args.server,
        client=args.client, load_driver=args.load_driver,
        buildreport_receipt=args.buildreport_receipt, elf_receipt=args.elf_receipt,
        project_root=args.project_root)
    quiet = args.gate == "bw.capture.quiet"
    traversal = args.gate == "bw.capture.traversal"
    orchestration_args = argparse.Namespace(
        mode=("capture" if quiet else "traversal" if traversal else "scale"),
        topology=args.topology, condition=None,
        fixture_test_only=False, fixture_duration=None, fixture_repetitions=None,
        hardware=args.hardware, server=args.server, client=args.client,
        load_driver=args.load_driver, build_attestation=args.build_attestation,
        preregistration=args.preregistration, out=args.out, base_port=args.base_port,
        startup_timeout=args.startup_timeout, keep_sessions=args.keep_sessions)
    if orchestrate.run(orchestration_args) != 0:
        raise ContractError("native scale orchestrator did not pass")
    matrix_path = args.out.resolve() / "matrix.json"
    matrix = dict(load_json(matrix_path, "native gate matrix"))
    measurements = []
    if quiet:
        validate_capture_matrix(matrix, condition="quiet-c01", client_count=1)
        for repetition in range(1, 4):
            capture = (args.out.resolve() / "runs" /
                       f"quiet-c01-r{repetition:02d}" / "server.pcap")
            measurements.append(analyze_quiet(
                capture, server_port=args.base_port + repetition - 1,
                minimum_seconds=600.0))
    elif traversal:
        validate_capture_matrix(matrix, condition="traversal-c64", client_count=64)
        for repetition in range(1, 4):
            capture = (args.out.resolve() / "runs" /
                       f"traversal-c64-r{repetition:02d}" / "server.pcap")
            measurements.append(analyze_traversal(
                capture, server_port=args.base_port + repetition - 1,
                minimum_seconds=600.0))
    else:
        validate_connect_matrix(matrix_path)
    receipt = {
        "gate_id": args.gate, "outcome": "pass",
        "recorded_at": datetime.now(timezone.utc).isoformat(timespec="microseconds").replace(
            "+00:00", "Z"),
        "build_id": bundle.build_id, "protocol_version": bundle.protocol_version,
        "content_hash": bundle.content_hash,
        "server_sha256": bundle.server_sha256, "client_sha256": bundle.client_sha256,
        "matrix": {"path": str(matrix_path), "sha256": sha256_file(matrix_path)},
        "scope_note": ("Native quiet-v1 capture with exact E2 byte attribution."
                       if quiet else
                       "Native traversal-v1 64-client capture with complete per-type "
                       "E2 attribution."
                       if traversal else
                       "Connection completeness only; no performance metric is inferred."),
    }
    if quiet:
        receipt["bytes_per_s"] = sum(
            item["bytes_per_s"] for item in measurements) / len(measurements)
        receipt["repetitions"] = measurements
    elif traversal:
        receipt["message_types"] = summarize_repetitions(measurements)
        receipt["repetitions"] = measurements
    return receipt


def parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--gate", required=True,
                   choices=("scale.connect", "bw.capture.quiet",
                            "bw.capture.traversal"))
    for name in ("server", "client", "load-driver", "candidate", "fleet",
                 "build-attestation", "buildreport-receipt", "elf-receipt",
                 "hardware", "out", "evidence"):
        p.add_argument("--" + name, type=Path, required=True)
    p.add_argument("--topology", type=Path, default=HERE / "topology.tsv")
    p.add_argument("--preregistration", type=Path,
                   default=ROOT / "docs/MULTIPLAYER_E_PREREGISTRATION.md")
    p.add_argument("--project-root", type=Path, default=ROOT)
    p.add_argument("--base-port", type=int, default=9000)
    p.add_argument("--startup-timeout", type=int, default=180)
    p.add_argument("--keep-sessions", type=int, default=5)
    return p


def main(argv: Sequence[str] | None = None) -> int:
    args = parser().parse_args(argv)
    try:
        receipt = execute(args)
        write_atomic(args.evidence, receipt)
    except (ContractError, OSError, ValueError) as exc:
        print(f"RULE COULD NOT RUN: {exc}")
        return 2
    print(json.dumps(receipt, sort_keys=True))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
