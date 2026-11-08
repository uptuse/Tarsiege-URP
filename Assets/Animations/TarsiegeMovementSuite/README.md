# Tarsiege Movement Suite V1

Ten original, in-place character animations authored for Tarsiege skiing, SkiGlue surface travel, aerial tricks, and upright jetpack flight. No Mixamo clips, marketplace motions, or third-party keyframe data are included.

## Clips

| ClipIndex | Clip | Duration | Loop | Gameplay intent |
|---:|---|---:|:---:|---|
| 0 | `TS_SKI_CarveFlow_L` | 1.60 s | Yes | Left edge pressure, counter-rotation, wall/ceiling-readable carve |
| 1 | `TS_SKI_CarveFlow_R` | 1.60 s | Yes | Mirrored right edge pressure and recovery |
| 2 | `TS_SKI_ButterPirouette_360` | 2.13 s | No | Tail-pressure wind-up into a clean 360 pirouette |
| 3 | `TS_SKI_IndyGrab_360` | 2.40 s | No | Tucked 360 with rear-hand toe-edge grab silhouette |
| 4 | `TS_SKI_Cork_540_Recover` | 2.80 s | No | Off-axis 540 with a controlled gameplay-ready recovery |
| 5 | `TS_JET_HoverPirouette_360` | 2.40 s | No | Upright hover turn; never becomes a Superman flight pose |
| 6 | `TS_JET_BankGlide_L` | 1.60 s | Yes | Left lateral thrust/bank loop |
| 7 | `TS_JET_BankGlide_R` | 1.60 s | Yes | Right lateral thrust/bank loop |
| 8 | `TS_JET_PowerAscent_Turn` | 2.00 s | No | Compressed ignition, vertical extension, 90-degree heading change |
| 9 | `TS_JET_HeroLanding_Recover` | 2.40 s | No | Airborne brace, asymmetric impact, combat-ready recovery |

## Unity setup

- Open `TarsiegeMovementSuite_Showcase.unity`.
- Enter Play mode.
- The attached `TarsiegeMovementSuite_Showcase.controller` exposes an integer `ClipIndex` parameter matching the table above.
- The four continuous clips have exact first/last pose seams and import with Loop Time enabled.
- Every clip is sampled at 30 fps, imports as Humanoid, uses `SK_Hunter_HumanAvatar`, bakes root translation/rotation into the pose, and leaves gameplay in charge of trajectory.

## Authoring source

- Blender source: `Tools/blender/generated/animation-suite-v1/TARSIEGE_MOVEMENT_SUITE_V1.blend`
- Rebuild script: `Tools/blender/scripts/build_tarsiege_movement_suite_v1.py`
- Blender hero-pose renders: `Previews/`
- Unity validation captures: `UnityCaptures/`

The Blender file keeps all ten named Actions with metadata, timing, and source key poses. The rebuild script exports compact animation-only FBXs with the hierarchy expected by the Hunter target.

## Reference vocabulary

The animation ideas were synthesized from snowboard stance, rotation, grab and landing principles; snowboard grab definitions; real body-controlled jet-suit balance; and superhero silhouette design. References guide mechanics and timing only—no reference animation was copied or redistributed.

- US Ski & Snowboard slopestyle benchmarks: https://www.usskiandsnowboard.org/sites/default/files/files-resources/files/2024/Snowboard%20Slopestyle%20Trick%20and%20Skill%20Benchmarks%20v3.pdf
- Red Bull snowboard grab guide: https://www.redbull.com/ca-en/learning-snowboard-tricks-the-easy-way-infographic
- Gravity Industries media/reference pack: https://gravity.co/media/gravity-resource-pack.pdf

