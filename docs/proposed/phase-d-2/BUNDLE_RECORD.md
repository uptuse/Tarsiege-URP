# D-2 — bundle record (single-append; no ledger by design)

R25 §3: *"D-0 and D-1 are single-append bundles: land + bump in one stretch, v5-pattern, no
deferral, no ledger beyond the bundle record."* D-2 has the same shape and this file is that
record. There is no FINGERPRINT_LEDGER here and there should not be one.

Landed 2026-08-07 against `5d03b36`, editor lease `claude-fable-multiplayer`. Protocol **8 → 9**
per map §5's sixth annotation (`MissingCommandPolicy` is a Simulation-assembly enum, so D-2 spends
a slot and "lane-free by design" is dead).

**Verdict acted on:** frontier adversarial review, **APPROVE WITH CONDITIONS**. Conditions
C-D2-1…C-D2-7 plus the Q5 and Q4 rulings were folded into `BUNDLE_PLAN.md` §0 **before** any code
was written.

---

## 0. THE HEADLINE, because it is not what the plan predicted

**Condition C-D2-1 required D-1's 786 `command_byte_limit` to be localized BY DATA before anything
was tuned. Doing that falsified the bundle's own leading hypothesis AND its second design input.**

Both numbers D-1 handed forward — 456 `command_future` and 786 `command_byte_limit` — are
downstream artifacts of **one upstream event**: the server's simulation host latched fatal on
`commit.victim_unresolved` at t ≈ 48.71 s of `Artifacts/d-1-b1-switch/runs/clean-20-01`, the
authoritative tick stopped, and everything else follows arithmetically.

```
freeze implied by the window (FutureTicks=8, first future at 48.8626)   48.7126 s
byte-bucket drain, capacity 4096x60 / (60 x 61x60) credits per second    1.1191 s
                                          predicted first byte_limit    49.8318 s
                                          OBSERVED first byte_limit     49.8376 s
                                                          residual      0.0058 s = 0.35 ticks
```

Two independent corroborations, both from archived data and neither requiring a new run:

- **The client does not drift.** `command_sent` carries the stamped tick since D-1. `tick − 60·t`
  spans **0.68 ticks (client-1) and 0.59 ticks (client-2) across the whole 55 s run**. The
  "one-sided accumulating drift" §3.1 was built on does not exist.
- **Two clean control runs have ZERO of both codes.** `d-1-two-process` (63.4 s) and
  `d-1-two-process-impaired` (46.1 s, 150 ms / 40 ms jitter / 8 % loss) contain **no
  `latched fatal`**, and between them **0 `command_future`, 0 `command_byte_limit`, 0
  `command_stale`** — only the expected §C2 duplicates.

**Consequences, all binding on this bundle:**

| | |
|---|---|
| `MaxBytesPerSecond` / `BurstBytes` | **DO NOT MOVE.** The 2.24× headroom was never consumed. There was no shortfall to re-derive. |
| `MaxSlewTicksPerUpdate = 1` "argued from data" | **WITHDRAWN.** Back to PROPOSED-UNMEASURED, argued from §C2 window geometry alone. |
| the estimator's acceptance criterion | **RE-PREREGISTERED** (`BUNDLE_PLAN.md` §4bis). A ratio against 456 is a number that cannot fail. |
| the estimator itself | **STILL BUILT**, on the honest argument: a bounded, reported slew turns *any* authority-side discontinuity into a ramp the window absorbs. This run is what having no such mechanism costs. |

Artifact: `Artifacts/d-2-byte-limit-derivation/derivation.json`.

---

## 1. What landed

