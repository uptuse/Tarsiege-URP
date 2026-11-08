# Disc Launcher Salvage Program — 20 Kitbash Chassis

## Art direction

These twenty chassis extend the ten heritage Disc Launchers already in the Armory. They are not random mashups. The shared fiction is the **Armory Salvage Program**: field engineers rebuild the same proven disc-launcher fire-control core with mechanisms recovered from the chaingun, mortar, grenade launcher, laser rifle, sniper rifle, and plasma gun.

Every chassis keeps the original grip, trigger, disc, muzzle, `DiscProjectile`, and `DiscTopRailRecoil`. Donor pieces may change the housing and silhouette, but never the weapon's gameplay or animation contract.

## Puzzle-fit grammar

All designs use the same five attachment planes:

| Plane | Location | Structural use |
|---|---|---|
| A — receiver socket | rear, around x -3.2 / z 1.45 | accepts recoil blocks, power chambers, and rear counterweights |
| B — bridge rail | upper center, around x 0.2 / z 2.45 | accepts sights, braces, and longitudinal spines; moves with the authored top rail |
| C — forward fork | front, around x 3.2 / z 1.35 | accepts muzzle cages, range hardware, and disc stabilizers |
| D — side rails | mirrored at y +/-0.62 | accepts paired coils, tanks, heat sinks, or protective cheek plates |
| E — disc collar | coaxial with the disc at x 1.74 / z 1.40 | accepts rings, bearings, and energy-transfer hardware |

Fit rules:

- A donor part must terminate in an authored socket, collar, bridge, end cap, or gusset. No floating parts.
- Donor cut planes overlap their sockets by 8–15%, producing a convincing compression fit and avoiding hairline gaps.
- Side hardware is exactly mirrored. Repeated rings share a common axis and spacing cadence.
- Transition pieces use the adjacent donor's cross-section: round donors receive collars; rectangular donors receive stepped sockets; tapered donors receive wedge gussets.
- The grip/fire-control core remains visually quiet. Complexity grows toward the disc and upper bridge, keeping the first-person hand area readable.
- Materials describe physical roles: body shell, secondary armor panel, accent collar/fastener, exposed metal mechanism, polymer contact surface, disc, and glow conduit.
- Most chassis use one or two donor families. Three donors are reserved for the final flagship chassis.

## Design matrix

### Rotor family — controlled motion and industrial bearings

| # | Chassis | Donor parts | Puzzle-fit construction | Intended read |
|---:|---|---|---|---|
| 11 | **Rotorjack** (`Rotorjack`) | Chaingun `ChaingunStationaryBearing`, `AnimationRing` | Bearing locks into E; the ring seats behind it in a stepped A-to-E tunnel; paired D cheek plates capture both ends | Compact rotary field tool; heavy at the center, clean at the muzzle |
| 12 | **Cyclone Relay** (`CycloneRelay`) | Chaingun `ChaingunOuterCarrierDisc`, `ChaingunOuterRotor` | Two thin carrier discs bookend E; the rotor becomes a short forward drum, joined to C by a keyed hexagonal nose socket | Fast, technical, and visibly balanced around the disc axis |
| 13 | **Sixfold Cradle** (`SixfoldCradle`) | Chaingun `ChaingunOuterCage`, mortar `MortarDonorMechanism.018` | Cage becomes the B bridge; paired mortar collars pin it to D; four identical gussets close the cage-to-body seams | Open mechanical cradle with purposeful negative space |
| 14 | **Gyre Sentinel** (`GyreSentinel`) | Chaingun `Cube.003`, `ChaingunOuterCarrierDisc` | Receiver chunk is normalized into a rear A shell; carrier disc is captured by a broad E guard; a stepped spine bridges them at B | Armored rotary receiver, protective rather than oversized |

### Siege family — chambers, collars, and recoil containment

| # | Chassis | Donor parts | Puzzle-fit construction | Intended read |
|---:|---|---|---|---|
| 15 | **Breach Bell** (`BreachBell`) | Grenade launcher `GrenadeChamberTransition`, `GrenadeBarrel` | Chamber transition forms the C muzzle cup; barrel is split into mirrored D pressure bottles with round end caps | Short, punchy breaching tool with clear pressure hardware |
| 16 | **Bombard Crown** (`BombardCrown`) | Mortar `MortarDonorMechanism.015`, `.022`, `.004` | Three concentric mechanisms step from A toward E; crown wedges tie the largest collar to B | Ceremonial siege mechanism; concentric and extremely legible |
| 17 | **Siege Lantern** (`SiegeLantern`) | Grenade launcher `GrenadeLauncherBody`, mortar `MortarDonorMechanism.012` | Grenade body becomes a top armored lantern at B; mortar collar passes through its lower socket and terminates at E | Box-over-cylinder architecture with a protected glowing core |
| 18 | **Repulsor Yoke** (`RepulsorYoke`) | Mortar `RepulzerShot:RepulzerShot:Gun`, `MortarDonorMechanism.014` | Mortar gun is normalized into two D yoke arms; the collar keys their forward ends into E; rear arms disappear into A sockets | Broad forked siege chassis with load paths visible from rear to disc |

