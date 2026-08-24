# Jetpack mockup index

Ten kitbashed mockups built by `scripts/build_jetpack_mockups.py` from `library/ship_parts_library.blend`. 
Every mockup obeys the hardware constitution: exactly 4 (Light/Medium) or 2 (Heavy) wing+nozzle assemblies, one 
`JetEmitter_*` empty per nozzle, scapular mount at the bible's back-mount origin, Gale material treatment. 
Renders: `hero`/`top` show hardware only; `rear34`/`rear`/`side` include the particle-concept proxies 
(HeatCore + Wake cones at each emitter). Family sheets: `renders/FAMILY_hero_sheet.png`, `renders/FAMILY_rear34_sheet.png` (JP01–JP05 top row, JP06–JP10 bottom).

| ID | Name | Class | Wings | Parts (ship) | Tris | Envelope W×H (m) | Bible envelope |
|---|---|---|---|---|---|---|---|
| JP01 | Kite Quill | Light | 4 | R35 Dropship ×5, Sparrow Fighter ×5, SF Fighter ×4 | 5,084 | 0.61 × 0.50 | 0.46–0.52 × 0.48–0.56 m |
| JP02 | Kite Needle | Light | 4 | R35 Dropship ×5, Sparrow Fighter ×8, SF Fighter ×4 | 3,270 | 0.61 × 0.45 | 0.46–0.52 × 0.48–0.56 m |
| JP03 | Kite Gill | Light | 4 | Sparrow Fighter ×5, SF Fighter ×5, R35 Dropship ×8 | 2,984 | 0.62 × 0.56 | 0.46–0.52 × 0.48–0.56 m |
| JP04 | Roamer Delta | Medium | 4 | Sparrow Fighter ×3, R35 Dropship ×9, F3 Corvette ×4 | 6,098 | 0.69 × 0.50 | 0.50–0.58 × 0.50–0.58 m |
| JP05 | Roamer Nacelle | Medium | 4 | R35 Dropship ×1, Sparrow Fighter ×13 | 7,982 | 0.46 × 0.40 | 0.50–0.58 × 0.50–0.58 m |
| JP06 | Roamer Twin-Stack | Medium | 4 | R35 Dropship ×9, Sparrow Fighter ×1, F3 Corvette ×4 | 2,768 | 0.69 × 0.40 | 0.50–0.58 × 0.50–0.58 m |
| JP07 | Roamer Intake | Medium | 4 | F3 Corvette ×2, SF Fighter ×4, Sparrow Fighter ×4, R35 Dropship ×4 | 2,580 | 0.75 × 0.54 | 0.50–0.58 × 0.50–0.58 m |
| JP08 | Breaker Broadside | Heavy | 2 | R35 Dropship ×4, F3 Corvette ×2 | 3,442 | 0.91 × 0.40 | 0.62–0.72 × 0.44–0.52 m |
| JP09 | Breaker Slab | Heavy | 2 | F3 Corvette ×5, SF Fighter ×3, R35 Dropship ×2 | 2,094 | 0.85 × 0.32 | 0.62–0.72 × 0.44–0.52 m |
| JP10 | Breaker Dropship | Heavy | 2 | Sparrow Fighter ×1, R35 Dropship ×3, SF Fighter ×2, F3 Corvette ×2 | 1,564 | 0.91 × 0.33 | 0.62–0.72 × 0.44–0.52 m |

Envelope = hardware bounding box at the deployed pose (mannequin excluded). Tris = raw library triangles before any LOD or retopo.

## JP01 — Kite Quill (Light)

**Design rationale.** The lightest silhouette in the set: four knife-thin SF-Fighter blades read as quills from the gameplay camera, the R35 open channel keeps the load path visible (no backpack box), and the two Sparrow wedge plates seat the mount in the scapular armor. Nozzles are the Sparrow tail thrusters, sunk into the blade tips.

**Particle treatment.** Shared grammar, Light profile. HeatCore cone radius = throat 0.031 m; SmokeWisps 9° from the four tips; ribbon + wingtip vortex per blade; GroundWash only on LL/LR. Because the blades are thin the wake head sits 10 mm behind the throat so the dark throat still reads before the glow.

**Files.** `mockups/JP01_KiteQuill.blend` · renders: `renders/JP01_KiteQuill_rear34.png`, `renders/JP01_KiteQuill_rear.png`, `renders/JP01_KiteQuill_side.png`, `renders/JP01_KiteQuill_hero.png`, `renders/JP01_KiteQuill_top.png`, `renders/JP01_KiteQuill_sheet.png`

**Emitters.** `JetEmitter_UL` at (-0.271, +0.216, +0.179) → dir (-0.20, +0.92, -0.32), throat r=0.031; `JetEmitter_UR` at (+0.271, +0.216, +0.179) → dir (+0.20, +0.92, -0.32), throat r=0.031; `JetEmitter_LL` at (-0.260, +0.215, -0.184) → dir (-0.20, +0.92, -0.32), throat r=0.031; `JetEmitter_LR` at (+0.260, +0.215, -0.184) → dir (+0.20, +0.92, -0.32), throat r=0.031

