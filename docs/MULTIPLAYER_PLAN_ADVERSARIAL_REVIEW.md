# Adversarial Review: Let Gravity Wait 64-Player Multiplayer Plan

**Reviewed:** 2026-08-01  
**Source:** [`MULTIPLAYER_PLAN.md`](MULTIPLAYER_PLAN.md)  
**Verdict:** **Do not execute the plan as written. Approve it only after the blocking contradictions below are resolved.**

The plan has a strong overall direction: preserve the movement model, keep the server authoritative,
use NGO as session/transport infrastructure rather than pretending `NetworkVariable` is a complete
replication strategy, and define measurable off-ramps. Those are good choices.

The problem is not the destination. The problem is that several experiments cannot answer the
questions assigned to them, some gates depend on infrastructure deferred until after those gates,
and the rollback model is not yet safe for the code that exists. The document currently reads as a
credible architecture narrative, but not yet as an executable engineering plan.

---

## Executive scorecard

| Area | Assessment | Reason |
|---|---|---|
| Framework choice | Defensible | NGO is already installed and isolated behind the networking assembly. |
| Authority model | Directionally correct | Dedicated-server authority is right, but host semantics and command validation are underspecified. |
| Simulation extraction | Necessary but underspecified | The proposed state is incomplete and irreversible side effects remain in the predicted path. |
| Phase 0 experiment | Invalid as a decision gate | It mixes unpredicted play with a shadow prediction experiment, has no pass/fail rule, and is disposable. |
| Prediction gates | Internally inconsistent | The plan mixes 60 Hz commands, 120 Hz simulation, 33 ms snapshots, 32-tick rollback, and a 15-tick/200 ms rewind without one timebase. |
| 64-player budget | Unsubstantiated | Player payload arithmetic omits identity/tick/framing and the projectile allowance is arbitrary. |
| Verification order | Circular | Headless builds and CI arrive after the plan says they are required to validate the 64-player gate. |
| Shipping scope | Too broad before proof | Production bots and live services are mixed into the critical path before the networked combat vertical slice is proven. |

---

## Blocking findings

### P0. Phase 0 cannot produce the evidence the plan claims

Phase 0 specifies server-authoritative movement with **no prediction**, then asks for `_attached`
disagreement between server and a second simulated client. An actually unpredicted client does not
run the authoritative motor, so it has no independently derived `_attached` value to disagree with.
If a shadow motor is run locally, that is a prediction-equivalence harness even if its transform is
not shown. It needs tick synchronization, identical initial state, state capture, and a defined
perturbation model—the very kernel work Phase 0 says not to build.

The existing `AttachmentDeterminismTests` is useful, but it perturbs two sequential local runs. It
does not measure real client/server divergence across processes, transport timing, different frame
schedules, or separate physics worlds. It is a sensitivity test, not the requested baseline.

The experiment also has “no gate,” yet its subjective result can cancel the hardest workstream.
“Playable / unpleasant / unplayable at 100 ms” from one test condition is too weak to justify
shipping unpredicted movement in a competitive high-speed shooter.

**Required correction:**

- Use one dedicated server and two standalone clients; do not use host mode for the decision test.
- Separate the tests: (A) visible unpredicted input-latency assessment and (B) invisible shadow-sim
  divergence measurement.
- Test at minimum 20/50/100/150 ms RTT, with and without jitter/loss, over a fixed course and a
  combat task—not only skiing.
- Define the sample size, hardware, build, course, metrics, and pass/fail rule before running it.
- Keep the impairment harness, trace format, and metrics. Transport glue may be disposable; the
  evidence infrastructure must not be.

### P0. The performance-validation order is circular

Phase 4 claims to gate 64-player server simulation, bandwidth, rendering, malformed commands, and a
ten-minute soak. Phase 7 creates the headless Linux server build and CI. Verification simultaneously
says that anything gated uses standalone clients plus a headless server and that CI comes only in
Phase 7.

