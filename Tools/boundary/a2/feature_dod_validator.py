#!/usr/bin/env python3
"""Fail-closed validator for the §C14 multiplayer feature record.

Exit status:
  0  table is structurally complete and covers every network prefab
  1  validation findings
  2  an input could not be read or had an unknown schema
"""

from __future__ import annotations

import argparse
import csv
import re
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Iterable, Sequence


FEATURE_HEADER = (
    "feature_key",
    "stable_id",
    "source_path",
    "status",
    "classification",
    "answer_01_authority",
    "answer_02_clock",
    "answer_03_mode",
    "answer_04_state",
    "answer_05_configuration",
    "answer_06_commands",
    "answer_07_randomness",
    "answer_08_lifecycle",
    "answer_09_effects",
    "answer_10_relevance_bandwidth",
    "answer_11_fault_behavior",
    "answer_12_late_join",
    "answer_13_dedicated_server_test",
    "answer_14_telemetry",
    "answer_15_compatibility",
    "local_authoritative_access",
    "server_stripped",
    "local_assets_excluded",
    "local_zero_network",
    "local_static_cleanup",
)

NETWORK_PREFAB_HEADER = (
    "prefab_path", "stable_id", "authority", "simulation", "replication",
    "persistence", "visibility", "lifecycle", "relevance", "note",
)

CONTENT_MANIFEST_HEADER = (
    "stable_id", "kind", "schema_version", "source_path",
)

STATUSES = frozenset({"active", "planned", "retired"})
CLASSIFICATIONS = frozenset({
    "Predicted",
    "Interpolated",
    "Server-only",
    "Deterministic-spawned",
    "Local-only",
})
LOCAL_COLUMNS = FEATURE_HEADER[-5:]
NON_LOCAL_MARKER = "n/a:not-local-only"
FEATURE_KEY_RE = re.compile(r"[a-z][a-z0-9_.:-]*\Z")
STABLE_ID_RE = re.compile(r"[1-9][0-9]*\Z")


class InputError(RuntimeError):
    """The rule cannot run because one of its authorities is unreadable."""


@dataclass(frozen=True)
class Finding:
    code: str
    subject: str
    detail: str


def _read_tsv(path: Path, expected_header: Sequence[str]) -> list[dict[str, str]]:
    try:
        lines = path.read_text(encoding="utf-8").splitlines()
    except (OSError, UnicodeError) as exc:
        raise InputError(f"cannot read {path}: {exc}") from exc

    records: list[list[str]] = []
    for line in lines:
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        try:
            records.append(next(csv.reader([line], delimiter="\t", strict=True)))
        except csv.Error as exc:
            raise InputError(f"{path}: malformed TSV: {exc}") from exc

    if not records:
        raise InputError(f"{path}: empty table")
    if tuple(records[0]) != tuple(expected_header):
        raise InputError(
            f"{path}: header mismatch; expected " + "\t".join(expected_header))

    rows: list[dict[str, str]] = []
    for line_number, values in enumerate(records[1:], start=2):
        if len(values) != len(expected_header):
            raise InputError(
                f"{path}:{line_number}: expected {len(expected_header)} columns, "
                f"found {len(values)}")
        row = {name: value.strip() for name, value in zip(expected_header, values)}
        row["__line__"] = str(line_number)
        rows.append(row)
    return rows


def _inventory(
    network_prefabs: Path, content_manifest: Path,
) -> tuple[dict[int, str], dict[int, str]]:
    network_rows = _read_tsv(network_prefabs, NETWORK_PREFAB_HEADER)
    content_rows = _read_tsv(content_manifest, CONTENT_MANIFEST_HEADER)
    network: dict[int, str] = {}
    all_ids: dict[int, str] = {}

    def add(row: dict[str, str], source_column: str, table: Path) -> int:
        raw = row["stable_id"]
        if not STABLE_ID_RE.fullmatch(raw):
            raise InputError(
                f"{table}:{row['__line__']}: invalid stable_id '{raw}'")
        stable_id = int(raw)
        source = row[source_column]
        if not source:
            raise InputError(
                f"{table}:{row['__line__']}: source path is blank")
        if stable_id in all_ids:
            raise InputError(
                f"stable_id {stable_id} is duplicated by {all_ids[stable_id]} and {source}")
        all_ids[stable_id] = source
        return stable_id

    for row in network_rows:
        stable_id = add(row, "prefab_path", network_prefabs)
        network[stable_id] = row["prefab_path"]
    for row in content_rows:
        add(row, "source_path", content_manifest)
    return network, all_ids