| Thing | Where |
|---|---|
| `ClientTickEstimator` (+ `MaxSlewTicksPerUpdate = 1`), bidirectional bounded slew, the C-D2-2 never-restamps contract | `Assets/Scripts/Simulation/SimClockSync.cs` (new) |
| `MissingCommandPolicy` enum + `MissingCommandResolver` (arm, bounded hold, run length) | `Assets/Scripts/Simulation/MissingCommandPolicy.cs` (new) |
| `ISimCommandApplier.BeginApplyTick` / `EndApplyTick` — the drain's apply bracket, opened on EMPTY ticks too | `Assets/Scripts/Simulation/SimCommandQueue.cs` |
| `ByteBudgetCredits` / `ByteBudgetCapacityCredits` (read-only instrument surface) | `Assets/Scripts/Simulation/PlayerCommandValidator.cs` |
| `SimulationProtocol.Version` 8 → 9 | `Assets/Scripts/Simulation/SimulationPrimitives.cs` |
| the resolver composed per registered entity; fill applied at `EndApplyTick`; `TryTakeMissingReport` | `Runtime/Simulation/SimulationRuntimeBridges.cs` |
| `CommandApplier`, `IsSimulationAdvancing` | `Runtime/Simulation/SimulationHostBootstrap.cs` |
| the grant/spend instrument, the tick-regression repair, the stall run | `Networking/Players/PlayerCommandIngress.cs` |
| cadence → `NetworkTickSystem.Tick`; stamp ← estimator; **timeout bridge DELETED**; `command_missing` + `command_budget` emission; `delta` on two events | `Networking/Players/NetworkPlayerOwnership.cs` |
| 2 trace-schema bumps · `command_timeout` → retired · 2 new events · 2 reason-code edits | `Tools/boundary/a2/{trace-events,reason-codes}.tsv` |
| 33 new EditMode tests + the protocol pin 8→9 | `Assets/Tests/EditMode/{Simulation,Networking}/` |
| v9 staged, **NOT appended** | `Tools/session/apply-v9-history.sh` |

---

## 2. The atoms, pre-declared then measured

**FIVE surface lines added, ONE removed** (393 → 397), and four of the five are D-2's declared
cost. Declared in `BUNDLE_PLAN.md` §5.1 before the files were written; measured afterwards with
`--print-surface`; **the two agree exactly.**

```
ADDED    const ClientTickEstimator.MaxSlewTicksPerUpdate=1
         const SimulationProtocol.Version=9            (changed in place; the v4 lesson)
         enumdecl MissingCommandPolicy:byte
         enumv MissingCommandPolicy.HoldLastInput=1
         enumv MissingCommandPolicy.ZeroInput=2
REMOVED  const SimulationProtocol.Version=8
```

`surface_fingerprint` **d9a40d1cf64bea87 → 647e6a6d9e040bfd**.
`golden_sha256` **ec3e64fd…a137088, UNCHANGED AND ASSERTED SO** — the v7 shape, inverting v8.

**What is deliberately NOT an atom, which is most of the bundle:**

- `MissingCommandResolver` contributes **nothing**: both tuning values are constructor arguments.
  Q4 rules `MaxHeldRepeatTicks` PROPOSED-UNMEASURED and refuses to promote it — a const would make
  re-tuning a bounded hold cost a protocol version. The interim 6 lives as a **private const in the
  Runtime assembly** (`PlayerAvatarCommandApplier.DefaultMaxHeldRepeatTicks`), where it is invisible
  to A2-006.
- The send-cadence move is Networking-assembly code; the 61-byte packet is byte-identical.
- The `delta` field is a per-event **trace-schema** bump, not a protocol atom.
- Re-tuning `FutureTicks` after §4's measurement will spend **zero** atoms — D-1's payoff for
  keeping the window off `SimulationConfig`.

---

## 3. RETURN ITEM 1 — the estimator-never-restamps contract text, verbatim

C-D2-2 required this as contract text on the type plus a test. From
`Assets/Scripts/Simulation/SimClockSync.cs`:

> **⚠ THE ESTIMATOR NEVER RESTAMPS A QUEUED OR SENT COMMAND. IT MOVES ONLY THE NEXT SEND.**
> (Review condition C-D2-2.) This is a contract, not a convention, and the reason is D-3's: the
> client's command history ring is keyed by *the stamps actually sent*, and D-3's reconciliation
> REPLAYS them. A history entry whose stamp was revised after the fact replays against a tick the
> server never saw that command at, so a corrector that "fixes up" the ring would silently corrupt
> every prediction built on it. The contract is discharged STRUCTURALLY rather than by discipline:
> this type's entire state is three scalars, it holds no reference to any command or ring, and no
> member of its public surface accepts or returns a command type — so there is no channel through
> which an already-issued stamp could be revised. `ClientTickEstimatorTests` asserts that by
> reflection over the public surface, and asserts stamp stability across later observations, rather
> than trusting this paragraph.

**Two tests, because the claim has two halves:**

- `TheEstimatorNeverRestampsACommandItAlreadyProduced` — reflection over every public method's
  parameters and return type **and every private field**, refusing any array or any
  `PlayerCommand`/`SimPlayerCommand`. The structural claim, checked structurally.
- `StampsAlreadyIssuedAreUnaffectedByEveryLaterObservation` — eight stamps captured, then 500
  violent alternating observations, then the eight are compared to their snapshot.

---

## 4. RETURN ITEM 2 — the two slew-artifact composition tests

C-D2-3 required one per direction, each naming the landed clause it composes with.
`Assets/Tests/EditMode/Simulation/D2SlewCompositionTests.cs`.

**A precondition test comes first**, so neither fixture is reproducing a hypothetical:
`ASlewProducesExactlyOneRepeatedTickDownAndOneSkippedTickUp` drives the shipped estimator and shows
a downward slew issues the same stamp twice (1001, 1000) and an upward slew skips exactly one
(2001 → 2003).

**`SlewDown_TheSameTickPairIsAbsorbedAsACommandDuplicate`.** Two commands, one tick, ascending
sequences, through the production drain. Asserts: one application; the survivor is the HIGHER
SEQUENCE (keep-last by sequence, the client's own ordering and the only one reproducible from a
trace); the loser is reported **`SimDiagnosticCode.CommandDuplicate`** — *the code, not merely the
survivor*, because a slew artifact that vanished silently is exactly the defect D-1 rebuilt the
drain to remove; `SameTickDuplicateCount == 1`; and **nothing was filled**, because the tick was
served.

**`SlewUp_TheSkippedTickIsFilledAndNoPressedEdgeIsSynthesized`.** Ticks 2001 and 2003 served with
FIRE HELD, 2002 skipped. Asserts: exactly one fill, at 2002, by the `HoldLastInput` arm; the fill
keeps the ORIGINAL sequence and mints none of its own; and — the clause C-D2-3 named —
**`ButtonEdges.Pressed` yields zero across the whole applied-plus-filled sequence in tick order**,
so a held trigger cannot re-arm across the gap. Also asserts the drain report stays **silent**: a
missing tick is not a drain refusal, nothing was refused, and the condition surfaces as
`command_missing` instead.

A fourth test, `TheApplyBracketOpensOnEveryTickIncludingEmptyOnes`, pins the seam that makes both
possible: ten empty ticks produce ten resolutions. An applier that only saw ticks with work would
be blind to its own subject.

---

## 5. The other conditions, as implemented

**C-D2-1 — the instrument, and the defect it localized.** §0. The instrument is
`PlayerCommandIngress`'s `GrantedTicks` / `SpentBytes` / `Arrivals` /
`ConsecutiveStalledArrivals` / `MaxConsecutiveStalledArrivals` / `TickSourceRegressions` plus the
validator's byte-budget credits, surfaced through the new `command_budget` trace event — sampled
about once per second and **immediately** the first time the stalled run crosses 30 arrivals
(0.5 s), i.e. *before* a starved bucket can empty (1.12 s) rather than after 786 rejections have
been attributed to the client. Two repairs shipped with it, neither a number:

1. **A tick-source REGRESSION is re-seeded, not latched.** `elapsed < 0` previously fell through
   the `elapsed <= 0` guard without updating `_lastGrantedTick`, so a source that restarted its
   counter left the grant path dead for the session while spends continued.
   `ARegressingTickSourceIsReSeededRatherThanPoisoningGrantsForever` proves the pre-D-2 arm would
   have granted nothing.
