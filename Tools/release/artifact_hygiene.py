#!/usr/bin/env python3
"""R6/R8 secret, account-boundary, artifact, and retention checks.

The scanner is deliberately narrow and deterministic. ``--tree`` scans only tracked
files (so a developer's local credentials are never printed); the default artifact
scan covers evidence-shaped text plus pcap payload bytes. Findings name detector and
path, never the secret value.
"""

from __future__ import annotations

import argparse
import fnmatch
import os
import re
import subprocess
import sys
import time
from dataclasses import dataclass
from pathlib import Path
from typing import Iterable, Sequence


HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
ALLOWLIST = HERE / "artifact-hygiene-allowlist.tsv"
RETENTION = HERE / "retention-policy.tsv"
TEXT_SUFFIXES = frozenset({
    ".json", ".ndjson", ".log", ".txt", ".xml", ".tsv", ".csv", ".md",
    ".out", ".stderr", ".yml", ".yaml", ".py", ".sh", ".cs", ".asset",
    ".prefab", ".meta", ".asmdef", ".jsonl",
})
PCAP_SUFFIXES = frozenset({".pcap", ".pcapng"})
MAX_TEXT_BYTES = 64 * 1024 * 1024
EXIT_OK, EXIT_FINDINGS, EXIT_CANNOT_RUN = 0, 1, 2


class CannotRun(Exception):
    pass


DETECTORS: tuple[tuple[str, re.Pattern[bytes]], ...] = (
    ("private-key", re.compile(br"-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----")),
    ("aws-access-key", re.compile(br"(?<![A-Z0-9])AKIA[A-Z0-9]{16}(?![A-Z0-9])")),
    ("github-token", re.compile(br"(?<![A-Za-z0-9])gh[pousr]_[A-Za-z0-9]{30,}(?![A-Za-z0-9])")),
    ("slack-token", re.compile(br"(?<![A-Za-z0-9])xox[baprs]-[A-Za-z0-9-]{20,}")),
    ("stripe-live-key", re.compile(br"(?<![A-Za-z0-9])sk_live_[A-Za-z0-9]{20,}")),
    ("bearer-token", re.compile(br"(?i)authorization[\"']?\s*[:=]\s*[\"']?bearer\s+[A-Za-z0-9._~+/-]{20,}")),
    ("account-field", re.compile(
        br"(?i)[\"'](?:account_id|account_identifier|owner_account|provider_account|auth_token|access_token|refresh_token|api_key|client_secret|password)[\"']\s*[:=]\s*[\"'](?!redacted|not-recorded|none|unknown)[^\"'\r\n]{4,}")),
)


def detector_candidates(data: bytes) -> set[str]:
    """Cheap literal prefilter before the regexes.

    Binary Unity assets dominate the tracked byte count. Running seven regular
    expressions across every texture/model made the narrow tree gate take a minute;
    one C-level lowercase pass plus literal membership keeps identical detection while
    avoiding regex work for bytes that cannot possibly match.
    """
    lower = data.lower()
    out: set[str] = set()
    if b"private key" in lower:
        out.add("private-key")
    if b"akia" in lower:
        out.add("aws-access-key")
    if any(prefix in lower for prefix in (b"ghp_", b"gho_", b"ghu_", b"ghs_", b"ghr_")):
        out.add("github-token")
    if b"xox" in lower:
        out.add("slack-token")
    if b"sk_live_" in lower:
        out.add("stripe-live-key")
    if b"authorization" in lower and b"bearer" in lower:
        out.add("bearer-token")
    if any(key in lower for key in (
            b"account_id", b"account_identifier", b"owner_account",
            b"provider_account", b"auth_token", b"access_token", b"refresh_token",
            b"api_key", b"client_secret", b"password")):
        out.add("account-field")
    return out


