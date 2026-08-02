# Adversarial Review: Multiplayer Technical Contract

**Reviewed:** 2026-08-01  
**Source:** [`MULTIPLAYER_DESIGN.md`](MULTIPLAYER_DESIGN.md)  
**Related plan:** [`MULTIPLAYER_PLAN.md`](MULTIPLAYER_PLAN.md), revision 5  
**Verdict:** **Approve the direction. Make the blocking corrections below before treating the
contract as complete or using §C9 as a build gate.**

The rewrite succeeds at its main purpose. It is now a technical contract rather than a stale project
diary. It defines a compiler-enforced simulation boundary, one tick pipeline, constrained
capabilities, classified state, centralized lifecycle, deterministic randomness, compatibility
hashes, entity policies, diagnostics, and a multiplayer Definition of Done. Revision 5 also schedules
that durability layer as real Phase A2 work.

This is a much more durable foundation than the previous design. The remaining problems are narrower
but important: the contract says little about how commands and snapshots cross the boundary, several
concepts are still too coarse to be implementable without ambiguity, and the new documentation/status
authority chain already contains a generated false claim.

---

## What is now correct

- Durable contracts are separated from sequence, decisions, status, and historical reviews.
- The 60 Hz game tick / two 120 Hz movement substeps have unambiguous semantics.
- Gameplay order is explicit instead of relying on Unity execution order.
- `SimContext` constrains time, randomness, physics, lifecycle, and effects.
- Mutable fields require declared classification; reflection is correctly rejected as semantic proof.
- Component state is composed through typed adapters rather than an avatar god struct.
- External side effects are separated from replayable mutation.
- Stable IDs and simulation-content compatibility are explicit.
- New gameplay is intended to fail closed when it has no entity policy or Definition of Done.
- Cross-process PhysX bit identity is no longer required.
- Dedicated-server evidence is distinguished from host convenience.

These decisions should remain.

---

## Blocking findings

### P0. The contract has no command, snapshot, or late-join lifecycle

The document thoroughly defines simulation internals, but replication is summarized as “reads State
on server, writes State on clients.” That is too weak and is partly unsafe. A networking callback
must never write directly into live simulation state at an arbitrary point in a tick.

The previous plan identified these protocol requirements, but the stable contract does not retain
them: command sequencing and wrap, server acceptance windows, missing-command behavior, snapshot
ticks, owner acknowledgement, baselines, missing-baseline recovery, spawn/despawn ordering, scene
readiness, and late-join activation.

These are invariants, not phase details. Without them, two implementations can both claim compliance
while behaving incompatibly.

**Required correction:** add a durable section such as **§C16 — Command and replication lifecycle**.
It should state at least:

- Network callbacks only validate/parse and enqueue bounded data. Simulation consumes it at named
  tick boundaries.
- A client emits at most one `PlayerCommand` per game tick; commands contain quantized input/action
  intent, never trusted displacement or hit results.
- Sequence and tick fields have defined widths, wrap comparison, duplicate handling, future/stale
  windows, rate/byte limits, and missing-command policy.
- Held input may be repeated for a missing command only under an explicit bounded rule; pressed edges
  are never synthesized or repeated.
- Owner correction includes authoritative tick and last accepted command sequence.
- An incoming owner correction enters a reconciliation queue; it does not mutate the live capsule in
  a transport callback.
- Remote snapshots enter an interpolation/dead-reckoning buffer; they do not run remote gameplay.
- Spawn/full baseline precedes references, deltas, and events for an entity.
- Missing or invalid baselines trigger bounded full-baseline recovery.
- Despawn has defined ordering relative to final state and committed events.
- A late joiner receives a complete baseline and remains inactive until scene/content readiness and
  baseline application are acknowledged.
- Replaceable state and must-arrive transitions have explicit delivery policies; transport ordering
  is never assumed unless the selected mode guarantees it.

This is the largest remaining architectural omission.

### P0. “State hash” currently means three incompatible things

The tick pipeline finalizes a state hash, adapters expose `Hash`, diagnostics report component hash
mismatch, and the determinism contracts accept bounded cross-process PhysX divergence. A single raw
hash cannot serve all of those purposes.

- **Restore-completeness hash:** must be exact and bit-sensitive within one process.
- **Cross-process divergence digest:** raw floats will differ harmlessly; it must use canonical,
  component-specific quantization or comparison bands.
- **Configuration/content hash:** must be stable across machines and built from canonical immutable
  data, not runtime state.

If all three use an exact raw-state hash, ordinary sub-tolerance PhysX drift becomes a total mismatch
every tick. If all three use a quantized hash, capture/restore can miss meaningful low-bit state.

**Required correction:** name and specify three separate mechanisms:

1. `ExactStateHash` for same-process capture/restore.
2. `DiagnosticStateDigest` with component-defined canonicalization for client/server comparison.
3. `SimulationContentHash` for handshake compatibility.

