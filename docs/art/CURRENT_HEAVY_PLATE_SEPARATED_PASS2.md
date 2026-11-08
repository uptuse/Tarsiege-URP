# Current Heavy Plate-Separated Pass 2

## Purpose

This pass tests the revised family principles on two anchor designs before expanding
back to five Light and five Medium options:

- **Light L1 Scout** — open throat, narrow shoulder line, isolated plates, long dark
  foundation runs, and no plated gorget.
- **Medium M5 Bastion** — broader protected silhouette with a center/left/right split
  gorget and visible seams between major plate groups.

## Source contract

- Production source: `Assets/Meshes/Character/Approved/Heavy/SK_Breaker_Heavy_v1.fbx`
- Source SHA-256: `8b1a920e2ff4a0ba9b5cff9eff859c900775ea6937692577d8ea504447023093`
- The source LOD0 resolves into 225 authored UV islands.
- Armor plates are copied only as complete authored Heavy UV islands, then separated
  into named Blender objects. No donor armor geometry is used.
- Gale plates use the current green/white Breaker Heavy atlas. Forge plates use the
  current near-black/orange Breaker Heavy atlas.

## Class rules demonstrated

| Attribute | Light Scout | Medium Bastion |
|---|---|---|
| Extracted plate area | 26.99% | 71.43% |
| Neck treatment | No gorget plate | Three-piece open-seam gorget |
| Plate groups | 12 | 22 |
| Shoulder treatment | Pinched inward/down; reduced floating caps | Broad segmented caps |
| Leg treatment | Knee and shin guards only | Hip, thigh, knee, and shin chain |
| Helmet treatment | Heavy face/brow shell only | Full Heavy-derived helmet shell |

The coverage percentages measure selected source surface area before the additional
per-plate scaling used to open gaps. The visible Light coverage is therefore slightly
lower than 26.99%.

## Deliverables

- Blender master: `Tools/blender/generated/heavy-derived-armor-family-pass2/CURRENT_HEAVY_PLATE_SEPARATED_SCOUT_BASTION_PASS2.blend`
- Deterministic builder: `Tools/blender/build_current_heavy_plate_separated_pass2.py`
- Review renders: `Artifacts/concepts/heavy-derived-armor-family-current-pass2/`

The Blender file keeps the imported Heavy source collection hidden and locked for
provenance. Each review instance shares the same plate geometry; Gale and Forge differ
only by their object-linked current faction materials.
