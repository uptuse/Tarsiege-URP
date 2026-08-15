#!/usr/bin/env python3
"""Locally executable release chaos cases that exercise production artifact writers."""

from __future__ import annotations

import argparse
import errno
import importlib.util
import json
import os
import signal
import sys
import tempfile
from datetime import datetime, timezone
from pathlib import Path
from typing import Sequence
from unittest import mock


ROOT = Path(__file__).resolve().parents[2]
REPLAY_FORMAT = ROOT / "Tools/replay/format.py"
SCALE_DIR = ROOT / "Tools/scale"
if str(SCALE_DIR) not in sys.path:
    sys.path.insert(0, str(SCALE_DIR))

from candidate_bind import bind  # noqa: E402
from contract import ContractError, sha256_file  # noqa: E402
import native_load_driver as native_driver  # noqa: E402


SERVER_KILL_PROFILE = "quiet-v1"
SERVER_KILL_CONDITION = "quiet-c01"


class ChaosError(RuntimeError):
    pass


def load_replay_module():
    spec = importlib.util.spec_from_file_location("tarsiege_replay_format", REPLAY_FORMAT)
    if spec is None or spec.loader is None:
        raise ChaosError(f"cannot load replay writer from {REPLAY_FORMAT}")
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


def disk_full() -> None:
    replay = load_replay_module()
    with tempfile.TemporaryDirectory(prefix="tarsiege-disk-full-") as temporary:
        root = Path(temporary)
        destination = root / "match.tsrp"
        original = b"previous-complete-evidence"
        destination.write_bytes(original)
        writer = replay.ReplayWriter(1, "12" * 32)
        writer.add_wire(1, 1, b"committed-event")

        with mock.patch.object(replay.os, "fsync",
                               side_effect=OSError(errno.ENOSPC, "simulated disk full")):
            try:
                writer.write(destination, overwrite=True)
            except OSError as exc:
                if exc.errno != errno.ENOSPC:
                    raise ChaosError(f"unexpected writer error: {exc}") from exc
            else:
                raise ChaosError("replay writer reported success under simulated ENOSPC")

        if destination.read_bytes() != original:
            raise ChaosError("disk-full write corrupted the prior finalized evidence")
        leftovers = list(root.glob(f".{destination.name}.*"))
        if leftovers:
            raise ChaosError(f"disk-full write left {len(leftovers)} partial temporary files")


def load_b1_analyzer():
    path = ROOT / "Tools/analyze-b1.py"
    spec = importlib.util.spec_from_file_location("tarsiege_analyze_b1", path)
    if spec is None or spec.loader is None:
        raise ChaosError(f"cannot load truncation analyzer from {path}")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def require_analyzer_refusal(trace: Path) -> str:
    analyzer = load_b1_analyzer()
    try:
        analyzer.load_trace(trace)
    except analyzer.AnalysisError as exc:
        if "no session_end" not in str(exc):
            raise ChaosError(f"analyzer refused killed trace for wrong reason: {exc}") from exc
        return str(exc)
    raise ChaosError("analyzer accepted a server-kill trace as a complete run")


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


