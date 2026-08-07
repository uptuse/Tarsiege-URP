# D-2.5 — hotfix bundle record (zero protocol atoms; no version spend)

Per **R27** and **R27bis** (`docs/proposed/phase-d-pre/CHARTER.md`, committed `5adcbd5`). Landed
2026-08-07 against `5adcbd5`, editor lease `claude-fable-multiplayer`. **Protocol stays at v9** —
surface `647e6a6d9e040bfd`, 397 lines, **byte-identical before and after**, verified by `diff`.

**The defect:** `commit.victim_unresolved` latched the simulation host on any death whose commit
drain arrived after the victim's removal. Measured at
`Artifacts/d-1-b1-switch/runs/clean-20-01` t = 48.7126 s: a B1 dummy died, the host latched, the
authoritative tick stopped for the remaining 7.5 s — and that is the entirety of D-1's 456
`command_future` and 786 `command_byte_limit`.

---

## 1. What landed

| Thing | Where |
|---|---|
| `RetiredEntity` + `HealthTombstones` — the session's bounded unbind record | `Runtime/Core/HealthTombstones.cs` (new) |
| `RecordTombstone()` at **both** unbind sites | `Runtime/Core/Health.cs` |
| the ring's clock, advanced from the pipeline's own tick | `Runtime/Simulation/SimulationDamageEgress.cs` |
| the third seam in `ObjectDestroyedCommitHandler` + `RetiredToleratedCount` | `Runtime/Presentation/CommittedEventHandlers.cs` |
| `GameEvents.ObjectDestroyedRetired` + its reset | `Runtime/Core/GameEvents.cs` |
| the retired kill-feed line | `Runtime/UI/HudScreen.cs` |
| the recorded **non**-change, with its derivation | `Runtime/Match/MatchDirector.cs` (§4) |
| `commit_victim_retired` code + `commit_tolerated` carrier event | `Tools/boundary/a2/{reason-codes,trace-events}.tsv` |
| 12 EditMode tests | `Assets/Tests/EditMode/Simulation/D25TombstoneToleranceTests.cs` (new) |

**Zero atoms, verified rather than asserted:** `--print-surface` is byte-identical to the frozen
v9 print (397 lines), fingerprint `647e6a6d9e040bfd` unmoved, `golden_sha256` unmoved. Both bounds
of the ring are read from EXISTING Simulation consts —
`CommittedEventProtocol.RollbackRetentionTicks` (= `SimulationProtocol.MaxRollbackTicks` = 16) and
`MaxCommittedEventsPerTick` — so nothing new is declared under `Assets/Scripts/Simulation/`.

---

## 2. What was NOT done, and why that is the ruling rather than a shortcut

**R27 §2(c) — the drain/despawn ordering — IS NOT IN THIS BUNDLE.** R27bis rules it **dormant
until D-3**, where it lands as one unit with the F17 pair. `DeathStateCommitSystem`'s stage is
untouched, and **there is no ordering test here** even though R27 §4 asks for one — R27bis
supersedes that clause. The tombstone governs `Destroy`, `TryDespawn` and session unbind alike
today.

---

## 3. The four tree-contact corrections

(i)–(iii) were annexed to R27 and confirmed by R27bis. **(iv) is new, found during
implementation:**

> **`registry.py` forbids a dot in a reason code** — it enforces `[a-z][a-z0-9_]*` on every code,
> so R27 §2(b)'s `commit.victim_retired` **cannot be registered under that spelling**. The
> registered code is **`commit_victim_retired`**, and it is the only spelling written anywhere.
> The dotted `commit.*` family satisfies neither the grammar nor the closure rule: all seven are
> unregistered handler REJECTION strings that become an exception message and latch. A code that
> cannot be registered cannot be counted, and this one exists to be counted. Recorded in the row
> itself rather than silently renamed.

Registering it also required its **carrier event** — `registry.py`'s closure rule demands every
reason code name a registered trace event with a reason field, and no `commit.*` code had one.
`commit_tolerated` is that carrier, following D-2's `command_missing` pattern.

---

## 4. THE RATCHET REFUSED A LINE OF THIS BUNDLE, AND IT WAS RIGHT

R27bis asks **both** kill-feed consumers to handle the retired path. `HudScreen` does.
**`MatchDirector` deliberately does not**, and the reason is a fact rather than a preference.

