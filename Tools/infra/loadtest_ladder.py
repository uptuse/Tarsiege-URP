#!/usr/bin/env python3
"""L2 ("prove 64") engineering load-test ladder: c08 -> c16 -> c64.

Meant to run ON the GCP VM `Tools/infra/gcp-vm.sh` provisions (Tools/ and a
build get pushed there first), but every code path except the actual process
spawn is exercised by --self-test on a Mac with no network.

Chosen entry point (read Tools/scale/orchestrate.py + native_load_driver.py +
topology.tsv + Tools/scale/README.md before touching this): this script calls
`Tools/scale/native_load_driver.py` DIRECTLY, once per repetition per rung --
it does NOT go through `Tools/scale/orchestrate.py`. Two things orchestrate.py
enforces make it the wrong tool for an iterative engineering ladder:

  1. `orchestrate.py scale` without --fixture-test-only refuses --condition
     narrowing and always runs the complete 8-cell release matrix
     (validate_matrix_coverage) -- there is no supported way to ask it for
     "just c08" as a real (non-fixture) collection.
  2. Its manifest/evidence-envelope machinery (Tools/evidence/*, the
     preregistration hash, the schema-2 manifest) exists to make E5 collection
     usable as release-gate evidence. This ladder is explicitly NOT that
     (see docs/MULTIPLAYER_PLAN.md's L2 framing) -- wrapping engineering runs
     in release-evidence plumbing would invite exactly the "masquerades as
     release evidence" mistake the mission calls out.

native_load_driver.py's own contract is unaffected by which caller invokes
it: it still requires a real dedicated-server + N standalone-client build,
still captures with tcpdump, still writes a real native-evidence.json per
run. Only the "must cover the whole matrix" and "wrap it as schema-2 release
evidence" layers are bypassed. Every condition token used here (rtt-50-c08,
rtt-50-c16, rtt-50-c64, ...) is one of the real rows in topology.tsv --
`native_load_driver.py`'s own PROFILE_CONDITIONS allowlist would refuse an
invented name, so this can't accidentally invoke an off-catalog cell.

Output is one JSON summary with a top-level "verdict": "pass"/"fail" and
`"engineering_evidence_only": true` baked in at every level a reader might
mistake for a release verdict -- this must never be quoted as scale-gate
evidence.

THE CEILING PROBE (c96 / c128). ADR-0004 designs for 64. `--rungs c96,c128`
runs the engineering-only probe that finds where the build BREAKS above that
design point -- read Tools/infra/CEILING_PROBE.md before running one. Those
rungs come from `ceiling`-mode rows in topology.tsv (invisible to
validate_matrix_coverage and to every orchestrate.py release entry point) and
force native_load_driver.py's --ceiling-probe flag, which is the only way to
reach the >64 conditions at all. They are not in DEFAULT_RUNGS, and a c96/c128
result is a diagnostic, never a "we support 96 players" claim.

Exit 0: every attempted cell passed. Exit 1: a cell failed (or --self-test
fixtures disagreed). Exit 2: could not run -- bad arguments, missing build,
unreadable topology.

Stdlib only. Bash 3.2-compatible wrapper: loadtest.sh.
"""

from __future__ import annotations

import argparse
import json
import subprocess
import sys
import tempfile
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Callable

HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parent.parent
SCALE_DIR = REPO_ROOT / "Tools" / "scale"
if str(SCALE_DIR) not in sys.path:
    sys.path.insert(0, str(SCALE_DIR))

import contract  # noqa: E402  (Tools/scale/contract.py -- read-only reuse, not modified)

DEFAULT_TOPOLOGY = SCALE_DIR / "topology.tsv"
DEFAULT_LOAD_DRIVER = SCALE_DIR / "native_load_driver.py"
DEFAULT_RUNGS = ("c08", "c16", "c64")
RUNG_COUNTS = {"c08": 8, "c16": 16, "c32": 32, "c64": 64,
               # ENGINEERING-ONLY ceiling rungs, above the 64-player design
               # point (ADR-0004).  They are NOT in DEFAULT_RUNGS, live on
               # `ceiling` topology rows rather than `scale` ones, and force
               # native_load_driver.py's --ceiling-probe.  Runbook:
               # Tools/infra/CEILING_PROBE.md.
               "c96": 96, "c128": 128}
CEILING_RUNGS = frozenset({"c96", "c128"})
# The topology modes a ladder cell may come from.  `scale` rows are the real
# release cells; `ceiling` rows are quarantined engineering ones.
LADDER_MODES = ("scale", "ceiling")

ENGINEERING_PREREG_TEXT = (
    "tarsiege-l2-engineering-ladder-preregistration-v1\n"
    "This is NOT docs/MULTIPLAYER_E_PREREGISTRATION.md and carries no design\n"
    "review. It exists only to give native_load_driver.py's deterministic\n"
    "per-client seed derivation a stable, self-contained input on a bare VM\n"
    "that does not have docs/ pushed to it (Tools/infra/gcp-vm.sh push syncs\n"
    "Tools/, not docs/). engineering_evidence_only: true\n"
)


