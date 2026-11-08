# Inventory weapon icon approval v2

These are deterministic Unity renders of the assembled models currently present under the
`VM_*` children in `Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab`.

- Option A: cyan scan / hologram treatment.
- Option B: current in-game materials.
- Contact-sheet order, left to right and top to bottom:
  1. Spinfusor A, Spinfusor B, Grenade Launcher A, Grenade Launcher B
  2. Plasma Rifle A, Plasma Rifle B, Laser Rifle A, Laser Rifle B
  3. Mortar A, Mortar B, Chaingun A, Chaingun B
  4. Blaster A, Blaster B, shared generic A, shared generic B

Runtime model sources confirmed through Unity MCP:

- `gun_spinfusor` -> `Assets/Content/Weapons/LockedModels/spinfusor-edited.fbx`
- `gun_grenade` -> `Assets/Content/Weapons/LockedModels/Replacements/milkor-mgl.fbx`
- `gun_plasma` -> `Assets/Content/Weapons/LockedModels/plasma-gun.fbx`
- `gun_laser` -> `Assets/Content/Weapons/LockedModels/Replacements/nemesis-sniper-rifle.fbx`
- `gun_mortar` -> `Assets/Content/Weapons/LockedModels/Replacements/cybertron-cannon.fbx`
- `gun_chaingun` -> `Assets/Content/Weapons/LockedModels/Replacements/heavy-assault-rifle.fbx`
- `gun_blaster` -> `Assets/Content/Weapons/LockedModels/Swaps/PlasmaRifle/PlasmaRifle/plasma-rifle/source/gun.fbx`
- `weapon_generic` -> `Assets/Meshes/weapon_generic.asset`

The current weapon definitions for `gun_elf`, `gun_repair`, and `gun_targeting` do not have
matching `VM_*` children in the prefab, so no fabricated icons are included for them. Missile
Launcher and Shocklance currently share `weapon_generic`, which is visibly a placeholder mesh.

Nothing in this folder is wired into the inventory UI yet.