Subscribing it took `MatchDirector.cs` from **16 to 18 SIM004** findings ("Static GameEvents from
simulation") and **REGRESSED the Roslyn ratchet** — a gate a bundle may not raise, over a baseline
that is deny-listed. Rather than argue the budget, the premise was checked:

```
MatchDirector scores exactly two categories: Player (0) and BaseObject (1).
  Generator · BaseTurret · ForceField · ForceField_Large · InventoryStation
  PulseSensorMast · VehicleStation · Player          →  destroyOnDeath: 0   (ALL of them)
  Deployables · Vehicles · Drone · TargetDummy       →  destroyOnDeath: 1
```

**Every prefab in both scored categories is `destroyOnDeath: 0`** — the disabled-repairable
pattern. They stay in the world at 0 hp, never unbind, and never get a tombstone. The handler was
**unreachable dead code**, and the ratchet was refusing a line that did nothing.

It was removed, the derivation is a comment at the site, and
**`NoScoredCategoryPrefabEverRetires`** pins the premise: if a future prefab flips a Player or
BaseObject to `destroyOnDeath: 1`, that test fails and says objective credit now needs a consumer —
and that the consumer may **not** be a new static-GameEvents subscription in a simulation-classified
file (SIM004: *"raise it on the world instead"*), but a route through `MatchDirector.Core` from a
presentation-classified adapter.

---

## 5. Evidence — R27 §4 as amended

### The two mandated claims, deterministically

| Claim | Test | Result |
|---|---|---|
| **the legitimate death narrates and does NOT latch** | `ADummyDeathWhoseDrainArrivesAfterRemovalNarratesAndDoesNotLatch` · `TheCommitAdapterDoesNotLatchOnARetiredVictim` | PASS |
| **a fabricated victim STILL latches** | `AFabricatedVictimThatNeverExistedStillRaisesVictimUnresolved` · `TheCommitAdapterStillLatchesOnAFabricatedVictim` | PASS |

The second pair is asserted at **two levels** — the handler returns false with
`commit.victim_unresolved`, *and* `CommitAdapterSystem` still throws — because a future edit could
soften the adapter and leave the handler test passing.

**The tolerance is COUNTED** (`RetiredToleratedCount`, `HealthTombstones.AnsweredCount`,
`commit_tolerated`). That is the difference between a scoped tolerance and a catch: the latch rule
is untouched, and the legitimate case merely stopped being a failure.

### The boundary R27bis added

`TheRetiredVictimsFieldsComeFromTheTombstoneAndNotFromTheWire` puts a victim on `Team.Alpha` behind
a payload whose team field says `Team.Beta` — because that field is the **attacker's**. A handler
that lifted the victim's team off the wire would credit the wrong side, and candidate (a)'s
rejection would have leaked back in through the implementation.

### One test that had to be rewritten, recorded because it passed for the wrong reason first

`BothUnbindSitesWriteTheTombstone` drove `OnDisable` in EditMode and **failed** — Unity does not
deliver `OnEnable`/`OnDisable` outside play mode, so it proved nothing about the site. Split into
`TheEgressUnbindSiteWritesTheTombstone` (behavioural) and
`TheOnDisableUnbindSiteWritesTheTombstone` (a source read asserting the call exists **and precedes**
`_boundEntity = 0UL`, since a tombstone written after the identity is cleared records nothing). The
`OnDisable` site matters more: it is the path the B1 dummy actually took.

### Suites — full, unfiltered, red set by reflection

| Mode | Job | Total | Passed | Failed | Skipped |
|---|---|--:|--:|--:|--:|
| EditMode | `794fc01fad3641d982e66b43911d8bbe` | **646** | 615 | **30** | 1 |
| PlayMode | `ecd3a6bd5dd24fb5827c9a56fb62e71f` | **56** | 53 | **3** | 0 |

**+12 EditMode tests, all passing. NEW = [] · FIXED = []** against the D-2 ledger in both modes;
the EditMode red set is the same 30 names. `reddiff` REGRESSED on the same 7 inherited user-WIP
rows (jet visuals, ribbon trails, runtime statics, `Jetpack_GroundedHold_LiftsOffQuickly`) —
unchanged since D-1, **reported not blessed**.

### Gates

| Gate | Verdict |
|---|---|
| A2 | **all eight rules ZERO** |
| surface | **byte-identical**, `647e6a6d9e040bfd`, 397 lines — zero atoms |
| Roslyn ratchet | SIM004 back to **28/28**; only the same 2 inherited findings (PlayerAvatar, SkyDirector), **no third** |
| `registry.py` | exit 0 — 47 reason codes, 48 trace events |
| `tsv_lint.py` | clean |
| status drift | current |
| compile | 0 `error CS`, all assemblies |

### CORRECTION — the victim at t = 48.71 was NOT the B1 dummy

R27 and this record's §0 both say "a B1 dummy died". **`TargetDummy.prefab` is
`destroyOnDeath: 0`** — the disabled-repairable pattern — so the dummy never unbinds and never
retires. It cannot have been the victim. The trace says what was:

```
48.388  b1_shot_fired  cid 2  weapon Spinfusor        ← a PROJECTILE, lifecycle-owned, pooled
48.405  b1_shot_fired  cid 1  weapon Spinfusor
48.7126 (implied) the host latches on commit.victim_unresolved   ≈ disc flight time
48.738  b1_target_hit  damage 89.98
```

The unresolvable victim was a **spinfusor disc** — pooled content the lifecycle backend despawns
**synchronously** on impact, whose `ObjectDestroyed` then drains against a pool slot that has
already been returned. That is precisely the "lifecycle-owned entity" R27 §2(c) was written for
and R27bis deferred to D-3, and it is why §2(b)'s tombstone had to govern it in the meantime.

**Everything downstream of the diagnosis is unaffected** — the frozen-clock arithmetic, the
0.35-tick residual, the two rejection storms — because those follow from the latch, not from which
entity caused it. What changes is the repro's shape: a live proof needs a **projectile impact**,
not a dummy death.

### The B1 matrix P3 re-run

**The validator was repaired first (ruled), and the matrix COLLECTED RUNS FOR THE FIRST TIME
SINCE v2.** `b1-latency-matrix.sh` and `analyze-b1.py` now assert (1) the three traces agree with
each other, then (2) that one version equals the build's `SimulationProtocol.Version`, read from
the source const with a `--protocol-version` / `TARSIEGE_PROTOCOL_VERSION` override. **Ordering is
load-bearing**: an equals-the-build check placed first fires on the first differing trace and makes
the agreement check unreachable — a second dead check, which is the defect being repaired. Both
planted fixtures are red, the control is green, and **`:207` is byte-identical** (`diff`-proven).

**P3 IS STILL NOT OBTAINABLE, and now for an older reason.** The counted conditions never launched:
`calibration_valid` requires three calibration runs **and** `all(basic_pass)`, and `basic_pass` is
false on scenario-integrity violation **`client_2_hit_without_shot`** — 8 of 48 hits carry a `seq`
absent from the shot set, at a consistent +21-tick offset. **It reproduces identically in the v8
D-1 evidence** (5 of 25), so it predates D-2.5 and is **reported, not fixed**.

**Live before/after, `Artifacts/d-2-5-b1-debug/runs/clean-20-01`, 56.4 s, two clients:**

```
                        v8 (d-1-b1-switch)        v9 + D-2.5 (this run)
spinfusor shots fired   12                        16
latched fatal           YES, permanent at 48.71   NO
exceptions, 3 logs      919                       0
last accepted -> end    7.5 s of dead tick        0.04 s
command_future          456                       0
command_byte_limit      786                       0
```

**`commit_tolerated` is 0 in all three runs, and that is stated rather than glossed.** Sixteen
spinfusor impacts — more than the twelve that latched v8 — produced neither a latch nor a
tombstone answer, so in these runs the projectiles resolved through the first seam. The absence of
the failure is strong, but it is **not** the `commit_tolerated > 0` proof: the tolerance path is
proven deterministically (§5) and **not yet live**. Reproducing it live needs the narrower race the
v8 run happened to hit.

---

## 6. What D-2.5 deliberately did NOT do

- **No ordering change.** R27bis: §2(c) is dormant until D-3.
- **No loosening of the dirty-log gate.** R27bis riding instruction.
- **No registration of the other six `commit.*` strings.** They still latch; changing that is not
  this hotfix's to do and would change what they mean.
- **No protocol atom, no version spend, no golden movement.**
- **No fix for the inherited red rows.** Another lane's work.

---

## 7. `client_2_hit_without_shot` DIAGNOSED AND FIXED; THE MATRIX RAN; P3 REFUTES `FutureTicks = 8`

Landed 2026-08-07 against `3371526`, editor lease `claude-fable-multiplayer`. **Zero C# changed,
zero protocol atoms, no rebuild** — the matrix ran on the SAME binary the §5 evidence used,
`executable_sha256 72a5077526c9195b393bf42feee6f00a12552ba6bc645d52ff53a753b616428e`.

### 7.1 The diagnosis, from the traces before the code

Every orphan in every archive is a **Spinfusor** round, damage 89.98, at a **constant +21 ticks**
(0.35 s — the 30 m disc flight). Every Chaingun hit (11.00) carries its shot's sequence exactly.
The archives date the defect precisely:

| archive | weapons in the combat phase | orphans |
|---|---|--:|
| `multiplayer-b1-final-*`, `-r3`, `-r6`, `-r7` (pre-D-1) | Chaingun ×244, no projectile | **0** |
| `d-1-b1-switch/runs/clean-20-01` (v8) | Spinfusor 12 + Chaingun 40 | 5 of 25 |
| `d-2-5-b1-matrix`, `d-2-5-b1-debug` (v9) | Spinfusor 16 + Chaingun 80 | 8 of 48 |

**The site is `B1ScenarioCoordinator`'s D-1 weapon-switch walk** (`B1ScenarioCoordinator.cs:207-218`:
slot `1 + ((elapsed - CourseEndSeconds) / 4) % 3`, so the combat phase now cycles
Chaingun → **Spinfusor** → RepairTool). The scenario gained a delayed-impact weapon; nothing about
sequences changed.

