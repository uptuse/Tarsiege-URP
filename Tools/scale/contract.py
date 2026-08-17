#!/usr/bin/env python3
"""Shared, fail-closed contracts for Phase E/G scale tooling.

The scale lane deliberately owns orchestration metadata, not Unity measurements.  A
future E4 load driver writes ``native-evidence.json`` and this module proves that the
declared server/client topology, traces, capture and hashes are complete.  It never
turns a fixture or an absent metric into evidence.
"""

from __future__ import annotations

import hashlib
import json
import math
import os
import re
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Iterable, Mapping


SHA256_RE = re.compile(r"\A[0-9a-f]{64}\Z")
TOPOLOGY_HEADER = (
    "mode", "condition", "client_count", "server_host", "client_hosts",
    "one_way_delay_ms", "jitter_ms", "loss_percent", "loss_interval",
    "repetitions", "duration_seconds", "force_wrap", "render_eligible",
)
SCALE_COUNTS = (8, 16, 32, 64)
SCALE_RTT_MS = (50, 100)

# ---------------------------------------------------------------------------
# ENGINEERING-ONLY ceiling probe (>64).  ADR-0004 designs for 64; these rows
# exist to find where the build BREAKS above its design point, and they are
# never release evidence.  They are quarantined behind their own topology
# `mode` for one reason: validate_matrix_coverage() and every release entry
# point in orchestrate.py filter on mode == "scale", so a ceiling row is
# structurally invisible to the release matrix and cannot be mistaken for a
# cell of it.  orchestrate.py's own `mode` argparse choices deliberately do
# NOT list "ceiling", so the release orchestrator can never run one.
CEILING_MODE = "ceiling"
CEILING_COUNTS = (96, 128)
# Per-mode client ceiling.  Everything that can become release evidence keeps
# the original hard 64 bound; only the quarantined engineering mode goes past
# it, and only as far as the largest declared ceiling rung.
MAX_CLIENTS_BY_MODE = {
    "scale": 64,
    "soak": 64,
    "capture": 64,
    "traversal": 64,
    CEILING_MODE: max(CEILING_COUNTS),
}

LOAD_PROFILES = {
    "scale": "scale-v1",
    "soak": "scale-v1",
    "capture": "quiet-v1",
    "traversal": "traversal-v1",
    # The ceiling probe reuses the scale movement producer on purpose: the
    # question is "how many of the SAME clients does the server survive", so
    # changing the load shape at the same time would confound the answer.
    CEILING_MODE: "scale-v1",
}


class ContractError(RuntimeError):
    """An input or artifact cannot support the requested operation."""


def load_profile_for_mode(mode: str) -> str:
    try:
        return LOAD_PROFILES[mode]
    except KeyError as exc:
        raise ContractError(f"unsupported topology mode {mode!r}") from exc


def require_mapping(value: Any, label: str) -> Mapping[str, Any]:
    if not isinstance(value, Mapping):
        raise ContractError(f"{label} must be a JSON object")
    return value


def require_text(value: Any, label: str) -> str:
    if not isinstance(value, str) or not value.strip():
        raise ContractError(f"{label} must be a non-empty string")
    return value.strip()


def require_bool(value: Any, label: str) -> bool:
    if not isinstance(value, bool):
        raise ContractError(f"{label} must be a boolean")
    return value


def require_int(value: Any, label: str, minimum: int = 0,
                maximum: int | None = None) -> int:
    if isinstance(value, bool) or not isinstance(value, int):
        raise ContractError(f"{label} must be an integer")
    if value < minimum or (maximum is not None and value > maximum):
        ceiling = "" if maximum is None else f" and <= {maximum}"
        raise ContractError(f"{label} must be >= {minimum}{ceiling}")
    return value


def require_number(value: Any, label: str, minimum: float = 0.0) -> float:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise ContractError(f"{label} must be a number")
    result = float(value)
    if not math.isfinite(result) or result < minimum:
        raise ContractError(f"{label} must be finite and >= {minimum}")
    return result


