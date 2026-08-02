# Phase G R2 server-stripping remediation package

Status: **proposal only**. This tree deliberately changes no live Unity script, asset, prefab,
scene, asmdef, package, or project setting. The coordinator remains the sole Unity MCP writer.

## Outcome

The current zero-baseline R2 gate is honestly red with 13 violations. This package proposes a
compiler-enforced route to zero:

1. reverse the invalid `Tarsiege.Networking -> Tarsiege.Runtime` dependency;
2. move the six cross-layer contracts/value helpers that Networking currently consumes into
   Networking;
3. replace concrete Runtime component lookups in `NetworkPlayerOwnership` with a
   Networking-owned adapter interface implemented by Runtime;
4. move the B1 world-driving harness to an explicit evidence composition assembly;
5. move camera/audio/renderer ownership to a client-presentation observer whose asmdef has
   `!UNITY_SERVER`;
6. add policy/tests which forbid direct **and transitive** Runtime, Presentation, Cinemachine,
   Input System, URP, and Animation Rigging edges from Networking; and
7. require native server BuildReport/ELF proof before Phase G calls the binary stripped.

This is not a recommendation to accept a new baseline. The acceptance command remains:

```bash
Tools/release/check-server-strip.sh --no-baseline
```

and it must report `violations in tree: 0`.

## Package map

- `R2_INVENTORY.md` — exact 13 findings and their proposed dispositions.
- `DEPENDENCY_GRAPH.md` — current and target assembly graphs, including server compilation.
- `HANDOFF.md` — bounded integration order, acceptance checklist, risks, and exact limitations.
- `proposed-files/` — complete new source/asmdef candidates that can be imported after review.
- `proposal_manifest.tsv` — machine-readable operations and ownership.

## Non-negotiable semantics

- A dedicated server does not execute a hidden version of presentation ownership. The presentation
  observer is absent from a `UNITY_SERVER` compilation.
- `NetworkPlayerOwnership` fails closed when its Runtime adapter is missing. It must not silently
  accept commands, drop them, or run a fallback motor.
- The server still owns gameplay components and canonical simulation registration. Only live device
  input and presentation are client-owned.
- The B1 harness remains available to the evidence build, but it is no longer part of the core
  Networking assembly.
- Source/asmdef zero is necessary, not sufficient. BuildReport and native Linux ELF checks remain
  release blockers.

## Observed baseline

On 2026-08-01 this worker ran the adopted gate in the isolated worktree:

```text
violations in tree:        13
accepted by the baseline:  0
ABOVE the baseline:        13
FAIL — 13 violation(s) above the baseline
```

Unity MCP was connected to `Tarsiege-URP@47449e40`, Unity `6000.5.3f1`, at
`/Users/koshy/Tarsiege-URP` (the coordinator's main checkout). The Editor was not compiling and its
error console was empty when inspected. It was running an EditMode test job, so this worker made no
  Editor mutation and did not claim a Unity compile/test result for proposal files outside `Assets/`.

The conservation handoff stopped this lane before it produced the ownership replacement hunks,
presentation observer implementation, gate patches, or Unity tests. Those omissions are explicit in
`HANDOFF.md` and the manifest; the supplied C# files are design candidates, not compile-proved code.
