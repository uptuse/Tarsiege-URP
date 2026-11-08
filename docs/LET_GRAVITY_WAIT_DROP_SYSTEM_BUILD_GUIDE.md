# Let Gravity Wait - Drop System Build Guide

**Status:** Design locked; implementation pending  
**Product authority:** `docs/LET_GRAVITY_WAIT_BRAND_BIBLE.md` section 7A  
**Implementation target:** Unity project in this repository  
**Required editor interface:** Unity MCP

## Goal objective

Use this exact objective when starting the dedicated implementation task:

> Build the Let Gravity Wait Drop system end to end in Unity. Deliver the complete
> authoritative match loop, content infrastructure, vehicle recovery, Armory unlock
> inventory, all six Drop items, procedural placeholder assets, UI and announcer hooks,
> networking and late-join behavior, debug tools, automated tests, Play-mode validation,
> screenshots, and implementation documentation. Do not stop at scaffolding, isolated
> prefabs, or design notes. Continue until every Definition of Done gate in this guide is
> proven or a concrete project-level blocker is documented with evidence.

The implementation task should create a Codex goal with that objective. It should not
reinterpret the product rules below without returning to the branding task for a decision.

## Required operating rules

1. Use Unity MCP as the primary interface to the Unity Editor.
2. Confirm the Editor is open, connected, and pointed at this project before changing it.
3. Inspect the current scene, scripts, prefabs, manifest registrations, Console, tests, and
   compilation status before selecting integration points.
4. Make scene, prefab, component, material, and project-setting changes through Unity MCP
   whenever the MCP supports them.
5. Direct C# file edits are permitted, but compilation must be awaited and the Unity Console
   inspected before any new type is used in a scene or prefab.
6. Validate visual work with Unity screenshots and behavior in Play mode.
7. Preserve unrelated user changes in the dirty worktree.
8. Do not directly edit serialized Unity YAML while Unity MCP can perform the operation.
9. Do not replace the existing simulation, networking, inventory, vehicle, sensor, generator,
   or match systems with parallel substitutes.

## Product contract

A **Drop** is a contested technology event that makes remote, underused terrain valuable.
It is not player insertion, random personal loot, a build phase, or a second scoring object.

The complete player story is:

1. A Drop type and remote Drop Zone are announced.
2. Both teams scramble toward it.
3. A cargo-capable vehicle clamps the Tech Crate.
4. The visible carrier runs the crate home while the enemy attempts to steal it.
5. The Armory decodes the crate.
6. One match-limited team item becomes available.
7. The team turns that item into a route, infiltration, deception, or Generator attack.

The Key still wins the match. Drops only create opportunities to complete a Claim.

The system is designed for a battlefield target of **64 active Riders / 32v32**. A Drop
is the match's remote third front, alongside the Key run and base attack/defense. It should
attract a meaningful squad and vehicle response without summoning every Rider into one pile.
The implementation must remain functional at smaller test populations, but its authority,
presentation, bot allocation, bandwidth, and performance decisions are made against the
64-Rider target. Publicly promising that number remains conditional on the project's existing
measured launch gates.

## Locked vocabulary

| Concept | Player-facing term |
|---|---|
| Event | **Drop** |
| Authored landing location | **Drop Zone** |
| Physical cargo | **Tech Crate** |
| Vehicle interaction | **Clamp** |
| Home delivery location | **Armory load bay** |
| Team reward | **Unlock** |
| Drop attack item | **Siege Charge** |
| Linked movement device | **Teleporter** |
| Momentum device | **Launch Pad** |
| Temporary surface | **Field Wall** |
| Temporary resupply device | **Forward Armory** |
| Sensor-deception device | **Echo Beacon** |

Use `InventoryStation` as the existing code name where necessary. Player-facing UI and copy
say **Armory**.

## Existing architecture to preserve

The implementation must integrate with these current decisions and seams:

