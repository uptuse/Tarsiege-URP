# ADR-0002 — NGO for session and transport; custom replication and prediction

**Status:** Decided · 2026-08-01
**Contract:** [§C1](../MULTIPLAYER_DESIGN.md), [§C16](../MULTIPLAYER_DESIGN.md)

## Context

An earlier revision recommended Photon Fusion 2. That recommendation was formed by reading the HDRP
project while this URP repo had already installed NGO 2.11, Unity Transport 6.5, Multiplayer Play
Mode, and Multiplayer Tools, and had written a session controller and ownership component. It was
made against a stale picture and was withdrawn.

Netcode for Entities was then considered and rejected: no DOTS packages are installed, and adopting
it means either calling managed PhysX from ECS — discarding the parallelism that justifies it, at
64 players × substeps × five ground samples per probe — or porting collision to Unity Physics, which
changes collision semantics beneath a ski constraint tuned against PhysX sweeps.

## Decision

**NGO provides session lifecycle, spawn/despawn, ownership, and transport only.**

Avatar state replication, prediction and reconciliation, and relevancy are **custom**, built behind a
transport-agnostic interface. `NetworkVariable` cannot express per-client, per-entity send-rate
budgets, so it is not used for avatar state.

## Consequences

- No framework predicts a custom ski surface-constraint, and fidelity-LOD is game-specific under any
  stack — so the prediction loop and snapshot layer are being written regardless of framework. The
  marginal cost of NGO over Fusion or Entities is scaffolding that would be partly bypassed anyway.
- NGO's own replication primitives are largely unused for gameplay state, so its value is narrower
  than "we use NGO" implies. Say what it is used *for*.
- Because the custom layers sit behind interfaces, this decision is reversible at moderate cost.

## Evidence that would falsify it

Phase E measurement showing NGO's transport or connection handling cannot sustain 64 clients at the
§C2 command and snapshot rates within the server CPU budget, with the custom layer accounted for
separately.
