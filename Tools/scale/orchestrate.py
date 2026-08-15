#!/usr/bin/env python3
"""Portable Phase E scale and Phase G long-soak orchestration.

This program launches a separately versioned E4 load driver.  The driver owns process
and container mechanics; this lane owns the matrix, artifact identity, retention and
fail-closed validation.  A successful collection is not a performance verdict: every
unreported gate cell remains explicitly ``not-measured``.
"""

from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import sys
from dataclasses import replace
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Iterable

HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parent.parent
EVIDENCE_DIR = REPO_ROOT / "Tools" / "evidence"
if str(EVIDENCE_DIR) not in sys.path:
    sys.path.insert(0, str(EVIDENCE_DIR))

import envelope as evidence_envelope  # noqa: E402
import manifest as evidence_manifest  # noqa: E402
import scale_report as evidence_scale_report  # noqa: E402

from contract import (  # noqa: E402
    BuildAttestation, ContractError, NativeRun, Topology, load_json,
    load_profile_for_mode, load_topologies, sha256_file, validate_build_attestation,
    validate_matrix_coverage, validate_native_run,
)


SESSION_MARKER = ".tarsiege-scale-session"
MATRIX_SCHEMA = 1
UTC_FORMAT = "%Y-%m-%dT%H:%M:%SZ"


def utc_now() -> str:
    return datetime.now(timezone.utc).strftime(UTC_FORMAT)


def write_json(path: Path, payload: Any) -> None:
    path.write_text(json.dumps(payload, indent=2, sort_keys=True) + "\n",
                    encoding="utf-8")


def select_topologies(records: Iterable[Topology], mode: str,
                      condition: str | None) -> list[Topology]:
    selected = [record for record in records if record.mode == mode]
    if condition is not None:
        selected = [record for record in selected if record.condition == condition]
    if not selected:
        suffix = "" if condition is None else f" condition {condition!r}"
        raise ContractError(f"topology has no {mode}{suffix} rows")
    return selected


def load_hardware(path: Path, topologies: list[Topology]) -> dict[str, Any]:
    raw = dict(load_json(path, "reference hardware"))
    try:
        parsed = evidence_envelope.ReferenceHardware.from_dict(raw)
    except evidence_envelope.EvidenceError as exc:
        raise ContractError(f"invalid reference hardware {path}: {exc}") from exc
    declared_co_tenanted = any(topology.co_tenanted for topology in topologies)
    if parsed.co_tenanted != declared_co_tenanted:
        raise ContractError(
            "reference hardware co_tenanted contradicts the selected topology")
    return raw


def command_for(driver: Path, server: Path, client: Path, run_dir: Path,
                topology: Topology, port: int, build_attestation: Path,
                prereg_sha256: str, topology_sha256: str) -> list[str]:
    command = [
        str(driver), "--server", str(server), "--client", str(client),
        "--out", str(run_dir), "--count", str(topology.client_count),
        "--port", str(port), "--seconds", str(topology.duration_seconds),
        "--delay-ms", str(topology.one_way_delay_ms),
        "--jitter-ms", str(topology.jitter_ms),
        "--loss-percent", str(topology.loss_percent),
        "--loss-interval", str(topology.loss_interval),
        "--server-host", topology.server_host,
        "--client-hosts", ",".join(topology.client_hosts),
        "--build-attestation", str(build_attestation),
        "--prereg-sha256", prereg_sha256,
        "--topology-sha256", topology_sha256,
        "--condition", topology.condition,
        "--load-profile", load_profile_for_mode(topology.mode),
        "--capture",
    ]
    if topology.force_wrap:
        command.extend(("--force-tick-wrap", "--force-sequence-wrap"))
    return command


def artifact_cells(reason: str) -> dict[str, dict[str, Any]]:
    cells: dict[str, dict[str, Any]] = {}
    for metric in evidence_scale_report.PLAN_METRICS:
        cells[metric.key] = {
            "state": "not-measured", "value": None, "unit": metric.unit,
            "reason": reason, "expected_source": metric.supplied_by,
        }
    cells["unattributed_bytes_per_s"] = {
        "state": "not-measured", "value": None, "unit": "B/s",
        "reason": reason,
        "expected_source": "E2 attribution over a native E5 packet capture",
    }
    return cells


