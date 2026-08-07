# D-2 — bundle plan and review input

**Status at authoring: proposals-first, per charter §2.** D-2 is no longer lane-free (map §5,
sixth annotation), so it is a version-spending bundle and got frontier review before
implementation, on the same terms D-1 did.

**Status now: APPROVED WITH CONDITIONS; conditions folded below in §0 BEFORE any code was
written, then implemented.** The v9 single-append bundle is the ruled shape.

Written 2026-08-07 against the landed tree at **`0576a5f`** (protocol **v8** frozen, D-1's command
wire appended as history row 8, `golden_sha256` **ec3e64fd…a137088**). Every line anchor here was
re-derived at that tree, per the charter's per-file rule — anchors are regenerated at
modernization time, never swept.

---

## 0. THE REVIEW VERDICT, FOLDED — conditions C-D2-1..7 and the two rulings

Frontier adversarial review returned **APPROVE WITH CONDITIONS**. Every condition is folded here
before implementation, the D-1 pattern. Where a condition contradicts a later section of this
plan, **this section wins and the later section is rewritten in place** rather than left to
disagree with itself.

### C-D2-1 — the byte limit is localized BY DATA, and a ceiling raise without a derivation is refused

§3.2 must instrument **per-tick GRANTS AND SPENDS** so the defect is localized by measurement
rather than by argument. The review's own code reading corrected this plan's leading hypothesis:
**`GrantThrough` catches up correctly** — it grants one `BeginTick` per elapsed server tick,
capped at 256, and updates `_lastGrantedTick` afterwards, so a bursty arrival pattern grants
*exactly* as many ticks as elapsed. Hypothesis (a) as written is **wrong**. The review named the
charge site as the strong candidate (billing per processed COPY, i.e. 4× the wire rate, or
charging before dedup) and required a fourth hypothesis:

> **(d) The grant and the spend are metered by DIFFERENT CLOCKS.** Grants are metered by the
> server's SIM tick (`SimulationHostBootstrap.CurrentSimTickLow32`); spends are metered by packet
> arrival, i.e. by the client's wall clock. Any condition that stops the sim tick advancing while
> the transport keeps delivering starves the bucket at the full arrival rate with **zero** grants,
> and the resulting rejection storm is attributed in the trace to the CLIENT.

**(d) is the confirmed cause. See §3.2, rewritten.** Neither `MaxBytesPerSecond` nor `BurstBytes`
moves in this bundle.

### C-D2-2 — the estimator never restamps a queued or sent command

`ClientTickEstimator` moves **only the next send**. It may not restamp a command that is already
queued or already on the wire, because the client history ring is keyed by the stamps actually
sent and **D-3's reconciliation replays them**: a restamped history entry replays against a tick
the server never saw the command at. This is contract text on the type, not a convention, and it
carries a test (`TheEstimatorNeverRestampsACommandItAlreadyProduced`).

### C-D2-3 — slew-artifact composition tests, one per direction

A bounded slew is a change to the tick STAMP, so it interacts with the landed drain. One test per
direction, and each names the landed clause it composes with:

- **slew DOWN** (estimate moves back one tick) produces two commands stamped at the SAME tick.
  The landed drain's **clause 4** absorbs it: keep-last by sequence, loser reported
  `CommandDuplicate`. The test asserts the code, not merely the survivor.
- **slew UP** (estimate moves forward one tick) leaves a tick with no command. The missing-command
  policy fills it, and `ButtonEdges.Pressed(x, x) == 0` proves the fill synthesized **no edge**.

### C-D2-4 — the fill enters neither the validator NOR the queue

The original condition (`MissingCommandFill_IsNeverOfferedToTheValidator`) covered half the
surface. The fill is **applier-local synthesis at apply time**: it never becomes a
`SimPlayerCommand` in the ring, so no sequence a trace could mistake for a client's is ever
minted. The mandated test is extended with the queue half
(`…IsNeverEnqueuedEither`) — asserting the ring's count and the queue's own counters are
untouched across a filled tick.

### C-D2-5 — the v9 surface diff is EXACTLY four lines

```
enumdecl MissingCommandPolicy:byte
enumv MissingCommandPolicy.HoldLastInput=1
enumv MissingCommandPolicy.ZeroInput=2
const ClientTickEstimator.MaxSlewTicksPerUpdate=1
```

**No other `const` lands in `Assets/Scripts/Simulation/**`**, checked the C5/D-1 way — measured
off `--print-surface`, declared before writing, and asserted in both directions by the apply
script. (`const SimulationProtocol.Version` moves 8→9 in place, which is a change and not an
addition; it is declared as one added + one removed, exactly as v8 did.)

