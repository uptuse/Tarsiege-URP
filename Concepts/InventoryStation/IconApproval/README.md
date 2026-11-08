# Inventory Station weapon icon approval

Each sheet contains two choices for the same inventory item:

- **A — top:** cyan holographic / technical silhouette
- **B — bottom:** shaded miniature render

These are approval concepts only. They are not referenced by Unity. After approval,
the selected treatment will be regenerated or extracted as one clean, transparent,
slot-sized icon per item.

| Item | Approval sheet |
| --- | --- |
| Blaster | [Blaster](Blaster_Options_AB.png) |
| Chaingun | [Chaingun](Chaingun_Options_AB.png) |
| ELF Projector | [ELF Projector](ElfProjector_Options_AB.png) |
| Grenade Launcher | [Grenade Launcher](GrenadeLauncher_Options_AB.png) |
| Havoc Bomb | [Havoc Bomb](HavocBomb_Options_AB.png) |
| Laser Rifle | [Laser Rifle](LaserRifle_Options_AB.png) |
| Missile Launcher | [Missile Launcher](MissileLauncher_Options_AB.png) |
| Mortar | [Mortar](Mortar_Options_AB.png) |
| Plasma Rifle | [Plasma Rifle](PlasmaRifle_Options_AB.png) |
| Repair Tool | [Repair Tool](RepairTool_Options_AB.png) |
| Shocklance | [Shocklance](Shocklance_Options_AB.png) |
| Spinfusor | [Spinfusor](Spinfusor_Options_AB.png) |
| Targeting Laser | [Targeting Laser](TargetingLaser_Options_AB.png) |
| Vehicle Blaster | [Vehicle Blaster](VehicleBlaster_Options_AB.png) |

## Prompt pattern

Built-in image generation was given the relevant in-project model render as a
reference wherever a distinct model exists. Each prompt asks for the same weapon
twice at the same angle: a cyan/white technical silhouette followed by a shaded
dark-navy miniature with cyan emission and restrained orange/red accents. It also
forbids hands, characters, firing effects, text, borders, and watermarks.
