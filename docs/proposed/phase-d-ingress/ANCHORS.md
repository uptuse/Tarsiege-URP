# phase-d-ingress — line anchors are regenerated per-file at modernization time

Recorded 2026-08-06 per R25 §6.6 (`docs/proposed/phase-d-pre/CHARTER.md`, the binding D-phase
charter).

**This package has no README.** The other two D/B2 packages carry this note at the foot of
theirs; this file exists so the ruling is where D-1's executor will actually meet it rather
than only in the charter.

> **DISCHARGED 2026-08-06 for this package.** Every `.cs.proposed` file here was modernized
> against `ae885a7` (protocol v7) and carries its re-derived anchors in its own header, per
> the per-file rule below. The bundle plan is
> [`docs/proposed/phase-d-1/BUNDLE_PLAN.md`](../phase-d-1/BUNDLE_PLAN.md); the package is
> **review input, not an implementation licence** (charter §2 — D-1 is a wire change).
> `CommandDiagnosticCodes.cs.proposed` is SUPERSEDED: its subject landed in D-0 at v7.
> **D-1's version is 7 → 8** per map §5's FIFTH annotation, which corrects the fourth's
> double-count; the "8 → 9" below is withdrawn.

> **CLOSED 2026-08-07 — D-1 LANDED AND v8 IS FROZEN (history row 8, `0576a5f`).** Every
> `.cs.proposed` in this package has now been consumed or superseded:
>
> | File | Disposition |
> |---|---|
> | `PlayerCommand.cs.proposed` | **LANDED** as `Assets/Scripts/Simulation/PlayerCommand.cs` (with C2's 1/256° pitch requantization and C4's plain-integer enum members folded in) |
> | `PlayerCommandQueue.cs.proposed` | **LANDED**, split as designed: `PlayerCommandPacketMessage.cs` + `PlayerCommandIngress.cs` in Networking, plus the edits owed to `SimCommandQueue` — including the tick-keyed drain that replaced the silent collapse this file discovered |
> | `CommandAcceptance.cs.proposed` | **SUPERSEDED-IN-PART.** Its D-1 half landed as `PlayerCommandValidator.cs`. Its D-2 half — `ClientTickEstimator`, `MissingCommandPolicy`, `MissingCommandResolver` — is **re-homed and modernized in [`docs/proposed/phase-d-2/`](../phase-d-2/README.md)**, because a file whose other half has shipped cannot be modernized in place without lying about which half a reader is looking at. This file is KEPT, not deleted: it is the review input D-1 was judged against. |
> | `CommandDiagnosticCodes.cs.proposed` | SUPERSEDED at D-0 (unchanged). |
> | `PlayerCommandCodecTests` / `ValidatorTests` / `FuzzTests` | **LANDED** under `Assets/Tests/EditMode/Simulation/`, joined by `PlayerCommandTotalityTests` (the Q2 mandate), `SimCommandQueueTickDrainTests` (C1), `D1CommandGoldenVectorTests` (the post-append round-trip obligation) and `CommandIngressDisciplineTests`. |
>
> The bundle record is [`docs/proposed/phase-d-1/BUNDLE_RECORD.md`]( ../phase-d-1/BUNDLE_RECORD.md);
> the charter amendment that settled open question 1 is **R26**, at the foot of
> `docs/proposed/phase-d-pre/CHARTER.md`.

Every `file.cs:NN` anchor in the six `.cs.proposed` files here is **stale** and must be
re-derived against the landed tree by the executor who modernizes that file — **not** by a
standalone anchor sweep.

This is a ruling, not a preference. The C5 lesson: a sweep goes stale again before it is used.
Anchors drift on every unrelated edit to the file they point into, so a batch regeneration is
accurate only until the next commit and then quietly wrong *in a way that reads as
authoritative* — which is worse than an anchor obviously missing. Regenerating at landing costs
the same total effort and is correct at the one moment it is consumed.

## What else D-1's executor inherits

- **D-1's TRUE version is `8 → 9`** — see the FOURTH annotation in
  `MULTIPLAYER_B2_D_EXECUTION_MAP.md` §5. The third annotation and the v6 history row print a
  one-behind figure; the row is append-only and stands, and the fourth note is the one to
  trust.
- **Networked weapon-switch intent lands here** (charter §3): R24 §5's deferral folds into
  D-1, and the demo's known residual — the owning client's empty `WeaponController`, its HUD
  and viewmodel with nothing to show — dies with it. It is not a separate bundle.
- D-1 is a **single-append bundle**: land + bump in one stretch, v5-pattern, no deferral and
  no ledger beyond the bundle record. The multi-milestone R17 deferral pattern is for D-3
  only (charter §3).
- The apply script uses the **amended template**: exact-line `ALLOWED_PATHS` matching (nit b),
  mtime checks against **all** governed sources (nit c), and the post-append round-trip test
  obligation for any golden vectors it appends. The worked notes are at the top of
  `Tools/session/apply-v6-history.sh`.
