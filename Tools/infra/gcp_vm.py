#!/usr/bin/env python3
"""GCP VM lifecycle for the Tarsiege L2 ("prove 64") engineering load test.

Build artifacts are produced on the Mac; this tool creates a throwaway Linux VM,
provisions it, ships the build + Tools/ over, drives commands on it, pulls
results back, and deletes it again. Nothing here is a release-gate step --
`Tools/infra/loadtest.sh` (run ON the VM) is the L2 ladder driver, and it
labels its own output `engineering_evidence_only: true`.

Subcommands: create, provision, push, run, fetch, delete, status, cost-estimate.

Every subcommand accepts --dry-run, which prints the exact gcloud/rsync/scp
commands as JSON (top-level "verdict": "dry-run") and executes nothing. Without
--dry-run the commands actually run, streaming to stdout/stderr, and the tool
prints a final JSON summary. cost-estimate never touches the network either way.

Config is read from Tools/infra/gcp.env (see gcp.env.example); only PROJECT_ID
is mandatory, everything else has a built-in default matching the example.

Exit 0: subcommand completed (dry-run counts as completed). Exit 1: a live
command exited non-zero. Exit 2: could not run -- bad arguments, missing/broken
config, or (--self-test) a fixture disagreed with its expectation.

Stdlib only. Bash 3.2-compatible wrapper: gcp-vm.sh.
"""

from __future__ import annotations

import argparse
import json
import shlex
import subprocess
import sys
import tempfile
from dataclasses import dataclass
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parent.parent

DEFAULT_ENV_FILE = HERE / "gcp.env"

DEFAULTS: dict[str, str] = {
    "ZONE": "us-central1-a",
    "REGION": "us-central1",
    "VM_NAME": "tarsiege-loadtest",
    "MACHINE_TYPE": "c2d-standard-32",
    "IMAGE_FAMILY": "ubuntu-2404-lts-amd64",
    "IMAGE_PROJECT": "ubuntu-os-cloud",
    "BOOT_DISK_SIZE_GB": "200",
    "BOOT_DISK_TYPE": "pd-ssd",
    "REMOTE_DIR": "~/tarsiege-loadtest",
}
REQUIRED_KEYS = ("PROJECT_ID",)

# Approximate on-demand / spot US-central1 list prices (USD/hour) for the
# shapes this tool recommends. These are ballpark figures for planning a
# campaign's budget, NOT a billing guarantee -- confirm at
# https://cloud.google.com/compute/vm-instance-pricing before a long soak.
# (32 vCPU shapes only; add a row here if you add a MACHINE_TYPE.)
MACHINE_COSTS: dict[str, dict[str, float]] = {
    "c2d-standard-32": {"on_demand": 1.1927, "spot": 0.2861},
    "n2d-standard-32": {"on_demand": 1.0562, "spot": 0.2536},
    "n2-standard-32": {"on_demand": 1.5136, "spot": 0.3631},
}


class ConfigError(RuntimeError):
    """gcp.env is missing, unreadable, or missing a required key."""


class UsageError(RuntimeError):
    """Bad CLI arguments for the requested subcommand."""


# --------------------------------------------------------------------------
# config
# --------------------------------------------------------------------------

def load_env_file(path: Path) -> dict[str, str]:
    if not path.is_file():
        raise ConfigError(
            f"config file not found: {path} "
            f"(copy {HERE / 'gcp.env.example'} to {path} and fill in PROJECT_ID)")
    values: dict[str, str] = {}
    for line_number, raw in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        if "=" not in line:
            raise ConfigError(f"{path}:{line_number}: expected KEY=VALUE, got {raw!r}")
        key, _, value = line.partition("=")
        key = key.strip()
        value = value.strip()
        if len(value) >= 2 and value[0] == value[-1] == '"':
            value = value[1:-1]
        if not key:
            raise ConfigError(f"{path}:{line_number}: empty key")
        values[key] = value
    return values


def load_config(env_path: Path) -> dict[str, str]:
    provided = load_env_file(env_path)
    merged = dict(DEFAULTS)
    merged.update({key: value for key, value in provided.items() if value != ""})
    missing = [key for key in REQUIRED_KEYS if not merged.get(key)]
    if missing:
        raise ConfigError(
            f"{env_path} is missing required value(s): {', '.join(missing)}")
    return merged


# --------------------------------------------------------------------------
# step plumbing
# --------------------------------------------------------------------------