Editor and host measurements are not substitutes for the deployment build. They have different
rendering, process topology, scripting backend, logging, profiler overhead, scheduling, and memory
behavior. A 64-player gate passed before the target server exists is not a 64-player gate.

**Required correction:** move the following into Phase 0/1 infrastructure:

- reproducible headless dedicated-server build;
- standalone development client build;
- command-line launch/configuration;
- multi-process orchestration and network impairment;
- machine-readable metrics and test result artifacts;
- minimal CI for build, smoke, protocol compatibility, and short soak.

Cloud allocation, matchmaking, and production deployment can remain late. The deployable test
artifact cannot.

### P0. There is no single network timebase

The document currently contains all of these values without defining their relationship:

- motor simulation at 120 Hz;
- Phase 0 command stream at 60 Hz;
- remote near snapshots at 30 Hz (a 33.3 ms interval);
- 256 commands of history;
- 32 ticks of maximum rollback;
- 15 ticks of rewind history with a 200 ms accepted rewind.

At 120 Hz, 15 ticks are 125 ms, not 200 ms. At 60 Hz, they are 250 ms. A 32-tick rollback is either
267 ms or 533 ms. “Tick” cannot mean different things in different sections. This ambiguity infects
history sizing, input redundancy, correction age, interpolation, rewind, timeout behavior, and all
CPU budgets.

The server budget is also unsafe as written: an 8 ms p95 simulation time inside an 8.33 ms 120 Hz
tick leaves almost no time for networking, serialization, jobs completing, GC, OS scheduling, or
spikes. The allowed 12 ms p99 already misses the tick deadline. The current motor drops accumulated
time after its catch-up ceiling, which is acceptable as a local hitch policy but cannot silently be
the authoritative server clock policy.

**Required correction:** add one rate table defining, by name:

- authoritative game tick;
- movement substeps per game tick;
- input sampling and packet send rate;
- owner correction rate;
- remote snapshot rates;
- rewind sample rate and duration;
- tick width/wrap behavior and client/server clock synchronization;
- server overrun policy.

A coherent initial choice would be a 60 Hz authoritative game tick with two 120 Hz movement
substeps, but the plan should choose through measurement rather than implication.

### P0. “Bit-identical” PhysX replay is the wrong contract

The movement kernel is not pure arithmetic. `PlayerMotor.Tick` performs `GroundProbe` casts and
`CharacterController.Move` against Unity physics. An isolated `PhysicsScene` is useful for a local
test fixture, but one avatar on static geometry is not the production world and hides ordering,
avatar collision, projectile interaction, moving colliders, and platform differences.

A same-process bit-identical rerun can catch missing captured state. It does not prove that a client
and a server will remain bit-identical across processes or supported platforms. The networking
design already assumes reconciliation; its gate should measure convergence and correction quality,
not require a property the production stack is not designed to guarantee.

**Required correction:** split the gate into three contracts:

1. Same-process capture/restore: exact state equality, used to detect incomplete capture.
2. Separate-process same-build shadow simulation: bounded divergence and branch-disagreement rates.
3. Real client/server prediction: correction magnitude/rate under the supported latency matrix.

Also add shared-physics-scene tests with multiple avatars and projectiles. Keep isolated scenes for
unit fixtures, not as proof of production determinism.

### P0. The rollback state and side-effect model is not safe for the current code

The proposed `AvatarSimState` is not a complete state vector for the behavior being moved into the
predicted loop. Existing weapon behavior depends on `_slot`, `_fireHeld`, `_triggerQueued`,
`_nextFireTime`, `_spinupTime`, `_bloom`, ammo dictionaries, grenade/mine counts, and beam state.
The plan instead names an invulnerability tick and reload tick that do not currently exist. It must
inventory actual mutable state rather than describe an anticipated weapon model.

