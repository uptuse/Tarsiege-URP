# F4 — the `ISimWorldQuery` overlap extension, pinned

Frontier ruling **R20(3)**: pin it exactly — query struct, ordering, result limit and
overflow metric, initial-overlap policy, and BOTH implementations.

**Status today (verified at `951fec9`):** still open, unchanged since the plan named it.
`SimulationCapabilities.cs:152-156` is:

```csharp
public interface ISimWorldQuery
{
    SimQueryResult Raycast(in SimRaycastQuery query, SimQueryHit[] results);
    SimQueryResult SphereCast(in SimSphereCastQuery query, SimQueryHit[] results);
}
```

The plan calls this *"the single largest schedule risk in C5"* and it is C5 step 2: splash
target acquisition, the deployable clearance check and the mine trigger scan all currently
reach `Physics.OverlapSphere` directly, which is SIM005 and non-deterministic in ordering.

It is a **compile break across two implementations owned by two other bundles**, so it
cannot be split across commits. Everything below lands together.

## 1. The query struct

```csharp
/// <summary>
/// A stationary overlap test. Deliberately NOT a zero-distance SphereCast: a cast has a
/// direction and a travel, and reusing it for "what is touching this point" produces a
/// query whose Direction field is meaningless and whose ordering key (travel distance) is
/// always zero — which is exactly how a tie-break gets skipped by accident.
/// </summary>
public readonly struct SimOverlapSphereQuery
{
    public readonly SimVec3 Origin;
    public readonly float Radius;
    public readonly uint LayerMask;
    public readonly SimColliderClassMask IncludedClasses;
}
```

Mirrors `SimSphereCastQuery`'s field set minus `Direction`/`MaxDistance`. Same
`IncludedClasses` discipline so a predicting client cannot see server-only colliders.

```csharp
SimQueryResult OverlapSphere(in SimOverlapSphereQuery query, SimQueryHit[] results);
```

## 2. Ordering — the part that makes it deterministic

`SimQueryHit` already carries `QuantizedDistance` and `ColliderId`, and `SimQueryOrdering`
already implements §C6's *quantized distance, then stable collider id* comparator for the
cast queries. **Overlap reuses it unchanged.**

- `QuantizedDistance` = distance from `Origin` to the hit point, through the SAME
  quantizer the casts use (`SimulationConfig.DistanceQuantumMillimetres`). Not squared, not
  raw: a second quantization rule would be a second determinism surface.
- Ties break on `ColliderId` ascending — the stable id from `SimColliderRegistry`, not an
  instance id. Two colliders at exactly equal quantized distance is the ordinary case for
  splash (a symmetric pair of walls), not a corner case.
- **Sorting happens inside the implementation, before returning.** A caller that sorts is a
  caller that can forget to.

## 3. Result limit and overflow

The caller owns the buffer, exactly as the casts do. `SimQueryResult` already distinguishes
`Exact` / `Full` / `OutputOverflow` / `SourceOverflow` (asserted by
`UnityPhysicsWorldQueryTests.ExactFullOutputOverflowAndSourceOverflowAreDistinct` and
`SimQueryOrderingTests`), and overlap must use the same four:

| Result | Meaning for overlap |
|---|---|
| `Exact` | every overlapping collider fitted |
| `Full` | count exactly equals the buffer length — indistinguishable from "one more existed"? **No:** `Full` means fitted-and-exactly-full; the implementation probes with a buffer one larger internally, as the casts do |
| `OutputOverflow` | more overlaps than the caller's buffer — **select-then-sort**, so the retained set is the canonically-SMALLEST *k*, never the first *k* the physics backend happened to report |
| `SourceOverflow` | the backend's own buffer saturated — the world is denser than the query can see, and no amount of caller buffer fixes it |

`OutputOverflow` increments `SimMetrics`' existing query-overflow counter. **Splash silently
truncating its target set is the failure mode G7 exists to prevent**, so the metric is not
optional decoration — a splash that overflows is a splash that killed a different set of
people on two peers.

## 4. Initial-overlap policy — the one real semantic choice

Unity's `Physics.OverlapSphere` reports colliders whose surface intersects the sphere,
INCLUDING one that fully contains the origin. `SphereCast` by contrast famously reports a
zero-distance, zero-normal hit for an initially-overlapping collider, and
`WorldQuerySharedSceneTests.SharedSceneOrderAndSphereInitialOverlapAreStable` already pins
that behaviour for casts.

**Overlap includes containment, and reports `QuantizedDistance = 0` for it.** Rationale: a
grenade that lands inside a bunker must damage the bunker, and "the origin is inside you"
is the nearest possible hit, so distance 0 is the honest key. Ties among several
containing colliders fall to `ColliderId`, which is why the tie-break is not optional.

