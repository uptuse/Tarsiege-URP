#!/usr/bin/env python3
"""Bind native E5/G7 runners to one recorded post-v12 client/server bundle."""

from __future__ import annotations

import json
import sys
from dataclasses import dataclass
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
RELEASE = ROOT / "Tools/release"
if str(RELEASE) not in sys.path:
    sys.path.insert(0, str(RELEASE))

import version_gate as vg  # noqa: E402
from contract import (BuildAttestation, ContractError, sha256_file,
                      validate_build_attestation)  # noqa: E402


@dataclass(frozen=True)
class BoundBundle:
    build_id: str
    protocol_version: int
    content_hash: str
    server_sha256: str
    client_sha256: str
    attestation: BuildAttestation


def load_receipt(path: Path, gate_id: str) -> dict:
    try:
        value = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        raise ContractError(f"cannot read {gate_id} receipt {path}: {exc}") from exc
    if not isinstance(value, dict) or value.get("gate_id") != gate_id:
        raise ContractError(f"{path} is not a {gate_id} receipt")
    if value.get("outcome") != "pass":
        raise ContractError(f"{gate_id} receipt is not a pass")
    return value


def bind(*, candidate_path: Path, fleet_path: Path, attestation_path: Path,
         server: Path, client: Path, load_driver: Path,
         buildreport_receipt: Path, elf_receipt: Path,
         project_root: Path = ROOT) -> BoundBundle:
    try:
        candidate = vg.load_candidate(candidate_path)
        fleet = vg.load_fleet(fleet_path)
        findings = vg.candidate_findings(candidate, fleet, project_root)
    except vg.CannotRun as exc:
        raise ContractError(str(exc)) from exc
    if findings:
        raise ContractError("candidate is incompatible with recorded fleet: " + "; ".join(
            item.message for item in findings))
    if candidate.protocol_version < 12:
        raise ContractError(
            f"native release collection requires post-v12 candidate, got protocol "
            f"{candidate.protocol_version}")

    server = server.resolve()
    client = client.resolve()
    candidate_artifact = vg.artifact_path(candidate.artifact, project_root).resolve()
    if candidate_artifact != server:
        raise ContractError(
            f"candidate artifact is {candidate_artifact}, expected server {server}")
    matching_client = [row for row in vg.recorded(fleet)
                       if row.role == "client" and row.version == candidate.version]
    if not any(vg.artifact_path(row.artifact, project_root).resolve() == client
               for row in matching_client):
        raise ContractError(
            "recorded fleet has no compatible client row bound to the supplied client bytes")

    attestation = validate_build_attestation(
        attestation_path, server, client, load_driver, fixture_mode=False)
    buildreport = load_receipt(buildreport_receipt, "strip.buildreport")
    elf = load_receipt(elf_receipt, "strip.elf")
    build_id = buildreport.get("build_guid")
    if build_id != candidate.build_id or elf.get("build_guid") != build_id:
        raise ContractError("candidate and strip receipts do not bind one build ID")
    if buildreport.get("managed_closure", {}).get("forbidden_live_artifacts") != 0:
        raise ContractError("managed strip receipt does not prove zero forbidden payload")
    if elf.get("execution", {}).get("forbidden_library_findings") != 0:
        raise ContractError("ELF receipt does not prove zero forbidden dependency")
    server_sha = sha256_file(server)
    if (buildreport.get("inputs", {}).get("server", {}).get("sha256") != server_sha
            or elf.get("binary", {}).get("sha256") != server_sha):
        raise ContractError("supplied server bytes do not match both strip receipts")
    return BoundBundle(
        build_id=build_id, protocol_version=candidate.protocol_version,
        content_hash=candidate.content_hash, server_sha256=server_sha,
        client_sha256=sha256_file(client), attestation=attestation)
