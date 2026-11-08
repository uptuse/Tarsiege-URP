# LET GRAVITY WAIT — Jet Hardware Adversarial Review V2

**Date:** 2026-08-24  
**Review target:** V2 silhouette, articulated motion, and 32-Rider bowl teaser  
**Decision:** **PASS — lock the design language and advance to production topology**  
**Boundary:** this is a preproduction design pass, not approval of a Unity production asset.

![V2 approved-armor fit board](images/jet_hardware_armor_fit_stow_half_v2.png)

![V2 color-independent silhouette test](images/jet_hardware_armor_fit_silhouette_v2.png)

![V2 seven-state motion proof](images/jet_hardware_motion_states_v2.png)

State order in the contact sheet is Stowed, Wake, Fly, Turn, Brake, Dive, and Landing.

![V2 32-Rider bowl teaser](images/jet_hardware_formation_teaser_v2.png)

## What changed from V1

- The uninterrupted black backpack spine became three separated load vertebrae with visible
  transverse transfer into the scapular keels.
- Open torque rings were removed. Roots are capped and keyed; only trailing nozzle throats remain
  deep black cavities.
- Light now uses unequal swept split-switchblades, Medium uses broader contained split-deltas, and
  Heavy uses two broad plated elytra.
- Long glowing outlines became one short signal key per wing plus two sparse chassis pulse keys.
- Class finishes moved toward dark blue steel, indigo graphite / oxide copper, and dark oxblood /
  muted brass. These are class review finishes, not faction geometry or faction particle systems.
- Seven real pivot states were keyed on the approved bodies.
- The teaser proof uses one shared wake material and curve grammar for every Rider. Variation is
  limited to phase, length, bank, depth, and physically required 4/4/2 emitter count.

## Iteration log

The V2 pass was not awarded on the first attractive render.

1. **Static fit correction:** V1 Medium upper wings produced 78 and 76 triangle-overlap pairs.
   The accepted shallow upper-pair stow roll reduced every displayed static state to zero.
2. **Motion red team:** the first V2 articulated sweep found Medium plate intersections at Dive
   frames 60 and 61: four intersecting-part samples and 36 triangle-overlap pairs. Medium's broad
   deltas now use a 38-degree dive roll; the repeated sweep is zero.
3. **Formation red team A:** the first teaser omitted the player from frame and made 116 equal-bright
   wakes the subject. Verdict: luminous spaghetti, fail.
4. **Formation red team B:** wake restraint passed, but the player still fell below camera. Verdict:
   no third-person hierarchy, fail.
5. **Formation red team C:** the final low third-person camera restores the stowed player as the
   foreground hero, keeps the swarm as one descending threat, and subordinates wake lines to vector.

## Measured evidence

### Topology and source ownership

| Frame | Physical wings | Physical emitters | Approved source |
|---|---:|---:|---|
| Light | 4 | 4 | `Assets/Meshes/Character/Approved/Light/SK_Kite_Light_Gale_v1.fbx` |
| Medium | 4 | 4 | `Assets/Meshes/Character/Approved/Medium/SK_Roamer_Medium_v1.fbx` |
| Heavy | 2 | 2 | `Assets/Meshes/Character/Approved/Heavy/SK_Breaker_Heavy_v1.fbx` |

Every `JetEmitter_*` is a child of its owning articulated wing pivot. The teaser contains 32 Rider
instances and 116 shared wake curves, exactly matching its 16 Light / 10 Medium / 6 Heavy mix:
`16×4 + 10×4 + 6×2 = 116`.

### Clearance

| Proof | Light | Medium | Heavy |
|---|---:|---:|---:|
| Static Stowed moving-part intersections | 0 | 0 | 0 |
| Static Half-open moving-part intersections | 0 | 0 | 0 |
| Articulated sweep samples | 30 frames | 30 frames | 30 frames |
| Moving parts sampled per frame | 24 | 24 | 12 |
| Final articulated intersection samples | 0 | 0 | 0 |
| Final triangle-overlap pairs | 0 | 0 | 0 |

The articulated scan covers approved bind-pose body clearance through interpolated Stowed, Wake,
Fly, Turn, Brake, Dive, and Landing motion. Weapon poses, deformed shoulder animation, gameplay
colliders, and final production meshes remain Unity production gates; this review does not pretend
otherwise.

### Geometry envelope

| Frame | V2 greybox triangles | V1 active procedural triangles | Reduction |
|---|---:|---:|---:|
| Light | 2,440 | 11,416 | 78.6% |
| Medium | 2,472 | 11,400 | 78.3% |
| Heavy | 1,344 | 4,264 | 68.5% |

