# Multiplayer A2 Implementation Report

**Implemented and revalidated:** 2026-08-01  
**Contract:** `MULTIPLAYER_DESIGN.md` §C1–§C9  
**Detailed gate specification:** `MULTIPLAYER_A2_LINT.md`  
**Status:** **The `SimulationConfig` compatibility expansion is implemented and gate-green locally; overall A2 closure still awaits final presentation-hardening integration.**

## Delivered durability boundary

- `Tarsiege.Simulation` is a Unity-free assembly (`noEngineReferences: true`) containing the
  simulation value types, explicit stages, capability interfaces, deterministic RNG streams, entity
  policy, state-adapter contracts, stable registries, protocol descriptors, and content manifest.
- `SimContext` exposes the permitted simulation capabilities explicitly. `SimPipeline` has stable
  system IDs, deterministic stage/order/ID sorting, duplicate rejection, and a seal-before-tick rule.
- `PlayerMovementState` is a versioned typed record with validation, canonical encoding, hashing,
  capture, and restore through `PlayerMotorStateAdapter`.
- The player network prefab now declares stable ID **7001** and the complete current policy:
  server authority, server-only simulation, state snapshots, match scope, public visibility,
  server-spawned lifecycle, and always-relevant replication.
- Mutable state/config/scratch containers in the Simulation assembly carry explicit `SimField`
  classifications. The lint does not grandfather fields that existed before the rule.
- Protocol message signatures and derived fingerprints are part of the compatibility surface rather
  than hand-maintained labels.

## Executable guardrails

`Tools/check-simulation-boundary.sh` implements the eight §C9 A2 rules:

1. forbidden dependencies/APIs inside Simulation;
2. unclassified mutable fields, including mutable readonly containers;
3. missing stable ID or incomplete prefab policy, verified from the actual prefab YAML;
4. duplicate stable IDs, message IDs, or enum values;
5. missing simulation-sensitive content inventory entries;
6. protocol-surface drift — including every `SimulationConfig` instance field in source
   declaration order — without matching version/goldens;
7. missing maximum size, delivery policy, or valid derived message fingerprint;
8. evidence-log error/warning allowlist and bounded counts.

The `SimulationConfig` compatibility scanner is fail-closed for missing/malformed supporting tables
and unsupported source shapes it cannot classify safely. The broader heuristic scanner's remaining
limits are enumerated in `MULTIPLAYER_A2_LINT.md`. The gate is portable to macOS Bash 3.2.

The companion Roslyn boundary ratchet currently scans **167 files**: 73 simulation, 42 presentation,
32 harness, and 20 infrastructure. Its 144 recorded legacy findings remain at or below baseline:
SIM001 76/76, SIM002 2/2, SIM003 13/13, SIM004 28/28, SIM005 24/24, SIM007 1/1. The
`StructureShatter` move restored this gate without raising or adding a baseline allowance.

## Current local evidence

Commands rerun on this working tree:

```text
bash -n Tools/check-simulation-boundary.sh                                      PASS
Tools/check-simulation-boundary.sh --self-test                                  41/41 exact-code fixtures + 38/38 layout assertions PASS
Tools/check-simulation-boundary.sh --print-fingerprint                          version 1; surface 275a5cc1fbbd0077; goldens 23451cf385691f511b725b203fe4f62fcea6d33bebb1a43c3007a1541011f610
Tools/check-simulation-boundary.sh                                              8 rules, 0 findings
Tools/check-simulation-boundary.sh --require-evidence \
  --evidence-log Builds/Logs/mac-client.log                                     8 rules, 0 findings
Tools/boundary/boundary check                                                   no regression
```

Unity validation was run through Unity MCP against `Tarsiege-URP@47449e40`, Unity 6000.5.3f1:

| Gate | Result |
|---|---:|
| `SimulationDurabilityTests` EditMode | 10/10 passed |
| `DeterministicRngTests` EditMode | 18/18 passed |
| networking-focused EditMode | 109/109 passed |
| complete PlayMode suite | 22/22 passed |
| post-run Unity console | zero current errors |

The active editor/project root was checked through Unity MCP before these results were accepted.

## Durability properties

- A future mutable Simulation field cannot silently enter without a classification.
- A future message cannot enter without a stable ID, bounded size, delivery policy, and signature
  fingerprint.
- A future network prefab cannot pass by updating only an inventory table; the gate reads the
  serialized policy component from the prefab and compares all eight fields.
- A rule that stops running is detected by planted fixtures and exact expected-code matching.
- A missing/malformed dependency table is an unable-to-run error, never an empty successful scan.
- The evidence gate distinguishes “no log supplied” from a measured pass.

## Compatibility-gate closure delivered in this change

1. A2-006 now fingerprints every `SimulationConfig` instance field in source declaration order,
   with normalized type/name/relevant classification, and pins it in a dedicated
   `SimulationConfigLayout` golden row.
2. Add/remove/reorder/retype/reclassification/missing-golden/same-version/bumped-version fixtures
   are planted. Unsupported syntax refuses with exit 2 and refuses surface/fingerprint output.
3. The version/golden policy explicitly distinguishes the ordinary bump/update/append transaction
   from the narrow, review-authorized pre-shipment surface-definition restatement.

## Remaining conditions before overall A2 is marked complete

1. **Integrate and verify the audited `StructureShatter` presentation hardening.** This does not
   change simulation state, but it makes the presentation classification durable against future
   per-part colliders, dedicated-server execution, orphan debris, late join, and asset iteration.
2. Rerun the full integration acceptance: both boundary gates, focused Unity tests, full PlayMode tests, and clean
   console after those changes. Only then change this report and the roadmap status to A2 complete.

## External/native authority still outstanding

The local A2-008 evidence run is calibrated and passes. The native CI evidence job remains
`continue-on-error` until its own runner baseline is measured; Phase C6 owns promotion to an
enforcing CI authority. Local proof therefore closes A2 implementation, while native CI enforcement
remains an explicit later durability deliverable rather than an implied result.
