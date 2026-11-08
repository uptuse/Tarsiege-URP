# Medium Armor Torso Rework Plan

Status: **Provisional — awaiting adversarial review**  
Scope: **Medium — Roamer torso set only**  
Production edits authorized: **No; references and plan only until review passes**

## 1. Outcome

Rebuild the Medium — Roamer torso so it reads as an authored hard-surface armor design rather than a smooth vendor base. The new torso should approach Heavy — Breaker's form complexity while preserving Medium's narrower, more mobile silhouette and its existing head, limbs, pelvis, scale, rig, team-material behavior, and gameplay identity.

This phase changes only the torso set:

- neck seal and restrained collar;
- front pectoral/chest shells;
- sternum keystone;
- side/rib armor and exposed flex channels;
- articulated abdomen;
- rear scapular shells and central spine rail.

Shoulders, arms, hands, belt, pelvis, legs, helmet, wings/jetpack, gameplay data, animations, and other armor tiers are out of scope.

## 2. Evidence and baseline

The production tier mapping in `CharacterForge.BodyTiers` currently resolves to:

- Light: `Assets/Meshes/Character/SK_Kite_Roamer80_SurfaceAuthoredV11.fbx`;
- Medium: untouched vendor `Assets/FaxLab3D/SciFiRobotCharactersPack/Models/SK_Tactical.fbx`;
- Heavy: vendor `SK_Exterminator.fbx` rendered at `1.18` scale.

Unity inspection of the production meshes found:

| Tier | LOD0 vertices | LOD0 triangles | Visual diagnosis |
| --- | ---: | ---: | --- |
| Medium | 10,396 | 15,352 | Broad smooth shells, weak plate hierarchy, especially front/back torso |
| Heavy | 12,904 | 19,448 | Strong silhouette breakup, overlapping masses, clear inset mechanics |

Medium already spends about 79% of Heavy's LOD0 triangle count, so raw density is not the solution. The rework must redirect geometry toward readable primary and secondary forms: thickness, overlap, depth changes, seam channels, and purposeful negative space.

Reference images:

- `Artifacts/concepts/medium-armor-torso-v1/00_current_armor_tiers_baseline.png`
- `Artifacts/concepts/medium-armor-torso-v1/01_torso_turnaround_provisional.png`
- `Artifacts/concepts/medium-armor-torso-v1/02_torso_construction_provisional.png`

The generated references are design targets, not geometry truth. Perspective inconsistencies, impossible seams, or invented anatomy must be rejected during modeling rather than copied.

## 3. Design contract

### 3.1 Tier identity

The result must read in this order:

1. Medium/mobile tactical armor;
2. part of the same armor family as Light and Heavy;
3. more authored and mechanically credible than the current Medium;
4. never a scaled-down Heavy.

The design complexity target is roughly 70% of Heavy's visible form layering, not 70% of its bulk.

### 3.2 Form hierarchy

At long range, the torso must read as five primary masses:

1. collar ring;
2. paired pectoral shells;
3. compact sternum keystone;
4. articulated abdominal column;
5. paired rear scapular shells around a narrow spine rail.

At medium range, the viewer should see plate overlap, graphite rib channels, controlled bevels, and a clear transition from rigid chest to flexible waist.

At close range, tertiary details may include fastener recesses, service seams, or shallow vents, but they must support the large forms. Random greebles are prohibited.

### 3.3 Medium-specific language

- Use faceted trapezoid and restrained chevron shapes derived from the existing Medium visor and chest opening.
- Keep bilateral structural symmetry for this body-part pass.
- Use graphite gaps to separate mint protective shells.
- Preserve a visible, flexible waist rather than extending a rigid cuirass to the belt.
- Keep the neck/collar lower than the Heavy cowl.
- Keep chest width and depth within approximately 5% of the current Medium silhouette.

### 3.4 Construction dimensions

These are starting constraints, adjusted only when deformation evidence requires it:

