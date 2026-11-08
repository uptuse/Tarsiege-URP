# LET GRAVITY WAIT — Brand and World Bible

Status: canonical creative direction for implementation, 2026-08-20.

This document replaces branding assumptions inherited from Tarsiege. It does not
change the simulation or declare the current flag implementation final. The public
fiction follows the tested match loop; it does not dictate the objective's eventual
shape. Locked engineering requirements for Drops are maintained in
`docs/LET_GRAVITY_WAIT_DROP_SYSTEM_BUILD_GUIDE.md`.

## 1. Brand foundation

| Element | Direction |
|---|---|
| Title | **LET GRAVITY WAIT** |
| Primary line | **Every surface is movement.** |
| Movement line | **Dive. Drift. Fly.** |
| Category | Momentum combat game |
| Scale target | **64 Riders / 32v32**, subject to the existing measured launch gate |
| Player promise | Cross huge terrain, turn architecture into a route, and win fights without surrendering speed. |
| Emotional target | The joy of finding a line under pressure—and seeing an entire battlefield draw itself in motion. |

The title is always written as `LET GRAVITY WAIT` in display applications and
`Let Gravity Wait` in prose. Do not abbreviate it to LGW in public marketing until
the full name has been established.

### The seven brand rules

1. Movement is not travel between fights. Movement is the fight.
2. The terrain and the interior use one movement language.
3. Speed is expressive, readable, and recoverable—not a veteran-only tax.
4. Technology feels physical: force, weight, heat, recoil, friction, and momentum.
5. The world is serious enough to believe and bright enough to enjoy.
6. Scale creates roles and simultaneous fronts; it must never become anonymous visual noise.
7. Movement leaves a beautiful, readable trace. Players draw the battlefield as they cross it.

Avoid tournament language, extreme-sports language, and military-procurement sludge.
This is a conflict, not a televised sport; a fast game, not a lore lecture.

## 2. The one-sentence game

**Let Gravity Wait is a large-scale team momentum shooter where up to 64 Riders dive,
drift, and fly across open terrain and through fully rideable bases to seize one
central objective.**

Short store description:

> Take the center. Carry the advantage home. Break the base before the enemy can
> score. In Let Gravity Wait, hills are launch ramps, walls are roads, and every
> surface is movement.

### Scale: 64 Riders, one living battlefield

Let Gravity Wait is designed around **64 active Riders, normally 32v32**. This is a
design target, not an unearned launch claim: public store copy may say `64 players`
only after the existing native scale, performance, and community-playtest gates pass.
If the measured shipping cap is lower, preserve the large-scale structure rather than
compressing the game into a small arena.

The Key is the strategic current running through the match, not a magnet that pulls
every Rider into one pile. A full match should sustain several connected fronts:

- the Key run and its escorts;
- interception routes across open terrain;
- Breakers attacking the enemy Generator;
- defenders and repair Riders keeping their Station alive;
- vehicle crews moving squads, cargo, and pressure across the map;
- sensor raids that open blind routes;
- remote Drop fights that make otherwise empty terrain matter.

Players remain free to move between those jobs. The game creates roles through need,
distance, equipment, and changing power state—not through a pre-match class queue.

Scale rules:

1. The whole map is the battlefield; useful action cannot collapse into one room.
2. A player must understand the main run without seeing every fight.
3. Squads and spontaneous groups need useful work away from the Key.
4. Vehicles are a scale system, not optional scenery.
5. Base damage creates a second front, not a maintenance chore.
6. Drops create a third front and force teams to choose how many Riders to commit.
7. HUD, audio, particles, and markers communicate hierarchy instead of rendering 64
   equally loud signals.

Internal creative shorthand:

> **64 Riders. One Key. The whole map is the fight.**

## 3. Primary match: CLAIM

`CLAIM` is the recommended public mode name. In code and early tests, use the neutral
term `Objective` until the physical object has passed playtesting.

### The rule players should understand in one sentence

**Take the one object from the center and bring it home—but your generator must be
online to score.**

### Match loop

1. **Reach** — both teams launch toward the single neutral objective at center.
2. **Take** — one player gains possession; the open-terrain fight becomes a chase.
3. **Run** — the carrier chooses a terrain line while teammates screen, intercept,
   or raid ahead.
4. **Break** — an assault player, usually in a Breaker Frame, shuts down the opposing
   generator before the carrier arrives or during the scoring attempt.
