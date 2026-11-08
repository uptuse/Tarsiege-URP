# Disc Conversion Arsenal — 20 Unique-Receiver Guns

## Correction and scope

The ten Heritage chassis and twenty Armory Salvage chassis remain in the game. This is a second, separate collection of twenty complete guns. It does not reuse the visible Spinfusor body, and it does not repeat a donor receiver inside this set. Each chassis begins from a different gun model or a different self-contained turret weapon assembly.

Only the runtime-required `DiscProjectile` and `DiscTopRailRecoil` nodes survive from the source Spinfusor. Damage, projectile timing, sockets, recoil timing, and movement behavior do not change.

## Conversion grammar

Every source gun is normalized into the held-weapon envelope, then rebuilt through six fitted interfaces:

| Interface | Purpose |
|---|---|
| R — unique receiver datum | A different source gun owns at least half the visible mass of every chassis. |
| A — seated recoil rail | The gameplay recoil node is resized and seated against the receiver top. |
| B — load bridge | A solid beam overlaps the central receiver and runs to the disc dock. |
| C — keyed axle | A metal axle crosses from the receiver wall to the disc hub. |
| D — dock lock | A saddle, fork, magwell, cassette, or halo physically captures the disc. |
| E — service language | Mirrored cells, dampers, carry hardware, or vents map PBR roles to real parts. |

Fit rules:

- No visible source-Spinfusor body mesh survives.
- No donor receiver source repeats across chassis 31–50.
- Imported donor meshes are joined before normalization so their source-authored part segmentation remains coherent.
- Every dock has a visible load path: receiver overlap, bridge, axle, and rim capture.
- Rectangular cuts receive stepped boxes; round interfaces receive concentric axles or halos.
- Paired service parts are exact mirrors. Repeated parts share axes and deliberate spacing.
- PBR roles remain body, secondary, accent, metal, polymer, disc, and glow. Color follows physical parts, never a random or noise-driven mask.

## Unique receiver matrix

| # | Chassis | Unique receiver source | Disc conversion |
|---:|---|---|---|
| 31 | **Axial Ruptor** | Locked chaingun | Upper-forward saddle with mirrored rear cells |
| 32 | **Cagecaster** | Locked grenade launcher | Muzzle fork with paired recoil dampers |
| 33 | **Rotor Halo** | Locked laser rifle | Underslung rotary magazine and seated carry spine |
| 34 | **Bristleback** | Locked mortar | Mid-body cassette with dorsal vent locks |
| 35 | **Viper Disc** | Locked plasma gun | High nose halo with mirrored receiver cells |
| 36 | **Chamberwing** | Authored chaingun casing replacement | Upper saddle, paired dampers, and fitted grip |
| 37 | **Rebound Carbine** | Cybertron cannon replacement | Forked breech with carry spine |
| 38 | **Copperhead** | Heavy assault rifle replacement | Belly magazine with dorsal vent sequence |
| 39 | **Repulsor Howl** | Milkor MGL replacement | Side cassette with mirrored service cells |
| 40 | **Crown Mortar** | Nemesis sniper-rifle replacement | High halo with paired dampers |
| 41 | **Bastion Arc** | Plasma-rifle swap model | Upper saddle with a recessed carry bridge |
| 42 | **Flux Carbine** | WarFX M4 | Muzzle fork and ordered dorsal vents |
| 43 | **Twin Sun** | Terraformer rifle | Underslung disc well with mirrored cells |
| 44 | **Phase Loom** | Terraformer sniper | Side cassette with matched recoil dampers |
| 45 | **Arc Foundry** | Retro projector gun | High halo seated to a carry spine |
| 46 | **Needle Disc** | Open-frame sci-fi rifle | Upper saddle with three dorsal service locks |
| 47 | **Prism Rail** | Green plasma rifle | Muzzle fork with embedded receiver cells |
| 48 | **Lattice Burner** | Futuristic sci-fi rifle | Belly magazine with mirrored dampers |
| 49 | **Longshot Halo** | Rocket-turret launcher assembly | Side cassette, carry bridge, and fitted grip |
| 50 | **Meridian Breaker** | Machine-turret gun assembly | High halo, dorsal vents, and fitted grip |

The legacy FBX 6.1 M4 is read through Unity's importer and exported once to `Tools/blender/generated/source_cache/WFX_Demo_M4.obj` for deterministic Blender assembly. All other source FBXs are normalized through Assimp to glTF before Blender joins and authors the final chassis.

## Acceptance criteria

- Twenty editable `.blend` sources and twenty Unity FBXs exist separately from the thirty prior chassis.
- Scene metadata records twenty distinct `disc_conversion_receiver_source` values or, for the shared turret file, two distinct self-contained receiver labels and mesh selections.
- A build audit proves no visible source-Spinfusor body survives in any new file.
- Every model contains exactly one `DiscProjectile` and one `DiscTopRailRecoil` node.
- Every model uses semantic PBR material roles and preserves source polygon-to-part segmentation.
- The twenty guns fit the current 1P/3P weapon envelope and preserve gameplay behavior.
- Unity proof includes twenty first-person idle frames and twenty firing/recoil frames.
