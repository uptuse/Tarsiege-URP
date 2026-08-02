#!/usr/bin/env python3
"""Compatibility-matrix/rollback entry point retained as the release-ledger runner."""

from __future__ import annotations

import sys

import version_gate


def main() -> int:
    args = list(sys.argv[1:])
    mode = "--matrix"
    if args and args[0] == "--rollback":
        mode = "--rollback"
        args.pop(0)
    return version_gate.main([mode, *args])


if __name__ == "__main__":
    sys.exit(main())
