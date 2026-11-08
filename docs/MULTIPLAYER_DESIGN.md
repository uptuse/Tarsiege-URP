# Let Gravity Wait — Multiplayer Technical Contract

**This is the stable technical contract.** It states invariants that hold regardless of what phase
the project is in, what is currently installed, or what is currently broken. It contains no
current-state inventory and no phase numbers, because those are what rotted the previous version of
this file.

| Document | Holds | Changes when |
|---|---|---|
| **This document** | Invariants, boundaries, contracts, taxonomies | An architectural decision changes (an ADR records why) |
| [`MULTIPLAYER_PLAN.md`](MULTIPLAYER_PLAN.md) | Sequence, phases, gates, budgets | Planning changes |
| [`adr/`](adr/) | One immutable record per decision + rationale | Never — superseded, not edited |
| `STATUS.generated.md` | Commit, versions, compile/test result, blockers | Regenerated; never hand-edited |
| `MULTIPLAYER_PLAN_*_REVIEW.md` | Historical reviews | Never — they are records |

**Cite this document by section anchor (`§C3`, `§C7`) — never by phase number.** Phase numbers have
moved twice, and four code comments already cite phases that no longer exist.

---

## §C1 — The simulation boundary

```
INPUT ──► SIMULATION ──► ═══ STATE ═══ ──► PRESENTATION
         (ticks, pure)                    (anim, IK, VFX, HUD, audio)
                              ▲
                        REPLICATION
              (reads State on server, writes State on clients)
```

Replication is orthogonal to game rules. Network callbacks may parse commands into bounded queues,
and replication may read finalized State/events on the server and write State/lifecycle records on
clients (§C16); it never owns rules or mutates live simulation state asynchronously. A presentation
component that reads State and cannot tell whether it came from local simulation or a network
snapshot works unchanged for every player.

### Assembly dependency direction — one-way, compiler-enforced

```
                    Tarsiege.Simulation
                  (contracts + rules + state)
                    ▲      ▲          ▲
        ┌───────────┘      │          └────────────┐
        │                  │                       │
Tarsiege.Simulation.Unity  │              Tarsiege.Networking
   (PhysX adapters)        │           (commands, snapshots, §C16)
        ▲                  │                       ▲
        │          Tarsiege.Presentation           │
        │        (reads state, writes pixels)      │
        │                  ▲                       │
        └──────────────────┴───────────────────────┘
                           │
                 Tarsiege.Runtime (composition)
              the ONLY layer allowed to wire these
```

| Assembly | May reference | Must never reference |
|---|---|---|
| `Tarsiege.Simulation` | nothing in this diagram | Input System, Cinemachine, UI, URP, audio, VFX, NGO, presentation |
| `Tarsiege.Simulation.Unity` | Simulation | presentation, NGO |
| `Tarsiege.Presentation` | Simulation **state contracts, read-only** | NGO, simulation mutation APIs |
| `Tarsiege.Networking` | Simulation contracts + minimum composition adapters | **Presentation, UI, Cinemachine, URP, audio** |
| `Tarsiege.Runtime` | all of the above | — |

**Presentation → Simulation is a real edge**, because presentation reads state; the earlier diagram
omitted it while claiming that flow. **Networking → Presentation is forbidden**, or dedicated-server
stripping stays a convention rather than compiler-enforced architecture.

`Tarsiege.Simulation` holds commands, state value types, rules, tick scheduling, deterministic RNG,
event records, validation, and serialization contracts. PhysX and `CharacterController` integration
live in `Tarsiege.Simulation.Unity`, reached through an explicit world-query/motor adapter (§C6).
Names are negotiable; the one-way boundaries are not.

---

## §C2 — Timebase

Every window, history, and budget derives from this table. **No other document or comment may
redefine "tick."**

