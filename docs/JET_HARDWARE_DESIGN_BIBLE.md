# LET GRAVITY WAIT — Jet Hardware Design Bible

**Status:** V2 design lock promoted intact through the approved V3 production library

**Date:** 2026-08-24

**Scope:** the visible propulsion hardware mounted to Light, Medium, and Heavy Rider Frames.
This document does not change movement physics, gameplay collision, the 4/4/2 Wake contract,
or faction geometry.

![Jet hardware family concept V1](images/jet_hardware_family_concept_v1.png)

![Jet hardware family Blender silhouette greybox V1](images/jet_hardware_family_greybox_v1.png)

![Jet hardware real-armor stow and half-open fit study V1](images/jet_hardware_armor_fit_stow_half_v1.png)

![Jet hardware V2 approved-armor fit board](images/jet_hardware_armor_fit_stow_half_v2.png)

![Jet hardware V2 seven-state motion proof](images/jet_hardware_motion_states_v2.png)

![Jet hardware V2 32-Rider bowl teaser](images/jet_hardware_formation_teaser_v2.png)

The concept plate establishes surface language; the Blender plate is deliberately simple and
tests only mount, count, negative space, class width, and gameplay-scale silhouette. Circular
greybox nozzle faces are placeholders for the recessed throats described below.

The V1 real-armor fit plate is the first kinematic measurement drawing, not a production model. It
uses the approved Light, Medium, and Heavy source geometry and shows the same mechanism in Stowed
and Half-open states. Its simple shell surfaces exist to prove mount, load path, retraction, roll,
sweep, and emitter ownership before any final hardware is authored.

V2 is the accepted design lock. It replaces the monolithic spine and open root rings, gives every
class a proprietary split-shell silhouette, proves seven articulated intent states, and validates
the third-person 32-Rider bowl composition. The full red-team evidence and iteration history are in
`JET_HARDWARE_ADVERSARIAL_REVIEW_V2.md`.

The first production substitution was withdrawn: it rebuilt the accepted design as unrelated
primitive slabs and decimated LOD0. The production integration now copies geometry directly from
`JetHardware_MotionProof_v2.blend` into the neutral `JetHardwareV3` FBX family behind the explicit
`UseApprovedJetHardwareV3` forge seam. The failure record remains in
`JET_HARDWARE_ADVERSARIAL_REVIEW_V3.md`; the corrected Unity fit, coordinate contract, emitter
ownership, all-six-armor review, tests, and Play Mode evidence are recorded in
`JET_HARDWARE_ADVERSARIAL_REVIEW_V4.md`.

## Armor source authority

Jet-hardware fit work must use the approved character family assets, not whichever renderer happens
to be present under a canonical runtime prefab during an in-progress armor integration.

| Frame | Fit authority |
|---|---|
| Light / Kite | `Assets/Meshes/Character/Approved/Light/SK_Kite_Light_Gale_v1.fbx` |
| Medium / Roamer | `Assets/Meshes/Character/Approved/Medium/SK_Roamer_Medium_v1.fbx` |
| Heavy / Breaker | `Assets/Meshes/Character/Approved/Heavy/SK_Breaker_Heavy_v1.fbx` |

The Gale and Forge Light FBXs share geometry; the Gale file is the neutral fit source. The Light
full-body mesh is misleadingly named `LFM_V3_DonorHead_LOD0`, so name alone is not sufficient
evidence: Unity bounds, vertex count, the approved prefab, and rendered silhouette must all agree.
The older `SK_Kite_Roamer80_SurfaceAuthoredV11.fbx` / Hunter assembly is not approved Light fit
authority and must not be used for jet-hardware clearance.

## Design decision

Keep the current procedural rig's good mechanical anatomy—scapular chassis, recessed sockets,
paired actuators, structural stages, dark nozzle cavities, and deterministic pivots—but stop using
long hanging rails as the primary silhouette.

The new family is made from **articulated lifting surfaces with a nozzle at the trailing end**:

- Light: four thin blade-turbines;
- Medium: four balanced delta foils;
- Heavy: two broad armored macro-wings.

In repose the surfaces close into the armor's back planes. In motion they open into the Rider's
vector. This preserves physical causality while giving the three classes genuinely different reads.

## Hardware constitution