5. **Claim** — possession scores only at the team's home Relay while its generator
   is online.
6. **Recover** — a stopped run puts the object back in play and the route reverses.

The center object may later be a flag, key, device, fragment, or something stranger.
Those are presentation choices. The invariant is one readable object, one carrier,
one destination per team, and a powered scoring condition.

### Why attack a base

The generator is not optional scenery and is not a chore inherited from another
game. It powers the team's ability to complete a Claim.

- Generator online: the home Relay can score.
- Generator offline: the team may carry and defend the objective, but cannot score.
- Generator failure never disables spawning or basic weapons.
- Repair restores the scoring window; it must be fast enough to create a clutch
  recovery, not a long punishment phase.
- The scoring HUD always shows power state before the carrier reaches home.

Sensors make the same loop richer:

- Pulse Sensors provide broad, periodic knowledge of incoming raiders.
- Motion Sensors protect specific high-speed approaches and interior transfers.
- An online sensor network reveals the vehicle carrying a recovered Drop.
- Destroying sensors creates a blind route; it never hides the central objective.
- The objective carrier is always more legible than an ordinary player.

This creates understandable roles without fixed classes: runner, escort, interceptor,
raider, defender, and repair.

### Recommended first prototype scoring

- One neutral objective starts at center.
- A team earns one Claim by bringing it into its home Relay while its generator is
  online.
- Generator destruction blocks completion immediately.
- If power is down, the object remains contestable at the Relay rather than vanishing.
- First to three Claims wins.

Do not add passive score, multiple capture points, crafting, or build phases to the
first proof. The drama should come from routes, possession, and power state.

## 4. Objective vocabulary

Use this language before the art form is locked:

| Function | Player-facing term | VO example |
|---|---|---|
| Neutral object | **the Key** | “Key live.” |
| Center start | **the Center** | “Key reset to center.” |
| Home scorer | **Relay** | “Bring the Key to our Relay.” |
| Successful score | **Claim** | “Claim secured.” |
| Object on ground | **loose** | “Key loose.” |
| Friendly possession | **our run** | “Our run is moving.” |
| Enemy possession | **enemy run** | “Break their run.” |
| Generator disabled | **power down** | “Power down. Relay blocked.” |

`The Key` is intentionally plain and replaceable. A later object design can promote
a more specific proper name without rewriting the mode, UI hierarchy, or rules.

## 5. World premise

Humanity crossed this world by teaching mass to move sideways.

Its old settlement network was built around field engines: generators, relays, and
sensor towers that could redirect weight and preserve momentum across impossible
terrain. Roads became obsolete. Architecture curved. A trained rider could cross a
valley, climb a wall, and leave through the ceiling without stopping.

Then the network fragmented. Regional systems still work, but no longer trust one
another. Each surviving territory recognizes only one portable authorization at a
time: the Key. Whoever connects it to a powered Relay controls the local field
network and the routes, energy, and settlements that depend on it.

Two coalitions now reach each live Key at once. Both believe the world survives only
if they control what happens next.

This premise explains the existing generator, sensors, powered bases, movement armor,
and single contested object. It does not require the map to float, gravity to fail at
random, or the objective to take a specific physical form.

### Tone

- Frontier science fiction, not space opera.
- Hope under pressure, not post-apocalyptic misery.
- Competent people with incompatible answers, not heroes versus monsters.
- Sparse narrative in a match; strong environmental evidence around it.
- Humor comes from confidence, speed, rivalry, and near misses—not quips during grief.

### The launch storyline

Each match is one battle in the same conflict. A dormant sector Station comes back
online and broadcasts a single Key at its geographic center. Gale and Forge arrive
at the same time. The first faction to carry that Key to a powered Relay earns the
right to reconnect the sector to its version of the network.

The campaign unfolds without changing the match rules:

1. **The Stations wake.** Routes and settlements believed permanently isolated begin
   broadcasting again. The Keys appear with them.
2. **The Claims begin.** Gale reconnects sectors locally; Forge links them into a
   central chain. Each success restores real infrastructure and denies the opposing
   network a clean route through the same territory.
3. **The old failure surfaces.** Records inside newly opened Stations show that the
   network did not simply break. It divided itself after receiving incompatible global
   commands. The Keys are not treasure; they are pieces of a deliberately separated
   authorization system.
4. **The conflict sharpens.** Gale reads the separation as proof that no authority can
   be trusted with the whole system. Forge reads it as proof that uncoordinated
   control will destroy it again. Both have evidence. Neither can walk away.