More seriously, `Health.ApplyDamage` immediately invokes events and can `Destroy(gameObject)` on
death. Energy drains invoke `Changed` every mutation. Weapon firing spawns objects and invokes
presentation callbacks. Restoring a float health value cannot resurrect a destroyed avatar, undo an
audio/VFX callback, unspawn a projectile, or reverse a registry mutation.

“Journal gameplay events and suppress them under `IsReplaying`” is ambiguous in a dangerous way:

- If the health mutation is suppressed, replay produces the wrong simulation state.
- If only notification is suppressed, the plan must explicitly separate reversible simulation
  mutation from irreversible committed effects.
- `(entity, tick, commandSequence, eventType)` is not unique for multiple same-type events in one
  tick and does not naturally identify server-originated, projectile, or environmental events.

**Required correction:** define three layers:

- **Deterministic simulation mutations:** always re-executed during replay.
- **Predicted reversible artifacts:** locally spawned with stable prediction keys and either merged
  with authority or canceled.
- **Committed effects:** death/despawn, scoring, audio, VFX, feed entries, achievements, and external
  telemetry emitted once after authority/confirmation.

Use a stable event key that includes source entity, simulation tick, action sequence, and per-action
ordinal. Predicted player death must not directly destroy the network object. Add an automated state
inventory test or explicit capture/restore adapters for every component in the predicted aggregate.

### P0. Command security arrives too late

The plan says server authority structurally kills speed and fly hacks, then waits until Phase 4 to
test excessive, future, stale, reordered, or malformed commands. Server authority only provides
that protection if the server owns the clock, clamps command acceptance, validates quantized input,
limits command rate, rejects client transforms, and defines behavior for gaps and duplicates.

These are not scale features. They are the minimum semantics of Phase 0/3 command ingestion. A
custom messaging layer also needs its delivery mode, ordering rule, MTU/batching policy, sequence
wrap handling, per-client byte/message limits, disconnect policy, and parsing bounds defined before
it carries gameplay.

**Required correction:** make hostile command validation part of the first server-authoritative
vertical slice and fuzz it before prediction work is accepted.

### P0. The 64-player bandwidth budget is wishful, not derived

The stated 15-byte remote payload appears to count only quantized state fields. It does not show the
bits for entity identity, snapshot tick, tier/baseline information, message framing, reliability or
fragmentation overhead, acknowledgements, spawn/despawn, or encryption/authentication overhead.
These costs can be amortized through batching, but they cannot be assumed away.

The plan calculates about 12.2 KB/s for players and simply doubles it for all projectiles,
objectives, events, and overhead. At the required 200 concurrent projectiles, even a hypothetical
12-byte projectile update at only 10 Hz is already 24 KB/s before identity, ticks, and framing. The
budget can still be achievable if most projectiles are spawn-once deterministic trajectories with
sparse corrections, but that protocol is not specified.

“Owner correction cost irrelevant” is also false at the server. It is one stream per client, so
aggregate egress and serialization cost scale with player count.

**Required correction:** provide a bit-level wire schema and measure packet captures for:

- quiet movement;
- 64-player traversal;
- worst credible 200-projectile combat;
- late join and relevance churn;
- reliable event bursts;
- loss-induced retransmission/redundancy.

Add total server ingress/egress, packets per second, MTU fragmentation rate, CPU serialization time,
and monthly transfer cost to the gate. Per-client downstream alone is insufficient.

### P0. The architecture omits listen-host behavior

The capability table covers offline, owning client, dedicated server, and remote client, but direct
IP bring-up commonly uses NGO host mode. A host is simultaneously owner/predictor/presentation and
server authority in one process. Without an explicit policy, it is easy to simulate twice, bypass
the real correction path, or produce a zero-latency host advantage that masks dedicated-server
bugs.

**Required correction:** add host to the role/capability matrix, specify whether host mode is test-
only or supported, and require all authority/prediction gates to pass with a dedicated server and
remote clients.

---

## Major findings

### P1. Production bots and load bots are being conflated

