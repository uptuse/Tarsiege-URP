#!/usr/bin/env python3
"""Stand up (and keep) the LIVE Let Gravity Wait community server on one small Linux box.

This is the automation of `docs/SERVER_OPS_RUNBOOK.md`. Where the two disagree,
the runbook is the authority and this file is the bug -- with one deliberate
exception, recorded in both: the systemd units here set `Restart=on-failure` and
put `StartLimitBurst`/`StartLimitIntervalSec` in `[Unit]`, which is where systemd
documents them.

NOT the load-test box. `Tools/infra/gcp-vm.sh` provisions a throwaway 32-vCPU
machine and deletes it the same day; its default shape costs roughly a hundred
times what a live game server does. This tool creates a small, long-lived VM with
a RESERVED external IP, because the address is the thing your players typed in.

    create      small VM + static IP + firewall rules scoped to the VM's tag
    provision   python3, nginx, the service user, the directories
    push        ship Builds/Linux64 up as a tarball and extract it
    install      render + install the units, nginx conf, logrotate rule and watchdog
    status       systemd state, registry health, a UDP probe of the game port
    health       ask the box's public /health page: is the server actually up?
    update       push a new build, restart, print the redistribution warning
    logs         journalctl (did systemd start it) + server.log (what it printed)
    delete       destroy the VM, its rules and its reserved address
    render       render the templates to a directory or stdout, no network
    udp-probe    probe one UDP port and say what came back, no network config
    health-probe fetch one /health URL and judge it (200 / 503 / stale), no config

Every subcommand accepts --dry-run, which prints the exact gcloud/tar/curl
commands as JSON ("verdict": "dry-run") and executes nothing. `render`,
`udp-probe` and `health-probe` never touch gcloud either way.

Config is Tools/infra/live.env (see live.env.example). The six flags in the
runbook's FORBIDDEN IN PRODUCTION table may not appear in ANY value in it, and
may not appear in any rendered unit; either is a refusal, not a warning.

Exit 0: completed (dry-run counts). Exit 1: a live command exited non-zero, or a
probe came back negative. Exit 2: could not run -- bad arguments, missing or
poisoned config, a template placeholder with nothing to fill it, or (--self-test)
a fixture disagreed with its expectation.

Stdlib only. Bash 3.2-compatible wrapper: deploy-live.sh.
"""

from __future__ import annotations

import argparse
import json
import re
import shlex
import socket
import subprocess
import sys
import tempfile
import time
from dataclasses import dataclass, field
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parent.parent
TEMPLATE_DIR = HERE / "templates"
DEFAULT_ENV_FILE = HERE / "live.env"

# --------------------------------------------------------------------------
# contract with docs/SERVER_OPS_RUNBOOK.md
# --------------------------------------------------------------------------

# The FORBIDDEN IN PRODUCTION table. Every one of these has to be typed by hand,
# which is exactly why the risk is a unit file copy-pasted from a test run.
FORBIDDEN_FLAGS = (
    "autoQuitSeconds",
    "tracePath",
    "simDelayMs",
    "simJitterMs",
    "simLossPercent",
    "simLossInterval",
)

# DiscoveryProtocol.cs: MinServerIdLength/MaxServerIdLength/MaxNameLength/
# MaxRegionLength/MaxAddressLength, and IsBindAddress.
SERVER_ID_MIN = 8
SERVER_ID_MAX = 64
SERVER_NAME_MAX = 48
SERVER_REGION_MAX = 16
PUBLIC_ADDRESS_MAX = 255
BIND_ADDRESSES = ("0.0.0.0", "::", "[::]")
SERVER_ID_RE = re.compile(r"^[A-Za-z0-9._-]+$")

# systemd parses %-sequences as specifiers and its own quoting on ExecStart. A
# name carrying any of these turns into something other than what the operator
# typed, in a file nobody re-reads.
SERVER_NAME_BANNED = ('"', "\\", "$", "%", "\n", "\r")

DEFAULTS: dict[str, str] = {
    "ZONE": "us-central1-a",
    "REGION": "us-central1",
    "VM_NAME": "tarsiege-live",
    # The runbook sizes a friends-scale server at 2 vCPU / 2-4 GB and quotes
    # $15-25/month against exactly that shape. e2-medium IS that shape. Anything
    # bigger is a defensible choice and a different bill, so it has to be typed.
    "MACHINE_TYPE": "e2-medium",
    "IMAGE_FAMILY": "ubuntu-2404-lts-amd64",
    "IMAGE_PROJECT": "ubuntu-os-cloud",
    "BOOT_DISK_SIZE_GB": "50",
    "BOOT_DISK_TYPE": "pd-balanced",
    "STATIC_IP_NAME": "tarsiege-live-ip",
    "NETWORK": "default",
    "NETWORK_TAG": "tarsiege-live",
    "SSH_SOURCE_RANGES": "0.0.0.0/0",
    "GAME_PORT": "7979",
    "REGISTRY_PUBLIC_PORT": "8080",
    "REGISTRY_LOOPBACK_PORT": "8477",
    "SERVICE_USER": "tarsiege",
    "INSTALL_DIR": "/opt/tarsiege",
    "SERVICES_DIR": "/opt/tarsiege-services",
    "LOG_DIR": "/var/log/tarsiege",
    "DOWNLOADS_DIR": "/var/www/downloads",
    # Where the watchdog writes the file nginx serves at /health. Two files live
    # here: health-up.json when the last check passed, health-down.json when it
    # did not, and nginx picks the status code by which one exists.
    "HEALTH_DIR": "/var/www/health",
    "WATCHDOG_BIN": "/usr/local/bin/tarsiege-watchdog",
    # Every this-many seconds the timer fires. Two minutes is short enough that a
    # dead server is noticed inside a coffee break and long enough that the check
    # is free.
    "WATCHDOG_INTERVAL_SEC": "120",
    # Cloud Storage bucket for the client zips (Tools/infra/host-downloads.sh).
    # Blank derives one from PROJECT_ID, because bucket names are globally unique.
    "DOWNLOADS_BUCKET": "",
    "STAGE_DIR": "tarsiege-stage",
    "ENABLE_REGISTRY": "1",
    "SERVER_ID": "",
    "SERVER_NAME": "",
    "SERVER_REGION": "",
    "REGISTRY_URL": "",
    "PUBLIC_ADDRESS": "",
}
REQUIRED_KEYS = ("PROJECT_ID",)

# Machine shapes this tool is willing to stand a LIVE server on, with rough
# us-central1 on-demand list prices (USD/hour) for the runbook's cost note.
# Not a billing guarantee. The refusal below is the point of the table.
LIVE_MACHINE_COSTS: dict[str, float] = {
    "e2-micro": 0.0084,
    "e2-small": 0.0168,
    "e2-medium": 0.0335,
    "e2-standard-2": 0.0670,
    "e2-standard-4": 0.1341,
    "e2-standard-8": 0.2682,
    "n2-standard-2": 0.0971,
    "n2-standard-4": 0.1942,
}
# 8 vCPU is already generous for 16v16. Anything past this is the load-test box
# wearing the live box's name, and the bill is monthly rather than same-day.
LIVE_MAX_VCPU = 8


def monthly_estimate(machine_type: str) -> dict[str, Any]:
    """Compute-only, 730 hours, list price. Not a bill; a magnitude.

    Disk and egress are on top, and the single biggest lever is not in this
    number at all: stopping the VM between sessions cuts compute to zero and
    leaves only the disk.
    """
    rate = LIVE_MACHINE_COSTS.get(machine_type)
    if rate is None:
        return {"machine_type": machine_type,
                "note": "no built-in price for this shape; check "
                        "cloud.google.com/compute/vm-instance-pricing"}
    return {
        "machine_type": machine_type,
        "hourly_usd": round(rate, 4),
        "monthly_usd_if_left_on": round(rate * 730, 2),
        "note": "compute only, us-central1 list price, 730 h. Disk and egress on top. "
                "Stopping the VM between sessions cuts this to the disk alone and is "
                "the single biggest lever there is.",
    }


class ConfigError(RuntimeError):
    """live.env is missing, unreadable, missing a required key, or poisoned."""


class UsageError(RuntimeError):
    """Bad CLI arguments for the requested subcommand."""


class TemplateError(RuntimeError):
    """A template placeholder had nothing to fill it, or the result is unsafe."""


# --------------------------------------------------------------------------
# config
# --------------------------------------------------------------------------

def load_env_file(path: Path) -> dict[str, str]:
    if not path.is_file():
        raise ConfigError(
            f"config file not found: {path} "
            f"(copy {HERE / 'live.env.example'} to {path} and fill in PROJECT_ID)")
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


def find_forbidden(text: str) -> list[str]:
    """Names any FORBIDDEN IN PRODUCTION flag appearing in `text`.

    Matches `-flag`, `--flag` and `flag=` case-insensitively, because the point
    is to catch a value pasted out of a soak invocation, not to parse a shell.
    """
    lowered = text.lower()
    hits = []
    for flag in FORBIDDEN_FLAGS:
        needle = flag.lower()
        idx = lowered.find(needle)
        while idx != -1:
            before = lowered[idx - 1] if idx > 0 else ""
            after_idx = idx + len(needle)
            after = lowered[after_idx] if after_idx < len(lowered) else ""
            if before in ("-", "", " ", "\t", '"', "'", "=") and after in ("=", " ", "", "\t", '"', "'", "\n"):
                hits.append(flag)
                break
            idx = lowered.find(needle, idx + 1)
    return hits


def assert_no_forbidden(values: dict[str, str], where: str) -> None:
    poisoned: list[str] = []
    for key, value in sorted(values.items()):
        for flag in find_forbidden(value):
            poisoned.append(f"{key} carries -{flag}")
    if poisoned:
        raise ConfigError(
            f"{where}: REFUSED. " + "; ".join(poisoned) +
            ". These are the FORBIDDEN IN PRODUCTION flags in "
            "docs/SERVER_OPS_RUNBOOK.md -- -autoQuitSeconds ends your community's "
            "evening at 3am, -tracePath fills the disk, -sim* makes your players "
            "blame their ISP. None of them belongs in a live unit file.")


def vcpu_of(machine_type: str) -> int | None:
    """vCPU count from a GCE shape name, or None if the name is not that shaped."""
    match = re.search(r"-(\d+)$", machine_type)
    if match:
        return int(match.group(1))
    if machine_type in ("e2-micro", "e2-small", "e2-medium", "f1-micro", "g1-small"):
        return 2
    return None


def validate_config(cfg: dict[str, str]) -> None:
    assert_no_forbidden(cfg, "live.env")

    cpus = vcpu_of(cfg["MACHINE_TYPE"])
    if cpus is not None and cpus > LIVE_MAX_VCPU:
        raise ConfigError(
            f"MACHINE_TYPE={cfg['MACHINE_TYPE']} is a {cpus}-vCPU shape. This tool "
            f"stands up a LIVE server that runs for months; the runbook sizes that at "
            f"2-4 vCPU and about $15-25/month. A {cpus}-vCPU box is the load-test "
            f"shape (Tools/infra/gcp-vm.sh, deleted the same day) and would bill "
            f"monthly. Set a shape of {LIVE_MAX_VCPU} vCPU or fewer.")

    for key in ("GAME_PORT", "REGISTRY_PUBLIC_PORT", "REGISTRY_LOOPBACK_PORT"):
        try:
            port = int(cfg[key])
        except ValueError:
            raise ConfigError(f"{key}={cfg[key]!r} is not a number") from None
        if not 1 <= port <= 65535:
            raise ConfigError(f"{key}={port} is outside 1-65535")

    for key in ("INSTALL_DIR", "SERVICES_DIR", "LOG_DIR", "DOWNLOADS_DIR",
                "HEALTH_DIR", "WATCHDOG_BIN"):
        if not cfg[key].startswith("/"):
            raise ConfigError(
                f"{key}={cfg[key]!r} must be an absolute path -- systemd's "
                f"WorkingDirectory and ReadWritePaths take nothing else")

    try:
        interval = int(cfg["WATCHDOG_INTERVAL_SEC"])
    except ValueError:
        raise ConfigError(
            f"WATCHDOG_INTERVAL_SEC={cfg['WATCHDOG_INTERVAL_SEC']!r} is not a number"
        ) from None
    if not 30 <= interval <= 3600:
        raise ConfigError(
            f"WATCHDOG_INTERVAL_SEC={interval} is outside 30-3600. Under 30s the check "
            f"costs more than it tells you; over an hour a dead server is a dead evening "
            f"before anybody notices.")

    if cfg["STAGE_DIR"].startswith("/") or cfg["STAGE_DIR"].startswith("~"):
        raise ConfigError(
            "STAGE_DIR is a name under the SSH user's home, not a path: "
            f"got {cfg['STAGE_DIR']!r}")

    if discovery_enabled(cfg):
        validate_discovery(cfg)


