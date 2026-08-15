#!/usr/bin/env python3
"""Bind the current dedicated-server payload debt to exact code/package roots.

Exit codes:
  0  the fresh BuildReport contains exactly the attributed payload set and every root resolves
  1  the payload set or a root receipt drifted
  2  the BuildReport is unavailable/malformed/stale
"""

from __future__ import annotations

import argparse
import csv
from datetime import datetime, timezone
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import sys


EXPECTED_COLUMNS = (
    "payload",
    "freeze_state",
    "root_kind",
    "owner",
    "path",
    "needle",
    "dependency_chain",
)
EXPECTED_PAYLOADS = {
    "Unity.RenderPipeline.Universal.ShaderLibrary.dll",
    "Unity.RenderPipelines.Universal.2D.Runtime.dll",
    "Unity.RenderPipelines.Universal.Runtime.dll",
    "UnityEngine.AudioModule.dll",
}
VALID_FREEZE_STATES = {"pinned", "unpinned", "package"}
VALID_ROOT_KINDS = {"source", "asmdef", "package_asmdef"}


class ReceiptError(Exception):
    pass


def load_build_report_module(script: Path):
    spec = importlib.util.spec_from_file_location("parse_build_report", script)
    if spec is None or spec.loader is None:
        raise ReceiptError(f"cannot import BuildReport parser: {script}")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def resolve_root(project_root: Path, recorded: str) -> Path:
    if not recorded.startswith("package:"):
        return project_root / recorded

    package_path = recorded.removeprefix("package:")
    package, separator, relative = package_path.partition("/")
    if not separator or not package or not relative:
        raise ReceiptError(f"invalid package root: {recorded}")
    candidates = sorted(
        (project_root / "Library/PackageCache").glob(f"{package}@*/{relative}"))
    if len(candidates) != 1:
        raise ReceiptError(
            f"package root must resolve exactly once: {recorded} ({len(candidates)} matches)")
    return candidates[0]


def load_receipt(path: Path) -> list[dict[str, str]]:
    if not path.is_file():
        raise ReceiptError(f"attribution receipt does not exist: {path}")
    with path.open(encoding="utf-8", newline="") as stream:
        reader = csv.DictReader(stream, delimiter="\t")
        if tuple(reader.fieldnames or ()) != EXPECTED_COLUMNS:
            raise ReceiptError("attribution header does not match the schema")
        rows = list(reader)
    if any(not all(row.get(column, "") for column in EXPECTED_COLUMNS) for row in rows):
        raise ReceiptError("attribution receipt has a blank cell")
    keys = [tuple(row[column] for column in EXPECTED_COLUMNS) for row in rows]
    if len(keys) != len(set(keys)):
        raise ReceiptError("attribution receipt has a duplicate row")
    return rows


def validate_roots(project_root: Path, rows: list[dict[str, str]]) -> None:
    if not rows:
        return
    payloads = {row["payload"] for row in rows}
    if payloads != EXPECTED_PAYLOADS:
        raise ReceiptError(
            f"receipt payload set drifted: expected={sorted(EXPECTED_PAYLOADS)}, "
            f"actual={sorted(payloads)}")

    pin_text = (project_root / "Tools/session/apply-v11-history.sh").read_text(
        encoding="utf-8")
    for payload in sorted(payloads):
        states = {row["freeze_state"] for row in rows if row["payload"] == payload}
        if "unpinned" not in states:
            raise ReceiptError(f"{payload} lacks a live project-owned attribution")

    for row in rows:
        if row["freeze_state"] not in VALID_FREEZE_STATES:
            raise ReceiptError(f"invalid freeze state: {row['freeze_state']}")
        if row["root_kind"] not in VALID_ROOT_KINDS:
            raise ReceiptError(f"invalid root kind: {row['root_kind']}")
        if (row["freeze_state"] == "package") != (row["root_kind"] == "package_asmdef"):
            raise ReceiptError("package attribution must use package_asmdef, and only it")

        resolved = resolve_root(project_root, row["path"])
        if not resolved.is_file():
            raise ReceiptError(f"attributed root is missing: {row['path']}")
        if row["needle"] not in resolved.read_text(encoding="utf-8"):
            raise ReceiptError(
                f"root needle is absent: {row['path']} :: {row['needle']}")
        if row["freeze_state"] == "pinned" and row["path"] not in pin_text:
            raise ReceiptError(f"pinned root is not governed by v11 freeze: {row['path']}")