def require_sha256(value: Any, label: str) -> str:
    result = require_text(value, label)
    if not SHA256_RE.match(result):
        raise ContractError(f"{label} must be 64 lowercase hexadecimal digits")
    return result


def load_json(path: Path, label: str = "JSON") -> Mapping[str, Any]:
    try:
        raw = json.loads(path.read_text(encoding="utf-8"))
    except OSError as exc:
        raise ContractError(f"cannot read {label} {path}: {exc}") from exc
    except json.JSONDecodeError as exc:
        raise ContractError(f"invalid {label} {path}: {exc}") from exc
    return require_mapping(raw, str(path))


def sha256_file(path: Path) -> str:
    try:
        digest = hashlib.sha256()
        with path.open("rb") as stream:
            for block in iter(lambda: stream.read(1024 * 1024), b""):
                digest.update(block)
        return digest.hexdigest()
    except OSError as exc:
        raise ContractError(f"cannot hash {path}: {exc}") from exc


def check_hash(path: Path, expected: Any, label: str) -> str:
    declared = require_sha256(expected, f"{label}.sha256")
    if not path.is_file():
        raise ContractError(f"{label} is missing: {path}")
    actual = sha256_file(path)
    if actual != declared:
        raise ContractError(
            f"{label} hash mismatch: declared {declared}, actual {actual}")
    return actual


def parse_bool(value: str, label: str) -> bool:
    if value == "true":
        return True
    if value == "false":
        return False
    raise ContractError(f"{label} must be 'true' or 'false'")


def parse_uint(value: str, label: str, minimum: int = 0,
               maximum: int | None = None) -> int:
    if not re.match(r"\A[0-9]+\Z", value):
        raise ContractError(f"{label} must be an unsigned integer")
    result = int(value)
    if result < minimum or (maximum is not None and result > maximum):
        ceiling = "" if maximum is None else f" and <= {maximum}"
        raise ContractError(f"{label} must be >= {minimum}{ceiling}")
    return result


def expand_hosts(spec: str, count: int, label: str) -> tuple[str, ...]:
    """Expand ``host*N`` or a comma-separated per-client host list."""
    spec = require_text(spec, label)
    repeated = re.match(r"\A([^,*\s]+)\*([0-9]+)\Z", spec)
    if repeated:
        host, raw_count = repeated.groups()
        declared = int(raw_count)
        if declared != count:
            raise ContractError(
                f"{label} expands to {declared} hosts, expected {count}")
        return tuple(host for _ in range(count))
    hosts = tuple(part.strip() for part in spec.split(","))
    if len(hosts) != count or any(not host for host in hosts):
        raise ContractError(
            f"{label} must name exactly {count} non-empty client hosts")
    return hosts


@dataclass(frozen=True)
class Topology:
    mode: str
    condition: str
    client_count: int
    server_host: str
    client_hosts: tuple[str, ...]
    one_way_delay_ms: int
    jitter_ms: int
    loss_percent: int
    loss_interval: int
    repetitions: int
    duration_seconds: int
    force_wrap: bool
    render_eligible: bool

    @property
    def rtt_ms(self) -> int:
        return self.one_way_delay_ms * 2

    @property
    def co_tenanted(self) -> bool:
        return (len(set(self.client_hosts)) < len(self.client_hosts)
                or self.server_host in self.client_hosts)

    def to_dict(self) -> dict[str, Any]:
        return {
            "mode": self.mode, "condition": self.condition,
            "client_count": self.client_count, "dedicated_server_count": 1,
            "standalone_client_count": self.client_count,
            "server_host": self.server_host, "client_hosts": list(self.client_hosts),
            "impairment": {
                "one_way_delay_ms": self.one_way_delay_ms,
                "expected_rtt_ms": self.rtt_ms, "jitter_ms": self.jitter_ms,
                "loss_percent": self.loss_percent, "loss_interval": self.loss_interval,
            },
            "repetitions": self.repetitions,
            "duration_seconds": self.duration_seconds,
            "force_wrap": self.force_wrap,
            "render_eligible": self.render_eligible,
            "co_tenanted": self.co_tenanted,
        }


