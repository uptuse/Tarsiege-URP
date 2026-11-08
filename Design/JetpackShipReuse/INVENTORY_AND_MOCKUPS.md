# Jetpack ship-reuse inventory and Blender mockups

## What the current jetpacks establish

The live Unity prefabs define a consistent class grammar that should stay intact even when the skins change:

| Class | Existing pod layout | Readable character | Hardware language |
|---|---:|---|---|
| Light | Four articulated pods | Narrow, long, quick, exposed | Turbine ribs, telescoping stages, exhaust petals, small sockets |
| Medium | Four articulated pods | Broader and more protected | Receiver shells, panel fasteners, four compact stages |
| Heavy | Two macro pods | Wide, load-bearing, armored | Macro housings, torque collars, load rails/bands, large bearings |

All three clean prefabs use the same effect vocabulary: `SmokeWisps`, `HeatCore`, `GroundWash`, `RibbonTrail`, and `RibbonTrail_Vortex` with distortion. The inspected baseline is shared across the classes: HeatCore 52 particles/s, 6.5 speed, 0.2 s lifetime, 4-degree cone; SmokeWisps 42 particles/s, 1.45 speed, 4.2 s lifetime, 9-degree cone; RibbonTrail 1.8 s lifetime, 0.51 envelope width, 0.0825 core width. The mockups preserve cyan-white cores, blue ribbons, faint smoke, and the existing emitter counts.

## Reuse inventory

### Very strong direct-use candidates

| Donor | Reusable item | Source evidence | Best jetpack use | Adaptation |
|---|---|---|---|---|
| Sparrow | Six articulated wing panels | `Wing_Lower_L/R`, `Wing_UpperInner_L/R`, `Wing_UpperOuter_L/R` in `Sparrow_Animated.fbx` | Light vanes; medium folding crown; heat shields around four pods | Normalize each panel, mirror as needed, use 30–60% of ship-relative scale, preserve separate pivots for deployment animation |
| Shrike | Left/right authored wings | `Mech_ShrikeWingL/R` in `Shrike_AuthoredRig.fbx` | Razor fairings, shoulder vanes, arrowhead silhouette | Compress depth, keep sweep, rotate 18–30 degrees away from spine |
| Havoc | Left/right authored wings | `Mech_HavocWingL/R` in `Havoc_AuthoredRig.fbx` | Heavy armor shields, dorsal vanes, load-bearing macro-pod covers | Aggressive normalization is required; use only the wing silhouette and panel breaks, not ship scale |
| R35 | Engine nacelles | `Dropship_R35-Engine1/2` in `Dropship_R35.FBX` | Heavy macro receivers; medium protected pod cowls | Scale to 18–35% of source, trim length, keep the large circular engine read |
| R35 | Landing gear assemblies | `Dropship_R35-Landing-L/R/Front` | Actuator housings, load rails, mechanical braces | Remove foot contact geometry or bury it in the receiver; retain pistons and forked structure |
| R35 | Cargo hatch | `Dropship_Hatch` | Central back shroud, service door, battery cover | Flatten depth and rotate 90 degrees onto the back plane |

### Strong derivative candidates

| Donor | Reusable item | Good use | Caveat |
|---|---|---|---|
| Shared vehicle rig | `GimballedNozzle` using `Assets/Meshes/vehicle_jet_nozzle.asset` | Universal nozzle family and gimbal socket; strongest cross-vehicle unifier | Unity-native mesh has no Blender source. The concept file rebuilds its measured 1.09 × 1.09 × 0.585 proportions rather than pretending to contain the original mesh |
| Shrike | Cockpit/canopy language | Small dorsal fairing or protected controller shroud | Use as a motif, not a literal cockpit; a transparent canopy on a backpack reads toy-like |
| Havoc | Broad central hull paneling | Heavy central spine and shoulder bridge | Full hull is far too long; crop or echo its chamfers rather than shrinking the whole ship |
| Sparrow | Static hull nose/keel | Medium central keel, heavy antenna root | Use sparingly; the complete fighter hull overwhelms the body silhouette |
| R35 | Main hull plating/cargo-bay ribs | Heavy backplate and maintenance-frame language | Treat as panel donors. A miniaturized dropship hull reads as a model strapped to the character |

