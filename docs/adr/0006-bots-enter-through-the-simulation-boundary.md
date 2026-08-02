# ADR-0006 — Bots enter through the simulation boundary, not beside it

**Status:** Decided · 2026-08-01
**Contract:** [§C1](../MULTIPLAYER_DESIGN.md), [§C3](../MULTIPLAYER_DESIGN.md), [§C15](../MULTIPLAYER_DESIGN.md), [§C16](../MULTIPLAYER_DESIGN.md)

## Context

A bot proposal argued that bot work could run as a parallel workstream ahead of Phase F, on the
grounds that `Tarsiege.Runtime` has no `Unity.Netcode` reference and both test asmdefs can therefore
exercise it today. The claim attached to that argument was that such bots would "join the network path
at Phase F, unchanged."

Two adversarial reviews refuted it. Netcode-freedom is not an exemption: §C14 applies to every
game-affecting feature, and even `Local-only` code may not query or mutate authoritative state. A bot
built on global singletons, `RegistryOf<T>` and direct `Physics` queries is precisely the pre-A2
architecture that Phase A2 exists to remove — it would later have to be rewritten to emit tick-stamped
commands, run under `SimContext`, enter the §C3 pipeline, and declare state, RNG, lifecycle and
relevance policies. Placing decision logic in `Tarsiege.Runtime` also inverts §C1: Runtime is the
composition layer, and simulation rules belong below it.

A second claim — that an `AvatarIntent` struct "is the §C16 command payload" — was also refuted. §C16
requires one command per authoritative tick, quantized inputs, `tick` and `sequence` with wrap rules,
bounded queueing, acceptance windows, defined missing-command behaviour and edge de-duplication. The
existing input source is per-frame and hardware-facing: mouse delta sampled in `Update`, tap detection
against `Time.unscaledTime`, and immediate events rather than tick-latched edges.

The countervailing pressure is real. Bots are the cheapest way to exercise the game at scale, and the
locomotion problem — a momentum ski/jet motor with no navigation data of any kind in the project — is
long-lead work whose unknowns are independent of networking.

## Decision

**Bot decision-making, coordination, combat and vehicle use are Phase F work and enter through the
A2/C command, `SimContext` and lifecycle boundaries.** No production bot code is written speculatively
ahead of them.

Two carve-outs proceed earlier:

1. **The input seam is built as two types, not one** — a local unquantized `InputSample` producer
   interface, and a pure `PlayerCommand` carrying tick, sequence and quantized controls, with an
   explicitly defined latching stage between them. Presentation-only inputs (menu, map, camera zoom)
   are not carried in the simulation command merely because they share the current relay. This is A2
   command work that happens to admit non-human producers; it is not bot scaffolding.
2. **Locomotion research is explicitly disposable** — headless motor rollouts via the public
   `PlayerMotor.Tick`, a measured slope × entry-speed × heading transition table, and provisional
   route experiments. Its measurements and authored route *intent* survive; its route schema,
   annotations and test plumbing do not, and are not promised to.

Navigation remains **hand-authored** per the existing plan. A generated terrain grid was proposed and
rejected: it omits buildings, ramps, doorways, floors, force fields, dynamic blockers and landing
envelopes, and its cell size is comparable to the ski turning radius. Terrain-derived data is a
scoring aid for authored routes, not a replacement.

The Phase F gate on adding `com.unity.behavior` is **dropped**. The package entered maintenance mode
on 2026-05-01, was never open-sourced (Unity Package Distribution License — unforkable), and its
editor-authored asset model conflicts with a repository whose scenes and prefabs are build outputs.
No replacement is named here: planner choice is Phase F work and is deferred with the rest of it,
behind an interface with a hand-written fallback.

## Consequences

- **There is no playable bot-vs-bot match until after the durability layer.** This is the direct cost
  and it is accepted deliberately.
- The 16v16 target is not a commitment. Per the plan's own rule, no measurement counts before the
  Phase A1 harness exists, and the obvious CPU off-ramp — lowering `motor.tickRate` for distant bots —
  is forbidden by §C2, which fixes two 120 Hz substeps per authoritative tick.
- Several prerequisites become ordinary correctness work rather than bot features: a server-owned team
  roster with a single declared source of truth for team, a deterministic spawn allocator with
  reservations, match start driven by session lifecycle rather than a presentation event, and a static
  reset audit substantially larger than `RegistryOf<T>`.
- Deferring the planner keeps its risk out of the critical path entirely, including the unverified
  Unity 6 compatibility of the candidate package.
- The cost of being wrong is schedule, not rework: if bots turn out to be needed sooner, the carve-outs
  above are the pieces that would have been built first anyway.

## Evidence that would falsify it

A2/C landing with the command, `SimContext` and lifecycle boundaries in place, and a bot stack built
against them proving materially cheaper to write than one built earlier and migrated — i.e. the
migration cost this ADR assumes was overestimated. Alternatively, gameplay tuning stalling for want of
opponents in a way that measurably outweighs the rework, which would argue for a labelled throwaway
sandbox bot as a third carve-out.
