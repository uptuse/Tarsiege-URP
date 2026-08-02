# ADR-0004 — Design for 64 players, ship what passes the gates

**Status:** Decided · 2026-08-01

## Context

64 players scales bandwidth, server CPU, and relevancy complexity roughly linearly. Tribes 2 shipped
at 64; Tribes: Ascend — the tight competitive one — was 16v16. 32 players already feels full on a
large map, so 64 may be a round number rather than a design requirement.

Committing to 64 as an unconditional pillar means a failed gate becomes a schedule crisis. Committing
to 32 up front forecloses a genre expectation before any evidence exists.

## Decision

**Budgets, relevancy, and protocol are designed for 64 throughout.** Shipping player count is
whatever passes the Phase E gates. A failed render, bandwidth, or correction gate produces an
explicit descope decision, not a slip.

## Consequences

- More engineering up front than targeting 32 — the relevancy layer must exist rather than being
  optional.
- 32 remains reachable at any point without redesign, because degrading player count does not change
  the protocol.
- Player count is **not** a remedy for prediction or attachment instability. Those are per-client
  problems; halving the roster changes neither RTT nor whether PhysX branches agree. Off-ramps must
  stay paired to their actual cause.

## Evidence that would falsify it

Phase E showing 64 fails the client render gate (63 animated remotes at ≤ 16.67 ms p95 on named
hardware) or the derived bandwidth gate, while 32 passes both comfortably.
