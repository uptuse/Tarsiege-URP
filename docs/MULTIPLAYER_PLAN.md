# Let Gravity Wait — Multiplayer Plan (rev 6)

**Revised:** 2026-08-15 — launch re-sequencing decided by the owner: a minimal-to-64 community
launch precedes full Phase F breadth and the full evidence bar; full completion remains the 1.0
destination.
**This document holds sequence, gates, and budgets only.**

- Invariants, boundaries, and contracts → [`MULTIPLAYER_DESIGN.md`](MULTIPLAYER_DESIGN.md), cited by
  section anchor (`§C2`, `§C6`).
- Decisions and rationale → [`adr/`](adr/).
- Current commit, versions, compile/test result, blockers → `STATUS.generated.md`.

**No current-state inventory or "blocking today" claim appears here.** Rev 4 carried both, and both
were stale within a day — a "verified against the tree" fact went obsolete while the feature was
still moving. Volatile status is generated against a commit or it is not recorded.

---

## Accepted from the durability review

All findings accepted. The consequential ones:

| Finding | Response |
|---|---|
| B2 preceded the machinery it requires | Minimal clock, command, movement-state adapter, and state hash move into **Phase A2**. B2 consumes permanent infrastructure and never owns a disposable parallel simulation boundary. |
| Two operative documents disagreed | `MULTIPLAYER_DESIGN.md` rewritten as the stable contract; four code comments citing dead phase numbers re-anchored to `§C` sections. |
| Reflection-based state inventory is insufficient | Replaced by declared field classification + analyzer (§C6). |
| New gameplay defaults to bypassing the architecture | The durability layer (§C1–C9) is scheduled work in A2, not aspiration. |
| Documentation decay | This split, plus a generated status artifact. |

**One deviation, stated for pushback.** The review's Phase A bundles doc reconciliation, the
simulation assembly, `SimContext`, tick pipeline, RNG, lifecycle/event interfaces, stable IDs,
protocol version, content manifest, CI lint, and generated status — all ahead of B1. B1 only asks
"how does unpredicted skiing feel across the latency matrix," needs only target builds and a
harness, and is the cheapest high-information experiment available. Gating it behind the full
durability layer delays evidence for no benefit. **Phase A is therefore split: A1 unblocks B1; A2 is
the durability layer and gates C.** The review's hard ordering constraint — B2 after permanent
clock/state-adapter/hash — is preserved.

---

## Sequence

### Phase A1 — Evidence infrastructure

Reproducible headless Linux dedicated-server build · standalone development client · command-line
launch and configuration · multi-process orchestration with network impairment · trace capture,
machine-readable metrics, packet capture · minimal CI (build, smoke, protocol compatibility, short
soak) · **the generated status artifact** replacing hand-maintained current-state.

Also: reconcile the document authority chain (done), and validate that 2 × 120 Hz substeps under a
60 Hz tick reproduce the golden ski course within tolerance (§C2).

**Gate:** a dedicated-server build runs headless from the command line, a client connects to it over
an impaired link, and both emit machine-readable traces. No measurement anywhere in this plan counts
before this exists.

### Phase B1 — Unpredicted latency assessment

One dedicated server, two standalone clients, **never host mode** (§C11). Fixed course **and** a
combat task, at 20/50/100/150 ms RTT, with and without jitter and loss. Sample size, hardware, build,
course, metrics, and pass/fail rule defined **before** running.

A one-condition subjective verdict may not cancel the prediction workstream.

### Phase A2 — The durability layer

The architecture that makes everything after it survive ordinary feature work. Build in this order:

1. `Tarsiege.Simulation` assembly and its dependency rules (§C1)
2. `SimContext`, the explicit tick pipeline, deterministic RNG streams (§C3, §C4, §C7)
3. Entity lifecycle and committed-event interfaces (§C5, §C6)
4. Typed state adapters with declared field classification (§C6)
5. Stable ID registries, protocol version, content manifest format (§C8)
6. Architecture lint in CI — `rg`-based first, analyzers later (§C9)

**Gate:** the guardrails fail a deliberately-planted violation of each rule in §C9.

**Why this cannot be deferred.** A static scan of the 149-file runtime finds 144 `Time.*` references
across 59 files, 46 `Instantiate`/`Destroy`, 31 direct `Physics.*` queries, 70 static `GameEvents`
calls, and 3 `UnityEngine.Random` uses. Nothing mechanically classifies any of them. The review's
own scan, days earlier, found 129 `Time.*` across 55 files — **the unclassified surface grew between
their measurement and this one.** Retrofitting a boundary after another hundred files is far worse
than building it now.

### Phase C — Simulation aggregate and replay safety

The inventoried aggregate behind typed adapters; the three-layer side-effect model (§C5); the
classification analyzer proving completeness. Prove contract 1 (restore completeness), then measure
contract 2 (separate-process divergence) — §C10. **Do not claim cross-process bit identity.**

