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
