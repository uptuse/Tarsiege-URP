# Fable handoff: weapon models, viewmodels, and hand posing

Date: 2026-08-12  
Project: `/Users/koshy/Tarsiege-URP`  
Unity: `6000.5.3f1`  
Branch: `claude/hud-playtest-fixes`  
HEAD when handed off: `96b5388`

## Read this first

- The worktree is extremely dirty and contains unrelated user work, generated art,
  deletions, and untracked assets. Do not reset, clean, revert, or broadly regenerate.
- None of the weapon work described here has been committed as a clean isolated change.
- Use Unity MCP as the primary editor interface. The project has MCP for Unity v10.0.0.
- Make changes through Unity where possible, wait for compilation after script edits,
  inspect the Console, and verify the result in Play mode.
- The current Unity Editor is open in Play mode. The local player has all seven core
  weapons. Laser Rifle is selected and Pose Studio hand preview is hidden.
- Current Unity Console audit: zero errors and compilation is idle.

## Product intent

The goal is to replace four production gun models, retain their game behavior and
animations, preserve authored materials, frame all seven core first-person guns, and
finish natural two-hand poses without arms blocking the camera.

Production replacement mapping:

| Game weapon | Donor source | Unity production model |
| --- | --- | --- |
| Grenade Launcher | `/Users/koshy/Downloads/source/Milkor MGL.fbx` | `Assets/Content/Weapons/LockedModels/Replacements/milkor-mgl.fbx` |
| Chaingun | `/Users/koshy/Downloads/heavy_assault_rifle.glb` | `Assets/Content/Weapons/LockedModels/Replacements/heavy-assault-rifle.fbx` |
| Mortar | `/Users/koshy/Downloads/cybertron_cannon-2.glb` | `Assets/Content/Weapons/LockedModels/Replacements/cybertron-cannon.fbx` |
| Laser Rifle | `/Users/koshy/Downloads/nemesis_sniper_rifle.glb` | `Assets/Content/Weapons/LockedModels/Replacements/nemesis-sniper-rifle.fbx` |

The existing Blaster uses the downloaded Plasma Rifle under
`Assets/Content/Weapons/LockedModels/Swaps/PlasmaRifle/`. Plasma remains the locked
`plasma-gun.fbx` asset.

## Spinfusor work

The production Spinfusor was replaced with an edited version of the literal in-game
asset, not the earlier downloaded sci-fi gun redesign.

- Blender master: `Tools/blender/spinfusor-ingame-rigged.blend`
- Unity model: `Assets/Content/Weapons/LockedModels/spinfusor-edited.fbx`
- Production source binding: `LockedGunForge`, choice `gun_spinfusor`
- Keep its Blender-authored color scheme and material assignments.
- It retains the horizontal disc launcher behavior and mechanical animation hooks.
- The top prongs were compressed to half height, an unwanted dark upper piece was
  removed, and selected combined pieces were separated for later editing.

Earlier chamber/glass/rail experiments remain in
`/Users/koshy/Downloads/sci-fi-gun/source/`. The latest earlier redesign there is
`Sketchfab_2024_01_09_11_51_59_spinfusor_redo_v4.blend`, with exported
`Tarsiege_Spinfusor_Custom_v4_Game.glb`. These are reference/history, not the current
production Spinfusor source.

## Import and material pipeline

`Tools/blender/import_weapon_replacement.py` imports FBX/glTF/GLB in Blender, extracts
image textures, and exports a Unity-ready FBX. The generated replacement assets live
under `Assets/Content/Weapons/LockedModels/Replacements/`.

`ImportedWeaponMaterialForge.cs` applies the final materials:

- Chaingun and Laser Rifle: base color, glTF metallic/roughness repacked into URP
  metallic/smoothness, and normal map.
- Mortar: base color map with a URP Lit material.
- Grenade Launcher: donor has authored material colors but no image textures; retain
  imported material assignments.
- Spinfusor: retain Blender-authored imported materials.
- Blaster: builds the plasma rifle body and transparent sight materials separately.

Do not apply generic family paint to these imported replacements. Material assets and
extracted textures are in the replacement `Materials/` and `Textures/` folders.

## Production forging and motion

The production source of truth is:

- `Assets/Scripts/Editor/Build/LockedGunForge.cs`
- Unity menu: `Tarsiege > Weapons > Forge Locked Guns`

The forge injects `VM_gun_*` nodes into `TerraformerArms_1P.prefab` and matching
`W3P_gun_*` nodes into `TerraformerBody_3P.prefab`. It reapplies each first-person
recipe after generation. Model imports are readable and uncompressed so Pose Studio
can raycast exact mesh triangles.