def discovery_enabled(cfg: dict[str, str]) -> bool:
    """True when the operator asked to be listed at all.

    REGISTRY_URL is the switch, because it is the switch in the game: no
    -registryUrl means the server never speaks to a registry, so nothing can
    list it. That is the entire private-server mechanism and there is no
    second checkbox for it.
    """
    return bool(cfg.get("REGISTRY_URL", "").strip())


def validate_discovery(cfg: dict[str, str]) -> None:
    missing = [key for key in ("SERVER_ID", "SERVER_NAME", "PUBLIC_ADDRESS", "SERVER_REGION")
               if not cfg.get(key, "").strip()]
    if missing:
        raise ConfigError(
            "REGISTRY_URL is set, so this server will advertise itself, but "
            + ", ".join(missing) + " " + ("is" if len(missing) == 1 else "are") +
            " empty. Set all five discovery values or clear REGISTRY_URL to run "
            "unlisted.")

    server_id = cfg["SERVER_ID"]
    if not SERVER_ID_MIN <= len(server_id) <= SERVER_ID_MAX:
        raise ConfigError(
            f"SERVER_ID must be {SERVER_ID_MIN}-{SERVER_ID_MAX} characters "
            f"(got {len(server_id)}); the registry rejects anything else")
    if not SERVER_ID_RE.match(server_id):
        raise ConfigError(
            "SERVER_ID accepts letters, digits, dot, underscore and hyphen only")

    name = cfg["SERVER_NAME"]
    if len(name) > SERVER_NAME_MAX:
        raise ConfigError(f"SERVER_NAME must be at most {SERVER_NAME_MAX} characters")
    for ch in SERVER_NAME_BANNED:
        if ch in name:
            raise ConfigError(
                f"SERVER_NAME contains {ch!r}, which systemd would eat or reinterpret "
                f"inside ExecStart (%% is a specifier, quotes and backslashes are "
                f"unquoting rules). Letters, digits, spaces and punctuation other than "
                f"{' '.join(repr(c) for c in SERVER_NAME_BANNED)} are fine.")

    address = cfg["PUBLIC_ADDRESS"]
    if len(address) > PUBLIC_ADDRESS_MAX:
        raise ConfigError(f"PUBLIC_ADDRESS must be at most {PUBLIC_ADDRESS_MAX} characters")
    if address in BIND_ADDRESSES:
        raise ConfigError(
            f"PUBLIC_ADDRESS={address} is a BIND address. The registry needs the "
            f"address other machines dial; the server binds 0.0.0.0 and cannot "
            f"discover what NAT put in front of it, which is why it asks you.")

    if len(cfg["SERVER_REGION"]) > SERVER_REGION_MAX:
        raise ConfigError(f"SERVER_REGION must be at most {SERVER_REGION_MAX} characters")

    url = cfg["REGISTRY_URL"]
    if not (url.startswith("http://") or url.startswith("https://")):
        raise ConfigError(
            f"REGISTRY_URL={url!r} must start with http:// or https:// -- it is the "
            f"string players paste into the Registry box")


def load_config(env_path: Path) -> dict[str, str]:
    provided = load_env_file(env_path)
    merged = dict(DEFAULTS)
    merged.update({key: value for key, value in provided.items() if value != ""})
    missing = [key for key in REQUIRED_KEYS if not merged.get(key)]
    if missing:
        raise ConfigError(f"{env_path} is missing required value(s): {', '.join(missing)}")
    validate_config(merged)
    return merged


# --------------------------------------------------------------------------
# templates
# --------------------------------------------------------------------------

PLACEHOLDER_RE = re.compile(r"\$\{([A-Za-z_][A-Za-z0-9_]*)\}")

TEMPLATES = {
    "server-unit": "tarsiege-server.service",
    "registry-unit": "tarsiege-registry.service",
    "nginx": "nginx-registry.conf",
    "logrotate": "logrotate-tarsiege.conf",
    "watchdog-script": "tarsiege-watchdog.sh",
    "watchdog-unit": "tarsiege-watchdog.service",
    "watchdog-timer": "tarsiege-watchdog.timer",
}


def systemd_arg(text: str) -> str:
    """One ExecStart argument, quoted only when systemd would otherwise split it.

    systemd's own unquoting handles `"a b"`, so a server name with a space is
    representable -- but only if the WHOLE argument is inside the quotes.
    """
    if any(ch.isspace() for ch in text):
        return '"' + text + '"'
    return text


def discovery_flags(cfg: dict[str, str]) -> str:
    """The five discovery flags, with a leading space, or "" when unlisted."""
    if not discovery_enabled(cfg):
        return ""
    parts = [
        systemd_arg(f"-registryUrl={cfg['REGISTRY_URL']}"),
        systemd_arg(f"-serverId={cfg['SERVER_ID']}"),
        systemd_arg(f"-serverName={cfg['SERVER_NAME']}"),
        systemd_arg(f"-publicAddress={cfg['PUBLIC_ADDRESS']}"),
        systemd_arg(f"-region={cfg['SERVER_REGION']}"),
    ]
    return " " + " ".join(parts)


def template_values(cfg: dict[str, str]) -> dict[str, str]:
    values = dict(cfg)
    values["DISCOVERY_FLAGS"] = discovery_flags(cfg)
    return values


RENDER_HEADER = (
    "# GENERATED by Tools/infra/deploy-live.sh from Tools/infra/templates/{name}\n"
    "# Edit the template and re-run `deploy-live.sh install`. Hand-edits here are\n"
    "# destroyed by the next install, silently, and nothing will tell you.\n")


def render_template(key: str, cfg: dict[str, str], *, header: bool = True) -> str:
    if key not in TEMPLATES:
        raise UsageError(f"unknown template {key!r}; known: {', '.join(sorted(TEMPLATES))}")
    path = TEMPLATE_DIR / TEMPLATES[key]
    if not path.is_file():
        raise TemplateError(f"template not found: {path}")
    body = path.read_text(encoding="utf-8")
    values = template_values(cfg)

    missing: list[str] = []

    def substitute(match: re.Match[str]) -> str:
        name = match.group(1)
        if name not in values:
            missing.append(name)
            return match.group(0)
        return values[name]

    rendered = PLACEHOLDER_RE.sub(substitute, body)
    if missing:
        raise TemplateError(
            f"{path.name}: no value for placeholder(s) "
            + ", ".join(f"${{{name}}}" for name in sorted(set(missing)))
            + f" -- add {'them' if len(set(missing)) > 1 else 'it'} to live.env "
              f"(or to DEFAULTS in deploy_live.py if it is not an operator choice)")

    # Belt and braces: a forbidden flag could reach the output through a value
    # that passed the live.env scan under a different spelling.
    hits = find_forbidden(rendered)
    if hits:
        raise TemplateError(
            f"{path.name}: REFUSED to write a file containing "
            + ", ".join(f"-{flag}" for flag in sorted(set(hits)))
            + " (FORBIDDEN IN PRODUCTION, docs/SERVER_OPS_RUNBOOK.md)")

    if header:
        note = RENDER_HEADER.format(name=TEMPLATES[key])
        if rendered.startswith("#!"):
            # A shebang has to stay on line 1 or the kernel does not see it, and the
            # file becomes "cannot execute binary file" at 2 a.m.
            shebang, _, rest = rendered.partition("\n")
            rendered = shebang + "\n" + note + rest
        else:
            rendered = note + rendered
    return rendered


def render_all(cfg: dict[str, str]) -> dict[str, str]:
    wanted = ["server-unit", "logrotate",
              "watchdog-script", "watchdog-unit", "watchdog-timer"]
    if cfg.get("ENABLE_REGISTRY", "1") == "1":
        wanted += ["registry-unit", "nginx"]
    return {key: render_template(key, cfg) for key in wanted}


def exec_start_of(unit_text: str) -> str:
    for line in unit_text.splitlines():
        if line.startswith("ExecStart="):
            return line
    return ""


def section_of_key(unit_text: str, key: str) -> str:
    """Which [Section] a directive ended up in, ignoring comments.

    A plain substring search cannot answer this: the units carry comments that
    NAME the wrong section as part of explaining why it is wrong.
    """
    section = ""
    for raw in unit_text.splitlines():
        line = raw.strip()
        if not line or line.startswith("#") or line.startswith(";"):
            continue
        if line.startswith("[") and line.endswith("]"):
            section = line[1:-1]
            continue
        if line.split("=", 1)[0].strip() == key:
            return section
    return ""


# --------------------------------------------------------------------------
# unit-file structural lint
#
# `systemd-analyze verify` does not exist on a Mac, and shipping a unit that
# systemd silently half-understands is exactly the failure mode the runbook
# warns about. So: a structural check that catches the things that actually go
# wrong in a hand-written unit.
# --------------------------------------------------------------------------

UNIT_REQUIRED = {
    "server-unit": {"Unit": ("Description",),
                    "Service": ("ExecStart", "Restart", "User", "WorkingDirectory"),
                    "Install": ("WantedBy",)},
    "registry-unit": {"Unit": ("Description",),
                      "Service": ("ExecStart", "Restart", "User", "WorkingDirectory"),
                      "Install": ("WantedBy",)},
    # A oneshot has no Restart= and no WorkingDirectory, and must not grow one: a
    # restarting health check is a health check that hides the thing it checks.
    "watchdog-unit": {"Unit": ("Description",),
                      "Service": ("Type", "ExecStart", "ReadWritePaths"),
                      "Install": ("WantedBy",)},
    "watchdog-timer": {"Unit": ("Description",),
                       "Timer": ("OnUnitActiveSec", "Unit"),
                       "Install": ("WantedBy",)},
}
UNIT_SECTION_ORDER = ("Unit", "Service", "Install")
# systemd.unit(5) documents these in [Unit]. In [Service] they are, at best, a
# deprecated compatibility spelling; at worst systemd logs "Unknown key name"
# and your crash loop is invisible for exactly as long as you trust the file.
UNIT_ONLY_KEYS = ("StartLimitBurst", "StartLimitIntervalSec", "StartLimitInterval",
                  "StartLimitAction")
VALID_RESTART = ("no", "on-success", "on-failure", "on-abnormal", "on-watchdog",
                 "on-abort", "always")


def lint_unit(text: str, *, name: str = "unit", required: dict[str, tuple[str, ...]] | None = None) -> list[str]:
    """Structural problems with a systemd unit. Empty list means it looks sane."""
    problems: list[str] = []
    section = ""
    seen_sections: list[str] = []
    seen_keys: dict[str, set[str]] = {}

    for number, raw in enumerate(text.splitlines(), 1):
        line = raw.strip()
        if not line or line.startswith("#") or line.startswith(";"):
            continue
        if line.startswith("[") and line.endswith("]"):
            section = line[1:-1]
            if section in seen_sections:
                problems.append(f"{name}:{number}: [{section}] appears twice")
            seen_sections.append(section)
            seen_keys.setdefault(section, set())
            continue
        if not section:
            problems.append(f"{name}:{number}: {line!r} is outside any [Section]")
            continue
        if "=" not in line:
            problems.append(f"{name}:{number}: {line!r} is not Key=Value")
            continue
        key, _, value = line.partition("=")
        key = key.strip()
        if key in seen_keys[section] and key not in ("ExecStartPre", "ExecStartPost",
                                                     "Environment", "ReadWritePaths"):
            problems.append(f"{name}:{number}: {key} set twice in [{section}]")
        seen_keys[section].add(key)

        if key in UNIT_ONLY_KEYS and section != "Unit":
            problems.append(
                f"{name}:{number}: {key} is a [Unit] directive; in [{section}] systemd "
                f"may ignore it and the rate limit you think you asked for does not exist")
        if key == "Restart" and value.strip() not in VALID_RESTART:
            problems.append(f"{name}:{number}: Restart={value.strip()!r} is not a systemd value")
        if key == "ExecStart":
            command = value.strip().lstrip("-@+!")
            if not command.startswith("/"):
                problems.append(
                    f"{name}:{number}: ExecStart must be an absolute path, got {command.split(' ')[0]!r}")
            for flag in find_forbidden(value):
                problems.append(
                    f"{name}:{number}: ExecStart carries -{flag}, FORBIDDEN IN PRODUCTION")
        if key in ("WorkingDirectory", "ReadWritePaths"):
            for token in value.split():
                if not token.lstrip("-").startswith("/"):
                    problems.append(f"{name}:{number}: {key} entry {token!r} is not absolute")

    ordered = [s for s in seen_sections if s in UNIT_SECTION_ORDER]
    if ordered != sorted(ordered, key=UNIT_SECTION_ORDER.index):
        problems.append(f"{name}: sections out of order: {' '.join(seen_sections)}")

    for section, keys in (required or {}).items():
        if section not in seen_sections:
            problems.append(f"{name}: missing [{section}] section")
            continue
        for key in keys:
            if key not in seen_keys[section]:
                problems.append(f"{name}: [{section}] is missing {key}=")

    return problems


