#!/usr/bin/env python3
"""write_index.py — emit MOCKUP_INDEX.md from mockups/manifest.json (stdlib only).

Run after build_jetpack_mockups.py:  python3 scripts/write_index.py
"""
import json, os, collections

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, ".."))
manifest = json.load(open(os.path.join(ROOT, "mockups", "manifest.json")))
index = json.load(open(os.path.join(ROOT, "library", "ship_parts_index.json")))

SHIP = {"F3": "F3 Corvette (Havoc/Rook)", "R35": "R35 Dropship (Caravan R-35)", "SPW": "Sparrow Fighter (Kestrel)", "SFF": "SF Fighter (Shrike/Dart)"}
ENVELOPE = {"Light": "0.46–0.52 × 0.48–0.56 m", "Medium": "0.50–0.58 × 0.50–0.58 m", "Heavy": "0.62–0.72 × 0.44–0.52 m"}
NOZZLE = {"Light": 0.031, "Medium": 0.045, "Heavy": 0.072}

# Design rationale + particle treatment, per mockup (hand-written; the geometry facts come from the manifest)
NOTES = {
 "JP01": ("Kite Quill", "The lightest silhouette in the set: four knife-thin SF-Fighter blades read as quills from the "
          "gameplay camera, the R35 open channel keeps the load path visible (no backpack box), and the two Sparrow wedge "
          "plates seat the mount in the scapular armor. Nozzles are the Sparrow tail thrusters, sunk into the blade tips.",
          "Shared grammar, Light profile. HeatCore cone radius = throat 0.031 m; SmokeWisps 9° from the four tips; ribbon + "
          "wingtip vortex per blade; GroundWash only on LL/LR. Because the blades are thin the wake head sits 10 mm behind the "
          "throat so the dark throat still reads before the glow."),
 "JP02": ("Kite Needle", "Pod-on-spar layout: each Sparrow needle spar carries a slim SF-Fighter nacelle as the 'blade turbine' "
          "body with an R35 bell piston as the actual nozzle, so the pod owns a real throat (bible rule 3). The R35 hatch is "
          "the smallest back plate that still hides the spar roots; Sparrow oval pads are the socket read.",
          "Shared grammar, Light profile, but emitter sits at the bell lip 0.14 m aft of the pod — the longest nozzle-to-body "
          "distance in the set, which lets the ribbon start clear of the armor. Intake mouths stay material-only (no reverse emitter)."),
 "JP03": ("Kite Gill", "Square-section R35 ducts give the Light class a rectangular exhaust signature that is unmistakable in "
          "silhouette; Sparrow fin blades supply a solid root for the R35 ring sockets; a stack of five SF-Fighter louvres on "
          "the spine block is the single heat-gill key (bible allows one energy seam — the seam is the short strip above the gills).",
          "Shared grammar with a rectangular throat: HeatCore keeps its 4° cone but the throat disc is masked to the duct "
          "aspect (1.1:1), SmokeWisps unchanged; louvres get emissive heat-scorch in the G vertex channel, not particles."),
 "JP04": ("Roamer Delta", "Closest to the approved V3 Medium in plan: four R35 wing strakes as true delta foils, F3 octagonal bells "
          "as the throat mass, R35 fork yokes as the actuator triangle, and three stacked Sparrow stabiliser blocks as a "
          "segmented spine (bible: Medium spine must stay segmented). R35 vent shells give the two large scapular panels.",
          "Shared grammar, Medium profile: throat 0.045 m, tiled two-stack ribbon (UL+LL share a strand pair per side), "
          "GroundWash on lower foils. Octagonal bells take the scorch ring at SCORCH_OUTER 2.3× throat."),
 "JP05": ("Roamer Nacelle", "The Sparrow's own four engine nacelles as foil pods — the only parts in the fleet that already carry an "
          "intake, a throat and bevelled panelling. Sparrow pylon brackets and needle spars hang them off an R35 hatch plate; "
          "Sparrow coolant pipes tie pods to spine so the mechanism reads as one system.",
          "Shared grammar, Medium profile. Emitter at the nacelle tail; the hollow intake is lit by the emissive Signal "
          "material only. This is the mockup where an EngineLight-style point light at each throat pays off most (deep pod interiors)."),
 "JP06": ("Roamer Twin-Stack", "Two tiled foil stacks per side made from F3 corvette wing slabs (widened 1.5×), R35 engine rings as "
          "the throats (a ring, not a bell — the dark hole is the read), R35 gear knuckles as pivots, and the R35 concentric "
          "dish as the spine hub. Sparrow oval pads mark the scapular sockets.",
          "Shared grammar, Medium profile; ring throats mean the HeatCore starts 20 mm inside the ring so the hole stays dark at rest. "
          "The two stacks per side are the natural home for the WakePresentationProfile 'two tiled stacks' strand pairing."),
 "JP07": ("Roamer Intake", "SF-Fighter intake ducts as foil bodies — their slot vents are the heat gills for free — with Sparrow "
          "flared nozzles, R35 rings as root sockets, F3 gussets as the actuator triangle and the F3 dorsal spar as a flat spine.",
          "Shared grammar, Medium profile. Slot vents carry scorch (G channel) and edge wear (B channel); no extra emitters."),
 "JP08": ("Breaker Broadside", "Two R35 engine pods laid broadside as macro-wing bodies (the R35 already owns its nozzles through "
          "the in-game NozzleSocket pattern), F3 thruster cups as the heavy throats, R35 fork yokes as the actuators, R35 hatch "
          "as a 0.40 m back plate. Preserves broadside mass at 15–25 % stow retract.",
          "Shared grammar, Heavy profile: throat 0.072 m, two emitters only, elasticity 0.68 / persistence 1.30 per the "
          "Heavy class style; GroundWash on both. The pod slats are the scorch carrier."),
 "JP09": ("Breaker Slab", "F3 corvette wing slabs (widened 1.7×) as two macro wings carrying F3 box engine housings as rectangular "
          "throats; R35 yokes grip the roots; an F3 T-block is the spine; three SF-Fighter louvres per side are the heat key.",
          "Shared grammar, Heavy profile; rectangular throat masks like JP03 but at 0.072 m. Louvres emissive, not particulate."),
 "JP10": ("Breaker Dropship", "SF-Fighter nacelles scaled up as two faceted macro wings, F3 octagonal bells as throats, R35 drum "
          "tanks under the wings for the heavy mass read, R35 gear knuckles as pivots and a Sparrow canopy shell as an opaque "
          "scapular hood (trimmed to 0.24 m so it stays a hood, not a box).",
          "Shared grammar, Heavy profile. Drums are inert (no emitter — bible rule 3) and read as heat sinks via scorch only."),
}