**Both events stamp the same field at different instants.**
`NetworkPlayerOwnership.OnAuthoritativeWeaponFired` writes `_lastServerCommandSequence` onto
`b1_shot_fired` at the fire call (`:1035`); `ConfirmAuthoritativeHitForEvidence` writes the SAME
field onto `b1_target_hit` when the damage resolves (`:850`). For hitscan those instants are one
tick apart and the sequences are equal — the trace even records the hit ~0.2 ms BEFORE the shot,
because damage is applied inside `Fire` and the fired-event is raised after it. For a projectile
the impact is a flight later and the shooter's command stream has moved on by exactly the flight.
`hit.seq in {shot.seq}` was therefore never testing "no hit without a shot"; it was testing "no
hit without a **simultaneous** shot", which is true by construction for hitscan and false for
every projectile ever fired.

### 7.2 The fix is validator-side, and it is not a loosening

**`seq` IS NOT REDEFINED.** Its confirm-time meaning is what `hit_confirm_latency_ms` measures — it
joins `hit_confirmed.seq` against the client's own `command_sent` — so re-stamping it with a launch
sequence would fold disc flight time into a network-latency number. One field, two consumers; the
consumer that was wrong about it is the integrity check.

`Tools/analyze-b1.py` gains `unexplained_hits()`: **an injective map hit → shot** where either
`hit.seq == shot.seq` (instant resolution, no time ordering imposed — the measured hit-before-shot
ordering is pinned by a test) or `shot.seq < hit.seq and shot.t <= hit.t` (a delayed impact,
strictly later than its launch in both the command stream and wall time). Exact matches are
consumed first, then delayed ones FIFO. **No window, no tolerance constant, no per-weapon table** —
there is nothing in it that can be widened to admit a hit.