def lint_nginx(text: str, *, name: str = "nginx") -> list[str]:
    """Bracket balance and the two things that matter in this particular conf."""
    problems: list[str] = []
    depth = 0
    for number, raw in enumerate(text.splitlines(), 1):
        line = raw.split("#", 1)[0]
        depth += line.count("{") - line.count("}")
        if depth < 0:
            problems.append(f"{name}:{number}: unbalanced '}}'")
            return problems
    if depth != 0:
        problems.append(f"{name}: {depth} unclosed '{{'")
    if "proxy_pass http://127.0.0.1:" not in text:
        problems.append(
            f"{name}: proxy_pass must target 127.0.0.1 -- the registry daemon has no "
            f"authentication and no TLS, and nginx is the only thing that should face "
            f"the internet")
    for number, raw in enumerate(text.splitlines(), 1):
        stripped = raw.strip()
        if stripped.startswith("listen ") and not stripped.endswith(";"):
            problems.append(f"{name}:{number}: listen directive is missing its ';'")
    if "location = /health" not in text:
        problems.append(
            f"{name}: no `location = /health` block. Without it a dead server is silent "
            f"and the only way to find out is a player saying nothing happens (F7)")
    if "=503" not in text:
        problems.append(
            f"{name}: /health has no `error_page 404 =503` rewrite, so a DOWN server "
            f"would answer 200 and every checker would call it fine")
    return problems


def lint_script(text: str, *, name: str = "script") -> list[str]:
    """The watchdog script. Two rules, both about not making things worse."""
    problems: list[str] = []
    lines = text.splitlines()
    if not lines or not lines[0].startswith("#!"):
        problems.append(
            f"{name}: no shebang on line 1 -- systemd execs this directly and would get "
            f"'Exec format error'")
    # F7's whole argument: tarsiege.service latches into `failed` after 5 crashes in
    # 300s ON PURPOSE. A watchdog that restarts it converts a loud, diagnosable
    # failure into a silent permanent flap.
    for number, raw in enumerate(lines, 1):
        line = raw.split("#", 1)[0]
        if "systemctl restart" in line or "systemctl start" in line:
            problems.append(
                f"{name}:{number}: the watchdog must not restart the server. The "
                f"StartLimitBurst latch in tarsiege.service is a deliberate decision "
                f"(F7); erasing it hides the crash instead of reporting it")
    return problems


# --------------------------------------------------------------------------
# step plumbing
# --------------------------------------------------------------------------

@dataclass(frozen=True)
class Step:
    description: str
    argv: list[str]
    allow_failure: bool = False
    notes: list[str] = field(default_factory=list)


def render_step(step: Step) -> dict[str, Any]:
    payload: dict[str, Any] = {"description": step.description, "argv": step.argv,
                               "shell": shlex.join(step.argv)}
    if step.allow_failure:
        payload["allow_failure"] = True
    if step.notes:
        payload["notes"] = step.notes
    return payload


def execute_steps(steps: list[Step], *, dry_run: bool,
                  extra: dict[str, Any] | None = None) -> tuple[dict[str, Any], int]:
    if dry_run:
        payload: dict[str, Any] = {"verdict": "dry-run",
                                   "steps": [render_step(step) for step in steps]}
        payload.update(extra or {})
        return payload, 0
    results = []
    overall_ok = True
    for step in steps:
        completed = subprocess.run(step.argv, cwd=str(REPO_ROOT), check=False)
        ok = completed.returncode == 0
        results.append({"description": step.description, "argv": step.argv,
                        "exit_code": completed.returncode,
                        "allow_failure": step.allow_failure})
        if not ok:
            overall_ok = False
            if not step.allow_failure:
                break
    payload = {"verdict": "pass" if overall_ok else "fail", "steps": results}
    payload.update(extra or {})
    return payload, (0 if overall_ok else 1)


# --------------------------------------------------------------------------
# remote path helpers
# --------------------------------------------------------------------------

def remote_home(cfg: dict[str, str], *parts: str) -> str:
    """A remote path under the SSH user's home, expanded by the REMOTE shell.

    Never `shlex.quote('~/x')`. Quoting a tilde stops the remote shell expanding
    it, so the command quietly creates a directory literally named `~` in the
    login directory and everything afterwards "works" against the wrong path.
    `"$HOME"` inside double quotes expands remotely and survives spaces, which a
    bare $HOME does not.
    """
    tail = "/".join(parts)
    return f'"$HOME"/{tail}' if tail else '"$HOME"'


def scp_remote(cfg: dict[str, str], path: str) -> str:
    """A scp destination. Modern scp runs in SFTP mode: the remote spec is NOT
    handed to a shell, so `"$HOME"` does not expand — the 2026-08-17 deploy
    created a literal `"$HOME"` directory and errored. SFTP resolves RELATIVE
    paths against the login home, so the fix is to strip the `"$HOME"/` prefix
    here rather than carry it. ssh commands (which do get a remote shell) keep
    using remote_home() unchanged."""
    if path == '"$HOME"':
        path = "."
    elif path.startswith('"$HOME"/'):
        path = path[len('"$HOME"/'):]
    return f"{cfg['VM_NAME']}:{path}"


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


# --------------------------------------------------------------------------
# create
# --------------------------------------------------------------------------

def firewall_rule_names(cfg: dict[str, str]) -> dict[str, str]:
    tag = cfg["NETWORK_TAG"]
    return {"game": f"{tag}-game-udp", "registry": f"{tag}-registry-tcp",
            "ssh": f"{tag}-ssh-tcp"}


def build_address_steps(cfg: dict[str, str]) -> list[Step]:
    return [Step(
        "reserve a STATIC external IP -- an ephemeral address changes every time the "
        "VM is stopped, and stopping the VM overnight is the biggest cost lever there "
        "is, so the two have to stop fighting each other",
        ["gcloud", "compute", "addresses", "create", cfg["STATIC_IP_NAME"],
         f"--project={cfg['PROJECT_ID']}", f"--region={cfg['REGION']}"],
    )]


def build_firewall_steps(cfg: dict[str, str]) -> list[Step]:
    names = firewall_rule_names(cfg)
    tag = cfg["NETWORK_TAG"]
    common = [f"--project={cfg['PROJECT_ID']}", f"--network={cfg['NETWORK']}",
              "--direction=INGRESS", f"--target-tags={tag}"]
    steps = [Step(
        f"open UDP {cfg['GAME_PORT']} to the world, scoped to tag {tag} "
        "(UDP, not TCP -- a rule that opens 7979/tcp opens nothing useful, and cloud "
        "consoles default to TCP)",
        ["gcloud", "compute", "firewall-rules", "create", names["game"]] + common
        + [f"--allow=udp:{cfg['GAME_PORT']}", "--source-ranges=0.0.0.0/0",
           "--description=Let Gravity Wait game traffic"],
    ), Step(
        f"open TCP 22 from {cfg['SSH_SOURCE_RANGES']}, scoped to tag {tag}",
        ["gcloud", "compute", "firewall-rules", "create", names["ssh"]] + common
        + ["--allow=tcp:22", f"--source-ranges={cfg['SSH_SOURCE_RANGES']}",
           "--description=Let Gravity Wait admin SSH"],
    )]
    if cfg["ENABLE_REGISTRY"] == "1":
        steps.append(Step(
            f"open TCP {cfg['REGISTRY_PUBLIC_PORT']} for nginx, scoped to tag {tag}. "
            f"Note what is NOT here: {cfg['REGISTRY_LOOPBACK_PORT']}, the registry "
            f"daemon itself, which has no authentication and no TLS and must never "
            f"face the internet",
            ["gcloud", "compute", "firewall-rules", "create", names["registry"]] + common
            + [f"--allow=tcp:{cfg['REGISTRY_PUBLIC_PORT']}", "--source-ranges=0.0.0.0/0",
               "--description=Let Gravity Wait server list (nginx)"],
        ))
    return steps


def build_instance_steps(cfg: dict[str, str]) -> list[Step]:
    return [Step(
        f"create the live VM ({cfg['MACHINE_TYPE']}, {cfg['ZONE']}) on the reserved address",
        ["gcloud", "compute", "instances", "create", cfg["VM_NAME"],
         f"--project={cfg['PROJECT_ID']}", f"--zone={cfg['ZONE']}",
         f"--machine-type={cfg['MACHINE_TYPE']}",
         f"--image-family={cfg['IMAGE_FAMILY']}",
         f"--image-project={cfg['IMAGE_PROJECT']}",
         f"--boot-disk-size={cfg['BOOT_DISK_SIZE_GB']}GB",
         f"--boot-disk-type={cfg['BOOT_DISK_TYPE']}",
         f"--tags={cfg['NETWORK_TAG']}",
         f"--address={cfg['STATIC_IP_NAME']}"],
    ), Step(
        "print the address you now have to paste into live.env's PUBLIC_ADDRESS and "
        "REGISTRY_URL (and hand to your players)",
        ["gcloud", "compute", "instances", "describe", cfg["VM_NAME"],
         f"--project={cfg['PROJECT_ID']}", f"--zone={cfg['ZONE']}",
         "--format=value(networkInterfaces[0].accessConfigs[0].natIP)"],
    )]


def build_create_steps(cfg: dict[str, str], *, skip_address: bool = False,
                       skip_firewall: bool = False, skip_instance: bool = False) -> list[Step]:
    steps: list[Step] = []
    if not skip_address:
        steps += build_address_steps(cfg)
    if not skip_firewall:
        steps += build_firewall_steps(cfg)
    if not skip_instance:
        steps += build_instance_steps(cfg)
    if not steps:
        raise UsageError("create: everything was skipped, nothing to do")
    return steps


# --------------------------------------------------------------------------
# provision
# --------------------------------------------------------------------------

