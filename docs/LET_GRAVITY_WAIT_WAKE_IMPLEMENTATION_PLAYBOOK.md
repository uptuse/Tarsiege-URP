# LET GRAVITY WAIT — Wake Implementation Playbook

**Status:** canonical implementation handoff for player movement ribbons
**Product authority:** `docs/LET_GRAVITY_WAIT_BRAND_BIBLE.md`
**Supersedes:** ribbon and particle direction inside `docs/JETPACK_REWORK.md`
**Does not authorize:** mechanical jetpack redesign, moving poles, actuators, socket travel,
backpack remodeling, outriggers, or wingtip-vortex strings
**Required editor interface:** Unity MCP

## Goal objective

Use this exact objective for the dedicated implementation task:

> Finish the Let Gravity Wait Wake system end to end in Unity. Preserve and improve the
> existing custom RibbonTrail foundation so every relevant Rider leaves a beautiful,
> readable, short-lived record of Dive, Drift, Fly, and high-speed coasting. Deliver the
> approved shape and color language, surface interaction, restrained particles, Key-carrier
> treatment, Gale/Forge readability, discontinuity handling, quality and importance LOD,
> forge-safe prefab and data ownership, automated tests, and Play-mode visual proof,
> and measured 64-Rider performance evidence. Do not redesign the mechanical jetpack or
> change movement physics. Continue until every Definition of Done gate in this playbook is
> proven or a concrete project-level blocker is documented with evidence.

## 1. Artistic north star

The Wake is the visible handwriting of movement.

It exists because **Every surface is movement.** A Rider crossing the map should leave a
brief luminous curve that lets another player see the line they found: where they committed
to a Dive, carried momentum through a Drift, corrected with Fly, and released from a surface.
At full scale, many Riders should turn the landscape into a living composition without
turning the screen into neon noise.

The desired read is:

- calligraphic rather than exhaust-like;
- physical rather than magical;
- luminous rather than smoky;
- graceful at speed, forceful at transitions;
- one coherent gesture at distance, several interacting strands up close;
- beautiful because of player decisions, not because a canned animation plays.

The Wake is a **Frame movement effect**. Existing implementation may originate at propulsion
nozzles and retain legacy `Jetpack*` type names, but the public idea must not depend on a
specific backpack silhouette or a mechanical reconfiguration system.

### The sentence every art review must satisfy

> **I can see where that Rider came from, how fast they are moving, which team they belong
> to, and why their line is beautiful.**

If a revision is prettier but loses one of those readings, it is not an improvement.

## 2. Approved visual grammar

### 2.1 One Wake, layered construction

Each Rider creates one readable Wake composed from up to three presentation layers:

1. **Team envelope** — the broad translucent body that carries Gale or Forge identity.
2. **Field core** — a narrow white-hot line that gives the Wake energy and direction.
3. **Air and surface particles** — sparse physical punctuation at compression, release,
   surface proximity, and extreme speed.

Light and Medium Frames use four authored physical wing emitters; Heavy uses two. Every main
ribbon begins at one of those transforms. The strands braid into a single visual gesture and
must not read as unrelated string. Quality LOD may stop drawing selected physical emitters, but
it may never invent a center rail, duplicate a strand, or spawn an arbitrary presentation-only
ribbon.

Physical topology is constitutional:

| Frame | Hero / Near | Mid | Far | Culled |
|---|---:|---:|---:|---:|---:|
| Light / Kite | 4 real wings | 2 real wings | 1 real wing | 0 |
| Medium / Roamer | 4 real wings | 2 real wings | 1 real wing | 0 |
| Heavy / Breaker | 2 real wings | 2 real wings | 1 real wing | 0 |

Disabled wingtip-vortex components are not part of this count and do not emit. The complete
4/4/2 signature is visible for Hero and Near Riders—including the 32-Rider teaser—because a
near threat should feel like a physical formation, not a generic merged trail.

### 2.2 Shape over lifetime

The newest segment stays crisp, narrow, bright, and strongly team-colored. The middle opens
into the fullest readable ribbon. The oldest tail softens, curls, loses saturation, fragments
slightly, and disappears. It never ends in a hard cut.

