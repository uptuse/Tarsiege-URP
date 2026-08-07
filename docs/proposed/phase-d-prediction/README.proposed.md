# Phase D-3 — owner prediction, reconciliation and correction · **candidate source**

> ## ⚠ REWRITTEN 2026-08-07 AGAINST THE LANDED TREE (`ba08d4f`) — READ [`BUNDLE_PLAN.md`](BUNDLE_PLAN.md) FIRST
>
> This README's body below is the 2026-08-01 text, kept because the design arguments in it are
> still the design arguments. **Everything about status, dependencies and the attachment quantum
> is superseded by the two documents this rewrite added:**
>
> | Document | What it carries |
> |---|---|
> | [`BUNDLE_PLAN.md`](BUNDLE_PLAN.md) | milestones M0–M6, the complete pre-declared atom budget, the four riders (F17+§2(c), eviction generalization, allocator unification, the impaired-150 shutout), and **nine open questions for the frontier review** |
> | [`FINGERPRINT_LEDGER.md`](FINGERPRINT_LEDGER.md) | seeded at `647e6a6d9e040bfd` / 397 lines / history row 9, one row per milestone, atoms declared **before** landing |
>
> **THE HEADLINE CORRECTION: B2-2 RAN, AND THE ATTACHMENT MITIGATION IS UNNECESSARY.**
> Everything below about "the attachment quantum is parameterized and the gate is named", about
> `AttachmentMitigation.AwaitingGridEvidence`, and about the `prediction.attachment_mitigation_unset`
> refusal describes machinery that **no longer exists in this package**. `Artifacts/b2-2-run1/grid.json`
> and `Artifacts/b2-2-run2/grid.json` (two runs, same decision, every substantive field
> byte-identical) report verdict `primary_supported` with **`quantum = 0`, `hysteresis = 0`**,
> `replica_fidelity = 1.0` against the pre-registered 0.90 floor, and `tape.ballistic_detaches = 2`
> so the branch under test actually fired. All 150 cells report zero attachment flips from
> ε = 1e-6 to 1e-2. The identity candidate wins the objective, so the answer is *do not quantize*.
> `AttachmentMitigation` and `AttachmentMitigationSettings` are **deleted** from
> `OwnerPredictionTuning.cs.proposed`, with the argument recorded at the deletion site —
> ≈9 surface lines D-3 no longer spends.
>
> **Other corrections to the body below, each argued at its file:**
>
> - `PredicateQuantizer` — bit-agreement **verified** against the landed
>   `StateHashBuilder.AppendQuantized` (SimulationState.cs:97-109) and against B2-2's landed
>   `QuantizeToStep`; its attachment role is gone and its surviving justification is de-duplication
>   plus `BinEdgeDistance`, argued explicitly against the discharged constraint. **Zero atoms.**
> - `OwnerPredictionHistory` — re-anchored on the landed D-1 types; `SequenceMath` is at
>   **PlayerCommand.cs:387**, not a file of its own. **Zero atoms.**
> - `OwnerCorrection` — rewritten to the post-R19 discipline: `ByteSize` is the **literal 85**
>   (not `6 + PlayerMovementStateCodec.ByteSize`), framing declared `header`, the `config.tsv`
>   `state_struct` row is part of the milestone, goldens move at the bump.
> - `CorrectionPolicy` — consumes the landed `HealthState.DeathTick`/`DespawnCommitTick`
>   (HealthState.cs:48,60) and D-0's landed registry, **reusing** `RollbackDepthExceeded` = 24
>   rather than appending a synonym.
> - `ReconciliationPlan.cs.proposed` — **written** (it never existed), redesigned against the
>   landed host/rollback seams. **Zero atoms.**
> - `RemoteSnapshotBuffer` — **confirmed as D-6's**, per charter §2. Not written here.
> - `ReplayEventGate` — premise falsified; the eviction mechanism landed in D-pre as
>   `CommittedEventLog.EvictPendingAfter` (CommittedEventLog.cs:549). D-3 is its **caller**, and
>   owns the client-side generalization only.
>
> Every `INTEGRATION.md` link below is **broken and always was** — see the 2026-08-06 manifest
> correction further down. Those citations now resolve to `BUNDLE_PLAN.md`.
>
> **Line anchors in the body below remain stale by design** (charter §6.6): they are regenerated
> per file at modernization time, and each modernized file carries its own regenerated set.


