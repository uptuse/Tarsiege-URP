#!/usr/bin/env python3
"""Validate and optionally run the D9 v12 A/A, A/B, B/A, B/B matrix.

The default --check mode performs no launch. --execute requires four real executable
paths and fresh output directories. Every cell first keeps a matching incumbent live,
so the later matching truth client must receive, apply, and acknowledge a non-empty
full-baseline set before D7 can emit late_join_activated. Cross-build cells insert the
mismatched client between incumbent activation and matching recovery.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
import time
from pathlib import Path


HERE = Path(__file__).resolve().parent
CASES = HERE / "matrix-cases.tsv"
A2 = "1520346cb6c3708c"
E1 = "18c56576ac53447d"
GOLDEN = "a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98"
HEX64 = re.compile(r"^[0-9a-f]{64}$")
HEX68 = re.compile(r"^[0-9a-f]{68}$")


class Refusal(RuntimeError):
    pass


def load_cases() -> list[dict[str, str]]:
    rows = CASES.read_text(encoding="utf-8").splitlines()
    header = rows[0].split("\t")
    expected_header = [
        "case_id", "server_build", "incumbent_build", "first_client_build", "expect_first",
        "recovery_client_build", "expect_recovery",
    ]
    if header != expected_header:
        raise Refusal("matrix-cases.tsv header moved")
    cases = [dict(zip(header, row.split("\t"), strict=True)) for row in rows[1:]]
    expected = [
        {"case_id": "AA", "server_build": "A", "incumbent_build": "A", "first_client_build": "A", "expect_first": "approved", "recovery_client_build": "-", "expect_recovery": "-"},
        {"case_id": "AB", "server_build": "A", "incumbent_build": "A", "first_client_build": "B", "expect_first": "content_hash_mismatch", "recovery_client_build": "A", "expect_recovery": "approved"},
        {"case_id": "BA", "server_build": "B", "incumbent_build": "B", "first_client_build": "A", "expect_first": "content_hash_mismatch", "recovery_client_build": "B", "expect_recovery": "approved"},
        {"case_id": "BB", "server_build": "B", "incumbent_build": "B", "first_client_build": "B", "expect_first": "approved", "recovery_client_build": "-", "expect_recovery": "-"},
    ]
    if cases != expected:
        raise Refusal("matrix is not the exact A/A, A/B+recovery, B/A+recovery, B/B contract")
    return cases


def load_manifest(path: Path, execute: bool) -> dict:
    try:
        manifest = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        raise Refusal(f"manifest unreadable: {exc}") from exc
    if manifest.get("schema") != 1 or manifest.get("protocol_version") != 12:
        raise Refusal("manifest must declare schema 1 and protocol version 12")
    if manifest.get("a2_fingerprint") != A2 or manifest.get("e1_fingerprint") != E1:
        raise Refusal("manifest protocol fingerprints do not equal the frozen candidates")
    if manifest.get("golden_sha256") != GOLDEN:
        raise Refusal("manifest golden SHA does not equal the frozen candidate")
    builds = manifest.get("builds")
    if not isinstance(builds, dict) or set(builds) != {"A", "B"}:
        raise Refusal("manifest must declare exactly builds A and B")
    for name in ("A", "B"):
        build = builds[name]
        if not isinstance(build, dict):
            raise Refusal(f"build {name} is not an object")
        if not HEX64.fullmatch(str(build.get("content_hash", ""))):
            raise Refusal(f"build {name} content_hash is not 64 lowercase hex")
        if not HEX68.fullmatch(str(build.get("payload_hex", ""))):
            raise Refusal(f"build {name} payload_hex is not exact 34-byte lowercase hex")
        if not str(build["payload_hex"]).startswith("0c00"):
            raise Refusal(f"build {name} payload does not start with little-endian v12")
        if not str(build.get("provenance", "")).strip():
            raise Refusal(f"build {name} has no provenance")
        expected_mutation = (
            "none" if name == "A" else
            "Assets/Resources/Data/Armors/Heavy.asset: mass 130 -> 131"
        )
        if build.get("mutation") != expected_mutation:
            raise Refusal(f"build {name} mutation is not the preregistered value")
        for key in ("server_executable", "client_executable"):
            executable = Path(str(build.get(key, "")))
            if not executable.is_absolute():
                raise Refusal(f"build {name} {key} must be absolute")
            if execute and (not executable.is_file() or not os.access(executable, os.X_OK)):
                raise Refusal(f"build {name} {key} is not executable: {executable}")
    if builds["A"]["content_hash"] == builds["B"]["content_hash"]:
        raise Refusal("A and B content hashes must differ")
    if builds["A"]["payload_hex"] == builds["B"]["payload_hex"]:
        raise Refusal("A and B payloads must differ")
    return manifest


def commands(manifest: dict, case: dict[str, str], out: Path, port: int, seconds: int) -> dict:
    builds = manifest["builds"]
    case_out = out / case["case_id"]
    server_trace = case_out / "server.ndjson"
    server_log = case_out / "server.log"
    server = [
        builds[case["server_build"]]["server_executable"], "-batchmode", "-nographics",
        "-role=server", "-address=127.0.0.1", "-listen=0.0.0.0", f"-port={port}",
        f"-tracePath={server_trace}", f"-autoQuitSeconds={seconds * 3 + 25}", "-logFile", str(server_log),
    ]
    incumbent_trace = case_out / "incumbent-client.ndjson"
    incumbent_log = case_out / "incumbent-client.log"
    incumbent = [
        builds[case["incumbent_build"]]["client_executable"], "-batchmode", "-nographics",
        "-role=client", "-address=127.0.0.1", f"-port={port}",
        f"-tracePath={incumbent_trace}", f"-autoQuitSeconds={seconds * 3 + 20}",
        "-logFile", str(incumbent_log),
    ]
    first_trace = case_out / "first-client.ndjson"
    first_log = case_out / "first-client.log"
    first = [
        builds[case["first_client_build"]]["client_executable"], "-batchmode", "-nographics",
        "-role=client", "-address=127.0.0.1", f"-port={port}",
        f"-tracePath={first_trace}", f"-autoQuitSeconds={seconds}", "-logFile", str(first_log),
    ]
    recovery = None
    if case["recovery_client_build"] != "-":
        recovery_trace = case_out / "recovery-client.ndjson"
        recovery_log = case_out / "recovery-client.log"
        recovery = [
            builds[case["recovery_client_build"]]["client_executable"], "-batchmode", "-nographics",
            "-role=client", "-address=127.0.0.1", f"-port={port}",
            f"-tracePath={recovery_trace}", f"-autoQuitSeconds={seconds}", "-logFile", str(recovery_log),
        ]
    return {
        "case": case, "out": str(case_out), "server": server,
        "incumbent": incumbent, "first": first, "recovery": recovery,
    }


def read_events(path: Path) -> list[dict]:
    if not path.is_file() or path.stat().st_size == 0:
        raise Refusal(f"missing trace: {path}")
    events = []
    for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        try:
            event = json.loads(line)
        except json.JSONDecodeError as exc:
            raise Refusal(f"{path}:{number}: invalid NDJSON: {exc}") from exc
        if not isinstance(event, dict):
            raise Refusal(f"{path}:{number}: trace event is not an object")
        events.append(event)
    return events


def wait_for_event(path: Path, name: str, process: subprocess.Popen, timeout: int) -> None:
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if path.is_file() and f'"ev":"{name}"' in path.read_text(encoding="utf-8", errors="replace"):
            return
        if process.poll() is not None:
            raise Refusal(f"process exited before {name}: {process.returncode}")
        time.sleep(0.2)
    raise Refusal(f"timed out waiting for {name}")


def wait_for_event_count(
    path: Path, name: str, count: int, process: subprocess.Popen, timeout: int
) -> None:
    deadline = time.monotonic() + timeout
    needle = f'"ev":"{name}"'
    while time.monotonic() < deadline:
        if path.is_file():
            observed = path.read_text(encoding="utf-8", errors="replace").count(needle)
            if observed >= count:
                return
        if process.poll() is not None:
            raise Refusal(f"process exited before {name} count {count}: {process.returncode}")
        time.sleep(0.2)
    raise Refusal(f"timed out waiting for {name} count {count}")


def stop(process: subprocess.Popen | None) -> None:
    if process is None or process.poll() is not None:
        return
    process.terminate()
    try:
        process.wait(timeout=3)
    except subprocess.TimeoutExpired:
        process.kill()
        process.wait(timeout=3)


def require_full_baseline_truth(path: Path, label: str) -> dict[str, int]:
    events = read_events(path)
    if any(event.get("ev") == "baseline_rejected" for event in events):
        raise Refusal(f"{label}: truth client recorded baseline_rejected")
    received = [
        (index, event) for index, event in enumerate(events)
        if event.get("ev") == "baseline_received" and event.get("full") is True
    ]
    applied = [
        (index, event) for index, event in enumerate(events)
        if event.get("ev") == "baseline_applied" and event.get("full") is True
    ]
    for received_index, received_event in received:
        tick = received_event.get("tick")
        if isinstance(tick, bool) or not isinstance(tick, int) or tick < 0:
            continue
        for applied_index, applied_event in applied:
            if applied_index > received_index and applied_event.get("tick") == tick:
                return {
                    "tick": int(tick),
                    "received_index": received_index,
                    "applied_index": applied_index,
                }
    raise Refusal(
        f"{label}: empty visible-source set or no received-then-applied current full baseline"
    )


def validate_case(
    plan: dict,
    first_status: int,
    recovery_status: int | None,
    server_status: int,
    incumbent_activated_before_first: bool,
    incumbent_alive_through_truth: bool,
) -> dict:
    case = plan["case"]
    events = read_events(Path(plan["out"]) / "server.ndjson")
    rejections = [event for event in events if event.get("ev") == "connection_approval_rejected"]
    activations = [event for event in events if event.get("ev") == "late_join_activated"]
    wrong_reasons = [event for event in rejections if event.get("reason") != "content_hash_mismatch"]
    if not incumbent_activated_before_first or not incumbent_alive_through_truth:
        raise Refusal(f"{case['case_id']}: matching incumbent was not live through the truth probe")
    if len(activations) != 2:
        raise Refusal(
            f"{case['case_id']}: expected exactly incumbent and truth-client activation"
        )
    incumbent_activation, truth_activation = activations
    if incumbent_activation.get("cid") == truth_activation.get("cid"):
        raise Refusal(f"{case['case_id']}: incumbent and truth client share a network id")
    incumbent_index = events.index(incumbent_activation)
    truth_index = events.index(truth_activation)
    if truth_index <= incumbent_index:
        raise Refusal(f"{case['case_id']}: truth activation did not follow incumbent visibility")

    truth_trace = Path(plan["out"]) / (
        "first-client.ndjson" if case["expect_first"] == "approved"
        else "recovery-client.ndjson"
    )
    baseline = require_full_baseline_truth(truth_trace, case["case_id"])

    if case["expect_first"] == "approved":
        if first_status != 0 or server_status != 0 or rejections:
            raise Refusal(f"{case['case_id']}: positive cell did not approve cleanly")
    else:
        if len(rejections) != 1 or wrong_reasons:
            raise Refusal(f"{case['case_id']}: expected exactly one content_hash_mismatch")
        if any(event.get("reason") in ("protocol_version_mismatch", "approval_payload_malformed") for event in events):
            raise Refusal(f"{case['case_id']}: rejection used the wrong compatibility reason")
        if recovery_status != 0 or server_status != 0 or not activations:
            raise Refusal(f"{case['case_id']}: matching recovery did not prove server health")
        rejection_index = events.index(rejections[0])
        if not incumbent_index < rejection_index < truth_index:
            raise Refusal(
                f"{case['case_id']}: required incumbent -> mismatch -> recovery activation order moved"
            )
        if rejections[0].get("cid") in (
            incumbent_activation.get("cid"), truth_activation.get("cid")
        ):
            raise Refusal(f"{case['case_id']}: rejection reused an approved client id")
        rejected_events = read_events(Path(plan["out"]) / "first-client.ndjson")
        if any(event.get("ev") in (
            "baseline_received", "baseline_applied", "late_join_activated"
        ) for event in rejected_events):
            raise Refusal(f"{case['case_id']}: rejected client crossed the D7 truth seam")
    return {
        "case_id": case["case_id"], "result": "passed", "first_exit": first_status,
        "recovery_exit": recovery_status, "server_exit": server_status,
        "rejections": len(rejections), "activations": len(activations),
        "incumbent_cid": incumbent_activation.get("cid"),
        "truth_cid": truth_activation.get("cid"),
        "full_baseline_tick": baseline["tick"],
        "visible_source_count_minimum": 1,
    }


def execute_case(plan: dict, seconds: int) -> dict:
    out = Path(plan["out"])
    if out.exists():
        raise Refusal(f"case output already exists; evidence is never overwritten: {out}")
    out.mkdir(parents=True)
    server = incumbent = first = recovery = None
    try:
        server = subprocess.Popen(plan["server"])
        wait_for_event(out / "server.ndjson", "server_started", server, seconds + 15)
        incumbent = subprocess.Popen(plan["incumbent"])
        wait_for_event_count(
            out / "server.ndjson", "late_join_activated", 1, server, seconds + 20
        )
        if incumbent.poll() is not None:
            raise Refusal(
                f"{plan['case']['case_id']}: incumbent exited after activation: "
                f"{incumbent.returncode}"
            )
        incumbent_activated_before_first = True
        first = subprocess.Popen(plan["first"])
        try:
            first_status = first.wait(timeout=seconds + 20)
        except subprocess.TimeoutExpired as exc:
            raise Refusal(f"{plan['case']['case_id']}: first client timed out") from exc
        if incumbent.poll() is not None:
            raise Refusal(f"{plan['case']['case_id']}: incumbent exited during first client")
        if plan["recovery"] is not None:
            recovery = subprocess.Popen(plan["recovery"])
            try:
                recovery_status = recovery.wait(timeout=seconds + 20)
            except subprocess.TimeoutExpired as exc:
                raise Refusal(f"{plan['case']['case_id']}: recovery client timed out") from exc
        else:
            recovery_status = None
        if incumbent.poll() is not None:
            raise Refusal(f"{plan['case']['case_id']}: incumbent exited before truth completion")
        incumbent_alive_through_truth = True
        stop(incumbent)
        incumbent = None
        try:
            server_status = server.wait(timeout=seconds + 35)
        except subprocess.TimeoutExpired as exc:
            raise Refusal(f"{plan['case']['case_id']}: server timed out") from exc
        return validate_case(
            plan,
            first_status,
            recovery_status,
            server_status,
            incumbent_activated_before_first,
            incumbent_alive_through_truth,
        )
    finally:
        stop(recovery)
        stop(first)
        stop(incumbent)
        stop(server)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--manifest", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    parser.add_argument("--port-base", type=int, default=18420)
    parser.add_argument("--seconds", type=int, default=12)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--check", action="store_true")
    mode.add_argument("--execute", action="store_true")
    args = parser.parse_args()
    try:
        if not 1 <= args.port_base <= 65532 or args.seconds < 8:
            raise Refusal("port-base must leave four valid ports and seconds must be at least 8")
        manifest = load_manifest(args.manifest, args.execute)
        cases = load_cases()
        plans = [
            commands(manifest, case, args.out.resolve(), args.port_base + index, args.seconds)
            for index, case in enumerate(cases)
        ]
        if args.check:
            print(json.dumps({"verdict": "matrix-ready", "plans": plans}, indent=2))
            return 0
        if args.out.exists():
            raise Refusal("matrix output root already exists; evidence is never overwritten")
        args.out.mkdir(parents=True)
        results = [execute_case(plan, args.seconds) for plan in plans]
        summary = {
            "schema": 1, "verdict": "passed", "protocol_version": 12,
            "a2_fingerprint": A2, "e1_fingerprint": E1, "cases": results,
        }
        (args.out / "summary.json").write_text(
            json.dumps(summary, indent=2, sort_keys=True) + "\n", encoding="utf-8"
        )
        print(json.dumps(summary, sort_keys=True))
        return 0
    except (Refusal, OSError, ValueError) as exc:
        print(json.dumps({"verdict": "refused", "message": str(exc)}, sort_keys=True), file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