@dataclass(frozen=True)
class Step:
    description: str
    argv: list[str]


def render_step(step: Step) -> dict[str, Any]:
    return {"description": step.description, "argv": step.argv,
            "shell": shlex.join(step.argv)}


def execute_steps(steps: list[Step], *, dry_run: bool) -> tuple[dict[str, Any], int]:
    if dry_run:
        payload = {"verdict": "dry-run", "steps": [render_step(step) for step in steps]}
        return payload, 0
    results = []
    overall_ok = True
    for step in steps:
        completed = subprocess.run(step.argv, cwd=str(REPO_ROOT), check=False)
        ok = completed.returncode == 0
        overall_ok = overall_ok and ok
        results.append({"description": step.description, "argv": step.argv,
                        "exit_code": completed.returncode})
        if not ok:
            break
    payload = {"verdict": "pass" if overall_ok else "fail", "steps": results}
    return payload, (0 if overall_ok else 1)


# --------------------------------------------------------------------------
# gcloud/ssh/scp command builders
# --------------------------------------------------------------------------

def gcloud_ssh_argv(cfg: dict[str, str], remote_command: str) -> list[str]:
    return [
        "gcloud", "compute", "ssh", cfg["VM_NAME"],
        f"--project={cfg['PROJECT_ID']}", f"--zone={cfg['ZONE']}",
        f"--command={remote_command}",
    ]


def gcloud_scp_argv(cfg: dict[str, str], source: str, dest: str, *,
                    recurse: bool = False) -> list[str]:
    argv = ["gcloud", "compute", "scp"]
    if recurse:
        argv.append("--recurse")
    argv += [source, dest, f"--project={cfg['PROJECT_ID']}", f"--zone={cfg['ZONE']}"]
    return argv


def build_create_steps(cfg: dict[str, str], *, spot: bool) -> list[Step]:
    argv = [
        "gcloud", "compute", "instances", "create", cfg["VM_NAME"],
        f"--project={cfg['PROJECT_ID']}", f"--zone={cfg['ZONE']}",
        f"--machine-type={cfg['MACHINE_TYPE']}",
        f"--image-family={cfg['IMAGE_FAMILY']}",
        f"--image-project={cfg['IMAGE_PROJECT']}",
        f"--boot-disk-size={cfg['BOOT_DISK_SIZE_GB']}GB",
        f"--boot-disk-type={cfg['BOOT_DISK_TYPE']}",
        "--tags=tarsiege-loadtest",
    ]
    if spot:
        # Cheap for a short c08/c16/c64 pass; NOT for the overnight soak --
        # a preemption mid-soak invalidates the "one uninterrupted session"
        # premise soak-long.sh documents.
        argv += ["--provisioning-model=SPOT", "--instance-termination-action=STOP"]
    return [Step("create the load-test VM", argv)]


PROVISION_SCRIPT = (
    "set -eu; "
    "sudo apt-get update -y && "
    "sudo apt-get install -y tcpdump ripgrep python3; "
    "sudo install -d -m 755 /etc/security/limits.d && "
    "printf '%s\\n' '* soft nofile 1048576' '* hard nofile 1048576' "
    "'* soft nproc 65536' '* hard nproc 65536' "
    "| sudo tee /etc/security/limits.d/99-tarsiege.conf >/dev/null && "
    "sudo sysctl -w net.ipv4.ip_local_port_range='1024 65535' && "
    "printf 'net.ipv4.ip_local_port_range = 1024 65535\\n' "
    "| sudo tee /etc/sysctl.d/99-tarsiege.conf >/dev/null"
)


def build_provision_steps(cfg: dict[str, str]) -> list[Step]:
    return [Step(
        "install tcpdump/ripgrep/python3, raise nofile/nproc for ~70 processes, "
        "widen the ephemeral port range",
        gcloud_ssh_argv(cfg, PROVISION_SCRIPT),
    )]


