# ADR-0005 — Relevancy visibility policy and its wallhack exposure

**Status:** **Proposed — not yet decided.** Blocks Phase E.
**Contract:** [§C12](../MULTIPLAYER_DESIGN.md)

## Context

Relevancy and anti-cheat posture are one decision, not two, and earlier revisions treated them
separately.

Tribes maps have kilometre sightlines. A lone flag runner at 900 m is the highest-value target on the
map, so culling distant players removes the shot the genre is built on. But replicating every
player's approximate position to every client — which is what "degrade, never cull" means —
guarantees that radar and wallhack extraction are a **protocol feature**, available to anyone who
reads their own client's memory. That includes players behind terrain and inside bases.

Server authority kills speed and fly hacks structurally. It does nothing about this.

## Options

| Policy | Kilometre shot | Wallhack exposure |
|---|---|---|
| Degrade, never cull | Preserved | Every player, always |
| Cull by line of sight | Broken for the shot that matters | Bounded |
| **Hybrid** — full rate in LOS; coarse for objective carriers and spotted targets; nothing for unspotted occluded players | Preserved where the genre needs it | Bounded |

## Recommendation, pending decision

The **hybrid**, because it bounds exposure without removing the long-range shot. It is more
complex than either pure policy: it needs a spotting model, an occlusion query budget on the server,
and hysteresis so a player crossing an occlusion boundary does not pop.

## What must happen before this is Decided

- Threat-model what a hostile client extracts under each option.
- Playtest whether hybrid occlusion culling is perceptible as targets popping in.
- Cost the server-side occlusion queries at 64 players against the §C2 tick budget.
- Decide jointly with the anti-cheat posture (EAC/BattlEye versus community-hosted admins) — a
  trusted-server model with admins tolerates more exposure than open matchmaking does.

Distance tiering (§C2) applies *within* whichever visibility policy is chosen.