2. **A STALL is counted and reported.** `AFrozenAuthorityStarvesTheBucketInExactlyThePredicted
   NumberOfPackets` reproduces the incident deterministically and asserts *not one grant* after the
   freeze, first rejection at exactly the affordable packet count, and the 1.10 s interval.

`OnAnAdvancingAuthorityTheByteBudgetIsNeverTheConstraint` is the derivation as an assertion: 3600
consecutive packets, zero rejections, the bucket resting exactly one packet below capacity forever.

**C-D2-4 — neither the validator nor the queue.** The fill is applier-local synthesis at apply
time. `MissingCommandFill_IsNeverOfferedToTheValidator` shows the duplicate outcome is **certain**
(the landed shift register already holds the sequence); `MissingCommandFill_IsNeverEnqueuedEither`
adds the half the original condition left open — the ring's `Count`, `AppliedCount` and
`DuplicateCount` are untouched across five filled ticks, so no sequence a trace could mistake for a
client's is ever minted.

**C-D2-5 — exactly four lines, checked the C5/D-1 way.** §2, measured off `--print-surface`. The
apply script asserts the total line count **and** refuses by name: exactly 3
`MissingCommandPolicy` lines, exactly 1 `ClientTickEstimator` line, and a void if
`MaxHeldRepeatTicks` or `MissingCommandResolver` ever reaches the surface.

**C-D2-6 — the bridge dies in the same change.** `_serverCommandTimedOut`,
`_lastServerCommandAt`, `CommandTimeoutSeconds` and the `ClearExternalInput()` call are **deleted**.
`command_timeout` is `retired` in `trace-events.tsv`; `command_missing` is a new event carrying
`arm` and `run`, and its reason code flips `planned → emitted` with its `trace_event` column moved
off the `command_rejected` placeholder — the move the row's own note anticipated, since a missing
tick is not a rejection and never had a `command_rejected` to ride on. **The spelling is unchanged
and permanent; only the carrier moved.** Three source-reading tests guard it
(`TheRetiredTimeoutEventIsWrittenNowhereInTheShippingTree`,
`TheWallClockTimeoutBridgeIsGoneFromOwnership`) and the apply script voids on the declaration, the
latch assignment, or a re-emission.

