# ADR-0001 — Let Gravity Wait is the game, not Firewolf

**Status:** Decided · 2026-08-01 · product name amended 2026-08-21

> “Tarsiege” below is the retained internal project/namespace name. The shipping game is
> **Let Gravity Wait**; the technical decision recorded here is unchanged.

## Context

Two projects targeted the same Tribes-like game. Firewolf (`~/Desktop/UnityBuild`) already had a
working 64-player Rust authoritative server — delta compression, per-client interest management,
lag compensation with interpolation-delay correction, 599 tests — with a live Unity C# client.
Tarsiege had no multiplayer at all, but owned the ski constraint, the URP work, and the CTF systems.

Firewolf's movement is client-authoritative: the client computes displacement and the server
validates heuristically. Its own `speedhack.rs` concedes that a cheat sitting just under threshold
never fires. That flaw is downstream of a language wall — a Rust server and a Unity client cannot
cheaply share one movement integrator, so client authority becomes the pragmatic answer.

## Decision

**Let Gravity Wait is the game.** Firewolf is reference material — its delta codec, relevancy tiering, and
lag-comp implementation are worth reading before building the equivalents — but its stack is not
adopted and it is not a dependency.

## Consequences

- The 64-player replication layer must be built rather than inherited. Months of Firewolf's work is
  not reused directly.
- In exchange, movement authority is correct by construction: server and client run the same C#
  integrator, so there is no language wall forcing client authority.
- Firewolf's netcode remains available to read when building §C16 and the relevancy layer.

## Evidence that would falsify it

Discovering that Tarsiege's ski constraint cannot be made predictable at all (see ADR-0005's sibling
risk), while Firewolf's client-authoritative model ships acceptably. That would make the language
wall a price worth paying rather than a flaw.
