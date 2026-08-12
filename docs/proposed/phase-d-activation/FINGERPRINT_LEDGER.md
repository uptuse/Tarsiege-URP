# D-3b — FINGERPRINT LEDGER

Per charter §3 and the D-3a precedent: a per-bundle ledger with **pre-declared atoms**, seeded at
the current all-green state and one row per milestone. A milestone that cannot state its atoms
*before* it lands does not understand its own change.

**This ledger is unlike every one before it in exactly one way: the "pre-declared atoms" column is
`NONE` on every row, and the "expected fingerprint" column is the same value on every row.** That is
not a shortcut — it is the bundle's defining constraint, stated as data so a violation is a
measurement rather than an argument. POSTURE: *"D-3b is activation and pre-declares ZERO atoms: a
version spend appearing in it means the design is wrong — stop."*

**Rules, and they are not negotiable by an executor.**

1. A row is written **before** the milestone lands, with its atoms enumerated. Filling one in
   afterwards is the failure mode this file exists to prevent.
2. A milestone declaring 0 atoms must **prove** it: `--print-surface | shasum -a 256`
   **byte-identical** to the seed, and the line count unchanged at **414**. Not "no findings" —
   identical, with `diff` against the M0 capture EMPTY.
3. The surface is `const` (name **and value**) + protocol-visible `enumdecl`/`enumv` + governed-struct
   `field` rows + `SimulationConfig` layout + message rows
   (`Tools/check-simulation-boundary.sh:1586-1597` `protocol_surface()`, rooted at `SIM_ROOT` =
   `Assets/Scripts/Simulation`, `:273`). A `sealed class`, an interface, a local struct, a static
   method and a literal inside a static property are **not** surface — each is load-bearing in this
   bundle and each is **verified by measurement**, not by citing this rule.
4. **No milestone appends history and no milestone bumps `SimulationProtocol.Version`.** Unlike D-3a
   there is no M6-equivalent: this bundle stages nothing, writes no `apply-vN` script, and moves no
   golden. **If a milestone discovers it needs one, that is a STOP and a hand-back — not a new row.**
5. Goldens do not move. `Tools/boundary/a2/golden/**`, `protocol-history.tsv`,
   `evidence-baseline.tsv` and `Tools/boundary/baseline.json` are deny-listed and stay untouched;
   arguing with the hook means the executor is wrong.
6. **A milestone may also fail by moving A2-003/A2-005.** Both are inherited user-WIP red (1 and 3
   findings, `Player.prefab` + `SpinfusorBE`). They are required **UNCHANGED**, never zero and never
   blessed — the v10 append script's own scoped post-verify is the precedent.

---

## Seed — the state this bundle starts from

| | |
|---|---|
| Tree | `3a14f8a` (branch `claude/hud-playtest-fixes` — **do not switch**) |
| Protocol version | **10** — FROZEN, blessed 2026-08-09, **nothing staged** |
| Surface fingerprint | **`c84c03cf571ad49e`** |
| Surface lines | **414** |
| `golden_sha256` | `44dc8771a34bac67f18d1a7beeb5e4663227a120d122500e781d7350535671e7` |
| History row | **10** (of 10 — the next free version is 11 and **this bundle does not take it**) |
| A2 | **A2-006 = 0** with all six governed rules ZERO; A2-007 CLEAN; A2-003 / A2-005 at **1 / 3**, inherited user-WIP, required *unchanged* |
| Roslyn ratchet | 2 inherited findings (`PlayerAvatar`, `SkyDirector`) + 2 in the untracked user-WIP `WeaponPresentation.cs` |
| EditMode | **749 / 718 / 30 / 1** (total / passed / failed / skipped) — red set the same inherited 30 |
| PlayMode | 72 / 69 / 3 |
| reddiff | inherited user-WIP rows, **reported, never blessed** |
| Evidence precondition | **DISCHARGED** — MH measured 3600 ticks across two processes, **zero divergence**; no pass threshold claimed (§C10: cross-process agreement is not a guarantee) |

**What the seed does NOT include, and it matters for row 6.** OQ-1 tripwire 2's precondition —
**B2-3's separate-process envelope** — does not exist in the tree. The matrix may be built and run
without it; the **verdict** may not claim its envelope without it. See OQ-B10.

---

## Rows