Initial tuning range, subject to the art gates below:

| Property | Starting direction |
|---|---|
| Full-quality lifetime | 3.8–5.0 seconds |
| Head | Narrow and connected to the exact live emitter |
| Mid-body | Broadest portion; stable enough to read the route |
| Tail | Soft breakup during the final 20–30 percent of life |
| Turbulence | Age-weighted; the head never jitters |
| Width | Driven by Frame weight and speed, not randomized per life |

### 2.3 Movement states

The Wake follows actual motion, not WASD input and not jet-thrust state alone.

| Rider state | Required Wake behavior |
|---|---|
| Standing / walking slowly | Off or a very short heat shimmer; no map scribble |
| High-speed coast | Continues drawing the route even with Fly released |
| **Dive** | Tauter, narrower, brighter core; the line visibly commits downward |
| **Drift** | Flattens toward the active surface, widens slightly under load, sheds restrained surface response |
| **Fly** | Hotter core, more open envelope, modest turbulent lift—not a smoke plume |
| Drift → Fly release | A brief whip and particle release records the transfer |
| Hard direction change | A bounded compression knot or vapor snap, never a giant explosion |
| Sustained turn | Outer physical strands stretch and brighten; inner strands compress |
| Braking / airbrake | Short bounded folds travel into the recorded Wake |
| Low energy | The core weakens and sputters while team color remains legible |
| Critical damage | Seeded flutter and intermittent envelope breakup; no smoke-state swap |
| Crossing another Wake | A local kink/bright interference scar where histories intersect |
| Death / respawn | Emission stops; old Wake fades naturally; no line joins old and new bodies |
| Teleport / authoritative snap | Clear or segment the Wake; never draw a connector across the map |
| Vehicle passenger | Rider Wake disabled unless a future vehicle-specific rule explicitly enables it |

Emission should use a low-speed hysteresis band so it neither flickers near the threshold nor
leaves long ribbons behind ordinary walking. Exact thresholds are tuning data, not constants
hidden in controller code.

### 2.4 Wake Memory

The Wake remembers what happened where it happened. Turn load, braking, launch impulse, energy,
critical damage and local Wake interference are recorded into each point at birth. A later
change in Rider state must not repaint old history. This produces a readable sentence in space:
the launch blooms near its origin, braking folds stay at the braking point, and a crossing scar
remains briefly after the Riders separate.

All expressive motion is bounded deformation of the real physical-emitter strand. Expression
never changes movement physics, collision, replication, or authoritative energy/health state.

### 2.5 Surface response

Drift can continue across terrain, walls, ceilings, Field Walls, and curved Station interiors.
The Wake must therefore react to the **active Drift surface and its normal**, not only to a
downward terrain ray.

Required behavior:

- orient flattening and curl in the surface tangent plane;
- keep a small clearance so the mesh does not z-fight or clip;
- follow registered dynamic Drift surfaces as well as terrain;
- release cleanly when surface lock ends;
- use presentation-only sampling or already-validated movement contact data;
- never introduce a second movement collision truth.

If a distant LOD cannot afford surface sampling, it uses a simple world-space ribbon. It does
not guess a false surface.

### 2.6 Particles

Particles support the ribbon; they do not compete with it.

Particle technique is **universal**. Gale and Forge, and Light, Medium, and Heavy Frames,
all use the same particle systems, emission logic, silhouettes, and neutral field palette.
Faction and class identity belong to the ribbon and hardware—not to different spark packs,
smoke families, or team-colored surface fountains. This keeps combat grammar learnable and
prevents a 32v32 encounter from becoming six unrelated VFX languages.

Approved families:

- soft ground/surface wash near contact;
- a few directional compression sparks at hard transfers;
- a restrained condensation snap when crossing a high-speed threshold;
- sparse suspended motes displaced by the passing Wake;
- subtle heat distortion close to active Fly thrust.

Avoid:

- opaque black smoke;
- constant spark showers;
- circular particle fountains unrelated to travel direction;
- wingtip strings or extra trailing rails;
- particles large enough to conceal the Rider, projectile impacts, or the Key.

