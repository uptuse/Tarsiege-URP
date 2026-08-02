# Adversarial and Durability Review: Multiplayer Plan Revision 4

**Reviewed:** 2026-08-01  
**Source:** [`MULTIPLAYER_PLAN.md`](MULTIPLAYER_PLAN.md), revision 4  
**Prior review:** [`MULTIPLAYER_PLAN_ADVERSARIAL_REVIEW.md`](MULTIPLAYER_PLAN_ADVERSARIAL_REVIEW.md)  
**Verdict:** **Revision 4 resolves the prior architectural objections. It is conditionally
approvable, but it is not yet durable under continued game development.**

Revision 4 is a substantial improvement. It adopts a coherent timebase, moves target builds and CI
before scale gates, separates rollback mutations from committed effects, makes host behavior
explicit, treats bandwidth as a measured wire protocol, and separates synthetic load agents from
shipping bots. The previous review's main objections were answered rather than papered over.

The new risk is evolution. Tarsiege is still changing quickly. Every new weapon, pack, vehicle,
surface, world event, mutable field, prefab, and tuning asset can create a new clock, random stream,
spawn path, authority path, or rollback side effect. Revision 4 says what correct multiplayer code
looks like, but mostly relies on developers remembering to preserve it. Memory and prose are not
durability mechanisms.

The plan needs a **multiplayer durability layer**: architectural boundaries, extension contracts,
generated inventories, analyzers/validators, compatibility hashes, and a Definition of Done that
make unsafe changes fail closed.

---

## What revision 4 fixed

| Prior finding | Revision 4 status |
|---|---|
| Conflicting 60/120 Hz meanings of tick | Resolved with a 60 Hz game tick and two 120 Hz movement substeps |
| Headless server and CI after the 64-player gate | Resolved by moving target builds and automation to Phase A |
| Bit-identical PhysX claim | Resolved with three separate determinism/convergence contracts |
| Ambiguous rollback event suppression | Resolved conceptually with mutation, reversible-artifact, and committed-effect layers |
| Host semantics missing | Resolved; host is test-only and invalid as prediction evidence |
| Shipping bots required for load testing | Resolved; scripted agents are separated from production bots |
| Wishful bandwidth arithmetic | Resolved conceptually; schema and packet capture precede the budget |
| Relevancy versus wallhack tradeoff hidden | Resolved as an explicit early decision |
| Non-causal off-ramps | Resolved |

This second review does not reopen those decisions.

---

## Evidence snapshot: the plan has already demonstrated documentation decay

Revision 4 says the Editor assembly cannot compile because five `PrefabForge` helpers and an
expanded `JetpackVisualController.Configure` overload do not exist. That statement is already false
in the current tree:

- Unity MCP reports the correct project open, idle, and not compiling.
- Unity MCP successfully discovers **135 tests**, so the test runner can initialize.
- `PrefabForge.cs` now defines `BuildActuatorSegmentMesh`, `BuildHemisphereMesh`,
  `BuildRolledCollarMesh`, `ResolveActuatorTransforms`, and `LayoutActuators`.
- `JetpackVisualController.Configure` has the expanded signature currently used by the forge.

This is not merely a documentation typo. It is the durability problem in miniature: a supposedly
“verified against the tree” fact became obsolete while the feature was still moving. Exact source
line references in the plan have the same failure mode.

**Required correction:** split durable architecture from volatile status.

- `MULTIPLAYER_PLAN.md`: current target architecture, sequence, invariants, gates, and decisions.
- `docs/adr/`: one immutable record per decision and its rationale.
- Generated status artifact: commit hash, Unity/package versions, compile result, test count/result,
  known blockers, and measurement artifact links.
- Historical reviews: retained as reviews, not copied into the operative plan.

Do not put “blocking today” claims in the durable plan unless they are generated or tied to a commit.

---

## Remaining blocking findings

### P0. Phase B2 still precedes the machinery it requires