def report_payloads(parsed: dict[str, object], parser_module) -> set[str]:
    payloads: set[str] = set()
    for _, _, path in parsed["build_files"]:
        if parser_module.forbidden_file(path):
            payloads.add(Path(path).name)
    for _, path in parsed["artifacts"]:
        if parser_module.forbidden_file(path):
            payloads.add(Path(path).name)
    return payloads


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def write_evidence(path: Path, report: Path, attribution: Path,
                   parsed: dict[str, object], payloads: set[str], root_rows: int) -> None:
    summary = parsed["summary"]
    evidence = {
        "gate_id": "strip.payload-roots",
        "outcome": "pass",
        "meaning": ("remaining-debt-attributed-not-strip-clean" if payloads
                    else "no-remaining-payload-debt"),
        "runner": "Tools/release/validate-server-payload-roots.py",
        "recorded_at": datetime.now(timezone.utc).isoformat().replace("+00:00", "Z"),
        "build_guid": summary["build_guid"],
        "payloads": sorted(payloads),
        "root_rows": root_rows,
        "report": {
            "path": "Builds/Logs/linux-server-buildreport.tsv",
            "sha256": sha256_file(report),
        },
        "attribution": {
            "path": "Tools/release/server-payload-roots.tsv",
            "sha256": sha256_file(attribution),
        },
    }
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + ".tmp")
    temporary.write_text(json.dumps(evidence, indent=2) + "\n", encoding="utf-8")
    os.replace(temporary, path)


def main(argv: list[str] | None = None) -> int:
    default_root = Path(__file__).resolve().parents[2]
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", type=Path, default=default_root)
    parser.add_argument("--report", type=Path)
    parser.add_argument("--attribution", type=Path)
    parser.add_argument("--evidence", type=Path)
    args = parser.parse_args(argv)

    root = args.root.resolve()
    report = (args.report or root / "Builds/Logs/linux-server-buildreport.tsv").resolve()
    attribution = (
        args.attribution or root / "Tools/release/server-payload-roots.tsv").resolve()
    parser_module = load_build_report_module(root / "Tools/release/parse-build-report.py")

    print("§C1 dedicated-server payload root attribution")
    print(f"  report:       {report}")
    print(f"  attribution:  {attribution}")
    try:
        parsed, findings = parser_module.verify(report)
    except (OSError, parser_module.EvidenceError) as error:
        print(f"  UNAVAILABLE — {error}", file=sys.stderr)
        return 2

    try:
        actual = report_payloads(parsed, parser_module)
        rows = load_receipt(attribution)
        recorded = {row["payload"] for row in rows}
        if actual != recorded:
            raise ReceiptError(
                f"BuildReport payload set differs from receipt: "
                f"report={sorted(actual)}, receipt={sorted(recorded)}")
        if actual:
            validate_roots(root, rows)
            if not findings:
                raise ReceiptError(
                    "BuildReport records payload debt without forbidden findings")
        elif findings:
            raise ReceiptError("BuildReport findings exist without attributed payloads")
    except (OSError, ReceiptError) as error:
        print(f"  FAIL — {error}", file=sys.stderr)
        return 1

    summary = parsed["summary"]
    print(f"  build:        {summary['build_guid']}")
    print(f"  payloads:     {len(actual)}")
    print(f"  root rows:    {len(rows)}")
    if args.evidence is not None:
        evidence = args.evidence.resolve()
        write_evidence(evidence, report, attribution, parsed, actual, len(rows))
        print(f"  evidence:     {evidence}")
    if actual:
        print("  PASS — every remaining payload has live project-owned roots")
    else:
        print("  PASS — no forbidden payload remains; attribution receipt is empty")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
