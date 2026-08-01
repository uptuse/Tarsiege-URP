# Tarsiege Multiplayer Design

Status: proposed architecture  
Target: Unity 6.5, URP, client/server multiplayer  
Last updated: 2026-07-30

Implementation note: the first package, session, ownership, and local-player
boundary is in place. See `docs/MULTIPLAYER_TEMPLATE_AUDIT.md` for the exact
template findings and adopted package versions.

## Purpose

This document defines how multiplayer should be added without replacing the
parts of Tarsiege that already carry the game's identity: skiing, jet movement,
explosive impulse, the weapon definitions, vehicles, and the combined first- and
third-person presentation.

The downloaded Unity multiplayer templates are reference implementations and
donor projects. They are not a new foundation for the game. Code and assets from
them should be copied selectively, with their licenses retained, after verifying
their Unity and package versions.

## Current State

Tarsiege is currently a single-process game.

- `PlayerInputRelay` creates and enables input actions on every player object.
- `PlayerAvatar` directly drives look, movement, weapons, interaction, and packs.
- `PlayerMotor` owns velocity and runs its simulation from `Update`.
- `WeaponController` consumes ammunition and fires locally.
- `Projectile`, `HomingMissile`, hitscan weapons, beams, and `Explosion` resolve
  hits and damage locally.
- `Health` mutates health and destroys objects locally.
- `RespawnManager` creates one player with `Instantiate`.
- `GameEvents` and several UI consumers use a single-local-player assumption.
- Vehicles, deployables, base objects, progression, world events, and AI have no
  authority boundary.
- No Netcode, Transport, Multiplayer Play Mode, Lobby, Relay, or multiplayer
  services package is declared in `Packages/manifest.json`.

The existing `Assets/ThirdParty/FPSSample` folder contains licensed Unity FPS
Sample art and animations, not a networking implementation. Its Unity Companion
License must remain with derived content.

## Design Goals

1. Preserve immediate local ski, jet, camera, and weapon feedback.
2. Make the server authoritative over game-affecting state.
3. Support a host during development and a dedicated server for production.
4. Keep offline sandbox and tests usable without starting a network session.
5. Avoid coupling the entire runtime assembly to one networking package.
6. Make latency, packet loss, cheating, reconnects, and late joins explicit
   design concerns rather than later patches.
7. Provide remote players with stable animation and presentation at high speed.

## Non-Goals for the First Multiplayer Slice

- Peer-to-peer or distributed authority.
- Host migration.
- Cross-region seamless travel.
- Large persistent worlds.
- Perfect vehicle prediction.
- Replacing the current motor, cameras, weapon definitions, or character rigs
  with template equivalents.
- Networking progression or profile storage before a complete match can run.

## Topology and Authority

Use a client/server topology with dedicated-server compatibility.

The server is authoritative over:

- player health, energy, ammo, armor, loadout, death, and respawn;
- accepted movement state and legal movement limits;
- projectile creation, collision, explosion, damage, and impulse;
- hitscan and beam hit results;
- deployable placement, ownership, limits, and destruction;
- vehicles, seats, entering, exiting, damage, and destruction;
- AI, turrets, sensors, bases, generators, force fields, and world events;
- team assignment, match clock, score, objectives, and win state;
- scene changes and network object spawn/despawn.

The owning client is authoritative only over:

- raw input collection;
- camera state and first-/third-person preference;
- viewmodel visibility;
- immediately predicted presentation;
- the provisional local movement result sent for server validation.

Remote clients never drive another player's gameplay components.

## Architectural Boundary

Networking should be implemented as adapters around the existing gameplay
classes instead of converting every class to `NetworkBehaviour`.

Proposed assembly and folders:

```text
Assets/Scripts/Networking/
  Tarsiege.Networking.asmdef
  Bootstrap/
    NetworkGameBootstrap.cs
    NetworkSessionController.cs
  Players/
    NetworkPlayer.cs
    PlayerInputCommand.cs
    PlayerStateSnapshot.cs
    PlayerPredictionBuffer.cs
  Combat/
    NetworkCombatAuthority.cs
    NetworkProjectile.cs
    NetworkDamageEvents.cs
  Vehicles/
    NetworkVehicle.cs
    NetworkVehicleSeat.cs
  World/
    NetworkMatchState.cs
    NetworkWorldObject.cs
  Presentation/
    RemotePlayerPresentation.cs
```

