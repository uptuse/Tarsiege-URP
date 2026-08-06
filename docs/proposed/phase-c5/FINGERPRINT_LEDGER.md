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
| 1a | `simulation/HealthState.cs.proposed` | **2 consts + 2 layout lines** — schema 1→2 and ByteSize 11→27 (both CHANGED, not added), plus `DeathTick` and `DespawnCommitTick` becoming visible once this struct has its R19 row [C3] |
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
