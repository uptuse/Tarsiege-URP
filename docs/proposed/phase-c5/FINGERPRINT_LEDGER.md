# C5 — A2-006 fingerprint ledger

**Why this file exists.** Frontier ruling **R17** ratifies a deferral: A2-006 becomes
*designed-non-zero* for the length of the C5 bundle, with ONE staged v6 ritual at the end.
Per-milestone bumps are rejected — `protocol-history.tsv` is append-only, so every
intermediate row would be permanent (MIGRATION_PLAN `PROTOCOL_AND_CONTENT_VERSIONS.md` §0).

A deferral is a hole in a gate. **This ledger is the thing that stops a real regression
walking through it.** Every C5 milestone appends one entry; each entry names the
fingerprint after the milestone, the surface lines that moved, and the plan section that
licenses each one.

> **One unexplained line = STOP.** Not "investigate later". A surface atom nobody predicted
> is either an unplanned protocol change or someone else's edit riding the deferral, and
> both are worth a halt. The whole point of a pre-declared atom list is that the diff can
> be checked against an expectation rather than eyeballed for plausibility.

## Rules

1. **Append only.** Never edit an earlier entry; a correction is a new entry saying so.
2. Every entry carries: milestone, commit, `--print-fingerprint` value, the
   `--print-surface` diff vs the previous entry, and a licensing citation per added line.
3. **The other seven rules stay ZERO throughout.** The deferral covers A2-006 and nothing
   else. A2-001…005, 007, 008 going non-zero is a normal stop, deferral or no deferral.
4. **The deferral never licenses a golden or history edit.** `Tools/boundary/a2/golden/**`
   and `protocol-history.tsv` stay untouched until the v6 ritual, which is a staged
   self-refusing apply script under the operator's hand (v5 precedent:
   `Tools/session/apply-v5-history.sh`).
5. Every proposal in this directory **ends with its pre-declared atom list**. Those lists
   are what an entry is checked against. A proposal with no atom list is not ready to land.
6. **An entry may legitimately be EMPTY — and an empty entry carries MORE evidence, not
   less.** See the expected-empty format below. Ruling **R22** establishes that the surface
   is wire/schema-scoped: behaviour that both peers must agree on but that shares no NUMBER
   between them is pinned by tests, not by the fingerprint. An empty diff is then correct
   and must say so *in advance*, with its substitute evidence attached.

## How to produce an entry

```sh
RG=Tools/session/rg-shim.sh Tools/check-simulation-boundary.sh --print-fingerprint
RG=Tools/session/rg-shim.sh Tools/check-simulation-boundary.sh --print-surface > /tmp/surface.now
diff /tmp/surface.prev /tmp/surface.now        # paste the diff into the entry
```

---

## Entry 0 — baseline, before any C5 code (2026-08-06)

| | |
|---|---|
| Milestone | none — the state the deferral opens from |
| Commit | `951fec9` |
| `SimulationProtocol.Version` | **5** (frozen, `protocol-history.tsv` row 5) |
| `surface_fingerprint` | **`8f8bd817ce0cd718`** |
| `golden_sha256` | `29e73d5afc344cec30a24b103c93088abe226e1ecd45affb9a0d9d00c3068643` |
| A2 rules | **all eight ZERO** |
| Surface diff | — (this is the origin) |

Sibling gates at entry 0, so a later failure cannot be blamed on inherited dirt:

- `Tools/boundary/boundary check` — 2 findings above baseline, both pre-existing user WIP
  (`PlayerAvatar.cs` `Time.time`, `SkyDirector.cs` `Time.time`). C5 must not add a third.
- `python3 Tools/evidence/registry.py` — **exit 0**. The message-4 bandwidth row was swept
  at `cf6d9c4`; the window opens clean (ruling R21, corrected).
- EditMode 482 / 451 / 30 / 1 and PlayMode 54 / 51 / 3, both the inherited red set.

**The number to watch.** A single new `const` in `Assets/Scripts/Simulation/` moves the
fingerprint: measured this stretch, `8f8bd817ce0cd718` → `d807ecfd0f949d54` for one added
constant, and back to `8f8bd817ce0cd718` on deletion. There is no such thing as a C5 helper
the gate cannot see, which is why the deferral was needed and why this ledger is its price.

---

## The complete expected-atom budget for the bundle

Every proposal in this directory ends with its own pre-declared list. Collected here so a
reviewer can see the WHOLE deferral's cost at once, and so the sum of the ledger's entries
can be checked against it at the v6 ritual.

| Milestone (plan §6) | Proposal | Expected atoms |
|---|---|---:|
| 0 | `LAYOUT_CLAUSE_WIDENING.md` | every instance field of 6 landed state structs — large, additive, **pure coverage: no struct content changes** |
| 1a | `simulation/HealthState.cs.proposed` | **2 consts + 5 layout lines** — schema 1→2, ByteSize 11→27, and the struct's WHOLE field list entering the clause: 2 new fields (CHANGE) + 3 landed fields (COVERAGE). [C3 amended 2026-08-06 — "2 layout lines" was impossible; see entry 2] |
| 1b | `simulation/DeathCommitment.cs.proposed` | **0** — checkable against an EMPTY diff |
| 1c | `simulation/ProjectileEventIdentity.cs.proposed` | **3** (`LowMask`, `ProjectileSalt=4`, `RequestSalt=5`) [C4] |
| 1d | ~~`ReplaySuppression`~~ | **0** — cancelled |
| 2 | `ISIMWORLDQUERY_OVERLAP.md` + the shared conformance suite | **0, BY DESIGN (R22)** — expected-empty entry with completeness proof + nonzero substitute pinning evidence; see that file §8 |
| 3 | `simulation/DamageResolution.cs.proposed` | **1** (`SplashTargetSet.DefaultCapacity`) |
| 4 | `Health` split + `Destroy` deleted + adapter registration | **0, pre-declared** [C8] — Runtime edits only; `Assets/Scripts/Runtime/**` is outside the surface. Expected-empty entry format. |
| 5 | `simulation/ProjectileState.cs.proposed` + `ProjectileCollectionState` | **5 + 13 layout lines** for `ProjectileState` (needs milestone 0 first), plus whatever `PROJECTILE_COLLECTION_CAPTURE.md` declares [C7] |
| 6 | `HitscanWeaponDef`, `BeamWeaponDef` — tie-break + `RngStream` | **0, pre-declared** [C8] — Runtime edits only. **The v6 history row must record the RNG STREAM REASSIGNMENT**: which stream a decision draws from changes, the algorithm does not, and `DeterministicRng.AlgorithmVersion` therefore stays 1 — so the fingerprint cannot show it and the history note is the only place a reader learns it. |
| 7 | the two recorded decisions (F1 `destroyOnDeath`, F17) | **0, pre-declared** [C8] — decisions recorded in the PR, no code. |

Roughly **eleven constant lines and two struct layouts** for the whole bundle, with
milestones 2, 4, 6 and 7 pre-declared expected-EMPTY. That is small enough that a twelfth
is worth stopping for, which is the property the ledger is trying to preserve.

**Read the layout counts as WHOLE-STRUCT.** Entry 2 is the precedent: a struct joining the
clause exposes every field it has, not only the fields the milestone changed. Budget a
struct's full field count, and license the untouched ones as coverage with a field-by-field
proof against the previous commit.

---

## Entry 1 — milestone 0: layout-clause widening (2026-08-06)

| | |
|---|---|
| Milestone | plan §6 step 0 — R19 / review condition, `LAYOUT_CLAUSE_WIDENING.md` |
| Commit | (uncommitted; tree at `989cc19` + this stretch) |
| `surface_fingerprint` | **`8f8bd817ce0cd718`** — IDENTICAL to entry 0, **EXPECTED-EMPTY BY DESIGN** |
| Licensed by | `LAYOUT_CLAUSE_WIDENING.md` + R19; expected-empty format per R22 |
| A2-006 findings | **0** — the deferral is declared but has not yet been spent |
| Other seven rules | ZERO |
| `golden_sha256` | `29e73d5afc344cec30a24b103c93088abe226e1ecd45affb9a0d9d00c3068643` — unchanged, no golden was touched |

### Surface diff vs entry 0

(empty — as pre-declared)

### Why empty is correct here

The widening changed the MECHANISM, not the governed set. `config.tsv`'s three
single-valued `movement_*` keys became a repeatable `state_struct` table, and the initial
table has exactly one row — `PlayerMovementState`, the one struct those keys named. The
checker now iterates rows for layout emission, packed-size arithmetic and
golden-per-struct; with one row it iterates once and emits the identical bytes.

**The six other landed state structs deliberately did NOT get rows.** Giving them rows
would fire the new golden-per-struct rule for six structs that have no golden vectors,
and appending goldens mid-bundle is forbidden. Each joins the table **in the milestone
that changes it**, together with its golden row at the v6 ritual — `HealthState` at 1a,
`PackControllerState` at 5, `ProjectileState` at 5. This is a correction to
`LAYOUT_CLAUSE_WIDENING.md` §"The change", which listed all seven rows at once; the
document has been amended.

### Compile-break completeness proof

Not applicable — no interface changed. The equivalent completeness evidence is the
config-key migration: `grep -c 'movement_' Tools/boundary/a2/config.tsv` returns 0 outside
comments, and `grep -n 'MOVEMENT_' Tools/check-simulation-boundary.sh` returns nothing.
Both old names are gone; nothing reads a key that no longer exists.

### Substitute pinning evidence (nonzero)

`--self-test`: **45 exact-code cases, 0 failed** (was 41) and **38 assertions, 0 failed**.
Four new fixtures, each **proven RED before the implementation was trusted**:

| Fixture | Planted | Observed before the fix | After |
|---|---|---|---|
| `rule-6p-state-struct-size-disagreement` | a field added to `DemoHealthState`, `ByteSize` untouched | exit 1 — *"DemoHealthState packs to 20 bytes but DemoHealthStateCodec.ByteSize is 12 — a field moved without the codec"* | PASS, fires `[A2-006]` |
| `rule-6q-state-struct-golden-missing` | the struct's golden row deleted | exit 1 — *"DemoHealthState is a governed state struct with no golden vector row"* | PASS, fires `[A2-006]` |
| `rule-6r-state-struct-field-reordered` | two fields swapped, size identical | exit 1 — surface fingerprint moved `93aa8e3e…` → `309f7273…` | PASS, fires `[A2-006]` |
| `unable-13-state-struct-row-malformed` | a two-column `state_struct` row | exit **2**, *"RULE COULD NOT RUN: a state_struct row is malformed…"*, and `--print-surface` exit 2 | PASS, could not run, surface refused |

`rule-6r` is the one that proves the new capability rather than the old: it plants its
violation in `DemoHealthState`, a **second** governed struct added to the `valid/` fixture
for exactly this purpose. With one governed struct the fixture would only have re-proved
what the pre-widening gate already caught.

One real bug was caught by these fixtures during implementation and is worth recording:
the malformed-row test used `awk '$1=="MALFORMED" { exit 0 } END { exit 1 }'`, and awk's
`exit` runs `END`, whose own `exit` overrides the status — so the test was silently always
false. `unable-13` failed, which is why it is known.

### Collateral, and why it is honest

Adding `DemoHealthState` to `valid/` moved the FIXTURE's own surface, so the fixture's
`protocol-history.tsv` was restated at the same unshipped version (`7e573ea3…` →
`93aa8e3e…`) and `rule-6m`'s overlay was regenerated the same way. That is the
`rule-6m` pattern the fixture tree already documents — the surface grew a section, nothing
the fixture calls a protocol moved. **No file under `Tools/boundary/a2/golden/` or the
repo's own `protocol-history.tsv` was touched.**

### Armed tripwire

The next entry (milestone 1a, `HealthState`) must show **exactly four lines**: two changed
consts and two new layout lines — and the layout lines only appear because that milestone
adds `HealthState`'s `state_struct` row. If they do not appear, the row was forgotten and
the two new fields are invisible to the fingerprint; if anything else appears, R17's STOP
fires.

---

## Entry 2 — milestone 1a: HealthState v2 (2026-08-06)

| | |
|---|---|
| Milestone | plan §6 step 1a — `simulation/HealthState.cs.proposed`, F21 merge per R18 |
| Commit | (uncommitted; tree at `e06f8cf` + this stretch) |
| `surface_fingerprint` | **`8f8bd817ce0cd718` → `00c854f75fb20d4c`** |
| Licensed by | `simulation/HealthState.cs.proposed` § atoms, **as amended** (below) |
| A2-006 findings | **2 — both designed, see below** |
| Other seven rules | ZERO |
| `golden_sha256` | `29e73d5a…3068643` — UNCHANGED. No golden and no history row was touched. |