- NGO 2.11 provides session lifecycle, ownership, spawn/despawn, and transport. Gameplay
  replication remains custom where the existing project requires it. See ADR-0002.
- The authoritative game tick is 60 Hz, with two 120 Hz movement substeps. Timers that
  influence gameplay use simulation time, not presentation wall clocks. See ADR-0003.
- Dynamic colliders require lifecycle-owned stable identity and registration. Drop crates,
  pads, walls, teleporters, and deployable Armories cannot bypass the lifecycle or collider
  registry. See ADR-0007.
- Simulation-spawned objects use the bit-50 identity namespace and the existing
  `SimulationSpawnedEntityIds` path. Do not invent a fifth entity-ID producer.
- `MatchDirector` is the sole match-state authority and exposes the match seed.
- `InventoryStation` is the current Armory/resupply implementation.
- `PackController` already owns equipped Packs, deployment, lifecycle binding, and one Rig
  slot. Drop items extend this route rather than creating a second equipment controller.
- `Generator`, `Health`, and `PowerNetwork` own Generator health and power state.
- `SensorNetwork`, `PulseSensor`, `TargetableEntity`, `JammerField`, and team markers own
  sensor truth and presentation.
- `VehicleRoot`, `VehicleDefinition`, `VehicleSeat`, and the lifecycle backend own vehicle
  behavior and destruction.
- Stable content IDs and canonical manifest data must include every network-relevant Drop
  definition and prefab before multiplayer validation.

Relevant internal documents:

- `docs/adr/0002-ngo-for-transport-custom-replication.md`
- `docs/adr/0003-authoritative-tick-60hz.md`
- `docs/adr/0007-dynamic-collider-and-scene-entity-identity.md`
- `docs/adr/0008-network-avatar-entity-id-namespace.md`
- `docs/MULTIPLAYER_DESIGN.md`
- `docs/WIRE_SCHEMA.md`
- `docs/BOT_PLAN.md`

## Runtime architecture

Names below describe responsibilities. The implementation task may adjust exact type names to
match repository conventions, but it must preserve the separation of concerns.

### Data and content

#### `DropDefinition`

A ScriptableObject or equivalent canonical content record containing:

- stable content ID;
- player-facing name and icon key;
- procedural presentation recipe;
- announcement lead time;
- unlock stock count;
- eligible Frames;
- deployment duration and health;
- exclusion and placement rules;
- sensor visibility policy;
- content/prefab IDs for the Tech Crate and unlocked device;
- item-specific tuning block;
- debug description and implementation version.

Definitions are immutable during a match and included in content agreement where existing
project policy requires it.

#### `DropScheduleConfig`

Canonical match tuning containing:

- standard Drop times: 240, 540, and 840 seconds after match start;
- 25-second announcement lead;
- maximum three Drops per standard match;
- no new event during overtime or the final 120 seconds;
- 60-second out-of-route crate reset;
- two-second vehicle Clamp time;
- four-second Armory recovery time;
- 10 percent cargo speed penalty;
- deterministic selection rules;
- minimum zone distance and fairness tolerances.

#### `DropZoneAuthoring`

Scene component placed through Unity MCP. Each zone stores:

- stable authored zone ID;
- landing transform and approach direction;
- cargo attach clearance;
- world marker height;
- allowed vehicle classes;
- terrain/slope validation result;
- Station, Crown, Relay, and world-boundary distances;
- projected travel times from both home Hangars;
- optional map-specific presentation variant;
- editor gizmos for landing, exclusion, and cargo clearance.

Every shipping Claim map needs four to six validated zones. A zone must be vehicle reachable,
at least 250 meters from either Station, outside Crown and Relay exclusions, and within five
seconds of projected vehicle travel-time parity between teams.

### Authority and state

#### `DropDirector`

Server-authoritative service composed with `MatchDirector` that:

- derives its deterministic stream from `MatchDirector.MatchSeed`;
- owns Drop cadence and state transitions;
- selects definitions and zones without repetition until each pool cycles;
- stops scheduling in overtime/final-two-minute conditions;
- creates the incoming presentation event and authoritative crate spawn;
- records current owner, carrier, zone, item, timestamps, and reset state;
- grants exactly one team unlock after valid Armory recovery;
- exposes a read-only state projection for HUD, replay, late join, bots, and tests;
- resets cleanly through `MatchWorldReset`;
- never changes score or Claim state directly.

Required state machine:

`Dormant -> Signaled -> Descending -> Landed -> Clamping -> Carried -> Loose -> Recovering -> Recovered`

Additional transitions:

- `Clamping -> Landed` when interaction breaks;
- `Carried -> Loose` when the vehicle dies or releases cargo;
- `Loose -> Clamping` for a new carrier;
- `Landed/Loose -> Landed` at the original zone after the reset timeout;
- any live state -> `Dormant` during authoritative match reset.

Every transition must be authority checked, idempotent, observable, and testable.

#### `TechCrate`

One authoritative dynamic entity per active Drop:

- neutral white-violet presentation until clamped;
- stable entity and collider identity;
- server-owned state and attachment;
- no Rider inventory path;
- no Teleporter interaction;
- cannot be destroyed or used as a physics weapon;
- releases intact when the carrier vehicle dies;
- resets if invalid, out of bounds, or untouched outside a legal route for 60 seconds;
- shows the recovering team's green or orange authorization light after Clamp;
- reports a high-priority sensor signature while carried.

The attached crate must not rely on unconstrained Transform parenting alone. Attachment,
collision, mass, interpolation, late join, carrier death, and rollback behavior require an
explicit authoritative state representation.

#### `VehicleCargoClamp`

Integrates into `VehicleRoot` and initially ships on the **Caravan R-35**:

- one cargo slot;
- two-second stationary or low-speed hold interaction;
- clear local prompt and progress;
- authoritative range, line-of-sight, ownership, speed, and slot validation;
- 10 percent top-speed/acceleration penalty while carrying;
- visible world mount and sensor marker;
- manual release in a legal location;
- forced release on vehicle destruction or despawn;
- no crate teleportation, seat transfer duplication, or double Clamp.

The underlying capability should be data driven so another cargo vehicle can opt in later.

#### `ArmoryDropReceiver`

Composes with `InventoryStation` rather than replacing it:

- team-specific cargo trigger/load bay;
- four-second uninterrupted decode while a valid cargo vehicle remains in the bay;
- server validation of crate, team, active Drop, ownership, and existing unlock;
- removes the recovered crate through the lifecycle backend;
- grants one stock item to `TeamDropInventory`;
- sends the unlock event to UI, announcer, bots, replay, and telemetry;
- operates regardless of Generator state;
- does not alter the existing Armory resupply/loadout authority rules.

#### `TeamDropInventory`

Authoritative per-team match state:

- at most one stock entry per recovered Drop;
- survives individual player death and Armory damage;
- resets between matches;
- rejects duplicate checkout and stale requests;
- checks Frame eligibility and empty Rig slot;
- equips through `PackController`/existing loadout authority;
- tracks `Available -> Equipped -> Dropped -> Deployed/Destroyed`;
- returns a death-dropped device to an owning-team pickup for 20 seconds;
- permits enemies to destroy but never equip an enemy-authorized device;
- projects availability to every friendly Armory screen and HUD.

### Placement framework

All deployable Drop items share one authoritative placement service:

- local ghost preview for responsiveness;
- server raycast and overlap validation before spawn;
- slope, clearance, surface, exclusion, team and mode checks;
- stable rejection reason codes surfaced as short UI copy;
- lifecycle-based spawn/despawn and dynamic collider registration;
- deterministic orientation quantization where simulation policy requires it;
- team ownership, health, lifetime, sensor signature and cleanup;
- no deployment inside prohibited Station interiors, Crown/Relay volumes, world bounds,
  other placement volumes, or geometry that would trap a player on spawn.