The statement “you cannot measure a 64-player gate without 64 players” is true; the conclusion that
shipping-quality ski bots must therefore precede prediction and scaling is not. A deterministic
load driver can emit `PlayerCommand`, exercise the motor, fire scripted weapons, and create relevance
churn without a decision layer or viable navigation.

The project manifest also does **not** contain `com.unity.behavior`, although Phase 2 mandates it.
Adding a package and building hand-authored ski navigation is a new product workstream, not a free
test dependency.

**Required correction:** split Phase 2 into:

- early synthetic load agents, owned by the networking/test harness;
- later shipping bots, gated on actual combat rules, navigation quality, CPU cost, labeling,
  backfill policy, and matchmaking/MMR decisions.

### P1. Several off-ramps do not address their trigger

Dropping from 64 to 32 does not fix per-player prediction divergence or attachment instability.
Player count changes server load, bandwidth, and rendering; it does not reduce an individual
client's RTT or make PhysX branches agree. Likewise, snapping earlier may reduce replay cost while
making movement quality fail.

**Required correction:** pair each trigger with a causally relevant response:

- attachment instability → change the constraint representation, introduce server-confirmed state
  transitions with local grace, accept server-authoritative movement under a latency SLA, or redesign
  the movement mechanic;
- scale/render/bandwidth failure → reduce player count or fidelity;
- rollback CPU failure → reduce substeps/history only if correction-quality and feel gates still pass.

### P1. Relevancy policy and anti-cheat posture conflict

“Degrades, never culls” preserves kilometre shots but guarantees every connected client receives
every player's approximate position. That makes radar/wallhack extraction a protocol feature,
including players hidden behind terrain or inside bases. The plan acknowledges this only later.

This may be an intentional genre tradeoff, but it must be decided, threat-modeled, and playtested—not
buried as an implementation detail. Objective carriers, spotted targets, line-of-sight targets, and
unspotted hidden players do not necessarily need the same far-tier policy.

### P1. Live-service decisions are too late even if integration is late

Server browser versus matchmaking, community hosting, identity, anti-cheat, reconnect, and supported
platforms affect connection approval, stable player IDs, trust boundaries, server packaging,
protocol fields, discovery/NAT assumptions, and operating cost. Their full implementations can wait;
the architecture decisions cannot wait until after the network protocol and dedicated server are
built.

Add an early ADR gate covering deployment topology, community hosting, account authority,
anti-cheat posture, target platforms, region/latency SLA, and whether host mode ships.

### P1. Snapshot lifecycle is not specified

“Late join reconstructs before spawning” is a requirement, not a design. The custom replication
layer still needs stable entity IDs, spawn/despawn ordering, full baselines, snapshot sequence/tick,
baseline invalidation, map/version compatibility, missing-baseline recovery, ownership transfer,
scene readiness, and reliable-vs-unreliable event rules.

These should be a protocol section with invariants and failure behavior. Otherwise Phase 3 will
discover the protocol while debugging prediction.

### P1. The render claim is unsupported

“URP (~4× faster than the HDRP original)” should be removed unless it comes from the same scene,
content, resolution, quality settings, hardware, build type, and profiler methodology. Pipeline name
is not a performance multiplier. The proposed render gate on named reference hardware is the valid
claim; the comparison is not.

---

## Measurement and hygiene gaps

- “Ten-minute soak” is a smoke test, not a leak/stability gate. Keep it for iteration, then add at
  least a multi-hour unattended soak before shipping.
- Averages are mostly absent, which is good, but percentile windows, warm-up time, sampling method,
  and allowed outliers are undefined.
- Correction rate `< 1/sec` in Phase 4 is far weaker than `< 1 per 10 player-minutes` in Phase 3.
  If intentional, distinguish soft corrections from hard snaps and define both consistently.
- “No in-sight player disappears” requires an automated observer/path dataset or it is anecdotal.
- “Reference hardware” must name CPU, GPU, memory, OS, driver, power mode, build, scene, and quality
  settings.