def load_topologies(path: Path, *, relaxed: bool = False) -> list[Topology]:
    try:
        lines = path.read_text(encoding="utf-8").splitlines()
    except OSError as exc:
        raise ContractError(f"cannot read topology {path}: {exc}") from exc
    records: list[Topology] = []
    header_seen = False
    conditions: set[str] = set()
    for line_number, line in enumerate(lines, 1):
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        cells = tuple(line.split("\t"))
        if not header_seen:
            if cells != TOPOLOGY_HEADER:
                raise ContractError(
                    f"{path}:{line_number}: topology header must be exactly "
                    + "\\t".join(TOPOLOGY_HEADER))
            header_seen = True
            continue
        if len(cells) != len(TOPOLOGY_HEADER):
            raise ContractError(
                f"{path}:{line_number}: expected {len(TOPOLOGY_HEADER)} columns, "
                f"got {len(cells)}")
        row = dict(zip(TOPOLOGY_HEADER, cells))
        label = f"{path}:{line_number}"
        mode = row["mode"]
        if mode not in LOAD_PROFILES:
            raise ContractError(
                f"{label}: mode must be one of {', '.join(LOAD_PROFILES)}")
        condition = require_text(row["condition"], f"{label}: condition")
        if condition in conditions:
            raise ContractError(f"{label}: duplicate condition {condition!r}")
        conditions.add(condition)
        count = parse_uint(row["client_count"], f"{label}: client_count", 1,
                           MAX_CLIENTS_BY_MODE[mode])
        duration = parse_uint(row["duration_seconds"],
                              f"{label}: duration_seconds", 1)
        repetitions = parse_uint(row["repetitions"], f"{label}: repetitions", 1)
        force_wrap = parse_bool(row["force_wrap"], f"{label}: force_wrap")
        render_eligible = parse_bool(row["render_eligible"],
                                     f"{label}: render_eligible")
        topology = Topology(
            mode=mode, condition=condition, client_count=count,
            server_host=require_text(row["server_host"], f"{label}: server_host"),
            client_hosts=expand_hosts(row["client_hosts"], count,
                                      f"{label}: client_hosts"),
            one_way_delay_ms=parse_uint(row["one_way_delay_ms"],
                                        f"{label}: one_way_delay_ms", 0, 2500),
            jitter_ms=parse_uint(row["jitter_ms"], f"{label}: jitter_ms", 0, 2500),
            loss_percent=parse_uint(row["loss_percent"],
                                    f"{label}: loss_percent", 0, 100),
            loss_interval=parse_uint(row["loss_interval"],
                                     f"{label}: loss_interval", 0, 1000000),
            repetitions=repetitions, duration_seconds=duration,
            force_wrap=force_wrap, render_eligible=render_eligible,
        )
        if topology.render_eligible and topology.co_tenanted:
            raise ContractError(
                f"{label}: render_eligible=true contradicts the co-tenanted host map")
        if not relaxed:
            if mode == "scale" and (duration < 600 or repetitions < 3):
                raise ContractError(
                    f"{label}: scale rows require >=600 seconds and >=3 repetitions")
            if mode == "soak" and (duration < 14400 or not force_wrap):
                raise ContractError(
                    f"{label}: soak rows require >=14400 seconds and forced wrap")
            if mode == "capture" and (duration < 600 or repetitions < 3):
                raise ContractError(
                    f"{label}: capture rows require >=600 seconds and >=3 repetitions")
            if mode == "traversal" and (
                    count != 64 or duration < 600 or repetitions < 3):
                raise ContractError(
                    f"{label}: traversal rows require exactly 64 clients, >=600 seconds "
                    "and >=3 repetitions")
            # A ceiling row that fits inside the release matrix would be a
            # release cell wearing an engineering label.  Refuse it by count.
            if mode == CEILING_MODE and count not in CEILING_COUNTS:
                raise ContractError(
                    f"{label}: {CEILING_MODE} rows must declare one of "
                    f"{CEILING_COUNTS} clients (strictly above the 64-player "
                    "design point); a <=64 cell belongs in a scale row")
        records.append(topology)
    if not header_seen:
        raise ContractError(f"{path}: topology header is missing")
    if not records:
        raise ContractError(f"{path}: topology has no rows")
    return records