def build_push_steps(cfg: dict[str, str], *, build_tarball: Path | None,
                     extract: bool) -> list[Step]:
    remote_dir = cfg["REMOTE_DIR"]
    steps = [Step(
        "create the remote working directory",
        gcloud_ssh_argv(cfg, f"mkdir -p {shlex.quote(remote_dir)}"),
    ), Step(
        "sync Tools/ (native_load_driver.py's transitive deps live outside "
        "Tools/scale -- see the README note on this)",
        gcloud_scp_argv(cfg, str(REPO_ROOT / "Tools"),
                        f"{cfg['VM_NAME']}:{remote_dir}/", recurse=True),
    )]
    if build_tarball is not None:
        remote_tarball = f"{remote_dir}/build.tar.gz"
        steps.append(Step(
            "copy the build tarball",
            gcloud_scp_argv(cfg, str(build_tarball),
                            f"{cfg['VM_NAME']}:{remote_tarball}"),
        ))
        if extract:
            extract_cmd = (
                f"mkdir -p {shlex.quote(remote_dir)}/build && "
                f"tar -xzf {shlex.quote(remote_tarball)} -C {shlex.quote(remote_dir)}/build"
            )
            steps.append(Step(
                "extract the tarball to <remote-dir>/build "
                "(expects Linux64/ and Linux64Client/ at its root, matching "
                "Tools/build-multiplayer.sh's build_root layout)",
                gcloud_ssh_argv(cfg, extract_cmd),
            ))
    return steps


def build_run_steps(cfg: dict[str, str], *, remote_command: str) -> list[Step]:
    return [Step(f"run on {cfg['VM_NAME']}: {remote_command}",
                 gcloud_ssh_argv(cfg, remote_command))]


def build_fetch_steps(cfg: dict[str, str], *, remote_path: str,
                      out_dir: Path) -> list[Step]:
    return [Step(
        f"pull {remote_path} back to {out_dir}",
        gcloud_scp_argv(cfg, f"{cfg['VM_NAME']}:{remote_path}", str(out_dir),
                        recurse=True),
    )]


def build_delete_steps(cfg: dict[str, str]) -> list[Step]:
    return [Step(
        "destroy the VM (the default hygiene -- delete after every campaign)",
        ["gcloud", "compute", "instances", "delete", cfg["VM_NAME"],
         f"--project={cfg['PROJECT_ID']}", f"--zone={cfg['ZONE']}", "--quiet"],
    )]


def build_status_steps(cfg: dict[str, str]) -> list[Step]:
    return [Step(
        "describe the VM",
        ["gcloud", "compute", "instances", "describe", cfg["VM_NAME"],
         f"--project={cfg['PROJECT_ID']}", f"--zone={cfg['ZONE']}",
         "--format=json"],
    )]


# --------------------------------------------------------------------------
# cost-estimate (pure, no network either way)
# --------------------------------------------------------------------------

def estimate_cost(machine_type: str, hours: float, *, spot: bool) -> dict[str, Any]:
    if machine_type not in MACHINE_COSTS:
        raise UsageError(
            f"no built-in price for machine type {machine_type!r}; known: "
            + ", ".join(sorted(MACHINE_COSTS)))
    if hours <= 0:
        raise UsageError("--hours must be positive")
    rate = MACHINE_COSTS[machine_type]["spot" if spot else "on_demand"]
    return {
        "verdict": "estimate",
        "machine_type": machine_type,
        "spot": spot,
        "hourly_usd": round(rate, 4),
        "hours": hours,
        "estimated_usd": round(rate * hours, 2),
        "note": ("approximate us-central1 list price, not a billing guarantee -- "
                "confirm at cloud.google.com/compute/vm-instance-pricing; the "
                "GCP free-trial credit (~$300/90 days, see GCP_SETUP_RUNBOOK.md) "
                "covers this until it runs out"),
    }


# --------------------------------------------------------------------------
# CLI
# --------------------------------------------------------------------------

