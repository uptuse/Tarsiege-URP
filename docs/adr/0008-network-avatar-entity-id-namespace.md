# ADR-0008 — The low entity-id band is the network-avatar namespace

**Status:** Decided (2026-08-07)
**Decided by:** frontier-tier adversarial design review (D-3 package verdict, ruling OQ-8), binding
under the user's standing delegation. Recorded here because the docs contract requires a *new*
record for a new decided namespace declaration — a decided ADR is never edited.

**Relationship to ADR-0007:** extends, supersedes nothing. ADR-0007 R3 decided *"two derivations, no
allocators"* and named three bands — avatars `1<<48`, scene-authored `1<<49`, sim-spawned `1<<50`.
It did not say what the region *below* `1<<48` is, and that silence is what this record closes.

## Context

Four entity-id producers exist today, and only three of them live in a named band:

| Producer | Construction | Anchor |
|---|---|---|
| offline avatars | `LocalEntityIdBase = 1UL << 48`, monotonic | `SimulationHostBootstrap.cs:23,:72` |
| **networked avatars** | `new EntityId(NetworkObjectId)` — **NGO's raw counter: no tag bit, no mask, no guard** | `NetworkPlayerOwnership.cs:291`, `:522`, `:717` |
| scene-authored | bit 49, FNV over a stable scene key | `SceneAuthoredEntityIds.cs:31,:44-51` |
| simulation-spawned + projectiles | bit 50, 50 hashed low bits | `SimulationSpawnedEntityIds.cs:25`; `ProjectileEventIdentity.cs:42` |

Non-overlap of the networked-avatar ids with the three tagged bands is asserted nowhere and hedged
in the tree itself — *"cannot meet within any credible session"*
(`SimulationSpawnedEntityIds.cs:20-23`). Nothing stops an `NetworkObjectId` reaching `1<<48`, and
there is no `IsAvatar(...)` predicate analogous to `SceneAuthoredEntityIds.IsSceneAuthored`
(`:56-59`).

D-3 is what makes the silence load-bearing rather than merely untidy: **a predicting client cannot
key a reconciliation registry on a namespace nobody has named**, and in a *host* session both avatar
allocators run simultaneously — `AdoptOfflineAvatars` minting bit-48 ids while `RegisterAvatar`
takes NGO ids — with no shared registry reconciling them.

## Decision

**R1 — The region `[1, 1<<48)` IS the network-avatar namespace.** It is declared, not moved. No
existing id changes value; the band acquires a name and a guard instead of a tag bit.

**R2 — `FromNetworkObjectId(ulong)` is the only construction path, and it throws on `>= 1UL << 48`.**
The three `new EntityId(NetworkObjectId)` call sites route through it. One comparison converts the
tree's "cannot meet within any credible session" hedge into an invariant that fails loudly at the
moment it would otherwise become a silent aliasing bug — an avatar id colliding with a scene entity
resolves a hit onto the wrong entity, which is the failure ADR-0007's *Evidence* section already
names as falsifying.

**R3 — `IsNetworkAvatar(EntityId)` is the predicate**, shaped after
`SceneAuthoredEntityIds.IsSceneAuthored`. The client registry keys on it.

**R4 — The ladder comment is updated in the same change.** A band that is guarded in code and
"untagged" in the comment beside it is a band the next reader will re-derive wrongly.

**R5 — Placement is Runtime, and the reason is the protocol surface.** The bound `1UL << 48` already
exists as `SimulationHostBootstrap.LocalEntityIdBase`, in `Tarsiege.Runtime`, alongside the other
avatar allocator. Declaring a new `const` under `Assets/Scripts/Simulation/` would add an A2-006
protocol atom for a value that is already declared one assembly up — and with v9 frozen and nothing
staged, that atom fails the gate on the day it lands. The guard and the predicate go where the bound
already is.

## Consequences

- **Rejected: tagging `NetworkObjectId` into bit 48.** It renumbers every networked avatar id — a
  migration with a wire-visible blast radius — to buy a property the guard already provides.
- **Rejected: leaving the split undeclared.** That is the status quo, and it is what D-3 cannot
  build on.
- **A throw is a new failure mode.** A session that somehow reached `NetworkObjectId >= 1<<48` used
  to alias silently and now refuses. That is the intended trade: an id space this project cannot
  reason about is worse than a session that stops.
- **The offline and networked avatar allocators still do not share a registry.** This record names
  the bands; reconciling a host's two live avatar allocators remains open and is D-3's client-
  registry problem, not this decision's.
- Nothing here touches the wire, moves a golden, or spends a protocol version.

## Evidence

Falsified if: a networked avatar id is ever legitimately required at or above `1<<48`; a producer
outside these four appears without a band; the guard fires in a session that was otherwise correct;
or a client registry keyed on `IsNetworkAvatar` mis-keys an offline-adopted avatar in a host
session.
