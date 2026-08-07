# D-3 — BUNDLE PLAN · owner prediction, reconciliation, correction

**Proposal space only.** Written 2026-08-07 against the landed tree at `ba08d4f`. Nothing under
`Assets/`, `Tools/`, `Artifacts/` or `.github/` was modified to produce it. C5-shaped per charter
§3: pre-declared atom lists per milestone, a `FINGERPRINT_LEDGER.md` seeded at the current
all-green state, a declared deferral, and **one staged v10 at bundle end**.

**Authority:** `docs/proposed/phase-d-pre/CHARTER.md` (R25 + coordinator correction + R26 + R27 +
annex + R27bis). Where this plan disagrees with `MULTIPLAYER_DESIGN.md`, this plan is wrong.

---

## 0. What changed under D-3 while it waited, and what each change costs it

Six things landed since the 2026-08-01 package was written. Four of them **shrink** D-3.

| Landed | Effect on D-3 |
|---|---|
| **B2-2 ran** (`Artifacts/b2-2-run{1,2}/grid.json`) — verdict `primary_supported`, **quantum 0** | The attachment mitigation is **unnecessary**. `AttachmentMitigation` + `AttachmentMitigationSettings` are DELETED — ~9 surface lines D-3 no longer spends, and the one blocking input it could not start without is discharged. |
| **D-0** landed the registry | 29 `SimDiagnosticCode` members exist, incl. `RollbackDepthExceeded` = 24, `PredictedArtifactMergeTimeout` = 16, `PredictedArtifactCancelled` = 17. D-3 **reuses** these; a synonym splits a counter in half forever. |
| **D-1** landed the command wire | `PlayerCommand.Tick`/`.Sequence`, `SequenceMath` (PlayerCommand.cs:387), `PlayerCommandCodec.ByteSize` = 14. The history re-anchors on real types instead of a dependency contract. |
| **D-2** landed the clock estimator + `delta` on both command events | P3 became measurable at all, which is how §2's `FutureTicks` finding exists. |
| **D-2.5** landed the tombstone + (this stretch) its live carrier | `commit.victim_unresolved` no longer latches the host on a legitimate retirement — the defect that "invalidated D-2's primary evidence source and will invalidate D-3's" (history row 9's own note). |
| **D-pre** landed `CommittedEventLog.EvictPendingAfter` (CommittedEventLog.cs:549) and **withdrew F17 with findings** | The server half of the phantom-kill-feed mechanism exists; D-3 is its caller. F17 arrives here carrying two measured obstructions — §4. |

---

## 1. Milestones, in dependency order

Deferral declaration (R17/C5 pattern): **milestones M1–M4 land with NO version bump.** The bundle
holds one staged append at the end (M6). Nothing is appended per-milestone, and no milestone may
be reordered ahead of M0.

| # | Milestone | Atoms | Fingerprint after |
|---|---|--:|---|
| **M0** | **Seed the ledger + prove the zero-atom claim.** Record `647e6a6d9e040bfd` / history row 9 / golden `ec3e64fd…` as the baseline, and assert `--print-surface` is byte-identical after every subsequent zero-atom milestone. | 0 | `647e6a6d9e040bfd` |
| **M1** | `PredicateQuantizer` + `OwnerPredictionHistory` + `ReconciliationPlan` — the pure half. Unit-testable in EditMode with no scene. | **0** | unmoved |
| **M2** | `FutureTicks` retune (§2) — a decision with an argument and a test, not a literal edit. | **0** (verified: the values are literals in a static property, not consts) | unmoved |
| **M3** | `OwnerPredictionTuning` + `CorrectionPolicy` — thresholds, the ladder, the counters. | **1 enumdecl + 3 enumv + 4 const + N diagnostic codes** | MOVES |
| **M4** | **F17 pair + R27 §2(c) ordering, as ONE unit** (§4). Despawn execution moves into the commit-window discipline, ordered after the drain, with R27 §4's ordering test. | 0 protocol; **high behavioural risk** | unmoved |
| **M5** | `OwnerCorrection` + its codec + the `config.tsv` row + `ProtocolGoldenVectors` case. **The bundle's only golden movement.** | **2 const + 3 field + 1 message row** | MOVES |
| **M6** | **The staged v10 append.** `Tools/session/apply-v10-history.sh` — amended template, heredoc, golden REPLACE where message rows change, freshness pin, post-append round-trip test. Hand to the user; never run by an executor. | version 9→10 | `<new>` |

**M4's placement is deliberate and is the plan's riskiest choice.** It carries no atoms but the
highest chance of failure, and it must land BEFORE M5 so that a failed F17 does not strand a spent
protocol version. If M4 refuses, the bundle ships M1–M3 + M5 and F17 defers again **with a third
set of findings** — it must not be forced.

---

## 2. The `FutureTicks` retune (M2) — measured, argued, and not yet numbered

**Prereg P3's own method is circular on accepted commands.** The population is right-censored at
`FutureTicks`: a command past the window is rejected as `command_future` and never appears among
the accepted, so the measurement can only ever echo the bound. Every condition of both matrices
reads 7–8 that way. The uncensored population is *accepted + the `command_future`-rejected tail*
(same `delta` field, on both events, courtesy of D-2):

| p99 | calib | clean-20 | imp-20 | clean-50 | imp-50 | clean-100 | imp-100 | clean-150 | imp-150 |
|---|--:|--:|--:|--:|--:|--:|--:|--:|--:|
| matrix 1 | 7 | 25 ⚠ | 8 | 7 | 8 | 9 | 9 | 10 | 10 |
| matrix 2 | 7 | 8 | 8 | 7 | 7 | 9 | **10** | 7 | — |

⚠ **retracted** — `clean-20-01` of matrix 1 (max 50, 12 166 refusals, 5 tick overruns) has no
counterpart in matrix 2. Local contention, not evidence.

**What survives both:** the window is **breached under 100 ms impairment in both matrices** (max 10
and 11), and 23 719 commands were refused as `command_future` across matrix 1. D-2's "two ticks of
margin" is a clean-link property.

**The retune is constrained, not free.** `SpanTicks = FutureTicks + StaleTicks + 1` and the dedup
window must **strictly exceed** it (PlayerCommandValidator.cs:51-55), so raising `FutureTicks`
consumes dedup headroom. It also widens the window an attacker may sit in. **No number is chosen
here** — see OQ-3.

---

## 3. Atom budget — the complete pre-declared list

Every line the A2-006 surface will gain. The surface is consts + protocol-visible enum decls and
values + governed-struct FIELD rows + `SimulationConfig` + message rows
(`protocol_surface()`, `Tools/check-simulation-boundary.sh`).

```
M3  enumdecl CorrectionKind:byte
M3  enumv    CorrectionKind.None = 1
M3  enumv    CorrectionKind.SoftBlend = 2
M3  enumv    CorrectionKind.HardSnap = 3
M3  const    CorrectionThresholds.CurrentSchemaVersion = 1
M3  const    CorrectionBudgets.FrozenHardCorrectionMetres = 2
M3  const    CorrectionBudgets.SoftCorrectionsPerSecondCeiling = 2
M3  const    CorrectionBudgets.HardSnapsPerTenPlayerMinutesCeiling = 1
M3  enumv    SimDiagnosticCode.<appended members>          ← count fixed at M3, OQ-6
M5  const    OwnerCorrection.CurrentSchemaVersion = 1
M5  const    OwnerCorrectionCodec.ByteSize = 85            ← LITERAL (R19), never an expression
M5  field    OwnerCorrection[1] AuthoritativeTick uint
M5  field    OwnerCorrection[2] LastAcceptedSequence ushort
M5  field    OwnerCorrection[3] MovementState PlayerMovementState
M5  message  5  NetworkPlayerOwnership.OwnerCorrectionRpc  <=128  Reliable
```

**Total: 8 fixed atoms + 3 field rows + 1 message row + N diagnostic codes.** M1, M2 and M4 are
zero. `ByteSize = 85` derives as header 2 + 4 + 2 + 77 (`SimStateBytes.HeaderSize` = 2,
SimStateBytes.cs:38; `PlayerMovementStateCodec.ByteSize` = 77, PlayerMovementState.cs:106) and is
written as the literal with the derivation in a comment and a test — R19's rule, because an
expression re-values itself when its operand moves and stops pinning anything.

**`config.tsv` gains exactly one row** (M5), and it is part of the milestone, not a follow-up:

```
state_struct	OwnerCorrection	OwnerCorrectionCodec	ByteSize	header
```

Framing is `header` because every top-level payload in the table is (`HealthState`,
`PackControllerState`, `ProjectileState`, `PlayerCommandPacket`); the two `none` rows are structs
nested inside a framed container.

**Goldens (M5/M6).** `Tools/boundary/a2/golden/protocol-vectors.tsv` holds 20 rows;
`ProtocolGoldenVectors.cs` emits 10 of them over six structs into
`Artifacts/protocol-goldens/state-vectors.tsv` (the goldens themselves are deny-listed and stay
that way). D-3 adds an `OwnerCorrection` case and **one message-schema row is REPLACED IN PLACE**,
which is the D-1 pattern the append script already implements with first-match-wins lookup and a
duplicate-id guard.

---

## 4. The riders, integrated

### 4.1 F17 + R27 §2(c) — one unit, and it arrives with two measured obstructions

**The pair** (charter §77): delete `Health.cs:302` `if (destroyOnDeath) Destroy(gameObject);`
**together with** adding despawn EXECUTION to `DeathStateCommitSystem`
(`DamageEgressSystems.cs:60`, commit loop `:94-118`, which today calls `TryCommitDespawn` and
executes nothing). Deleting the first alone strands `Drone`/`Dep_Mine`/`Dep_Satchel` at 0 hp
forever. R27bis adds the ordering: **within a frontier advance, the commit drain precedes despawn
execution**, with R27 §4's ordering test in the same change.

**Obstruction A — the dormant frontier was load-bearing.** `DeathStateCommitSystem` reads
`ConfirmationFrontier.LastAcknowledgedTick` (`DamageEgressSystems.cs:103-106`), which is **0
forever in an offline server session**, so no despawn ever committed — measured `deathTick=9
commitTick=0 committed=0`. This **corrects** the C5 M4 ledger, which attributed the inertness to
`death.policy_keeps_entity` alone. A planner or system that reads the frontier must treat 0 as
*unusable*, not as *tick zero*.

**Obstruction B — DESIGNED FOR HERE, NOT REDISCOVERED.** Making commits fire regresses vehicle
respawn: 5 `VehicleRespawnPlayModeTests` red, reverted, not blessed. The mechanism, exactly:

- `VehicleStation` arms its respawn timer on the live→dead transition detected as
  `_hadLiveVehicle && _liveVehicle == null` (`VehicleStation.cs:80-96`) — i.e. **it depends on the
  Unity object actually being destroyed** — and respawns by `Instantiate` (`:216`), not by revive.
  Delete `Health.cs:302` and `_liveVehicle` never goes null, so **the timer never arms**.
- Separately, once a despawn commits, `ClearDeathLatch` (`Health.cs:334-338`, sole caller
  `Health.Repair:369`) refuses at `DeathCommitment.cs:125-133` with `death.already_committed` —
  by design, so "an avatar that committed a despawn could never respawn into its own body".
- `MatchWorldReset` revives base objects through `Repair` (`:250-255`) and states outright that
  scene vehicles **cannot be `Repair()`ed** because `destroyOnDeath = true` (`:260-268`).
- **Enumeration gap:** scene vehicles are `destroyOnDeath = true` and never enter the lifecycle
  service at all.

**Therefore M4's acceptance bar is stated up front:** a scene-authored-despawn plan exists BEFORE
the line is deleted; `VehicleStation` no longer infers death from object destruction; and all 5
`VehicleRespawnPlayModeTests` are green without being blessed. **If any of those is unmet, M4
refuses and F17 defers a third time with findings.** It is not forced.

### 4.2 The eviction generalization (R27 §3) — same ledger, client half

D-pre built the **server** mechanism: `CommittedEventLog.EvictPendingAfter(SimTick restoreTick)`
(CommittedEventLog.cs:549). D-3 owns the generalization R27 §3 assigns it: **on a predicting
client the tombstone window must span the correction/rollback envelope.** Today
`HealthTombstones.RetentionTicks` is pinned to `CommittedEventProtocol.RollbackRetentionTicks`
(= `MaxRollbackTicks` = 16) — chosen because "could an event for this entity still be in flight"
and "how long must the identity survive" are the same question on the server. On a client the
frontier lags by RTT, so the two questions come apart, and the pin must be re-derived against the
correction envelope rather than copied. **Designed against the same ledger as `EvictPendingAfter`,
per R27 §3 — one mechanism, two callers, never a parallel ledger.**

The **client half of the phantom kill feed** (authority-only recording vs client eviction) is the
open design choice: `ReconciliationPlan.RestoreTick` is exactly the argument `EvictPendingAfter`
needs, and the two must never be computed twice. See OQ-7.

### 4.3 Allocator unification (R23 §8 / R25 §5 precondition 2) — the answer D-3 needs

A predicting client cannot key a reconciliation registry until it knows which namespace an avatar
entity lives in. Today there are two, and only one is tagged:

| namespace | construction | anchor |
|---|---|---|
| offline avatars | `LocalEntityIdBase = 1UL << 48`, then a monotonic `_nextLocalEntityId++` | `SimulationHostBootstrap.cs:23,:72,:950` |
| networked avatars | `new EntityId(NetworkObjectId)` — **NGO's raw counter, no tag bit, no mask, no guard** | `NetworkPlayerOwnership.cs:291` (also `:522`, `:717`) |
| scene-authored | bit 49, hashed from a stable scene key | `SceneAuthoredEntityIds.cs:31,:44-51` |
| simulation-spawned + projectiles | bit 50, 50 hashed low bits | `SimulationSpawnedEntityIds.cs:25`; `ProjectileEventIdentity.cs:42` |

**The collision surface is precise:** `NetworkObjectId` is untagged and unguarded — nothing stops
it reaching `1UL << 48`/`49`/`50`, and there is no `IsAvatar(...)` predicate analogous to
`SceneAuthoredEntityIds.IsSceneAuthored` (`:56-59`). The non-overlap claim is hedged in the tree
itself as "cannot meet **within any credible session**" (`SimulationSpawnedEntityIds.cs:20-23`).
Worse for D-3: in a **host** session both avatar allocators are live simultaneously
(`AdoptOfflineAvatars` mints bit-48 ids while `RegisterAvatar` takes NGO ids) with no shared
registry reconciling them. See OQ-8.

### 4.4 The impaired-150 shutout — a named design input

Two independent full matrices both ABORTED at `impaired-150` (75 ms delay + 15 ms jitter + 2 %
loss) with a client shut out of the authoritative simulation: **12 342 `command_stale` against 49
accepted**, and in the second run **both** clients (37/12 737 and 384/11 018), commands arriving
**13–21 ticks late**. This is not a corner case; it is the condition D-3's history and estimator
must have an answer for. The 128-tick ring survives the arithmetic, but the behaviour under a
frozen acknowledged-sequence is unspecified. See OQ-4.

---

## 5. Open questions for the frontier review

| # | Question | Why it cannot be settled by an executor |
|---|---|---|
| **OQ-1** | B2-2 measured robustness in **one physics scene, same-process** (its own §9 risk 4). Does D-3 accept "mitigation unnecessary" at that scope, or hold it open until B2-3's contract-2 envelope? | Scope of an experiment's authority is a review judgement, not an implementation choice. |
| **OQ-2** | `PlayerMovementState.SimulationTick` is a **per-process motor counter** inside both `AppendExact` and `AppendDiagnostic`, so two peers digest identical physical state differently, permanently. Fix by excluding it from the digest (changes a golden), or by never comparing digests across peers (what `CorrectionPolicy` does today)? | Option A moves a golden and is a protocol act. |
| **OQ-3** | What value does `FutureTicks` take, given a matrix p99 of 9–10 under impairment, a max of 11, and the `SpanTicks` < dedup-window constraint? | Widens the window an attacker may occupy — a security/latency trade, not arithmetic. |
| **OQ-4** | Under sustained 150 ms with a frozen acknowledged sequence, what does the history do — refuse, drop the un-acked prefix, or report? | Determines whether a shut-out client degrades or diverges. |
| **OQ-5** | Split `RollbackDepthExceeded` into "older than history" vs "deeper than the window"? Costs one appended member; buys two distinguishable operator actions. | An enum member is permanent once archived. |
| **OQ-6** | The exact set of new `SimDiagnosticCode` members. D-0 already has 29; three prediction-adjacent members exist and must be reused. | Ids are permanent; the count is an atom. |
| **OQ-7** | Client-side phantom kill feed: authority-only recording, or client eviction through `EvictPendingAfter`? | R27 §3 assigns the generalization but not the mechanism. |
| **OQ-8** | Allocator unification: tag `NetworkObjectId` into a bit-48 avatar namespace (touches every networked avatar id), add a guard + `IsAvatar` predicate without moving ids, or leave the split and key the client registry some other way? | Changes an id namespace, which is a protocol-adjacent act with a migration. |
| **OQ-9** | M4 ordering risk: is F17 acceptable at all before a scene-authored-despawn plan exists, given `VehicleStation` infers death from object destruction? | The plan says no; the review may say it defers again. |

---

## 6. What this bundle deliberately does NOT do

- **No `OwnerPredictionController`.** Engine- and NGO-coupled; it owns `PlayerMotor`,
  `NetworkBehaviour` lifetime and the §C3 stage hook. Specified, not half-written here.
- **No `RemoteSnapshotBuffer`.** **CONFIRMED as D-6's**, per charter §2 — not written here.
- **No D-3 matrix harness.** `Tools/d3-prediction-matrix.sh` and its preregistration are D-3
  deliverables that must be authored under the same discipline `b1-latency-matrix.sh` enforces —
  manifest first, output directory absent or empty, hashes before run 1. Writing them now would
  produce an unpreregistered harness, which is worse than none.
- **No attachment quantum, and no type that could carry one.** B2-2 discharged it.
- **No version spend before M6**, and no executor runs the staged script.