### C-D2-6 — the bridge DIES in the change that lands the resolver

`_serverCommandTimedOut` and the `ClearExternalInput()` call in `NetworkPlayerOwnership.Update`
are **deleted**, not wrapped. They are the last wall-clock acceptance decision in the ingress
path, and leaving them beside a tick-triggered resolver would ship two missing-command policies
with different triggers. With them goes their event: **`command_timeout` retires into
`command_missing`** — a status-field edit in `trace-events.tsv`, the registered-string-wins
discipline, and re-emission of the old spelling is a **hard error** in `registry.py`, exactly as
`duplicate_or_out_of_order` was retired at D-1. The successor event carries **the arm applied and
the run length**, which is also the instrument that settles Q4.

### C-D2-7 — the estimator's acceptance criterion is PRE-REGISTERED as a number before the run

The review's number was: **≥ 90 % reduction of `command_future` on clean-20 (< 46) with ZERO
`command_stale` introduced**, and it granted leave to argue a different number *into the prereg
before the run*. **A different number is argued, and §4bis is the prereg.** The reason is
§3.1/§3.2's finding: the 456 is not drift, so a criterion expressed as a fraction of 456 measures
a fault the estimator was never the fix for.

### Q5 ruling — the estimator is FIRST-CLASS

**NGO's tick is a metronome, never a clock.** Sends may be SCHEDULED off
`NetworkTickSystem.Tick`; the STAMP comes from `ClientTickEstimator`. This resolves the ⚠ the
proposal itself raised at `SimClockSync.cs.proposed:101-104`, and it decides the open question the
proposal declined to settle: `ClientTickEstimator` is a first-class type, not a thin adapter over
NGO's estimate. The two mechanisms do not overlap because they answer different questions — *when
do I send* and *what tick do I claim* — and only the second is protocol.

### Q4 ruling — `MaxHeldRepeatTicks` stays PROPOSED-UNMEASURED

It remains a **constructor argument** (spending no atom), interim value **6**, and is settled from
the run-length distribution the C-D2-6 instrument yields. It is not promoted to a const in this
bundle or any other until it is measured.

---

## 0bis. Why this package is a NEW directory, and what happens to the old one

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

## 3. The two D-1 MEASUREMENTS — RE-DERIVED FROM THE ARCHIVED TRACE, AND BOTH REATTRIBUTED

> ⚠ **THIS SECTION WAS REWRITTEN DURING IMPLEMENTATION, AND THE REWRITE IS THE BUNDLE'S LARGEST
> FINDING.** C-D2-1 required the two numbers to be localized BY DATA before anything was tuned.
> Doing that — on the archived trace, with no new run — showed that **both numbers are downstream
> artifacts of a single upstream event**, and that the design input this plan's §3.1 originally
> stated ("one-sided accumulating drift") is **FALSIFIED**. The original text is preserved as
> §3.0 so the record shows what was proposed against what the data said.

### 3.0 What §3.1/§3.2 originally claimed (superseded, kept for the record)

> *"456 `command_future` : 0 `command_stale` says the error is ONE-SIDED AND ACCUMULATING, not
> jitter — the client's stamp drifts AHEAD of the server's. The estimator's first job is drift
> correction. `MaxSlewTicksPerUpdate = 1` is now argued from data rather than chosen."*
>
> *"786 `command_byte_limit` … leading hypothesis (a): `GrantThrough` grants on PACKET ARRIVAL
> rather than per tick, so a bursty client grants fewer times than ticks elapsed."*

Hypothesis (a) is wrong on a code reading (the review said so, C-D2-1): `GrantThrough` computes
`elapsed = Distance(serverTick, _lastGrantedTick)`, loops that many `BeginTick()` calls, and then
sets `_lastGrantedTick = serverTick`. Arrival burstiness changes *when* grants happen, never *how
many*. The drift claim is wrong on a data reading, below.

### 3.1 THE CLIENT DOES NOT DRIFT. Measured, from the same trace.

`command_sent` carries the client's stamped `tick` since D-1. Plotting `tick − 60·t` over the whole
run, per client:

```
client-1   t=0.47 → +18.7    t=16.1 → +19.2    t=31.7 → +19.2    t=47.3 → +19.2    t=55.1 → +19.1
client-2   t=0.44 → +21.4    t=15.6 → +21.8    t=30.7 → +21.5    t=45.9 → +21.7    t=53.4 → +21.9
```