1. Light and Medium have exactly four physical wing/nozzle assemblies. Heavy has exactly two.
2. Every main Wake originates from the nozzle of one of those assemblies.
3. No additional decorative thruster may imply propulsion without owning a real emitter.
4. The mount lives in the scapular armor and transfers load toward the spine; it is not a box
   strapped over the back.
5. Deployment must change the gameplay-camera silhouette, not merely expose small internal parts.
6. Team identity is material and light treatment. Gale and Forge share geometry.
7. The mechanism may animate presentation transforms only. Player movement, hitboxes, networking,
   energy, and collision remain unchanged.
8. All production geometry is forge-owned and reproducible. Hand-edited prefab geometry is not
   authoritative.

## Existing rig audit

The canonical Player prefab was inspected through Unity MCP on 2026-08-24.

| Frame | Physical emitters | Renderers | Active triangles | Current local bounds | Main problem |
|---|---:|---:|---:|---:|---|
| Light | 4 | 150 | 11,416 | 0.329 × 0.810 × 0.128 m | Tall turbine rails; weak class separation from Medium |
| Medium | 4 | 118 | 11,400 | 0.341 × 0.820 × 0.105 m | Nearly the same envelope and cost as Light |
| Heavy | 2 | 70 | 4,264 | 0.384 × 0.692 × 0.132 m | Shorter and cheaper when it should own the strongest mass read |

The current implementation already contains:

- tier-scaled scapular fairings and armor insets;
- three transverse bridges and a segmented power spine;
- recessed pivot cups and rotating collars;
- two visible actuator lines per pivot;
- telescoping receiver/stage construction;
- recessed dark nozzle cavities with independent emitters;
- posture, counter-vector, sweep, landing, and deployment presentation seams.

These are the foundation. The redesign targets proportion, silhouette, surface hierarchy, and the
relationship between stowed and deployed mass—not a wholesale replacement of working rig logic.

## Shared mechanical anatomy

Every wing is built from the same six-part sentence, scaled and proportioned by class:

1. **Scapular keel** — a paired structural chassis nested into the armor back plates.
2. **Recessed rotary socket** — a dark cup with an armor collar; the joint appears to live inside
   the torso rather than floating behind it.
3. **Actuator fork** — two short pistons forming a visible load triangle between keel and wing.
4. **Wing spar** — the load-bearing core, widest near the socket and tapered toward the nozzle.
5. **Thermal shell** — an outer armor surface over a darker inner heat shield with deliberate
   negative space between them.
6. **Nozzle throat** — one deep cavity at the trailing end, mechanically aligned with the wing spar
   and containing the authoritative `JetEmitter_*` transform.

The energy seam follows the spar and terminates around the nozzle throat. It describes power flow;
it does not decorate every panel edge.

## Class body plans

### Light / Kite — blade turbine

**Read:** quick, elastic, hunting.

- Four narrow lifting surfaces arranged as upper and lower pairs.
- Upper pair opens outward and slightly upward, forming a predatory shallow V.
- Lower pair opens outward and down but stops above the upper thigh; nothing dangles below the hips.
- The wing body is thin in profile with a strong swept leading edge and visible open negative space.
- A compact turbine/throat is buried at each tip instead of a long nozzle tube.
- The actuator triangle stays exposed and fine, with the least armor coverage of the family.

Target deployed envelope: approximately **0.46–0.52 m wide × 0.48–0.56 m high** at the jetpack
root before armor scaling. Stowed wings overlap the scapular planes like four closed knife blades.

### Medium / Roamer — delta foil

**Read:** iconic, balanced, capable.

- Four moderate delta surfaces form the clearest X/diamond composition in the family.
- Upper and lower pairs carry similar visual weight; the negative space at the center remains open.
- The wing spar and thermal shell are equally legible, making Medium the reference construction.
- The nozzle cavity is broader than Light and clearly inset inside the trailing third of each foil.
- Deployment is neither maximally spread nor compressed; this is the neutral heroic silhouette.

Target deployed envelope: approximately **0.50–0.58 m wide × 0.50–0.58 m high**. Stowed foils tile
into two clean vertical back planes without resembling four independent sticks.

### Heavy / Breaker — macro wing

**Read:** load-bearing, compressed, frightening.

- Exactly two large wings, left and right, mounted high on the scapular chassis.
- Each wing is a broad armored shoulder-to-waist mass with one very deep nozzle throat.
- The inside edge exposes the actuator fork and torque collar; the outside edge carries a continuous
  armor plane with two or three large panels, never dense kitbash.
