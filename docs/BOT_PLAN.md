# Let Gravity Wait — Bot Plan (rev 2)

**Written:** 2026-08-01, after two adversarial review rounds against the working tree.
**Rev 2, same day:** an offline single-player bot lane was added at the user's direction
("playable this week") — see *Offline lane (rev 2 addendum)* below. It supersedes nothing here;
T1/T2 remain the durable programme.
**This document holds sequence, gates and scope boundaries only.**

- Invariants, boundaries and contracts → [`MULTIPLAYER_DESIGN.md`](MULTIPLAYER_DESIGN.md), cited by
  section anchor (`§C2`, `§C16`).
- Decisions and rationale → [`adr/0006-bots-enter-through-the-simulation-boundary.md`](adr/0006-bots-enter-through-the-simulation-boundary.md).
- Multiplayer sequence this plan attaches to → [`MULTIPLAYER_PLAN.md`](MULTIPLAYER_PLAN.md).
- Current commit, compile state, blockers → `STATUS.generated.md`.

**No current-state inventory appears here.** Line references below are anchors for finding code, not
assertions about it; they drift and are not maintained.

---

## Objective and its cost

The product goal is a human plus a bot team against a bot team, with bots that coordinate, fly and use
every system. **This plan does not reach that goal.** Per ADR-0006 the production bot stack is Phase F
work; what is scheduled here is the permanent infrastructure it needs (T1) and the long-lead
locomotion research whose unknowns are independent of networking (T2).

T2 ends with one bot that skis an authored route and clears a competence floor. It does not fight,
coordinate or capture.

---

## Scope boundary

**In scope.** The input seam as two types; team roster and assignment; deterministic spawn allocation;
match start from session lifecycle; local-player identity and static-reset correctness; disposable
locomotion measurement.

**Out of scope, deferred to Phase F with Phase F gates** — including the labelling and backfill
policies the original proposal never addressed: commander and coordination, team blackboard and
perception service, planner selection, combat and aim solving, vehicle use, packs and deployables, the
human command circuit, and any player-count budget.

---

## Sequence

Steps 1–3 are §C16 command work that admits non-human producers; they are not bot-specific and are
sequenced by A2, not by this plan.

### T1 — Permanent infrastructure

1. **A2 prerequisites.** Simulation assembly, tick clock, command-accept stage (§C1, §C3). This plan
   does not schedule them; it depends on them.
2. **`PlayerCommand` and the input producer seam, as two distinct types.** A local unquantized
   `InputSample` produced by the relay or by a scripted actor; a pure `PlayerCommand` carrying tick,
   sequence, quantized controls and action bits. Presentation-only inputs — menu, map, camera zoom —
   stay out of the simulation command.
3. **Edge latching and command generation**, with defined behaviour when several render frames fall
   between ticks and when none fall before catch-up ticks.
4. **Authority-owned roster and team assignment, applied before activation.** Requires a single
   declared source of truth for team; it is currently duplicated across the avatar, health, targetable
   entity, weapon controller, missile lock and any active jammer field. `WeaponController.Initialize`
   is the existing seam. Presentation derives from finalized team state rather than participating in
   the transaction.
5. **Deterministic per-team spawn allocation.** Adding Beta spawn markers is necessary and far from
   sufficient: the current picker rescans the scene per request, uses `UnityEngine.Random`, selects
   with replacement, and performs no occupancy, reservation or clearance check.
6. **Match start from authority/session lifecycle**, with an explicit zero-human policy. It is
   currently coupled to a local-player presentation event.
7. **Identity and statics.** Migrate local-player inference off `RegistryOf<PlayerAvatar>.Items[0]`;
   complete a static-reset audit materially larger than the registry alone; then stable per-avatar
   identity and per-avatar course state, plus a policy preventing non-human runs from writing the
   human profile or awarding progression.
8. **Reserve the vehicle action and control-routing schema.** Seat entry is a §C3 pre-simulation
   transaction; migrating seat gameplay itself is Phase F work and is not attempted here.

### T2 — Locomotion research (disposable)

9. **Measure the motor rather than model it.** `PlayerMotor.Tick` is public and an existing PlayMode
   fixture already drives a bare motor headlessly. Sweep slope × entry speed × heading; bake a
   transition table. There is no scalar "sustainable speed per cell" — speed depends on incoming
   velocity and direction, friction, wish input, carve history, drag, attachment, landing and caps, so
   traversal costs are non-additive and the search state must be lifted accordingly.
10. **Authored route experiments** scored by the measured table, with terrain-derived data as a
    scoring aid only.
11. **One bot that skis a route.**

---

## Gates

| Step | Gate |
|---|---|
| T1.2–3 | A scripted, non-human producer drives an avatar end-to-end through the command path, with quantization and latching under test. |
| T1.4–6 | Two teams spawn to their own bases, simultaneously, with no duplicate allocation; a match starts and completes with zero humans present. |
| T1.7 | A deliberately-planted stale static fails the audit; a non-human run cannot write the human profile. |
| T2.9 | The transition table reproduces measured motor behaviour within a stated tolerance, and re-running it after a ski-constant change re-derives it without hand editing. |
| T2.11 | `BotCompetenceTests` floors pass. |

