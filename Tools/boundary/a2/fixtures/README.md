# A2 fixtures

`valid/` is a complete miniature repository — simulation contracts, one network prefab
with a serialized §C11 policy, one content definition, one networking behaviour, and a
full set of A2 inventories — that passes all eight rules. Every other directory is an
**overlay**: the files it contains are copied over a fresh copy of `valid/`.

```bash
Tools/check-simulation-boundary.sh --self-test
```

copies `valid/` to a temporary tree, applies one overlay, runs the real gate against it
with `--root`, and compares the result to what the overlay declares. It then invokes
`test-boundary-fixtures.sh`, which independently inspects the config surface text and
layout hash. A single `--self-test` therefore runs both the exact-code and semantic
halves.

## `rule-*` — a planted violation, an exact set of codes

The comparison is **set equality, not membership**: a fixture fails if its rule stays
silent *and* if any other rule speaks up. A gate that fires on everything proves as
little as one that fires on nothing, and only exact matching catches the difference.

Most overlays name one code. A few name two, and that is not slack: one edit can defeat
two rules honestly, and `EXPECT` records which. Changing a message ID is both a
duplicate (A2-004) and a protocol-surface change (A2-006), because a message ID is part
of the surface. Anything that changes a message's shape moves both its declared
fingerprint (A2-007) and the surface it belongs to (A2-006).

| Overlay | Planted violation | Expected |
|---|---|---|
| `rule-1-forbidden-api` | a new simulation file reading `Time.deltaTime` | A2-001 |
| `rule-2-unclassified-field` | a new mutable field with no `[SimField]` | A2-002 |
| `rule-2b-readonly-container` | a `readonly List<int>` with no `[SimField]` | A2-002 |
| `rule-2c-advice-does-not-exempt` | the same field, plus the advice row that used to exempt it | A2-002 |
| `rule-3-incomplete-entity-policy` | the inventory's `relevance` cell emptied | A2-003 |
| `rule-3b-prefab-policy-mismatch` | the prefab serializes `relevance: 2`, the inventory says `Always` | A2-003 |
| `rule-3c-prefab-policy-absent` | a listed prefab with no policy component at all | A2-003 |
| `rule-3d-prefab-policy-untracked` | a prefab carrying a policy no inventory tracks | A2-003 |
| `rule-3e-listed-prefab-no-networkobject` | a listed prefab with a perfect §C11 policy and no `NetworkObject` | A2-003 |
| `rule-4-duplicate-message-id` | two messages sharing `message_id` 1 | A2-004, A2-006 |
| `rule-5-content-not-in-manifest` | a weapon asset absent from the manifest | A2-005 |
| `rule-6-protocol-surface-drift` | `CommandHistoryTicks` changed, version not bumped | A2-006 |
| `rule-6b-message-signature-drift` | an RPC gains a parameter | A2-006, A2-007 |
| `rule-6c-message-delivery-drift` | an RPC downgraded Reliable → Unreliable | A2-006, A2-007 |
| `rule-6d-message-added` | a third RPC declared nowhere | A2-006, A2-007 |
| `rule-6e-message-removed` | an RPC deleted while the table still declares it | A2-006, A2-007 |
| `rule-6f-simconfig-field-added` | a sixth field on the §C8 match config | A2-006 |
| `rule-6g-simconfig-field-removed` | `MatchSeed` deleted from it | A2-006 |
| `rule-6h-simconfig-field-reordered` | two of its fields swapped, nothing else | A2-006 |
| `rule-6i-simconfig-field-retyped` | `ushort TickRate` widened to `uint` | A2-006 |
| `rule-6j-simconfig-classification-changed` | one field reclassified `SimConfig` → `SimState` | A2-006 |
| `rule-6k-simconfig-golden-row-missing` | the `SimulationConfigLayout` golden row deleted | A2-006 |
| `rule-6m-simconfig-restated-at-same-version` | a config field added, golden row updated, history **restated** at version 1 | *(none — see below)* |
| `rule-6n-simconfig-bumped-goldens-frozen` | the same field, the version bumped, goldens byte-identical | A2-006 |
| `rule-7-zero-max-size` | `max_size_bytes` set to 0 | A2-006, A2-007 |
| `rule-7b-fingerprint-hand-edited` | a well-formed fingerprint that is not the hash of the signature | A2-007 |
| `rule-6p-state-struct-size-disagreement` | a field added to a governed struct, `ByteSize` untouched | A2-006 |
| `rule-6q-state-struct-golden-missing` | a governed struct whose golden vector row is deleted | A2-006 |
| `rule-6r-state-struct-field-reordered` | two fields swapped in a governed struct, size identical | A2-006 |
| `rule-8-dirty-evidence-log` | a console log with an unallowlisted error | A2-008 |

`rule-3e` is the one that answers "is the LISTING true?". Its prefab passes every other
A2-003 clause — ledger row, DoD row, eight correct policy cells, matching stable ID — and
is missing only the component Netcode actually looks for. That is not a hypothetical
shape: `Vehicle_R35` and `Vehicle_Sparrow` shipped in exactly that state, listed and
unspawnable, because only the player's forge path ever added a `NetworkObject`. The
fixture's GUID is deliberately **not** Netcode's real one — it comes from the
`network_object_script_guid` config key, so a rule that hard-coded the GUID instead of
reading the key would go green here and prove nothing about the tree it runs on.