| Name | Value |
|---|---|
| **Authoritative game tick** | **60 Hz** (16.67 ms) — the only meaning of "tick" |
| Movement substeps per game tick | 2 (120 Hz integration) |
| Input sample + command send rate | 60 Hz |
| Command packet redundancy | current + previous 3 |
| Owner correction rate | 60 Hz, owner only |
| Remote snapshot rate — near / mid / far | 30 / 15 / 5 Hz |
| Command history (client) | 128 ticks (2.13 s) |
| Max rollback depth | 16 ticks (267 ms) |
| Lag-comp rewind history | 16 ticks (267 ms) |
| Max accepted rewind | 12 ticks (200 ms) |
| Remote interpolation delay | 100 ms (6 ticks) |

**Server overrun policy.** The server runs every scheduled tick. Dropping accumulated time past a
catch-up ceiling is a valid *local* hitch policy and an invalid *authoritative* one — a server that
silently drops ticks desynchronises every client. Overrun is a first-class metric that fails a gate,
never something absorbed silently.

**But catch-up is not unbounded**, or an overloaded server enters a death spiral. The terminal path,
in order: emit overrun metrics → stop admitting new players and shed non-gameplay work (telemetry
batching, replay recording) → after a bounded overrun budget, **abort the match with a defined
reason code**. Never silently drop a logical tick; never promise catch-up that cannot arrive.

**Substep input semantics.** Held values apply to both substeps. A pressed/action edge is consumed
**once**, at a named pipeline stage (§C3) — never once per substep.

---

## §C3 — The tick pipeline

Gameplay order is defined here, not by Unity component execution order.

```
accept + validate commands
→ pre-simulation transactions        (seat changes, flag pickup, station use)
→ movement substep 1
→ movement substep 2
→ weapons and actions                (pressed edges consumed here)
→ projectiles and collisions
→ damage, impulse, death state
→ objectives and world rules
→ finalize state hash
→ build snapshots
→ commit confirmed effects           (§C5 layer 3)
```

A new game-affecting system declares its insertion point. No declared stage is a build failure, not
a default.

---

## §C4 — `SimContext`: the only capabilities simulation gets

Game-affecting systems receive a context exposing exactly:

- game tick and fixed duration
- authority / replay mode
- named deterministic RNG streams (§C7)
- world query interface (§C6)
- entity lifecycle interface (§C6)
- state mutation and event sinks
- immutable per-match `SimulationConfig` (§C8)
- diagnostics / trace sink

**Simulation never directly reads** `Time`, `Input`, `UnityEngine.Random`, global singletons, static
`GameEvents`, or `NetworkManager`. Enforced by §C9.

---

## §C5 — Side effects: three layers

Two layers are insufficient, for a concrete reason: `Health.ApplyDamage` fires `Damaged`, `Changed`,
`Died`, raises `GameEvents.RaiseObjectDestroyed`, then calls `Destroy(gameObject)` when
`destroyOnDeath` is set. **Restoring a float health value cannot resurrect a destroyed object.**

| Layer | Rule |
|---|---|
| **1. Deterministic simulation mutations** | Position, velocity, attachment, energy value, health value, cooldown counters. Always re-executed during replay — suppressing them produces wrong state. |
| **2a. Reversible predicted artifacts** | Locally spawned projectiles and trails carrying a stable prediction key; later merged with the authoritative version, or cancelled. |
| **2b. Speculative local cues** | Recoil, muzzle flash, weapon audio, controller rumble. Keyed to a local action, played **at most once**, never replayed during rollback, never repeated on confirmation. If the server rejects the action, the cue is accepted as cosmetically uncorrectable. |
| **3. Committed effects** | Death, despawn, scoring, kill feed, achievements, telemetry. Emitted **once**, only after authority confirms. Never during replay. |

**Why 2b is not 2a.** A predicted projectile can be cancelled. A muzzle flash that has already been
drawn and a rumble that has already been felt cannot — and waiting for server confirmation to fire
them violates the zero-input-delay goal (§C15.6). They are neither reversible nor deferrable, so
they need their own policy rather than being forced into either neighbouring layer.

