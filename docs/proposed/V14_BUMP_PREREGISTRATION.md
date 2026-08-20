# Protocol v14 — the post-launch bump. ENUMERATE-BEFORE-BUMP PREREGISTRATION.

Status: **proposed enumeration, not a transaction and not a decision.** Nothing in `docs/proposed/`
is compiled or shipped. This file exists to satisfy the launch plan's hard rule
(`docs/MULTIPLAYER_PLAN.md` §"Protocol atoms ride one bump"):

> *Every Phase F protocol atom — type-id tables, seat schema, `PlayerCommand` vehicle bits, reason
> codes, bandwidth rows — rides a single protocol bump together with D-5's messages. Enumerate the
> full atom set before opening that bump; a second Phase F bump is a process failure, not a schedule
> slip.*

Author: docs lane, author-only (no code, no TSVs, no Unity, no commits).
Base commit `73f1765e` · Predecessor: **v13, LIVE** — `protocol-history.tsv` row 13, A2 surface
fingerprint `26a657a1d2156a84`, 457 surface lines, golden `053eee32…5452bf`, E1 registry
`d362ef83e641d6c5`.

When this bump is opened it needs the same ritual v13 used: a reviewed, git-scoped, **freshness-pinned**
staged apply script (`Tools/session/apply-v13-launch.sh` is the shape) that the **user runs**. The
agent authors it and cannot perform it.

**Every byte figure below is DERIVED from declared codec sizes, not measured.** No bandwidth
allocation is claimed and `bandwidth-budget.tsv` rows stay `not-allocated` / `not-measured` until a
real capture exists. Surface-line counts marked *(est.)* must be replaced by
`Tools/check-simulation-boundary.sh --print-surface` output before the transaction is authored.

---

## 0. Two corrections to the brief that produced this document

Stated up front so they are not discovered mid-transaction.

1. **`TurretBrainState` does not exist.** There is no such struct, no `config.tsv` `state_struct`
   row and no turret golden vector anywhere in the tree. Commit `2952808f` did **not** land a turret
   adapter — its own "deliberately NOT in this commit" paragraph reads *"turret adapter + traverse/health
   replication (post-launch bump)"*. The turret state under `Assets/Scripts/Runtime/AI/TurretBrain.cs`
   is `[SimField]`-marked-up local `MonoBehaviour` state with no codec and no transport. Atom D below
   is therefore **create the struct**, not *move an existing one*.
2. **`BOT_PLAN.md` has no "T1.8" label and no "F4 wave" for vehicles.** The vehicle item is T1 item 8
   (`docs/BOT_PLAN.md:74-75`): *"Reserve the vehicle action and control-routing schema. Seat entry is
   a §C3 pre-simulation transaction; migrating seat gameplay itself is Phase F work."* Every "F4" hit
   in the repo names an unrelated finding (`ISimWorldQuery` has no overlap query) or an unrelated
   execution-map node (locomotion transition table). The vehicle deferral's real citation is
   `docs/proposed/V13_LAUNCH_BUMP_PREREGISTRATION.md:279`.

A third, smaller correction: the D-5 scope doc says *"with protocol v10 current"*. It is three bumps
stale. Its **allocation** of message IDs 9/10/11 is still correct and still unclaimed.

---

## 1. Atom inventory

Seven atoms. Five are wire atoms with new bytes; two are structural changes the other five force.

| # | Atom | Shape | New bytes | Forced by |
|---|---|---|---|---|
| **A** | D-5 predicted projectiles | 3 new messages, IDs **9 / 10 / 11** | 60 / ≤263 / 45 body | `MULTIPLAYER_D5_SCOPE_RESULT.md`; `protocol-history.tsv` row 11 unlocked ID 9 |
| **B** | Vehicle command channel | 2 `CommandButton` bits + 1 new component + 1 new message (ID **12**) | +1 B/command, +12 B component, 16 B body | `BOT_PLAN.md` T1 item 8; V13 §6 |
| **C** | Targeting-laser spot point | 1 new sparse avatar component | +15 B component | `feature-dod.tsv` `weapon.targetinglaser` answer_15 |
| **D** | Scene-entity state (turrets, generators, sensors) | 1 new message (ID **13**) + 1 new codec'd struct | ≤183 B body | `feature-dod.tsv` `turret.baseturret` answers 04/09/12; commit `2952808f` |
| **E** | Loadout refit selection | 1 new message (ID **14**) | 19 B body | V13 §6; `InventoryStation.Refit` has no networked caller |
| **F** | `ComponentMask` widening `byte` → `ushort` | changed in place | +1 B baseline, +1 B delta | forced by C + B: the mask byte is full at 8 components |
| **G** | `CommandButton` widening `byte` → `ushort` | changed in place | +1 B/command, +4 B/packet | forced by B: only bit 7 is spare and it is deliberately undefined |

**Subsumed, not a separate atom.** The `ReplicatedImpactCue` deferral — *"expect roughly one tick of
travel, about 1.5 m for a spinfusor disc… Closing that costs an impact position on the wire, which
this piece deliberately does not spend"* (`Assets/Scripts/Networking/Presentation/ReplicatedImpactCue.cs`)
— **is message 11's payload**. It is not an eighth atom; it is the reason atom A cannot ship
spawn-only.

**Already closed, do not re-carry.** V13 §6 listed *"consumption of the pitch field"* as deferred.
It landed in `b1ddc0a9`: `ReplicatedBeamCue`, `ReplicatedWeaponFireCue` and `TracerPresentation` now
read `PitchUnits`. The three weapon DoD rows (`weapon.chaingun`, `weapon.laserrifle`,
`weapon.shocklance`) whose answer_15 says *"needs aim pitch … belongs to the next version bump"* are
**stale text describing a closed atom** and should be retired, not implemented.

---

## 2. The structural fact that shapes everything else

`AvatarBaselineState.cs` today:

| Component | Index | Bytes |
|---|---:|---:|
| `PlayerMovementState` | 0 | 77 |
| `GroundProbeState` | 1 | 2 |
| `EnergyPoolState` | 2 | 39 |
| `HealthState` | 3 | 27 |
| `WeaponControllerState` | 4 | 31 |
| `AmmoInventoryState` | 5 | 72 |
| `PackControllerState` | 6 | 367 |
| | **`FullPayloadSize`** | **615** |

`ComponentMask` is a **`byte`**. A full baseline must carry mask `0x7f` exactly; a delta mask must be
a nonzero subset and `baseline.delta_mask` **rejects bit 7 (`0x80`)** — which is what keeps the
undefined-bit rejection branch reachable, the same reasoning that keeps `CommandButton` bit 7
undefined.

