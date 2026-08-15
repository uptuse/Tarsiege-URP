#!/usr/bin/env python3
"""Run one named A2 rule from the aggregate boundary command without hiding unable runs."""

from __future__ import annotations

import argparse
import subprocess
import sys
from pathlib import Path
from typing import Sequence


ROOT = Path(__file__).resolve().parents[2]
BOUNDARY = ROOT / "Tools/check-simulation-boundary.sh"


def run(rule: str, boundary: Path, root: Path) -> tuple[int, str]:
    listing = subprocess.run(["bash", str(boundary), "--list-rules"], cwd=root,
                             text=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if listing.returncode != 0:
        return 2, "RULE COULD NOT RUN: boundary rule listing failed"
    declared = {line.split(None, 1)[0] for line in listing.stdout.splitlines() if line.strip()}
    if rule not in declared:
        return 2, f"RULE COULD NOT RUN: unknown boundary rule {rule}"
    result = subprocess.run(["bash", str(boundary), "--format", "tsv"], cwd=root,
                            text=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if result.returncode not in (0, 1):
        detail = result.stderr.strip() or "aggregate boundary command was unable"
        return 2, f"RULE COULD NOT RUN: {detail}"
    selected = [line for line in result.stdout.splitlines()
                if line.split("\t", 1)[0] == rule]
    if selected:
        return 1, "\n".join(selected)
    return 0, f"{rule} passed inside the aggregate boundary run"


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rule", required=True)
    parser.add_argument("--boundary", type=Path, default=BOUNDARY)
    parser.add_argument("--root", type=Path, default=ROOT)
    args = parser.parse_args(argv)
    try:
        status, output = run(args.rule, args.boundary, args.root)
    except OSError as exc:
        print(f"RULE COULD NOT RUN: {exc}", file=sys.stderr)
        return 2
    print(output, file=sys.stderr if status else sys.stdout)
    return status


if __name__ == "__main__":
    raise SystemExit(main())