**Written:** 2026-08-01, against commit `32b2318` (working tree dirty).
**Status:** proposal only. **Nothing in this directory is compiled, imported, or referenced by the
project.** No file under `Assets/`, `Tools/`, `Artifacts/`, `.github/` or any existing document was
modified to produce it.

**Authority chain, unchanged:** invariants → [`../MULTIPLAYER_DESIGN.md`](../MULTIPLAYER_DESIGN.md)
by `§C` anchor · decomposition → [`../MULTIPLAYER_B2_D_EXECUTION_MAP.md`](../MULTIPLAYER_B2_D_EXECUTION_MAP.md)
§3 D-3 · frozen evidence → [`../MULTIPLAYER_B1_RESULT.md`](../MULTIPLAYER_B1_RESULT.md). This directory
states **no invariant of its own**. Where it disagrees with `MULTIPLAYER_DESIGN.md`, this directory is
wrong. Where it *extends* the execution map, every extension is listed in
[`INTEGRATION.md`](INTEGRATION.md) §7 as a decision needing the bundle owner's sign-off — never
absorbed silently.

**It records no measurement.** Every threshold below is a value to be supplied or a bound to be met.
The only observations cited are quoted from `MULTIPLAYER_B1_RESULT.md`.

---

## What this is

D-3's *pure* half: the history, reconciliation, correction and event-gating structures that need no
`UnityEngine`, no PhysX, no `NetworkManager` and no clock. They target
`Assets/Scripts/Simulation/**`, whose asmdef carries `noEngineReferences: true`, so "pure" here is
compiler-enforced rather than aspirational.

The split exists for the same reason B2-2's does: everything here is deterministic and independently
checkable. If the reconciliation rule is wrong, it is wrong in a file that can be unit-tested in
EditMode without a scene, a physics step or a socket.

> **MANIFEST CORRECTED 2026-08-06 — R25 §6.5** (`docs/proposed/phase-d-pre/CHARTER.md`, the
> binding D-phase charter and the resume point for every D executor).
>
> **The 5 files that exist survive as REVIEW INPUT, none as-is.** Each is rewritten against the
> landed tree before its bundle (charter §2): `PredicateQuantizer` — verify bit-agreement
> against the landed `StateHashBuilder.AppendQuantized`, promoted to Simulation only in D-3 as
> designed; `OwnerPredictionTuning` — design intact, the attachment quantum stays
> **required-and-unset** until the B2-2 artifact exists; `OwnerPredictionHistory` — re-anchor
> against the landed command queue and §C2 constants; `OwnerCorrection` — **must be rewritten
> to the post-R19 state-struct discipline** (literal `ByteSize`, declared header framing,
> `state_struct`/`state_array` rows, golden vectors at its bump); it predates the layout-clause
> widening entirely; `CorrectionPolicy` — must consume C5's `DeathTick`/`DespawnCommitTick`
> semantics and emit §C13 codes from D-0's registry.
>
> **The 3 files below that DO NOT EXIST are REDESIGNED, not recreated:**
>
> | File | Disposition |
> |---|---|
> | `ReplayEventGate.cs.proposed` | **Premise FALSIFIED.** C4's `CommittedEventLog` + C5's frontier-gated `Promote` **are** the layer × execution-mode emission rules — landed and load-bearing. The redesign is the **phantom-kill-feed eviction mechanism**, which **landed in D-pre** (`CommittedEventLog.EvictPendingAfter`, argued in `docs/proposed/phase-d-pre/EVICTION_NOTE.md`). Nothing further is owed here. |
> | `ReconciliationPlan.cs.proposed` | **Redesigned** against the landed host/rollback seams. Owner: D-3. It is the caller of the eviction mechanism above. |
> | `RemoteSnapshotBuffer.cs.proposed` | **Reassigned to D-6** — it had no owning bundle, and D-6's baseline/state channel is its natural home. **Not built before then.** |
>
> ⚠ **`INTEGRATION.md` IS SUPERSEDED AND WAS NEVER IN THIS PACKAGE.** The five sibling links
> below (`[INTEGRATION.md](INTEGRATION.md)` §3/§5/§6/§7) are **broken today** and always were —
> the only file of that name is `docs/proposed/sol-b2-prediction/INTEGRATION.md`, a different
> package. So this correction records **supersession of INTENT, not an edit in place.** The
> nine-decision consumption gate it described was a monolith designed before the ledger
> discipline existed; C5 proved the leaner mechanism catches what document review misses (the
> impossible pre-declaration in ledger entry 2, the salt collision, the ordinal contradiction).
> **Superseded by: the charter + per-bundle proposals ending in pre-declared atom lists + a
> per-bundle FINGERPRINT_LEDGER + per-bundle adversarial review.** Every nine-decision citation
> in this README points there now.
>
> **Line anchors in this package are STALE and are regenerated per-file at modernization time**
> (charter §6.6), never in a standalone sweep — the C5 lesson: regenerate at landing, because a
> sweep goes stale again before it is used.

