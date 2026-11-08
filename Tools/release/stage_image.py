#!/usr/bin/env python3
"""Build and verify the local G8 server image from one attested candidate."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import subprocess
import tarfile
import tempfile
from datetime import datetime, timezone
from pathlib import Path
from typing import Sequence

import stage_release as stage_lib


HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
LABELS = {
    "org.opencontainers.image.version": "build_id",
    "io.tarsiege.protocol-version": "protocol_version",
    "io.tarsiege.surface-fingerprint": "surface_fingerprint",
    "io.tarsiege.registry-fingerprint": "registry_fingerprint",
    "io.tarsiege.content-hash": "content_hash",
}


class CannotRun(Exception):
    pass


class ImageFinding(Exception):
    pass


def digest(path: Path) -> str:
    result = hashlib.sha256()
    with path.open("rb") as handle:
        for block in iter(lambda: handle.read(1024 * 1024), b""):
            result.update(block)
    return result.hexdigest()


def load_json(path: Path) -> dict:
    try:
        value = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, UnicodeError, json.JSONDecodeError) as exc:
        raise CannotRun(f"cannot read JSON {path}: {exc}") from exc
    if not isinstance(value, dict):
        raise CannotRun(f"JSON root is not an object: {path}")
    return value


def validate_strip_receipts(buildreport_path: Path, elf_path: Path,
                            server_root: Path, candidate_path: Path) -> tuple[str, dict]:
    buildreport = load_json(buildreport_path)
    elf = load_json(elf_path)
    for gate_id, receipt in (("strip.buildreport", buildreport), ("strip.elf", elf)):
        if receipt.get("gate_id") != gate_id or receipt.get("outcome") != "pass":
            raise CannotRun(f"{gate_id} receipt is not a pass")
    build_guid = buildreport.get("build_guid")
    if not isinstance(build_guid, str) or not build_guid or elf.get("build_guid") != build_guid:
        raise CannotRun("strip receipts do not bind the same build GUID")
    if buildreport.get("managed_closure", {}).get("forbidden_live_artifacts") != 0:
        raise CannotRun("managed BuildReport receipt does not prove zero forbidden payload")
    if elf.get("execution", {}).get("forbidden_library_findings") != 0:
        raise CannotRun("ELF receipt does not prove zero forbidden dependency")

    server = server_root / "LetGravityWaitServer"
    if not server.is_file():
        raise CannotRun(f"server executable is missing: {server}")
    actual_server_sha = digest(server)
    build_server_sha = buildreport.get("inputs", {}).get("server", {}).get("sha256")
    elf_server_sha = elf.get("binary", {}).get("sha256")
    if actual_server_sha != build_server_sha or actual_server_sha != elf_server_sha:
        raise CannotRun("server bytes do not match both strip receipts")

    try:
        candidate = stage_lib.vg.load_candidate(candidate_path)
    except stage_lib.vg.CannotRun as exc:
        raise CannotRun(str(exc)) from exc
    if candidate.build_id != build_guid:
        raise CannotRun(
            f"candidate build_id {candidate.build_id} does not match strip GUID {build_guid}")
    return build_guid, {
        "buildreport": {"path": str(buildreport_path), "sha256": digest(buildreport_path)},
        "elf": {"path": str(elf_path), "sha256": digest(elf_path)},
        "server": {"path": str(server), "sha256": actual_server_sha},
    }


def extract_server_archive(stage_root: Path) -> None:
    archive_path = stage_root / "server.tar.gz"
    try:
        with tarfile.open(archive_path, "r:gz") as archive:
            for member in archive.getmembers():
                parts = Path(member.name).parts
                if (not parts or parts[0] != "server" or ".." in parts
                        or member.issym() or member.islnk()):
                    raise CannotRun(f"unsafe staged archive member: {member.name}")
            archive.extractall(stage_root, filter="data")
    except (OSError, tarfile.TarError) as exc:
        raise CannotRun(f"cannot extract staged server archive: {exc}") from exc


def run(command: list[str], cwd: Path) -> subprocess.CompletedProcess[str]:
    try:
        return subprocess.run(command, cwd=cwd, check=False, capture_output=True, text=True)
    except OSError as exc:
        raise CannotRun(f"cannot execute {command[0]}: {exc}") from exc


def build_and_verify(stage_root: Path, manifest: dict, tag: str,
                     docker: str) -> tuple[str, dict[str, str]]:
    extract_server_archive(stage_root)
    command = [docker, "build", "--file", str(stage_root / "Dockerfile")]
    for label_key, manifest_key in LABELS.items():
        command.extend(("--build-arg", f"{manifest_key.upper()}={manifest[manifest_key]}"))
    command.extend(("--tag", tag, str(stage_root)))
    built = run(command, ROOT)
    if built.returncode != 0:
        raise ImageFinding(
            f"docker build failed with exit {built.returncode}: {built.stderr.strip()}")

    observed: dict[str, str] = {}
    for label_key, manifest_key in LABELS.items():
        inspected = run(
            [docker, "inspect", "--format", f'{{{{ index .Config.Labels "{label_key}" }}}}', tag],
            ROOT)
        if inspected.returncode != 0:
            raise ImageFinding(
                f"docker inspect failed for {label_key}: {inspected.stderr.strip()}")
        observed[label_key] = inspected.stdout.strip()
        if observed[label_key] != str(manifest[manifest_key]):
            raise ImageFinding(
                f"image label {label_key} is {observed[label_key]!r}, "
                f"expected {manifest[manifest_key]!r}")
    image_id_result = run([docker, "inspect", "--format", "{{.Id}}", tag], ROOT)
    if image_id_result.returncode != 0 or not image_id_result.stdout.strip():
        raise ImageFinding("docker did not return a non-empty image ID")
    return image_id_result.stdout.strip(), observed


def write_evidence(path: Path, payload: dict) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    rendered = json.dumps(payload, indent=2, sort_keys=True) + "\n"
    with tempfile.NamedTemporaryFile(
            "w", encoding="utf-8", dir=path.parent, prefix=f".{path.name}.",
            delete=False) as handle:
        temporary = Path(handle.name)
        handle.write(rendered)
        handle.flush()
        os.fsync(handle.fileno())
    os.replace(temporary, path)


def execute(args: argparse.Namespace) -> dict:
    build_guid, strip_inputs = validate_strip_receipts(
        args.buildreport_receipt, args.elf_receipt, args.server_root, args.candidate)
    try:
        manifest = stage_lib.stage(
            args.server_root, args.candidate, args.fleet, args.dockerfile,
            args.unity_contract_report, args.output, args.project_root)
    except (stage_lib.StageError, stage_lib.vg.CannotRun, OSError) as exc:
        raise CannotRun(str(exc)) from exc
    image_id, labels = build_and_verify(args.output, manifest, args.tag, args.docker)
    return {
        "gate_id": "stage.image",
        "outcome": "pass",
        "recorded_at": datetime.now(timezone.utc).isoformat(timespec="microseconds").replace(
            "+00:00", "Z"),
        "build_guid": build_guid,
        "image": {"tag": args.tag, "id": image_id, "labels": labels},
        "stage_manifest": {
            "path": str(args.output / "stage-manifest.json"),
            "sha256": digest(args.output / "stage-manifest.json"),
        },
        "inputs": strip_inputs,
        "scope_note": "Local image build only; no push or deployment was performed.",
    }


def parser() -> argparse.ArgumentParser:
    result = argparse.ArgumentParser(description=__doc__)
    result.add_argument("--server-root", type=Path, required=True)
    result.add_argument("--candidate", type=Path, required=True)
    result.add_argument("--fleet", type=Path, default=HERE / "fleet-versions.tsv")
    result.add_argument("--unity-contract-report", type=Path, required=True)
    result.add_argument("--buildreport-receipt", type=Path,
                        default=HERE / "evidence/strip.buildreport.json")
    result.add_argument("--elf-receipt", type=Path,
                        default=HERE / "evidence/strip.elf.json")
    result.add_argument("--dockerfile", type=Path, default=HERE / "server-image.Dockerfile")
    result.add_argument("--output", type=Path, required=True)
    result.add_argument("--tag", default="tarsiege-server:staged")
    result.add_argument("--docker", default="docker")
    result.add_argument("--evidence", type=Path)
    result.add_argument("--project-root", type=Path, default=ROOT)
    return result


def main(argv: Sequence[str] | None = None) -> int:
    args = parser().parse_args(argv)
    try:
        evidence = execute(args)
        if args.evidence is not None:
            write_evidence(args.evidence, evidence)
    except CannotRun as exc:
        print(f"RULE COULD NOT RUN: {exc}")
        return 2
    except ImageFinding as exc:
        print(f"stage image finding: {exc}")
        return 1
    print(json.dumps(evidence, sort_keys=True))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
