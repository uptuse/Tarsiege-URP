# C5 — file-by-file migration plan, argued against the tree

**Against:** working tree at `32b2318` (dirty), 2026-08-01.
**AMENDED 2026-08-06 against `951fec9`** per frontier ruling R21 — §0's premise is stale:
C1, C2, C3 and C4 have all LANDED. Amendments marked **[R21]**. The findings index gains
F21 and F22.
**Contract anchors:** §C5 (three layers, the confirmation frontier, the event key) · §C6 (canonical
ordering, classification, centralized lifecycle) · §C7 (deterministic randomness) · §C8 (content and
protocol compatibility) · §C11 (entity policy) · §C13 (diagnostics) · §C16 (despawn ordering).
**Decomposition anchor:** [`MULTIPLAYER_C_EXECUTION_MAP.md`](../../MULTIPLAYER_C_EXECUTION_MAP.md)
§2/C5, §1.3 (file ownership), §5.1 (migration order), §5.2 (clock partition), G7.

This plan does not re-open a settled contract. Where it disagrees with the execution map it says so
and files a finding; a finding is an observation about the tree, not an amendment.

---

## 0. Standing — what C5 is being planned *on top of*

C1, C2, C3 and C4 have **not landed**. Verified:

```
Assets/Scripts/SimulationUnity/           → does not exist
Assets/Scripts/Runtime/Simulation/        → does not exist
IComponentStateAdapter implementations    → exactly one (PlayerMotorStateAdapter, ComponentTypeId 1)
Health.cs                                 → no [SimField] attributes
```

So every C5 edit below is stated in two parts: **the C5 change** and **the precondition it consumes**.
Where the precondition is not merely "C3 landed" but "C3 landed *and produced a surface C5's map never
names*", that is a finding. There are five of those (F4, F5, F6, F8, F20) and they are the reason this
document exists rather than a checklist.

### 0.1 Findings index

| # | Finding | Severity |
|---|---|---|
| **F1** | `Player.prefab` has `destroyOnDeath: 0`. C5's headline test passes vacuously on the avatar. | **blocks the proof** |
| **F2** | `Explosion.Apply` has three callers outside C5's ownership, two of them Phase F. Its signature cannot take a `SimContext`. | **blocks the design** |
| **F3** | `Explosion.Apply` is re-entrant through `Health.Died` → `VehicleRoot.OnDied`. A static scratch buffer corrupts. | **blocks the design** |
| **F4** | `ISimWorldQuery` has no overlap query. Splash cannot migrate. The interface is owned by no C bundle. | **blocks the design** |
| **F5** | `PlayerMotor.cs:495` calls `Health.ApplyDamage`, and §1.3 says no third bundle touches `PlayerMotor.cs`. | ownership collision |
| **F6** | `ProjectileWeaponDef.cs` is the projectile spawn site and is not in C5's owned-file list. | ownership gap |
| **F7** | `ProjectileSweep`'s `Physics.SphereCast` is billed to `Projectile.cs` but serves `HomingMissile` too. | evidence gap |
| **F8** | `ObjectPool.Rent`/`Return` is invisible to SIM003. The lifecycle migration produces **zero** lint movement. | evidence gap |
| **F9** | `RegistryOf<T>.Items` is spawn-order dependent and drives three C5 decisions. | determinism |
| **F10** | `HitscanWeaponDef.cs:88` sorts by raw float distance with no tie-break, via unstable `Array.Sort`. | determinism |
| **F11** | `BeamWeaponDef.PaintedPoint` and `MissileLock.LockWarning` are static mutable state no SIM rule sees. | determinism |
| **F12** | `DeployableWeaponDef._liveByOwner` is mutable state on a **ScriptableObject asset**. | determinism |
| **F13** | `HomingMissile._seducedRolls` is a `HashSet<Flare>` keyed on object identity — not capturable. | determinism |
| **F14** | The flare-seduction roll needs a *derived* action sequence, or replay rerolls it. | determinism |
| **F15** | `perActionOrdinal` must be derived from canonical order. A counter is not rollback-safe. | determinism |
| **F16** | Suppressing `Health.Changed`/`Damaged` changes four presentation subscribers' behaviour. | behaviour |
| **F17** | `destroyOnDeath` becomes dead configuration on ~10 prefabs, and `SmokeRunner.cs:217` asserts it. | behaviour |
| **F18** | `Explosion`'s LOS test is first-hit-only. Canonical ordering can change which hit is first. | behaviour |
| **F19** | `Projectile.OnImpact` branches on `GetComponentInParent<Health>()`; `SimQueryHit` carries no damageable bit. | design gap |
| **F20** | `Health.damageModifier` is a `Func<>` field. It is not capturable and it is order-sensitive. | design gap |
| **F21** | `HealthState` already LANDED (C3) with `{Current, Team, MaxHealthAtCapture}`, ByteSize 11 — a different shape from this plan's three-field design. **Resolved by ruling R18: MERGE, append C5's two fields after C3's three; ByteSize 11→27, schema 1→2.** See [`simulation/HealthState.cs.proposed`](simulation/HealthState.cs.proposed). | **was blocking; resolved** |
| **F22** | "A2 stays all-eight-zero" and "one version bump at the end of the bundle" cannot both hold: every C5 helper moves the fingerprint (measured — one added const moved `8f8bd817ce0cd718` → `d807ecfd0f949d54`). **Resolved by ruling R17: the deferral is ratified and priced by [`FINGERPRINT_LEDGER.md`](FINGERPRINT_LEDGER.md); one unexplained surface line is a STOP.** | **was blocking; resolved** |

---

## 1. Preconditions C5 consumes but does not create

| Precondition | Created by | What C5 needs from it | If it is missing |
|---|---|---|---|
| A tick that runs | C1 `SimulationHost` | A `SimContext` at `ProjectilesAndCollisions` and `DamageImpulseAndDeathState`. | Projectiles keep `Update`; nothing in this plan applies. |
| `ISimWorldQuery` **with an overlap query** | C2 — *but see F4* | Splash target acquisition; the deployable clearance check; the mine trigger scan. | `Explosion` cannot leave static `Physics`. **The single largest schedule risk in C5.** |
| `SimColliderRegistry` | C2 | `StableColliderId` for the §C6 tie-break; `EntityId` for splash dedupe. | Damage order has no stable secondary key and G7 is unfixable. |
| `HealthStateAdapter` carrying `Current` | C3 (attributes) + this directory (adapter) | Capture across a death. | The death round-trip test cannot be written. |
| `IEntityLifecycle` | C4 | Despawn; projectile spawn identity. | `Destroy` cannot be deleted from `Health.cs:97`. |
| `CommittedEventLog` + `CommitAdapter` | C4 | The destination for the three layer-3 events C5 records. | C5's recorded events go nowhere and the kill feed dies. |
| `LocalCuePolicy` | C4 | Layer 2b for `ImpactPresentation.Spawn`, `FxUtil.Spawn`. | Impact VFX re-fires on every rollback. |