| Object | Library part | Source ship | Role | Fit | Scale | Root-relative loc (m) |
|---|---|---|---|---|---|---|
| R35_p010_spine channel | R35_p010 | R35 Dropship (Caravan R-35) | spine channel | long×0.3 | 0.2644 | +0.000, +0.030, +0.020 |
| Scapula_L (+mirror) | SPW_p041 | Sparrow Fighter (Kestrel) | scapular plate | long×0.17 | 0.1612 | +0.105, +0.000, +0.100 |
| Seam | primitive_cube | authored primitive | energy seam | size 0.012×0.006×0.300 | — | +0.000, +0.078, +0.020 |
| Wing_UL | SFF_p010 | SF Fighter (Shrike/Dart) | wing | long×0.25 | 0.0161 | -0.163, +0.068, +0.182 |
| Nozzle_UL | SPW_p017 | Sparrow Fighter (Kestrel) | nozzle | mid×0.07129999999999999 | 0.2122 | -0.240, +0.076, +0.228 |
| Socket_UL | R35_p003 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.075 | 0.0302 | -0.055, +0.055, +0.120 |
| Wing_UR | SFF_p010 | SF Fighter (Shrike/Dart) | wing | long×0.25 | 0.0161 | +0.163, +0.068, +0.182 |
| Nozzle_UR | SPW_p017 | Sparrow Fighter (Kestrel) | nozzle | mid×0.07129999999999999 | 0.2122 | +0.240, +0.076, +0.228 |
| Socket_UR | R35_p003 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.075 | 0.0302 | +0.055, +0.055, +0.120 |
| Wing_LL | SFF_p010 | SF Fighter (Shrike/Dart) | wing | long×0.23 | 0.0148 | -0.158, +0.067, -0.100 |
| Nozzle_LL | SPW_p017 | Sparrow Fighter (Kestrel) | nozzle | mid×0.07129999999999999 | 0.2122 | -0.229, +0.075, -0.135 |
| Socket_LL | R35_p003 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.075 | 0.0302 | -0.055, +0.055, -0.050 |
| Wing_LR | SFF_p010 | SF Fighter (Shrike/Dart) | wing | long×0.23 | 0.0148 | +0.158, +0.067, -0.100 |
| Nozzle_LR | SPW_p017 | Sparrow Fighter (Kestrel) | nozzle | mid×0.07129999999999999 | 0.2122 | +0.229, +0.075, -0.135 |
| Socket_LR | R35_p003 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.075 | 0.0302 | +0.055, +0.055, -0.050 |

## JP02 — Kite Needle (Light)

**Design rationale.** Pod-on-spar layout: each Sparrow needle spar carries a slim SF-Fighter nacelle as the 'blade turbine' body with an R35 bell piston as the actual nozzle, so the pod owns a real throat (bible rule 3). The R35 hatch is the smallest back plate that still hides the spar roots; Sparrow oval pads are the socket read.

**Particle treatment.** Shared grammar, Light profile, but emitter sits at the bell lip 0.14 m aft of the pod — the longest nozzle-to-body distance in the set, which lets the ribbon start clear of the armor. Intake mouths stay material-only (no reverse emitter).

**Files.** `mockups/JP02_KiteNeedle.blend` · renders: `renders/JP02_KiteNeedle_rear34.png`, `renders/JP02_KiteNeedle_rear.png`, `renders/JP02_KiteNeedle_side.png`, `renders/JP02_KiteNeedle_hero.png`, `renders/JP02_KiteNeedle_top.png`, `renders/JP02_KiteNeedle_sheet.png`

**Emitters.** `JetEmitter_UL` at (-0.227, +0.081, +0.175) → dir (-0.17, +0.94, -0.28), throat r=0.031; `JetEmitter_UR` at (+0.227, +0.081, +0.175) → dir (+0.17, +0.94, -0.28), throat r=0.031; `JetEmitter_LL` at (-0.232, +0.082, -0.118) → dir (-0.17, +0.94, -0.28), throat r=0.031; `JetEmitter_LR` at (+0.232, +0.082, -0.118) → dir (+0.17, +0.94, -0.28), throat r=0.031