def tsv(path: Path, header: tuple[str, ...]) -> list[dict[str, str]]:
    try:
        text = path.read_text(encoding="utf-8")
    except (OSError, UnicodeError) as exc:
        raise CannotRun(f"cannot read {path}: {exc}") from exc
    rows: list[dict[str, str]] = []
    seen = False
    for line, raw in enumerate(text.splitlines(), 1):
        if not raw.strip() or raw.lstrip().startswith("#"):
            continue
        cells = raw.split("\t")
        if not seen:
            if tuple(cells) != header:
                raise CannotRun(f"{path}:{line}: header drifted")
            seen = True
            continue
        if len(cells) != len(header) or any(not c for c in cells):
            raise CannotRun(f"{path}:{line}: malformed row")
        rows.append(dict(zip(header, cells)))
    if not seen:
        raise CannotRun(f"{path}: no header")
    return rows


def load_allowlist(path: Path = ALLOWLIST) -> set[tuple[str, str]]:
    allowed: set[tuple[str, str]] = set()
    for row in tsv(path, ("path", "detector", "reason")):
        key = (row["path"], row["detector"])
        if key in allowed:
            raise CannotRun(f"{path}: duplicate allowlist row {key}")
        if any(ch in row["path"] for ch in "*?[") or row["reason"] in {"-", "todo", "tbd"}:
            raise CannotRun(f"{path}: broad path or placeholder reason for {key}")
        if row["detector"] not in {name for name, _ in DETECTORS}:
            raise CannotRun(f"{path}: unknown detector {row['detector']}")
        allowed.add(key)
    return allowed


