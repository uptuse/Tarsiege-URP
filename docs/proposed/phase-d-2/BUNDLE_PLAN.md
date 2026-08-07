# D-2 — bundle plan and review input (PROPOSAL ONLY; nothing landed)

**Status: proposals-first, per charter §2. Zero `Assets/` changes were made producing this
package.** D-2 is no longer lane-free (map §5, sixth annotation), so it is a version-spending
bundle and gets frontier review before implementation, on the same terms D-1 did.

Written 2026-08-07 against the landed tree at **`0576a5f`** (protocol **v8** frozen, D-1's command
wire appended as history row 8, `golden_sha256` **ec3e64fd…a137088**). Every line anchor here was
re-derived at that tree, per the charter's per-file rule — anchors are regenerated at
modernization time, never swept.

---

## 0. Why this package is a NEW directory, and what happens to the old one

`docs/proposed/phase-d-ingress/CommandAcceptance.cs.proposed` says of itself: *"this candidate is
ONE file for review; split on apply — `PlayerCommandValidator.cs` → D-1, `SimClockSync.cs` →
D-2."* **D-1 applied its half.** Leaving D-2's half inside a file whose other half has shipped is
the precise shape of the defect D-1 spent a bundle removing — two things that look like one thing,
where the landed half silently makes the unlanded half stale. So:

- **`docs/proposed/phase-d-2/` is created** and carries D-2's candidates and this plan, matching
  the D-1 shape (plan in `phase-d-N/`, candidates alongside).
- **`phase-d-ingress/CommandAcceptance.cs.proposed` is marked SUPERSEDED-IN-PART**, not deleted:
  it is the review input D-1 was judged against, and deleting it destroys the record of what was
  proposed versus what landed. `phase-d-ingress/ANCHORS.md` gains the pointer.

This is a judgement call and it is recorded as one. The alternative — growing `phase-d-ingress`
— keeps one directory per subject area, which is tidier and which the C5 ledger discipline would
also accept. It is rejected because *the directory name is not the unit of staleness; the FILE
is*, and a file that is half-landed cannot be modernized in place without lying about which half
a reader is looking at.

---

## 1. What D-2 is now, given what D-1 actually landed

D-1 changed D-2's job in three ways that the execution map's D-2 section (map:522-577) predates.
**Do not scope D-2 against that section without reading this table.**

| Map §D-2 says | The landed tree at `0576a5f` |
|---|---|
| "the server's acceptance test is sequence-ordering only" | **False now.** `TickWindow.IsWithin` is landed and tested (`PlayerCommandValidator.cs:135-171`), the window is `CommandAcceptanceWindow.Default` = (Future 8, Stale 12) (`:48`), and both codes are emitted in production traces. D-2 does **not** build the window; it MEASURES its future half. |
| "`CommandAcceptanceWindow` … `TickWindow`" as D-2 types | **Landed at D-1** (`Assets/Scripts/Simulation/PlayerCommandValidator.cs`). D-2 adds neither. |
| "Lane-free by design. The window values live on `SimulationConfig`" | **Repudiated twice.** Map §6.3 is annotated obsolete (growing `SimulationConfig` spends a version), and map §5's sixth annotation records that `MissingCommandPolicy` alone makes D-2 version-spending. **D-2 needs a slot.** |
| "send from `NetworkManager.NetworkTickSystem.Tick`, not `Update`" | **Still true and still owed.** `NetworkPlayerOwnership.Update` still paces on `Time.realtimeSinceStartupAsDouble` (`:289-303`). |
| "`MissingCommandPolicy` … held values may repeat for at most `MaxHeldRepeatTicks`" | **Still true and still owed** — and its replacement target changed: see §2. |

**What D-2 is, restated:** *the tick a command claims must be ESTIMATED rather than rebased-once,
the send cadence must leave the wall clock, the missing tick must have a named policy instead of a
bridge, and the two windows D-1 shipped unmeasured must be measured.*

---

## 2. `MissingCommandPolicy` against the LANDED drain — the design premise moved

The 2026-08-01 draft designed `MissingCommandPolicy` against a server that **fabricated a command**
on timeout. That server is gone. D-1 removed the fabricator (it reused `_lastServerCommandSequence`,
which the new validator rejects as a duplicate — a dead input path forever) and replaced it with
**consumer-side input zeroing**: `NetworkPlayerOwnership.Update:264-286` sets
`_serverCommandTimedOut` and calls `_avatar.ClearExternalInput()`. No queue, no sequence, no
transform read.

