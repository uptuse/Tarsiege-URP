# C5 — edits that cannot be standalone candidates

**Against:** working tree at `32b2318` (dirty), 2026-08-01. Line numbers verified on that tree.
**Nothing in this file has been applied.** It is the anchor list a C5 implementer works from.

A `.cs.proposed` copy of an existing file is a fork: it goes stale silently, and it reviews as a new
file instead of a diff, which hides exactly the lines a reviewer needs to see. So every edit below is
given as **file · line · verbatim anchor · replacement shape · owning bundle**, and the anchor text
is quoted exactly so it can be located with `rg -F` even after the line number rots.

> **Anchor discipline.** Before applying any edit, re-locate it with the quoted text, not the line
> number. If the text no longer matches, the plan is stale and the edit must be re-derived — do not
> apply it at the old line number.

---

## 1. `Assets/Scripts/Simulation/SimulationCapabilities.cs` — `ISimWorldQuery` (finding F4)

**Owner: unassigned. This is the item that needs an owner before C5 starts.** C1 creates
`SimCommandQueue.cs`; C2 creates `SimQueryOrdering.cs` and `SimulationUnity/**`. Neither is assigned
`SimulationCapabilities.cs`, and this edit breaks both bundles' implementations, so it cannot be done
by C5 alone.

**Recommendation: C2 owns it.** C2's mandate is *"every `Physics.*` call reachable from a tick goes
through `ISimWorldQuery`"* — `Explosion.cs:25`, `DeployableWeaponDef.cs:49` and `DeployableMine.cs:37`
are `Physics.*` calls reachable from a tick, so they are already inside C2's mandate even though the
files are C5's. C2 adds the capability; C5 uses it. That keeps the interface and both of its
implementations in one bundle and one commit.

### 1a — the overlap query

**Line 71**, immediately after the `ISimWorldQuery` interface body. Anchor:

```csharp
    public interface ISimWorldQuery
    {
        // Implementations return results ordered by quantized distance, then stable collider ID.
        // A negative result is forbidden; a result equal to capacity signals deterministic overflow.
        int Raycast(in SimRaycastQuery query, SimQueryHit[] results);
    }
```

Add `SimOverlapQuery` (mirroring `SimRaycastQuery`'s validation at `:28-30` exactly — reject
non-finite radius, reject `resultLimit == 0`) and one method:

```csharp
        // QuantizedDistance is the closest-point distance from Center, not a ray distance.
        int OverlapSphere(in SimOverlapQuery query, SimQueryHit[] results);
```

The `QuantizedDistance` semantic must be spelled out in the interface comment, because it is the one
place where a caller can silently get a different measure than `Explosion.cs:37`'s
`Vector3.Distance(center, col.ClosestPoint(center))` and the numbers will look plausible either way.

### 1b — the sphere sweep

`SimRaycastQuery` (`:13-38`) has no radius, so `ProjectileSweep`'s `Physics.SphereCast`
(`Projectile.cs:35`) cannot be expressed. Two options:

| Option | Cost | Verdict |
|---|---|---|
| Add `float Radius` to `SimRaycastQuery`, `0` = ray | Changes an existing protocol-visible struct; every construction site updates. | **Recommended.** One struct, one concept, and a zero-radius sweep *is* a raycast. |
| Add a separate `SimSphereCastQuery` + method | No change to existing types. | Two near-identical structs and two comparators; the ordering code forks. |

Either way this is an A2-006 protocol-surface change — see
[`PROTOCOL_AND_CONTENT_VERSIONS.md`](PROTOCOL_AND_CONTENT_VERSIONS.md) §1.

### 1c — the two implementations that break

| File | Bundle | Edit |
|---|---|---|
| `Assets/Scripts/SimulationUnity/FailClosedSimCapabilities.cs` | C1 (**LANDED**) | `C1UnavailableWorldQuery` implements the new members [C6 — neither `NullSimCapabilities.cs` nor `NullWorldQuery` exists in the tree]. It keeps its pinned fail-closed contract; see ISIMWORLDQUERY_OVERLAP.md §8.2. |
| `Assets/Scripts/SimulationUnity/UnityPhysicsWorldQuery.cs` | C2 (does not exist yet) | `Physics.OverlapSphereNonAlloc` + closest-point distance; select-then-sort per C2's own failure mode (c). |