**Competence is asserted as inequalities against floors, never golden values** — ski-line speed at a
reference ramp bottom, time-to-objective over seeded starts, hit rate against a scripted mover. The
purpose is that a motor regression fails as *"ski-line 22 m/s < floor 45"* rather than as a subjective
report. These tests run on the existing PlayMode movement fixture and do not depend on the practice
course or ghost pipeline.

---

## Constraints that bind this work

- **Locomotion fidelity is not an LOD knob.** §C2 fixes two 120 Hz movement substeps per authoritative
  tick. Distance LOD may reduce planning, sensing and presentation only.
- **No performance conclusion counts before the Phase A1 harness exists** (`MULTIPLAYER_PLAN.md`).
  Cast-count estimates in review are not measurements.
- **Rollout surrogates share the physics scene.** Layer masks stop raycasts, explosions and target
  searches from selecting a surrogate; they do not stop `CharacterController.Move` colliding through
  the layer-collision matrix. Use a dedicated scene, or a rollout layer whose collision matrix admits
  terrain and excludes avatars, vehicles and other surrogates.
- **Ski figures must state their heading assumption.** The speed knee and the turn-rate cap are both
  on *horizontal* speed; fall-line and cross-slope travel give materially different totals for the
  same figure.
- **Identity is never a path or name** (§C8) — validation must not pin resource-name lookups.
- Content is **not** uniformly data-driven: motor tuning is serialized on the component, pack
  behaviour dispatches on substrings, seat weapons live on prefabs, and vehicle definitions carry no
  seats or weapons. Any "new content works automatically" claim is bounded by these.

---

## Offline lane (rev 2 addendum) — single-player bots, shipped ahead of T1/T2

User directive: a playable single-player bot match now, structured for Phase F reuse. Built as
**new files only** under `Assets/Scripts/Runtime/AI/` plus one surgical fix — zero edits to the
active C2/C3 integration lane's files, no scene or forge changes (the director self-installs on
sandbox scene load and forges Beta spawn points at runtime from the Beta `BaseLabel`).

| File | Fate at Phase F |
|---|---|
| `BotIntent.cs` — intent struct + `IBotActuator`; `DirectAvatarActuator` applies via `PlayerAvatar.SetExternalInput`, the same seam `PlayerAvatarCommandApplier` uses | Interface + brains survive; the direct actuator is replaced by a `SimPlayerCommand` producer |
| `BotWorldView.cs` — `IBotWorldView` + offline impl (per-bot `TargetFilter` perception with 4 s memory, `MatchCore.StageFor` objective oracle) | Interface + brains survive; impl rebuilt over C2/C3 queries |
| `BotBrain.cs` / `BotPilot.cs` / `BotAim.cs` — roles, ski/jet heuristics, lead solving, skill-as-perception | Survive |
| `OfflineWorldQuery.cs` — `ISimWorldQuery` over raw Physics, synthetic collider ids | **Disposable.** Exists because `SimColliderRegistry` cannot build for the shipping scene (canonical-manifest blocker) and an unbound `GroundProbe` throws — this is also what makes the human playable offline right now |
| `OfflineBotDirector.cs` — self-installing composition: probe binding, runtime Beta spawns, roster/respawn, difficulty | **Disposable**, replaced by C4 lifecycle |
| `ProgressionHooks.IsPlayerKill` fix — was any-avatar, now `LocalPlayerContext` | Permanent correctness fix (bots were about to farm profile XP) |

Known accepted gaps, all bounded by the current `SimPlayerCommand` surface (fire-held only): no
grenades/mines/packs-toggling/vehicles/loadout changes for bots; `Items[0]` sites unmigrated
(mitigated by spawning bots after the human).

**Verified 2026-08-01 (late), live in-editor:** 6/6 tests green — 4 EditMode
(`OfflineWorldQueryTests`: nearest-first ordering, overlap exclusion, result limits, synthetic-id
validity) and 2 PlayMode (`BotCompetenceTests`: a relay-less prefab avatar driven through the intent
seam receives correct motor input and yaw; the ski floor — >25 m/s on a 30° ramp through the real
motor + probe + offline query). Two live playtests: 8 avatars, match auto-start, roles executing
(capper skiing 45+ m/s cross-map, defender orbiting the stand, battle damage on both teams).
Playtest findings fixed in place: Beta spawn anchor moved from `BaseLabel` (rides the base ROOT at
identity — position is (0,0,0), spawns landed on the map-corner rim and bots fell off the world) to
`FlagStand.For(Team.Beta).RestPosition`; a y &lt; −40 void-rescue teleport added; bots retain their
inert `NetworkObject` (RequireComponent ordering races deferred destruction of dependents).
Unverified: a full breach→cap cycle and long-run stability — both playtest sessions were cut short
by editor domain reloads from the concurrent C-phase integration session, not by bot faults.

## What T2 leaves behind

**Survives into Phase F:** raw waypoint positions, authored route intent, the measured transition
table, and competence thresholds semantically.

**Does not survive, and is not promised to:** the route schema and its annotations — Phase F requires
stable node and edge identity with a schema version, map and collider revision binding, traversal-mode
and armor compatibility, dynamic-blocker behaviour, multi-floor and door and force-field annotations,
reservation capacity for the full roster, and an invalidation policy for measured edge costs. Nor does
the test plumbing: it migrates from direct motor field writes to ticked command execution under
`SimContext`.