**Flat to ±0.5 ticks over 55 seconds.** The client's stamp advances at exactly 60 Hz because
`NetworkPlayerOwnership.Update` advances it by ELAPSED PERIODS, not by sends — which is the thing
D-1 got right on purpose. The server's own timebase sample (`tick` events) is likewise 60.0/s in
every 5 s bucket. **There is no drift to correct, in either direction, in this evidence.**

### 3.2 BOTH NUMBERS ARE ONE EVENT: the simulation host LATCHED FATAL at t ≈ 48.71 s

The rejections are not spread over the run. They are a cliff:

```
last command_accepted     t = 48.854      (and none, from either client, for the remaining 7.5 s)
first command_future      t = 48.8626     456 of them, all inside t ∈ [48.86, 49.83]
first command_byte_limit  t = 49.8376     786 of them, CONTINUOUS to the last line of the trace
counts per client         230 / 226 future · 393 / 393 byte_limit   ← symmetric: server-side
```

`server.log` says what happened, 919 times:

```
InvalidOperationException: commit.victim_unresolved
  at Tarsiege.CommitAdapterSystem.Tick (…/CommitAdapterSystem.cs:125)
  at Tarsiege.Simulation.SimPipeline.Tick (…/SimulationPipeline.cs:72)
  at Tarsiege.SimulationUnity.SimulationHost.Advance (…/SimulationHost.cs:186)
Rethrow as InvalidOperationException: The simulation host is fatally latched after a partial tick.
```

`ObjectDestroyedCommitHandler` could not resolve the victim of a B1 combat kill
(`CommittedEventHandlers.cs:96-102`), the commit adapter threw, `SimulationHost` latched
`_fatalException`, and **every subsequent `Advance` rethrows before running a tick.** The
authoritative tick stopped. Everything else follows from that single fact, and the arithmetic
closes to within a third of a tick:

| Consequence | Mechanism | Predicted | Observed |
|---|---|---|---|
| `command_future` starts | `RebaseInverse(serverTick)` is frozen while `commandTick` keeps advancing; the first rejection is the 9th tick past the freeze (`FutureTicks = 8`, inclusive) | freeze at **48.7126** | first future **48.8626** |
| `command_byte_limit` starts | `GrantThrough`'s `elapsed = Distance(serverTick, _lastGrantedTick)` is **0 forever**, so `BeginTick()` is never called again; spends continue at 60 packets/s | `capacity 4096×60 ÷ (60 × 61×60) = ` **1.1191 s** after the freeze = **49.8318** | first byte_limit **49.8376** |
| residual | — | — | **0.0058 s = 0.35 ticks** |

**Hypothesis (d) is confirmed, and it is a DEFECT of exactly the kind C-D2-1 refuses to paper over
with a ceiling raise.** `MaxBytesPerSecond` and `BurstBytes` do not move in this bundle. The steady
state is 61 B × 60 Hz = 3660 B/s against an 8192 B/s ceiling — **2.24× headroom that was never
consumed**, because in a healthy run grants outpace spends by that same factor and the bucket sits
pinned at capacity. There is nothing to re-derive; there was never a shortfall.

**What the defect actually is, stated so it can be fixed rather than described:**

> A frozen or regressing tick source silently converts into a **per-client rate-limit rejection
> storm attributed to the client**. The one honest signal — *the authority is not advancing* — is
> the one thing nothing reports. `GrantThrough` cannot tell "no time has passed" from "the clock
> stopped", and neither can a trace reader, because the trace's own `tick` event samples
> `NetworkTraceRecorder`'s wall timebase and kept reporting a healthy 60.0/s through the whole
> freeze.