### 2.7 Frame movement character

Color identifies the Frame quickly; motion character makes it recognizable in silhouette.

| Frame | Movement character | Persistence | Event response |
|---|---|---|---|
| Light / Kite | Elastic, quick, fine braid; outer-wing turn stretch is pronounced | Shorter memory | Crisp launch and turn pulses |
| Medium / Roamer | Balanced calligraphy and stable rhythm | Baseline memory | Even, readable maneuver punctuation |
| Heavy / Breaker | Compressed, weighty paired waves | Longer memory | Strong pressure knots and slower decay |

These are one shared system with class parameters—not different particle packs or separate VFX
implementations.

## 3. Color and light contract

### Team anchor

- **Gale family:** velocity green.
- **Forge family:** signal orange.
- **Field core:** mineral white, allowed to heat toward white-violet.
- **Old tail:** may cool toward pale atmospheric violet and pearl.

### Frame-class palette

Every Frame stays inside its faction family while gaining a distinct hue and inner accent.
The differences must read in a mixed formation without becoming three miniature factions.

| Frame | Gale envelope | Gale accent | Forge envelope | Forge accent |
|---|---|---|---|---|
| **Light / Kite** | spring mint `#4AF2B5` | lime pearl `#D6FFAC` | amber `#FF9A3C` | pale gold `#FFE1A3` |
| **Medium / Roamer** | velocity green `#25D982` | mint-white `#A8FFE1` | signal orange `#FF6B2C` | warm coral `#FFC0A0` |
| **Heavy / Breaker** | deep aqua `#18B7B0` | electric cyan `#78EFFF` | vermilion `#E8472E` | ember rose `#FF7C8E` |

Neutral or unassigned Riders use mineral white `#D7E1EE` with a white-violet accent
`#BCA8FF`.

The envelope carries the class-adjusted faction color. The core and aging spectral edge may
borrow the class accent. Particles remain the shared mineral field palette: smoke `#7B8391`,
heat `#E8E2FF`, and surface wash `#B8D8E8`.

The segment nearest the Rider always carries the strongest team identity. Speed may create a
restrained pearlescent separation near the aging edges, but never a full hue-cycling rainbow.
The Wake is not a customizable cosmetic flag in the first implementation.

### Key carrier

The Key carrier adds a thin neutral white-violet pulse or inner filament while retaining the
team-colored envelope. It must be recognizable in motion without making the Rider look neutral.
This cue supplements the existing objective marker; it never replaces it.

### Exposure and bloom

- The core may cross the bloom threshold; the entire envelope must not become a glowing tube.
- Daylight, fog, shadowed interiors, snow, stone, and team-colored architecture all require a
  readable result.
- Bloom tuning is global-risk work. Any profile change requires comparison captures of muzzle
  flashes, force fields, explosions, armor accents, HUD, and both Wakes.
- Never solve a weak Wake solely by raising global bloom.

## 4. Readability by distance and importance

The system is designed for **64 active Riders / 32v32**. Full-quality ribbons on every Rider
are neither necessary nor acceptable.

Use an importance score before a distance tier. Suggested priority order:

1. local Rider;
2. Key carrier;
3. current target or immediate threat;
4. squadmates and nearby allies;
5. nearby enemies;
6. other visible Riders.

Starting LOD model, to be tuned with screenshots and profiling:

| Tier | Approximate range | Required read | Allowed simplification |
|---|---:|---|---|
| Hero | local / Key carrier | Full layered beauty and state response | None except emergency budget guard |
| Near | 0–35 m | Individual strands, surface response, select particles | Reduced point rate if visually identical |
| Mid | 35–90 m | Coherent team-colored route and bright core | Two genuine wing strands, fewer subdivisions, no distortion, sparse particles |
| Far | 90–180 m | Direction, speed class, and team | One genuine wing strand, shorter life, no surface sampling or advection |
| Culled | Beyond proven readable range | No misleading residue | Stop emission and let existing points fade or clear safely |

Ranges are starting values, not promises. The far tier exists because a 90 m hard cutoff is too
short for a huge-terrain game. Final ranges come from actual Player-scale screenshots, fog,
relevancy policy, GPU cost, and the 64-Rider fixture.