### The confirmation frontier

Commitment and dedup-key trimming are defined by an explicit frontier:

- An effect becomes eligible to commit at the **last authoritative tick acknowledged by this peer**.
- Dedup keys are retained for the rollback window (§C2) plus the reliable-event retransmission
  window, then trimmed.
- On reconnect or hard snap, the frontier resets and keys older than the new baseline are discarded.

**"Emitted once" means at-most-once *locally*, under replay and retransmission.** The server may
resend a reliable event until acknowledged; the receiver deduplicates on the §C5 event key. The two
are not in conflict, and conflating them produces either duplicate kill feeds or lost ones.

**Consequences that must be built:**

- Predicted death is a state flag. Despawn is a committed effect owned by the server. Predicted death
  never calls `Destroy` on a network object.
- Mutation notifications (`Health.Changed`; `EnergyPool.Changed`, which fires on *every* mutation)
  must be suppressible, or presentation subscribes to a post-confirmation channel instead.
- Simulation never calls the static `GameEvents` bus. It records domain events; a commit adapter
  translates confirmed events into VFX, audio, UI, telemetry, and progression.

**Event key** = `(sourceEntity, gameTick, actionSequence, perActionOrdinal)`. The ordinal
distinguishes two same-type events in one tick. Server-originated, projectile, and environmental
events have no player `actionSequence` and use a server action stream in that slot.

---

## §C6 — State classification, adapters, lifecycle, world queries

### Every mutable field is classified

| Class | Captured | Replayed | Replicated |
|---|:-:|:-:|:-:|
| `SimState` — authoritative simulation state | ✅ | ✅ | per entity policy |
| `SimConfig` — immutable per-match configuration | ❌ | ❌ | hashed (§C8) |
| `DerivedCache` — recomputable from SimState | ❌ | recomputed | ❌ |
| `TickScratch` — valid within one tick | cleared | cleared | ❌ |
| `Presentation` — never affects simulation | ❌ | ❌ | ❌ |

**A reflection-based inventory is not sufficient.** It cannot infer which private field is
authoritative versus derived versus cached, and will either miss semantic state or drown in noise.
Classification is declared in code and enforced by an analyzer (§C9): an unclassified mutable field
in a simulation component fails the build.

### Typed adapters, composed — not one god struct

Each predicted or rewindable component owns a versioned state record and adapter exposing
`Capture → Restore → Hash → Validate`. Avatar state is **composed from registered component adapters
in a fixed, generated order** — never a single ever-growing struct that knows every component.

### Three hashes, not one

"State hash" was used for three incompatible jobs: finalizing a tick, comparing client to server, and
gating compatibility. One raw hash cannot serve all three — an exact hash makes ordinary
sub-tolerance PhysX drift a total mismatch every tick, and a quantized hash lets capture/restore miss
meaningful low-bit state.

| Mechanism | Scope | Construction |
|---|---|---|
| `ExactStateHash` | Same-process capture/restore (§C10 contract 1) | Bit-exact over all `SimState` fields |
| `DiagnosticStateDigest` | Client↔server comparison (§C10 contracts 2–3) | Component-defined **canonicalization** — quantized to each field's comparison band |
| `SimulationContentHash` | Handshake compatibility (§C8) | Canonical immutable content only; never runtime state |

Diagnostics report **the first differing component and its typed error values**, not merely that a
hash differed. A bare mismatch is undiagnosable at 60 Hz.

Tests must prove: capture → mutate → restore returns the same hash; restore → replay converges within
§C10; every mutable field is classified; default construction and schema upgrade/rejection behaviour
are defined; golden serialization vectors stay stable unless the protocol version changes.

### Entity lifecycle is centralized