| File | Target path | Purpose |
|---|---|---|
| `PredicateQuantizer.cs.proposed` | `Assets/Scripts/Simulation/PredicateQuantizer.cs` | Rounding that agrees bit-for-bit with `StateHashBuilder.AppendQuantized` and with B2-2's grid |
| `OwnerPredictionTuning.cs.proposed` | `Assets/Scripts/Simulation/OwnerPredictionTuning.cs` | Every tunable in one validated record; **the attachment quantum is required and unset** |
| `OwnerPredictionHistory.cs.proposed` | `Assets/Scripts/Simulation/OwnerPredictionHistory.cs` | 128-tick command + predicted-state rings (§C2), fixed allocation |
| `OwnerCorrection.cs.proposed` | `Assets/Scripts/Simulation/OwnerCorrection.cs` | The §C16 correction payload and its codec |
| `CorrectionPolicy.cs.proposed` | `Assets/Scripts/Simulation/CorrectionPolicy.cs` | Typed divergence → `None` / `SoftBlend` / `HardSnap`, with a coded reason |
| `ReconciliationPlan.cs.proposed` | `Assets/Scripts/Simulation/ReconciliationPlan.cs` | Decision + history → restore tick and replay range, 16-tick bounded |
| `ReplayEventGate.cs.proposed` | `Assets/Scripts/Simulation/ReplayEventGate.cs` | §C5 layer × execution-mode emission rules |
| `RemoteSnapshotBuffer.cs.proposed` | `Assets/Scripts/Simulation/RemoteSnapshotBuffer.cs` | §C16 remote interpolation buffer — **no owning bundle yet, see below** |

Test candidates are under [`tests/`](tests). Seven are EditMode and need no scene; one is PlayMode
and drives the real `PlayerMotor`.

---

## What this deliberately is **not**

- **Not `OwnerPredictionController`.** The map puts it at
  `Assets/Scripts/Networking/Players/OwnerPredictionController.cs`, and it is unavoidably engine- and
  NGO-coupled: it owns `PlayerMotor`, `NetworkBehaviour` lifetime, and the §C3 stage hook. It is
  specified method-by-method in [`INTEGRATION.md`](INTEGRATION.md) §3 instead of being half-written
  here.
- **Not the protocol lane action.** No `.tsv` was touched. The exact appends are written out in
  [`INTEGRATION.md`](INTEGRATION.md) §5 as text to apply, with the reason each one moves the A2-006
  surface fingerprint.