**So the policy no longer REPLACES a fabricator. It replaces a bridge, and the bridge is already
one of the policy's two arms.** That changes the design in three concrete ways:

### 2.1 The trigger moves from a 250 ms wall clock to a TICK with no command

The bridge fires on `now - _lastServerCommandAt > CommandTimeoutSeconds` (0.25 s,
`NetworkPlayerOwnership.cs:32`). That is the last wall-clock acceptance decision left in the
ingress path, and it is circular for exactly the reason §C16 gives: the clock it measures is the
thing under test. The policy fires instead when **the tick-keyed drain applied nothing for an
entity at a tick it was due one** — which is a fact the drain already computes and currently
throws away.

⚠ **This is the one real seam D-2 has to open, and it should be reviewed as such.** The landed
drain (`SimCommandQueue.cs:331-433`) reports what it REFUSED
(`ISimCommandDrainReport`, `:169`) but says nothing about an entity for which nothing arrived,
because the queue does not know which entities exist. Two candidate resolutions, and the proposal
picks the second:

- **(a) The queue learns the roster.** Rejected: it makes a bounded ring hold an unbounded
  per-entity map, which is the attack surface `PlayerCommandValidator`'s shift register was
  designed to avoid.
- **(b) The APPLIER owns the missing-tick decision.** `PlayerAvatarCommandApplier` already holds
  the registered entity list (`SimulationRuntimeBridges.cs:201-275`) — bounded by registration,
  not by traffic — and it already runs once per tick. It is the only place that knows both "who
  exists" and "who was applied to this tick". **`MissingCommandResolver` composes there.**

### 2.2 `HoldLastInput` is the arm that needs the argument, and `MaxHeldRepeatTicks` is unmeasured

`ZeroInput` is what ships today (as the bridge) and needs no defence. `HoldLastInput` is the new
behaviour, and §C16 bounds it: *"held input may be repeated for a missing command only under an
explicit bounded rule."*

**The safety property is already discharged by D-1's representation and must be RE-STATED, not
re-derived.** `CommandButton` holds LEVELS, so repeating a held command yields
`ButtonEdges.Pressed(x, x) == 0` (`PlayerCommand.cs:70-79`) by arithmetic. A hold cannot fire a
second shot because the type cannot express one. What is NOT discharged is *how long* — and
`MaxHeldRepeatTicks = 6` in the old draft was borrowed from §C2's 100 ms remote interpolation
delay, which is a RELATED number and not the same number. **PROPOSED-UNMEASURED, and D-2 owes the
measurement** (§4).

### 2.3 The policy must not re-enter the validator

A synthesized fill is a **simulation input, not an ingress event**. It carries the previous
command's sequence and the CURRENT tick, and it must never be offered to
`PlayerCommandValidator.Accept` — doing so either marks a sequence the client never sent, or reads
as a duplicate and is refused. The landed dedup register makes the second outcome certain, so this
is a hard rule and not a preference. Asserted by
`MissingCommandFill_IsNeverOfferedToTheValidator`.

---

## 3. The two D-1 MEASUREMENTS, as design inputs

D-1's two-process evidence (`Artifacts/d-1-b1-switch/runs/clean-20-01`, B1 course-combat, two
clients, clean link) produced two rejection counts that are **not noise** — they are the first
real numbers this design has ever had, and each one names a D-2 deliverable.

### 3.1 456 `command_future` → the estimator, and the shape of its error

D-1's tick bridge **rebases once and never slews** (`PlayerCommandIngress.cs:44-72, 175, 235`):

```
simTick = commandTick + (firstServerTick − firstCommandTick)
```

456 `command_future` rejections in a ~75 s two-client run is the measured cost of that. The
rejections are `CommandFuture`, not `CommandStale`, and the asymmetry is informative: the client's
stamp drifts AHEAD of the server's, which is what happens when the client's send loop advances by
elapsed 60 Hz periods (`NetworkPlayerOwnership.cs:291-303`) while the server's sim tick advances
on accumulated frame time and loses ticks to hitches.

**What this tells the estimator design, in order of how load-bearing it is:**

1. **The error is one-sided and accumulating, not jitter.** A symmetric jitter model would have
   produced roughly equal `CommandFuture` and `CommandStale`. It produced **456 : 0**. So the
   estimator's job is DRIFT CORRECTION first and jitter absorption second.