Atoms B and C each add a component. **Two components exhaust the byte** (mask becomes `0xff`), and
the `0x80` rejection branch becomes unreachable and the gate that exercises it becomes vacuous — the
exact failure mode v13 refused when it stopped `DefinedMask` at 127 instead of 255.

**Atom F is therefore not optional if both B and C land.** Widening `byte ComponentMask` → `ushort`
gives 16 component slots, keeps bits 9–15 undefined-and-rejected, and costs **1 byte on every full
baseline and 1 byte on every state delta**. The alternative — land only one of B/C in v14 and defer
the other — is a schedule choice for the owner, not an engineering escape, and it violates the
one-bump rule if the deferred one is known now (it is; it is in this document).

The same argument applies one layer up: `CommandButton` has exactly one spare bit and it is
deliberately undefined. Atom B needs **two** (vehicle lift-down and boost). Atom G is forced by the
same reasoning. See §3.B for the alternative (context-overloading existing bits) and why it is worse.

---

## 3. Per-atom detail

### Atom A — D-5 predicted projectiles (messages 9, 10, 11)

**The load-bearing design decision, stated so the bump does not re-derive it: the wire carries a
content id, never the projectile's parameters.** `ProjectileWeaponDef` has 20 authored fields —
`damage`, `splashRadius`, `impulseNs`, `muzzleSpeed`, `projectileGravity`, `lifetime`, `bounces`,
`bounciness`, `fuseSeconds`, `projectileRadius`, `sticky`, `damageType`, `bonusVsStructures`,
`projectilePrefabName`, `automatic`, `homing`, `homingTurnRate`, `homingAccel`, `maxSpeed`,
`inheritFactor`. **None of them belongs on the wire.** They are content, they are covered by D-9's
approved content hash in the 34-byte `ConnectionData` payload, and a peer that disagrees about them
is refused at approval rather than allowed to misparse. Putting gravity or blast radius in the spawn
record would be a second, drifting copy of a number the content manifest already pins — the same
mistake pattern the v13 seam bug punished. `WeaponContentId` (4 bytes) resolves all twenty on both
sides.

The nine `ProjectileWeaponDef` assets and what the census proves:

| Weapon | gravity | splash | bounces | fuse | homing | Deterministic today? |
|---|---:|---:|---:|---:|---|---|
| `Spinfusor` (Proj_Disc, id 7004) | 0 | 6 | 0 | 0 | no | yes — **the D-5 exemplar** |
| `Blaster` (7005) | 0 | 0 | 3 | 0 | no | yes |
| `Plasma` (7006) | 0 | 3 | 0 | 0 | no | yes |
| `Mortar` (7007) | 20 | 10 | 0 | 0 | no | yes |
| `GrenadeLauncher` (7008) | 20 | 7 | 10 | 2.0 | no | yes |
| `HandGrenade` (7008 prefab) | 20 | 7 | 3 | 2.5 | no | yes |
| `HavocBomb` (7009) | 20 | 12 | 0 | 0 | no | yes |
| `VehicleBlaster` (7005 prefab) | 0 | 0 | 0 | 0 | no | yes |
| `MissileLauncher` | 0 | 5 | 0 | 0 | **yes** | **no** |

**Pellet count is not a `ProjectileWeaponDef` field.** `pelletCount` belongs to the hitscan family
(`Chaingun`/`LaserRifle`/`Shocklance`, a different script GUID); `ProjectileWeaponDef.TryFireBound`
hardcodes pellet index 0 with the comment *"this weapon class fires one body per shot."* The
`PelletIndex` field below is kept anyway because `ProjectileEventIdentity.DeriveProjectile(shooter,
commandSequence, pelletIndex)` already takes it and the identity derivation is append-only — but it
is 2 bytes of forward compatibility, not a live requirement, and the bump may choose to drop it.

**Homing is the one real exclusion.** `MissileLauncher` chases a target selected by a Runtime
component; D-5's own gap #9 records that only *non-homing bound* projectiles are deterministic. The
recommendation is that the missile stays `simulation=ServerOnly` / `replication=StateSnapshots` in
`network-prefabs.tsv` and does **not** get a spawn record in v14. That keeps a `TargetEntityId` field
off message 9 entirely. → open question **Q1**.

#### Message 9 — `ProjectileSpawnRpc` (Reliable, server → observers)

| Field | Type | Bytes |
|---|---|---:|
| schema header | — | 2 |
| `ShooterEntity` | `EntityId` | 8 |
| `LaunchSequence` | `ulong` | 8 |
| `PelletIndex` | `ushort` | 2 |
| `WeaponContentId` | `StableContentId` | 4 |
| `SpawnTick` | `uint` | 4 |
| `Origin` | 3 × `int` millimetres | 12 |
| `Velocity` | 3 × `int` mm/s | 12 |
| `PredictionId` | `ulong` (0 = none) | 8 |
| | **body** | **60** |

`EntityId` is **not** on the wire: both peers derive it from
`ProjectileEventIdentity.DeriveProjectile(ShooterEntity, LaunchSequence, PelletIndex)` (salt 4).
Sending it would be a third declaration of a hash the simulation already owns. Position and velocity
use `int` millimetres to match `ProjectileState`'s existing quantum, not `SimVec3` floats — 24 bytes
either way, but the integer form is the one the sim already validates.

Declared max **128** (60 + 48 framing = 108). Same class as `SubmitInputRpc`.

**Validation rules:** `SpawnTick` within the accepted tick window; origin inside the map bound used
by `baseline.position_range`; `|Velocity|` ≤ the content's `maxSpeed` scaled to mm/s (derived from
`WeaponContentId`, so a lying velocity is rejected by content, not by a duplicated constant);
`WeaponContentId` must resolve in the frozen manifest or the message is rejected with a §C13 reason
code, never defaulted; `PredictionId` nonzero **must** match a pending prediction or the message
creates a second visual — this is D-5's stated must-not.

#### Message 10 — `ProjectileCorrectionRpc` (Unreliable, replaceable, sparse)

Batched, because the whole point of a sparse correction is that it is rare per projectile but may
cover several at once.

| Field | Type | Bytes |
|---|---|---:|
| schema header | — | 2 |
| `AuthoritativeTick` | `uint` | 4 |
| `Count` | `byte` (≤ `MaxCorrectionsPerMessage`) | 1 |
| per record: `EntityId` 8 + `Position` 12 + `Velocity` 12 | | 32 × N |
| | **body at N = 8** | **263** |

Declared max **320**. `MaxCorrectionsPerMessage = 8` is the batching factor and is itself a protocol
const → open question **Q2**. Delivery is Unreliable **and replaceable**: a correction that arrives
after a newer one for the same `EntityId` is dropped, never applied.