- Protocol/version compatibility cannot first appear in Phase 7; it must exist once two builds can
  connect.
- The live Unity Console currently contains repeated `Particle Velocity curves must all be in the
  same mode` errors. Any performance or soak run needs a clean-console prerequisite and bounded
  logging, or error spam will contaminate both measurements and diagnosis.

---

## Required revised sequence

This preserves the plan's intent while removing the circular dependencies.

### Phase A — Decisions and test infrastructure

Choose the authoritative tick model, deployment topology, host support, identity boundary,
anti-cheat posture, target platforms, latency SLA, and transport message semantics. Produce headless
server and standalone client development builds, automated launch/network impairment, trace capture,
metrics, packet capture, and minimal CI.

### Phase B — Two-client dedicated-server vertical slice

One course, one weapon, damage, death, respawn, and late join. Run both the visible unpredicted test
and a shadow-simulation divergence test across the latency matrix. Keep the harness.

### Phase C — Simulation aggregate and replay safety

Extract the clock and explicit aggregate state. Separate reversible mutation, predicted artifacts,
and committed effects. Prove same-process restore completeness, then measure separate-process
divergence. Do not claim cross-process bit identity.

### Phase D — Prediction and protocol lifecycle

Implement command validation, owner prediction/reconciliation, event keys, predicted projectile
merge/cancel, baselines, late join, spawn/despawn ordering, and host/dedicated parity. Pass the
correction and exactly-once gates under the full latency matrix.

### Phase E — Synthetic scale and relevancy

Use scripted command agents first. Scale 8 → 16 → 32 → 64 in target builds. Derive bandwidth from
wire captures, include worst-case projectile traffic, measure total server egress, and run render
tests on named hardware.

### Phase F — Gameplay breadth and shipping bots

Add remaining weapons and systems one at a time with authority, rewind, late-join, dedup, and
bandwidth tests. Build production bot navigation/decision-making only once the gameplay it must use
is stable.

### Phase G — Production services and release hardening

Integrate the already-decided discovery/hosting/identity/anti-cheat model. Add reconnect, browser or
matchmaking, observability backend, replay/spectating UX, long soak, load/cost validation, and staged
deployment.

---

## Minimum changes required before approval

1. Replace Phase 0 with two explicit experiments and real pass/fail criteria.
2. Move headless builds, multi-process automation, metrics, and minimal CI before any multiplayer
   performance gate.
3. Add a single authoritative rate/timebase table and reconcile every history/window value.
4. Replace the cross-process bit-identity premise with restore-completeness and bounded-divergence
   contracts.
5. Inventory all existing mutable state in the predicted aggregate and define reversible versus
   committed side effects.
6. Move hostile command validation into the first server-authoritative slice.
7. Provide a bit-level protocol/wire budget, including projectile worst case and total server
   egress.
8. Add listen-host semantics and require dedicated-server parity tests.
9. Split synthetic load agents from production bots; either add and justify `com.unity.behavior` or
   remove it from the early critical path.
10. Replace non-causal off-ramps and decide the far-relevancy/anti-cheat tradeoff explicitly.
11. Move deployment, identity, community-hosting, anti-cheat, platform, and latency-SLA decisions
   early while leaving their full integrations late.
12. Remove the unsupported “URP 4× faster” claim and require clean-console, named-hardware
   measurement.

---

## Final response

The plan should be **revised, not abandoned**. Its architectural instincts are mostly sound, and
the explicit measurement culture is much better than committing blindly to a networking stack.
However, execution should not begin from the current “Immediate next step.” The immediate next step
should be a short plan correction that freezes the timebase, protocol semantics, deployment test
artifact, and Phase 0 experiment design.

After those corrections, the two-client spike becomes valuable evidence instead of disposable
anecdote, and the later 32/64-player gates become decisions the project can actually trust.