| # | Milestone | Pre-declared atoms | Expected fingerprint | Landed | Verified |
|---|---|---|---|---|---|
| **0** | **Seed + baseline capture.** Re-measure `--print-surface` on the real tree, write it to a file, and record the control test counts. Nothing else. | — | `c84c03cf571ad49e` (414 lines) | ✅ 2026-08-09 | ✅ **MEASURED — 414 lines, full sha `c84c03cf571ad49e9873…`; controls EditMode 749/718/30/1, PlayMode 72/69/3** |
| **1** | **§C11 host-never-predicts guard — the bundle's FIRST landed test.** `IOwnerPredictionPath` marker (Runtime, **an interface is not surface**) + assertions G1–G4 + the **planted red** (a test-double prediction path registered into a `Server` session must FAIL the guard). Lands before anything compiles against a controller. | **NONE** | `c84c03cf571ad49e`, byte-identical, 414 lines | ✅ working tree, 2026-08-09 | ✅ **MEASURED byte-identical both directions; C-B1 discharged with discrimination** — guard neutered by a 2-line probe → the two guard tests failed for the RIGHT reason (*"Expected: HostNeverPredictsException But was: null"*, PlayMode stack through `RegisterSessionSystem:473 → RegisterGuarded:486`) while the two inventory tests stayed green; probe reverted, guard md5 identical before/after. EditMode 753/722/30/1, PlayMode 75/72/3, red sets set-identical; A2 byte-identical to control; coordinator re-verified surface + clean Simulation tree |
| **2** | **Client-side session composition** — `SimulationAuthority.PredictingOwner`, replacing the `client_role` refusal at `SandboxSimulationSessionInstaller.cs:101-106`. Registers **no** prediction path; M1's guard is extended to assert that. Uses only existing enum members. | **NONE** — `PredictingOwner` (`SimulationPrimitives.cs:175`) and every `SimulationExecutionMode` member (`:179-185`) already exist. **A new execution-mode member would be an `enumv` — STOP, do not append (OQ-B4).** | `c84c03cf571ad49e`, byte-identical | ✅ working tree, 2026-08-09 (first validation attempt REFUSED honestly — editor wedged by a reload-lock leak, recovered by coordinator TERM+relaunch; second attempt green after a fixture-isolation fix that also caught a frame≠tick bug) | ✅ **MEASURED byte-identical both directions (414, `c84c03cf…`), coordinator re-verified.** 5-system `PredictingOwner` session (`InstallPredictingOwner`), C4 event block deliberately omitted (argued: Server-gated no-ops + no committed-event ingress); `RegisterAvatar`/`AdoptOfflineAvatars` stand down to query-resolvability-only on clients (§C15.3 — a registered client gameplay actor would FIRE locally). EditMode **755/724/30/1**, PlayMode **80/77/3/0**, red sets SET-IDENTICAL; OQ-B11 (a) binds-and-ticks + (b) miscomposed-session-refused both green; M1 pins moved honestly (`ExpectedAuthorityLiterals` only, +part (d) role→authority→guard totality). Jobs 29433f68 / 9f9cf0e9 |
| **3** | **`OwnerPredictionController`** — Runtime half (`Runtime/Simulation/`, **not** `Runtime/Presentation/**`) + the §C16 enqueue half in `OwnerCorrectionRpc`. Stage hook at `SimStage.AcceptAndValidateCommands` = 1. Emits `correction_applied` and `prediction_history_overflow` — both already registered (`trace-events.tsv:87`, `:88`). | **NONE** — a `sealed class` in Runtime, an `ISimSystem` registration and a trace emission are not surface. **No threshold of its own** (C-D3-4: the policy's ladder is authoritative), so no literal needs a home. | `c84c03cf571ad49e`, byte-identical | ✅ working tree, 2026-08-09 | ✅ **MEASURED byte-identical both directions (414, `c84c03cf…`), coordinator re-verified; no float/double field on the controller (asserted reflectively).** OQ-B5 condition resolved: `MovementDivergence.Measure` does NOT read `SimulationTick` (pinned by test). OQ-B4's stop never fired: replay re-enters no pipeline and constructs no `SimContext` — the motor is driven directly through Begin/Tick/EndExternalTick, so no factory change was needed. Depth-1 latest-wins slot pinned (OQ-B6); restore = wholesale adoption in both arms (OQ-B5, deviation from §3.3 pseudocode argued); restore-with-zero-replay instead of NoOp-decline (escalate-never-strand). Marker pin flipped to exactly-one-implementor. Replay determinism measured on the 22° ramp: ≤0.02 m/0.02 m/s, zero attachment flips. EditMode **769/738/30/1**, PlayMode **83/80/3/0**, red sets SET-IDENTICAL; registry.py 51/51 exit 0. Jobs cc7690e9 / 56ceac19. Trace `status` cells stay `planned` — M4 flips them with the send side |
| **4** | **THE ACTIVATION UNIT** *(amended 2026-08-09 pre-landing — see note below)*: **server send side** (construct `OwnerCorrection` at `SimStage.BuildSnapshots` = 10, send over message id 5, **unconditional 60 Hz per OQ-B1**) **+ the client live wiring M3 measured as unowned**: the live `BindOwner` at avatar spawn, `SubmitCommand` from the send path, the owner motor re-enable, and **OQ-B3's two-writers suppression** (Phase-1 `NetworkTransform` suppressed at runtime for the predicting owner only, remotes untouched, two-writers test). ONE unit — a sender without a bound consumer and a consumer without a sender are each half a feature; if too big, the SERVER SEND alone may land and the activation half refuses to its own row with findings (the D-3a M4 precedent). **Declared TSV deltas (not atoms, still pre-declared):** `bandwidth-budget.tsv` `message_type 5` cells filled from the OQ-B1 contract, and the `trace-events.tsv` `status` cells for `correction_applied` + `prediction_history_overflow` flipped `planned`→`emitted` **in the same change as the emissions become live**. | **NONE** — no new type, no new message row, no new field on `OwnerCorrection`. **A delivery or max-size change to message 5 IS surface — OQ-B2, not an executor's call.** | `c84c03cf571ad49e`, byte-identical | **SPLIT 2026-08-09 (the refusal seam fired, as designed): SERVER HALF implementation-complete in the working tree** — `OwnerCorrectionSendSystem` (SystemId 32, stage 10), unconditional 60 Hz, `LastAcceptedSequence` moved to the applier's per-tick applied sequence (the plan's named seam was measurably wrong: newest-accepted runs ahead under §C2 redundancy → permanent rung-3 hard snap), `IsOwner` send-side §C11 refusal, bandwidth cells filled from contract (7980 / 60 / not-measured); editor-free gates ALL green (surface byte-identical both directions, A2-006 0, registry 51/51, Simulation git-clean). **Unity validation DEFERRED — editor held by a Codex lane; the executor's deferred-validation checklist is in its hand-back (expected EditMode 777 = control+8, PlayMode 83 unchanged).** **ACTIVATION HALF REFUSED → row 4b with findings** (three unbridged tick spaces — OQ-B12, plan §11) | ✅ **VALIDATED 2026-08-09 with row 4b** (jobs 646a1fed / 9366eab7 / two-process build-b2a46e2af8): send system live in the shipping bundle (11th system, pin moved), `correction_received` 59.9/s measured on a real client, §C2 dedup arithmetic confirmed (1176 accepted + 3522 duplicates ≈ 4×) |
| **4b** | **The activation half** *(restated 2026-08-09 by OQ-B12bis, plan §12 — the §11 (D′) design is SUPERSEDED: its premise recon FALSIFIED premise (c), the STOP gate fired as designed)*: **pure sequence-keyed addressing with the ≤-newest resolution rule** (L\* = newest local entry with applied sequence ≤ Q; wire unchanged — `AuthoritativeTick` stays the server-space echo anchor) **+ live `BindOwner`/`ReleaseOwner` + `SubmitCommand` + owner motor re-enable + OQ-B3 two-writers suppression + the `_tickBase` unbound-source latch guard (recon (a) latent bug), ONE unit** — each without the others is the strictly-worse free-running state. **The ≤ rule's own convergence claims (holds, fills, mirror-beat) must be pinned by EditMode tests BEFORE the live wiring lands.** | **NONE** — instance state + a read-only lookup (methods are not surface); wire layout and goldens untouched | `c84c03cf571ad49e`, byte-identical | ✅ working tree, 2026-08-09 (one compile STOP en route — the suppression predicate on a NetworkBehaviour was CS0012-unreachable from the EditMode asmdef; relocated to the plain static `PredictedOwnerTransformPolicy`, cause removed not worked around; one fixture rebuild — the M3-era forge Q=0xBEEF lands in SequenceMath's wrap-ambiguous region under sequence addressing, rebuilt on the trajectory-neutral rung-4 door with the arithmetic written into the fixture) | ✅ **MEASURED byte-identical (414, `c84c03cf…`); TWO-PROCESS EVIDENCE, 19.55 s client window, clean link: `correction_received` 1171 = 59.9/s · `correction_applied` 4 = 0.205/s (0.34%) · `rollback_history_exhausted` 0 · `correction_sequence_mismatch` 0 · `prediction_history_overflow` 0 · zero hard snaps (the named one-initial-snap residual did not even occur — four soft blends in a 63 ms connect burst, ticks 82–86, then 19.4 s quiescence; the ladder never left rung 0).** EditMode 808 total, red set SET-IDENTICAL to the inherited 30, zero D3b reds; PlayMode 83, only inherited + user-WIP reds; census pin 3→4 (fail-closed refusal); convergence pins 11/11 landed BEFORE wiring per §12. Structural finding recorded: under the ruled design, rung 3 and a replay are mutually exclusive by construction. PROVISIONAL thresholds in the composition root approved under the OQ-B8 shape — **M6's preregistration must PIN soft-position 0.25 m as a measured decision, never inherit it** |
| **5** | **Eviction generalization (OQ-7 / R27 §3)** — `EvictPendingAfter(plan.RestoreTick)` called once from M3's replay arm; the client tombstone window re-derived as a **Runtime static property**. | **NONE** — and the trap is named: **do not change the VALUE of `SimulationProtocol.MaxRollbackTicks`** (`SimulationPrimitives.cs:223`) **or `CommittedEventProtocol.RollbackRetentionTicks`** (`SimulationEventKeys.cs:121`). The surface prints const *values*, so a retune is an atom AND a §C2 timebase change. | `c84c03cf571ad49e`, byte-identical | ✅ working tree, 2026-08-09 | ✅ **MEASURED byte-identical (414, `c84c03cf…`), coordinator re-verified.** One-ledger discipline STRUCTURAL: the controller accepts no log from anyone — it resolves the session's own `SimulationEventRouter.Log`; a parallel ledger is unreachable and asserted so. Eviction BEFORE restore/replay (re-recorded events must not be duplicate-suppressed); uint→ulong widening seam with a one-lap wrap guard failing toward UNDER-evicting. OQ-B7 pin at the call site (re-review trigger verbatim; the non-owner-eviction consequence made visible). **Snap-arm eviction SCOPED OUT to D-6 with findings** — `Snap.RestoreTick = 0` by construction; evicting there is a second computation of the restore point, OQ-7's named failure. Retention split: `ServerRetentionTicks` 16 / `PredictingOwnerRetentionTicks` 32 (= 2 × the const, COMPOSED not retuned — a const move carries the client window), selected at `BindSessionAuthority` on the same line authority becomes fact; census pin moved deliberately (+`HealthTombstones.cs\|PredictingOwner\|1`, composes nothing, grants nothing). EditMode **819/788/30/1**, PlayMode **85/81/4**, red sets SET-IDENTICAL; +11 tests green. Jobs 3ff6920f / c9fc70c5 |
| **6** | **Preregistered D-3 matrix** — `Tools/d3-prediction-matrix.sh` + `docs/MULTIPLAYER_D3_PREREGISTRATION.md` + `Tools/analyze-d3-prediction.py`, to `b1-latency-matrix.sh`'s discipline (manifest first, output dir absent/empty, hashes before run 1, dirty-log gate **unloosened**, exit codes 0/1/2/64/66/69/73). Carries **OQ-1 tripwire 1** (attach-edge correction-clustering counter) and reads the **OQ-4 degraded state**. | **NONE** — `Tools/**` and `docs/**` only. **A new evidence codec, if one is needed, goes in `Networking/Evidence/`** — MH's landed precedent, whose five consts would have been five atoms. | `c84c03cf571ad49e`, byte-identical (measured **pre AND post**, since M6 may land at any point after M3) | ✅ 2026-08-10 | ✅ **MEASURED byte-identical PRE AND POST (414, full sha `c84c03cf…ee25a`, diff vs the M0 capture EMPTY both times — captures archived `Artifacts/d3b-surface/`); Simulation tree git-clean.** Gates proven before run 1: analyzer self-test RED via 2-line classification inversion (17 named fixtures, JSON verdict preserved — one abort-reporting defect found and fixed pre-freeze), all six refusal paths fired or code-verified with quotes (64/66/69/73/2; dirty-log 1 runtime-only by construction). Matrix ran 2026-08-10T02:08–02:34Z: verdict **`measured`**, 27/27 `collected`, zero shutout/failed, prereg frozen at `9e5f0d04…69b401`. **HEADLINE (result doc §2): the exhausted-snap loop is an ABSORBING STATE** — `_history.Reset()` on the snap arm + Q lagging authorship by 4–8 ticks (measured, mode 7) + OQ-B1's unconditional 60 Hz ⇒ one hard snap (B1 spawn placement, 1326–1679 m) latches exhausted-snap-at-60 Hz at ~0 m for the rest of the run, every condition incl. clean-20 (a/r 0.96–0.99, all `rollback_history_exhausted`); impairment INVERTS it (impaired-20 a/r 0.12 — loss opens regrow gaps), corroborating the mechanism. M4b's soft-only connect burst never engaged the latch — latent, not absent. **Fix is Runtime = NOT M6's; owed to a new pre-declared row with this result as evidence.** §6 branch: **D3 CONFIRMED** (n=53, p05 0.258, clean rates ≤ 0.593/s) — caveat recorded: 53/56 samples from clean-150; literal not moved. OQ-B1 60 Hz contract MEASURED delivered (~60/s all conditions). Tripwire 1 quiet (0.90–1.29); OQ-4 never entered (overflow 0); `correction_sequence_mismatch` 0 everywhere; superseded bound 0 = not-proven-nonzero. §9 expectation: 3/5 elements diverged, incl. **B1's impaired-150 command shutout DID NOT RECUR** (candidate: M2's FutureTicks 8→12, not claimed). Result: `docs/MULTIPLAYER_D3_B1_RESULT.md` (FROZEN) |
| **6b** | **Exhausted-rung convergence (OQ-B13, plan §13)** — the M6-measured absorbing-snap fix: harvest in-flight `(command, sequence)` pairs (sequence > Q, newest ≤ `MaxRollbackTicks`, COMPOSED) before the snap arm's `Reset`, re-drive them from the adopted wire state through `Replay`'s own seam, `Append` re-records with their harvested sequences. All in `OwnerPredictionController` (Runtime) against landed `OwnerPredictionHistory` API. **The absorbing-state pin must FAIL pre-fix (C-B1 discrimination) in the same change.** Then: rebuild, matrix R2 under the SAME frozen prereg → `Artifacts/d-3-prediction-matrix-r2/`, result `MULTIPLAYER_D3_B1_RESULT_R2.md`. | **NONE** — instance state + existing API; the trap is named: **any `Assets/Scripts/Simulation/**` edit or new const/enum/field is a STOP-and-hand-back, not a workaround** (§13's refusal seam). `MaxRollbackTicks` and `RollbackRetentionTicks` values do not move (M5's trap restated). | `c84c03cf571ad49e`, byte-identical (pre AND post, incl. post-R2-analysis) | ✅ `a8b4e1e`, 2026-08-10 (planted red proven pre-fix with discrimination, job 3472e874; suite 6/6 post-fix, job 4d23c592) | ✅ **MEASURED DISSOLVED — matrix R2 2026-08-12** (`Artifacts/d-3-prediction-matrix-r2/`, verdict `measured`, 27/27 `collected`, result `MULTIPLAYER_D3_B1_RESULT_R2.md` FROZEN). The absorbing loop does not recur anywhere: clean-20 hard snaps 18,723 → **43**, rhx 18,723 → **24** (non-absorbing), a/r 0.964 → **0.068** (rung 0 answers); health condition-invariant across the grid (a/r 0.064–0.069), mismatch 0, depth-exceeded 0, OQ-4 never entered, 60 Hz delivered (59.91/s all conditions). Surface **byte-identical pre-run AND post-analysis** (`Artifacts/d3b-surface-r2/`, 414 lines, `cmp` clean) — zero atoms held. §6 re-read fired **D2: RE-PIN INSUFFICIENT** (n=1,908; clean soft rates 3.75–3.97/s; 0.50/1.00 m counterfactuals still >2.0/s) — 0.25 m stays PROVISIONAL; the rate is a reconciliation-path finding (velocity-threshold majority 744–811/condition, outside §6's ladder). Rebuild provenance: release build `87f48e22…3c69051`, in-editor with PlayerBuilder's pinned options (Builds/ had been wiped; batch entry unavailable under the user's open editor). Attempt 1 disclosed and preserved (`…-r2-attempt1/`): 18/24+3/3 collected, then a **condition-independent server-boot freeze at tick 1** (1 of 22 boots; D-1 frozen-authority storm signature; flagged as its own task) plus a harness defect (failed rep writes no `run.json`, defeating DEVIATION 1's partial analysis) — reported, nothing edited between attempts. Residual findings owed to a successor row: hard-snap budget breach (43–50/condition, p50 15.54 m constant), soft-rate breach (~4/s clean). |
| **7** | **Instrument residue** — the `command_accepted` `required_fields` pin (OQ-B9) + regression pins on `056c0af`'s two live instruments. | **NONE** — a `trace-events.tsv` schema bump is not a protocol atom (D-2's precedent, stated in the row's own note). | `c84c03cf571ad49e`, byte-identical | ✅ working tree, 2026-08-12 | ✅ **MEASURED byte-identical (`--print-fingerprint`: version 10, surface `c84c03cf571ad49e`, golden `44dc8771…5671e7`); A2-006 0 OK.** OQ-B9 SITE VERDICT: the emission ran **inside the transport callback proper** — `SubmitInputRpc → PlayerCommandIngress.Submit → report` fires inline per command, and `RecordAcceptedCommand` read `transform.position` there (the SCHEMA 2 note's exact residue, restored by `056c0af`). Fixed in the ruling's order: the callback arm now STAGES (`StagedAcceptedRecord` list), the position is sampled once at the **LateUpdate drain `ReportAcceptedCommands`, AFTER the ingress commit** (same seam `ReportOwnerPrediction` uses), THEN schema 3→4 with all 15 fields REQUIRED (the historical 14 + D-2's `delta`) and the registry note rewritten to name the legitimate site — the note/tree contradiction dies with the note now true. registry.py 51/51 exit 0. Pins landed: `D3bInstrumentTests.CommandAcceptedDeclaresEveryFieldTheAnalyzerReads` (registry set exact, analyzer read-set ⊆ required, emitter source ⊇ required) · `.TheAcceptedRecordSamplesPositionAtTheTickBoundaryNotInTheCallback` (site pin: no transform read, no emission in the staging arm; drain ordered after commit) · `.TheCommitTolerantCarrierIsStillEmittedFromAssets` (BUNDLE_PLAN §3.7's spelling; this table's row 7 test list says `Tolerance` — plan/ledger drift noted, plan's name shipped) — all three green; D-1-era `CommandAcceptedCarriesTheFieldsTheAnalyzerMeasures` still green. EditMode **832/793/38/1** reddiff SAME, PlayMode **95/91/4/0** reddiff SAME (jobs 03ca5f20 / a854856d; full red sets pulled past the 25-cap via job.Result reflection). The 16 non-M7 reds new since 6b were BLESSED with root causes, not absorbed: jetpack production pass `12a1a06` (ribbon trails, mutable statics, jet climb-cap), spinfusor retirement `0322bae` (C4 inventory 21/22, gun grip rollout), weapon material/animation pass WIP — owner content, expiry 2026-09-30. AMBIENT, reported not fixed: Roslyn ratchet REGRESSED (20 findings, all in `Runtime/Movement/` jetpack/gun files from the same passes — none in this row's diff); A2-003 1 / A2-005 4 (recipes + stale SpinfusorBE inventory rows) inherited; `test_registry.py` stale `duplicate_or_out_of_order` expectation (task chip filed) |