Phase B2 requires a shadow motor with tick synchronization, identical initial state, state capture,
and a perturbation model. Phase C then builds the `SimulationClock`, captured aggregate, replay
safety model, and capture-completeness contract.

That leaves an ordering ambiguity: either B2 builds temporary capture/clock infrastructure that is
replaced in C, or B2 cannot produce the promised client/server divergence measurement.

**Required correction:** use one of these explicit orders:

1. Phase A → B1 → C-core → B2 → C-completion → D; or
2. Move the minimal clock, command, movement-state adapter, and state hash into Phase A, making B2 a
   consumer of permanent infrastructure.

The second is preferable. B2 should never own an experimental parallel version of the production
simulation boundary.

### P0. The project has two operative multiplayer documents that now disagree

`MULTIPLAYER_DESIGN.md` is still referenced by code comments, but it describes an older project and
phase order. It says no networking packages are installed, defers headless builds, retains host-plus-
client in the evidence matrix, and lists decisions that revision 4 has already made. Revision 4 has
become the better source, but the older design document still looks authoritative.

Future work will follow whichever document a developer or agent finds first. That makes correctness
nondeterministic.

**Required correction:** choose one source of truth. Recommended:

- Keep revision 4 as the plan and sequence.
- Rewrite `MULTIPLAYER_DESIGN.md` as the stable technical contract, removing old current-state and
  phase material.
- Put decisions in ADRs and link both documents to them.
- Update code comments to link stable section anchors or contract types, not phase numbers that move.

### P0. The “state inventory test” is promised but not technically defined

A reflection test cannot infer which private fields are authoritative, derived, cached, transient,
presentation-only, or required for replay. It will either miss semantic state or generate noise.
Revision 4 already illustrates this:

- `AmmoInventory` is described as “per-weapon counts,” but also contains `Grenades`, `Mines`, and
  mutable `capMultiplier`.
- `PackController` changes energy capacity and regeneration, installs a health damage modifier,
  drains energy over time, heals, tracks active state, and owns deployed-object state.
- Hitscan spread currently uses `UnityEngine.Random`; homing flare seduction uses `Random.value`.
- Server/world events do not naturally have the player `actionSequence` required by the proposed
  event key.

The list will keep growing. A test can only enforce completeness if the code first makes every field
declare its classification.

**Required correction:** every simulation component must use one enforceable pattern:

- explicit `CaptureState`, `RestoreState`, and `HashState` through a typed adapter; and
- every mutable field classified as state, immutable configuration, derived cache, per-tick scratch,
  or presentation-only.

This can be implemented with attributes plus a source generator/analyzer, or with explicit state
records and an analyzer that forbids unclassified mutable fields. An ordinary reflection inventory
without classification is insufficient.

### P0. New gameplay defaults to bypassing the architecture

The runtime currently contains 149 C# files. A current static scan finds:

| Direct dependency | Current surface |
|---|---:|
| `Time.*` | 129 references across 55 files |
| `Instantiate` / `Destroy` | 48 references |
| direct `Physics.*` queries | 26 references |
| `GameEvents.*` | 71 references |
| nondeterministic/random identity calls | 5 references |

Not all of these are multiplayer bugs—many are presentation or offline-only. The problem is that
nothing mechanically classifies them. A new game-affecting component can use the same familiar
patterns and silently become frame-clocked, locally authoritative, non-replayable, or impossible to
late-join.

Revision 4 therefore remains safe only while every contributor perfectly remembers the plan.

**Required correction:** add a simulation boundary with forbidden-dependency enforcement. The build
must fail when game-affecting simulation directly reads Unity time/input/randomness, spawns or
destroys objects, emits static presentation events, accesses `NetworkManager`, or performs an
unclassified world query.

---

## What will break as the game evolves