def provision_script(cfg: dict[str, str]) -> str:
    user = cfg["SERVICE_USER"]
    install = cfg["INSTALL_DIR"]
    services = cfg["SERVICES_DIR"]
    logs = cfg["LOG_DIR"]
    downloads = cfg["DOWNLOADS_DIR"]
    health = cfg["HEALTH_DIR"]
    packages = "python3" if cfg["ENABLE_REGISTRY"] != "1" else "python3 nginx"
    return (
        "set -eu; "
        # THE SOAK-KILLER, TURNED OFF FIRST. Stock Ubuntu images ship
        # unattended-upgrades enabled: a timer that wakes in the small hours, takes
        # the CPU for an apt run, and is entitled to restart services and the network
        # stack under whatever is running. On a 2-vCPU box hosting a live match that
        # is a tick-budget event and an unexplained mid-session disconnect, and in a
        # long unattended soak it is a result nobody can interpret afterwards -- the
        # run has a hole in it and the log says nothing about why.
        #
        # A game server is not a machine that should silently change underneath
        # itself. Patch it deliberately, between sessions, with `apt-get upgrade` and
        # a restart you chose. Security updates still matter; SURPRISE security
        # updates during a 64-player evening matter more.
        "sudo mkdir -p /etc/apt/apt.conf.d; "
        "printf '%s\\n' "
        "'// Written by Tools/infra/deploy_live.py -- a live game server does not"
        " patch itself mid-match.' "
        "'APT::Periodic::Update-Package-Lists \"0\";' "
        "'APT::Periodic::Unattended-Upgrade \"0\";' "
        "'Unattended-Upgrade::Enabled \"false\";' "
        "| sudo tee /etc/apt/apt.conf.d/99tarsiege-no-unattended-upgrades >/dev/null; "
        "sudo systemctl disable --now unattended-upgrades.service "
        "apt-daily.timer apt-daily-upgrade.timer 2>/dev/null || true; "
        "sudo apt-get update -y; "
        f"sudo DEBIAN_FRONTEND=noninteractive apt-get install -y {packages}; "
        # --system, no shell, home inside the install dir: this account exists to
        # own a process, not to be logged into.
        f"id -u {user} >/dev/null 2>&1 || "
        f"sudo useradd --system --home {install} --shell /usr/sbin/nologin {user}; "
        f"sudo mkdir -p {install} {services} {logs} {downloads} {health}; "
        f"sudo chown {user} {logs}; "
        # The runbook chowns the install dir to the service user, which then makes
        # the update rsync fail as the SSH user. Owner = you (so push works),
        # group = the service user (so Unity's persistentDataPath under $HOME works).
        f'sudo chown -R "$USER":{user} {install}; '
        f"sudo chmod -R u+rwX,g+rwX,o+rX {install}; "
        f'sudo chown "$USER" {downloads}; '
        # ufw is not enabled on stock GCE Ubuntu images, but if somebody turned it
        # on, the cloud firewall alone is not enough -- most providers have two.
        "if command -v ufw >/dev/null 2>&1 && sudo ufw status 2>/dev/null | "
        "grep -q 'Status: active'; then "
        f"sudo ufw allow {cfg['GAME_PORT']}/udp; "
        + (f"sudo ufw allow {cfg['REGISTRY_PUBLIC_PORT']}/tcp; "
           if cfg["ENABLE_REGISTRY"] == "1" else "")
        + "fi"
    )


def build_provision_steps(cfg: dict[str, str]) -> list[Step]:
    return [Step(
        "turn OFF unattended-upgrades (a live server must not patch and restart "
        "itself mid-match), install python3"
        + (" and nginx" if cfg["ENABLE_REGISTRY"] == "1" else "")
        + f", create the {cfg['SERVICE_USER']} service account and the directories, "
        "open the machine-level firewall if one is running",
        gcloud_ssh_argv(cfg, provision_script(cfg)),
        notes=["Security updates are still your job -- do them between sessions, with "
               "`sudo apt-get update && sudo apt-get upgrade` and a restart you chose."],
    )]


# --------------------------------------------------------------------------
# push
# --------------------------------------------------------------------------

TARBALL_EXCLUDES = ("*_BurstDebugInformation_DoNotShip",
                    "*_BackUpThisFolder_ButDontShipItWithYourGame")


def build_tarball_step(source_dir: Path, tarball: Path) -> Step:
    argv = ["tar", "-czf", str(tarball)]
    for pattern in TARBALL_EXCLUDES:
        argv += ["--exclude", pattern]
    argv += ["-C", str(source_dir), "."]
    return Step(
        f"pack {source_dir} into {tarball} (minus the DoNotShip debug folders)", argv)


def build_push_steps(cfg: dict[str, str], *, tarball: Path,
                     pack_from: Path | None) -> list[Step]:
    stage = remote_home(cfg, cfg["STAGE_DIR"])
    remote_tarball = remote_home(cfg, cfg["STAGE_DIR"], "server.tar.gz")
    install = cfg["INSTALL_DIR"]
    user = cfg["SERVICE_USER"]

    steps: list[Step] = []
    if pack_from is not None:
        steps.append(build_tarball_step(pack_from, tarball))

    steps.append(Step(
        "create the remote staging directory BEFORE the copy -- scp to a path whose "
        "parent does not exist fails with a message about the file, not the directory",
        gcloud_ssh_argv(cfg, f"mkdir -p {stage}"),
    ))
    steps.append(Step(
        "copy the server tarball up",
        gcloud_scp_argv(cfg, str(tarball), scp_remote(cfg, remote_tarball)),
    ))
    steps.append(Step(
        f"extract into {install} and set the execute bit (a missing execute bit is the "
        "single most common reason a first run exits instantly)",
        gcloud_ssh_argv(cfg, (
            "set -eu; "
            f"sudo mkdir -p {install}; "
            f'sudo chown -R "$USER":{user} {install} 2>/dev/null || sudo chown -R "$USER" {install}; '
            f"tar -xzf {remote_tarball} -C {install}; "
            f"chmod +x {install}/LetGravityWaitServer; "
            f"sudo chmod -R g+rwX {install} || true; "
            f"ls -l {install}/LetGravityWaitServer"
        )),
    ))
    return steps


# --------------------------------------------------------------------------
# install
# --------------------------------------------------------------------------

def build_install_steps(cfg: dict[str, str], *, rendered_dir: Path,
                        rendered: dict[str, str]) -> list[Step]:
    stage = remote_home(cfg, cfg["STAGE_DIR"])
    registry_on = cfg["ENABLE_REGISTRY"] == "1"
    steps: list[Step] = [Step(
        "clear and recreate the remote staging directory. The clear is not tidiness: "
        "`scp -r src dst` puts the files IN dst the first time and creates dst/src the "
        "second, so a second install against a surviving directory would quietly "
        "install last week's units",
        gcloud_ssh_argv(cfg, f"rm -rf {stage}/etc {stage}/services; mkdir -p {stage}"),
    ), Step(
        "copy the rendered units and configs up",
        gcloud_scp_argv(cfg, str(rendered_dir), scp_remote(cfg, stage + "/etc"),
                        recurse=True),
    )]

    if registry_on:
        steps.append(Step(
            "copy Tools/services up -- `python3 -m registry` needs the package's parent "
            "on sys.path, which is what WorkingDirectory gives it",
            gcloud_scp_argv(cfg, str(REPO_ROOT / "Tools" / "services"),
                            scp_remote(cfg, stage + "/services"), recurse=True),
        ))

    remote_etc = f"{stage}/etc"
    script = ["set -eu"]
    script.append(f"sudo install -m 0644 {remote_etc}/tarsiege.service "
                  "/etc/systemd/system/tarsiege.service")
    script.append(f"sudo install -m 0644 {remote_etc}/logrotate-tarsiege "
                  "/etc/logrotate.d/tarsiege")

    # The watchdog: an executable script, a oneshot unit, and the timer that fires
    # it. Installed on every deploy, registry or not -- the journal half works
    # without nginx; only the /health page needs it.
    script.append(f"sudo install -m 0755 {remote_etc}/tarsiege-watchdog "
                  f"{cfg['WATCHDOG_BIN']}")
    script.append(f"sudo install -m 0644 {remote_etc}/tarsiege-watchdog.service "
                  "/etc/systemd/system/tarsiege-watchdog.service")
    script.append(f"sudo install -m 0644 {remote_etc}/tarsiege-watchdog.timer "
                  "/etc/systemd/system/tarsiege-watchdog.timer")
    script.append(f"sudo mkdir -p {cfg['HEALTH_DIR']}")

    if registry_on:
        script.append(f"sudo mkdir -p {cfg['SERVICES_DIR']}")
        script.append(f"sudo cp -a {stage}/services/. {cfg['SERVICES_DIR']}/")
        script.append(f"sudo chmod -R a+rX {cfg['SERVICES_DIR']}")
        script.append(f"test -f {cfg['SERVICES_DIR']}/registry/__main__.py")
        script.append(f"sudo install -m 0644 {remote_etc}/tarsiege-registry.service "
                      "/etc/systemd/system/tarsiege-registry.service")
        script.append(f"sudo install -m 0644 {remote_etc}/nginx-tarsiege.conf "
                      "/etc/nginx/sites-available/tarsiege")
        script.append("sudo ln -sf /etc/nginx/sites-available/tarsiege "
                      "/etc/nginx/sites-enabled/tarsiege")
        script.append(f"sudo mkdir -p {cfg['DOWNLOADS_DIR']}")
        script.append("sudo nginx -t")
        script.append("sudo systemctl reload nginx || sudo systemctl restart nginx")
    script.append("sudo systemctl daemon-reload")
    if registry_on:
        script.append("sudo systemctl enable --now tarsiege-registry")
    script.append("sudo systemctl enable --now tarsiege")
    script.append("sudo systemctl enable --now tarsiege-watchdog.timer")
    # Fire the check once, now: it proves the script actually executes on this box
    # and it seeds ${HEALTH_DIR}, so /health answers something true immediately
    # instead of 404-ing until the timer's first tick.
    script.append("sudo systemctl start tarsiege-watchdog.service || true")
    script.append(f"sudo chmod -R a+rX {cfg['HEALTH_DIR']}")
    script.append("sudo systemctl --no-pager --lines=0 status tarsiege")

    steps.append(Step(
        "install the units and configs, reload systemd, enable and start"
        + (" both services" if registry_on else " the server")
        + ", then run the watchdog once so /health has an answer",
        gcloud_ssh_argv(cfg, "; ".join(script)),
    ))
    return steps


RENDER_FILENAMES = {
    "server-unit": "tarsiege.service",
    "registry-unit": "tarsiege-registry.service",
    "nginx": "nginx-tarsiege.conf",
    "logrotate": "logrotate-tarsiege",
    "watchdog-script": "tarsiege-watchdog",
    "watchdog-unit": "tarsiege-watchdog.service",
    "watchdog-timer": "tarsiege-watchdog.timer",
}


def write_rendered(rendered: dict[str, str], out_dir: Path) -> list[Path]:
    out_dir.mkdir(parents=True, exist_ok=True)
    written = []
    for key, text in rendered.items():
        path = out_dir / RENDER_FILENAMES[key]
        path.write_text(text, encoding="utf-8")
        written.append(path)
    return written


# --------------------------------------------------------------------------
# status / logs / update / delete
# --------------------------------------------------------------------------

def status_script(cfg: dict[str, str]) -> str:
    registry_on = cfg["ENABLE_REGISTRY"] == "1"
    parts = [
        "echo '--- systemd: tarsiege ---'",
        "systemctl --no-pager --lines=10 status tarsiege || true",
    ]
    if registry_on:
        parts += [
            "echo '--- systemd: tarsiege-registry ---'",
            "systemctl --no-pager --lines=5 status tarsiege-registry || true",
            "echo '--- registry health, from the box itself (loopback) ---'",
            f"curl -sS -m 5 http://127.0.0.1:{cfg['REGISTRY_LOOPBACK_PORT']}/v1/health || true",
            "echo",
        ]
    parts += [
        f"echo '--- is UDP {cfg['GAME_PORT']} actually bound? ---'",
        f"sudo ss -ulnp | grep ':{cfg['GAME_PORT']} ' || echo 'NOT BOUND'",
        "echo '--- last 20 lines of the game log ---'",
        f"tail -n 20 {cfg['LOG_DIR']}/server.log 2>/dev/null || echo 'no server.log yet'",
    ]
    return "; ".join(parts)


def build_status_steps(cfg: dict[str, str]) -> list[Step]:
    steps = [Step(
        "systemd state, loopback registry health and the bound-socket check, on the box",
        gcloud_ssh_argv(cfg, status_script(cfg)),
        allow_failure=True,
        notes=["journalctl answers 'did systemd start it'; server.log answers 'what did "
               "the game print'. A server that will not start shows in the first, a "
               "server that acts strange in the second."],
    )]
    address = cfg.get("PUBLIC_ADDRESS", "").strip()
    if not address:
        return steps
    if cfg["ENABLE_REGISTRY"] == "1":
        steps.append(Step(
            "registry health from OUT HERE -- this is the one that proves TCP "
            f"{cfg['REGISTRY_PUBLIC_PORT']} is open on both firewalls",
            ["curl", "-sS", "-m", "10",
             f"http://{address}:{cfg['REGISTRY_PUBLIC_PORT']}/v1/health"],
            allow_failure=True,
        ))
        steps.append(Step(
            "the watchdog's own verdict, from OUT HERE (`deploy-live.sh health` is "
            "this step on its own)",
            [sys.executable, str(HERE / "deploy_live.py"), "health-probe",
             "--url", f"http://{address}:{cfg['REGISTRY_PUBLIC_PORT']}/health"],
            allow_failure=True,
        ))
    steps.append(Step(
        f"probe UDP {cfg['GAME_PORT']} from out here",
        [sys.executable, str(HERE / "deploy_live.py"), "udp-probe",
         "--host", address, "--port", cfg["GAME_PORT"]],
        allow_failure=True,
    ))
    return steps