Network and anti-cheat rule: Wake points are reconstructed locally from already-received Rider
motion. They never become authoritative gameplay state and never reveal motion the client was
not entitled to receive. On relevancy loss, stop emission and retire local history.

## 5. Existing foundation to preserve

The repository already contains a substantial implementation. Extend it deliberately instead
of creating a parallel trail system.

| Existing seam | What it already provides | Gap this playbook owns |
|---|---|---|
| `RibbonTrail` | World-space point ring, core/envelope/distortion meshes, advection, terrain data, color, camera LOD | Artistic profile, state continuity, full importance LOD, Key cue, surface-normal generalization |
| `JetpackMotionState` | Speed, acceleration, jerk, carve, posture, landing and nozzle proximity | Present as generic Wake inputs; do not expand movement authority |
| `JetpackVisualController` | Team application, emission, particles, ribbon driving | Currently ties emission to Fly or Drift and hard-culls around 90 m; separate Wake policy from hardware behavior |
| `PrefabForge.BuildJetRibbon` | Forge-owned ribbon hierarchy and materials | Remain the authoring owner; no hand-edited prefab-only wiring |
| `TarsiegeRibbon.shader` | Current ribbon rendering path | Verify URP behavior, fog, soft intersection, exposure and every LOD |
| `TeamUtil` / `ArtDirectionProfile` | Gale/Forge colors and global art palette | Continue as color authority; do not duplicate hex values in runtime components |
| `CarryableFlag` / match authority | Current physical carrier truth | Expose a presentation-only carrier cue without inventing objective state |

Known current gaps that must be verified in Unity before editing:

1. Main ribbon emission is presently driven by active jet emission or `Skiing`; non-jet Dive
   and high-speed coast are not guaranteed.
2. Surface hugging stores a downward `groundY`, which cannot represent walls or ceilings.
3. The controller has a hard maximum ribbon distance while the ribbon also contains internal
   geometric LOD; these policies need one coherent owner.
4. No explicit Key-carrier Wake treatment is present.
5. Wingtip vortex objects exist but are intentionally disabled after reading as unwanted
   strings. Keep them disabled unless owner review reverses that decision.
6. Current modified files belong to ongoing workspace work. Inspect and preserve them.

## 6. Target presentation architecture

Exact type names may follow repository conventions. Responsibilities may share existing
components where safe, but they may not remain ambiguous.

### `WakePresentationProfile`

A forge-safe ScriptableObject or equivalent authored record containing:

- emission hysteresis and speed response;
- per-state width, heat, turbulence and lifetime curves;
- team/core/tail color behavior sourced from `ArtDirectionProfile`;
- particle thresholds and cooldowns;
- Hero/Near/Mid/Far quality settings;
- discontinuity threshold and reset policy;
- Key-carrier treatment;
- camera proximity fade;
- Light/Medium/Heavy physical wing counts and class motion parameters;
- per-quality physical strand budgets;
- turn, braking, launch, energy, damage and Wake-interaction thresholds.

Defaults must live in the forge source or canonical data source that survives regeneration.
Do not tune only the generated `.asset` if the next forge overwrites it.

### Wake state sampler

Reads presentation-safe motion once per frame and produces a compact snapshot:

- velocity, speed normalization, acceleration and jerk;
- Dive / Drift / Fly / coast activity;
- active Drift surface point and normal when available;
- landing and release impulses;
- teleports, respawns and large correction discontinuities;
- team and Key-carrier presentation state;
- viewer importance and quality tier;
- energy and health fractions for presentation-only expression.

It does not write to `PlayerMotor`, change energy, change collision, or create replicated state.

### Wake controller

Owns emission policy, state blending, team/Key cues, particle triggering, importance LOD, and
safe clearing. It drives existing `RibbonTrail` instances. Mechanical propulsion visuals may
consume the same motion snapshot, but they do not own whether the movement Wake exists.

### Ribbon renderer

`RibbonTrail` remains responsible for bounded point storage, mesh generation, world-space
history, age deformation, color writing, and clean resource lifetime. It must not query match
rules or decide who the Key carrier is.