> **The plan's own edge, restated:** C4 → C5 exists because *"no state restore can undo a `Destroy`"*.
> Everything below assumes C4 built the destination and C5 only moves callers. A C5 that also builds
> mechanism cannot be reviewed (execution map §C4 lint-delta note).

---

## 2. File-by-file

Read each row as: **today** → **after** → **anchors** → **hazards** → **what must not change**.

### 2.1 `Assets/Scripts/Runtime/Core/Health.cs` — the split

Baseline debt: `SIM003: 1` (`:97`), `SIM004: 2` (`:91`, `:96`). C3 lands `[SimField]` first; C5 owns
behaviour. Merge rule from §1.3: **attributes land first, always.**

The map's five-row split table is correct and is not re-derived here. What it does not say:

| Line | Today | After | Note |
|---|---|---|---|
| `:76-80` | `if (!IsAlive) return;` | **Unchanged.** | Dead-but-repairable objects still absorb hits silently. This early return is also what makes the layer-1 mutation idempotent across a replay that re-enters at 0 hp. |
| `:81-83` | `TypeMultiplier` · `selfInflicted ×0.5` · `damageModifier` | **Layer 1**, unchanged. | `damageModifier` is a `Func<DamageInfo,DamageInfo>` — **F20**. It is a delegate field, so it is not capturable and cannot be `[SimField]`-classified as anything but `Presentation`, which is a lie. Its only producer today is the shield pack. C5 must either (a) classify it `SimConfig` and assert it is rebound identically on restore, or (b) move the shield modifier into an explicit ordered modifier list with stable IDs. **(b) is correct and is Phase F scope**; C5 must record (a) with a test that asserts the delegate is non-null after restore whenever it was non-null at capture. Do not leave it undecided. |
| `:85` | `Current = Mathf.Max(0f, Current - info.amount)` | **Layer 1.** Always re-executed. | Becomes the `HealthState.Current` field. |
| `:86-87` | `Damaged?.Invoke` · `Changed?.Invoke` | **Layer 1, suppressible.** | **F16** — see §3. |
| `:89-91` | `lethal` + `RaiseDamageDealt` | **Layer 3**, recorded. | `IsPlayerSourced` (`:102-115`) walks `RegistryOf<PlayerAvatar>.Items` — **F9**. It is a *local presentation predicate* ("is this the local player's damage, for the hit marker"), so once the raise becomes a recorded event it should be evaluated **in the commit adapter**, not in simulation. That deletes the registry walk from the tick, which is the real win here and the map does not mention it. |
| `:93-96` | `Died?.Invoke` · `RaiseObjectDestroyed` | **Layer 3**, recorded. | The event key's `sourceEntity` is the *victim*, not the killer — `GameEvents.ObjectDestroyed` is `(victim, killingBlow)`. Getting this backwards makes two simultaneous kills by one shooter collide on one key. |
| `:97` | `if (destroyOnDeath) Destroy(gameObject)` | **Deleted.** | **F1**, **F17**. |

**New surface** (consumed by `runtime/HealthStateAdapter.cs.proposed`):

```csharp
public SimTick DeathTick { get; private set; }          // 0 = alive; latched on the lethal tick
public SimTick DespawnCommitTick { get; private set; }  // 0 = not committed; authority only
public bool IsDead => DeathTick.Value != 0UL;
public HealthState CaptureSimulationState();
public void RestoreSimulationState(in HealthState state);
```

`IsAlive` stays `Current > 0f`. It must **not** become `!IsDead`: `Repair` (`:118-125`) revives past
a threshold while `Current` is already above zero for one frame, and the two predicates are not the
same during that window. Changing it silently changes revive behaviour on generators and switches.

**F1 — the vacuous-test problem.** `Assets/Resources/Prefabs/Player/Player.prefab:15996` ships
`destroyOnDeath: 0`, set by `PrefabForge.cs:580` ("RespawnManager keeps the corpse then respawns")
and asserted by `SmokeRunner.cs:217-218`. So on the avatar, `Health.cs:97` has **never** fired.
Consequences:

- `DeathIsReversibleTests.PredictedDeathNeverDestroysANetworkObject` on a player asserts something
  that was already true before the bundle. It cannot fail. It must either be built on an entity with
  `destroyOnDeath = true` — `Drone.prefab`, `Dep_Mine.prefab`, `Dep_Satchel.prefab` are the three in
  `Assets/Resources` — or assert `health.destroyOnDeath == true` as a **precondition of the test
  body**, so the day someone flips the prefab the test errors instead of passing.
- The *actual* irreversibility on the avatar path is `RespawnManager.cs:139` (`Destroy(dead.gameObject)`
  after `respawnDelay`), reached from `Died` at `:90`. C5's failure mode (c) names `:63 :111 :139`;
  this plan agrees and adds that **`:139` is the only one of the three on the death path** — `:63` is
  session takeover and `:111` is the match world reset, both of which are deliberate teardown, not
  death.

**F17 — dead configuration.** After `:97` is deleted, `destroyOnDeath` is read by nothing. It stays
serialized on 12 prefabs and is written by `PrefabForge.cs` at `:580 :1567 :1688 :1708 :1878 :1943
:2223`, `ArchitectureForge.cs:1126`, `VehicleRoot.cs:43`, `TargetDummy.cs:43`,
`CompanionDroneManager.cs:121`, and `B1ScenarioCoordinator.cs:483`. Leaving a live-looking switch that
does nothing is worse than removing it. **Decision required in the C5 PR, recorded, not deferred.**
The recommended decision, and why:

> Keep the field, rename its meaning: `destroyOnDeath` becomes the entity's **despawn-on-commit
> policy** — it selects whether a *committed* death despawns the entity or leaves it at 0 hp
> (the disabled-repairable pattern). That preserves every current prefab value's intent, keeps
> `SmokeRunner.cs:217` meaningful and passing, keeps `Generator`/`RepairableSwitch` working, and
> costs one doc comment. It must then be `[SimField(SimFieldClass.SimConfig)]` and enter the §C8
> content hash — see [`PROTOCOL_AND_CONTENT_VERSIONS.md`](PROTOCOL_AND_CONTENT_VERSIONS.md) §3.

**F5 — the ownership collision.** `PlayerMotor.cs:495` calls `_health.ApplyDamage` for fall damage,
mid-tick. §1.3: *"**No third bundle touches `PlayerMotor.cs`.**"* C5 changes `ApplyDamage`'s effect
(no `Destroy`, events recorded not raised) but not its signature, so the call site **compiles
unchanged** — which is exactly the trap. Fall damage becomes a layer-1 mutation plus a layer-3
recorded death emitted from `MovementSubstep1/2` rather than `DamageImpulseAndDeathState`, so its
event key carries the wrong stage ordering relative to splash deaths in the same tick. Options:

- **(a)** C5 files it as a follow-up and the tick-order anomaly ships. Cheapest, and wrong: the map's
  own §C5 anchor puts death state at stage 7.
- **(b)** C1 or C2, which *do* own `PlayerMotor.cs`, add a one-line deferral — the motor records a
  pending self-damage intent, drained at `DamageImpulseAndDeathState`. **Recommended.** The exact
  anchor is in [`EXISTING_FILE_EDITS.md`](EXISTING_FILE_EDITS.md) §6 so whichever bundle takes it has
  the line, and C5's PR cites it as a precondition rather than sneaking the edit in.

