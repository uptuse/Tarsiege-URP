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