`LockedWeaponMotionForge.cs` preserves mechanical feel. The four replacement donors
use whole-model Blaster-style recoil plus a sibling `MotionMarker`; this avoids relying
on mesh names from the old guns. Spinfusor still uses its disc/rail-specific profile.

Do not run broad project forges. If model sources or locked gun configuration change,
run only `Tarsiege > Weapons > Forge Locked Guns`, then inspect both first- and
third-person prefabs, materials, Console, and Play mode.

## Approved first-person framing

Anchor and Euler values are in `LockedGunForge.cs`; matching quaternions are stored in
the recipe assets. Displayed scale is included only as the user's visual reference;
actual scale is normalization plus the forge multiplier.

| Weapon | Anchor | Euler degrees | Displayed scale |
| --- | --- | --- | --- |
| Spinfusor | `(0.147, -0.171, 0.025)` | `(1.904, -3.671, 1.943)` | `0.0456` |
| Grenade Launcher | `(0.167, -0.251, 0.335)` | `(-67.899, -13.523, 12.670)` | `0.0634` |
| Plasma | `(0.124, -0.177, 0.060)` | `(3.313, -3.401, -2.792)` | `0.0005` |
| Laser Rifle | `(0.123, -0.048, 0.355)` | `(1.891, 177.711, -178.475)` | `0.3892` |
| Mortar | `(0.277, -0.267, 0.014)` | `(1.404, -28.349, 4.573)` | `0.4977` |
| Chaingun | `(0.141, -0.135, 0.605)` | `(-2.062, 169.163, -176.943)` | `1.0887` |
| Blaster | `(0.193, -0.196, 0.185)` | `(2.166, 6.451, 10.295)` | `0.0083` |

## Current hand recipe assets

Shared recipes are in `Assets/Resources/FirstPerson/Recipes/FPW_gun_*.asset`. Light,
Medium, and Heavy use the same recipe. Current saved state:

| Weapon | Current saved hand data |
| --- | --- |
| Spinfusor | R pos `(0.102,-0.030,0.030)`, Euler `(-14,0,0)`, elbow `(0.255,0,-0.090)`; L pos `(-0.678,-0.250,-0.448)`, Euler `(4,-209,-12)`, elbow `(-0.170,-0.460,-0.500)` |
| Grenade | Custom L grip `(-1.15,4.15,2.55)`, Euler `(0,0,90)`; R pos `(0.180,-0.150,-0.110)`, Euler `(-17,31,306)`, elbow `(0.280,0.225,0)`; L offset zero, elbow `(-0.22,-0.10,-0.30)` |
| Plasma | R pos `(0.235,-0.085,0)`, elbow `(0.345,0,0)`; L pos `(0,-4.403,-0.213)`, Euler `(15,210,0)`, elbow `(0,-0.175,0)` |
| Laser | Last Pose Studio save: custom L grip `(0,0.0032,0.594)`; R pos `(-0.0078,0.0537,0.2126)`, Euler `(54.90,-114.57,16.97)`, elbow `(0.24,-0.04,-0.08)`; L Euler `(28.47,-179.91,-179.96)`, elbow `(-0.32,-0.04,-0.10)` |
| Mortar | Seeded custom L grip `(0,-0.025,0.637)`; L Euler `(-18,-20,-105)`, elbow `(-0.18,-0.08,-0.18)`; right offsets currently zero |
| Chaingun | R pos `(0,-0.055,-0.030)`, Euler `(-8,4,-10)`, elbow `(0.12,-0.08,0)`; L pos `(-0.105,0.015,-0.190)`, Euler `(-18,8,22)`, elbow `(-0.18,-0.06,0)` |
| Blaster | R pos `(0.085,-0.025,-0.020)`; L pos `(-6.028,-6.770,9.687)`, Euler `(-386,180,-10)` |

Important: framing is approved; hand poses are not all approved. Grenade and Mortar
were seeded to reach their intended handles. Laser was saved from Pose Studio. The
remaining recipes include earlier manual tuning and need visual acceptance.

## Pose Studio workflow

`Assets/Scripts/Runtime/Playtest/FirstPersonPoseStudio.cs` is an editor-only in-game
authoring tool. It bootstraps automatically in Play mode and hides the three older
numeric tuning panels.

1. Enter Play mode.
2. Use Previous/Next Weapon in `HAND POSE STUDIO` to choose a core gun.
3. Leave hands hidden while choosing surfaces; pressing either pick button also hides
   hands automatically.
4. Pick Trigger, then click the exact trigger/grip surface on the visible gun.
5. Pick Support, then click the intended handle, rail, or handguard.
6. Press Solve Pose. Inspect Compact, Natural, and Wide candidates.
7. Toggle Preview Hands only for visual inspection.
8. Press Save Complete Pose only after acceptance. Saving forces `handsEnabled=true`
   into the asset even if preview is currently hidden, then restores the hidden preview.