### Surface diff vs entry 1 — SEVEN lines

```
~ const HealthState.CurrentSchemaVersion=1
  const HealthState.CurrentSchemaVersion=2
~ const HealthStateCodec.ByteSize=SimStateBytes.HeaderSize + 4 + 1 + 4
  const HealthStateCodec.ByteSize=SimStateBytes.HeaderSize + 4 + 1 + 4 + 8 + 8
+ field HealthState[1] SimFieldClass.SimState  float Current
+ field HealthState[2] SimFieldClass.SimState  byte  Team
+ field HealthState[3] SimFieldClass.SimConfig float MaxHealthAtCapture
+ field HealthState[4] SimFieldClass.SimState  ulong DeathTick
+ field HealthState[5] SimFieldClass.SimState  ulong DespawnCommitTick
```

### Licence, line by line

| Line | Kind | Licence |
|---|---|---|
| `CurrentSchemaVersion` 1→2 | **CHANGE** | pre-declared; the layout moved, so the schema must |
| `ByteSize` 11→27 | **CHANGE** | pre-declared; header 2 + 4 + 1 + 4 + 8 + 8 |
| `[4] DeathTick` | **CHANGE** (new field) | pre-declared; the C5 death latch |
| `[5] DespawnCommitTick` | **CHANGE** (new field) | pre-declared; the authority-only commit |
| `[1] Current` | **COVERAGE** | landed C3 field, unchanged — enters the surface because the struct enters the layout clause here |
| `[2] Team` | **COVERAGE** | as above |
| `[3] MaxHealthAtCapture` | **COVERAGE** | as above |

**Coverage proof, field by field.** `git show HEAD:Assets/Scripts/Simulation/HealthState.cs`
declares, in order:

```
[SimField(SimFieldClass.SimState)]  public float Current;
[SimField(SimFieldClass.SimState)]  public byte  Team;
[SimField(SimFieldClass.SimConfig)] public float MaxHealthAtCapture;
```

Identical name, type, declaration order and §C6 classification to lines [1]–[3] above.
**Nothing moved while it became visible** — which is the whole content of the
coverage-vs-change distinction, and the reason three otherwise-unexplained lines are
licensed rather than a STOP.

### THE AMENDMENT, and why it is worth recording rather than quietly fixing

The pre-declaration said **"2 consts + 2 layout lines"**. That was **arithmetically
impossible**: a struct joins the layout clause whole or not at all, so the diff could only
ever be seven lines (row added) or two (row withheld, and then the two new fields stay
invisible to the fingerprint — defeating the reason R19 lands before any struct change).
There is no implementation that produces four.

The error was in review condition C3 and in the proposal's own atom list, and it survived
an adversarial review; the ledger is what caught it, on the first milestone that spent the
deferral. **A gate whose first real use finds a defect in its own specification is a gate
doing its job** — that is the argument for the teeth, made by the teeth. Coordinator ruling
2026-08-06: 1a's atom list becomes **2 const changes + 5 layout lines, three of them
licensed COVERAGE-ONLY with the proof above**. `simulation/HealthState.cs.proposed` and the
C3 condition text are corrected so the record does not preserve an impossible instruction.

### The two A2-006 findings — the designed deferral shape

```
A2-006  golden/protocol-vectors.tsv
        HealthState is a governed state struct with no golden vector row
A2-006  Assets/Scripts/Simulation
        the protocol surface changed (8f8bd817ce0cd718 -> 00c854f75fb20d4c)
        while SimulationProtocol.Version is still 5
```

Both are R17's declared non-zero state, not regressions. The first is the milestone-0
mechanism working exactly as `config.tsv`'s own comment promised — *"adding a struct here
without a golden vector is an A2-006 finding by design (rule 6q), and appending goldens
mid-bundle is forbidden."* The golden row is appended at the v6 ritual, under the
operator's hand, with the history row. **Nothing under `Tools/boundary/a2/golden/` was
touched: 0 files changed.**

### Substitute evidence

EditMode **488 / 457 / 30 / 1**, job `6c35e7e58d9345aea9302ccd3eee3754` — +6 tests, +6
passed, failure count unmoved at 30 (the inherited red set exactly).
`C5HealthDeathTests` 6/6 green, job `bbce1e5534b345eabba9534c95b4181b`.
**Adapter zero-edit proof:** `git status Assets/Scripts/Runtime/Core/HealthStateAdapter.cs`
is empty — zero edits — and it compiles and passes at schema 2 / 27 bytes, because C3 wrote
it as pure delegation. Proven by compile and tests, not by assertion.

### Armed tripwire for entry 4

Milestone 4 (the `Health` split) touches `Runtime/**` only and must show an **EMPTY** diff.
If a Simulation const appears there, something migrated that was not supposed to.

---

## Entry 3 — milestone 1b: DeathCommitment (2026-08-06)

| | |
|---|---|
| Milestone | plan §6 step 1b — `simulation/DeathCommitment.cs.proposed` |
| Commit | (uncommitted; same tree as entry 2) |
| `surface_fingerprint` | **`00c854f75fb20d4c`** — IDENTICAL to entry 2, **EXPECTED-EMPTY BY DESIGN** |
| Licensed by | `simulation/DeathCommitment.cs.proposed` § atoms (`NONE`) + R22's expected-empty format |
| A2-006 findings | 2 — unchanged from entry 2; 1b adds none |
| Other seven rules | ZERO |

### Surface diff vs entry 2

(empty — as pre-declared)

### Measurement note: two milestones, one tree

1a and 1b landed in one working tree, so entries 2 and 3 share a measurement. That would
normally make "1b's diff is empty" an assertion rather than a fact, so it was measured
directly instead: `DeathCommitment.cs` was moved out of the tree, the surface reprinted,
and the file moved back.

```
fingerprint WITHOUT DeathCommitment.cs : 00c854f75fb20d4c
fingerprint WITH    DeathCommitment.cs : 00c854f75fb20d4c
diff <surface without> <surface with>  : IDENTICAL
```

**1b contributes zero of the seven lines in entry 2.** All seven belong to 1a.

### Why empty is correct here

`DeathCommitment` is pure policy over a struct already in the surface: `CanCommitDespawn`,
`IsRollbackTargetLegal`, `LatchDeath`, `ClearDeath`. **It declares no constant, no enum
member and no serialized layout** — `grep -E '^\s*(public|internal|private|protected)?\s*const\s'`
finds nothing; the only occurrence of the word in the file is in a comment saying so.
Nothing it contains is data two peers exchange, so under R22's wire/schema-scoped surface
there is nothing for the fingerprint to see.

### Substitute pinning evidence (nonzero)

`RollbackCannotCrossACommittedDespawn` and `LatchIsIdempotentUnderReplayAndClearRefusesAfterCommit`
in `C5HealthDeathTests` — the frontier invariant and the replay-idempotence of the latch,
asserted rather than narrated. Both green in the 6/6 run above.

### Armed tripwire

If `DeathCommitment` ever needs a constant — a frontier margin, a retention bound — that
const lands in the Simulation assembly and this entry's successor goes non-empty and
unlicensed, firing R17's STOP. The empty claim is falsifiable by the mechanism that would
otherwise wave it through.

---

## Entry 4 — milestone 1c: ProjectileEventIdentity (2026-08-06)

| | |
|---|---|
| Milestone | plan §6 step 1c — `simulation/ProjectileEventIdentity.cs.proposed`, as amended by C1/C4 |
| Commit | (uncommitted; tree at `27dfb7b` + this stretch) |
| `surface_fingerprint` | **`00c854f75fb20d4c` → `f0e8d7e6e166a51d`** |
| Licensed by | `simulation/ProjectileEventIdentity.cs.proposed` § atoms (C4-amended list) |
| A2-006 findings | 2 — the same designed pair as entry 2, unchanged |
| Other seven rules | ZERO |
| `golden_sha256` | `29e73d5a…3068643` — UNCHANGED |

### Surface diff vs entry 3 — exactly the three pre-declared lines

```
+ const ProjectileEventIdentity.LowMask=SimulationSpawnedEntityIds.SpawnedNamespace - 1UL
+ const ProjectileEventIdentity.ProjectileSalt=4
+ const ProjectileEventIdentity.RequestSalt=5
```

Three lines, three pre-declarations, nothing else. Note what is ABSENT and was expected to
be absent: no enum member (`SimulationEventStream.Projectile` is already C4 surface), no
codec, no `state_struct` row — this type is not a serialized state struct.

### Licence, line by line

| Line | Licence |
|---|---|
| `LowMask` | the bit-50 namespace mask, shared with `SimulationSpawnedEntityIds` |
| `ProjectileSalt=4` | **C4 correction.** The proposal originally claimed 3; `SceneAuthoredEntityIds.EntitySalt` has held 3 since C2 |
| `RequestSalt=5` | **C4 addition.** Projectile request sequences need their own derivation: reusing the deployable's salt-1 function collides when `deploySequence == commandSequence` on one tick, and the lifecycle service keys idempotence on the sequence alone — the second request would be swallowed and the rocket would never spawn |

### Substitute evidence

`C5ProjectileIdentityTests` 6/6, job `d3acb204e652447780d53b23e44dc831`. The salt-collision
test is the one that matters: it derives a projectile request and a deployable request from
the same owner, sequence and tick and asserts they differ — the exact collision C4 caught in
review.

### Armed tripwire for entry 5

Milestone 2 must show an EMPTY diff. Any const arriving with the overlap extension falsifies
its expected-empty claim.

---

## Entry 5 — milestone 2: ISimWorldQuery overlap extension (2026-08-06)

| | |
|---|---|
| Milestone | plan §6 step 2 — `ISIMWORLDQUERY_OVERLAP.md` incl. R22 §8 |
| Commit | (uncommitted; same tree as entry 4) |
| `surface_fingerprint` | **`f0e8d7e6e166a51d`** — IDENTICAL to entry 4, **EXPECTED-EMPTY BY DESIGN** |
| Licensed by | `ISIMWORLDQUERY_OVERLAP.md` §7 + ruling **R22** |
| A2-006 findings | 2 — unchanged from entry 4; the overlap adds none |
| Other seven rules | ZERO |

### Surface diff vs entry 4

(empty — as pre-declared)

### Why empty is correct here

R22: the A2-006 surface is wire/schema-scoped — a declared atom is data both peers
numerically share. A new interface member and a new query struct declare no constant, no
enum member and no serialized layout, so there is nothing for the fingerprint to see. The
behaviour is pinned by the conformance suite instead, which is the trade the ruling made
explicit.

**`SimOverlapSphereQuery` is const-free by construction**, and its doc comment says so with
the reason. Its only numeric shared input is `SimulationConfig.DistanceQuantumMillimetres`,
already fingerprint-visible, which the implementations read rather than re-declare.

One constant WAS added this milestone and it is worth naming so nobody wonders why it is
absent from the diff: `SimQueryMetrics.OverlapSphereOutputOverflow = 205`, in
`Assets/Scripts/SimulationUnity/` — **outside `sim_root`** (`Assets/Scripts/Simulation`).
A metric is not data two peers exchange. `OfflineWorldQuery.OfflineQuantumMillimetres` is
likewise a Runtime-local constant. Both were verified against the surface after the fact:
the diff stayed empty.

### Compile-break completeness proof — REGENERATED, and it found a ninth

The review-time table listed **8** implementors. Regenerating at landing found **9** — and
the ninth was found by the COMPILER, not by the grep that produced the table:

| # | Implementor | File | Kind |
|---|---|---|---|
| 1 | `UnityPhysicsWorldQuery` | `SimulationUnity/UnityPhysicsWorldQuery.cs` | production |
| 2 | `OfflineWorldQuery` | `Runtime/AI/OfflineWorldQuery.cs` | production |
| 3 | `C1UnavailableWorldQuery` | `SimulationUnity/FailClosedSimCapabilities.cs` | production (fail-closed) |
| 4 | `FlatWorld` | `PlayMode/GroundProbeDerivedCachePlayModeTests.cs` | test double |
| 5 | `EmptyWorldQuery` | `PlayMode/C3AvatarAggregateReplayPlayModeTests.cs` | test double |
| 6 | `NoopWorld` | `PlayMode/PhaseC1SimulationHostPlayModeTests.cs` | test double |
| 7 | `NoopWorld` | `EditMode/SimulationDurabilityTests.cs` | test double |
| 8 | `NoopWorld` | `EditMode/Simulation/PhaseC1SimulationHostTests.cs` | test double |
| **9** | **`NullCapabilities`** | **`EditMode/Simulation/C4LifecycleAndEventTests.cs`** | **test double — MISSED by the review-time grep** |