**Validation:** `Count` ≤ max and the declared body length must equal `2 + 4 + 1 + 32 * Count`
exactly — a length that does not match the count is rejected, not truncated. This is the v13 seam
lesson written as a rule.

#### Message 11 — `ProjectileImpactRpc` (Reliable, deduplicated)

| Field | Type | Bytes |
|---|---|---:|
| schema header | — | 2 |
| `EntityId` | `EntityId` | 8 |
| `ImpactTick` | `uint` | 4 |
| `ImpactPoint` | 3 × `int` mm | 12 |
| `ImpactNormal` | quantized 2-byte octahedral unit vector | 2 |
| `VictimEntity` | `EntityId` (0 = world) | 8 |
| `EventKey` | `ulong` (D-4 commit key) | 8 |
| `Outcome` | `byte` (closed enum) | 1 |
| | **body** | **45** |

Declared max **64**. Deduplicated through the landed D-4 event-key/commit path — the same key, twice,
is one impact.

**This is the atom that closes the ~1.5 m explosion offset.** `ReplicatedImpactCue.Play()` currently
reads `NetworkTransform.GetSpaceRelativePosition(true)` at despawn, which is the *previous* tick's
send because the despawn is issued inside the detonating tick. With message 11 the cue reads
`ImpactPoint` and the offset is zero by construction. The cue class must then stop reading
`NetworkTransform` — leaving both paths in place would make the bug reappear whenever the message is
lost, silently.

**Deliberately out of atom A:** the merge/cancel *production wiring* is code, not protocol, and does
not need this bump's permission — but D-5's own recommendation is that all three channels land
together and never spawn-only. `Assets/Tests/PlayMode/PredictedProjectileTests.cs` still does not
exist; the bump does not create it, the implementing lane does.

---

### Atom B — vehicle command channel

Vehicles are **entirely local today.** `VehicleSeat`/`VehicleRoot` carry no `NetworkObject`, no
`NetworkBehaviour`, no RPC and no adapter. `VehicleSeat.Update()` reads `PlayerInputRelay` directly
into `FlyerMotor` fields every frame. Two of four prefabs (`Vehicle_R35`, `Vehicle_Sparrow`) carry a
bare, inert `NetworkObject` that is a forge-history artifact (`NetworkIdentityForge.cs`), not
replication.

Seat model as it exists: `SeatRole { Pilot = 0, Passenger = 1, Bombardier = 2 }`; one
`VehicleSeat` MonoBehaviour per seat; occupancy is a single `PlayerAvatar _occupant` per seat with
**no vehicle-level roster and no stable seat index** — index is implicit
`GetComponentsInChildren<VehicleSeat>()` order. Content: Shrike / R35 / Sparrow 1 seat each, Havoc 3
(1 Pilot + 2 Passenger). **No `Bombardier` seat exists in any shipped content** — Havoc's bomb bay is
on its Pilot seat.

The atom splits three ways, and the split is the interesting part.

**B1 — control axes: zero new bytes.** `FlyerMotor` needs `moveInput` (Vector2), `lookInput`
(Vector2), `liftInput` (+1 up / −1 down), `boostHeld`. `PlayerCommand` already carries `MoveX`,
`MoveY`, `Yaw`, `Pitch`. The server knows authoritatively whether an avatar is seated, so those four
axes route to `FlyerMotor` instead of `PlayerMotor` with **no new field**. Fire routes through the
existing `Fire` bit; the Havoc bomb already rides `PlayerInputRelay.GrenadeThrown` (G), which v13's
`CommandButton.Grenade` bit already carries.

**What is genuinely missing is two bits**: `liftInput = -1` (currently RMB) and `boostHeld`
(currently Shift). `Jet` covers `liftInput = +1` (Space). That is the whole gap.

**B2 — atom G, the button widening.** Two bits, one spare, and the spare is deliberately undefined.
Options:

| Option | Cost | Consequence |
|---|---|---|
| **Widen `Buttons` `byte` → `ushort`** *(recommended)* | `PlayerCommandCodec.ByteSize` 14 → **15**; `PlayerCommandPacketCodec.ByteSize` 61 → **65** | `DefinedMask` 127 → **511** (9 bits); bits 9–15 stay undefined and rejected, so the fuzz gate's branch survives with 7 bits of headroom |
| Add a signed `sbyte Lift` axis + 1 bit for boost | same 14 → 15 / 61 → 65 | identical cost, and it spends the last button bit, so the next action costs another bump |
| Context-overload `Ski` as lift-down and `Jet`-double as boost while seated | 0 bytes | a bit whose meaning depends on hidden authoritative state. Replays, goldens and the E1 registry all become unreadable without seat context. **Not recommended** — it is exactly the implicit-mode coupling the wire schema exists to prevent |

At 60 Hz with the existing 4-command redundancy, +4 bytes/packet is **240 B/s per client uplink**
before framing. Uplink, not downlink, so it does not multiply by observer count. Stated, not
allocated. → open question **Q3**.

**B3 — seat occupancy: a new avatar component, not a vehicle roster.**

Occupancy is a property of the **player**, not the vehicle: it rides the avatar baseline, so late
join is solved by the mechanism that already exists, and clients reconstruct a vehicle's roster by
scanning avatars. A vehicle-side roster would need a second replicated entity type and a second
late-join path.

`SeatOccupancyState` — proposed **component 7**:

| Field | Type | Bytes |
|---|---|---:|
| schema header | — | 2 |
| `VehicleEntityId` | `EntityId` (0 = not seated) | 8 |
| `SeatIndex` | `byte` | 1 |
| `SeatRole` | `byte` (closed enum) | 1 |
| | **total** | **12** |

`SeatIndex` requires a **stable seat index**, which does not exist today (implicit child order). The
bump must freeze one — deterministic child-walk order, pinned by a test, the same shape as the
`MapColliderIdentity` walk `2952808f` used for scene turrets. → open question **Q4**.

**B4 — the seat transaction: message 12.** Entry is a §C3 pre-simulation transaction (BOT_PLAN T1
item 8) — a client *asks*, the server *decides*, per §C15.7 (a peer names its intent, never its
result). It must not be a command bit, because a bit cannot name *which seat*.

`SeatTransactionRpc` (Reliable, client → server):

| Field | Type | Bytes |
|---|---|---:|
| schema header | — | 2 |
| `RequestSequence` | `uint` | 4 |
| `VehicleEntityId` | `EntityId` | 8 |
| `SeatIndex` | `byte` | 1 |
| `Action` | `byte` — `Enter` / `Exit` / `Switch` | 1 |
| | **body** | **16** |

Declared max **64**. **This is the bump's only new inbound client message and therefore its only new
DoS surface.** It must be rate-limited per connection and every field range-checked before the
vehicle is looked up. `Exit` ignores `VehicleEntityId`/`SeatIndex` and uses the server's own record
of where the avatar is — a client that names a seat it is not in is answering a question it was not
asked.