def manifest_payload(*, topology: Topology, build: BuildAttestation,
                     prereg_sha256: str, hardware: dict[str, Any],
                     fixture_mode: bool, started_at: str, ended_at: str,
                     topology_sha256: str, native_run: NativeRun,
                     server_sha256: str, client_sha256: str,
                     driver_sha256: str, mode: str) -> dict[str, Any]:
    warm_up = 600.0 if mode == "soak" else 60.0
    min_samples = 120 if mode == "soak" else 300
    source = ("durability.ndjson declared by native-evidence.json" if mode == "soak"
              else "server.ndjson and client-*.ndjson declared by native-evidence.json")
    payload: dict[str, Any] = {
        "schema": 2,
        # This means artifact collection passed. It is not the E/G gate verdict; the
        # explicit cells and evidence_claim below prevent that ambiguity.
        "status": "passed",
        "started_at": started_at, "ended_at": ended_at,
        "commit": build.commit, "dirty": build.dirty, "unity": build.unity,
        "executable_sha256": build.digest, "prereg_sha256": prereg_sha256,
        "hardware": "; ".join(
            str(hardware[name]) for name in ("cpu", "gpu", "memory", "host_id")),
        "os": build.os_name, "repetitions": topology.repetitions,
        "debug": fixture_mode,
        "topology": f"dedicated+{topology.client_count}-standalone:{topology.condition}",
        "reference_hardware": hardware,
        "envelope": {
            "method": "nearest-rank",
            "window": {"unit": "wall_seconds", "start": 0.0,
                       "end": float(topology.duration_seconds)},
            "warm_up": {"unit": "wall_seconds", "amount": warm_up},
            "outliers": {"rule": "none", "note": "preregistered: remove no outliers"},
            "min_samples": min_samples, "source": source,
            "preregistration_sha256": prereg_sha256,
            "note": "Collection identity only; metrics require their named analyzers.",
        },
        "fixture": fixture_mode,
        "evidence_claim": False,
        "collection_grade": "fixture-only" if fixture_mode else "native-validated",
        "gate_verdict": "not-measured",
        "artifact_hashes": {
            "server_executable_sha256": server_sha256,
            "client_executable_sha256": client_sha256,
            "load_driver_sha256": driver_sha256,
            "build_attestation_sha256": build.digest,
            "topology_sha256": topology_sha256,
            "native_evidence_sha256": native_run.digest,
        },
    }
    if native_run.durability_sha256 is not None:
        payload["artifact_hashes"]["durability_samples_sha256"] = (
            native_run.durability_sha256)
    return payload


def validate_manifest_file(path: Path) -> None:
    try:
        evidence_manifest.load_manifest(path)
    except evidence_manifest.ManifestError as exc:
        raise ContractError(f"generated manifest does not satisfy Tools/evidence: {exc}") from exc


def collect_one(*, topology: Topology, repetition: int, run_dir: Path,
                driver: Path, server: Path, client: Path,
                build_attestation_path: Path, build: BuildAttestation,
                prereg_sha256: str, topology_sha256: str,
                hardware: dict[str, Any], port: int, fixture_mode: bool,
                mode: str, startup_timeout: int) -> dict[str, Any]:
    run_dir.mkdir(parents=True, exist_ok=False)
    started_at = utc_now()
    command = command_for(driver, server, client, run_dir, topology, port,
                          build_attestation_path, prereg_sha256, topology_sha256)
    command_record = {
        "schema": 1, "fixture": fixture_mode, "evidence_claim": False,
        "argv": command, "condition": topology.condition,
        "repetition": repetition,
    }
    write_json(run_dir / "launch.json", command_record)
    environment = dict(os.environ)
    if fixture_mode:
        environment["TARSIEGE_FIXTURE_TEST_ONLY"] = "1"
        environment["TARSIEGE_NO_NETWORK_EGRESS"] = "1"
    timeout = topology.duration_seconds + startup_timeout
    try:
        completed = subprocess.run(
            command, cwd=str(REPO_ROOT), env=environment, check=False,
            stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True,
            timeout=timeout,
        )
    except subprocess.TimeoutExpired as exc:
        raise ContractError(
            f"load driver timed out after {timeout}s for {topology.condition} r{repetition}") from exc
    (run_dir / "load-driver.stdout.log").write_text(completed.stdout, encoding="utf-8")
    (run_dir / "load-driver.stderr.log").write_text(completed.stderr, encoding="utf-8")
    if completed.returncode != 0:
        raise ContractError(
            f"load driver exited {completed.returncode} for "
            f"{topology.condition} r{repetition}")
    native_path = run_dir / "native-evidence.json"
    native_run = validate_native_run(
        native_path, topology, build, prereg_sha256, topology_sha256,
        fixture_mode=fixture_mode, require_durability=(mode == "soak"),
    )
    ended_at = utc_now()
    manifest = manifest_payload(
        topology=topology, build=build, prereg_sha256=prereg_sha256,
        hardware=hardware, fixture_mode=fixture_mode, started_at=started_at,
        ended_at=ended_at, topology_sha256=topology_sha256,
        native_run=native_run, server_sha256=sha256_file(server),
        client_sha256=sha256_file(client), driver_sha256=sha256_file(driver), mode=mode,
    )
    manifest_path = run_dir / "manifest.json"
    write_json(manifest_path, manifest)
    validate_manifest_file(manifest_path)
    # The existing scale report treats absent cells as not measured.  Do not translate
    # integrity success into values the Unity build did not emit.
    write_json(run_dir / "scale-inputs.json", {"schema": 1, "cells": {}})
    result = {
        "condition": topology.condition, "client_count": topology.client_count,
        "repetition": repetition, "port": port,
        "manifest": str(manifest_path.relative_to(run_dir.parent.parent)),
        "manifest_sha256": sha256_file(manifest_path),
        "native_evidence_sha256": native_run.digest,
        "gate_verdict": "not-measured", "fixture": fixture_mode,
        "evidence_claim": False,
        "collection_grade": "fixture-only" if fixture_mode else "native-validated",
    }
    if native_run.durability_path is not None:
        result["durability_samples"] = str(native_run.durability_path)
    return result