---

### 2.2 `Assets/Scripts/Runtime/Weapons/Explosion.cs` — G7

Baseline: `SIM005: 2` (`:25` `OverlapSphere`, `:57` `Linecast`). No SIM001, no SIM002, no SIM003/4 —
`Explosion` is pure resolution, which is why it is the right place to make ordering canonical.

**F2 — the signature is not C5's to change.** `Explosion.Apply(Vector3, float, float, float,
DamageType, Team, GameObject)` has six callers:

| Caller | Bundle | Anchor |
|---|---|---|
| `Projectile.Detonate` | C5 | `Projectile.cs:188` |
| `HomingMissile.Detonate` | C5 | `HomingMissile.cs:173` |
| `DeployableMine.Detonate` | C5 | `DeployableMine.cs:56` |
| `PackController.DetonateSatchel` | C3 + C5 (§5.2 lists `PackController` under both) | `PackController.cs:281` |
| `VehicleRoot.OnDied` | **Phase F** | `VehicleRoot.cs:101` |
| `MeteorShowerEvent` | **Phase F** | `MeteorShowerEvent.cs:136` |

Adding a `in SimContext` parameter breaks the two Phase-F callers, which C5 does not own and §C14
says must not be migrated ahead of their feature's slot. The resolution is an **overload pair**, not
a signature change:

```csharp
// New. The migrated path. Deterministic, ordered, context-bound.
public static void Apply(in SimContext ctx, in ExplosionRequest request, SplashTargetSet targets);

// Existing signature. Kept verbatim, marked as the pre-boundary path, and implemented by
// building an ExplosionRequest and calling the above with the ambient (Phase-F) query.
public static void Apply(Vector3 center, float damage, float radius, float impulseNs,
    DamageType type, Team team, GameObject source);