def tracked_files(root: Path) -> list[Path]:
    try:
        proc = subprocess.run(["git", "-C", str(root), "ls-files", "-z"],
                              check=False, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    except OSError as exc:
        raise CannotRun(f"cannot invoke git: {exc}") from exc
    if proc.returncode != 0:
        raise CannotRun("git ls-files failed")
    return [root / os.fsdecode(item) for item in proc.stdout.split(b"\0") if item]


def artifact_files(root: Path) -> list[Path]:
    if not root.exists():
        return []
    if not root.is_dir() or root.is_symlink():
        raise CannotRun(f"artifact root is not a real directory: {root}")
    files: list[Path] = []
    for base, dirs, names in os.walk(root, followlinks=False):
        base_path = Path(base)
        for name in dirs:
            if (base_path / name).is_symlink():
                raise CannotRun(f"artifact tree contains directory symlink: {base_path / name}")
        for name in names:
            path = base_path / name
            if path.is_symlink():
                raise CannotRun(f"artifact tree contains file symlink: {path}")
            if path.suffix.lower() in TEXT_SUFFIXES | PCAP_SUFFIXES:
                files.append(path)
    return sorted(files)


def scan(paths: Iterable[Path], root: Path, allowlist: set[tuple[str, str]]) -> list[str]:
    findings: list[str] = []
    used: set[tuple[str, str]] = set()
    for path in paths:
        if not path.exists():
            continue
        try:
            relative = path.resolve().relative_to(root.resolve()).as_posix()
        except ValueError:
            relative = path.as_posix()
        try:
            size = path.stat().st_size
            if path.suffix.lower() in TEXT_SUFFIXES and size > MAX_TEXT_BYTES:
                findings.append(f"R6-020 {relative}: text evidence exceeds {MAX_TEXT_BYTES} byte scan bound")
                continue
            data = path.read_bytes()
        except OSError as exc:
            raise CannotRun(f"cannot read {path}: {exc}") from exc
        candidates = detector_candidates(data)
        for name, pattern in DETECTORS:
            if name not in candidates:
                continue
            if not pattern.search(data):
                continue
            key = (relative, name)
            if key in allowlist:
                used.add(key)
            else:
                findings.append(f"R6-021 {relative}: {name} material present")
    # A stale exception is a hidden hole; remove it when its planted fixture disappears.
    if paths is not None:
        known = {p.resolve() for p in paths if p.exists()}
        for key in sorted(allowlist - used):
            candidate = (root / key[0]).resolve()
            if candidate in known:
                findings.append(f"R6-022 {key[0]}: stale allowlist for {key[1]}")
    return findings


@dataclass(frozen=True)
class RetentionRule:
    glob: str
    max_age_days: int
    min_keep: int
    max_total_bytes: int


def retention_findings(root: Path, policy: Path = RETENTION,
                       now: float | None = None) -> tuple[list[str], dict[str, int]]:
    raw = tsv(policy, ("glob", "max_age_days", "min_keep", "max_total_bytes"))
    rules: list[RetentionRule] = []
    caps: set[int] = set()
    for row in raw:
        try:
            rule = RetentionRule(row["glob"], int(row["max_age_days"]),
                                 int(row["min_keep"]), int(row["max_total_bytes"]))
        except ValueError as exc:
            raise CannotRun(f"{policy}: retention numbers must be integers") from exc
        if rule.max_age_days <= 0 or rule.min_keep < 0 or rule.max_total_bytes <= 0:
            raise CannotRun(f"{policy}: retention bounds must be positive (min_keep may be zero)")
        if not rule.glob.startswith("Artifacts/") or ".." in Path(rule.glob).parts:
            raise CannotRun(f"{policy}: unsafe glob {rule.glob}")
        caps.add(rule.max_total_bytes)
        rules.append(rule)
    if len(caps) != 1:
        raise CannotRun(f"{policy}: every rule must repeat one tree byte cap")
    if not root.exists():
        return [], {"files": 0, "bytes": 0, "expired": 0}
    if not root.is_dir() or root.is_symlink():
        raise CannotRun(f"artifact root is not a real directory: {root}")
    project = root.parent if root.name == "Artifacts" else ROOT
    files = [p for p in root.rglob("*") if p.is_file() and not p.is_symlink()]
    findings: list[str] = []
    assigned: dict[int, list[Path]] = {i: [] for i in range(len(rules))}
    for path in files:
        try:
            rel = path.relative_to(project).as_posix()
        except ValueError:
            rel = "Artifacts/" + path.relative_to(root).as_posix()
        matches = [i for i, rule in enumerate(rules) if fnmatch.fnmatchcase(rel, rule.glob)]
        if not matches:
            findings.append(f"R8-001 {rel}: no retention rule")
        else:
            assigned[matches[0]].append(path)
    timestamp = time.time() if now is None else now
    expired = 0
    for index, owned in assigned.items():
        rule = rules[index]
        ordered = sorted(owned, key=lambda p: (p.stat().st_mtime, p.as_posix()), reverse=True)
        for path in ordered[rule.min_keep:]:
            if timestamp - path.stat().st_mtime > rule.max_age_days * 86400:
                expired += 1
    total = sum(p.stat().st_size for p in files)
    cap = next(iter(caps))
    if total > cap:
        findings.append(f"R8-002 Artifacts: {total} bytes exceeds retention cap {cap}")
    return findings, {"files": len(files), "bytes": total, "expired": expired}


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--tree", action="store_true")
    mode.add_argument("--retention", action="store_true")
    parser.add_argument("--root", type=Path, default=ROOT)
    parser.add_argument("--artifacts", type=Path)
    parser.add_argument("--allowlist", type=Path, default=ALLOWLIST)
    parser.add_argument("--policy", type=Path, default=RETENTION)
    args = parser.parse_args(argv)
    try:
        if args.retention:
            artifact_root = args.artifacts or (args.root / "Artifacts")
            findings, report = retention_findings(artifact_root, args.policy)
            print(f"retention classified {report['files']} files, {report['bytes']} bytes; "
                  f"{report['expired']} eligible for pruning")
        else:
            allowlist = load_allowlist(args.allowlist)
            if args.tree:
                paths = tracked_files(args.root)
            else:
                artifact_root = args.artifacts or (args.root / "Artifacts")
                paths = artifact_files(artifact_root)
            findings = scan(paths, args.root, allowlist)
    except CannotRun as exc:
        print(f"RULE COULD NOT RUN: {exc}", file=sys.stderr)
        return EXIT_CANNOT_RUN
    if findings:
        print("\n".join(findings), file=sys.stderr)
        return EXIT_FINDINGS
    print("artifact hygiene OK")
    return EXIT_OK


if __name__ == "__main__":
    raise SystemExit(main())
