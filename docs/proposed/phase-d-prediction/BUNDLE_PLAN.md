# D-3 — BUNDLE PLAN · owner prediction, reconciliation, correction

**Proposal space only.** Written 2026-08-07 against the landed tree at `ba08d4f`. Nothing under
`Assets/`, `Tools/`, `Artifacts/` or `.github/` was modified to produce it. C5-shaped per charter
§3: pre-declared atom lists per milestone, a `FINGERPRINT_LEDGER.md` seeded at the current
all-green state, a declared deferral, and **one staged v10 at bundle end**.

**Authority:** `docs/proposed/phase-d-pre/CHARTER.md` (R25 + coordinator correction + R26 + R27 +
annex + R27bis). Where this plan disagrees with `MULTIPLAYER_DESIGN.md`, this plan is wrong.

> **AMENDED 2026-08-07 — the frontier review returned APPROVE WITH CONDITIONS.** Nine conditions
> (C-D3-1 … C-D3-9) and four rulings (OQ-8 allocator, OQ-1 B2-2 scope, OQ-2 SimulationTick, and the
> OQ-3/4/5/6 set) are folded **in place** below, each marked `[C-D3-n]` or `[ruled]` at the point it
> changes. §5's open-question table is superseded by §5's *answers*; §7 is new and carries the
> activation story, the escalation ownership, and the M6 template obligation. The ledger's rows were
> amended in the same change, before any of the amended milestones landed — which is the whole point
> of a pre-declared ledger.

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
| **M4** | **F17 pair + R27 §2(c) ordering + frontier self-confirmation + vehicle respawn through the LIFECYCLE, as ONE unit** (§4). Despawn execution moves into the commit-window discipline, ordered after the drain, with R27 §4's ordering test. `[C-D3-2]` `[C-D3-3]` `[C-D3-8]` | 0 protocol; **high behavioural risk** | unmoved |
| **M5** | `OwnerCorrection` + its codec + the `config.tsv` row + **the `codec-sizes.tsv` `PlayerMovementState 77` row** `[C-D3-1]` + `ProtocolGoldenVectors` case. **The bundle's only golden movement.** | **2 const + 3 field + 1 message row** (+2 declared TSV deltas) | MOVES |
| **M6** | **The staged v10 append.** `Tools/session/apply-v10-history.sh` — **amended template inherited verbatim from §7.3** `[C-D3-9]`, heredoc, golden REPLACE where message rows change, freshness pin, post-append round-trip test. Hand to the user; never run by an executor. | version 9→10 | `<new>` |
| **MH** | **DIVERGENCE HARNESS** — a named deliverable with its own ledger row, **not** a milestone of the append chain. R25 §1 makes it the precondition for D-3's *evidence*; it is also the only detector for the (e)-tripwire. **No D-3 evidence claim may be made before MH lands and runs.** `[C-D3-6]` | **0** | unmoved |

**M4's placement is deliberate and is the plan's riskiest choice.** It carries no atoms but the
highest chance of failure, and it must land BEFORE M5 so that a failed F17 does not strand a spent
protocol version. If M4 refuses, the bundle ships M1–M3 + M5 and F17 defers again **with a third
set of findings** — it must not be forced. `[C-D3-3]` widened M4's unit by a fourth item; if that
makes M4 too big, **M4 REFUSES HONESTLY and the whole obstruction-B package defers to D-8 with
findings**. A refusal is a deliverable here; a forced M4 is not.

**MH is ordered against evidence, not against the append.** It may land before, between or after any
of M1–M6 — what it may not do is arrive after a verdict that cited D-3 evidence. `[C-D3-6]`

---

## 2. The `FutureTicks` retune (M2) — measured, argued, and RULED at 12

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
consumes dedup headroom. It also widens the window an attacker may sit in.