- visible plate thickness: approximately 6–12 mm at character scale;
- primary seam/gap width: approximately 10–18 mm;
- tertiary seam width: no smaller than approximately 5–7 mm;
- shell offset above the source body: approximately 5–10 mm;
- bevels must remain visible at normal third-person camera distance without looking inflated;
- no rigid plate may bridge the armpit, shoulder rotation crease, or lower waist flexion line.

## 4. Asset and rollback strategy

The vendor FBX is immutable. Work will happen in new derivative assets.

Planned files:

- Blender workfile: `Tools/blender/generated/medium/SK_Tactical_MediumTorsoV1.blend`
- Unity review candidate: `Assets/Meshes/Character/Candidates/SK_Tactical_MediumTorsoV1.fbx`
- Approved production derivative, only after final approval: `Assets/Meshes/Character/SK_Tactical_MediumTorsoV1.fbx`

`CharacterForge.BodyTiers` will continue pointing at the vendor Tactical mesh during modeling and review preparation. The Medium `FbxOverride` changes only after the candidate passes geometry, deformation, materials, LOD, and in-game comparison gates.

Rollback is a one-line source-routing reversal to the current `null` Medium override, with the untouched vendor asset still present. No vendor assets or GUIDs will be overwritten.

## 5. Execution plan

### Gate 0 — Adversarial design review

Before geometry work:

1. Compare both reference sheets against current Light, Medium, and Heavy from front, three-quarter, side, and back.
2. Attack the proposal using the checklist in section 8.
3. Record every accepted change as a revision to this plan and the prompt/reference set.
4. Freeze only the primary masses and scope boundary. Tertiary detail remains provisional.

Pass condition: agreement that the torso is recognizably Medium, improves the weak areas, does not steal Heavy's mass language, and can articulate.

### Stage 1 — Isolated Blender workfile

Use the secondary Blender MCP instance so the active Light work remains untouched.

1. Import `SK_Tactical.fbx` into a new unsaved scene.
2. Save immediately as the derivative workfile.
3. Preserve the imported armature, object transforms, scale, bind poses, bone names, LOD object names, and export orientation.
4. Duplicate `Tactical_LOD0` as a locked hidden comparison mesh named `MEDIUM_BASE_LOCKED`.
5. Place Light and Heavy reference meshes in non-exporting collections for silhouette comparison only.
6. Create fixed front, side, back, and three-quarter review cameras using consistent orthographic framing.
7. Establish collections: `SOURCE_LOCKED`, `TORSO_WORK`, `REFERENCE_ONLY`, `EXPORT_LOD0`, `EXPORT_LOD1`, and `EXPORT_LOD2`.

Pass condition: saving and re-opening the workfile produces no transform, rig, or scale drift, and a round-trip test export matches the current Medium before any design edits.

### Stage 2 — Scope mask and clearance envelope

1. Duplicate only the source torso surface required to support new armor.
2. Define immutable cut boundaries below the collar, around both shoulder sockets/armpits, and above the belt/pelvis.
3. Mark all arm, shoulder-cap, helmet, belt, pelvis, and leg vertices as protected.
4. Build simple clearance envelopes for neck rotation, clavicle lift, upper-arm swing, chest twist, and waist bend.
5. Capture baseline deformation poses before plates are added.

Pass condition: the torso work can be hidden to reveal a completely untouched current Medium underneath; protected body regions have zero vertex or weight changes.

### Stage 3 — Primary-form blockout

Model only large masses using non-destructive modifiers where practical:

- Mirror for bilateral construction;
- Shrinkwrap or surface snapping for body conformity;
- Solidify for controlled thickness;
- Bevel for readable edges;
- Weighted normals or equivalent normal cleanup for hard-surface shading.

Build in this order:

1. low collar/neck seal;
2. left/right pectoral shells;
3. sternum keystone;
4. left/right rib shells;
5. three abdomen plates;
6. left/right scapular back shells;
7. central back rail.

