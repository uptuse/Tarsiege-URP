# Let Gravity Wait — Terrain Base Exterior Sourcing Brief

Status: production sourcing brief for two bespoke team-base exterior shells.

## Objective

Create two original, game-ready exterior structures for **Let Gravity Wait**:

1. **Gale Ridge Base** — a vertical, route-light structure cut into a highland ridge.
2. **Forge Canyon Base** — a broader, armored, heat-industrial structure cut into an escarpment.

These are not freestanding buildings and must not read as spacecraft, space stations,
or modular outpost kits. The terrain supplies most of each base's apparent mass. Each
exterior is one authored hero shell designed around a specific terrain cut.

Canonical visual references:

- `Artifacts/concept-art/terrain-bases/gale-ridge-base-concept.png`
- `Artifacts/concept-art/terrain-bases/forge-canyon-base-concept.png`
- `Artifacts/concept-art/terrain-bases/neutral-center-relay-concept.png`
- `Assets/Icons/AppIcon.png`

## Existing gameplay to preserve

The Unity scene already contains functional `AlphaBase` and `BetaBase` roots with
generators, inventory stations, vehicle stations, turrets, sensors, force fields,
spawn points, and objective areas. The commission is for exterior art and its
collision/LOD support, not for replacement gameplay logic.

The exterior artist will receive:

- a terrain-cut proxy for each base site;
- an FBX proxy showing required interior volumes and openings;
- marked entrances, vehicle apertures, launch surfaces, and no-build clearances;
- Rider and vehicle scale references;
- screenshots of the required approach and departure lines.

The commissioned shell must wrap these anchors without moving them.

## Art direction shared by both bases

- Grounded military science fiction with physical weight, maintenance access, wear,
  foundations, drainage, retaining walls, and visible construction logic.
- The shell must disappear below grade into an oversized terrain skirt. There must
  be no visible underside or floating perimeter from any gameplay approach.
- Exterior roofs, shoulders, ramps, and selected wall transitions are movement
  surfaces. Silhouettes must remain readable at high traversal speed.
- Natural stone and terrain dominate. Metal and concrete describe the incision;
  they do not replace the mountain.
- No space-opera forms, domes, floating rings, glossy spacecraft hulls, ornamental
  alien spikes, giant faction emblems, or generic modular wall repetition.

### Gale

- Taller, lighter, and more vertical.
- Ridge incision, recessed generator core, narrow sensor/communications fins,
  rideable exterior ramps, and a through-mountain opening.
- Midnight/mineral materials with restrained Gale green `#25D982` and small neutral
  electric-cyan field conduits.

### Forge

- Lower, wider, and more armored.
- Escarpment incision, deep generator/furnace volume, broad hangar aperture, thick
  retaining shoulders, heat exchangers, and large rideable roof plates.
- Charcoal/stone materials with restrained Forge orange `#FF6B2C`, localized soot,
  and heat staining around vents only.

## Required deliverables

- Editable Blender source file and clean FBX export for each complete exterior.
- Metric scale, Y-up FBX, transforms applied, sensible origin, and documented units.
- Named material slots with a restrained shared PBR material family.
- Metallic/roughness PBR textures: base color, normal, metallic, roughness, ambient
  occlusion, emissive, and masks suitable for team tinting and weather variation.
- UV0 for authored textures and UV1 suitable for Unity lightmapping where needed.
- LOD0, LOD1, and LOD2 or a source mesh clean enough for Unity LOD production.
- Separate low-complexity collision meshes; gameplay collision must not depend on
  the render mesh.
- Separate or removable doors, shutters, fans, and other parts that may animate.
- No unapplied procedural dependencies, missing linked textures, or undocumented
  third-party assets.
- Commercial game-use rights and permission to modify, optimize, recolor, and ship
  the work in compiled builds. Any third-party source material must be disclosed.

## Review milestones

1. Terrain-fit blockout: silhouette, below-grade skirt, openings, and movement lines.
2. Approved high-poly/form pass: faction distinction and construction logic.
3. Game mesh and UV review: topology, material count, LOD plan, and collision plan.
4. First textured Unity import: URP materials, scale, and terrain seam review.
5. Final delivery: source, exports, textures, collision, LODs, and license record.

Approval at each milestone is required before the artist proceeds to the next stage.

## Artist selection test

Ask shortlisted artists for a paid test consisting of one terrain-integrated entrance
and retaining shoulder, delivered as a textured game-ready mesh. Evaluate:

- whether the structure actually intersects and belongs to the supplied terrain;
- whether the silhouette reads at Rider speed;
- whether forms feel constructed rather than ornamental;
- topology, UVs, texel density, material efficiency, collision, and Unity import;
- responsiveness to direct visual feedback.

Do not select from still renders alone.