> **AMENDED 2026-08-09, before M4 landed** — M3's hand-back measured a scope gap: the client's
> LIVE wiring (the `BindOwner` call, `SubmitCommand`, the owner motor re-enable) and OQ-B3's
> suppression sat in NO pre-declared row — the plan's M4 text covered only the server half, and
> the two-writers conflict OQ-B3 rules on cannot exist until the owner motor drives the
> transform, which happens exactly when the live loop closes. Row 4 is therefore widened to THE
> ACTIVATION UNIT with an explicit refusal seam (server-send-only may land; the activation half
> refuses to its own row). The C-D3-3/OQ-B11 precedent: an explicit, reviewed, pre-landing
> widening is the opposite of silent absorption.

**Rows 2, 3 and 5 are the ones most likely to be wrong**, and that is why they are pre-declared as
zero rather than left unstated. Row 2 touches session composition, which is where a new
`SimulationExecutionMode` member would want to appear; row 3 is the largest new type in the bundle
and the most likely to want a threshold const; row 5 is one line away from "just widen
`RollbackRetentionTicks` to 24" — which is an atom, a §C2 change, and a stop, in that order. Each
discovery must be made **by the fingerprint**, not by an executor's recollection.

---

## The zero-atom traps, enumerated once

Copied here from `BUNDLE_PLAN.md` §2 because the ledger is what an executor consults at landing.