def validate_matrix_coverage(records: Iterable[Topology]) -> None:
    scale = list(record for record in records if record.mode == "scale")
    coverage = {(record.client_count, record.rtt_ms) for record in scale}
    required = {(count, rtt) for count in SCALE_COUNTS for rtt in SCALE_RTT_MS}
    missing = sorted(required - coverage)
    if missing:
        rendered = ", ".join(f"{count}@{rtt}ms" for count, rtt in missing)
        raise ContractError(f"scale topology is missing required cells: {rendered}")
    extra_counts = sorted({record.client_count for record in scale} - set(SCALE_COUNTS))
    if extra_counts:
        raise ContractError(f"scale topology has unsupported counts: {extra_counts}")


def resolve_declared_path(base: Path, raw: Any, label: str) -> Path:
    declared = Path(require_text(raw, f"{label}.path"))
    result = declared if declared.is_absolute() else base / declared
    try:
        return result.resolve(strict=False)
    except OSError as exc:
        raise ContractError(f"cannot resolve {label} path {result}: {exc}") from exc


def require_descendant(base: Path, path: Path, label: str) -> Path:
    try:
        path.relative_to(base.resolve())
    except ValueError as exc:
        raise ContractError(f"{label} escapes the run directory: {path}") from exc
    return path


@dataclass(frozen=True)
class BuildAttestation:
    raw: Mapping[str, Any]
    path: Path
    digest: str
    fixture: bool
    native: bool
    commit: str
    dirty: bool
    unity: str
    os_name: str
    compressed_counters: bool


def validate_build_attestation(path: Path, server: Path, client: Path,
                               load_driver: Path, *, fixture_mode: bool) -> BuildAttestation:
    raw = load_json(path, "build attestation")
    require_int(raw.get("schema"), "build attestation.schema", 1, 1)
    fixture = require_bool(raw.get("fixture"), "build attestation.fixture")
    native = require_bool(raw.get("native"), "build attestation.native")
    if fixture_mode:
        if not fixture or native:
            raise ContractError(
                "fixture-test-only requires fixture=true and native=false attestation")
    elif fixture or not native:
        raise ContractError(
            "production collection requires fixture=false and native=true attestation")
    dirty = require_bool(raw.get("dirty"), "build attestation.dirty")
    if not fixture_mode and dirty:
        raise ContractError("native evidence is refused from a dirty build attestation")
    base = path.parent
    expected = {
        "server": (server.resolve(), "dedicated-server"),
        "client": (client.resolve(), "standalone-client"),
        "load_driver": (load_driver.resolve(), "load-driver"),
    }
    for name, (actual_path, kind) in expected.items():
        block = require_mapping(raw.get(name), f"build attestation.{name}")
        declared_path = resolve_declared_path(base, block.get("path"),
                                              f"build attestation.{name}")
        if declared_path != actual_path:
            raise ContractError(
                f"build attestation.{name}.path is {declared_path}, expected {actual_path}")
        if block.get("kind") != kind:
            raise ContractError(f"build attestation.{name}.kind must be {kind!r}")
        require_text(block.get("target"), f"build attestation.{name}.target")
        check_hash(actual_path, block.get("sha256"), f"build attestation.{name}")
        if not actual_path.is_file() or not os.access(str(actual_path), os.X_OK):
            raise ContractError(f"build attestation.{name} is not executable: {actual_path}")
    for name in ("build_log", "test_report", "console_report"):
        block = require_mapping(raw.get(name), f"build attestation.{name}")
        artifact = resolve_declared_path(base, block.get("path"),
                                         f"build attestation.{name}")
        check_hash(artifact, block.get("sha256"), f"build attestation.{name}")
    if require_int(raw.get("build_exit_code"),
                   "build attestation.build_exit_code", 0) != 0:
        raise ContractError("build attestation says the build failed")
    if require_int(raw.get("tests_exit_code"),
                   "build attestation.tests_exit_code", 0) != 0:
        raise ContractError("build attestation says tests failed")
    if not require_bool(raw.get("console_clean"),
                        "build attestation.console_clean"):
        raise ContractError("build attestation says the Unity console was not clean")
    require_sha256(raw.get("content_manifest_sha256"),
                   "build attestation.content_manifest_sha256")
    require_sha256(raw.get("wire_registry_sha256"),
                   "build attestation.wire_registry_sha256")
    return BuildAttestation(
        raw=raw, path=path, digest=sha256_file(path), fixture=fixture, native=native,
        commit=require_text(raw.get("commit"), "build attestation.commit"),
        dirty=dirty, unity=require_text(raw.get("unity"), "build attestation.unity"),
        os_name=require_text(raw.get("os"), "build attestation.os"),
        compressed_counters=require_bool(raw.get("compressed_counters"),
                                         "build attestation.compressed_counters"),
    )