`NullCapabilities` implements five interfaces in a multi-line list, so
`grep ': ISimWorldQuery'` never saw it. **This is exactly why R22 §8.1 requires the table to
be regenerated at landing rather than copied**, and it is the first time that requirement
paid for itself. A compile break cannot be forgotten; a copied table can.

### Substitute pinning evidence (nonzero)

| Fixture | Cases | Result |
|---|---:|---|
| **`C5OverlapConformanceTests`** (new, this milestone) | **9** | **9/9**, job `03df119e4ce04c27a31ad10bd4efbc6b` |
| `SimQueryOrderingTests` | 5 | green in the full run |
| `UnityPhysicsWorldQueryTests` | 2 | green |
| `OfflineWorldQueryTests` | 4 | green |
| `WorldQuerySharedSceneTests` | 1 | green (PlayMode) |

The conformance suite covers all six required fixtures — §C6 ordering; the
equal-quantized-distance tie on `ColliderId`; containment reporting distance 0 and sorting
first; the four result classes distinguishable; **select-then-sort proven under overflow by
seeding the backend order as reverse-canonical**; and the fail-closed seam refusing rather
than answering empty — plus the review's requested **`Fixture5b_OverflowIsDeterministicUnderAnyBackendOrder`**,
which shuffles one candidate set 25 ways and asserts an identical retained prefix every
time, and a query-validation fixture, and a reflection check that every production
implementation declares the member.

### Armed tripwire

If the overlap ever needs its own quantum, radius bound or result-limit constant, that const
lands in `Assets/Scripts/Simulation` and this entry's successor goes non-empty and
unlicensed, firing R17's STOP. The expected-empty claim stays falsifiable by the mechanism
that would otherwise wave it through.

---

## Entry 6 — milestone 3: DamageResolution landed, WIRING WITHDRAWN (2026-08-06)

| | |
|---|---|
| Milestone | plan §6 step 3 — G7 splash determinism. **PARTIAL: machinery landed, `Explosion.Apply` NOT wired.** |
| Commit | (uncommitted; tree at `5eaa05e` + this stretch) |
| `surface_fingerprint` | **`f0e8d7e6e166a51d` → `2a8ad8b3a990e24f`** |
| Licensed by | `simulation/DamageResolution.cs.proposed` § atoms |
| A2-006 findings | 2 — the same designed pair, now naming the new fingerprint |
| Other seven rules | ZERO (see the A2-002 note below — it fired, and was fixed) |
| `golden_sha256` | `29e73d5a…3068643` — UNCHANGED |

### Surface diff vs entry 5 — exactly the one pre-declared line

```
+ const SplashTargetSet.DefaultCapacity=32
```

### WHY THIS ENTRY SAYS "WITHDRAWN"

The determinism machinery is landed, tested and correct. **The wiring of
`Explosion.Apply` to it was reverted**, because the live two-process check found that it
latches the simulation host fatal on the first blast that touches a player:

```
SimWorldQueryException: Simulation query hit unknown collider
  Assets/Scenes/TarsiegeSandbox.unity:Player(Clone) (CharacterController).
  at SimColliderRegistry.ResolveOrThrow (SimColliderRegistry.cs:302)
  at UnityPhysicsWorldQuery.OverlapSphere (UnityPhysicsWorldQuery.cs:150)
  at ExplosionSplashSelection.TryAcquire (ExplosionSplashSelection.cs:67)
  at Explosion.Apply -> Projectile.Detonate
-> "A partial simulation tick failed; the host is now latched fatal."
```

66 587 exceptions, 14 732 `command_queue_overflow`, the sim stopped ticking at 21 792 ticks
and the avatar froze mid-flight. Artifact: `Artifacts/c5-m3-splash-live/`.

**The player avatar's `CharacterController` is on the Damageable layer and is not in the
`SimColliderRegistry`.** Splash is the FIRST query to sweep that layer — `GroundProbe`
casts use `GroundMask`, which excludes it — so the gap has been invisible until the moment
something asked. The throw is CORRECT and must stay: fail-closed identity is the rule, the
conformance suite pins it, and "never fix a latched fatal by catching" is contract. What is
missing is avatar collider identity, which is C4 lifecycle work nobody has done —
`RegisterAvatar` binds the GroundProbe's world query but never registers the avatar's own
colliders as dynamic.

### The A2-002 finding, and why it is recorded rather than hidden

`Enumerator._index` shipped unclassified and A2-002 caught it — **a non-A2-006 rule going
non-zero is a STOP by the standing rules**, and it stopped. It was my own new code failing
the gate that governs it, so it was classified (`TickScratch`) rather than reported as
someone else's problem. Re-verified: seven rules ZERO, fingerprint unchanged by the
attribute.

### Substitute evidence

EditMode **503 / 472 / 30 / 1** with the wiring in place (job
`fe69291f601c40939f26fee7742b9249`) and again after the revert (job
`58870bd697f44afab5357b3847ef43f3`) — **identical both times, and identical to entry 5's
run**. PlayMode **54 / 51 / 3**, job `a7eb1d35bf884ad89aea2e010ae8d819`. No combat test
moved in either direction, which is itself the finding: every EditMode and PlayMode fixture
runs WITHOUT a bound session, so they all took the legacy path and could not have exercised
the new one. **The suites could not have caught this. The live check did.**

### Update — avatar collider registration landed (coordinator ruling, option (a))

Avatar colliders now register through the existing `RegisterDynamic` door from
`RegisterAvatar`/`UnregisterAvatar`, ids from `SimColliderIdSpace.DeriveDynamic(entity,
ordinal)` over the bit-48 avatar entity, class `ServerOnlyDynamic` (predicted-avatar
promotion is B2/D's call, same as vehicles). Registration survives death/revive untouched —
respawn recycles the NetworkObject and keeps the entity id, and death toggles collider
ENABLEMENT, not registration.

**Surface lines added: ZERO**, as the ruling predicted — `DeriveDynamic`'s consts already
existed and this is all Runtime/SimulationUnity-side. Verified by diff, not assumed.

**The wiring is STILL withdrawn**, for a second and different reason: see the handoff.
`SimulationQueryLayerMask` excludes the Player layer by design, so a registered avatar
collider is still not one the world query will return, and the caller-mask/query-mask
mismatch latched the host again. That mask widening is a decision with blast radius over
every simulation query.

### Armed tripwire

`SplashTargetSet.DefaultCapacity` is now in the surface with no caller. If milestone 3
resumes and the diff shows anything beyond it, something else moved.

---

## Entry 6b — milestone 3, third attempt: mask widened, wiring withdrawn again (2026-08-06)

| | |
|---|---|
| Milestone | plan §6 step 3 — still PARTIAL. Query mask widened per ruling; **`Explosion.Apply` still NOT wired.** |
| Commit | (uncommitted; tree at `5eaa05e` + this stretch) |
| `surface_fingerprint` | **`2a8ad8b3a990e24f` — UNCHANGED from entry 6** |
| Licensed by | coordinator ruling (mask widening), `simulation/DamageResolution.cs.proposed` § atoms |
| A2-006 findings | 2 — the same designed pair, same fingerprint |
| Other seven rules | ZERO |
| `golden_sha256` | `29e73d5a…3068643` — UNCHANGED |

### Surface diff vs entry 6

```
(empty)
```

**Verified, not assumed.** The Simulation surface is exactly what entry 6 recorded — one
atom vs entry 5, `const SplashTargetSet.DefaultCapacity=32`. This stretch touched three
files and none of them is under `Assets/Scripts/Simulation`:

```
Assets/Scripts/Networking/Simulation/SandboxSimulationSessionInstaller.cs   (query mask + comment)
Assets/Scripts/Runtime/Simulation/SimulationHostBootstrap.cs                (comment only, this stretch)
Assets/Scripts/SimulationUnity/SimColliderRegistry.cs                       (entry-6 reverse index, unchanged)
```

Mask widening and avatar registration are Runtime / SimulationUnity / Networking-side, so
**zero surface lines**, as the ruling predicted. Nothing was licensed, because nothing was
added.

### What landed

`SandboxSimulationSessionInstaller.SimulationQueryLayerMask` gains `1 << GameLayers.Player`
(file:57-61). `GameLayers.GroundMask` is byte-identical and still excludes Player
(`GameLayers.cs:30`). The installer's obsoleted comment — "Player is excluded: avatars are
runtime instances whose collider identity is C5 work, and no simulation query mask includes
them today" — is replaced by the three-scope contract from the ruling, and the same contract
is restated at the registration site (`SimulationHostBootstrap.cs:558`):

| Scope | Where | What it decides |
|---|---|---|
| Registration | `SimulationHostBootstrap.RegisterAvatarColliders` | which colliders HAVE identity |
| Query | `SimulationQueryLayerMask` | which colliders MAY be resolved |
| Caller | the mask each query passes (F3) | which colliders a given query WANTS |

Registering wider than any query asks is free; registering narrower than a query can return
is fatal. That asymmetry is the whole lesson of attempts one and two.

### Why the wiring is withdrawn for the THIRD time

Not a third failure — a third CAUSE, found by static analysis before the live run, and the
standing instruction was to stop the moment one appeared. Full evidence in
`Artifacts/c5-m3-splash-live-3/README.txt` §3, in one line:

> A session binds for every role except pure client, but the only call site of
> `RegisterAvatar` is `NetworkPlayerOwnership` — and the offline sandbox creates its avatars
> without it (`RespawnManager.cs:85` instantiates the local player; `OfflineBotDirector.cs:505`
> explicitly destroys `NetworkPlayerOwnership` on every bot).

So with Player in the query scope, offline splash returns Player-layer colliders that were
never registered, and the host latches — the same fatal as live-1 and live-2, from a third
producer. The networked evidence run would have passed and hidden it: networked sessions
spawn no bots and every networked avatar carries the ownership component.

### Armed tripwire

Unchanged, plus: if a future entry shows the wiring landed while `RegisterAvatar` still has
one call site, the offline composition is unguarded and the fatal is waiting.

---

## Entry 6c — milestone 3, fourth attempt: R23 landed, run performed, REPRODUCED (2026-08-06)

| | |
|---|---|
| Milestone | plan §6 step 3 — still PARTIAL. R23 §1+§2 landed; **`Explosion.Apply` still NOT wired.** |
| Commit | (uncommitted; tree at `51352d8` — the third-pass checkpoint — plus this stretch) |
| `surface_fingerprint` | **`2a8ad8b3a990e24f` — UNCHANGED from entries 6 and 6b** |
| Licensed by | frontier ruling R23 §§1-2 (nothing to license: no surface added) |
| A2-006 findings | 2 — the same designed pair, same fingerprint |
| Other seven rules | ZERO |
| `golden_sha256` | `29e73d5a…3068643` — UNCHANGED |

### Surface diff vs entry 6b — EXPECTED-EMPTY (R22 format)

```
(empty — as R23 §5 pre-declared)
```

**Why empty is correct here.** Both peers share no new number. R23 §1 adds a call, §2 adds a
private method and a private scratch list — all in `Assets/Scripts/Runtime/Simulation`, which
is Runtime and outside `sim_root`. `LocalEntityIdBase` already existed
(`SimulationHostBootstrap.cs:23`) and is likewise Runtime, so it is invisible to the surface.
**Re-verified at my tree, not taken on the reviewer's word:** `git status` over
`Assets/Scripts/Simulation` shows one untracked file, `DamageResolution.cs`, mtime 12:20 —
before this stretch began — and the measured fingerprint is byte-identical to entry 6's.

### Compile-break completeness proof

None required: no interface, signature or public shape changed. Verified by loading the
compiled assemblies out of the live editor rather than by reading the diff —
`PruneDestroyedAvatarColliders` present, `_prunedAvatars` present,
`Explosion.DeterministicEntries` present, `SimulationQueryLayerMask` = **7873** = bits
0,6,7,9,10,11,12 (Player = bit 6, in).

### Substitute pinning evidence (nonzero)

The live offline run is the pinning evidence, and it is negative — which is the point:

| Measurement | Value |
|---|---|
| avatars live | 9 (1 player + 8 bots) |
| avatar colliders | 9 |
| resolvable through the registry | **0** |
| unresolvable | **9** |
| `RegisteredAvatarColliderCount` | **0** — the R23 call registered nothing |
| blast: 400 damage centred on a bot | **0 damage dealt**, `SimWorldQueryException` |
| registry scene identity | 641 bindings — healthy; only avatars are missing |

### Why the wiring is withdrawn for the FOURTH time

`AdoptOfflineAvatars` never adopts in the real offline sandbox.
`OfflineBotDirector.BindUnboundProbes` binds EVERY avatar's probe — the local player
included — to its own `OfflineWorldQuery` each Update, so the host's adopt loop refuses them
all at `!ReferenceEquals(boundWorld, _world) → continue` and the R23 call is never reached.
The director's own comment records the now-stale premise it was written under: *"nothing does
[bind] offline"*. The fix lives in `OfflineBotDirector`, which R23 §1 forbids touching.
Full data: `Artifacts/c5-m3-splash-live-4-offline/README.txt`.

### Armed tripwire

Two, both new: (1) if a future entry claims offline avatars register, it must show
`RegisteredAvatarColliderCount > 0` measured live — the diff proves nothing here, as this
entry demonstrates; (2) `_nextLocalEntityId` burned **87 585** ids in one ~3-minute session
because the loop mints before it guards — any entry that registers under an id from that
loop is registering under a throwaway.

---

## Execution-order amendment — steps 4 and 5 SWAP (2026-08-06)

**Milestone 5 (Projectile→ISimSystem) executes BEFORE milestone 4 (the Health split).**
Coordinator ruling, option (A), cited to the stretch message of 2026-08-06; full reasoning
and the rejected alternatives are in `MIGRATION_PLAN.md` §6's F22 note.

The one-line reason: **splash does not run inside a tick.** `Projectile` is a
`MonoBehaviour` (`Projectile.cs:107` → `Detonate` → `Explosion.Apply` at `:188`), outside
`SimTickScope.Enter()`. Only hitscan/beam damage is in-tick today. Latching `DeathTick`
before the projectile migration would either skip the path that does the killing, or record
a tick that is not the kill tick — and `DeathCommitment.CanCommitDespawn` compares
`DeathTick` against the confirmation frontier, so a wrong tick there is not cosmetic.

**Ledger NUMBERING is unchanged.** Entry 7 remains the Health split's entry and will be
written when it lands, after the projectile entry. This note exists so a reader who meets
the entries out of numeric order knows it was deliberate.

## Entry 6d — milestone 3: R23bis landed, offline green, networked partial, wiring IN (2026-08-06)

| | |
|---|---|
| Milestone | plan §6 step 3 — G7 splash determinism, `Explosion.Apply` **wired and staying**. Offline bar met in full; networked bar met except an end-to-end kill, blocked by a separate defect (below). |
| Commit | (uncommitted; tree at `51352d8` plus this stretch) |
| `surface_fingerprint` | **`2a8ad8b3a990e24f` → `2c5516f72e912a68`** |
| Licensed by | R23bis §3 (the `HealthState.ByteSize` atom-text amendment), pre-declared |
| A2-006 findings | 2 — the designed pair, unchanged |
| Other seven rules | ZERO |
| `golden_sha256` | `29e73d5a…3068643` — UNCHANGED |
| `protocol_version` | 5 — unchanged; the v6 ritual is still the bundle's single deferred act |

### Surface diff vs entry 6c — exactly one line, and it is a RESTATEMENT

```
- const HealthStateCodec.ByteSize=SimStateBytes.HeaderSize + 4 + 1 + 4 + 8 + 8
+ const HealthStateCodec.ByteSize=27
```

**Licensed as a pre-declared amendment (R23bis §3).** The VALUE does not move: 27 both
before and after, and no byte of any wire payload changes. What moves is the atom's TEXT,
and the fingerprint hashes text — so the honest thing is a licensed line rather than a
silent one. The reason it had to move is in the next section.

`ProjectileState`'s pre-declared atom is corrected in the same act (proposal only, nothing
landed): `const ProjectileStateCodec.ByteSize=65`, was the additive expression.