| Future change | Likely failure | Durable protection |
|---|---|---|
| Add a field to `PlayerMotor`, weapon, energy, ammo, or pack state | Restore/replay omits it; correction loops or exploits appear | Classified state fields, generated capture/hash, restore-completeness tests |
| Add a new `Update()` gameplay component | It runs at render rate or on the wrong peers | Explicit simulation pipeline; analyzer forbids gameplay `Update` outside adapters |
| Add a timer or cooldown | It uses `Time.time` and cannot rewind | Tick deadlines through `SimContext`; lint/analyzer bans Unity time in simulation |
| Add spread, proc chance, AI choice, loot, or flare behavior | Client/server or replay chooses different results | Named deterministic RNG streams with captured seed/counter; server-only randomness where prediction is unnecessary |
| Add a projectile, deployable, vehicle, drone, or pickup | Local `Instantiate` creates duplicates; `Destroy` bypasses despawn | Server-owned entity lifecycle service with stable spawn/action IDs and pooling adapters |
| Add VFX, audio, feed, achievements, or telemetry to a gameplay event | Rollback duplicates it | Commit-only event channel and dedup key; simulation cannot call presentation bus |
| Add a physics query, moving platform, dynamic collider, or new layer | Prediction sees a different world or query order | `ISimWorldQuery`, supported-surface contract, layer/collider validation, shared-scene scenarios |
| Tune armor, weapons, packs, gravity, physics settings, or terrain | Client and server run different simulation configuration | Immutable per-match `SimulationConfig` plus content/physics manifest hash at handshake |
| Rename/move/re-forge a prefab or ScriptableObject | Network type or content identity changes | Explicit stable IDs and generated registry; never use paths, names, or incidental prefab hashes as protocol identity |
| Add a weapon action or pack toggle | Command grows ad hoc RPCs; pressed input fires twice across two substeps | Versioned action schema, reserved budget, once-per-game-tick edge consumption |
| Add vehicles, flags, stations, trading, or seat transitions | Avatar-only state cannot represent atomic multi-entity changes | Authoritative transaction commands with validation and idempotent action IDs |
| Change relevance/LOD policy | Targets vanish, objectives leak, or wallhack surface changes | Relevance classes and observer-path contract tests |
| Build a newer client/server pair | Serialization or content mismatches fail unpredictably | Protocol/content/build handshake and explicit mismatch policy |
| Disable domain reload, reconnect, or change scenes | Static registries/events retain stale state | World/session-scoped services, teardown contracts, repeated-session tests |
| Add a feature under deadline | Multiplayer work is deferred until “later” | Multiplayer Definition of Done and fail-closed feature classification |

---

## The multiplayer durability layer to build

### 1. A bounded simulation assembly

The current `Tarsiege.Runtime` assembly references Input System, Cinemachine, URP, Mathematics, and
Animation Rigging. That is convenient for single-player development but cannot enforce a simulation
boundary.

Create a smaller assembly such as `Tarsiege.Simulation` containing commands, state value types,
rules, tick scheduling, deterministic RNG, event records, authority-independent validation, and
serialization contracts. It must not reference Input System, Cinemachine, UI, URP, audio, VFX, NGO,
or presentation code.

PhysX/`CharacterController` integration may remain in a Unity adapter assembly; it should be reached
through an explicit world-query/motor adapter rather than turning the entire simulation back into a
global Unity dependency.

Suggested dependency direction:

```text
Tarsiege.Simulation
        ▲
        │
Tarsiege.Simulation.Unity   Tarsiege.Presentation
        ▲                         ▲
        └──────── Tarsiege.Runtime/Composition
                          ▲
                   Tarsiege.Networking
```

The exact names are negotiable. The one-way boundary is not.

### 2. One explicit tick pipeline

Future systems need stable insertion points. Define and test an ordered pipeline such as:

```text
Accept commands
→ pre-simulation transactions
→ movement substep 1
→ movement substep 2
→ weapons/actions
→ projectiles and collisions
→ damage/impulse/death state
→ objectives/world rules
→ finalize state hash
→ build snapshots
→ commit confirmed effects
```