| Object | Library part | Source ship | Role | Fit | Scale | Root-relative loc (m) |
|---|---|---|---|---|---|---|
| R35_p009_back plate (R35 hatch) | R35_p009 | R35 Dropship (Caravan R-35) | back plate (R35 hatch) | long×0.26 | 0.0859 | +0.000, +0.020, +0.030 |
| Seam | primitive_cube | authored primitive | energy seam | size 0.010×0.006×0.220 | — | +0.000, +0.050, +0.030 |
| Wing_UL | SPW_p015 | Sparrow Fighter (Kestrel) | wing | long×0.18 | 0.0589 | -0.143, +0.061, +0.144 |
| Socket_UL | SPW_p045 | Sparrow Fighter (Kestrel) | socket/actuator | long×0.07 | 0.0822 | -0.060, +0.050, +0.110 |
| Pod_UL | SFF_p005 | SF Fighter (Shrike/Dart) | turbine pod (SFF nacelle) | long×0.24 | 0.0352 | -0.229, +0.090, +0.173 |
| Bell_UL | R35_p041 | R35 Dropship (Caravan R-35) | nozzle bell | mid×0.06820000000000001 | 0.5912 | -0.249, +0.204, +0.139 |
| Wing_UR | SPW_p015 | Sparrow Fighter (Kestrel) | wing | long×0.18 | 0.0589 | +0.143, +0.061, +0.144 |
| Socket_UR | SPW_p045 | Sparrow Fighter (Kestrel) | socket/actuator | long×0.07 | 0.0822 | +0.060, +0.050, +0.110 |
| Pod_UR | SFF_p005 | SF Fighter (Shrike/Dart) | turbine pod (SFF nacelle) | long×0.24 | 0.0352 | +0.229, +0.090, +0.173 |
| Bell_UR | R35_p041 | R35 Dropship (Caravan R-35) | nozzle bell | mid×0.06820000000000001 | 0.5912 | +0.249, +0.204, +0.139 |
| Wing_LL | SPW_p015 | Sparrow Fighter (Kestrel) | wing | long×0.18 | 0.0589 | -0.145, +0.061, -0.088 |
| Socket_LL | SPW_p045 | Sparrow Fighter (Kestrel) | socket/actuator | long×0.07 | 0.0822 | -0.060, +0.050, -0.060 |
| Pod_LL | SFF_p005 | SF Fighter (Shrike/Dart) | turbine pod (SFF nacelle) | long×0.24 | 0.0352 | -0.233, +0.091, -0.121 |
| Bell_LL | R35_p041 | R35 Dropship (Caravan R-35) | nozzle bell | mid×0.06820000000000001 | 0.5912 | -0.254, +0.204, -0.155 |
| Wing_LR | SPW_p015 | Sparrow Fighter (Kestrel) | wing | long×0.18 | 0.0589 | +0.145, +0.061, -0.088 |
| Socket_LR | SPW_p045 | Sparrow Fighter (Kestrel) | socket/actuator | long×0.07 | 0.0822 | +0.060, +0.050, -0.060 |
| Pod_LR | SFF_p005 | SF Fighter (Shrike/Dart) | turbine pod (SFF nacelle) | long×0.24 | 0.0352 | +0.233, +0.091, -0.121 |
| Bell_LR | R35_p041 | R35 Dropship (Caravan R-35) | nozzle bell | mid×0.06820000000000001 | 0.5912 | +0.254, +0.204, -0.155 |

## JP03 — Kite Gill (Light)

**Design rationale.** Square-section R35 ducts give the Light class a rectangular exhaust signature that is unmistakable in silhouette; Sparrow fin blades supply a solid root for the R35 ring sockets; a stack of five SF-Fighter louvres on the spine block is the single heat-gill key (bible allows one energy seam — the seam is the short strip above the gills).

**Particle treatment.** Shared grammar with a rectangular throat: HeatCore keeps its 4° cone but the throat disc is masked to the duct aspect (1.1:1), SmokeWisps unchanged; louvres get emissive heat-scorch in the G vertex channel, not particles.

**Files.** `mockups/JP03_KiteGill.blend` · renders: `renders/JP03_KiteGill_rear34.png`, `renders/JP03_KiteGill_rear.png`, `renders/JP03_KiteGill_side.png`, `renders/JP03_KiteGill_hero.png`, `renders/JP03_KiteGill_top.png`, `renders/JP03_KiteGill_sheet.png`

**Emitters.** `JetEmitter_UL` at (-0.262, +0.249, +0.194) → dir (-0.23, +0.93, -0.28), throat r=0.031; `JetEmitter_UR` at (+0.262, +0.249, +0.194) → dir (+0.23, +0.93, -0.28), throat r=0.031; `JetEmitter_LL` at (-0.270, +0.250, -0.205) → dir (-0.23, +0.93, -0.28), throat r=0.031; `JetEmitter_LR` at (+0.270, +0.250, -0.205) → dir (+0.23, +0.93, -0.28), throat r=0.031

| Object | Library part | Source ship | Role | Fit | Scale | Root-relative loc (m) |
|---|---|---|---|---|---|---|
| SPW_p034_spine block | SPW_p034 | Sparrow Fighter (Kestrel) | spine block | long×0.22 | 0.0871 | +0.000, +0.030, +0.030 |
| Gill_0 | SFF_p032 | SF Fighter (Shrike/Dart) | heat gill (SFF louvre) | long×0.11 | 0.0631 | +0.000, +0.095, +0.100 |
| Gill_1 | SFF_p032 | SF Fighter (Shrike/Dart) | heat gill (SFF louvre) | long×0.11 | 0.0631 | +0.000, +0.095, +0.065 |
| Gill_2 | SFF_p032 | SF Fighter (Shrike/Dart) | heat gill (SFF louvre) | long×0.11 | 0.0631 | +0.000, +0.095, +0.030 |
| Gill_3 | SFF_p032 | SF Fighter (Shrike/Dart) | heat gill (SFF louvre) | long×0.11 | 0.0631 | +0.000, +0.095, -0.005 |
| Gill_4 | SFF_p032 | SF Fighter (Shrike/Dart) | heat gill (SFF louvre) | long×0.11 | 0.0631 | +0.000, +0.095, -0.040 |
| Seam | primitive_cube | authored primitive | energy seam | size 0.006×0.006×0.100 | — | +0.000, +0.075, +0.130 |
| Wing_UL | SPW_p019 | Sparrow Fighter (Kestrel) | wing | long×0.24 | 0.0388 | -0.147, +0.055, +0.200 |
| Nozzle_UL | R35_p035 | R35 Dropship (Caravan R-35) | nozzle | mid×0.0775 | 0.3218 | -0.215, +0.061, +0.250 |
| Socket_UL | R35_p022 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.06 | 0.0947 | -0.050, +0.045, +0.130 |
| Wing_UR | SPW_p019 | Sparrow Fighter (Kestrel) | wing | long×0.24 | 0.0388 | +0.147, +0.055, +0.200 |
| Nozzle_UR | R35_p035 | R35 Dropship (Caravan R-35) | nozzle | mid×0.0775 | 0.3218 | +0.215, +0.061, +0.250 |
| Socket_UR | R35_p022 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.06 | 0.0947 | +0.050, +0.045, +0.130 |
| Wing_LL | SPW_p019 | Sparrow Fighter (Kestrel) | wing | long×0.24 | 0.0388 | -0.151, +0.055, -0.103 |
| Nozzle_LL | R35_p035 | R35 Dropship (Caravan R-35) | nozzle | mid×0.0775 | 0.3218 | -0.223, +0.062, -0.148 |
| Socket_LL | R35_p022 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.06 | 0.0947 | -0.050, +0.045, -0.040 |
| Wing_LR | SPW_p019 | Sparrow Fighter (Kestrel) | wing | long×0.24 | 0.0388 | +0.151, +0.055, -0.103 |
| Nozzle_LR | R35_p035 | R35 Dropship (Caravan R-35) | nozzle | mid×0.0775 | 0.3218 | +0.223, +0.062, -0.148 |
| Socket_LR | R35_p022 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.06 | 0.0947 | +0.050, +0.045, -0.040 |