Do not copy placement logic six times.

## Locked event rules

### Cadence and selection

- Standard Drops signal at 3:35, 8:35, and 13:35, then land at 4:00, 9:00, and 14:00.
- No more than three events in an 18-20 minute match.
- A match that ends early may expose only one or two.
- Overtime never starts a new Drop, but an existing Drop remains contestable.
- Select from map-authored zones using the match seed.
- Prefer zones that create a real allocation decision away from the current Key and Station
  pressure; do not place every event on the dominant center-to-center route.
- Do not repeat a zone or unlock until its current pool has cycled.
- Do not secretly bias selection toward the losing team in the first implementation.
- Log selected zone, item, seed derivation, and rejection reasons for audit.

### Telegraph

At signal:

- announcer names the item: `Drop inbound: Siege.`;
- world beam and sky trail identify the zone;
- map and compass show the item icon and countdown;
- both teams receive identical information;
- bots receive the same semantic event without scraping presentation state.

At landing:

- a visible but non-damaging field impact occurs;
- the crate and Clamp prompt become active;
- the marker changes from countdown to neutral crate;
- announcer says `Drop landed.`

### Carry and theft

- Clamping requires a cargo-capable vehicle.
- The carrier receives a 10 percent movement penalty.
- Both sensor networks see the carrier regardless of ordinary jamming or cloak.
- Carrier destruction releases the crate intact.
- Either team may Clamp a released crate.
- A carrier entering its own Armory bay begins recovery.
- Enemy Stations and Armories cannot decode an opposing carried state without first
  authorizing it through a successful Clamp by their vehicle.

### Unlock checkout

- Recovery grants one item, not a permanent technology tree.
- The item appears in every friendly Armory's Drop slot.
- One eligible Rider may check it out into the Rig slot.
- Generator state does not erase or disable earned Drop stock.
- Death before deployment drops the device for 20 seconds.
- The owning team can reclaim it; the enemy can destroy it.
- Once deployed, destroyed, expired, or successfully used, it is spent.

## Six item specifications

Initial values are balance targets, not suggestions to omit functionality. Expose them through
canonical definitions so playtesting can change numbers without changing architecture.

### Siege Charge

**Purpose:** Turn a won Drop into the Breaker's defining Generator attack.

- Stock: one.
- Eligible Frame: Breaker only.
- Slot: Rig.
- Carry state: visible device on the Frame; high-priority enemy warning.
- Valid placement: enemy Generator housing only.
- Plant: five seconds, interrupted by movement, damage threshold, death, or leaving range.
- Armed countdown: eight seconds with Station-wide light and sound.
- Disarm: four uninterrupted seconds by a defender.
- Device health: enough to survive incidental splash but destroyable by focused fire.
- Successful effect: set the Generator to zero health through its authoritative `Health`
  path and normal death/power events.
- Repair: may begin immediately after detonation; no artificial repair lockout.
- It cannot damage the Key, Relay, score state, players through walls, or unrelated assets.
- Required calls: `Enemy Siege armed. Generator at risk.` and `Siege disarmed.`

The instant power cut is intentional. The attacking team already won the Drop, vehicle run,
Armory return, Breaker checkout, Station breach, plant, and countdown.

### Teleporter

**Purpose:** Create one surprising Rider route without replacing movement or base breach.

- Stock: one paired kit.
- Eligible Frames: Kite and Roamer.
- Slot: Rig until both nodes are placed.
- Placement: first node, then second node; cancel can reclaim before the second placement.
- Maximum node separation: definition driven; start at 300 meters.
- Lifetime: 90 seconds after the second node activates.
- Direction: two-way.
- Per-Rider cooldown: two seconds.
- Allowed: Riders, including an ordinary non-carrier enemy who reaches a node.
- Forbidden: Breaker, vehicles, Tech Crates, the Key and Key carrier, projectiles.
- Exclusions: enemy Station interior, Crown, either Relay, Generator rooms, spawn volumes,
  world bounds, and overlapping geometry.
