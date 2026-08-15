#!/usr/bin/env python3
"""Verify Unity's dedicated-server BuildReport and emitted artifact inventory.

Exit codes follow the release-gate convention:
  0  complete report and no forbidden URP/audio payload
  1  complete report proves forbidden payload is present
  2  unavailable, stale, malformed, or non-server evidence
"""

from __future__ import annotations

import argparse
import os
from pathlib import Path
import sys


SCHEMA = "tarsiege.server-build-report.v1"
DEFAULT_REPORT = Path("Builds/Logs/linux-server-buildreport.tsv")
REQUIRED_SUMMARY = {
    "result",
    "platform",
    "subtarget",
    "output_path",
    "build_guid",
    "started_utc",
    "ended_utc",
    "total_errors",
    "total_warnings",
    "total_size_bytes",
}
FORBIDDEN_FILE_PREFIXES = (
    "unity.renderpipeline.universal.",
    "unity.renderpipelines.universal.",
)
FORBIDDEN_FILE_NAMES = {
    "unityengine.audiomodule.dll",
    "unityengine.dspgraphmodule.dll",
    "unityengine.unitywebrequestaudiomodule.dll",
}
EXPECTED_PRUNED_CLOSURE = {
    "Unity.Cinemachine.dll",
    "Unity.RenderPipeline.Universal.ShaderLibrary.dll",
    "Unity.RenderPipelines.Universal.2D.Runtime.dll",
    "Unity.RenderPipelines.Universal.Runtime.dll",
    "UnityEngine.dll",
    "UnityEngine.AudioModule.dll",
    "UnityEngine.VideoModule.dll",
}
EXPECTED_DELETED_CLOSURE = EXPECTED_PRUNED_CLOSURE - {"UnityEngine.dll"}


class EvidenceError(Exception):
    pass


def unescape(value: str) -> str:
    out: list[str] = []
    index = 0
    while index < len(value):
        char = value[index]
        if char != "\\":
            out.append(char)
            index += 1
            continue
        index += 1
        if index == len(value):
            raise EvidenceError("cell ends with an incomplete escape")
        escaped = value[index]
        mapping = {"\\": "\\", "t": "\t", "r": "\r", "n": "\n"}
        if escaped not in mapping:
            raise EvidenceError(f"unknown cell escape: \\{escaped}")
        out.append(mapping[escaped])
        index += 1
    return "".join(out)


