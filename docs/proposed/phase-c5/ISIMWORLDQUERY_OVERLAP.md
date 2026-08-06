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
| `NullWorldQuery` (test/bootstrap seam) | C1 | Returns `Exact` with count 0. It must NOT throw: a fixture that never expected an overlap should not fail because C5 added one. |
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
+ <the SimOverlapSphereQuery struct's field layout, IF R19 has widened the layout clause
   to cover query structs — see LAYOUT_CLAUSE_WIDENING.md>
+ <one interface member: not a const, not an enum member>
```

**Expected fingerprint movement: possibly ZERO lines**, and that is a finding rather than
a relief. The A2-006 surface is *every compile-time constant, every protocol-visible enum
member, and `PlayerMovementState`'s field layout*. A new interface method and a new struct
with no constants are **invisible to it**. So the single riskiest change in C5 — one that
alters what every peer's splash sees — passes the protocol gate without moving a byte.

That is the same hole R19 is fixing for the state structs, one layer out, and it should be
priced in the same review: **either the layout clause covers query structs too, or C5
records in the ledger that this milestone's zero-line diff is expected and why.**