def marked_session(path: Path) -> bool:
    try:
        if path.is_symlink() or not path.is_dir():
            return False
        marker = (path / SESSION_MARKER).read_text(encoding="utf-8").strip()
        return marker == "tarsiege-scale-session-v1"
    except OSError:
        return False


def prune_sessions(parent: Path, current: Path, keep_sessions: int) -> list[str]:
    """Delete only explicitly marked sibling sessions, oldest first."""
    candidates = [path for path in parent.iterdir()
                  if path != current and marked_session(path)]
    candidates.sort(key=lambda path: (path.stat().st_mtime, path.name), reverse=True)
    removed: list[str] = []
    # The current session is one of the retained slots.
    keep_old = max(0, keep_sessions - 1)
    for path in candidates[keep_old:]:
        shutil.rmtree(path)
        removed.append(path.name)
    return removed


def run(args: argparse.Namespace) -> int:
    topology_path = args.topology.resolve()
    records = load_topologies(topology_path, relaxed=args.fixture_test_only)
    if args.mode == "scale" and args.condition is not None and not args.fixture_test_only:
        raise ContractError(
            "--condition may narrow scale runs only in fixture-test-only mode; "
            "native Phase E collection must execute the complete matrix")
    if args.mode == "scale" and args.condition is None:
        validate_matrix_coverage(records)
    selected = select_topologies(records, args.mode, args.condition)
    if args.fixture_test_only:
        # Fixture integrations may shorten a row, but their outputs remain ineligible.
        if args.fixture_duration is not None:
            selected = [replace(row, duration_seconds=args.fixture_duration) for row in selected]
        if args.fixture_repetitions is not None:
            selected = [replace(row, repetitions=args.fixture_repetitions) for row in selected]
    hardware = load_hardware(args.hardware.resolve(), selected)
    server = args.server.resolve()
    client = args.client.resolve()
    driver = args.load_driver.resolve()
    attestation_path = args.build_attestation.resolve()
    preregistration = args.preregistration.resolve()
    if not preregistration.is_file():
        raise ContractError(f"preregistration is missing: {preregistration}")
    prereg_sha256 = sha256_file(preregistration)
    topology_sha256 = sha256_file(topology_path)
    build = validate_build_attestation(
        attestation_path, server, client, driver,
        fixture_mode=args.fixture_test_only,
    )
    if any(row.force_wrap for row in selected) and not build.compressed_counters:
        raise ContractError("selected forced-wrap rows require compressed_counters=true")
    run_count = sum(row.repetitions for row in selected)
    if args.base_port + run_count - 1 > 65535:
        raise ContractError(
            f"{run_count} runs from base port {args.base_port} exceed port 65535")

    out = args.out.resolve()
    out.parent.mkdir(parents=True, exist_ok=True)
    out.mkdir(parents=False, exist_ok=False)
    (out / SESSION_MARKER).write_text("tarsiege-scale-session-v1\n", encoding="utf-8")
    runs_dir = out / "runs"
    runs_dir.mkdir()
    matrix: dict[str, Any] = {
        "schema": MATRIX_SCHEMA, "mode": args.mode,
        "status": "collecting", "started_at": utc_now(),
        "fixture": args.fixture_test_only,
        "evidence_claim": False,
        "collection_grade": ("fixture-only" if args.fixture_test_only
                             else "native-validated"),
        "gate_verdict": "not-measured", "counts": sorted(
            {row.client_count for row in selected}),
        "conditions": [row.condition for row in selected],
        "repetitions": {row.condition: row.repetitions for row in selected},
        "hashes": {"preregistration_sha256": prereg_sha256,
                   "topology_sha256": topology_sha256,
                   "build_attestation_sha256": build.digest},
        "cells": artifact_cells(
            "the orchestrator validates collection integrity but never derives a "
            "measurement; supply the metric's named native artifact to its analyzer"),
        "runs": [],
    }
    write_json(out / "matrix.json", matrix)
    port = args.base_port
    try:
        for topology in selected:
            for repetition in range(1, topology.repetitions + 1):
                run_name = f"{topology.condition}-r{repetition:02d}"
                result = collect_one(
                    topology=topology, repetition=repetition,
                    run_dir=runs_dir / run_name, driver=driver,
                    server=server, client=client,
                    build_attestation_path=attestation_path, build=build,
                    prereg_sha256=prereg_sha256, topology_sha256=topology_sha256,
                    hardware=hardware, port=port,
                    fixture_mode=args.fixture_test_only, mode=args.mode,
                    startup_timeout=args.startup_timeout,
                )
                matrix["runs"].append(result)
                write_json(out / "matrix.json", matrix)
                port += 1
        if args.mode == "soak":
            from drift import analyze_path, render_report  # local import avoids a cycle
            for result in matrix["runs"]:
                sample_path = Path(str(result["durability_samples"]))
                report, exit_code = analyze_path(
                    sample_path, fixture_mode=args.fixture_test_only,
                    evidence_claim=not args.fixture_test_only,
                )
                report_path = sample_path.parent / "drift-report.json"
                write_json(report_path, render_report(report))
                result["drift_report"] = str(report_path)
                result["drift_report_sha256"] = sha256_file(report_path)
                if exit_code != 0:
                    raise ContractError(
                        f"drift analysis failed for {result['condition']} "
                        f"repetition {result['repetition']}")
        matrix["status"] = "fixture-only" if args.fixture_test_only else "collected"
        matrix["ended_at"] = utc_now()
        write_json(out / "matrix.json", matrix)
    except Exception as exc:
        matrix["status"] = "invalid"
        matrix["ended_at"] = utc_now()
        matrix["error"] = str(exc)
        write_json(out / "matrix.json", matrix)
        raise
    finally:
        removed = prune_sessions(out.parent, out, args.keep_sessions)
        write_json(out / "retention.json", {
            "schema": 1, "keep_sessions": args.keep_sessions,
            "removed": removed,
            "policy": "only siblings carrying .tarsiege-scale-session are eligible",
        })
    print(f"{args.mode} collection complete: {out}")
    print("gate verdict: not measured")
    if args.fixture_test_only:
        print("fixture-only: this output cannot support a scale evidence claim")
    return 0


