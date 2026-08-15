# Multiplayer D-4 scope result — 2026-08-14

## Disposition

**SKIPPED — reserved protocol slot unspent.** The D-4 key-shape question and both implementation stages already shipped in the Phase C4/C5 work. D-4 must not redesign the key, add another ledger, or spend a second protocol version for the same behavior.

This is the execution map's conditional-skip outcome: event-key schema v2 already carries a stream discriminator, and ordinal allocation is global per `(source, tick, stream, sequence)` rather than per event type. The current protocol remains v10. The next protocol-owning D lane is D-6.

## Source census

| D-4 obligation | Landed source | Evidence |
| --- | --- | --- |
| Player/server/projectile/environment sequence spaces cannot collide | `Assets/Scripts/Simulation/SimulationEventKeys.cs` (`SimulationEventStream`, schema v2) | `C4LifecycleAndEventTests`, `C5GoldenVectorRoundTripTests` |
| Distinct event types cannot collide through per-type ordinal zero | `SimulationEventKeys` allocates one ordinal stream across all event types and rejects saturation | `C4LifecycleAndEventTests` |
| Retransmissions commit once; replay never commits | `Assets/Scripts/Simulation/CommittedEventLog.cs` plus `SimulationEventRouter` | `C4LifecycleAndEventTests.CommittedEventTests`, `CommitAdapterDrainsConfirmedEventsOnceAndSkipsReplay` |
| Retention derives from rollback plus reliable retransmission windows | `CommittedEventProtocol.RetentionTicks` and the bounded tick-ring in `CommittedEventLog` | `DPreCommittedEventEvictionTests`, `D3bEvictionTests` |
| Hard snap/reconnect discard pre-baseline keys | `CommittedEventLog.ResetToBaseline` and session capability reset wiring | `C4SessionCapabilitiesTests`, `D3bEvictionTests` |
| Confirmed events reach handlers without static `GameEvents` from the committed path | `Assets/Scripts/Runtime/Presentation/CommitAdapterSystem.cs` and `CommittedEventHandlers.cs` | `C4LifecycleAndEventTests`, `C4ProductionBackendTests`, `C4ProductionLifecyclePlayModeTests` |
| Client confirmation frontier is transport-owned; server may self-confirm only after drain | `ConfirmationFrontier` and `CommitAdapterSystem.Tick` | `D3DespawnExecutionTests`, `D3bHostNeverPredictsTests` |

The implementation class is named `CommittedEventLog`, not the map's proposed `CommittedEventLedger`, but it exposes the required compatibility surface (`TryCommit`, `Trim`, `ResetToBaseline`, `RetainedKeyCount`) and additional fail-closed outcomes. Adding a parallel class would create two dedup authorities.

## Verification snapshot

- Unity EditMode assembly completed 839 tests on 2026-08-14; the multiplayer/content failures introduced during this continuation are absent. Remaining failures are the inherited non-multiplayer red set.
- Unity PlayMode assembly remains at the documented 99 total / 93 pass / 6 inherited failures, with no networking or D-3b failures.
- `Tools/check-simulation-boundary.sh`: all A2 rules green; protocol v10, surface `c84c03cf571ad49e`, golden SHA-256 `44dc8771a34bac67f18d1a7beeb5e4663227a120d122500e781d7350535671e7`.
- `Tools/boundary/boundary check`: no regression.

## Route forward

D-4 is closed by census, not by a new mechanism. D-5 and D-8 may consume the existing event log, router, lifecycle service, commit adapter, and confirmation frontier. The single-writer protocol lane moves to D-6 baselines/recovery; any D-6 version transaction must begin from frozen v10 and use the repository's staged history/golden ritual.