lines = ["# Jetpack mockup index", "",
         "Ten kitbashed mockups built by `scripts/build_jetpack_mockups.py` from `library/ship_parts_library.blend`. ",
         "Every mockup obeys the hardware constitution: exactly 4 (Light/Medium) or 2 (Heavy) wing+nozzle assemblies, one ",
         "`JetEmitter_*` empty per nozzle, scapular mount at the bible's back-mount origin, Gale material treatment. ",
         "Renders: `hero`/`top` show hardware only; `rear34`/`rear`/`side` include the particle-concept proxies ",
         "(HeatCore + Wake cones at each emitter). Family sheets: `renders/FAMILY_hero_sheet.png`, `renders/FAMILY_rear34_sheet.png` (JP01–JP05 top row, JP06–JP10 bottom).", "",
         "| ID | Name | Class | Wings | Parts (ship) | Tris | Envelope W×H (m) | Bible envelope |", "|---|---|---|---|---|---|---|---|"]
for jid, m in manifest.items():
    ships = collections.Counter(p["part"].split("_")[0] for p in m["parts"] if not p["part"].startswith("primitive"))
    env = m["envelope"]
    lines.append(f"| {jid} | {NOTES[jid][0]} | {m['class']} | {len(m['emitters'])} | " +
                 ", ".join(f"{SHIP[s].split(' (')[0]} ×{n}" for s, n in ships.items()) +
                 f" | {m['triangles']:,} | {env['width']:.2f} × {env['height']:.2f} | {ENVELOPE[m['class']]} |")
lines.append("")
lines.append("Envelope = hardware bounding box at the deployed pose (mannequin excluded). Tris = raw library triangles before any LOD or retopo.")
lines.append("")

for jid, m in manifest.items():
    name, rationale, particles = NOTES[jid]
    lines += [f"## {jid} — {name} ({m['class']})", "", f"**Design rationale.** {rationale}", "",
              f"**Particle treatment.** {particles}", "",
              f"**Files.** `{m['blend']}` · renders: " + ", ".join(f"`{v}`" for v in m["renders"].values()), "",
              f"**Emitters.** " + "; ".join(f"`{e['name']}` at ({e['pos'][0]:+.3f}, {e['pos'][1]:+.3f}, {e['pos'][2]:+.3f}) → dir ({e['dir'][0]:+.2f}, {e['dir'][1]:+.2f}, {e['dir'][2]:+.2f}), throat r={e['nozzle_radius']}" for e in m["emitters"]),
              "", "| Object | Library part | Source ship | Role | Fit | Scale | Root-relative loc (m) |", "|---|---|---|---|---|---|---|"]
    for p in m["parts"]:
        ship = p["part"].split("_")[0]
        src = SHIP.get(ship, "authored primitive")
        fit = "×".join(str(v) for v in p.get("fit", [])) if p.get("fit") else "size " + "×".join(f"{v:.3f}" for v in p.get("size", []))
        scale = f"{p['uniform_scale']:.4f}" if "uniform_scale" in p else "—"
        loc = ", ".join(f"{v:+.3f}" for v in p["loc"])
        mirrored = " (+mirror)" if p.get("mirrored") else ""
        lines.append(f"| {p['object']}{mirrored} | {p['part']} | {src} | {p['role']} | {fit} | {scale} | {loc} |")
    lines.append("")

out = os.path.join(ROOT, "MOCKUP_INDEX.md")
open(out, "w").write("\n".join(lines))
print("wrote", out)
