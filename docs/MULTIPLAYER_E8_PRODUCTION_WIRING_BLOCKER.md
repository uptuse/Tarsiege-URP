# E8 production wiring blocker — no authoritative completed-tick signal

**Date:** 2026-08-14  
**Disposition (closed 2026-08-14):** the seven-item activation gate is landed. This document keeps
the original blocker analysis below because it defines the failure modes the implementation now
guards. `SimulationHost` owns a typed, session-generation-scoped server/live callback;
`ServerOverrunRuntime` requires a shed receipt before refusal and a match-abort receipt before
transport shutdown; and the legacy `PlayerMotor` diagnostic signal has no route into E8.

Production budget: observation 1 sheds, 2 refuses, 3 aborts. This is the shortest non-collapsed
ladder consistent with the plan's zero-overrun tolerance. Focused Unity evidence: 11/11 EditMode and
3/3 PlayMode, including retained accumulator debt, a production-controller abort path, and a
negative legacy-signal test.

## 1. The existing signal is not a safe policy input

`SimulationDiagnostics.TickOverrun` is `Action<int>`. Its only argument is backlog depth. It carries
no completed `SimTick`, no authority, no execution mode, and no source kind.

Two different clocks publish through that same event:

1. `RuntimeSimDiagnostics.Counter` forwards `SimMetrics.TickOverrunBacklogTicks` after the serial
   `SimulationHost` catch-up loop.
2. `PlayerMotor.Update` forwards its local presentation-era accumulator backlog.

`NetworkSessionController` therefore cannot prove that an event:

- came from the authoritative serial host rather than a local avatar motor;
- followed a fully completed logical tick rather than a frame-local motor step;
- belongs to the currently active server match; or
- is ordered relative to another overrun after tick wrap, reconnect, or scene replacement.

Using NGO `NetworkTickSystem.LocalTime`, `Time.frameCount`, or wall time to fill the missing tick would
create a second clock and violate §C2/§C3. Using `SimulationHostBootstrap.Instance.Host.CurrentTick`
inside the controller would couple a persistent bootstrap object to a scene singleton and still
leave the shared `PlayerMotor` event ambiguous. Neither is an acceptable substitute.

### Required signal

The serial-host owner must publish a typed record **after `_tick = candidateTick` commits and after
the backlog is calculated**, for example:

```text
AuthoritativeOverrunReport {
    SimTick completedTick;
    int backlogTicks;
    SimulationAuthority authority;       // must be Server
    SimulationExecutionMode mode;        // must be Live
    ulong sessionGeneration;              // rejects stale scene/session reports
}
```

The callback must be emitted only by `SimulationHost`; the legacy `PlayerMotor` signal may remain
for local diagnostics but must not reach E8. A no-overrun completed-tick callback, or a clearly
documented monotonic-overrun callback, must define how sparse reports advance the policy. The
controller must never infer missing logical ticks were skipped: `SimulationHost` already retains
accumulator debt and E8 must not call `ResetPending` as a catch-up policy.

## 2. “Shed telemetry/replay” has no production control seam

No production replay recorder exists under `Assets/Scripts`. `NetworkTraceRecorder` is an evidence
writer, not the §C2 replay recorder or a telemetry batching service. It exposes no pause/shed API;
its `End`, `Write`, and writer disposal methods are private. Disabling it would also remove the
evidence needed to prove the later refuse/abort order.

The observability backend documents terminal-overrun gaps, but no Unity telemetry batcher consumes
that contract.

### Required shedding contract

Production composition needs a bounded control owned by the server session, such as:

```text
IServerNonessentialWorkControl.TryShed(
    SimTick completedTick,
    string registeredReason,
    out NonessentialWorkShedReceipt receipt)
```

The receipt must independently prove telemetry batching and replay recording are stopped (or
explicitly absent), be idempotent, and leave an essential terminal-action sink alive. The first E8
transition may advance only after that receipt succeeds. “There is no recorder” must be represented
as a composition fact, not guessed by a scene scan.

## 3. Admission refusal is available but cannot safely lead the ladder

`NetworkSessionController.OnConnectionApproval` is a valid refusal seam. Once the policy reaches
`AdmissionsRefused`, it can set:

```text
response.Approved = false
response.CreatePlayerObject = false
response.Pending = false
response.Reason = server_overrun_refused_admission
```

and record the existing registered code. This step was deliberately not landed alone: without the
typed authoritative signal and a successful shedding receipt, it could run first and falsify the
required order.

## 4. Match abort has no reason-bearing authority seam

`MatchDirector.AbandonMatch()` is a scene-static offline/front-end exit. It accepts no reason or
`SimTick`, returns no receipt, and does not define dedicated-server disconnect/shutdown behavior.
`NetworkSessionController.Shutdown()` ends transport state but does not authoritatively end a match
or publish a match-abort reason. Calling both by scene lookup would be an order-dependent
approximation, not §C2's terminal action.

### Required abort contract

The authoritative match lifecycle owner needs an idempotent API such as:

```text
IAuthoritativeMatchTermination.TryAbort(
    SimTick completedTick,
    string registeredReason,
    out MatchAbortReceipt receipt)
```

It must end gameplay after the named completed tick, preserve the reason
`server_overrun_match_aborted`, define whether clients are disconnected before or after final match
state, and expose a receipt so transport shutdown cannot race ahead of the match abort.

## 5. Budget selection remains unowned

The pure policy constructor requires two finite observed-overrun thresholds: refusal (at least the
second observation) and abort (strictly later). No production values are frozen in
`MULTIPLAYER_DESIGN.md`, the E preregistration, or a settings asset. Hard-coding the test values
`2/3` into `NetworkSessionController` would turn fixture convenience into an unreviewed live
policy. The production composition must inject reviewed values and record them in the run manifest.

## 6. Minimum activation gate

Production wiring is safe only when all of the following exist:

1. a typed, server-live-only overrun report carrying the committed `SimTick` and session generation;
2. an idempotent nonessential-work shedding receipt covering telemetry and replay;
3. controller approval refusal using `server_overrun_refused_admission` only after that receipt;
4. an authoritative, reason-bearing match-abort receipt;
5. reviewed finite refusal/abort budgets injected into the policy;
6. an integration test that records exactly
   `server_overrun_shed_nonessential` → `server_overrun_refused_admission` →
   `server_overrun_match_aborted` and proves no logical tick was reset or skipped; and
7. a PlayMode server test showing a `PlayerMotor` accumulator overrun cannot trigger E8.

The activation gate above is now satisfied. `E8-overrun-policy-absent` is retired: the pure state
machine and its production controller path are both landed. Native 64-player CPU evidence remains
owned by the separate E-GATE and is not inferred from these focused tests.
