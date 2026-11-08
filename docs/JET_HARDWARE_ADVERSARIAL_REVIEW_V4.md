# Jet Hardware Recovery Adversarial Review V4

**Date:** 2026-08-24

**Verdict:** PASS — the accepted V2 motion-proof geometry is now the production geometry.

## Recovery target

- geometry authority: `Tools/blender/generated/jet-hardware/JetHardware_MotionProof_v2.blend`
- deterministic promotion: `Tools/blender/export_approved_jet_hardware_v3.py`
- production meshes: `Assets/Meshes/JetHardwareV3/JetHardwareV3_{Light,Medium,Heavy}.fbx`
- Unity seam: `UseApprovedJetHardwareV3`
- topology: Light 4 / Medium 4 / Heavy 2
- team rule: identical geometry for Gale and Forge
- particle rule: the same smoke, heat, ground wash, main-ribbon, and vortex techniques for every
  class and team

The failed V3 review remains failure evidence. None of its replacement geometry is authoritative.

## Loop evidence

### R0 — source promotion failure

The first recovery exporter deleted the review datablocks before copying them. It was corrected to
duplicate the approved objects first and strip the review scene only after promotion.

### R1 — interactive Blender context failure

Blender's live MCP workspace lacked the viewport context required by `object.join` and FBX's
selection query. Mesh combination was made context-free, and the same Blender MCP job emitted FBXs
through its background route.

### R2 — reversed spar failure

The first Unity capture showed nozzles pointing inward while emitters pointed outward. Unity bounds
proved the export axis metadata had not baked into mesh vertices. This pass failed Wake causality.

### R3 — full coordinate-contract failure

The next capture proved the chassis height still occupied mesh Z and wing length occupied mesh Z.
Explicit right-handed bases now bake the project contract:

- chassis: source X/Y/Z -> runtime X/-Z/Y;
- wing: source root-to-nozzle +X -> runtime -Y, source rear +Y -> runtime -Z;
- Unity importer bounds now read chassis X=width, Y=height, Z=depth and wing -Y=root-to-nozzle.

### R4 — final visual pass

Twenty-four isolated Unity plates were recaptured: Gale and Forge × Light, Medium, and Heavy ×
flight back, flight three-quarter, airbrake, and stowed back. Light and Medium retain four physical
wings; Heavy retains two. Top wings clear helmets and shoulders; stowed wings close down the back;
no nozzle, emitter, or ribbon source is fabricated away from physical hardware.

## Final gates

| Gate | Result |
|---|---|
| Exact accepted geometry | PASS — copied from the V2 motion-proof objects, not redrawn |
| LOD0 silhouette | PASS — no decimation; `lod0_decimation=forbidden` |
| Physical topology | PASS — Light 4, Medium 4, Heavy 2 |
| Wake causality | PASS — one emitter and main ribbon per physical nozzle |
| Shared particle grammar | PASS — no class- or team-specific particle technique |
| Stow | PASS — short telescope + spar roll + sweep; no arbitrary disappearing pieces |
| Helmet/shoulder clearance | PASS in all 24 isolated plates |
| Class read | PASS — needle X / armored X / broad two-wing threat |
| Team read | PASS — material treatment only; geometry is identical |
| Class color rhythm | PASS — restrained cyan / amber / violet class bias and accent |
| Active LOD0 budget | PASS — Light 9,320; Medium 9,480; Heavy 5,296 triangles including actuators |
| Focused EditMode | PASS — 41/41 |
| Wake PlayMode | PASS — 3/3 |
| StartupMenu Play Mode | PASS — entered/exited with zero Console errors or warnings |

The imported LOD1/LOD2 currently preserve the exact accepted silhouette. Any later reduction is a
separate optimization change and must be reviewed at gameplay distance; it may never touch LOD0.

## Review evidence

Unity output: `Artifacts/jet-hardware-v3/unity-review/`

Capture command: `Let Gravity Wait/Frame Flight/Capture Approved V3 Hardware Review`

Final design-principle review: **PASS**.

Final cool-factor review: **PASS**.