Networked gameplay never calls `Instantiate`, `Destroy`, or the global `ObjectPool` directly. An
entity lifecycle service assigns stable entity and prediction IDs, validates authority, supports
predicted merge/cancel, records spawn/despawn for late join and replay, integrates pooling without
changing network identity, and makes repeated requests idempotent.

### World queries go through `ISimWorldQuery`

Direct `Physics.*` calls in simulation are forbidden. "Both sides see the same world in the same
order" is an aspiration until the following are specified, so they are part of the contract:

**Which world owner prediction sees.** Static terrain and level collision are matched by content hash
(§C8) and are predictable. Dynamic objects are not automatically identical — remote avatars,
vehicles, deployables, doors, and force fields arrive at different times and are interpolated on the
client. Each dynamic collider class declares one of:

| Class | Prediction policy |
|---|---|
| Static level geometry | Predicted — hash-matched |
| Remote avatars | Not predicted by default; blocking resolved server-side, optionally approximated client-side with an authoritative proxy |
| Vehicles, moving platforms | Predicted only if their transform is itself deterministic under §C2; otherwise server-only |
| Deployables, doors, force fields | Declared per entity policy (§C11) |

**Who owns dynamic collider identity.** Dynamic collider registration is owned by the entity
lifecycle service: a collider gains query identity at the authoritative spawn or scene adoption that
creates its entity, loses it at despawn, and replays coherently under rollback because registration
is a function of the lifecycle journal rather than a second bookkeeping mechanism beside it. A
collider with no registered identity remains a named query failure — never a substituted result, a
skipped hit, or a guess (ADR-0007).

**Canonical result ordering.** Unity documents `Physics.RaycastAll` result order as undefined, and
overlap queries provide no stable gameplay ordering. Sorting by float distance alone still needs a
tie-breaker. Results are ordered by **quantized distance, then stable entity/collider role ID**.
Never sort by Unity instance ID — it is not a cross-process identity.

Also specified per query: result limits and overflow behaviour; behaviour for tied hits and for
colliders with no stable simulation identity; and when transforms are synchronized relative to the
§C3 pipeline. Existing unsorted overlap paths are classified or corrected as their systems enter the
boundary.

---

## §C7 — Deterministic randomness

Named streams — movement, weapon spread, projectile presentation, AI, world events — seeded from
match, entity, and action identity. Counters are captured when a stream participates in prediction or
replay. For server-only decisions, replicate the *result* or a presentation seed rather than asking
clients to reroll.

`UnityEngine.Random` is forbidden inside the simulation boundary. Existing uses (hitscan spread,
homing-flare seduction) are explicitly assigned to a server-only or deterministic stream when their
subsystem is networked.

**Seed identity alone is insufficient — the algorithm is part of the protocol.** Specify a fixed
algorithm and version, integer seed derivation, defined overflow behaviour, and a serialization
format. Never use `GetHashCode`, `System.Random`, or string hashing: all three are runtime- or
platform-dependent. **Changing the RNG algorithm is a protocol and content version change** (§C8),
not an implementation detail.

---

## §C8 — Content and protocol compatibility

At match start, freeze an immutable `SimulationConfig` from every network-sensitive definition and
setting: armor, weapons, packs, movement tuning, gravity, layer masks, physics settings,
map/collider revision, protocol-relevant prefabs. Generate a stable manifest and hash it.

Connection approval **rejects** a client whose protocol or simulation-content hash differs.
Presentation-only assets are excluded, so skins and VFX change without invalidating compatibility.

This is what makes ordinary tuning durable: a mismatch becomes an explicit rejection instead of
mysterious correction spam.

**Identity is never a path, a name, or an incidental prefab hash.** Stable IDs are explicit and
registered.

### Canonical serialization — what the hash is built from

`SimulationContentHash` is **never** computed over raw Unity asset files, YAML, GUID-dependent object
graphs, dictionary enumeration order, instance IDs, or platform-specific collider artifacts. All of
those vary without any gameplay-relevant change, and some vary between machines.