## JP04 — Roamer Delta (Medium)

**Design rationale.** Closest to the approved V3 Medium in plan: four R35 wing strakes as true delta foils, F3 octagonal bells as the throat mass, R35 fork yokes as the actuator triangle, and three stacked Sparrow stabiliser blocks as a segmented spine (bible: Medium spine must stay segmented). R35 vent shells give the two large scapular panels.

**Particle treatment.** Shared grammar, Medium profile: throat 0.045 m, tiled two-stack ribbon (UL+LL share a strand pair per side), GroundWash on lower foils. Octagonal bells take the scorch ring at SCORCH_OUTER 2.3× throat.

**Files.** `mockups/JP04_RoamerDelta.blend` · renders: `renders/JP04_RoamerDelta_rear34.png`, `renders/JP04_RoamerDelta_rear.png`, `renders/JP04_RoamerDelta_side.png`, `renders/JP04_RoamerDelta_hero.png`, `renders/JP04_RoamerDelta_top.png`, `renders/JP04_RoamerDelta_sheet.png`

**Emitters.** `JetEmitter_UL` at (-0.288, +0.156, +0.196) → dir (-0.21, +0.93, -0.30), throat r=0.045; `JetEmitter_UR` at (+0.288, +0.156, +0.196) → dir (+0.21, +0.93, -0.30), throat r=0.045; `JetEmitter_LL` at (-0.292, +0.156, -0.169) → dir (-0.21, +0.93, -0.30), throat r=0.045; `JetEmitter_LR` at (+0.292, +0.156, -0.169) → dir (+0.21, +0.93, -0.30), throat r=0.045

| Object | Library part | Source ship | Role | Fit | Scale | Root-relative loc (m) |
|---|---|---|---|---|---|---|
| Vertebra_0 | SPW_p009 | Sparrow Fighter (Kestrel) | segmented spine | long×0.095 | 0.0490 | +0.000, +0.050, +0.130 |
| Vertebra_1 | SPW_p009 | Sparrow Fighter (Kestrel) | segmented spine | long×0.095 | 0.0490 | +0.000, +0.050, +0.030 |
| Vertebra_2 | SPW_p009 | Sparrow Fighter (Kestrel) | segmented spine | long×0.095 | 0.0490 | +0.000, +0.050, -0.070 |
| Scapula_L (+mirror) | R35_p020 | R35 Dropship (Caravan R-35) | scapular shell | long×0.2 | 0.0578 | +0.120, +0.020, +0.090 |
| Seam | primitive_cube | authored primitive | energy seam | size 0.010×0.006×0.300 | — | +0.000, +0.095, +0.030 |
| Wing_UL | R35_p005 | R35 Dropship (Caravan R-35) | wing | long×0.26 | 0.0380 | -0.185, +0.068, +0.179 |
| Nozzle_UL | F3_p017 | F3 Corvette (Havoc/Rook) | nozzle | mid×0.108 | 0.0455 | -0.270, +0.074, +0.222 |
| Socket_UL | R35_p003 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.09 | 0.0363 | -0.070, +0.060, +0.120 |
| Wing_UR | R35_p005 | R35 Dropship (Caravan R-35) | wing | long×0.26 | 0.0380 | +0.185, +0.068, +0.179 |
| Nozzle_UR | F3_p017 | F3 Corvette (Havoc/Rook) | nozzle | mid×0.108 | 0.0455 | +0.270, +0.074, +0.222 |
| Socket_UR | R35_p003 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.09 | 0.0363 | +0.070, +0.060, +0.120 |
| Wing_LL | R35_p005 | R35 Dropship (Caravan R-35) | wing | long×0.26 | 0.0380 | -0.188, +0.068, -0.104 |
| Nozzle_LL | F3_p017 | F3 Corvette (Havoc/Rook) | nozzle | mid×0.108 | 0.0455 | -0.274, +0.074, -0.143 |
| Socket_LL | R35_p003 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.09 | 0.0363 | -0.070, +0.060, -0.050 |
| Wing_LR | R35_p005 | R35 Dropship (Caravan R-35) | wing | long×0.26 | 0.0380 | +0.188, +0.068, -0.104 |
| Nozzle_LR | F3_p017 | F3 Corvette (Havoc/Rook) | nozzle | mid×0.108 | 0.0455 | +0.274, +0.074, -0.143 |
| Socket_LR | R35_p003 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.09 | 0.0363 | +0.070, +0.060, -0.050 |