**Deliberately out of atom B:** driver prediction. The vehicle transform is server-authoritative and
interpolated for everyone including the driver in v14. `MULTIPLAYER_DESIGN.md` §C11 says a vehicle is
driver-predicted *"only if its transform is itself deterministic under §C2"*, and `FlyerMotor` is a
`Rigidbody` motor stepped on `Time.deltaTime` — it is not. Making it deterministic is Phase F
locomotion work with its own gates; putting the *channel* on the wire now does not require it and
must not be read as claiming it.

---

### Atom C — the targeting-laser spot point

The finding, from `feature-dod.tsv` `weapon.targetinglaser` (stable_id 2021) answer_01: the producer
(`WeaponController._beamPaintPoint`, server-only scratch outside `WeaponControllerState`) and the
sole consumer (`SpotSystem.PollPainters`, a Runtime/Sandbox component `DedicatedServerSceneStripper`
**deletes from the server build**) never coexist in one process. On a dedicated server a held
targeting laser produces zero `SpotMarker`s. It is not degraded by packet loss; **it is absent at
zero loss.**

The beam-repeat lane's recommendation, carried forward verbatim from answer_15:

> *The bump owns one real choice: APPEND to `WeaponControllerState` (31 → 44 bytes, moving
> `AvatarBaselineComponentLayout.SizeAt(4)`, `FullPayloadSize` 615 and the weapon-component golden
> vectors, and charging 13 bytes to every avatar forever) versus a NEW SPARSE COMPONENT 7
> (`ComponentCount` 7 → 8, a new mask bit, paid only by avatars actually painting) — the second is
> the better shape for a weapon almost nobody carries, and neither may be chosen here.*

The byte math, completed:

| | Append to component 4 | New sparse component |
|---|---:|---:|
| Payload bytes | 13 (no new schema header) | 13 + 2 header = **15** |
| `FullPayloadSize` | 615 → 628 | 615 → **630** |
| Full baseline | +13 | **+15** |
| Movement-only sparse delta | +0 | **+0** |
| Delta that includes the weapon component | **+13, always** | +0 |
| Delta for an actual painter | +13 | +15 |
| `ComponentCount` | unchanged | 7 → 8 |
| Golden vectors moved | weapon-component vectors + all baseline/delta | all baseline/delta only |

**The sparse component is better, and the reason is sharper than "nobody carries the laser."**
`WeaponControllerState` carries `NextFireTick`, `SpinupSeconds`, `Bloom`, `FireHeld` and
`TriggerQueued` — it changes on essentially **every tick of combat**, so component 4 is in almost
every delta of an actively fighting player. Appending charges the 13 bytes to every shot fired by
every player in the match, forever, to serve a designation almost nobody sends. The sparse component
charges it only to painters.

`SpotState` — proposed **component 8** (after `SeatOccupancyState` at 7; ordering is arbitrary but
must be frozen):

| Field | Type | Bytes |
|---|---|---:|
| schema header | — | 2 |
| `Flags` | `byte` — bit 0 `Painting` | 1 |
| `SpotPoint` | `SimVec3` | 12 |
| | **total** | **15** |

`SimVec3` (3 × float32) rather than integer millimetres, because the consumer is a HUD marker and a
compass pip — not a hash input, not a collision, not a determinism surface. → open question **Q5**.

**The full baseline must carry it.** Answer_12 records why: *"when the atom lands, the spot point
must ride the FULL baseline and not the delta alone, or a late joiner will see teammates holding
lasers with no spots until each designation happens to move."* Full baselines carry all components by
construction, so this is satisfied automatically — but it means every avatar pays 15 bytes in the
full baseline whether painting or not. Full baselines are rare (first relevance, config change,
bounded recovery); deltas are the 30 Hz stream. The asymmetry is the whole argument.

**Consumption is in scope for this atom and unusually so.** Unlike v13's pitch field, shipping the
bytes without the consumer leaves the feature exactly as broken as it is now, and
`C6ElfAndLaserBeamTests` is described in answer_13 as *"a fact test that must be consciously retired
when the atom lands."* `SpotSystem.PollPainters` must re-point off `WeaponController.BeamPainting`
onto the replicated field, team-filtered client-side exactly as `SpotHud` already filters.
`SpotMarker` must **not** acquire a `NetworkObject` or a `network-prefabs.tsv` row — the atom
replicates a point, not an entity.

Also recorded, not fixed here: `TargetingLaser.asset` authors no `fireSound` (commit `3beaa732`
addressed the silence; verify before the bump whether it is still open).

---

### Atom D — scene-entity state (turrets, generators, sensors)

The honest gap, from `feature-dod.tsv` `turret.baseturret` (stable_id 5005) answer_12:

> *"A late joiner sees the turrets because they are in the SCENE it loads, not because anything sent
> them — which is the honest answer and also the whole gap. It receives no health, no energy, no
> destroyed/repaired state and no aim: a turret the server destroyed ten minutes ago appears intact
> and tracking to a joiner. Nothing in v12 carries scene-entity state, so this is a design gap, not a
> bug in a mechanism."*

`MapInitialPopulationCanonicalizer` hashes each turret's **initial** state into the map digest, so
both peers start from identical numbers and then diverge silently forever. `BaseTurret.prefab` has no
`NetworkObject` at all; the six scene turrets stay deliberately unregistered in
`network-prefabs.tsv`. The same gap presumably covers `Generator`, `ForceField`, `ForceField_Large`,
`PulseSensorMast`, `InventoryStation`, `VehicleStation` — none of which has a DoD row, which is
itself worth recording.

**Split the atom, because the two halves have opposite delivery requirements.**

**D1 — health / power / destroyed: message 13, Reliable.** These are rare, discrete, latching
transitions that a late joiner must recover exactly.

`SceneEntityStateRpc`:

| Field | Type | Bytes |
|---|---|---:|
| schema header | — | 2 |
| `AuthoritativeTick` | `uint` | 4 |
| `Count` | `byte` | 1 |
| per record: `EntityId` 8 + `HealthUnits` `ushort` 2 + `Flags` `byte` 1 | | 11 × N |
| | **body at N = 16** | **183** |

Declared max **256**. `Flags` bit 0 `Powered`, bit 1 `Destroyed`, bits 2–7 undefined and rejected.
`HealthUnits` is a `ushort` fraction of the entity's authored max, resolved from content — **not** an
absolute float, because max health is content and is already covered by the D-9 hash.

A full sweep of every scene entity is sent once on late join (as many messages as `Count` requires);
after that only changed records are sent. → open question **Q6** on whether "changed" is a per-entity
dirty flag or a periodic full sweep.

