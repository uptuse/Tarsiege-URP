#!/usr/bin/env python3
"""Capture exact finalized-v12 receipts for the three server-independent gates."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import subprocess
import tempfile
from datetime import datetime, timezone
from pathlib import Path
from typing import Sequence


ROOT = Path(__file__).resolve().parents[2]
TOKEN_RE = re.compile(r"\A[0-9a-f]{64}\Z")
EXPECTED = {
    "protocol_version": 12,
    "a2_fingerprint": "1520346cb6c3708c",
    "surface_sha256": "1520346cb6c3708c31165ec8c3a7fd38b3e23f09ce4be6780110ae28dedb75d9",
    "surface_lines": 451,
    "e1_fingerprint": "18c56576ac53447d",
    "golden_sha256": "a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98",
}


class CannotRun(RuntimeError):
    pass


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def sha256_file(path: Path) -> str:
    try:
        return sha256_bytes(path.read_bytes())
    except OSError as exc:
        raise CannotRun(f"cannot hash {path}: {exc}") from exc


def run(root: Path, command: Sequence[str]) -> dict:
    completed = subprocess.run(
        list(command), cwd=root, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
        check=False)
    if completed.returncode != 0:
        raise CannotRun(
            f"command failed ({completed.returncode}): {' '.join(command)}")
    return {
        "argv": list(command), "exit_code": 0,
        "stdout_sha256": sha256_bytes(completed.stdout),
        "stderr_sha256": sha256_bytes(completed.stderr),
        "stdout": completed.stdout.decode("utf-8", errors="strict"),
        "stderr": completed.stderr.decode("utf-8", errors="strict"),
    }


def require_history_tail(path: Path, *, fingerprint: str, golden: str | None) -> None:
    try:
        rows = [line.split("\t") for line in path.read_text(encoding="utf-8").splitlines()
                if line and not line.startswith("#")]
    except OSError as exc:
        raise CannotRun(f"cannot read {path}: {exc}") from exc
    matches = [row for row in rows if row[0] == "12"]
    if len(matches) != 1 or matches[0][1] != fingerprint:
        raise CannotRun(f"{path} does not contain exactly one expected v12 row")
    if golden is not None and (len(matches[0]) < 3 or matches[0][2] != golden):
        raise CannotRun(f"{path} v12 golden digest does not match")


def capture(root: Path, token: str) -> dict:
    if not TOKEN_RE.match(token):
        raise CannotRun("promotion token must be 64 lowercase hexadecimal digits")
    journal_dir = root / "Artifacts/session/v12-promotion" / token
    journal = journal_dir / "journal.json"
    state = journal_dir / "state"
    if sha256_file(journal) != token:
        raise CannotRun("promotion token does not match journal SHA-256")
    try:
        state_text = state.read_text(encoding="utf-8").strip()
        journal_data = json.loads(journal.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        raise CannotRun(f"cannot read finalized promotion journal: {exc}") from exc
    if state_text != "finalized":
        raise CannotRun(f"v12 promotion state is {state_text!r}, expected 'finalized'")
    if (journal_data.get("schema") != 1 or
            journal_data.get("operation") != "tarsiege-v12-promotion" or
            journal_data.get("model") is not False):
        raise CannotRun("promotion journal is not a production v12 transaction")

    schema = run(root, ("Tools/wire/schema.py",))
    fingerprint = run(root, ("Tools/wire/schema.py", "--print-fingerprint"))
    e1 = fingerprint["stdout"].strip()
    if e1 != EXPECTED["e1_fingerprint"]:
        raise CannotRun(f"live E1 fingerprint is {e1}, expected finalized v12")

    boundary = run(root, ("Tools/check-simulation-boundary.sh",))
    surface = run(root, ("Tools/check-simulation-boundary.sh", "--print-surface"))
    surface_bytes = surface["stdout"].encode("utf-8")
    surface_lines = len(surface["stdout"].splitlines())
    surface_sha = sha256_bytes(surface_bytes)
    if surface_lines != EXPECTED["surface_lines"] or surface_sha != EXPECTED["surface_sha256"]:
        raise CannotRun("live A2 surface does not match finalized v12")

    golden_path = root / "Tools/boundary/a2/golden/protocol-vectors.tsv"
    golden_sha = sha256_file(golden_path)
    if golden_sha != EXPECTED["golden_sha256"]:
        raise CannotRun("live protocol golden does not match finalized v12")
    require_history_tail(
        root / "Tools/boundary/a2/protocol-history.tsv",
        fingerprint=EXPECTED["a2_fingerprint"], golden=golden_sha)
    require_history_tail(
        root / "Tools/wire/schema/registry-history.tsv",
        fingerprint=e1, golden=None)

    command_receipts = {
        "version.registry": schema,
        "version.surface": boundary,
        "bw.schema": schema,
    }
    return {
        "schema": 1, "outcome": "pass",
        "gate_ids": sorted(command_receipts),
        "recorded_at": datetime.now(timezone.utc).isoformat(
            timespec="microseconds").replace("+00:00", "Z"),
        "promotion": {
            "token": token, "journal": str(journal.relative_to(root)),
            "journal_sha256": token, "state_sha256": sha256_file(state),
            "state": "finalized",
        },
        "v12": {
            **EXPECTED,
            "golden_path": str(golden_path.relative_to(root)),
        },
        "commands": command_receipts,
        "supporting_commands": {
            "e1_fingerprint": fingerprint, "a2_surface": surface,
        },
    }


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


def parser() -> argparse.ArgumentParser:
    subject = argparse.ArgumentParser(description=__doc__)
    subject.add_argument("--promotion-token", required=True)
    subject.add_argument("--evidence", type=Path, required=True)
    subject.add_argument("--root", type=Path, default=ROOT)
    return subject


def main(argv: Sequence[str] | None = None) -> int:
    args = parser().parse_args(argv)
    try:
        payload = capture(args.root.resolve(), args.promotion_token)
        write_atomic(args.evidence.resolve(), payload)
    except (CannotRun, OSError, ValueError) as exc:
        print(f"RULE COULD NOT RUN: {exc}")
        return 2
    print(json.dumps(payload, sort_keys=True))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