Because neither file exists today, **the cheapest moment to do this is before C1 writes
`NullSimCapabilities`.** Doing it after means editing two files in two bundles that are already
green. Flag it in C1's kickoff, not in C5's.

---

## 2. `Assets/Scripts/Runtime/Core/Health.cs` — the split (C3 attributes, then C5 behaviour)

Merge rule, from execution map §1.3: **attributes land first, always.**

### 2a — C3's edit (attributes only), for reference

`:29-35` and `:37`. C3 adds `[SimField]` to `maxHealth`, `team`, `category`, `destroyOnDeath`,
`damageModifier`, and `Current`. C5 does not touch these; it consumes them.

> **F20.** `damageModifier` (`:42`) is `public Func<DamageInfo, DamageInfo>`. No `SimFieldClass` value
> honestly describes a delegate. C3 must pick one and C5 must test the consequence — see
> [`MIGRATION_PLAN.md`](MIGRATION_PLAN.md) §2.1.

### 2b — C5's edit

**Anchor — the whole method, `:73-99`.** Replace in place; do not extract to a new file.

```csharp
        public void ApplyDamage(in DamageInfo rawInfo)
```

Line-by-line disposition:

| Line | Verbatim anchor | Disposition |
|---|---|---|
| `:76-80` | `if (!IsAlive)` … `return;` | **Keep.** Also makes the layer-1 mutation idempotent on re-entry at 0 hp. |
| `:81-83` | `info.amount *= TypeMultiplier(info.type);` | **Keep**, layer 1, unchanged. |
| `:85` | `Current = Mathf.Max(0f, Current - info.amount);` | **Keep**, layer 1. Add the `DeathTick` latch immediately after (see 2c). |
| `:86` | `Damaged?.Invoke(info);` | Wrap in the layer-1 suppression gate. |
| `:87` | `Changed?.Invoke(Current, maxHealth);` | Wrap in the layer-1 suppression gate. |
| `:90-91` | `if (!info.selfInflicted && IsPlayerSourced(info.source))` / `GameEvents.RaiseDamageDealt(info.hitPoint, info.amount, lethal);` | **Record** a layer-3 `SimulationEvent`. **Move the `IsPlayerSourced` test into the commit adapter** — it walks `RegistryOf<PlayerAvatar>.Items` (`:108`), which does not belong in a tick (F9). |
| `:95` | `Died?.Invoke(this, info);` | **Record** layer 3. Subscribers re-point at the commit channel. |
| `:96` | `GameEvents.RaiseObjectDestroyed(this, info);` | **Record** layer 3. `sourceEntity` on the key is the **victim**. |
| `:97` | `if (destroyOnDeath) Destroy(gameObject);` | **Delete.** This is Phase C done-criterion 6: `rg -n "Destroy\(gameObject\)" Assets/Scripts/Runtime/Core/Health.cs` must return nothing. |

### 2c — new members on `Health`

Insert after `:39` (`public float Fraction => …`):

```csharp
        public SimTick DeathTick { get; private set; }          // 0 = alive
        public SimTick DespawnCommitTick { get; private set; }  // 0 = not committed; authority only
        public bool IsDead => DeathTick.Value != 0UL;

        public HealthState CaptureSimulationState();
        public void RestoreSimulationState(in HealthState state);
```

`IsAlive` (`:38`) stays `Current > 0f`. Do **not** redefine it as `!IsDead`: `Repair` (`:118-125`)
revives on a `Fraction` threshold while `Current` is already above zero, and the two predicates
disagree during that window. Redefining it silently changes `Generator` and `RepairableSwitch`.

### 2d — `Repair` and `SetHealth`

`:121` `Current = Mathf.Min(maxHealth, Current + amount);` and `:129`
`Current = Mathf.Clamp(value, 0f, maxHealth);` must clear `DeathTick` when they lift `Current` above
zero — **and must refuse to do so when `DespawnCommitTick != 0`.** A repair beam that resurrects an
entity the server has already despawned is the exact failure §C5's frontier exists to prevent.
`DeathCommitment.CanRevive` is the predicate; `simulation/DeathCommitment.cs.proposed` holds it.

---

## 3. `Assets/Scripts/Runtime/Weapons/Explosion.cs` — the overload pair (finding F2)

**Anchor — `:20-22`:**

```csharp
        public static void Apply(Vector3 center, float damage, float radius, float impulseNs,
            DamageType type, Team team, GameObject source)
        {
            if (radius <= 0f) return;
```