## JP05 — Roamer Nacelle (Medium)

**Design rationale.** The Sparrow's own four engine nacelles as foil pods — the only parts in the fleet that already carry an intake, a throat and bevelled panelling. Sparrow pylon brackets and needle spars hang them off an R35 hatch plate; Sparrow coolant pipes tie pods to spine so the mechanism reads as one system.

**Particle treatment.** Shared grammar, Medium profile. Emitter at the nacelle tail; the hollow intake is lit by the emissive Signal material only. This is the mockup where an EngineLight-style point light at each throat pays off most (deep pod interiors).

**Files.** `mockups/JP05_RoamerNacelle.blend` · renders: `renders/JP05_RoamerNacelle_rear34.png`, `renders/JP05_RoamerNacelle_rear.png`, `renders/JP05_RoamerNacelle_side.png`, `renders/JP05_RoamerNacelle_hero.png`, `renders/JP05_RoamerNacelle_top.png`, `renders/JP05_RoamerNacelle_sheet.png`

**Emitters.** `JetEmitter_UL` at (-0.188, +0.180, +0.127) → dir (-0.19, +0.94, -0.28), throat r=0.045; `JetEmitter_UR` at (+0.188, +0.180, +0.127) → dir (+0.19, +0.94, -0.28), throat r=0.045; `JetEmitter_LL` at (-0.190, +0.181, -0.128) → dir (-0.19, +0.94, -0.28), throat r=0.045; `JetEmitter_LR` at (+0.190, +0.181, -0.128) → dir (+0.19, +0.94, -0.28), throat r=0.045

| Object | Library part | Source ship | Role | Fit | Scale | Root-relative loc (m) |
|---|---|---|---|---|---|---|
| R35_p009_back plate (R35 hatch) | R35_p009 | R35 Dropship (Caravan R-35) | back plate (R35 hatch) | long×0.28 | 0.0925 | +0.000, +0.025, +0.040 |
| Pipe_L (+mirror) | SPW_p012 | Sparrow Fighter (Kestrel) | coolant pipe | long×0.22 | 0.0960 | +0.060, +0.075, +0.020 |
| Seam | primitive_cube | authored primitive | energy seam | size 0.010×0.006×0.240 | — | +0.000, +0.062, +0.040 |
| Wing_UL | SPW_p016 | Sparrow Fighter (Kestrel) | wing | long×0.13 | 0.0425 | -0.139, +0.067, +0.147 |
| Nozzle_UL | SPW_p001 | Sparrow Fighter (Kestrel) | nozzle | long×0.24 | 0.0474 | -0.166, +0.070, +0.160 |
| Socket_UL | SPW_p028 | Sparrow Fighter (Kestrel) | socket/actuator | long×0.09 | 0.0487 | -0.080, +0.060, +0.120 |
| Wing_UR | SPW_p016 | Sparrow Fighter (Kestrel) | wing | long×0.13 | 0.0425 | +0.139, +0.067, +0.147 |
| Nozzle_UR | SPW_p001 | Sparrow Fighter (Kestrel) | nozzle | long×0.24 | 0.0474 | +0.166, +0.070, +0.160 |
| Socket_UR | SPW_p028 | Sparrow Fighter (Kestrel) | socket/actuator | long×0.09 | 0.0487 | +0.080, +0.060, +0.120 |
| Wing_LL | SPW_p016 | Sparrow Fighter (Kestrel) | wing | long×0.13 | 0.0425 | -0.140, +0.067, -0.084 |
| Nozzle_LL | SPW_p001 | Sparrow Fighter (Kestrel) | nozzle | long×0.24 | 0.0474 | -0.168, +0.070, -0.095 |
| Socket_LL | SPW_p028 | Sparrow Fighter (Kestrel) | socket/actuator | long×0.09 | 0.0487 | -0.080, +0.060, -0.060 |
| Wing_LR | SPW_p016 | Sparrow Fighter (Kestrel) | wing | long×0.13 | 0.0425 | +0.140, +0.067, -0.084 |
| Nozzle_LR | SPW_p001 | Sparrow Fighter (Kestrel) | nozzle | long×0.24 | 0.0474 | +0.168, +0.070, -0.095 |
| Socket_LR | SPW_p028 | Sparrow Fighter (Kestrel) | socket/actuator | long×0.09 | 0.0487 | +0.080, +0.060, -0.060 |

## JP06 — Roamer Twin-Stack (Medium)

**Design rationale.** Two tiled foil stacks per side made from F3 corvette wing slabs (widened 1.5×), R35 engine rings as the throats (a ring, not a bell — the dark hole is the read), R35 gear knuckles as pivots, and the R35 concentric dish as the spine hub. Sparrow oval pads mark the scapular sockets.

**Particle treatment.** Shared grammar, Medium profile; ring throats mean the HeatCore starts 20 mm inside the ring so the hole stays dark at rest. The two stacks per side are the natural home for the WakePresentationProfile 'two tiled stacks' strand pairing.