| # | Trap | The landed precedent that proves the safe form |
|---|---|---|
| 1 | Any `const` under `Assets/Scripts/Simulation/` — the surface prints its **value** | `CommandAcceptanceWindow.Default` (M2, measured byte-identical); `GoldenCourse` (MH) — literals in **static properties** |
| 2 | Retuning `MaxRollbackTicks` (16) or `RollbackRetentionTicks` | `HealthTombstones.RetentionTicks` (`Runtime/Core/HealthTombstones.cs:106`) — a Runtime **static property** that composes, never redeclares |
| 3 | A fourth `SimDiagnosticCode` member | `CorrectionPayloadInvalid` **REFUSED** at M5; `CommandRangeInvalid` reused for all three rejection paths |
| 4 | A fourth `CorrectionKind` member | `ReconciliationPlan.cs:19-26` — four outcomes carried as `readonly bool`, an enum refused to avoid five atoms |
| 5 | A new field on `OwnerCorrection` or `PlayerMovementState` | M5's `WHAT IS DELIBERATELY ABSENT` block; `ByteSize = 85` stays the **literal** (`OwnerCorrection.cs:191`) |
| 6 | A second message row | message id 5 exists and is sufficient for M4 |
| 7 | Changing message 5's delivery or max size | surface — **OQ-B2** |
| 8 | A new evidence codec under Simulation | `DivergenceState0`'s codec lives in `Networking/Evidence/` (MH row) |
| 9 | Assuming an interface / `sealed class` / static method is not surface | ledger rule 3 — **verified at every D-3a milestone, never assumed** |