**Emission-side alternatives were rejected on evidence, not taste.** `Projectile`'s
`launchSequence` is `PackController._projectileSequence`, a per-owner projectile counter — a THIRD
id space, not comparable to a command sequence — and `DamageInfo.source` is the owner GameObject,
carrying nothing about which shot. Threading a command sequence to the impact means a new field on
`ProjectileState` (golden-vectored, an atom) or on the shipping `DamageInfo`, to serve the harness.
R27 §2(a)'s reasoning applies: don't push attribution data into a lower layer to spare a consumer
from being fixed.

### 7.3 Planted red, both directions

| | legit hitscan | legit projectile (+21) | fabricated hit |
|---|---|---|---|
| **pre-repair predicate** | clean | `client_1` + `client_2_hit_without_shot` | `client_1` + `client_2_hit_without_shot` |
| **repaired predicate** | clean | clean | **`client_2_hit_without_shot` only** |

The old predicate cannot tell a legitimate projectile run from a fabricated hit — it flags both, and
it flags the innocent client too. Eleven fixtures in `Tools/test-analyze-b1.py`
(`HitAttributionTests`, 17/17 green; **10 error against the pre-repair module**): a hit from a
client that never fired, surplus hits, a hit before any shot, **a hit below every unconsumed shot's
sequence in a run with shots to spare** (the strength the exact-match arm bought, kept), a
non-integer hit sequence, and a malformed shot that must not become a wildcard.

**Archive regression sweep, all 41 loadable archived runs: exactly 4 verdicts changed** — the four
projectile-era runs, `client_N_hit_without_shot` cleared — and **nothing was added anywhere**. The
v8 D-1 run keeps its two unrelated `phase_3_count` violations (it latched and never reached phase
3), which is how a blanket clear would have shown itself.