**Files.** `mockups/JP06_RoamerTwinStack.blend` · renders: `renders/JP06_RoamerTwinStack_rear34.png`, `renders/JP06_RoamerTwinStack_rear.png`, `renders/JP06_RoamerTwinStack_side.png`, `renders/JP06_RoamerTwinStack_hero.png`, `renders/JP06_RoamerTwinStack_top.png`, `renders/JP06_RoamerTwinStack_sheet.png`

**Emitters.** `JetEmitter_UL` at (-0.286, +0.133, +0.143) → dir (-0.17, +0.94, -0.28), throat r=0.045; `JetEmitter_UR` at (+0.286, +0.133, +0.143) → dir (+0.17, +0.94, -0.28), throat r=0.045; `JetEmitter_LL` at (-0.287, +0.133, -0.109) → dir (-0.17, +0.94, -0.28), throat r=0.045; `JetEmitter_LR` at (+0.287, +0.133, -0.109) → dir (+0.17, +0.94, -0.28), throat r=0.045

| Object | Library part | Source ship | Role | Fit | Scale | Root-relative loc (m) |
|---|---|---|---|---|---|---|
| R35_p011_spine dish | R35_p011 | R35 Dropship (Caravan R-35) | spine dish | long×0.2 | 0.1424 | +0.000, +0.040, +0.030 |
| Socket_L (+mirror) | SPW_p046 | Sparrow Fighter (Kestrel) | scapular socket pad | long×0.12 | 0.1409 | +0.100, +0.015, +0.110 |
| Seam | primitive_cube | authored primitive | energy seam | size 0.010×0.006×0.260 | — | +0.000, +0.075, +0.030 |
| Wing_UL | F3_p003 | F3 Corvette (Havoc/Rook) | wing | long×0.24 | 0.0065 | -0.194, +0.060, +0.137 |
| Nozzle_UL | R35_p022 | R35 Dropship (Caravan R-35) | nozzle | mid×0.11699999999999999 | 0.1894 | -0.274, +0.067, +0.163 |
| Socket_UL | R35_p031 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.08 | 0.1504 | -0.080, +0.050, +0.100 |
| Wing_UR | F3_p003 | F3 Corvette (Havoc/Rook) | wing | long×0.24 | 0.0065 | +0.194, +0.060, +0.137 |
| Nozzle_UR | R35_p022 | R35 Dropship (Caravan R-35) | nozzle | mid×0.11699999999999999 | 0.1894 | +0.274, +0.067, +0.163 |
| Socket_UR | R35_p031 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.08 | 0.1504 | +0.080, +0.050, +0.100 |
| Wing_LL | F3_p003 | F3 Corvette (Havoc/Rook) | wing | long×0.24 | 0.0065 | -0.194, +0.060, -0.065 |
| Nozzle_LL | R35_p022 | R35 Dropship (Caravan R-35) | nozzle | mid×0.11699999999999999 | 0.1894 | -0.275, +0.067, -0.089 |
| Socket_LL | R35_p031 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.08 | 0.1504 | -0.080, +0.050, -0.030 |
| Wing_LR | F3_p003 | F3 Corvette (Havoc/Rook) | wing | long×0.24 | 0.0065 | +0.194, +0.060, -0.065 |
| Nozzle_LR | R35_p022 | R35 Dropship (Caravan R-35) | nozzle | mid×0.11699999999999999 | 0.1894 | +0.275, +0.067, -0.089 |
| Socket_LR | R35_p031 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.08 | 0.1504 | +0.080, +0.050, -0.030 |

## JP07 — Roamer Intake (Medium)

**Design rationale.** SF-Fighter intake ducts as foil bodies — their slot vents are the heat gills for free — with Sparrow flared nozzles, R35 rings as root sockets, F3 gussets as the actuator triangle and the F3 dorsal spar as a flat spine.

**Particle treatment.** Shared grammar, Medium profile. Slot vents carry scorch (G channel) and edge wear (B channel); no extra emitters.

**Files.** `mockups/JP07_RoamerIntake.blend` · renders: `renders/JP07_RoamerIntake_rear34.png`, `renders/JP07_RoamerIntake_rear.png`, `renders/JP07_RoamerIntake_side.png`, `renders/JP07_RoamerIntake_hero.png`, `renders/JP07_RoamerIntake_top.png`, `renders/JP07_RoamerIntake_sheet.png`

**Emitters.** `JetEmitter_UL` at (-0.319, +0.278, +0.147) → dir (-0.21, +0.93, -0.30), throat r=0.045; `JetEmitter_UR` at (+0.319, +0.278, +0.147) → dir (+0.21, +0.93, -0.30), throat r=0.045; `JetEmitter_LL` at (-0.322, +0.278, -0.197) → dir (-0.21, +0.93, -0.30), throat r=0.045; `JetEmitter_LR` at (+0.322, +0.278, -0.197) → dir (+0.21, +0.93, -0.30), throat r=0.045