**The fix, and it is not a number:** the grant site learns to say so. `PlayerCommandIngress` gains
per-tick grant/spend accounting (C-D2-1's mandated instrument) and a **stalled-authority** report —
a distinct, registered diagnosis raised when the tick source fails to advance across a bounded
number of consecutive arrivals, and a **tick-source REGRESSION** refusal, which today silently
poisons `_lastGrantedTick` forever because `elapsed <= 0` returns without updating it. The
`commit.victim_unresolved` latch itself is **NOT D-2's to fix** — it is an unrelated C5-era
presentation defect and is reported, not repaired here (§9).

### 3.3 What this costs D-2's design arguments

| Claim | Status now |
|---|---|
| "the error is one-sided and accumulating" | **FALSIFIED.** It is one event, not an accumulation. |
| "`MaxSlewTicksPerUpdate = 1` is argued from data" | **WITHDRAWN.** Back to PROPOSED-UNMEASURED, argued from the §C2 window geometry alone: 1 tick/update retires a full 12-tick window in 200 ms, and no evidence says 1 rather than 2. The const's own remarks are corrected to say so. |
| "the estimator's job is DRIFT CORRECTION first" | **RE-ORDERED.** Its job is (i) to survive a bounded authority stall without the stamp running away, and (ii) jitter absorption. Drift correction remains *designed for* and *unobserved*. |
| "456 `command_future` is the regression metric" | **REJECTED.** A metric contaminated by a fatal latch cannot measure a clock estimator. §4bis pre-registers the replacement. |
| "the byte budget must be re-derived" | **DISCHARGED WITHOUT MOVING IT.** The derivation says the shipped numbers are correct and were never the constraint. |

**The estimator is still built, and the reason is now the honest one:** a bounded, reported slew
is what turns *any* authority-side tick discontinuity — a stall, a rebind, a host migration — into
a ramp the acceptance window absorbs, instead of a step that reads in a trace as the client
misbehaving. D-1's rebase-once bridge has no such mechanism, and this run is what that costs.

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

⚠ **AMENDED BY §3.2.** The `delta` field is still the instrument and the plan above still stands,
but **the archived clean-20-01 run may not be used as its baseline**: its last 7.5 s carry a
frozen authority, so every `delta` after t = 48.71 measures the latch and not the client. Any
matrix run whose server log contains `latched fatal` is an **INVALID RUN** for this measurement,
by the same rule the B1 preregistration already applies to impairment mismatches.

---

## 4bis. PREREGISTRATION — the estimator's acceptance criterion, fixed BEFORE the run

C-D2-7 pre-registered *"≥ 90 % reduction of `command_future` on clean-20 (< 46) with ZERO
`command_stale` introduced"* and granted leave to argue a different number into the prereg before
the run. **A different criterion is argued, and this is it.** Registered 2026-08-07, before any
D-2 run, at the tree that carries the implementation.

**Why the review's number cannot be used as written.** It is a fraction of 456, and §3.2 shows all
456 were produced by a latched authority in a 0.97 s window. On a *valid* run (no latch) the
D-1 bridge's expected `command_future` count is **0**, so "90 % of 456" would be satisfied by a
run that changed nothing, and equally by a run in which the estimator made things worse. A ratio
against a contaminated baseline is not a criterion; it is a number that cannot fail.

**The replacement, three clauses, all pre-registered and all refutable:**

| # | Clause | Threshold |
|---|---|---|
| **P1** | *The estimator must not introduce rejections on a clean link.* On clean-20, with the estimator ON and a run containing no `latched fatal`, the combined window-rejection count must be **`command_future` ≤ 5 AND `command_stale` = 0**, across both clients, over the full run. Five is one tick's worth of tolerance at connect, not a budget. | absolute |
| **P2** | *The estimator must beat the bridge under a discontinuity, and this is the clause the whole design exists for.* A **fault-injected** authority stall of 30 ticks (500 ms) is applied deterministically in an EditMode harness against both stampers. The rebase bridge's post-stall rejection run length is `stall + FutureTicks + 1`; the estimator's must be **≤ `stall / MaxSlewTicksPerUpdate` bounded by the window**, i.e. the estimator converts a step into a ramp. **Pass = the estimator's rejection run is strictly shorter than the bridge's on the same injected stall.** | comparative |
| **P3** | *The Q7 quantity is measured on VALID runs only.* `FutureTicks` is set from p99 of the observed positive `delta` across every condition of the B1 matrix, rounded up, estimator OFF then ON, **excluding any run whose server log contains `latched fatal`**. If p99 ≤ 2 the shipped `FutureTicks = 8` is over-provisioned and is recorded as such rather than changed (changing it spends zero atoms but needs its own argument). | derived |

**Refutation outcomes, all valid deliverables:**

- **P1 fails** → the estimator is worse than the bridge on the case that matters most (the healthy
  one) and does not ship; the bundle lands the resolver and the instrument alone and the atom list
  loses its fourth line.
- **P2 fails** → bounded slew does not do the thing it was designed to do, and the honest reading
  is that a stall needs an explicit re-seed rather than a slew. Recorded; `MaxSlewTicksPerUpdate`
  does not get raised to make it pass.
- **P3 refutes `FutureTicks = 8`** → recorded against Q7 with the measured distribution. The
  window is a constructor argument and costs no atom, but **it is not re-tuned inside this
  bundle**: the D-1 discipline is that a measured number is landed by the bundle that argues for
  it, and D-2's argument is the measurement itself.

**What would make this prereg dishonest, named so it cannot happen quietly:** relaxing P1's 5,
substituting a ratio for P2's comparison, or admitting a latched run into P3. All three are
detectable from the artifact, which carries the per-run `latched_fatal` flag.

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

## 7. Open questions for the review seat — ALL SEVEN RULED

| # | Question | Ruling |
|---|---|---|
| 1 | v9, or ride D-3? | **v9, single-append.** The proposal's structural argument stands (D-6 would otherwise become transitively blocked by prediction). |
| 2 | Where does the resolver compose? | **The APPLIER**, as proposed. C-D2-4 hardens it: applier-local synthesis at apply time, never a queued `SimPlayerCommand`. |
| 3 | Byte budget — defect or tuning? | **DEFECT, confirmed by data** (§3.2), and *not* the hypothesis this plan led with. The numbers do not move. |
| 4 | `MaxHeldRepeatTicks` | **Stays PROPOSED-UNMEASURED**, constructor argument, interim 6, settled from the run-length distribution `command_missing` now carries. |
| 5 | Does the cadence move change the stamp's meaning? | **No — the estimator is FIRST-CLASS.** NGO's tick is a metronome, never a clock: sends schedule off `NetworkTickSystem.Tick`, stamps come from `ClientTickEstimator`. |
| 6 | Retire `command_timeout`? | **Yes**, in this change, into `command_missing`. C-D2-6. |
| 7 | (raised by C-D2-2) Can the estimator restamp? | **Never.** Only the next send moves. The history ring is keyed by stamps actually sent, and D-3 replays them. |

### The questions as originally posed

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

## 8. What this bundle deliberately does NOT contain

- **No prediction, correction payload, history or reconciliation.** D-3's.
- **No new acceptance window or `TickWindow`.** Both landed at D-1; D-2 measures the window's
  future half and re-tunes a constructor argument, which spends no atom.
- **No re-derivation of `StaleTicks`.** It is §C2-derived (*"max accepted rewind: 12 ticks"*) and
  D-1's evidence produced **zero** `command_stale` in three runs, so nothing challenges it.
- **No change to `MaxBytesPerSecond` or `BurstBytes`.** §3.2: the derivation says they were never
  the constraint. C-D2-1 refuses a ceiling raise, and this bundle does not ask for one.
- **No re-tune of `FutureTicks`.** D-2 MEASURES it (§4, §4bis P3). Landing the measured value is
  the job of the bundle that argues for it, and it costs zero atoms whenever that happens.

---

## 9. REPORTED, NOT FIXED — `commit.victim_unresolved` latches the host on a B1 combat kill

Found while discharging C-D2-1. **It is not D-2's, and D-2 does not touch it.** Recorded here
because it invalidates D-2's own primary evidence source and will invalidate D-3's unless someone
owns it.

- **Where:** `ObjectDestroyedCommitHandler.TryApply`
  (`Assets/Scripts/Runtime/Presentation/CommittedEventHandlers.cs:96-102`) returns
  `commit.victim_unresolved` when neither `IEntityInstanceResolver.TryResolve` nor
  `Health.TryFindBound` finds the victim; `CommitAdapterSystem.Tick`
  (`Assets/Scripts/Runtime/Presentation/CommitAdapterSystem.cs:124-128`) turns that into a throw,
  and `SimulationHost.Advance` latches `_fatalException` permanently.
- **Trigger observed:** a B1 combat kill at t ≈ 48.71 s of
  `Artifacts/d-1-b1-switch/runs/clean-20-01`, 919 rethrows to the end of the run. The victim is
  neither lifecycle-backend content nor an NGO-spawned avatar, so it falls through **both** seams
  the C5 comment names.
- **Blast radius:** the authoritative tick stops for the remainder of the match. Clients keep
  sending; every command is refused, first as `command_future` and then — permanently — as
  `command_byte_limit`. **A whole match is killed by one dummy dying**, the same shape as the
  2026-08-05 "one player quits, host latches" incident the applier already carries a comment about
  (`SimulationRuntimeBridges.cs:330-341`).
- **Why it is not fixed here:** the repair is a disposition question — a third identity seam, an
  authority-only recording rule, or fail-open with a counter — in the same territory as the
  charter's **phantom-kill-feed eviction mechanism** (R25 §5 precondition 1). Fixing it drive-by
  would be an unreviewed answer to a design question that has an owner.
- **What D-2 does do about it:** makes the condition VISIBLE from the ingress side, so the next
  reader is not handed 786 rejections that look like a client fault (§3.2's stalled-authority
  report). Nothing more.