`CoreWeaponTuningSession.cs` temporarily gives the local player these seven slots in
the Editor only: Spinfusor, Grenade Launcher, Plasma, Laser Rifle, Mortar, Chaingun,
and Blaster. It destroys the obsolete feel-test director that previously reduced the
cycle to two guns. It does not alter the real player loadout outside Editor Play mode.

## Pose implementation details

- Picker supports regular `MeshFilter` triangles and baked `SkinnedMeshRenderer` meshes.
- Contact stores triangle point, normal, and tangent and draws R/L markers.
- Solver explores tangent direction, 90-degree wrist rolls, and three elbow styles.
- Candidate scoring considers reach, wrist/forearm alignment, near-plane violations,
  and sampled arm segments near the center of the game camera.
- `FirstPersonArmPresentation` solves both arm chains after Mecanim, preserves the
  independently anchored weapon socket, applies wrist rotations, and curls fingers.
- `FirstPersonWeaponRecipe` now supports an optional custom left grip transform in
  addition to wrist offsets and elbow hints.

## Known gaps and highest-priority next work

1. Finish a visual hand-pose acceptance pass for all seven guns. The immediate product
   goal is natural contact with the intended handles and no arm/shoulder camera occlusion.
2. Improve Pose Studio's shoulder constraint. `FitShoulder` clamps each individual
   frame's clavicle shift to 6 cm, but does not clamp against a captured baseline, so
   repeated per-frame corrections can accumulate. Fix this before trusting one-shot
   shoulder placement.
3. Replace the center-screen sampling heuristic with a stronger camera-occlusion test,
   ideally capsules for upper/lower arms against a protected viewport region plus a
   weapon intersection penalty.
4. Triangle tangent uses the longest triangle edge and can be noisy on irregular donor
   topology. Derive a stable local handle axis from neighboring triangles or allow one
   optional direction click/drag.
5. Blaster's huge left-hand offset is a legacy local-scale symptom. Prefer a custom
   Grip_L contact saved by Pose Studio rather than preserving that offset indefinitely.
6. Validate fingers around each actual handle. Current finger curls are procedural and
   do not perform per-finger collision or wrap fitting.
7. Once accepted, remove or gate the editor-only seven-gun tuning bootstrap and decide
   whether Pose Studio remains an editor tool or moves behind a development define.

## Lighting work relevant to weapon review

A scene-wide cyan/blue cast was reduced so materials can be judged accurately:

- neutral white balance and saturation in `UrpSetup.cs`
- neutral 6500 K sky fill with lower authored intensity in `SceneForge.cs`
- reflection probe intensity reduced to `0.35` in scene/architecture setup
- `SkyDirector` day reflection range reduced to `0.08..0.35`

Do not reintroduce a colored global reflection/fill while judging gun materials.

## Verification already performed

- Replacement models visibly loaded in production viewmodels with materials.
- Local player movement was exercised after the tuning bootstrap and remained functional.
- Local player currently has seven weapon slots and can cycle through them.
- Pose Studio surface picking and candidate solve were exercised on Grenade, Mortar,
  and Laser.
- Hand preview can be hidden while preserving the gun view; it is hidden now.
- Current Unity compilation is idle and current Console error count is zero.

## Key files

- `Assets/Scripts/Editor/Build/LockedGunForge.cs`
- `Assets/Scripts/Editor/Build/ImportedWeaponMaterialForge.cs`
- `Assets/Scripts/Editor/Build/LockedWeaponMotionForge.cs`
- `Assets/Scripts/Runtime/Movement/WeaponPresentation.cs`
- `Assets/Scripts/Runtime/Movement/FirstPersonArmPresentation.cs`
- `Assets/Scripts/Runtime/Movement/FirstPersonWeaponRecipe.cs`
- `Assets/Scripts/Runtime/Playtest/CoreWeaponTuningSession.cs`
- `Assets/Scripts/Runtime/Playtest/FirstPersonPoseStudio.cs`
- `Assets/Resources/FirstPerson/Recipes/`
- `Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab`
- `Assets/Resources/Prefabs/Character/TerraformerBody_3P.prefab`
- `Tools/blender/import_weapon_replacement.py`
- `Tools/blender/spinfusor-ingame-rigged.blend`

## Recommended first Fable action

Connect to the already-open Unity instance with Unity MCP, inspect the Game view and
the active Laser pose with hands hidden, then preview the saved Laser hands. Do not save
anything until the pose and shoulder silhouette are visually accepted. After that,
fix baseline-clamped shoulder placement and continue the same two-click workflow weapon
by weapon.