| Object | Library part | Source ship | Role | Fit | Scale | Root-relative loc (m) |
|---|---|---|---|---|---|---|
| F3_p026_spine spar (F3) | F3_p026 | F3 Corvette (Havoc/Rook) | spine spar (F3) | long×0.34 | 0.0289 | +0.000, +0.050, +0.030 |
| Gusset_L (+mirror) | F3_p042 | F3 Corvette (Havoc/Rook) | actuator gusset | long×0.1 | 0.0283 | +0.090, +0.030, +0.100 |
| Seam | primitive_cube | authored primitive | energy seam | size 0.010×0.006×0.300 | — | +0.000, +0.085, +0.030 |
| Wing_UL | SFF_p014 | SF Fighter (Shrike/Dart) | wing | long×0.26 | 0.0492 | -0.188, +0.068, +0.172 |
| Nozzle_UL | SPW_p018 | Sparrow Fighter (Kestrel) | nozzle | mid×0.1035 | 0.3081 | -0.275, +0.078, +0.211 |
| Socket_UL | R35_p022 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.07 | 0.1105 | -0.070, +0.055, +0.120 |
| Wing_UR | SFF_p014 | SF Fighter (Shrike/Dart) | wing | long×0.26 | 0.0492 | +0.188, +0.068, +0.172 |
| Nozzle_UR | SPW_p018 | Sparrow Fighter (Kestrel) | nozzle | mid×0.1035 | 0.3081 | +0.275, +0.078, +0.211 |
| Socket_UR | R35_p022 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.07 | 0.1105 | +0.070, +0.055, +0.120 |
| Wing_LL | SFF_p014 | SF Fighter (Shrike/Dart) | wing | long×0.26 | 0.0492 | -0.190, +0.068, -0.098 |
| Nozzle_LL | SPW_p018 | Sparrow Fighter (Kestrel) | nozzle | mid×0.1035 | 0.3081 | -0.278, +0.078, -0.133 |
| Socket_LL | R35_p022 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.07 | 0.1105 | -0.070, +0.055, -0.050 |
| Wing_LR | SFF_p014 | SF Fighter (Shrike/Dart) | wing | long×0.26 | 0.0492 | +0.190, +0.068, -0.098 |
| Nozzle_LR | SPW_p018 | Sparrow Fighter (Kestrel) | nozzle | mid×0.1035 | 0.3081 | +0.278, +0.078, -0.133 |
| Socket_LR | R35_p022 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.07 | 0.1105 | +0.070, +0.055, -0.050 |

## JP08 — Breaker Broadside (Heavy)

**Design rationale.** Two R35 engine pods laid broadside as macro-wing bodies (the R35 already owns its nozzles through the in-game NozzleSocket pattern), F3 thruster cups as the heavy throats, R35 fork yokes as the actuators, R35 hatch as a 0.40 m back plate. Preserves broadside mass at 15–25 % stow retract.

**Particle treatment.** Shared grammar, Heavy profile: throat 0.072 m, two emitters only, elasticity 0.68 / persistence 1.30 per the Heavy class style; GroundWash on both. The pod slats are the scorch carrier.

**Files.** `mockups/JP08_BreakerBroadside.blend` · renders: `renders/JP08_BreakerBroadside_rear34.png`, `renders/JP08_BreakerBroadside_rear.png`, `renders/JP08_BreakerBroadside_side.png`, `renders/JP08_BreakerBroadside_hero.png`, `renders/JP08_BreakerBroadside_top.png`, `renders/JP08_BreakerBroadside_sheet.png`

**Emitters.** `JetEmitter_L` at (-0.317, +0.161, +0.028) → dir (-0.11, +0.95, -0.29), throat r=0.072; `JetEmitter_R` at (+0.317, +0.161, +0.028) → dir (+0.11, +0.95, -0.29), throat r=0.072

| Object | Library part | Source ship | Role | Fit | Scale | Root-relative loc (m) |
|---|---|---|---|---|---|---|
| R35_p009_back plate (R35 hatch) | R35_p009 | R35 Dropship (Caravan R-35) | back plate (R35 hatch) | long×0.4 | 0.1322 | +0.000, +0.050, +0.020 |
| Yoke_L (+mirror) | R35_p003 | R35 Dropship (Caravan R-35) | fork yoke actuator | long×0.16 | 0.0645 | +0.130, +0.050, +0.050 |
| Seam | primitive_cube | authored primitive | energy seam | size 0.014×0.006×0.340 | — | +0.000, +0.110, +0.020 |
| Wing_L | R35_p001 | R35 Dropship (Caravan R-35) | wing | long×0.42 | 0.0752 | -0.240, +0.060, +0.055 |
| Nozzle_L | F3_p011 | F3 Corvette (Havoc/Rook) | nozzle | mid×0.16559999999999997 | 0.0367 | -0.305, +0.060, +0.058 |
| Wing_R | R35_p001 | R35 Dropship (Caravan R-35) | wing | long×0.42 | 0.0752 | +0.240, +0.060, +0.055 |
| Nozzle_R | F3_p011 | F3 Corvette (Havoc/Rook) | nozzle | mid×0.16559999999999997 | 0.0367 | +0.305, +0.060, +0.058 |

## JP09 — Breaker Slab (Heavy)

**Design rationale.** F3 corvette wing slabs (widened 1.7×) as two macro wings carrying F3 box engine housings as rectangular throats; R35 yokes grip the roots; an F3 T-block is the spine; three SF-Fighter louvres per side are the heat key.

**Particle treatment.** Shared grammar, Heavy profile; rectangular throat masks like JP03 but at 0.072 m. Louvres emissive, not particulate.

**Files.** `mockups/JP09_BreakerSlab.blend` · renders: `renders/JP09_BreakerSlab_rear34.png`, `renders/JP09_BreakerSlab_rear.png`, `renders/JP09_BreakerSlab_side.png`, `renders/JP09_BreakerSlab_hero.png`, `renders/JP09_BreakerSlab_top.png`, `renders/JP09_BreakerSlab_sheet.png`

