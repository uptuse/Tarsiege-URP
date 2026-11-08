# Current Heavy-Derived Armor Family Study

## Outcome

This Blender study derives five Light and five Medium armor directions from the
**current Breaker Heavy** only. It does not use the older Light/Medium bodies or
any external donor geometry.

The corrected faction contract is preserved:

- **Gale:** current green-and-white Breaker atlas, with dark green matte recesses.
- **Forge:** current near-black Breaker atlas with orange edge highlights, with
  matte black recesses.

## Deliverables

- Blender master:
  `Tools/blender/generated/heavy-derived-armor-family/CURRENT_HEAVY_DERIVED_LIGHT_MEDIUM_5X2.blend`
- Deterministic builder:
  `Tools/blender/build_current_heavy_derived_armor_family.py`
- Review renders:
  `Artifacts/concepts/heavy-derived-armor-family-current/`

The Blender file contains all 20 presentations: five Light and five Medium
geometries, each shown in Gale and Forge. Gale and Forge objects share geometry
datablocks and use object-linked materials, so the two pathways cannot drift in
shape.

## Exact source contract

- Geometry:
  `Assets/Meshes/Character/Approved/Heavy/SK_Breaker_Heavy_v1.fbx`
- Source SHA-256:
  `8b1a920e2ff4a0ba9b5cff9eff859c900775ea6937692577d8ea504447023093`
- Current faction maps:
  `Assets/Resources/Textures/Character/BreakerHeavyApproved/`

Every derived body retains all 19,448 source LOD0 polygons. Differentiation is
created by proportional morphs, matte recess assignments snapped to the Heavy's
existing UV islands, and raised/solidified face selections duplicated from the
same Heavy mesh. No new armor primitives or donor meshes are introduced.

## Light directions

| Option | Intent | Main distinction |
|---|---|---|
| L1 Scout | Lowest-coverage scout | Compact chest, dark limb fields, clear shin rhythm |
| L2 Raider | Arm-led raider | Heavy-derived shoulder/forearm emphasis, reduced shins |
| L3 Strider | Tall movement frame | Narrowest torso and a long vertical plate cadence |
| L4 Ghost | Experimental stealth frame | Largest matte recess field and isolated plates |
| L5 Kestrel | Armored light | Swept collar/shoulder grouping and strongest Heavy-family continuity |

## Medium directions

| Option | Intent | Main distinction |
|---|---|---|
| M1 Vanguard | Balanced frontline frame | Broad collar with restrained lower-leg coverage |
| M2 Sentinel | Segmented all-rounder | Repeated center/limb intervals and dark shoulder breaks |
| M3 Warden | Utility/guard frame | Shoulder, hip, calf, and ankle chain |
| M4 Corsair | Fast breacher | Broad shoulders, tight waist, split chest, reduced shins |
| M5 Bastion | Heavy-adjacent bridge | Highest coverage and closest transition into current Heavy |

## Suggested short list

- **Light:** L3 Strider for strongest class separation; L5 Kestrel for strongest
  family continuity. L4 Ghost is the deliberate high-contrast outlier.
- **Medium:** M2 Sentinel for segmentation; M4 Corsair for silhouette; M5 Bastion
  for the safest family bridge.

## Scope and next gate

This is a concept/look-development Blender artifact. The derived presentation
meshes are baked in a neutral pose and are not production-skinned, LOD-authored,
or wired into Unity. The hidden source rig is retained for provenance. A selected
direction would still need topology cleanup as appropriate, skin-weight transfer,
deformation review, LODs, and a separate Unity integration pass through Unity MCP.

Final validation for this study: all 20 bodies and segment layers are present,
Gale/Forge material links are correct, the Blender file is saved cleanly, and it
has zero missing external files.