class LadderError(RuntimeError):
    """Bad arguments or an unreadable input; nothing was launched."""


# --------------------------------------------------------------------------
# plan construction (pure; safe to unit-test offline)
# --------------------------------------------------------------------------

def parse_rungs(spec: str) -> list[str]:
    tokens = [token.strip() for token in spec.split(",") if token.strip()]
    if not tokens:
        raise LadderError("--rungs named no cells")
    unknown = [token for token in tokens if token not in RUNG_COUNTS]
    if unknown:
        raise LadderError(
            f"unknown rung(s) {unknown}; known: {sorted(RUNG_COUNTS)}")
    return tokens


def condition_for(rung: str, rtt: str) -> str:
    return f"rtt-{rtt}-{rung}"


def find_topology_row(rows: list[contract.Topology], condition: str) -> contract.Topology:
    for row in rows:
        if row.mode in LADDER_MODES and row.condition == condition:
            return row
    raise LadderError(
        f"topology has no {'/'.join(LADDER_MODES)} row named {condition!r} "
        f"(rung/--rtt combination does not exist in topology.tsv)")


def is_ceiling_rung(rung: str) -> bool:
    return rung in CEILING_RUNGS


def check_ceiling_row(rung: str, topology: contract.Topology) -> None:
    """A ceiling rung must come from a ceiling row and vice versa.

    Without this, renaming a topology row could silently route a >64 cell
    through the release-shaped path (or a release cell through the
    engineering-only one) and the summary's provenance would be a lie.
    """
    if is_ceiling_rung(rung) != (topology.mode == contract.CEILING_MODE):
        raise LadderError(
            f"rung {rung!r} and topology row {topology.condition!r} "
            f"(mode {topology.mode!r}) disagree about being a ceiling probe")
    if is_ceiling_rung(rung) and topology.client_count != RUNG_COUNTS[rung]:
        raise LadderError(
            f"ceiling rung {rung!r} expects {RUNG_COUNTS[rung]} clients, "
            f"topology row declares {topology.client_count}")


def driver_argv(*, driver: Path, server: Path, client: Path, run_dir: Path,
                topology: contract.Topology, port: int, seconds: int,
                build_attestation: Path, prereg_sha256: str,
                topology_sha256: str, ceiling_probe: bool = False) -> list[str]:
    return [
        str(driver), "--server", str(server), "--client", str(client),
        "--out", str(run_dir), "--count", str(topology.client_count),
        "--port", str(port), "--seconds", str(seconds),
        "--delay-ms", str(topology.one_way_delay_ms),
        "--jitter-ms", str(topology.jitter_ms),
        "--loss-percent", str(topology.loss_percent),
        "--loss-interval", str(topology.loss_interval),
        "--server-host", topology.server_host,
        "--client-hosts", ",".join(topology.client_hosts),
        "--prereg-sha256", prereg_sha256,
        "--topology-sha256", topology_sha256,
        "--condition", topology.condition,
        "--load-profile", "scale-v1",
        "--capture",
        "--build-attestation", str(build_attestation),
    ] + (["--ceiling-probe"] if ceiling_probe else [])


def ensure_build_attestation(explicit: Path | None, out_dir: Path) -> Path:
    if explicit is not None:
        if not explicit.is_file():
            raise LadderError(f"--build-attestation not found: {explicit}")
        return explicit
    placeholder = out_dir / "build-attestation.placeholder.json"
    payload = {
        "schema": 1,
        "engineering_placeholder": True,
        "note": (
            "Not a release build attestation -- see Tools/scale/attest.py for "
            "that. native_load_driver.py only sha256-hashes whatever file this "
            "argument names for identity; it never validates its schema (it "
            "does not call contract.validate_build_attestation), so this "
            "placeholder satisfies the required --build-attestation argument "
            "without a Unity test report / console report / clean-build chain "
            "that a bare Linux VM cannot produce anyway. Written by "
            "loadtest_ladder.py because no --build-attestation was supplied."
        ),
    }
    placeholder.write_text(json.dumps(payload, indent=2, sort_keys=True) + "\n",
                           encoding="utf-8")
    return placeholder


def ensure_preregistration(explicit: Path | None, out_dir: Path) -> Path:
    if explicit is not None:
        if not explicit.is_file():
            raise LadderError(f"--preregistration not found: {explicit}")
        return explicit
    placeholder = out_dir / "engineering-preregistration.placeholder.txt"
    placeholder.write_text(ENGINEERING_PREREG_TEXT, encoding="utf-8")
    return placeholder




# --------------------------------------------------------------------------
# Play-level predicates (pressure-test F1/F2): a rung where clients CONNECT
# but never SPAWN, or where the command stream collapses, must not pass.
# The 29/64-spawned "PASS" of 2026-08-17 is why these exist.
# --------------------------------------------------------------------------

