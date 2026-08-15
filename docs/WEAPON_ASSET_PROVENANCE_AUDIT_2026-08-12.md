# Weapon Asset Provenance Audit — 2026-08-12

## Release decision

Do **not** ship or redistribute this 17-entry review batch in its present form.

- 16 entries are high-risk game/franchise assets or composites containing identifiable game/franchise parts.
- `EmpireCannon.fbx` remains unresolved rather than cleared; its component-level provenance is missing.
- `stingerm7_call_of_duty.glb` is demonstrably a direct extraction from *Call of Duty: Advanced Warfare*.
- An uploader-applied CC BY label cannot grant rights the uploader does not control. CC BY 4.0 only grants rights the licensor has authority to grant and provides no warranty of title or non-infringement ([CC BY 4.0 legal code](https://creativecommons.org/licenses/by/4.0/legalcode.en)).

This is a technical provenance screen, not legal advice. “High risk” means the file should be quarantined from release until the original rights holder supplies permission or the asset is replaced with a clean original.

## Duplicate supplied on 2026-08-12

`/Users/koshy/Downloads/new_empire_blaster.glb` is byte-for-byte identical to the model already imported at `Assets/Content/Weapons/BulkTest/new_empire_blaster/new_empire_blaster.glb`.

SHA-256 for both: `34e7a825a363eaa53b4c52f74ca6e458cc2aa1f5b65ae5cc876b7f3f0cfd525b`

No second prefab or duplicate asset was created.

## Per-model findings

| Entry | Evidence / likely origin | Risk | Disposition |
|---|---|---:|---|
| `dead_end_energy_true_animation.glb` | Transformers-derived naming (`Dead_End_Weapon_Energy_ARM`, `WEP_EnergyGun`); uploader describes an animation seen in Virlance’s series and lists it in a [Transformers collection](https://sketchfab.com/EvesStudio2008/collections/transformers-494f24aa87684d108607fb95fec7a732). | High | Replace mesh and animation. |
| `bumblebee_shotgun.glb` | Uploader says “by Transformers”; embedded `Bumblebee_Weapon_Shot_ARM` and `WEP_Fist_Skin_05`. [Source page](https://sketchfab.com/3d-models/bumblebee-shotgun-6bc676d00aa0450ba8db57ad97b38bee). | High | Remove/replace. |
| `hound_weapon.glb` | Uploader says “by Transformers”; embedded `Hound_Weapon_Shotgun_ARM` and `WEP_RoaringGravity`. [Source page](https://sketchfab.com/3d-models/hound-weapon-dc95ed01026b46819d83e4f04287752e). | High | Remove/replace. |
| `sunstreaker_weapon_arm.glb` | Uploader says “by Transformers”; embedded `Sunstreaker_Weapon_ARM` and `WEP_Shankfeathering`. [Source page](https://sketchfab.com/3d-models/sunstreaker-weapon-arm-c9658a73bf2949b79080df55a78d8443). | High | Remove/replace. |
| `laser_energy_cannon.glb` | Embedded Fortnite-associated `MI_AloeCrouton`; converted-game-style mesh name `Lazer_Cannon.obj.cleaner.materialmerger.gles`. [Source page](https://sketchfab.com/3d-models/laser-energy-cannon-7d8e1fbf4d144a77897ed1174057bee3). | High | Quarantine unless Epic supplies permission. |
| `missile_launcher.glb` | Uploader explicitly says “by Mass Effect”; embedded `WPN_HVYd_Diff`, `AmmoClip01_Diff`, and `HeatSink_Stack`. [Source page](https://sketchfab.com/3d-models/missile-launcher-fa3cfccad61d4cfeafda3efc3a0d6059). | High | Remove/replace. |
| `EmpireCannon.fbx` | Contains `UberDestroyerCannon`, `am_ams_toparms`, multiple `Sketchfab_model` roots, and another creator’s Blender path. A possible [source page](https://sketchfab.com/3d-models/empire-cannon-b6da7991b0fe4931a76cff04a7043f86) does not establish the origin of every component. | Unresolved | Quarantine; obtain source archive, component credits, and written commercial permission. |
| `cybertron_cannon.glb` | Uploader describes it as “From Fortnite x Transformers”; embedded `cybertron cannon_ARM`. [Source page](https://sketchfab.com/3d-models/cybertron-cannon-1344e61b56b74572be32f723d67aeff8). | High | Remove. |
| `new_empire_blaster.glb` | Composite contains Mass Effect-style `WPN_HVYl_Diff` and `AmmoClip01_Diff` plus `WEP_EnergyGun`. [Source page](https://sketchfab.com/3d-models/new-empire-blaster-510df6ca5e564f4f9b5db9e401d57f1e). | High | Remove or rebuild entirely from clean originals. |
| `grenade_launcher.glb` | Exact embedded `M-100 Grenade Launcher_ARM` and `WPN_HVYa_Diff`, identifying the Mass Effect 2 weapon. [Source page](https://sketchfab.com/3d-models/grenade-launcher-b80b8abfd1e945ca835d478eff30ff94). | High | Remove immediately. |
| `stingerm7_call_of_duty.glb` | Embedded `AdvancedWarfare\\Weapons\\Secondary\\StingerM7`; the matching Workshop listing explicitly says it is a “Model import from the game,” credits extraction tools, and identifies Sledgehammer’s assets ([Steam Workshop evidence](https://steamcommunity.com/sharedfiles/filedetails/?id=2040360131)). | **Confirmed rip** | Remove immediately; do not ship or redistribute. |
| `laser_cannon_blaster.glb` | Composite embeds `Rigged_BumbleBee_Cannon_ARM`, matching the separate Transformers-derived cannon. [Source page](https://sketchfab.com/3d-models/laser-cannon-blaster-4c2c26043ec84b19a515ee78097c12a5). | High | Remove/rebuild. |
| `astro_champion_-_cannon.glb` | Composite embeds multiple game-style components including `WPN_HVYl_Diff`, `WEP_Bazooka_D`, `AmmoClip01_Diff`, and `Fusioncannon_Arm`. [Source page](https://sketchfab.com/3d-models/astro-champion-cannon-16e89e6414b1487292f04642cb5c2afa). | High | Remove/rebuild. |
| `astro_armor_titan_cameraman_fire_cannon.glb` | Composite embeds the Transformers-derived `Hound_Weapon_Shotgun_ARM` and `WEP_RoaringGravity`. [Source page](https://sketchfab.com/3d-models/astro-armor-titan-cameraman-fire-cannon-32fcc76828be442785e97c4c1b3bfe7e). | High | Remove/rebuild. |
| `astro_armor_titan_cameraman_blaster.glb` | Composite embeds `Bumblebee_Weapon_Shot_ARM`, `WPN_HVYl_Diff`, `WEP_Fist_Skin_05`, and `qe_primarylaser_reference.smd`. [Source page](https://sketchfab.com/3d-models/astro-armor-titan-cameraman-blaster-29899e48cd1b43b2b196d0a19ed1057f). | High | Remove/rebuild. |
| Source-pack `AstroArmorTitanCameramanCannon.glb` | Same Hound/Skibidi composite structure as the standalone fire cannon; no independent license file or component provenance. | High | Remove with the standalone copy. |
| `rigged_cannon.glb` | Uploader explicitly says “by Transformers”; embedded `Rigged_BumbleBee_Cannon_ARM`. [Source page](https://sketchfab.com/3d-models/rigged-cannon-ede507ecd1684d769009955c45fa2cb7). | High | Remove/replace. |

## Required release gate for replacements

Before a replacement enters a shipping build, retain:

1. Original marketplace/source URL and creator identity.
2. A local copy of the license in effect on the download date.
3. Commercial-use and redistribution permission covering the game build.
4. Component-level provenance for kitbashed meshes, textures, rigs, and animations.
5. A hash of the received source archive and the imported production asset.

Commissioned originals or reputable marketplace assets with explicit commercial game-use terms are preferred. A franchise fan model, extractor port, or unverified uploader claim does not pass this gate.