The V2 review geometry is intentionally separated into 62 / 62 / 36 mesh parts so every load
component can be inspected and collision-scanned. Those are not acceptable production renderer
counts. Production authoring must weld static shell groups, preserve only genuine moving pivots,
add LODs and UVs, and stay within the proven triangle envelope.

### Unity boundary check

The final Unity MCP preflight reports compilation settled, no Console errors, no step-table drift,
and `Assets/Scenes/Presentation/StartupMenu.unity` clean. No Unity asset, prefab, material, scene, or
project setting was changed during design lock. The Blender hardware therefore remains isolated
until the reviewed production-import step.

## Principle-by-principle red team

| # | Principle | Verdict | Evidence and remaining production condition |
|---:|---|---|---|
| 1 | Movement anatomy, not backpack | **Pass** | Three load vertebrae, transverse forks, paired scapular keels, and recessed roots read as back anatomy. No central battery monolith remains. |
| 2 | Every effect has a physical source | **Pass** | Exact 4/4/2 wing ownership, exact matching emitter count, capped non-nozzle roots, and 116 formation wakes from 116 real emitters. |
| 3 | Silhouette identifies class | **Pass** | Color-independent test separates Light's long upper switchblades, Medium's contained diamond, and Heavy's two massive elytra. |
| 4 | Visible load and structure | **Pass** | Root, keyed hinge, spar, split thermal shell, and trailing throat form one readable sentence. Half-open exposes the load path; Stowed suppresses it. |
| 5 | Motion reveals intent | **Pass** | Keyed Turn loads the outside bank, Brake expands projected area, Dive narrows the vector, and Landing settles lower surfaces. The states do not merely toggle visibility. |
| 6 | One family, three body plans | **Pass** | Shared vertebra / keel / hinge / spar / split-shell / throat anatomy survives distinct 4/4/2 bodies. |
| 7 | Deployment is meaningful | **Pass** | Projected area and negative space change materially from Stowed through Fly; class reads become stronger rather than noisier. |
| 8 | Restraint | **Pass** | Non-emissive roots, short signal keys, quiet shell planes, dark throats, and the reduced teaser wake exposure restore hierarchy. |
| 9 | Rider remains the hero | **Pass** | The teaser's stowed third-person Light dominates the foreground; the hardware supports its back silhouette. Heavy hardware remains below the helmet / shoulder crown. |
| 10 | Beautiful alone, frightening in formation | **Pass** | Solo boards retain finish and mechanism; the irregular 32-Rider funnel reads as depth, mass, and predatory vector rather than a symmetric parade. |
| 11 | Team identity is finish, not geometry | **Pass** | Geometry is class-only and neutral across factions. The formation uses one shared wake technique; no class or team receives different particles. |
| 12 | Production constraints are real | **Pass for design lock** | Triangle envelopes, exact sources, deterministic builders, collision evidence, and Unity boundaries are explicit. Renderer consolidation, LODs, UVs, weapon clearance, forge wiring, and Play Mode are mandatory production gates. |

## Cool-factor adversarial review

### Unsympathetic read

- **Light — 8.6 / 10:** the upper switchblades finally feel tense and predatory. The lower pair stays
  secondary, keeping it from collapsing into a generic perfect X.
- **Medium — 8.5 / 10:** the compact nested diamond is the clearest heroic body plan. It no longer
  needs purple/orange saturation to differentiate it.
- **Heavy — 9.1 / 10:** two broad guillotine / elytron masses are immediately frightening. Removing
  root rings gives the two real throats total authority.
- **32-Rider teaser — 9.0 / 10:** the player is small but dominant, the swarm is readable as one
  event, and phase/depth variation prevents ceremony. The shot feels like an encounter, not a lineup.

### Why this earns a pass

The design is now recognizable without color, mechanically causal without explanatory labels,
class-specific without changing the particle system, and restrained enough to scale to 32 Riders.
Most importantly, the three bodies make different promises: Light cuts, Medium vectors, Heavy
displaces. That is a proprietary gameplay silhouette system rather than three sizes of jetpack.

## Production authorization and stop conditions

Advance to authored production topology and isolated Unity review import. Stop and return to design
if any production pass:

- breaks exact 4/4/2 emitter ownership;
- adds arbitrary ribbons, decorative nozzles, or class/team-specific particle grammars;
- changes the accepted outer silhouettes or turns the vertebrae back into a backpack box;
- exceeds the V2 triangle envelope without a reviewed reason;
- fails deformed armor, weapon, camera, forge, scene-reload, or Play Mode validation.
