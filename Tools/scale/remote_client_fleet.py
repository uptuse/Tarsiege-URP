#!/usr/bin/env python3
"""Client half of a TWO-HOST native load run: N standalone clients, no server.

``native_load_driver.py`` is single-host by design and says so — it starts the
dedicated server, the fleet and the capture in one process on one machine.  That
is the right shape for the E4/E5 release cells and this file does not change it.

A real launch topology is a different question: the dedicated server on its own
machine, the client fleet on another, the traffic crossing a real network.  This
driver is the client half of that, and ONLY the client half:

  * it spawns ``--count`` standalone clients pointed at ``--server-address``,
    reusing ``native_load_driver.client_command`` verbatim so the argv a client
    gets here is the argv it gets in a single-host run (same seed derivation,
    same profile/condition allowlist, same ``SDL_VIDEODRIVER=dummy``);
  * it starts NO server and NO capture — both live on the server host;
  * it writes ``client-fleet.json``: per-client exit code, connect flag and
    trace hash, plus the A2-008 console classification over the client logs.

The play-level predicates (players_spawned, command_acceptance) are read off the
SERVER's trace by ``Tools/infra/loadtest_ladder.py::summarize_play_level`` and
therefore cannot be computed here.  This driver deliberately does not guess at
them: it reports what the client side can see and leaves the verdict to whoever
holds both halves.

Exit: 0 every client connected and exited 0 · 1 a client failed · 2 could-not-run.
"""

from __future__ import annotations

import argparse
import json
import sys
import tempfile
import time
from pathlib import Path
from typing import Any

HERE = Path(__file__).resolve().parent
if str(HERE) not in sys.path:
    sys.path.insert(0, str(HERE))

import native_load_driver as driver  # noqa: E402


def build_client_namespace(args: argparse.Namespace) -> argparse.Namespace:
    """The exact attribute surface native_load_driver.client_command reads."""
    return argparse.Namespace(
        client=args.client,
        port=args.port,
        seconds=args.seconds,
        load_profile=args.load_profile,
        condition=args.condition,
        prereg_sha256=args.prereg_sha256,
        topology_sha256=args.topology_sha256,
        delay_ms=args.delay_ms,
        jitter_ms=args.jitter_ms,
        loss_percent=args.loss_percent,
        loss_interval=args.loss_interval,
        server_address=args.server_address,
        ceiling_probe=False,
    )


def run(args: argparse.Namespace) -> tuple[dict[str, Any], int]:
    out = args.out.resolve()
    if not out.is_dir():
        raise driver.DriverError(f"output directory does not exist: {out}")
    if (out / "client-fleet.json").exists():
        raise driver.DriverError("client-fleet.json already exists; refusing overwrite")
    if not Path(args.client).is_file():
        raise driver.DriverError(f"client executable not found: {args.client}")
    if not 1 <= args.count <= driver.RELEASE_MAX_CLIENTS:
        raise driver.DriverError(
            f"count must be in 1..{driver.RELEASE_MAX_CLIENTS}")

    client_args = build_client_namespace(args)
    children: list[driver.Child] = []
    started = time.time()
    try:
        for index in range(1, args.count + 1):
            trace = out / f"client-{index:03d}.ndjson"
            log = out / f"client-{index:03d}.log"
            children.append(driver.start_child(
                "standalone-client", index, args.server_address,
                driver.client_command(client_args, index, trace, log),
                trace, log))
            if args.stagger_ms > 0:
                time.sleep(args.stagger_ms / 1000.0)
        driver.wait_children(children, args.seconds + args.grace_seconds)
    finally:
        for child in children:
            driver.stop_process(child.process)

    records = []
    for child in children:
        try:
            records.append(driver.process_record(child))
        except driver.DriverError as exc:
            records.append({
                "role": child.role, "index": child.index,
                "host": child.host, "trace": child.trace.name,
                "connected": False,
                "exit_code": int(child.process.returncode or 0),
                "native": True, "error": str(exc),
            })

    connected = sum(1 for r in records if r.get("connected"))
    exit_zero = sum(1 for r in records if int(r.get("exit_code", 1) or 0) == 0)
    try:
        console = driver.console_counts(child.log for child in children)
    except driver.DriverError as exc:
        console = {"clean": False, "error": str(exc)}

    ok = connected == args.count and exit_zero == args.count
    record = {
        "schema": 1,
        "verdict": "pass" if ok else "fail",
        "role": "client-fleet",
        "native": True,
        "fixture": False,
        "server_address": args.server_address,
        "port": args.port,
        "condition": args.condition,
        "load_profile": args.load_profile,
        "client_count": args.count,
        "clients_connected": connected,
        "clients_exit_zero": exit_zero,
        "wall_seconds": round(time.time() - started, 1),
        "client_sha256": driver.sha256_file(Path(args.client)),
        "processes": records,
        "console": console,
        "note": ("client half only; the dedicated server and the packet capture "
                 "run on the server host"),
    }
    driver.write_json(out / "client-fleet.json", record)
    return record, 0 if ok else 1