def validate_trace(path: Path, expected_role: str) -> list[Mapping[str, Any]]:
    events: list[Mapping[str, Any]] = []
    try:
        with path.open("r", encoding="utf-8") as stream:
            for line_number, line in enumerate(stream, 1):
                if not line.strip():
                    raise ContractError(f"{path}:{line_number}: blank NDJSON line")
                try:
                    event = json.loads(line)
                except json.JSONDecodeError as exc:
                    raise ContractError(f"{path}:{line_number}: invalid NDJSON: {exc}") from exc
                events.append(require_mapping(event, f"{path}:{line_number}"))
    except OSError as exc:
        raise ContractError(f"cannot read trace {path}: {exc}") from exc
    if not events:
        raise ContractError(f"trace is empty: {path}")
    starts = [event for event in events if event.get("ev") == "session_start"]
    if len(starts) != 1:
        raise ContractError(f"{path}: expected exactly one session_start")
    effective = str(starts[0].get("role_effective", starts[0].get("role", ""))).lower()
    expected = "server" if expected_role == "dedicated-server" else "client"
    if effective != expected:
        raise ContractError(f"{path}: session role {effective!r}, expected {expected!r}")
    if not any(event.get("ev") == "session_end" for event in events):
        raise ContractError(f"{path}: session_end is missing")
    if expected == "server" and not any(event.get("ev") == "server_started" for event in events):
        raise ContractError(f"{path}: server_started is missing")
    if expected == "client" and not any(
            event.get("ev") == "client_connected" or
            (event.get("ev") == "session_state" and event.get("state") == "Connected")
            for event in events):
        raise ContractError(f"{path}: client connection evidence is missing")
    return events


def validate_load_profile_echo(events: Iterable[Mapping[str, Any]], *,
                               profile: str, condition: str) -> None:
    echoes = [event for event in events if event.get("ev") == "load_profile_active"]
    if len(echoes) != 1:
        raise ContractError(
            "standalone client trace must contain exactly one target-emitted "
            "load_profile_active event")
    echo = echoes[0]
    if echo.get("profile") != profile or echo.get("condition") != condition:
        raise ContractError(
            "target-emitted load profile/scenario echo does not match the selected run")