def parser() -> argparse.ArgumentParser:
    subject = argparse.ArgumentParser(description=__doc__)
    subject.add_argument("mode", choices=("scale", "soak", "capture", "traversal"))
    subject.add_argument("--topology", type=Path, default=HERE / "topology.tsv")
    subject.add_argument("--server", type=Path, required=True)
    subject.add_argument("--client", type=Path, required=True)
    subject.add_argument("--load-driver", type=Path, required=True)
    subject.add_argument("--build-attestation", type=Path, required=True)
    subject.add_argument("--preregistration", type=Path,
                         default=REPO_ROOT / "docs" / "MULTIPLAYER_E_PREREGISTRATION.md")
    subject.add_argument("--hardware", type=Path, required=True)
    subject.add_argument("--out", type=Path, required=True)
    subject.add_argument("--condition")
    subject.add_argument("--base-port", type=int, default=9000)
    subject.add_argument("--startup-timeout", type=int, default=180)
    subject.add_argument("--keep-sessions", type=int, default=5)
    subject.add_argument("--fixture-test-only", action="store_true")
    subject.add_argument("--fixture-duration", type=int)
    subject.add_argument("--fixture-repetitions", type=int)
    return subject


def main(argv: list[str] | None = None) -> int:
    args = parser().parse_args(argv)
    for name in ("base_port", "startup_timeout", "keep_sessions"):
        value = getattr(args, name)
        minimum = 1
        maximum = 65535 if name == "base_port" else None
        if value < minimum or (maximum is not None and value > maximum):
            print(f"scale orchestration failed: --{name.replace('_', '-')} is invalid",
                  file=sys.stderr)
            return 64
    for name in ("fixture_duration", "fixture_repetitions"):
        value = getattr(args, name)
        if value is not None and (not args.fixture_test_only or value < 1):
            print(f"scale orchestration failed: --{name.replace('_', '-')} is "
                  "positive and fixture-test-only", file=sys.stderr)
            return 64
    try:
        return run(args)
    except (ContractError, evidence_envelope.EvidenceError, OSError) as exc:
        print(f"scale orchestration failed: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