No vents, bolts, micro-panels, decals, or material polish are allowed in this stage.

Review renders: front, side, back, three-quarter, Light/Medium/Heavy lineup, and a flat black silhouette.

Pass condition: the blockout improves Medium at gameplay distance using only primary masses and stays within the silhouette constraint.

### Stage 4 — Secondary forms and seams

1. Establish consistent overlap direction: upper plates shed over lower plates and outer shells shield inner flex zones.
2. Cut the graphite rib channels and abdomen gaps.
3. Resolve the pectoral-to-sternum transition without a single uninterrupted chest slab.
4. Give the back an equally strong construction story; do not spend all complexity on the front.
5. Add controlled bevel hierarchy: larger on primary armor borders, smaller on internal seams.
6. Check that all seams remain readable under both Gale and Forge team palettes.

Pass condition: every secondary line explains assembly, articulation, or protection. Any line that exists only to make the mesh “busier” is removed.

### Stage 5 — Topology, skinning, and deformation

1. Convert approved modifier output into clean production topology.
2. Remove hidden duplicate/internal faces where safe, while keeping enough underlying body to avoid gaps during extreme motion.
3. Transfer skin weights from the source body using nearest-surface interpolation, then normalize and audit them manually.
4. Keep rigid plate weights concentrated on the appropriate torso bones; use blended weights only at intentional flex zones.
5. Test at minimum:
   - neutral/A-pose;
   - aim left/right and up/down;
   - arms raised and crossed toward the chest;
   - sprint arm swing;
   - ski crouch;
   - airborne extension;
   - landing compression;
   - upper-body twist.
6. Inspect for armpit collision, collar clipping, plate inversion, seam stretching, back-shell separation, and waist intersections.

Pass condition: no visible collision or skinning failure in required poses, and no unrelated body part changes.

### Stage 6 — UVs, materials, and shading

Geometry approval happens first in neutral clay. After approval:

1. Preserve the current Tactical material/PBR pipeline and team-color behavior.
2. Prefer one final torso/body material path and one renderer where practical; an added torso material slot requires explicit review because it adds a draw call and pipeline work.
3. Map protective shells to the existing ceramic role and seams/mechanics to graphite roles without sampling visibly unrelated atlas detail.
4. If the existing atlas cannot support the new surfaces cleanly, propose a dedicated torso atlas as a separate, reviewable scope change rather than hiding the cost.
5. Validate normals, tangents, hard edges, UV seams, mirrored shading, compression, and mip behavior.
6. Review clean Gale and Forge variants plus worn/field presentation if used by the runtime material system.

Pass condition: added geometry looks authored under the real URP materials, team identity remains legible, and no UV/PBR artifact is disguised by concept lighting.

### Stage 7 — Geometry and LOD budgets

The target is efficient form hierarchy, not arbitrary density.

- LOD0 full Medium target: approximately 18,000–20,500 triangles; hard cap 21,000 without explicit approval.
- Added torso geometry target: approximately 3,000–5,000 net triangles after hidden-face cleanup.
- LOD1 target: approximately 50–60% of approved LOD0 while preserving primary seams and silhouette.
- LOD2 target: approximately 12–18% of approved LOD0, favoring silhouette and large color blocks over small gaps.
- Preserve existing armature and humanoid-avatar compatibility.
- Preserve or deliberately rebuild the `Tactical_LOD0`, `Tactical_LOD1`, and `Tactical_LOD2` naming/LOD structure expected by Unity.

LOD1 and LOD2 are generated only after LOD0 passes the torso design gate; they are not allowed to influence or delay early blockout review.

Pass condition: Unity reports valid renderers and LODs, no missing meshes/materials, and visual transitions are acceptable at the actual project thresholds.

### Stage 8 — Unity candidate integration

Use Unity MCP for all Editor-side work.