- The two wings open less dramatically than Light but displace much more visual mass.
- Heavy should appear to push the air aside. Its nozzles are the largest and darkest in the family.

Target deployed envelope: approximately **0.62–0.72 m wide × 0.44–0.52 m high**. Stowed macro-wings
close like armored shoulder blades and remain above the pelvis.

## Motion grammar

The same states are shared across classes, with different timing and amplitude.

| State | Hardware behavior |
|---|---|
| Stowed | Surfaces tile into the armor; nozzle throats face down and slightly inward |
| Wake | Lower pair leads on four-wing rigs; upper pair follows 60–80 ms later; Heavy opens together with visible actuator load |
| Fly | Wings form the class's canonical silhouette and counter-vector around their real sockets |
| Turn | Outside wings open and carry load; inside wings compress toward the spine |
| Brake / airbrake | Surfaces increase projected area without pointing nozzles forward unnaturally |
| Dive | Wings narrow and align with travel, preserving a sharp back silhouette |
| Drift / low pass | Inboard hardware rides closer to the active surface; nozzle response follows existing contact samples |
| Landing | Actuators compress, overshoot once, and settle; armor shells do not accordion |

Light uses the largest angular excursions and quickest stagger. Medium is the timing reference.
Heavy moves fewer degrees with visibly greater inertia and a slower terminal settle.

### Stow kinematics

Stow is a three-axis mechanical sentence, not a visibility toggle:

1. **Retract** — the spar and nozzle carriage shorten toward the rotary socket. The fit-study target
   is roughly 25–30% travel in Light and Medium and 15–25% in Heavy.
2. **Roll** — the lifting surface rotates around its spar toward edge-on. Light rolls the furthest,
   Medium rolls enough to form two tiled stacks, and Heavy preserves more broadside armor mass.
3. **Sweep** — the shortened, rolled surface closes toward the spine and nests into the scapular
   keel. No nozzle detaches from its owning surface and no emitter remains floating in space.

The reverse sequence begins deployment. Half-open is the legibility gate: socket, paired actuator
fork, spar, shell, nozzle throat, and authoritative emitter must already read as one load path before
the wing reaches its iconic flight silhouette.

Accepted V2 fit and motion findings:

- Light's four blade-turbines can tile inside the approved Kite shoulder width without crossing the
  helmet, pelvis, or arm silhouettes.
- Medium can form two vertical two-foil stacks, but its central spine must remain segmented so the
  result does not read as a rectangular backpack.
- Heavy's two macro-wings clear the approved Breaker pelvis while retaining visible broadside mass;
  they must never collapse into four-wing-style sticks.
- Thirty sampled animation frames across Stowed, Wake, Fly, Turn, Brake, Dive, and Landing report
  zero body intersections after correcting Medium's first Dive pose. Deformed shoulder animation,
  weapon poses, camera clearance, and final production geometry remain production gates.

The first real-armor Medium stow test proved that copying Light's deep edge-roll clips the approved
Roamer side shells. The accepted fit-study correction uses an 18-degree shallow roll for Medium's
upper pair and preserves deep roll on the lower pair. A post-correction BVH scan reports zero
wing-shell/body intersections across all displayed Light, Medium, and Heavy states. See
`JET_HARDWARE_ADVERSARIAL_REVIEW_V1.md` for the failed first review and
`JET_HARDWARE_ADVERSARIAL_REVIEW_V2.md` for the accepted correction loop.

## V2 design-lock evidence

| Frame | Physical emitters | Review triangles | Static intersections | Motion-sweep intersections |
|---|---:|---:|---:|---:|
| Light | 4 | 2,440 | 0 | 0 |
| Medium | 4 | 2,472 | 0 | 0 |
| Heavy | 2 | 1,344 | 0 | 0 |

The teaser proof uses 16 Light, 10 Medium, and 6 Heavy Riders: 32 bodies and exactly 116 wakes from
116 physical emitters. All wakes share one material and one curve grammar. No class or team has a
different particle system.

## Surface and detail hierarchy

Read order at third-person distance:

1. wing silhouette;
2. dark nozzle throat;
3. socket and actuator triangle;
4. one energy seam;
5. two or three large shell panels;
6. fasteners and service detail only in close review.

No detail is allowed to weaken the first three reads. Chamfers and hard normals provide highlight
lines; they are not substituted with rows of floating primitive bolts.