Two fixtures in the pre-existing `scenario_integrity` tests gained a `t` field. That is not
cosmetic: `load_trace` already requires `t` on every event, so a fixture without one described a
trace that cannot exist.

### 7.4 The matrix — `Artifacts/d-2-5-b1-matrix-full/`

**`calibration_valid = true`, and the counted conditions launched for the first time since v2.**

| | |
|---|--:|
| runs analysed (3 calibration + 22 counted) | **25** |
| **scenario-integrity violations, all runs** | **NONE** |
| `basic_pass` | 24 / 25 |
| latched fatals | **0** |
| dirty application logs (the `:207` gate) | **0** — and the gate is **byte-identical**; it was proven live before the run (planted-dirty fires, clean passes, the v8 latched logs still fire) |
| tick overruns | 5, all in `clean-20-01` |

**The run that did not finish, and it is a finding rather than a flake.** The matrix aborted at
`impaired-150-02` on *"two-client server evidence missing"*. Both clients connected, ran and
completed; the clause that failed is `command_accepted cid==2 and phase==1`, because **client 2
took 12,342 `command_stale` rejections and 49 accepted commands in the whole run** — it was shut
out of the authoritative simulation. `impaired-150-01` shows the same shape from the other side
(6,587 `command_stale` on client 1). `impaired-150` therefore has 1 of 3 repetitions, and the
reason is the defect the condition exists to find.

### 7.5 Prereg P3 — measured across the matrix, and the shipped window is REFUTED

**First, a methodological correction the prereg needs.** P3 says *"`FutureTicks` is set from p99 of
the observed positive `delta`"* — of ACCEPTED commands. That population is **right-censored at
`FutureTicks` itself**: a command beyond the window is rejected as `command_future` and never
appears among the accepted. Measured that way the answer is circular, and it looks reassuring:

| condition | calib | clean-20 | imp-20 | clean-50 | imp-50 | clean-100 | imp-100 | clean-150 | imp-150 |
|---|--:|--:|--:|--:|--:|--:|--:|--:|--:|
| **accepted-only p99 (censored)** | 7 | 8 | 8 | 7 | 8 | 8 | 8 | 8 | 8 |

Every value pinned at or below the window. The uncensored population is *accepted + the
`command_future`-rejected tail*, which carries the same `delta` field D-2 put on both events:

| condition | n | p50 | p95 | **p99** | max | `command_future` | `command_stale` |
|---|--:|--:|--:|--:|--:|--:|--:|
| calibration-0 | 19 420 | 5 | 6 | **7** | 7 | 0 | 0 |
| clean-20 | 29 724 | 8 | 12 | **25** | **50** | 12 166 | 6 |
| impaired-20 | 19 433 | 5 | 8 | **8** | 9 | 2 | 0 |
| clean-50 | 19 424 | 4 | 7 | **7** | 7 | 0 | 0 |
| impaired-50 | 19 538 | 5 | 8 | **8** | 9 | 103 | 0 |
| clean-100 | 22 200 | 5 | 9 | **9** | 9 | 2 720 | 0 |
| impaired-100 | 20 410 | 5 | 8 | **9** | 10 | 931 | 0 |
| clean-150 | 26 315 | 8 | 10 | **10** | 10 | 6 820 | 0 |
| impaired-150 | 6 018 | 7 | 9 | **10** | 10 | 977 | 6 587 |
| **ALL (latch-free)** | **182 482** | 6 | 9 | **12** | **50** | 23 719 | 6 593 |

**`FutureTicks = 8` is exceeded in seven of the eight counted conditions.** D-2's finding —
p99 = 6, *"two ticks of margin"* — is reproduced here only on the clean 0 ms link
(calibration p99 = 7) and at clean-50. §7 of `BUNDLE_RECORD.md` said the impaired and lossy
conditions still owed their half of the distribution; **this is that half, and it does not
agree with the clean half.** Per §4bis P3 the number is RECORDED, not landed: re-tuning
`FutureTicks` costs zero atoms and belongs to the bundle that argues for it, with the estimator
ON/OFF comparison the prereg also asks for and this run does not provide.

`clean-20-01` is the outlier of the set (max delta 50, 12 166 `command_future`, 4 613 accepted
against ~6 480 elsewhere, the only 5 tick overruns, and the only failed course completion). It was
the first counted run launched immediately after the calibration analyzer; local contention is the
obvious hypothesis and it is NOT established. Its condition row is quoted with that caveat.