---

## Named acceptance tests, pre-declared per row

A row's tests are declared with the row, for the same reason its atoms are: a test named after the
fact is a test written to whatever landed.

| Row | Tests |
|---|---|
| 1 | `D3bHostNeverPredictsTests.AnAuthoritativeSessionRegistersNoPredictionPath` · `.RegisteringAPredictionPathIntoAServerSessionThrowsByName` · `.EveryCompositionEntryPointYieldsServerAuthority` · `.TheMarkerHasExactlyOneImplementorOutsideTests` · `D3bHostNeverPredictsPlayModeTests.AHostProcessCarriesNoEnabledPredictionPath` · **`.ThePlantedPredictionPathIsRefused` (the planted red)** |
| 2 | `D3bClientSessionCompositionTests.AClientRoleComposesAPredictingOwnerSession` · `.APredictingOwnerSessionRegistersNoPredictionPathAtM2` · `.AClientSessionSelectsPredictorColliderClasses` · `.TheServerCompositionIsUnchangedByteForByteInItsSystemSet` · `D3bClientSessionPlayModeTests.AConnectedClientNoLongerLogsNoBoundCanonicalSimulationHost` |
| 3 | `D3bOwnerPredictionControllerTests.APredictedTickAppendsExactlyOneHistoryEntry` · `.AnEchoCorrectionEmitsNothingAndMovesNothing` · `.ARefusedCorrectionMovesNothingAndIsNotCountedAsACorrection` · `.ASnapEmitsCorrectionAppliedWithBlendFalse` · `.ABlendEmitsCorrectionAppliedWithBlendTrue` · **`.ReplayFromHistoryReproducesThePredictionItReplaces`** · `.ReplayReAppliesCommandsAndNotStates` · `.TheRestoreTickPassedToEvictionIsThePlansRestoreTickAndIsComputedOnce` · `.AnOverflowReportEmitsPredictionHistoryOverflowWithUnackedTicks` · `.TheControllerContainsNoThresholdOfItsOwn` · `D3bCorrectionIngressTests.TheRpcEnqueuesAndAppliesNothingInsideTheCallback` |
| 4 | `D3bOwnerCorrectionSendTests.TheServerBuildsACorrectionAtBuildSnapshots` · `.ACorrectionIsSentOnlyToTheOwner` · `.NonOwningClientsReceiveNoCorrection` · **`.TheCommandLayoutIsUnchangedAndCarriesNoDisplacement` (§C15.2)** · `.TheDeclaredBandwidthRowMatchesTheMeasuredSendRate` · `.AHostSendsItselfNoCorrection` |
| 5 | `D3bEvictionTests.AReplayEvictsPendingEventsAfterTheRestoreTick` · **`.AMispredictedDeathNeverPromotes`** · **`.ALegitimatelyReRecordedEventStillPromotes`** · `.EvictionUsesThePlansRestoreTickAndComputesItOnce` · `.EventsAtOrBeforeTheRestoreTickAreUntouched` · `.ReadyEventsAreUntouched` · `.TheClientRetentionWindowSpansTheCorrectionEnvelope` · `.TheServerRetentionWindowIsUnchanged` |
| 6 | `analyze-d3-prediction.py --self-test` with planted fixtures proving **each verdict reachable in both directions**; `d3-prediction-matrix.sh` refusal paths exercised and quoted (64 / 66 / 69 / 73 / dirty-log 1 / version-unreadable 2) |
| 6b | `D3bExhaustedConvergenceTests.AHardSnapIsNotAnAbsorbingState` (**the planted red — must FAIL against the pre-fix controller, proven with discrimination**) · `.TheExhaustedSnapReplaysOnlyInFlightCommands` · `.TheSeededHistoryResolvesTheNextSequenceExactly` · `.TheReplayWindowIsCappedByTheRollbackContract` · `.ASnapStillResetsTheBranchGraceWindow` · `.ASoftBlendStillNeverResets` (M4b signature pin) · replay determinism re-measured on the 22° ramp (≤ 0.02 m / 0.02 m/s, M3's bound) |
| 7 | `D3bInstrumentTests.CommandAcceptedDeclaresEveryFieldTheAnalyzerReads` · `.TheCommitToleranceCarrierIsStillEmittedFromAssets` · `registry.py` closure green in the same change |

---

## Reported at seeding, not fixed

These were measured while writing this ledger. Each is recorded here so a later executor does not
rediscover it as news, and none is acted on by this bundle.

1. **POSTURE's instrument-debt list is stale on three of four items.** Commit **`056c0af`** (an
   ancestor of the D-3a seed `ba08d4f`) landed the first `commit_tolerated` emission
   (`Assets/Scripts/Networking/Bootstrap/NetworkTraceRecorder.cs:266-282`), restored
   `command_accepted`'s eight dropped fields (`NetworkPlayerOwnership.cs:811-844`), and **refuted**
   the stated client-1 suspect (the death-latch) with data, naming `Wall_7` at 9.93 m as the cause.
   POSTURE (Last-Reviewed 2026-08-08, lines 30-32 and 53-57) still lists all three as open.
   **Reported to the user; POSTURE is not edited by this bundle.**