### Particle and presentation modules worth reusing unchanged

| Module | Existing locations | Why it transfers well |
|---|---|---|
| `HeatCore` | All light/medium/heavy jet emitters and vehicle thrust rigs | Tight white/cyan core communicates thrust immediately at gameplay distance |
| `SmokeWisps` / `HeatSmoke` | Jetpacks and all four vehicle prefabs | Gives scale and turbulence without obscuring armor silhouettes |
| `GroundWash` | All three jetpack classes | Essential near terrain; retain class-independent tuning and vary only emission multiplier |
| `RibbonTrail` + vortex/distortion | All three jetpack classes | Distinctive Tarsiege signature; more valuable than adding extra generic flame particles |
| `EngineHalo`, `NozzleBloom`, `IonSmokeTrail`, `BoostTrail` | R35 and Sparrow thrust rigs | Best optional “boost state” layer for premium or high-energy jetpack variants |
| `FlameCore`, `FirePlume`, `HeatSmoke` | Havoc, Shrike, R35, Sparrow | Ready-made vehicle-to-jetpack continuity for damaged, overdrive, or heavy-exhaust states |

## Ten Blender mockups

| ID | Class | Idea | Reused ship language | Design intent |
|---|---|---|---|---|
| JP01 | Light | Sparrow Feather | Upper-outer and lower Sparrow wing panels | Most agile read; four small pods framed by thin feather vanes |
| JP02 | Light | Shrike Razor | Shrike wing halves | Cleanest arrow silhouette; excellent for a fast scout skin |
| JP03 | Light | R35 Scout | R35 engine cowls and cargo hatch | Compact industrial alternative with a believable service cover |
| JP04 | Light | Havoc Kite | Thin Havoc wing shields | A slightly more armored light variant without changing four-pod behavior |
| JP05 | Medium | Sparrow Crown | All three Sparrow wing families | Best use of the Sparrow donor set; layered folding crown around four receivers |
| JP06 | Medium | Shrike Arrow | Shrike core and wings | Strong central keel with protected four-pod layout |
| JP07 | Medium | R35 Drop-Rail | R35 nacelles and landing-gear rails | Strongest mechanical medium; feels manufactured rather than ornamental |
| JP08 | Heavy | Havoc Bastion | Large Havoc wing shields | Broad, durable silhouette around two macro pods and load rails |
| JP09 | Heavy | R35 Siege Rack | R35 engine nacelles, hatch, and braces | Most production-believable heavy reuse candidate |
| JP10 | Heavy | Chimera Twin-Bell | Shrike keel, Havoc shoulders, Sparrow vanes | Hero variant; two macro pods each carry twin bells while preserving the two-pod heavy hierarchy |

## Recommended production shortlist

1. **JP05 Sparrow Crown** — the ship donor and current four-pod light/medium language fit naturally; the existing Sparrow wing pivots can become deploy animation pivots.
2. **JP07 R35 Drop-Rail** — landing-gear mechanics translate directly into believable jet actuators and serviceable receiver mounts.
3. **JP09 R35 Siege Rack** — the nacelles already carry the correct heavy mass and circular engine read.
4. **JP08 Havoc Bastion** — strongest heavy armor silhouette, but it needs the most careful reduction to avoid oversized shoulder occlusion.
5. **JP02 Shrike Razor** — clean light silhouette and likely the cheapest donor conversion.

## Files

- `JetpackShipReuse_Mockups.blend` contains one named collection per concept, shared studio lighting/camera, source metadata, and Blender-native mockup materials.
- `Renders/JP01.png` through `Renders/JP10.png` are individual review images.
- `Renders/JetpackShipReuse_ContactSheet.png` is the 4K review sheet.
- `build_jetpack_mockups.py` regenerates the blend file and individual Blender renders from the four ship sources.

These are design mockups, not optimized gameplay meshes. Before Unity production, chosen candidates still need character-back clearance, shoulder/weapon occlusion checks, pivot placement, LODs, collision-free exhaust paths, UV/material consolidation, and in-motion particle validation.