Build committed-event and entity-lifecycle paths **before** migrating death and projectile
behaviour, because `Health.ApplyDamage` currently destroys the GameObject and no state restore can
undo that.

Clock migration covers only what the predicted loop touches. Server-authoritative timers keep
wall-clock until their Phase F slot.

### Phase B2 — Shadow-simulation divergence

Now that permanent clock, state adapter, and state hash exist: a shadow motor with tick sync,
identical initial state, capture, and a defined perturbation model, measuring `_attached` branch
disagreement and the divergence envelope across the latency matrix.

`Assets/Tests/PlayMode/AttachmentDeterminismTests.cs` is a **sensitivity probe** that sizes the
Phase D quantization grid. It is not this baseline.

### Phase D — Prediction and protocol lifecycle

Command validation and fuzzing **first** — server owns the clock, clamps acceptance windows,
validates quantized ranges, rate-limits, rejects client transforms, defines gap and duplicate
behaviour. Then owner prediction and reconciliation, event keys, predicted projectile merge/cancel,
baselines, late join, spawn/despawn ordering, host/dedicated parity.

**The attachment mitigation lands here.** `_attached` is a discrete state driven by continuous
threshold predicates. Primary: quantize the predicate *inputs* — clearance distance, lookahead hit
distance, surface gap — on both sides, sized from the B2 divergence envelope. Fallback:
server-confirmed transitions with a local grace window.

**Gate adds:** golden serialization vectors · component-level divergence diagnostics (§C13) ·
content-hash rejection (§C8) · repeated-session and domain-reload-disabled tests.

### Launch track (minimal-to-64)

A parallel sequence the owner inserted ahead of full Phase F/G breadth: a minimal, community-hosted
64-player launch.

a. **Preconditions.** Admission-ladder windowed decay (ADR-0010) and network-identity forge/validator
   closure ([`IDENTITY_BOUNDARY.md`](IDENTITY_BOUNDARY.md)) precede any launch content — neither is
   optional, and nothing below starts before both close.

b. **No new protocol surface.** Launch content replicates via the engine's server-spawned
   network-object path; the v12 freeze is untouched. Unpredicted projectiles are an explicit
   interim — the same labelling Phase F gives vehicles (*known-unplayable interim state*, there;
   here a **known-degraded-feel interim** — RTT is eaten, not lost) — retired by Phase D-5
   predicted projectiles post-launch, not before.

c. **Engineering gate, not a release gate.** A 64-process load test plus an overnight soak gate the
   launch. This is engineering evidence, **never** release-gate evidence — it must not be laundered
   into the Phase E scale/relevancy gates or the R-series release gates. The two evidence classes
   stay separate.

d. **Launch gate.** One community server and its join flow; a 64-player community playtest is the
   launch gate itself.

**This track defers Phase E/G certification. It never deletes it.** The gate ledger remains the 1.0
bar regardless of what launches first.

### Phase E — Synthetic scale and relevancy

**Scripted command agents, not shipping bots.** A deterministic load driver emits `PlayerCommand`,
exercises the motor, fires scripted weapons, and creates relevance churn — no decision layer, no
navigation quality bar. Owned by the test harness.

Scale 8 → 16 → 32 → 64 in **target builds**. Derive bandwidth from wire captures, not arithmetic.
Track bandwidth and correction metrics **by type**, so later content cannot consume an unattributed
shared budget.

**Ordering rule.** The recorded candidate/fleet tuple pins the content hash: **content freeze
precedes the attested build, which precedes all native captures.** Content landing after
fleet-recording voids the receipts — a captured matrix is only as good as the freeze underneath it.

### Phase F — Gameplay breadth and shipping bots

Remaining weapons and systems one at a time, each passing the §C14 Definition of Done and the entity
policy validator, in **exemplar → repeat** order by mechanical class: hitscan, then beam, then
projectile (non-homing before homing), then the deployable-weapon class. Each exemplar proves the
class's adapter and protocol shape before the rest of that class repeats it.

Deployables, turrets, and base objects are a lifecycle-heavy wave of their own — spawn/despawn,
ownership, and destruction churn dense enough that it needs the team's single source of truth for
the roster before it starts: [`BOT_PLAN.md`](BOT_PLAN.md)'s T1 roster work lands first, this wave
follows it, not the reverse.

**Vehicles come last**, their own sub-sequence: registration, then the seat schema and its SimTick
migration, then driver prediction. Server-authoritative and interpolated is a *known-unplayable
interim state* — the driver eats full RTT — so label it at registration and do not let the interim
outlive the sub-sequence.

**Protocol atoms ride one bump.** Every Phase F protocol atom — type-id tables, seat schema,
`PlayerCommand` vehicle bits, reason codes, bandwidth rows — rides a single protocol bump together
with D-5's messages. Enumerate the full atom set before opening that bump; a second Phase F bump is
a process failure, not a schedule slip.

