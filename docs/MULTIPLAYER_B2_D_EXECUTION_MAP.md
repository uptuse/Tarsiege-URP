# Multiplayer — Phase B2 + D Execution Map

**Written:** 2026-08-01, against commit `32b2318` (working tree dirty, Phase A2 in flight).
**Authority chain:** invariants → [`MULTIPLAYER_DESIGN.md`](MULTIPLAYER_DESIGN.md) by `§C` anchor · sequence and
budgets → [`MULTIPLAYER_PLAN.md`](MULTIPLAYER_PLAN.md) · volatile status → `STATUS.generated.md`.

**This document holds decomposition only.** It is a work breakdown for Phase B2 and Phase D: a
dependency DAG, one isolated bundle per deliverable with exact files, types and tests, the
concurrency relation to Phase C, and per-bundle done criteria. It states no invariant of its own; a
disagreement between this file and `MULTIPLAYER_DESIGN.md` is a bug in this file.

**It records no measurement.** Every number below is a threshold to be met or a value to be produced,
never an observation. The only observations cited are from `MULTIPLAYER_B1_RESULT.md`, which is
frozen and quoted rather than re-derived.

**No gate in this document was executed while writing it.** The Unity MCP is not connected in the
session that produced this map, so every `mcp__unityMCP__*` step below is an instruction to the
implementer, not a result.

---

## §0 — Ground rules

These bind every bundle. A bundle that breaks one is not done, however green its own tests are.

### G1 — Frozen inputs are read-only

| Path | Status |
|---|---|
| `docs/MULTIPLAYER_B1_RESULT.md` | frozen — never edited, only cited |
| `docs/MULTIPLAYER_B1_PREREGISTRATION.md` | frozen — SHA-256 `8c0ecfda1b56e6ce…` is recorded in the r7 manifest |
| `Artifacts/multiplayer-b1-final-20260801-r7/**` | read-only — `analysis.json` and `manifest.json` are never regenerated in place |
| `docs/MULTIPLAYER_B1_OPUS_AUDIT.md`, `…_R3_AUDIT.md` | records, never edited |

New measurement goes to a **new** artifact directory and a **new** preregistration file, following
the discipline `Tools/b1-latency-matrix.sh` already enforces: manifest carrying commit, dirty flag,
Unity version, executable SHA-256 and preregistration SHA-256, written *before* the first counted
run, and an output directory that must be absent or empty.

Artifact naming: `Artifacts/multiplayer-<bundle>-<yyyymmdd>[-rN]/`.

### G2 — The protocol lane is a single-writer token

`Tools/check-simulation-boundary.sh` rule A2-006 pins `(surface_fingerprint, golden_sha256)` to the
**last** row of `Tools/boundary/a2/protocol-history.tsv`. Two bundles that both bump the version
cannot both be the last row, and the second to merge is silently wrong until the gate next runs. So
exactly one bundle at a time may touch any of:

- `Assets/Scripts/Simulation/**` compile-time constants, or any protocol-visible enum member
- `Assets/Scripts/Simulation/PlayerMovementState.cs` field layout
- any `[Rpc]` method or `NetworkVariable<T>` under `Assets/Scripts/Networking/**`
- `Tools/boundary/a2/{protocol-history,protocol-messages,codec-sizes}.tsv`
- `Tools/boundary/a2/golden/protocol-vectors.tsv`

A lane action is: bump `SimulationProtocol.Version`, append **one** `protocol-history.tsv` row,
regenerate the goldens, update the message and codec tables, and paste
`Tools/check-simulation-boundary.sh --print-fingerprint` output into the bundle's completion note.
Lane order is in §5. Bundles marked **lane-free** are designed to avoid it; that design constraint is
part of their specification, not a convenience.

### G3 — Every rejection and correction carries a machine-readable reason (§C13)

No bundle returns a bare `false`. D-0 delivers the code registry first for this reason.

### G4 — Host mode is never evidence (§C11)

Every authority or prediction gate runs one dedicated server plus at least two standalone clients.
Host appears only inside D-11, and only as the subject of a comparison.

### G5 — Both §C9 gates run before any claim

There are two, and they do not overlap:

```
Tools/boundary/boundary check                       # Roslyn; Runtime/** + Networking/**; ratcheted
Tools/check-simulation-boundary.sh --self-test      # must pass FIRST, or the lint below means nothing
Tools/check-simulation-boundary.sh                  # shell+rg; Simulation/** at zero tolerance, plus
                                                    # prefab policy, ID uniqueness, manifest coverage,
                                                    # protocol version/golden locking
```

New `Runtime`/`Networking` code must not raise any count in `Tools/boundary/baseline.json`. New
`Simulation` code is zero tolerance. `Assets/Tests/**` is inside neither gate's roots — which is what
makes test-only bundles cheap to land concurrently.

### G6 — The Unity MCP gate template

Run in order, after every script change in the bundle, and again before declaring it done:

1. `mcp__unityMCP__refresh_unity` — wait for compilation to settle.
2. `mcp__unityMCP__read_console` — zero `error CS`; zero unexpected exceptions; warnings within the
   §C9 allowlist and count baseline (`Tools/boundary/a2/evidence-baseline.tsv`).
3. `mcp__unityMCP__run_tests` — EditMode, with the bundle's filter (given per bundle).
4. `mcp__unityMCP__run_tests` — PlayMode, with the bundle's filter.
5. `mcp__unityMCP__read_console` again — a test that passes while throwing is not a pass (§C9).

**Known-acceptable failure, and the only one:** the pre-existing intentional unverified-licence guard
for `scifitrooper` in the full EditMode suite. Any second failure fails the bundle.

Where a bundle changes a prefab or a ScriptableObject, add `Tarsiege/Forge Prefabs` (via
`mcp__unityMCP__manage_editor`) and re-run steps 1–5, because A2-003 reads the policy out of the
prefab asset itself, not out of a table.

### G7 — Definition of Done

Every bundle answers the §C14 fifteen items in its completion note. A `Local-only` classification
still answers items 1–3 plus the five local-only conditions. An unanswered applicable item fails
review; it does not become deferred debt.

---

## §1 — The dependency DAG

```
                          ┌──────────────────────────────────────────────┐
   PHASE A2 (Codex)  ─────┤ Simulation asmdef · SimContext · pipeline ·   │
   in flight              │ RNG streams · typed adapters + [SimField] ·   │
                          │ stable IDs · protocol version · content      │
                          │ manifest · §C9 lint (both gates)             │
                          └───────┬──────────────────────────────────────┘
                                  │
        ┌─────────────────────────┼──────────────────────────┬───────────────────┐
        │                         │                          │                   │
        ▼                         ▼                          ▼                   ▼
   ┌─────────┐             ┌────────────┐              ┌──────────┐        ┌──────────┐
   │  B2-2   │             │   B2-1     │              │   D-0    │        │  D-10    │
   │attach.  │             │ in-process │              │diagnostic│        │ repeated │
   │sensitiv.│             │ shadow     │              │  spine   │        │ sessions │
   │ (grid)  │             │ (contract1)│              │ + LANE 1 │        │          │
   └────┬────┘             └─────┬──────┘              └────┬─────┘        └────┬─────┘
        │                        │                          │                   │
        │                        ▼                          ├──────────┐        │
        │                  ┌──────────┐                     ▼          ▼        │
        │                  │  B2-3    │                ┌────────┐ ┌────────┐    │
        │                  │separate- │                │  D-1   │ │  D-9   │    │
        │                  │process   │                │command │ │content │    │
        │                  │ matrix   │                │envelope│ │reject. │    │
        │                  │(contract2│                │+ fuzz  │ │        │    │
        │                  │ movement)│                │ LANE 2 │ └───┬────┘    │
        │                  └────┬─────┘                └───┬────┘     │         │
        │                       │                          │          │         │
        └───────────┬───────────┘                          ▼          │         │
                    │                                 ┌────────┐      │         │
                    │                                 │  D-2   │      │         │
                    │                                 │ clock  │      │         │
                    │                                 │ sync   │      │         │
                    │                                 └───┬────┘      │         │
                    │                                     │           │         │
                    │              ┌──────────────────────┼───────────┘         │
                    │              │                      │                     │
                    ▼              ▼                      ▼                     │
              ┌──────────────────────┐             ┌──────────┐                 │
              │        D-3           │             │   D-6    │                 │
              │ owner prediction +   │             │baselines │                 │
              │ reconciliation +     │             │ LANE 5   │                 │
              │ attachment mitigation│             └────┬─────┘                 │
              │      LANE 3          │                  │                       │
              └──────────┬───────────┘                  ▼                       │
                         │                        ┌──────────┐                  │
                         │                        │   D-7    │                  │
                         │                        │late join │                  │
                         │                        └──────────┘                  │
                         │                                                      │
                         └──────────────────┬───────────────────────────────────┘
                                            ▼
                                      ┌──────────┐
                                      │  D-11    │
                                      │ host /   │
                                      │dedicated │
                                      │ parity   │
                                      └──────────┘

   ── blocked on PHASE C ────────────────────────────────────────────────────────
   PHASE C delivers: C-a widened aggregate · C-b three-layer side effects +
                     commit adapter · C-c classification analyzer · C-d entity
                     lifecycle SERVICE · C-e contract 1 proof
        │
        ├── C-b ──► D-4 stage 2 (ledger → commit adapter wiring)
        ├── C-b, C-d, D-4 ──► D-5 predicted projectile merge/cancel   LANE 6
        ├── C-b, C-d, D-4 ──► D-8 spawn/despawn ordering
        └── C-a ──► B2-3 re-run against the widened aggregate (second artifact)

   ── LANE ORDER (§5): D-0 ▸ D-1 ▸ D-3 ▸ D-4 ▸ D-6 ▸ D-5 ▸ D-9 ──────────────────
   ── LANE-FREE by design: B2-1, B2-2, B2-3, D-2, D-7, D-8, D-10, D-11 ──────────
```

**The two structural facts this DAG encodes.**

1. **B2 gates only the attachment mitigation, not all of D.** The B2 divergence envelope sizes the
   quantization grid inside D-3 and nothing else. Command validation, clock sync, baselines, late
   join, content rejection, spawn ordering and repeated sessions have no B2 edge at all. Sequencing
   the whole of D behind B2 would idle most of the phase for one measurement.
2. **Phase C blocks three D bundles, not D.** C owns the widened aggregate, the commit adapter and
   the entity lifecycle *service*. Only the bundles that consume a committed effect or an entity
   lifecycle record wait on it — D-4 stage 2, D-5, D-8. Everything else runs alongside, provided it
   predicts nothing C owns.

---

## §2 — Concurrency with Phase C

