# D-3 — FINGERPRINT LEDGER

Per charter §3: a per-bundle ledger with **pre-declared atoms**, seeded at the current all-green
state and one row per milestone. The C5 lesson this exists for: the leaner mechanism catches what
document review misses — an impossible pre-declaration, a salt collision, an ordinal contradiction
— because a milestone that cannot state its atoms *before* it lands does not understand its own
change.

> **AMENDED 2026-08-07**, after the frontier review's APPROVE WITH CONDITIONS verdict and **before
> any amended milestone landed** — which is the only moment a pre-declared row may legitimately
> move. Changed: row 3 gains OQ-6's hard cap and OQ-5's split obligation; row 5 gains M5's second
> TSV delta `[C-D3-1]` and OQ-2's pre-declared golden regeneration; row 4 gains the widened M4 unit
> `[C-D3-2]` `[C-D3-3]` `[C-D3-8]`; **row H is new** (the divergence harness, `[C-D3-6]`). Row 1 was
> amended *before* M1 landed and is now filled in with its measured result.

**Rules, and they are not negotiable by an executor.**

1. A row is written **before** the milestone lands, with its atoms enumerated. Filling one in
   afterwards is the failure mode this file exists to prevent.
2. A milestone declaring **0 atoms** must prove it: `--print-surface | shasum -a 256` **byte-identical**
   to the seed, and the line count unchanged. Not "no findings" — identical.
3. The surface is `const` + protocol-visible `enumdecl`/`enumv` + governed-struct `field` rows +
   `SimulationConfig` layout + message rows (`protocol_surface()`,
   `Tools/check-simulation-boundary.sh`). A `sealed class`, a local struct, a static method and a
   literal inside a static property are **not** surface — each of those is load-bearing somewhere
   in this bundle and each is verified, not assumed.
4. **Only M6 appends history.** No milestone bumps `SimulationProtocol.Version`.
5. Goldens move **only** at M6, through the staged script, with the post-append round-trip test —
   which exists because a v6 golden turned out to be unreadable *after* it had been blessed.

---

## Seed — the state this bundle starts from

| | |
|---|---|
| Tree | `ba08d4f` |
| Protocol version | **9** |
| Surface fingerprint | **`647e6a6d9e040bfd`** |
| Surface lines | **397** |
| `golden_sha256` | `ec3e64fd5b35258278976011fb89d210a07202dc6e573bb1673c510e9a137088` |
| History row | **9** (of 9 — next free version is **10**) |
| A2 | all eight rules **ZERO** |
| Roslyn ratchet | 2 inherited findings (PlayerAvatar, SkyDirector), no third |
| EditMode / PlayMode | 652 / 621 / 30 · 65 / 62 / 3 |
| reddiff | REGRESSED on the 7 inherited user-WIP rows — reported, never blessed |

Row 9's own note names the defect that would have invalidated D-3's evidence
(`commit.victim_unresolved` latching the host); **D-2.5 fixed it and this stretch made its
tolerance countable in a trace**, so D-3 starts from an evidence source that works.

---

## Rows

