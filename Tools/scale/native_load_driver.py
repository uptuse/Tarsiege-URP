#!/usr/bin/env python3
"""E4 target-build load driver for local Linux scale collection.

The Unity command producer lives in ``NetworkPlayerOwnership`` and is selected with
``-loadProfile=scale-v1``.  This executable owns the other half of E4: starting one
dedicated server and N standalone clients, capturing their real UDP traffic, and
writing the fail-closed ``native-evidence.json`` contract consumed by E5.

It deliberately supports local hosts only.  A topology naming another host is not
silently executed locally; multi-host transport needs an explicit remote executor.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import shutil
import signal
import subprocess
import sys
import time
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Iterable


HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parent.parent
PROFILE_CONDITIONS = {
    "scale-v1": frozenset({
        "rtt-50-c08", "rtt-100-c08", "rtt-50-c16", "rtt-100-c16",
        "rtt-50-c32", "rtt-100-c32", "rtt-50-c64", "rtt-100-c64",
        "soak-64-wrap",
    }),
    "quiet-v1": frozenset({"quiet-c01"}),
    "traversal-v1": frozenset({"traversal-c64"}),
}

# ENGINEERING-ONLY >64 ceiling probe (Tools/infra/CEILING_PROBE.md).  ADR-0004
# designs for 64; these conditions exist to find where the build BREAKS above
# its design point.  They are held OUTSIDE PROFILE_CONDITIONS on purpose so
# that no release caller can reach them by accident -- they unlock only when
# --ceiling-probe is passed explicitly, and passing it also stamps
# `engineering_evidence_only` into native-evidence.json.  The `ceiling` rows in
# Tools/scale/topology.tsv are the matching topology half.
CEILING_CONDITIONS = frozenset({"rtt-50-c96", "rtt-50-c128"})
RELEASE_MAX_CLIENTS = 64
CEILING_MAX_CLIENTS = 128
LOG_TOOL_DIR = REPO_ROOT / "Tools" / "logs"
if str(LOG_TOOL_DIR) not in sys.path:
    sys.path.insert(0, str(LOG_TOOL_DIR))

import first_error  # noqa: E402


class DriverError(RuntimeError):
    pass


@dataclass
class Child:
    role: str
    index: int
    host: str
    process: subprocess.Popen[bytes]
    trace: Path
    log: Path


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    try:
        with path.open("rb") as stream:
            for block in iter(lambda: stream.read(1024 * 1024), b""):
                digest.update(block)
    except OSError as exc:
        raise DriverError(f"cannot hash {path}: {exc}") from exc
    return digest.hexdigest()


def write_json(path: Path, value: Any) -> None:
    temporary = path.with_suffix(path.suffix + ".tmp")
    temporary.write_text(json.dumps(value, indent=2, sort_keys=True) + "\n",
                         encoding="utf-8")
    temporary.replace(path)


def load_events(path: Path) -> list[dict[str, Any]]:
    events: list[dict[str, Any]] = []
    try:
        with path.open("r", encoding="utf-8") as stream:
            for line_number, line in enumerate(stream, 1):
                if not line.strip():
                    raise DriverError(f"{path}:{line_number}: blank NDJSON line")
                value = json.loads(line)
                if not isinstance(value, dict):
                    raise DriverError(f"{path}:{line_number}: event is not an object")
                events.append(value)
    except (OSError, json.JSONDecodeError) as exc:
        raise DriverError(f"cannot read trace {path}: {exc}") from exc
    return events


def has_event(path: Path, event_name: str) -> bool:
    if not path.is_file():
        return False
    try:
        return any(event.get("ev") == event_name for event in load_events(path))
    except DriverError:
        return False


def wait_for_event(child: Child, event_name: str, timeout_seconds: float) -> None:
    deadline = time.monotonic() + timeout_seconds
    while time.monotonic() < deadline:
        if has_event(child.trace, event_name):
            return
        code = child.process.poll()
        if code is not None:
            raise DriverError(
                f"{child.role} {child.index} exited {code} before {event_name}")
        time.sleep(0.1)
    raise DriverError(
        f"{child.role} {child.index} did not emit {event_name} within "
        f"{timeout_seconds:.0f}s")


def deterministic_seed(condition: str, prereg_sha256: str,
                       topology_sha256: str, client_index: int) -> int:
    material = (
        f"tarsiege-e4-v1\0{condition}\0{prereg_sha256}\0"
        f"{topology_sha256}\0{client_index}"
    ).encode("utf-8")
    return int.from_bytes(hashlib.sha256(material).digest()[:8], "little")


def validate_profile_condition(profile: str, condition: str,
                               ceiling_probe: bool = False) -> None:
    allowed = PROFILE_CONDITIONS.get(profile)
    if allowed is not None and condition in allowed:
        return
    if condition in CEILING_CONDITIONS:
        # Named, but only reachable deliberately.  Without the flag this is the
        # same hard refusal any undeclared pair gets.
        if not ceiling_probe:
            raise DriverError(
                f"{condition!r} is an ENGINEERING ceiling-probe condition and "
                "requires --ceiling-probe; it is never release evidence")
        if profile != "scale-v1":
            raise DriverError(
                f"ceiling-probe condition {condition!r} pairs only with "
                f"'scale-v1', not {profile!r}")
        return
    raise DriverError(
        f"load profile/condition pair is not declared: {profile!r}/{condition!r}")


def validate_ceiling_probe(ceiling_probe: bool, condition: str, count: int) -> None:
    """Fail closed in BOTH directions: the flag and the cell must agree.

    A run above the 64-player design point must say so in its own arguments, and
    the flag must not be usable to smuggle an ordinary release cell through a
    path that stamps engineering-only provenance.
    """
    if ceiling_probe:
        if condition not in CEILING_CONDITIONS:
            raise DriverError(
                "--ceiling-probe accepts only the declared ceiling conditions "
                f"{sorted(CEILING_CONDITIONS)}, not {condition!r}")
        if not RELEASE_MAX_CLIENTS < count <= CEILING_MAX_CLIENTS:
            raise DriverError(
                f"--ceiling-probe count must be in "
                f"{RELEASE_MAX_CLIENTS + 1}..{CEILING_MAX_CLIENTS}, got {count}")
        return
    if condition in CEILING_CONDITIONS:
        raise DriverError(
            f"{condition!r} requires --ceiling-probe")
    if not 1 <= count <= RELEASE_MAX_CLIENTS:
        raise DriverError(f"count must be in 1..{RELEASE_MAX_CLIENTS}")


def server_command(args: argparse.Namespace, trace: Path, log: Path) -> list[str]:
    return [
        str(args.server), "-batchmode", "-nographics", "-role=server",
        "-listen=0.0.0.0", f"-port={args.port}",
        f"-tracePath={trace}", f"-autoQuitSeconds={args.seconds + 60}",
        # Players honor only the space-separated -logFile form; "=" is ignored.
        "-logFile", str(log),
    ]


def client_command(args: argparse.Namespace, index: int,
                   trace: Path, log: Path) -> list[str]:
    validate_profile_condition(args.load_profile, args.condition,
                               getattr(args, "ceiling_probe", False))
    seed = deterministic_seed(
        args.condition, args.prereg_sha256, args.topology_sha256, index)
    # The address the client dials. Defaults to loopback so every existing caller
    # (loadtest.sh, orchestrate.py, the fixture tests) is byte-identical; a
    # two-VM rehearsal sets it to the server VM's INTERNAL VPC address.  This is
    # only the dial string — validate_local_hosts still governs which hosts THIS
    # process is allowed to spawn work on.
    server_address = getattr(args, "server_address", None) or "127.0.0.1"
    return [
        str(args.client), "-batchmode", "-nographics", "-role=client",
        f"-address={server_address}", f"-port={args.port}",
        f"-loadProfile={args.load_profile}", f"-loadSeed={seed}",
        f"-loadClientIndex={index}", f"-loadCondition={args.condition}",
        f"-simDelayMs={args.delay_ms}", f"-simJitterMs={args.jitter_ms}",
        f"-simLossPercent={args.loss_percent}",
        f"-simLossInterval={args.loss_interval}",
        f"-tracePath={trace}", f"-autoQuitSeconds={args.seconds}",
        "-logFile", str(log),
    ]


def validate_local_hosts(server_host: str, client_hosts: Iterable[str]) -> None:
    local_names = {"local", "localhost", "127.0.0.1", "::1"}
    names = [server_host, *client_hosts]
    unsupported = sorted({name for name in names if name not in local_names})
    if unsupported:
        raise DriverError(
            "native_load_driver supports local hosts only; remote executor required for: "
            + ", ".join(unsupported))


HEADLESS_VIDEO_DRIVER = "dummy"


def child_environment(role: str) -> dict[str, str]:
    """Name a window backend for client processes, or they die during startup.

    Unity 6000.5.3f1's Linux player calls strcasecmp on the window-backend name when
    none was selected, and faults on the null. gdb puts it at ``__strcasecmp_l_avx2``
    directly under ``PlayerMain`` inside UnityPlayer.so. Probe 31895796527, one binary on
    one machine:

        "Selected window backend: (null)"  -nographics alone          -> 139 SIGSEGV
        "Selected window backend: dummy"   SDL_VIDEODRIVER=dummy      ->  64 clean

    ``dummy`` needs no display server and leaves ``-nographics`` in force, so the client
    still reports ``Forcing GfxDevice: Null`` and renders nothing — which is what a scale
    fleet requires, since 64 software-rendered clients is not a fleet.

    Without this every native capture — quiet, traversal and scale alike — fails during
    client startup for a reason that has nothing to do with load. The dedicated server is
    unaffected: it is a server subtarget with no window system at all.
    """
    if role == "server":
        return dict(os.environ)
    return {**os.environ, "SDL_VIDEODRIVER": HEADLESS_VIDEO_DRIVER}


def start_child(role: str, index: int, host: str, command: list[str],
                trace: Path, log: Path) -> Child:
    process = subprocess.Popen(
        command, cwd=str(REPO_ROOT), stdin=subprocess.DEVNULL,
        stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
        start_new_session=True, env=child_environment(role),
    )
    return Child(role, index, host, process, trace, log)


def stop_process(process: subprocess.Popen[bytes], timeout: float = 10.0) -> None:
    if process.poll() is not None:
        return
    try:
        os.killpg(process.pid, signal.SIGTERM)
        process.wait(timeout=timeout)
    except (ProcessLookupError, subprocess.TimeoutExpired):
        if process.poll() is None:
            try:
                os.killpg(process.pid, signal.SIGKILL)
            except ProcessLookupError:
                pass
            process.wait(timeout=5)


def wait_children(children: list[Child], timeout_seconds: float) -> None:
    deadline = time.monotonic() + timeout_seconds
    pending = list(children)
    while pending and time.monotonic() < deadline:
        pending = [child for child in pending if child.process.poll() is None]
        if pending:
            time.sleep(0.2)
    if pending:
        names = ", ".join(f"{child.role}-{child.index}" for child in pending)
        raise DriverError(f"process watchdog expired: {names}")


def start_capture(path: Path, port: int) -> subprocess.Popen[bytes]:
    tcpdump = shutil.which("tcpdump")
    if tcpdump is None:
        raise DriverError("tcpdump is required for native E4 packet capture")
    return subprocess.Popen(
        [tcpdump, "-i", "any", "-U", "-w", str(path), "udp", "port", str(port)],
        stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
        stderr=subprocess.PIPE, start_new_session=True,
    )


def finish_capture(process: subprocess.Popen[bytes]) -> None:
    if process.poll() is None:
        try:
            os.killpg(process.pid, signal.SIGINT)
        except ProcessLookupError:
            pass
    try:
        _, stderr = process.communicate(timeout=10)
    except subprocess.TimeoutExpired:
        stop_process(process)
        _, stderr = process.communicate()
    if process.returncode not in (0, -signal.SIGINT):
        detail = stderr.decode("utf-8", errors="replace").strip()
        raise DriverError(f"tcpdump exited {process.returncode}: {detail}")


def console_counts(logs: Iterable[Path]) -> dict[str, Any]:
    errors = 0
    exceptions = 0
    all_lines: list[str] = []
    for path in logs:
        try:
            lines = path.read_text(encoding="utf-8", errors="replace").splitlines(True)
        except OSError as exc:
            raise DriverError(f"cannot read process log {path}: {exc}") from exc
        result = first_error.analyze(lines, str(path))
        all_lines.extend(line.rstrip("\r\n") for line in lines)
        if result["verdict"] != "clean":
            if result["kind"] == "exception":
                exceptions += 1
            else:
                errors += 1
    config = REPO_ROOT / "Tools" / "boundary" / "a2" / "config.tsv"
    baseline = REPO_ROOT / "Tools" / "boundary" / "a2" / "evidence-baseline.tsv"
    patterns: dict[str, str] = {}
    try:
        for raw in config.read_text(encoding="utf-8").splitlines():
            cells = raw.split("\t")
            if len(cells) == 2 and cells[0] in (
                    "evidence_error_pattern", "evidence_warning_pattern"):
                patterns[cells[0]] = cells[1]
        if set(patterns) != {"evidence_error_pattern", "evidence_warning_pattern"}:
            raise DriverError("A2-008 console classification patterns are missing")
        error_re = re.compile(patterns["evidence_error_pattern"])
        warning_re = re.compile(patterns["evidence_warning_pattern"])
        error_lines = [line for line in all_lines if error_re.search(line)]
        warning_lines = [line for line in all_lines if warning_re.search(line)]
        allowed_errors: list[tuple[int, re.Pattern[str]]] = []
        allowed_warnings: list[tuple[int, re.Pattern[str]]] = []
        header = False
        for raw in baseline.read_text(encoding="utf-8").splitlines():
            if not raw.strip() or raw.lstrip().startswith("#"):
                continue
            cells = raw.split("\t")
            if not header:
                if cells != ["severity", "max_count", "pattern", "note"]:
                    raise DriverError("A2-008 evidence baseline header drifted")
                header = True
                continue
            if len(cells) != 4 or cells[0] not in ("error", "warning"):
                raise DriverError("A2-008 evidence baseline row is malformed")
            target = allowed_errors if cells[0] == "error" else allowed_warnings
            target.append((int(cells[1]), re.compile(cells[2])))
    except (OSError, ValueError, re.error) as exc:
        raise DriverError(f"cannot apply A2-008 console baseline: {exc}") from exc

    unexpected_error_lines = [
        line for line in error_lines
        if not any(pattern.search(line) for _, pattern in allowed_errors)]
    warning_exceeded = 0
    for line in warning_lines:
        if not any(pattern.search(line) for _, pattern in allowed_warnings):
            warning_exceeded += 1
    for maximum, pattern in allowed_warnings:
        count = sum(1 for line in warning_lines if pattern.search(line))
        if count > maximum:
            warning_exceeded += count - maximum
    errors += len(unexpected_error_lines)
    return {
        "clean": errors == 0 and exceptions == 0 and warning_exceeded == 0,
        "unexpected_errors": errors,
        "unexpected_exceptions": exceptions,
        "warning_baseline_exceeded": warning_exceeded,
    }


def wrap_observations(events: Iterable[dict[str, Any]]) -> tuple[bool, bool]:
    tick = False
    sequence = False
    for event in events:
        name = str(event.get("ev", ""))
        tick = tick or name == "tick_wrap" or int(event.get("tick_wrap_count", 0) or 0) > 0
        sequence = (
            sequence or name == "sequence_wrap" or
            int(event.get("sequence_wrap_count", 0) or 0) > 0)
    return tick, sequence


def process_record(child: Child) -> dict[str, Any]:
    events = load_events(child.trace)
    connected = has_event(
        child.trace, "server_started" if child.role == "dedicated-server"
        else "client_connected") or any(
            event.get("ev") == "session_state" and event.get("state") == "Connected"
            for event in events)
    return {
        "role": child.role, "index": child.index, "host": child.host,
        "trace": child.trace.name, "trace_sha256": sha256_file(child.trace),
        "connected": connected, "exit_code": int(child.process.returncode or 0),
        "native": True,
    }


def run(args: argparse.Namespace) -> int:
    out = args.out.resolve()
    if not out.is_dir():
        raise DriverError(f"output directory does not exist: {out}")
    if (out / "native-evidence.json").exists():
        raise DriverError("native-evidence.json already exists; refusing overwrite")
    hosts = tuple(part for part in args.client_hosts.split(",") if part)
    if len(hosts) != args.count:
        raise DriverError("client-hosts must name exactly count hosts")
    validate_local_hosts(args.server_host, hosts)
    if not args.capture:
        raise DriverError("native E4 collection requires --capture")

    server_trace = out / "server.ndjson"
    server_log = out / "server.log"
    capture_path = out / "server.pcap"
    children: list[Child] = []
    capture: subprocess.Popen[bytes] | None = None
    try:
        server = start_child(
            "dedicated-server", 0, args.server_host,
            server_command(args, server_trace, server_log), server_trace, server_log)
        children.append(server)
        wait_for_event(server, "server_started", 60)
        capture = start_capture(capture_path, args.port)
        for index, host in enumerate(hosts, 1):
            trace = out / f"client-{index:03d}.ndjson"
            log = out / f"client-{index:03d}.log"
            child = start_child(
                "standalone-client", index, host,
                client_command(args, index, trace, log), trace, log)
            children.append(child)
        wait_children(children[1:], args.seconds + 120)
        wait_children(children[:1], args.seconds + 180)
        if capture is not None:
            finish_capture(capture)
            capture = None
    finally:
        for child in children:
            stop_process(child.process)
        if capture is not None:
            stop_process(capture)

    records = [process_record(child) for child in children]
    if any(record["exit_code"] != 0 or not record["connected"] for record in records):
        raise DriverError("one or more target-build processes failed or never connected")
    if not capture_path.is_file() or capture_path.stat().st_size <= 24:
        raise DriverError("native packet capture is missing or empty")
    capture_sha = sha256_file(capture_path)
    provenance_path = capture_path.with_suffix(capture_path.suffix + ".provenance.json")
    write_json(provenance_path, {
        "schema": 1, "synthetic": False, "capture_file": capture_path.name,
        "capture_sha256": capture_sha,
        "collector": {
            "tool": "tcpdump", "interface": "any",
            "bpf": f"udp port {args.port}",
            "capture_point": "dedicated-server-host",
        },
        "note": "native tcpdump capture from the dedicated-server UDP port",
    })
    all_events = [event for child in children for event in load_events(child.trace)]
    tick_wrap, sequence_wrap = wrap_observations(all_events)
    console = console_counts(child.log for child in children)
    if not console["clean"]:
        raise DriverError("native target-build console contains an error or exception")

    record: dict[str, Any] = {
        "schema": 1, "fixture": False, "native": True, "status": "complete",
        # Stamped at the record's top level, not buried: a ceiling-probe run is
        # an engineering measurement above the 64-player design point and must
        # never be quoted as a scale-gate result.
        "engineering_evidence_only": bool(getattr(args, "ceiling_probe", False)),
        "ceiling_probe": bool(getattr(args, "ceiling_probe", False)),
        "build_attestation_sha256": sha256_file(args.build_attestation),
        "prereg_sha256": args.prereg_sha256,
        "topology_sha256": args.topology_sha256,
        "topology": {
            "condition": args.condition, "client_count": args.count,
            "dedicated_server_count": 1, "standalone_client_count": args.count,
            "server_host": args.server_host, "client_hosts": list(hosts),
            "impairment": {
                "one_way_delay_ms": args.delay_ms,
                "expected_rtt_ms": args.delay_ms * 2,
                "jitter_ms": args.jitter_ms,
                "loss_percent": args.loss_percent,
                "loss_interval": args.loss_interval,
            },
            "force_wrap": args.force_tick_wrap and args.force_sequence_wrap,
        },
        "load_profile": {
            "id": args.load_profile, "seed_derivation": "sha256:tarsiege-e4-v1",
            "client_indices": [child.index for child in children[1:]],
        },
        "processes": records,
        "capture": {
            "path": capture_path.name, "sha256": capture_sha,
            "provenance": provenance_path.name,
        },
        "console": console,
        "wrap": {
            "tick_observed": tick_wrap,
            "sequence_observed": sequence_wrap,
        },
    }
    durability = out / "durability.ndjson"
    if durability.is_file():
        record["durability_samples"] = {
            "path": durability.name, "sha256": sha256_file(durability)}
    write_json(out / "native-evidence.json", record)
    return 0


def parser() -> argparse.ArgumentParser:
    subject = argparse.ArgumentParser(description=__doc__)
    for name in ("server", "client", "out", "build-attestation"):
        subject.add_argument("--" + name, type=Path, required=True)
    subject.add_argument("--count", type=int, required=True)
    subject.add_argument("--port", type=int, required=True)
    subject.add_argument("--seconds", type=int, required=True)
    subject.add_argument("--delay-ms", type=int, required=True)
    subject.add_argument("--jitter-ms", type=int, required=True)
    subject.add_argument("--loss-percent", type=int, required=True)
    subject.add_argument("--loss-interval", type=int, required=True)
    subject.add_argument("--server-host", required=True)
    subject.add_argument("--client-hosts", required=True)
    subject.add_argument(
        "--server-address", default="127.0.0.1",
        help="address the CLIENTS dial (default 127.0.0.1). Separate from "
             "--server-host, which names the machine this driver spawns the "
             "server process on and is still local-only.")
    subject.add_argument("--prereg-sha256", required=True)
    subject.add_argument("--topology-sha256", required=True)
    subject.add_argument("--condition", required=True)
    subject.add_argument("--load-profile",
                         choices=("scale-v1", "quiet-v1", "traversal-v1"),
                         default="scale-v1")
    subject.add_argument("--capture", action="store_true")
    subject.add_argument("--force-tick-wrap", action="store_true")
    subject.add_argument("--force-sequence-wrap", action="store_true")
    subject.add_argument(
        "--ceiling-probe", action="store_true",
        help="ENGINEERING ONLY: unlock the >64 ceiling-probe conditions "
             "(Tools/infra/CEILING_PROBE.md). Output is never release evidence.")
    return subject


def main(argv: list[str] | None = None) -> int:
    try:
        args = parser().parse_args(argv)
        validate_ceiling_probe(args.ceiling_probe, args.condition, args.count)
        if not 1 <= args.port <= 65535 or args.seconds < 1:
            raise DriverError("port and seconds must be positive and bounded")
        if args.force_tick_wrap != args.force_sequence_wrap:
            raise DriverError("forced wrap requires tick and sequence together")
        return run(args)
    except DriverError as exc:
        print(f"native E4 load driver failed: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