## Unity and Blender contract

- Blender owns authored wing-body, thermal-shell, spar, collar, and nozzle-cavity meshes.
- Unity `PrefabForge` owns hierarchy, materials, team renderers, pivots, actuators, particles,
  `JetEmitter_*` transforms, ribbons, and deterministic prefab regeneration.
- Mesh origins sit at the rotary socket. Local forward/down axes must match the existing pivot
  contract so no runtime correction objects are introduced.
- The authoritative emitter remains a child of its physical wing deployment transform.
- Imported meshes must not contain lights, cameras, animation controllers, duplicate materials,
  hidden donor geometry, or gameplay colliders.
- One neutral hardware mesh set per class serves both factions.

## Production sequence

1. ~~Build silhouette-only Blender greyboxes for deployed and stowed Light, Medium, and Heavy.~~
2. ~~Review rear orthographic, rear three-quarter, gameplay camera, and 32-Rider formation views.~~
3. ~~Lock mount points, deployment clearance, silhouette, and exact emitter positions.~~
4. ~~Author production socket, actuator, spar, split thermal-shell, and nozzle construction inside
   the accepted V2 silhouettes and triangle envelopes.~~
5. ~~UV and material-zone pass.~~ Production armor zones use the host class model's masked armor
   shader and PBR response contract. Hardware-safe box UVs drive derived tileable albedo/paint
   ownership maps plus authored normal, packed roughness/metal/AO, emissive, and armor-control
   maps; mechanical, dark, and signal zones remain independently owned. Direct character-atlas
   sampling is forbidden because it stretches torso and limb islands across the wings.
6. ~~Import through Unity MCP into an isolated review path and wire through `PrefabForge` behind an
   explicit hardware-version seam.~~
7. ~~Re-forge Player, verify all six armor presentations, and validate postures in Edit Mode and
   Play Mode.~~
8. ~~Replace the procedural visual meshes only after the authored version passes every gate.~~ The
   procedural construction remains on the false side of the version seam as a deterministic
   rollback path, but the production Player binds the approved V3 promotion of V2 geometry.

## Acceptance gates

- Exact 4/4/2 physical topology and one emitter per wing.
- Class is identifiable from a black silhouette at gameplay camera distance.
- Stowed hardware belongs to the armor and clears head, shoulders, arms, weapons, and pelvis.
- Deployed hardware creates a materially different silhouette for all three classes.
- No wing intersects the body across the full current posture and counter-vector envelope.
- Rider, team markings, Key cue, weapons, projectiles, and Wake head remain readable.
- Gale and Forge use identical geometry and distinct material treatment.
- The 32-Rider teaser reads as one mechanical family with class rhythm.
- Active triangle, renderer, and draw-call budgets improve or have an explicitly accepted reason
  to grow.
- Forge, domain reload, scene reload, and Play Mode preserve all bindings.

## Rejected direction

The previous donor-shell rebuild is not a source library and must not be resurrected. It produced
unrelated kitbashed surfaces, hid the load path, and treated silhouette noise as authored detail.
Its removed files remain recoverable outside the project solely for forensic comparison.

## V5 formed-hardware refinement

The approved mechanism remains authoritative, but its armor skins receive a production forming
pass before FBX export:

- base shells taper around their own component centers, crown across the scapula, roll forward at
  the ribs, and narrow toward the lumbar plane;
- wing armor receives root/tip taper, restrained mid-span shoulder, compound camber, and progressive
  washout around its own axis;
- sockets, actuator forks, spars, nozzle housings, pivots, emitter transforms, and signal keys are
  never deformed by the forming pass;
- Heavy mounts 0.14 m higher as one complete mechanism. Its two macro-wings remain attached to the
  same pivots and clear the helmet and pauldrons in thrust, airbrake, and stow;
- Light and Medium retain four physical wing sources; Heavy retains two. No decorative ribbon or
  floating emitter is introduced.

Surface ownership follows the same rule as geometry ownership: the hardware is armor, not a chrome
prop. Light inherits the Tactical armor response, Medium the Hunter response, and Heavy the
Exterminator response. The tileable substrate biases are cool graphite, burnished ochre, and
plum-copper respectively; faction paint remains a material-property treatment over identical team
geometry. All classes and teams continue to share one particle-technique grammar.

The V5 adversarial record is `JET_HARDWARE_ADVERSARIAL_REVIEW_V5.md`.