2. **Bounded slew is the right shape and 1 tick/update is defensible.** A one-sided drift of a few
   hundred rejections over 75 s at 60 Hz is ~0.1 % of commands; a slew of 1 tick per observation
   corrects a full 12-tick window's error in 200 ms, which is faster than the drift accumulates by
   orders of magnitude. **`MaxSlewTicksPerUpdate = 1` is now argued from data rather than chosen.**
3. **The ceiling must catch up as well as slow down.** A rebase-once bridge cannot recover; the
   estimator must be able to move the stamp in BOTH directions, which is why `EstimateSendTick`
   returns a target rather than a delta.
4. **The `CommandFuture` count is itself the regression metric.** D-2's acceptance criterion should
   be: *the same B1 run with the estimator produces materially fewer `command_future` rejections
   than 456, and still zero `command_stale`* — a before/after on the same harness, not an
   absolute threshold nobody can justify.

### 3.2 786 `command_byte_limit` → the byte budget must be RE-DERIVED, not re-guessed

`CommandAcceptanceLimits.Default` ships `MaxBytesPerSecond = 8192`, `BurstBytes = 4096`
(`PlayerCommandValidator.cs:121, 124`), described in its own comment as *"~2x the steady state.
Arbitrary headroom."* The measured steady state is **61 B × 60 Hz = 3660 B/s**, so 8192 is 2.24×.

**786 rejections says the guess is wrong, and the interesting part is WHY it is wrong.** 3660 B/s
against an 8192 B/s ceiling should never trip. Three candidate explanations, and D-2 must
distinguish them rather than raise the number:

- **(a) The grant is not once per tick.** `PlayerCommandIngress.GrantThrough` (`:85-103`) grants on
  PACKET ARRIVAL, capped at 256 ticks. A client whose packets arrive in bursts grants fewer times
  than ticks elapsed, so the bucket runs dry while the average rate is legal. **This is the leading
  hypothesis and it is a DEFECT, not a tuning value.**
- **(b) The burst is too small for a legitimate arrival burst.** `BurstBytes = 4096` is 67 packets
  — but credits are `bytes × tickRate`, so the bucket holds `4096 × 60` credits and one packet
  costs `61 × 60`. That is ~67 packets of reserve, which four-deep redundancy plus jitter can
  plausibly exceed.
- **(c) Two clients on one server share nothing** — each has its own validator, so this is NOT
  cross-client contention. Recorded so the reviewer does not spend time on it.

**The deliverable is a derivation, not a number.** D-2 re-derives `MaxBytesPerSecond` and
`BurstBytes` from the measured packet-arrival distribution of the same B1 run, states the formula,
and marks anything still unmeasured. **If (a) is confirmed, the fix is the grant site and the
budget may not move at all** — which would be the honest outcome and is why "raise the ceiling" is
explicitly not the plan.

---

## 4. Q7 — the `FutureTicks = 8` measurement D-2 OWES

D-1 recorded `FutureTicks = 8` as PROPOSED-UNMEASURED and named the reason it could not be
settled: *the distribution of `(commandTick − serverTick)` does not exist in any archived trace,
because commands carried no tick.* **D-1 is what made it measurable. D-2 must produce it.**

**The measurement plan, stated so it can be pre-registered:**

| Item | Value |
|---|---|
| **Quantity** | the per-command signed delta `TickMath.Distance(commandTick, serverTick)` at the moment of ingress, in ticks |
| **Where it comes from** | `PlayerCommandIngress.Submit` already computes exactly this inside `TickWindow.IsWithin` and throws it away. The instrument is one added field on `command_accepted` / `command_rejected` (`delta`), which is a **trace-schema bump for those two events and nothing else** — the per-event `schema_version` mechanism D-1 already used |
| **Conditions** | the B1 latency matrix as it stands (`Tools/b1-latency-matrix.sh`) — clean-20, and the delayed/lossy conditions — two repetitions per condition, the repeatability rule the charter already imposes on B2-2 |
| **Statistic** | the empirical distribution of `delta`, reported as p50 / p95 / p99 / max per condition, **for ACCEPTED commands and separately for those the window refused** — the refused tail is the whole point, since a window is a choice about which tail to discard |
| **Acceptance rule, pre-registered** | `FutureTicks` is set to the smallest integer covering **p99 of the observed positive delta across every condition**, rounded up; if that value exceeds `StaleTicks`, the asymmetry must be argued, not absorbed |
| **Refutation is a valid outcome** | if the measured p99 is ≤ 2, `FutureTicks = 8` is over-provisioned and the dedup register's sufficiency margin grows; if it exceeds ~40, the 64-bit register invariant `SpanTicks < DedupWindowBits` is at risk and the WINDOW is not the thing to change |
| **Ordering** | the distribution must be captured **with the estimator OFF** (the D-1 rebase bridge) and again **with it ON**, because the estimator is designed to change this exact quantity — measuring only the post-estimator world would set the window from the fix rather than from the fault |

