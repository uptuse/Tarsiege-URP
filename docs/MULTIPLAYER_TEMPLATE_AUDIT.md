# Multiplayer Template Audit

Date: 2026-07-30  
Tarsiege editor: Unity 6000.5.3f1  
Template archive version: 1.0.9

## Sources

The Unity Hub templates were audited from their installed archives without
importing either complete project into Tarsiege:

- `com.unity.template.multiplayer-fps-1.0.9`
- `com.unity.template.multiplayer-third-person-gameplay-1.0.9`

Both templates target Unity 6000.3 or newer and carry the Unity Companion
License for Unity-dependent projects.

## Decision

Use Netcode for GameObjects as Tarsiege's high-level integration layer.

Use the multiplayer FPS template's Netcode for Entities implementation only as a
reference for:

- ticked input commands;
- client prediction;
- movement history buffers;
- reconciliation;
- predicted projectile matching;
- dedicated-server command-line configuration.

Do not add Netcode for Entities, Entities Physics, or the FPS template's
GameObject-to-ghost bridge to Tarsiege. That stack would force a broad rewrite of
the existing GameObject gameplay architecture.

## Packages Adopted

The following versions come from the Unity 6.5-compatible third-person template:

| Package | Version | Purpose |
| --- | ---: | --- |
| Netcode for GameObjects | 2.11.0 | High-level GameObject networking |
| Unity Transport | 6.5.0 | Direct UDP transport |
| Multiplayer Play Mode | 2.0.2 | Multiple local editor players |
| Multiplayer Tools | 2.2.8 | Network profiling and simulation |

Not adopted yet:

- Multiplayer Services 2.1.3;
- Lobby, Relay, Matchmaker, or Authentication;
- Dedicated Server package 2.0.2;
- Netcode for Entities 6.5.0;
- Addressables added solely for the FPS template;
- Unity Character Controller package;
- Unity Physics for Entities.

Cloud session services are deferred until direct host/client and dedicated server
flows work locally.

## Code Adopted or Reimplemented

### Connection state facade

The third-person template's `GameNetworkManager` demonstrates a small connection
state model over NGO callbacks. Tarsiege reimplemented that idea as
`NetworkSessionController` rather than subclassing `NetworkManager`.

Tarsiege's version adds:

- host, client, and server roles;
- direct IP/port configuration;
- listen-on-all-interfaces server support;
- dedicated-server batch-mode startup;
- `-port=` and `-address=` command-line overrides;
- explicit failure and shutdown states;
- connection and disconnection events;
- no dependency on template UI or cloud services.

### Ownership gate

The third-person template disables input and camera components for non-owners.
Tarsiege reimplemented and expanded this as `NetworkPlayerOwnership`.

The Tarsiege gate distinguishes:

- owning-client presentation and input;
- authoritative server gameplay simulation;
- remote-client presentation-only objects.

It disables non-owner input actions, cameras, audio listeners, interaction, 1P
viewmodels, and local camera controllers. Remote clients do not advance another
player's motor, weapons, or pack logic.

### Local player context

Tarsiege now uses `LocalPlayerContext` as an explicit binding point for local
camera and UI consumers. Offline `RespawnManager` and network ownership both set
the same context. Runtime systems should migrate away from choosing an arbitrary
player from `RegistryOf<PlayerAvatar>`.

### Input shutdown

`PlayerInputRelay` previously enabled its `InputActionMap` in `Awake` and never
disabled the map when the component was disabled. That would allow callbacks
from every remote player prefab. The relay now enables and disables the action
map with the component lifecycle and clears held state when disabled.

## Rejected Template Patterns

### Owner-written gameplay state

The third-person template allows owners to write some player state directly.
Tarsiege will not use that pattern for health, life state, energy, ammunition,
loadout, seats, objectives, or damage. Those remain server-writable.

### Polling UI every frame

The template connection UI reads its view model during every `Update`. Tarsiege
will drive UI from session state change events.

### Complete player framework

The template's input, motor, camera, stats, weapons, projectiles, interaction
effects, animator, and player prefab are rejected as foundations. Tarsiege
already has game-specific implementations.

### Netcode for Entities bridge

The FPS template contains a substantial bridge between Entities ghosts and
GameObject presentation. It is useful engineering reference material, but
copying it would introduce two gameplay architectures and make vehicles, bases,
deployables, and ScriptableObject weapons harder to evolve.

## Assets Worth a Later Pass

The templates still warrant a visual and audio inventory for:

- connection, loading, respawn, leaderboard, and session UI;
- remote nameplates;
- hit, death, and respawn presentation;
- pooled positional audio;
- muzzle, projectile, impact, and damage VFX;
- animation events and remote animation layering;
- network status and latency displays.

Any copied asset must keep its relevant Unity Companion License and third-party
notices.

## Initial Verification

After the first integration:

- Unity package resolution completed;
- scripts compiled with no new errors;
- all 27 EditMode tests passed;
- all 15 PlayMode tests passed.

The project still needs a network bootstrap prefab/scene and a network-enabled
player prefab before two peers can connect and spawn. Movement replication,
prediction, combat authority, and network respawning are intentionally not part
of this first boundary change.
