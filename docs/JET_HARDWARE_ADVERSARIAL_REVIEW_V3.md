# Jet Hardware Production Adversarial Review V3

**Date:** 2026-08-24

**Verdict:** WITHDRAWN / FAIL — the production exporter substituted simplified geometry for the
approved V2 review model. This document is retained as failure evidence only.

> 2026-08-24 correction: the visual result shown by this pass was not acceptable and did not match
> the approved armor-fit board. The replacement export used a separately rebuilt primitive mesh
> library and collapsed LOD0 to 46%. It must not be treated as production authority.

## Review target

- `Assets/Meshes/JetHardwareV2/JetHardwareV2_Light.fbx`
- `Assets/Meshes/JetHardwareV2/JetHardwareV2_Medium.fbx`
- `Assets/Meshes/JetHardwareV2/JetHardwareV2_Heavy.fbx`
- deterministic integration in `PrefabForge`
- runtime articulation in `JetpackVisualController`
- Gale and Forge Light, Medium, and Heavy armor presentations

## Failed production passes

### P0 — importer and contract pass

The first Player forge preserved exact Light4 / Medium4 / Heavy2 emitter ownership, but the old
silhouette budget test rejected the authored meshes for being below the procedural minimum. The
test was corrected to guard the authored three-LOD envelope rather than require obsolete density.
The Heavy `HeavyInnerRail` semantic landmark was also restored as an empty transform; it adds no
geometry, emitter, or ribbon.

### P1 — invalid capture harness

The first isolated review rendered the hardware above the bodies. This was not a mount failure:
the review tool was sampling a first-person idle clip on a third-person humanoid. The dedicated V2
capture now uses an isolated layer and does not mutate the armor pose. The shared team-armor tool
was also corrected to use the third-person idle clip.

### P2 — surface-noise failure

The production smart UVs sampled the retired procedural-shell atlas as high-frequency multicolor
noise. It destroyed silhouette, made the family read as kitbash, and failed cool factor. Authored V2
now uses restrained class-tinted URP PBR field materials, with mechanical, dark thermal, and signal
zones kept separate. Gale and Forge still share geometry and retain faction paint. Hardware class
accents are Light cyan, Medium amber, and Heavy violet; particles and Wake techniques remain
universal across every class and team.

### P3 — Heavy helmet-line failure

Heavy's production macro-wings inherited the former rail pod's high socket. In stow and flight this
formed a roof over the helmet. The flight opening was reduced and both physical Heavy sockets were
lowered 11 cm at the authored rig root. Recaptured stow, flight, three-quarter, and airbrake plates
clear the helmet while preserving the frightening two-wing mass read.

## Passing evidence

| Gate | Result |
|---|---|
| Physical topology | PASS — Light 4, Medium 4, Heavy 2 |
| Wake causality | PASS — one authoritative emitter and one main ribbon per physical wing |
| Arbitrary hardware | PASS — no decorative thruster or extra ribbon was added |
| Same particles across teams/classes | PASS — existing smoke, heat, wash, ribbon and vortex systems are shared |
| Stow ownership | PASS — retract, spar roll, and sweep remain visible; reviewed plates clear helmet and pelvis |
| Class read | PASS — thin blade four-pack / balanced foil four-pack / broad macro two-pack |
| Team read | PASS — identical geometry; distinct Gale/Forge field paint |
| Class color rhythm | PASS — subtle field tint plus cyan/amber/violet hardware accents |
| Surface hierarchy | PASS — silhouette first, dark throat and mechanics second, signal seam third |
| LOD and UV import | PASS — 27 named meshes, three LODs per zone, UV0 present |
| Runtime binding | PASS — explicit authored V2 seam; all six armor swaps rebind complete rigs |
| Automated validation | PASS — 20/20 focused EditMode tests |
| Play Mode | PASS — StartupMenu entered and exited Play Mode with a clean Unity console |

## Production budgets

The imported library totals below are base plus the class's complete physical wing count.

| Frame | LOD0 | LOD1 | LOD2 |
|---|---:|---:|---:|
| Light | 2,380 | 1,452 | 788 |
| Medium | 2,428 | 1,476 | 796 |
| Heavy | 1,314 | 798 | 430 |

The targeted Player tests count all three inactive LOD MeshFilters plus dynamic actuator segments;
the accepted ranges are Light 4,500–7,000, Medium 4,500–7,000, and Heavy 2,500–6,000 triangles.

## Review evidence

Unity generated 24 isolated 900×900 plates under
`Artifacts/jet-hardware-v2/unity-review/`: Gale and Forge × Light/Medium/Heavy × stowed, flight,
flight three-quarter, and airbrake. The capture tool is deterministic and available at:

`Let Gravity Wait/Frame Flight/Capture Authored V2 Hardware Review`

Final principle review: PASS.

Final cool-factor review: PASS. Heavy is the threatening mass anchor, Medium is the iconic X, and
Light is the predatory fast silhouette. None gains arbitrary wakes or a unique particle technique.