### Why the atom had to change: a gate that could not run

`Tools/check-simulation-boundary.sh:1609` compares the declared codec size in shell
arithmetic. `HealthState` shipped its size as `SimStateBytes.HeaderSize + 4 + 1 + 4 + 8 + 8`
in milestone 1a, so the comparison aborted with `[: … integer expression expected` and the
**packed-size cross-check silently stopped governing the struct for four milestones**. Not
a wrong answer — no answer, printed as a pass.

Three things landed together, and none of them is worth having without the others:

1. **The const is a literal**, arithmetic preserved as the adjacent comment.
2. **The gate refuses a non-literal size const by name**, so this cannot recur silently.
   Fixture `rule-6s-state-struct-size-not-literal`, **proven RED against the pre-change
   checker before the fix was trusted**: overlaid on the valid tree it fired *nothing* under
   `git show HEAD:Tools/check-simulation-boundary.sh`, and fires `A2-006` after. The planted
   value is `4 + 8` — identical to the valid tree's `12` — so the gate is reacting to
   unusability, not to a size change.
3. **The rule learned about codec FRAMING**, because enabling the comparison immediately
   produced a false positive on the repository's own tree:
   *"HealthState packs to 25 bytes but HealthStateCodec.ByteSize is 27"*.
   The rule modelled every codec as headerless. Reality:
   `grep -c WriteHeader Assets/Scripts/Simulation/*State.cs` puts **seven of eight** state
   codecs in the headered column — `PlayerMovementState` is the only headerless one, and it
   was the only struct the clause governed before R19. So the rule was correct for exactly
   one struct and would have reported every other struct as drifting by exactly `HeaderSize`
   on the day it joined the clause. **Two defects that concealed each other**: the
   non-literal aborted the comparison that would have exposed the missing header model.
   `config.tsv`'s `state_struct` rows now carry a required fifth column, `none` or `header`
   — declared, not inferred, because a gate that guesses its own contract is the previous
   bug with extra steps. Fixture `rule-6t-state-struct-header-framing-unaccounted`, also red
   against the old checker.

Set equality cannot distinguish these fixtures from any other overlay that touches a const,
so `test-boundary-fixtures.sh` gained four **message-text** assertions, including the
converse — *framing 'none' adds nothing* on the valid tree — without which a rule that added
the header unconditionally would pass rule-6t while breaking every headerless codec.
Self-test **85 PASS / 0 FAIL**, harness **42 assertions / 0 failed**.

### Substitute pinning evidence — the live halves (nonzero, and negative-then-positive)

OFFLINE, `Artifacts/c5-m3-splash-live-5-offline/` (Role None, session bound, 1 player + 8 bots):

| | live-4 (R23) | live-5 (R23bis) |
|---|---|---|
| avatars / colliders | 9 / 9 | 9 / 9 |
| resolvable | **0** | **9** |
| refused foreign-bound | 8 (once the census existed) | **0** |
| adopted / ids minted | 1 / 1 (87 585 before §2) | **9 / 9 — exactly 1:1** |
| 400-damage blast on a bot | **0 damage**, `SimWorldQueryException` | 40.1 damage, **kill** |
| 60-damage blast on a bot | — | **59.90009**, no exception |
| `SimWorldQueryException` | thousands | **0** |

Every collider id carries bit 31 (lifecycle-derived), every entity bit 48 (session-local);
ids are 2^48 + 0..8, nine consecutive. Two death→respawn cycles, both shapes:
**player** via `RespawnManager` returns as a NEW object under new ids (…656 → …665, cid
2735048297 → 3573105272) with adopted/minted moving 9 → 10 together; **bot** via the director
recycle keeps its GameObject and therefore its ids unchanged, and the `ContainsKey` guard
makes the re-adopt a no-op instead of a duplicate-registration failure. Splash resolves
against both afterwards (player 100 → 75.07, bot 98.97 → 74.04, no exception).

NETWORKED, `Artifacts/c5-m3-splash-live-5-networked/` — **PARTIAL, and the gap is not
splash.** Two-process smoke **passed**: 4600 server ticks, 4478 client ticks, 149 RTT
samples, mean 22 ms, **0 SimWorldQueryException, 0 latched, 0 Exception** in both logs, and
22 server stacks proving the DETERMINISTIC path is the one that ran (`Explosion.Apply →
ExplosionSplashSelection.TryAcquire → UnityPhysicsWorldQuery.OverlapSphere`) where live-1
and live-2 produced 66 587 and 69 648 exceptions from that same call site. Armed run
(13 450 ticks, 0 exceptions): turret fire took the client **hp 150 → 144.82** while it skied
928 → 1646 across the map.

**CLOSED 2026-08-06 — the networked kill now lands.** The blocker was not splash: the
server never equipped a networked avatar, so `WeaponController.Current` was null and
`StepWeaponsAndActions` returned without firing. One missing `ApplyLoadout` at the
networked spawn seam (and its respawn twin) fixed it; six point-blank spinfusor rounds at
26.26 damage each now kill the player, who respawns and moves and shoots again, with
**11 server-side `b1_shot_fired` rows** where there were zero. Full account:
`Artifacts/networked-weapon-discharge-fix/README.txt`. **Milestone 3's networked bar is
met in full** — the deterministic splash path resolved every one of those killing blasts,
0 `SimWorldQueryException`, 0 latched. The paragraph below records the state at the time
entry 6d was written, and is kept because the measurement is what identified the defect.

**(historical) The networked KILL could not be produced, and the cause is measured, not guessed.** Two
attempts — 6 grenades at rest (144.82 → 144.37) and 14 point-blank spinfusor shots into our
own feet (100.0 → 100.0) — then stopped at the two-attempt tripwire. The command path is
provably fine: `jq 'select(.ev=="command_accepted") | .fire'` counts **370 accepted commands
carrying `fire=true`**, and no projectile followed. That is a **networked weapon-discharge
gap**, not a splash gap: the same build kills bots offline with the same code, and the
networked player demonstrably takes damage. Reported, not fixed.
"Low-band ids in the trace" is likewise unobtainable — the trace schema has no entity field
(`cid` is the client index) — so the claim is stated where it is checkable, in source:
`NetworkPlayerOwnership.cs:193`, `new EntityId(NetworkObjectId)`.

### Suites — the red set did not move, in either mode

EditMode **503 / 472 / 30 / 1**, job `e89bb224329e4bae8eb7cc6042e105e9`. Red-set membership
**byte-identical** to the previous record (`only in previous: []`, `only in current: []`).
PlayMode **54 / 51 / 3**, job `693d85cb1d404a9cb0b9b0a2988a1326` — the 2 blessed FlagLock
plus the inherited Jetpack. **The movement set: 11 movement tests, 10 green, and the one red
is the inherited `Jetpack_GroundedHold_LiftsOffQuickly`** — the prime-directive assertion.
`reddiff` says REGRESSED in both modes for the INHERITED unblessed rows only (6 EditMode,
1 PlayMode); `still_red` 24 and 2, `expired_red` 0, `unexpected_green` 0, `fixed` 0. Those
rows predate this bundle and are user WIP — not mine to bless.

**No combat test moved in either direction, and that is the finding, not the absence of one:**
every EditMode and PlayMode fixture runs WITHOUT a bound session, so all of them take the
legacy path and none can exercise the deterministic one. The suites could not have caught
the four live failures, and they cannot certify this fix either. The live halves are the
evidence; the suites only prove nothing else broke.

### Compile-break completeness proof

None required — no interface, signature or public shape changed. Verified against the
COMPILED assemblies rather than the diff: `AdoptedOfflineAvatarCount`,
`RefusedForeignBoundAvatarCount`, `MintedLocalEntityIdCount`, `RegisteredAvatarColliderCount`
all present; `Explosion.DeterministicEntries` present; `HealthStateCodec.ByteSize` reads 27;
`SimulationQueryLayerMask` = 7873 (bits 0,6,7,9,10,11,12 — Player is bit 6).

### The amendment trail, stated plainly

Four attempts failed, each on a DIFFERENT cause, and every one of them was invisible to the
suites: (1) avatar colliders never registered; (2) my own registration filtered by the query
mask — registration scope is not query scope; (3) the query mask excluded Player, found by
analysis before the run; (4) `AdoptOfflineAvatars` was dead code because
`OfflineBotDirector` bound every offline probe first. R23bis authorised the director
stand-down that fixes (4), and the census it required immediately exposed that the
stand-down was applied to ONE of the director's TWO binding sites — `adopted=1
refusedForeignBound=8`. The second site (`SpawnBot`) got the same guard as an amendment,
reported rather than folded in silently. **The census the ruling demanded is what caught the
incomplete fix; that is the mechanism working, not a fifth cause.**

### Armed tripwire

`SplashTargetSet.DefaultCapacity` now HAS a caller. The census is the standing tripwire:
`adopted == avatars`, `refused == 0`, `minted == adopted`. Any live entry that cannot show
all three has an unregistered avatar somewhere and a fail-closed query waiting for it.

---

## Expected-empty entry format (R22)

An entry whose fingerprint is IDENTICAL to the previous one is only acceptable when the
proposal **pre-declared `NONE`** as its atom list. It then must carry, in place of a diff,
the three things a diff would have given a reviewer:

```
## Entry N — <milestone> (<date>)