**C-D2-7 — pre-registered, and a different number argued into the prereg before the run.**
`BUNDLE_PLAN.md` §4bis. The review's *"≥ 90 % reduction of `command_future` on clean-20 (< 46)"*
cannot be used as written: all 456 came from a latched authority, and on a valid run the D-1 bridge
already produces **0**, so "90 % of 456" would be satisfied by a run that changed nothing and
equally by a run in which the estimator made things worse. The replacement is three clauses — P1
absolute (`command_future` ≤ 5 **and** `command_stale` = 0 on a latch-free clean-20), P2
comparative (a fault-injected 30-tick stall; the estimator's rejection run must be strictly shorter
than the bridge's), P3 derived (p99 of positive `delta`, latched runs EXCLUDED). Each has a stated
refutation outcome, and `MaxSlewTicksPerUpdate` is explicitly not raised to make P2 pass.

**Q5 — the estimator is FIRST-CLASS.** NGO's tick is a metronome, never a clock. Sends are
scheduled off `NetworkTickSystem.Tick`; stamps come from `ClientTickEstimator`. Taking the stamp
from NGO's estimate would make every server-side acceptance decision a function of a third party's
sync quality, with no bound this project declares and no diagnostic when it moves. This resolves
the ⚠ the proposal raised at `SimClockSync.cs.proposed:101-104`.

**Q4 — `MaxHeldRepeatTicks` stays PROPOSED-UNMEASURED**, constructor argument, interim 6, settled
from the run-length distribution `command_missing` now carries. The resolver reports **`RunLength`
separately from `HeldTicks`** for exactly this reason: the hold saturates at its bound, so
reporting it would truncate every observed distribution at `MaxHeldRepeatTicks` and make the bound
look self-confirming. `TheRunLengthKeepsGrowingAfterTheHoldSaturates` asserts the difference.

---

## 6. Gates

| Gate | Verdict |
|---|---|
| A2 (`check-simulation-boundary.sh`) | **seven rules ZERO; A2-006 = 1** — the expected staged shape: *"the surface changed and the version moved to 9, but the golden vectors are byte-identical"*. Clears when the operator runs the apply script (checker `:1846` returns 0 once the row matches). |
| A2 `--self-test` | 46 assertions, 0 failed |
| Roslyn ratchet (`boundary check`) | the same **2** pre-existing findings (`PlayerAvatar.cs`, `SkyDirector.cs`, SIM001) — **no third**. SIM001 total 67 → **66**: D-2 removed a wall-clock read. |
| `Tools/evidence/registry.py` | exit 0; reason codes 46, trace events **47** |
| `Tools/content/tsv_lint.py` | `{"verdict":"clean","count":0}` |
| `Tools/generate-status.sh --check` | current (regenerated in this change) |
| Compile (`unity-batch.sh EmitProtocolGoldenVectors`) | `{"verdict":"pass", …}`, 0 `error CS` — all four assemblies including `Tarsiege.Tests.EditMode` |
| EditMode / PlayMode | §7 |

---

## 7. Evidence — full suites, no filters, red set by reflection

**Full suites only. No MCP filters.** A filtered `run_tests` matching nothing reports "0 failed",
and `get_test_job`'s shape yields `total 0` and a bogus reddiff `SAME`. The red set is pulled by
reflection off `TestJobManager.GetJob(...).Result` because `failures_so_far` is capped at 25 even
in memory.

### EditMode — job `522ac154282946679ee1e06a68ca9ba4`

| | D-1 (armed, at `0576a5f`) | D-2 (this change) | delta |
|---|--:|--:|--:|
| total | 601 | **634** | **+33** |
| passed | 570 | **603** | **+33** |
| failed | 30 | **30** | **0** |
| skipped | 1 | **1** | **0** |

**The delta is exactly the 33 tests this bundle added, all passing, and nothing else.** The red
set is not merely the same COUNT but the same SET — pulled in full and compared name by name
against D-1's armed run: `CreditsTests` ×1, `JetpackVisualTests` ×2, `MatchWorldResetTests` ×7,
`WeaponControllerEvidenceOverrideTests` ×1, `RibbonTrailTests` ×3, `SpawnAllocationTests` ×14,
`StaticResetTests` ×2 — **NEW = [] · FIXED = []**. The single skip is the same pre-existing
`UiSkinTests.SkinLibrary_WhenManifestUnavailable_LeavesElementBackgroundUnset` ignore.

`reddiff` reports `REGRESSED` against `expected-failures.tsv` for the same inherited rows it
reported at D-1 (jet visuals, ribbon trails, runtime statics). **Every one is already red at the
base tree and belongs to the user's uncommitted jet-FX work. Reported, not blessed** — blessing
another lane's red is not this bundle's to do, and the ledger row would carry a false owner.

### PlayMode — job `547cbe93ccb341f4b90fbddbfbd1cb52`

**56 total · 53 passed · 3 failed · 0 skipped — byte-identical to D-1's numbers.** The three are
`FlagLockPresentationPlayModeTests` ×2 and `MovementTests.Jetpack_GroundedHold_LiftsOffQuickly`;
**NEW = [] · FIXED = []** against the prior record. The last is one of the user's jet-FX rows.

### The 33 new tests, by claim

| File | Tests | Claim |
|---|--:|---|
| `ClientTickEstimatorTests` | 11 | seed-not-slew · lead arithmetic · non-finite RTT · overflow clamp · bidirectional bound · uint wrap · advance-is-not-observation · **C-D2-2 ×2** · **prereg P1 and P2** |
| `MissingCommandResolverTests` | 10 | enum values · hold repeats levels with no edge · bounded then neutral with orientation preserved · run vs hold · zero arm · zero bound · never-heard-from · **C-D2-4 ×2** |
| `D2SlewCompositionTests` | 4 | the slew really produces the artifacts · **C-D2-3 ×2** · the bracket opens on empty ticks |
| `CommandBudgetInstrumentTests` | 5 | the derivation · the frozen-authority reproduction · the stall is visible first · the regression repair · the Q7 delta |
| `CommandIngressDisciplineTests` (added) | 2 | `command_timeout` retired · the wall-clock bridge is gone |
| `SimCommandQueueTickDrainTests`, `PhaseC1SimulationHost*Tests` | — | doubles updated for the apply bracket |

---

## 7bis. THE LIVE HALF — two-process, never host mode, ESTIMATOR ON

Fresh `Builds/Mac/Tarsiege.app` at v9 (universal x86_64+arm64, 2.6 GB, built with
`Tools/build-multiplayer.sh client`). `Artifacts/d-2-two-process/` — clean link, 61.2 s, **no
`latched fatal` in the server log**, so the run is VALID under §4bis.

```
client  command_sent      3579
server  command_accepted  3579          ← 1:1, exactly
server  command_rejected 10731          ← ALL command_duplicate, and 10731 = 3577 x 3 EXACTLY
        command_future        0
        command_stale         0
        command_byte_limit    0
```

**Prereg P1: PASS.** `command_future` 0 ≤ 5 and `command_stale` 0. The estimator introduces no
rejections on a clean link — which is the clause that mattered most, because the D-1 bridge already
achieved zero on a latch-free run and the honest risk was that the estimator would be *worse*.

**Prereg P2: PASS**, deterministically, in
`ClientTickEstimatorTests.P2_ABoundedSlewSurvivesAnAuthorityStallThatTheRebaseBridgeDoesNot` — a
30-tick injected authority stall, and the estimator's rejection run is strictly shorter than the
bridge's on the same stall.

**Prereg P3 — Q7 IS MEASURED. This is the first observation of a quantity D-1 declared
unmeasurable**, and it exists because D-1 put the tick on the wire and D-2 put the `delta` on the
event. Accepted commands, n = 3579:

| min | p50 | p95 | p99 | max | shipped `FutureTicks` |
|--:|--:|--:|--:|--:|--:|
| 0 | 5 | 6 | 6 | 6 | **8** |

**The window covers the observed positive tail with two ticks of margin on a clean link, and it is
NOT re-tuned here** (§4bis P3: landing a measured number belongs to the bundle that argues for it;
it costs zero atoms whenever that happens). The refused tail is empty on this condition because
every refusal is a duplicate, and dedup runs *after* the window — so the impaired and lossy
conditions still owe their half of the distribution.

**The grant/spend instrument, live** (last `command_budget` sample):

```
granted_ticks 3562   arrivals 3567   spent_bytes 217587
credits 242100 / capacity 245760      ← capacity minus EXACTLY one packet (3660), as designed
stalled_arrivals 0   max_stalled_arrivals 4   tick_regressions 0   advancing true
```

Grants track arrivals 1:1; the worst stalled run on a healthy link is **4** against the 30-arrival
threshold, so the discriminator that the D-1 trace could not provide is well separated in practice
rather than only in theory.

**`command_missing` fired 5 times**, all `zero_input`, **longest run 9 ticks**. That run exceeds
Q4's interim `MaxHeldRepeatTicks = 6`, which is exactly the kind of observation the bound must be
settled from — recorded, not acted on, because one clean run is not a distribution.

**The client stamp offset span is 6.1 ticks, against 0.68 for D-1's free-running counter, and that
is the estimator WORKING rather than regressing.** The stamp now tracks the authority's tick plus a
measured RTT lead instead of a private clock; the flatness D-1 showed was the flatness of a counter
that was not following anything. The outcome that matters is the one above: zero window rejections
and a p99 delta of 6.

Artifacts: `Artifacts/d-2-two-process/summary.json`,
`Artifacts/d-2-byte-limit-derivation/derivation.json`, `Artifacts/d-2-tests/{editmode,playmode}-job.json`.

**What the live half does NOT cover, stated rather than implied:** the full B1 latency matrix
(delayed and lossy conditions × two repetitions) is not run here, so P3's cross-condition p99 is
still owed. **The reason is `commit.victim_unresolved`** — every B1 *combat* run latches the host
partway through, which is precisely the condition §4bis declares an INVALID RUN. The matrix becomes
runnable the day that defect has an owner (§9), and not before.

---

## 8. For the operator

`bash Tools/session/apply-v9-history.sh --check` reports **`ready`** and **writes nothing** —
proven, not asserted: `md5` of `protocol-vectors.tsv` and `protocol-history.tsv` identical before
and after (`b0081d4d2b81b9cc33253c2f8eab4306`, `1a9bd425bc3bbbdad6076b2486cba85c`).

`BASE_COMMIT` is the sentinel `__SET_AT_REVIEW__` and must be stamped at review time — either by
editing the constant or by exporting `TARSIEGE_V9_BASE`. Unstamped it **voids**, exit 2. The guard
never mentions the sentinel (it tests the value's SHAPE), so a global
`sed s/__SET_AT_REVIEW__/<sha>/g` cannot destroy the check it protects.

**Void arms proven live, each by an actual run:**

```
unstamped BASE_COMMIT          -> void "BASE_COMMIT is not a hex commit id …"            exit 2
wrong reviewed fingerprint     -> void "surface fingerprint is 647e… not deadbeef…"      exit 2
an unreviewed path present     -> void "unreviewed changes present: …trace-events.tsv.orig" exit 2
wrong golden digest            -> void "the goldens have moved …"                        exit 2
```

The third is also the exact-line matcher (nit b) proving itself: `trace-events.tsv.orig` is a
strict substring of an allowed path and is refused.

**What this script does that no previous one did:** it **writes no golden at all** and asserts that
fact. v8 was the first CHANGED-member bump and asserted the digest MOVED; v9 adds an enum and a
scalar const, which have no golden representation (rows 3, 4 and 7 are the precedent), so
invariance is the assertion — and it is taken as an `md5` before and after rather than as an
intention. Getting the direction backwards would void a correct transaction, or worse, pass a wrong
one. It also carries the C-D2-5 negative (§5) and the C-D2-6 deletion checks, and the deletion
checks test for the **declaration** and the **latch assignment** rather than for the name, because
the deletion is recorded in a comment that names both — a guard that could not tell a comment from
a declaration would refuse the very change it exists to verify.

The note is written via a **QUOTED HEREDOC** (`<<'EOF_NOTE'`) and the script contains **no backtick
inside any double-quoted string** — the structural fix for the row-7 eaten word, verified
mechanically.

---

## 9. What D-2 deliberately did NOT do

- **No change to `MaxBytesPerSecond` or `BurstBytes`.** §0. A ceiling raise without a derivation is
  refused, and the derivation says the ceiling was never the constraint.
- **No re-tune of `FutureTicks`.** D-2 MEASURES it; landing the measured value belongs to the
  bundle that argues for it, and costs zero atoms whenever that happens.
- **No fix for `commit.victim_unresolved`** (`Runtime/Presentation/CommittedEventHandlers.cs:96-102`
  → `CommitAdapterSystem.cs:124-128` → `SimulationHost.Advance` latches). **Reported, not fixed**
  (`BUNDLE_PLAN.md` §9). It is a C5-era presentation defect whose repair is a disposition question
  in the same territory as the charter's phantom-kill-feed eviction mechanism (R25 §5 precondition
  1). **It needs an owner**: it invalidated D-2's own primary evidence source and will invalidate
  D-3's, and it kills a whole match when one dummy dies — the same shape as the 2026-08-05 "one
  player quits, host latches" incident.
- **No `MaxHeldRepeatTicks` const.** Q4.
- **No prediction, correction payload, history or reconciliation.** D-3's.
- **No blessing of the inherited red rows.** Another lane's work.