| # | Milestone | Pre-declared atoms | Expected fingerprint | Landed | Verified |
|---|---|---|---|---|---|
| 0 | Seed | — | `647e6a6d9e040bfd` (397 lines) | ✅ `ba08d4f` | ✅ |
| 1 | `PredicateQuantizer` + `OwnerPredictionHistory` + `ReconciliationPlan` (+ `ReconciliationPlanner`) | **NONE** | `647e6a6d9e040bfd`, byte-identical | ✅ working tree, 2026-08-07 | ✅ **MEASURED byte-identical — 397 lines, `647e6a6d9e040bfd`, `diff` empty** |
| 2 | `FutureTicks` retune **8 → 12** (OQ-3) | **NONE** — the values are literals in a static property (`CommandAcceptanceWindow.Default`), not `const` declarations | `647e6a6d9e040bfd`, byte-identical | ✅ working tree, 2026-08-07 | ✅ **MEASURED byte-identical — 397 lines, `diff` empty** |
| 3 | `OwnerPredictionTuning` + `CorrectionPolicy` | `enumdecl CorrectionKind:byte`; `enumv CorrectionKind.{None=1,SoftBlend=2,HardSnap=3}`; `const CorrectionThresholds.CurrentSchemaVersion=1`; `const CorrectionBudgets.{FrozenHardCorrectionMetres=2, SoftCorrectionsPerSecondCeiling=2, HardSnapsPerTenPlayerMinutesCeiling=1}`; **3 appended `SimDiagnosticCode` members (N = 3, cap 6 — OQ-6), enumerated below** = **11 lines** | MOVES to **`0b9cc29343fbc932`**, 408 lines | ✅ working tree, 2026-08-07 | ✅ **MEASURED: the diff is EXACTLY the 11 pre-declared lines, no twelfth** |
| 4 | **F17 pair + R27 §2(c) ordering + frontier self-confirmation + vehicle respawn through the lifecycle, ONE unit** `[C-D3-2]` `[C-D3-3]` `[C-D3-8]` | **NONE** — behavioural only. Three named tests: an offline session commits a despawn; a non-server session never commits one; the stage-ordering test | **`0b9cc29343fbc932`**, 408 lines, byte-identical *(amended 2026-08-08 pre-landing — see note below the table)* | ✅ working tree, 2026-08-08 | ✅ **MEASURED byte-identical — 408 lines, `0b9cc29343fbc932`, `diff` EMPTY, re-verified independently by the coordinator** |
| 5 | `OwnerCorrection` + codec + **three** TSV rows + golden case *(amended 2026-08-08 pre-landing — see note below the table)* | `const OwnerCorrection.CurrentSchemaVersion=1`; `const OwnerCorrectionCodec.ByteSize=85` (**literal**); `field OwnerCorrection[1..3]`; `message_id 5 NetworkPlayerOwnership.OwnerCorrectionRpc <=192 Reliable` *(was `<=128` — arithmetically impossible: 85 payload + 48 `rpc_framing_allowance_bytes` = 133 > 128, A2-007 fires by design; 192 gives headroom under the 1200 ceiling)*. **Declared TSV deltas (not atoms, still pre-declared):** `config.tsv` `state_struct OwnerCorrection…header`, `codec-sizes.tsv` `PlayerMovementState 77` `[C-D3-1]` (pinned by a test against `PlayerMovementStateCodec.ByteSize`), **and `codec-sizes.tsv` `OwnerCorrectionMessage 85`** *(was omitted — A2-007's `wire_size` refuses any RPC parameter type absent from the table, "an unknown type is an ERROR, not a zero"; `PlayerCommandPacketMessage 61` is the precedent)*, plus the `protocol-messages.tsv` row 5 itself (editable, not deny-listed — the v5/v8 scripts *verify* the row, they do not write it). **Pre-declared regeneration (OQ-2):** golden-course and hash-trace outputs regenerate here, riding this milestone's existing golden movement — no separate spend | MOVES | ✅ working tree, 2026-08-08 | ✅ **MEASURED: the surface diff is EXACTLY the 6 pre-declared lines** (+ the derived `msgs 4→5` count line, a `wc -l` over message ids, documented in `MULTIPLAYER_A2_LINT.md:262` — not an atom). **414 lines, `18c84e9edc19dcb7`**, re-measured independently by the coordinator |
| 6 | **Staged v10 append** | version 9→10 in place | **`c84c03cf571ad49e`, 414 lines** *(recorded at staging 2026-08-08 — measured in the disposable mirror, not predicted)* | ✅ **BLESSED 2026-08-09** — the user delegated the keystroke in chat, explicitly; the script ran `--check` → `ready` then exited **`frozen`**: v10, surface `c84c03cf571ad49e` (414), golden `44dc8771…5671e7`, history row 10 present | ✅ **A2-006 = 0 with all six governed rules ZERO** (A2-003/005 unchanged at 1/3, inherited); **`D3CorrectionGoldenVectorTests` 5/5 LIVE GREEN** (job `d43763dc…`, full EditMode **749/718/30/1** — the 5 moved skip→pass, red set the same 30 names, verified by full-result reflection past the 25-cap) |
| **H** | **Divergence harness (MH)** `[C-D3-6]` — R25 §1's precondition for D-3 evidence and the (e)-tripwire detector. Not part of the append chain; ordered before any D-3 evidence claim, not before any milestone | **NONE** | byte-identical to whichever surface it starts from — measured pre AND post at landing, since H may land before or after M5/M6 *(amended 2026-08-08 pre-landing)* | ✅ working tree, 2026-08-08 (post-M5) | ✅ **MEASURED byte-identical pre AND post — 414 lines, `18c84e9edc19dcb7`, diffed both directions, re-verified by the coordinator** |

**Rows 1, 2 and 4 are the ones most likely to be wrong**, and that is why they are pre-declared as
zero rather than left unstated: a "small" change that turns out to touch a governed struct or add a
`const` is exactly the discovery this ledger is for, and it must be made by the fingerprint rather
than by an executor's recollection.

> **AMENDED 2026-08-08, before M4 landed** — rows 4 and H still carried the SEED fingerprint
> `647e6a6d9e040bfd` (397 lines) from before the table's amendment for M3's 11 atoms. A zero-atom
> milestone is byte-identical to the surface it *starts from*, and M4 starts from the post-M3
> surface: **measured today at `0b9cc29343fbc932…` sha-256, 408 lines** (`--print-surface`, RG via
> Unity Hub's ripgrep). Row 4 now pins that value; row H pins the *relation* rather than a value,
> because H is ordered against evidence, not against the append chain, and may legitimately land
> after M5/M6 have moved the surface. This is the "impossible pre-declaration" class the preamble
> names, caught by measurement at the only moment a row may move.

> **AMENDED 2026-08-08 (second), before M5 landed** — row 5 carried two defects the M5
> reconnaissance caught by arithmetic and by reading the gate: (1) `max_size 128` cannot hold an
> 85-byte payload plus the 48-byte `rpc_framing_allowance_bytes` (= 133) — A2-007 fires on the
> declared number by design; the row now says **192**. (2) "TWO TSV rows" omitted the wrapper's
> own `codec-sizes.tsv` row (`OwnerCorrectionMessage 85`), which A2-007's `wire_size` requires for
> any RPC parameter type — the same necessity that produced `PlayerCommandPacketMessage 61`. Three
> rulings recorded for M5's landing, none of which moves an atom: the proposal's
> `CorrectionPayloadInvalid` diagnostic code is REFUSED (OQ-6 fixed the set at M3, N = 3, and the
> pre-declared atom list has no `enumv`) — the malformed-payload path REUSES `CommandRangeInvalid`,
> already the planner's malformed-input code; the proposal prose's Unreliable-delivery argument
> loses to the pre-declared **Reliable** (the atom row is the reviewed decision; D-3b may revisit
> with measurement); and the proposal's `TryDeserialize` 2-byte header-offset defect is corrected
> at landing rather than golden-frozen — the exact `pack-default` failure class the round-trip
> test exists for.

---

## M3's diagnostic-code set — OQ-6's enumeration, N = 3 against a cap of 6

Ids are permanent once archived, so each member is listed with **the condition that emits it, the
operator action it implies, and the test that pins it**. A member that cannot fill all three columns
is a member that should not be spent. Three is not the cap being underspent — it is every distinct
operator action D-3 actually has.

| # | Member | Registered string | Emitting condition | Operator action | Test |
|---|---|---|---|---|---|
| 28 | `CorrectionSequenceMismatch` | `correction_sequence_mismatch` | `CorrectionPolicy` rung 3: the client's tick→sequence mapping ≠ `OwnerCorrection.LastAcceptedSequence` | fix command accounting — this is **not** a latency condition | `D3CorrectionPolicyTests.ASequenceMismatchSnapsBecauseReplayWouldReproduceTheDivergence` |
| 29 | `RollbackHistoryExhausted` | `rollback_history_exhausted` | `CorrectionPolicy` rung 1 / `ReconciliationPlanner` rung 2: the correction names a tick the 128-tick history no longer holds | **grow the history** | `D3ReconciliationPlannerTests.TheTwoRollbackConditionsReportDifferentCodes`, `D3CorrectionPolicyTests.AHistoryGapOutranksEveryMagnitudeAndReportsTheSplitCode` |
| 30 | `PredictionHistoryOverflow` | `prediction_unacked_overflow` | `OwnerPredictionHistory.Append` overwrote an un-acked prediction (OQ-4) | none at low rate — **a sustained rate is impaired-150, recorded as product truth** | `D3OwnerPredictionHistoryTests.TheOverflowReportDrainsAndItsPartsSumToTheCumulativeTotal` |

**OQ-5's split is member 29 and its whole content is the split.** `RollbackDepthExceeded` (= 24,
landed) keeps "deeper than the window → reduce correction latency"; 29 takes "older than history →
grow the history". One code for both was one counter for two opposite remediations.

**No synonym was appended.** `RollbackDepthExceeded`, `AttachmentThreshold`, `PositionThreshold`,
`VelocityThreshold`, `CommandFuture`, `CommandRangeInvalid` and `StateHashMismatchByComponent` are
all REUSED. **`BaselineMissing` was dropped from D-3's vocabulary entirely** — the planner used it
at M1 only because 29 did not exist yet, and the baseline vocabulary belongs to D-6.

**Registry rows landed with the members** (append-only, closure re-verified green, 0 problems):
four `reason-codes.tsv` rows — the three above plus **`rollback_depth_exceeded`**, which
`SimDiagnosticCodes`' own unmapped note reserved for *"D-3 (rollback depth) … when they build those
paths"*, and D-3 built them — and one new `trace-events.tsv` carrier,
**`prediction_history_overflow`**, because a code whose carrier is unregistered cannot be found in
a trace.

---

## M6 — STAGED 2026-08-08. The script is the deliverable; the keystroke is the user's.

| | |
|---|---|
| Script | `Tools/session/apply-v10-history.sh` (730 lines). `--check` on the real tree: **`ready`**, base `844d7df`, pre `18c84e9edc19dcb7` / expected post **`c84c03cf571ad49e`** (414 lines — 18 surface lines added, 1 removed: the version const changes in place), golden `ec3e64fd…` → expected **`44dc8771…5671e7`**, A2-006 3 → expected 0 |
| Template compliance `[C-D3-9]` | exact-line `ALLOWED_PATHS` (`grep -qxF`, matcher self-probed with a `.orig` sibling); mtime checks vs the emitted candidate; **freshness pin = SHA-256 over every governed input** (proven stronger than a commit diff: a change *committed over* the reviewed tree still voids); heredoc rows; duplicate-id + duplicate-schema-row guards; already-ran guards on the Version const from both directions; **real rollback** (every write staged against a backup; two rollback paths exercised to byte-identical pristine) |
| Refusals proven | 13 distinct paths exercised and quoted in the M6 hand-back: bad usage (64), dirty governed scope, moved mtime, moved content hash, edited candidates, second run, duplicate golden id, duplicate schema row, finding-count mismatch, unstamped/short/nonexistent base, two rollbacks |
| Blessing content | 2 `OwnerCorrection` state vectors (byte-asserted against the emitted candidates at run time, not transcribed) + 1 `ProtocolMessageSchema` row (re-derived from `--print-surface` at run time and required to equal the reviewed `95faff30eb71c74f`) + history row 10 + `SimulationProtocol.Version` 9→10 **and its pin test in the same transaction** (leaving the pin would manufacture a guaranteed red) |
| Deviations, coordinator-approved | (1) the script bumps the Version const itself — rule 4 forbids a *milestone* doing it, and M6's user-run blessing IS the designed place; v4–v9 were handed pre-bumped trees, so this is the first script whose pre/post fingerprints are BOTH pinned. (2) "all eight zero" post-verify is scoped: six governed rules at zero, A2-003/A2-005 required UNCHANGED (1 / 3, inherited user-WIP — `Player.prefab` + SpinfusorBE); `TARSIEGE_V10_REQUIRE_ALL_ZERO=1` restores the strict form once the WIP lands. (3) fixed an awk counting bug inherited from v5–v9 (`$(NF-1)` matched finding lines too — v10 is the first bump run against a tree with inherited non-zero rules, the first that would have hit it) |
| Note | row 3's shorthand prints the `CorrectionBudgets` consts as integers; the measured surface text is `2.0f / 1.0f / 2.0f` — the script pins the measured text, and the shorthand is left as shorthand |

---

## MH — landed 2026-08-08 (after M5), measured. D-3's evidence precondition is DISCHARGED.

| | |
|---|---|
| **The measurement** | 3600 ticks, two processes (built players, `smoke-two-process.sh` lineage): **zero divergence** — no differing tick, no differing component, `attached` disagreement 0.000/ski-minute (0.371 ski-minutes), position/velocity delta p50/p95/max all 0, `ExactStateHash` 3600/3600. One-lap probe-comparable run (960 ticks, 771 ski ticks): identical picture. **No pass threshold claimed — a number is the deliverable**, and the report's first line states cross-process agreement is not a guarantee (§C10) |
| **Surface** | byte-identical pre AND post — 414 lines, `18c84e9edc19dcb7`, diffed both directions, coordinator re-verified. The zero-atom trap was real and dodged twice: `GoldenCourse` uses static properties (M2 precedent), and `DivergenceState0`'s codec lives in `Networking/Evidence/` because its five consts would have been five atoms |
| Two false greens the harness caught while being built | (1) the avatar left the 120 m ramp at tick 1284 and 2314/3600 ticks were free-fall agreeing about nothing — fixed via `GoldenCourse.RampWidthFor`, and grounded/airborne tick counts are now reported with a >25% contamination warning; the attachment probe's own course reaches \|x\| = 57.94 m, two metres from its ramp edge (reported). (2) PhysX is collider-scale-sensitive: a 900 m vs 3600 m ramp diverges at tick 208 (max 0.0001 m, re-converges by 959) — "a longer ramp is the same hill" corrected from asserted to measured |
| Deliverables | `Tools/divergence-two-process.sh` (refusals exercised: exit 64/66/73), `Tools/analyze-divergence.py` (stdlib, `--self-test`, **proven red** — 2 planted failures fired), `Assets/Scripts/Simulation/GoldenCourse.cs`, `DivergenceState0/CourseRunner/ScenarioCoordinator` (Networking/Evidence), `SimulationState.TryFindFirstDivergingComponent` + per-component digests (first emitter of the long-dormant `StateHashMismatchByComponent`; **no new diagnostic code — OQ-6 respected**), `DivergenceHarnessTests.SelfReproducibleInOneProcess`, `ComponentDiagnosticTests.FirstDifferingComponentIsNamed`, `docs/MULTIPLAYER_C_DIVERGENCE_RESULT.md` (frozen, written once) |
| GoldenCourse unification | `AttachmentDeterminismTests` MIGRATED, byte-identical (pinned by an independent transcription in `GoldenCourseTests`). `FixedStepEquivalenceTests`/`PhaseC1` third copy NOT migrated — their trajectories differ measurably (move vector after tick 510, jet window, 160-wide ramp, gravity −20) and their tolerances are tuned to it, so migration would silently re-tune a passing gate; both now carry a comment naming `GoldenCourse` and the three differences. Invisible drift became documented drift |
| Gates | EditMode 738/702/30 → **749/713/30** (+11 green); PlayMode 68/65/3 → **72/69/3** (+4 green); red sets byte-identical; reddiff same-as-control. Ratchet unchanged. A2-006 = 3 (all M6's), A2-007 clean, self-test 46/0. registry.py 51/51 unchanged — the harness's `div_*` NDJSON events are a separate diagnostic stream, deliberately NOT a session-trace schema bump (which would have broken three landed gates) and carry no reason codes, so registry closure does not govern them |
| Provenance | the "(e)-tripwire" lettered list is NOT in the tree (searched docs + `git log --all -S`); MH is built to C6 Part B + §4.2 + `[C-D3-6]`, and this row records the gap |

Scope note: one host, one CPU, one build, one avatar on static geometry — B2 owns the matrix
and the shared-scene reading. C6 Part A (SIM008/009, A2-010) is untouched and stays C6's.

---

## M5 — landed 2026-08-08, measured. The bundle's only golden movement, staged not appended.

| | |
|---|---|
| **Surface** | 408 → **414 lines**, `0b9cc29343fbc932` → **`18c84e9edc19dcb7`** (full sha256 `18c84e9e…aed2c47`). The diff is **EXACTLY the 6 pre-declared lines** plus the derived `msgs` count — no seventh atom. Measured by the executor and re-measured independently by the coordinator |
| Landed | `Assets/Scripts/Simulation/OwnerCorrection.cs` (struct + `OwnerCorrectionParseResult` + codec, `ByteSize = 85` literal, derivation `2+4+2+77` in comment + test); `Assets/Scripts/Networking/Players/OwnerCorrectionMessage.cs` (`INetworkSerializable` wrapper, `PlayerCommandPacketMessage` pattern); `OwnerCorrectionRpc` on `NetworkPlayerOwnership` (`SendTo.Owner`, **Reliable**, applies NOTHING — records `correction_received`; the controller is D-3b's, whose first test is the §C11 host-never-predicts guard) |
| Rulings honoured | header-offset defect FIXED (tick at 2, seq at 6, movement at 8 — `TheHeaderIsAtZeroAndTheTickAtTwo` reads named bytes, since a reader and writer sharing the mistake still round-trip); `CommandRangeInvalid` REUSED for all three rejection paths (`correction.byte_length` / `correction.schema_version` / movement validation) — `CorrectionPayloadInvalid` refused per OQ-6; Reliable stands; max **192**; no `ComponentName` const |
| TSV rows | the three pre-declared (`config.tsv` state_struct row; `codec-sizes.tsv` `PlayerMovementState 77` `[C-D3-1]` + `OwnerCorrectionMessage 85`) + `protocol-messages.tsv` row 5 (fingerprint `95faff30eb71c74f` read off the gate's own emission, not guessed) |
| **Deviations, gate-compelled, coordinator-approved** | `trace-events.tsv` **`correction_received`** carrier (receipt ≠ application; an event whose carrier is unregistered cannot be found in a trace — M3's precedent) and `bandwidth-budget.tsv` **`message_type 5`** (registry.py E9 fails a declared message with no ledger row; charged `per_client_downstream`, all cells not-allocated — D-3a sends none). Neither is a surface atom |
| Gates | A2-006 **3 findings, all M6's to clear** (fingerprint moved at Version 9; no `OwnerCorrection` golden row — rule 6q by design; no `ProtocolMessageSchema` golden row — the gate prints the exact row M6 appends, schema `95faff30eb71c74f`). **A2-007 CLEAN** — 192 and the wrapper size row did their job. A2-001/2/4/8 zero; A2-003/005 inherited. Self-test 46/0. Roslyn identical to control (2 inherited + 2 untracked user-WIP). registry.py OK (51 codes, 51 events, 12 ledger rows) |
| Tests | EditMode control 719/688/30 → **738/702/30** (+19: 14 live green in `D3OwnerCorrectionCodecTests`, 5 self-ignoring by name in `D3CorrectionGoldenVectorTests` until M6 appends). PlayMode 68/65/3 unchanged. Red sets **byte-identical**; reddiff SAME. D1/C5 golden round-trip suites stayed green. Smoke pass |
| Goldens | candidates only, `Artifacts/protocol-goldens/state-vectors.tsv` 10 → 12 rows: `correction-default` + `correction-extremes`, both 85 bytes, **decoded independently in Python** (not through the codec that wrote them) — schema 1 at 0, tick at 2, sequence at 6, 77-byte movement at 8. Deny-listed goldens untouched; the blessed rows are M6's |
| OQ-2 | hash appends STAY (no digest field shipped — `WHAT IS DELIBERATELY ABSENT` doc in `OwnerCorrection.cs`); golden-course/hash-trace are test-held, nothing regenerated silently |

**Owed / reported, not fixed:** `Tools/forge-graph.tsv:39` — `EmitProtocolGoldenVectors` input globs omit `PlayerCommand.cs` (D-1's gap) and now `OwnerCorrection.cs`: a codec change that does not touch `ProtocolGoldenVectors.cs` silently skips the step, a false pass (one cell fixes it; outside M5's declared delta). `STATUS.generated.md` left stale on purpose — regenerating would bake the user's uncommitted WeaponPresentation findings into a tracked generated file.

---

## M4 — landed 2026-08-08, measured. The obstruction-B package did NOT defer to D-8.

| | |
|---|---|
| **The four-item bar** | ALL FOUR met as one unit: (1) `Health.cs`'s in-tick `Destroy` deleted for governed removals, despawn EXECUTION added; (2) drain-precedes-execution pinned by a schedule test; (3) frontier self-confirmation, server-only; (4) vehicle respawn through the registration door, event-driven station |
| **Surface** | **byte-identical, 408 lines, sha-256 `0b9cc29343fbc932…`, `diff` EMPTY** vs the pre-M4 capture — measured by the executor AND re-measured independently by the coordinator. `Assets/Scripts/Simulation/**` untouched |
| Mechanism | `DespawnExecutionSystem` (SystemId 31, stage 11 `CommitConfirmedEffects`, order `short.MaxValue` vs the adapter's 0 — the removal moved UP to 11 because moving `DeathStateCommitSystem` down is determinism-visible and R27bis refuses it). One-tick lag death→commit→execute is the design. `CommitAdapterSystem` self-confirms AFTER the drain via `frontier as ConfirmationFrontier` — the write capability is off `IConfirmationFrontier`, so a transport-fed or fake frontier is structurally unwritable `[C-D3-8]`. `frontier-0-is-unusable` STAYS, pinned by `FrontierZeroIsStillUnusableAfterSelfConfirmation` |
| The ungoverned boundary | `DefersDespawn` true only for a non-replayed authoritative pipeline tick; every other case (no sim host / unbound Health / out-of-tick / predicting peer / replay) keeps immediate removal — else every unbound `destroyOnDeath` object strands at 0 hp. Pinned in EditMode (decision, 4 authority×mode combos) and PlayMode (execution) |
| The door | `RegisterRuntimeSpawnedEntity`: **bit-50 simulation-spawned** id via `DeriveDeployable(bit-49 spawner salt, session-monotonic sequence)` — bit-49 re-derivation REJECTED (hands the replacement its predecessor's still-tombstoned id for 16 ticks), bit 48 REJECTED (mid-declaration under OQ-8). Collider registration + prune mirror the avatar pattern; `MatchWorldReset` routes through the same door |
| Tests | Three named ledger tests green. New `D3DespawnExecutionTests` (7) + `D3VehicleLifecyclePlayModeTests` (2). EditMode control 712/681/30 → **719/688/30** (+7, red set **byte-identical**); PlayMode control 66/63/3 → **68/65/3** (+2, red set **byte-identical**); reddiff verdicts identical to control (inherited user-WIP rows, reported never blessed). `D25TombstoneToleranceTests` 16/16. **`VehicleRespawnPlayModeTests` 5/5 green in isolation AND in the full run**, both control and post. `C4ProductionLifecycle` 10→11 / `C4ShippingSceneBind` 9→10 SystemCount — those assertions exist to fail exactly like this |
| Ratchet / A2 | Roslyn identical to control (2 inherited + 2 in an **untracked** user-WIP `WeaponPresentation.cs` — present in control, not M4's); SIM003 13/13, SIM004 28/28 unmoved. A2-006 in the pre-declared M3 deferral shape; A2 self-test 46/0 |

**Deviations, argued at their sites:** executor is a new system, not a `DeathStateCommitSystem` line (R27bis); station learns via an instance event on `Health`, not `GameEvents` (a `GameEvents` raise would push SIM004 to 3 vs baseline 2 — a ratchet regression); execution pinned in PlayMode, decision in EditMode (`Destroy` is illegal in EditMode); `VehicleRespawnPlayModeTests` fixtures stay unbound — they now cover the ungoverned branch (a real shipping configuration), the governed branch has its own fixture.

**Owed / reported, not fixed:** `VehicleRespawnPlayModeTests`' two `expected-failures.tsv` rows are now unexercised debt (the GroundProbe leak they describe no longer fires — removal is its own change per red-set-policy); stale "twelve prefabs" doc comments (`DamageEgressSystems.cs`, `Health.cs` — actual count 20); `tarsiege_console_triage` misclassifies a deliberate `LogWarning` in `SettingsStoreTests` as an error (tool quirk, pre-existing).

---

## M2 — landed 2026-08-07, measured

| | |
|---|---|
| Change | `CommandAcceptanceWindow.Default` **(8, 12) → (12, 12)**; the `FutureTicks` doc rewritten from PROPOSED-UNMEASURED to the measurement; `DedupWindowBits`' invariant comment re-derived at the new span; the Q7 instrument's own doc at `NetworkPlayerOwnership.cs` records that it delivered |
| **Surface** | **byte-identical, 397 lines, `diff` EMPTY** — the zero-atom claim measured, not assumed |
| Derivation | 12 is the first value **strictly above** the observed max of 11 across two independent B1 matrices (p99 9–10 under impairment). The accepted-command p99 that reads 7–8 is **right-censored at this very field** and is never the source |
| Constraint re-verified AT the new value | `SpanTicks` 21 → **25**, still `< DedupWindowBits` (64); the validator's constructor refuses a window it cannot cover, and `DedupWindow_StrictlyContains_TheAcceptanceWindow` now pins 12 + 12 + 1 |
| Tests | `FutureTicksIsTwelve_MeasuredWithOneTickOfMarginOverTheObservedMax` states the number **against what it was measured against**, not as a literal |

**NOT DONE, and it is owed:** the one-condition matrix re-run confirming the `impaired-100`
`command_future` refusals drop. It needs a live B1 harness run and is recorded here as outstanding
rather than assumed from the arithmetic — see §"Outstanding" at the foot of this file.

---

## M1 — landed 2026-08-07, measured

| | |
|---|---|
| Landed files | `Assets/Scripts/Simulation/PredicateQuantizer.cs` · `OwnerPredictionHistory.cs` · `ReconciliationPlan.cs` (carries `ReconciliationPlan` + `ReconciliationPlanner`) |
| Tests | `Assets/Tests/EditMode/Simulation/D3{PredicateQuantizer,OwnerPredictionHistory,ReconciliationPlanner}Tests.cs` — **32 tests, all green** (7 / 13 / 12) |
| **Surface** | **`--print-surface` byte-identical to the seed. 397 lines. `647e6a6d9e040bfd`. `diff` against the pre-M1 capture is EMPTY.** The zero-atom claim is measured, not asserted |
| A2 (rg) | all eight rules **ZERO** (A2-008 SKIP: no evidence log presented, which is not a pass and is not claimed as one) |
| Roslyn ratchet | 2 findings, both inherited (`PlayerAvatar.cs:338`, `SkyDirector.cs:1053`), **no third**. Note: the Roslyn gate's roots are `Runtime` + `Networking`, so it does not scan `Assets/Scripts/Simulation/**` at all — the rg gate is M1's real §C9 coverage |
| EditMode | **684 / 653 / 30** (was 652 / 621 / 30). +32 total, +32 passed, **red set byte-identical to the pre-M1 control run** — zero new, zero fixed |
| PlayMode | **65 / 62 / 3**, identical to the control |
| reddiff | **REGRESSED, inherited and unchanged** — 6 EditMode + 1 PlayMode ids lack a row in `expected-failures.tsv` (Jetpack visual ×2, RibbonTrail ×3, StaticReset ×1, `Jetpack_GroundedHold_LiftsOffQuickly`). All are user-WIP presentation/tuning reds present in the control run. **Reported, never blessed** — M1 adds no row and fixes none |

**Three deviations from the M1 proposals, each argued at its landed site and in the proposal's
landed banner.** (1) `PredictionTickMath` is NOT landed — D-1 shipped `TickMath` for the same width
and purpose, so a third copy of a wrap helper was refused. (2) OQ-4's ruling is implemented in the
history (`Acknowledge` / `UnackedTicks` / `UnackedOverflowCount` / `IsDegraded`), which postdates the
proposal text. (3) The planner's ladder is the C-D3-4/5 amendment: `Snap` where it used to `Refuse`,
`Refuse` reserved for malformed input, and an echo parameter. None of the three moves an atom.

---

## Atom arithmetic — what B2-2's discharge saved

The pre-B2-2 shape of this bundle carried an attachment selector D-3 could not choose. Deleting it
removes, from the surface:

```
enumdecl AttachmentMitigation:byte                       1
enumv    AttachmentMitigation.AwaitingGridEvidence = 1   1
enumv    AttachmentMitigation.PredicateQuantization = 2  1
enumv    AttachmentMitigation.ServerConfirmedTransitions 1
const    AttachmentMitigationSettings.CurrentSchemaVersion = 1
const    AttachmentMitigationSettings.ContentPayloadBytes = 8
field    AttachmentMitigationSettings.{Mitigation, QuantumMetres, DisagreementGraceTicks}   3
                                                        ─────
                                                          ~9
```

**≈9 surface lines D-3 no longer spends**, because an experiment ran and answered. That is the
charter's proposals-first discipline paying for itself in the one currency the protocol counts —
and it is also why "keep the enum for later" was refused: enum members are permanent once archived,
so shipping a selector whose only admissible value is *do nothing* would freeze a decision that has
already been made.

---

## Staged append (M6) — the ritual, stated so it is not improvised

`Tools/session/apply-v10-history.sh`, written to the **amended** template (charter §3):

- **exact-line `ALLOWED_PATHS` matching** (nit b) — not a prefix match;
- **mtime checks against every governed source** (nit c);
- a **freshness pin**: it re-checks that the tree is still what the reviewer approved and exits
  `2 "void"` if it moved. *A script without the pin launders an unreviewed tree through a
  reviewed-looking wrapper and is worse than none.*
- **heredoc** for the appended rows;
- **golden REPLACE, not append**, for the one message-schema row that changes — the D-1 pattern,
  with first-match-wins lookup and the duplicate-id guard already in
  `check-simulation-boundary.sh`;
- the **post-append round-trip test** for every golden vector it writes.

It is handed to the user. **No executor runs it**, and no executor edits
`Tools/boundary/a2/golden/**`, `protocol-history.tsv`, `evidence-baseline.tsv` or
`Tools/boundary/baseline.json` — all deny-listed, and arguing with the hook means the executor is
wrong.
