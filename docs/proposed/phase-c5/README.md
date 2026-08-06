# Phase C5 — death, damage and projectile migration: candidate set

**Written:** 2026-08-01, against the working tree at `32b2318` (dirty).
**Amended:** 2026-08-06 against `951fec9`, per frontier rulings R17-R21.
**Status:** *candidates*. Nothing here is compiled, referenced by an `.asmdef`, or scheduled.

> **What the 2026-08-06 pass changed.** The `.cs.proposed` files this README tabled had
> never been written; three now exist, written against the LANDED tree rather than the
> 2026-08-01 one. `HealthState` turned out to exist already and is now a MERGE, not a new
> file (F21/R18). `ReplaySuppression` is cancelled — landed C4 code already enforces all
> four layers ([`REPLAY_SUPPRESSION_VERDICT.md`](REPLAY_SUPPRESSION_VERDICT.md)).
> `HealthStateAdapter` exists and is a delta, not a candidate
> ([`runtime/HealthStateAdapter.delta.md`](runtime/HealthStateAdapter.delta.md)). Two new
> documents carry rulings the plan predates:
> [`FINGERPRINT_LEDGER.md`](FINGERPRINT_LEDGER.md) (R17's price) and
> [`LAYOUT_CLAUSE_WIDENING.md`](LAYOUT_CLAUSE_WIDENING.md) (R19, lands first).
> **2026-08-06 (second pass): the proposal set is COMPLETE.** `DamageResolution` (G7) and
> `ProjectileState` are written. Every `.cs.proposed` file ends with its pre-declared
> fingerprint atoms, which are what `FINGERPRINT_LEDGER.md` checks each milestone against.
>
> **2026-08-06 (R22 fold).** The frontier REJECTED widening the A2-006 surface to query
> structs: the surface stays wire/schema-scoped, and query behaviour stays test-pinned
> (the C2 precedent, ratified). Four mechanisms replace the gate that was not built, all
> mandatory and all in [`ISIMWORLDQUERY_OVERLAP.md`](ISIMWORLDQUERY_OVERLAP.md) §8 — the
> headline one being a **shared, implementation-parameterized conformance suite**, now a
> first-class C5 deliverable: *a future `ISimWorldQuery` that cannot drop into it does not
> land.* `FINGERPRINT_LEDGER.md` gained the expected-empty entry format that milestone
> uses. R19's widening is unchanged and remains **state-structs-only**.
**Scope rule for this directory:** everything under `docs/proposed/phase-c5/` and nothing outside it.
No `Assets/`, `Tools/`, `.github/`, `Artifacts/` or pre-existing `docs/` file is touched by this work.

---

## What this is

[`MULTIPLAYER_C_EXECUTION_MAP.md`](../../MULTIPLAYER_C_EXECUTION_MAP.md) §C5 is one paragraph of
mandate, a five-row split table, a projectile list, G7, seven tests and a lint delta. This directory
is the step between that and a reviewable diff: a file-by-file plan that has been argued against the
live code, plus the parts of C5 that can exist as standalone new files, written out in full.

It is deliberately split in two, because C5 is not uniformly proposable:

| Kind | Where | Why |
|---|---|---|
| **New files** — pure `Tarsiege.Simulation` types, one Runtime adapter, EditMode tests | `simulation/`, `runtime/`, `tests/` | Nothing today owns these paths. They can land as-is. |
| **Edits to existing files** | [`EXISTING_FILE_EDITS.md`](EXISTING_FILE_EDITS.md) | A `.cs.proposed` copy of `Health.cs` or `Projectile.cs` is a *fork*, not a candidate: it goes stale silently and reviews as a rewrite instead of a diff. Those are specified as anchors. |

---

## Read in this order

| # | File | Holds |
|---|---|---|
| 1 | [`MIGRATION_PLAN.md`](MIGRATION_PLAN.md) | The file-by-file plan, 18 numbered findings, the behaviour-preservation register, the test plan and the false-green register. **The main document.** |
| 2 | [`EXISTING_FILE_EDITS.md`](EXISTING_FILE_EDITS.md) | Every edit that cannot be a standalone candidate, with exact anchors (file · line · verbatim anchor text · replacement shape · owning bundle). |
| 3 | [`PROTOCOL_AND_CONTENT_VERSIONS.md`](PROTOCOL_AND_CONTENT_VERSIONS.md) | What C5 does to `SimulationProtocol.Version`, `SimulationContentHash`, the A2-006 surface fingerprint, and the seven `Tools/boundary/a2/*.tsv` registries. |
| 4 | [`MCP_VALIDATION.md`](MCP_VALIDATION.md) | The Unity MCP sequence for C5, including the two steps §3.3's one-line C5 row does not cover. |
| 5 | the `.cs.proposed` files | Below. |

---

## The proposed code

Each file's first line is `// PROPOSED — target path: …`. That path is where it goes if accepted;
until then the `.proposed` suffix keeps it out of Unity's compilation and out of the asset database
(no `.meta`, so no GUID is minted and no import is triggered).

### `simulation/` — `Tarsiege.Simulation`, no engine references

| File | Target path | Holds |
|---|---|---|
| `DamageResolution.cs.proposed` **WRITTEN** | `Assets/Scripts/Simulation/DamageResolution.cs` | **G7.** `SplashTarget`, `SplashTargetSet` (fixed capacity, entity dedupe keeping the nearest collider, canonical §C6 order, select-then-sort overflow), `DamageOrdering.Compare`, `SplashAdmission` (friendly fire from `HealthState.Team`). Caller-owned storage — **F3**. Enumerator-only access, so canonical emission order is structural. 1 atom. |
| `HealthState.cs.proposed` **WRITTEN — a MERGE, not a new file** | `Assets/Scripts/Simulation/HealthState.cs` | F21/R18: C5's `DeathTick` + `DespawnCommitTick` APPENDED after C3's landed `Current`/`Team`/`MaxHealthAtCapture`. **`ByteSize` 11 → 27**, schema 1 → 2. 2 atoms. |
| `DeathCommitment.cs.proposed` | `Assets/Scripts/Simulation/DeathCommitment.cs` | Predicted death vs. committed despawn. The frontier invariant that makes death reversible, asserted rather than assumed. |
| `ProjectileState.cs.proposed` **WRITTEN** | `Assets/Scripts/Simulation/ProjectileState.cs` | `ProjectileState` + codec (**`ByteSize = 65`**, re-derived from the actual field set — the plan's 66 predated it). Tick deadlines, not wall-clock; millimetre quantization; derived bit-50 identity; rollback un-spawns via the landed lifecycle service. 5 atoms + a layout row. |
| `ProjectileEventIdentity.cs.proposed` **WRITTEN — smaller than planned** | `Assets/Scripts/Simulation/ProjectileEventIdentity.cs` | Derived spawn/impact identity over LANDED C4 surface (`SimulationEventStream`, `ActionStreamId`, `EventOrdinalAllocator` already solve F15). 2 atoms + one caller rule. |
| ~~`ReplaySuppression.cs.proposed`~~ **CANCELLED** | — | All four layers are already enforced by landed C4 code. Evidence: [`REPLAY_SUPPRESSION_VERDICT.md`](REPLAY_SUPPRESSION_VERDICT.md). 0 atoms. |

### `tests/` — mandatory suites

| File | Target path | Holds |
|---|---|---|
| `tests/HealthDeathRoundTripTests.cs.proposed` **WRITTEN** | `Assets/Tests/EditMode/Simulation/C5HealthDeathTests.cs` | The F21 round trip, registry-count assertion FIRST, plus `RollbackCannotCrossACommittedDespawn` — the bundle's premise as an assertion. |
| **[`PROJECTILE_COLLECTION_CAPTURE.md`](PROJECTILE_COLLECTION_CAPTURE.md)** — the §C10 contract-1 gap [C7] | `Assets/Scripts/Simulation/PackControllerState.cs` (v3→v4) | **Must exist before milestone 5.** Per-shooter aggregate (the `PackControllerState` precedent, argued against system-level), count-prefixed codec, §C6 EntityId-ascending capture/hash/iteration order, reconcile-before-counter-reset, its own layout-clause row. Names the orphaned-projectile window as bounded and accepted. |

| **`ISimWorldQuery` shared conformance suite** — spec in [`ISIMWORLDQUERY_OVERLAP.md`](ISIMWORLDQUERY_OVERLAP.md) §8.2, written at the milestone | `Assets/Tests/EditMode/Simulation/` | **[R22] First-class deliverable, not optional.** One implementation-parameterized fixture set (six fixtures) run against EVERY production `ISimWorldQuery`. It is the substitute for the protocol gate the ruling declined to build, and it is what makes that milestone's expected-empty ledger entry mean something. Specified rather than pre-written because it is parameterized over an interface member that does not exist yet — writing it now would be a fork that goes stale the moment the signature settles. |

### `runtime/` — `Tarsiege.Runtime`

| File | Target path | Holds |
|---|---|---|
| `HealthStateAdapter.cs.proposed` | `Assets/Scripts/Runtime/Core/HealthStateAdapter.cs` | `IComponentStateAdapter`, `ComponentTypeId(4)`. Mirrors `PlayerMotorStateAdapter` exactly. Depends on the C5 `Health` surface in [`EXISTING_FILE_EDITS.md`](EXISTING_FILE_EDITS.md) §2. |

### `tests/` — `Tarsiege.Tests.EditMode`

All six compile against `Tarsiege.Simulation` + `Tarsiege.Runtime` **as they exist today** plus the
`simulation/` files above. None needs `SimulationHost` (C1), `UnityPhysicsWorldQuery` (C2),
`AvatarStateAdapterSet` (C3) or `CommittedEventLog` (C4) — which is the point: they are the part of
C5 that can be proved before its dependencies land.

| File | Asserts |
|---|---|
| `DamageOrderingTests.cs.proposed` | Canonical order, tie-break both insertion directions, entity dedupe, select-then-sort overflow, re-entrancy, 200-repeat stability. |
| `DeathCommitmentTests.cs.proposed` | Prediction never commits; commit requires the frontier; restore across a death round-trips; a rollback can never cross a committed despawn. |
| `HealthStateCodecTests.cs.proposed` | Round trip, `ByteSize` guard, schema rejection, default-construction validity, golden vector. |
| `ProjectileClockTests.cs.proposed` | A 30-tick fuse detonates on tick 30 at 60 Hz **and** under a stalled frame rate; lifetime likewise; deadline arithmetic does not drift. |
| `ProjectileEventIdentityTests.cs.proposed` | Identity is derived, not allocated: replaying a tick reproduces the same keys; two pellets of one shot never collide; ordinal wrap fails closed. |
| `ReplaySuppressionTests.cs.proposed` | The full §C5 layer × execution-mode matrix, at-most-once under replay **and** retransmission, and the cue that is never repeated on confirmation. |

The **PlayMode** tests §C5 names — `DeathIsReversibleTests`, `SplashOrderingTests`,
`ProjectileReplayTests`, `WeaponSpreadTests` — are specified in
[`MIGRATION_PLAN.md`](MIGRATION_PLAN.md) §7 but **not written here**. Each needs a live
`SimulationHost` and a sealed `ComposedStateAdapterRegistry`; writing them now would produce files
that cannot compile and cannot fail, and a test that has never failed has not been shown to detect
anything (execution map §8).

---

## The two things to read first if you read nothing else

1. **`Player.prefab` ships `destroyOnDeath: 0`** (`Assets/Resources/Prefabs/Player/Player.prefab:15996`),
   and `SmokeRunner.cs:217` asserts it. The avatar — the only predicted entity in Phase C — has never
   taken the `Destroy(gameObject)` branch. `DeathIsReversibleTests.PredictedDeathNeverDestroysANetworkObject`
   passes vacuously on a player. Finding **F1**.
2. **`Explosion.Apply` is re-entrant today**, through `Health.ApplyDamage` → `Died` →
   `VehicleRoot.OnDied` (`VehicleRoot.cs:59, :101`). G7's "fixed-capacity array" must not be a static
   scratch buffer. Finding **F3**.
