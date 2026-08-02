#!/usr/bin/env python3
"""Fail-closed §C8 fleet compatibility and rollback validator (R3).

Exit 0 means the requested check ran and passed. Exit 1 means it ran and found an
incompatibility. Exit 2 means it could not produce a verdict. In particular, example
rows are valid documentation fixtures but can never produce a fleet, matrix, or
rollback verdict.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from dataclasses import asdict, dataclass
from datetime import datetime
from pathlib import Path
from typing import Iterable, Sequence
from urllib.parse import unquote, urlparse


HERE = Path(__file__).resolve().parent
PROJECT_ROOT = HERE.parent.parent
DEFAULT_FLEET = HERE / "fleet-versions.tsv"
DEFAULT_CANDIDATE = HERE / "candidate-version.tsv"

EXIT_OK, EXIT_FINDINGS, EXIT_CANNOT_RUN = 0, 1, 2
CANNOT_RUN_MARKER = "RULE COULD NOT RUN"
NO_VERDICT_MARKER = "NO RELEASE VERDICT"

FLEET_HEADER = (
    "deployment", "role", "build_id", "protocol_version", "surface_fingerprint",
    "registry_fingerprint", "content_hash", "artifact", "rollback_target",
    "recorded_at", "provenance", "note",
)
CANDIDATE_HEADER = (
    "build_id", "protocol_version", "surface_fingerprint", "registry_fingerprint",
    "content_hash", "artifact", "provenance",
)
ROLES = frozenset({"server", "client"})
PROVENANCE = frozenset({"recorded", "example"})
TOKEN_RE = re.compile(r"[A-Za-z0-9][A-Za-z0-9._-]{0,127}\Z")
HEX16_RE = re.compile(r"[0-9a-f]{16}\Z")
HEX64_RE = re.compile(r"[0-9a-f]{64}\Z")


class CannotRun(Exception):
    """The requested check has no trustworthy verdict."""


@dataclass(frozen=True)
class Finding:
    code: str
    subject: str
    message: str

    def render(self) -> str:
        return f"{self.code}\t{self.subject}\t{self.message}"


@dataclass(frozen=True)
class VersionTuple:
    protocol_version: int
    surface_fingerprint: str
    registry_fingerprint: str
    content_hash: str


@dataclass(frozen=True)
class FleetRow:
    deployment: str
    role: str
    build_id: str
    protocol_version: int
    surface_fingerprint: str
    registry_fingerprint: str
    content_hash: str
    artifact: str
    rollback_target: str
    recorded_at: datetime
    provenance: str
    note: str
    line: int

    @property
    def version(self) -> VersionTuple:
        return VersionTuple(self.protocol_version, self.surface_fingerprint,
                            self.registry_fingerprint, self.content_hash)


@dataclass(frozen=True)
class Candidate:
    build_id: str
    protocol_version: int
    surface_fingerprint: str
    registry_fingerprint: str
    content_hash: str
    artifact: str
    provenance: str

    @property
    def version(self) -> VersionTuple:
        return VersionTuple(self.protocol_version, self.surface_fingerprint,
                            self.registry_fingerprint, self.content_hash)


def _tsv(path: Path, header: Sequence[str]) -> list[tuple[dict[str, str], int]]:
    try:
        text = path.read_text(encoding="utf-8")
    except FileNotFoundError as exc:
        raise CannotRun(f"table not found: {path}") from exc
    except (OSError, UnicodeError) as exc:
        raise CannotRun(f"table unreadable as UTF-8: {path}: {exc}") from exc
    rows: list[tuple[dict[str, str], int]] = []
    saw_header = False
    for line, raw in enumerate(text.splitlines(), start=1):
        if not raw.strip() or raw.lstrip().startswith("#"):
            continue
        cells = raw.split("\t")
        if not saw_header:
            if tuple(cells) != tuple(header):
                raise CannotRun(
                    f"{path}:{line}: header drifted; expected {chr(9).join(header)}")
            saw_header = True
            continue
        if len(cells) != len(header):
            raise CannotRun(
                f"{path}:{line}: expected {len(header)} columns, found {len(cells)}")
        if any(cell == "" for cell in cells):
            raise CannotRun(f"{path}:{line}: empty cells are forbidden; use a named sentinel")
        rows.append((dict(zip(header, cells)), line))
    if not saw_header:
        raise CannotRun(f"{path}: no header row")
    if not rows:
        raise CannotRun(f"{path}: header present, no data rows")
    return rows


def _token(value: str, field: str, path: Path, line: int) -> str:
    if not TOKEN_RE.fullmatch(value):
        raise CannotRun(f"{path}:{line}: invalid {field} token '{value}'")
    return value


def _protocol(value: str, path: Path, line: int) -> int:
    if not value.isascii() or not value.isdecimal():
        raise CannotRun(f"{path}:{line}: protocol_version is not an integer: {value}")
    number = int(value)
    if not 1 <= number <= 65535:
        raise CannotRun(f"{path}:{line}: protocol_version outside ushort range: {number}")
    return number


def _timestamp(value: str, path: Path, line: int) -> datetime:
    if not value.endswith("Z"):
        raise CannotRun(f"{path}:{line}: recorded_at must be UTC with a Z suffix")
    try:
        return datetime.fromisoformat(value[:-1] + "+00:00")
    except ValueError as exc:
        raise CannotRun(f"{path}:{line}: invalid recorded_at: {value}") from exc


def load_fleet(path: Path) -> list[FleetRow]:
    out: list[FleetRow] = []
    keys: set[tuple[str, str]] = set()
    build_versions: dict[str, VersionTuple] = {}
    for raw, line in _tsv(path, FLEET_HEADER):
        deployment = _token(raw["deployment"], "deployment", path, line)
        role = raw["role"]
        if role not in ROLES:
            raise CannotRun(f"{path}:{line}: role must be server or client, got {role}")
        build_id = _token(raw["build_id"], "build_id", path, line)
        key = (deployment, role)
        if key in keys:
            raise CannotRun(f"{path}:{line}: duplicate deployment/role: {deployment}/{role}")
        keys.add(key)
        surface = raw["surface_fingerprint"]
        registry = raw["registry_fingerprint"]
        if not HEX16_RE.fullmatch(surface) or not HEX16_RE.fullmatch(registry):
            raise CannotRun(f"{path}:{line}: schema fingerprints must be 16 lowercase hex")
        provenance = raw["provenance"]
        if provenance not in PROVENANCE:
            raise CannotRun(f"{path}:{line}: provenance must be recorded or example")
        content = raw["content_hash"]
        if content == "not-recorded":
            if provenance != "example":
                raise CannotRun(f"{path}:{line}: recorded row may not use not-recorded")
        elif not HEX64_RE.fullmatch(content):
            raise CannotRun(f"{path}:{line}: content_hash must be 64 lowercase hex")
        rollback = raw["rollback_target"]
        if rollback != "none":
            _token(rollback, "rollback_target", path, line)
        row = FleetRow(
            deployment=deployment, role=role, build_id=build_id,
            protocol_version=_protocol(raw["protocol_version"], path, line),
            surface_fingerprint=surface, registry_fingerprint=registry,
            content_hash=content, artifact=raw["artifact"], rollback_target=rollback,
            recorded_at=_timestamp(raw["recorded_at"], path, line),
            provenance=provenance, note=raw["note"], line=line)
        prior = build_versions.get(build_id)
        if prior is not None and prior != row.version:
            raise CannotRun(f"{path}:{line}: build_id {build_id} has inconsistent version data")
        build_versions[build_id] = row.version
        out.append(row)
    return out


def load_candidate(path: Path) -> Candidate:
    rows = _tsv(path, CANDIDATE_HEADER)
    if len(rows) != 1:
        raise CannotRun(f"{path}: candidate table must contain exactly one row")
    raw, line = rows[0]
    if raw["provenance"] != "recorded":
        raise CannotRun(f"{path}:{line}: candidate provenance must be recorded")
    if not HEX16_RE.fullmatch(raw["surface_fingerprint"]):
        raise CannotRun(f"{path}:{line}: surface_fingerprint must be 16 lowercase hex")
    if not HEX16_RE.fullmatch(raw["registry_fingerprint"]):
        raise CannotRun(f"{path}:{line}: registry_fingerprint must be 16 lowercase hex")
    if not HEX64_RE.fullmatch(raw["content_hash"]):
        raise CannotRun(f"{path}:{line}: content_hash must be 64 lowercase hex")
    return Candidate(
        build_id=_token(raw["build_id"], "build_id", path, line),
        protocol_version=_protocol(raw["protocol_version"], path, line),
        surface_fingerprint=raw["surface_fingerprint"],
        registry_fingerprint=raw["registry_fingerprint"],
        content_hash=raw["content_hash"], artifact=raw["artifact"],
        provenance=raw["provenance"])


def recorded(rows: Sequence[FleetRow]) -> list[FleetRow]:
    examples = [row for row in rows if row.provenance == "example"]
    if examples:
        names = ", ".join(f"{r.deployment}/{r.role}" for r in examples)
        raise CannotRun(
            f"{NO_VERDICT_MARKER}: consulted fleet contains example rows: {names}")
    if not rows:
        raise CannotRun(f"{NO_VERDICT_MARKER}: fleet contains no recorded rows")
    return list(rows)


def artifact_path(value: str, root: Path) -> Path:
    parsed = urlparse(value)
    if parsed.scheme == "file":
        if parsed.netloc not in ("", "localhost"):
            raise CannotRun(f"remote file URI is not locally verifiable: {value}")
        return Path(unquote(parsed.path))
    if parsed.scheme:
        raise CannotRun(
            f"artifact reachability for scheme '{parsed.scheme}' needs external authority: {value}")
    path = Path(value)
    return path if path.is_absolute() else root / path


def require_artifact(value: str, root: Path, subject: str) -> None:
    path = artifact_path(value, root)
    if not path.is_file():
        raise CannotRun(f"{subject}: artifact is not a locally readable file: {path}")


def candidate_findings(candidate: Candidate, fleet: Sequence[FleetRow], root: Path) -> list[Finding]:
    rows = recorded(fleet)
    require_artifact(candidate.artifact, root, candidate.build_id)
    out: list[Finding] = []
    for row in rows:
        if candidate.version == row.version:
            continue
        changed = [name for name in VersionTuple.__dataclass_fields__
                   if getattr(candidate.version, name) != getattr(row.version, name)]
        out.append(Finding(
            "R3-001", f"{row.deployment}/{row.role}",
            f"candidate {candidate.build_id} is incompatible: {', '.join(changed)} differ"))
    for row in rows:
        if row.build_id == candidate.build_id and row.version != candidate.version:
            out.append(Finding("R3-002", candidate.build_id,
                               "build_id already exists with different version data"))
    return out


def compatibility_matrix(fleet: Sequence[FleetRow]) -> list[dict[str, str]]:
    rows = recorded(fleet)
    clients = [row for row in rows if row.role == "client"]
    servers = [row for row in rows if row.role == "server"]
    if not clients or not servers:
        raise CannotRun(f"{NO_VERDICT_MARKER}: matrix needs recorded client and server rows")
    cells: list[dict[str, str]] = []
    for client in clients:
        for server in servers:
            mismatches = [name for name in VersionTuple.__dataclass_fields__
                          if getattr(client.version, name) != getattr(server.version, name)]
            cells.append({
                "client": client.build_id, "server": server.build_id,
                "decision": "allow" if not mismatches else "reject",
                "reason": "exact §C8 tuple" if not mismatches else ",".join(mismatches),
            })
    return cells


def rollback_findings(fleet: Sequence[FleetRow], root: Path) -> list[Finding]:
    rows = recorded(fleet)
    by_role_build: dict[tuple[str, str], FleetRow] = {}
    out: list[Finding] = []
    for row in rows:
        key = (row.role, row.build_id)
        if key in by_role_build:
            out.append(Finding("R3-003", row.build_id,
                               f"build_id is ambiguous within role {row.role}"))
        else:
            by_role_build[key] = row
        require_artifact(row.artifact, root, f"{row.deployment}/{row.role}")
    for start in rows:
        seen: set[str] = set()
        current = start
        while current.rollback_target != "none":
            if current.build_id in seen:
                out.append(Finding("R3-004", start.build_id, "rollback chain contains a cycle"))
                break
            seen.add(current.build_id)
            target = by_role_build.get((current.role, current.rollback_target))
            if target is None:
                out.append(Finding(
                    "R3-005", start.build_id,
                    f"rollback target {current.rollback_target} does not resolve for role {current.role}"))
                break
            if target.version != current.version:
                out.append(Finding(
                    "R3-006", start.build_id,
                    f"rollback hop {current.build_id}->{target.build_id} crosses the §C8 tuple"))
            if target.recorded_at > current.recorded_at:
                out.append(Finding(
                    "R3-007", start.build_id,
                    f"rollback target {target.build_id} was recorded after {current.build_id}"))
            current = target
    return out


def _render_findings(findings: Iterable[Finding], fmt: str) -> None:
    items = list(findings)
    if fmt == "json":
        print(json.dumps([asdict(item) for item in items], indent=2, sort_keys=True))
    else:
        for item in items:
            print(item.render())


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--fleet", type=Path, default=DEFAULT_FLEET)
    parser.add_argument("--root", type=Path, default=PROJECT_ROOT)
    parser.add_argument("--format", choices=("text", "tsv", "json"), default="text")
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--validate", action="store_true")
    modes.add_argument("--candidate", type=Path)
    modes.add_argument("--matrix", action="store_true")
    modes.add_argument("--rollback", action="store_true")
    args = parser.parse_args(argv)
    try:
        fleet = load_fleet(args.fleet)
        if args.validate:
            counts = {p: sum(row.provenance == p for row in fleet) for p in PROVENANCE}
            print(f"fleet table shape valid — {len(fleet)} row(s); "
                  f"recorded={counts['recorded']}; example={counts['example']}")
            print(f"{NO_VERDICT_MARKER}: validation checks table shape only")
            return EXIT_OK
        if args.matrix:
            cells = compatibility_matrix(fleet)
            if args.format == "json":
                print(json.dumps(cells, indent=2, sort_keys=True))
            else:
                print("client\tserver\tdecision\treason")
                for cell in cells:
                    print("\t".join(cell[key] for key in ("client", "server", "decision", "reason")))
                print(f"matrix complete — {len(cells)} declared cell(s); not a ship verdict")
            return EXIT_OK
        if args.rollback:
            findings = rollback_findings(fleet, args.root)
        else:
            candidate = load_candidate(args.candidate or DEFAULT_CANDIDATE)
            findings = candidate_findings(candidate, fleet, args.root)
        _render_findings(findings, args.format)
        if findings:
            return EXIT_FINDINGS
        if args.format != "json":
            print("OK — requested §C8 compatibility check ran and passed")
        return EXIT_OK
    except CannotRun as exc:
        print(f"{CANNOT_RUN_MARKER}: {exc}", file=sys.stderr)
        return EXIT_CANNOT_RUN


if __name__ == "__main__":
    sys.exit(main())