### Precision family — datum lines, optics, and narrow spines

| # | Chassis | Donor parts | Puzzle-fit construction | Intended read |
|---:|---|---|---|---|
| 19 | **Longwatch** (`Longwatch`) | Sniper `bodyMain_low`, `pew_low`, `scope24_low` | Main body becomes a low A receiver; barrel shell rides B in two saddles; scope bridges saddles and ends before C | Long, calm precision silhouette with disciplined horizontal layers |
| 20 | **Needlepoint** (`Needlepoint`) | Laser `LaserBarrel`, `Body5` | Laser barrel is the B datum spine; Body5 is mirrored into slim D stabilizers, each captured by rectangular end sockets | Minimal needle-like launcher with a strong front-to-back sight line |
| 21 | **Rangefinder** (`Rangefinder`) | Sniper `piperino3_low`, `scope9_low`, `frontDet_low` | Piperino becomes a C range housing; scope sits in a recessed B tray; front detail repeats symmetrically as tray clamps | Sensor-forward survey weapon, precise without becoming a rifle |
| 22 | **Twin Datum** (`TwinDatum`) | Laser `Body5`, sniper `piperino2_low` | Two laser bodies form identical D beams; sniper pipe spans A–C at B; four small bridge blocks lock beams to spine | A rigid measuring frame: parallel, symmetric, and deliberately skeletal |

### Flux family — plasma vessels and contained energy paths

| # | Chassis | Donor parts | Puzzle-fit construction | Intended read |
|---:|---|---|---|---|
| 23 | **Ion Loom** (`IonLoom`) | Plasma `Cylinder.015`, `Cube.007` | Cylinder is normalized into a B energy loom; mirrored Cube.007 blocks are D winding housings; collars connect every axis change | Long energized spine woven through two compact side housings |
| 24 | **Plasma Mantle** (`PlasmaMantle`) | Plasma `Cube.002`, `Cylinder.009` | Cube becomes a faceted A mantle; cylinder becomes the E reactor; a tapered throat nests the two volumes | Dense rear shell feeding a round central reactor; no plastic-looking bare tubes |
| 25 | **Arc Casket** (`ArcCasket`) | Plasma `Cube.014`, `Torus.005`, `Torus.006` | Cube is flattened into a B casket; torus pair clamps E from front and rear; four accent latches visibly secure the lid | Contained high-energy equipment with a sealed-serviceable feel |
| 26 | **Helix Bridge** (`HelixBridge`) | Plasma `Cylinder.013`, `Cylinder.014`, `Cube.019` | Cylinders become matched D capacitors; Cube.019 is the B bridge; repeated ring collars route both capacitors into E | Symmetric twin-capacitor launcher with an explicit energy circuit |

### Flagship composites — two systems solved as one structure

| # | Chassis | Donor parts | Puzzle-fit construction | Intended read |
|---:|---|---|---|---|
| 27 | **Arsenal Zero** (`ArsenalZero`) | Chaingun `ChaingunOuterCage`; sniper `bodyBig_low`, `scope24_low` | Cage is an E cradle; sniper body forms A/B armor; scope is sunk into the armor rather than perched above it | Prototype armory demonstrator: mechanical center, precision shell |
| 28 | **Sunhammer** (`Sunhammer`) | Mortar `MortarDonorMechanism.015`; plasma `Cylinder.009`, `Cube.003` | Mortar collar captures the E reactor; plasma cylinder becomes paired D reservoirs; Cube.003 closes A as a tapered power block | Heavy solar siege tool with warm collars and a protected core |
| 29 | **Talon Circuit** (`TalonCircuit`) | Grenade `GrenadeChamberTransition`; laser `LaserBarrel`, `Body5` | Grenade transition forms a split C talon; laser barrel locks into B; mirrored Body5 rails join talon to A | Aggressive forward fork tied together by one precise energy datum |
| 30 | **Concord Forge** (`ConcordForge`) | Chaingun `AnimationRing`; mortar `MortarDonorMechanism.012`; sniper `piperino_low` | Rings nest concentrically at E, sniper pipe is the B spine, and six repeated gussets tie all three systems into A/C | Final masterwork: complex up close, simple in silhouette, visibly assembled around one axis |

## Acceptance criteria

- Twenty editable `.blend` sources and twenty Unity-ready FBX files are produced deterministically from this matrix.
- Every donor object carries `kitbash_source` metadata and every chassis carries its slug and family metadata.
- All new geometry uses the established semantic PBR material roles and therefore inherits Armory colorways cleanly.
- `DiscProjectile` and `DiscTopRailRecoil` remain present and uniquely named in every exported chassis.
- All twenty chassis fit the existing first- and third-person rigs without changing weapon stats, sockets, timing, or camera presentation.
- Unity screenshots show the designs in first person; contact sheets show the full twenty-model comparison.