This gives the game a durable conflict rather than a villain to kill. New maps reveal
what the network was built to do, who issued the incompatible commands, and what will
happen if either faction completes the chain. Narrative releases add context, voices,
and consequences; they do not add story-mandated objectives to Claim.

## 6. The teams

### GALE

A federation of remote settlements, salvage crews, and field engineers. Gale argues
that movement infrastructure must remain locally controlled: no distant authority
should be able to turn off a valley, close a route, or decide who gets to leave.

| Element | Direction |
|---|---|
| Match shorthand | **GALE** |
| Colors | Velocity green, deep pine, mineral white |
| Shape language | Open rings, split fins, asymmetric repairs |
| Material read | Field-maintained ceramic, visible reinforcement, clean wear |
| Emblem | An open circle crossed by a rising diagonal wake |
| Motto | **Leave a way through.** |
| Voice | Direct, warm, improvisational |

### FORGE

The remnant institution that maintained the original network. Forge argues that a
shared system cannot survive private control: every local exception weakens the whole,
and only one calibrated authority can keep the field network stable.

| Element | Direction |
|---|---|
| Match shorthand | **FORGE** |
| Colors | Signal orange, burnt umber, hot ivory |
| Shape language | Concentric marks, measured cuts, aligned plates |
| Material read | Calibrated composite, precise seams, controlled heat bloom |
| Emblem | A closed circle divided by a vertical datum line |
| Motto | **Hold the line true.** |
| Voice | Calm, exact, unsentimental |

Neither side has unique movement or weapon stats. Team identity is visual, vocal,
and philosophical. Competitive readability outranks faction camouflage.

## 7. The player

Combatants are **Riders**. They do not pilot vehicles while on foot; they ride force,
terrain, architecture, and their own momentum.

Their equipment is a **Frame**, not a suit, shell, exoskeleton, or class. Public UI
always shows the readable weight first and the chassis name second.

| Weight | Chassis | Read | Purpose |
|---|---|---|---|
| Light | **Kite Frame** | `LIGHT — KITE` | Fastest routes, interception, high-risk runs |
| Medium | **Roamer Frame** | `MEDIUM — ROAMER` | Flexible fighting, escort, general play |
| Heavy | **Breaker Frame** | `HEAVY — BREAKER` | Base breach, generator destruction, explosive pressure |

Do not disguise health, energy, or weapon capacity behind lore. Tooltips state those
differences directly.

### Breaker doctrine

`Heavy` describes mass. **Breaker** describes intent.

The Breaker is not the defensive tank waiting beside its own generator. It is the
offensive commitment Frame: carry speed into the enemy Station, survive the interior
fight, destroy the generator, and keep power down long enough for the run to arrive.
Its weight becomes pressure rather than passivity.

The three-Frame tactical sentence is:

> **Kite takes the line. Roamer clears the way. Breaker cuts the power.**

A Breaker can defend when the match demands it, but loadout copy, key art, tutorial
examples, and VO should present the chassis moving forward. Avoid `tank`, `guardian`,
`bulwark`, and `hold the point` as its primary language.

## 7A. Drops

A **Drop** is a contested technology event in remote terrain. It is not player
insertion, random personal loot, or a second scoring objective. Drops turn quiet parts
of the map into short, legible vehicle fights and unlock one powerful team toy.

### Why Drops happen

When a dormant sector reconnects, the old network ejects sealed technology modules
that it cannot safely authenticate. Field turbulence pushes those modules toward
low-energy **Drop Zones** far from Stations, Relays, and the Crown. Gale and Forge
both possess enough of the old protocol to decode a recovered module at an Armory.

The modules are mass-locked during descent. A Rider cannot carry one. A vehicle cargo
clamp is required to stabilize and transport the crate, giving vehicles a clear job
that supports the match without replacing movement combat.

### The Drop loop

1. **Signal** - the Drop type and landing zone are announced 25 seconds before impact.
2. **Scramble** - teams reach the remote zone by vehicle, Rider route, or both.
3. **Clamp** - a cargo vehicle holds still for two seconds to attach the Tech Crate.
4. **Run** - the carrier is visible to both sensor networks and moves 10 percent slower.
5. **Steal** - destroying the carrier releases the intact crate for either team.
6. **Recover** - deliver the crate to the home Armory load bay and hold for four seconds.
7. **Unlock** - one match-limited Drop item becomes available to that team.