**Note what this does NOT need:** no new harness, no new run class, no B2-2-style preregistration
artifact. It is one field on two existing events, replayed through the existing matrix, and it is
cheap precisely because D-1 put the tick on the wire.

---

## 5. Atom enumeration — D-2's surface cost

### 5.1 The atoms, if D-2 spends its own version

```
enumdecl MissingCommandPolicy:byte
enumv MissingCommandPolicy.HoldLastInput=1
enumv MissingCommandPolicy.ZeroInput=2
const ClientTickEstimator.MaxSlewTicksPerUpdate=1
```

**Four lines. That is the entire declared cost**, and it is worth being precise about what is NOT
in it:

- `CommandAcceptanceWindow` / `CommandAcceptanceLimits` contribute **nothing** — they landed at
  D-1 and D-2 only changes their VALUES, which are constructor arguments, not consts. Re-tuning
  `FutureTicks` after the §4 measurement spends **zero atoms**. This is the payoff of D-1's
  decision to keep them out of `SimulationConfig`.
- `MissingCommandResolver` and its `MaxHeldRepeatTicks` contribute nothing **if** the bound is a
  constructor argument, and D-2 must keep it that way. A `public const MaxHeldRepeatTicks` would
  add a fifth atom for a tuning value, which is the mistake §5.2 of D-1's plan already names.
- The send-cadence move (`Update` → `NetworkTickSystem.Tick`) is **Networking-assembly code and
  contributes no atom at all.** No message changes shape; the packet is byte-identical.
- The `delta` trace field is a **trace-schema** bump (`trace-events.tsv`), not a protocol atom.

### 5.2 THE ARGUMENT THE REVIEW SEAT MUST SETTLE: does D-2 spend a version, or do its atoms ride D-3?

This is flagged, not decided. **An executor must not settle it by where the code happened to be
drafted** — the same rule D-1's own plan applied to `MissingCommandPolicy` and got right.

**The case for D-2 spending its own version (v9):**

1. **The charter's single-append doctrine says so.** R25 §3: *"D-0 and D-1 are single-append
   bundles: land + bump in one stretch, v5-pattern, no deferral."* D-2 has the same shape — one
   coherent subject, no multi-milestone deferral, nothing to hold open. The doctrine's deferral
   pattern is reserved for **multi-milestone bundles only**, and D-2 is not one.
2. **A four-atom bump is cheap and a mis-ordered bump is not.** The map's merge discipline is
   explicit: two concurrent bumps do not conflict textually but only one can be the last row, and
   A2-006 compares against the last row. Riding D-3 means D-2's code sits in the tree at v8 with
   an open A2-006 finding for however long D-3 takes — and D-3 is the C5-shaped multi-milestone
   bundle, i.e. the longest one in the phase.
3. **D-6 and D-3 both consume D-2.** Map:215 — *"D-6 baselines … blocked by D-2 … baseline
   validity is expressed in ticks."* A dependency that cannot be frozen cannot be depended on.
4. **The precedent is v7.** D-0 spent a whole version on ONE enum (29 atoms, admittedly, but the
   principle is the same): a protocol-visible enum that later bundles' refusals consume was judged
   worth its own row so that every consumer could cite a frozen number.

**The case for riding D-3:**

1. **Four atoms is a thin row.** History rows carry a note explaining what moved; a row whose note
   is longer than its delta invites the question of why it exists.
2. **D-3 is blocked by D-2 anyway**, so nothing else can consume the atoms in between — the
   "cannot be depended on" argument in favour has no *other* claimant during the window.
3. **Version numbers are not free.** Every bump is a peer-compatibility break; two bumps in quick
   succession break compatibility twice for one coherent change to the ingress path.