**Keep this signature.** Two callers are Phase F and must not be migrated ahead of their feature
(§C14): `VehicleRoot.cs:101` and `MeteorShowerEvent.cs:136`. Add a sibling:

```csharp
        public static void Apply(in SimContext ctx, in ExplosionRequest request, SplashTargetSet targets)
```

and reimplement the legacy signature as a thin shim over it, using the ambient (pre-boundary) query.
Do **not** mark the legacy overload `[Obsolete]`: two legitimately-deferred callers would emit
warnings on every build, and a warning nobody may act on trains people to ignore the attribute.

**Anchor — `:29-40`, the dedupe:**

```csharp
            // Dedupe by Health instance, keeping the closest collider per target.
            var targets = new Dictionary<Health, Entry>();
```

Replaced by `SplashTargetSet` (`simulation/DamageResolution.cs.proposed`). The `Entry` struct
(`:15-19`) and the `Dictionary` both go. **Storage is caller-owned** (F3) — the re-entrancy path is
`Explosion.Apply` → `Health.ApplyDamage` (`:73`) → `Died` (`Health.cs:95`) → `VehicleRoot.OnDied`
(`VehicleRoot.cs:59`) → `Explosion.Apply` (`VehicleRoot.cs:101`).

**Anchor — `:45`, the enumeration:**

```csharp
            foreach (var kv in targets)
```

becomes an indexed walk over the canonically ordered set. The target's index **is** its
`perActionOrdinal` (§4.3 of the plan) — do not allocate a separate counter.

**Anchor — `:57-63`, the LOS test (finding F18):**

```csharp
                if (Physics.Linecast(losOrigin, targetCenter, out RaycastHit losHit,
                        GameLayers.LosBlockMask, QueryTriggerInteraction.Ignore) &&
                    losHit.collider != null &&
                    losHit.collider.transform.root != health.transform.root)
                {
                    falloff *= 0.25f;
                }
```

Becomes *"×0.25 if any hit in the segment belongs to an entity other than the target"* — a declared
behaviour change (register row B3), differing from today only where two colliders tie inside one
distance quantum, which is the case that has no defined answer today.

**Anchor — `:25`, the acquisition:**

```csharp
            Collider[] cols = Physics.OverlapSphere(center, radius, GameLayers.DamageableMask,
                QueryTriggerInteraction.Ignore);
```

needs §1a. **Blocked until `ISimWorldQuery.OverlapSphere` exists.**

---

## 4. `Assets/Scripts/Runtime/Weapons/DeployableWeaponDef.cs` — state off the asset (finding F12)

**Anchor — `:23-24`:**

```csharp
        [NonSerialized] readonly Dictionary<GameObject, List<GameObject>> _liveByOwner =
            new Dictionary<GameObject, List<GameObject>>();
```

This is mutable state on a **`ScriptableObject`**: one instance shared by every player who equips the
def, keyed on a `GameObject` that is never released, surviving scene loads and — domain reload being
disabled — play sessions.

**Edit:** delete the field and `RegisterLive` (`:86-103`); the caller owns its own live set. The
pattern already exists and works: `PackController.cs:262-273` keeps `_deployed` as an instance field
on the component and evicts FIFO with the identical `while (list.Count > cap)` shape.

**This touches two files** — `DeployableWeaponDef.cs` (C5) and `WeaponController.cs` (**C3**, per
§1.3) or `PackController.cs` (C3 + C5). It cannot be done inside C5's ownership alone. Either C3
takes it, or §1.3 gains a row. Do not sneak it in: §1.3's whole value is that it is exclusive.

**Anchor — `:76`:**

```csharp
            GameObject go = UnityEngine.Object.Instantiate(_prefab, pos,
```

→ `IEntityLifecycle.Apply(EntityLifecycleKind.Spawn, …)`. This is one of C5's four SIM003 zeros.

**Anchor — `:101`:**

```csharp
                if (oldest != null) UnityEngine.Object.Destroy(oldest);
```

→ `IEntityLifecycle.Apply(EntityLifecycleKind.Despawn, …)`. Second SIM003 zero.

---

## 5. `Assets/Scripts/Runtime/Weapons/ProjectileWeaponDef.cs` — the spawn site (finding F6)

**Not in C5's owned-file list** (execution map §1.3). It is nonetheless the only place a projectile
is created.

**Anchor — `:73`:**

```csharp
            GameObject go = ObjectPool.Rent(prefab, ctx.origin, Quaternion.LookRotation(dir));
```