**RULED `[OQ-3]`: `FutureTicks` = 12 — measured, with margin.** The p99 is 9–10 under impairment and
the observed max is 11; 12 is the first value strictly above the measured max, so it is a bound the
evidence reaches rather than a round number chosen near it. **The `SpanTicks < dedup-window`
constraint is re-verified AT 12 by M2's test, not assumed** — the whole failure mode this arithmetic
has is that the two numbers agree at the old value and stop agreeing at the new one. M2's atom count
is unchanged at **zero**: the values are literals in a static property
(`CommandAcceptanceWindow.Default`, PlayerCommandValidator.cs:48), not `const` declarations, which
was verified rather than assumed when the row was written.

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
M5  message  5  NetworkPlayerOwnership.OwnerCorrectionRpc  <=192  Reliable
```

> **AMENDED 2026-08-08, pre-M5:** the message row's budget was `<=128` and that number is
> arithmetically impossible — 85 payload + 48 `rpc_framing_allowance_bytes` = 133, so A2-007
> fires on the declared value by design. Now 192. The TSV delta below also gains a third row
> (`OwnerCorrectionMessage 85`) for the same gate's `wire_size` rule. Full note in the
> FINGERPRINT_LEDGER's second amendment block.

**Total: 8 fixed atoms + 3 field rows + 1 message row + N diagnostic codes.** M1, M2 and M4 are
zero. `ByteSize = 85` derives as header 2 + 4 + 2 + 77 (`SimStateBytes.HeaderSize` = 2,
SimStateBytes.cs:38; `PlayerMovementStateCodec.ByteSize` = 77, PlayerMovementState.cs:106) and is
written as the literal with the derivation in a comment and a test — R19's rule, because an
expression re-values itself when its operand moves and stops pinning anything.

**M5's declared TSV delta is THREE rows** *(amended 2026-08-08 pre-landing — was two; the
wrapper's own size row is required by A2-007's `wire_size`)*, all part of the milestone, none a
follow-up.

```
config.tsv        state_struct	OwnerCorrection	OwnerCorrectionCodec	ByteSize	header
codec-sizes.tsv   PlayerMovementState	77	0	one movement snapshot; equals PlayerMovementStateCodec.ByteSize
codec-sizes.tsv   OwnerCorrectionMessage	85	0	the OwnerCorrectionRpc payload; equals OwnerCorrectionCodec.ByteSize
```

Framing is `header` because every top-level payload in the table is (`HealthState`,
`PackControllerState`, `ProjectileState`, `PlayerCommandPacket`); the two `none` rows are structs
nested inside a framed container.

**Why the second row is a hard-stop item and not bookkeeping `[C-D3-1]`.** `OwnerCorrection[3]` is
of type `PlayerMovementState`, and A2-006's packed-size cross-check sizes each field by looking its
TYPE up in `codec-sizes.tsv`. Without the row the sum cannot be computed for `OwnerCorrection`, and
the failure mode is the **D-1 §4.4 hard-stop class**: the rule stops governing the struct rather
than refusing loudly — the same shape as the non-literal `ByteSize` that let `HealthState` go
ungoverned for four C5 milestones. The row is therefore written *with* the struct, and it carries
the same pinning discipline `PlayerCommand 14` already does: **a test asserts the TSV row equals
`PlayerMovementStateCodec.ByteSize`**, so the necessary duplication is pinned rather than merely
tolerated. (`PlayerCommandCodecTests` is the worked precedent; M5's test sits beside it.)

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

**Obstruction A — RULED `[C-D3-2]`.** The fix is **frontier self-confirmation**: a server or offline
session advances its own frontier to the current tick each tick. This is not new design — the landed
`CommitAdapterSystem` documentation already claims it; the offline session simply never wired it, so
the doc and the tree disagreed and the tree won silently. **Zero atoms**; the acceptance test is *an
offline session commits a despawn*. **`frontier-0-is-unusable` STAYS** — self-confirmation makes 0
rare, not impossible, and a reader that starts treating 0 as tick zero re-opens the same hole from
the other side.

**Obstruction A — the predicting-client boundary is pinned in the same change `[C-D3-8]`.** Self-
confirmation must not leak to clients: `DamageEgressSystems.cs:103`'s authority guard stays
load-bearing, and M4 carries **one test — a non-server session never commits a despawn.** Without
it, "advance the frontier each tick" is one copy-paste away from a client committing its own
despawns, which is a server-authority violation dressed as a convenience.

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

**Obstruction B — RULED, and the bar gains a FOURTH item `[C-D3-3]`: vehicle respawn moves into the
LIFECYCLE.** Backend spawn by content id (rows 7002/7003), or — minimally — the registration door
on respawn. Nothing less closes the enumeration gap, and the gap is what makes the other three items
unsatisfiable:

- **destruction-inference dies at the source.** `VehicleStation`'s timer arms from the *lifecycle
  despawn event*, not from `_liveVehicle == null`. That is what "no longer infers death from object
  destruction" actually costs; a station rewritten to poll something else is the same defect with a
  new predicate.
- **`ClearDeathLatch`'s refusal stops being in the way.** A lifecycle respawn is a **new spawn, not
  a revive**, so `death.already_committed` never applies to it — the refusal at
  `DeathCommitment.cs:125-133` is correct and stays correct, which is why the fix is not to weaken
  it.
- **and the R23 class is avoided.** An `Instantiate`'d vehicle is **unregistered**: it enters no
  lifecycle service, holds no entity id, and the first sweep latches. Landing M4 without this item
  does not leave vehicles working-but-ugly; it leaves them a latched fatal one sweep away.

**If the fourth item makes M4 too big, M4 REFUSES HONESTLY and the ENTIRE obstruction-B package
defers to D-8 with findings.** Partial credit is the failure mode here: three of four items landed
is a tree where despawn commits fire and vehicles are unregistered.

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
registry reconciling them.

**RULED `[OQ-8]` — declare the low band, do not move any id.** The third option ("leave the split")
is rejected because it leaves the client registry keyed on a namespace nobody named; the first
("tag `NetworkObjectId` into bit 48") is rejected because it renumbers every networked avatar id for
a property a guard already gives. What lands:

1. **`FromNetworkObjectId(ulong)` is the ONLY construction path** for a networked avatar's
   `EntityId`, and it **throws on `>= 1UL << 48`**. That single comparison is what converts "cannot
   meet within any credible session" — a hedge the tree itself writes down
   (`SimulationSpawnedEntityIds.cs:20-23`) — into an invariant. `new EntityId(NetworkObjectId)` at
   `NetworkPlayerOwnership.cs:291`, `:522` and `:717` is replaced by it.
2. **`IsNetworkAvatar(EntityId)`** — the predicate analogous to
   `SceneAuthoredEntityIds.IsSceneAuthored` (`:56-59`), so the client registry can key on a stated
   namespace instead of on an absence of tags.
3. **The ladder comment is updated in the same change** — the low band stops being "untagged" and
   becomes *the network-avatar namespace*, named, guarded, and with the other three bands unchanged.
4. **An ADR successor note** records the new decided namespace declaration: `docs/adr/0008-*`. The
   docs contract is explicit — never edit a decided ADR, write the successor — and ADR-0007's R3
   ("two derivations, no allocators") is *extended*, not overturned.

**Placement, and it decides the atom count.** The bound `1UL << 48` already exists as
`SimulationHostBootstrap.LocalEntityIdBase` — in **Runtime**, not Simulation. Landing the guard and
the predicate beside it costs **ZERO atoms**; declaring a new `const` under
`Assets/Scripts/Simulation/` costs **one**, and A2-006 fires on it immediately because v9 is frozen
with nothing staged. The Runtime placement is the plan's choice; whichever milestone lands it
pre-declares the count in its ledger row **before** landing, and a `const` appearing where zero was
declared is a stop, not a rounding error.

### 4.4 The impaired-150 shutout — a named design input

Two independent full matrices both ABORTED at `impaired-150` (75 ms delay + 15 ms jitter + 2 %
loss) with a client shut out of the authoritative simulation: **12 342 `command_stale` against 49
accepted**, and in the second run **both** clients (37/12 737 and 384/11 018), commands arriving
**13–21 ticks late**. This is not a corner case; it is the condition D-3's history and estimator
must have an answer for. The 128-tick ring survives the arithmetic, but the behaviour under a
frozen acknowledged-sequence was unspecified.

**RULED `[OQ-4]`, and LANDED at M1: drop-oldest + report + DEGRADED, never refuse the owner's own
input.** `OwnerPredictionHistory` gained the acknowledgement seam (`Acknowledge` /
`AcknowledgedTick` / `UnackedTicks`), the `UnackedOverflowCount` tally behind
`prediction.unacked_overflow`, and a live `IsDegraded` predicate. Refusing was the tempting answer
and the wrong one: a client whose acknowledgements have stopped must go on predicting its own
avatar, or the shutout becomes total. **An owner that has never been acknowledged is NOT degraded** —
the frontier's own "0 is unusable, not tick zero" discipline, or every freshly-spawned client would
report a shutout. The trace event that carries the counter belongs to D-3b, not to this bundle.

**The residual is product truth, not a defect deferred:** sustained ~150 ms degrades toward
server-authoritative feel **by design**. OQ-4 makes that bounded and reported; it does not make it
disappear.

---

## 5. The nine open questions — ANSWERED 2026-08-07

The review returned **APPROVE WITH CONDITIONS**. Every question below is now decided; the table that
follows the answers is kept verbatim as the *record of what was asked and why an executor could not
answer it*, because the reasoning is the reason the answers are binding.

| # | Ruling | Consequence in this plan |
|---|---|---|
| **OQ-1** | **ACCEPTED at D-3 scope**, with two tripwires. B2-2's one-scene, same-process evidence is good enough to spend D-3 on — and not good enough to be silent about. Tripwire 1: the D-3 matrix carries an **attach-edge correction-clustering counter**, so an attachment bifurcation the grid could not see shows up as clustering rather than as noise. Tripwire 2: **B2-3's separate-process envelope must exist before D-3's verdict claims its envelope.** | §6's "no attachment quantum" stands; the matrix gains one counter; the verdict's scope is bounded by B2-3, not by B2-2. |
| **OQ-2** | **BOTH hash appends STAY, and they move at M5.** `PlayerMovementState.SimulationTick` keeps its field and keeps its place inside `AppendExact` *and* `AppendDiagnostic`; the cross-peer digest comparison remains forbidden (which is what `CorrectionPolicy` already does — it compares typed fields). **Golden-course and hash-trace regeneration is pre-declared in the ledger and rides M5/M6's existing golden movement** — no separate golden spend, and no silent regeneration. | No new atom. M5's ledger row names the regeneration; M6's script carries it. |
| **OQ-3** | **`FutureTicks` = 12 — measured, with margin.** p99 is 9–10 under impairment and the observed max is 11; 12 is the first value above the measured max, and the `SpanTicks < dedup-window` constraint is re-verified at the value, not assumed. | §2's retune is now a number with a derivation. M2 still declares **zero atoms** — it is a literal in a static property. |
| **OQ-4** | **Drop-oldest + report + DEGRADED — never refuse the owner's own input.** A frozen acknowledged sequence must not stop a client predicting its own avatar. The ring drops its oldest un-acked prediction, increments **`prediction.unacked_overflow`**, and the history exposes a **degraded** state the matrix can read. | `OwnerPredictionHistory` gains the acknowledgement seam, the overflow counter and the degraded predicate — all instance state, **zero atoms**. |
| **OQ-5** | **SPLIT.** "Older than history" and "deeper than the window" become distinguishable. Cost: one appended `SimDiagnosticCode` member; buys two different operator actions (grow the history vs reduce correction latency) instead of one counter that means either. | Folded into OQ-6's fixed set below. |
| **OQ-6** | **The code set is FIXED at N ≤ 6, enumerated in M3's ledger row** — not here, and not at landing. A member is permanent once archived, so the enumeration is a pre-declaration or it is nothing. | M3's ledger row carries the list; M3 may spend fewer, never more, and never a synonym for a landed member. |
| **OQ-7** | Unchanged from §4.2: `ReconciliationPlan.RestoreTick` is the argument `EvictPendingAfter` needs, computed once. | — |
| **OQ-8** | **Declare the low band; move no id.** Full ruling at §4.3. | Guard + predicate + ladder comment + ADR-0008 successor note. |
| **OQ-9** | Answered by `[C-D3-3]`: F17 is acceptable **only** with vehicle respawn in the lifecycle; otherwise the whole obstruction-B package defers to D-8. | §4.1's four-item bar. |

**One residual is recorded as product truth, not as a defect to be fixed by D-3:** under sustained
~150 ms impairment the client degrades toward server-authoritative feel **by design**. OQ-4's ruling
makes that degradation *reported and bounded* rather than silent; it does not make it disappear, and
a later bundle that claims to have "fixed impaired-150" should be read as having moved the cost
somewhere the matrix is not looking.

### The questions as asked (record)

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
- **No live prediction.** See §7.1 — this bundle is D-3**a**, mechanism only.

---

## 7. Conditions folded — activation, ownership, template

### 7.1 The activation story, declared `[C-D3-7]`

D-3 is **two bundles**, and conflating them is how a mechanism bundle ends up being judged on
behaviour it was never wired to produce.

| | **D-3a — THIS BUNDLE** | **D-3b — ACTIVATION** |
|---|---|---|
| Contains | M0–M6 + MH: quantizer, history, planner, tuning, policy, correction payload, the staged v10 | `OwnerPredictionController`, the §C3 stage hook, the live D-3 matrix |
| Predicts | **nothing.** Every type here is constructed by tests and by nothing else | the owner's avatar, for real |
| Evidence | unit + EditMode determinism; MH before any evidence claim | the matrix, preregistered, MH-gated |
| Verdict shape | "the mechanism is correct and costs N atoms" | "prediction feels like this, at this cost, in this envelope" |

**D-3b's FIRST test is the host-never-predicts guard (§C11).** Not its last, not "covered by
D-11" — first. Once a controller exists, a host that predicts double-simulates on top of its own
authority, and the window between "the controller compiles" and "the role gate exists" is exactly
the window in which a host build silently becomes its own client. Writing that test first is what
keeps the window closed.

### 7.2 Escalation: ONE owner per decision `[C-D3-4]` `[C-D3-5]`

The package shipped a contradiction: `CorrectionPolicy`'s ladder **escalates** (a history gap, an
over-deep rollback and a sequence mismatch all produce a **hard snap**, because the correction
carries a complete `MovementState` and snapping therefore always converges), while
`ReconciliationPlanner` **refused** on the same three conditions — stranding the owner at a
divergence with a coded excuse.

**Ruled: the POLICY's ladder is authoritative. Escalate, never strand.**

- The **planner becomes arithmetic**: echo detection, the restore tick, the replayable count. It
  computes; it does not decide whether the avatar is left wrong.
- **A `Snap` plan variant replaces the refusals at planner rungs 2 and 3.** Every condition that
  used to return `Refuse` now returns a plan the caller can execute, carrying the same
  `SimDiagnosticCode` so nothing is lost from the counters.
- **`Refuse` is reserved for malformed input** — a payload that failed deserialization, a
  self-contradictory history bound. A refusal now means *this input was not a correction*, which is
  the one case where doing nothing is right.
- **Echo vs genuinely-older is distinguished by a last-applied-correction-tick parameter**
  `[C-D3-5]`. A correction at or behind the last one the owner already folded in is an **echo**
  (§C2 redundancy, the server restating itself) and is a **NoOp**; a correction genuinely older than
  the retained history is a **snap**. Without the parameter these two are the same arithmetic and
  the client either snaps on every redundant restatement or silently ignores a real correction it
  can no longer replay.

This ownership is stated in **both** `CorrectionPolicy.cs.proposed` and
`ReconciliationPlan.cs.proposed`, at the decision site, in the same words — a contradiction between
two files is only prevented by each file naming the other as the owner.

### 7.3 M6 inherits the amended template `[C-D3-9]`

`Tools/session/apply-v10-history.sh` is written to the **amended** template (charter §3), and the
obligation is stated here in the plan text rather than only in the ledger, because the ledger is
consulted at staging and the plan is consulted at writing:

- **exact-line `ALLOWED_PATHS` matching** (nit b) — not a prefix match;
- **mtime checks against every governed source** (nit c);
- a **freshness pin** that re-checks the tree is still what the reviewer approved and exits
  `2 "void"` if it moved — *a script without the pin launders an unreviewed tree through a
  reviewed-looking wrapper and is worse than none*;
- **heredoc** for the appended rows;
- **golden REPLACE, not append**, for message-schema rows that change (the D-1 pattern:
  first-match-wins lookup, duplicate-id guard);
- the **post-append round-trip test** for every golden vector it writes;
- and, per OQ-2, the **pre-declared golden-course / hash-trace regeneration** riding M5/M6's
  existing golden movement.

It is handed to the user. **No executor runs it.**
