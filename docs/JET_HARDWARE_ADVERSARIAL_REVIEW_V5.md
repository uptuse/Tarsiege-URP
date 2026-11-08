# Jet Hardware Adversarial Review V5 — Formed Fit and Model-PBR Integration

**Verdict:** PASS

## Scope

This review answers four failures visible after the V4 recovery: the chassis read as attached
review primitives, the armor skins did not follow the back, Heavy sat too low, and the flat review
coating did not belong to the character PBR family.

## Rejected loops

### R0 — pale authored alloy

Binding the masked armor shader to the original pale tileable surface preserved PBR channels but
blew the hardware toward white/copper. The mechanism remained visually detached from every body.
Rejected.

### R1 — exact character atlas on hardware UVs

Cloning each class material verbatim proved the shader choice correct, but character atlas islands
stretched torso and limb fragments over box-projected wings. Correct values with incompatible UV
ownership are still incorrect production art. Rejected.

### R2 — integrated hardware-safe armor surface

The accepted surface keeps the class model's masked armor shader and response contract. A
deterministic forge derives class-biased tileable albedo and broad-face paint ownership from the
approved hardware board, while retaining authored normal, packed roughness/metal/AO, emissive, and
armor-control maps. Light reads cool graphite, Medium burnished ochre, and Heavy plum-copper; Gale
and Forge remain material variants over identical geometry. Accepted.

### R3 — global-origin shaping

The first curvature pass scaled joined base meshes around the global origin. It moved two keels but
did not make either keel a shaped shell. Rejected.

### R4 — component-local forming

The accepted exporter identifies disconnected armor components and forms each around its own
center. Base shells receive shoulder-to-lumbar taper, individual crown, scapular wrap, and rib roll.
Wing shells receive root/tip taper, mid-span shoulder, camber, and washout around their own axes.
Mechanical zones remain bit-for-bit outside the deformation path. Accepted.

## Visual gates

Twenty-four Unity plates were recaptured for Gale and Forge across Light, Medium, and Heavy in
flight back, flight three-quarter, airbrake back, and stowed back.

| Gate | Result |
|---|---|
| Back fit | PASS — crowned/tapered shells sit against the scapular and lumbar planes |
| Heavy height | PASS — mechanism raised 0.14 m; upper-back authority restored |
| Helmet/pauldron clearance | PASS in Heavy thrust, airbrake, and stow |
| Shaped-piece read | PASS — component-local taper/camber replaces parallel slab geometry |
| Animation ownership | PASS — pivots, actuators, spars, nozzles, and emitters are unchanged |
| Physical topology | PASS — Light 4, Medium 4, Heavy 2 |
| Ribbon causality | PASS — every ribbon still originates at its physical wing emitter |
| PBR consistency | PASS — class armor shader/response with hardware-safe surface maps |
| Class differentiation | PASS — cool graphite / ochre / plum-copper substrate rhythm |
| Team rule | PASS — identical geometry; material-property paint only |
| Particle rule | PASS — no class- or team-specific particle technique |

Review evidence: `Artifacts/jet-hardware-v3/unity-review/`

## Automated and manual verification

- `Tarsiege.Tests.JetpackVisualTests`: **10/10 passed**
- Jetpack motion, ribbon trail, and wake presentation Edit Mode fixtures: **31/31 passed**
- `Tarsiege.Tests.WakePresentationPlayModeTests`: **3/3 passed**
- StartupMenu manual Play Mode: entered/exited with **0 Console entries**
- Unity MCP preflight after the final forge: compilation settled and Console clean

## Final adversarial verdicts

- Design-principle review: **PASS**
- Curvature and stow review: **PASS**
- Cool-factor review: **PASS**
