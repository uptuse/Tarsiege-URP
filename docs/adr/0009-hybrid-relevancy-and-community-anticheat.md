# ADR-0009 — Hybrid relevancy and community-server anti-cheat posture

**Status:** Decided (2026-08-14)
**Contract:** §C12, §C13
**Supersedes:** ADR-0005

## Context

Tarsiege must preserve kilometre sightlines without turning every ordinary player connection into a
complete through-wall radar. Server-authoritative movement prevents several movement cheats but does
not help once hidden state has already been delivered to a hostile client. ADR-0005 identified the
tradeoff but remained Proposed, blocking E7, the packs migration, spectating, and the anti-cheat
posture.

The required desk evidence now exists in `docs/RELEVANCY_THREAT_MODEL.md`. The shipping sandbox's 685
static colliders are exported deterministically for an offline broadphase model. A Unity Editor
probe over the actual Physics scene evaluates the selected 64-player schedule at 1.1191 ms p99 with
zero managed allocation on the current machine. That proves local feasibility, not the native
dedicated-server release gate; the latter remains a falsification condition.

## Decision

**R1 — Hybrid visibility is binding.** Server-confirmed LOS receives full state subject to the
existing near/mid/far distance rates. Objective carriers and server-validated spotted targets receive
a separate coarse representation while occluded. Unspotted occluded targets receive no new entity
state. Exact updates stop immediately on LOS loss; a client may visually hold the already-known last
pose, but the server does not refresh it.

**R2 — Visibility is server-owned.** Clients never nominate their relevance class or claim a
successful spot. Carrier, spotting, cloak, and jammer transitions are authoritative inputs to one
solver and every transition carries a registered §C13 reason. Failed or overdue visibility work
fails toward hidden/coarse, never toward full. E7 must define the coarse wire schema, quantization,
cadence, hysteresis presentation, and trace observer before shipping any of it.

**R3 — Occlusion work is staggered and budgeted.** At 64 players, all 4,032 ordered relations refresh
at 10 Hz in six deterministic batches of 672 queries on the 60 Hz clock. Priority transitions share
the same bounded work queue. Relevance owns a provisional 2.0 ms p99 slice inside—not in addition
to—the existing 8 ms p95 / 12 ms p99 server-frame gates. The local Editor result permits E7 to
proceed; only the native 64-player run can promote the performance claim to release evidence.

**R4 — Public spectating is delayed; true-live is privileged.** Public spectators read the replay
stream at live-minus-30-seconds. A true-live maximum-relevance caster/admin session requires a
separate privileged credential that an ordinary player token cannot request or mutate into. The
delay is provisional product policy and may be superseded, but removing it requires a new decision
that owns the collusion risk.

**R5 — Community-server administration is the default anti-cheat posture.** The launch baseline is
authoritative servers, server validation/rate limits, audit traces, version gating where deployment
controls permit it, and community administrators trusted for their own server. EAC/BattlEye is not a
dependency until distribution, commercial, platform, privacy, and operational ownership are chosen.
Client anti-tamper, if added later, supplements rather than relaxes relevancy withholding.

## Consequences

- E7, F2-F, G6, and G9 now have one information-flow policy instead of interpreting a recommendation.
- The server pays bounded LOS work and must maintain a per-observer relevance set plus a priority
  queue. Coarse carrier/spot replication adds a schema and bandwidth owner rather than reusing exact
  transform packets.
- A visible target can transition to a client-held stale pose at occlusion. That is unavoidable
  prior knowledge, not continuing replication, and presentation must make it legible without
  creating a fresh hidden-state feed.
- Community servers have lower deployment friction and administrators can inspect state. Open
  matchmaking without trusted operators is not silently promised by this posture.
- The 30-second spectator delay limits real-time collusion but makes public broadcasts less live.
  Privileged caster operations now require explicit credential handling and audit.

## Evidence and falsification

Inputs: `docs/RELEVANCY_THREAT_MODEL.md`, `Tools/relevancy/collider-aabbs.tsv`,
`Tools/relevancy/offline-occlusion-cost.json`, and `Tools/relevancy/unity-physics-cost.json`.

Falsified if any normal player receives current exact state for an unspotted occluded target; a
player credential reaches true-live maximum relevance; a scripted 900 m carrier engagement fails;
the preregistered path observer reports a missing in-sight player or exposure violation; playtest
transition/popping exceeds its ceiling; or a native 64-player run exceeds either the 2 ms relevance
p99 slice or the existing whole-frame gates. Falsification requires a superseding ADR, not an
in-place weakening of these rules.
