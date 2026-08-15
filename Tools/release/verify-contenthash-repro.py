#!/usr/bin/env python3
"""Verify two independent clean-checkout SimulationContentHash emissions.

Exit codes:
  0  both production emissions are valid, independent, and byte-identical in meaning
  1  valid inputs disagree, are not independent, or a checkout is not actually clean
  2  an input/tool/schema is unavailable, malformed, or fixture-only

The Unity-side emitter is deliberately outside this tool. It must write the closed JSON
schema below to a path outside its checkout so the subsequent live Git cleanliness check
does not invalidate the run it is trying to prove.
"""

from __future__ import annotations

import argparse
from dataclasses import dataclass
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
from typing import Any, Mapping, Sequence


ROOT = Path(__file__).resolve().parents[2]
SCHEMA = 1
KIND = "tarsiege.simulation-content-hash-emission"
RUNNER = (
    "python3 Tools/release/verify-contenthash-repro.py "
    "--left Artifacts/release-input/contenthash/checkout-a.json "
    "--right Artifacts/release-input/contenthash/checkout-b.json "
    "--evidence Tools/release/evidence/version.contenthash.json"
)

TOP_KEYS = frozenset({
    "schema", "kind", "fixture", "run_id", "emitted_at", "unity_version",
    "checkout", "manifest",
})
CHECKOUT_KEYS = frozenset({"root", "commit", "tree", "clean"})
MANIFEST_KEYS = frozenset({"format_version", "entry_count", "content_hash"})

HEX40 = re.compile(r"[0-9a-f]{40}\Z")
HEX64 = re.compile(r"[0-9a-f]{64}\Z")
RUN_ID = re.compile(r"[A-Za-z0-9][A-Za-z0-9._-]{7,127}\Z")
UNITY_VERSION = re.compile(r"[0-9]+\.[0-9]+\.[0-9]+[abfp][0-9]+\Z")


class CannotRun(RuntimeError):
    """The verifier cannot produce a trustworthy verdict."""


class Finding(RuntimeError):
    """The verifier ran against valid inputs and found a failed gate condition."""


@dataclass(frozen=True)
class Emission:
    path: Path
    fixture: bool
    run_id: str
    emitted_at: str
    unity_version: str
    root: Path
    commit: str
    tree: str
    clean: bool
    format_version: int
    entry_count: int
    content_hash: str

    @property
    def comparison(self) -> tuple[str, str, str, int, int, str]:
        return (
            self.commit,
            self.tree,
            self.unity_version,
            self.format_version,
            self.entry_count,
            self.content_hash,
        )


def _exact_object(value: Any, keys: frozenset[str], label: str) -> Mapping[str, Any]:
    if not isinstance(value, dict):
        raise CannotRun(f"{label} must be a JSON object")
    actual = frozenset(value)
    if actual != keys:
        missing = sorted(keys - actual)
        unknown = sorted(actual - keys)
        detail = []
        if missing:
            detail.append("missing=" + ",".join(missing))
        if unknown:
            detail.append("unknown=" + ",".join(unknown))
        raise CannotRun(f"{label} fields are not closed ({'; '.join(detail)})")
    return value


def _text(value: Any, label: str) -> str:
    if not isinstance(value, str) or not value.strip() or value != value.strip():
        raise CannotRun(f"{label} must be non-empty trimmed text")
    return value


def _integer(value: Any, label: str, minimum: int, maximum: int) -> int:
    if isinstance(value, bool) or not isinstance(value, int):
        raise CannotRun(f"{label} must be an integer")
    if value < minimum or value > maximum:
        raise CannotRun(f"{label} must be between {minimum} and {maximum}")
    return value


def _utc(value: Any, label: str) -> str:
    text = _text(value, label)
    if not text.endswith("Z"):
        raise CannotRun(f"{label} must be UTC with a Z suffix")
    try:
        datetime.fromisoformat(text[:-1] + "+00:00")
    except ValueError as exc:
        raise CannotRun(f"{label} is not ISO-8601") from exc
    return text


