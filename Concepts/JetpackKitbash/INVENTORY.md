# Jetpack kitbash — reusable ship-part inventory

Source ships (all four gitignored packs, refetched from the `asset-packs` release; read-only here):

| Code | Pack | In-game vehicle | Source length → in-game | Library scale factor* | Loose parts |
|---|---|---|---|---|---|
| **SFF** | `Assets/SF_Fighter/SF_Free-Fighter.FBX` | **Shrike / "Dart"** | 19.8 u → 8.5 m | 0.43 | 62 |
| **F3** | `Assets/F3_Corvette/Meshes/F3_Grey.FBX` | **Havoc / "Rook"** | 111.7 u → 15 m | 0.134 | 116 |
| **SPW** | `Assets/Sparrow_Fighter/Meshes/Sparrow_grey.FBX` | **Kestrel** (Sparrow) | 11.9 u → 7.5 m | 0.63 | 174 |
| **R35** | `Assets/R35/Meshes/Dropship_R35.FBX` | **Caravan R-35** | 13.5 u → 18 m | 1.33 | 242 |

\* `ShipVisualForge` rescales each pack so its long axis equals the target length; "library units" below are the raw
FBX units in `library/ship_parts_library.blend`, and "in-game" multiplies by this factor. Jetpack targets (design
bible): wing/foil length 0.23–0.28 m (Light/Medium) and 0.32–0.42 m (Heavy macro wing); nozzle throat radius
**0.031 / 0.045 / 0.072 m**; deployed envelope **Light 0.46–0.52 × 0.48–0.56 m, Medium 0.50–0.58 m, Heavy 0.62–0.72 × 0.44–0.52 m**.