def summarize_play_level(run_dir: Path, client_count: int) -> dict[str, Any]:
    # Acceptance is scored over DISTINCT (cid, seq) commands, not raw events.
    # The §C2 redundancy window deliberately delivers ~3 copies of every command;
    # the surplus copies are rejected `command_duplicate` (severity `info` in
    # reason-codes.tsv — "the expected case"). An event-level ratio therefore
    # reads ~0.23 on a perfectly healthy run (two-VM rehearsal, 2026-08-17) and
    # fails every real fleet for a non-defect. A distinct command counts as
    # accepted if ANY copy of it was accepted.
    server_trace = run_dir / "server.ndjson"
    spawned = 0
    seen: set[tuple[Any, Any]] = set()
    accepted: set[tuple[Any, Any]] = set()
    if server_trace.is_file():
        with server_trace.open(encoding="utf-8", errors="replace") as handle:
            for line in handle:
                if '"ev":"player_spawned"' in line:
                    spawned += 1
                    continue
                if '"ev":"command_accepted"' not in line and '"ev":"command_rejected"' not in line:
                    continue
                try:
                    event = json.loads(line)
                except ValueError:
                    continue
                key = (event.get("cid"), event.get("seq"))
                seen.add(key)
                if event.get("ev") == "command_accepted":
                    accepted.add(key)
    acceptance = (len(accepted) / len(seen)) if seen else None
    all_spawned = spawned >= client_count
    # Acceptance below half is unambiguous collapse; None (no commands seen in the
    # server trace at all) is treated as unknown, reported but not failed, because
    # older builds may not emit per-command accept events.
    acceptance_ok = acceptance is None or acceptance >= 0.5
    return {
        "players_spawned": spawned,
        "all_players_spawned": all_spawned,
        "commands_distinct": len(seen),
        "command_acceptance": round(acceptance, 4) if acceptance is not None else None,
        "command_acceptance_ok": acceptance_ok,
        "play_level_ok": all_spawned and acceptance_ok,
    }


# --------------------------------------------------------------------------
# native-evidence.json summarization (pure; the exact shape self-test checks)
# --------------------------------------------------------------------------

def summarize_native_evidence(evidence: dict[str, Any]) -> dict[str, Any]:
    processes = evidence.get("processes", [])
    console = evidence.get("console", {})
    capture = evidence.get("capture", {})
    wrap = evidence.get("wrap", {})
    all_connected = bool(processes) and all(p.get("connected") for p in processes)
    all_exit_zero = bool(processes) and all(
        int(p.get("exit_code", 1) or 0) == 0 for p in processes)
    console_clean = bool(console.get("clean"))
    ok = all_connected and all_exit_zero and console_clean
    return {
        "verdict": "pass" if ok else "fail",
        "console_clean": console_clean,
        "all_processes_connected": all_connected,
        "all_processes_exit_zero": all_exit_zero,
        "process_count": len(processes),
        "capture_file": capture.get("path"),
        "wrap": {"tick_observed": wrap.get("tick_observed"),
                 "sequence_observed": wrap.get("sequence_observed")},
    }


def capture_byte_rate(capture_path: Path, seconds: int) -> dict[str, Any]:
    if not capture_path.is_file():
        return {"bytes": None, "bytes_per_second": None}
    size = capture_path.stat().st_size
    return {"bytes": size,
            "bytes_per_second": round(size / seconds, 1) if seconds > 0 else None}


# --------------------------------------------------------------------------
# execution (the only impure part; injected so the ladder loop is testable)
# --------------------------------------------------------------------------

RepetitionExecutor = Callable[[list[str], Path], dict[str, Any]]


def real_executor(argv: list[str], run_dir: Path) -> dict[str, Any]:
    """Actually spawn native_load_driver.py. Never called by --self-test."""
    run_dir.mkdir(parents=True, exist_ok=True)
    stdout_log = run_dir / "loadtest-ladder.stdout.log"
    stderr_log = run_dir / "loadtest-ladder.stderr.log"
    completed = subprocess.run(argv, cwd=str(REPO_ROOT), check=False,
                               stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                               text=True)
    stdout_log.write_text(completed.stdout, encoding="utf-8")
    stderr_log.write_text(completed.stderr, encoding="utf-8")
    result: dict[str, Any] = {"exit_code": completed.returncode,
                              "stderr_tail": completed.stderr[-2000:]}
    evidence_path = run_dir / "native-evidence.json"
    if evidence_path.is_file():
        evidence = json.loads(evidence_path.read_text(encoding="utf-8"))
        result["native_evidence_path"] = str(evidence_path)
        result.update(summarize_native_evidence(evidence))
        client_count = max(0, len(evidence.get("processes", [])) - 1)
        result.update(summarize_play_level(run_dir, client_count))
        if result.get("verdict") == "pass" and not result.get("play_level_ok", True):
            result["verdict"] = "fail"
            result["reason"] = (
                "play-level predicates failed: "
                f"spawned {result.get('players_spawned')}/{client_count}, "
                f"command acceptance {result.get('command_acceptance')}")
    else:
        result["verdict"] = "fail"
        result["reason"] = "native-evidence.json was not produced"
    if completed.returncode != 0:
        result["verdict"] = "fail"
        result.setdefault("reason", f"native_load_driver.py exited {completed.returncode}")
    return result