def build_logs_steps(cfg: dict[str, str], *, lines: int, follow: bool) -> list[Step]:
    if follow:
        return [Step(
            "follow the game's own log (Ctrl-C to stop)",
            gcloud_ssh_argv(cfg, f"tail -f {cfg['LOG_DIR']}/server.log"),
        )]
    return [Step(
        "supervision log (starts, crashes, restarts) then the game's own log",
        gcloud_ssh_argv(cfg, (
            f"echo '--- journalctl -u tarsiege ---'; "
            f"journalctl -u tarsiege -n {lines} --no-pager || true; "
            f"echo '--- {cfg['LOG_DIR']}/server.log ---'; "
            f"tail -n {lines} {cfg['LOG_DIR']}/server.log 2>/dev/null || echo 'no server.log yet'"
        )),
        allow_failure=True,
    )]


UPDATE_WARNING = (
    "REDISTRIBUTE THE CLIENTS. A client carries a hash of the game content and a "
    "protocol version, and this server refuses anything that disagrees "
    "(content_hash_mismatch / protocol_version_mismatch). That refusal is the feature; "
    "the operator's job is to make sure it never fires. So: build the server and BOTH "
    "clients from the same commit, run Tools/release/package-clients.sh, publish the "
    "zips (Tools/infra/host-downloads.sh) and tell people to re-download BEFORE this "
    "restart, not after. The window between restarting and everyone updating is a "
    "window of refusals. Keep the previous Builds/Linux64/ and the previous zips until "
    "the new build has survived an evening -- rollback is re-deploying the old binary, "
    "because there is no state to reconcile.")


def build_update_steps(cfg: dict[str, str], *, tarball: Path,
                       pack_from: Path | None) -> list[Step]:
    steps = build_push_steps(cfg, tarball=tarball, pack_from=pack_from)
    steps.append(Step(
        "restart the service -- THIS KICKS EVERYONE, and ends the match in progress",
        gcloud_ssh_argv(cfg, "sudo systemctl restart tarsiege; "
                             "sleep 2; systemctl --no-pager --lines=10 status tarsiege"),
        notes=[UPDATE_WARNING],
    ))
    return steps


def build_delete_steps(cfg: dict[str, str], *, keep_address: bool) -> list[Step]:
    names = firewall_rule_names(cfg)
    steps = [Step(
        "destroy the VM",
        ["gcloud", "compute", "instances", "delete", cfg["VM_NAME"],
         f"--project={cfg['PROJECT_ID']}", f"--zone={cfg['ZONE']}", "--quiet"],
    )]
    rules = [names["game"], names["ssh"]]
    if cfg["ENABLE_REGISTRY"] == "1":
        rules.append(names["registry"])
    for rule in rules:
        steps.append(Step(
            f"delete firewall rule {rule}",
            ["gcloud", "compute", "firewall-rules", "delete", rule,
             f"--project={cfg['PROJECT_ID']}", "--quiet"],
            allow_failure=True,
        ))
    if keep_address:
        steps.append(Step(
            "keeping the reserved address (it bills a small amount while unattached, "
            "and it is the address your players have typed in)",
            ["gcloud", "compute", "addresses", "describe", cfg["STATIC_IP_NAME"],
             f"--project={cfg['PROJECT_ID']}", f"--region={cfg['REGION']}",
             "--format=value(address)"],
            allow_failure=True,
        ))
    else:
        steps.append(Step(
            "release the reserved address -- AFTER THIS, every address your players "
            "typed in and every REGISTRY_URL you published is dead, and you cannot get "
            "the same one back",
            ["gcloud", "compute", "addresses", "delete", cfg["STATIC_IP_NAME"],
             f"--project={cfg['PROJECT_ID']}", f"--region={cfg['REGION']}", "--quiet"],
            allow_failure=True,
        ))
    return steps


# --------------------------------------------------------------------------
# udp probe
# --------------------------------------------------------------------------

def udp_probe(host: str, port: int, *, timeout: float = 3.0) -> dict[str, Any]:
    """Send a datagram at a UDP port and report, honestly, what that proved.

    UDP has no handshake, so there are only three outcomes and only one of them
    is conclusive:

      closed           ICMP port unreachable came back. Nothing is listening.
                       This is a real failure and the only unambiguous answer.
      open-or-filtered nothing came back. Either the server is listening and
                       correctly ignoring garbage (what you want), or a firewall
                       swallowed the packet. Pair it with the `ss -ulnp` line
                       from `status`, which is the half that IS conclusive.
      responded        something answered. Definitely a live socket.
    """
    result: dict[str, Any] = {"host": host, "port": port, "timeout_s": timeout}
    try:
        infos = socket.getaddrinfo(host, port, proto=socket.IPPROTO_UDP)
    except socket.gaierror as exc:
        result.update({"state": "unresolved", "detail": str(exc)})
        return result
    family, socktype, proto, _, sockaddr = infos[0]
    result["resolved"] = sockaddr[0]

    sock = socket.socket(family, socktype, proto)
    sock.settimeout(timeout)
    try:
        sock.connect(sockaddr)
        # Twice: an ICMP unreachable for the first datagram usually surfaces as
        # an error on the SECOND operation, not the first.
        sock.send(b"\x00" * 8)
        time.sleep(0.2)
        try:
            sock.send(b"\x00" * 8)
        except ConnectionRefusedError as exc:
            result.update({"state": "closed", "detail": f"ICMP port unreachable ({exc})"})
            return result
        try:
            data = sock.recv(2048)
            result.update({"state": "responded", "detail": f"{len(data)} bytes back"})
        except socket.timeout:
            result.update({"state": "open-or-filtered",
                           "detail": "no reply within the timeout"})
        except ConnectionRefusedError as exc:
            result.update({"state": "closed", "detail": f"ICMP port unreachable ({exc})"})
    except OSError as exc:
        result.update({"state": "error", "detail": str(exc)})
    finally:
        sock.close()
    return result


# --------------------------------------------------------------------------
# health
# --------------------------------------------------------------------------

HEALTH_MAX_AGE_S = 600


def health_url(cfg: dict[str, str]) -> str:
    address = cfg.get("PUBLIC_ADDRESS", "").strip()
    if not address:
        raise ConfigError(
            "PUBLIC_ADDRESS is empty in live.env, so there is no address to ask. "
            "Run `deploy-live.sh create`, then paste the printed IP in.")
    if cfg.get("ENABLE_REGISTRY", "1") != "1":
        raise ConfigError(
            "ENABLE_REGISTRY=0, so there is no nginx on the box to serve /health. The "
            "watchdog still runs and still writes the journal -- read it with "
            "`deploy-live.sh logs` or `journalctl -u tarsiege-watchdog`.")
    return f"http://{address}:{cfg['REGISTRY_PUBLIC_PORT']}/health"


def health_probe(url: str, *, max_age_s: int = HEALTH_MAX_AGE_S,
                 timeout: float = 10.0) -> tuple[dict[str, Any], int]:
    """Ask /health and say, honestly, what the answer proves.

    Three failures are distinguished on purpose, because they send you to three
    different places:

      down       the page answered 503. The watchdog checked and the server is not
                 up; `reason` in the body says which half failed.
      stale      the page answered 200, but its `checked_at` is old. The timer has
                 stopped, so a green page is a green page from the past -- which is
                 the one way a health check lies.
      no-answer  nothing answered at all. The whole box, or nginx, or the network.
    """
    import json as _json
    import urllib.error
    import urllib.request
    from datetime import datetime as _dt

    payload: dict[str, Any] = {"url": url}
    body = ""
    status = 0
    try:
        with urllib.request.urlopen(url, timeout=timeout) as response:
            status = response.getcode()
            body = response.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as exc:
        status = exc.code
        body = exc.read().decode("utf-8", "replace")
    except Exception as exc:  # URLError, socket.timeout, OSError
        payload.update({"verdict": "fail", "state": "no-answer", "detail": str(exc),
                        "meaning": "nothing answered on /health. The box may be off, "
                                   "nginx may be down, or the port may be closed. "
                                   "`deploy-live.sh status` looks at the box itself."})
        return payload, 1

    payload["http_status"] = status
    payload["body"] = body.strip()[:800]
    try:
        parsed = _json.loads(body) if body.strip() else {}
    except ValueError:
        parsed = {}
    payload["reason"] = parsed.get("reason", "")

    if status != 200:
        payload.update({"verdict": "fail", "state": "down",
                        "meaning": "the watchdog checked and the server is NOT up: "
                                   + (parsed.get("reason") or "see the body above")})
        return payload, 1

    checked_at = parsed.get("checked_at", "")
    payload["checked_at"] = checked_at
    if checked_at:
        try:
            when = _dt.strptime(checked_at, "%Y-%m-%dT%H:%M:%SZ").replace(
                tzinfo=timezone.utc)
            age = int((datetime.now(timezone.utc) - when).total_seconds())
            payload["age_s"] = age
            if age > max_age_s:
                payload.update({
                    "verdict": "fail", "state": "stale",
                    "meaning": f"/health says OK but it was last checked {age}s ago "
                               f"(limit {max_age_s}). The watchdog timer has stopped, "
                               f"so this page is a green light from the past. Check "
                               f"`systemctl status tarsiege-watchdog.timer`."})
                return payload, 1
        except ValueError:
            payload["age_s"] = None

    payload.update({"verdict": "pass", "state": "up",
                    "meaning": "the unit is active and the game port is bound, as of "
                               + (checked_at or "the last check")})
    return payload, 0


def build_health_steps(cfg: dict[str, str]) -> list[Step]:
    url = health_url(cfg)
    return [Step(
        "ask the box's own /health page -- this is the one check that needs no SSH, no "
        "gcloud and no laptop, so it works from a phone at the pub",
        [sys.executable, str(HERE / "deploy_live.py"), "health-probe", "--url", url],
        notes=["503 means the watchdog checked and the server is down; the body says "
               "which half failed. If this fails, `deploy-live.sh logs` is the next "
               "command."],
    )]


PROBE_VERDICT = {
    "responded": ("pass", "something answered on that port"),
    "open-or-filtered": (
        "inconclusive",
        "nothing came back, which is what a healthy Tarsiege server does with garbage. "
        "It is ALSO what a closed firewall looks like. Confirm with the `ss -ulnp` line "
        "in `deploy-live.sh status`: bound socket + this result = open."),
    "closed": ("fail",
               "ICMP port unreachable: nothing is listening on that UDP port. Either the "
               "service is down, or the rule was written as TCP -- cloud consoles default "
               "to TCP and this is the number-one way this goes wrong."),
    "unresolved": ("could-not-run", "the host name did not resolve"),
    "error": ("could-not-run", "the socket could not be set up"),
}


# --------------------------------------------------------------------------
# CLI
# --------------------------------------------------------------------------

def add_common_args(parser: argparse.ArgumentParser) -> None:
    parser.add_argument("--env-file", type=Path, default=DEFAULT_ENV_FILE)
    parser.add_argument("--dry-run", action="store_true")


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--self-test", action="store_true",
                        help="run offline fixtures including planted failures, exit 0/1")
    sub = parser.add_subparsers(dest="subcommand")

    create = sub.add_parser("create", help="small VM + static IP + tag-scoped firewall")
    add_common_args(create)
    create.add_argument("--skip-address", action="store_true")
    create.add_argument("--skip-firewall", action="store_true")
    create.add_argument("--skip-instance", action="store_true")

    provision = sub.add_parser("provision", help="python3, nginx, service user, dirs")
    add_common_args(provision)

    push = sub.add_parser("push", help="ship Builds/Linux64 up and extract it")
    add_common_args(push)
    push.add_argument("--build-dir", type=Path, default=None,
                      help="default: <repo>/Builds/Linux64")
    push.add_argument("--tarball", type=Path, default=None,
                      help="use an existing tarball instead of packing one")

    install = sub.add_parser("install", help="render + install units, nginx, logrotate")
    add_common_args(install)
    install.add_argument("--render-dir", type=Path, default=None,
                         help="default: <repo>/Artifacts/deploy/rendered")

    status = sub.add_parser("status", help="systemd + registry health + UDP probe")
    add_common_args(status)

    update = sub.add_parser("update", help="push a new build and restart")
    add_common_args(update)
    update.add_argument("--build-dir", type=Path, default=None)
    update.add_argument("--tarball", type=Path, default=None)

    logs = sub.add_parser("logs", help="journalctl + the game's own log")
    add_common_args(logs)
    logs.add_argument("--lines", type=int, default=200)
    logs.add_argument("--follow", action="store_true")

    delete = sub.add_parser("delete", help="destroy the VM, rules and address")
    add_common_args(delete)
    delete.add_argument("--keep-address", action="store_true",
                        help="keep the reserved IP so the published URL survives")

    render = sub.add_parser("render", help="render the templates, no network")
    add_common_args(render)
    render.add_argument("--out-dir", type=Path, default=None)
    render.add_argument("--print", dest="print_key", default=None,
                        choices=sorted(TEMPLATES), help="print one template to stdout")

    health = sub.add_parser("health", help="curl the box's /health page (works from a phone)")
    add_common_args(health)

    probe = sub.add_parser("udp-probe", help="probe one UDP port, no config needed")
    probe.add_argument("--host", required=True)
    probe.add_argument("--port", type=int, required=True)
    probe.add_argument("--timeout", type=float, default=3.0)

    health_probe_cmd = sub.add_parser(
        "health-probe", help="fetch one /health URL and judge it, no config needed")
    health_probe_cmd.add_argument("--url", required=True)
    health_probe_cmd.add_argument("--max-age-s", type=int, default=HEALTH_MAX_AGE_S)
    health_probe_cmd.add_argument("--timeout", type=float, default=10.0)

    return parser