**Emitters.** `JetEmitter_L` at (-0.354, +0.177, +0.033) → dir (-0.10, +0.96, -0.27), throat r=0.072; `JetEmitter_R` at (+0.354, +0.177, +0.033) → dir (+0.10, +0.96, -0.27), throat r=0.072

| Object | Library part | Source ship | Role | Fit | Scale | Root-relative loc (m) |
|---|---|---|---|---|---|---|
| F3_p039_spine T-block (F3) | F3_p039 | F3 Corvette (Havoc/Rook) | spine T-block (F3) | long×0.24 | 0.0222 | +0.000, +0.030, +0.020 |
| Gill_0_L (+mirror) | SFF_p033 | SF Fighter (Shrike/Dart) | heat gill (SFF louvre) | long×0.1 | 0.0574 | +0.050, +0.090, +0.120 |
| Gill_1_L (+mirror) | SFF_p033 | SF Fighter (Shrike/Dart) | heat gill (SFF louvre) | long×0.1 | 0.0574 | +0.090, +0.090, +0.120 |
| Gill_2_L (+mirror) | SFF_p033 | SF Fighter (Shrike/Dart) | heat gill (SFF louvre) | long×0.1 | 0.0574 | +0.130, +0.090, +0.120 |
| Seam | primitive_cube | authored primitive | energy seam | size 0.014×0.006×0.260 | — | +0.000, +0.085, +0.000 |
| Wing_L | F3_p003 | F3 Corvette (Havoc/Rook) | wing | long×0.34 | 0.0092 | -0.249, +0.067, +0.053 |
| Nozzle_L | F3_p009 | F3 Corvette (Havoc/Rook) | nozzle | long×0.2 | 0.0333 | -0.344, +0.071, +0.062 |
| Socket_L | R35_p003 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.12 | 0.0484 | -0.120, +0.060, +0.040 |
| Wing_R | F3_p003 | F3 Corvette (Havoc/Rook) | wing | long×0.34 | 0.0092 | +0.249, +0.067, +0.053 |
| Nozzle_R | F3_p009 | F3 Corvette (Havoc/Rook) | nozzle | long×0.2 | 0.0333 | +0.344, +0.071, +0.062 |
| Socket_R | R35_p003 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.12 | 0.0484 | +0.120, +0.060, +0.040 |

## JP10 — Breaker Dropship (Heavy)

**Design rationale.** SF-Fighter nacelles scaled up as two faceted macro wings, F3 octagonal bells as throats, R35 drum tanks under the wings for the heavy mass read, R35 gear knuckles as pivots and a Sparrow canopy shell as an opaque scapular hood (trimmed to 0.24 m so it stays a hood, not a box).

**Particle treatment.** Shared grammar, Heavy profile. Drums are inert (no emitter — bible rule 3) and read as heat sinks via scorch only.

**Files.** `mockups/JP10_BreakerDropship.blend` · renders: `renders/JP10_BreakerDropship_rear34.png`, `renders/JP10_BreakerDropship_rear.png`, `renders/JP10_BreakerDropship_side.png`, `renders/JP10_BreakerDropship_hero.png`, `renders/JP10_BreakerDropship_top.png`, `renders/JP10_BreakerDropship_sheet.png`

**Emitters.** `JetEmitter_L` at (-0.338, +0.189, +0.031) → dir (-0.11, +0.95, -0.29), throat r=0.072; `JetEmitter_R` at (+0.338, +0.189, +0.031) → dir (+0.11, +0.95, -0.29), throat r=0.072

| Object | Library part | Source ship | Role | Fit | Scale | Root-relative loc (m) |
|---|---|---|---|---|---|---|
| SPW_p006_scapular hood (Sparrow canopy) | SPW_p006 | Sparrow Fighter (Kestrel) | scapular hood (Sparrow canopy) | long×0.24 | 0.1265 | +0.000, +0.030, +0.070 |
| Drum_L (+mirror) | R35_p018 | R35 Dropship (Caravan R-35) | drum tank | long×0.14 | 0.2835 | +0.070, +0.070, -0.070 |
| Seam | primitive_cube | authored primitive | energy seam | size 0.014×0.006×0.200 | — | +0.000, +0.085, +0.070 |
| Wing_L | SFF_p005 | SF Fighter (Shrike/Dart) | wing | long×0.42 | 0.0616 | -0.239, +0.066, +0.060 |
| Nozzle_L | F3_p017 | F3 Corvette (Havoc/Rook) | nozzle | mid×0.17279999999999998 | 0.0727 | -0.324, +0.070, +0.066 |
| Socket_L | R35_p030 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.12 | 0.1602 | -0.120, +0.060, +0.050 |
| Wing_R | SFF_p005 | SF Fighter (Shrike/Dart) | wing | long×0.42 | 0.0616 | +0.239, +0.066, +0.060 |
| Nozzle_R | F3_p017 | F3 Corvette (Havoc/Rook) | nozzle | mid×0.17279999999999998 | 0.0727 | +0.324, +0.070, +0.066 |
| Socket_R | R35_p030 | R35 Dropship (Caravan R-35) | socket/actuator | long×0.12 | 0.1602 | +0.120, +0.060, +0.050 |