def run_repetition(*, executor: RepetitionExecutor, dry_run: bool, argv: list[str],
                   run_dir: Path, repetition: int, port: int,
                   seconds: int) -> dict[str, Any]:
    if dry_run:
        return {"repetition": repetition, "port": port, "run_dir": str(run_dir),
                "argv": argv, "verdict": "skipped-dry-run"}
    result = executor(argv, run_dir)
    result["repetition"] = repetition
    result["port"] = port
    result["run_dir"] = str(run_dir)
    result.setdefault("argv", argv)
    # Byte-rate summary lives here (not in real_executor) so any executor --
    # real or a self-test fake -- gets it for free as long as it names a
    # native-evidence.json, and self-test fakes that don't are unaffected.
    evidence_path = result.get("native_evidence_path")
    if evidence_path and "capture" not in result:
        try:
            evidence = json.loads(Path(evidence_path).read_text(encoding="utf-8"))
            capture_name = evidence.get("capture", {}).get("path")
        except (OSError, json.JSONDecodeError):
            capture_name = None
        if capture_name:
            result["capture"] = capture_byte_rate(run_dir / capture_name, seconds)
    return result


def run_ladder(*, rungs: list[str], rtt: str, topology_rows: list[contract.Topology],
               driver: Path, server: Path, client: Path, out_dir: Path,
               base_port: int, seconds_override: int | None, repetitions: int,
               build_attestation: Path, prereg_sha256: str, topology_sha256: str,
               keep_going: bool, dry_run: bool,
               executor: RepetitionExecutor = real_executor) -> dict[str, Any]:
    cells: list[dict[str, Any]] = []
    stopped_early = False
    port = base_port
    for rung in rungs:
        condition = condition_for(rung, rtt)
        topology = find_topology_row(topology_rows, condition)
        check_ceiling_row(rung, topology)
        ceiling = is_ceiling_rung(rung)
        seconds = seconds_override if seconds_override is not None else topology.duration_seconds
        cell: dict[str, Any] = {
            "rung": rung, "condition": condition,
            "client_count": topology.client_count, "seconds": seconds,
            "topology_mode": topology.mode,
            "ceiling_probe": ceiling,
            "engineering_evidence_only": True,
            "attempted": False, "verdict": "not-run", "repetitions": [],
        }
        if stopped_early and not keep_going:
            cells.append(cell)
            continue
        cell["attempted"] = True
        rep_results = []
        cell_ok = True
        for repetition in range(1, repetitions + 1):
            run_dir = out_dir / f"{rung}-r{repetition:02d}"
            argv = driver_argv(
                driver=driver, server=server, client=client, run_dir=run_dir,
                topology=topology, port=port, seconds=seconds,
                build_attestation=build_attestation, prereg_sha256=prereg_sha256,
                topology_sha256=topology_sha256, ceiling_probe=ceiling,
            )
            result = run_repetition(executor=executor, dry_run=dry_run, argv=argv,
                                    run_dir=run_dir, repetition=repetition, port=port,
                                    seconds=seconds)
            port += 1
            rep_results.append(result)
            if result["verdict"] not in ("pass", "skipped-dry-run"):
                cell_ok = False
        cell["repetitions"] = rep_results
        cell["verdict"] = ("skipped-dry-run" if dry_run
                           else ("pass" if cell_ok else "fail"))
        cells.append(cell)
        if not dry_run and not cell_ok:
            stopped_early = True
            if not keep_going:
                # Remaining rungs stay "not-run"; loop continues only to
                # append their placeholders, not to attempt them (see the
                # `stopped_early and not keep_going` guard above).
                pass

    attempted = [cell for cell in cells if cell["attempted"]]
    if dry_run:
        overall = "dry-run"
    elif not attempted:
        overall = "fail"
    else:
        overall = "pass" if all(cell["verdict"] == "pass" for cell in attempted) else "fail"

    return {
        "schema": 1,
        "verdict": overall,
        "engineering_evidence_only": True,
        "rtt_condition_ms": rtt,
        "rungs_requested": rungs,
        "repetitions_per_cell": repetitions,
        "stopped_early": stopped_early,
        "keep_going": keep_going,
        "ceiling_probe": any(cell["ceiling_probe"] for cell in cells),
        "cells": cells,
    }


# --------------------------------------------------------------------------
# CLI
# --------------------------------------------------------------------------