**D2 — traverse: recommended NOT a Tarsiege message.** `TurretBrain` aims every frame on every peer
with a purely local FSM, so a remote client sees a plausible-but-occasionally-wrong barrel.
`bandwidth-budget.tsv` row 7013 records what closing it costs: *"a NetworkTransform on the yaw pivot,
or an aim field in a future state channel, ADDS a genuine stream to this row and must be measured,
never assumed free."*

The cheapest correct answer is an NGO `NetworkTransform` on the yaw pivot — **engine bytes, zero
Tarsiege protocol surface, A2-006 reports zero**, exactly as the eleven projectile prefabs already
do. That is a `network-prefabs.tsv` + prefab change, not a protocol atom, and it does **not** need
this bump. Recommending it here so the bump does not absorb it by reflex. → open question **Q7**.

**D3 — `TurretBrainState`.** If the owner wants turret AI state (current target, lock timer, refire
clock, threat memory) captured rather than merely replicated-in-effect, answer_04 states the price
exactly: *"a codec'd state struct in Tarsiege.Simulation with a `config.tsv` `state_struct` row and a
blessed golden vector, i.e. a PROTOCOL-SURFACE change under A2-006."* **This preregistration
recommends against it in v14.** D1 makes a late joiner see the right turret; D2 makes it point the
right way; capturing the brain's timers serves determinism and replay, which no v14 consumer needs.
It is a real atom and it is named here so that deferring it is a decision rather than an omission.
→ open question **Q8**.

---

### Atom E — loadout refit selection (message 14)

V13 shipped the `Interact` bit, so a client can *reach* a station. It cannot say **which loadout**:
`InventoryStation.Refit(PlayerAvatar, Loadout)` is called only from `InventoryScreen.cs` and
`Assets/Scripts/Networking/` contains no reference to it. Station *interaction* is wired; station
*refit selection* is not.

`LoadoutRefitRpc` (Reliable, client → server):

| Field | Type | Bytes |
|---|---|---:|
| schema header | — | 2 |
| `RequestSequence` | `uint` | 4 |
| `StationEntityId` | `EntityId` | 8 |
| `LoadoutContentId` | `StableContentId` | 4 |
| `ArmourTier` | `byte` | 1 |
| | **body** | **19** |

Declared max **64**. Second inbound client message; same rate-limit and range-check requirement as
message 12. The server re-validates that the avatar is actually in the station's volume, on the right
team, and that the loadout is legal for the tier — a client naming a loadout is naming an intent, and
`ArmourTier` in particular must be re-derived server-side, not trusted, because armour tier gates flag
carrying (heavy cannot cap).

---

## 4. Sizing summary

### Per-snapshot deltas (assumes all seven atoms land)

| Shape | v13 | v14 | Δ | Composition |
|---|---:|---:|---:|---|
| `ComponentCount` | 7 | **9** | +2 | seat (12) + spot (15) |
| `FullPayloadSize` | 615 | **642** | +27 | 615 + 12 + 15 |
| `AvatarBaselineFullCodec.ByteSize` | 669 | **697** | +28 | +27 payload, +1 mask widening |
| `AvatarStateDeltaCodec.MaxByteSize` | 654 | **682** | +28 | same |
| delta fixed header | 39 | **40** | +1 | mask `byte` → `ushort` |
| movement-only sparse delta | 116 | **117** | +1 | 40 + 77 |
| seated player's delta (movement + seat) | — | **129** | — | 40 + 77 + 12 |
| painter's delta (movement + spot) | — | **132** | — | 40 + 77 + 15 |
| `PlayerCommandCodec.ByteSize` | 14 | **15** | +1 | `Buttons` `byte` → `ushort` |
| `PlayerCommandPacketCodec.ByteSize` | 61 | **65** | +4 | 4 command slots |

**Read the delta column, not the baseline column.** The 30 Hz per-visible-entity delta is the stream
that multiplies by observers; the full baseline is rare. A non-seated, non-painting player pays
**+1 byte per delta** — the mask widening and nothing else. That is the design working: two new
components cost almost nothing to players who are not using them.

### New messages

| ID | Name | Delivery | Body | Declared max | Direction |
|---:|---|---|---:|---:|---|
| 9 | `ProjectileSpawnRpc` | Reliable | 60 | 128 | server → observers |
| 10 | `ProjectileCorrectionRpc` | Unreliable, replaceable | ≤263 (N=8) | 320 | server → observers |
| 11 | `ProjectileImpactRpc` | Reliable, dedup | 45 | 64 | server → observers |
| 12 | `SeatTransactionRpc` | Reliable | 16 | 64 | **client → server** |
| 13 | `SceneEntityStateRpc` | Reliable | ≤183 (N=16) | 256 | server → observers |
| 14 | `LoadoutRefitRpc` | Reliable | 19 | 64 | **client → server** |

Message ID 4 stays retired (`_replicatedHealth`, removed at v11). Next free after this bump: **15**.

### ⚠ The RPC-maximum ceiling — a finding, not a footnote

`BaselineFullRpc` (message 6) declares max **768**. Framing is 48 bytes (v13's arithmetic:
`669 + 48 = 717 < 768`).

| | v13 | v14 |
|---|---:|---:|
| Full baseline body | 669 | 697 |
| + framing | 717 | **745** |
| Declared max | 768 | 768 |
| **Headroom** | 51 | **23** |

**Twenty-three bytes.** One more avatar component of any size ≥ 24 bytes breaks message 6, and
`PackControllerState` alone is 367 bytes — the components on this struct are not small. Raising the
declared maximum is itself protocol surface (`protocol-messages.tsv` `max_size`), so it cannot be
done quietly later.

**Recommendation: raise `BaselineFullRpc` and `StateDeltaRpc` maxima 768 → 1024 in this same bump.**
A declared maximum is a bound, not an allocation — raising it costs zero bytes on the wire and buys
the headroom that makes v15 not-forced. Not doing it now means the *next* component after v14 costs a
version bump for a reason that has nothing to do with the feature. → open question **Q9**.

### Surface-line estimate

v13 moved 6 added + 9 changed on a 451 → 457 surface. v14 *(est.)*:

| Atom | Added *(est.)* |
|---|---:|
| A — three message structs + codecs + consts | 50–60 |
| B — 2 enum members, `SeatOccupancyState`, `SeatTransaction` + `SeatAction` enum | 22–28 |
| C — `SpotState` + codec | 8–10 |
| D — `SceneEntityState` + codec + flags enum | 12–16 |
| E — `LoadoutRefit` + codec | 8–10 |
| F/G — widenings, counts, sizes (mostly *changed in place*) | 4–6 added, ~14 changed |
| **Total** | **≈ 105–130 added, ≈ 25–30 changed** |