- **Not the D-3 matrix harness.** `Tools/d3-prediction-matrix.sh`, `analyze-d3.py` and
  `docs/MULTIPLAYER_D3_PREREGISTRATION.md` are D-3 deliverables that must be authored under the
  preregistration discipline `Tools/b1-latency-matrix.sh` already enforces — manifest first, output
  directory absent or empty, hashes recorded before run 1. Writing them here would produce an
  unpreregistered harness, which is worse than none.
- **Not a chosen attachment quantum.** See below.

---

## The attachment quantum is parameterized, and the gate is named

D-3's primary attachment mitigation is quantizing the *inputs* to the discrete branch — `gapNow`,
`gapAhead` and `excess` at `PlayerMotor.cs:780-782` and `:806-813`. The magnitude of that quantum is
the one number D-3 cannot start without, and it is **not chosen here.**

**The gate that supplies it:**

| | |
|---|---|
| Bundle | **B2-2 — attachment sensitivity grid** (execution map §3, B2-2) |
| Deciding test | `Tarsiege.Tests.AttachmentQuantizationGridTests.RecommendedQuantum_IsBelowTheHardCorrectionThreshold` |
| Tape-validity precondition | `Tarsiege.Tests.AttachmentQuantizationGridTests.TapeExercisesEveryAttachmentTransition` — must pass **first**, or every sweep row is a false green |
| Artifact | `Artifacts/multiplayer-b2-attachment-<date>/grid.json` |
| Field consumed | `recommendation.quantum`, with `recommendation.survives_epsilon` and `recommendation.residual_flips_per_ski_minute` |
| Off-ramp | B2-2 Done 4: if no `q` reaches zero flips at ε = 1e-3, the grid's output is an off-ramp trigger and D-3 takes the fallback instead |

`OwnerPredictionTuning` encodes that dependency structurally rather than in a comment:
`AttachmentMitigation.AwaitingGridEvidence` is the value you get if you construct the tuning without
deciding, and `Validate()` rejects it with `prediction.attachment_mitigation_unset`. A build that
reaches a live match with an undecided mitigation fails at construction, not at 150 ms on a ski line.

Both B2-2 outcomes are representable, and neither is preferred here:

- `PredicateQuantization` — the primary path. Requires a positive `AttachmentQuantumMetres`, whose
  provenance is the grid artifact above.