| | |
|---|---|
| Milestone | plan §6 step <n> |
| Commit | <sha> |
| surface_fingerprint | <value>  — **IDENTICAL to entry N-1, EXPECTED-EMPTY BY DESIGN** |
| Licensed by | <proposal file> §<n> + ruling R22 |
| A2-006 findings | <n> — unchanged from entry N-1 |
| Other seven rules | ZERO |

### Surface diff vs entry N-1
(empty — as pre-declared)

### Why empty is correct here
<one paragraph: what numeric value both peers share, and why this change adds none>

### Compile-break completeness proof
<grep output listing EVERY implementor/caller that had to change; generated at landing
 time, never copied forward — something added since the proposal must appear here>

### Substitute pinning evidence  (MUST be nonzero)
<fixture names and case counts, with pass counts from the run>

### Armed tripwire
<the specific constant whose arrival would make this diff non-empty and fire R17's STOP>
```

**An expected-empty entry with no named substitute evidence is the hole, undocumented** —
it is indistinguishable from a milestone that changed nothing and tested nothing. A zero
case count in the evidence table fails the entry outright, for the same reason a
zero-count test run is never a green: nothing was measured.

## Entry template — copy for each milestone

```
## Entry N — <milestone name> (<date>)

| | |
|---|---|
| Milestone | plan §6 step <n>: <what landed> |
| Commit | <sha> |
| surface_fingerprint | <value>  (previous: <value>) |
| A2-006 findings | <n> — expected, deferred under R17 |
| Other seven rules | ZERO |

### Surface diff vs entry N-1

+ const X.Y=…            licensed by: <proposal file> § "Pre-declared fingerprint atoms"
- const A.B=…            licensed by: <proposal file> — <why a REMOVAL is intended>

### Unexplained lines
NONE.        ← anything else here means STOP, and the stretch ends at this line.
```

---

## Entry 7 — milestone 5: Projectile → ISimSystem (2026-08-06)

> Numbering note: the execution-order amendment above swapped steps 4 and 5, so this
> entry — milestone **5** — precedes the Health split's entry. The ledger keeps milestone
> numbers, not execution order, exactly as that amendment said it would.

| | |
|---|---|
| Milestone | plan §6 step 5 — `Projectile` into the tick, `ProjectileState` + codec, per-shooter collection capture |
| Commit | (uncommitted; tree at `4de5170` + this stretch) |
| `surface_fingerprint` | **`2c5516f72e912a68` → `802b27a191419ace`** |
| Licensed by | `simulation/ProjectileState.cs.proposed` § atoms + `PROJECTILE_COLLECTION_CAPTURE.md` §6 |
| A2-006 findings | **4** — the designed pair PLUS the two pre-declared golden-row findings (below) |
| Other seven rules | ZERO |
| `golden_sha256` | `29e73d5a…3068643` — UNCHANGED. No golden and no history row was touched. |
| `protocol_version` | 5 — unchanged; the v6 ritual is still the bundle's single deferred act |

### Surface diff vs entry 6d — THIRTY-TWO lines, all pre-declared

```
~ const PackControllerState.CurrentSchemaVersion=3
  const PackControllerState.CurrentSchemaVersion=4
+ const PackControllerState.MaxProjectilesPerOwner=32
~ const PackControllerStateCodec.ByteSize=SimStateBytes.HeaderSize + 2 + 4 + 8 + 4 + 1 + 8 + 8 + 1 + PackControllerState.MaxDeployedEntities * 8
  const PackControllerStateCodec.ByteSize=367
