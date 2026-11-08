# Ideas & Actions Log

Append-only capture of ideas, observations, and actions as they occur. Not a plan, not a
contract — nothing here is authority. It exists so nothing is lost between sessions.

**Rules**
- Append only. Never rewrite or delete an entry; to retract, add a new entry that says so.
- One entry per idea, newest at the bottom of its date section.
- Entries are captured verbatim in intent; the scribe may add a short clarifying note in *italics*.
- Status markers: `[ ]` open · `[x]` done · `[~]` in progress · `[-]` dropped (say why).
- Promotion out of this file (to an ADR, a plan doc, a lane) is a separate act — leave the
  entry here and link the destination.

---

## 2026-08-14

- `[ ]` **I-001** — Keep this log. Ideas arrive at random; the scribe appends them here so
  they survive session boundaries. *(Seed entry — the convention itself.)*

- `[ ]` **I-002** — **Trees: how to place them.** Reference photo →
  `docs/ideas/media/I-002-rock-cut-trees.jpeg` (roadside rock cut, shot from a car).
  *What the photo shows:* a sheer layered stone face — pale grey, horizontally bedded, deeply
  fractured — with the tree line growing **on top of and out of** it. Conifers crown the ridge;
  scrubby broadleaf and vines spill down over the lip and root into the cracks and ledges.
  The rock is the structure; the trees are what it wears. Below the face, a thin green verge,
  then road.
  *Idea:* trees hang off rock, they don't sit on flat ground — plant them on outcrop crowns,
  ledges, and crack lines rather than scattering them over open terrain. Vegetation reads as
  a dense continuous mass at the top edge, thinning to individuals as it descends the face.