def validate(
    feature_table: Path,
    network_prefabs: Path,
    content_manifest: Path,
) -> list[Finding]:
    rows = _read_tsv(feature_table, FEATURE_HEADER)
    network, known_ids = _inventory(network_prefabs, content_manifest)
    findings: list[Finding] = []
    parsed_ids: list[int | None] = []
    keys: dict[str, int] = {}
    ids: dict[int, int] = {}

    for index, row in enumerate(rows):
        subject = row["feature_key"] or f"line:{row['__line__']}"

        for column in FEATURE_HEADER:
            if row[column] == "":
                findings.append(Finding(
                    "F1-DOD-001", subject, f"blank required column '{column}'"))

        key = row["feature_key"]
        if key and not FEATURE_KEY_RE.fullmatch(key):
            findings.append(Finding(
                "F1-DOD-002", subject,
                "feature_key must match [a-z][a-z0-9_.:-]*"))
        if key:
            if key in keys:
                findings.append(Finding(
                    "F1-DOD-002", subject,
                    f"duplicate feature_key; first declared on data row {keys[key] + 1}"))
            else:
                keys[key] = index

        raw_id = row["stable_id"]
        stable_id: int | None = None
        if raw_id and STABLE_ID_RE.fullmatch(raw_id):
            stable_id = int(raw_id)
            if stable_id not in known_ids:
                findings.append(Finding(
                    "F1-DOD-004", subject,
                    f"stable_id {stable_id} is absent from network-prefabs.tsv and "
                    "content-manifest.tsv"))
            if stable_id in ids:
                findings.append(Finding(
                    "F1-DOD-004", subject,
                    f"duplicate stable_id; first declared on data row {ids[stable_id] + 1}"))
            else:
                ids[stable_id] = index
        elif raw_id:
            findings.append(Finding(
                "F1-DOD-004", subject,
                f"stable_id '{raw_id}' must be a positive decimal integer"))
        parsed_ids.append(stable_id)

        status = row["status"]
        if status and status not in STATUSES:
            findings.append(Finding(
                "F1-DOD-003", subject,
                f"invalid status '{status}'; expected one of {', '.join(sorted(STATUSES))}"))

        classification = row["classification"]
        if classification and classification not in CLASSIFICATIONS:
            findings.append(Finding(
                "F1-DOD-003", subject,
                f"invalid classification '{classification}'; expected one of "
                f"{', '.join(sorted(CLASSIFICATIONS))}"))

        if classification == "Local-only":
            for column in LOCAL_COLUMNS:
                value = row[column]
                if value and (value == NON_LOCAL_MARKER or value.lower().startswith("n/a")):
                    findings.append(Finding(
                        "F1-DOD-005", subject,
                        f"Local-only row must substantively answer '{column}'"))
        elif classification in CLASSIFICATIONS:
            for column in LOCAL_COLUMNS:
                value = row[column]
                if value and value != NON_LOCAL_MARKER:
                    findings.append(Finding(
                        "F1-DOD-005", subject,
                        f"non-local row must set '{column}' to '{NON_LOCAL_MARKER}'"))

    for stable_id, prefab_path in sorted(network.items()):
        matches = [
            row for row, parsed_id in zip(rows, parsed_ids)
            if parsed_id == stable_id
            and row["status"] == "active"
            and row["source_path"] == prefab_path
        ]
        if len(matches) != 1:
            findings.append(Finding(
                "F1-DOD-006", str(stable_id),
                f"network prefab '{prefab_path}' requires exactly one active DoD row "
                f"with the same stable_id and source_path; found {len(matches)}"))

    for row, stable_id in zip(rows, parsed_ids):
        if stable_id in network and row["source_path"] != network[stable_id]:
            findings.append(Finding(
                "F1-DOD-006", row["feature_key"] or str(stable_id),
                f"source_path '{row['source_path']}' does not match registered prefab "
                f"'{network[stable_id]}'"))

    return sorted(findings, key=lambda item: (item.code, item.subject, item.detail))


def _print_findings(findings: Iterable[Finding], output_format: str) -> None:
    for finding in findings:
        if output_format == "tsv":
            print(f"{finding.code}\t{finding.subject}\t{finding.detail}")
        else:
            print(f"{finding.code}: {finding.subject}: {finding.detail}")


def main(argv: Sequence[str] | None = None) -> int:
    here = Path(__file__).resolve().parent
    default_root = here.parents[2]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=default_root)
    parser.add_argument("--feature-table", type=Path)
    parser.add_argument("--network-prefabs", type=Path)
    parser.add_argument("--content-manifest", type=Path)
    parser.add_argument("--format", choices=("text", "tsv"), default="text")
    args = parser.parse_args(argv)

    a2 = args.root / "Tools" / "boundary" / "a2"
    feature_table = args.feature_table or a2 / "feature-dod.tsv"
    network_prefabs = args.network_prefabs or a2 / "network-prefabs.tsv"
    content_manifest = args.content_manifest or a2 / "content-manifest.tsv"

    try:
        findings = validate(feature_table, network_prefabs, content_manifest)
    except InputError as exc:
        marker = "F1-DOD-000\tinput\tRULE COULD NOT RUN: " if args.format == "tsv" else (
            "F1-DOD-000: input: RULE COULD NOT RUN: ")
        print(marker + str(exc), file=sys.stderr)
        return 2

    _print_findings(findings, args.format)
    if findings:
        print(f"feature-dod: {len(findings)} finding(s)", file=sys.stderr)
        return 1
    print(f"feature-dod: OK ({len(_read_tsv(feature_table, FEATURE_HEADER))} rows)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