It is built from **stable IDs and normalized protocol values, in a fixed order and byte format**:
each network-sensitive definition contributes its stable ID plus its simulation-relevant fields,
serialized canonically and concatenated in stable-ID order.

The contract must also define how **map and collider revision** is produced, and the validator must
prevent a nominally presentation-only prefab change from altering a collider, a gameplay layer, or a
physics material — otherwise "presentation-only" becomes a hole in compatibility. That revision
covers **`StaticLevel` colliders only**: dynamic entity instances are never hashed, and the collider
id space is partitioned at bit 31 between forge-authored static ids (hashed) and lifecycle-derived
dynamic ids (never hashed), so the two can never be confused for one another (ADR-0007).

---

## §C9 — Automated guardrails

Start as `rg`-based CI checks; graduate to Roslyn analyzers and a prefab/content validator.

The build fails when:

- simulation code references `Time.*`, live input, `UnityEngine.Random`, `Instantiate`, `Destroy`,
  static `GameEvents`, `NetworkManager`, or an unclassified world query
- a mutable simulation field has no §C6 classification
- a network-relevant prefab has no entity policy (§C11) or stable ID
- a stable ID or message ID is duplicated
- a simulation-sensitive ScriptableObject is missing from the content manifest
- a protocol schema changes without a version bump and golden-vector update
- a new network message lacks a maximum-size and delivery-policy declaration

**No build counts as evidence** unless console, build, test, and artifact prerequisites pass. A dirty
console contaminates both measurement and diagnosis.

"Clean console" means **an allowlist, not literal silence.** Unity, its packages, and platform layers
emit known benign warnings, so a literal-silence rule would either reject every build or train people
to clear the console before measuring — which defeats the gate. The rule is: **zero unexpected errors
or exceptions, plus an allowlisted and count-bounded warning baseline.** New warning text, or a
count above baseline, fails the run.

---

## §C10 — Determinism contracts

Bit-identical cross-process replay is **not** a contract this design offers or needs: `Tick` performs
`GroundProbe` casts and `CharacterController.Move` against PhysX, which **does not guarantee**
cross-process or cross-platform bit identity — and the design reconciles anyway. (Two processes may
well agree; the point is that nothing promises it, so nothing may depend on it.)

| # | Contract | Proves |
|---|---|---|
| 1 | Same-process capture/restore | Capture completeness. A failure names the missing field. |
| 2 | Separate-process, same-build shadow simulation | Bounded divergence envelope and branch-disagreement rate |
| 3 | Real client/server prediction | Correction magnitude and rate across the latency matrix |

Isolated `PhysicsScene` fixtures are unit-test scaffolding only. One avatar on static geometry hides
ordering, avatar-vs-avatar collision, projectile interaction, and moving colliders — shared-scene
scenarios with multiple avatars and projectiles are required.

---

## §C11 — Roles and entity policy

| Role | CollectsInput | Predicts | SimAuthority | OwnsPresentation |
|---|:-:|:-:|:-:|:-:|
| Offline | ✅ | ❌ | ✅ | ✅ |
| Owning client | ✅ | ✅ | ❌ | ✅ |
| **Listen host** | ✅ | ❌ | ✅ | ✅ |
| Dedicated server | ❌ | ❌ | ✅ | ❌ |
| Remote client | ❌ | ❌ | ❌ | ❌ |

**Host is test-only and never ships.** A host has authority, so it must not also predict — predicting
on top of authority double-simulates and bypasses the correction path. Host latency is zero, which
masks exactly the bugs these gates exist to find. **Every authority and prediction gate must pass on
a dedicated server with remote clients.** Host mode is developer convenience, never evidence.

### Every network-relevant entity declares a policy — composable, not a single enum