- `[ ]` **I-003** — **Bridge / tunnel structure players fly under for a speed boost.**
  References → `docs/ideas/media/I-003-twin-arch-tunnel.jpeg` (new) and
  `docs/ideas/media/I-002-rock-cut-trees.jpeg` (resent — byte-identical to I-002's photo).
  *What the new photo shows:* twin arched portals driven straight into a forested hillside —
  two big semicircular openings side by side, faced in coursed grey cut stone with voussoir
  arch rings, a flat parapet across the top, dense green canopy piling up above and behind it.
  Roadway runs into the left arch and out of the right. Signed "Heroes Tunnel."
  *Idea:* a masonry arch structure spanning a route; flying **under** it grants a speed boost.
  Two parallel bores suggest a paired in/out line, or two contested lanes through one massif.
  Read together with I-002: same material language — cut/exposed stone with forest crowding the
  top edge.

- `[ ]` **I-004** — "Gun and hand management"
  *Captured verbatim; arrived with no elaboration. Scope not stated — could mean 1P weapon/hand
  rigging and pose authoring, or in-match inventory/loadout handling. Left unexpanded on purpose;
  the scribe is not guessing which.*

- `[ ]` **I-005** — "Gun animation needs to be more dynamic - the in game movement of the gun
  Kessler"
  *Captured verbatim. "Kessler" matches nothing in `Assets/Scripts`, `Tools`, or `docs` — not a
  weapon name currently in the project; could be a new name, an outside reference, or a dictation
  artifact. Not resolved, just flagged. Relates to [I-004].*

- `[ ]` **I-006** — *Correction to I-005:* "Kessler" was a dictation artifact for **"itself."**
  The idea reads: **gun animation needs to be more dynamic — the in-game movement of the gun
  itself.** No weapon named Kessler is implied; disregard that thread in I-005.

## 2026-08-17

- `[ ]` **I-007** — **A fully-instrumented 64-player test to learn from.** Owner request,
  captured verbatim in intent: *"build a 64 player test where we log all of the data — and then
  Fable can learn from that and make adjustments."*
  *Scribe note — what makes this different from the L2 ladder that just passed.* The existing
  c64 run answers **"does it survive?"** Its clients are `LoadProfile` metronomes: fixed-period
  move / jet / ski / fire / weapon-switch cadences (`Assets/Scripts/Networking/Evidence/LoadProfile.cs`),
  deliberately deterministic so the load is reproducible. Nothing in that run resembles play, and
  the capture is scoped to liveness evidence — connects, exit codes, tick overruns, reject counts.
  This request is the **other** question: **"what actually happens in a 64-player match, and what
  should change because of it?"** That needs (a) behaviour closer to play than a metronome —
  bots that ski, chase, fight, and cap — and (b) a capture wide enough to be *analysed*, not just
  pass/failed. Candidate signals named by the scribe, not the owner, and not yet costed:
  per-player bandwidth up/down, tick time distribution (not just overrun count), speeds actually
  achieved off terrain, jetpack energy over time, weapon hit/miss and time-to-kill, death
  locations and clustering, flag events, correction magnitudes and how often prediction is wrong.
  *Explicitly a learning instrument, not a gate* — the deliverable is a dataset plus Fable's
  reading of it and the tuning changes that follow, not a green verdict.
  *Sequencing:* the owner did not tie this to launch. Treat it as parallel to / after L3 deploy
  unless the owner says otherwise. Related: the `L2+ ceiling probe` task (c96/c128) is a
  *scale* question and this is a *behaviour* question — same rig, different payload; worth
  building once and running twice.

## 2026-08-17 — Browser version? (owner)
Owner asked if Tarsiege could run in a browser. Technically feasible (Unity WebGL/WebGPU +
WebSocket transport lane) but three real costs: browsers forbid the fast networking the game uses
(would fall back to a slower, stutter-prone channel — poison for a momentum shooter); the client
is ~2 GB and browser games need ~300 MB (major content diet); performance headroom is thinner in
WASM. Plausible as a post-launch "try it instantly in browser, download for the real thing"
funnel or spectator mode. Not for launch.

## 2026-08-17 — Broadside as aesthetic north star: VFX + bases (owner)
Owner reviewed Broadside Pre-Alpha Testing 6 (frames + study at
`Artifacts/reference/broadside-pat6/ANALYSIS.md`) and set two directives. (1) **VFX:** all
weapon/grenade/explosion effects should be layered the Broadside way — 2-frame white core flash,
electric blue-white filament shell, warm expanding shockwave disc oriented to the hit normal,
slow neutral smoke, sparks + residual glow decal; jetpacks and vehicle thrusters get hot white
core + blue-violet mantle + ribbon contrail and must look "quite impressive." Cool palette for
energy, warm only for shockwave/impact. (2) **Bases:** adopt Broadside's base language — building-
scale (100–300 m, 3+ levels), long playable interiors (8–15 m corridors skiable at speed), bases
carved INTO terrain/cliffs, cantilevered flag platforms, dark grid interiors with team-color
floors, light panel exteriors; adapt our base/architecture forges to emit these (or author new
ones, whichever is easier). Water on maps is fine and cheap (flat plane + fog).

## 2026-08-17 — Mountain-ring horizon + hard map boundary (owner)
Two gaps: the 4096 m map has no enforced boundary, and the horizon shows a hard cutoff between
our hills and skybox. Owner proposal: extend world to ~5000, hard boundary at ~4000, use the
outer ~1000 m for layered mountain ranges (e.g. two ~500 m bands of increasing height) so the
mid-map view always ends in big mountains — an illusion, FPS-cheap. Scribe note: cheapest
faithful build is NOT growing the 179 MB TerrainData — keep the 4096 terrain, add a static
low-poly mountain-ring mesh forge outside the play space (2 layered rings + fog blend, no
colliders, LOD'd), plus a visible OOB boundary (Broadside-style translucent white grid wall) with
a soft push-back/return-timer volume at the play edge. Growing the heightmap instead would
retune every splat/scatter rule and bloat the asset for ground nobody walks on.

## 2026-08-17 — Interior ski-glue: skiing as wall-walking (owner)
When skiing INSIDE a base, glue the skier to the surface — skiing becomes a form of wall-walking.
Pair with a hard rule that interiors have NO hard edges (large fillets everywhere, as Broadside
does): with every corner rounded, glue + curvature gives 360° movement where "gravity becomes
optional in a really cool way." Scribe notes: (a) this is a sim/integrator change — server-
authoritative, both-sides C# — so it must be prototyped offline and any new replicated state
rides the v14 ritual, never v13; (b) it interacts with the momentum prime directive positively
(it *preserves* speed through interiors instead of dumping it on wall hits); (c) needs a
grip-strength model (speed threshold to hold the surface, detach on jump/jet) and a camera-up
policy for inverted travel. Prototype in the gauntlet/sandbox scene with bots before any
protocol work.

## 2026-08-17 — Boundary wall: ours, not Broadside's (owner)
Clear energy-wall boundary approved, but differentiate the look from Broadside's plain white
square grid — e.g. hexagonal cell pattern, faint scanline pulse, team-neutral cyan, brightening
near approach. Soft push-back + "return to battlefield" timer rather than a hard kill.

## 2026-08-18 — glue circuit (owner, mid feel-test build)
- Boost pads / "speed lines" on glue routes, Mario Kart style — IMPLEMENTED same day
  (GlueBoostPad + forge strips, amber emissive, glue-latch-gated kick).
- Exterior should read "carved from marble": one cohesive monolith, no hard angles,
  large rounded edges, taller with taper — IMPLEMENTED (swept-solid exterior rework).
- Candidate follow-ups (Claude): speed lines/FOV kick on screen while glued at speed;
  glue carve audio (pitch rises with speed, release note on detach); lap timer +
  best-lap ghost for the circuit (self-motivating feel tests + free telemetry);
  grind-rail glue lines between rooms; vertical drop shaft with boost rings;
  APV bake so interiors read without a reel light rig.

## 2026-08-18 — Terrain shader has no shading LOD (scribe finding, during mountain-ring discussion)
- `[ ]` **I-008** — `SceneForge.cs:1288` sets `basemapDistance = 4000f` on the 4096 m terrain
  ("far hills keep splat texture"), which disables Unity's cheap-basemap shading fallback across
  effectively the whole map. `TarsiegeTerrainTriplanar.shader` runs its full triplanar + array +
  parallax-adjacent cost on every terrain pixel regardless of distance — geometric LOD
  (`heightmapPixelError = 3`) exists, shading-cost LOD does not. Parallax already has its own
  35–70 m fade for the same reason (comment at `TarsiegeTerrainTriplanar.shader:29` calls this
  out explicitly). Surfaced while scoping the mountain-ring backdrop (the ring intentionally
  avoids this by using its own cheap shader, not the terrain shader). Deliberate historically —
  the plain Unity basemap fallback is visibly blurry/flat, so nobody wanted the pop. Candidate
  fix is a proper distance-tiered material swap instead of Unity's default fallback. Not costed,
  not scheduled.