The crate cannot be carried by a Rider, cannot enter a Teleporter, and cannot be
destroyed. If it remains untouched outside a legal route for 60 seconds, it resets to
its Drop Zone. Generator state never disables recovery or an earned unlock.

### Where and how often

- Full 18-20 minute matches schedule Drops near 4:00, 9:00, and 14:00.
- No new Drop begins during overtime or the final two minutes.
- A short match may end after only one or two Drops. Three is the normal maximum.
- Each map authors four to six vehicle-reachable Drop Zones in otherwise quiet terrain.
- A Drop Zone stays at least 250 meters from a Station and outside the Crown and Relay
  exclusion areas.
- Candidate zones must keep projected vehicle travel times within five seconds between
  the two home Hangars.
- The same zone and the same unlock do not repeat until the available pool cycles.

Drop rewards create an advantage, never a Claim. They cannot score, move the Key,
ignore Generator power, or permanently change a team. Their value comes from opening
a route, creating an attack window, or giving the team one memorable plan.

### The six Drop unlocks

| Unlock | Stock and user | Effect | Primary limits |
|---|---|---|---|
| **Siege Charge** | One; Breaker only | Plant on the enemy Generator housing; a successful blast forces it offline | 5-second plant, 8-second alarm, 4-second defender disarm |
| **Teleporter** | One paired kit; Kite or Roamer | Two-way Rider transfer between two destructible nodes | No Breaker, vehicle, Key, crate, Station interior, Crown, or Relay placement |
| **Launch Pad** | One; any Frame | Launches Riders and light vehicles along its placed vector | Both teams may use it; 120-second life; destructible |
| **Field Wall** | One; Roamer or Breaker | Creates a projectile-blocking wall that is also a Drift surface | Outdoor only; both teams may use its surface; 45-second life |
| **Forward Armory** | One; Roamer or Breaker | Temporary team weapon, Rig, ammo, and energy refit point | No Frame changes, full healing, vehicles, or Drop items; 90-second life |
| **Echo Beacon** | One; any Frame | Sends false Rider and vehicle contacts through enemy Sensors | Never imitates the Key or hides real contacts; 45-second life |

### Power and loss rules

- A recovered unlock occupies one team slot at the Armory until checked out.
- Equipping a Drop item consumes the Rider's Rig slot.
- If its carrier dies before deployment, the device falls to the ground for 20 seconds.
- The owning team may recover the fallen device; the enemy may destroy it.
- Siege Charge is the exception to ordinary damage tuning: completion sets the enemy
  Generator to zero health because the Breaker has already won a Drop, vehicle run,
  Station breach, plant, and countdown. Repair may begin immediately after detonation.
- Teleporter nodes last 90 seconds, have a two-second per-Rider cooldown, and cannot
  overlap exclusion volumes. The Key never passes through.
- Launch Pad preserves the game's momentum model rather than setting a canned route.
- Field Wall blocks projectiles and vehicles, but its surface is valid Drift terrain.
- Forward Armory is team-only and internally powered; destroying the Generator does
  not remove it.
- Echo contacts are visually imperfect under close inspection so deception creates a
  decision rather than guaranteed misinformation.

### Drop language

- **Drop inbound: Siege.**
- **Drop landed.**
- **Gale has the Drop.** / **Forge has the Drop.**
- **Drop stolen.**
- **Drop recovered. Teleporter available.**
- **Enemy Siege armed. Generator at risk.**
- **Siege disarmed.**
- **Launch Pad active.**

The complete implementation contract and proof gates are maintained in
`docs/LET_GRAVITY_WAIT_DROP_SYSTEM_BUILD_GUIDE.md`.

## 8. Movement vocabulary

| Verb | Meaning |
|---|---|
| **Dive** | Trade altitude for speed and commit to a line. |
| **Drift** | Preserve and redirect momentum across terrain or field-active structure. |
| **Fly** | Spend frame energy to create or correct airtime. |

`Ski`, `skiing`, `ski-glue`, and `skating` are development terms, not public verbs.
Interior adhesion is not a fourth movement mode. It is Drift continuing onto another
surface. UI may use the descriptive helper `SURFACE LOCK` during onboarding, then
return to `DRIFT` once learned.

Control prompt:

> HOLD DRIFT — CARRY SPEED ACROSS WALLS AND CEILINGS

Movement teaching order:

1. Fly to correct a short jump.
2. Drift down and up one hill.
3. Dive to deliberately gain speed.
4. Chain Dive → Drift → Fly.
5. Continue a Drift through a wall or ceiling transition.

### Movement ribbons: the Wake

Every Rider leaves a short-lived **movement ribbon** behind their Frame. The working
player-facing noun is **Wake**. It is not ordinary jet exhaust and it is not cosmetic
confetti. The Frame's field system makes momentum visible by disturbing suspended
particles and light along the Rider's route.

The Wake serves four purposes at once:

1. **Beauty** — high-speed play paints luminous curves across the terrain and through
   architecture. At 64 players, the landscape becomes a living composition of braided
   routes rather than an empty backdrop.
2. **Motion literacy** — a new player can see how another Rider entered a slope,
   carried speed through a turn, or transferred from floor to wall.
3. **Combat readability** — direction, speed, recent path, team, and route commitment
   remain legible even when the Rider is small against a huge landscape.
4. **Spectacle** — chases, crossings, near misses, and mass launches produce beauty
   directly from play, without scripted cinematics.

The Wake visually conjugates the three movement verbs:

| State | Wake behavior |
|---|---|
| **Dive** | Narrows, brightens, and straightens as gravity loads the line. |
| **Drift** | Hugs the active surface, pools through curves, and throws compression sparks at hard transfers. |
| **Fly** | Opens into hot, turbulent strands with a bright field-engine core. |
| **Release** | Whips free from the surface and briefly records the change of direction. |
| **Maximum speed** | Develops controlled spectral dispersion along the tail; it never becomes a flat rainbow flag. |

Team identity stays anchored nearest the Rider: Gale velocity green and Forge signal
orange. Iridescence grows with speed farther down the ribbon, so beauty never erases
friend-or-foe recognition. A Key carrier adds a thin neutral white-violet core while
retaining the team's outer color. Emblems, Rider markers, and silhouettes remain the
accessibility fallback when color is insufficient.

Particles are secondary punctuation: ground wash close to a surface, sparks under
compression, small vortices at hard carves, and suspended motes disturbed by a passing
Wake. They support the ribbon instead of obscuring it.

Presentation and scale rules:

- Wakes react to actual velocity, acceleration, surface proximity, and movement state;
  they do not animate from input alone.
- The head stays crisp and readable; the aging tail may curl, twist, soften, and break
  into particles.
- Wakes persist long enough to read a route but disappear before the map becomes a
  permanent scribble.
- Distance LOD reduces width, layers, update rate, particles, and lifetime before it
  removes the route entirely.
- The Key carrier, nearby threats, squadmates, and the local Rider receive presentation
  priority under a 64-player budget.
- Quality settings may simplify distant Wakes but must preserve team, direction, and
  approximate speed.
- Wakes never change collision, visibility authority, sensor truth, or movement physics.

The canonical implementation direction lives in
`docs/LET_GRAVITY_WAIT_WAKE_IMPLEMENTATION_PLAYBOOK.md`. The historical
`docs/JETPACK_REWORK.md` is not authority for the Wake and does not authorize a
mechanical backpack redesign.

## 9. Weapons

Weapon names favor immediate function. Fiction belongs in model numbers, flavor text,
and manufacturer markings—not between a new player and a loadout decision.

| Legacy archetype | Public name | Loadout descriptor |
|---|---|---|
| Spinfusor | **Disc Launcher** | Explosive precision disc |
| Chaingun | **Chain Cannon** | Sustained kinetic fire |
| Blaster | **Blaster** | Reliable energy repeater |
| Plasma Rifle | **Plasma Rifle** | Fast energy splash |
| Grenade Launcher | **Grenade Launcher** | Bouncing explosive launcher |
| Laser Rifle | **Laser Rifle** | Long-range charged beam |
| Mortar | **Siege Mortar** | Heavy arcing explosive |
| Missile Launcher | **Missile Launcher** | Tracking anti-air launcher |
| ELF Projector | **Drain Beam** | Energy suppression beam |
| Shocklance | **Shock Lance** | Point-blank burst weapon |
| Repair Tool | **Mender** | Repair and restore systems |
| Targeting Laser | **Marker** | Designate a target or position |
| Hand Grenade | **Burst Grenade** | Timed hand explosive |
| Mine | **Grip Mine** | Proximity surface charge |
| Vehicle Blaster | **Pulse Cannon** | Vehicle energy cannon |
| Havoc Bomb | **Drop Bomb** | Heavy dropped explosive |