def self_test() -> int:
    """Offline fixtures, including a PLANTED failure. No Unity, no network."""
    failures: list[str] = []

    # 1. client_command must carry the remote dial address, not loopback.
    namespace = argparse.Namespace(
        client=Path("/nonexistent/LetGravityWaitClient"), port=7979, seconds=60,
        load_profile="scale-v1", condition="rtt-50-c16",
        prereg_sha256="a" * 64, topology_sha256="b" * 64,
        delay_ms=0, jitter_ms=0, loss_percent=0, loss_interval=0,
        server_address="10.142.0.9", ceiling_probe=False)
    argv = driver.client_command(namespace, 1, Path("/tmp/t.ndjson"), Path("/tmp/t.log"))
    if "-address=10.142.0.9" not in argv:
        failures.append("client_command dropped --server-address")
    if "-address=127.0.0.1" in argv:
        failures.append("client_command still hard-codes loopback")

    # 2. The default must remain loopback -- every existing caller depends on it.
    legacy = argparse.Namespace(**{**vars(namespace)})
    del legacy.server_address
    if "-address=127.0.0.1" not in driver.client_command(
            legacy, 1, Path("/tmp/t.ndjson"), Path("/tmp/t.log")):
        failures.append("the no-flag default is no longer 127.0.0.1")

    # 3. PLANTED FAILURE: an undeclared profile/condition pair must still be
    #    refused through this path, exactly as it is in the single-host driver.
    planted = argparse.Namespace(**{**vars(namespace), "condition": "rtt-50-c99"})
    try:
        driver.client_command(planted, 1, Path("/tmp/t.ndjson"), Path("/tmp/t.log"))
        failures.append("planted failure did not fire: undeclared condition accepted")
    except driver.DriverError:
        pass

    # 4. A missing --out directory is could-not-run, not a silent mkdir.
    with tempfile.TemporaryDirectory() as tmp:
        missing = argparse.Namespace(**{**vars(namespace)})
        missing.out = Path(tmp) / "does-not-exist"
        missing.count = 1
        missing.stagger_ms = 0
        missing.grace_seconds = 1
        try:
            run(missing)
            failures.append("a missing --out directory was not refused")
        except driver.DriverError:
            pass

    verdict = "pass" if not failures else "fail"
    print(json.dumps({"verdict": verdict, "tool": "remote_client_fleet.py",
                      "checks": 4, "failures": failures}, indent=2))
    return 0 if verdict == "pass" else 1


def parser() -> argparse.ArgumentParser:
    subject = argparse.ArgumentParser(description=__doc__,
                                      formatter_class=argparse.RawDescriptionHelpFormatter)
    subject.add_argument("--self-test", action="store_true")
    subject.add_argument("--client", type=Path)
    subject.add_argument("--out", type=Path)
    subject.add_argument("--count", type=int)
    subject.add_argument("--port", type=int, default=7979)
    subject.add_argument("--seconds", type=int)
    subject.add_argument("--server-address", default="127.0.0.1")
    subject.add_argument("--condition", default="rtt-50-c16")
    subject.add_argument("--load-profile",
                         choices=("scale-v1", "quiet-v1", "traversal-v1"),
                         default="scale-v1")
    subject.add_argument("--prereg-sha256", default="0" * 64)
    subject.add_argument("--topology-sha256", default="0" * 64)
    subject.add_argument("--delay-ms", type=int, default=0)
    subject.add_argument("--jitter-ms", type=int, default=0)
    subject.add_argument("--loss-percent", type=int, default=0)
    subject.add_argument("--loss-interval", type=int, default=0)
    subject.add_argument("--stagger-ms", type=int, default=250,
                         help="delay between client launches; 16 players all "
                              "dialing in the same millisecond is a thundering "
                              "herd the topology does not model")
    subject.add_argument("--grace-seconds", type=int, default=180,
                         help="watchdog slack over --seconds")
    return subject


def main(argv: list[str] | None = None) -> int:
    args = parser().parse_args(argv)
    if args.self_test:
        return self_test()
    for required in ("client", "out", "count", "seconds"):
        if getattr(args, required) is None:
            print(json.dumps({"verdict": "tool-error",
                              "message": f"--{required} is required"}))
            return 2
    try:
        record, code = run(args)
    except driver.DriverError as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2
    print(json.dumps(record, indent=2, sort_keys=True))
    return code


if __name__ == "__main__":
    raise SystemExit(main())