| Bundle | Concurrent with C | Blocked by | Reason |
|---|:-:|---|---|
| **B2-1** shadow motor | ✅ | — | movement adapter + `ExactStateHash` landed in A2; test assembly only |
| **B2-2** attachment grid | ✅ | — | test-only; drives `PlayerMotor.Tick` directly; no gate roots touched |
| **B2-3** separate-process, movement-only | ✅ | B2-1 | adds no network message; comparison is offline over NDJSON |
| **B2-3** re-run, full aggregate | ❌ | C-a | needs the widened aggregate to be worth re-measuring |
| **D-0** diagnostics spine | ✅ | A2 lane clear | pure additive registry |
| **D-1** command envelope + fuzz | ✅ | D-0 | needs reason codes to reject with |
| **D-2** clock sync | ✅ | D-1 | the acceptance window needs a command that carries a tick |
| **D-3** prediction + attachment mitigation | ✅ **movement only** | B2-1, B2-2, B2-3, D-1, D-2 | may predict `PlayerMotor` state only; predicting health, energy or weapons before C's aggregate lands re-creates the boundary C exists to remove |
| **D-4** event keys — stage 1 (ledger) | ✅ | D-0 | pure data structure in `Tarsiege.Simulation` |
| **D-4** event keys — stage 2 (wiring) | ❌ | C-b | the commit adapter is the thing it wires to |
| **D-5** projectile merge/cancel | ❌ | C-b, C-d, D-4 | needs a real `IEntityLifecycle`; today only `NoopLifecycle` in tests exists |
| **D-6** baselines | ✅ | D-2 | baseline validity is expressed in ticks |
| **D-7** late join | ✅ | D-6, D-9 | admission requires baseline-applied ∧ content-compatible |
| **D-8** spawn/despawn ordering | ❌ | C-b, C-d, D-4 | ordering is *relative to committed effects*, which C-b owns |
| **D-9** content rejection | ✅ | D-0 | `SimulationContentManifest` and `ContentHash256` already exist |
| **D-10** repeated sessions | ✅ | — | tests + harness; domain reload is already disabled |
| **D-11** host/dedicated parity | ⚠️ partial | D-3, D-10 | buildable now; its *pass* is defined by which gates exist to compare |

**The one hard co-ordination point with C.** D-3 and C-a both want to grow the set of state that is
captured, restored and hashed. D-3 must restrict itself to `PlayerMotorStateAdapter` and register no
second adapter; C-a owns adapter registration order. `ComposedStateAdapterRegistry.Seal()` sorts by
`ComponentTypeId`, so registration order is not load-bearing — but the *set* is, because
`ExactStateHash` includes every registered adapter. Two branches adding adapters concurrently produce
two different hashes for the same state. Assign adapter IDs from a single list; `PlayerMotorStateAdapter`
holds `ComponentTypeId(1)`.

---

## §3 — The bundles

Template: **Question · Blocked by / Unblocks · Files · Types · Tests · Harness · MCP gate · Done ·
Hazards.** "New" and "Modified" paths are the complete file set for the bundle; anything outside it
is out of scope.

---

### B2-1 — Shadow motor, tick sync, and the in-process divergence envelope

**Question.** Given identical initial state and an identical command tape, do two independently
stepped instances of the permanent motor produce identical `ExactStateHash` sequences — and once
perturbed, how fast do they come apart? This is §C10 contract 1 plus the scaffolding half of
contract 2.

**Blocked by:** nothing. **Unblocks:** B2-3, D-3.

**Files — new**
- `Assets/Tests/PlayMode/ShadowDivergenceHarness.cs`
- `Assets/Tests/PlayMode/ShadowDivergenceTests.cs`

**Files — modified:** none. Lane-free.

**Types** (namespace `Tarsiege.Tests`)
- `readonly struct MotorCommand { Vector2 Move; bool Space; bool Ski; }`
- `readonly struct ShadowSample { long Tick; ulong ExactHash; ulong DiagnosticHash; PlayerMovementState State; }`
- `readonly struct PerturbationModel { float PositionEpsilonMetres; float VelocityEpsilonMetresPerSecond; int InjectAtTick; }`
- `readonly struct DivergenceEnvelope { int FirstExactHashMismatchTick; int FirstDiagnosticHashMismatchTick; int FirstAttachedFlipTick; int AttachedFlipCount; float AttachedFlipsPerSkiMinute; float MaxPositionDeltaMetres; int FirstTwoMetreBreakTick; }`
- `static class ShadowDivergenceHarness` — `List<ShadowSample> Run(Vector3 start, IReadOnlyList<MotorCommand> tape, in PerturbationModel model)`, `DivergenceEnvelope Compare(IReadOnlyList<ShadowSample>, IReadOnlyList<ShadowSample>)`, `string FormatTable(IReadOnlyList<(float epsilon, DivergenceEnvelope)>)`

Consumes, unchanged: `PlayerMotorStateAdapter` (`ComponentTypeId(1)`),
`ComposedStateAdapterRegistry.ExactStateHash()` / `.DiagnosticStateDigest()`,
`PlayerMovementStateCodec`, `PlayerMotor.Tick(float)`, `PlayerMotor.CaptureSimulationState()` /
`RestoreSimulationState(in)`.

**Tests** — `Assets/Tests/PlayMode/ShadowDivergenceTests.cs`
- `IdenticalStart_ProducesIdenticalExactHashesForEveryTick` — the gate. Fails ⇒ every row below is noise.
- `CaptureAtTickK_RestoreAndReplay_ReproducesTheHashSequence` for k ∈ {early-grounded, mid-air, mid-carve, one tick after a detach} — §C10 contract 1, and a failure must name the missing field.
- `PerturbedShadow_ReportsEnvelopeAcrossTheEpsilonGrid` — measurement; gates only on tape validity.
- `DiagnosticDigestMismatch_NeverPrecedesExactMismatch` — quantization can only be coarser than exact.
- `TapeExercisesEveryAttachmentTransition` — asserts ≥1 detach, ≥1 reattach, >0 airborne ticks, >0 ski ticks.

**Harness/artifact.** `Artifacts/multiplayer-b2-shadow-<date>/envelope.json`, written by the test via
`Debug.Log` capture or a `[OneTimeTearDown]` writer; schema `{schema, commit, unity, tape_ticks, rows:[{epsilon, …DivergenceEnvelope}]}`.

**MCP gate.** Steps 1–5 with `mcp__unityMCP__run_tests` PlayMode filter
`Tarsiege.Tests.ShadowDivergenceTests`, plus the full PlayMode suite once at the end.

**Done**
1. Identical-state runs match bit-for-bit on `ExactStateHash` for every tick of a ≥960-tick tape.
2. Capture/restore round-trips at all four k values.
3. `envelope.json` exists, with per-epsilon first-flip tick, flips per ski-minute, ticks-to-2 m.
4. `DiagnosticStateDigest` never reports a mismatch earlier than `ExactStateHash`.
5. Both §C9 gates clean; MCP gate clean; §C14 answered.

**Hazards.** `GroundProbe` issues **static** `Physics.SphereCast`/`Raycast` against the default
physics scene (`GroundProbe.cs`, and documented at `AttachmentDeterminismTests.cs:20-29`), so two live
bodies cannot be isolated by `PhysicsScene` and a second capsule perturbs the first. Runs are
therefore **sequential in one scene**, exactly as `AttachmentDeterminismTests.RunTrace` already does.
Per §C10 this makes B2-1 *unit-test scaffolding*: it cannot see ordering, avatar-vs-avatar collision
or projectile interaction. B2-3 is the real contract-2 measurement, and B2-1 must say so in its
completion note.

---

### B2-2 — Attachment sensitivity grid (sizes the D-3 quantum)

**Question.** At what perturbation magnitude does `_attached` flip, and what quantum applied to the
predicate *inputs* drives the flip rate to zero at that magnitude? The plan's primary attachment
mitigation stands or falls on this number.

**Blocked by:** nothing. **Unblocks:** D-3.

The continuous quantities that drive the discrete branch, precisely:

| Quantity | Site |
|---|---|
| `gapNow = here.y - nowHit.point.y` | `PlayerMotor.cs:780` |
| `gapAhead = predicted.y - aheadHit.point.y` | `PlayerMotor.cs:781` |
| `gapAhead - gapNow > detachClearance` (0.05 m) | `PlayerMotor.cs:782` |
| `excess = gap - restingGap` vs `surfaceSnapMaxGap` (0.5 m) / `surfaceSnapDeadband` | `PlayerMotor.cs:806-813` |
| `effectiveGrounded && skiHeld` latch | `PlayerMotor.cs:512-513` |
| `_reattachTimer` (`reattachLockout` 0.1 s), `_groundExemptTimer` | `PlayerMotor.cs:446-453` |
| `n.y`, `GroundAngle` | `GroundProbe` |

**Files — new**
- `Assets/Tests/PlayMode/AttachmentQuantizationGridTests.cs`

**Files — modified:** none. `Assets/Tests/PlayMode/AttachmentDeterminismTests.cs` is **left alone** —
it is the B1-era self-reproducibility probe and its meaning is a record.

**Types** (test-local, promoted to shipping code by D-3)
- `static float Quantize(float value, float quantum)` — round-half-away-from-zero, byte-identical in
  behaviour to `StateHashBuilder.AppendQuantized` (`SimulationState.cs:97-109`). D-3's
  `PredicateQuantizer` must later agree with it, and a D-3 test asserts that.
- `readonly struct GridCell { float Epsilon; float Quantum; int AttachedFlipCount; float FlipsPerSkiMinute; int FirstFlipTick; float MaxPositionDeltaMetres; int TicksToTwoMetres; }`

**Tests**
- `TapeExercisesEveryAttachmentTransition` — **first, and it gates.** ≥1 detach, ≥1 reattach, >0
  airborne ticks, >0 ski ticks. The existing probe asserts only `skiTicks > 0`
  (`AttachmentDeterminismTests.cs:287`); a tape that skis but never detaches yields a clean sweep of
  zeros that reads as "the branch is robust", which is the most dangerous false green available here.
- `SelfReproducible_UnderTheGridTape`
- `AttachmentFlips_ByEpsilonAndCandidateQuantum` — the sweep, ε ∈ {1e-6, 1e-5, 1e-4, 1e-3, 1e-2} × q ∈ {0 (off), 1e-3, 5e-3, 1e-2, 2.5e-2, 5e-2}.
- `RecommendedQuantum_IsBelowTheHardCorrectionThreshold` — the smallest q with zero flips at the largest ε must leave a positional error well under the 2 m hard-correction threshold, or the mitigation costs more than it buys.

**Harness/artifact.** `Artifacts/multiplayer-b2-attachment-<date>/grid.json` —
`{schema, commit, unity, tape:{ticks, ski_ticks, detaches, reattaches}, cells:[GridCell…], recommendation:{quantum, survives_epsilon, residual_flips_per_ski_minute}}`.