- Both nodes are visible, destructible, sensor-readable, and share shutdown state.
- Destroying either node destroys the pair.
- Late joiners must see both nodes and the remaining lifetime.

### Launch Pad

**Purpose:** Create a public movement toy that can help or betray its owner.

- Stock: one.
- Eligible Frames: all.
- Slot: Rig until deployed.
- Lifetime: 120 seconds.
- Valid placement: stable outdoor surface with a clear launch volume.
- Launch direction: placement orientation plus a tunable upward bias.
- Effect: impulse through the existing movement/vehicle authority, never a scripted spline.
- Allowed: all Riders, Key carriers, and light vehicles explicitly opted in by definition.
- Both teams can use it.
- Per-entity cooldown prevents repeated trigger stacking; start at two seconds.
- Destructible and sensor-visible.
- Placement preview shows the expected launch vector, not a guaranteed landing point.
- Required call: `Launch Pad active.`

### Field Wall

**Purpose:** Turn one Drop into temporary terrain, cover, and a new Drift line.

- Stock: one.
- Eligible Frames: Roamer and Breaker.
- Slot: Rig until deployed.
- Lifetime: 45 seconds.
- Starting dimensions: approximately 10 by 5 meters, definition driven.
- Valid placement: outdoor terrain and approved exterior structure surfaces.
- Blocks: projectiles and vehicles.
- Rider interaction: solid surface, valid for Drift and normal collision.
- Both teams may use the surface.
- Destructible with clearly staged visual damage.
- Forbidden near Crown, Relays, Generator rooms, spawn exits, doors, narrow Station routes,
  world bounds, or any location where it produces an inescapable enclosure.
- Collision identity and surface classification must satisfy movement queries on every peer.

### Forward Armory

**Purpose:** Establish a temporary front line without creating a build phase.

- Stock: one.
- Eligible Frames: Roamer and Breaker.
- Slot: Rig until deployed.
- Lifetime: 90 seconds.
- Team-only use.
- Provides: ammunition, energy, weapon changes, and standard Rig changes.
- Does not provide: Frame change, full healing, vehicle access, Drop checkout, Drop duplication,
  or automatic repair.
- Internally powered; Generator failure does not disable it.
- Destructible and sensor-visible.
- Cannot be deployed inside either Station, at Crown/Relay, in spawn volumes, or within the
  same exclusion radius as another Forward Armory.
- Integrate shared resupply logic without duplicating `InventoryStation`'s authority rules.

### Echo Beacon

**Purpose:** Create readable sensor deception rather than invisibility.

- Stock: one.
- Eligible Frames: all.
- Slot: Rig until deployed.
- Lifetime: 45 seconds.
- Creates three to five false Rider/vehicle contacts following plausible outward routes.
- False contacts exist only in the enemy sensor projection; they are not physical entities,
  targets, damage receivers, AI enemies, or simulation colliders.
- Never duplicates, hides, or alters the Key or its carrier.
- Never removes legitimate contacts.
- Close observation reveals small timing/visual imperfections.
- The beacon itself is physical, visible, destructible and sensor-readable.
- Bots receive uncertainty through a semantic sensor-contact interface, not fake GameObjects.

## Procedural placeholder asset package

Final art is not required for system completion, but gray cubes are not acceptable evidence.
Generate cohesive placeholder assets through Editor tooling and save reusable prefabs/materials.

### Shared visual language