## 7. Implementation sequence

### Phase 0 — Reconnect and capture the truth

1. Connect Unity MCP to the correct Editor instance.
2. Run compile settle and inspect the Console.
3. Inspect the active Player prefab, all Frame tiers, ribbon components, materials, shader,
   art profile, current tests, and forge ownership.
4. Capture the current Gale and Forge Wake in the same route, camera and lighting.
5. Record current CPU/GPU, allocations, draw calls, point counts, range behavior and visible
   defects before changing anything.
6. Reconcile modified workspace files; never overwrite concurrent user work.

Output: a dated baseline section in the implementation report with screenshots and measurements.

### Phase 1 — Separate Wake policy from jetpack hardware

1. Introduce or identify one authoritative presentation snapshot.
2. Move emission decisions into a Wake-specific responsibility.
3. Enable high-speed coasting, Dive, Drift and Fly according to section 2.3.
4. Add hysteresis and safe discontinuity segmentation.
5. Keep existing mechanical pose behavior unchanged.

Art Gate A: a short Dive → Drift → coast → Fly clip must read as one continuous line with
distinct state character and no visible pop.

### Phase 2 — Lock shape and color

1. Tune head, body, tail, braid, width and age breakup against section 2.
2. Route all team color through current Gale/Forge authority.
3. Replace broad rainbow behavior with restrained pearl/violet edge separation.
4. Verify white-hot core and team envelope in exterior daylight and dark interiors.
5. Ensure multiple nozzle strands merge into one gesture by Mid distance.

Art Gate B: matched Gale/Forge stills and ten-second clips at Hero, Near, Mid and Far views.
The owner must be able to identify team, direction and speed without HUD.

### Phase 3 — Surface and particle response

1. Feed the active Drift surface point and normal to presentation.
2. Generalize ribbon flattening from ground height to an arbitrary tangent plane.
3. Support terrain, walls, ceilings and registered dynamic Drift surfaces.
4. Add restrained wash, compression sparks and threshold condensation.
5. Keep wingtip vortex strings and black smoke disabled.

Art Gate C: one exterior hill Drift and one interior floor → wall → ceiling route, with the
same Wake language and no clipping or false gravity direction.

### Phase 4 — Key carrier cue

1. Bind to existing carrier truth through a presentation-safe seam.
2. Add the neutral white-violet inner cue without replacing team color.
3. Remove it immediately on drop, score, death, reset or authority change.
4. Verify late join and spectator views reconstruct the correct cue.

### Phase 5 — 64-Rider quality policy

1. Implement one coherent importance and distance policy.
2. Reduce point rate, subdivisions, physical-emitter strand count, layers, advection, surface
   response, distortion and particles progressively.
3. Replace hard 90 m disappearance with a proven Far tier where readable and affordable.
4. Bound all arrays and pools; no per-frame allocation in steady state.
5. Exercise simultaneous Dive, Drift and Fly populations—not idle mannequins.

Scale Gate: matched 8/16/32/64 Rider captures plus profiler evidence. The 64-Rider view must
look like readable braided currents, not a laser cage or a screen-wide fog bank.

### Phase 6 — Expressive movement and Wake interaction

1. Record signed turn, braking, launch, energy and critical-damage expression per point.
2. Give Light, Medium and Heavy distinct elasticity, persistence, compression and event pulse.
3. Detect nearby history crossings only for Hero/Near quality and write a bounded local scar.
4. Reuse current nozzle/Drift contact samples for low-pass surface coupling; add no competing
   movement query.
5. Verify particle technique remains universal under every team/class/state combination.

### Phase 7 — Forge, regression and final proof

1. Re-forge every owned prefab and asset through its canonical pipeline.
2. Prove the result survives domain reload, scene reload, match reset and re-forge.
3. Run focused EditMode and PlayMode tests, then the relevant project suite.
4. Inspect the Unity Console after compilation and tests.
5. Capture the final artistic review set and implementation report.

## 8. Required artistic review set

All comparison images use the same resolution, FOV, exposure, time of day and route where
possible. Do not submit isolated glamour shots.

