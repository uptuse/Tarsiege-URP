# C7 — capturing the projectile COLLECTION (the §C10 contract-1 gap)

**Review condition C7.** `ProjectileState.cs.proposed` captures one projectile. Nothing
captures the SET. §C10 contract 1 says a capture must be complete: restore a snapshot and
the world is the world that was captured. A per-entity adapter cannot deliver that on its
own, because **the set of live projectiles is itself state** — how many exist, and which —
and a rollback that restores three rockets' positions into a world that currently holds
four has restored nothing.

**This must exist before milestone 5.** It is the difference between "projectiles roll
back" and "each projectile that still exists rolls back".

---

## 1. Where the set lives — and the argument, not just the answer

Two candidate homes.

**(a) Per-shooter aggregate, the `PackControllerState` precedent.** Each shooter's
component owns its projectiles, exactly as `PackController` owns its deployables:
`_deployed` list, `DeploySequence`, `DeployedEntities[]`, all inside `PackControllerState`
and captured through the shooter's own adapter.

**(b) System-level.** One `ProjectileSystem` owns every live projectile and captures one
flat collection through an adapter of its own.

**This proposal takes (a), per-shooter, for three reasons and against one real cost.**

1. **The sequence lives there already.** A projectile's identity derives from
   `(shooter, commandSequence, pelletIndex)`. The shooter's command sequence is the
   counter, and `PackControllerState.DeploySequence` is the landed precedent for capturing
   exactly such a counter beside the entities it minted. A system-level set would capture
   the entities in one place and their minting counter in another, and the two would have
   to be restored consistently — a coupling with no owner.
2. **Restore ordering falls out for free.** The reconcile rule (§3) needs the counter and
   the entity list restored together, in that order. Inside one struct that is a sequence
   of statements. Across two adapters it is an ordering constraint between adapters, and
   `C3AvatarStateAdapterSetTests` seals adapter order by stable id precisely because such
   constraints are how a restore silently half-applies.
3. **It matches how the world is torn down.** A disconnecting player's adapter goes with
   them. Under (b) their in-flight rockets outlive their shooter in the system's set and
   something must notice; under (a) the set dies with the owner, which is what the landed
   `NetworkPlayerOwnership.OnNetworkDespawn` -> `UnregisterAvatar` path already does.

**The cost, stated: a projectile with no live shooter has no home.** A rocket fired by a
player who disconnects mid-flight is orphaned under (a). Three answers, and this proposal
takes the third:

- despawn it on shooter loss — changes gameplay (a fired rocket should land);
- reparent it to a system-level orphanage — reintroduces (b) for the rare case, with all
  of (b)'s coupling and none of its simplicity;
- **let it fly, uncaptured, and say so.** An orphaned projectile is outside the capture
  contract from the moment its shooter leaves. It still damages, because the server still
  ticks it; it is simply not in any snapshot, so a rollback across the disconnect does not
  restore it. That window is bounded by the projectile's own lifetime (`ExpiryTick`) and
  the rollback window is 16 ticks, so the overlap is a fraction of a second in which a
  rollback would have to cross a disconnect. **Named, bounded, and accepted** — the
  alternative is a permanent structural cost for a case measured in ticks.

> If a reviewer rejects the third answer, the correct fallback is (b) wholesale, not a
> hybrid. A hybrid means two capture paths for one entity type, and the bug it produces is
> a projectile captured twice or not at all depending on when its shooter left.

---

## 2. The state and its codec

Appended to `PackControllerState` — the shooter component already captured — rather than a
new struct with a new component id. Same precedent, same adapter, one more section.

```csharp
// PROPOSED addition to PackControllerState (schema v3 -> v4)
[SimField(SimFieldClass.SimState)] public ulong ProjectileSequence;   // the minting counter
[SimField(SimFieldClass.SimState)] public byte  ProjectileCount;      // count PREFIX
[SimField(SimFieldClass.SimState)] public ulong[] ProjectileEntities; // exactly ProjectileCount entries
```

**Count-prefixed, fixed ceiling, and the ceiling is a protocol constant.**
`MaxProjectilesPerOwner = 32` mirrors `PackControllerState.MaxDeployedEntities`: a fixed
capture capacity is what makes the codec's byte size a constant, and a constant byte size
is what the R19 size-arithmetic rule can check. A count prefix rather than a sentinel,
because a sentinel value is a value some future entity id could legitimately hold.