**MCP gate.** Steps 1–5, PlayMode filter `Tarsiege.Tests.AttachmentQuantizationGridTests`.

**Done**
1. Grid recorded for the full ε × q cross product; no cell missing.
2. Tape validity gate green.
3. A **recommended quantum is named**, with the ε it survives and the residual flip rate.
4. **If no q in the grid reaches zero flips at ε = 1e-3, the bundle's output is an off-ramp
   trigger**, recorded as such: D-3 plans the fallback (server-confirmed transitions with a local
   grace window) instead of the primary mitigation. The bundle succeeds by producing a decision, not
   by producing a green.

**Hazards.** Requires the forged `Assets/Resources/Data/Armors/Light.asset`; absent, the test must
fail loudly rather than skip (the existing probe's `Assert.IsNotNull` pattern). Quantizing predicate
inputs changes ski feel; the recommendation must be sanity-checked against `MovementTests` and
`ArmorTierTests` before D-3 applies it to shipping code.

---

### B2-3 — Separate-process shadow across the latency matrix (§C10 contract 2)

**Question.** Two processes, same build, same commands: what is the divergence envelope and the
`_attached` disagreement rate across the B1 latency matrix? **This measures; it does not claim
cross-process bit identity, and nothing downstream may depend on identity** (§C10).

**Blocked by:** B2-1. **Unblocks:** D-3. **Re-run blocked by:** C-a.

**Files — new**
- `Assets/Scripts/Networking/Evidence/ShadowSimulationProbe.cs` — `Tarsiege.Networking.ShadowSimulationProbe`
- `Assets/Scripts/Networking/Evidence/B2ShadowTape.cs` — the deterministic command tape
- `Tools/b2-shadow-matrix.sh` — mirrors `Tools/b1-latency-matrix.sh` (manifest-first, sequential client launch, refuses a non-empty output directory)
- `Tools/analyze-b2.py`, `Tools/test-analyze-b2.py` — mirrors `analyze-b1.py` / `test-analyze-b1.py`
- `docs/MULTIPLAYER_B2_PREREGISTRATION.md` — frozen and hashed before the first counted run

**Files — modified**
- `Assets/Scripts/Runtime/Net/TarsiegeProtocol.cs` — `TraceSchemaVersion` 1 → 2 (trace schema only; **not** the §C8 protocol surface)

Reuses unchanged: `B1ScenarioTimeline` (already factored out and unit-tested by
`Assets/Tests/EditMode/Networking/B1ScenarioTimelineTests.cs`), `NetworkTraceRecorder.RecordEvidence`,
the `-b1Scenario` install pattern at `B1ScenarioCoordinator.cs:62-78`.

**Lane-free by design.** The probe adds **no `[Rpc]` and no `NetworkVariable`**: it runs a second,
detached, non-networked `PlayerMotor` in each process, seeded from the authoritative capture at
scenario start, stepped from the same tape at the same tick. Comparison happens offline in
`analyze-b2.py` across the server and client NDJSON. That is what keeps B2-3 out of the protocol lane
and therefore concurrent with everything else.

**Types**
- `ShadowSimulationProbe` — installed by `-b2Scenario=shadow-course`, `[RuntimeInitializeOnLoadMethod(AfterSceneLoad)]`; emits `b2_shadow_sample` (`tick`, `exact_hash`, `diag_hash`, `attached`, `x/y/z`, `vx/vy/vz`) and `b2_seeded` (the capture it started from).
- `B2ShadowTape` — `MotorCommand At(long tick)`, phase boundaries from `B1ScenarioTimeline`.

**Tests**
- `Assets/Tests/EditMode/Networking/B2ShadowTapeTests.cs` — `TapeIsPureFunctionOfTick`, `TapeCoversEveryAttachmentTransition`
- `Tools/test-analyze-b2.py` — `test_divergence_alignment_is_by_scenario_tick_not_ordinal`, `test_missing_shadow_sample_is_a_failure_not_a_gap`, `test_analyzer_refuses_host_topology`

**Harness/artifact.** `Artifacts/multiplayer-b2-matrix-<date>-rN/` with the B1 layout
(`manifest.json`, `analysis.json`, `runs/<condition>-NN/{server,client-1,client-2}.ndjson`).
Conditions: the same eight as B1 plus `calibration-0`, three fresh-process repetitions each.

**MCP gate.** Steps 1–5 with EditMode filter `Tarsiege.Tests.Networking`, then
`Tools/build-multiplayer.sh server && Tools/build-multiplayer.sh client` and the matrix run. No run
counts against a dirty console (§C9).

**Done**
1. `docs/MULTIPLAYER_B2_PREREGISTRATION.md` frozen and its SHA-256 in the manifest before run 1.
2. Per condition: p50/p95/max position divergence at Δtick ∈ {1, 4, 8, 16, 32, 64}; `_attached`
   disagreement rate per ski-minute; first tick past 2 m; `DiagnosticStateDigest` mismatch rate.
3. The report states in as many words that bit identity is **not** claimed (§C10).
4. Labelled **movement-only aggregate**; a re-run after C-a is scheduled as a second artifact.
5. Analyzer refuses to emit a pass for a host-topology run (§C11).

**Hazards.** The shadow motor must not be a `NetworkObject` and must not collide with the real
avatar — `B1ScenarioCoordinator.DisableScenarioPlayerCollisions` shows the pattern, but the cheaper
answer is a layer with no collision matrix entry. A shadow that participates in physics contaminates
the very measurement it exists to take.

---

### D-0 — Diagnostics spine and the reason-code registry (§C13) · **LANE 1**

**Question.** What is the machine-readable vocabulary every rejection, correction and cancel uses?
Without it, D's failures manifest only as "netcode feels bad" and the first bad tick is
undiagnosable at 60 Hz.

**Blocked by:** A2 lane clear. **Unblocks:** all of D.

**Files — new**
- `Assets/Scripts/Simulation/SimulationDiagnosticCodes.cs`
- `Assets/Scripts/Simulation/ComponentDivergenceReport.cs`
- `Assets/Tests/EditMode/SimulationDiagnosticCodeTests.cs`

**Files — modified**
- `Assets/Scripts/Simulation/SimulationState.cs` — `ComposedStateAdapterRegistry.TryFindFirstDivergingComponent(IReadOnlyList<byte[]> theirs, out ComponentDivergence)`
- `Assets/Scripts/Networking/Bootstrap/NetworkTraceRecorder.cs` — `RecordDiagnostic(SimDiagnosticCode code, params (string, object)[] fields)`
- **Lane:** `SimulationProtocol.Version` → 2, `protocol-history.tsv` +1 row, `golden/protocol-vectors.tsv` regenerated

**Types**
- `enum SimDiagnosticCode : ushort` — protocol-visible, append-only, numbered like `SimStage`
  (`SimulationPipeline.cs:6-20` sets the precedent: "Numeric values are protocol-visible ordering.
  Append-only; never renumber."). One member per §C13 bullet:
  `CommandMissing=1, CommandDuplicate=2, CommandStale=3, CommandFuture=4, CommandRateExcessive=5,
  CommandByteLimit=6, CommandRangeInvalid=7, CommandSenderMismatch=8, CommandNonFinite=9,
  StateHashMismatchByComponent=10, PositionThreshold=11, VelocityThreshold=12, AttachmentThreshold=13,
  ContentHashMismatch=14, ProtocolVersionMismatch=15, PredictedArtifactMergeTimeout=16,
  PredictedArtifactCancelled=17, EventDuplicateSuppressed=18, BaselineMissing=19, BaselineInvalid=20,
  BaselineRecoveryRateExceeded=21, RelevanceTransition=22, ServerTickOverrun=23,
  RollbackDepthExceeded=24, LateJoinNotReady=25, DespawnOrderingViolation=26`
- `readonly struct ComponentDivergence { ComponentTypeId Component; ushort SchemaVersion; SimDiagnosticCode Code; float ErrorMagnitude; int ByteOffset; }` — §C6: "Diagnostics report the first differing component and its typed error values, not merely that a hash differed."

**Tests**
- `DiagnosticCodes_AreUniqueAndNonZero`
- `DiagnosticCodes_CoverEverySectionC13Reason` — a table test enumerating the §C13 bullets; a new bullet with no code fails.
- `FirstDivergingComponent_NamesTheComponentAndTheTypedError`
- `FirstDivergingComponent_OnIdenticalState_ReportsNone`

**MCP gate.** Steps 1–5, EditMode filter `Tarsiege.Tests.Simulation`.

**Done**
1. Every §C13 bullet has exactly one code; no code is orphaned.
2. Divergence report names component, schema version and typed error, not a bare hash.
3. Lane action complete; `--print-fingerprint` output in the completion note; A2-004 and A2-006 green.

---

### D-1 — Command envelope, validation, and fuzzing · **LANE 2**

**Question.** What exactly does a `PlayerCommand` look like on the wire, and what does the server do
with every malformed, duplicated, out-of-range, over-rate and over-size variant of it? The plan puts
this **first** in D, before prediction.

**Blocked by:** D-0. **Unblocks:** D-2, D-3, D-6.

**The defect this bundle closes.** `NetworkPlayerOwnership.SubmitInputRpc` currently validates and
then **mutates avatar state inside the transport callback** (`NetworkPlayerOwnership.cs:261-264`:
`_avatar.SetExternalInput(...)`, `ServerScenarioPhase = …`). §C16 is explicit: "Network callbacks only
validate, parse, and enqueue bounded data. Simulation consumes it at named §C3 tick boundaries. No
exceptions." Today's path is acceptable scaffolding for an unpredicted B1 run and is unsurvivable
once reconciliation exists.

**Files — new**
- `Assets/Scripts/Simulation/PlayerCommand.cs`
- `Assets/Scripts/Simulation/PlayerCommandValidator.cs`
- `Assets/Scripts/Networking/Players/PlayerCommandQueue.cs`
- `Assets/Tests/EditMode/PlayerCommandCodecTests.cs`
- `Assets/Tests/EditMode/PlayerCommandValidatorTests.cs`
- `Assets/Tests/EditMode/PlayerCommandFuzzTests.cs`
- `Assets/Tests/EditMode/Networking/CommandIngressDisciplineTests.cs`

**Files — modified**
- `Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs` — `SubmitInputRpc` takes a packed byte payload (current + previous 3, §C2 redundancy) and does parse-and-enqueue only
- **Lane:** message 1's signature changes → `protocol-messages.tsv` row 1 (`max_size_bytes`, `schema_fingerprint`), `codec-sizes.tsv` +rows, `SimulationProtocol.Version` → 3, history +1, goldens regenerated

**Types** (namespace `Tarsiege.Simulation`)
- `readonly struct PlayerCommand { uint Tick; ushort Sequence; sbyte MoveX; sbyte MoveY; ushort Yaw; short Pitch; byte Buttons; }` — quantized input only. Never displacement, never a hit result (§C15.2).
- `[Flags] enum CommandButton : byte { None=0, Jet=1, Ski=2, Fire=4 }`
- `static class PlayerCommandCodec { const int ByteSize = 12; byte[] Serialize(in PlayerCommand); PlayerCommand Deserialize(ReadOnlySpan<byte>); }` — mirrors `PlayerMovementStateCodec` so A2-006's codec-size arithmetic applies unchanged
- `static class SequenceMath { bool IsNewer(ushort candidate, ushort baseline); int Distance(ushort a, ushort b); }` — 16-bit wrap comparison, replacing the ad-hoc `unchecked((int)(candidate - baseline)) > 0` at `NetworkPlayerOwnership.cs:289`
- `readonly struct CommandAcceptanceLimits { ushort MaxCommandsPerSecond; uint MaxBytesPerSecond; byte MaxRedundantCopies; byte MaxHeldRepeatTicks; }` — carried on `SimulationConfig`, not as compile-time constants (see §7 open item 3)
- `sealed class PlayerCommandValidator { CommandValidationResult Accept(in PlayerCommand, uint serverTick); }`
- `readonly struct CommandValidationResult { bool Accepted; bool WasDuplicate; SimDiagnosticCode Code; }`
- `sealed class PlayerCommandQueue` (namespace `Tarsiege.Networking`) — bounded ring; overflow drops the **oldest** and counts it under a code

**Tests**
- Codec: `RoundTripsCanonicalBytes`, `ByteSizeMatchesTheGoldenVector`, `DequantizationStaysInsideTheDeclaredRange`, `SequenceWrap_ComparesCorrectlyAcrossTheUShortBoundary`
- Validator: `DuplicateSequence_IsDiscardedIdempotently`, `SenderMismatch_YieldsCommandSenderMismatch`, `NonFiniteOrOutOfRange_YieldsItsOwnCode`, `RateLimitExceeded_YieldsCommandRateExcessive`, `ByteLimitExceeded_YieldsCommandByteLimit`, **`MissingCommand_RepeatsHeldInputWithinBound_ButNeverSynthesizesAPressedEdge`** (§C16's sharpest rule — a re-sent edge fires a second shot)
- Fuzz: `RandomPayloads_NeverThrow_AndAlwaysYieldACode` — 100 000 payloads from `DeterministicRng` (never `System.Random`, §C7), asserting: no exception, no unbounded allocation, every rejection coded, no accepted command carrying an out-of-range value
- Ingress: `SubmitInputRpc_EnqueuesOnly_AndMutatesNoAvatarState`

**MCP gate.** Steps 1–5, EditMode filters `Tarsiege.Tests.Simulation` and `Tarsiege.Tests.Networking`;
then the full EditMode suite, then PlayMode `MovementTests` + `ArmorTierTests` to prove gameplay is
untouched.

**Done**
1. The RPC mutates nothing outside the queue — test-proven, not reviewed.
2. Fuzzer: 100 000 malformed payloads, zero exceptions, zero invalid acceptances, every rejection coded.
3. Duplicate and stale replay are idempotent: re-delivering an accepted command changes no state.
4. Redundancy: a packet carrying current + 3 previous accepts each exactly once; re-delivery is a no-op.
5. Pressed edges never repeat — asserted on `WeaponController.Fired` invocation count.
6. Lane action complete; A2-006 and A2-007 green with the new sizes.

---

### D-2 — Clock sync, acceptance windows, missing-command policy · lane-free

**Question.** Which tick does a command belong to, how far ahead and behind will the server accept
one, and what happens to the ticks where none arrives?

**Blocked by:** D-1. **Unblocks:** D-3, D-6.

**The defect this bundle closes.** Commands are currently paced off
`Time.realtimeSinceStartupAsDouble` (`NetworkPlayerOwnership.cs:158,174`), not the network tick, and
the server's acceptance test is sequence-ordering only. An acceptance *window* expressed in wall-clock
seconds is meaningless to a peer whose clock is the thing under test.

**Files — new**
- `Assets/Scripts/Simulation/SimClockSync.cs`
- `Assets/Tests/EditMode/SimClockSyncTests.cs`
- `Assets/Tests/EditMode/Networking/CommandSendCadenceTests.cs`

**Files — modified**
- `Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs` — send from `NetworkManager.NetworkTickSystem.Tick`, not `Update`; stamp `PlayerCommand.Tick` from the estimator

**Lane-free by design.** The window values live on `SimulationConfig` (hashed as §C8 content), **not**
as `Assets/Scripts/Simulation` compile-time constants — a `public const` there would move the A2-006
surface fingerprint and force a version bump for a tuning value. See §7 open item 3 for the gap this
exposes.

**Types**
- `readonly struct CommandAcceptanceWindow { byte FutureTicks; byte StaleTicks; }` — derived from §C2: max accepted rewind 12 ticks, max rollback depth 16, command history 128
- `static class TickWindow { bool IsWithin(uint serverTick, uint commandTick, in CommandAcceptanceWindow, out SimDiagnosticCode); }` — wrap-safe over `uint`
- `sealed class ClientTickEstimator { uint EstimateSendTick(uint observedServerTick, double rttSeconds); }` — bounded slew, never a jump; reports slew magnitude through `ISimDiagnostics`
- `enum MissingCommandPolicy : byte { HoldLastInput = 1, ZeroInput = 2 }` — held values may repeat for at most `MaxHeldRepeatTicks`; pressed edges are never synthesized (§C16)

**Tests**
- `FutureCommandBeyondWindow_IsRejectedAsCommandFuture`
- `StaleCommandBeyondWindow_IsRejectedAsCommandStale`
- `WindowBoundaries_AreInclusiveExactlyOnce`
- `TickWrap_AcrossTheUIntBoundary_DoesNotInvertTheWindow`
- `Estimator_SlewsWithinBound_AndNeverJumps`
- `MissingCommand_HoldsInputForAtMostNTicks_ThenZeroes`
- `OwnerSendsAtMostOneCommandPerGameTick` (§C16)
- `ThirtyEightTickServerStall_ClassifiesEveryArrivingCommand` — the impaired-150 regression, §4 R1

**MCP gate.** Steps 1–5; EditMode filters `Tarsiege.Tests.Simulation`, `Tarsiege.Tests.Networking`.

**Done**
1. Acceptance is expressed and tested in **ticks**, not seconds.
2. At most one command per game tick, proven from a trace.
3. Missing-command behaviour is bounded, coded, and never fabricates an edge.
4. The §4 R1 regression replay classifies every command; nothing is dropped without a code.

---

### D-3 — Owner prediction, reconciliation, and the attachment mitigation · **LANE 3**

**Question.** Does zero-input-delay owner movement (§C15.6) hold across the B1 latency matrix within
the correction budgets, with `_attached` stable under the B2 divergence envelope?

**Blocked by:** B2-1, B2-2, B2-3, D-1, D-2, D-0. **Unblocks:** D-11.

**Files — new**
- `Assets/Scripts/Simulation/PredicateQuantizer.cs`
- `Assets/Scripts/Networking/Players/OwnerPredictionController.cs`
- `Assets/Scripts/Networking/Players/OwnerCorrectionMessage.cs`
- `Assets/Tests/EditMode/PredicateQuantizerTests.cs`
- `Assets/Tests/PlayMode/OwnerPredictionTests.cs`
- `Tools/d3-prediction-matrix.sh`, `Tools/analyze-d3.py`, `Tools/test-analyze-d3.py`
- `docs/MULTIPLAYER_D3_PREREGISTRATION.md`

**Files — modified**
- `Assets/Scripts/Runtime/Movement/PlayerMotor.cs` — quantize `gapNow`/`gapAhead` before the `detachClearance` comparison (`:780-782`) and `excess` before the snap gates (`:806-813`); quantum comes from `SimulationConfig`, never a literal
- `Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs` — delete the PHASE 1 scaffolding block and `WarnIfOwnerAuthoritativeMovement` (`:371-385`), whose comment cites a phase number that no longer exists
- `Assets/Resources/Prefabs/Player/Player.prefab` — `NetworkEntityPolicyAuthoring.simulation` `ServerOnly` → `OwnerPredicted`
- `Tools/boundary/a2/network-prefabs.tsv` — the Player row's `simulation` cell, and its note. The file already anticipates this: *"a move to OwnerPredicted is a policy change and belongs in this diff."*
- **Lane:** new message → `protocol-messages.tsv` +1 row, `SimulationProtocol.Version` → 4, history +1, goldens regenerated

**Types**
- `static class PredicateQuantizer { float Quantize(float value, float quantum); }` — same rounding as `StateHashBuilder.AppendQuantized`
- `sealed class OwnerPredictionController` — `CommandHistoryBuffer` (128 ticks, §C2), rollback depth 16 ticks, `ApplyCorrection(in OwnerCorrection)`: restore through `PlayerMotorStateAdapter.Restore`, replay unacknowledged commands through `PlayerMotor.Tick`, emit one coded correction record per application
- `readonly struct OwnerCorrection { uint AuthoritativeTick; ushort LastAcceptedSequence; ReadOnlyMemory<byte> MovementState; }` — §C16: "Owner correction carries the authoritative tick and the last accepted command sequence, so the client knows exactly what to replay from." Delivery **Unreliable** — replaceable state, superseded every tick. Max size ≥ `PlayerMovementStateCodec.ByteSize + 8`.
- `enum CorrectionKind : byte { None = 1, SoftBlend = 2, HardSnap = 3 }`

**Tests**
- EditMode `PredicateQuantizerTests`: `MatchesStateHashBuilderRounding`, `IsIdempotent`, `IsSymmetricAboutZero`, `RejectsNonPositiveQuantum`
- PlayMode `OwnerPredictionTests`:
  - `ReplayAfterCorrection_ConvergesWithinTheRollbackWindow`
  - `CorrectionAtTickK_ProducesTheSameStateAsUninterruptedSimulation`
  - `BacklogBeyondMaxRollback_SnapsWithRollbackDepthExceeded` — §4 R2
  - `QuantizedPredicates_HoldAttachmentAcrossTheB2Epsilon` — consumes B2-2's recommended quantum
  - `OwnerRendersInputWithinOneTick` — §C15.6
  - `PredictionAndAuthorityCallTheSameIntegrator` — §C15.1

**Harness/artifact.** `Tools/d3-prediction-matrix.sh` reruns the eight B1 conditions **plus**
`impaired-150` as a named regression, under `docs/MULTIPLAYER_D3_PREREGISTRATION.md`, into
`Artifacts/multiplayer-d3-matrix-<date>-rN/`. Same topology as B1: one dedicated server, two
standalone clients, never host.

**MCP gate.** Steps 1–5; EditMode `Tarsiege.Tests.Simulation` + `Tarsiege.Tests.Networking`; PlayMode
full suite (`MovementTests`, `ArmorTierTests`, `FixedStepEquivalenceTests`,
`AttachmentDeterminismTests`, `OwnerPredictionTests`) — the quantizer touches the motor, so the
existing movement gates are the regression net. Then `Tarsiege/Forge Prefabs` and re-run, because
A2-003 reads the policy out of the prefab.

**Done**
1. Zero input delay on own movement, proven from a trace, not asserted.
2. `PlayerMotor.Tick` is the sole infantry integrator on both the predicted and the authoritative path (§C15.1).
3. Across all eight conditions: soft corrections < 2/s; hard snaps < 1 per 10 player-minutes; client prediction + net ≤ 3 ms p95.
4. `impaired-150` re-run: max unexpected authoritative discontinuity ≤ 2.0 m; every correction above the soft threshold carries a code.
5. Server tick overrun remains zero-tolerance; a recurrence fires the §C2 terminal path with a reason code rather than silent catch-up.
6. `FixedStepEquivalenceTests` still green — the 2 × 120 Hz golden course is the §C2 substep contract and the quantizer must not move it.
7. Lane action complete; A2-003 green against the re-forged prefab.

**Hazards.** The quantum is a gameplay-visible change to ski feel. If `MovementTests` or the golden
course shifts, the quantum is too coarse and the fallback (server-confirmed transitions with a local
grace window) is the correct response — not a wider tolerance on the golden course.

---

### D-4 — Event keys, dedup, and the confirmation frontier (§C5) · **LANE 4** · two-stage

**Question.** How does a committed effect fire exactly once locally, under both rollback replay and
reliable retransmission — and for how long must its key be retained?

**Blocked by (stage 1):** D-0. **Blocked by (stage 2):** C-b. **Unblocks:** D-5, D-8.

**Files — new (stage 1)**
- `Assets/Scripts/Simulation/CommittedEventLedger.cs`
- `Assets/Tests/EditMode/CommittedEventLedgerTests.cs`

**Files — modified (stage 1)**
- `Assets/Scripts/Simulation/SimulationCapabilities.cs` — `SimulationEventKey` (see the open defect below)
- **Lane:** the key's shape is protocol-visible → `SimulationProtocol.Version` → 5, history +1, goldens regenerated

**Files — modified (stage 2, after C-b)**
- the commit adapter C-b delivers — translate confirmed domain events into VFX, audio, UI, telemetry and progression; simulation never calls the static `GameEvents` bus (§C5)

**The open defect this bundle must decide.** `SimulationEventKey`
(`SimulationCapabilities.cs:140-178`) is `(Source, Tick, ActionSequence, PerActionOrdinal)`. Two
problems:

1. **No event type.** Two *different* event types from the same source, tick, action and ordinal share
   a key. A ledger keyed on it alone suppresses the second. §C5 says "the ordinal distinguishes two
   same-type events in one tick", which implies the ordinal is allocated per type — so either the
   type joins the key, or ordinal allocation is redefined as global per `(source, tick, action)`.
2. **No stream discriminator.** §C5: "Server-originated, projectile, and environmental events have no
   player `actionSequence` and use a server action stream in that slot." Nothing distinguishes a
   server stream value of 5 from a player's `actionSequence` 5 on the same source entity.

The bundle picks one resolution and records it as a decision, not a comment. Either is a §C8 change.

**Types**
- `sealed class CommittedEventLedger { bool TryCommit(in SimulationEvent e, SimTick acknowledgedFrontier); void Trim(SimTick frontier); void ResetToBaseline(SimTick baseline); int RetainedKeyCount { get; } }`
- Retention = §C2 rollback window (16 ticks) + the reliable-event retransmission window, the latter carried on `SimulationConfig`.

**Tests**
- `SameKeyCommitsOnce_UnderRetransmission`
- `ReplayModeNeverCommits` — `SimulationExecutionMode.Replay` (§C5 layer 3: "Never during replay")
- `DistinctEventTypes_WithTheSameKey_BothCommit` — the defect test
- `ServerStream_DoesNotCollideWithAPlayerActionSequence` — the defect test
- `TrimAtFrontier_ReleasesKeysOlderThanTheWindow`
- `ResetToBaseline_DiscardsPreBaselineKeys` — reconnect and hard snap (§C5)
- `RetainedKeyCount_IsBounded_UnderSustainedEmission`

**MCP gate.** Steps 1–5, EditMode filter `Tarsiege.Tests.Simulation`.

**Done (stage 1)**
1. At-most-once locally under both replay and retransmission, proven separately.
2. Key retention bounded and measured; the bound is derived from §C2, not chosen.
3. Both key defects closed with a named, recorded decision.
4. Lane action complete.

**Done (stage 2)** — simulation raises zero static `GameEvents` calls from a committed path (the SIM004
ratchet in `Tools/boundary/baseline.json` moves **down**, never up).

---

### D-5 — Predicted projectile merge and cancel (§C5 layer 2a) · **LANE 6** · blocked on C

**Question.** How does a locally predicted projectile merge with its authoritative twin without a
double visual, and how is it cancelled when the server rejects the shot?

**Blocked by:** C-b, C-d, D-4. **Unblocks:** nothing in D.

**Files — new**
- `Assets/Scripts/Simulation/PredictedArtifactRegistry.cs`
- `Assets/Scripts/Networking/Players/ProjectileReplication.cs`
- `Assets/Tests/PlayMode/PredictedProjectileTests.cs`

**Files — modified**
- `Assets/Scripts/Runtime/Weapons/**` — the projectile spawn path routes through `IEntityLifecycle` instead of `Instantiate` / the global `ObjectPool` (§C6). This is where the SIM003 debt (13 findings across 8 files in `STATUS.generated.md`) starts coming down.
- **Lane:** three channels per §C11 — deterministic spawn, sparse correction state, reliable impact event → `protocol-messages.tsv` +3 rows, `SimulationProtocol.Version` → 7, history +1, goldens regenerated

**Types**
- `sealed class PredictedArtifactRegistry { PredictionId Allocate(EntityId owner, ulong actionSequence); bool TryMerge(PredictionId, EntityId authoritative); void Cancel(PredictionId, SimDiagnosticCode); int PendingCount { get; } }` — merge timeout in ticks, never seconds
- `readonly struct ProjectileSpawnRecord { StableContentId Content; SimTick OriginTick; SimVec3 Origin; SimVec3 Velocity; PredictionId? Prediction; }` — deterministic spawn-once trajectory; the budget section of the plan makes per-tick projectile state unaffordable at 200 concurrent

**Tests**
- `LocalPredictedDisc_MergesWithTheAuthoritativeSpawn_WithNoDoubleVisual`
- `RejectedShot_CancelsThePredictedArtifact_WithACode`
- `MergeTimeout_CancelsAndReports`
- `PredictedDeath_NeverDestroysANetworkObject` — §C5: "Predicted death is a state flag. Despawn is a committed effect owned by the server."
- `SpeculativeCues_PlayAtMostOnce_AndAreNotReplayed` — layer 2b: muzzle flash, recoil, rumble
- `TwoHundredConcurrentProjectiles_StayWithinTheDeclaredBudget`

**MCP gate.** Steps 1–5; PlayMode `SpinfusorVisualPlayModeTests` and EditMode `SpinfusorVisualTests`
are the existing regression net for disc behaviour.

**Done.** No duplicate visuals; every cancel coded; no `Destroy` on a network object from a predicted
path; ≥200 concurrent projectiles sustained with bandwidth **measured from a wire capture**, never
derived (the plan's budget section refutes arithmetic explicitly).

---

### D-6 — Baselines, delta rejection, and bounded recovery (§C16) · **LANE 5**

**Question.** What happens to a delta whose baseline is absent or invalid, and how does recovery stay
bounded against a pathological client?

**Blocked by:** D-2. **Unblocks:** D-7, D-8.

**Files — new**
- `Assets/Scripts/Networking/Players/EntityBaselineStore.cs`
- `Assets/Scripts/Networking/Players/BaselineRecoveryLimiter.cs`
- `Assets/Tests/EditMode/Networking/BaselineStoreTests.cs`

**Lane:** two messages (`BaselineFull`, `BaselineRequest`) → `protocol-messages.tsv` +2 rows,
`SimulationProtocol.Version` → 6, history +1, goldens regenerated.

**Types**
- `sealed class EntityBaselineStore { void ApplyFull(EntityId, SimTick, ReadOnlySpan<byte>); bool TryApplyDelta(EntityId, SimTick baselineTick, ReadOnlySpan<byte>, out SimDiagnosticCode); }` — a delta whose baseline is absent or invalid is **rejected, never applied speculatively**
- `sealed class BaselineRecoveryLimiter { bool TryRequest(ulong clientId, SimTick now, out SimDiagnosticCode); }` — bounded so a client cannot force unlimited server work

**Tests**
- `DeltaBeforeSpawn_IsRejected`
- `DeltaWithMissingBaseline_IsRejectedNotApplied`
- `DeltaWithInvalidBaseline_YieldsBaselineInvalid`
- `SpawnAndFullBaselinePrecedeAnyDeltaOrEvent`
- `BaselineApplication_IsIdempotent`
- `RecoveryRequests_AreRateLimited_WithACode`

**MCP gate.** Steps 1–5, EditMode filter `Tarsiege.Tests.Networking`.

**Done.** Spawn + full baseline provably precede any reference, delta or event for an entity; every
rejection coded; recovery bounded and the bound tested from the abusive side.

---

### D-7 — Late-join admission (§C16) · lane-free

**Question.** When does a late joiner become active, and what does it look like to everyone else
before then?

**Blocked by:** D-6, D-9. **Unblocks:** D-11.

**Files — new**
- `Assets/Scripts/Networking/Bootstrap/LateJoinAdmission.cs`
- `Assets/Tests/EditMode/Networking/LateJoinAdmissionTests.cs`
- `Tools/late-join-smoke.sh`

**Files — modified**
- `Assets/Scripts/Networking/Bootstrap/NetworkSessionController.cs` — connection-approval hook (the class already owns `NetworkConfig`; approval is its natural home)

**Types**
- `[Flags] enum LateJoinAcknowledgement : byte { None=0, SceneReady=1, ContentCompatible=2, BaselineApplied=4, All=7 }`
- `sealed class LateJoinAdmission { bool IsActivatable(ulong clientId); void Acknowledge(ulong clientId, LateJoinAcknowledgement); SimDiagnosticCode BlockingReason(ulong clientId); }`

**Tests**
- `ClientIsInactiveUntilAllThreeAcknowledgements`
- `EachMissingAcknowledgement_ReportsLateJoinNotReadyWithItsFlag`
- `AcknowledgementTimeout_DisconnectsWithACode`
- `ActivationIsIdempotent`

**Harness.** `Tools/late-join-smoke.sh` joins client 2 mid-course and asserts, from client 1's trace,
that client 2 first appears at a position consistent with the server's authoritative record — the
failure §C16 names: "a player who exists to the server and is invisible or misplaced to everyone else."

**Done.** No activation before all three acknowledgements; every hold coded; the mid-course join
artifact recorded under `Artifacts/multiplayer-d7-latejoin-<date>/`.

**Implementation update (2026-08-14):** the tick-driven admission policy, production controller
hold, and current-full-baseline truth seam are landed. NGO approval always creates a connected
observer with no player object; the server records content approval, consumes scene-synchronization
completion, polls `NetworkPlayerOwnership` through `ILateJoinBaselineSource`, disconnects an
incomplete handshake at the fixed tick deadline with `late_join_not_ready`, and only then calls
`SpawnAsPlayerObject`. The source requires positive full-send and acknowledgement facts, accepts a
real tick-zero acknowledgement, and invalidates the old acknowledgement when recovery sends a new
full baseline. Unity MCP EditMode job `76a0ce…` passed 23/23 and PlayMode job `447b703…` passed 1/1,
with clean compilation and console. The PlayMode test proves an approved connection remains
playerless before authoritative admission. This bundle is not fully activatable yet: D-9's complete
content approval is a v12 transaction and is not approved, and the native mid-course harness
artifact above must still be recorded. Nothing here claims or spends v12.

---

### D-8 — Spawn and despawn ordering (§C16) · lane-free · blocked on C

**Question.** In what order do an entity's final state, its despawn, and its committed death/score
events arrive — and what stops the kill feed and the scoreboard racing each other?

**Blocked by:** C-b, C-d, D-4. **Unblocks:** D-11.

**Files — new**
- `Assets/Scripts/Networking/Players/LifecycleOrderingPolicy.cs`
- `Assets/Tests/EditMode/Networking/LifecycleOrderingTests.cs`

**Types**
- `enum LifecycleOrdinal : byte { FinalState = 1, CommittedEffects = 2, Despawn = 3 }` — the declared order, protocol-visible and append-only
- `sealed class LifecycleOrderingPolicy { bool TryEmit(EntityId, LifecycleOrdinal, out SimDiagnosticCode); }` — an out-of-order emission is `DespawnOrderingViolation`, not a silent reorder

**Tests**
- `FinalStatePrecedesCommittedEffects_WhichPrecedeDespawn`
- `KillFeedAndScore_NeverRaceDespawn`
- `RepeatedDespawn_IsIdempotent`
- `PooledRespawn_KeepsNetworkIdentityStable` — §C6: pooling integrates "without changing network identity"
- `OutOfOrderEmission_IsRejectedWithACode`

**MCP gate.** Steps 1–5, EditMode filter `Tarsiege.Tests.Networking`; PlayMode `MatchTests` and
`MatchWorldResetTests` are the existing regression net for match-state ordering.

**Done.** Ordering declared, enforced and tested from the violating side; pooled respawn preserves
identity; `Health.ApplyDamage`'s `Destroy(gameObject)` path no longer reaches a network object
(§C5's founding example).

**Implementation update (2026-08-14):** production activation is landed. One
`LifecycleOrderingPolicy` is composed into both `SimulationDamageEgress` and
`PooledEntityLifecycleBackend`; committed death advances final state, the commit-effects stage
advances committed effects, and `DespawnExecutionSystem` must advance despawn before removal.
Direct authoritative lifecycle despawns traverse the same three ordinals. Refused or skipped
ordering fails closed. Focused Unity evidence is 24/24 EditMode and 3/3 PlayMode, including a real
production `SessionCapabilitiesInstaller` + `SimulationHostBootstrap` lethal-damage path.

---

### D-9 — Content and protocol rejection at connection approval (§C8) · **LANE 7**

**Question.** Does a client whose protocol version or simulation-content hash differs get an explicit
rejection, and does a presentation-only change still connect?

**Blocked by:** D-0. **Unblocks:** D-7.

**Files — new**
- `Assets/Scripts/Networking/Bootstrap/ConnectionApproval.cs`
- `Assets/Scripts/Editor/Build/ContentManifestForge.cs`
- `Assets/Resources/Data/SimulationContentIndex.asset` (generated)
- `Assets/Tests/EditMode/Networking/ContentRejectionTests.cs`

**Files — modified**
- `Assets/Scripts/Networking/Bootstrap/NetworkSessionController.cs` — install `NetworkConfig.ConnectionApproval`
- **Lane:** the approval payload is a new message → `protocol-messages.tsv` +1 row, `SimulationProtocol.Version` → 8, history +1, goldens regenerated

**Types**
- `readonly struct ApprovalPayload { ushort ProtocolVersion; ContentHash256 ContentHash; }`
- `sealed class ConnectionApproval { ApprovalDecision Evaluate(in ApprovalPayload, in SimulationConfig frozen); }`
- `readonly struct ApprovalDecision { bool Approved; SimDiagnosticCode Code; string Reason; }`

The runtime cannot read `Tools/boundary/a2/content-manifest.tsv`, so `ContentManifestForge` generates
`SimulationContentIndex.asset` from the same registered IDs; A2-005 already validates the TSV against
the tree, and a new test validates the asset against the TSV. Both directions, or the index drifts.

**Tests**
- `MismatchedContentHash_IsRejectedWithContentHashMismatch`
- `MismatchedProtocolVersion_IsRejectedWithProtocolVersionMismatch`
- `PresentationOnlyAssetChange_DoesNotChangeTheHash` — skins and VFX must not invalidate compatibility
- `ColliderOrLayerChangeInAPresentationPrefab_DoesChangeTheHash` — §C8 names this hole explicitly: "the validator must prevent a nominally presentation-only prefab change from altering a collider, a gameplay layer, or a physics material"
- `ContentIndexAsset_MatchesTheA2Inventory`
- `ManifestHash_IsOrderIndependent` — already proven for the builder in `SimulationDurabilityTests`; re-asserted end to end

**Harness.** A negative-control run: a client build with a mutated content index is refused, and the
refusal plus its code is recorded under `Artifacts/multiplayer-d9-rejection-<date>/`. A negative
control that is never actually run is not a control.

**Done.** Both mismatch classes rejected with codes; the presentation-only boundary tested in **both**
directions; the negative control executed and archived; A2-005 green.

---

### D-10 — Repeated sessions and domain-reload-disabled · lane-free

**Question.** After five start→connect→shutdown cycles in one domain, is anything left behind?

**Blocked by:** nothing. **Unblocks:** D-11.

Domain reload is **already off** — `ProjectSettings/EditorSettings.asset` carries
`m_EnterPlayModeOptionsEnabled: 1` / `m_EnterPlayModeOptions: 1`, and
`Assets/Tests/EditMode/StaticResetTests.cs` already enforces static reset with allowlists. This bundle
extends that to the *session* lifecycle, which is where NGO leaks.

**Files — new**
- `Assets/Tests/PlayMode/RepeatedSessionTests.cs`
- `Tools/repeat-session-smoke.sh`

**Files — modified**
- `Assets/Tests/EditMode/StaticResetTests.cs` — allowlist entries for D's new statics, each with the reason it is safe

**Tests** — after five cycles, assert **no growth** in:
- spawned `NetworkObject` count
- `GameEvents` subscriber counts
- `LocalPlayerContext` current avatar (must be null between sessions)
- `MatchAuthority.Current` (must be reset — `NetworkSessionBridge.UninstallAuthority` is the path)
- `SimulationDiagnostics.TickOverrun` handler count and `TickOverrunObservations` reset behaviour
- open `NetworkTraceRecorder` writers (the `_ended` latch and `DisposeWriter` path)
- `NetworkPlayerOwnership.s_WarnedOwnerAuthority` (already has a `SubsystemRegistration` reset)

Named tests: `FiveSessionCycles_LeaveNoResidue`, `ShutdownDuringStarting_IsSafe`,
`ShutdownTwice_IsIdempotent`, `EnterPlayModeOptionsRemainDisabled` (asserts the ProjectSettings value,
as `StaticResetTests` already reads it).

**Harness.** `Tools/soak-multiplayer.sh --iterations 10` already covers fresh-process repetition and
runs in CI. `Tools/repeat-session-smoke.sh` adds the in-process cycle, which is the case a
fresh-process soak can never catch.

**MCP gate.** Steps 1–5, PlayMode filter `Tarsiege.Tests.RepeatedSessionTests`, then the full EditMode
suite (StaticResetTests is EditMode).

**Done.** Five in-process cycles leave zero residue on every listed channel; the 10-iteration
fresh-process soak stays green; domain reload still disabled.

---

### D-11 — Host / dedicated parity (§C11) · lane-free

**Question.** Does host mode produce the same authoritative outcome as a dedicated server — and is
the codebase structurally incapable of accepting host-mode evidence?

**Blocked by:** D-3, D-10 (and, for full coverage, every other D bundle's gate). **Unblocks:** nothing.

**Files — new**
- `Assets/Scripts/Networking/Players/NetworkRoleCapabilities.cs`
- `Assets/Tests/EditMode/Networking/NetworkRoleCapabilityTests.cs`
- `Tools/parity-host-dedicated.sh`, `Tools/analyze-parity.py`

**Files — modified**
- `Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs` — replace the implicit role arithmetic in `OnNetworkSpawn` (`:95-133`) with `NetworkRoleCapabilities.For(...)`

**Types**
- `readonly struct RoleCapabilities { bool CollectsInput; bool Predicts; bool SimAuthority; bool OwnsPresentation; }`
- `static class NetworkRoleCapabilities { RoleCapabilities For(bool isServer, bool isClient, bool isOwner); }`

**Tests** — the §C11 table encoded as a truth table:

| Role | CollectsInput | Predicts | SimAuthority | OwnsPresentation |
|---|:-:|:-:|:-:|:-:|
| Offline | ✅ | ❌ | ✅ | ✅ |
| Owning client | ✅ | ✅ | ❌ | ✅ |
| Listen host | ✅ | ❌ | ✅ | ✅ |
| Dedicated server | ❌ | ❌ | ✅ | ❌ |
| Remote client | ❌ | ❌ | ❌ | ❌ |

- `RoleCapabilities_MatchTheDesignTable` — one case per row
- **`ListenHostNeverPredicts`** — the one that matters. Once D-3 exists, an `OwnerPredictionController` active on a host double-simulates on top of authority and bypasses the correction path entirely.
- `DedicatedServerOwnsNoPresentation`
- `RemoteClientRunsNoAuthoritativeGameplayPrediction` — §C15.3

**Harness.** `Tools/parity-host-dedicated.sh` drives the same tape through both topologies and
`analyze-parity.py` compares the authoritative traces. The analyzer **refuses to emit a pass for a
host-only run** — the same refusal `analyze-b2.py` carries. Host mode is developer convenience, never
evidence.

**Done**
1. Role truth table green, with the capability decision in one named place instead of inline arithmetic.
2. Host provably does not predict.
3. The parity analyzer structurally cannot certify a host run.
4. Every D gate has a recorded pass on a dedicated server with two remote clients.

---

## §4 — The `impaired-150` B1 failure as a regression case

**The frozen finding, quoted, not re-derived.** `impaired-150-01` and `impaired-150-03` recorded
server fixed-step backlog clusters — 10 and 40 `tick_overrun` records, backlogs as high as **38
ticks** — and maximum unexpected authoritative discontinuities of **4.432 m** and **5.851 m**, above
the frozen 2.0 m allowance. `impaired-150-02` passed with zero overruns and 0.102 m. Seven of eight
conditions passed; the all-conditions gate failed.

**Two honesty constraints carried forward from `MULTIPLAYER_B1_RESULT.md`, verbatim in effect:**

- The record count is **not** a count of unique stalls — the same backlog is reported by each network
  player. It is confirmable from the code: `SimulationDiagnostics.ReportTickOverrun` is called from
  `PlayerMotor.Update` (`PlayerMotor.cs:416-420`), once per avatar, and there is no match-level tick
  overrun signal at all. See §7 open item 5.
- It "must not be treated as proof that network impairment itself consumes CPU." The cluster is a
  **stimulus**, never a causal claim. Separating OS scheduling and local harness contention from
  server simulation cost is Phase E's job, not this map's.

### The fixture, and how it stays honest

**Source (read-only, never modified):**
```
Artifacts/multiplayer-b1-final-20260801-r7/runs/impaired-150-01/server.ndjson
Artifacts/multiplayer-b1-final-20260801-r7/runs/impaired-150-03/server.ndjson
```

**Derived (new, written once):** `Assets/Tests/EditMode/Fixtures/impaired-150-backlog.json` —
extracted `(tick, backlog_ticks)` pairs and discontinuity timestamps, carrying the **source path and
SHA-256 of each source NDJSON**.

`Assets/Tests/EditMode/ImpairedOneFiftyFixtureTests.cs` asserts the recorded SHA-256 still matches the
artifact on disk, so the fixture cannot silently drift from the frozen evidence. `Artifacts/` is
untracked, so when the artifact is absent the test prints **SKIPPED and never OK** — the same
fail-closed discipline `Tools/check-simulation-boundary.sh` applies to the evidence log
(`A2-008`: "absence prints SKIPPED, never OK").

### The four regression uses

| # | Bundle | Assertion |
|---|---|---|
| **R1** | D-2 | Replaying the recorded backlog, every command that arrives during a 38-tick server stall is classified `CommandStale` or `CommandFuture`. Nothing is dropped without a code. |
| **R2** | D-3 | 38 ticks exceeds `SimulationProtocol.MaxRollbackTicks` (16). The reconciliation path must take the hard-snap branch with `RollbackDepthExceeded`, and the snap must count against the hard-snap budget rather than hide inside a blend. |
| **R3** | D-3 / §C2 | Driving `SimulationDiagnostics.ReportTickOverrun` with the recorded sequence must fire the §C2 terminal ladder **in order**: emit overrun metrics → stop admitting players and shed non-gameplay work → after a bounded overrun budget, abort the match with a defined reason code. Never a silent drop, never an unbounded promise of catch-up. |
| **R4** | D-3 matrix | The D-3 matrix re-runs `impaired-150` and must show max unexpected authoritative discontinuity **≤ 2.0 m**, under `docs/MULTIPLAYER_D3_PREREGISTRATION.md` and into a **new** artifact directory. |

**What R4 is not.** It is not a re-litigation of B1. `docs/MULTIPLAYER_B1_RESULT.md` stays exactly as
written: unpredicted movement failed the matrix, prediction stays in Phase D. R4 asks a different
question — whether prediction fixes the condition that failed — and answers it in its own document,
citing B1 rather than amending it.

---

## §5 — Protocol lane schedule

One holder at a time (§G2). Each row is exactly one `protocol-history.tsv` append.

> **Renumbered 2026-08-02 (adversarial-review finding, C4 freeze + kind-migrate).**
> Versions 2 and 3 were consumed before Phase D began: v2 = the C2+C3+C4 freeze
> (protocol-history row 2), v3 = the `SimulationContentKind` widening (row 3). Every
> slot below shifted +2 from the original reservation. D-4's reserved change is also
> PARTIALLY DELIVERED: the tagged `ActionStreamId` stream discriminator shipped in
> v2's surface (SimulationEventKeys.cs); D-4's remaining scope is whatever key-shape
> change survives after reviewing what v2 already froze. Additionally §6.3's premise
> that SimulationConfig instance fields are lane-free is OBSOLETE since the second
> v1 restatement put that struct's layout into the surface — bundles planning to park
> tuning on SimulationConfig (e.g. D-2) now move the fingerprint and need a slot.
> Bumps are executed via the staged-script pattern (see the handoff doc:
> `apply-c4-freeze.sh` / `apply-v3-history.sh` precedents).

> **Renumbered again 2026-08-05 (ADR-0007, dynamic collider and scene-entity identity).**
> Version 4 was consumed before Phase D began: the scene-authored entity namespace
> (bit 49) and the collider-id space partition (bit 31) constants joined the surface,
> and compile-time constants in `Assets/Scripts/Simulation` ARE surface atoms
> (protocol-history row 4, staged by `apply-v4-history.sh`). **Every slot in the table
> below shifts +1 again** — read D-0 as 4 → 5, D-1 as 5 → 6, D-3 as 6 → 7, D-4 as
> 7 → 8, D-6 as 8 → 9, D-5 as 9 → 10, and D-9 as 10 → 11. The original rows are left
> as written on purpose: silently renumbering them would destroy the evidence that the
> reservation moved, and an executor must trust this annotation over the table's own
> numbers. The general lesson, worth more than the arithmetic: a slot reservation is a
> forecast, not a booking — any change that adds a constant to the Simulation assembly
> spends a version, whether or not a byte moves on the wire.

> **Renumbered again 2026-08-05 (demo-scoped health replication).** Version 5 was consumed
> before Phase D began: `NetworkPlayerOwnership._replicatedHealth`, a server-write
> everyone-read `NetworkVariable<float>`, joined the message surface so a client learns it
> was revived (protocol-history row 5, staged by `apply-v5-history.sh`). **Every slot in the
> table below shifts +1 again** — read D-0 as 5 → 6, D-1 as 6 → 7, D-3 as 7 → 8, D-4 as
> 8 → 9, D-6 as 9 → 10, D-5 as 10 → 11, and D-9 as 11 → 12. Unlike rows 3 and 4 this bump
> MOVES THE GOLDENS: a message has golden representation, so the vectors gain a
> `ProtocolMessageSchema` row. **D-6 inherits a deletion:** its baseline/state channel
> supersedes this variable, and removing it is itself a version bump — budget a slot for
> the removal, not just for D-6's own surface.

> **Renumbered again 2026-08-06 (C5 — deterministic projectiles, the death split, the widened
> layout clause).** Version 6 was consumed before Phase D began: `HealthState` v2 (the C5
> death pair), `ProjectileState` + its codec, `PackControllerState` v4's count-prefixed
> projectile collection, `ProjectileEventIdentity`'s three constants, `SplashTargetSet.DefaultCapacity`,
> and the layout clause widening that put six governed structs' whole field lists into the
> surface (protocol-history row 6, staged by `apply-v6-history.sh`). **Every slot in the table
> below shifts +1 again** — read D-0 as 6 → 7, D-1 as 7 → 8, D-3 as 8 → 9, D-4 as 9 → 10,
> D-6 as 10 → 11, D-5 as 11 → 12, and D-9 as 12 → 13. Like v5 this bump MOVES THE GOLDENS,
> and by more: the vectors gain SIX state-struct rows (two each for `HealthState`,
> `ProjectileState` and `PackControllerState`), produced by the codecs themselves via
> `Pipeline.EmitProtocolGoldenVectors` rather than transcribed. **It also carries a change the
> fingerprint cannot show:** hitscan weapon spread moved from `UnityEngine.Random` to
> `RngStream.WeaponSpread`, so a v5 peer and a v6 peer compute different combat outcomes with
> no surface line to prove it — the history note is the only record.

> **Renumbered again, and CORRECTED, 2026-08-06 (R25 §6.2 — the D-phase charter,
> `docs/proposed/phase-d-pre/CHARTER.md`).** Version 6 was consumed by the C5 bundle freeze
> (protocol-history row 6, staged by `apply-v6-history.sh`). **The TRUE figures are:**
>
> | Bundle | TRUE version |
> |---|---|
> | D-0 | **7 → 8** |
> | D-1 | **8 → 9** |
> | D-3 | **9 → 10** |
> | D-4 | **conditional — see below** |
> | D-6 | **next free after D-4's resolution** |
> | D-5 | follows D-6 |
> | D-9 | **13 → 14** at the table's own spacing |
>
> **D-4's conditional-skip rule:** its scope is reviewed FIRST. v2 shipped the stream
> discriminator and C5 spent the event machinery; **if nothing survives that review, the slot
> is SKIPPED — reserved and unspent — and D-6 takes the next number. A skipped slot is
> RECORDED, never renumbered**, for the same reason the rows below are never renumbered.
>
> ⚠ **THE THIRD NOTE ABOVE, AND THE v6 HISTORY ROW ITSELF, PRINT THE ONE-BEHIND FIGURE**
> ("D-0 6→7"). They were consistently wrong together, and the error passed through a freeze
> review. **`protocol-history.tsv` is append-only: row 6 stands as written and is not
> corrected.** This note is the correction. **Executors trust THIS note over the third
> annotation, over the row's note text, and over the table's own numbers.**
>
> The general lesson, which is why the figure drifted at all: a slot reservation is a
> forecast, not a booking, and every bundle that spends a version silently ages every
> annotation that counted forward from an older one.

> **FIFTH ANNOTATION — 2026-08-06, coordinator, correcting the FOURTH.** The fourth note
> double-counted: the third note's figures ("D-0 6→7") ALREADY included v6's consumption —
> they were written to describe the world *after* C5's bump — so appending row 6 did not
> shift them again. Re-derivation from the ledger itself: history row 6 carries version 6;
> `SimulationProtocol.Version` read 6 at `cde210d`; D-0 therefore bumps **6→7**, which is
> exactly what D-0's staged transaction does (`Version = 7`, row 7). The third note and
> row 6's note text were CORRECT; the fourth note's "TRUE figures" are the overcorrection,
> and its instruction to distrust them is withdrawn. **TRUE figures: D-0 6→7 · D-1 7→8 ·
> D-3 8→9 · D-4 conditional-skip (rule stands as written) · D-6 next after D-4's
> disposition · D-5, D-9 follow.** The fourth note's D-4 skip rule and its
> append-only/never-renumber doctrine stand unchanged. The general lesson gains its second
> half: an annotation that corrects a figure must re-derive from the ledger, not count
> forward from another annotation — counting forward is how both errors happened.

> **SIXTH ANNOTATION — 2026-08-06, D-1 (R26 / BUNDLE_PLAN §0 condition C5). D-2 IS NO LONGER
> LANE-FREE.** The lane-free list below names D-2, on the premise that clock sync and the
> missing-command policy add no protocol atom. **That premise is now false for one of its two
> halves.** D-1 carries the wire command and deliberately does NOT carry `MissingCommandPolicy`:
> the enum has no consumer in D-1, and landing it here would spend three of D-1's atoms on a type
> D-1 does not use. The enum is a **protocol-visible enum member set in
> `Assets/Scripts/Simulation`**, so whichever bundle lands it spends a version — and that bundle
> is **D-2**. Recorded now rather than discovered at D-2's freeze: **D-2 needs a slot, taken after
> D-1's, and `MissingCommandPolicy` + its `MissingCommandResolver` consumer are its atoms.** The
> other half of D-2 — the send cadence moving off `Time.realtimeSinceStartupAsDouble` onto
> `NetworkTickSystem.Tick` — remains lane-free, and `ClientTickEstimator` is lane-free only for as
> long as it declares no `public const`; `MaxSlewTicksPerUpdate` as drafted is one, and it is D-2's
> to count. The lane-free list is NOT edited (this map's own "trust the annotated table"
> convention); this note is the correction, and it is the second time a "lane-free by design"
> claim has died to the rule that a compile-time constant in the Simulation assembly IS a surface
> atom — the same rule that killed §6.3's `SimulationConfig` premise.
>
> **D-1's own figure is unchanged: 7 → 8**, per the FIFTH annotation, which the ledger corroborates
> (history row 7 carries version 7).

| Slot | Bundle | Version | What moves the surface |
|:-:|---|:-:|---|
| 1 | **D-0** | 3 → 4 | `SimDiagnosticCode` — a protocol-visible enum |
| 2 | **D-1** | 4 → 5 | `PlayerCommand` layout; message 1 signature, size, fingerprint; new `codec-sizes` rows |
| 3 | **D-3** | 5 → 6 | `OwnerCorrection` message; Player entity policy `ServerOnly` → `OwnerPredicted` |
| 4 | **D-4** | 6 → 7 | `SimulationEventKey` shape — REDUCED scope; the stream discriminator already shipped in v2 (see note above) |
| 5 | **D-6** | 7 → 8 | `BaselineFull`, `BaselineRequest` |
| 6 | **D-5** | 8 → 9 | projectile spawn / sparse correction / reliable impact |
| 7 | **D-9** | 9 → 10 | approval payload |

**Lane-free by design:** B2-1, B2-2, B2-3, D-2, D-7, D-8, D-10, D-11. Each states the design
constraint that keeps it out — usually "adds no network message" or "the value lives on
`SimulationConfig`, not as a Simulation compile-time constant."

**Merge discipline.** A lane holder merges before the next takes the token. Two concurrent bumps do
not conflict textually — `protocol-history.tsv` is append-only and both appends apply — but only one
can be the *last* row, and A2-006 compares against the last row. The second is wrong from the moment
it merges and stays wrong until CI next runs. This is a scheduling rule, not a hope; there is no
automated defence against taking the token twice.

---

## §6 — Open defects and questions found while writing this map

Recorded, not fixed. Nothing in `Assets`, `Tools`, `Artifacts` or `.github` was modified.

1. **§C16 ingress violation, live today.** `NetworkPlayerOwnership.SubmitInputRpc` mutates avatar
   input and scenario state inside the transport callback (`NetworkPlayerOwnership.cs:261-264`).
   Acceptable for an unpredicted B1 run; unsurvivable once reconciliation exists. **Owner: D-1.**
2. **`SimulationEventKey` cannot safely deduplicate.** No event type, no server-stream discriminator
   (`SimulationCapabilities.cs:140-178`). Detail in D-4. **Owner: D-4.**
   > **OBSOLETE — annotated in place 2026-08-06 (R25 §6.3), per this map's own "trust the
   > annotated table" convention; the item is NOT deleted, because the record of what was open
   > is the reason the fix is trusted.** Every item here LANDED: the event-type ambiguity and
   > the server-stream discriminator shipped in **v2** (`SimulationEventKeys.cs` —
   > `SimulationEventStream`, the tagged `ActionStreamId`, and the per-(source, tick, stream,
   > sequence) ordinal allocator that removed the per-type-counter trap); the dedup structure
   > itself is **C4**'s `CommittedEventLog` (bucketed keys, payload digests, key-conflict
   > reported rather than suppressed); and **C5** spent the machinery on real emitters. The one
   > thing still open in this area is NOT a key defect — it is that pending events were never
   > evicted over a rolled-back range, which **D-pre closed**
   > (`docs/proposed/phase-d-pre/EVICTION_NOTE.md`).

3. **A2-006's surface does not cover `SimulationConfig`.** The surface is "every compile-time constant
   in `Assets/Scripts/Simulation`, every protocol-visible enum member, and `PlayerMovementState`'s
   field layout" plus the network-message table. `SimulationConfig` (`SimulationPrimitives.cs:187-212`)
   is none of those, so **adding a §C8-relevant field to it moves no fingerprint and needs no version
   bump.** Several bundles here deliberately park tuning values there specifically to stay lane-free —
   which is either a sound design or a hole, depending on a decision only the A2 owner should make.
   **Raise with Codex before D-2 lands.**
   > **OBSOLETE — annotated in place 2026-08-06 (R25 §6.3).** Closed, and the premise
   > underneath it was formally repudiated rather than merely overtaken: the **row-1
   > restatement text in `protocol-history.tsv`** put `SimulationConfig`'s instance-field
   > layout INTO the surface, so the "SimulationConfig instance fields are lane-free" premise
   > this item and §6.3's own reasoning rested on is dead. Setting an existing field's value
   > is still lane-free; **growing the struct is not, and now spends a version.** Any bundle
   > that planned to park tuning on `SimulationConfig` (D-2 was the named example) needs a
   > slot. See the fourth annotation in §5 for the TRUE version figures.

4. **Command pacing is wall-clock.** `NetworkPlayerOwnership.Update` paces on
   `Time.realtimeSinceStartupAsDouble` (`:158`, `:174`), not the network tick. **Owner: D-2.**
5. **There is no match-level tick-overrun signal.** Every `tick_overrun` record in the B1 evidence
   comes from a per-avatar `PlayerMotor.Update` accumulator (`PlayerMotor.cs:416-420`). That is a
   correct *local* hitch policy — the remainder stays in the accumulator, so no time is deleted — but
   §C2's server invariant ("the server runs every scheduled tick", overrun is a first-class metric
   that fails a gate) is about the **match** tick, which NGO owns and which nothing currently
   instruments. This is also the mechanical explanation for the B1 result's observation that the same
   backlog is reported by each network player. **Owner: D-3, regression R3.**
6. **Dead phase citations in shipping code.** `NetworkPlayerOwnership.cs:98-105` and `:371-385` cite
   "PHASE 1"/"Phase 2", which `MULTIPLAYER_DESIGN.md` forbids ("Cite this document by section anchor —
   never by phase number"). The block is deleted by **D-3**.
7. **`Tools/boundary/boundary.json`'s role table is inferred from directory names and was never
   reviewed.** Every per-rule number in `STATUS.generated.md` is downstream of it. `Runtime/World` and
   `Runtime/Base` were guessed as simulation, `Runtime/Sandbox` as harness. Bundles that move code
   between directories can silently change which §C9 rules apply to it. Review before citing any
   ratchet number as a fact.

---

## §7 — The earliest safe parallel bundle

**Start `B2-2` — the attachment sensitivity grid — now, concurrently with Codex finishing A2 and with
all of Phase C.**

Why it is the earliest, and why it is safe:

- **It collides with nothing in flight.** A2's edits are in `Assets/Scripts/Simulation/**` and
  `Tools/boundary/a2/**`. B2-2 adds one file under `Assets/Tests/PlayMode/` and modifies nothing.
- **It is outside both §C9 gates' roots.** `Tools/boundary` covers `Assets/Scripts/Runtime` and
  `Assets/Scripts/Networking`; `Tools/check-simulation-boundary.sh` covers
  `Assets/Scripts/Simulation`. `Assets/Tests/**` is in neither, so it cannot raise the ratchet in
  `baseline.json` and cannot trip the zero-tolerance Simulation rules.
- **It does not touch the protocol lane.** No Simulation constant, no protocol-visible enum member, no
  `[Rpc]`, no `NetworkVariable`. The quantizer stays test-local precisely for this reason and is
  promoted to `Assets/Scripts/Simulation/PredicateQuantizer.cs` only in D-3, under lane slot 3.
- **It needs nothing from Phase C.** It drives `PlayerMotor.Tick` directly against a scripted tape, the
  way `AttachmentDeterminismTests` and `FixedStepEquivalenceTests` already do. Its only external
  dependency is the forged `Light` armor asset, which those tests already require and the current
  tree already satisfies.
- **It produces the one number D-3 cannot start without,** and it can *refute* the primary attachment
  mitigation before anyone builds it. The plan's off-ramp table pairs "attachment instability survives
  quantization" with a change of constraint representation or of the mechanic — decisions worth
  reaching before, not after, the prediction workstream is built on top of them. That is the same
  argument that justified running B1 ahead of the durability layer: it is the cheapest
  high-information experiment available.

**First action, precisely.** Create `Assets/Tests/PlayMode/AttachmentQuantizationGridTests.cs` and
write `TapeExercisesEveryAttachmentTransition` **before any sweep row is trusted** — ≥1 detach, ≥1
reattach, >0 airborne ticks, >0 ski ticks. The existing probe asserts only `skiTicks > 0`
(`AttachmentDeterminismTests.cs:287`), and a tape that skis without ever detaching produces a clean
sweep of zeros that reads exactly like "the branch is robust." That is the most dangerous false green
available in this phase, because the conclusion it invites is "skip the mitigation" — and the file one
layer up already says so about its own weaker gate.