- Neutral incoming technology: midnight structure, mineral-white body, white-violet core.
- Recovered by Gale: velocity green `#25D982` authorization light over deep pine.
- Recovered by Forge: signal orange `#FF6B2C` authorization light over burnt umber.
- Cyan remains general field energy; team ownership never relies on hue alone.
- Gale ownership adds open rings/split fins; Forge adds aligned blocks/concentric marks.
- All devices require silhouette, emblem, light pattern, label, and HUD icon differences for
  color-blind readability.

### Required assets

1. Incoming Drop capsule and separate Tech Crate.
2. Drop Zone landing marker and countdown beam.
3. Caravan cargo clamp and mounted-crate presentation.
4. Armory load-bay decal, trigger presentation, decode effect, and progress display.
5. Siege Charge planted and carried variants.
6. Two distinct Teleporter nodes with active link effect.
7. Launch Pad with direction fins and launch vector effect.
8. Field Wall projector plus wall shader/material and damage stages.
9. Forward Armory terminal and resupply radius treatment.
10. Echo Beacon plus false-contact HUD treatment.
11. Six inventory icons and Drop world/map icons.
12. Gale, Forge, neutral, contested, armed, disabled, and expiring material states.

Build procedural models from primitives, ProBuilder, generated meshes, curves, and project
materials. Prefabs must have correct pivots, colliders, layers, LOD expectations, naming,
stable asset paths, and network/lifecycle registration.

Suggested asset root:

`Assets/Content/Drops/`

Suggested subfolders:

`Definitions`, `Prefabs`, `Materials`, `Icons`, `VFX`, `Audio`, `Editor`, `Tests`.

## UX and presentation

### HUD states

The HUD must support:

- incoming item, countdown, direction and distance;
- neutral landed crate;
- current carrier team and carrier vehicle;
- Clamp and Armory recovery progress;
- reset countdown when relevant;
- friendly Drop stock at Armory;
- eligible/ineligible Frame reason;
- device-carrier warning;
- placement preview and explicit invalid reason;
- deployed-device health/lifetime where locally relevant;
- Siege armed/disarm progress and Generator risk.

### Announcer/event hooks

Required semantic events and placeholder text:

- `Drop inbound: {Item}.`
- `Drop landed.`
- `Gale has the Drop.` / `Forge has the Drop.`
- `Drop stolen.`
- `Drop recovered. {Item} available.`
- `Enemy Siege armed. Generator at risk.`
- `Siege disarmed.`
- `Launch Pad active.`
- `{Item} destroyed.`

Implement semantic event IDs first. Text, subtitles, audio, replay and bots consume the same
events. Do not make game logic depend on localized strings.

### Audio placeholders

Provide distinct procedural or project-library placeholders for:

- incoming sky trail;
- impact;
- Clamp complete;
- cargo carrier loop/warning;
- Armory decode;
- unlock sting;
- Siege plant, armed loop, final three-second escalation, disarm and detonation;
- Teleporter entry/exit;
- Launch Pad impulse;
- Field Wall deploy, damage and expiry;
- Forward Armory use;
- Echo Beacon pulse.

## Networking, simulation and replay requirements

- Server authority owns scheduling, selection, crate state, Clamp, release, recovery, checkout,
  placement, teleport, impulse, wall collision, resupply, deception state, damage and cleanup.
- Clients may predict presentation and request interactions; the server validates and commits.
- Late joiners receive the current Drop phase, zone, item, remaining times, crate/carrier state,
  team unlock inventory, equipped device, and every deployed item.
- Reconnect cannot duplicate a checked-out or deployed item.
- Host mode cannot double-apply trigger effects.
- Every dynamic physical object uses existing lifecycle spawn/despawn and collider registration.
- Every network-relevant prefab and definition is in canonical content manifests.
- Drop selection and state transitions are replayable from authoritative state and match seed.
- Echo contacts are derived presentation/sensor data and must not contaminate canonical physical
  entity collections.
- Timers are tick-derived or capture/restore-safe according to existing simulation contracts.
- No use of `UnityEngine.Random`, unstable instance IDs, transform hierarchy order, or wall-clock
  reads for authoritative outcomes.