Required stills:

1. Gale Rider, exterior daylight, Near view.
2. Forge Rider, identical exterior route and camera.
3. Dive at Mid distance against open sky and terrain.
4. Drift across a hill with visible surface coupling.
5. Interior floor → wall → ceiling Drift.
6. Key carrier beside a normal teammate of the same team.
7. Hero, Near, Mid and Far LOD comparison.
8. 32v32 full-battlefield view with the Key run, Station pressure and a remote front visible.

Required live review sequences (video export is optional and currently out of scope):

- one continuous Dive → Drift → coast → Fly → release route;
- one high-speed chase with crossing Wakes;
- one 64-Rider representative scale run;
- one quality-level comparison showing graceful simplification.

Review questions:

1. Is the route easier to understand?
2. Does the Wake feel like motion through air and field energy rather than a laser or tail?
3. Are Gale and Forge unmistakable at speed?
4. Does the core lead the eye without obscuring the Rider?
5. Does the tail disappear gracefully?
6. Is the full battlefield beautiful or merely busy?

## 9. Automated verification

### EditMode / domain tests

- Wake state activates for Dive, Drift, Fly and qualified high-speed coast.
- Low-speed hysteresis does not flicker.
- Death, respawn, teleport and correction discontinuities never create long connectors.
- Team color is sourced from Gale/Forge authority.
- Key treatment preserves team envelope.
- Surface response accepts arbitrary valid normals and rejects invalid contacts safely.
- Hero/Near/Mid/Far tiers preserve team, direction and approximate speed.
- Light/Medium/Heavy forge topology remains exactly 4/4/2 and every main ribbon is parented
  beneath a real physical emitter.
- Per-point Wake Memory preserves turn, braking, launch, energy and damage values after the
  Rider's current expression changes.
- Point buffers, meshes and particles are bounded and clean up on disable/destroy/reset.
- No steady-state managed allocation in the ribbon hot path.
- Forge output contains the required components, material bindings and canonical data.
- Mechanical jetpack pose and movement simulation remain unchanged.

### PlayMode tests

- Full Dive → Drift → coast → Fly route emits continuously and changes visual state correctly.
- Hero/Near/Mid/Far activate 4/4/2, 4/4/2, 2/2/2 and 1/1/1 genuine emitters respectively.
- Turn, braking, launch, low-energy and critical-damage expression reach live ribbons without
  altering movement state.
- Nearby crossing Wakes create a bounded interaction scar and do not allocate new ribbons.
- Drift Wake follows terrain, wall, ceiling and a registered dynamic Drift surface.
- Gale/Forge team swap updates all live emitters without material instantiation leaks.
- Key pickup/drop/score/death/reset updates the cue exactly once.
- Teleport, respawn and large correction segment safely.
- Camera proximity fade never hides the Rider or flashes the ribbon across the camera.
- Relevancy loss stops new history without revealing hidden motion.
- Match reset and repeated sessions leave no meshes, points, particles or static references.
- The representative 64-Rider fixture remains bounded and visually coherent.

## 10. Performance evidence

Record, do not estimate:

- CPU p50/p95/p99 for Wake update and mesh work;
- GPU timing where available;
- draw calls, batches, triangles and visible ribbon vertices;
- active point count by quality tier;
- raycasts or surface queries per frame;
- managed allocations after warm-up;
- memory before and after repeated matches;
- 8/16/32/64 scaling curve;
- cost with a realistic mixture of Dive, Drift, Fly and coast.

Use the project's existing frame, rendering and 64-player release budgets. If Wake cost does
not fit, simplify Far and Mid tiers before weakening the Hero artistic target.

## 11. Definition of Done

The Wake goal is complete only when all statements below are true:

- [ ] Dive, Drift, Fly and high-speed coast all produce the approved continuous Wake.
- [ ] Standing and ordinary walking do not leave long ribbons.
- [ ] Gale and Forge remain readable while Light, Medium and Heavy class hues stay distinct.
- [ ] The shape reads as one layered gesture, not independent strings or exhaust smoke.
- [ ] Light and Medium use four physical emitters, Heavy uses two, and no arbitrary main
      ribbon exists at any quality tier.
