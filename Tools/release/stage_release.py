#!/usr/bin/env python3
"""Build a deterministic, locally attestable G8 server staging bundle.

This command performs no upload, registry push, deployment, signing, or fleet edit. It
validates the candidate against the recorded fleet first, packages the Linux dedicated
server, and writes a manifest that states ``external_deployment_performed: false``.
"""

from __future__ import annotations

import argparse
import gzip
import hashlib
import json
import os
import shutil
import stat
import sys
import tarfile
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path
from typing import Iterable, Sequence

import version_gate as vg


SCHEMA = 1
UNITY_CONTRACT_PREFIXES = (
    "Tarsiege.Tests.Networking.DiscoveryProtocolTests.",
    "Tarsiege.Tests.Networking.IdentityApprovalTests.",
)


class StageError(ValueError):
    pass


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for block in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def server_files(root: Path) -> list[Path]:
    if not root.is_dir():
        raise StageError(f"server root is not a directory: {root}")
    executable = root / "LetGravityWaitServer"
    if not executable.is_file() or not os.access(executable, os.X_OK):
        raise StageError(f"missing executable server: {executable}")
    files: list[Path] = []
    for path in sorted(root.rglob("*"), key=lambda item: item.as_posix()):
        if path.is_symlink():
            raise StageError(f"server bundle may not contain symlinks: {path}")
        if path.is_file():
            files.append(path)
    if not files:
        raise StageError("server bundle contains no files")
    return files


def write_archive(server_root: Path, files: Iterable[Path], output: Path) -> None:
    with output.open("wb") as raw:
        with gzip.GzipFile(filename="", mode="wb", fileobj=raw, mtime=0) as compressed:
            with tarfile.open(fileobj=compressed, mode="w", format=tarfile.PAX_FORMAT) as archive:
                for path in files:
                    relative = path.relative_to(server_root)
                    info = archive.gettarinfo(str(path), arcname=(Path("server") / relative).as_posix())
                    info.uid = 0
                    info.gid = 0
                    info.uname = "root"
                    info.gname = "root"
                    info.mtime = 0
                    info.mode = 0o755 if os.access(path, os.X_OK) else 0o644
                    with path.open("rb") as source:
                        archive.addfile(info, source)


def validate_candidate(candidate_path: Path, fleet_path: Path, project_root: Path) -> vg.Candidate:
    candidate = vg.load_candidate(candidate_path)
    fleet = vg.load_fleet(fleet_path)
    findings = vg.candidate_findings(candidate, fleet, project_root)
    if findings:
        detail = "; ".join(f"{item.code}: {item.message}" for item in findings)
        raise StageError(f"candidate is incompatible with the recorded fleet: {detail}")
    return candidate


def validate_unity_contract_report(path: Path) -> dict[str, int]:
    if not path.is_file():
        raise StageError(f"G1/G2 Unity contract report is missing: {path}")
    try:
        root = ET.parse(path).getroot()
    except (ET.ParseError, OSError) as exc:
        raise StageError(f"cannot read G1/G2 Unity contract report {path}: {exc}") from exc
    counts: dict[str, int] = {}
    cases = list(root.iter("test-case"))
    for prefix in UNITY_CONTRACT_PREFIXES:
        selected = [case for case in cases
                    if str(case.get("fullname", "")).startswith(prefix)]
        if not selected:
            raise StageError(
                f"G1/G2 Unity contract report contains no tests for {prefix[:-1]}")
        failed = [case.get("fullname", "<unnamed>") for case in selected
                  if case.get("result") != "Passed"]
        if failed:
            raise StageError(
                f"G1/G2 Unity contract report is not green for {prefix[:-1]}: "
                + ", ".join(failed))
        counts[prefix[:-1]] = len(selected)
    return counts


def stage(server_root: Path, candidate_path: Path, fleet_path: Path,
          dockerfile: Path, unity_contract_report: Path,
          output: Path, project_root: Path) -> dict:
    output = output.resolve()
    if output.exists():
        raise StageError(f"output already exists; refusing to overwrite: {output}")
    if output == project_root.resolve() or output == Path(output.anchor):
        raise StageError("output may not be the project root or filesystem root")
    if not dockerfile.is_file():
        raise StageError(f"shipping Dockerfile not found: {dockerfile}")

    candidate = validate_candidate(candidate_path, fleet_path, project_root)
    unity_contract_counts = validate_unity_contract_report(unity_contract_report)
    files = server_files(server_root)

    output.parent.mkdir(parents=True, exist_ok=True)
    temporary = Path(tempfile.mkdtemp(prefix=output.name + ".tmp-", dir=output.parent))
    try:
        archive = temporary / "server.tar.gz"
        write_archive(server_root, files, archive)
        shutil.copyfile(dockerfile, temporary / "Dockerfile")
        manifest = {
            "schema": SCHEMA,
            "kind": "g8-local-staging-bundle",
            "external_deployment_performed": False,
            "build_id": candidate.build_id,
            "protocol_version": candidate.protocol_version,
            "surface_fingerprint": candidate.surface_fingerprint,
            "registry_fingerprint": candidate.registry_fingerprint,
            "content_hash": candidate.content_hash,
            "server_file_count": len(files),
            "server_archive": "server.tar.gz",
            "server_archive_sha256": sha256(archive),
            "dockerfile": "Dockerfile",
            "dockerfile_sha256": sha256(temporary / "Dockerfile"),
            "candidate_sha256": sha256(candidate_path),
            "fleet_sha256": sha256(fleet_path),
            "g1_g2_unity_contract_report_sha256": sha256(unity_contract_report),
            "g1_g2_unity_contract_test_counts": unity_contract_counts,
        }
        (temporary / "stage-manifest.json").write_text(
            json.dumps(manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")
        os.replace(temporary, output)
        return manifest
    except Exception:
        shutil.rmtree(temporary, ignore_errors=True)
        raise


def parser() -> argparse.ArgumentParser:
    result = argparse.ArgumentParser(description=__doc__)
    result.add_argument("--server-root", type=Path, required=True)
    result.add_argument("--candidate", type=Path, required=True)
    result.add_argument("--fleet", type=Path, default=vg.DEFAULT_FLEET)
    result.add_argument("--dockerfile", type=Path,
                        default=Path(__file__).with_name("server-image.Dockerfile"))
    result.add_argument("--unity-contract-report", type=Path, required=True)
    result.add_argument("--output", type=Path, required=True)
    result.add_argument("--project-root", type=Path, default=vg.PROJECT_ROOT)
    return result


def main(argv: Sequence[str] | None = None) -> int:
    args = parser().parse_args(argv)
    try:
        manifest = stage(args.server_root, args.candidate, args.fleet,
                         args.dockerfile, args.unity_contract_report,
                         args.output, args.project_root)
    except (StageError, vg.CannotRun, OSError) as exc:
        print(f"release staging unable: {exc}", file=sys.stderr)
        return 2
    print(json.dumps(manifest, sort_keys=True))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