**The normal is not defined for a containment hit** and callers must not read it. Splash
does not need one; the LOS check (F18) uses a separate raycast that has a real normal.

## 5. Both implementations, same commit

| Implementation | Owner | Change |
|---|---|---|
| `UnityPhysicsWorldQuery` (Runtime) | C2 | `Physics.OverlapSphereNonAlloc` into a reusable buffer, convert through `ConvertOrThrow` (so an unregistered collider is still a named `SimWorldQueryException`, not a silent skip), sort with `SimQueryOrdering`, apply the four-way result. |
| `OfflineWorldQuery` (Runtime, AI/offline) | C2 | Same, so the offline sandbox and the session agree. |
| `C1UnavailableWorldQuery` (fail-closed seam) | C1 | [C6 — the plan's "NullWorldQuery" does not exist; this is the landed type, `FailClosedSimCapabilities.cs:12`.] Keeps its pinned trivial contract. A fixture that never expected an overlap must not start failing because C5 added one. |
| Test doubles in `Assets/Tests/**` | tests | Any hand-rolled `ISimWorldQuery` implementation gains the member. **This is the compile break** — it is worth grepping for implementors before writing a line. |

## 6. What this unblocks, and what it does not

Unblocks: `Explosion.Apply`'s migration off static `Physics` (plan step 3), the deployable
clearance check, and the mine trigger scan — including the **deferred mine-slice residual
"TryPlace's raw Physics queries"**, which becomes a straightforward port once this exists.

Does **not** unblock: `Explosion.Apply`'s re-entrancy through `Health.Died` →
`VehicleRoot.OnDied` (F3, caller-owned storage) or its first-hit-only LOS test (F18). Those
are separate and stay separate.

## 7. Pre-declared fingerprint atoms

```
NONE.
```

**Expected fingerprint movement: ZERO lines. BY DESIGN, and now ruled.**

## 8. R22 — why zero is correct, and the four things that replace the gate

**Ruling R22 (binding, option b):** the A2-006 surface stays **wire/schema-scoped** — a
declared atom is *data both peers numerically share*. Widening it to query structs is
**REJECTED**, on two grounds:

1. **A schema gate cannot see behavioural drift.** The thing that would actually break a
   match is an implementation resolving overlaps in a different order, not a struct
   declaring different fields. A fingerprint over the struct would go green on the drift
   that matters and red on renames that do not.
2. **The behaviour lives outside the gate's root anyway.** `UnityPhysicsWorldQuery` and
   `OfflineWorldQuery` are Runtime/SimulationUnity types; `sim_root` covers
   `Assets/Scripts/Simulation`. Extending the clause would have produced **false coverage**
   — the most expensive kind, because it retires the vigilance that was doing the real work.

The **C2 test-pinned precedent is ratified**: query behaviour is pinned by tests, and it
always has been (`SimQueryOrderingTests`, `UnityPhysicsWorldQueryTests`,
`WorldQuerySharedSceneTests`, `OfflineWorldQueryTests`). C5 inherits that discipline rather
than inventing a gate for it.

So this milestone's ledger entry is **expected-empty**, and the four mechanisms below are
what make that claim safe rather than convenient. All four are mandatory.

### 8.1 The ledger entry: expected-empty, licensed, with its evidence attached

The overlap milestone's `FINGERPRINT_LEDGER.md` entry must show the fingerprint
**IDENTICAL** to the previous entry, marked *expected-empty BY DESIGN*, licensed by **§7 +
R22**, and carrying two proofs that an empty diff cannot supply on its own:

**(a) Compile-break completeness proof.** A grep listing every `ISimWorldQuery` implementor
that gained the member. Nothing may be missing, because a missed implementor is a compile
error, not a silent divergence — which is exactly why the completeness list is cheap
evidence. At `951fec9` the set is:

| Implementor | File | Kind |
|---|---|---|
| `UnityPhysicsWorldQuery` | `Assets/Scripts/SimulationUnity/UnityPhysicsWorldQuery.cs:20` | production |
| `OfflineWorldQuery` | `Assets/Scripts/Runtime/AI/OfflineWorldQuery.cs:18` | production |
| `C1UnavailableWorldQuery` | `Assets/Scripts/SimulationUnity/FailClosedSimCapabilities.cs:12` | fail-closed seam (the plan calls this "NullWorldQuery"; that name does not exist in the tree) |
| `EmptyWorldQuery` | `Assets/Tests/PlayMode/C3AvatarAggregateReplayPlayModeTests.cs:20` | test double |
| `FlatWorld` | `Assets/Tests/PlayMode/GroundProbeDerivedCachePlayModeTests.cs:13` | test double |
| `NoopWorld` | `Assets/Tests/PlayMode/PhaseC1SimulationHostPlayModeTests.cs:20` | test double |
| `NoopWorld` | `Assets/Tests/EditMode/SimulationDurabilityTests.cs:250` | test double |
| `NoopWorld` | `Assets/Tests/EditMode/Simulation/PhaseC1SimulationHostTests.cs:20` | test double |

Eight, three of them production. The entry regenerates this list at landing time rather
than copying it — an implementor added between now and then must appear.

**(b) Substitute pinning evidence, named and counted, nonzero.** *An expected-empty entry
with no named substitute evidence is the hole, undocumented.* The entry states the
conformance suite's fixture count and pass count, plus the inherited pins it extends:

| Fixture | Cases today | Pins |
|---|---:|---|
| `SimQueryOrderingTests` | 5 | `TiedDistancesUseStableColliderId`, `ExactFullAndOutputOverflowAreDistinct`, `InvalidDistancesAreRejected` (×3 cases) |
| `UnityPhysicsWorldQueryTests` | 2 | `ExactFullOutputOverflowAndSourceOverflowAreDistinct`, `PredictorFiltersServerOnly` |
| `OfflineWorldQueryTests` | 4 | nearest-first with valid synthetic ids, result limit + overflow, ground-probe sphere shape, miss-is-zero |
| `WorldQuerySharedSceneTests` | 1 | `SharedSceneOrderAndSphereInitialOverlapAreStable` — the initial-overlap pin §4 extends |

**Zero is not an acceptable count in that table.** If the conformance suite reports no
tests, the milestone has no evidence at all and the empty diff is meaningless — the same
false green the test policy warns about ("a filter matching nothing reports 0 failed").

### 8.2 The shared conformance suite — a mandatory C5 deliverable

One **implementation-parameterized** fixture set, run against **every** production
`ISimWorldQuery`. Not per-implementation copies: copies drift, and the drift is invisible
precisely because each copy passes its own tests.

Fixtures, each asserted identically for every implementation:

| # | Fixture | Asserts |
|---|---|---|
| 1 | §C6 ordering | results ascend by `QuantizedDistance` |
| 2 | **equal-quantized-distance tie** | two colliders at the same quantized distance order by `ColliderId` ascending — the ordinary case for splash, not a corner case |
| 3 | containment | a collider containing the origin reports `QuantizedDistance == 0` and is ordered first; its normal is not read |
| 4 | four result classes | `Exact`, `Full`, `OutputOverflow`, `SourceOverflow` are each producible and distinct |
| 5 | **select-then-sort under `OutputOverflow`** | the retained set is the canonically-SMALLEST *k*, not the first *k* the backend reported — proven by seeding hits whose backend order is the reverse of canonical order |
| 6 | unknown collider | still raises a **named** `SimWorldQueryException`, never a silent skip |

`C1UnavailableWorldQuery` keeps its **pinned trivial contract** (fail-closed / empty), and
that pin is part of the suite too — a fail-closed seam that silently starts answering is
its own bug.

> **A future implementation that cannot drop into this suite does not land.** That is the
> rule the ruling buys with the rejected gate: a server-side or replay-side
> `ISimWorldQuery` is conformant by construction or it is not merged.

### 8.3 The v6 history row records a semantic fence

`protocol-history.tsv` row 2 is the precedent for a note that carries meaning rather than
a digest (it explains what the C2+C3+C4 freeze changed and why the golden moved). The v6
row must state the fence in the same spirit:

> *v6 peers resolve splash, deployable clearance and mine-trigger scans through the
> deterministic overlap contract; v5 peers do not. The fingerprint does not encode this —
> the contract is behavioural and pinned by the shared conformance suite — so the version
> boundary is the only place a reader can learn it.*

Without that sentence the history says v5 and v6 differ by a health-state layout and
nothing else, which is true of the fingerprint and false about the game.

### 8.4 The armed tripwire — what makes "expected-empty" falsifiable

The overlap's **only numeric shared input is `SimulationConfig.DistanceQuantumMillimetres`**,
and that constant is already fingerprint-visible (it is the sixth `SimulationConfig` field,
landed at v2). Every other input to an overlap is local geometry.

So: **if the extension ever needs its own quantum, radius bound, or result-limit constant,
that constant lands in `Assets/Scripts/Simulation` and the ledger diff goes non-empty and
unlicensed — and R17's STOP fires.** The expected-empty claim is therefore falsifiable by
the very mechanism that would otherwise have waved it through, which is the property that
makes it safe to assert at all.

A reviewer checking this milestone should ask exactly one question: *did anything numeric
that both peers must agree on enter the Simulation assembly?* If no, empty is right. If
yes, the ledger already said so.
