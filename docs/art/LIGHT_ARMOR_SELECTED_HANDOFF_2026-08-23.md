# Light Armor Selected Model — Handoff

Date: 2026-08-23  
Status: user-approved visual direction; ready for production integration and deformation validation

## Authoritative source

Use only:

`/Users/koshy/Tarsiege-URP/Tools/blender/generated/light-from-medium/LFM_V3_LIGHT_ARMOR_SELECTED_FINAL.blend`

Do not continue from files containing `PASS_A`, `PASS_B`, `V5_PROPORTION_FIX`, or earlier Meshy stitch versions. Those are superseded experiments.

## Approved visual decisions

- Light armor body remains the slimmed medium-derived mesh with increased visible undersuit/cloth separation.
- Selected Meshy helmet is installed on variant V3 Recon.
- Helmet is uniformly **+15%** relative to the approved narrowed baseline, anchored at the neck base.
- Helmet horizontal silhouette was narrowed to a width/height ratio of approximately `0.624` to match the supplied front reference.
- Black temple/ear assemblies were inset `5.5 mm` per side.
- Temple-assembly width is now `1.048x` the green crown width, matching the supplied reference at approximately `1.05x`.
- Both arm chains and their weighted geometry were moved `18 mm` inward to correct the “arms pulled out of their sockets” appearance.
- The rig rest geometry and shoulder-bone endpoints were updated together; this is not a camera or texture illusion.

## Helmet structure

The helmet remains ten separate, UV-preserving objects:

- `LFM_V3_Meshy_ShellNeck_LOD0`
- `LFM_V3_Meshy_Faceplate_LOD0`
- `LFM_V3_Meshy_Chin_LOD0`
- `LFM_V3_Meshy_Visor_LOD0`
- `LFM_V3_Meshy_TempleOuter_L_LOD0`
- `LFM_V3_Meshy_TempleOuter_R_LOD0`
- `LFM_V3_Meshy_TempleInner_L_LOD0`
- `LFM_V3_Meshy_TempleInner_R_LOD0`
- `LFM_V3_Meshy_Cheek_L_LOD0`
- `LFM_V3_Meshy_Cheek_R_LOD0`

All helmet objects are weighted to `head.x` on `LFM_V3_Recon_Rig`.

## Materials

Helmet material: `LFM_MeshyHead_ExactSourcePBR`

The Meshy source geometry and its matching UV atlas are used together. The four supplied helmet maps are packed into the final Blender file:

- base color
- metallic
- roughness
- normal

Material response was calibrated against the body materials without recoloring the authored atlas:

- normal strength: `0.8`
- coat weight: `0.12`
- coat roughness: `0.35`
- mint visor emission strength: `2.4`

Body references:

- `LFM_V3_Recon_PBR_Tactical_deep_green`
- `LFM_V3_Recon_PBR_Tactical_graphite`
- `LFM_V3_Recon_Undersuit`

The rendered crown and chest green medians differ by only a few RGB points under the same lighting, so no additional global tint is currently needed.

## Rig and pose preview

Rig: `LFM_V3_Recon_Rig`

The file contains action `LFM_ArmsDown_Preview`:

- frame `1`: original A-pose
- frame `10`: halfway pose
- frame `20`: arms-down inspection pose

The arms-down action is an inspection aid, not a production animation clip.

Important naming caveat: the currently visible combined body mesh is named `LFM_V3_DonorHead_LOD0`, despite containing the body and armor. Do not rename it casually until export, modifier, and reference dependencies are audited.

## Approved proof renders

- Head/material proof: `/Users/koshy/Tarsiege-URP/Artifacts/concepts/light-from-medium/selected-final-material-match/head_material_match.png`
- Arms-down front: `/Users/koshy/Tarsiege-URP/Artifacts/concepts/light-from-medium/selected-final-material-match/arms_down_front.png`
- Arms-down three-quarter: `/Users/koshy/Tarsiege-URP/Artifacts/concepts/light-from-medium/selected-final-material-match/arms_down_three_quarter.png`

## Remaining production work

1. Run a deformation sweep in Blender: arms overhead, forward, crossed, weapon-ready, and full elbow flexion. Inspect armpit collapse, shoulder-cap penetration, and upper-arm plate clipping.
2. Propagate the accepted socket correction and helmet setup to required LODs. The current visual approval is for the working LOD0 prototype.
3. Clean object naming and collections only after checking dependencies.
4. Export a production FBX/GLB with the intended armature, materials, scale, normals, tangents, and animation policy.
5. Import through Unity MCP, build/assign the URP materials, and validate scale, bone mapping, materials, shadows, and animation in the actual character prefab.
6. Capture Unity front, three-quarter, side, and gameplay-distance screenshots and inspect the Unity Console before sign-off.

No Unity prefab or project material was changed during this Blender selection pass.

## Ready-to-paste next-task prompt

> Continue the approved light-armor character from `/Users/koshy/Tarsiege-URP/Tools/blender/generated/light-from-medium/LFM_V3_LIGHT_ARMOR_SELECTED_FINAL.blend`. Read `/Users/koshy/Tarsiege-URP/docs/art/LIGHT_ARMOR_SELECTED_HANDOFF_2026-08-23.md` first. Do not use any older PASS_A/PASS_B or earlier Meshy stitch file. Start with a Blender MCP deformation sweep of the corrected shoulders and armpits, then propagate the accepted setup to production LODs and export. If importing into the project, use Unity MCP for the entire Unity workflow and validate the prefab visually and through the Console.