2. **A live contradiction between the trace registry and the tree.**
   `Tools/boundary/a2/trace-events.tsv:71` declares `command_accepted` at schema 3 with **7**
   `required_fields`, and its own note states that `x`/`y`/`z` were removed at schema 2 because
   *"they were transform reads taken inside the transport callback… removing them is part of closing
   the §C16 residue."* `NetworkPlayerOwnership.cs:830` reads `transform.position` inside that same
   callback again and `:831-844` emits **14** fields. The registry treats `required_fields` as a
   minimum (`Tools/evidence/registry.py:281-288`), so nothing fails today — which is exactly why the
   D-1 regression was silent the first time. **OQ-B9.**
3. **There is no client-side simulation session, and a networked client's motor is switched off.**
   `SandboxSimulationSessionInstaller.cs:101-106` refuses on `LaunchRole.Client`;
   `NetworkPlayerOwnership.cs:281-288` then finds `SimulationHostBootstrap.Instance` null, sets
   `_motor.enabled = false` and logs an error. `BUNDLE_PLAN` §7.1's three-item contents list for
   D-3b does not name this; row **2** above exists because of it. **OQ-B11 asks whether it is even
   this bundle's.**
4. **`Tools/forge-graph.tsv:39`** — `EmitProtocolGoldenVectors`' input globs still omit
   `PlayerCommand.cs` and `OwnerCorrection.cs` (owed since M5). One cell fixes it; it is outside
   D-3b's declared delta, and D-3b moves no golden, so the false pass it enables cannot fire here.