def add_common_args(parser: argparse.ArgumentParser) -> None:
    parser.add_argument("--env-file", type=Path, default=DEFAULT_ENV_FILE)
    parser.add_argument("--dry-run", action="store_true")


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--self-test", action="store_true",
                        help="run offline fixtures, print a verdict, exit 0/1")
    sub = parser.add_subparsers(dest="subcommand")

    create = sub.add_parser("create", help="create the load-test VM")
    add_common_args(create)
    create.add_argument("--spot", action="store_true",
                        help="preemptible/spot pricing -- cheap for short c08/c16/c64 "
                             "runs, wrong for the overnight soak")

    provision = sub.add_parser("provision", help="install deps + raise ulimits over SSH")
    add_common_args(provision)

    push = sub.add_parser("push", help="sync Tools/ and (optionally) a build tarball")
    add_common_args(push)
    push.add_argument("--build-tarball", type=Path,
                      help="tar.gz of Builds/ (Linux64/, Linux64Client/ at its root)")
    push.add_argument("--no-extract", action="store_true",
                      help="copy the tarball but don't auto-extract it remotely")

    run = sub.add_parser("run", help="run one command on the VM, streaming output")
    add_common_args(run)
    run.add_argument("--command", required=True, help="remote shell command")

    fetch = sub.add_parser("fetch", help="pull result artifacts back")
    add_common_args(fetch)
    fetch.add_argument("--remote-path", default=None,
                       help="default: <REMOTE_DIR>/results")
    fetch.add_argument("--out-dir", type=Path, default=None,
                       help="default: Artifacts/gcp/<UTC timestamp>")

    delete = sub.add_parser("delete", help="destroy the VM (default hygiene)")
    add_common_args(delete)

    status = sub.add_parser("status", help="describe the VM")
    add_common_args(status)

    cost = sub.add_parser("cost-estimate", help="print $/hr and $/campaign, offline")
    add_common_args(cost)
    cost.add_argument("--machine-type", default=None,
                      help="default: MACHINE_TYPE from gcp.env")
    cost.add_argument("--hours", type=float, default=1.0)

    return parser


def utc_stamp() -> str:
    return datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ")


def dispatch(args: argparse.Namespace) -> tuple[dict[str, Any], int]:
    if args.subcommand == "cost-estimate":
        cfg = load_config(args.env_file) if args.machine_type is None else None
        machine_type = args.machine_type or cfg["MACHINE_TYPE"]  # type: ignore[index]
        payload = estimate_cost(machine_type, args.hours, spot=False)
        payload_spot = estimate_cost(machine_type, args.hours, spot=True)
        payload["spot_comparison"] = payload_spot
        return payload, 0

    cfg = load_config(args.env_file)

    if args.subcommand == "create":
        steps = build_create_steps(cfg, spot=args.spot)
    elif args.subcommand == "provision":
        steps = build_provision_steps(cfg)
    elif args.subcommand == "push":
        steps = build_push_steps(cfg, build_tarball=args.build_tarball,
                                 extract=not args.no_extract)
    elif args.subcommand == "run":
        steps = build_run_steps(cfg, remote_command=args.command)
    elif args.subcommand == "fetch":
        remote_path = args.remote_path or f"{cfg['REMOTE_DIR']}/results"
        out_dir = args.out_dir or (REPO_ROOT / "Artifacts" / "gcp" / utc_stamp())
        if not args.dry_run:
            out_dir.mkdir(parents=True, exist_ok=True)
        steps = build_fetch_steps(cfg, remote_path=remote_path, out_dir=out_dir)
    elif args.subcommand == "delete":
        steps = build_delete_steps(cfg)
    elif args.subcommand == "status":
        steps = build_status_steps(cfg)
    else:
        raise UsageError(f"unknown subcommand: {args.subcommand!r}")

    return execute_steps(steps, dry_run=args.dry_run)


# --------------------------------------------------------------------------
# self-test
# --------------------------------------------------------------------------

def _write_env(tmp: Path, body: str) -> Path:
    path = tmp / "gcp.env"
    path.write_text(body, encoding="utf-8")
    return path