→ `IEntityLifecycle` spawn carrying the `PredictionId` from
`ProjectileEventIdentity.DerivePrediction(shooterEntity, commandSequence, pelletIndex)` [C6 — the
proposal's name; an earlier draft here said `SpawnPrediction`, which exists nowhere]. Without this,
C4's `PredictedArtifactRegistry` has nothing to merge and layer 2a is unreachable.

**Anchor — `:78-87`, `AddComponent` on a pooled instance:**

```csharp
                var missile = go.GetComponent<HomingMissile>();
                if (missile == null) missile = go.AddComponent<HomingMissile>();
```

`AddComponent` on a rented pooled object means a projectile prefab's component set depends on which
weapon last used that pooled instance. Under `IEntityLifecycle` — which must *"integrate pooling
without changing network identity"* (§C6) — this is a latent identity bug: the same pooled `EntityId`
can carry different components across rentals. Homing and non-homing must be **different content
IDs** (different `StableContentId`), not one prefab mutated at rent time.

**Ownership proposal:** add `Runtime/Weapons/ProjectileWeaponDef.cs` to C5's row in §1.3. It has no
other claimant, and C5 is the only bundle that can complete the projectile path without it.

---

## 6. `Assets/Scripts/Runtime/Movement/PlayerMotor.cs:495` — fall damage (finding F5)

**C5 does not own this file.** §1.3: *"**No third bundle touches `PlayerMotor.cs`.**"* C1 owns the
drive-mode entry points, C2 owns the three cast sites.

**Anchor — `:495`:**

```csharp
                        _health.ApplyDamage(new DamageInfo
```

The call **compiles unchanged** after C5's split, which is the trap: fall damage would emit a
layer-3 death event from `MovementSubstep1`/`MovementSubstep2` instead of
`DamageImpulseAndDeathState`, so its event key orders wrongly against a splash death in the same
tick.

**Edit (for C1 or C2, not C5):** the motor records a pending self-damage intent; the intent is drained
at `SimStage.DamageImpulseAndDeathState`. One field, one drain call. C5's PR cites this as a
precondition and does not perform it.

---

## 7. `Assets/Scripts/Runtime/Sandbox/RespawnManager.cs` — the corpse (C5 failure mode (c))

Harness-role file: the Roslyn gate does not see it, so there is **no lint signal in either
direction** here. The map names `:63 :111 :139`; only one is on the death path.

| Line | Anchor | On the death path? |
|---|---|---|
| `:63` | `if (retiring != null) Destroy(retiring.gameObject);` | No — `RetireLocalAvatar`, session takeover. |
| `:111` | `if (retiring != null) Destroy(retiring.gameObject);` | No — `RespawnLocalPlayer`, match world reset. |
| `:139` | `if (dead != null) Destroy(dead.gameObject);` | **Yes** — `RespawnRoutine`, after `respawnDelay`, reached from `Died` at `:90`. |

`:139` is the **actual** irreversible step on the avatar path, because `Player.prefab` has
`destroyOnDeath: 0` and `Health.cs:97` has never fired for a player (finding F1). Route it through
`IEntityLifecycle.Despawn`, or document why an offline-only harness may destroy directly — and if the
latter, say so in the PR with `MatchAuthority.IsNetworked` as the guard, because `RespawnLocalPlayer`
(`:104`) already returns early when networked and `Spawn`/`RespawnRoutine` do not.

**Anchor — `:147`, self-inflicted suicide damage:**

```csharp
            _avatar.health.ApplyDamage(new DamageInfo
```

`amount = 9999f`, `selfInflicted = true`. After the split this produces a predicted death with no
authoritative confirmation in offline mode. `DeathCommitment` must treat
`SimulationAuthority.Server` (which offline mode reports —
`SimulationAuthority` has no `Offline` member) as able to commit immediately, or the offline corpse
never despawns. Test this branch; it is the one that a networked-only reading of §C5 breaks.

---

## 8. `Assets/Scripts/Runtime/Weapons/HitscanWeaponDef.cs` · `BeamWeaponDef.cs` — the sort (F10)

**Anchor — `HitscanWeaponDef.cs:88`:**

```csharp
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
```

**Anchor — `BeamWeaponDef.cs:140`, identical defect:**

```csharp
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
```

Both: raw float distance, no tie-break, and `Array.Sort` is introsort — **unstable**, so even
first-seen-wins is not guaranteed and the order for equal keys can differ between array lengths.
`HitscanWeaponDef.cs:137` then `return`s after the first accepted hit, so this decides who takes the
damage. Replace with the canonical `(QuantizedDistance, StableColliderId)` comparator.

**Anchor — `HitscanWeaponDef.cs:78`:**

```csharp
            Vector2 dev = UnityEngine.Random.insideUnitCircle * Mathf.Tan(spreadDeg * Mathf.Deg2Rad);
```

→ `RngStream.WeaponSpread`, seeded `(match, shooterEntity, commandSequence)`, one stream advanced
sequentially across pellets. **`Mathf.Tan(spreadDeg * Mathf.Deg2Rad)` and the unit-disc mapping at
`:79` are preserved verbatim** — the cone geometry is not what is being changed.

**Anchor — `BeamWeaponDef.cs:37-38`, static state (F11):**

```csharp
        public static Vector3? PaintedPoint { get; private set; }
        public static event Action<Vector3?> PaintedPointChanged;
```

**No edit in C5.** Classify, record in the §C14 answer sheet as a known non-capturable global, extend
`StaticResetTests` to assert it resets. Fixing it belongs with the turret feature in Phase F. Same
disposition for `MissileLock.cs:29`'s `static event Action<TargetableEntity> LockWarning` — except
that `LockWarning`'s *raise* at `:102` is inside a tick and **must** go through C4's `LocalCuePolicy`
as a layer-2b cue, or every rollback re-alarms every cockpit.

---

## 9. `Assets/Scripts/Runtime/Weapons/HomingMissile.cs` — the roll (F13, F14)

**Anchor — `:34`:**

```csharp
        readonly HashSet<Flare> _seducedRolls = new HashSet<Flare>();
```

**Delete the field**, together with `:40` (`_seducedRolls.Clear();`) and `:150`
(`if (_seducedRolls.Add(flare))`). Once the roll is derived from `(missileEntity, flareEntity)` it is
idempotent by construction, so "have I rolled against this flare" no longer needs remembering. That
removes a Unity-object-keyed `HashSet` from the capture problem entirely.

**Anchor — `:152`:**

```csharp
                    if (Random.value < flareSeductionChance)
```

→ `RngStream.Ai` with `actionSequence = ProjectileEventIdentity.PairSequence(missile, flare)`.
`flareSeductionChance = 0.8f` and the strict `<` comparison are preserved verbatim.

**Anchor — `:141`:**

```csharp
            var flares = RegistryOf<Flare>.Items;
```

Iterate in ascending `EntityId`. `:155`'s `return` makes the first successful roll win, so registry
order (which is `OnEnable` order — `Registry.cs`) currently decides which flare seduces (F9). Same
class of defect as G7, different file.

---

## 10. Files C5 must **not** touch, and the check that proves it

| File / tree | Why | Check |
|---|---|---|
| `Assets/Scripts/Networking/Evidence/**` | B1 evidence. §C5, verbatim: *"do not modify it."* | Phase C done-criterion 9: `git diff --stat` clean. |
| `Tools/analyze-b1.py`, `Tools/b1-latency-matrix.sh`, `docs/MULTIPLAYER_B1_*` | Same. | Same. |
| `Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs` | §1.3: C1 owns it; *"C5 does **not** touch it; hit confirmation stays Phase D."* | `git diff --stat`. |
| `Assets/Scripts/Runtime/Movement/PlayerMotor.cs` | §1.3, verbatim. See §6 above. | `git diff --stat`. |
| `Assets/Scripts/Runtime/Core/GameEvents.cs`, `ObjectPool.cs` | C4 owns both. | `git diff --stat`. |
| `Assets/Scripts/Editor/Build/SmokeRunner.cs:217` | Editor/build tooling; asserts `Player Health.destroyOnDeath == false`. **The F17 decision must keep this assertion true**, or SmokeRunner is a second file C5 needs and does not own. | Run `SmokeRunner` after the `destroyOnDeath` decision. |
| `Assets/Scripts/Runtime/Vehicles/VehicleRoot.cs`, `FlyerMotor.cs`, `Sandbox/Features/Events/MeteorShowerEvent.cs` | Phase F per §5.2's deferred tier — but all three are on the damage path (`VehicleRoot.cs:101`, `FlyerMotor.cs:184`, `MeteorShowerEvent.cs:136`). | They keep the legacy `Explosion.Apply` overload (§3). |