def server_kill(args: argparse.Namespace) -> dict:
    bundle = bind(
        candidate_path=args.candidate, fleet_path=args.fleet,
        attestation_path=args.build_attestation, server=args.server,
        client=args.client, load_driver=args.load_driver,
        buildreport_receipt=args.buildreport_receipt, elf_receipt=args.elf_receipt,
        project_root=args.project_root)
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=False)
    prereg_sha = sha256_file(args.preregistration)
    topology_sha = sha256_file(args.topology)
    command_args = argparse.Namespace(
        server=args.server.resolve(), client=args.client.resolve(), port=args.port,
        seconds=args.seconds, condition=SERVER_KILL_CONDITION, prereg_sha256=prereg_sha,
        topology_sha256=topology_sha, delay_ms=0, jitter_ms=0, loss_percent=0,
        loss_interval=0, build_attestation=args.build_attestation,
        load_profile=SERVER_KILL_PROFILE)
    server_trace, server_log = out / "server.ndjson", out / "server.log"
    client_trace, client_log = out / "client.ndjson", out / "client.log"
    server = client = None
    try:
        server = native_driver.start_child(
            "dedicated-server", 0, "local",
            native_driver.server_command(command_args, server_trace, server_log),
            server_trace, server_log)
        native_driver.wait_for_event(server, "server_started", args.startup_timeout)
        client = native_driver.start_child(
            "standalone-client", 1, "local",
            native_driver.client_command(command_args, 1, client_trace, client_log),
            client_trace, client_log)
        native_driver.wait_for_event(client, "client_connected", args.startup_timeout)
        os.killpg(server.process.pid, signal.SIGKILL)
        server.process.wait(timeout=10)
    finally:
        if client is not None:
            native_driver.stop_process(client.process)
        if server is not None:
            native_driver.stop_process(server.process)
    if server is None or server.process.returncode in (None, 0):
        raise ChaosError("server process was not killed")
    refusal = require_analyzer_refusal(server_trace)
    if (out / "native-evidence.json").exists():
        raise ChaosError("server kill left a finalized native-evidence record")
    partials = sorted(path.name for path in out.rglob("*.tmp"))
    if partials:
        raise ChaosError("server kill left partial temporary files: " + ", ".join(partials))
    missing_logs = [str(path) for path in (server_log, client_log) if not path.is_file()]
    if missing_logs:
        raise ChaosError("server kill did not retain both process logs: " + ", ".join(missing_logs))
    console = native_driver.console_counts((server_log, client_log))
    if not console["clean"]:
        raise ChaosError("server-kill logs contain unexpected errors or exceptions")
    receipt = {
        "gate_id": "chaos.serverkill", "outcome": "pass",
        "recorded_at": datetime.now(timezone.utc).isoformat(timespec="microseconds").replace(
            "+00:00", "Z"),
        "build_id": bundle.build_id, "protocol_version": bundle.protocol_version,
        "content_hash": bundle.content_hash,
        "server_sha256": bundle.server_sha256, "client_sha256": bundle.client_sha256,
        "killed_exit_code": server.process.returncode,
        "server_trace": {"path": str(server_trace), "sha256": sha256_file(server_trace)},
        "analyzer_refusal": refusal, "partial_temporaries": 0,
        "finalized_native_evidence": False,
    }
    write_atomic(args.evidence, receipt)
    return receipt


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--case", required=True, choices=("disk-full", "server-kill"))
    for name in ("server", "client", "load-driver", "candidate", "fleet",
                 "build-attestation", "buildreport-receipt", "elf-receipt",
                 "topology", "preregistration", "out", "evidence"):
        parser.add_argument("--" + name, type=Path)
    parser.add_argument("--project-root", type=Path, default=ROOT)
    parser.add_argument("--port", type=int, default=9077)
    parser.add_argument("--seconds", type=int, default=30)
    parser.add_argument("--startup-timeout", type=int, default=180)
    args = parser.parse_args(argv)
    try:
        if args.case == "disk-full":
            disk_full()
        else:
            required = ("server", "client", "load_driver", "candidate", "fleet",
                        "build_attestation", "buildreport_receipt", "elf_receipt",
                        "topology", "preregistration", "out", "evidence")
            missing = [name.replace("_", "-") for name in required
                       if getattr(args, name) is None]
            if missing:
                raise ContractError("server-kill missing arguments: " + ", ".join(missing))
            receipt = server_kill(args)
            print(json.dumps(receipt, sort_keys=True))
            return 0
    except ChaosError as exc:
        print(f"release chaos failed: {exc}", file=sys.stderr)
        return 1
    except (ContractError, OSError, ImportError, ValueError) as exc:
        print(f"release chaos failed: {exc}", file=sys.stderr)
        return 2 if args.case == "server-kill" else 1
    print(f"release chaos {args.case} passed")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