The Disc Launcher is the signature silhouette and audio identity of the game. It should
feel understandable to a Tribes veteran without borrowing the name `Spinfusor`.

### Disc Launcher customization

At an Armory, players choose the Disc Launcher's **chassis** and **colorway**
independently. Both choices persist with the player's loadout. They are presentation
only: they never alter damage, projectile size, recoil, timing, ammo, sockets, or any
other simulation value. Team readability continues to come from the Rider's armor and
outline; a weapon colorway never communicates team.

The fifty chassis begin with ten heritage designs: T1 Classic, T2 Classic, T3 Rivals,
Ascend Pathfinder, Ascend Brute, Legions Raider, Legions Sentinel, Aerial Assault,
Vengeance Imperial, and Vengeance Phoenix. The Armory Salvage Program adds Rotorjack,
Cyclone Relay, Sixfold Cradle, Gyre Sentinel, Breach Bell, Bombard Crown, Siege Lantern,
Repulsor Yoke, Longwatch, Needlepoint, Rangefinder, Twin Datum, Ion Loom, Plasma Mantle,
Arc Casket, Helix Bridge, Arsenal Zero, Sunhammer, Talon Circuit, and Concord Forge.
These are visual labels inside the customization picker, not weapon names used in combat
messaging. The salvage chassis reuse recognizable mechanisms from the wider arsenal but
preserve the Disc Launcher's gameplay and animation contract.

The Disc Conversion Arsenal adds twenty complete foreign-receiver guns: Axial Ruptor,
Cagecaster, Rotor Halo, Bristleback, Viper Disc, Chamberwing, Rebound Carbine,
Copperhead, Repulsor Howl, Crown Mortar, Bastion Arc, Flux Carbine, Twin Sun, Phase
Loom, Arc Foundry, Needle Disc, Prism Rail, Lattice Burner, Longshot Halo, and Meridian
Breaker. Unlike the salvage chassis, these do not retain the visible Disc Launcher
receiver. Every conversion uses a different source gun or self-contained turret receiver:
twenty distinct foundations rather than repeated variants of one base. They preserve the
same cosmetic-only gameplay and animation contract.

The ten colorways are Diamond Sword Classic, Blood Eagle Classic, Children of Phoenix,
Starwolf Frontier, Vengeance Imperial, Vengeance Phoenix, Ascend Pathfinder, Ascend
Brute, Rivals Neon, and Aerial Storm. Color is authored by physical part—body shell,
secondary panels, accents, mechanism, polymer, disc, and energy glow—so it maps cleanly
and symmetrically rather than reading as random procedural paint.

## 10. Rigs and deployables

Packs become **Rigs**: one back-mounted system that changes a Rider's tactical role.

| Current function | Public name |
|---|---|
| Ammo Pack | **Reserve Rig** |
| Energy Pack | **Surge Rig** |
| Shield Pack | **Aegis Rig** |
| Repair Pack | **Mend Rig** |
| Jammer Pack | **Hush Rig** |
| Cloak Pack | **Veil Rig** |
| Deploy Inventory Station | **Field Cache** |
| Deploy Turret | **Field Sentry** |
| Deploy Pulse Sensor | **Pulse Beacon** |
| Deploy Motion Sensor | **Trip Sensor** |
| Satchel | **Breach Charge** |

Use `Rig` only for carried frame modules. Use `Field` for a team service placed in the
world. Use `Charge`, `Mine`, or `Sensor` for single-purpose deployables.

## 11. Base vocabulary

| Current function | Public name | Purpose in Claim |
|---|---|---|
| Base | **Station** | Team territory and system hub |
| Generator | **Generator** | Powers the Relay and strategic systems |
| Capture stand | **Relay** | Converts possession into a Claim |
| Inventory station | **Armory** | Loadout, resupply, and Drop recovery |
| Vehicle station | **Hangar** | Vehicle access |
| Base turret | **Sentry** | Automated defense |
| Pulse sensor | **Pulse Sensor** | Broad periodic detection |
| Motion sensor | **Motion Sensor** | Local approach detection |
| Force field | **Field Gate** | Powered route control |

Keep `Generator`, `Sensor`, and `Armory`. They are clear words, and replacing them with
ornate lore would make the base harder to read.

The neutral objective building is **Crown Relay**. This replaces the development name
`The Reliquary`, which directly collides with several active and in-development games.
`Crown` describes its high central chamber; `Relay` explains why teams are there.