Replication modes **combine**, and prediction is **role-specific**. A projectile uses deterministic
spawn *and* sparse correction state *and* a reliable impact event. A vehicle is driver-predicted for
one client and interpolated for everyone else. A flag has state *and* reliable transitions. Modelling
this as one choice per entity cannot express any of them.

A policy is a set of channels plus a per-role prediction table:

| Field | Shape |
|---|---|
| Authority owner | server · owning client (scaffolding only) |
| Replication channels | any combination of: deterministic spawn · state · reliable event |
| Prediction, **per role** | owner / driver / remote / observer → none · predicted · interpolated · extrapolated · cosmetic-only |
| Lifecycle owner + stable type ID | required |
| Late-join source of truth | baseline · deterministic respawn · reliable event replay |
| Relevance class | §C12 |
| Rewind participation | yes / no |
| Configuration / content ID | §C8 |
| Budget | max update rate **and** max events per second |

The **combination** is validated, not just the individual fields — and its aggregate budget counts
against the per-client total, so later content cannot silently consume an unattributed shared budget.

**"Local-only" is an explicit classification, not the absence of networking.** An unclassified
gameplay prefab fails CI and the headless build.

---

## §C12 — Relevancy and the anti-cheat tradeoff

These are **one decision, not two.** Degrade-never-cull preserves the kilometre shot the genre is
built on, and simultaneously guarantees every client receives every player's approximate position —
including players behind terrain and inside bases. That makes radar and wallhack extraction a
*protocol feature*, not a client exploit.

| Policy | Kilometre shot | Wallhack exposure |
|---|---|---|
| Degrade, never cull | Preserved | Every player, always |
| Cull by line of sight | Broken for the shot that matters | Bounded |
| **Hybrid** — full rate in LOS; coarse for objective carriers and spotted targets; nothing for unspotted occluded players | Preserved where the genre needs it | Bounded |

The hybrid is the recommendation, pending threat-model and playtest. Distance tiering (§C2) applies
*within* whatever visibility policy is chosen. Cosmetic debris, trails, and decals are never network
objects.

---

## §C13 — Diagnostics

Every correction and rejection carries a machine-readable reason: state-hash mismatch **by
component**; position/velocity/attachment threshold; command missing / duplicate / stale / future /
rate-excessive; content or protocol mismatch; predicted-artifact merge or cancel timeout; event
duplicate suppression; relevance transition; server overrun; bytes and serialization time by message
and entity type.

Without component-level reasons, future features manifest only as "netcode feels bad." Durability
means making the first bad tick diagnosable.

---

## §C14 — Multiplayer Definition of Done

Applies to every game-affecting feature. Answers are recorded and tested; an unanswered applicable
item fails review rather than becoming deferred debt.

**A `Local-only` classification is not a blanket exemption.** A misclassified feature would otherwise
escape proving the very things that make the classification true. Local-only features answer items
1–3, **plus these five**, before marking the rest not-applicable:

- it cannot mutate or query authoritative state except through read-only presentation views (§C1);
- it is stripped or provably inert on the dedicated server;
- its assets are excluded from `SimulationContentHash` (§C8);
- it has no network lifecycle and consumes no bandwidth;
- reconnect and scene teardown leave no static state behind.

1. Who is authoritative?
2. Which clock advances it?
3. Predicted, interpolated, server-only, deterministic-spawned, or local-only?
4. What state is captured, restored, hashed, replicated, late-joined?
5. What is immutable configuration, and is it in the content manifest?
6. Which commands cause it; how are they validated and made idempotent?
7. What randomness does it use; who owns the seed or result?
8. How does it spawn, despawn, pool, reconnect, survive scene changes?
9. Which effects are reversible; which are committed once?
10. Relevance class and bandwidth budget?
11. Behaviour under rollback, loss, jitter, reordering, duplication, sequence wrap?
12. What does a late joiner receive?
13. What dedicated-server test proves it?
14. What telemetry identifies its failures?
15. What compatibility or schema version changes?

---