def validate_capture(run_dir: Path, raw: Any, *, fixture_mode: bool) -> dict[str, str]:
    block = require_mapping(raw, "native evidence.capture")
    capture = require_descendant(
        run_dir,
        resolve_declared_path(run_dir, block.get("path"), "native evidence.capture"),
        "native evidence.capture",
    )
    digest = check_hash(capture, block.get("sha256"), "native evidence.capture")
    if capture.stat().st_size <= 24:
        raise ContractError(f"native evidence capture contains no packet data: {capture}")
    provenance = require_descendant(
        run_dir,
        resolve_declared_path(run_dir, block.get("provenance"),
                              "native evidence.capture.provenance"),
        "native evidence.capture.provenance",
    )
    expected_provenance = capture.with_suffix(capture.suffix + ".provenance.json")
    if provenance != expected_provenance:
        raise ContractError(
            f"capture provenance must be beside the capture as {expected_provenance.name}")
    sidecar = load_json(provenance, "capture provenance")
    if sidecar.get("schema") != 1:
        raise ContractError("capture provenance schema must be integer 1")
    synthetic = require_bool(sidecar.get("synthetic"), "capture provenance.synthetic")
    if synthetic != fixture_mode:
        raise ContractError(
            f"capture provenance synthetic={synthetic} contradicts fixture mode")
    if sidecar.get("capture_file") != capture.name:
        raise ContractError("capture provenance names a different capture_file")
    require_text(sidecar.get("note", "fixture" if fixture_mode else "native capture"),
                 "capture provenance.note")
    if require_sha256(sidecar.get("capture_sha256"),
                      "capture provenance.capture_sha256") != digest:
        raise ContractError("capture provenance hash does not match the capture")
    return {"path": str(capture), "sha256": digest, "provenance": str(provenance)}


@dataclass(frozen=True)
class NativeRun:
    path: Path
    digest: str
    durability_path: Path | None
    durability_sha256: str | None