def parse_report(path: Path) -> dict[str, object]:
    if not path.is_file():
        raise EvidenceError(f"report does not exist: {path}")

    summary: dict[str, str] = {}
    modules: list[str] = []
    build_files: list[tuple[str, int, str]] = []
    emitted_pruned_files: list[tuple[str, int, str]] = []
    pruned_files: list[tuple[str, str]] = []
    retained_closure_files: list[tuple[str, str]] = []
    artifacts: list[tuple[int, str]] = []
    schema_seen = False

    for number, raw in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        if not raw:
            continue
        cells = raw.split("\t")
        kind = cells[0]
        try:
            if kind == "schema" and len(cells) == 2:
                if schema_seen:
                    raise EvidenceError("duplicate schema row")
                schema_seen = True
                if unescape(cells[1]) != SCHEMA:
                    raise EvidenceError(f"unsupported schema: {cells[1]}")
            elif kind == "summary" and len(cells) == 3:
                key = unescape(cells[1])
                if key in summary:
                    raise EvidenceError(f"duplicate summary key: {key}")
                summary[key] = unescape(cells[2])
            elif kind == "module" and len(cells) == 2:
                modules.append(unescape(cells[1]))
            elif kind == "module_reason" and len(cells) == 3:
                unescape(cells[1])
                unescape(cells[2])
            elif kind == "build_file" and len(cells) == 4:
                build_files.append(
                    (unescape(cells[1]), int(cells[2]), unescape(cells[3])))
            elif kind == "emitted_pruned_build_file" and len(cells) == 4:
                emitted_pruned_files.append(
                    (unescape(cells[1]), int(cells[2]), unescape(cells[3])))
            elif kind == "pruned_managed_file" and len(cells) == 3:
                pruned_files.append((unescape(cells[1]), unescape(cells[2])))
            elif kind == "retained_closure_file" and len(cells) == 3:
                retained_closure_files.append(
                    (unescape(cells[1]), unescape(cells[2])))
            elif kind == "missing_build_file" and len(cells) == 4:
                raise EvidenceError(
                    f"BuildReport file disappeared without prune provenance: {raw}")
            elif kind == "artifact" and len(cells) == 3:
                artifacts.append((int(cells[1]), unescape(cells[2])))
            else:
                raise EvidenceError(f"unknown row shape: {raw}")
        except ValueError as error:
            if isinstance(error, EvidenceError):
                raise EvidenceError(f"line {number}: {error}") from error
            raise EvidenceError(f"line {number}: invalid integer") from error

    if not schema_seen:
        raise EvidenceError("schema row is missing")
    missing = sorted(REQUIRED_SUMMARY - summary.keys())
    extra = sorted(summary.keys() - REQUIRED_SUMMARY)
    if missing or extra:
        raise EvidenceError(f"summary keys mismatch; missing={missing}, extra={extra}")
    if summary["result"] != "Succeeded":
        raise EvidenceError(f"build result is {summary['result']}, not Succeeded")
    if summary["platform"] != "StandaloneLinux64":
        raise EvidenceError(f"platform is {summary['platform']}, not StandaloneLinux64")
    if summary["subtarget"] != "Server":
        raise EvidenceError(f"subtarget is {summary['subtarget']}, not Server")
    try:
        if int(summary["total_errors"]) != 0:
            raise EvidenceError("successful report records build errors")
        if int(summary["total_size_bytes"]) <= 0:
            raise EvidenceError("total build size is not positive")
        int(summary["total_warnings"])
    except ValueError as error:
        raise EvidenceError("summary count/size is not an integer") from error
    if not build_files:
        raise EvidenceError("BuildReport.GetFiles() inventory is empty")
    if not artifacts:
        raise EvidenceError("post-build artifact inventory is empty")

    if emitted_pruned_files or pruned_files or retained_closure_files:
        emitted_paths = {path for _, _, path in emitted_pruned_files}
        pruned_paths = {path for _, path in pruned_files}
        emitted_names = {Path(path).name for path in emitted_paths}
        pruned_names = {Path(path).name for path in pruned_paths}
        if len(emitted_paths) != len(emitted_pruned_files):
            raise EvidenceError("duplicate emitted-pruned BuildReport path")
        if len(pruned_paths) != len(pruned_files):
            raise EvidenceError("duplicate pruned managed path")
        if emitted_paths != pruned_paths:
            raise EvidenceError("emitted/pruned managed provenance paths differ")
        retained_names = {Path(path).name for _, path in retained_closure_files}
        if emitted_names != EXPECTED_DELETED_CLOSURE or \
                pruned_names != EXPECTED_DELETED_CLOSURE:
            raise EvidenceError(
                "managed prune provenance is not the exact six deleted assemblies")
        if retained_names != {"UnityEngine.dll"} or len(retained_closure_files) != 1:
            raise EvidenceError(
                "managed closure lacks its one mandatory compatibility facade")
        if emitted_names | retained_names != EXPECTED_PRUNED_CLOSURE:
            raise EvidenceError("managed provenance is not the exact seven-name closure")
        if any(reason != "unreachable_closed_component" for reason, _ in pruned_files):
            raise EvidenceError("unknown managed prune reason")
        if any(size <= 0 for _, size, _ in emitted_pruned_files):
            raise EvidenceError("emitted-pruned managed size is not positive")
        if retained_closure_files[0][0] != "compatibility_facade":
            raise EvidenceError("unknown retained managed-closure reason")

    return {
        "summary": summary,
        "modules": modules,
        "build_files": build_files,
        "emitted_pruned_files": emitted_pruned_files,
        "pruned_files": pruned_files,
        "retained_closure_files": retained_closure_files,
        "artifacts": artifacts,
    }