Do not let Unity component execution order become gameplay order. Define exactly how held inputs and
pressed edges behave across the two movement substeps: held values apply to both; a pressed/action
edge is consumed once at a named stage.

### 3. A required `SimContext`

All game-affecting systems receive a context containing only approved capabilities:

- game tick and fixed duration;
- authority/replay mode;
- deterministic RNG streams;
- world query interface;
- entity lifecycle interface;
- state mutation/event sinks;
- immutable match simulation configuration;
- diagnostics/trace sink.

No simulation code directly reads `Time`, `Input`, `UnityEngine.Random`, global singletons, static
`GameEvents`, or `NetworkManager`.

### 4. Typed, versioned state adapters

Each predicted or rewindable component owns a typed state record and adapter:

```text
Capture → Restore → Hash → Validate
```

State schemas require a version. Tests must prove:

- capture → mutate → restore returns the same state hash;
- restore → replay converges within the relevant contract;
- every mutable field is explicitly classified;
- default construction and schema upgrade/rejection behavior are defined;
- serialized golden vectors remain stable unless the protocol version changes.

Avoid one ever-growing `AvatarSimState` implementation that knows every component. Compose the
avatar state from registered component adapters in a fixed, generated order.

### 5. A policy for every gameplay entity and feature

Every network-relevant entity type must declare:

- authority owner;
- replication mode: none, state, deterministic spawn, or reliable event;
- prediction mode: none, owner, driver, or cosmetic-only;
- lifecycle owner and stable type ID;
- late-join source of truth;
- relevance class;
- rewind participation;
- configuration/content ID;
- maximum update/event budget.

Use a validated definition asset or code registration. Unclassified gameplay prefabs fail CI and
the headless build. “Local-only” must be an explicit classification, not the absence of networking.

### 6. Centralized entity lifecycle and effect commitment

Networked gameplay must not call `Instantiate`, `Destroy`, or the existing global `ObjectPool`
directly. Route it through an entity lifecycle service that:

- assigns stable entity and prediction IDs;
- validates server authority;
- supports predicted merge/cancel;
- records spawn/despawn for late join/replay;
- integrates pooling without changing network identity;
- makes repeated requests idempotent.

Likewise, replace simulation calls to static `GameEvents` with recorded domain events. A separate
commit adapter translates confirmed events to local VFX, audio, UI, telemetry, and progression.

### 7. Deterministic randomness as a first-class protocol input

Use named streams—for example movement, weapon spread, projectile presentation, AI, and world
events—with match/entity/action-derived seeds. Capture counters when a stream participates in
prediction or replay. For server-only decisions, replicate the result or presentation seed rather
than asking clients to reroll.

Add an analyzer rule preventing `UnityEngine.Random` inside the simulation boundary. The current
hitscan spread and homing-flare paths must be explicitly assigned to server-only or deterministic
streams when their multiplayer phase arrives.

### 8. Content and physics compatibility manifests

At match start, freeze an immutable `SimulationConfig` from all network-sensitive definitions and
settings: armor, weapons, packs, movement tuning, gravity, layer masks, physics settings, map/collider
revision, and protocol-relevant prefabs.

Generate a stable manifest and hash it. Connection approval rejects a client with a different
protocol or simulation-content hash. Presentation-only assets are excluded so skins/VFX can change
without invalidating simulation compatibility.

This is what makes ordinary tuning durable: a mismatch becomes an explicit rejection, not mysterious
correction spam.

### 9. Automated architectural guardrails

Start with inexpensive editor/CI checks and replace them with analyzers where justified:

- no `Time.*`, live input, `UnityEngine.Random`, `Instantiate`, `Destroy`, static `GameEvents`, or NGO
  calls in the simulation assembly;
- no mutable simulation field without an explicit classification;
- no network-relevant prefab without an entity policy and stable ID;
- no duplicate stable ID or message ID;
- no simulation-sensitive ScriptableObject omitted from the content manifest;
- no protocol schema change without a version change and golden serialization update;
- no new network message without a maximum-size and delivery-policy declaration;
- no build counted as evidence unless console, build, test, and artifact prerequisites pass.