def utc_stamp() -> str:
    return datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ")


def resolve_tarball(args: argparse.Namespace) -> tuple[Path, Path | None]:
    """(tarball to send, directory to pack from or None if it already exists)."""
    if args.tarball is not None:
        if not args.dry_run and not args.tarball.is_file():
            raise UsageError(f"--tarball {args.tarball} does not exist")
        return args.tarball, None
    build_dir = args.build_dir or (REPO_ROOT / "Builds" / "Linux64")
    if not args.dry_run:
        if not build_dir.is_dir():
            raise UsageError(
                f"{build_dir} does not exist -- build it first with "
                f"PlayerBuilder.BuildLinuxServer (Tools/build-multiplayer.sh)")
        if not (build_dir / "LetGravityWaitServer").is_file():
            raise UsageError(f"{build_dir} has no LetGravityWaitServer in it")
    out_dir = REPO_ROOT / "Artifacts" / "deploy"
    if not args.dry_run:
        out_dir.mkdir(parents=True, exist_ok=True)
    return out_dir / f"LetGravityWaitServer-{utc_stamp()}.tar.gz", build_dir


def dispatch(args: argparse.Namespace) -> tuple[dict[str, Any], int]:
    if args.subcommand == "udp-probe":
        result = udp_probe(args.host, args.port, timeout=args.timeout)
        verdict, meaning = PROBE_VERDICT.get(result["state"], ("fail", "unknown state"))
        payload = {"verdict": verdict, "probe": result, "meaning": meaning}
        code = {"pass": 0, "inconclusive": 0, "fail": 1, "could-not-run": 2}[verdict]
        return payload, code

    if args.subcommand == "health-probe":
        return health_probe(args.url, max_age_s=args.max_age_s, timeout=args.timeout)

    cfg = load_config(args.env_file)

    if args.subcommand == "render":
        rendered = render_all(cfg)
        if args.print_key:
            sys.stdout.write(render_template(args.print_key, cfg))
            return {"verdict": "pass", "template": args.print_key}, 0
        out_dir = args.out_dir or (REPO_ROOT / "Artifacts" / "deploy" / "rendered")
        written = write_rendered(rendered, out_dir)
        problems = lint_rendered(rendered)
        return ({"verdict": "pass" if not problems else "fail",
                 "written": [str(p) for p in written],
                 "exec_start": exec_start_of(rendered["server-unit"]),
                 "lint": problems}, 0 if not problems else 1)

    if args.subcommand == "create":
        steps = build_create_steps(cfg, skip_address=args.skip_address,
                                   skip_firewall=args.skip_firewall,
                                   skip_instance=args.skip_instance)
        return execute_steps(steps, dry_run=args.dry_run, extra={
            "cost": monthly_estimate(cfg["MACHINE_TYPE"]),
            "next": "put the printed IP into live.env as PUBLIC_ADDRESS and inside "
                    "REGISTRY_URL, then run provision, push, install."})

    if args.subcommand == "provision":
        return execute_steps(build_provision_steps(cfg), dry_run=args.dry_run)

    if args.subcommand == "push":
        tarball, pack_from = resolve_tarball(args)
        return execute_steps(build_push_steps(cfg, tarball=tarball, pack_from=pack_from),
                             dry_run=args.dry_run)

    if args.subcommand == "install":
        rendered = render_all(cfg)
        problems = lint_rendered(rendered)
        if problems:
            raise TemplateError("refusing to install; the rendered files do not lint: "
                                + "; ".join(problems))
        render_dir = args.render_dir or (REPO_ROOT / "Artifacts" / "deploy" / "rendered")
        if not args.dry_run:
            write_rendered(rendered, render_dir)
        steps = build_install_steps(cfg, rendered_dir=render_dir, rendered=rendered)
        return execute_steps(steps, dry_run=args.dry_run, extra={
            "exec_start": exec_start_of(rendered["server-unit"])})

    if args.subcommand == "status":
        return execute_steps(build_status_steps(cfg), dry_run=args.dry_run)

    if args.subcommand == "health":
        return execute_steps(build_health_steps(cfg), dry_run=args.dry_run, extra={
            "health_url": health_url(cfg),
            "note": "share this URL. It is the whole of F7's answer: anybody, on any "
                    "device, can find out whether the server is up without asking you."})

    if args.subcommand == "update":
        tarball, pack_from = resolve_tarball(args)
        payload, code = execute_steps(
            build_update_steps(cfg, tarball=tarball, pack_from=pack_from),
            dry_run=args.dry_run, extra={"warning": UPDATE_WARNING})
        print(UPDATE_WARNING, file=sys.stderr)
        return payload, code

    if args.subcommand == "logs":
        return execute_steps(build_logs_steps(cfg, lines=args.lines, follow=args.follow),
                             dry_run=args.dry_run)

    if args.subcommand == "delete":
        return execute_steps(build_delete_steps(cfg, keep_address=args.keep_address),
                             dry_run=args.dry_run)

    raise UsageError(f"unknown subcommand: {args.subcommand!r}")


def lint_rendered(rendered: dict[str, str]) -> list[str]:
    problems: list[str] = []
    for key, text in rendered.items():
        if key in UNIT_REQUIRED:
            problems += lint_unit(text, name=RENDER_FILENAMES[key],
                                  required=UNIT_REQUIRED[key])
        elif key == "nginx":
            problems += lint_nginx(text, name=RENDER_FILENAMES[key])
        elif key == "watchdog-script":
            problems += lint_script(text, name=RENDER_FILENAMES[key])
    return problems


# --------------------------------------------------------------------------
# self-test
# --------------------------------------------------------------------------

GOOD_ENV = """
PROJECT_ID=tarsiege-000000
ZONE=europe-west2-a
REGION=europe-west2
SERVER_NAME=Koshy's Server
SERVER_ID=tarsiege-live-01
SERVER_REGION=eu-west
REGISTRY_URL=http://203.0.113.10:8080
PUBLIC_ADDRESS=203.0.113.10
"""

BROKEN_UNIT = """[Unit]
Description=Broken on purpose

[Service]
Type=simple
StartLimitBurst=5
ExecStart=LetGravityWaitServer -role=server -autoQuitSeconds=600
Restart=sometimes
WorkingDirectory=opt/tarsiege
Restart=on-failure
this line has no equals sign

[Install]
WantedBy=multi-user.target
"""