Diagnostics should report the first differing component and its typed error values, not only a hash.

### P0. Immediate predicted feedback does not fit the three side-effect layers

Layer 2 contains “predicted reversible artifacts” that are later merged or cancelled. That covers a
predicted projectile object. It does not cover immediate recoil, muzzle flash, controller rumble, or
weapon audio: once shown or played, those cues are not meaningfully reversible, yet waiting for server
confirmation violates the zero-input-delay goal.

Rollback must also not replay them, and authoritative confirmation must not display them a second
time. A rejected action may leave a harmless speculative cue even though no shot existed.

**Required correction:** refine layer 2 into two explicit policies:

- **Reversible predicted artifacts:** spawned objects/trails that merge or cancel by prediction key.
- **Speculative local cues:** keyed to a local action, displayed at most once, never replayed or
  repeated on confirmation, and accepted as cosmetically uncorrectable if the server rejects.

Also define the **confirmation frontier** used to commit and trim events: which authoritative tick or
ack makes an effect eligible, how long dedup keys are retained, and what happens on reconnect or a
hard snap. “Emitted once” must mean at-most-once locally under replay and retransmission; the server
may resend a reliable event until it is acknowledged.

### P0. `ISimWorldQuery` does not yet define the prediction world

“Both sides see the same world in the same order” is an aspiration, not yet a policy. Static terrain
can be matched by content hash. Dynamic objects cannot be assumed identical: remote avatars,
vehicles, deployables, doors, force fields, and moving platforms arrive at different times and may be
interpolated on the client.

The ordering concern is concrete. Unity documents `Physics.RaycastAll` result order as undefined, and
overlap queries are likewise not a stable gameplay ordering. Sorting only by float distance still
needs a stable tie-breaker.

**Required correction:** §C6 must define:

- which collider classes owner prediction queries against;
- whether player-player and player-vehicle blocking is predicted, approximated with authoritative
  proxies, or server-only;
- the supported moving-surface/platform policy;
- canonical result ordering by quantized distance plus stable entity/collider role ID;
- behavior for equal/tied hits and objects with no stable simulation identity;
- query result limits and overflow behavior;
- when transforms are synchronized relative to the tick pipeline.

Do not sort by Unity instance ID; it is not a cross-process identity. Existing unsorted overlap paths
must be classified or corrected as their systems enter the simulation boundary.

### P0. The new status authority chain already generates an incorrect violation

The document correctly says volatile status should be generated. Generation alone does not make a
claim true.

`Tools/generate-status.sh` hard-codes this row:

> Player movement is owner-authoritative; clients are trusted with their own position.

The current player prefab is configured with `NetworkTransform.AuthorityMode: 0`. NGO 2.11 defines
enum value `0` as `Server`, and `PrefabForge.OwnerAuthoritativeMovement` is currently `false`. The
warning in `NetworkPlayerOwnership` is conditional scaffolding; it does not prove that owner
authority is active.

The generator also says it holds compile/test results, then explicitly does not capture them. The
linked `docs/adr/` directory does not currently exist.

**Required correction:**

- Generate known violations from Unity/editor validators or code/asset inspection; never hard-code a
  changing conclusion.
- Make status rows include evidence source and commit/artifact ID.
- Let CI/Unity populate compile and test results, or rename the section to say they are unavailable.
- Create the ADR directory and initial decisions before advertising it as the rationale authority.
- Treat whole-runtime dependency counts as migration heuristics, not violations. Until files are
  classified, growth can be legitimate presentation work.

This finding does not invalidate the technical contract. It invalidates the current proof that the
new documentation authority chain is already operational.

---

## Major findings

### P1. The assembly diagram does not match its own state-flow claim

Presentation reads simulation state, so `Tarsiege.Presentation` needs a one-way reference to the
simulation state contracts. The diagram does not show that edge. Replication also handles commands,
lifecycle, baselines, and domain events—not only State.

The future networking assembly should be prohibited from referencing presentation, UI, Cinemachine,
URP, or audio. Otherwise dedicated-server stripping remains convention rather than compiler-enforced
architecture.

Revise the diagram and dependency rules to show:

- Presentation → Simulation contracts;
- Simulation.Unity → Simulation;
- Networking → Simulation contracts and only the minimum Unity/composition adapters it requires;
- no Networking → Presentation dependency;
- composition/bootstrap as the only layer allowed to wire the three together.

### P1. Entity policy modes must be composable and role-specific

“Replication mode: none / state / deterministic spawn / reliable event” is presented as one choice,
but real entities need combinations. A projectile may use deterministic spawn, sparse correction
state, and a reliable impact event. A vehicle may be driver-predicted for one client and interpolated
for everyone else. A flag has state plus reliable transitions.

Model entity policy as a set of channels/capabilities with role-specific behavior, not one enum.
Validate the combination and its aggregate budget.