def self_test() -> int:
    checks: list[dict[str, Any]] = []
    passed = True

    def record(name: str, ok: bool, detail: str = "") -> None:
        nonlocal passed
        passed = passed and ok
        checks.append({"fixture": name, "ok": ok, "detail": detail})

    parser = build_parser()

    # RED DIRECTIONS FIRST.
    with tempfile.TemporaryDirectory() as tmp_str:
        tmp = Path(tmp_str)
        missing = tmp / "does-not-exist.env"
        try:
            load_config(missing)
            record("missing config file raises", False, "no exception")
        except ConfigError:
            record("missing config file raises", True)

        empty = _write_env(tmp, "# no project id\nZONE=us-central1-a\n")
        try:
            load_config(empty)
            record("missing PROJECT_ID raises", False, "no exception")
        except ConfigError as exc:
            record("missing PROJECT_ID raises", "PROJECT_ID" in str(exc), str(exc))

        malformed = _write_env(tmp, "PROJECT_ID tarsiege-123\n")
        try:
            load_config(malformed)
            record("malformed line raises", False, "no exception")
        except ConfigError:
            record("malformed line raises", True)

    try:
        estimate_cost("does-not-exist-shape", 1.0, spot=False)
        record("unknown machine type raises", False, "no exception")
    except UsageError:
        record("unknown machine type raises", True)

    try:
        estimate_cost("c2d-standard-32", -1.0, spot=False)
        record("non-positive hours raises", False, "no exception")
    except UsageError:
        record("non-positive hours raises", True)

    args = parser.parse_args(["push", "--dry-run"])
    if args.build_tarball is None:
        with tempfile.TemporaryDirectory() as tmp_str:
            tmp = Path(tmp_str)
            env_path = _write_env(tmp, "PROJECT_ID=tarsiege-test\n")
            cfg = load_config(env_path)
            steps = build_push_steps(cfg, build_tarball=None, extract=True)
            record("push with no tarball still syncs Tools/", len(steps) == 2,
                   json.dumps([s.description for s in steps]))

    # THE GREEN DIRECTION LAST, so a fixture defect cannot hide behind it.
    with tempfile.TemporaryDirectory() as tmp_str:
        tmp = Path(tmp_str)
        env_path = _write_env(tmp, "PROJECT_ID=tarsiege-999999\n")
        cfg = load_config(env_path)
        record("defaults fill in when only PROJECT_ID is set",
               cfg["ZONE"] == "us-central1-a" and cfg["MACHINE_TYPE"] == "c2d-standard-32",
               json.dumps(cfg))

        create_argv = build_create_steps(cfg, spot=False)[0].argv
        record("create argv names project/zone/machine-type",
               f"--project={cfg['PROJECT_ID']}" in create_argv
               and f"--zone={cfg['ZONE']}" in create_argv
               and any(a.startswith("--machine-type=") for a in create_argv))

        spot_argv = build_create_steps(cfg, spot=True)[0].argv
        record("create --spot adds provisioning-model=SPOT",
               "--provisioning-model=SPOT" in spot_argv)

        provision_argv = build_provision_steps(cfg)[0].argv
        record("provision ssh command mentions tcpdump and nofile",
               "tcpdump" in provision_argv[-1] and "nofile" in provision_argv[-1])

        tarball = tmp / "build.tar.gz"
        tarball.write_bytes(b"not a real tarball, just needs to exist")
        push_argv_all = build_push_steps(cfg, build_tarball=tarball, extract=True)
        record("push with tarball adds mkdir + Tools sync + scp + extract",
               len(push_argv_all) == 4)
        record("push extract step tars into <remote>/build",
               "build" in push_argv_all[-1].argv[-1])

        run_argv = build_run_steps(cfg, remote_command="echo hi")[0].argv
        record("run embeds the exact command", run_argv[-1] == "--command=echo hi")

        fetch_argv = build_fetch_steps(
            cfg, remote_path=f"{cfg['REMOTE_DIR']}/results",
            out_dir=REPO_ROOT / "Artifacts" / "gcp" / "20260101T000000Z")[0].argv
        record("fetch names the VM as source and --recurse",
               any(a == "--recurse" for a in fetch_argv)
               and any(a.startswith(f"{cfg['VM_NAME']}:") for a in fetch_argv))

        delete_argv = build_delete_steps(cfg)[0].argv
        record("delete is --quiet (no interactive prompt to hang a script)",
               "--quiet" in delete_argv)

        status_argv = build_status_steps(cfg)[0].argv
        record("status asks for --format=json", "--format=json" in status_argv)

        cost = estimate_cost("c2d-standard-32", 3.0, spot=False)
        record("cost-estimate scales linearly with hours",
               abs(cost["estimated_usd"] - round(1.1927 * 3.0, 2)) < 0.01,
               json.dumps(cost))

        payload, code = execute_steps(build_status_steps(cfg), dry_run=True)
        record("dry-run never executes and reports verdict dry-run",
               payload["verdict"] == "dry-run" and code == 0)

    print(json.dumps({"verdict": "pass" if passed else "fail", "checks": checks},
                     indent=1))
    return 0 if passed else 1


# --------------------------------------------------------------------------

def main(argv: list[str] | None = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)
    if args.self_test:
        return self_test()
    if not args.subcommand:
        parser.print_usage(sys.stderr)
        return 2
    try:
        payload, code = dispatch(args)
    except (ConfigError, UsageError) as exc:
        print(json.dumps({"verdict": "could-not-run", "reason": str(exc)}),
              file=sys.stderr)
        return 2
    print(json.dumps(payload, indent=1))
    return code


if __name__ == "__main__":
    raise SystemExit(main())