Part names are stable library IDs (`<ship>_p###`, sorted by vertex count then position; see
`library/ship_parts_index.json` for every part's dims/centre, and `library/<ship>_parts_sheet.png` for pictures).
SFF is FBX 6100, which Blender cannot read — its geometry came through Unity MCP (`execute_code` mesh export →
`library/SF_Fighter_unity_export.obj`), so SFF part IDs are per the welded OBJ.

Only F3, SPW and R35 ship named sub-objects (R35 only: `Engine1/2`, `Hatch`, `Landing-L/R/Front`, `Laser`); the
rest are single meshes split by loose geometry. No pack contains particle systems, lights or VFX — see §8.

---

## 1. Nozzles, bells and throats (read #2 in the bible's hierarchy: "dark nozzle throat")

| ID | Ship · part | What it is | Lib dims (u) | Why it works | Transform / adaptation | Best role |
|---|---|---|---|---|---|---|
| N1 | **R35_p041** (and p037–p046 family) | Piston rod with a flared **bell** at one end (engine strut hardware) | 0.12×0.34×0.11 | Reads as a classic bell nozzle at 3P distance; clean round throat; comes in three lengths | Uniform ×0.18 (bell Ø ≈ 0.06 m); point bell aft; add dark throat disc | **Light** nozzle (Ø 0.062) — JP02; also Light/Medium service nozzle |
| N2 | **SPW_p017 / p018** | Cylindrical nozzle body with a hollow flared mouth (Sparrow tail thrusters) | 0.33×1.02×0.34 | Already a jet nozzle; sharp bevelled housing; symmetrical pair | ×0.07 (mouth Ø ≈ 0.07) for Light, ×0.10 for Medium; mouth aft | **Light/Medium** nozzle — JP01, JP07 |
| N3 | **R35_p035 / p036** | Tapered **square-section duct**, hollow at the wide end | 0.22×0.92×0.24 | Rectangular exhaust reads differently from every round bell — good class differentiator; still owns a throat | ×0.28; wide end aft; throat disc inset | **Light** nozzle — JP03 (square-duct Light) |
| N4 | **F3_p017 / p035** | Open **octagonal bell** (corvette thruster) | 2.4×2.6×2.4 | Chunky faceted bell matches the Broadside "hard panel" language; hollow | ×0.045 (Medium Ø 0.11) / ×0.06 (Heavy Ø 0.17) | **Medium / Heavy** nozzle — JP04, JP10 |
| N5 | **F3_p011 / p014** | Octagonal **thruster cup with collar** | 4.5×3.0×4.7 | Deep collar + cup = heavy throat with a mass ring behind it | ×0.032 → Ø 0.15; collar forward, cup aft | **Heavy** nozzle — JP08 |
| N6 | **F3_p012 / p013** | Octagonal bowl (inner bell) | 2.5×2.4×1.6 | Nest inside N5/N4 as the dark throat liner | ×0.03; assign `Throat` material | Throat liner (any class) |
| N7 | **R35_p022–p025** | Engine **rings** (0.63 Ø × 0.28) | 0.62×0.63×0.28 | Perfect nozzle *throat ring* / socket collar; four identical | ×0.15 (Medium Ø 0.09) | Throat ring / socket collar — JP06 |
| N8 | **R35_p018 / p019** | Cylindrical **drum tanks** with a nub | 0.35×0.34×0.49 | Reads as a turbine drum or coolant tank; nub becomes a vent | ×0.30; axis along thrust | Heavy drum/turbine body — JP10 |
| N9 | **F3_p009 / p010** | Open **box engine housing** with a stub | 3.5×6.0×3.0 | Rectangular engine block for macro wings; opening = exhaust | ×0.033; opening aft | **Heavy** engine block — JP09 |

## 2. Nacelles and pods (turbine bodies — "blade turbines" for Light, "delta foil pods" for Medium)

| ID | Ship · part | What it is | Lib dims (u) | Why | Transform | Best role |
|---|---|---|---|---|---|---|
| P1 | **SPW_p001–p004** | Four **engine nacelles** with hollow intake and tapered tail | 1.71×5.06×1.60 | The single best pod in the four ships: real intake, real exhaust, bevelled panels, four identical copies (= four Medium foils) | ×0.055 (0.28 m long); intake forward-outboard, tail aft; keep hollow for the throat | **Medium** foil pod — JP05 |
| P2 | **SFF_p005–p008** | Four long faceted **nacelles** with a dorsal fin | 1.88×6.82×0.97 | Slender, blade-like — the "blade turbine" silhouette the Light class asks for; flat faces take team paint | ×0.035 (0.24 m) for Light; ×0.06 (0.42 m) as Heavy macro wing | **Light** turbine pod — JP02; **Heavy** macro wing — JP10 |
| P3 | **R35_p001 / p002** | The R35 **engine pods** (VTOL nacelles, slatted sides, hollow bottom) | 1.74×3.21×5.58 | Massive, slab-sided, already the R35's nozzle owner in-game (`NozzleSocket` pattern); two copies = two Heavy wings | ×0.075 (0.42 m); slats outboard, exhaust aft | **Heavy** macro-wing body — JP08 |
| P4 | **F3_p001 / p002** | Corvette side **engine blocks** with three slat fins | 26.9×50×13.5 | Biggest mass in the fleet; slats read at distance | ×0.008 → 0.40 m; too blocky alone — trim to the slatted half | Heavy macro-wing alt (not used; consider for a "Rook" heavy variant) |

## 3. Wings, foils, blades and fins (read #1: "wing silhouette")

| ID | Ship · part | What it is | Lib dims (u) | Why | Transform | Best role |
|---|---|---|---|---|---|---|
| W1 | **SFF_p009–p012** | Four thin **swept blade wings** | 6.3×15.6×2.5 | Knife silhouette; four identical → exact 4-wing Light topology | ×0.016 (0.25 m); long axis outboard, flat face aft | **Light** wing — JP01 |
| W2 | **SPW_p019 / p020** | Thick **fin blade** with a root fillet | 3.2×6.2×1.75 | Tapered fin = "quill" foil with a solid root for a socket | ×0.04 (0.24 m) | **Light** wing — JP03 |
| W3 | **R35_p005 / p006** | Long **wing strakes** (side skids) | 1.2×6.8×2.1 | Strong delta chord, two copies + mirror = four Medium foils | ×0.038 (0.26 m); flat face aft | **Medium** delta foil — JP04 |
| W4 | **F3_p003–p006** | Four **wing slabs** with a spine ridge | 14.8×37.2×5.4 | Broad, heavy chord; ridge reads as a spar; four copies | ×0.0065 (0.24 m) Medium; ×0.0086 (0.32 m) Heavy | **Medium** tiled foil — JP06; **Heavy** macro wing — JP09 |
| W5 | **SFF_p014 / p017** | **Intake ducts** with slot vents | 1.2×5.3×1.2 | Foil body with built-in vents (heat gills for free) | ×0.05 (0.26 m) | **Medium** foil — JP07 |
| W6 | **SPW_p036–p038, p047** | Thin stabiliser fins | 2.2×3.1×2.1 | Secondary "quill" or ski-deploy vane | ×0.06 | Stow/deploy vane, wingtip |
| W7 | **F3_p036 / p037, p007 / p008** | Swept fins / tall vertical fins | 6.8×4.1×4.2, 5.4×9.3×19.8 | Heavy-class tail-fin silhouette | ×0.03 | Heavy wingtip fence |

## 4. Sockets, actuators, yokes and brackets (read #3: "socket + actuator triangle")

| ID | Ship · part | What it is | Lib dims (u) | Why | Transform | Best role |
|---|---|---|---|---|---|---|
| S1 | **R35_p003 / p004** | **Fork yoke** mount (two prongs on a block) | 2.2×0.87×2.5 | The prongs grip a wing root — literally an actuator fork; two copies | ×0.035–0.07 | Wing-root socket, all classes — JP01, JP04, JP08, JP09 |
| S2 | **R35_p031 / p030 / p028** | Landing-gear **knuckle blocks** | 0.34×0.40×0.53 | Compact hinge masses | ×0.15–0.2 | Wing pivot knuckle — JP06, JP10 |
| S3 | **SPW_p028 / p029** | Engine **pylon brackets** | 1.85×0.60×1.60 | Angular pylon that bridges pod to hull | ×0.05 | Medium pod pylon — JP05 |
| S4 | **SPW_p045 / p046** | **Oval socket pads** (slot pads) | 0.19×0.42×0.85 | Recessed oval = a socket read without an emissive hole (V1 principle 2) | ×0.14 | Scapular socket pad — JP02, JP06 |
| S5 | **F3_p042–p047** | L-brackets / gussets | 3.5×1.2×3.0 | Triangular gusset = actuator triangle in one part | ×0.03 | Actuator gusset — JP07 |
| S6 | **SPW_p010, p021** | Ring-bracket / Y-spar | 2.5×2.4×0.6 / 5.0×4.1×1.4 | Y-spar can be a whole back frame | ×0.06 | Frame spar (alt) |
| S7 | **SPW_p015 / p016, p020** | Needle spars / cones | 0.58×3.06×0.58 | Thin strut for pod-on-spar layouts | ×0.06 | Light spar — JP02, JP05 |
| S8 | **R35_p029, SPW_p005/p026** | U-braces, hose brackets | — | Small hardware for close review only | ×0.1 | Detail tier 6 only |

## 5. Spine, back plates, vertebrae (must NOT read as a backpack box)

| ID | Ship · part | What it is | Lib dims (u) | Why | Transform | Best role |
|---|---|---|---|---|---|---|
| B1 | **R35_p009** | Rear **hatch plate** with two ribs | 3.0×0.90×2.8 | Shallow ribbed plate = scapular back plate, not a box | ×0.13 (0.40 m tall); ribs vertical | Back plate — JP02, JP05, JP08 |
| B2 | **SPW_p009 / p011** | Rear **stabiliser blocks** | 0.57×1.63×1.94 | Stacked = segmented vertebrae (bible: Medium spine must stay segmented) | ×0.05 ×3 stack | Segmented spine — JP04 |
| B3 | **R35_p010** | **U-channel** rail | 0.35×1.14×0.40 | Open channel spine (load path visible) | ×0.32 vertical | Spine channel — JP01 |
| B4 | **SPW_p034** | Tail **block** with notches | 2.1×0.87×2.5 | Compact spine block | ×0.12 | Spine block — JP03 |
| B5 | **F3_p026, F3_p039/p040** | Dorsal spar / T-blocks | 3.1×11.8×2.6 / 9.3×10.8×2.3 | Long spar, T-block chassis | ×0.03 | Spine spar — JP07, JP09 |
| B6 | **R35_p011 / p007 / p008** | Concentric **dish** / domes | 1.4×1.4×0.22 / 0.6×0.9×0.95 | Dish = spine hub / pivot plate | ×0.14 | Spine hub — JP06 |
| B7 | **SPW_p006** | **Canopy shell** | 1.9×1.6×1.9 | Smooth hood over the scapular mount (Heavy needs mass) | ×0.18 | Scapular hood — JP10 |
| B8 | **R35_p020 / p021, p012–p016** | Vented shell plates, half-shell fairings | 2.6×3.5×0.7 | Large panels (bible read #5) with real vents | ×0.08 | Scapular shells — JP04 |
| B9 | **SPW_p041 / p042 / p039 / p040** | Wedge plates with a groove | 0.59×0.30×1.06 | Small scapular plates with one groove (one seam) | ×0.16 | Scapular plates — JP01 |
| B10 | **F3_p019–p025, p028–p033** | Hex **armor shingles** with a nub (×14) | 8.9×3.4×5.2 | Tileable large panels for Heavy | ×0.02 | Heavy shell tiling (alt) |

## 6. Vents, gills, louvres and keys (read #4/#6 — keep to ONE energy seam)

| ID | Ship · part | What it is | Lib dims (u) | Why | Transform | Best role |
|---|---|---|---|---|---|---|
| V1 | **SFF_p028–p047** | 20 thin **louvre slats** (tail vent array) | 1.74×0.31×0.31 | Repeated slats = heat gills; cheap (8 verts each) | ×0.06; row of 3–5 | Heat gills — JP03, JP09 |
| V2 | **SFF_p018–p027** | Small folded wedge plates | 0.74×0.27×0.69 | Vent covers / fasteners | ×0.1 | Close-review detail |
| V3 | **SPW_p023 / p024, p033** | Domes / eggs | 0.43×0.44×0.25 | Sensor blisters | ×0.15 | Key marker (non-emissive) |
| V4 | **R35_p013–p016** | Half-shell fairings with a slot | 0.16×1.74×0.58 | Slot = single seam carrier | ×0.15 | Seam housing |

## 7. Pipes and lines (use sparingly — Sparrow only)

| ID | Ship · part | What it is | Transform | Role |
|---|---|---|---|---|
| L1 | **SPW_p007 / p008, p012 / p013, p030 / p031** | Bent coolant pipes and elbows | ×0.1 | Coolant line between spine and pods — JP05 |

## 8. Particle-system elements — what is reusable

None of the four packs ships a particle system. The reusable **particle concepts** are in the project's own vehicle
stack, which was built *for* these ships, and they transfer directly to the jetpack grammar:

| Element | Where | Reuse for jetpacks |
|---|---|---|
| **`vehicle_jet_nozzle` mesh + `NozzleSocket` pattern** | `PrefabForge.ForgeVehicles` (`FX_Thrust*` → `GimballedNozzle`), R35 engines get a `NozzleSocket` child at `(c.x, c.y, min.z+0.18)` | Same pattern as `JetEmitter_*`: every mockup here carries one emitter empty per nozzle, positioned 0.01 m past the throat, axis = exhaust direction |
| **Broadside propulsion stack** (`ExhaustFxForge`): white-hot `FlameCore` (cone 3.5°) → violet-blue `FirePlume` (8°) → `EngineHalo` (12°) → `NozzleBloom` (5°) → `HeatSmoke`/`IonSmokeTrail` | per-vehicle profiles: Sparrow "fast/thin" (rate ×1.18, size ×0.72, speed ×1.34), R35 "big/slow" (size ×1.24, speed ×0.88), Havoc "wide/lazy" (rate ×0.78, speed ×0.66) | The jetpack grammar (`HeatCore` 4°, `SmokeWisps` 9°, `GroundWash` 78°, ribbon, vortex) is the same three-tier idea. The per-vehicle *profile* trick — one grammar, scalar rate/size/speed multipliers — is the bible-compliant way to give Light/Medium/Heavy different feel without a class-specific grammar |
| **`EngineLight` point light** (colour/intensity/range per profile) | `ExhaustFxForge` | A per-emitter point light at the throat is cheap and sells the "dark throat" read at night; Light (0.28,0.48,1)×3.8 r5.5 → scale to r1.2 |
| **`BoostTrail` TrailRenderer** (width from profile, `emitting=false` until boost) | `ExhaustFxForge` | Already superseded on jetpacks by `RibbonTrail`; nothing to port |
| **`FX_GroundSkimmerDust`** (box-shaped, low, speed-gated) | Sparrow only | Concept matches jetpack `GroundWash` (78° cone, rate 0 until runtime) — keep ground wash on the lower emitters only |
| **Hollow intakes on P1/P2** | Sparrow/SFF nacelles | Allow an *intake* particle (reverse-direction faint wisps) — **bible check**: it would be a second particle origin per wing; only acceptable if it stays a material/emissive effect, not an emitter |

## 9. Deliberately NOT recommended

| Part(s) | Why not |
|---|---|
| R35 `Laser`/`Laser_B` (p012, p028/p030 laser subparts) | Reads as a gun; violates "no decorative thruster/weapon implying function" |
| R35 landing gear legs (p033 family), SPW landing skids | Gear stays gear |
| Canopies as glass (SPW p006 used only as an opaque hood) | Glass on a jetpack is a visor read; keep opaque |
| Whole-hull shells (R35_p000, SPW_p000, F3_p000, SFF_p000/p001) | Too large, too specific, become a "backpack box" |
| F3 hull shingles as random greebles | Bible: "random greebles are prohibited"; tile them as large panels or not at all |

## 10. Licence note (must clear before any of this ships)

The four packs are CGPitbull Asset-Store purchases (`licenseType: Store`); no licence text is in the repo and none of
them is in `CreditsForge.BuildTable()`. Asset-Store EULAs allow modification and in-game use, so kitbashing into a
forge-owned jetpack mesh is normal use — but **record the provenance in `CreditsForge` before any of these parts land
in `Assets/Meshes/JetHardware*`**, and never redistribute the raw packs or `Assets/Models/Vehicles/SourceExports/*.obj`.