### P1. The local-only Definition of Done exemption is too broad

§C14 lets a feature declared local-only answer items 1–3 and stop. A misclassified feature can then
avoid proving that it never writes simulation state, never appears on a headless server, never uses a
simulation-sensitive asset, and survives scene/session teardown.

Local-only should still prove:

- it cannot mutate or query authoritative state except through read-only presentation views;
- it is stripped or inert on the dedicated server;
- its assets are excluded from `SimulationContentHash`;
- it has no network lifecycle or bandwidth;
- reconnect/scene teardown leaves no static state.

Then the remaining gameplay-specific questions may be marked not applicable.

### P1. Content hashing needs a canonical serialization contract

Do not hash raw Unity asset files, YAML, GUID-dependent object graphs, dictionary enumeration order,
instance IDs, or platform-specific collider artifacts. `SimulationContentHash` must be built from
stable IDs and normalized protocol values in a fixed order and byte format.

The contract should define how map/collider revision is produced and how the validator prevents a
supposed presentation-only prefab change from altering a collider or gameplay layer.

### P1. Deterministic RNG needs an algorithm contract

Named streams and captured counters are correct, but seed identity alone is insufficient. Specify a
fixed algorithm/version, integer seed derivation, overflow behavior, and serialization. Do not use
runtime-dependent `GetHashCode`, `System.Random`, or string hashing. A deliberate RNG algorithm change
is a protocol/content version change.

### P1. Server overrun needs a terminal operational policy

“Run every scheduled tick” correctly forbids skipping logical time, but an overloaded server cannot
catch up forever without entering a spiral. Define the unhealthy-server path: emit overrun metrics,
stop admitting players or shed non-gameplay work, then terminate/abort the match after a bounded
threshold. Never silently drop a logical tick, and never promise unbounded catch-up.

### P1. Clean-console evidence needs an allowlist, not literal silence

Unity, packages, and platform layers can produce known benign warnings. Require zero unexpected
errors/exceptions and an allowlisted, count-bounded warning baseline. Otherwise a literal “dirty
console” rule will either reject every build or train developers to clear/ignore the gate.

---

## Non-negotiables that need precise wording

### `PlayerMotor.Tick` scope

“The only movement integrator” conflicts with vehicles and any future non-infantry locomotion.
Rewrite it as the sole **infantry-avatar** movement integrator, or state the invariant semantically:
owner prediction and server authority call the same locomotion implementation.

### Remote prediction

“Remote players are interpolated, never predicted” should mean they never run authoritative gameplay
prediction. Presentation may need bounded velocity extrapolation/dead reckoning, especially at the
5 Hz far tier. Define its maximum horizon and snap/rebuffer behavior.

### Side-effect-free simulation

Simulation necessarily mutates explicit simulation state. Rewrite “side-effect-free within a tick”
as:

> Re-runnable and free of external irreversible effects; a tick mutates only explicit `SimState` and
> deterministic command/event buffers through `SimContext`, with bounded allocation behavior.

This also resolves the tension between §C4's lifecycle/event capabilities and §C15.5.

### Forge rule

“Forge steps are batchmode-only; invoking one interactively corrupts the terrain asset” is not a
multiplayer invariant and is not supported by the cited contract structure. It belongs in the build/
terrain pipeline contract, where its cause and validator can be maintained. Remove it from §C15.

### PhysX wording

PhysX/Unity does not **guarantee no** two processes will ever match; it simply does not guarantee
cross-process or cross-platform bit identity. Use the latter wording.

---

## Required contract amendments

1. Add §C16 for command ingestion, snapshot application, baselines, lifecycle ordering, and late
   join.
2. Split exact restore hash, diagnostic divergence digest, and simulation-content hash.
3. Add speculative at-most-once local cues and a confirmation frontier to §C5.
4. Define the dynamic prediction world and canonical physics-query ordering in §C6.
5. Correct the dependency diagram and forbid networking-to-presentation coupling.
6. Make entity replication/prediction policies composable and role-specific.
7. Tighten the local-only Definition of Done.
8. Define canonical content serialization and deterministic RNG algorithm/version.
9. Add bounded unhealthy-server and warning-allowlist policies.
10. Correct §C15's movement, remote extrapolation, side-effect, PhysX, and forge wording.
11. Repair the generated-status/ADR authority chain and derive asset violations from evidence.

---

## Final assessment

The rewrite has crossed an important threshold: it now describes an architecture that can resist
ordinary feature growth, not merely a path to one multiplayer demo. The remaining changes do not
require another strategic reset. They make boundary crossings precise—network ingress, snapshots,
late join, dynamic physics, hashes, immediate local cues, and operational failure.

After those amendments, the contract is suitable to freeze as the durable authority for Phase A2
implementation. Until then, the simulation core is well specified, but the protocol edges where most
multiplayer failures occur are still underspecified.