`Tarsiege.Networking` may depend on `Tarsiege.Runtime` and the selected network
packages. `Tarsiege.Runtime` must not depend on `Tarsiege.Networking`.

This keeps the core simulation testable offline and leaves open the option to
replace the transport or high-level networking layer later.

## Player Prefab Ownership Gate

Every network player needs one root network identity. On spawn:

### Owning player

- Enable `PlayerInputRelay`.
- Enable `CameraDirector`, `CameraModeController`, the camera, and audio listener.
- Enable local HUD bindings and interaction prompts.
- Show the 1P rig or 3P body according to local camera mode.
- Run predicted movement.

### Remote player

- Disable `PlayerInputRelay`.
- Disable all cameras and audio listeners.
- Disable local HUD and interaction probes.
- Never call locally initiated weapon, pack, grenade, mine, or vehicle methods.
- Render only the third-person body and remote weapon representation.
- Drive transform and animation from received snapshots.

### Server

- Do not create or enable cameras, audio listeners, HUD, viewmodels, or local
  input.
- Run authoritative simulation and gameplay validation.

This ownership gate is the first required change. Spawning a second copy of the
current player prefab without it causes both avatars to consume the same input.

## Movement Model

Tarsiege movement is too fast and momentum-sensitive to ship with a transform
replicator alone.

### Input command

Clients send commands at a fixed network tick:

```text
sequence
clientTick
moveX, moveY
yaw, pitch
spaceHeld
skiHeld
spaceTapped
```

Commands must be compact, sequenced, rate-limited, and validated. A command is
an input request, never a trusted position.

### Local prediction

The owning client:

1. Samples input.
2. stores the command in a bounded prediction buffer;
3. simulates the command immediately;
4. sends it to the server;
5. keeps the resulting local state for later comparison.

### Server simulation

The server processes commands in sequence, runs the authoritative motor, and
periodically sends:

```text
lastProcessedSequence
serverTick
position
rotation
velocity
grounded
skiing
jetting
diving
energy
```

Validate acceleration, energy expenditure, teleport distance, command cadence,
and state transitions. Validation tolerances must allow real slopes, explosions,
vehicle exits, and server-issued teleports.

### Reconciliation

When an authoritative snapshot arrives, the owner:

1. compares it to the saved predicted result for that sequence;
2. accepts it when error is below the configured threshold;
3. otherwise restores the authoritative state;
4. replays all unacknowledged commands;
5. smooths presentation error while keeping the gameplay capsule correct.

Large corrections snap. Small corrections decay over a short interval. Camera
correction must be handled separately so the view does not oscillate.

### Simulation refactor

`PlayerMotor.Tick(float dt)` is already exposed, which is a good seam. Before
full prediction:

- move input application to a fixed simulation tick;
- represent all movement inputs in a command value;
- separate simulation state from visual state;
- explicitly serialize position, velocity, grounded exemptions, ski exit timing,
  dive ramp, and other state needed for replay;
- remove direct reads of live input from inside the motor;
- audit physics queries for differences between client and server worlds.

Unity physics is not deterministic across machines. Reconciliation is required
even when client and server run nominally identical motor code.

## Combat

### General rule

Clients request actions. The server validates and performs gameplay effects.
Clients may predict cosmetics, but not damage, ammo, energy, ownership, or
destruction.

### Projectile weapons

On local fire:

- play recoil, muzzle flash, viewmodel animation, and audio immediately;
- send weapon ID, input sequence/tick, muzzle origin, and aim direction;
- do not authoritatively consume ammo or damage a target on the client.

On the server:

- validate equipped weapon, fire interval, ammo, energy, life state, and aim;
- consume resources;
- create the authoritative projectile;
- simulate collision and apply explosion/damage/impulse;
- replicate the shot and projectile state.

Remote clients render an interpolated projectile. The owner can show a predicted
projectile and merge or replace it when confirmation arrives. Predicted
projectiles are visual-only.

### Hitscan and beams

The server owns hit results. A later iteration should keep a bounded history of
target collision poses for server-side lag compensation. Client timestamps and
aim data must be clamped to the accepted history window.