def validate_native_run(path: Path, topology: Topology, build: BuildAttestation,
                        prereg_sha256: str, topology_sha256: str, *,
                        fixture_mode: bool, require_durability: bool) -> NativeRun:
    raw = load_json(path, "native evidence")
    if raw.get("schema") != 1:
        raise ContractError("native evidence.schema must be integer 1")
    fixture = require_bool(raw.get("fixture"), "native evidence.fixture")
    native = require_bool(raw.get("native"), "native evidence.native")
    if fixture != fixture_mode or native == fixture_mode:
        raise ContractError("native evidence fixture/native flags contradict the run mode")
    if raw.get("status") != "complete":
        raise ContractError("native evidence.status must be 'complete'")
    expected_hashes = {
        "build_attestation_sha256": build.digest,
        "prereg_sha256": prereg_sha256,
        "topology_sha256": topology_sha256,
    }
    for name, expected in expected_hashes.items():
        if require_sha256(raw.get(name), f"native evidence.{name}") != expected:
            raise ContractError(f"native evidence.{name} does not match this collection")
    declared_topology = require_mapping(raw.get("topology"), "native evidence.topology")
    expected_topology = topology.to_dict()
    for name in ("condition", "client_count", "dedicated_server_count",
                 "standalone_client_count", "server_host", "client_hosts",
                 "impairment", "force_wrap"):
        if declared_topology.get(name) != expected_topology[name]:
            raise ContractError(f"native evidence.topology.{name} does not match the plan")
    profile = require_mapping(raw.get("load_profile"), "native evidence.load_profile")
    expected_profile = load_profile_for_mode(topology.mode)
    if profile.get("id") != expected_profile:
        raise ContractError(
            f"native evidence load profile is {profile.get('id')!r}, expected "
            f"{expected_profile!r}")
    processes = raw.get("processes")
    if not isinstance(processes, list):
        raise ContractError("native evidence.processes must be an array")
    servers = [item for item in processes
               if isinstance(item, Mapping) and item.get("role") == "dedicated-server"]
    clients = [item for item in processes
               if isinstance(item, Mapping) and item.get("role") == "standalone-client"]
    if len(servers) != 1 or len(clients) != topology.client_count:
        raise ContractError(
            "native evidence must name one dedicated server and exactly "
            f"{topology.client_count} standalone clients")
    indices = sorted(require_int(item.get("index"), "client process.index", 1)
                     for item in clients)
    if indices != list(range(1, topology.client_count + 1)):
        raise ContractError("standalone client indices must be contiguous from 1")
    if require_int(servers[0].get("index"), "server process.index", 0, 0) != 0:
        raise ContractError("the dedicated server process index must be 0")
    if servers[0].get("host") != topology.server_host:
        raise ContractError("dedicated server process host does not match topology")
    clients_by_index = {int(item["index"]): item for item in clients}
    for index, expected_host in enumerate(topology.client_hosts, 1):
        if clients_by_index[index].get("host") != expected_host:
            raise ContractError(
                f"standalone client {index} host does not match topology")
    seen_traces: set[Path] = set()
    server_events: list[Mapping[str, Any]] | None = None
    for item in processes:
        block = require_mapping(item, "native evidence.process")
        role = block.get("role")
        if role not in ("dedicated-server", "standalone-client"):
            raise ContractError(f"native evidence has unsupported process role {role!r}")
        if require_int(block.get("exit_code"), "process.exit_code", 0) != 0:
            raise ContractError(f"{role} process did not exit successfully")
        if not require_bool(block.get("connected"), "process.connected"):
            raise ContractError(f"{role} process lacks connection evidence")
        if require_bool(block.get("native"), "process.native") == fixture_mode:
            raise ContractError(f"{role} process native flag contradicts run mode")
        trace = require_descendant(
            path.parent,
            resolve_declared_path(path.parent, block.get("trace"), "process.trace"),
            "process.trace",
        )
        if trace in seen_traces:
            raise ContractError(f"multiple processes declare the same trace: {trace}")
        seen_traces.add(trace)
        check_hash(trace, block.get("trace_sha256"), "process.trace")
        events = validate_trace(trace, str(role))
        if role == "dedicated-server":
            server_events = events
        elif topology.mode == "traversal":
            validate_load_profile_echo(
                events, profile=expected_profile, condition=topology.condition)
    assert server_events is not None
    connected_ids = {event.get("cid") for event in server_events
                     if event.get("ev") == "client_connected"}
    if len(connected_ids) != topology.client_count:
        raise ContractError(
            "dedicated server trace does not name every standalone client connection")
    console = require_mapping(raw.get("console"), "native evidence.console")
    if not require_bool(console.get("clean"), "native evidence.console.clean"):
        raise ContractError("native run console is not clean")
    for name in ("unexpected_errors", "unexpected_exceptions",
                 "warning_baseline_exceeded"):
        if require_int(console.get(name), f"native evidence.console.{name}", 0) != 0:
            raise ContractError(f"native run console reports {name}")
    validate_capture(path.parent, raw.get("capture"), fixture_mode=fixture_mode)
    wraps = require_mapping(raw.get("wrap"), "native evidence.wrap")
    tick_wrap = require_bool(wraps.get("tick_observed"),
                             "native evidence.wrap.tick_observed")
    sequence_wrap = require_bool(wraps.get("sequence_observed"),
                                 "native evidence.wrap.sequence_observed")
    if topology.force_wrap:
        if not build.compressed_counters:
            raise ContractError("forced-wrap condition requires a compressed-counter build")
        if not tick_wrap or not sequence_wrap:
            raise ContractError("forced-wrap condition did not observe tick and sequence wrap")
    durability_path: Path | None = None
    durability_sha: str | None = None
    durability = raw.get("durability_samples")
    if durability is not None:
        durability_block = require_mapping(durability, "native evidence.durability_samples")
        durability_path = require_descendant(
            path.parent,
            resolve_declared_path(
                path.parent, durability_block.get("path"),
                "native evidence.durability_samples"),
            "native evidence.durability_samples",
        )
        durability_sha = check_hash(
            durability_path, durability_block.get("sha256"),
            "native evidence.durability_samples")
    if require_durability and durability_path is None:
        raise ContractError("soak run is missing native durability samples")
    return NativeRun(path=path, digest=sha256_file(path),
                     durability_path=durability_path,
                     durability_sha256=durability_sha)