An `rg`-based CI check is acceptable as the first implementation. A Unity-aware Roslyn analyzer and
prefab/content validator are the durable end state.

### 10. Diagnostics that explain drift

Every correction and rejection should carry a machine-readable reason:

- state hash mismatch by component;
- position/velocity/attachment threshold;
- command missing, duplicate, stale, future, or rate-excessive;
- content/protocol mismatch;
- predicted artifact merge/cancel timeout;
- event duplicate suppression;
- relevance transition;
- server overrun;
- bytes and serialization time by message/entity type.

Without component-level reasons, future feature additions will manifest only as “netcode feels bad.”
Durability requires making the first bad tick diagnosable.

---

## Multiplayer Definition of Done for every future gameplay feature

A gameplay feature is not complete until all applicable answers are recorded and tested:

1. Who is authoritative?
2. Which clock advances it?
3. Is it predicted, interpolated, server-only, deterministic-spawned, or local-only?
4. What state is captured, restored, hashed, replicated, and late-joined?
5. What is immutable configuration, and is it in the content manifest?
6. Which inputs/commands cause it, and how are they validated and made idempotent?
7. What randomness does it use, and who owns the seed/result?
8. How does it spawn, despawn, pool, reconnect, and survive scene changes?
9. Which effects are reversible and which are committed once?
10. What is its relevance and bandwidth budget?
11. How does it behave under rollback, loss, jitter, reordering, duplication, and sequence wrap?
12. What does a late joiner receive?
13. What dedicated-server test proves it?
14. What telemetry identifies its failures?
15. What compatibility/schema version changes, if any?

The feature template should create these placeholders automatically. An unanswered applicable item
fails review rather than becoming deferred multiplayer debt.

---

## Required amendments to revision 4

### Phase A

Add:

- choose and reconcile the canonical multiplayer documents;
- establish `Tarsiege.Simulation` (or equivalent) and its dependency rules;
- implement `SimContext`, explicit tick pipeline, deterministic RNG, and lifecycle/event interfaces;
- define stable ID registries, protocol version, and content manifest format;
- create initial architecture lint/validation in CI;
- generate the volatile project-status artifact instead of hand-maintaining it.

### Phase B

Run B1 after target builds exist. Run B2 only after the permanent clock, movement state adapter, and
state hash exist. Do not create a disposable shadow-simulation architecture.

### Phase C

Implement typed component state adapters and field classification, not merely a reflection inventory.
Add committed-event and entity-lifecycle paths before migrating death/projectile behavior.

### Phase D

Add golden serialization vectors, component-level divergence diagnostics, content-hash rejection,
and repeated-session/domain-reload-disabled tests to the acceptance gate.

### Phase E and later

Require every new entity and feature to pass the Definition of Done and entity-policy validator.
Track bandwidth and correction metrics by type so later content additions cannot consume an
unattributed shared budget.

---

## Approval conditions

Revision 4 can move into implementation after these five conditions are incorporated:

1. Correct the B2/C ordering.
2. Remove volatile current blockers from the durable plan and generate status against a commit.
3. Reconcile `MULTIPLAYER_DESIGN.md`, revision 4, ADRs, and code references into one authority chain.
4. Specify and schedule the multiplayer durability layer—simulation boundary, context, pipeline,
   classified state, lifecycle/events, stable IDs, content hash, and automated guardrails.
5. Adopt the multiplayer Definition of Done for all future game-affecting work.

With those additions, the plan stops being a one-time multiplayer conversion and becomes an
architecture the unfinished game can safely grow inside. Without them, revision 4 will likely work
for the vertical slice and then erode feature by feature as ordinary Unity code reintroduces render-
time simulation, local object lifecycle, nondeterministic randomness, and untracked mutable state.