## Bot requirements

Bots do not need perfect strategy, but the system is incomplete if they ignore it.

- Bot world view receives Drop semantic state.
- At least one role may contest a signaled Drop.
- Vehicle-capable bot behavior can drive or escort the cargo carrier where existing vehicle AI
  permits it.
- Defenders respond to an armed Siege Charge.
- Bots may use Launch Pad and Teleporter through explicit navigation affordances, not accidental
  trigger contact.
- Echo Beacon introduces bounded uncertainty without spawning fake bot targets.
- When full vehicle-driving support is blocked by existing AI, provide an explicit fallback
  behavior and test it; do not silently mark the system complete.

## Debug and authoring tools

Provide Editor/runtime tools for:

- validate all Drop Zones and print fairness/exclusion results;
- visualize travel-time assumptions and exclusion volumes;
- force next Drop by item and zone;
- advance each Drop state safely;
- grant or clear a team unlock;
- spawn every procedural item in a presentation grid;
- toggle Gale/Forge/neutral material states;
- simulate vehicle death, crate release, reset and late join;
- arm/disarm Siege without waiting through a full match;
- display stable content/entity IDs and lifecycle state;
- collect a one-screen Drop-system diagnostics summary.

Debug commands must be unavailable or authorization-gated in production builds according to
existing project conventions.

## Automated test matrix

### EditMode/domain tests

- schedule boundary times and no-overtime/final-two-minute rule;
- deterministic zone/item selection from a fixed match seed;
- no repetition until each pool cycles;
- zone validation, travel parity and exclusion failures;
- every legal and illegal state-machine transition;
- Clamp range, duration, speed, ownership and cargo-slot validation;
- forced release and no duplicate crate on vehicle death/despawn;
- crate reset and out-of-bounds behavior;
- Armory team/recovery/duplicate validation;
- TeamDropInventory checkout, Frame/Rig restrictions and death-drop lifecycle;
- all placement rejection codes;
- Siege plant, interruption, disarm, detonation and Generator power events;
- Teleporter eligibility, exclusions, pair teardown and cooldown;
- Launch Pad impulse direction, cooldown and opted-in vehicle policy;
- Field Wall collision/surface classification and cleanup;
- Forward Armory restricted resupply behavior;
- Echo contact count, lifetime, no-Key rule and no physical entity creation;
- stable content IDs, manifest registration and dynamic collider identity;
- capture/restore or equivalent authoritative state continuity.

### PlayMode tests

1. Signal -> land -> Clamp -> carry -> recover -> checkout -> deploy for every item.
2. Carrier vehicle destruction -> loose crate -> enemy steal -> opposing recovery.
3. Host does not double-apply triggers, recovery, teleport, launch, resupply or damage.
4. Dedicated server plus remote client sees identical authoritative Drop state.
5. Late join during every major Drop phase reconstructs correct state.
6. Match reset removes crates, stock, equipped devices, deployables, markers and timers.
7. Siege produces normal Generator-down and Relay-block behavior and normal repair recovery.
8. Key, Breaker, vehicles and crate cannot use Teleporter.
9. Both teams and Key carrier can use Launch Pad.
10. Riders can Drift on Field Wall without unknown-collider or movement-query failure.
11. Forward Armory cannot change Frame or vend Drop items.
12. Echo Beacon never creates a targetable physical entity or hides the real Key.

### Soak and profiling

- Run repeated unattended matches with forced Drop cadence.
- Assert no live-object, registry, marker, event subscription or static-state growth across resets.
- Profile Drop impact, Field Wall collision, Teleporter, Echo projection and HUD markers at
  **64 active Riders / 32v32**, including simultaneous Key, Station, vehicle, and Drop fronts.
- Record server p50/p95/p99 tick impact and allocation counts.
- No new per-frame GC allocation in steady Drop states without a documented exception.

