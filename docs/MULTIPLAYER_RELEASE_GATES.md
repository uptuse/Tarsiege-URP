# Multiplayer release gates: R1–R3

This document records the adopted local tooling for release bundles R1–R3. It is not a
ship verdict. A green parser, a ratchet pass, an example table, or an exit 2 must never
be relabelled as release evidence.

All commands below are valid with macOS Bash 3.2 and Python 3. Exit codes are uniform:
`0` means the requested check ran and passed, `1` means it ran and found a violation,
and `2` means it could not produce the requested verdict.

## R1: closed release-gate ledger

Run:

```sh
PYTHONDONTWRITEBYTECODE=1 python3 Tools/release/gate_ledger.py --summary
```

`Tools/release/release-gates.tsv` is a closed, fail-closed inventory. The parser rejects
header drift, unknown evidence/status values, malformed blockers, invalid verdict
sources, duplicate/invalid gate IDs, inconsistent adoption and blocker states, and
adopted runners that do not resolve. Its summary counts runnable, claim-capable gates;
that count is capability metadata, not proof that any runner passed.

Current inventory (2026-08-01): 63 gates: 34 `local-provable`, 15 `local-linux`, 5
`local-unity`, 7 `external`, and 2 `not-evidence`; 17 `ready`, 45 `proposed`, and 1
`reporting`. Thirty-two gates are blocked. Fourteen are currently runnable and
claim-capable, but that number is explicitly not pass evidence.

## R2: dedicated-server stripping

Run the source and assembly ratchet:

```sh
bash Tools/release/check-server-strip.sh
```

Run the stronger zero-debt proof:

```sh
bash Tools/release/check-server-strip.sh --no-baseline
```

The default mode compares live findings with
`Tools/release/server-strip-baseline.tsv`. It prevents new debt but does not prove that
the §C1 boundary is clean. Only a zero exit from `--no-baseline` is a zero-violation
proof. A missing or malformed baseline never silently changes the mode; it exits 2.

Current source/assembly result (2026-08-01): the ratchet exits 0 with 13 accepted live
violations and none above baseline. `--no-baseline` exits 1 with the same 13 violations:
1 direct reference, 3 transitive references, and 9 presentation-symbol matches. The
live §C1 debt therefore remains red at zero tolerance.

The shipped-artifact check is separate:

```sh
bash Tools/release/verify-server-elf.sh --server Builds/Linux64/TarsiegeServer
```

It requires a real Linux host, an ELF server artifact, `file`, `ldd`, and either
`readelf` or `objdump`. It inspects both the binary's `DT_NEEDED` entries and the
resolved dependency closure. Missing tools, unresolved libraries, malformed policy,
dynamic-section inspection failure, a non-ELF artifact, or execution on macOS exits 2.
The current macOS result is therefore **no native/Linux evidence**, not a pass.

## R3: fleet compatibility and rollback

The fleet table records this complete §C8 compatibility tuple: protocol version,
protocol-surface fingerprint, wire-registry fingerprint, and content hash. Candidate
and recorded fleet artifacts must also resolve to locally readable files.

Validate table shape only:

```sh
bash Tools/release/version-gate.sh --validate
```

Check a recorded candidate against every recorded fleet row:

```sh
bash Tools/release/version-gate.sh --candidate path/to/candidate-version.tsv
```

Derive every client × server compatibility cell, or verify rollback closure:

```sh
python3 Tools/release/compat_matrix.py
python3 Tools/release/compat_matrix.py --rollback
```

`example` provenance is allowed only for shape validation and always prints `NO RELEASE
VERDICT`. Candidate, matrix, and rollback modes refuse example rows with exit 2. Remote
artifact URLs are not relabelled as locally verified or provider evidence. Rollback
chains must resolve within the same role, terminate without a cycle, preserve the full
compatibility tuple, move only to an artifact recorded no later than the current one,
and resolve every artifact locally.

Current result (2026-08-01): the two-row fleet table is shape-valid but contains zero
recorded rows and two examples. Shape validation exits 0 with `NO RELEASE VERDICT`;
candidate mode exits 2 because `candidate-version.tsv` is absent; matrix and rollback
modes exit 2 because examples cannot support a release verdict.

## Regression suite

Run all planted fail-open and positive-path tests with:

```sh
PYTHONDONTWRITEBYTECODE=1 python3 -m unittest discover -s Tools/release -p 'test_*.py'
bash -n Tools/release/check-server-strip.sh Tools/release/verify-server-elf.sh Tools/release/version-gate.sh
```

The suite plants malformed ledgers and policies, missing runners/baselines/artifacts,
assembly graph defects, source violations, ELF dependencies and tool failures, example
provenance, version mismatches, incomplete matrices, broken rollback targets, cycles,
and remote artifacts. Its success proves the tools behave as specified; it does not
prove that the project is ready to ship.