The negative tail is real too: `impaired-150` delivers commands **13–21 ticks late**
(`command_stale` delta −21…−13), which at 150 ms RTT is the delay itself.

### 7.6 `commit_tolerated` — the count is 0, and the count is not evidence

**Zero in all 25 runs — and it would be zero however many tolerances fired, because nothing in
`Assets/**` emits the event.** `grep -rn "commit_tolerated" Assets --include=*.cs` returns nothing.
The row exists in `Tools/boundary/a2/trace-events.tsv:76` and `commit_victim_retired` names it as
its carrier in `reason-codes.tsv:64`, but the tolerance is counted only in-process
(`ObjectDestroyedCommitHandler.RetiredToleratedCount`) and never written to the trace.

§5's own sentence — *"a tolerance nobody can count is indistinguishable from a catch"* — is
therefore not yet satisfied **in a trace**. §5's deterministic proof stands untouched; what is
missing is the live counter. Registering a carrier and never emitting it is the same defect class
as the `protocol_version == 1` pin this bundle already repaired: a check-shaped thing that cannot
report. **Reported, not fixed** — emitting it is a C# change and a rebuild, and this pass changed
no C# by design.

### 7.7 Three further blockers, characterized and NOT fixed

`overall_pass` is false, and after 7.2 not one of the reasons is scenario integrity:

| # | Gate that fails | Measured cause |
|---|---|---|
| 1 | `input_motion_latency` — **all 8 conditions**, `input_motion_latency_p95_ms` **null everywhere** | D-1's `ReportIngressCode` rewrite (`4d84663`) dropped `move_x`/`move_y` from `command_accepted`. The analyzer's `first_input` can never resolve, so `evaluated` is false for every condition and the P3 table has no input-latency column. |
| 2 | `scheduled_fire_acceptance` — all 8, `accepted_windows` **0** everywhere | The same rewrite dropped `fire` (and `space`, `ski`, `x`, `y`, `z`). `command_accepted` went from 14 fields to 6. |
| 3 | `stationary_target_hits` — 7 of 8 | **Client 1 lands 0 hits from 48 shots in every calibration run** while client 2 lands 48 of 48, with identical setup coordinates, identical aim override and 0 spread. At v8 client 1's Chaingun still hit (20 of 26) and only its Spinfusor missed. Undiagnosed. The cheapest next probe: whether `Static Dummy 1` is dead-latched before `BindTargets` runs — C5 made death a latch, and `BindTargets`'s `SetHealth(100000)` may not clear it. |

1 and 2 are one edit (the `report` callback carries the code, sequence and delta but not the
command) and they are a trace-schema regression, not a protocol one. Both are **reported, not fixed**:
they need C# and a rebuild, and 3 is not diagnosed. Fixing them drive-by would also have changed the
binary under measurement mid-evidence.

### 7.8 What this pass deliberately did NOT do

- **No C# change, no rebuild, no atom.** Surface untouched at `647e6a6d9e040bfd`; nothing under
  `Assets/Scripts/Simulation/` was opened, so the staged-v9 atom list still matches the tree.
- **No loosening of `b1-latency-matrix.sh:207`.** Byte-identical, and proven to still fire.
- **No re-tune of `FutureTicks`.** §4bis P3 — measured here, argued elsewhere.
- **No fix for blockers 1–3**, and no fix for the `commit_tolerated` emission gap.
- **No second full matrix substituted for the first.** The 25-run set above is the primary
  artifact; a repeat run is a reproducibility check, not a replacement.

### 7.9 The repeat matrix — `Artifacts/d-2-5-b1-matrix-full-r2/`

An independent second matrix, same binary, run because attempt 1 stopped one condition short and
because a single matrix cannot separate a reproducible defect from local contention.

**What reproduced.** `calibration_valid` **true**; **zero** integrity violations across all 24 runs;
**zero** latched fatals; **zero** dirty logs; `basic_pass` **24/24**; **zero** tick overruns. And the
abort: **`impaired-150` failed again**, at repetition 1 this time, on the same clause — and worse,
with **both** clients shut out (client 1: 37 accepted against **12 737 `command_stale`**; client 2:
384 against **11 018**). Two independent matrices, two aborts, one condition. `impaired-150`
(75 ms delay + 15 ms jitter + 2 % loss) is a reproducible client shutout, not a flake, and it is
where D-3 should look first.