## 12. Vehicles

These names are provisional until the surviving vehicle roster is confirmed.

| Current vehicle | Recommended name | Role |
|---|---|---|
| Shrike | **Dart** | Light interceptor |
| Sparrow | **Kestrel** | Fast scout craft |
| Havoc | **Rook** | Heavy gunship |
| Dropship R35 | **Caravan R-35** | Team transport and Drop cargo recovery |

Vehicle names use short birds, shapes, or travel words. Avoid borrowing the old
Tribes vehicle names even when they are ordinary English.

## 13. Maps and locations

Map names should pair a physical feature with weather, light, distance, or a piece of
old infrastructure. They should sound like places Riders named, not fantasy chapters.

Recommended first set:

- **Crown Relay** — central interior movement landmark and objective chamber.
- **Glasswind Basin** — broad open routes with a luminous central Station.
- **White Divide** — pale ridges, hard cross-map cuts, cold visibility.
- **Sable Cut** — warm cliffs, long shadows, exposed approaches.
- **Open Scar** — split terrain with fast transfer lines through the cut.
- **Last Basin** — enclosed horizon, multiple base approaches, readable center.

Route callouts use physical language: `Crown`, `Orbit`, `Spine`, `Cut`, `Bowl`,
`Wall`, `Under`, `High`, `Relay`, and `Generator`. A player moving at speed should
be able to say the callout in one breath.

## 14. Modes and spaces

| Experience | Name | Purpose |
|---|---|---|
| Primary team match | **Claim** | One center object, powered home score |
| Team combat sandbox | **Skirmish** | Fight without the objective loop |
| Solo movement course | **Lines** | Route discovery and time trials |
| Free movement practice | **Open Run** | Learn terrain without match pressure |
| First-play tutorial | **First Flight** | Teach Dive, Drift, Fly, weapons, and Claim |

Claim remains the product-defining mode. The others support onboarding and testing;
they do not turn the game into a collection of unrelated playlists.

## 15. Match language

### Announcer core

- “Key live.”
- “Drop inbound: Siege.”
- “Drop landed.”
- “Gale has the Drop.” / “Forge has the Drop.”
- “Drop stolen.”
- “Drop recovered. Teleporter available.”
- “Enemy Siege armed. Generator at risk.”
- “Siege disarmed.”
- “Launch Pad active.”
- “Gale has the Key.” / “Forge has the Key.”
- “Our run is moving.”
- “Enemy run incoming.”
- “Generator down. Relay blocked.”
- “Generator restored. Relay online.”
- “Breaker in their Station.”
- “Go cut their power.”
- “Key loose.”
- “Claim stopped.”
- “Claim secured.”
- “Final Claim.”

### Medals and feed language

| Event | Name |
|---|---|
| High-speed objective score | **Clean Line** |
| Stop carrier near Relay | **Hard Stop** |
| Take the objective from enemy territory | **Recovery** |
| Destroy generator during a scoring attempt | **Power Cut** |
| Restore generator during a friendly scoring attempt | **Live Wire** |
| Mid-air direct explosive hit | **Airbreak** |
| Kill while surface-locked | **Wall Ride** |
| Escort participation | **Clear Way** |
| Recover a Drop at the Armory | **Last Mile** |
| Steal the enemy-carried Drop | **Tech Thief** |
| Disarm a Siege Charge | **Cold Cut** |

## 16. Visual and audio identity

### Logo

- Wide uppercase wordmark with visible forward spacing.
- `GRAVITY` carries the greatest weight; `WAIT` interrupts or rises from the baseline.
- One open diagonal cut suggests a route continuing through the letters.
- No wings, mountains, crosshairs, shields, or esport crests.

### Color

- Product neutral: midnight blue, mineral white, electric cyan.
- Energy and movement: cyan-white with violet edge heat.
- Acceleration: amber only.
- Danger and shutdown: hot coral.
- Gale team color: velocity green (`#25D982`) over deep pine (`#073D2A`).
- Forge team color: signal orange (`#FF6B2C`) over burnt umber (`#512314`).
- The Key and neutral objectives use white-violet, never yellow or team color.
- Team color is supported by emblems, silhouettes, and shape language for accessibility.
- Team color remains a replaceable trim over readable neutral architecture.

### Sound

- Movement has pitch and airflow before it has UI noise.
- Drift builds a tactile surface note; detachment releases it.
- Fly is hot, pressured, and directional—not a soft sci-fi hum.
- A Wake begins with a close field-pressure sound, then becomes airflow; distant Riders
  should be heard as passing lines, not as 64 looping engines.