1. Export the candidate FBX without overwriting production.
2. Import through Unity and inspect compilation/Console state.
3. Match the current Tactical import settings, humanoid avatar behavior, scale, normals/tangents, materials, and animation settings.
4. Build a review-only candidate prefab or temporary tier mapping; do not change production source routing yet.
5. Capture fixed-EV front, side, back, three-quarter, and tier-lineup images with identical camera and lighting.
6. Validate Gale and Forge materials.
7. Enter Play mode and exercise required movement/aim/ski/jump/land poses.
8. Inspect runtime triangle count, renderer/material count, draw calls, shadow behavior, and LOD switching.
9. Inspect the Unity Console after import, prefab assembly, and Play-mode validation.

Pass condition: candidate behaves identically to current Medium except for the approved torso geometry and its intended rendering cost.

### Stage 9 — Production cutover

Only after explicit approval:

1. Promote the candidate FBX to the approved production derivative path.
2. Set Medium's `FbxOverride` in `CharacterForge.BodyTiers` to that derivative.
3. Re-run the targeted character forge through Unity MCP.
4. Wait for import/compilation, inspect Console output, and verify prefab references and GUID stability.
5. Re-run fixed visual and Play-mode checks.
6. Commit the final workfile, FBX, material/texture additions if approved, reference captures, and updated plan/review record together.

## 6. Review cadence: one body-part set only

The torso is treated as a closed vertical slice. No work begins on shoulders or another body part until the torso passes all of these gates:

1. primary silhouette;
2. secondary construction;
3. deformation;
4. topology and budget;
5. materials;
6. LODs;
7. Unity integration;
8. final tier comparison.

Ideas for other body parts go into a parking list and are not implemented opportunistically.

## 7. Deliverables for the torso set

- approved design reference revision;
- Blender derivative workfile;
- candidate and approved FBX exports;
- front/side/back/three-quarter neutral-clay captures;
- Gale and Forge captures;
- Light/Medium/Heavy lineup at fixed scale;
- deformation contact sheet for required poses;
- triangle/vertex/renderer/material/LOD report;
- Unity Console and Play-mode validation record;
- adversarial review findings with dispositions;
- rollback note and production-routing diff.

## 8. Adversarial review checklist

The review should actively try to reject the proposal on these grounds:

### Identity

- Does it read as mini-Heavy?
- Has Medium lost its faster/mobile visual character?
- Does the trapezoid language feel native to the existing helmet and limbs?
- Is it now too visually close to Light's newly authored torso?

### Silhouette and hierarchy

- Is the improvement visible in silhouette, or only in close-up seams?
- Are there too many equal-strength shapes competing for attention?
- Does the sternum keystone become an arbitrary “power core” focal point?
- Is the back as resolved as the front?

### Construction credibility

- Can the character raise and cross its arms without the pectoral shells colliding?
- Can the waist bend with three abdomen plates?
- Does the collar allow head and clavicle movement?
- Do overlap directions and gaps make mechanical sense?
- Are any plates paper-thin, unsupported, or floating?

### Production risk

- Can the design be built without damaging the vendor rig and avatar?
- Can weights be transferred without visible plate warping?
- Does the design require a new material/atlas or extra draw calls?
- Are the triangle and LOD budgets realistic?
- Will normals, UVs, or mirrored seams expose shortcuts under game lighting?

### Scope discipline

- Did the concept accidentally redesign shoulders, helmet, belt, or limbs?
- Is any torso decision dependent on future work that has not been approved?
- Can the torso ship cleanly even if no other Medium body part is ever changed?

### Evidence quality

- Are all comparisons using identical scale, pose, camera, exposure, materials, and background?
- Does the concept still work in neutral clay without texture noise?
- Does it read at actual gameplay distance and while moving?
- Are we judging the real Unity result rather than only an idealized concept render?

## 9. Immediate next decision

The next action is the adversarial review of this plan and the two provisional reference sheets. No Medium production mesh work begins until that review either approves the design contract or returns a concrete revision list.