def self_test() -> int:
    checks: list[dict[str, Any]] = []
    passed = True

    def record(name: str, ok: bool, detail: str = "") -> None:
        nonlocal passed
        passed = passed and ok
        checks.append({"fixture": name, "ok": bool(ok), "detail": detail})

    def write_env(tmp: Path, body: str) -> Path:
        path = tmp / "live.env"
        path.write_text(body, encoding="utf-8")
        return path

    # ---------------------------------------------------------------- RED FIRST
    with tempfile.TemporaryDirectory() as tmp_str:
        tmp = Path(tmp_str)

        try:
            load_config(tmp / "nope.env")
            record("missing config file refuses", False, "no exception")
        except ConfigError:
            record("missing config file refuses", True)

        try:
            load_config(write_env(tmp, "ZONE=us-central1-a\n"))
            record("missing PROJECT_ID refuses", False, "no exception")
        except ConfigError as exc:
            record("missing PROJECT_ID refuses", "PROJECT_ID" in str(exc), str(exc))

        # PLANTED: a forbidden flag smuggled through a value nobody reads twice.
        for key in ("SERVER_NAME", "STAGE_DIR", "SERVER_REGION"):
            body = GOOD_ENV + f"\n{key}=x -autoQuitSeconds=600\n"
            try:
                load_config(write_env(tmp, body))
                record(f"forbidden flag in {key} REFUSED", False, "config loaded")
            except ConfigError as exc:
                record(f"forbidden flag in {key} REFUSED",
                       "REFUSED" in str(exc) and "autoQuitSeconds" in str(exc), str(exc)[:120])

        for flag in FORBIDDEN_FLAGS:
            body = GOOD_ENV + f"\nSERVER_NAME=-{flag}=1\n"
            try:
                load_config(write_env(tmp, body))
                record(f"-{flag} REFUSED", False, "config loaded")
            except ConfigError:
                record(f"-{flag} REFUSED", True)

        # PLANTED: a template placeholder with nothing to fill it -> exit 2.
        cfg = load_config(write_env(tmp, GOOD_ENV))
        stray = tmp / "stray.service"
        stray.write_text("[Service]\nExecStart=${NOT_A_REAL_KEY}\n", encoding="utf-8")
        TEMPLATES["_fixture_missing"] = stray.name
        original_dir = globals()["TEMPLATE_DIR"]
        globals()["TEMPLATE_DIR"] = tmp
        try:
            render_template("_fixture_missing", cfg)
            record("missing env var for a placeholder refuses", False, "rendered anyway")
        except TemplateError as exc:
            record("missing env var for a placeholder refuses",
                   "NOT_A_REAL_KEY" in str(exc), str(exc)[:140])

        # PLANTED: a template that smuggles a forbidden flag past the env scan.
        smuggler = tmp / "smuggler.service"
        smuggler.write_text(
            "[Service]\nExecStart=${INSTALL_DIR}/LetGravityWaitServer -tracePath=/tmp/t.ndjson\n",
            encoding="utf-8")
        TEMPLATES["_fixture_smuggle"] = smuggler.name
        try:
            render_template("_fixture_smuggle", cfg)
            record("forbidden flag baked into a template REFUSED", False, "rendered anyway")
        except TemplateError as exc:
            record("forbidden flag baked into a template REFUSED",
                   "REFUSED" in str(exc) and "tracePath" in str(exc), str(exc)[:140])
        finally:
            globals()["TEMPLATE_DIR"] = original_dir
            TEMPLATES.pop("_fixture_missing", None)
            TEMPLATES.pop("_fixture_smuggle", None)

        # PLANTED: the load-test shape wearing the live box's name.
        try:
            load_config(write_env(tmp, GOOD_ENV + "\nMACHINE_TYPE=c2d-standard-32\n"))
            record("32-vCPU load-test shape refused for a LIVE box", False, "accepted")
        except ConfigError as exc:
            record("32-vCPU load-test shape refused for a LIVE box",
                   "load-test" in str(exc), str(exc)[:120])

        # PLANTED: discovery half-filled -- the listing would just never work.
        try:
            load_config(write_env(tmp, GOOD_ENV.replace("PUBLIC_ADDRESS=203.0.113.10", "")))
            record("REGISTRY_URL without PUBLIC_ADDRESS refuses", False, "accepted")
        except ConfigError as exc:
            record("REGISTRY_URL without PUBLIC_ADDRESS refuses",
                   "PUBLIC_ADDRESS" in str(exc), str(exc)[:120])

        try:
            load_config(write_env(tmp, GOOD_ENV.replace(
                "PUBLIC_ADDRESS=203.0.113.10", "PUBLIC_ADDRESS=0.0.0.0")))
            record("PUBLIC_ADDRESS=0.0.0.0 refused as a BIND address", False, "accepted")
        except ConfigError as exc:
            record("PUBLIC_ADDRESS=0.0.0.0 refused as a BIND address",
                   "BIND" in str(exc), str(exc)[:120])

        try:
            load_config(write_env(tmp, GOOD_ENV.replace(
                "SERVER_ID=tarsiege-live-01", "SERVER_ID=short")))
            record("SERVER_ID under 8 chars refused", False, "accepted")
        except ConfigError as exc:
            record("SERVER_ID under 8 chars refused", "8-64" in str(exc), str(exc)[:120])

        try:
            load_config(write_env(tmp, GOOD_ENV.replace(
                "SERVER_ID=tarsiege-live-01", "SERVER_ID=has spaces here")))
            record("SERVER_ID with a space refused", False, "accepted")
        except ConfigError:
            record("SERVER_ID with a space refused", True)

        try:
            load_config(write_env(tmp, GOOD_ENV.replace(
                "SERVER_NAME=Koshy's Server", "SERVER_NAME=100%% Uptime")))
            record("SERVER_NAME with a systemd specifier refused", False, "accepted")
        except ConfigError:
            record("SERVER_NAME with a systemd specifier refused", True)

        try:
            load_config(write_env(tmp, GOOD_ENV + "\nINSTALL_DIR=opt/tarsiege\n"))
            record("relative INSTALL_DIR refused", False, "accepted")
        except ConfigError:
            record("relative INSTALL_DIR refused", True)

        # PLANTED: a deliberately broken unit -- the lint must name every fault.
        problems = lint_unit(BROKEN_UNIT, name="broken.service",
                             required=UNIT_REQUIRED["server-unit"])
        blob = " | ".join(problems)
        record("lint catches StartLimitBurst in [Service]",
               "StartLimitBurst is a [Unit] directive" in blob, blob[:200])
        record("lint catches a relative ExecStart", "absolute path" in blob, "")
        record("lint catches -autoQuitSeconds in ExecStart",
               "FORBIDDEN IN PRODUCTION" in blob, "")
        record("lint catches an invalid Restart= value", "is not a systemd value" in blob, "")
        record("lint catches a duplicated key", "set twice" in blob, "")
        record("lint catches a line that is not Key=Value", "is not Key=Value" in blob, "")
        record("lint catches a missing required key", "missing User=" in blob, "")

        record("lint catches unbalanced nginx braces",
               bool(lint_nginx("server {\n  listen 8080;\n")), "")
        record("lint catches a public proxy_pass target",
               bool(lint_nginx("server {\n listen 8080;\n proxy_pass http://0.0.0.0:8477;\n}\n")), "")

        # PLANTED: an nginx conf that forgot /health, and one that would answer 200
        # for a DOWN server -- the exact way a health check lies.
        no_health = ("server {\n listen 8080;\n proxy_pass http://127.0.0.1:8477;\n}\n")
        record("lint catches an nginx conf with no /health block",
               any("location = /health" in p for p in lint_nginx(no_health)),
               json.dumps(lint_nginx(no_health)))
        lying_health = (
            "server {\n listen 8080;\n proxy_pass http://127.0.0.1:8477;\n"
            " location = /health {\n  root /var/www/health;\n"
            "  error_page 404 /health-down.json;\n  try_files /health-up.json =404;\n }\n}\n")
        record("lint catches a /health that would answer 200 while the server is DOWN",
               any("=503" in p for p in lint_nginx(lying_health)),
               json.dumps(lint_nginx(lying_health)))

        # PLANTED: a watchdog that "helpfully" restarts the server, erasing the
        # deliberate StartLimitBurst latch (F7).
        restarting = ("#!/bin/sh\nsystemctl is-active tarsiege || "
                      "systemctl restart tarsiege\n")
        record("lint REFUSES a watchdog that restarts the server",
               any("must not restart" in p for p in lint_script(restarting)),
               json.dumps(lint_script(restarting)))
        record("lint catches a watchdog script with no shebang",
               any("shebang" in p for p in lint_script("echo hi\n")), "")

        # PLANTED: a shebang script whose GENERATED header would land above line 1.
        shebang_fixture = tmp / "shebang.sh"
        shebang_fixture.write_text("#!/bin/sh\necho ${INSTALL_DIR}\n", encoding="utf-8")
        TEMPLATES["_fixture_shebang"] = shebang_fixture.name
        original_dir = globals()["TEMPLATE_DIR"]
        globals()["TEMPLATE_DIR"] = tmp
        try:
            shebanged = render_template("_fixture_shebang", cfg)
            record("the GENERATED header never displaces a shebang",
                   shebanged.splitlines()[0] == "#!/bin/sh"
                   and "GENERATED by" in shebanged, shebanged.splitlines()[0])
        finally:
            globals()["TEMPLATE_DIR"] = original_dir
            TEMPLATES.pop("_fixture_shebang", None)

        # PLANTED: a watchdog interval nobody could defend.
        for bad in ("5", "86400", "soon"):
            try:
                load_config(write_env(tmp, GOOD_ENV + f"\nWATCHDOG_INTERVAL_SEC={bad}\n"))
                record(f"WATCHDOG_INTERVAL_SEC={bad} refused", False, "accepted")
            except ConfigError:
                record(f"WATCHDOG_INTERVAL_SEC={bad} refused", True)

        try:
            load_config(write_env(tmp, GOOD_ENV + "\nHEALTH_DIR=var/www/health\n"))
            record("relative HEALTH_DIR refused", False, "accepted")
        except ConfigError:
            record("relative HEALTH_DIR refused", True)

    # -------------------------------------------------------------- GREEN LAST
    with tempfile.TemporaryDirectory() as tmp_str:
        tmp = Path(tmp_str)
        cfg = load_config(write_env(tmp, GOOD_ENV))
        record("defaults fill in when only the owner decisions are set",
               cfg["GAME_PORT"] == "7979" and cfg["MACHINE_TYPE"] == "e2-medium"
               and cfg["INSTALL_DIR"] == "/opt/tarsiege", json.dumps(cfg))
        record("the default shape costs what the runbook says a live server costs "
               "($15-25/month), not several times that",
               monthly_estimate(cfg["MACHINE_TYPE"])["monthly_usd_if_left_on"] < 30.0,
               json.dumps(monthly_estimate(cfg["MACHINE_TYPE"])))

        rendered = render_all(cfg)
        record("render produces all seven files", sorted(rendered) ==
               ["logrotate", "nginx", "registry-unit", "server-unit",
                "watchdog-script", "watchdog-timer", "watchdog-unit"],
               json.dumps(sorted(rendered)))

        problems = lint_rendered(rendered)
        record("the shipped templates lint clean", not problems, json.dumps(problems))

        exec_start = exec_start_of(rendered["server-unit"])
        # Pinned literally, not fuzzily: this prefix IS the runbook's production launch
        # line, and the whole value of this file is that the two cannot drift apart
        # without somebody noticing. Pinned here rather than parsed out of the runbook,
        # because a test that reads prose breaks when the prose is improved.
        record("ExecStart is the runbook's production launch line, verbatim",
               exec_start.startswith(
                   "ExecStart=/opt/tarsiege/LetGravityWaitServer -role=server "
                   "-listen=0.0.0.0 -port=7979 -logFile /var/log/tarsiege/server.log"),
               exec_start)
        record("ExecStart carries no forbidden flag",
               not find_forbidden(exec_start), exec_start)
        record("ExecStart carries all five discovery flags",
               all(f"-{flag}=" in exec_start for flag in
                   ("registryUrl", "serverId", "serverName", "publicAddress", "region")),
               exec_start)
        record("a server name with a space is quoted as ONE systemd argument",
               '"-serverName=Koshy\'s Server"' in exec_start, exec_start)
        record("Restart=on-failure, in [Service], and the rate limit in [Unit]",
               section_of_key(rendered["server-unit"], "Restart") == "Service"
               and "Restart=on-failure" in rendered["server-unit"]
               and section_of_key(rendered["server-unit"], "StartLimitBurst") == "Unit"
               and section_of_key(rendered["server-unit"], "StartLimitIntervalSec") == "Unit",
               section_of_key(rendered["server-unit"], "StartLimitBurst"))

        # Unlisted server: the five flags must VANISH, not be emptied.
        private_cfg = load_config(write_env(
            tmp, GOOD_ENV.replace("REGISTRY_URL=http://203.0.113.10:8080", "REGISTRY_URL=")))
        private_exec = exec_start_of(render_template("server-unit", private_cfg))
        record("no REGISTRY_URL means no discovery flags at all",
               "-registryUrl" not in private_exec and "-serverName" not in private_exec,
               private_exec)
        no_registry_cfg = load_config(write_env(tmp, GOOD_ENV + "\nENABLE_REGISTRY=0\n"))
        record("ENABLE_REGISTRY=0 renders no nginx conf and no registry unit, but "
               "KEEPS the watchdog -- the journal half of it needs no web server",
               sorted(render_all(no_registry_cfg)) ==
               ["logrotate", "server-unit", "watchdog-script", "watchdog-timer",
                "watchdog-unit"],
               json.dumps(sorted(render_all(no_registry_cfg))))
        record("ENABLE_REGISTRY=0 opens no TCP 8080 rule",
               f"--allow=tcp:{cfg['REGISTRY_PUBLIC_PORT']}" not in
               " ".join(shlex.join(s.argv) for s in build_create_steps(no_registry_cfg)), "")

        registry_exec = exec_start_of(rendered["registry-unit"])
        record("the registry runs loopback-only with both refusal flags",
               "--port 8477" in registry_exec and "--require-dedicated" in registry_exec
               and "--reject-loopback" in registry_exec, registry_exec)
        record("nginx proxies 8080 -> loopback 8477, per DEPLOY.md",
               "listen 8080;" in rendered["nginx"]
               and "proxy_pass http://127.0.0.1:8477;" in rendered["nginx"], "")
        record("nginx still serves /downloads/ for the --on-server fallback",
               "location /downloads/" in rendered["nginx"], "")

        # ------------------------------------------------------------- the watchdog
        record("nginx serves /health, and a DOWN server answers 503 rather than 200",
               "location = /health" in rendered["nginx"]
               and "error_page 404 =503 /health-down.json;" in rendered["nginx"]
               and "try_files /health-up.json =404;" in rendered["nginx"], "")
        record("the /health answer is never cached -- a cached health page is a "
               "health page from the past",
               'add_header Cache-Control "no-store" always;' in rendered["nginx"], "")

        watchdog = rendered["watchdog-script"]
        record("the watchdog checks BOTH the unit and the bound UDP port -- a unit can "
               "be active while the game never bound",
               "systemctl is-active" in watchdog and "ss -lun" in watchdog
               and ':$PORT ' in watchdog, "")
        record("the watchdog RESPECTS THE LATCH: it never restarts anything",
               not lint_script(watchdog, name="tarsiege-watchdog"),
               json.dumps(lint_script(watchdog, name="tarsiege-watchdog")))
        record("the watchdog is loud: journal at error level, and stderr",
               "logger -t tarsiege-watchdog -p daemon.err" in watchdog, "")
        record("the watchdog writes the status file atomically (mv, not a partial "
               "write a stranger could read mid-flight)",
               "mv -f" in watchdog, "")
        record("the watchdog names the game port from config, not a literal",
               f'PORT="{cfg["GAME_PORT"]}"' in watchdog, "")

        watchdog_unit = rendered["watchdog-unit"]
        record("the watchdog unit is a oneshot with no Restart= at all",
               "Type=oneshot" in watchdog_unit
               and section_of_key(watchdog_unit, "Restart") == "", watchdog_unit)
        record("a FAILING check does not put the watchdog itself into a crash loop",
               "SuccessExitStatus=0 1" in watchdog_unit, "")
        record("the watchdog can write the health dir and nothing else",
               f"ReadWritePaths={cfg['HEALTH_DIR']}" in watchdog_unit
               and "ProtectSystem=strict" in watchdog_unit, "")

        timer = rendered["watchdog-timer"]
        record("the timer fires on the configured interval and after boot",
               f"OnUnitActiveSec={cfg['WATCHDOG_INTERVAL_SEC']}" in timer
               and "OnBootSec=" in timer
               and "Unit=tarsiege-watchdog.service" in timer, timer)
        record("the timer is installed into timers.target, not multi-user.target "
               "(a timer wanted by the wrong target never fires)",
               "WantedBy=timers.target" in timer, timer)

        # --------------------------------------------------- command synthesis
        create = build_create_steps(cfg)
        create_shell = " ".join(shlex.join(s.argv) for s in create)
        record("create reserves a static address before making the instance",
               create_shell.index("addresses create") < create_shell.index("instances create"),
               "")
        record("create attaches the reserved address to the instance",
               f"--address={cfg['STATIC_IP_NAME']}" in create_shell, "")
        record("the game rule is UDP",
               f"--allow=udp:{cfg['GAME_PORT']}" in create_shell, "")
        record("no rule opens the game port as TCP",
               f"--allow=tcp:{cfg['GAME_PORT']}" not in create_shell, "")
        record("every firewall rule is scoped to the VM's tag",
               all(f"--target-tags={cfg['NETWORK_TAG']}" in shlex.join(s.argv)
                   for s in create if "firewall-rules" in s.argv), "")
        record("SSH is opened from the configured range only",
               f"--source-ranges={cfg['SSH_SOURCE_RANGES']}" in create_shell, "")
        record("the registry's loopback port is NEVER in a firewall rule",
               f":{cfg['REGISTRY_LOOPBACK_PORT']}" not in create_shell, create_shell[:200])

        push = build_push_steps(cfg, tarball=Path("/tmp/server.tar.gz"),
                                pack_from=REPO_ROOT / "Builds" / "Linux64")
        push_shells = [shlex.join(s.argv) for s in push]
        push_blob = "\n".join(push_shells)
        record("push packs, mkdirs the remote dir, copies, then extracts",
               len(push) == 4 and "tar" == push[0].argv[0]
               and "mkdir -p" in push_shells[1] and "scp" in push_shells[2]
               and "tar -xzf" in push_shells[3], json.dumps([s.description for s in push]))
        record("the remote mkdir happens BEFORE the scp",
               push_blob.index("mkdir -p") < push_blob.index("compute scp"), "")
        record('remote paths use double-quoted "$HOME", never a bare or quoted ~',
               '"$HOME"/tarsiege-stage' in push_blob
               and "'~/" not in push_blob and "~/" not in push_blob, push_blob[:300])
        # SFTP-mode scp does not shell-expand the destination: a "$HOME" that
        # reaches an scp argv creates a literal "$HOME" directory (2026-08-17
        # deploy). ssh --command strings still carry it legitimately.
        scp_argvs = [" ".join(s.argv) for s in push if "scp" in s.argv[2:3] or
                     any(a == "scp" for a in s.argv)]
        record("no scp DESTINATION carries $HOME (SFTP mode does not expand it)",
               scp_argvs and all(
                   "$HOME" not in a.split()[-1] for a in scp_argvs),
               json.dumps(scp_argvs)[:300])
        record("push sets the execute bit", "chmod +x" in push_blob, "")
        record("push excludes the DoNotShip burst folder",
               "_BurstDebugInformation_DoNotShip" in push_shells[0], "")

        install_steps = build_install_steps(cfg, rendered_dir=Path("/tmp/rendered"),
                                            rendered=rendered)
        install_blob = "\n".join(shlex.join(s.argv) for s in install_steps)
        record("install mkdirs the staging dir before copying into it",
               install_blob.index("mkdir -p") < install_blob.index("compute scp"), "")
        record("install clears the staging dir first, so a second run cannot install "
               "last week's units out of a nested scp -r directory",
               "rm -rf" in install_blob
               and install_blob.index("rm -rf") < install_blob.index("compute scp"), "")
        record("install nginx -t's before reloading",
               install_blob.index("nginx -t") < install_blob.index("systemctl reload nginx"), "")
        record("install daemon-reloads before enabling",
               install_blob.index("daemon-reload") < install_blob.index("enable --now tarsiege"), "")
        record("install copies Tools/services up for the registry",
               "Tools/services" in install_blob, "")
        record("install puts the watchdog script, unit and timer on the box",
               "install -m 0755" in install_blob
               and cfg["WATCHDOG_BIN"] in install_blob
               and "tarsiege-watchdog.service" in install_blob
               and "tarsiege-watchdog.timer" in install_blob, "")
        record("install ENABLES the timer -- a timer that is installed and not "
               "enabled is a health check that never runs",
               "enable --now tarsiege-watchdog.timer" in install_blob, "")
        record("install runs the check once, so /health answers something true "
               "immediately instead of 404-ing until the first tick",
               "systemctl start tarsiege-watchdog.service" in install_blob, "")
        record("install makes the health dir world-readable for nginx",
               f"chmod -R a+rX {cfg['HEALTH_DIR']}" in install_blob, "")

        # ------------------------------------------------------- provision hardening
        provision_blob = "\n".join(
            shlex.join(s.argv) for s in build_provision_steps(cfg))
        record("provision DISABLES unattended-upgrades -- the soak-killer: an apt run "
               "that wakes at 3am, takes the CPU and may restart services under a "
               "live match",
               "Unattended-Upgrade::Enabled" in provision_blob
               and "99tarsiege-no-unattended-upgrades" in provision_blob, "")
        record("provision also stops the apt-daily timers, not just the config flag "
               "(the config alone leaves the timers waking the box)",
               "apt-daily.timer" in provision_blob
               and "apt-daily-upgrade.timer" in provision_blob, "")
        record("disabling unattended-upgrades cannot itself fail the provision on a "
               "box that never had it",
               "|| true" in provision_blob, "")
        record("provision creates the health directory the watchdog writes into",
               cfg["HEALTH_DIR"] in provision_blob, "")
        record("provision still says security updates are the operator's job",
               any("apt-get upgrade" in note
                   for step in build_provision_steps(cfg) for note in step.notes), "")

        # -------------------------------------------------------------- health / F7
        health_steps = build_health_steps(cfg)
        health_blob = "\n".join(shlex.join(s.argv) for s in health_steps)
        record("`health` asks the public /health page and needs no SSH or gcloud",
               "health-probe" in health_blob
               and f"http://{cfg['PUBLIC_ADDRESS']}:8080/health" in health_blob
               and "gcloud" not in health_blob, health_blob)
        record("status also reports the watchdog's verdict",
               "/health" in "\n".join(
                   shlex.join(s.argv) for s in build_status_steps(cfg)), "")

        no_addr_cfg = load_config(write_env(
            tmp, GOOD_ENV.replace("REGISTRY_URL=http://203.0.113.10:8080", "")
                         .replace("PUBLIC_ADDRESS=203.0.113.10", "")))
        try:
            health_url(no_addr_cfg)
            record("health refuses to invent an address", False, "accepted")
        except ConfigError as exc:
            record("health refuses to invent an address",
                   "PUBLIC_ADDRESS" in str(exc), str(exc)[:120])

        status_steps = build_status_steps(cfg)
        status_blob = "\n".join(shlex.join(s.argv) for s in status_steps)
        record("status checks systemd, the registry health endpoint and the UDP port",
               "systemctl" in status_blob and "/v1/health" in status_blob
               and "udp-probe" in status_blob, "")
        record("status proves the socket is bound, not just that systemd is happy",
               "ss -ulnp" in status_blob, "")
        record("every status step tolerates failure so you see the whole picture",
               all(s.allow_failure for s in status_steps), "")

        update_steps = build_update_steps(cfg, tarball=Path("/tmp/x.tar.gz"), pack_from=None)
        record("update restarts after pushing, and says so loudly",
               "systemctl restart tarsiege" in shlex.join(update_steps[-1].argv)
               and "REDISTRIBUTE THE CLIENTS" in update_steps[-1].notes[0], "")

        delete_steps = build_delete_steps(cfg, keep_address=False)
        delete_blob = "\n".join(shlex.join(s.argv) for s in delete_steps)
        record("delete removes the instance, the rules and the address",
               "instances delete" in delete_blob and "firewall-rules delete" in delete_blob
               and "addresses delete" in delete_blob, "")
        record("delete --keep-address does not release the IP",
               "addresses delete" not in "\n".join(
                   shlex.join(s.argv) for s in build_delete_steps(cfg, keep_address=True)), "")
        record("delete never prompts (--quiet everywhere)",
               all("--quiet" in s.argv for s in delete_steps
                   if s.argv[2] in ("instances", "firewall-rules")
                   and s.argv[3] == "delete"), "")

        payload, code = execute_steps(build_status_steps(cfg), dry_run=True)
        record("dry-run executes nothing and reports verdict dry-run",
               payload["verdict"] == "dry-run" and code == 0, "")

        # ------------------------------------------------------------- probing
        sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        sock.bind(("127.0.0.1", 0))
        bound_port = sock.getsockname()[1]
        open_result = udp_probe("127.0.0.1", bound_port, timeout=0.5)
        record("UDP probe of a BOUND port is not reported closed",
               open_result["state"] in ("open-or-filtered", "responded"),
               json.dumps(open_result))
        sock.close()
        closed_result = udp_probe("127.0.0.1", bound_port, timeout=0.5)
        record("UDP probe of an UNBOUND port is reported closed or inconclusive, "
               "never as a pass",
               closed_result["state"] in ("closed", "open-or-filtered"),
               json.dumps(closed_result))
        record("a closed probe is a FAILING verdict",
               PROBE_VERDICT["closed"][0] == "fail", "")
        record("an inconclusive probe does not claim a pass",
               PROBE_VERDICT["open-or-filtered"][0] == "inconclusive", "")

        # ------------------------------------------------- /health, against a local
        # stub. Offline: it binds 127.0.0.1 and nothing leaves the machine.
        import http.server
        import threading

        fresh = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
        stale = "2020-01-01T00:00:00Z"
        bodies = {
            "/up": (200, '{"ok": true, "checked_at": "' + fresh + '", "reason": ""}'),
            "/stale": (200, '{"ok": true, "checked_at": "' + stale + '", "reason": ""}'),
            "/down": (503, '{"ok": false, "checked_at": "' + fresh +
                           '", "reason": "the tarsiege service is failed"}'),
        }

        class Stub(http.server.BaseHTTPRequestHandler):
            def do_GET(self):  # noqa: N802
                code, body = bodies.get(self.path, (404, "{}"))
                raw = body.encode()
                self.send_response(code)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(raw)))
                self.end_headers()
                self.wfile.write(raw)

            def log_message(self, *args):
                pass

        httpd = http.server.HTTPServer(("127.0.0.1", 0), Stub)
        stub_port = httpd.server_address[1]
        thread = threading.Thread(target=httpd.serve_forever, daemon=True)
        thread.start()
        try:
            base = f"http://127.0.0.1:{stub_port}"
            up_payload, up_code = health_probe(base + "/up", timeout=5.0)
            record("a fresh 200 /health is a pass",
                   up_code == 0 and up_payload["state"] == "up", json.dumps(up_payload))

            # PLANTED: the one way a health check lies -- a green page nobody has
            # refreshed since the timer died.
            stale_payload, stale_code = health_probe(base + "/stale", timeout=5.0)
            record("a STALE 200 /health is a FAILURE, not a pass",
                   stale_code == 1 and stale_payload["state"] == "stale",
                   json.dumps(stale_payload))

            down_payload, down_code = health_probe(base + "/down", timeout=5.0)
            record("a 503 /health fails and carries the reason through",
                   down_code == 1 and down_payload["state"] == "down"
                   and "failed" in down_payload["meaning"], json.dumps(down_payload))

            missing_payload, missing_code = health_probe(base + "/nope", timeout=5.0)
            record("a 404 /health is a failure too (nginx up, watchdog never ran)",
                   missing_code == 1, json.dumps(missing_payload))
        finally:
            httpd.shutdown()
            httpd.server_close()

        dead_payload, dead_code = health_probe(
            f"http://127.0.0.1:{stub_port}/up", timeout=2.0)
        record("nothing answering at all is a failure named 'no-answer', never a pass",
               dead_code == 1 and dead_payload["state"] == "no-answer",
               json.dumps(dead_payload))

    print(json.dumps({"verdict": "pass" if passed else "fail",
                      "checks": checks,
                      "failed": [c["fixture"] for c in checks if not c["ok"]]}, indent=1))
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
    except (ConfigError, UsageError, TemplateError) as exc:
        print(json.dumps({"verdict": "could-not-run", "reason": str(exc)}, indent=1),
              file=sys.stderr)
        return 2
    print(json.dumps(payload, indent=1))
    return code


if __name__ == "__main__":
    raise SystemExit(main())
