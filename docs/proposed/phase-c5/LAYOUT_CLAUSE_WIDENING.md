# R19 — widening the A2-006 layout clause. Lands FIRST, before any new struct.

**Ruling R19**: the layout-clause widening lands before C5 adds a state struct.
`Tools/boundary/a2/config.tsv` is **not deny-listed**, so this is an ordinary change with
ordinary gates — but it ships **planted failing fixtures, proven red first**, because a
gate nobody has seen fail is a gate nobody should trust.

Implementation is next stretch. This is the spec.

## The hole

`config.tsv` encodes the layout clause as three single-valued keys:

```
movement_state_type       PlayerMovementState
movement_codec_type       PlayerMovementStateCodec
movement_codec_size_const ByteSize
```

So the fingerprint's layout half, its size arithmetic (*"the packed size of
`PlayerMovementState`'s fields must equal `PlayerMovementStateCodec.ByteSize`"*) and its
golden vectors all apply to **exactly one struct**. Everything else is covered only by
whatever `const`s it happens to declare.

Consequences today, all real:

- `HealthState`, `EnergyPoolState`, `AmmoInventoryState`, `PackControllerState`,
  `GroundProbeState`, `WeaponControllerState` — **six landed state structs whose field
  layouts are outside the fingerprint.** A field can be reordered or retyped in any of
  them with no version bump and no gate failure.
- Their codecs can drift from their structs silently. `RequireWritten` catches a
  serializer that writes the wrong number of bytes *at runtime, in a test that exercises
  it* — the gate does not.
- C5 is about to add more. Without this, C5 "ships two unversioned protocol structs"
  (PROTOCOL_AND_CONTENT_VERSIONS.md §1.2, the plan's own words).

This is the same shape the Roslyn gate's G2 found: a rule that is **correct and narrower
than its purpose**.

## The change

**[AMENDED 2026-08-06 — milestone 0 as landed.]** The row set below was the destination,
not the first step. Milestone 0 ships the MECHANISM with **one row** — `PlayerMovementState`,
the struct the three keys already named — because giving the other six rows immediately
would fire the new golden-per-struct rule for six structs that have no golden vectors, and
**appending goldens mid-bundle is forbidden**. Each struct joins the table in the milestone
that changes it, together with its golden row at the v6 ritual: `HealthState` at 1a,
`PackControllerState` and `ProjectileState` at 5. The consequence is the good one — milestone
0's ledger entry is expected-EMPTY and the fingerprint did not move (`8f8bd817ce0cd718`
before and after).

Migrate the three keys to repeatable rows — one per governed struct, reaching this set
over the bundle:

```
# state_struct  <state type>            <codec type>                  <size const>  <framing>
state_struct    PlayerMovementState     PlayerMovementStateCodec      ByteSize      none
state_struct    HealthState             HealthStateCodec              ByteSize      header
state_struct    EnergyPoolState         EnergyPoolStateCodec          ByteSize      header
state_struct    AmmoInventoryState      AmmoInventoryStateCodec       ByteSize      header
state_struct    PackControllerState     PackControllerStateCodec      ByteSize      header
state_struct    GroundProbeState        GroundProbeStateCodec         ByteSize      header
state_struct    WeaponControllerState   WeaponControllerStateCodec    ByteSize      header
```

**The fifth column is REQUIRED, and it was added in R23bis (C5 milestone 3) after the
size-arithmetic rule was measured against reality.** `PlayerMovementStateCodec` writes its
fields and nothing else; **every other landed state codec opens with
`SimStateBytes.WriteHeader`** and sizes itself to include the 2-byte schema word —
`grep -c WriteHeader Assets/Scripts/Simulation/*State.cs` puts seven of the eight in the
headered column. So the rule as originally written, which compared the packed field sum
directly against the size const, was correct for exactly one struct and would have reported
every other struct as drifting by exactly `HeaderSize` on the day it joined the clause. It
never fired because the one headered struct that did join, `HealthState`, also carried a
non-literal size const that aborted the comparison — two defects that concealed each other.
A four-column row is now malformed and stops the rule rather than being assumed headerless.

The checker then, **per row**:

1. **Layout** — emit the struct's instance fields in declaration order with type and
   §C6 classification into the surface, exactly as it does for `PlayerMovementState`.
2. **Size arithmetic** — the packed field size must equal the named size const.
3. **Golden** — the struct must have a golden vector row; a governed struct with no golden
   is a finding.

Ordering inside the surface is by struct name ascending, so adding a row cannot reshuffle
existing lines and produce a diff that looks like a change to an untouched struct.

### Backwards compatibility

The three `movement_*` keys are **removed**, not aliased. Leaving them would mean two ways
to say the same thing and a checker that must decide which wins — and the migration is a
single commit that owns both sides. `tsv_lint.py` gains the row shape.

## Planted failing fixtures — proven red before the gate is trusted

Precedent: `rule-6m` (a restatement at an unshipped version is accepted) and `rule-6n`
(a bump that records nothing is still a finding) already exist in the A2 self-test, and
each is a fixture that must fire on exactly its own code.

| Fixture | Plant | Must fire |
|---|---|---|
| `rule-6p-state-struct-size-disagreement` | a field added to a governed struct without touching its `ByteSize` const | A2-006, size arithmetic |
| `rule-6q-state-struct-golden-missing` | a governed struct with no golden vector row | A2-006, golden-per-struct |
| `rule-6r-state-struct-field-reordered` | two fields swapped in a governed struct, size unchanged | A2-006, layout — **this is the one the current gate cannot see at all** |
| `unable-13-state-struct-row-malformed` | a `state_struct` row with two columns | **exit 2**, could-not-run, surface refused |

Each must fire its own code and **only** its own code, matching the self-test's existing
discipline: *"a rule firing on the wrong fixture is as much a failure as one that stays
silent, because a gate that always fires proves nothing either."*

## Sequencing against the deferral

This lands **before** any C5 struct change, and it is the reason:

- Landing it first means `HealthState`'s two new fields are **inside** the fingerprint when
  they arrive, so the ledger entry for the HealthState milestone shows a layout diff rather
  than only a `ByteSize` const change.
- Landing it after would mean the C5 structs are governed retroactively, and the first
  ledger entry to cover them would show a large diff that is mostly *pre-existing* fields
  becoming visible — noise that hides exactly what the ledger exists to catch.

**[AMENDED] Its own fingerprint movement was ZERO**, not "expected and large". That
prediction assumed all seven rows landed at once; with the one-row-at-a-time sequencing
above, each struct's field lines enter the surface in the milestone that changes it, where
they are a small licensed diff rather than one large one. Entry 1 records the empty diff
and the reasoning.

## Pre-declared fingerprint atoms

```
NONE — at milestone 0.
```

No const is added, no struct is edited, and the governed set does not change: the diff is
empty. Each later milestone declares the field lines of the struct it brings into the
clause, in its own proposal's atom list.