**What did NOT reproduce, and the record is corrected accordingly.** `clean-20-01`'s extreme tail
(max delta 50, 12 166 `command_future`, 5 tick overruns) has **no counterpart in r2** — r2's
clean-20 is p99 8, max 8, zero `command_future`, zero overruns. §7.5's contention caveat is
therefore **upheld: that one run is not evidence about the window** and its condition row should be
read as such.

**P3 across r2**, same uncensored population (accepted + `command_future`-rejected):

| condition | calib | clean-20 | imp-20 | clean-50 | imp-50 | clean-100 | imp-100 | clean-150 | imp-150 |
|---|--:|--:|--:|--:|--:|--:|--:|--:|--:|
| p99 | 7 | 8 | 8 | 7 | 7 | 9 | 10 | 7 | — |
| max | 7 | 8 | 8 | 8 | 8 | 9 | 11 | 8 | — |
| `command_future` | 0 | 0 | 0 | 0 | 0 | 949 | 2 745 | 0 | — |

**The refutation survives the correction and is narrower than r1 alone suggested.** Across both
matrices `FutureTicks = 8` is met or exceeded in most conditions and is *breached outright* under
100 ms impairment in both (r1 p99 9 / max 10; r2 p99 10 / max 11, 2 745 refusals), so D-2's
*"two ticks of margin"* is a clean-link property and not a matrix property. The double-digit
excursions are real; the fifty-tick one is not.

---

## 8. THE LANE FIX (attempt 3, authorized) AND THE B2-2 EXPERIMENT

Landed 2026-08-07 against `056c0af`, editor lease `claude-fable-multiplayer`. Surface
`647e6a6d9e040bfd`, 397 lines — **zero atoms**.

### 8.1 Client 1's 0/48 is FIXED: `0/48 → 47/48`, and `stationary_target_hits` is green

The fix is **deferred verification**, because attempts 1 and 2 proved that no check taken before
the body settles can be trusted: between the teleport and the first shot the muzzle moves
−0.46 m in Y **and +0.22/+0.25 m in X/Z**, and it is the lateral drift that brings `Wall_7`'s edge
into the lane.

**Settled is asserted, not waited out** — a frame-count guess is the same class of error as the
height guess. `AdvanceLaneVerification` requires the motor's own velocity under 0.05 m/s **and**
under 2 mm of movement since the previous frame, for 3 consecutive frames: a body sliding at
constant speed passes the first alone, a body at the top of a bounce passes the second alone.
It runs every frame, not on the 0.25 s discovery beat, because every unverified frame is a frame
the shooter may be firing down an unproven lane. `b1_combat_setup` is emitted **only after the
lane is confirmed**, so the record says where the shooter actually stood and stays exactly one per
client (the integrity check counts it).

**Live, `Artifacts/d25c-lane/runs/clean-20-01`:**

```
t=35.52  ci1  clear=false  first=Wall_7          d=10.81   ← seen from the SETTLED pose
t=35.63  ci1  clear=false  first=Wall_7          d=10.23   ← re-placed, bearing 30° also unusable
t=35.77  ci1  clear=TRUE   first=Static Dummy 1  d=29.33   ← bearing 60°, lane confirmed
b1_combat_setup ci1 standoff_yaw=60.0            (ci2 keeps standoff_yaw=0.0, unmoved)
```

| | before | after |
|---|--:|--:|
| client 1 shots / hits | 48 / **0** | 48 / **47** |
| client 2 shots / hits | 48 / 48 | 48 / 48 |
| `stationary_target_hits` | **FAIL** (0.5) | **PASS** (0.98958) |

**All nine analyzer gates pass on this run**, `evaluated: true`, scenario integrity clean, and
`commit_tolerated` = 1. The single missed round is the shot fired during the ~0.25 s the lane was
still being verified; it is reported rather than excluded.

The search is bearing-based (12 × 30°, original −Z **first**) rather than a corrected offset for
Dummy 1: hard-coding would fit today's scene and rot the next time the forge moves a wall.
`combat_lane_blocked` still fails the run loudly if no bearing is clear.

### 8.2 B2-2 — the experiment RAN. Verdict: `primary_supported`, and **the quantum is ZERO**

Artifacts: **`Artifacts/b2-2-run1/grid.json`**, **`Artifacts/b2-2-run2/grid.json`**
(fixture path `Artifacts/multiplayer-b2-attachment-20260807/grid.json`, copied per run because the
date-keyed path would otherwise overwrite). Schema `tarsiege.b2.attachment-grid.v1`, commit
`056c0af7`, Unity `6000.5.3f1`. **9 of 9 tests, zero failed** — the count asserted, not assumed.