def _absolute_root(value: Any, label: str) -> Path:
    text = _text(value, label)
    path = Path(text)
    if not path.is_absolute():
        raise CannotRun(f"{label} must be absolute")
    return path.resolve(strict=False)


def load_emission(path: Path) -> Emission:
    try:
        raw = json.loads(path.read_text(encoding="utf-8"))
    except FileNotFoundError as exc:
        raise CannotRun(f"emission does not exist: {path}") from exc
    except (OSError, UnicodeError, json.JSONDecodeError) as exc:
        raise CannotRun(f"cannot read emission {path}: {exc}") from exc

    top = _exact_object(raw, TOP_KEYS, str(path))
    if _integer(top["schema"], f"{path}.schema", 1, 1) != SCHEMA:
        raise CannotRun(f"{path}.schema is unsupported")
    if top["kind"] != KIND:
        raise CannotRun(f"{path}.kind must be {KIND!r}")
    if not isinstance(top["fixture"], bool):
        raise CannotRun(f"{path}.fixture must be boolean")
    run_id = _text(top["run_id"], f"{path}.run_id")
    if not RUN_ID.fullmatch(run_id):
        raise CannotRun(f"{path}.run_id is not a closed token")
    unity = _text(top["unity_version"], f"{path}.unity_version")
    if not UNITY_VERSION.fullmatch(unity):
        raise CannotRun(f"{path}.unity_version is not a Unity editor version")

    checkout = _exact_object(top["checkout"], CHECKOUT_KEYS, f"{path}.checkout")
    commit = _text(checkout["commit"], f"{path}.checkout.commit")
    tree = _text(checkout["tree"], f"{path}.checkout.tree")
    if not HEX40.fullmatch(commit) or not HEX40.fullmatch(tree):
        raise CannotRun(f"{path}.checkout commit/tree must be lowercase 40-hex Git ids")
    if not isinstance(checkout["clean"], bool):
        raise CannotRun(f"{path}.checkout.clean must be boolean")

    manifest = _exact_object(top["manifest"], MANIFEST_KEYS, f"{path}.manifest")
    content_hash = _text(manifest["content_hash"], f"{path}.manifest.content_hash")
    if not HEX64.fullmatch(content_hash):
        raise CannotRun(f"{path}.manifest.content_hash must be lowercase 64-hex")

    return Emission(
        path=path.resolve(), fixture=top["fixture"], run_id=run_id,
        emitted_at=_utc(top["emitted_at"], f"{path}.emitted_at"),
        unity_version=unity,
        root=_absolute_root(checkout["root"], f"{path}.checkout.root"),
        commit=commit, tree=tree, clean=checkout["clean"],
        format_version=_integer(
            manifest["format_version"], f"{path}.manifest.format_version", 1, 65535),
        entry_count=_integer(
            manifest["entry_count"], f"{path}.manifest.entry_count", 1, 2**31 - 1),
        content_hash=content_hash,
    )


def _git(root: Path, *args: str) -> str:
    try:
        result = subprocess.run(
            ["git", "-C", str(root), *args], check=False, capture_output=True,
            text=True, timeout=30,
        )
    except (OSError, subprocess.TimeoutExpired) as exc:
        raise CannotRun(f"cannot inspect Git checkout {root}: {exc}") from exc
    if result.returncode != 0:
        detail = (result.stderr or result.stdout).strip().splitlines()
        raise CannotRun(
            f"git -C {root} {' '.join(args)} exited {result.returncode}: "
            f"{detail[-1] if detail else 'no output'}")
    return result.stdout.strip()


def verify_live_checkout(emission: Emission) -> None:
    if not emission.root.is_dir():
        raise CannotRun(f"declared checkout root is unavailable: {emission.root}")
    top = Path(_git(emission.root, "rev-parse", "--show-toplevel")).resolve()
    if top != emission.root:
        raise Finding(
            f"declared checkout root is not the Git top level: {emission.root} != {top}")
    head = _git(emission.root, "rev-parse", "HEAD")
    tree = _git(emission.root, "rev-parse", "HEAD^{tree}")
    dirty = _git(emission.root, "status", "--porcelain", "--untracked-files=all")
    if head != emission.commit:
        raise Finding(
            f"{emission.run_id} declared commit {emission.commit}, live checkout is {head}")
    if tree != emission.tree:
        raise Finding(
            f"{emission.run_id} declared tree {emission.tree}, live checkout is {tree}")
    if not emission.clean:
        raise Finding(f"{emission.run_id} declares checkout.clean=false")
    if dirty:
        first = dirty.splitlines()[0]
        raise Finding(f"{emission.run_id} checkout is not clean: {first}")