`rule-6p/6q/6r` plant their violations in **`DemoHealthState`**, a second governed state
struct added to `valid/` for exactly this purpose (R19 / C5 milestone 0). With only
`PlayerMovementState` governed they would have re-proved behaviour the pre-widening gate
already had; the point of the widening is coverage of a struct that had none, so the
fixtures must live in such a struct. `unable-13-state-struct-row-malformed` completes the
set from the other side: a `state_struct` row the checker cannot read must be
`RULE COULD NOT RUN` and must refuse to print a surface, never quietly govern less.

`rule-7b` is the discriminating one. Its planted value is nonzero, lowercase, and
sixteen digits — everything the rule used to check — and A2-006 must stay **silent** on
it, because the surface carries the fingerprint derived from the code rather than the
one written in the table. If A2-006 fires there, the surface is being built from the
table and the table is checking itself again.

`rule-6m` is the only overlay that expects **nothing**. It plants a §C8 config change
together with the three coordinated edits a restatement takes — the source, the
`SimulationConfigLayout` golden row, and the version-1 history row rewritten rather than
appended to — and the gate accepts it. That is the restate-or-bump decision recorded as
a test; `protocol-history.tsv` states the three conditions that licence it, and
`rule-6n` holds the other end by proving a bump that records nothing is still a finding.
If someone later decides restatement must be forbidden outright, `rule-6m` is what fails
and forces the conversation.

**Set equality is not enough for the `rule-6*-simconfig-*` half**, so `--self-test`
also runs `Tools/boundary/a2/test-boundary-fixtures.sh`. All
five layout overlays declare the same single code, so `--self-test` cannot tell a
canonicaliser that reads declaration order from one that sorts its fields — under a
sorting bug `rule-6h` fires A2-006 anyway, from the baseline drift the bug also causes,
and passes. That test file asserts the surface **text** and the layout **fingerprint**
instead, so the reorder case fails there by name.

## `unable-*` — a broken input, exit 2, and a named rule

These overlays do not plant a violation; they break something the gate needs. Each must
exit **2** and mark every code in its `EXPECT` with `RULE COULD NOT RUN`. Matching the
code alone would not do — an ordinary finding carries the same code — so the harness
asserts the marker and the exit status together.

| Overlay | Broken input | Expected |
|---|---|---|
| `unable-1-policy-script-missing` | `entity_policy_authoring_script` points at nothing | A2-003 |
| `unable-2-policy-script-no-meta` | the authoring script has no `.meta`, so no GUID | A2-003 |
| `unable-3-container-pattern-broken` | a mutable-container regex that will not compile | A2-002 |
| `unable-4-container-table-empty` | a header-only container table: every `readonly` looks immutable | A2-002 |
| `unable-5-message-table-header-broken` | the message table does not parse | A2-006, A2-007 |
| `unable-6-codec-sizes-missing` | no type has a declared wire size | A2-007 |
| `unable-7-simconfig-type-missing` | the configured §C8 config type is absent | A2-006 |
| `unable-8-simconfig-multi-declarator` | the config contains `int A, B;` | A2-006 |
| `unable-9-simconfig-tuple-field` | the config contains a tuple-typed field | A2-006 |
| `unable-10-simconfig-partial` | the config is split across partial declarations | A2-006 |
| `unable-11-simconfig-preprocessor` | a config field is conditional | A2-006 |
| `unable-12-simconfig-fixed-buffer` | the config contains a fixed buffer | A2-006 |
| `unable-15-networkobject-guid-malformed` | `network_object_script_guid` is not a GUID | A2-003 |

An overlay containing a `SURFACE_REFUSED` marker additionally asserts that
`--print-surface` exits 2. A surface computed without its message section is not a
shorter surface, it is a different one, and its fingerprint would be printed at exactly
the moment somebody is about to paste it into `protocol-history.tsv`.

This half of the suite exists because the failure this gate is most exposed to is not a
wrong answer. It is a rule that stopped running and kept reporting OK.

## Conventions

Overlays are minimal on purpose. Where a violation could only be planted by editing a
shared file, the fixture instead **adds** a file — `rule-1` and `rule-2` add one small
source file each, so neither perturbs the protocol surface and trips A2-006 as
collateral. `SimulationProtocol` lives in its own `Protocol.cs` for the same reason:
`rule-6` replaces that one small file and nothing else. The message fixtures cannot
avoid A2-006, and do not try to: a message IS part of the surface now.

The fixture sources are miniature by design and are not copies of
`Assets/Scripts/Simulation`. They declare the same *shapes* the rules read — the
`SimFieldClass` and entity-policy enums, `SimulationContentKind`,
`NetworkDeliveryPolicy`, `SimulationProtocol.Version`, a movement state and its codec —
which is what the rules parse. Keeping them small means a fixture failure points at the
rule, not at a 1,700-line transcription.

Nothing here is under `Assets/`, so Unity never imports it and the Roslyn gate in
`Tools/boundary` (rooted at `Assets/Scripts/Runtime` and `Assets/Scripts/Networking`)
never sees it.
