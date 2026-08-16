# Architecture Decision Records

One immutable record per decision. **Never edit a decided ADR** — supersede it with a new one and
mark the old one `Superseded by ADR-NNNN`.

| Field | Meaning |
|---|---|
| **Status** | `Proposed` · `Decided` · `Superseded by ADR-NNNN` |
| **Context** | What forced the decision |
| **Decision** | What was chosen |
| **Consequences** | What this costs and forecloses |
| **Evidence** | What would falsify it |

Durable contracts live in [`../MULTIPLAYER_DESIGN.md`](../MULTIPLAYER_DESIGN.md) (cited by `§C`
anchor). Sequence and gates live in [`../MULTIPLAYER_PLAN.md`](../MULTIPLAYER_PLAN.md). Volatile
status is generated into `../STATUS.generated.md` and is never hand-written.

## Index

| ADR | Title | Status |
|---|---|---|
| [0001](0001-tarsiege-not-firewolf.md) | Tarsiege is the game, not Firewolf | Decided |
| [0002](0002-ngo-for-transport-custom-replication.md) | NGO for session/transport; custom replication and prediction | Decided |
| [0003](0003-authoritative-tick-60hz.md) | 60 Hz authoritative tick with two 120 Hz movement substeps | Decided |
| [0004](0004-design-for-64-ship-what-passes.md) | Design for 64 players, ship what passes the gates | Decided |
| [0005](0005-relevancy-anticheat-tradeoff.md) | Relevancy visibility policy and its wallhack exposure | Superseded by ADR-0009 |
| [0006](0006-bots-enter-through-the-simulation-boundary.md) | Bots enter through the simulation boundary, not beside it | Decided |
| [0007](0007-dynamic-collider-and-scene-entity-identity.md) | Dynamic collider and scene-entity identity | Decided |
| [0008](0008-network-avatar-entity-id-namespace.md) | The low entity-id band is the network-avatar namespace | Decided |
| [0009](0009-hybrid-relevancy-and-community-anticheat.md) | Hybrid relevancy and community-server anti-cheat posture | Decided |
| [0010](0010-windowed-decay-overrun-ladder.md) | The server-overrun ladder escalates on a decaying window, not a lifetime count | Decided |