def forbidden_file(path: str) -> bool:
    name = Path(path).name.casefold()
    return name in FORBIDDEN_FILE_NAMES or name.startswith(FORBIDDEN_FILE_PREFIXES)


def verify(report_path: Path) -> tuple[dict[str, object], list[str]]:
    parsed = parse_report(report_path)
    summary = parsed["summary"]
    assert isinstance(summary, dict)
    output_path = Path(str(summary["output_path"]))
    if not output_path.is_absolute():
        raise EvidenceError("summary output_path is not absolute")
    if not output_path.is_file():
        raise EvidenceError(f"server executable is missing: {output_path}")

    output_root = output_path.parent
    report_mtime_ns = report_path.stat().st_mtime_ns
    listed_artifacts: dict[str, int] = {}
    for size, relative in parsed["artifacts"]:
        assert isinstance(size, int) and isinstance(relative, str)
        candidate = (output_root / relative).resolve()
        try:
            candidate.relative_to(output_root.resolve())
        except ValueError as error:
            raise EvidenceError(f"artifact escapes output root: {relative}") from error
        if relative in listed_artifacts:
            raise EvidenceError(f"duplicate artifact row: {relative}")
        listed_artifacts[relative] = size
        if not candidate.is_file():
            raise EvidenceError(f"reported artifact is missing: {relative}")
        stat = candidate.stat()
        if stat.st_size != size:
            raise EvidenceError(f"reported artifact size moved: {relative}")
        if stat.st_mtime_ns > report_mtime_ns:
            raise EvidenceError(f"artifact is newer than its BuildReport: {relative}")

    executable_relative = output_path.relative_to(output_root).as_posix()
    if executable_relative not in listed_artifacts:
        raise EvidenceError("server executable is absent from artifact inventory")

    findings: set[str] = set()
    for module in parsed["modules"]:
        assert isinstance(module, str)
        folded = module.casefold()
        if "audio" in folded or "universal" in folded or "urp" in folded:
            findings.add(f"module: {module}")
    for _, _, path in parsed["build_files"]:
        assert isinstance(path, str)
        if forbidden_file(path):
            findings.add(f"build file: {path}")
    for relative in listed_artifacts:
        if forbidden_file(relative):
            findings.add(f"artifact: {relative}")

    # Independently inspect the live tree so an incomplete producer inventory cannot pass.
    for path in output_root.rglob("*"):
        if path.is_file() and forbidden_file(path.name):
            findings.add(f"live artifact: {path.relative_to(output_root).as_posix()}")

    return parsed, sorted(findings)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--report", type=Path, default=DEFAULT_REPORT)
    args = parser.parse_args(argv)
    report_path = args.report.resolve()
    print("§C1 dedicated-server stripping — Unity BuildReport")
    print(f"  report: {report_path}")
    try:
        parsed, findings = verify(report_path)
    except (OSError, EvidenceError) as error:
        print(f"  UNAVAILABLE — {error}", file=sys.stderr)
        return 2

    summary = parsed["summary"]
    assert isinstance(summary, dict)
    print(f"  build:  {summary['build_guid']}")
    print(f"  output: {summary['output_path']}")
    print(f"  modules recorded:   {len(parsed['modules'])}")
    print(f"  build files:        {len(parsed['build_files'])}")
    print(f"  emitted then pruned:{len(parsed['emitted_pruned_files']):4d}")
    print(f"  retained facade:    {len(parsed['retained_closure_files']):4d}")
    print(f"  artifact files:     {len(parsed['artifacts'])}")
    if findings:
        print(f"  forbidden payload:  {len(findings)}")
        for finding in findings:
            print(f"    {finding}")
        print("  FAIL — the dedicated-server build retained URP/audio payload")
        return 1

    print("  PASS — BuildReport and live artifact contain no URP/audio payload")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