```

That is deliberately *not* `[Obsolete]`: an obsolete warning on two legitimately-deferred Phase-F
callers is noise that trains people to ignore the attribute. It is a doc comment plus an
`A2`-registry row naming the two remaining callers, so the count can only go down.

**F3 — re-entrancy.** `Explosion.Apply` → `health.ApplyDamage` (`:73`) → `Died?.Invoke` (`Health.cs:95`)
→ `VehicleRoot.OnDied` (`VehicleRoot.cs:59`) → `Explosion.Apply` (`VehicleRoot.cs:101`). This is a
live path today: a splash that kills a vehicle detonates that vehicle *inside* the outer splash loop.
G7's "fixed-capacity array" must therefore be **caller-owned**, never a static or instance scratch
buffer. `simulation/DamageResolution.cs.proposed` takes storage as a constructor argument for exactly
this reason, and `DamageOrderingTests.ReentrantResolutionDoesNotShareStorage` is the guard.

A secondary consequence: the recursion depth is unbounded in principle (vehicle kills vehicle kills
vehicle). Today it terminates because `_exploded` latches per `VehicleRoot`. Under C5 the same latch
must be `SimState`, or a rollback re-enters a chain that already ran. That is Phase F's file; C5
records it and does not touch it.

**F4 — `ISimWorldQuery` cannot express this query.** The interface ships exactly one method:

```csharp
int Raycast(in SimRaycastQuery query, SimQueryHit[] results);   // SimulationCapabilities.cs:70
```

`Explosion.cs:25` needs an overlap-sphere, and the distance it sorts on is
`Vector3.Distance(center, col.ClosestPoint(center))` (`:37`) — a closest-point distance, not a ray
distance. Neither exists. Required addition, in `Assets/Scripts/Simulation/SimulationCapabilities.cs`:

```csharp
public readonly struct SimOverlapQuery { SimVec3 Center; float Radius; uint LayerMask; ushort ResultLimit; }
int OverlapSphere(in SimOverlapQuery query, SimQueryHit[] results);   // QuantizedDistance = closest-point
```

**No C bundle owns this file for that purpose.** C1 owns `SimCommandQueue.cs` (new); C2 owns
`SimQueryOrdering.cs` (new) and `SimulationUnity/**`; nobody is assigned `SimulationCapabilities.cs`.
Adding a method to `ISimWorldQuery` also breaks C1's `NullWorldQuery` and C2's
`UnityPhysicsWorldQuery`, so it is a three-bundle edit. Anchors and the ownership proposal are in
[`EXISTING_FILE_EDITS.md`](EXISTING_FILE_EDITS.md) §1. **This is the item most likely to be discovered
mid-C5 and patched badly.**

**F18 — LOS semantics.** `Physics.Linecast` (`:57`) returns the **closest** hit, and the code applies
`×0.25` only if that one hit belongs to a different root than the target (`:60`). Under canonical
ordering, "closest" becomes "smallest quantized distance, then smallest `StableColliderId`", so two
colliders inside one distance quantum can swap which one is first. Where the target's own collider
and a wall tie, the falloff flips between `1.0` and `0.25` — a 4× damage difference. Mitigations, in
order of preference:

1. Keep the *semantic* rather than the *mechanism*: ask the query for all hits in the segment and
   apply `×0.25` if **any** hit belongs to an entity other than the target. This is strictly more
   stable, and differs from today only in the tie case, which is precisely the case that has no
   defined answer today.
2. Use a finer quantum for the LOS query than for the splash ordering.

**(1) is the recommendation** and it is a declared behaviour change — see §3.

**The ordering rewrite.** `Dictionary<Health, Entry>` (`:30`) → `SplashTargetSet`:

- dedupe by `EntityId`, keeping the **nearest** collider, tie-broken by smaller `StableColliderId`
  (today `:38` keeps the first-seen on an exact float tie, which is `Physics.OverlapSphere` order);
- ordered by `(QuantizedDistance, StableColliderId)` — §C6 verbatim;
- **fixed capacity**, and overflow is **select-then-sort**: the *k* nearest by canonical order, never
  the first *k* returned by the query. C2's failure mode (c) names this exact trap and it applies
  identically here;
- overflow increments an `ISimDiagnostics` counter and is a declared, tested outcome.

Result limit: `SplashTargetSet.DefaultCapacity = 32`. Justification, not a guess — the largest splash
in the tree is the satchel (`PackController.SatchelRadius`) and the vehicle explosion
(`VehicleRoot.cs:101`); 32 damageable entities inside one blast is already a scenario nobody has built
a map for, and the number must be a `SimulationConfig` value so §C8 hashes it
([`PROTOCOL_AND_CONTENT_VERSIONS.md`](PROTOCOL_AND_CONTENT_VERSIONS.md) §2).

---

### 2.3 `Assets/Scripts/Runtime/Weapons/Projectile.cs`

Baseline: `SIM001: 7` (`:93 :94 :96 :110 :113 :118 :129`), `SIM005: 1` (`:35`).

| Concern | Today | After |
|---|---|---|
| Clock | `_launchTime`/`_fuseAt`/`_dieAt` as `Time.time` floats | `LaunchTick`/`FuseTick`/`DieTick` as `SimTick`. `simulation/ProjectileState.cs.proposed` + `ProjectileClockTests`. |
| Drive | `Update()` (`:107`) | `ISimSystem` at `SimStage.ProjectilesAndCollisions`. |
| Sweep | `ProjectileSweep.Sweep` → `Physics.SphereCast` (`:35`) | `ISimWorldQuery.Raycast` with a sphere radius — **which `SimRaycastQuery` cannot express.** It has no radius field. Second interface gap, same file, same anchor as F4. |
| Despawn | `ObjectPool.Return` (`:228`) | `IEntityLifecycle.Despawn`. |
| Impact cue | `ImpactPresentation.Spawn` (`:227`) | Layer 2b via C4's `LocalCuePolicy`. |
| Detonation | `Explosion.Apply` (`:188`) / direct `ApplyDamage` (`:200`) | The `SimContext` overload; identity from `ProjectileEventIdentity`. |

**F19 — the damageable branch.** `:160` reads
`hit.collider.GetComponentInParent<Health>() != null` to choose detonate-vs-bounce, and `:196` reads
it again to apply damage. `SimQueryHit` carries `EntityId` and `SimColliderClass` but **no damageable
bit and no component handle**. Two ways out:

- add `SimColliderClass.Damageable`? — no: the class enum is a *prediction policy* axis (§C6's table),
  and overloading it with a damage axis makes both unusable;
- resolve `EntityId → Health` through the C2 `SimColliderRegistry`'s entity map. **Recommended**, and
  it is the same lookup `Explosion` needs, so it is one helper not two.

Note the ordering subtlety this creates: today the *collider* decides, tomorrow the *entity* decides.
A projectile hitting a non-damageable child collider of a damageable entity currently detonates
(because `GetComponentInParent` walks up); entity resolution preserves that. A projectile hitting a
damageable-looking collider whose `Health` sits on a *sibling* root currently bounces; entity
resolution also preserves that. Verified equivalent — record it, because it looks like a change and
is not.

**Deadline arithmetic — the part that is easy to get subtly wrong.** `:94` reads
`Time.time + def.fuseSeconds`, and `def.fuseSeconds` is a float on a ScriptableObject. Converting to
ticks must be **round-half-away-from-zero at launch**, once, into `FuseTick`, and never recomputed —
recomputing `LaunchTick + Seconds*Rate` each tick reintroduces float drift and makes a 30-tick fuse
fire at 29 or 31 under a different `LaunchTick`. `ProjectileState.FromLaunch` does the conversion in
exactly one place and `ProjectileClockTests.FuseTickIsComputedOnceAtLaunch` is the guard.

`:129` `bool ignoreOwner = Time.time - _launchTime < 0.15f` becomes `tick < LaunchTick + 9`
(0.15 s × 60 Hz = 9 ticks). **This is a behaviour change of up to 8.3 ms** in owner pass-through and
must be declared (§3), not slipped in as rounding.

---

### 2.4 `Assets/Scripts/Runtime/Weapons/HomingMissile.cs`

Baseline: `SIM001: 4` (`:44 :67 :70 :113`), `SIM002: 1` (`:152`).

**F7.** `HomingMissile` shows `SIM005: 0` — but it calls `ProjectileSweep.Sweep` (`:114`), whose
`Physics.SphereCast` is billed to `Projectile.cs:35`. The map's *"SIM005 → 0 for the weapons set"*
is therefore satisfiable by editing `Projectile.cs` alone while `HomingMissile` still reaches PhysX
through a shared static. The lint delta is not evidence for this file; the parity test is.

**F14 — the seduction roll.** `:152` `Random.value < flareSeductionChance`, inside
`if (_seducedRolls.Add(flare))` (`:150`) — *one roll per flare per missile, ever*. §C7 assigns
homing-flare seduction to a deterministic stream by name. `RngStream.Ai` is the right stream
(§C5's map says `RngStream.Ai`; §C7 says "AI"). The `actionSequence` must be **derived**, because:

- a per-missile counter is not rollback-safe — a replay would roll a different value on the same
  flare;
- keying on the flare's `EntityId` alone lets two missiles roll identically against one flare, which
  is a gameplay change (correlated seduction).

Correct derivation: `actionSequence = ProjectileEventIdentity.PairSequence(missileEntity, flareEntity)`
— a stable, commutative-free mix of the two IDs. Same missile + same flare → same roll, forever,
under any number of replays. Different missiles → independent rolls. This is implemented and tested
in `simulation/ProjectileEventIdentity.cs.proposed`.

**F13 — `_seducedRolls`.** `readonly HashSet<Flare> _seducedRolls` (`:34`) is keyed on a Unity object
reference. It cannot be captured, cannot be hashed stably, and — because `Launch` clears it (`:40`)
while the missile is pooled — it silently depends on pool reuse order. Once the roll is *derived*
(F14), the set is no longer needed for determinism, only as an optimisation. **Delete it.** The
derived roll is idempotent by construction, which is a strictly better property than a remembered
one, and it removes a `HashSet` from the capture problem entirely. This is the cleanest deletion in
C5 and the map does not mention it.

**F9 — `ScanFlares` iteration order.** `:141` walks `RegistryOf<Flare>.Items`, a `List<Flare>` in
`OnEnable` order, and **returns on the first successful roll** (`:155`). Two flares in cone, both
rolling true → which one seduces depends on spawn order. Fix: iterate in ascending `EntityId`. Under
the derived roll this becomes fully deterministic. Same class of fix as G7, different file, and the
map's G7 covers only `Explosion`.

Remaining: `:64` `ObjectPool.Return` on a null def → `IEntityLifecycle.Despawn`; `:195` `FxUtil.Spawn`
→ layer 2b; `:196` `ObjectPool.Return` → despawn; `:70` fuel and `:113` owner-ignore → ticks (same
9-tick note as §2.3).

---

### 2.5 `Assets/Scripts/Runtime/Weapons/HitscanWeaponDef.cs`

Baseline: `SIM002: 1` (`:78`), `SIM005: 1` (`:86`).

**F10 — the sort.** `:88` is
`Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance))`. Two independent defects:

1. **No tie-break.** Equal distances leave the relative order to the comparison sort.
2. **`Array.Sort` is introsort — unstable.** Even the "first-seen wins" fallback is not guaranteed,
   and the order for equal keys can differ between array lengths on the *same* machine.

Then `:137` `return` after the first accepted hit — so the sort decides who takes 11 damage. This is
a live nondeterminism in shipping combat that the baseline does not flag (SIM005 flags `:86`, the
cast, not `:88`, the sort). §C6's canonical ordering applies verbatim: quantized distance, then
`StableColliderId`. `BeamWeaponDef.cs:140` has the identical defect.

**Spread.** `:78` `UnityEngine.Random.insideUnitCircle` → `RngStream.WeaponSpread`, seeded from
`(match, shooterEntity, commandSequence)`. Two properties that must hold and that
`WeaponSpreadTests.SpreadIsSeededNotUnityRandom` should assert *both* of:

- same seed → same spread (the obvious one);
- **`UnityEngine.Random.state` is untouched** — the map says this explicitly, and it matters because
  every presentation system in the tree shares that global stream. A migration that leaves one
  `Random.value` behind keeps them coupled.

Multi-pellet (`:65-70`): each pellet must consume the *same* stream sequentially, so pellet *i*'s
deviation is `NextUInt` call *i* of one action — not *i* independent streams. That makes the whole
burst reproducible from one `(entity, sequence)` pair, which is what a correction needs to replay.

**`:60-62` energy-scaled laser.** `ctx.energyPool.ForceDrain(ctx.energyPool.Value)` — a layer-1
mutation on a component **C3 owns**. C5 must not touch `EnergyPool`; it must only ensure the drain
happens inside the tick at `WeaponsAndActions`, which it already does. Record, do not edit.

---

### 2.6 `Assets/Scripts/Runtime/Weapons/BeamWeaponDef.cs`

Baseline: `SIM005: 2` (`:110 :138`). `:140` carries F10's sort defect.

**F11 — static simulation-visible state.** `:37-38`:

```csharp
public static Vector3? PaintedPoint { get; private set; }
public static event Action<Vector3?> PaintedPointChanged;
```

`PaintedPoint` is read by mortar turrets and the HUD (the file's own comment says so). It is
**global mutable state written from inside what will be a tick**, and:

- no SIM rule catches it — SIM004 matches `GameEvents`, not arbitrary statics;
- it cannot be captured or rolled back, so a rollback across a laser release leaves a stale
  designation;
- it is a `ScriptableObject` static, so it is shared across *every* targeting laser in the match —
  two players painting different points is already broken today.

C5's mandate does not include fixing turret targeting. The correct C5 action is: **classify it, test
the reset, and leave the behaviour alone.** The existing `ResetStatics` (`:46-51`) already handles the
domain-reload half. What C5 adds is a note in the §C14 record that `PaintedPoint` is a known
non-capturable global, and a `StaticResetTests` extension asserting it is null after a reset. Fixing
it is Phase F, with the turret feature. Recording it as *found and deliberately deferred* is what
stops it being rediscovered as a divergence in C6.

Beam repair (`:85` `health.Repair`) and ELF drain (`:103` `pool.ForceDrain`) are layer-1 mutations on
C3-owned components; same treatment as §2.5.

---

### 2.7 `Assets/Scripts/Runtime/Weapons/DeployableWeaponDef.cs` · `DeployableMine.cs`

`DeployableWeaponDef` baseline: `SIM003: 2` (`:76` `Instantiate`, `:101` `Destroy`), `SIM005: 2`
(`:40` `Raycast`, `:49` `OverlapSphere`).
`DeployableMine` baseline: `SIM001: 4`, `SIM003: 1` (`:59`), `SIM005: 1` (`:37`).

**F12 — mutable state on an asset.** `DeployableWeaponDef.cs:23-24`:

```csharp
[NonSerialized] readonly Dictionary<GameObject, List<GameObject>> _liveByOwner = ...
```

This lives on a **`ScriptableObject`**, i.e. on the asset, i.e. **one instance shared by every player
who equips that deployable**, surviving scene loads and (domain reload being disabled) play sessions.
`maxLive` is therefore enforced per-def-asset-per-owner-GameObject, and the `GameObject` key keeps a
strong reference to dead avatars forever. Three problems in one field: not capturable, not
per-entity, and a leak.

The migration is not "make the dictionary deterministic" — it is **move the live-set to the owner**.
`PackController` already does this correctly for satchels (`_deployed` is an instance field on the
component, `PackController.cs:262-273`). `DeployableWeaponDef` should own no state at all; it is a
definition. Anchor in [`EXISTING_FILE_EDITS.md`](EXISTING_FILE_EDITS.md) §4.

`RegisterLive`'s eviction (`:96-102`) is FIFO on insertion order — that *is* deterministic once the
list is per-owner and per-entity, so the behaviour is preserved exactly.

`DeployableMine.Update` (`:31-49`) scans every 0.1 s (`:34`) and iterates `Physics.OverlapSphere`
results unordered (`:39`), detonating on the first hostile. **This is benign** and I checked: every
loop exit calls the same `Detonate()` with no argument from the loop, so which collider triggered is
unobservable. The `0.1 s` scan cadence becomes 6 ticks; the `armSeconds` deadline becomes an
`ArmTick`. Do not "fix" the iteration order here — an ordering change with no observable is pure
churn and it makes the diff harder to review.

---

### 2.8 `Assets/Scripts/Runtime/Weapons/Flare.cs` · `MissileLock.cs`

`Flare` baseline: `SIM001: 3` (`:22 :29 :33`). Trivially mechanical: `_dieAt` → `DieTick`,
`Time.deltaTime` → `context.Time.TickSeconds`, `ObjectPool.Return` (`:34`) → despawn. The one thing
to preserve exactly is the integration order at `:30-32` — gravity, then drag, then position, all
with the same `dt`. A semi-implicit reorder changes the arc.

`MissileLock` baseline: `SIM001: 3` (`:50 :99 :101`), `SIM005: 1` (`:75` `Linecast`).

- **F9 again.** `:58` walks `RegistryOf<TargetableEntity>.Items`; `:73` `if (angle > bestAngle)
  continue;` makes the **first** entity at a tied angle win. Order by `EntityId`.
- **F11 again.** `:29` `public static event Action<TargetableEntity> LockWarning` is raised from
  inside what becomes a tick (`:102`). It is a presentation alarm — HUD and vehicle cockpits — so it
  is a **layer 2b cue**, not a layer-3 event: it is not reversible (an alarm that sounded, sounded)
  and not deferrable (a lock warning after confirmation is useless). It must go through C4's
  `LocalCuePolicy` keyed on `(lockingEntity, targetEntity, warnTick)`, or every rollback re-alarms.
  The map's projectile list names `MissileLock` for the same treatment as the others; the 2b
  classification is the part that is easy to miss and is the whole point of `LockWarning`.
- `:99-101` the 0.5 s warn cadence → 30 ticks.

---

## 3. Behaviour-preservation register

*"Existing weapon behavior must be preserved"* is the constraint. It is preserved everywhere **except
the following, each of which is a deliberate, declared change with a stated reason.** A migration
that claims zero observable change is either lying or has not looked.

| # | Change | Magnitude | Why it is allowed |
|---|---|---|---|
| B1 | Splash damage resolves in canonical order instead of `Dictionary<Health,_>` order. | Changes who dies first when two targets are in one lethal splash. | **This is G7.** It is the bundle's mandate. |
| B2 | Splash target count is capped at `SplashTargetSet` capacity. | Nothing today, at 32. | §C6 requires a declared result limit and overflow behaviour. Unbounded is not a declaration. |
| B3 | LOS occlusion becomes "any hit from another entity" instead of "the closest hit is from another entity". | Only in the tie case, which has no defined answer today. | **F18.** The alternative is a 4× damage flip on a coin toss. |
| B4 | Owner pass-through window `< 0.15 s` becomes `< 9 ticks`. | ≤ 8.3 ms. | Tick-exactness is §C2. 0.15 s is not a tuned number; it is a "roughly two frames" guard. |
| B5 | Hitscan and beam hit selection gets a `StableColliderId` tie-break. | Only where distances tie. | **F10.** Today's answer is unstable sort order. |
| B6 | Flare seduction and lock acquisition iterate in `EntityId` order. | Only where multiple candidates tie. | **F9.** |
| B7 | Flare seduction roll is derived from `(missile, flare)` instead of `UnityEngine.Random`. | Different *specific* outcomes; identical distribution and identical one-roll-per-flare semantics. | §C7. `flareSeductionChance = 0.8` is preserved exactly. |
| B8 | Hitscan spread is drawn from `RngStream.WeaponSpread`. | Different specific patterns; identical cone geometry (`Mathf.Tan(spread·Deg2Rad)` on a unit disc is preserved verbatim). | §C7. |
| B9 | `Health.Damaged`/`Changed` do not fire during replay. | See **F16** below. | §C5 requires them suppressible. |
| B10 | `GameEvents.RaiseDamageDealt` / `RaiseObjectDestroyed` fire from the commit adapter, one tick-boundary later than today. | Sub-frame on a listen host; correct under a real server. | §C5 layer 3. |

**F16 — who is affected by B9.** `Health.Changed` and `Damaged` have these subscribers:

| Subscriber | Anchor | Effect of suppression during replay |
|---|---|---|
| `HudScreen.OnLocalDamaged` | `HudScreen.cs:844` | Correct — a replayed hit flash is a bug today. |
| `StructureShatter.OnHealthChanged` | `StructureShatter.cs:98` | Correct — shatter chunks must not respawn per rollback. |
| `TargetDummy.OnDamaged` | `TargetDummy.cs:53` | Correct. |
| `BaseAlarmSystem.OnBetaBaseDamaged` | `BaseAlarmSystem.cs:137` | Correct. |
| `B1ScenarioCoordinator.OnDummyDamaged` | `B1ScenarioCoordinator.cs:486` | **Do not modify this file** (§C5, verbatim). It sets `destroyOnDeath = false` at `:483`, so `Health.cs:97`'s deletion cannot affect it. But suppression *can*: if a B1 run ever replays, its damage sample count changes. B1 does not replay today (no prediction), so it is safe — **and that safety must be asserted, not assumed.** The C5 PR should show `git diff --stat` clean on `Assets/Scripts/Networking/Evidence/**` (Phase C done-criterion 9) *and* state that B1 runs with `SimulationExecutionMode.Live` only. |

---

## 4. The four helper designs, and why each is shaped that way

Full code in `simulation/`. The arguments, once, here:

### 4.1 Deterministic damage ordering — `DamageResolution.cs.proposed`

- Storage is **caller-owned** (F3).
- Dedupe key is `EntityId`, not a component reference. The map says "dedupe by `Health` instance";
  `Health` is a Unity object and object identity is not a cross-process identity (§C8 verbatim).
- Sort key is the `SimQueryHit` pair `(QuantizedDistance, ColliderId)` — both fields already exist on
  the struct (`SimulationCapabilities.cs:40-64`), so C5 invents no new quantization and does not
  collide with C2's `SimQueryOrdering`.
- Overflow is **select-then-sort**: insert-with-eviction against the canonical comparator, so the
  retained set is the *k* canonically-smallest, not the first *k* seen.
- The **ordinal** each target receives is its index in the final order. That is what binds §4.3's
  event identity to this ordering and removes the need for any counter (F15).

### 4.2 Predicted death vs. committed despawn — `HealthState` + `DeathCommitment`

Three fields, and the third is the one that makes the whole bundle's claim true:

| Field | Class | Role |
|---|---|---|
| `Current` | `SimState` | Layer 1. |
| `DeathTick` | `SimState` | Latched on the lethal tick; cleared by revive. Predicted freely. |
| `DespawnCommitTick` | `SimState` | Set **only** by authority, **only** at or before the confirmation frontier. |

The reversibility argument, stated so it can be attacked:

> A rollback never targets a tick before the confirmation frontier (§C5: an effect becomes eligible to
> commit at the last acked authoritative tick; §C2 bounds the rollback window at 16 ticks *behind the
> latest*, not behind the frontier). A despawn is committed only at or before the frontier.
> **Therefore no rollback can require un-despawning an entity.** Death is reversible because
> `DeathTick` is predicted and `DespawnCommitTick` is not, and the two are separated by the frontier.

`DeathCommitment.CanCommitDespawn` encodes exactly that, and
`DeathCommitmentTests.RollbackCannotCrossACommittedDespawn` asserts it as an invariant rather than
trusting the prose. If that test can be made to fail, the bundle's premise is wrong and it is better
to know in EditMode than in a divergence report.

### 4.3 Projectile spawn/impact event identity — `ProjectileEventIdentity.cs.proposed`

§C5's key is `(sourceEntity, gameTick, actionSequence, perActionOrdinal)`, and *"projectile and
environmental events have no player `actionSequence` and use a server action stream in that slot."*
C4's failure mode (d) adds: *"the log must reject a zero `actionSequence`."*

**Everything is derived. Nothing is allocated.** (F15.) A monotonic counter — the obvious
implementation — is wrong in one specific, expensive way: replaying tick *N* allocates *different*
numbers than the first execution, so the dedup key changes and a committed event fires twice.

| Event | `sourceEntity` | `actionSequence` | `perActionOrdinal` |
|---|---|---|---|
| Projectile spawn | shooter | the firing command's sequence | pellet / sub-munition index |
| Projectile impact | **the projectile** | `ServerStream(launchSequence)` — high-bit-tagged, never zero | 0 |
| Splash damage | the projectile | `ServerStream(launchSequence)` | **the target's index in §4.1's canonical order**, +1 |
| Death | **the victim** | `ServerStream(launchSequence)` | 0 |

`PredictionId` for a predicted spawn is `Derive(shooterEntity, commandSequence, pelletIndex)`, so the
client and the server compute the same value with no round trip — which is what makes C4's
`PredictedArtifactRegistry` merge work at all.

Ordinal safety: `perActionOrdinal` is `ushort`. Bound = `SplashTargetSet` capacity + 1 ≤ 33, so wrap
is structurally impossible; the allocator still **fails closed** rather than wrapping, because a
future capacity change should break loudly.

### 4.4 Replay suppression — `ReplaySuppression.cs.proposed`

One pure function over `(layer, executionMode, authority, alreadyEmitted)` → `Admit | Suppress(code)`.
Reasons it is a table and not `if (context.IsReplay) return;` scattered at call sites:

- the four layers have four *different* rules, and three of them are not "skip on replay" —
  layer 1 must **always** run, layer 2a must run and be **cancellable**, layer 2b must run **once
  ever** and never again including on confirmation, layer 3 must run **only** after confirmation and
  **once** under both replay and retransmission;
- "emitted once" is at-most-once **locally**, under replay **and** retransmission (§C5, verbatim) —
  two different mechanisms collapsing to one predicate, which is exactly the conflation §C5 warns
  produces "either duplicate kill feeds or lost ones";
- every suppression carries a §C13 reason code. `event_duplicate_suppressed` is already registered
  (`Tools/boundary/a2/reason-codes.tsv`, status `planned`); the other three are new and are listed in
  [`PROTOCOL_AND_CONTENT_VERSIONS.md`](PROTOCOL_AND_CONTENT_VERSIONS.md) §5.

---

## 5. Edits that cannot be standalone candidates

Full anchors in [`EXISTING_FILE_EDITS.md`](EXISTING_FILE_EDITS.md). Summary of *why* each is not
proposable as a `.cs.proposed` file:

| Edit | Why not standalone |
|---|---|
| `ISimWorldQuery` overlap + sphere-sweep (F4) | Interface addition; breaks two implementations owned by two other bundles. |
| `Health.ApplyDamage` split | A rewrite of a live 27-line method with 7 event subscribers. A forked copy reviews as a new file and hides the diff. |
| `Explosion.Apply` overload pair (F2) | Must coexist with the existing signature, in the same file, or two Phase-F callers break. |
| `Projectile`/`HomingMissile`/`Flare`/`MissileLock`/`DeployableMine` → `ISimSystem` | Each is a `MonoBehaviour` whose `Update` is deleted. The class survives; only its drive changes. A copy would duplicate ~200 lines of unchanged physics per file. |
| `PlayerMotor.cs:495` deferral (F5) | **C5 does not own the file.** §1.3 is explicit. |
| `ProjectileWeaponDef.cs:73` spawn → lifecycle (F6) | Not in C5's owned-file list at all. Ownership must be assigned before the edit exists. |
| `DeployableWeaponDef._liveByOwner` → owner component (F12) | Moves state *out* of one file and *into* `PackController`-shaped ownership; touches two files, one of them C3's. |
| `RespawnManager.cs:139` corpse destruction | Harness-role file; the Roslyn gate does not see it, so there is no lint signal either way. |
| `Tools/boundary/a2/*.tsv` registry rows | Explicitly out of scope for this directory. |

---

## 6. Migration order inside C5

> **F22 — AMENDED 2026-08-06: steps 4 and 5 SWAP. Projectile→ISimSystem executes BEFORE the
> Health split.** Coordinator ruling, option (A), on evidence gathered at `19ed5c9`.
>
> The table below orders the Health split (4) before the projectile migration (5), on the
> reasoning that step 4 "needs 3 — splash is the thing that kills". That is true and it is
> not sufficient: **splash does not run inside a tick.** `Projectile` is a plain
> `MonoBehaviour` whose `Update` (`Projectile.cs:107`) calls `Detonate` → `Explosion.Apply`
> (`:188`), entirely outside `SimTickScope.Enter()` (`SimulationHost.cs:185`). Only hitscan
> and beam damage (`HitscanWeaponDef.cs:109`, reached from `AvatarGameplaySystem` →
> `StepWeaponsAndActions`) is in-tick today. So `DeathTick == the kill tick` — the property
> `DeathCommitment` exists to protect and the milestone's own evidence bar — is **not
> producible for the splash path until step 5 lands**. Two further facts from the same
> check: nothing calls `LatchDeath`/`ClearDeath` outside `C5HealthDeathTests`, and
> `SimStage.DamageImpulseAndDeathState = 7` has **no system registered in it** at all
> (`SimulationHostBootstrap.cs:338-344`).
>
> Rejected alternatives, recorded so the reasoning is not re-litigated: **(B)** land the
> split scoped to in-tick damage — the headline would hold only for the minority path and
> the named evidence would be unproducible; **(C)** latch from a new stage-7 system at the
> next tick boundary — `DeathTick` would be *the tick after* the kill, corrupting
> `CanCommitDespawn`'s frontier comparison and `IsRollbackTargetLegal`.
>
> **Milestone NUMBERING is unchanged** (the ledger keeps entry numbers); only execution
> order is amended. Two constraints ride with the ruling:
> * `SimTickScope` stays DIAGNOSTIC. Its own file argues its legitimacy from "no branch of
>   any tick depends on it"; deriving `DeathTick` from it would turn a diagnostic into
>   state. The tick reaches consumers through the pipeline's stepping context, never an
>   ambient — and never a host-published global read from `Health.cs`, which the §C9 role
>   table classifies **simulation** (`boundary.json:110`).
> * **The tick-commit subtlety must be explicit in the projectile system's design.**
>   `SimulationHost.cs:206` commits `_tick` only after the pipeline succeeds, so during
>   execution `CurrentTick` is the PREVIOUS tick and the executing tick is `_tick.Next()`.
>   Whichever value flows into `DamageInfo` and into the emitted events must be documented
>   at the point it is chosen, not inferred by the next reader.


The map's §5.1 gives global order. Within C5, this is the order that keeps every intermediate commit
green — and the reason each step is where it is:

| # | Step | Why here |
|---|---|---|
| 0 | **[R21] `config.tsv` layout-clause widening** | Ruling R19: lands BEFORE any new or changed struct, so `HealthState`'s new fields arrive INSIDE the fingerprint instead of invisible to it. Ships planted failing fixtures, proven red first. [`LAYOUT_CLAUSE_WIDENING.md`](LAYOUT_CLAUSE_WIDENING.md). |
| 1 | `simulation/` helpers + their EditMode tests | Pure, no preconditions, no Unity. Provable on day one; **each test confirmed to fail before its implementation lands** (execution map §8's rule, applied to C5). **[R21] Order inside this step: `HealthState` v2 first (F21 is the blocking unknown), then `DeathCommitment` (zero fingerprint atoms), then `ProjectileEventIdentity` (two). `ReplaySuppression` is CANCELLED — see [`REPLAY_SUPPRESSION_VERDICT.md`](REPLAY_SUPPRESSION_VERDICT.md).** |
| 2 | `ISimWorldQuery` extension (F4), with C1's `NullWorldQuery` and C2's `UnityPhysicsWorldQuery` updated in the same commit | It is a compile break. It cannot be split. **[R21] Pinned in full — query struct, ordering, overflow policy, initial-overlap semantics, all implementations — in [`ISIMWORLDQUERY_OVERLAP.md`](ISIMWORLDQUERY_OVERLAP.md). Still open at `951fec9`; also unblocks the deferred mine-slice residual "TryPlace's raw Physics queries".** **[R22] Ships with a SHARED, IMPLEMENTATION-PARAMETERIZED CONFORMANCE SUITE as a first-class deliverable, not an afterthought** (§8.2: §C6 ordering, equal-quantized-distance tie on `ColliderId`, containment-distance-zero, four result classes with select-then-sort proven under `OutputOverflow`, unknown-collider still a named `SimWorldQueryException`), run against every production implementation — `UnityPhysicsWorldQuery`, `OfflineWorldQuery`, and any future one by construction; `C1UnavailableWorldQuery` keeps its pinned trivial contract. **A future implementation that cannot drop into the suite does not land.** Its ledger entry is expected-EMPTY by design and carries the completeness proof plus nonzero pinning counts instead of a diff. |
| 3 | `Explosion.Apply` overload pair + `SplashTargetSet` wiring | The only C5 file with no `Update` and no lifecycle; the smallest possible first behaviour change, and G7 is the bundle's named deliverable. |
| 4 | `Health` split, `Destroy` deleted, `HealthStateAdapter` registered | Needs 3 (splash is the thing that kills), needs C3's attributes, needs C4's lifecycle. |
| 5 | `Projectile` → `ISimSystem`, then `HomingMissile`, `Flare`, `MissileLock`, `DeployableMine` | Projectile first: it owns `ProjectileSweep`, which the missile shares (F7). |
| 6 | `HitscanWeaponDef`, `BeamWeaponDef` — sort tie-break and `RngStream` | Last, because they are the two files with no lifecycle involvement, so a failure here is unambiguously a spread/ordering bug and not a lifecycle bug. |
| 7 | `RespawnManager` decision (F1), `destroyOnDeath` decision (F17), recorded in the PR | Both are decisions, not code. They must not be the thing that blocks 1–6. |

---

## 7. Test plan

### 7.1 Written here (EditMode, no preconditions)

See [`README.md`](README.md). Six files, all pure, all provable against today's tree.

### 7.2 Specified here, written when C1–C4 land (PlayMode)

| Test | Asserts | The false-green it must avoid |
|---|---|---|
| `DeathIsReversibleTests.CaptureRestoreAcrossADeathReturnsTheSameHash` | Capture → lethal hit → restore → replay: identical hash trace. | The registry must contain `HealthStateAdapter`; assert `registry.Count` first, or a missing adapter cancels out on both sides (§4.1 T1's blindness). |
| `DeathIsReversibleTests.PredictedDeathNeverDestroysANetworkObject` | The object survives a predicted lethal hit; a confirmed one despawns. | **F1.** Assert `destroyOnDeath == true` on the fixture entity as a precondition, or it proves nothing. |
| `SplashOrderingTests.TwoTargetsInOneSplashResolveInStableOrder` | 200 repeats, identical order **and** identical who-dies-first. | Both targets must be within one lethal splash and must have *different* health, or "who died first" is unobservable. |
| `SplashOrderingTests.OverflowIsDeterministic` | More targets than the limit: the same subset every time. | The subset must be the *canonically nearest*, not merely stable. A stable-but-arbitrary subset passes a naive assertion. |
| `SplashOrderingTests.ReentrantSplashDoesNotCorruptTheOuterSet` | **New, not in the map.** A vehicle killed by splash detonates inside the loop; the outer set still resolves its remaining targets. | **F3.** Without this, a static buffer ships and the failure is a rare, unreproducible wrong-target. |
| `ProjectileClockTests.FuseAndLifetimeAreTickExact` | 30-tick fuse detonates on tick 30 at 60 Hz **and** at a stalled frame rate. | Covered by the EditMode version here for the arithmetic; the PlayMode version adds the stall. |
| `ProjectileReplayTests.RollbackDoesNotDuplicateAnImpactEvent` | Rollback 16 ticks over an impact: one commit. | Must also assert one commit under *retransmission*, not just replay — §C5 says both, and they are different mechanisms. |
| `WeaponSpreadTests.SpreadIsSeededNotUnityRandom` | Same seed → same spread; `UnityEngine.Random.state` untouched. | Assert the untouched-state half. It is the half that proves the migration is complete. |
| `DeathSubscriberTests.EverySubscriberStillFires` | **New, not in the map.** Each of the 7 `Died` sites still receives its notification through the commit channel. | C5 failure mode (a): a missed subscriber silently never fires again. Enumerate all seven; do not sample. |

### 7.3 The seven `Died` subscribers, enumerated

`Generator.cs:27` · `RepairableSwitch.cs:73` · `VehicleRoot.cs:59` · `PlayerAnimationDriver.cs:100` ·
`RespawnManager.cs:90` · `TargetDummy.cs:54` · `B1ScenarioCoordinator.cs:486` (`Damaged`, **not
modified**). Verified complete by
`rg -n "\.Died\s*(\+=|-=)" Assets/Scripts` on 2026-08-01.

---

## 8. Lint delta — and the two claims it cannot support

The map's C5 lint delta:

```
SIM003 → 0 for Health.cs, PackController.cs, DeployableMine.cs, DeployableWeaponDef.cs
SIM004 → 0 for Health.cs
SIM001 → 0 for Projectile.cs (7), HomingMissile.cs (4), MissileLock.cs (3), Flare.cs (3), DeployableMine.cs (4)
SIM002 → 0 project-wide
SIM005 → 0 for the weapons set
```

Every number matches `Tools/boundary/baseline.json` as measured today. Two things it does **not**
prove, which the PR must not let it appear to prove:

- **F8 — the lifecycle migration is invisible to the gate.** `ObjectPool.Rent`/`Return` is an
  indirection through a static helper; SIM003 matches `Instantiate`/`Destroy` and does not see it.
  `Projectile.cs:228`, `HomingMissile.cs:64`, `HomingMissile.cs:196`, `Flare.cs:34` can all move to
  `IEntityLifecycle` — or not — with **zero** baseline movement. The only mechanism is C4's done
  criterion, `rg -n "ObjectPool\.(Rent|Return)" Assets/Scripts/Runtime`, and C5 must re-run it and
  paste the output.
- **F7 — `HomingMissile` reaches PhysX through `Projectile.cs`.** "SIM005 → 0 for the weapons set" is
  satisfiable without `HomingMissile` changing. The parity test is the evidence; the count is not.

Neither is a defect in the gate. Both are cases where the *absence* of a number is being read as the
presence of a proof, which is the failure mode §6 of the execution map calls "the gate is green
because a rule stopped running".

---

## 9. False-green register

Specific to C5, beyond the map's own failure modes:

| Risk | What it looks like | Guard |
|---|---|---|
| **F1** | `PredictedDeathNeverDestroysANetworkObject` green on day one, before any code changes. | Assert `destroyOnDeath == true` in the fixture. Run the test against the pre-migration tree and confirm it **passes** — then you know it is measuring nothing, and fix the fixture. |
| **F3** | Splash works in every test and produces a wrong target once per thousand vehicle kills. | `ReentrantSplashDoesNotCorruptTheOuterSet` (§7.2), and caller-owned storage by construction. |
| **F8** | "Lifecycle migrated" with a green gate and four `ObjectPool.Return` calls still in the tree. | Paste the `rg` output in the PR. |
| **F15** | Dedup works, until a rollback — then the kill feed doubles under load and never in a test. | Identity is derived; `ProjectileEventIdentityTests.ReplayingATickReproducesEveryKey` re-runs the same tick and compares key sets. |
| Overflow | `SplashOrderingTests.OverflowIsDeterministic` passes on a stable-but-arbitrary subset. | Assert the subset equals the canonically nearest *k*, computed independently in the test. |
| Ordering | The tie-break becomes the *primary* sort because the quantum is too coarse, and nobody notices. | Include a case where quantized distances legitimately differ by one (C2's failure mode (a), applied to splash). |
| **B7/B8** | Spread migrated, one `UnityEngine.Random` left, and the tests pass because they only check reproducibility. | Assert `UnityEngine.Random.state` is byte-identical across the fire call. |