Shipping bots are a product workstream here, gated on stable gameplay, navigation quality, CPU cost,
labelling, and backfill policy. Ski navigation uses a hand-authored route network, not NavMesh.

The `com.unity.behavior` dependency is **dropped** — see
[ADR-0006](adr/0006-bots-enter-through-the-simulation-boundary.md). Planner selection is deferred with
the rest of the bot decision layer, behind an interface with a hand-written fallback. Sequence and
gates for the infrastructure bots depend on live in [`BOT_PLAN.md`](BOT_PLAN.md); its T1 steps are
§C16 command work and A2/D lifecycle work that this plan already owns, not a parallel bot track.

### Phase G — Production services and release hardening

Integrate the already-decided discovery/hosting/identity/anti-cheat model. Reconnect; server browser
or matchmaking; observability backend; replay and spectating UX; multi-hour soak; load and cost
validation; staged deployment.

**Launch posture, decided:** community servers and direct download first; Steam later, behind a
pluggable identity boundary — a Steam ticket or the standalone token are two adapters resolving to
the same one opaque-slot boundary the validator already enforces
([`IDENTITY_BOUNDARY.md`](IDENTITY_BOUNDARY.md)). Adding Steam is an adapter, not a boundary change.

**External gates close in this order:** hosting-dependent gates on the project's cloud host, then the
identity provider, then signing, then the public soak. Each depends on the one before it; do not
open a later one to compensate for an earlier one still being closed.

---

## Budgets and gates

**Bandwidth is measured, never derived.** Rev 3's arithmetic was refuted: at 200 concurrent
projectiles, 12 B at 10 Hz is 24 KB/s by itself — nearly the whole per-client budget before identity,
ticks, and framing. Projectiles are affordable only as spawn-once deterministic trajectories with
sparse corrections, and that protocol must be specified.

Required before any bandwidth gate: a bit-level wire schema, and packet captures for quiet movement,
64-player traversal, worst-credible 200-projectile combat, late join and relevance churn, reliable
event bursts, and loss-induced retransmission.

| Metric | Gate |
|---|---|
| Per-client downstream / upstream | measured, both reported |
| **Total server ingress/egress** | measured — owner correction is one stream *per client*, so it scales |
| Packets/sec, MTU fragmentation rate, serialization CPU | measured |
| Server frame @ 64 (full frame, 16.67 ms tick) | ≤ 8 ms p95, ≤ 12 ms p99 |
| Server tick overrun | zero tolerated; a metric, never absorbed (§C2) |
| Client prediction + net | ≤ 3 ms p95 |
| Client render, 63 remotes, 1080p High | ≤ 16.67 ms p95, named hardware |
| Soft corrections (blended, under hard threshold) | < 2 / sec |
| Hard snaps | < 1 per 10 player-minutes |
| Concurrent projectiles | ≥ 200 |

**Measurement hygiene.** Reference hardware names CPU, GPU, memory, OS, driver, power mode, build
type, scene, quality settings. Percentiles declare window, warm-up, sampling method, allowed
outliers. Ten minutes is a smoke test; a multi-hour unattended soak gates shipping. "No in-sight
player disappears" needs an automated observer and path dataset. No run counts against a dirty
console (§C9).

---

## Off-ramps — paired to their cause

| Trigger | Causally relevant response |
|---|---|
| Attachment instability survives quantization | Change the constraint representation; server-confirmed transitions with local grace; accept server-authoritative movement under a latency SLA; or redesign the mechanic. **Player count is irrelevant here.** |
| Scale, render, or bandwidth failure | Reduce player count or fidelity |
| Rollback CPU failure | Reduce substeps or history **only if** correction-quality and feel gates still pass |
| B1 shows unpredicted play acceptable across the full matrix | Deprioritise prediction — full matrix and combat task only, never one condition |

---

## Immediate next steps

1. **Phase A1 infrastructure** — headless server build and multi-process harness. Everything
   downstream is unmeasurable without it.
2. **The Phase A ADRs** — tick model, deployment topology, whether host ships, identity boundary,
   anti-cheat posture **decided together with the §C12 relevancy tradeoff**, target platforms,
   latency SLA, transport message semantics.
3. **The status generator**, so no plan ever again carries a hand-maintained blocker.

**Retracted from rev 5's first draft.** It claimed player movement was owner-authoritative and in
violation of §C15.2. That was false: `PrefabForge.OwnerAuthoritativeMovement` is `false`, the player
prefab carries `AuthorityMode: 0` (Server), and the `NetworkPlayerOwnership` warning is guarded by
`!ownerAuthoritative` so it never fires. Movement is already server-authoritative.

The error came from reading a conditional warning's text as a statement of current fact, then
hard-coding that conclusion into `Tools/generate-status.sh` — the precise failure the generator
exists to prevent. Authority is now **derived** from the prefab and the forge constant on every run.
A generated claim is only as good as its evidence source.