- [ ] Light, Medium and Heavy have distinct motion character as well as distinct class color.
- [ ] Wake Memory records turn, braking, launch, energy, damage and crossings locally in history.
- [ ] Drift response works on terrain, walls, ceilings and registered dynamic surfaces.
- [ ] Particles remain restrained, physically tied to movement events, and universal across
      both teams and all Frame classes.
- [ ] Key carrier treatment is present, authoritative in meaning, and keeps team identity.
- [ ] Death, respawn, teleport, correction, relevance loss and reset cannot draw false lines.
- [ ] Importance and distance LOD degrade gracefully through a useful Far tier.
- [ ] The system fits measured 64-Rider presentation and memory budgets.
- [ ] No steady-state GC allocation or accumulating ribbon/mesh/particle state remains.
- [ ] Forge regeneration preserves every required asset and binding.
- [ ] Movement simulation, energy, collision and networking behavior are unchanged.
- [ ] Focused and relevant Unity tests pass with no new Console errors.
- [ ] The full artistic review set exists and satisfies all six review questions.
- [ ] An implementation report records files, assets, tuning, tests, measurements,
      screenshots, clips, known limitations and owner-approved deviations.

Scaffolding, a solo-only beauty shot, a ribbon that works only while jetting, a terrain-only
ground effect, a hard 90 m disappearance, or an unprofiled 64-Rider claim does not satisfy
this goal.

## 12. Explicit non-goals

- Redesigning or remodeling the mechanical jetpack.
- Importing or rebuilding jetpack hardware in Blender without the owner present.
- Animating poles, actuators, sockets, wings, outriggers or backpack deployment.
- Changing movement physics, speed caps, energy, Drift adhesion or collision.
- Creating authoritative or newly replicated Wake state.
- Player-selected trail colors, rarity, monetization or cosmetic progression.
- Full rainbow hue cycling.
- Persistent trails used as map paint or navigation history.
- Vehicle trails; those require their own scale and silhouette review.
- Final audio mix or production VFX textures beyond what is needed to prove the system.

## 13. Teaser-shot production contract

The canonical threat reveal is a third-person Gale Roamer at the bottom of a 72 m objective
bowl while 32 Forge Riders crest the rim and converge. It is a shipping-quality standalone
cinematic scene and a deterministic capture fixture; both consume the production Wake profile.

Formation and timing:

- 8 Light Kites arrive first on high, wide flanks;
- 16 Medium Roamers form the readable central crown;
- 8 Heavy Breakers arrive late, low, and directly through the middle;
- the movement sentence is Fly → Dive → Drift/contact;
- completed passes stop emitting and allow history to decay naturally;
- Hero and Near retain the complete 4/4/2 physical-wing signature; Mid uses 2/2/2 and Far 1/1/1.

Framing:

- the vulnerable player remains in the lower center as scale anchor;
- the camera subtly pushes toward—not away from—the player as the formation closes;
- the final Breaker rank is allowed to crowd the lens;
- the bowl, silhouettes, and approach lanes remain readable before contact.

Lighting and post:

- cool directional moon/sky key for armor separation;
- restrained warm rim from the incoming Forge formation;
- a local volume with controlled bloom, cool shadows, modest contrast, and vignette;
- no global exposure change is permitted for this scene.

Audio:

- low wind establishes negative space;
- distant rumble grows with the incoming mass;
- the jet layer rises through Dive;
- a short pressure impact marks contact;
- all layers remain replaceable without changing choreography.

The live teaser review exercises exactly 32 incoming Riders, uses one universal particle
treatment, preserves the foreground player throughout, and demonstrates Fly, Dive, Drift,
the Light/Medium/Heavy palette, physical 4/4/2 topology, and fear-through-scale. Recutting or
exporting video is explicitly deferred; the production runtime effect is the deliverable.

## 14. Implementation report

Write final evidence to:

`docs/LET_GRAVITY_WAIT_WAKE_IMPLEMENTATION_REPORT.md`

The report must distinguish what was reused, changed, removed, deferred and visually approved.