Continuous beams should send start/stop intent rather than one RPC per rendered
frame. The server ticks energy, damage, and hit resolution.

### Explosions and impulse

`Explosion.Apply` runs only on the server for gameplay. Replicate an explosion
event containing its stable event ID, position, type, scale, and presentation
seed. Clients create VFX, sound, decals, camera shake, and hit feedback from that
event without recalculating damage.

The authoritative impulse becomes part of the next player or vehicle snapshot so
prediction can reconcile it.

### Damage and death

`Health.ApplyDamage`, `Repair`, and authoritative `SetHealth` run on the server.
Health and alive state are replicated. Network objects are despawned by the
server; clients must not call `Destroy` on network-owned gameplay objects.

Use event IDs for damage, death, and hit confirmation so prediction and network
confirmation cannot display duplicate feedback.

## Vehicles

Vehicle seats require server-controlled ownership transitions:

1. Client requests entry for a specific seat.
2. Server validates range, team, life state, and seat availability.
3. Server reserves the seat and updates occupancy.
4. Avatar gameplay is disabled consistently on every peer.
5. Pilot commands drive the server-authoritative vehicle.
6. Exit position and inherited velocity are chosen by the server.

The first slice may interpolate vehicles without client prediction. Prediction
can be added for the pilot after player movement is stable. Vehicle destruction,
ejection, explosion, and resulting impulses remain server-authoritative.

## World State

Server authority applies to:

- deployables and per-owner limits;
- inventory and vehicle stations;
- generator and power network state;
- force fields and repairable objects;
- turret targeting and firing;
- sensor visibility;
- AI and companion drones;
- supply drops, patrols, meteor events, and time-of-day match policy.

Do not synchronize continuously derivable presentation. Replicate compact state
and let clients render it.

## Match, Spawn, and Scene Flow

Replace the single-player `RespawnManager` path in network sessions with a
server-owned match flow:

```text
Boot
  -> Services/session setup
  -> Connection approval
  -> Synchronized gameplay scene load
  -> Team assignment
  -> Player network spawn
  -> Loadout validation
  -> Alive
  -> Dead/spectating
  -> Server respawn
  -> Match end
  -> Results
```

Late joiners receive current match, objective, team, world-object, and player
state before becoming active.

Connection approval should validate protocol version, content version, capacity,
authentication/session identity when enabled, and reconnect token.

## Events and Local Player Context

`GameEvents.PlayerSpawned` currently means “the local player spawned.” Preserve a
clear distinction among:

- local presentation events;
- authoritative server gameplay events;
- replicated network events.

Do not broadcast network state through ambiguous static events.

Introduce a `LocalPlayerContext` that exposes the owning avatar, camera, relay,
HUD targets, and current vehicle. UI systems bind to this context instead of
searching registries for an arbitrary `PlayerAvatar`.

Static registries may remain as local caches, but code must not infer ownership
or authority from membership in a registry.

## Networked Data

Prefer stable IDs and compact value types over object references and strings.

- Weapon, armor, pack, vehicle, and deployable definitions need stable IDs.
- A validated content manifest must map IDs to local ScriptableObjects.
- Team and health categories can use their existing compact enums.
- Player display names are replicated match data, not GameObject names.
- Cosmetic seeds should be sent when clients must reproduce the same variation.
- Transient events need monotonically increasing or unique IDs.

Do not send `Resources` paths across the network.

## Template Extraction Policy

For each downloaded 1P or 3P multiplayer template, classify files as follows.

### Copy or adapt first

- network session/bootstrap flow;
- host, client, and dedicated-server launch tooling;
- connection approval and disconnect handling;
- ownership-based component enabling;
- network prefab registration;
- synchronized scene loading;
- Multiplayer Play Mode setup;
- latency and packet-loss simulation helpers;
- remote transform interpolation;
- compact animation state replication;
- lobby, ready state, scoreboard, and player-name UI;
- server build scripts and role stripping;
- tests that launch multiple peers.

### Use as reference

- RPC naming and direction;
- NetworkVariable permissions;
- spawn/despawn flows;
- reconnection and late-join synchronization;
- predicted cosmetic events;
- third-person aim IK and animation layers;
- footsteps and surface response;
- server-side hit validation and lag compensation, if present.