def verify(left: Emission, right: Emission, *, fixture_mode: bool) -> None:
    if left.path == right.path:
        raise Finding("left and right name the same emission artifact")
    if fixture_mode:
        if not left.fixture or not right.fixture:
            raise CannotRun("fixture-test-only requires fixture=true on both emissions")
    elif left.fixture or right.fixture:
        raise CannotRun("fixture emissions cannot support version.contenthash evidence")

    if left.root == right.root:
        raise Finding("emissions name the same checkout root")
    if left.run_id == right.run_id:
        raise Finding("emissions name the same run_id")
    if not left.clean or not right.clean:
        raise Finding("both emissions must declare checkout.clean=true")

    labels = ("commit", "checkout.tree", "unity_version", "manifest.format_version",
              "manifest.entry_count", "manifest.content_hash")
    for label, first, second in zip(labels, left.comparison, right.comparison):
        if first != second:
            raise Finding(f"{label} mismatch: left={first}, right={second}")

    if not fixture_mode:
        verify_live_checkout(left)
        verify_live_checkout(right)


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def display_path(path: Path) -> str:
    try:
        return path.resolve().relative_to(ROOT).as_posix()
    except ValueError:
        return str(path.resolve())


def write_evidence(path: Path, left: Emission, right: Emission) -> None:
    if path.resolve() in {left.path, right.path}:
        raise CannotRun("evidence path must not overwrite an emission")
    payload = {
        "gate_id": "version.contenthash",
        "outcome": "pass",
        "meaning": "same-content-hash-from-two-independent-clean-checkouts",
        "runner": RUNNER,
        "recorded_at": datetime.now(timezone.utc).isoformat(
            timespec="microseconds").replace("+00:00", "Z"),
        "comparison": {
            "commit": left.commit,
            "tree": left.tree,
            "unity_version": left.unity_version,
            "manifest_format_version": left.format_version,
            "manifest_entry_count": left.entry_count,
            "content_hash": left.content_hash,
        },
        "emissions": [
            {
                "path": display_path(item.path),
                "sha256": sha256_file(item.path),
                "checkout_root": str(item.root),
                "run_id": item.run_id,
                "emitted_at": item.emitted_at,
            }
            for item in (left, right)
        ],
    }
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


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--left", type=Path, required=True)
    parser.add_argument("--right", type=Path, required=True)
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--fixture-test-only", action="store_true")
    args = parser.parse_args(argv)

    if args.fixture_test_only and args.evidence is not None:
        print("RULE COULD NOT RUN: fixture mode cannot write release evidence", file=sys.stderr)
        return 2
    try:
        left = load_emission(args.left)
        right = load_emission(args.right)
        verify(left, right, fixture_mode=args.fixture_test_only)
        if args.evidence is not None:
            write_evidence(args.evidence.resolve(), left, right)
    except CannotRun as exc:
        print(f"RULE COULD NOT RUN: {exc}", file=sys.stderr)
        return 2
    except Finding as exc:
        print(f"FAIL: {exc}", file=sys.stderr)
        return 1

    print("version.contenthash PASS")
    print(f"  commit:          {left.commit}")
    print(f"  Unity:           {left.unity_version}")
    print(f"  manifest:        v{left.format_version}, {left.entry_count} entries")
    print(f"  content hash:    {left.content_hash}")
    print(f"  independent:     {left.run_id} @ {left.root}")
    print(f"                   {right.run_id} @ {right.root}")
    if args.fixture_test_only:
        print("  fixture-only:    no release evidence claim")
    elif args.evidence is not None:
        print(f"  evidence:        {args.evidence.resolve()}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