- The Disc Launcher gets one unmistakable launch crack, flight tone, and impact body.
- A generator shutdown must be audible across its base and distinct from a kill.
- Claim VO is short enough to hear at full movement speed.

## 17. Writing voice

Use short active verbs and concrete nouns. Prefer `Take the Key` to `Acquire the
authorization artifact`; `Power down` to `Relay functionality compromised`; `Find a
line` to `Utilize traversal opportunities`.

Brand-copy examples:

- **Take the center. Find a line. Get home fast.**
- **The floor ends. Your route doesn't.**
- **Break their power before they break your run.**
- **Speed is not a stat. It is a decision.**
- **Every surface is movement.**

Words to avoid in public copy: skiing, ski-glue, capper, llama, esports, adrenaline,
extreme, operator, metaverse, extraction shooter, hero shooter, and spiritual successor.

## 18. Naming status and clearance

Locked by owner direction:

- Let Gravity Wait
- Every surface is movement.
- Dive. Drift. Fly.
- Drift as the public replacement for skiing
- One central contested object
- A team cannot score while its generator is down
- Generators and sensors remain meaningful base systems
- Gale and Forge as the player-facing team names
- Gale uses velocity green; Forge uses signal orange
- Large-scale warfare designed around 64 Riders / 32v32, with the marketed number gated
  by measured shipping evidence
- Short-lived player movement ribbons as a core beauty and readability system
- Drops as contested remote technology events recovered by vehicle
- Siege Charge, Teleporter, Launch Pad, Field Wall, Forward Armory, and Echo Beacon

Creative-director recommendation pending owner lock:

- Claim, Key, Relay
- Riders and Frames
- Kite, Roamer, and Breaker
- Weapon, Rig, base, vehicle, and map vocabulary above

The dated clearance record is maintained in
`docs/LET_GRAVITY_WAIT_NAME_SCREEN.md`. As of 2026-08-20, `Let Gravity Wait` has a
provisional knock-out pass: no exact marketplace collision, no exact USPTO combined
wordmark result, and no USPTO result containing both `gravity` and `wait`. `GRAVITY`
by itself is crowded in software and entertainment, so this is not a legal opinion or
a guarantee of registration.

Names removed during screening include `Freewake`, `Reliquary`, `Longfall`,
`Sunbreak`, `Skylock`, and `Pulse Carbine`. Major public marks still require an
international database search and attorney review before announcement or filing.

## 19. Player-facing migration map

This is the authoritative terminology map for future UI, content, and presentation
work. Simulation and wire identifiers may retain legacy names until a separately
gated migration is safe; players should not see those names.

| Legacy/development term | Let Gravity Wait term |
|---|---|
| Tarsiege | **Let Gravity Wait** |
| Alpha | **Gale** |
| Beta | **Forge** |
| Neutral flag / carryable objective | **the Key** (working physical form) |
| Capture | **Claim** |
| Flag stand / capture stand | **Relay** |
| Ski / skiing | **Drift / drifting** |
| Ski-glue / glued | **Drift / Surface Lock** |
| Player trail / jet trail | **Movement ribbon / Wake** |
| Player / soldier | **Rider** |
| Armor | **Frame** |
| Light armor | **Light — Kite Frame** |
| Medium armor | **Medium — Roamer Frame** |
| Heavy armor | **Heavy — Breaker Frame** |
| Pack | **Rig** |
| Base | **Station** |
| Inventory Station | **Armory** |
| Vehicle Station | **Hangar** |
| Base Turret | **Sentry** |
| Force Field | **Field Gate** |
| Generator destroyed | **Power down** |
| Generator restored | **Power restored** |
| Flag dropped | **Key loose** |
| Flag returned | **Key reset** |
| Flag captured | **Claim secured** |
| Spinfusor | **Disc Launcher** |
| ELF Projector | **Drain Beam** |

Do not bulk-rename serialized assets or frozen networking symbols as a branding task.
Change display data first, then migrate internal identifiers only when engineering has
an independent reason and a protocol-safe plan.

## 20. Decision hierarchy

When a future decision conflicts with this document, choose in this order:

1. The tested movement and match feel.
2. Immediate player comprehension.
3. Competitive readability.
4. The brand promise.
5. Fictional explanation.

The story earns the game. The game never owes the story a mechanic.