**Surface 457 → roughly 560–585.** That is on the order of **twenty times v13's six lines.** This is
not an argument against the bump; it is the argument *for* this document. A surface change of that
size discovered incrementally is how a project ends up with two Phase F bumps.

---

## 5. Risk — the v13 lesson, generalized

v13's near-miss is the model for this section. `Assets/Scripts/Networking/Players/BaselineMessages.cs`
— `StateDeltaMessage.NetworkSerialize` — carried a **hard-coded `37`** for the delta header size.
`PitchUnits` moved the header to 39, the literal did not move, the reader parsed two mid-struct bytes
as `PayloadLength`, and **every delta was rejected as `baseline_invalid`**. The codec was correct. The
goldens were correct. The E1 registry was correct. A hand-rolled reader that duplicated the layout was
not, and no codec golden test could structurally see it. Fixed in `b1ddc0a9` by deriving
`headerSize = AvatarStateDeltaCodec.MaxByteSize - AvatarBaselineComponentLayout.FullPayloadSize`, and
pinned by a new `Assets/Tests/EditMode/Networking/BaselineMessageWireTests.cs` at the
FastBufferWriter/`ReadNetworkSerializable` level.

**v14 moves `FullPayloadSize`, `ComponentCount`, the mask width, the delta header width, the command
width and the packet width simultaneously.** Every duplicate of any of those numbers is a v13-class
bug waiting.

### The enumerated duplicate-layout register

Every one of these must be inspected and listed in the transaction, with a verdict, before the apply
script is authored.