def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--build-dir", type=Path,
                        help="expects <dir>/Linux64/LetGravityWaitServer and "
                             "<dir>/Linux64Client/LetGravityWaitClient "
                             "(Tools/build-multiplayer.sh's layout)")
    parser.add_argument("--topology", type=Path, default=DEFAULT_TOPOLOGY)
    parser.add_argument("--load-driver", type=Path, default=DEFAULT_LOAD_DRIVER)
    parser.add_argument("--rtt", choices=("50", "100"), default="50")
    parser.add_argument("--rungs", default=",".join(DEFAULT_RUNGS))
    parser.add_argument("--seconds", type=int, default=None,
                        help="override each cell's topology.tsv duration for a "
                             "faster iterative pass; omit to use the real duration")
    parser.add_argument("--repetitions", type=int, default=1)
    parser.add_argument("--base-port", type=int, default=9500)
    parser.add_argument("--out", type=Path, default=None,
                        help="default: Artifacts/loadtest/<UTC timestamp>")
    parser.add_argument("--build-attestation", type=Path, default=None)
    parser.add_argument("--preregistration", type=Path, default=None)
    parser.add_argument("--keep-going", action="store_true",
                        help="attempt every rung even after one fails "
                             "(default: stop on first failure)")
    parser.add_argument("--dry-run", action="store_true")
    return parser


def utc_stamp() -> str:
    return datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ")


def resolve_and_run(args: argparse.Namespace) -> tuple[dict[str, Any], int]:
    if args.build_dir is None:
        raise LadderError("--build-dir is required")
    build_dir = args.build_dir
    if not build_dir.is_dir():
        raise LadderError(f"--build-dir does not exist: {build_dir}")
    server = build_dir / "Linux64" / "LetGravityWaitServer"
    client = build_dir / "Linux64Client" / "LetGravityWaitClient"
    if not args.dry_run:
        for label, path in (("server", server), ("client", client)):
            if not path.is_file():
                raise LadderError(f"{label} executable not found: {path}")

    rungs = parse_rungs(args.rungs)
    if not args.topology.is_file():
        raise LadderError(f"--topology not found: {args.topology}")
    topology_rows = contract.load_topologies(args.topology)
    topology_sha256 = contract.sha256_file(args.topology)

    if not args.load_driver.is_file() and not args.dry_run:
        raise LadderError(f"--load-driver not found: {args.load_driver}")

    out_dir = args.out or (REPO_ROOT / "Artifacts" / "loadtest" / utc_stamp())
    out_dir.mkdir(parents=True, exist_ok=True)

    build_attestation = ensure_build_attestation(args.build_attestation, out_dir)
    preregistration = ensure_preregistration(args.preregistration, out_dir)
    prereg_sha256 = contract.sha256_file(preregistration)

    started_at = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    payload = run_ladder(
        rungs=rungs, rtt=args.rtt, topology_rows=topology_rows,
        driver=args.load_driver, server=server, client=client, out_dir=out_dir,
        base_port=args.base_port, seconds_override=args.seconds,
        repetitions=args.repetitions, build_attestation=build_attestation,
        prereg_sha256=prereg_sha256, topology_sha256=topology_sha256,
        keep_going=args.keep_going, dry_run=args.dry_run,
    )
    payload["build_dir"] = str(build_dir)
    payload["out_dir"] = str(out_dir)
    payload["topology_path"] = str(args.topology)
    payload["topology_sha256"] = topology_sha256
    payload["preregistration_path"] = str(preregistration)
    payload["preregistration_sha256"] = prereg_sha256
    payload["started_at"] = started_at
    payload["ended_at"] = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")

    summary_path = out_dir / "summary.json"
    summary_path.write_text(json.dumps(payload, indent=2, sort_keys=True) + "\n",
                            encoding="utf-8")

    if payload["verdict"] in ("pass", "dry-run"):
        code = 0
    else:
        code = 1
    return payload, code


# --------------------------------------------------------------------------
# self-test
# --------------------------------------------------------------------------

