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

Migrate the three keys to repeatable rows — one per governed struct:

```
# state_struct  <state type>            <codec type>                  <size const>
state_struct    PlayerMovementState     PlayerMovementStateCodec      ByteSize
state_struct    HealthState             HealthStateCodec              ByteSize
state_struct    EnergyPoolState         EnergyPoolStateCodec          ByteSize
state_struct    AmmoInventoryState      AmmoInventoryStateCodec       ByteSize
state_struct    PackControllerState     PackControllerStateCodec      ByteSize
state_struct    GroundProbeState        GroundProbeStateCodec         ByteSize
state_struct    WeaponControllerState   WeaponControllerStateCodec    ByteSize
```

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

**Its own fingerprint movement is expected and large**: bringing six landed structs into
the layout clause adds every one of their field lines to `--print-surface` at once. That
diff is legitimate, it is entirely additive, and it must be ledgered as **entry 1** with
this document as its licence, with the note that no struct's CONTENT changed — only the
gate's coverage of it.

## Pre-declared fingerprint atoms

```
+ <every instance field of the six newly governed state structs, in declaration order,
   with type and §C6 classification>
```

No const is added. No struct is edited. The diff is pure coverage.