**Three modernization defects had to be fixed before it would run, and none is a gate relaxation:**

1. the package did not compile — `GroundProbe.SampleGroundAt` is a 6-arg injected-capability call
   now (`OfflineWorldQuery` bound, `SimQueryHit`, caller-owned buffer), not the old 4-arg static;
2. the geometry gate dereferenced `_probe.World` while building no player — it gets its own
   `OfflineWorldQuery`;
3. **`BuildCourse` never synced physics.** The gate PASSED in isolation and FAILED after the sweep
   with *"no collider under z = −290.0"* — which reads as a hole in the course and is not one.
   `Physics.SyncTransforms()` now runs inside `BuildCourse`, so no caller can forget it.

**The pre-registered gates, in the order §7 says to read them:**

| | | |
|---|--:|---|
| `tape.ballistic_detaches` | **2** (≥ 1) | the crest fires the branch under test — the sweep is not measuring a branch that never executed |
| `replica_fidelity` | **1.0** | perfect, against a 0.90 floor — **`instrument_inadequate_replica_fidelity` is NOT this run's answer**, the open-loop half is measuring `PlayerMotor`'s branch |
| `flip_causes_at_target_epsilon` | ballistic 0, jetting 0, grounded 0, no_ground 0 | there are no ε-induced flips to attribute |

**The cells — 150 of them, 5 ε × 6 q × 5 h — are uniformly zero:**

| ε | max attached_flip_count | max_position_delta_m | ticks_to_2 m | disagreements | bin-edge hazard | baseline mutations |
|--:|--:|--:|--:|--:|--:|--:|
| 1e-6 | 0 | 0.000004 | never | 0 | 0 | 0 |
| 1e-5 | 0 | 0.000011 | never | 0 | 0 | 0 |
| 1e-4 | 0 | 0.000103 | never | 0 | 0 | 0 |
| **1e-3** | **0** | **0.001003** | never | 0 | 0 | 0 |
| 1e-2 | 0 | 0.010002 | never | 0 | 0 | 0 |

**READ THE VERDICT WITH ITS QUANTUM, NOT WITHOUT IT.** `recommendation.verdict` is
`primary_supported` — but `quantum = 0`, `hysteresis = 0`, `band_width_m = 0`. The objective is
`min(quantum/2 + hysteresis)` and the identity candidate is admissible, so the winner is *no
quantization at all*. This is README §7 item 4's first bullet, the outcome it calls **"the cheapest
possible answer for D-3"**: the attachment branch is already robust across four decades of ε, the
two runs never separate further than the perturbation itself (1.0003 × ε), and 2 m is never
approached.

**D-3's consequence, stated plainly so nobody builds a no-op:** the attachment mitigation is
**not needed**, and D-3 should skip it with this measurement behind the decision rather than apply
a quantum of 0 to `SimulationConfig`. It also does **not** block D-3's tuning — the blocking
outcome would have been `instrument_inadequate_replica_fidelity`, and fidelity came back 1.0.

**Repeatability — two runs, same decision, and stronger than required:** every substantive field is
**byte-identical** across the two artifacts; `utc_date` is the only key that differs
(`17:11:07Z` vs `17:12:18Z`). `cells`, `tape`, `replica_fidelity`, `flip_causes` and
`recommendation` all compare equal.

**Floors did not move.** `ReplicaFidelityFloor` 0.90, hard floor 0.50, `TargetEpsilonMetres` 1e-3,
`CoherenceRadiusMetres` 0.25, `HardCorrectionMetres` 2.0 — as pre-registered in §11.5 of the
package README before the run, and emitted verbatim into `grid.json.preregistration`.

### 8.3 Gates

| Gate | Verdict |
|---|---|
| surface | **`647e6a6d9e040bfd`, 397 lines — zero atoms** |
| A2 | **all eight ZERO**, and A2-008 run against a real evidence log (not SKIP) |
| Roslyn ratchet | same 2 inherited findings (PlayerAvatar, SkyDirector), **no third** |
| EditMode | 652 / 621 / **30** — unchanged |
| PlayMode | **65** / 62 / 3 — +9 B2-2 tests, all passing; `MovementTests`, `ArmorTierTests`, `FixedStepEquivalenceTests`, `AttachmentDeterminismTests` unmoved |
| reddiff | REGRESSED on the **same 7 inherited user-WIP rows** — unchanged since D-1, reported never blessed |
| registry / tsv lint / status drift | 47 codes, 49 events, clean, current |