## Manual Play-mode scenarios

Capture screenshots and observations for each:

1. Both teams converging on a remote Drop Zone.
2. Gale and Forge cargo carrier states.
3. Vehicle destruction and crate theft.
4. Armory decode and unlock UI.
5. Breaker carrying, planting and detonating Siege Charge.
6. Teleporter route with invalid-placement examples.
7. Launch Pad used by both a Rider and light vehicle.
8. Field Wall used simultaneously as cover and Drift surface.
9. Forward Armory resupply with forbidden options absent.
10. Echo contacts from the enemy HUD while the real Key remains legible.

At least one complete real-time Drop flow must be demonstrated in Play mode without debug state
skips. Debug tools may accelerate the other five item demonstrations.

## Definition of Done

The goal is complete only when all statements below are true:

- [ ] The DropDirector runs from match start through reset under authority.
- [ ] Four to six validated Drop Zones exist on the target Claim map.
- [ ] A Drop signals, lands, becomes cargo, can be stolen, and recovers at the Armory.
- [ ] The Caravan R-35 has a functional network-authoritative cargo Clamp.
- [ ] Team unlock inventory is visible and authoritative.
- [ ] Siege Charge works end to end and is Breaker-only.
- [ ] Teleporter works end to end with every exclusion and pair rule.
- [ ] Launch Pad works end to end for Riders and configured light vehicles.
- [ ] Field Wall blocks correctly and is a valid Drift surface.
- [ ] Forward Armory exposes only its allowed resupply functions.
- [ ] Echo Beacon creates bounded false sensor contacts and no fake physical entities.
- [ ] All six items use procedural placeholder assets beyond raw debug primitives.
- [ ] Gale green, Forge orange, neutral white-violet and non-color ownership cues are present.
- [ ] HUD, interaction prompts, semantic events and announcer subtitles cover the full loop.
- [ ] Late join, reconnect, carrier destruction and match reset cannot duplicate or orphan state.
- [ ] Stable IDs, manifests, lifecycle and dynamic collider registration are correct.
- [ ] Bots have explicit Drop awareness and at least a tested fallback behavior.
- [ ] Full-team allocation remains possible: Drops do not force all 64 Riders into one location,
      and bots can divide between the Key, Stations, vehicles, and the remote Drop front.
- [ ] A 64-Rider presentation/performance fixture proves bounded server impact, marker clarity,
      bandwidth, allocation, and no steady-state GC growth attributable to Drops.
- [ ] EditMode, PlayMode and relevant multiplayer tests pass.
- [ ] Unity Console has zero new errors and no unexplained warnings.
- [ ] Profiling and repeated-match soak reveal no accumulating state or material regression.
- [ ] Unity screenshots prove every item and the complete player flow.
- [ ] An implementation report records files, prefabs, definitions, tests, tuning deviations,
      screenshots, performance evidence, known limitations and follow-up balance questions.

Scaffolding, TODO-only methods, debug-only spawning, unregistered prefabs, offline-only behavior,
or six isolated item demos without the contested Drop loop do not satisfy the goal.

## Explicit non-goals

- Final production models, textures, animation, voice acting or mix.
- Player insertion/drop-pod spawning.
- Random per-player loot or rarity tiers.
- A second Key, score source, passive score or alternate victory condition.
- Persistent account unlocks, monetization or progression.
- Freeform construction or unlimited deployables.
- Replacing the Generator, Sensor, Armory, Pack, vehicle or match architecture.
- Rebalancing the core movement model to accommodate an item.

## Implementation report location

The dedicated task should write its final evidence report to:

`docs/LET_GRAVITY_WAIT_DROP_SYSTEM_IMPLEMENTATION_REPORT.md`

That report must link back to this guide and explicitly mark every Definition of Done row as
passed, failed, blocked, or intentionally deferred with owner approval.
