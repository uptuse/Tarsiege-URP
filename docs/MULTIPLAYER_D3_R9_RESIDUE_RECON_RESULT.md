> Measured under this preregistration; envelope bounded by B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

# Multiplayer D-3 R9 residue recon — row 18 RESIDUE

**FROZEN ON WRITING — 2026-08-14.** Row 18 is a tools-only causal census under
`BUNDLE_PLAN.md` §25, preregistered at `3d42572` and corrected for the server-T/client-L* tick-domain
error before analyzer creation and governed read at `4989e18`. R9 is exposed
training/characterization evidence, never validation.

## Provenance

| Item | Frozen value |
|---|---|
| Input matrix | `Artifacts/d-3-prediction-matrix-r9/`; 24/24 counted runs, 48/48 client rows |
| Manifest | `1e9e1c5e95bc612487219f6609b726ae44e106a228263b95c15efa4e5eb6a7a8` |
| J1 | `73ec729f8d2c766e3db5e1f8714f5b7729318c92282f38f3f50162469d872130` |
| J2 | `bbe0720fc1e649d2c6690c0918dd3d3d4b73f041aec85e6642f55d2876180fa0` |
| J3 | `71706ad1242a8cb561f31466e679c703c41d32efc7509728281d5606b51f5012` |
| Analyzer | `Tools/analyze-d3-r9-residue.py`; SHA-256 `b9ec12da5afdc7fbba17a54d810ab580ad8cae17ca8a23dba5452bd15688c75b` |
| Self-test | 18/18 production-path fixtures PASS, exit 0; red controls first, characterized control last |
| Frozen JSON | `Artifacts/d-3-r9-residue-recon.json`; SHA-256 `7dc50d5bcad6702d7c59e14e41b6b4d6f8c204cb3664e914ba0dcc6f880c49c2` |
| Governed read | `residue`, exit 1; fresh stdout byte-identical to JSON |
| Surface | protocol v10; `c84c03cf571ad49e`; no Unity/runtime/wire edit in row 18 |

The analyzer requires the exact 8-condition x 3-repetition `run.json` grid, two clients per counted
run, strict NDJSON parsing, causal command/estimator adjacency, bounded generation-aware sequence
resolution, ordinary Q=0 and ushort wrap, unique frozen hard-event identities, and all four input
hashes. Missing or ambiguous evidence is could-not-run, not a skip.

## R18-1 — integrity PASS

All frozen hashes match. The manifest is measured; 24 counted runs and 48 client rows are complete;
all governed NDJSON parses; protocol/surface match; causal wrap-safe joins pass. The source-domain
erratum is enforced: no numeric join is made between server authoritative ticks and client local
history ticks.

## R18-2 — J1 reconstruction RESIDUE

The sole frozen J1 failure reproduces exactly:

| Reading | Result |
|---|---:|
| Row | `clean-20-03/client-2` |
| Causally joined corrections | 3,186 |
| Holds / skips / total non-unit | 32 / 17 / 49 |
| Skew histogram | `-28: 3,154`, `-27: 32` |
| Off-mode | `32 / 3,186 = 0.010043942247332079` |
| Width-boundary deviations | `+2: 16`, `-2: 16` |
| Trace-order anchor-change identities | 17 |
| Deterministic fixed-width filter responses | 16 |
| Causally unresolved non-unit intervals | 16 |

All 32 off-mode applications have exact non-unit trace identities, so the gate miss is real and not
rounding. But deterministic projector response is not itself proof of mechanism cause: same-Q
activations often do not change the anchor. Sixteen intervals therefore remain honestly unresolved.
R18-2's zero-unresolved requirement fails; the `0.01` acceptance bar is not loosened.

## R18-3 — J3 hard census RESIDUE

All 15 frozen unexplained hard corrections join uniquely from the frozen identity to the same-T
decoded correction and then to a causally prior, adjacent sent-command/estimator pair.

| Class | Count |
|---|---:|
| `scenario_known` | 0 |
| `branch_disagreement` | 0 |
| `stamp_transition` | 10 |
| `input_fill_transition` | 0 |
| `unresolved` | 5 |

The ten position hard events sit on exact non-unit command-stamp transitions. The five velocity hard
events remain unresolved (frozen IDs 1, 10, 11, 12 and 15). The archive contains no Q-to-local-L*
mapping, so branch evidence is unsupported rather than guessed by equal tick number. No exact
`command_missing` event governs any hard authoritative tick, so the correction-stream step is not
mislabelled as a server fill. R18-3's zero-unresolved requirement fails.

## R18-4 — route and disposition

The archive supports one bounded observation family: correction evidence can become active at an
exact non-unit command-stamp boundary. That family is insufficient to select or authorize a
mechanism because R18-2 leaves 16 non-unit intervals unresolved and R18-3 leaves five hard events
unresolved.

**Verdict: `residue`.** Stop D-3b mechanism fitting from R9. No row-18 runtime, trace, Unity, wire,
RTT, window, cadence, Simulation, protocol, h6, width-2, or threshold change follows. R9 cannot
validate a candidate derived from itself.

The governed successor is a docs-only, scope-bounded D-3b closure/route ruling. D-3b may be closed
administratively as activation landed, absorbing failure fixed, and residual routed; it may not be
called behaviorally fixed. The original clean soft/hard budget, designed absolute margin, cadence
goal, five velocity hard events, and B2-3 separate-process envelope remain unresolved. Further
clock/window work requires a separately reviewed D-3 successor capable of owning protocol atoms and
fresh evidence.

## Not claimed

- no D-3 behavioral PASS or D-11 parity PASS;
- no clean `soft <= 2.0/s` or thrust-bias `< 0.3` result;
- no proof that changing correction activation timing fixes closed-loop behavior;
- no reclassification of genuine in-course hard corrections as harmless scenario effects;
- no B2-3 separate-process envelope.