Codec shape follows `PackControllerStateCodec` exactly: header, scalars, count, then
`ProjectileCount` ids — and the **unused tail is written as zeroes and required to BE
zeroes on decode**, which is the landed `pack.deployed_overflow` / non-canonical-padding
discipline (`C4DeployableIdentityTests.StateV3CodecRoundTripsIdentitiesAndRejectsMalformedPayloads`
already proves that rejection for the deployable half).

Validation, mirroring the landed pack rules:

| Code | Condition |
|---|---|
| `projectile.count_overflow` | `ProjectileCount > MaxProjectilesPerOwner` |
| `projectile.zero_entity` | any captured id is 0 |
| `projectile.duplicate_entity` | the same id twice |
| `projectile.entity_not_spawned` | an id without the bit-50 spawned-namespace bit |

The last one is new relative to the pack precedent and is worth having: a projectile id is
always derived through `SimulationSpawnedEntityIds`' namespace, so an id without the bit is
a corrupted or foreign capture, not a projectile.

---

## 3. Iteration and hash order — §C6, EntityId ascending

**The captured array is sorted by `EntityId` ascending, always.** Not spawn order, not
array order.

Spawn order is the order the shooter fired, which is deterministic *for one peer* and is
exactly what a rollback perturbs: replay a tick, and a projectile that spawned before a
rollback can be re-derived after one that did not. Sorting by the derived id gives a total
order that depends on nothing but identity, so two peers holding the same set hash the same
bytes.

This governs three things and they must not diverge:

1. **capture order** — the array as written;
2. **hash order** — `AppendExact` walks the same array in the same order;
3. **tick iteration order** — the system advances projectiles in this order too, because
   two projectiles that damage the same target in one tick must resolve in a peer-stable
   order (the same argument as `DamageResolution`'s, one level up).

---

## 4. Reconcile before the counter resets

Restore follows the landed `PackController.RestoreDeployables` shape, comment and all:

> *"Reconcile BEFORE the counter resets: the despawn requests consume live sequence
> numbers, so they can never re-derive a request the original spawns already spent."*

Order, exactly:

1. **Despawn** every live projectile absent from the restored set — this consumes fresh
   request sequences from the CURRENT counter, which is why it must happen first.
2. **Then** `ProjectileSequence = state.ProjectileSequence`.
3. **Then** rebuild the tracked list from the restored ids, dropping any that no longer
   resolve (despawned between capture and restore — normal, not an error).

Get (1) and (2) the wrong way round and a despawn request re-derives a sequence a spawn
already spent; the lifecycle service keys idempotence on the sequence alone and swallows
it, leaving a projectile that is live in the world and absent from every snapshot.

**A rolled-back projectile un-spawns** — the C4 item-6 precedent, live-proven for
deployables (`C4DeployableIdentityTests.RollbackAcrossASpawnDespawnsTheSpawnedDeployable`).
The C5 test is that test with a rocket.

---

## 5. Layout-clause governance

`PackControllerState` gains its `state_struct` row at THIS milestone, not at milestone 0:

```
state_struct    PackControllerState    PackControllerStateCodec    ByteSize    header
```

The fifth column is the framing (R23bis): `PackControllerStateCodec` calls
`SimStateBytes.WriteHeader`, so the packed-size rule adds `HeaderSize` before comparing.
A four-column row is malformed.

Milestone 0 ships the mechanism with the existing single row only (see
`LAYOUT_CLAUSE_WIDENING.md` §"Sequencing"); a struct joins the clause in the milestone that
changes it, together with its golden row at the v6 ritual. Adding the row here means the
three new fields arrive INSIDE the fingerprint, which is the entire point of R19 landing
before any struct change.

---

## 6. Pre-declared fingerprint atoms

```
+ const PackControllerState.MaxProjectilesPerOwner=32
~ const PackControllerState.CurrentSchemaVersion=3  ->  4
~ const PackControllerStateCodec.ByteSize=<current>  ->  <current + 8 + 1 + 32*8>
+ field PackControllerState[n]   SimState ulong   ProjectileSequence
+ field PackControllerState[n+1] SimState byte    ProjectileCount
+ field PackControllerState[n+2] SimState ulong[] ProjectileEntities
+ <the rest of PackControllerState's existing field layout, which becomes visible the
   moment this struct gains its state_struct row — a coverage diff, not a change>
```

The last line is the one a ledger reviewer must not mistake for a change: those fields
have existed since C3. They enter the surface here because the struct enters the clause
here. The entry must license them as coverage, and the diff must be checked field-by-field
against the landed struct to prove nothing moved while it became visible.