+ const ProjectileState.CurrentSchemaVersion=1
+ const ProjectileState.DiagnosticQuantum=0.01f
+ const ProjectileState.PositionQuantumMillimetres=1
+ const ProjectileStateCodec.ByteSize=65
+ const ProjectileStateCodec.ComponentName=
+ field PackControllerState[1..10]   (the landed C3/C4 layout, entering the clause)
+ field PackControllerState[11] SimState ulong   ProjectileSequence
+ field PackControllerState[12] SimState byte    ProjectileCount
+ field PackControllerState[13] SimState ulong[] ProjectileEntities
+ field ProjectileState[1..13]      (the whole new struct)
```

### Licence, line by line

| Line | Kind | Licence |
|---|---|---|
| `ProjectileState.CurrentSchemaVersion=1` | **CHANGE** (new) | proposal § atoms, line 1 |
| `ProjectileState.DiagnosticQuantum=0.01f` | **CHANGE** (new) | proposal § atoms, line 2 |
| `ProjectileState.PositionQuantumMillimetres=1` | **CHANGE** (new) | proposal § atoms, line 3 |
| `ProjectileStateCodec.ByteSize=65` | **CHANGE** (new) | proposal § atoms, line 4 — **the R23bis-corrected literal**, landed as 65 exactly as amended |
| `ProjectileStateCodec.ComponentName=` | **CHANGE** (new) | proposal § atoms, line 5 — the name is surface, the value is not |
| `ProjectileState[1..13]` | **CHANGE** (new struct) | proposal § atoms, line 6: "thirteen instance-field layout lines, ONCE R19's row above is in place". Thirteen, counted. |
| `PackControllerState.MaxProjectilesPerOwner=32` | **CHANGE** | `PROJECTILE_COLLECTION_CAPTURE.md` §6 line 1 |
| `PackControllerState.CurrentSchemaVersion` 3→4 | **CHANGE** | §6 line 2 — the layout moved, so the schema must |
| `PackControllerStateCodec.ByteSize` expr→`367` | **CHANGE** | §6 line 3 pre-declared `<current + 8 + 1 + 32*8>` = 102 + 265 = **367**. It lands as a LITERAL rather than that expression for the R23bis §3 reason — a non-literal size const makes the packed-size cross-check abort with "integer expression expected" and silently stop governing the struct. Same amendment, same reasoning, as `HealthStateCodec.ByteSize` in entry 6d. |
| `PackControllerState[11..13]` | **CHANGE** (new fields) | §2 of the capture proposal — sequence, count prefix, id array |
| `PackControllerState[1..10]` | **COVERAGE** | §6's last line: "the rest of PackControllerState's existing field layout, which becomes visible the moment this struct gains its state_struct row — a coverage diff, not a change" |

**Coverage proof, field by field.** `git show HEAD:Assets/Scripts/Simulation/PackControllerState.cs`
declares, in order: `uint EquippedPack` · `bool IsActive` · `ulong CloakBreakUntilTick` ·
`float EnergyCapBonus` · `bool ShieldInstalled` · `ushort TableVersion` (SimConfig) ·
`ulong DeploySequence` · `ulong SatchelEntity` · `byte DeployedCount` ·
`ulong[] DeployedEntities` — identical name, type, declaration order and §C6
classification to lines [1]–[10] of the diff. **Nothing moved while it became visible**;
the three new fields are appended after them, so no existing index shifted.

### Unexplained lines

**NONE.** Thirty-two lines, thirty-two pre-declarations.

### The four A2-006 findings — the designed shape, now with two pre-declared additions

```
A2-006  golden/protocol-vectors.tsv  HealthState is a governed state struct with no golden vector row
A2-006  golden/protocol-vectors.tsv  PackControllerState is a governed state struct with no golden vector row
A2-006  golden/protocol-vectors.tsv  ProjectileState is a governed state struct with no golden vector row
A2-006  Assets/Scripts/Simulation    the protocol surface changed (8f8bd817ce0cd718 -> 802b27a191419ace) while SimulationProtocol.Version is still 5
```

Two → four, and **both new ones were pre-declared by entry 1**, verbatim: *"Each joins the
table in the milestone that changes it, together with its golden row at the v6 ritual —
HealthState at 1a, `PackControllerState` at 5, `ProjectileState` at 5."* This is the
milestone-0 mechanism doing exactly what `config.tsv`'s own comment promises. **Nothing
under `Tools/boundary/a2/golden/` or `protocol-history.tsv` was touched: 0 files changed.**

### The gate could not run on either struct — and that is a THIRD defect of the same family

Adding `PackControllerState`'s row immediately produced:

> `PackControllerState has a field of type ulong[] with no declared size in codec-sizes.tsv`

`codec-sizes.tsv` is keyed by TYPE, and a type cannot size an array: this struct holds two
`ulong[]` fields whose capture capacities differ (8 slots and 32), so one global `ulong[]`
row would be wrong for at least one of them. So the packed-size cross-check **could not
run** for the first struct with an array field to reach it — the same shape as the
non-literal size const (entry 6d) and the unmodelled header framing (entry 6d): not a
wrong answer, no answer, printed as a pass.

Three things landed together, and the widening is the smallest that can be honest:

1. **`config.tsv` gains a repeatable `state_array <struct> <field> <bytes>` table.**
   Declared PER FIELD, not inferred from the capacity const — the rule could parse
   `MaxDeployedEntities * 8` out of the codec, but then the gate would be checking the
   codec against itself.
2. **`check-simulation-boundary.sh` bills a declared field at its declared width** (a `=N`
   token through `wire_size`), and still refuses an UNDECLARED array by name.
3. **Two fixtures, proven RED against the pre-change checker before the change was
   trusted**, run from a `git archive HEAD` copy of `Tools/`:

| Fixture | Pre-change checker says | Post-change checker says |
|---|---|---|
| `rule-6u-state-array-width-wrong` | *"DemoHealthState has a field of type ulong[] with no declared size in codec-sizes.tsv"* — the rule could not run | *"DemoHealthState packs to 44 bytes plus 0 of framing (none) = 44, but DemoHealthStateCodec.ByteSize is 76"* — the arithmetic ran and disagreed |
| `rule-6v-state-array-undeclared` | (same could-not-run message) | same message, now asserted BY TEXT so the refusal cannot silently become a zero |

Self-test **49 exact-code cases / 0 failed** (was 47) and harness **46 assertions / 0
failed** (was 42), including the converse — *no array rows, no size disagreement* on the
valid tree — without which a rule that defaulted an undeclared width would pass rule-6u
while sizing every future array wrong.

**And the arithmetic then agreed with the code, independently.** With widths 64 and 256
declared, the rule computes 4+8+4+2+8+8+1+64+8+1+256 = 364, +1 byte for the two bit-packed
bools, +2 of header framing = **367**, which is what `PackControllerStateCodec.ByteSize`
says. Two independent derivations of one number is the whole point of the clause.

### Substitute pinning evidence (nonzero)

- **EditMode 516 / 485 / 30 / 1** (`Artifacts/c5-m5-suites/editmode2.xml`). +13 tests,
  +13 passed, **failure count unmoved at 30**, and the red set is **byte-identical** to the
  inherited baseline record — `only in previous: []`, `only in current: []`.
- **PlayMode 55 / 50 / 5** (`Artifacts/c5-m5-suites/playmode3.xml`). +1 test, +1 passed.
- **19 new tests**: `C5ProjectileStateTests` (7), `C5ProjectileCollectionTests` (6),
  `C5ProjectilePlayModeTests` (1 landed, 1 deferred — below), plus 5 landed test
  expectations updated for values this milestone deliberately moved.
- **The live half, in the real shipping composition**:
  `C5ProjectilePlayModeTests.TheBoundProjectileFliesInsideTheTickAndExpiresOnItsAbsoluteTick`
  binds through `SandboxSimulationSessionInstaller.Install`, registers a real avatar,
  spawns through the lifecycle (bit-50 id asserted), and drives **five authoritative
  `Host.Advance` ticks** — asserting the projectile climbed by exactly five ticks of
  quantized travel, that `SteppedProjectileCount` moved (a zero there means the legacy
  `Update` driver ran), and that the host never latched fatal.

### Behaviour deltas, DECLARED not slipped in

1. **Owner pass-through is 9 ticks, not 0.15 s of wall clock** (`Projectile.OwnerIgnoreTicks`).
   0.15 s × 60 Hz = 9 exactly; the two agree at the tick boundary and differ by at most one
   tick (16.7 ms) on where inside a frame the comparison lands. Pre-declared, MIGRATION_PLAN §2.3.
2. **Ballistic flight is quantized to whole millimetres per tick.** `round(20 × 1/60 ×
   1000) = 333` mm/s of gravity per tick against a float integrator's 333.33: after two
   seconds a projectile is 39.960 m/s rather than 40.000, and has travelled 159.960 m
   rather than 160.000 — **4 cm over 2 s, and it is the same 4 cm on every peer.** That
   trade is the entire argument for integer state, and it is asserted as an equality
   (`C5ProjectileStateTests.IntegrationIsIntegerAndReproducible`) rather than tolerated as
   a tolerance.
3. **Fuse and lifetime collapse into one `ExpiryTick`** — a preservation, not a
   simplification: the pre-C5 `Update` took the identical action on both deadlines
   (`Detonate(position, null, Vector3.up)`, `Projectile.cs:113-121`) and whichever came
   first won, so the earlier of the two is the only deadline any branch could observe.
4. **A duplicate spawn request whose entity is gone is refused by name**
   (`projectile.request_already_spent`) rather than throwing. Found by a test, not by
   reading: the landed lifecycle service keys idempotence on the request sequence ALONE,
   so a rollback across a spawn followed by a replay of the same tick produces NO rocket,
   not a twin. Recorded as behaviour rather than patched around.

### Scope NOT taken, and why each is a boundary rather than an omission

- **`ProjectileSweep` still calls `Physics.SphereCast`** (the one SIM005 finding billed to
  this file). It is shared with `HomingMissile` (F7); migrating it would change the
  missile's collision path in a milestone whose evidence is about projectiles.
- **No committed events are emitted.** The caller rule in `ProjectileEventIdentity`
  (impact first consuming ordinal 0, targets 1..N from the allocator) is unspent because
  there is **no `ProjectileImpact` event type** — `SimulationEventType` declares
  DamageDealt, ObjectDestroyed, EntityDespawned, ScoreAwarded, ObjectiveStateChanged, and
  adding a sixth is a protocol atom **this milestone's budget does not license**. Emitting
  damage events without the impact event would give targets ordinals 0..N-1 and contradict
  the rule. Milestone 3's splash has the identical gap; recording events is one act for all
  C5 damage paths and wants its own scope.
- **Turret and vehicle shooters keep the legacy driver.** They have no per-shooter
  projectile owner, so under the (a) per-shooter capture answer they have nowhere to be
  captured. Named, bounded — and it is the same class as the orphaned-projectile window
  §1 already accepted.

### Armed tripwire

`ProjectileStateCodec.ByteSize` and `PackControllerStateCodec.ByteSize` are now BOTH
governed literals with `state_array` widths behind them. If a field joins either struct
without moving its size const, the packed-size arithmetic disagrees by exactly the field's
width and says so by name — which is the capability that did not exist one milestone ago.
The next entry (the Health split, milestone 4) must show an **EMPTY** diff: it touches
`Runtime/**` only.

---

## Entry 8 — milestone 4: the Health split, damage/death egress (2026-08-06)

| | |
|---|---|
| Milestone | plan §6 step 4 — `Health` tick-aware, death latched, damage/death out through the committed-event layer |
| Commit | (uncommitted; tree at `880e189` + this stretch) |
| `surface_fingerprint` | **`802b27a191419ace`** — IDENTICAL to entry 7, **EXPECTED-EMPTY BY DESIGN** |
| Licensed by | the bundle atom budget's milestone-4 row (**0, pre-declared [C8]**) + R22's expected-empty format |
| A2-006 findings | **4** — unchanged from entry 7; milestone 4 adds none |
| Other seven rules | ZERO |
| `golden_sha256` | `29e73d5a…3068643` — UNCHANGED. 0 files under `Tools/boundary/a2/golden/` touched. |

### Surface diff vs entry 7

(empty — as pre-declared)

```
diff surface.before surface.now   ->   IDENTICAL (330 lines both sides)
fingerprint before : 802b27a191419ace
fingerprint after  : 802b27a191419ace
```

### Why empty is correct here

Nothing in `Assets/Scripts/Simulation/` was edited, and that is **structural rather than
lucky**. The design that would have moved the fingerprint was the obvious one: give
`SimulationEventRouter` a public accessor for the tick it already stamps at `BeginTick`.
It was rejected precisely because it puts a new member into the surface directory for a
convenience. What landed instead reaches the executing tick through **two Runtime
`ISimSystem`s** — `DamageEgressWindowSystem` at stage 1 and `DeathStateCommitSystem` at
stage 7 — which read `context.Time.Tick` from the pipeline like every other system. The
whole milestone is `Runtime/**` plus one non-throwing lookup on `SimColliderRegistry`
(`Simulation.Unity`, outside the surface scope), so there is no numeric value two peers
newly share and nothing for the fingerprint to see.

The two committed event types it emits — `DamageDealt` (1) and `ObjectDestroyed` (2) —
were **declared by C4 and landed with handlers already written**. No sixth type was added.
`ProjectileEventIdentity`'s ordinal caller rule (impact consumes 0, targets 1..N) stays
**unspent**: this egress keys on the **victim** as source with the
`ServerAuthoritative` stream, so it consumes no ordinal from the projectile's own action
stream and cannot contradict a rule it never touches.

### Compile-break completeness proof

Generated at landing time. Every caller of the two static raises that moved, and every
implementor of the seam that replaced them:

```
$ rg -n "GameEvents.RaiseObjectDestroyed|GameEvents.RaiseDamageDealt" Assets/Scripts
Runtime/Core/Health.cs           — the two legacy raises, now the FALLBACK branch
Runtime/Presentation/CommittedEventHandlers.cs — the commit-window raises (landed C4)

$ rg -n "ISimulationDamageEgress" Assets/Scripts
Runtime/Simulation/SimulationDamageEgress.cs   — interface + the one implementation
Runtime/Core/Health.cs                          — the injected field

$ rg -n ": ISimSystem" Assets/Scripts/Runtime
Runtime/Simulation/AvatarGameplaySystem.cs   (20)
Runtime/Simulation/ProjectileSystem.cs       (21)
Runtime/Simulation/DamageEgressSystems.cs    (22, 23)  <- new
Runtime/Presentation/LocalCuePumpSystem.cs   (29)
Runtime/Presentation/CommitAdapterSystem.cs  (30)
```

`SystemCount` assertions that pin the sealed pipeline moved with it and are the proof the
registration is real: `C4ShippingSceneBindPlayModeTests` 7 → **9**,
`C4ProductionLifecyclePlayModeTests` 8 → **10**. `PhaseC1SimulationHostPlayModeTests`
stays at **5** and that is deliberate — the eventless 4-argument composition registers
neither system, because a window with no router to emit into is a mechanism that looks
live and drops kills.

### Substitute pinning evidence (nonzero)

**The live half — `C5ProjectilePlayModeTests.TheImpactKillsARegisteredAvatarAndTheDeathLeavesThroughTheCommitWindow`**,
the fixture milestone 5 left as a comment because it could only measure a latched fatal.
It binds the shipping composition through `SandboxSimulationSessionInstaller.Install`,
registers two real avatars, spawns through the lifecycle with a bit-50 id and drives the
host's own `Advance`. Artifact `Artifacts/c5-m4-impact/`:

```
[c5-m4-impact] weapon=HavocBomb splash=12 fuse=0 speed=0
               deterministic=True selected=2 damaged=2 overflow=0
               blastsDet=1 blastsLegacy=0
               hp 150 -> 0  deathTick=21  committedDestroyed=1
               boundHealths=13  fatal=False
```

Every number in that line was a question one milestone ago. `fatal=False` is the milestone:
the same code path latched the host on the previous run. `deathTick=21` is the EXECUTING
tick, latched inside the tick. `committedDestroyed=1` is the death leaving as a committed
event rather than a static raise — equal-to-before there would mean the legacy path ran.
The test then repairs the victim and asserts the latch clears.

**The pure half — `C5HealthDeathTests`, +2 tests, both green**, and the 1a note that
"nothing calls `LatchDeath`/`ClearDeath` outside these tests" is **RETIRED**:

| Test | Asserts |
|---|---|
| `ARealLethalHitLatchesTheEXECUTINGTickAndAReviveClearsIt` | window closed ⇒ no latch; window open at 77 ⇒ `DeathTick == 77`; `Died` fires once in-tick; a later hit does not move the latch; `Repair` clears it, and the clear happens BEFORE the notification |
| `TheDespawnCommitObeysTheFrontierAndTheEntityPolicy` | `death.policy_keeps_entity` · `death.ahead_of_frontier` · commit at the frontier · `death.already_committed` · a committed despawn refuses the revive |

EditMode **518 / 487 / 30 / 1** (was 516 / 485 / 30 / 1): +2 tests, +2 passed, failure count
unmoved and the red set **byte-identical** to the milestone-5 record — `only in previous: []`,
`only in current: []`.

**THE NETWORKED KILL LOOP WAS NOT PRODUCED, and the reason is a missing instrument rather
than a missing run.** A fresh Mac player was built and `Tools/smoke-two-process.sh --seconds 25`
was run against it (`Artifacts/c5-m4-twoprocess/`): `result: passed`, **1598 server ticks**,
1478 client ticks, 49 RTT samples averaging **18 ms**, zero exceptions in either process log,
no latched fatal. That is a real NON-REGRESSION result for a bound networked server carrying
the two new systems — and it is **not** the kill-loop claim, because the NDJSON trace
schema has no row for a committed death: the whole 2846-line server trace is
`tick` (1598), `command_accepted` (1191), `net_metric` (50) and session lifecycle. Adding a
committed-event trace row is `trace-events.tsv` work behind the fail-closed
`Tools/evidence/registry.py` gate, which is its own scope. **Do not quote the two-process
run as server-side death-event evidence; it does not contain any.**

One thing the run DID surface, pre-existing and reported rather than fixed: repeated
`Physics.ClosestPoint can only be used with a BoxCollider, SphereCollider, CapsuleCollider
and a convex MeshCollider` warnings from `UnityPhysicsWorldQuery.OverlapSphere:145`, reached
from `Projectile.Update -> Detonate -> Explosion.Apply` — the LEGACY driver on turret and
vehicle shooters (entry 7's named boundary), hitting a non-convex mesh collider inside the
milestone-3 splash query. Milestone 3's, not this one's.

### THE EDITOR-ONLY GUARD — recorded prominently, because it changes what this milestone means

`GameEvents.RequireOutsideSimulationTick` (`GameEvents.cs:9-20`) is wrapped in
`#if UNITY_EDITOR`. **In a player build the pre-milestone raise did not throw — it silently
crossed a boundary the design forbids.** So the latch this milestone closed was an
EDITOR-ONLY SYMPTOM of a defect that shipped: every in-tick lethal hit and every
player-sourced in-tick hit in a shipped build has been raising presentation events from
inside the simulation tick since milestone 5 landed, with no signal at all. What milestone 4
removes is the **reachable violation**, in both configurations.

Whether the guard should ALSO exist in player builds is a separate question and deliberately
**not** this milestone's change: turning it on in players converts a silent boundary crossing
into a hard failure in front of users, and that trade is a decision, not an edit. Recorded
here so it is a decision someone takes rather than a detail someone rediscovers.

### Behaviour deltas, DECLARED not slipped in

1. **The two statics now fire in the commit window, not at the damage site.** On a server
   session the frontier is the executing tick, so they fire in the SAME tick, at
   `CommitConfirmedEffects` instead of stage 5/6/7 — a within-tick reordering relative to
   `Died`, which still fires immediately (a C# event is legal in-tick and the seven `Died`
   subscribers keep their old timing exactly).
2. **`ObjectDestroyed`'s `DamageInfo` is rebuilt from the payload**, so `amount` is 0 and
   `impulse` is lost on the committed path. That is the LANDED C4 handler's shape, not a new
   choice; the payload has no field for either. Kill-feed attribution (`source`,
   `sourceTeam`, `type`, `selfInflicted`, `hitPoint`) is preserved.
3. **Attacker attribution now goes through identity, not a reference.** The killer is
   resolved to an `EntityId` at emit and back to a `GameObject` at commit; an unbound
   shooter degrades to `AttackerValue = 0` — "no attributable attacker", which the payload
   declares — rather than to a fabricated one.
4. **`IsPlayerSourced` STAYS IN THE TICK**, against MIGRATION_PLAN §2.1, which wants it
   evaluated in the commit adapter so the registry walk leaves the tick. It cannot be: the
   landed `DamageDealtPayload` carries **no attacker field**, and adding one is a protocol
   atom this milestone's budget forbids. Named as a deviation, not quietly kept.
5. **A Health with no simulation identity keeps the legacy raise.** That is the same
   fail-closed answer the deterministic splash selection already gives it (milestone 5's
   probe 1), not a new silent path.

### Scope NOT taken, and why each is a boundary rather than an omission

- **`Health.cs`'s `if (destroyOnDeath) Destroy(gameObject)` is NOT deleted.** Plan §6 step 4
  lists it; the milestone-4 brief does not, and the two must not be split: deleting it
  without landing F17's despawn-on-commit execution leaves `Drone`, `Dep_Mine` and
  `Dep_Satchel` at 0 hp in the world forever. What DID land is the F17 *reading* —
  `destroyOnDeath` is the despawn-on-commit policy, and `DeathStateCommitSystem` asks it
  before committing — so the decision is made and the execution is the one line still owed.
- **`DespawnCommitTick` has no live effect yet**, and the entry says so rather than implying
  one: every bound Health in the shipping composition today is an avatar or a repairable, all
  of which answer `death.policy_keeps_entity`. The gate is exercised by EditMode, not by a
  live run, and a live number here would be a fiction.
- **`PlayerMotor` fall damage is untouched** (§1.3: no third bundle touches that file). It
  needs nothing: the window is opened at stage 1, so fall damage inside the movement
  substeps sees the same executing tick every other in-tick path does.
- **Pooled content binds no Health identity.** Avatars bind at `RegisterAvatar` / offline
  adoption and scene-authored entities bind from the collider registry; a pooled deployable
  gains identity on its `LifecycleEntityTag` and would need a third bind seam. Bounded, named.

### Armed tripwire

The next milestone (6 — `HitscanWeaponDef` / `BeamWeaponDef` tie-break + `RngStream`) is also
pre-declared **0 atoms, `Runtime/**` only**. If a Simulation const appears in its entry,
something migrated that was not supposed to. Specific to this one: **any pressure to add a
sixth `SimulationEventType`** — an impact event, a damage event carrying an attacker — makes
this diff non-empty and fires R17's STOP. Deviation 4 above is exactly that pressure,
recorded and refused.

---

## Entry 9 — milestone 6: hitscan/beam tie-break + the RNG stream reassignment (2026-08-06)

| | |
|---|---|
| Milestone | plan §6 step 6 — `HitscanWeaponDef`, `BeamWeaponDef`: F10 sort tie-break and `RngStream` |
| Commit | (uncommitted; tree at `40ceb9c` + this stretch) |
| `surface_fingerprint` | **`802b27a191419ace`** — IDENTICAL to entries 7 and 8, **EXPECTED-EMPTY BY DESIGN** |
| Licensed by | the bundle atom budget's milestone-6 row (**0, pre-declared [C8]**) + R22's expected-empty format |
| A2-006 findings | **4** — unchanged; milestone 6 adds none |
| Other seven rules | ZERO |

### Surface diff vs entry 8

(empty — as pre-declared)

### Why empty is correct here, and why that is the DANGEROUS kind of empty

`RngStream` already declares `WeaponSpread = 2` and `Ai = 4`: §C7's *"existing uses … are
explicitly assigned"* means this milestone **assigns an existing member to a decision**, it
does not add one. No enum member moved, no const moved, no struct layout moved —
`Assets/Scripts/Simulation/` is untouched — so the diff is empty and the pre-declaration
holds exactly.

**And the fingerprint therefore cannot see the most consequential change in the bundle.**
Hitscan spread stops drawing from `UnityEngine.Random` and starts drawing from
`RngStream.WeaponSpread` keyed on `(matchSeed, shooterEntity, executingTick)`.
`DeterministicRng.AlgorithmVersion` stays **1** — the algorithm did not move — so a v5 peer
and a v6 peer run the same generator over different inputs and compute **different combat
outcomes**, with nothing in the surface to say so. That is precisely why the C8 budget row
for this milestone carries the instruction it does: **the v6 history row must record the RNG
stream reassignment in words**, because the history note is the only place a reader can learn
it. An empty diff here is a gate reporting truthfully that it is blind, not a gate reporting
that nothing happened.

### Compile-break completeness proof

Generated at landing time:

```
$ rg -n "UnityEngine.Random" Assets/Scripts/Runtime/Weapons
HitscanWeaponDef.cs:115   the LEGACY branch (ctx.rng == null || shooterEntity == 0)
  — and no other weapon file. BeamWeaponDef, ProjectileWeaponDef and the deployables
    never drew from it.

$ rg -n "Array.Sort\(hits" Assets/Scripts
(no matches — both call sites now go through WeaponHitOrdering.SortCanonical)

$ rg -n "StepWeaponsAndActions" Assets/Scripts Assets/Tests
Runtime/Simulation/AvatarGameplaySystem.cs:39   -> the 3-arg overload, context.Rng   (BOUND)
Runtime/AI/OfflineBotDirector.cs:250            -> the 1-arg overload                (legacy)
Assets/Tests/PlayMode/C3AvatarAggregateReplayPlayModeTests.cs:265   -> 1-arg          (legacy)
Assets/Tests/EditMode/Simulation/C3WeaponControllerTests.cs (×7)    -> 1-arg          (legacy)
```

The 1-argument overload is kept and delegates with a null stream, so every caller outside the
bound pipeline lands on the legacy path **by construction rather than by opting out** — the
same branch discipline as milestones 3, 5 and 4.

### Substitute pinning evidence (nonzero)

`C5WeaponDeterminismTests` — **4 tests, 4 green**, EditMode **522 / 491 / 30 / 1** (was
518 / 487 / 30 / 1): +4 tests, +4 passed, failure count unmoved, red set **byte-identical**.

| Test | Asserts |
|---|---|
| `SpreadIsSeededNotUnityRandomAndTheGlobalStreamIsUntouched` | same seed ⇒ same 4-pellet burst; a different match seed ⇒ a different burst; the four pellets are four DISTINCT draws of one action (not four copies of draw 0); and `UnityEngine.Random.state` is **byte-identical before and after** — the half that proves the migration is complete rather than merely present |
| `AnUnboundContextKeepsTheLegacyGlobalStreamAndSaysSo` | the fallback still moves the global state, so "we deleted `UnityEngine.Random`" cannot be claimed when what happened is "we branched around it" |
| `TheWeaponSpreadStreamAdvancesPerDrawAndIsKeyedByAction` | draws advance; the first draw is a pure function of the key; a different action is a different sequence; `WeaponSpread` does not alias `Movement`; and the ordinal is pinned at **2**, because the v6 row names it |
| `TheUnboundHitOrderIsTotalAndStableAcrossRepeats` | `SortCanonical` is total over nulls, empty and single-element arrays — the fallback tie-break must not throw where the old comparator could not |

### Behaviour deltas, DECLARED not slipped in

1. **Hitscan spread changes for every bound shot.** Same weapon, same aim, different
   deviation — the numbers were previously drawn from a process-global stream. This is the
   intended change and it is what the version bump is for.
2. **Two draws per pellet, always.** The unit-disc sample is angle + sqrt(radius), not
   rejection sampling: rejection consumes a data-dependent number of draws, and two peers
   disagreeing by one float would then desynchronise the whole stream rather than one shot.
3. **Which hit takes the damage can change.** Both files `return` on the first accepted hit,
   so replacing an unstable, tie-break-free comparator changes outcomes wherever two
   colliders were within one distance quantum. That is the F10 defect being fixed, not a
   regression.
4. **The action key is the EXECUTING TICK, not the command sequence** — a deviation from
   MIGRATION_PLAN §2.5, argued at the call site: a `WeaponDefinition` never sees a command
   sequence, and inventing a counter would be a second sequence space to keep in step.

### Scope NOT taken

- **`Physics.RaycastAll` / `SphereCastAll` stay** (the SIM005 debt on both files). Step 6 is
  the tie-break and the stream; migrating the CAST is the query work milestone 2's
  conformance suite exists for, and doing it here would make a determinism change and a
  collision change land in one unreviewable step.
- **`BeamWeaponDef.PaintedPoint` is untouched.** §2.6 is explicit: classify it, test the
  reset, leave the behaviour alone; fixing the shared-static designation is Phase F with the
  turret feature.
- **Flare seduction still draws from `UnityEngine.Random`.** `PROTOCOL_AND_CONTENT_VERSIONS`
  §2's note text names `RngStream.Ai` for it, but `Flare` is plan §6 **step 5's** residue and
  was not migrated. **The v6 history row must therefore NOT claim it** — see the M7
  disposition. A note that overclaims is worse than one that under-claims, because the row is
  append-only.

### Armed tripwire

`RngStream` is an append-only protocol-visible enum. If a later bundle needs a stream this
one did not have — a `Spread` distinct from `WeaponSpread`, a `Splash` — that member IS a
surface line, and it lands after the v6 append rather than inside this deferral.

---

## Entry 10 — milestone 7: the recorded decisions, and the FINAL PRE-APPEND STATE (2026-08-06)

| | |
|---|---|
| Milestone | plan §6 step 7 — the two recorded decisions (F1, F17) and the bundle's residual dispositions |
| Commit | (uncommitted; tree at `40ceb9c` + this stretch) |
| `surface_fingerprint` | **`802b27a191419ace`** — IDENTICAL to entries 7, 8 and 9, **EXPECTED-EMPTY BY DESIGN** |
| Licensed by | the bundle atom budget's milestone-7 row (**0, pre-declared [C8] — decisions, no code**) |
| A2-006 findings | **4 — the complete designed set, enumerated below** |
| Other seven rules | ZERO |

### Surface diff vs entry 9

(empty — as pre-declared; this milestone contains no code at all)

### THE COMPLETE A2-006 SET AT THE END OF THE BUNDLE

This is the state the v6 append is supposed to clear, in full, so that "A2-006 = 0
afterwards" is checkable rather than hoped for. Verbatim from
`Tools/check-simulation-boundary.sh`:

```
A2-006  Tools/boundary/a2/golden/protocol-vectors.tsv
        HealthState is a governed state struct with no golden vector row
        — every struct in config.tsv's state_struct table needs one
A2-006  Tools/boundary/a2/golden/protocol-vectors.tsv
        PackControllerState is a governed state struct with no golden vector row
        — every struct in config.tsv's state_struct table needs one
A2-006  Tools/boundary/a2/golden/protocol-vectors.tsv
        ProjectileState is a governed state struct with no golden vector row
        — every struct in config.tsv's state_struct table needs one
A2-006  Assets/Scripts/Simulation
        the protocol surface changed (fingerprint 8f8bd817ce0cd718 -> 802b27a191419ace)
        while SimulationProtocol.Version is still 5 — §C8 makes this a version change:
        bump it, regenerate the golden vectors, and append a row to
        Tools/boundary/a2/protocol-history.tsv
```

**The fourth finding CHANGES SHAPE when the agent-side version bump lands**, and both shapes
are recorded because a reviewer will see one or the other depending on when they look. At
`Version = 5` it reads *"the protocol surface changed … while SimulationProtocol.Version is
still 5"*. After `SimulationPrimitives.cs` moves to 6 — which is agent-side staging, not the
append — the same rule reads:

```
A2-006  Tools/boundary/a2/golden/protocol-vectors.tsv
        the surface changed and the version moved to 6, but the golden vectors are
        byte-identical — §C6 requires vectors for the new schema
```

Still four findings, still the same four causes; the rule has simply stopped complaining
about the version and started complaining about the goldens, which is the half the operator's
script appends. **The bump also moves the fingerprint** — `SimulationProtocol.Version` is a
const in `Assets/Scripts/Simulation` and therefore a surface atom, the v4 lesson exactly:
`802b27a191419ace` → **`f6927221b994d563`**. That second value is what `apply-v6-history.sh`
pins and what the history row will carry.

Four findings, three shapes, and every one of them was **pre-declared by an earlier entry**:

| # | Finding | Declared by | Cleared by |
|---|---|---|---|
| 1 | `HealthState` unpinned | entry 2 (milestone 1a) — the milestone-0 mechanism "working exactly as `config.tsv`'s own comment promised" | the v6 golden append |
| 2 | `ProjectileState` unpinned | entry 7 (milestone 5) — one of the "two pre-declared golden-row findings" | the v6 golden append |
| 3 | `PackControllerState` unpinned | entry 7 (milestone 5) — the other one | the v6 golden append |
| 4 | surface moved at Version 5 | entry 2, and every entry since | the v6 version bump + history row |

**Nothing else is outstanding.** The other seven A2 rules are ZERO and have been ZERO at every
entry in this ledger, which is rule 3 of this file holding for the whole deferral.

### The two decisions this milestone owed (plan §6 step 7)

**F17 — `destroyOnDeath`. DECIDED, and the decision is already load-bearing.** The
recommended reading is adopted: `destroyOnDeath` is the entity's **despawn-on-commit policy**
— whether a *committed* death despawns the entity or leaves it at 0 hp (the
disabled-repairable pattern). It is not a comment: `DeathStateCommitSystem` asks it before
`DeathCommitment.CanCommitDespawn`, and an avatar answering "keep me" is exactly what makes a
respawn into the same body possible, because `ClearDeath` refuses after a commit. Every
current prefab value's intent is preserved, `SmokeRunner.cs:217` stays meaningful and passing,
and `Generator`/`RepairableSwitch` keep working. **The one line still owed** is the deletion
of `Health.cs`'s `if (destroyOnDeath) Destroy(gameObject)` — see the disposition table.

**F1 — the vacuous-test problem. DECIDED as "not yet earned".** `DeathIsReversibleTests` was
never written (the §7.2 PlayMode set is specified, not implemented), so there is no vacuous
test in the tree to fix. The decision is recorded as a **precondition on whoever writes it**:
the fixture must either use an entity with `destroyOnDeath == true` (`Drone.prefab`,
`Dep_Mine.prefab`, `Dep_Satchel.prefab` are the three in `Assets/Resources`) or assert
`health.destroyOnDeath == true` in the test body, so the day someone flips the prefab the test
errors instead of passing. Writing it against the player avatar would assert something that
was already true before the bundle.

### The bundle's residuals, in their FINAL disposition

Each is either done, or named with an owner. None is left as "investigate later".

| Residual | Disposition |
|---|---|
| **F17 `destroyOnDeath`** | **DECIDED** (above). Code owed: delete `Health.cs`'s `Destroy(gameObject)` **together with** the despawn EXECUTION in `DeathStateCommitSystem` — one change, because deleting the first alone strands `Drone`/`Dep_Mine`/`Dep_Satchel` at 0 hp forever. Owner: the first bundle after the v6 append. |
| **F1 vacuous test** | **DECIDED** (above) — a precondition on a test that does not exist yet, not a fix to a test that does. |
| **`IsPlayerSourced` stays in the tick** | **ACCEPTED DEVIATION** from §2.1, permanently until the payload changes: `DamageDealtPayload` has no attacker field, and adding one is a protocol atom. Whoever next opens the payload takes the §2.1 move with it — recorded at the call site in `Health.cs`, not only here. |
| **Networked committed-death trace row** | **OWNED, NOT DONE.** The NDJSON schema has no row for a committed event, so a two-process run cannot show a server-side death (measured: 2846 trace lines, all `tick`/`command_accepted`/`net_metric`/lifecycle). Adding one is `trace-events.tsv` work behind the fail-closed `Tools/evidence/registry.py`. **Do not quote the M4 two-process run as death-event evidence.** |
| **`DespawnCommitTick` has no live effect** | **EXPECTED, NOT A GAP.** Every bound Health in the shipping composition is an avatar or a repairable and answers `death.policy_keeps_entity`. It goes live in the same change that deletes `Destroy` — the F17 pair above. |
| **`ProjectileSweep` reaches PhysX (F7)** | **DEFERRED, shared.** One SIM005 finding, shared with `HomingMissile`; migrating it changes the missile's collision path. Owner: the query bundle that owns `ISimWorldQuery` sweeps. |
| **Turret and vehicle shooters keep the legacy driver** | **BOUNDED, NOT A BUG.** They have no per-shooter projectile owner, so under the per-shooter capture answer they have nowhere to be captured. Same class as the orphaned-projectile window entry 7 accepted. |
| **M3's committed splash event gap** | **CLOSED BY MILESTONE 4.** Entry 7 recorded "no committed events are emitted" and named the missing `ProjectileImpact` type. Splash damage and splash deaths now leave through `DamageDealt`/`ObjectDestroyed` keyed on the VICTIM — no sixth type was needed. What remains unspent is `ProjectileEventIdentity`'s **impact-consumes-ordinal-0 rule**, which is a projectile-stream concern and is untouched because this egress keys on the victim and the server stream. |
| **Flare seduction still on `UnityEngine.Random`** | **OWNED, NOT DONE** — plan §6 step 5's residue (`Flare`, `MissileLock`, `HomingMissile`, `DeployableMine` were not migrated with `Projectile`). ⚠ **`PROTOCOL_AND_CONTENT_VERSIONS` §2's suggested note text names `RngStream.Ai` carrying flare seduction; the v6 row must NOT say so**, because it does not. `protocol-history.tsv` is append-only, and an overclaiming row cannot be corrected. |
| **`BeamWeaponDef.PaintedPoint` shared static** | **RECORDED, DEFERRED to Phase F** with the turret feature, per §2.6. Found and deliberately deferred, so it is not rediscovered as a divergence in C6. |
| **`Health.damageModifier` delegate (F20)** | **UNRESOLVED — carried forward.** §2.1 requires C5 to record option (a) with a test asserting the delegate is non-null after restore whenever it was non-null at capture. **That test was not written.** Option (b) — an ordered modifier list with stable IDs — remains Phase F. Named here rather than left implicit in a plan section nobody re-reads. |

### Armed tripwire

The next entry in this file is **not a milestone** — it is the v6 append, performed by the
operator through `Tools/session/apply-v6-history.sh`. If a milestone entry appears after this
one with a non-empty diff and no version bump behind it, something landed inside a deferral
that had already been closed out.

---

## Entry 11 — THE v6 APPEND. The deferral closes. (2026-08-06)

> Entry 10's tripwire said the next entry in this file would **not be a milestone** — it
> would be the append itself, performed by the operator. This is it. Nothing after this line
> is inside ruling R17's deferral, because there is no longer a deferral to be inside.

| | |
|---|---|
| Act | `protocol-history.tsv` row **6**, appended by `Tools/session/apply-v6-history.sh` under a delegated keystroke |
| Commit | **`cde210d`** ("Protocol v6 FROZEN: the C5 bundle closes") |
| `SimulationProtocol.Version` | **5 → 6** |
| `surface_fingerprint` | **`f6927221b994d563`** (was `802b27a191419ace` at Version 5) |
| `golden_sha256` | `29e73d5a…3068643` → **`aa7a81e2360d8ad017482b55f8689f5853063573d304d1c3e63e4b1a9b97ddb0`** |
| Golden rows appended | **6** — two each for `HealthState`, `ProjectileState`, `PackControllerState` |
| A2 | **ALL EIGHT RULES ZERO.** A2-006 `0 OK`. |

### The four findings entry 10 enumerated, and their disposition

| # | Finding | Cleared |
|---|---|---|
| 1 | `HealthState` governed with no golden vector row | ✅ two rows |
| 2 | `ProjectileState` governed with no golden vector row | ✅ two rows |
| 3 | `PackControllerState` governed with no golden vector row | ✅ two rows |
| 4 | surface moved / version moved without new vectors | ✅ version 6 + the row + the moved sha |

**Four declared, four cleared, none left over and none unexpected.** That is the property the
ledger existed to make checkable: R17 opened a hole in a gate for ten milestones, and the
hole closed at exactly the size it was opened at. The whole bundle spent, against a budget of
"roughly eleven constant lines and two struct layouts": milestone 0's layout-clause widening,
1a's seven lines, 1c's three, 3's one, 5's thirty-two — and milestones 2, 4, 6 and 7
expected-EMPTY and measured empty.

### What the golden sha moving means, and what it does not

It moved because the vectors gained six rows — **not** because any existing row changed. Rows
`mv-default`, `mv-airborne`, the four `ProtocolMessageSchema` rows and `SimulationConfigLayout`
are byte-identical across the bump. A reader comparing v5's digest to v6's should read
"six rows appended", not "the goldens were regenerated": §C6's *"golden serialization vectors
stay stable unless the protocol version changes"* is satisfied by addition here, and nothing
that was pinned before is pinned differently now.

### The thing the row says that no number in this table can

Hitscan weapon spread moved from `UnityEngine.Random` to `RngStream.WeaponSpread`.
`DeterministicRng.AlgorithmVersion` is **unchanged at 1**, so the fingerprint above cannot
show it and this ledger's own diffs never did. **The history note is the only record**, and it
also explicitly declines to claim `RngStream.Ai` carries flare seduction — it does not, and
`protocol-history.tsv` is append-only, so a row that overclaimed could never be corrected.

### Post-freeze obligation, DISCHARGED IN THE SAME STRETCH

The freeze review's recommended first post-freeze change: **the goldens are now EXECUTED.**
`C5GoldenVectorRoundTripTests` reads the BLESSED file (not the generator's candidate),
decodes all six rows with the real codecs, and asserts FIELD BY FIELD. The gap it closes is
precise — A2-006 checks only that a row exists and is the right LENGTH, so a codec that
swapped two same-width adjacent fields (`DeathTick`/`DespawnCommitTick`,
`SpawnTick`/`ExpiryTick`, position X/Z) would keep the byte count, the fingerprint and the
golden sha, pass the gate, and desynchronise two peers. The fixture asserts a zero-count load
is a failure, so it cannot pass vacuously.

### Armed tripwire — the LAST one this file arms

`SimulationProtocol.Version` is **6** and `protocol-history.tsv`'s last row is **6**. Any
change that adds a const, an enum member or a struct field under `Assets/Scripts/Simulation/`
now moves the fingerprint **with no deferral to absorb it** and fails A2-006 immediately —
which is the ordinary, un-deferred state this project runs in and which C5 borrowed against
for ten milestones. The next bump is v7 and it starts from a clean gate. Two defects in the
v6 script's shape are recorded for its author at the top of
`Tools/session/apply-v6-history.sh` (exact-line `ALLOWED_PATHS` matching; staleness across
every governed source) — as a template comment, deliberately NOT patched into the spent
script, because editing a transaction that has already run would falsify the record of what
was executed.

---

## Entry 11a — CORRECTION: the round-trip test found a defect in the v6 goldens (2026-08-06)

> Rule 1 of this file: *"Append only. Never edit an earlier entry; a correction is a new
> entry saying so."* Entry 11 records the post-freeze obligation as discharged. It was — and
> discharging it immediately falsified part of what it was discharging.

**`pack-default` is a golden row that no conforming decoder can read.**

It was generated as `PackControllerStateCodec.Serialize(default(PackControllerState))`, whose
`TableVersion` is **0**. `PackControllerStateCodec.Deserialize` validates the pack table
version and refuses anything but `PackTypeIds.TableVersion`:

```
SimStateSchemaException : PackController.PackTable state schema version 0
                          is not supported by this build (expected 1)
```

So the ENCODER produced bytes the DECODER rejects, and that asymmetry is now frozen into the
blessed vectors at protocol v6.

### Why every gate in the chain passed it

- `--print-surface` / the fingerprint: a golden's CONTENT is not surface. Invisible.
- A2-006's golden rule: checks a row **EXISTS** for each governed struct. Present. Passed.
- A2-006's length rule: checks the hex is `PackControllerStateCodec.ByteSize`. 367. Passed.
- `apply-v6-history.sh`: re-derived the expected LENGTH from the checker's own surface and
  compared it. 367. Passed — correctly, by its own contract.
- The generator: `Serialize` does **not** validate `TableVersion`; only `Deserialize` does.

Six independent checks, none of which decodes a byte. **That is precisely the gap entry 11
says this fixture was written to close, and it closed it on the first run** — which is the
mechanism working, not a reason to doubt the fixture.

### The general lesson, worth more than this row

**`default(T)` is the wrong shape for a golden vector of any struct with a validated version
field.** The "zero state" such a vector pins is a state the system can never legitimately
hold, so it proves nothing about a real capture and actively encodes an illegal one. The
`health-default` and `projectile-default` rows are fine only because neither struct validates
a table version on decode — that is luck, not design. A v7 regeneration should build every
"default" row from a *minimum legal* instance, not from `default(T)`.

### Disposition — NOT fixed here, and why

`Tools/boundary/a2/golden/**` is deny-listed and frozen at v6; correcting the row moves
`golden_sha256`, which is a protocol act requiring its own bump and its own staged script.
**Owner: v7.** Until then the defect is RECORDED IN AN EXECUTABLE FORM rather than in prose:
`C5GoldenVectorRoundTripTests.ThePackGoldensDecodeIncludingBOTHCountPrefixedCollections`
asserts `Assert.Throws<SimStateSchemaException>` on `pack-default` with the reasoning inline,
and `ReEncodingEveryGoldenReproducesTheBlessedBytes` skips that one row **by name and with a
stated reason** rather than behind a silent `try`/`catch`. The day the row is corrected, both
lines fail and force whoever fixed it to say so.

### A second, smaller correction, recorded because the fixture was wrong first

The fixture initially asserted `DeployedEntities.Length == MaxDeployedEntities` (8) and was
told **"Expected: 8, But was: 2"**. `Deserialize` allocates **count-sized** arrays while the
wire carries the full fixed capacity — which is what keeps `ByteSize` a literal — and it
refuses non-zero padding beyond the count by name. The assertions now pin the counts, which is
what the codec actually produces. Recorded rather than quietly amended: a fixture that
asserted a capacity the decoder never returns was measuring its author's assumption.

### Suites after both corrections

EditMode **527 / 496 / 30 / 1** (from 522 / 491 / 30 / 1): **+5 tests, +5 passed**, failure
count unmoved, red set `only in previous: []`, `only in current: []`. PlayMode **56 / 51 / 5**,
unmoved, red set byte-identical. **No new red was shipped and none was blessed.**