| Site | Duplicates | Break mode under v14 |
|---|---|---|
| `Assets/Scripts/Networking/Players/BaselineMessages.cs` | baseline/delta/control framing at the NGO serializer seam | the `37` bug's home. Its derivation survives a `FullPayloadSize` change **only if** the mask-width change is also derived and not literal. **Re-verify, do not assume.** |
| `Tools/wire/schema.py` + `Tools/wire/schema/{fields,types,quantization,messages,vectors,registry-history}.tsv` | the **second independent declaration** of every field, width and quantization | fails closed (E1-008 fingerprint divergence, exit 1) rather than silently — but it is six hand-edited TSVs, and it is what makes the byte claims checkable instead of asserted |
| `Tools/wire/decode.py` | consumes registry `layout_bytes()` + framing constants | surfaces drift as E2-008 "declared layout mismatch" |
| `Tools/boundary/a2/codec-sizes.tsv` | type widths **and** `PlayerCommand` 14 / `PlayerCommandPacketMessage` 61 / `BaselineFullMessage` 669 / `StateDeltaMessage` 654 as literals | four literals this bump moves; `schema.py`'s docstring says these "become generated views of the registry" — **future tense, still independent tables today** |
| `Tools/boundary/a2/protocol-messages.tsv` | message id / max_size / delivery / per-message fingerprint | six new rows + two `max_size` changes if Q9 is taken |
| `Tools/boundary/a2/config.tsv` | 10 `state_struct` rows | needs rows for every new codec'd struct, or A2-006 stops governing it |
| `Tools/boundary/a2/golden/protocol-vectors.tsv` | **deny-listed** blessed bytes | every baseline/delta/command vector moves; new vectors for six messages and two components |
| `Tools/boundary/a2/protocol-history.tsv` | **deny-listed** append-only ledger | row 14 |
| `Tools/boundary/a2/bandwidth-budget.tsv` | entity/message rows | rows for messages 9–14; turret row acquires a budget the moment traverse or health replicates (answer_10 says so explicitly) |
| `Tools/boundary/a2/network-prefabs.tsv` | 14 rows | 7004–7012 move `simulation=ServerOnly` → predicted and `replication=StateSnapshots` → `SpawnOnceSparseCorrections` as D-5 lands (row 7004's note pre-declares exactly this) |
| `Tools/boundary/a2/feature-dod.tsv` | answer columns asserting "adds no message, struct field, enum member" | ~20 rows currently assert zero surface movement; those assertions become false. `weapon.targetinglaser` answer_13's "fact test that must be consciously retired" is a *scheduled* retirement, not drift |
| `Assets/Tests/**` literal offsets | `D6BaselineCodecTests` (envelope sum, sparse length 39+), `D6GoldenVectorRoundTripTests` (frozen sparse length), `PlayerCommandCodecTests` (undefined bit pin), `PlayerCommandTotalityTests` (fan-out arity), `MissingCommandResolverTests`, `BaselineMessageWireTests` | v13 moved eleven pin classes for two fields. v14 moves more. Enumerate them from a failing run, not from memory |

Explicitly **cleared** by inspection: `Tools/replay/format.py` (stores opaque records, documented as
not deserializing simulation state), `Tools/services/registry/`, `Tools/services/identity/`
(unrelated discovery/identity wire formats), `Tools/art/make_lut.py`,
`Tools/blender/export_kitbash.py` (not wire readers).

### A new gate this bump should ship

Per the repo convention that *every new gate ships a planted failing fixture*: a lint that **fails on
any integer literal equal to a governed codec size, header size or component count appearing outside
the codec that owns it**. Seeded with a planted `37`, it would have caught the v13 bug before the
matrix did. This is the only durable answer to "find every hand-rolled reader" — the register above
is a snapshot and will go stale.

### Other risks

- **Two new inbound client messages (12, 14).** v13 explicitly noted its atoms added *"no unbounded
  field, no new allocation and no new rejection path — no new DoS surface."* **v14 cannot say that.**
  Rate limiting and fail-closed range checking are requirements, not polish.
- **The undefined-bit branches.** `CommandButton` bits 9–15 and `ComponentMask` bits 9–15 must stay
  undefined-and-rejected. If either widening consumes its whole width, the fuzz gate goes vacuous —
  the failure v13 refused by stopping `DefinedMask` at 127.
- **`ConnectionData` stays exactly 34 bytes.** Only the version value moves 13 → 14. A v13 client is
  refused at approval with `ProtocolVersionMismatch` — designed behaviour, and it means **every
  player and every built server must be on the same side of this bump.** Every v13 build in
  circulation, including anything handed to playtesters, is superseded on the day this lands.
- **`RuntimeCandidateAttestation`'s identity becomes `v14-{manifestHash}`**; its pin moves.
- **D-5's determinism claim rests on content.** Message 9 carries a content id and no parameters,
  which is only safe because D-9's content-approval matrix passes. If content is edited after the
  approval and before the bump, the spawn record resolves to different physics on two peers and the
  divergence is invisible until it is a desync. §6's freeze rule is load-bearing for atom A
  specifically.

---

## 6. Sequencing — and the content freeze

**This bump lands after the community playtest, not before.** Stated as constraints rather than a
schedule:

1. **v13 must have real play behind it.** v13 put four action bits and an aim field on the wire and
   its consumption wave landed in `b1ddc0a9`. None of it has faced a community match. A bump opened
   on top of unvalidated v13 behaviour cannot tell a v14 bug from a v13 one.
2. **The playtest must run on a frozen v13 build family.** Content freeze rules apply for the whole
   window: `Assets/Resources/Data/**` (weapon defs, vehicle defs, turret barrels, loadouts), prefabs
   and the map are inputs to the D-9 canonical manifest, and every edit invalidates the approved
   hash and refuses the built clients. **Atom A depends on this being true historically**, not just
   at bump time — see the last risk in §5.
3. **The playtest's findings may add or delete atoms.** That is not a violation of the one-bump rule;
   it is the reason to enumerate *before* opening rather than *while* implementing. This document is
   revised, then frozen at the moment the transaction is authored.
4. **Open the bump from a clean tree.** v13 is frozen the moment it is live: any new const, enum
   member or struct field under `Assets/Scripts/Simulation/` fails A2-006 on sight. There is no
   partial-landing path.
5. **The atoms have an implementation order even though they share one version.** Atoms F and G
   (widenings) first — they are pure plumbing, they move the most pins, and every other atom sits on
   them. Then C (one component, smallest blast radius, a real feature end-to-end). Then B, D, E.
   Then A last and largest, because D-5 must land all three channels together and never spawn-only.
6. **One version number, one history row, one apply script, one blessing.** Splitting v14 into
   v14/v15 to make a deadline is the *"second Phase F bump is a process failure"* outcome the plan
   names by name.

---

## 7. Deliberately NOT in this bump

Each is real. None is needed by the atoms above, and each would widen a surface that is already
growing twentyfold.

- **Driver prediction for vehicles.** `FlyerMotor` is a `Rigidbody` motor on `Time.deltaTime` and is
  not deterministic under §C2. The channel does not require it. Phase F locomotion work, own gates.
- **Turret traverse as a Tarsiege message** (atom D2). An NGO `NetworkTransform` on the yaw pivot is
  engine bytes and zero protocol surface. Q7 may overturn this.
- **`TurretBrainState`** (atom D3). Named, priced, deferred — a decision, not an omission. Q8.
- **A vehicle-side seat roster on the wire.** Occupancy rides the avatar (B3); a vehicle roster would
  be a second entity type and a second late-join path for the same fact.
- **Homing missile prediction.** `MissileLauncher` is the one non-deterministic projectile; it stays
  `ServerOnly` / `StateSnapshots`. Q1.
- **Suppressing the owner client's local double-actuation.** Still open, still a presentation-gate
  concern (`INetworkOwnerPresentationGate`), still not a schema change. Unchanged from V13 §6.
- **Bandwidth allocation.** Rows for messages 9–14 are added as `not-allocated` / `not-measured`. No
  figure in §4 is a measurement, and the `projectiles-200` capture the D-5 doc requires still does
  not exist under `Artifacts/`.
- **Any threshold retune** — `MaxHeldRepeatTicks`, `FutureTicks`, `MaxBytesPerSecond`, the overrun
  ladder (now windowed-decay per ADR-0010). Forbidden by `docs/POSTURE.md`; none is touched.
- **Retiring the three stale weapon DoD answer_15 rows** (`chaingun`, `laserrifle`, `shocklance`)
  that still say aim pitch "belongs to the next version bump." Pitch landed at v13. Correcting them
  is a TSV edit that should happen *before* this bump, so the bump's own DoD sweep is not reading
  fiction.
- **Chat, voice, spectator, scoreboard, CTF flag state, kill feed.** Checked: none is a scheduled
  atom. The kill feed is already a §C5 layer-3 committed effect on the existing reliable channel; the
  "flag" reference in `MULTIPLAYER_DESIGN.md` is contract prose illustrating composable entity
  policy, not a Tarsiege feature row. If the community playtest surfaces one of these, it is added
  here before the bump opens — not after.

---

## 8. Open design questions — these need the owner, not a lane

| # | Question | Why it cannot be decided in a lane |
|---|---|---|
| **Q1** | Does `MissileLauncher` get a spawn record in v14, or stay server-only? | Including it forces a `TargetEntityId` field on message 9 **and** a determinism claim for homing that D-5's own gap #9 refuses. Excluding it means one weapon feels different from the other eight. Design, not engineering. |
| **Q2** | `MaxCorrectionsPerMessage` — is 8 right? | It sets message 10's declared maximum and therefore its `protocol-messages.tsv` row. Getting it wrong costs a bump. It should be chosen against a real projectile-density figure, and no `projectiles-200` capture exists. |
| **Q3** | Widen `CommandButton` to `ushort` (+1 B/command, +4 B/packet, 240 B/s uplink) or context-overload existing bits (0 bytes, hidden mode coupling)? | This is the only atom that adds bytes to the **uplink at 60 Hz**. It trades bandwidth against wire legibility, and legibility is what the schema exists for. |
| **Q4** | What is a vehicle's stable seat index? | No stable index exists today (implicit child order). Whatever is chosen is frozen forever by message 12 and `SeatOccupancyState`. A deterministic child walk pinned by a test is the recommendation; the *rule* is the owner's. |
| **Q5** | `SpotPoint` as `SimVec3` floats (12 B) or integer millimetres (12 B)? | Same size. Floats are simpler for a HUD marker; integers match every other position on this wire and keep the door open to hashing the spot later. A consistency call. |
| **Q6** | Message 13: per-entity dirty flags, or a periodic full sweep of all scene entities? | Dirty flags are cheaper and can silently drop a transition; a sweep is self-healing and constant-cost. This is a reliability-vs-bandwidth posture decision. |
| **Q7** | Turret traverse: `NetworkTransform` on the yaw pivot (engine bytes, zero surface) or an aim field in message 13 (Tarsiege bytes, measurable, governed)? | `bandwidth-budget.tsv` row 7013 says either "ADDS a genuine stream… must be measured, never assumed free." The recommendation is `NetworkTransform`; the tradeoff is governance visibility. |
| **Q8** | Does `TurretBrainState` land in v14? | Deferring it is correct for v14's consumers and wrong if a replay or a determinism claim needs turret AI captured. Only the owner knows whether that claim is coming. |
| **Q9** | Raise `BaselineFullRpc` / `StateDeltaRpc` declared maxima 768 → 1024 in this bump? | 23 bytes of headroom after v14. A maximum is a bound, not an allocation, so raising it is free — but it is protocol surface and cannot be done quietly later. **Strongly recommended.** |
| **Q10** | The **`Flare`** action level. | `feature-dod.tsv` `pack.cloakpack` answer_06 named an action-pulse channel for *"Pack (and Grenade/Mine/Interact/**Flare**)"*. v13 shipped four bits and no Flare. `FlareDispenser.Pop()` has **zero callers anywhere in the tree**, so it may be dead content rather than a live gap — but it was never explicitly closed or re-deferred. Confirm scoped-out or allocate a bit while atom G is widening the field anyway (marginal cost: zero). |
| **Q11** | Ordering of new components 7 and 8. | Arbitrary but frozen forever, and it determines which golden vectors move. Seat-then-spot is assumed throughout this document purely for arithmetic. |

---

## 9. What the transaction will look like

Not authored here. Recorded so the shape is not improvised later.

```bash
bash Tools/session/apply-v14-<name>.sh --check     # writes nothing; prints every pin
bash Tools/session/apply-v14-<name>.sh             # the blessing
```

Its defining property is the **freshness pin**: it re-checks that the tree is byte-for-byte what the
reviewer approved — recorded `HEAD`, the v13 surface fingerprint `26a657a1d2156a84`, protocol version
13, the frozen golden sha, the last history row, and a sha-256 on **every file it touches or reads**
— and exits `2 "void"` with no writes if anything moved. A script without that pin launders an
unreviewed tree through a reviewed-looking wrapper and is worse than none.

Deny-listed and performed **only** by the script: `Tools/boundary/a2/golden/protocol-vectors.tsv`
(install), `Tools/boundary/a2/protocol-history.tsv` (append row 14).

**Running it is the human act.** The agent authors it and cannot write a golden or a history row.

Given v14's size, escalate to a frontier-tier reviewer before the script is authored — the repo's own
rule for wire format and protocol enums, and this bump is six messages, two widenings and two
components.

---

## 10. Owner decisions — 2026-08-20

Recorded from a live owner session on the frontier tier (Fable), per the standing rule that the 11
questions are owner + frontier-tier work. Each was decided against the verification sweep in §10.2,
not this document's text alone. These are **pre-playtest decisions**: §6 still holds — the bump
lands after the community playtest, playtest findings may add or delete atoms, and this document
freezes only when the transaction is authored.

| # | Decision | Consequence recorded |
|---|---|---|
| **Q1** | `MissileLauncher` stays `ServerOnly` / `StateSnapshots`; **no spawn record in v14** | no `TargetEntityId` field on message 9 |
| **Q2** | **`MaxCorrectionsPerMessage = 8`** stands | a tick needing more than 8 sends a second message — the const is packaging, not capacity, so it can never be "too small" |
| **Q3** | **Widen `CommandButton` `byte` → `ushort`** (no context-overloading, no lift axis) | codec 14 → 15, packet 61 → 65; message 1's declared max is UNCHANGED at 128 (65 + 48 framing = 113) |
| **Q10** | **Flare gets a defined bit** | assumed allocation: lift-down bit 7, boost bit 8 (per §3.B), `Flare` bit 9 → `DefinedMask` 127 → **1023**; bits 10–15 stay undefined-and-rejected (6 bits of fuzz headroom). One more enum member on atom G's surface estimate. Follows the `Grenade` shape: a level bit, server derives the rising edge |
| **Q4** | Stable seat index = **deterministic child walk, pinned by a test** (the `MapColliderIdentity` shape) | the four existing walk sites must observe the frozen order: `VehicleRoot.cs:34`, `VehicleSeat.cs:326`, `InteractionProbe.cs:65`, `PatrolWaveEvent.cs:165` |
| **Q5** | `SpotPoint` = **3 × `int` millimetres**, not `SimVec3` floats | §3.C's field table is amended accordingly; total stays 15 bytes; matches `ProjectileState.PositionQuantumMillimetres = 1` — one number form on one wire, and the door stays open to hashing spots later |
| **Q11** | **Component 7 = `SeatOccupancyState`, component 8 = `SpotState`** | every §4 arithmetic table stands as written |
| **Q6** | Message 13 sends **each transition immediately, plus a slow full sweep** of all scene entities as a self-healing backstop | a missed edge (a server logic bug — the message is reliable, so not transport loss) heals within one sweep period; at order-tens of scene entities a sweep is ~2 messages, cost negligible. Sweep cadence is implementation freedom, not protocol surface |
| **Q7** | Turret traverse = **NGO `NetworkTransform` on the yaw pivot** | NOT part of this bump (prefab + `network-prefabs.tsv` change, zero A2-006 surface); condition: `bandwidth-budget.tsv` row 7013 gets a **measured** figure — never assumed free |
| **Q8** | **`TurretBrainState` deferred past v14** | the deferral is a recorded decision, not an omission; revisit only when a replay/determinism claim about turret AI has a real consumer |
| **Q9** | **`BaselineFullRpc` and `StateDeltaRpc` declared maxima 768 → 1024** in this bump | two `max_size` changes in `protocol-messages.tsv`; fits the 1200 ceiling; v15 is no longer forced by the next small component |

### 10.1 Corrections to this document found during the decision session

1. **§8 Q10's claim "`FlareDispenser.Pop()` has zero callers anywhere in the tree" is false at this
   document's own base commit.** `VehicleSeat.OnFlare()` calls `_dispenser.Pop()` (present at
   `73f1765e` and at HEAD), the input backend binds "Flare" to keyboard H / D-pad left as
   `ClientInputPulse.Flare` (`InputSystemClientBackend.cs:34,82`), and `HomingMissile` retargets
   onto popped flares (`_flareTarget`). Flares are a live seated countermeasure, not dead content —
   without Q10's bit they would silently stop working in online play the moment seated input routes
   through `PlayerCommand`, while the missiles that chase them stay lethal. This upgraded Q10 from
   "confirm scoped-out" to an allocation.
2. Confirmed and previously unstated: **atom G does not move message 1's declared max** —
   `PlayerCommandPacketMessage` 61 → 65 body + 48 framing = 113 < 128.

### 10.2 What was verified against the tree for these decisions

`DefinedMask = 127` and the undefined-bit rejection branch (`PlayerCommand.cs:94,333`);
`ComponentMask` is a `byte` with `0x7f`-exact full baseline and `0x80`-reject delta
(`AvatarBaselineState.cs:78,118`); `FullPayloadSize = 615` (`AvatarBaselineState.cs:384`); implicit
seat order via `GetComponentsInChildren<VehicleSeat>` (`VehicleRoot.cs:34` plus three more walk
sites); projectile positions are integer millimetres (`ProjectileState.cs:56`);
`protocol-messages.tsv` maxima 768/768 with the 48-byte framing allowance, message 4 absent, next
free ID 9. All consistent with this document except the Q10 flare claim above.
