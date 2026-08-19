# Fable 5 — The Reliquary

Status: owner-authorized implementation brief, 2026-08-18.

## North star

The Reliquary is not a building containing ramps and it is not a labyrinth. It is a
vast interior landscape carved from one defensive mass. Its macro-layout is obvious
within seconds; its movement possibilities should take many matches to exhaust.

> Easy to understand, impossible to exhaust.

The single neutral objective chamber is the permanent compass. Players should rarely
ask where they are. They should constantly ask whether they can carry speed through a
new transfer, reach a firing position, escape along a wall, or cross the room by a line
they have not tried before.

## Scale and silhouette

- Approximate authored footprint: 460 m x 380 m.
- Meaningful vertical range: about 110 m, with three macro-elevations and many
  intermediate surfaces.
- Reliquary chamber: approximately 150 m x 120 m x 95 m, large enough for a full-speed
  orbit around the objective while combat continues across several elevations.
- Terrain integration: the lower third is buried or buttressed into grade. Exterior
  cuts, fins, and crowns expose the same circulation visible inside.
- The silhouette is asymmetric at long range but fair in playable travel time.

## Spatial grammar

The building has one heart, three elevations, and five route families:

1. **Reliquary orbit** — the fastest continuous line around the objective, visible from
   much of the building and never a dead end.
2. **Approach spines** — broad, readable team approaches that deliver new players to the
   objective without requiring a map.
3. **Combat terraces** — slower mid-height shelves, curved cover ribs, firing recesses,
   and protected crossings that let players peel out of the orbit and fight.
4. **Vertical transfers** — bowls, quarter transitions, corkscrews, wall ribbons, drop
   shafts, and ceiling cuts that connect elevations while preserving momentum.
5. **Discovery lines** — optional shortcuts and difficult transfers that are visible
   before they are understood. They rejoin known circulation rather than ending in a
   navigation trap.

The objective chamber has six clear families of entry: two low, two middle, and two
high. Long corridors are kinetic runways, never generic hallways. They bank, open onto
landmarks, or terminate in a meaningful transfer. No required route ends blindly;
ambush recesses deeper than roughly 15 m require another escape.

Primary ski lanes are 18–26 m wide. Tactical passages are 10–16 m wide. High-speed
portals should generally clear 14 m wide x 12 m high. Primary glue transitions target
14–24 m radii. A continuous 10 m quarter-pipe deterministically pinches the upright
CharacterController while 11 m passes; therefore no authored gameplay fillet may fall
below 12 m, and 14 m is the preferred production minimum.

## Combat contract

- The objective is contestable from multiple heights but no perch observes every
  entrance.
- Typical interior engagement bands are 20–60 m, with occasional longer diagonals
  broken by ribs or elevation.
- Cover is architecture: thick fins, buttresses, undercuts, balcony lips, and curved
  service masses—not loose rectangular crates.
- Hiding positions trade immediate safety for constrained sightlines and normally have
  a second exit.
- Service alcoves may later host inventory stations, but the base remains coherent when
  they are empty.
- The architecture supports a one-gun interior ruleset without depending on it.

## Movement contract

- Hold Shift to magnetically acquire and remain on eligible interior surfaces.
- While Shift remains held, Space accelerates along the current surface tangent.
- Release Shift to peel away. Space without Shift retains ordinary jet behavior.
- Amber speed strips provide larger discrete kicks and remain readable as the authored
  Mario Kart-style boost language.
- Every structural surface is visually continuous and intended to be skatable. Props
  may be non-traversal, but they cannot turn the carved mass into an obstacle course.
- Curves are authored for the upright CharacterController and verified at real combat
  speeds, including floor-to-wall, wall-to-ceiling, ceiling-to-wall, and detach/rejoin.

## Camera contract

First person preserves combat control and a stable visual frame. Glue contributes a
surface cue rather than physically rotating the viewer through the full surface normal:
approximately 15–30 degrees of roll, never an inverted horizon. Aim and reticle stability
win over automatic framing.

Third person keeps the camera predominantly world-up while the avatar carries the bank.
It adds modest surface roll, velocity look-ahead, and a smoothly widened traversal frame
at speed. Tight interior camera collision/deocclusion is mandatory. Both modes preview
the upcoming curve from travel direction rather than reacting only to noisy contact
directly under the capsule.

## Color, material, and texture grammar

Color communicates location; material response communicates movement; light communicates
importance. Team identity is a trim layer and never overwhelms the neutral building.

### Structural palette

- **Exterior shell — chalk ceramic:** cool off-white / pale mineral grey, matte-satin,
  with broad 6–12 m panel rhythm and darker recessed seams. It reads as one carved mass,
  not tiled concrete.
- **Interior body — blue graphite:** deep desaturated navy-charcoal with a fine large-scale
  grid or brushed direction. Recesses stay dark enough to silhouette players while ride
  faces remain readable.
- **Traversal faces — pearl slate:** slightly lighter and smoother than adjacent structure,
  using long directional grain that follows the intended flow. The difference is subtle:
  all structure remains skiable.
- **Objective — neutral cyan-white:** the brightest and cleanest value family. A suspended
  ring, vertical light column, and reflected floor inlays keep the Reliquary locatable
  through apertures across all elevations.
- **Boost — amber-gold:** reserved for acceleration strips and their approach chevrons.
  Nothing decorative borrows this hue.
- **Hazard / damage — hot coral:** reserved for genuine danger, shutdown, or destruction;
  never used as ordinary navigation paint.

### Elevation identity

- **Undercroft:** dark graphite, sparse warm utility seams, heavier rib texture.
- **Orbit level:** clearest neutral values, cyan-white objective reflections, strongest
  directional floor grain.
- **Crown:** paler shell exposure, cool violet atmospheric accents, larger exterior light
  cuts and sky visibility.

These are environmental accents, not team colors. Team approach spines use narrow,
replaceable emissive trims and banners so red/blue affiliation remains unambiguous.

### Texture rules

- Macro breakup is authored at architectural scale; no visible one-metre wallpaper tiling.
- Micro detail uses low-contrast triplanar or world-space breakup so curved lofts remain
  continuous and UV seams do not advertise construction.
- Fast lines acquire directional polish, edge wear, and impact streaks aligned with travel.
  Wear supports route reading rather than adding uniform grime.
- Primary ride faces remain mid-roughness and low-glare. Specular flashes cannot obscure
  opponents or the surface normal at speed.
- Portal rims and curve apexes may use thin emissive seams, but broad glowing floors are
  avoided; bloom is punctuation, not ambient fog.

## Lighting and orientation

- The objective beacon, exterior daylight cuts, and large elevation-specific landmarks
  do the orientation work before HUD markers do.
- Sightlines periodically reveal terrain or sky, restoring world bearing without turning
  the building into an open pavilion.
- The base consumes no casual forest of punctual lights. Emissive architecture, probes,
  and baked/APV lighting carry the general read; scarce dynamic lights are reserved for
  gameplay events.
- At any ordinary junction the player sees no more than two or three meaningful choices,
  and at least one choice carries a recognizable landmark.

## Acceptance bar

The base is not accepted because every room is reachable. It is accepted when:

- a new player can locate and reach the objective without a minimap;
- an experienced player can demonstrate several materially different lines through the
  same space;
- no major room reads as a box populated with ramps;
- all high-speed transitions survive repeated real-input traversal;
- first- and third-person cameras remain controllable and comfortable on walls and ceilings;
- screenshots without UI still reveal elevation, route direction, objective bearing, and
  team approach;
- materials remain coherent from exterior silhouette to interior close-up.