## §C15 — Non-negotiables

1. **One locomotion implementation per locomotion type**, called by both owner prediction and server
   authority. `PlayerMotor.Tick` is the sole *infantry-avatar* integrator; vehicles and any future
   non-infantry locomotion have their own, under the same rule. The invariant is that prediction and
   authority never run different code — not that one class moves everything.
2. Commands carry input — never displacement, never hit results.
3. **Remote players never run authoritative gameplay prediction.** Presentation may extrapolate for
   smoothing, especially at the 5 Hz far tier, within a declared maximum horizon and defined
   snap/rebuffer behaviour. Extrapolated position is presentation output, never simulation input.
4. Presentation never writes simulation state.
5. Simulation is **re-runnable and free of external irreversible effects**: a tick mutates only
   explicit `SimState` and deterministic command/event buffers through `SimContext`, with bounded
   allocation. (It obviously mutates simulation state — that is its job. What it must not do is
   reach outside the boundary.)
6. Zero input delay on own movement — prediction exists for this.
7. Authority is a declared capability (§C11), never inferred.

*Removed:* the batchmode-only forge rule. It is a real project constraint but not a multiplayer
invariant, and this contract has no validator for it — it belongs in the build/terrain pipeline
contract where its cause and enforcement can live together.

---

## §C16 — Command and replication lifecycle

§C1 summarised replication as "reads State on server, writes State on clients." That is too weak,
and partly unsafe: **a transport callback must never write into live simulation state at an arbitrary
point in a tick.** Most multiplayer failures happen at these edges, so they are invariants, not
implementation detail. Without them, two implementations can both claim compliance and behave
incompatibly.

### Ingress discipline

**Network callbacks only validate, parse, and enqueue bounded data. Simulation consumes it at named
§C3 tick boundaries.** No exceptions — an owner correction that mutates the capsule inside a
transport callback bypasses reconciliation entirely.

- An incoming **owner correction** enters a reconciliation queue, consumed at `accept commands`.
- Incoming **remote snapshots** enter an interpolation/dead-reckoning buffer. Remote entities never
  run gameplay from them (§C15.3).

### Commands

- A client emits **at most one `PlayerCommand` per game tick**, carrying quantized input and action
  intent — never displacement, never hit results (§C15.2).
- `tick` and `sequence` have **defined widths and wrap-comparison rules**. Duplicates are discarded
  idempotently.
- The server defines **future and stale acceptance windows**, a per-client **rate and byte limit**,
  and a **missing-command policy**.
- **Held input may be repeated for a missing command only under an explicit bounded rule.
  Pressed edges are never synthesized and never repeated** — a re-sent edge fires a second shot.
- Owner correction carries the **authoritative tick and the last accepted command sequence**, so the
  client knows exactly what to replay from.

### Baselines, spawn, and despawn

- **Spawn and full baseline precede** any reference, delta, or event for an entity. A delta whose
  baseline is absent or invalid is rejected; it is never applied speculatively.
- **Missing or invalid baselines trigger bounded full-baseline recovery** — bounded so a
  pathological client cannot force unlimited server work.
- **Despawn ordering is defined** relative to final state and committed effects: an entity's last
  state and its committed death/score events arrive in a specified order, or kill feeds and scoring
  race each other.

### Late join

A late joiner receives a complete baseline and **remains inactive until scene readiness, content
compatibility (§C8), and baseline application are all acknowledged.** Activating before then produces
a player who exists to the server and is invisible or misplaced to everyone else.

### Delivery

Replaceable state (positions, superseded every tick) and must-arrive transitions (flag captures,
deaths, score) have **explicitly declared delivery policies**. **Transport ordering is never assumed
unless the selected mode guarantees it** — the custom messaging layer's mode, ordering, MTU and
batching policy, sequence wrap, per-client byte and message limits, parsing bounds, and disconnect
policy are all declared before it carries gameplay.