- `ServerConfirmedTransitions` — the fallback the map names ("server-confirmed transitions with a
  local grace window"). Requires a positive `AttachmentDisagreementGraceTicks` and forbids a quantum.

---

## Standing constraints these files are written against

Each is asserted by at least one test candidate; [`INTEGRATION.md`](INTEGRATION.md) §6 is the
constraint → test map.

1. **The server is authoritative.** Nothing here lets a client's predicted state become anyone's
   truth. `OwnerCorrection` flows server → owner only; there is no reverse path and no type that
   carries predicted state onto the wire (§C15.2, §C15.7).
2. **Host is never evidence.** No file here reads a host role, and the PlayMode candidate is written
   to run against pure structures so it cannot accidentally certify a host topology. The role gate
   itself is D-11's `ListenHostNeverPredicts`, and §7 of the integration notes records the exact
   coupling: once `OwnerPredictionController` exists, a host that predicts double-simulates on top of
   its own authority.
3. **128-tick command history, 16-tick maximum rollback.** Read from
   `SimulationProtocol.CommandHistoryTicks` and `SimulationProtocol.MaxRollbackTicks`. Neither value
   is re-declared anywhere in this directory — a second declaration is exactly how two numbers that
   must agree stop agreeing.
4. **Hard-snap rules are explicit, ordered and budgeted.** `CorrectionPolicy` evaluates a documented
   first-match ladder; a snap can never hide inside a blend (execution map §4 R2); and the 2.0 m hard
   threshold is the frozen B1 allowance, cited rather than re-derived.
5. **Typed diagnostics, never a bare `false`.** Every rejection, correction and suppression returns a
   `SimDiagnosticCode` from D-0's registry (§C13, ground rule G3). Three codes D-0's current draft
   does not contain are identified in [`INTEGRATION.md`](INTEGRATION.md) §7 with the append they need.
6. **Replay re-runs simulation and emits nothing else** (§C5). `ReplayEventGate` is the single place
   that rule is written down, and it is deliberately disjoint from D-4's `CommittedEventLedger`:
   the gate decides *by mode*, the ledger deduplicates *by key*. Overlapping them would give two
   authorities for one decision.

---

## Dependency contract

These files reference three types they do not own. If a bundle lands with a different shape, the
mismatch is here, not there.

| Type | Owner | Surface consumed |
|---|---|---|
| `SimDiagnosticCode` | **D-0** (lane slot 1) | the members listed in `INTEGRATION.md` §4, plus three appends |
| `PlayerCommand` | **D-1** (lane slot 2) | `Tick` (`uint`) and `Sequence` (`ushort`) only |
| `PlayerCommandCodec.ByteSize` | **D-1** | the constant, for the history ring's stride |
| `SequenceMath.IsNewer` | **D-1** | 16-bit wrap comparison, for the acknowledged-sequence check |
| B2-2 `recommendation.quantum` | **B2-2** | one float, via `OwnerPredictionTuning` |

`PredicateQuantizer` additionally must agree bit-for-bit with two things that already exist:
`StateHashBuilder.AppendQuantized` (`SimulationState.cs:97-109`) and B2-2's
`AttachmentPredicateGrid.QuantizeToStep`. `tests/PredicateQuantizerTests.cs.proposed` asserts both
directions; a disagreement means the quantum measured by the grid is not the quantum the motor
applies, which would make the grid's recommendation unusable without anyone noticing.

---

## Open defect found while writing these files

`PlayerMovementState.SimulationTick` is a **per-process motor counter**
(`PlayerMotor._simulationTickCount`, incremented in `Tick`), not a network tick — and it is inside
both `AppendExact` and `AppendDiagnostic`. Two peers that spawned on different frames therefore
produce different `DiagnosticStateDigest` values for identical physical state, permanently. That is
harmless for §C10 contract 1 (same-process capture/restore, which is what it was built for) and fatal
for any client↔server digest comparison, which is contract 3 — D-3's own territory.

It is why `CorrectionPolicy` compares **typed fields** and never a digest. Full write-up and the two
candidate resolutions are in [`INTEGRATION.md`](INTEGRATION.md) §7.1.

---

## How to consume this directory

1. Read [`INTEGRATION.md`](INTEGRATION.md) end to end. §7 lists nine decisions that must be made
   before any file here is copied; four of them change what the code should say.
2. Land B2-2 and read `recommendation.quantum` out of its artifact.
3. Copy `*.cs.proposed` to the target paths in the table above, dropping the `.proposed` suffix and
   the `// PROPOSED` header block.
4. Take protocol lane slot 3 (§5 of the execution map) and apply `INTEGRATION.md` §5 as one change.
5. Run both §C9 gates and the G6 MCP template. Neither gate covers `Assets/Tests/**`, so the test
   candidates can land first and independently.

---

## Line anchors — REGENERATED PER-FILE AT MODERNIZATION TIME (R25 §6.6, 2026-08-06)

Every `file.cs:NN` anchor in this package is **stale** and must be re-derived against the
landed tree by the executor who modernizes that file — **not** by a standalone anchor sweep.

This is a ruling, not a preference. The C5 lesson is that a sweep goes stale again before it
is used: anchors drift on every unrelated edit to the file they point into, so a batch
regeneration is accurate only until the next commit and then quietly wrong in a way that reads
as authoritative. Regenerating at landing costs the same total effort and is correct at the
one moment it is consumed.

Charter: `docs/proposed/phase-d-pre/CHARTER.md` §6.6.