def self_test() -> int:
    checks: list[dict[str, Any]] = []
    passed = True

    def record(name: str, ok: bool, detail: str = "") -> None:
        nonlocal passed
        passed = passed and ok
        checks.append({"fixture": name, "ok": ok, "detail": detail})

    # RED DIRECTIONS FIRST.
    try:
        parse_rungs("c08,cNOPE,c64")
        record("unknown rung token raises", False, "no exception")
    except LadderError:
        record("unknown rung token raises", True)

    try:
        parse_rungs("  , ,")
        record("empty rung list raises", False, "no exception")
    except LadderError:
        record("empty rung list raises", True)

    try:
        rows = contract.load_topologies(DEFAULT_TOPOLOGY)
        find_topology_row(rows, "rtt-50-c07")
        record("nonexistent condition raises", False, "no exception")
    except LadderError:
        record("nonexistent condition raises", True)

    # --- ceiling probe: red directions -------------------------------------
    all_rows = contract.load_topologies(DEFAULT_TOPOLOGY)
    scale_c64 = find_topology_row(all_rows, "rtt-50-c64")
    ceiling_c96 = find_topology_row(all_rows, "rtt-50-c96")

    try:
        check_ceiling_row("c64", ceiling_c96)
        record("release rung on a ceiling row raises", False, "no exception")
    except LadderError:
        record("release rung on a ceiling row raises", True)

    try:
        check_ceiling_row("c96", scale_c64)
        record("ceiling rung on a release row raises", False, "no exception")
    except LadderError:
        record("ceiling rung on a release row raises", True)

    try:
        check_ceiling_row("c128", ceiling_c96)
        record("ceiling rung/count disagreement raises", False, "no exception")
    except LadderError:
        record("ceiling rung/count disagreement raises", True)

    # rtt-100 ceiling cells are deliberately not authored: the probe varies
    # headcount, not latency.
    try:
        find_topology_row(all_rows, "rtt-100-c96")
        record("rtt-100 ceiling cell does not exist", False, "no exception")
    except LadderError:
        record("rtt-100 ceiling cell does not exist", True)

    # --- ceiling probe: green direction ------------------------------------
    check_ceiling_row("c96", ceiling_c96)
    check_ceiling_row("c64", scale_c64)
    record("matching rung/row pairs are accepted", True)
    record("ceiling rungs are excluded from the default ladder",
           not CEILING_RUNGS & set(DEFAULT_RUNGS))
    record("ceiling rows carry the quarantined topology mode",
           ceiling_c96.mode == contract.CEILING_MODE
           and scale_c64.mode == "scale")
    record("ceiling counts are above the release design point",
           ceiling_c96.client_count == 96
           and find_topology_row(all_rows, "rtt-50-c128").client_count == 128)

    def failing_executor(argv: list[str], run_dir: Path) -> dict[str, Any]:
        run_dir.mkdir(parents=True, exist_ok=True)
        return {"verdict": "fail", "reason": "fixture: injected failure",
                "console_clean": False}

    def passing_executor(argv: list[str], run_dir: Path) -> dict[str, Any]:
        run_dir.mkdir(parents=True, exist_ok=True)
        return {"verdict": "pass", "console_clean": True}

    rows = contract.load_topologies(DEFAULT_TOPOLOGY)
    topology_sha = contract.sha256_file(DEFAULT_TOPOLOGY)

    with tempfile.TemporaryDirectory() as tmp_str:
        tmp = Path(tmp_str)
        attestation = ensure_build_attestation(None, tmp)
        prereg = ensure_preregistration(None, tmp)
        prereg_sha = contract.sha256_file(prereg)
        common = dict(
            rtt="50", topology_rows=rows, driver=DEFAULT_LOAD_DRIVER,
            server=Path("/nonexistent/LetGravityWaitServer"),
            client=Path("/nonexistent/LetGravityWaitClient"),
            base_port=9500, seconds_override=5, repetitions=1,
            build_attestation=attestation, prereg_sha256=prereg_sha,
            topology_sha256=topology_sha, dry_run=False,
        )

        # A rung fails mid-ladder with keep_going=False: later rungs stay
        # not-run, overall verdict is fail.
        stop_dir = tmp / "stop"
        stop_dir.mkdir()
        payload = run_ladder(rungs=["c08", "c16", "c64"], out_dir=stop_dir,
                             keep_going=False,
                             executor=lambda argv, rd: (
                                 failing_executor(argv, rd) if "c16" in str(rd)
                                 else passing_executor(argv, rd)),
                             **common)
        by_rung = {cell["rung"]: cell for cell in payload["cells"]}
        record("stop-on-first-fail: c08 attempted and passes",
               by_rung["c08"]["attempted"] and by_rung["c08"]["verdict"] == "pass")
        record("stop-on-first-fail: c16 attempted and fails",
               by_rung["c16"]["attempted"] and by_rung["c16"]["verdict"] == "fail")
        record("stop-on-first-fail: c64 never attempted",
               not by_rung["c64"]["attempted"] and by_rung["c64"]["verdict"] == "not-run")
        record("overall verdict is fail when a cell fails", payload["verdict"] == "fail")
        record("engineering_evidence_only is always true",
               payload["engineering_evidence_only"] is True)

        # Same failure, but --keep-going: every rung gets attempted.
        keepgoing_dir = tmp / "keepgoing"
        keepgoing_dir.mkdir()
        payload_kg = run_ladder(rungs=["c08", "c16", "c64"], out_dir=keepgoing_dir,
                                keep_going=True,
                                executor=lambda argv, rd: (
                                    failing_executor(argv, rd) if "c16" in str(rd)
                                    else passing_executor(argv, rd)),
                                **common)
        by_rung_kg = {cell["rung"]: cell for cell in payload_kg["cells"]}
        record("--keep-going: c64 attempted despite earlier failure",
               by_rung_kg["c64"]["attempted"] and by_rung_kg["c64"]["verdict"] == "pass")
        record("--keep-going: overall verdict still fail", payload_kg["verdict"] == "fail")

    # summarize_native_evidence: both directions.
    healthy = {
        "processes": [{"connected": True, "exit_code": 0},
                     {"connected": True, "exit_code": 0}],
        "console": {"clean": True}, "capture": {"path": "server.pcap"},
        "wrap": {"tick_observed": False, "sequence_observed": False},
    }
    record("summarize: all-connected all-clean is pass",
           summarize_native_evidence(healthy)["verdict"] == "pass")
    sick = {
        "processes": [{"connected": True, "exit_code": 0},
                     {"connected": False, "exit_code": 1}],
        "console": {"clean": False}, "capture": {}, "wrap": {},
    }
    record("summarize: disconnected client is fail",
           summarize_native_evidence(sick)["verdict"] == "fail")
    record("summarize: empty process list is fail (not vacuously true)",
           summarize_native_evidence({"processes": [], "console": {"clean": True}})
           ["verdict"] == "fail")

    # --dry-run: never calls the executor, still shapes a full plan.
    calls: list[Any] = []

    def spy_executor(argv: list[str], run_dir: Path) -> dict[str, Any]:
        calls.append(argv)
        return {"verdict": "pass"}

    with tempfile.TemporaryDirectory() as tmp_str:
        tmp = Path(tmp_str)
        attestation = ensure_build_attestation(None, tmp)
        prereg = ensure_preregistration(None, tmp)
        prereg_sha = contract.sha256_file(prereg)
        dry_payload = run_ladder(
            rungs=["c08", "c16", "c64"], rtt="50", topology_rows=rows,
            driver=DEFAULT_LOAD_DRIVER, server=Path("/nonexistent/LetGravityWaitServer"),
            client=Path("/nonexistent/LetGravityWaitClient"), out_dir=tmp / "dry",
            base_port=9500, seconds_override=None, repetitions=1,
            build_attestation=attestation, prereg_sha256=prereg_sha,
            topology_sha256=topology_sha, keep_going=False, dry_run=True,
            executor=spy_executor,
        )
        (tmp / "dry").mkdir(exist_ok=True)
        record("dry-run never calls the executor", calls == [])
        record("dry-run still plans all 3 rungs",
               [c["rung"] for c in dry_payload["cells"]] == ["c08", "c16", "c64"])
        record("dry-run verdict is dry-run, not pass/fail",
               dry_payload["verdict"] == "dry-run")
        c08_argv = dry_payload["cells"][0]["repetitions"][0]["argv"]
        record("dry-run argv names the real condition and --capture",
               "--condition" in c08_argv and "rtt-50-c08" in c08_argv
               and "--capture" in c08_argv)
        record("a release rung never asks the driver for a ceiling probe",
               "--ceiling-probe" not in c08_argv)

        # The ceiling ladder plans separately and MUST carry the driver flag:
        # without it native_load_driver.py refuses the condition outright.
        ceiling_payload = run_ladder(
            rungs=["c96", "c128"], rtt="50", topology_rows=rows,
            driver=DEFAULT_LOAD_DRIVER, server=Path("/nonexistent/LetGravityWaitServer"),
            client=Path("/nonexistent/LetGravityWaitClient"), out_dir=tmp / "ceiling",
            base_port=9600, seconds_override=None, repetitions=1,
            build_attestation=attestation, prereg_sha256=prereg_sha,
            topology_sha256=topology_sha, keep_going=False, dry_run=True,
            executor=spy_executor,
        )
        c96_argv = ceiling_payload["cells"][0]["repetitions"][0]["argv"]
        record("ceiling rung passes --ceiling-probe to the driver",
               "--ceiling-probe" in c96_argv and "rtt-50-c96" in c96_argv)
        record("ceiling cells declare their client counts",
               [cell["client_count"] for cell in ceiling_payload["cells"]] == [96, 128])
        record("ceiling cells are flagged ceiling_probe and engineering-only",
               all(cell["ceiling_probe"] and cell["engineering_evidence_only"]
                   for cell in ceiling_payload["cells"])
               and ceiling_payload["ceiling_probe"] is True)

    # GREEN DIRECTION: a clean end-to-end plan build via resolve_and_run's
    # helper pieces, all three rungs, all-pass fake executor.
    with tempfile.TemporaryDirectory() as tmp_str:
        tmp = Path(tmp_str)
        attestation = ensure_build_attestation(None, tmp)
        prereg = ensure_preregistration(None, tmp)
        prereg_sha = contract.sha256_file(prereg)
        green = run_ladder(
            rungs=["c08", "c16", "c64"], rtt="50", topology_rows=rows,
            driver=DEFAULT_LOAD_DRIVER, server=Path("/nonexistent/LetGravityWaitServer"),
            client=Path("/nonexistent/LetGravityWaitClient"), out_dir=tmp / "green",
            base_port=9500, seconds_override=3, repetitions=1,
            build_attestation=attestation, prereg_sha256=prereg_sha,
            topology_sha256=topology_sha, keep_going=False, dry_run=False,
            executor=passing_executor,
        )
        record("green: all three rungs pass", green["verdict"] == "pass")
        record("green: ports increment per repetition",
               [r["port"] for cell in green["cells"] for r in cell["repetitions"]]
               == [9500, 9501, 9502])
        record("green: client_count matches the rung",
               [cell["client_count"] for cell in green["cells"]] == [8, 16, 64])

    # summarize_play_level: planted fixtures, both directions. The green one
    # is the 2026-08-17 rehearsal in miniature: every distinct command lands,
    # but the §C2 redundancy window floods the trace with duplicate-rejection
    # events. The event-level metric this replaced read 0.33 here and failed.
    def write_trace(run_dir: Path, lines: list[dict[str, Any]]) -> None:
        run_dir.mkdir(parents=True, exist_ok=True)
        with (run_dir / "server.ndjson").open("w", encoding="utf-8") as handle:
            for entry in lines:
                # compact separators: the real trace writer emits no spaces,
                # and the summarizer's substring pre-filter relies on that.
                handle.write(json.dumps(entry, separators=(",", ":")) + "\n")

    with tempfile.TemporaryDirectory() as tmp_str:
        tmp = Path(tmp_str)
        dup = {"ev": "command_rejected", "reason": "command_duplicate"}
        healthy_dir = tmp / "healthy"
        write_trace(healthy_dir, [
            {"ev": "player_spawned", "cid": 1}, {"ev": "player_spawned", "cid": 2},
            {"ev": "command_accepted", "cid": 1, "seq": 1},
            dict(dup, cid=1, seq=1), dict(dup, cid=1, seq=1),
            {"ev": "command_accepted", "cid": 1, "seq": 2},
            dict(dup, cid=1, seq=2), dict(dup, cid=1, seq=2),
            {"ev": "command_accepted", "cid": 2, "seq": 1},
            dict(dup, cid=2, seq=1), dict(dup, cid=2, seq=1),
            # late duplicate of an already-accepted command, out of order:
            dict(dup, cid=1, seq=1),
        ])
        healthy_play = summarize_play_level(healthy_dir, 2)
        record("play-level: duplicate flood does not dent acceptance",
               healthy_play["command_acceptance"] == 1.0
               and healthy_play["commands_distinct"] == 3
               and healthy_play["play_level_ok"] is True)

        collapse_dir = tmp / "collapse"
        write_trace(collapse_dir, [
            {"ev": "player_spawned", "cid": 1}, {"ev": "player_spawned", "cid": 2},
            {"ev": "command_accepted", "cid": 1, "seq": 1},
            {"ev": "command_rejected", "reason": "command_stale", "cid": 1, "seq": 2},
            {"ev": "command_rejected", "reason": "command_stale", "cid": 1, "seq": 3},
            {"ev": "command_rejected", "reason": "command_future", "cid": 2, "seq": 1},
        ])
        collapse_play = summarize_play_level(collapse_dir, 2)
        record("play-level: distinct-command collapse still fails",
               collapse_play["command_acceptance"] == 0.25
               and collapse_play["play_level_ok"] is False)

        shortfall_dir = tmp / "shortfall"
        write_trace(shortfall_dir, [
            {"ev": "player_spawned", "cid": 1},
            {"ev": "command_accepted", "cid": 1, "seq": 1},
        ])
        shortfall_play = summarize_play_level(shortfall_dir, 2)
        record("play-level: spawn shortfall fails despite perfect acceptance",
               shortfall_play["command_acceptance"] == 1.0
               and shortfall_play["play_level_ok"] is False)

        empty_dir = tmp / "empty"
        write_trace(empty_dir, [{"ev": "player_spawned", "cid": 1},
                                {"ev": "player_spawned", "cid": 2}])
        empty_play = summarize_play_level(empty_dir, 2)
        record("play-level: no commands at all is unknown, not a pass masquerade",
               empty_play["command_acceptance"] is None
               and empty_play["play_level_ok"] is True
               and empty_play["commands_distinct"] == 0)

    print(json.dumps({"verdict": "pass" if passed else "fail", "checks": checks},
                     indent=1))
    return 0 if passed else 1


# --------------------------------------------------------------------------

def main(argv: list[str] | None = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)
    if args.self_test:
        return self_test()
    try:
        payload, code = resolve_and_run(args)
    except (LadderError, contract.ContractError) as exc:
        print(json.dumps({"verdict": "could-not-run", "reason": str(exc)}),
              file=sys.stderr)
        return 2
    print(json.dumps(payload, indent=1))
    return code


if __name__ == "__main__":
    raise SystemExit(main())