**The proposal's recommendation is (1): D-2 spends v9, as a single-append bundle.** The deciding
consideration is argument 3-in-favour combined with the ordering constraint: **D-6's baseline
validity is expressed in ticks, D-6 is not blocked by D-3, and a D-2 whose atoms ride D-3 makes
D-6 transitively blocked by prediction — which is a dependency nobody designed and which the map's
own graph denies.** That is a structural reason, not a preference, and it is the one an executor
could not have discovered by looking at where the code was drafted.

**Flagged for the review seat.** If the seat rules the other way, the consequence must be recorded
in the same change: D-3's bundle plan acquires `MissingCommandPolicy` in its pre-declared atom
list, and D-6's row gains a note that it now waits on D-3.

---

## 6. Files, and what each one is

| File | Disposition |
|---|---|
| `MissingCommandPolicy.cs.proposed` | **New.** The enum + `MissingCommandResolver`, designed against the landed drain and the landed bridge (§2). Target on apply: `Assets/Scripts/Simulation/MissingCommandPolicy.cs`. |
| `SimClockSync.cs.proposed` | **Modernized** from `phase-d-ingress/CommandAcceptance.cs.proposed`'s D-2 half. `ClientTickEstimator` re-anchored against the landed rebase bridge it replaces (§3.1). Target: `Assets/Scripts/Simulation/SimClockSync.cs`. |
| `phase-d-ingress/CommandAcceptance.cs.proposed` | **SUPERSEDED-IN-PART.** Its D-1 half landed at v8; its D-2 half is re-homed here. Kept as the review input D-1 was judged against. |

---

## 7. Open questions for the review seat

1. **Does D-2 spend v9, or do its four atoms ride D-3?** §5.2. The proposal recommends v9 and gives
   the structural reason (D-6 would otherwise become transitively blocked by prediction). **An
   executor must not settle this alone.**
2. **Where does `MissingCommandResolver` compose?** §2.1 proposes the APPLIER
   (`PlayerAvatarCommandApplier`), because it is the only site that knows both the bounded entity
   roster and which entities the drain applied to this tick. The alternative — teaching the queue
   the roster — reintroduces the unbounded per-entity map D-1's shift register exists to avoid.
3. **Is the byte-budget defect (a) or the tuning (b)?** §3.2. If `GrantThrough`'s
   grant-on-arrival is the cause, the budget numbers may not move at all and the fix is the grant
   site. **The reviewer should refuse a bundle that simply raises 8192.**
4. **`MaxHeldRepeatTicks` remains PROPOSED-UNMEASURED.** §2.2. It was borrowed from §C2's 100 ms
   interpolation delay, which is a related number and not the same number. What would settle it:
   the observed run-length distribution of consecutive missing ticks per client, available from
   the same instrument §4 adds.
5. **Does the send-cadence move change the tick stamp's meaning?** Moving to
   `NetworkTickSystem.Tick` gives the client a tick counter NGO already estimates against the
   server. If the estimator is then stamping from NGO's estimate rather than from its own, the two
   mechanisms overlap and one of them is redundant — which is a simplification, or a hidden
   dependency on NGO's own sync quality. **The proposal does not resolve this and it should be
   settled before implementation**, because it decides whether `ClientTickEstimator` is a
   first-class type or a thin adapter.
6. **Should `command_timeout` be retired in favour of `command_missing`?** `trace-events.tsv`'s
   own note for `command_timeout` says it is *"a candidate for a command_missing code once D-2's
   MissingCommandPolicy lands."* D-1 left it emitted and unchanged. The registry's retirement rule
   is the same one that governed `duplicate_or_out_of_order`: retire in the change that supersedes
   it, never before. **D-2 is that change if the policy subsumes the timeout — and it does.**

---

## 8. What this package deliberately does NOT contain

- **No `Assets/` change of any kind.** Proposals-first; D-2 is a version-spending bundle.
- **No apply-v9 script.** Written against the tree the review approves, not against this one — the
  D-1 lesson.
- **No prediction, correction payload, history or reconciliation.** D-3's.
- **No new acceptance window or `TickWindow`.** Both landed at D-1; D-2 measures the window's
  future half and re-tunes a constructor argument, which spends no atom.
- **No re-derivation of `StaleTicks`.** It is §C2-derived (*"max accepted rewind: 12 ticks"*) and
  D-1's evidence produced **zero** `command_stale` in three runs, so nothing challenges it.