### Do not import wholesale

- player motor or character controller;
- 1P/3P camera controllers;
- input maps;
- complete player prefabs;
- weapon architecture;
- generic projectile or health implementations;
- render-pipeline assets;
- global layers, tags, physics, quality, graphics, or input settings;
- template `ProjectSettings`;
- packages not used by the selected multiplayer stack.

Copy source into Tarsiege-owned folders and namespaces. Do not edit donor files in
place. Retain required license and attribution files.

## Implementation Phases

### Phase 0: Template audit and safety

- Keep each template in a separate project.
- Record Unity version, package versions, license, and sample commit/version.
- Produce a file-by-file `copy`, `adapt`, `reference`, or `ignore` inventory.
- Put Tarsiege under version control or make a verified backup before package or
  ProjectSettings changes.

Exit criterion: chosen networking stack and reusable template systems are
documented.

### Phase 1: Two connected capsules

- Add Transport, high-level netcode, and Multiplayer Play Mode packages.
- Add networking assembly and session bootstrap.
- Spawn two network player objects.
- Implement the ownership gate.
- Synchronize simple position and yaw without combat.

Exit criterion: two editor peers connect; only the owning player has input,
camera, audio listener, and HUD.

### Phase 2: Tarsiege movement

- Convert input to fixed-tick commands.
- Add owner prediction, server simulation, snapshots, reconciliation, and remote
  interpolation.
- Exercise ski, jet, dive, landing redirect, explosion impulse, and teleport.

Exit criterion: movement remains playable under simulated latency and packet
loss, with bounded correction error and no remote jitter spikes.

### Phase 3: Combat

- Network loadouts, resources, weapon selection, fire requests, projectiles,
  hitscan, beams, explosions, damage, death, and respawn.
- Split predicted presentation from authoritative results.

Exit criterion: two clients can damage, kill, and respawn each other without
duplicate shots, damage, VFX, or ammo consumption.

### Phase 4: Vehicles and deployables

- Network seats, vehicle input, occupancy, exit, damage, destruction, and
  deployables.

Exit criterion: ownership transitions are correct through entry, exit,
  disconnect, death, and vehicle destruction.

### Phase 5: Match and world

- Network teams, score, objectives, bases, power, sensors, AI, world events, late
  join, and reconnect.
- Add dedicated-server builds and soak tests.

Exit criterion: a complete match runs on a headless server and survives late
joins and disconnects.

## Testing Matrix

Every multiplayer phase should be tested as:

- host plus one client;
- dedicated server plus two clients;
- owning client and remote observer;
- 0 ms, moderate latency, and high latency;
- packet loss and jitter;
- late join;
- disconnect during spawn, death, vehicle occupancy, and scene transition;
- different render frame rates with the same network tick;
- server build with presentation-only content stripped.

Automated tests should cover:

- input command serialization;
- sequence wrap and duplicate rejection;
- movement snapshot serialization;
- reconciliation replay;
- fire-rate, ammo, energy, and loadout validation;
- duplicate event suppression;
- seat reservation races;
- respawn and despawn ownership;
- content/protocol version rejection.

## Initial Performance Budgets

These are starting budgets to measure, not final promises.

- Fixed network tick: 30 or 60 Hz, selected after movement tests.
- Snapshot payloads should be quantized and measured before optimization.
- Remote presentation should interpolate rather than simulate every visual at
  full network frequency.
- Networked projectiles should be pooled visually; authoritative lifetime and
  IDs remain server-owned.
- Avoid reliable delivery for replaceable high-frequency state.
- Use reliable delivery for infrequent state transitions that must arrive.

## Open Decisions

1. Netcode for GameObjects versus a solution with built-in full prediction and
   rollback support.
2. 30 Hz versus 60 Hz authoritative movement tick.
3. Host support as a shipping mode or development convenience only.
4. Relay/Lobby services versus direct-connect dedicated servers for the first
   external test.
5. Scope of lag compensation for projectile and hitscan weapons.
6. Whether vehicle pilot prediction is required for the first playable build.
7. Maximum player count and bandwidth target.
8. Authentication, persistence, moderation, and anti-cheat requirements.

The first template audit should answer decision 1 before gameplay code is
committed to a specific networking API.
