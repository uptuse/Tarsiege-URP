# ADR-0010 — The server-overrun ladder escalates on a decaying window, not a lifetime count

**Status:** Decided (2026-08-15)
**Decided by:** the project owner, during launch planning, on the D-9 native matrix finding.
**Contract:** [§C2](../MULTIPLAYER_DESIGN.md) (server overrun policy), §C13 (reason codes)
**Relationship:** supersedes nothing. §C2's ordered terminal path — shed non-gameplay work, then
refuse admissions, then abort with a reason code — is unchanged and still binding. This record
decides **when the ladder escalates**, which §C2 left as "a bounded overrun budget" and E8
implemented as a lifetime count.

## Context

E8 shipped `ServerOverrunTerminalPolicy` with the shortest non-collapsed ladder it could build:
observation 1 sheds, observation 2 refuses admissions, observation 3 aborts the match. The counter
it compared against was `_observedOverrunTicks` — **cumulative for the server's whole life, with no
decay** — and every state latched, so the machine could only ever climb.

The D-9 native Linux matrix made the consequence visible for the first time (run `31896113150`,
recorded in [`../MULTIPLAYER_D9_NATIVE_MATRIX_RESULT.md`](../MULTIPLAYER_D9_NATIVE_MATRIX_RESULT.md)):

```
t=0.302  server_started
t=2.447  tick_overrun backlog_ticks=10  ->  ShedNonessentialWork   (overrun_count 1)
t=2.448  tick_overrun backlog_ticks=2   ->  RefuseAdmissions       (overrun_count 2)
t=8.297  connection_approval_rejected   reason server_overrun_refused_admission
```

A two-tick backlog lasting about a millisecond, 2.4 seconds after start, closed the server to every
future joiner. The matrix's earlier AA pass had been luck: its client crawled through llvmpipe and
that run happened to record only one overrun.

For a community-hosted 16v16 server this is fatal in ordinary operation, not just in a lab. Overruns
are normal — a level-load hitch, a GC spike, a host machine that shares a core with something else.
Under a lifetime count every long-running server eventually reaches observation 2 and stops
admitting anyone, then reaches observation 3 and aborts a healthy match. The failure is silent: the
server keeps running, keeps playing, and simply never lets another player in.

The one-way shape was deliberate — the type is named `TerminalPolicy` and it exists to stop a death
spiral, which is a real risk. What was wrong is the trigger: a lifetime total answers "has this
server ever been late?", and the question §C2 needs answered is "is this server overloaded **now**?"

## Decision

**W1 — The ladder's budget is spent inside a sliding window of completed logical ticks.** Every
threshold is compared against the number of overrun ticks among the last `windowTicks` completed
logical ticks, not against a lifetime total. The window is measured in **ticks, never wall-clock
seconds**: the simulation owns the tick (ADR-0003), the policy already requires every completed
logical tick contiguously and in order, and one observation is therefore exactly one tick of window
travel. No clock, no float, no frame-rate dependence.

**W2 — Admissions reopen when the server recovers.** `AdmissionsRefused` is no longer terminal.
When the windowed count falls to the reopen threshold, the policy returns to `NonessentialWorkShed`
and emits a fourth transition, `ReopenAdmissions`, carrying the registered §C13 code
`server_overrun_admissions_reopened`. The reopen threshold sits strictly below the refuse threshold,
so the gap is hysteresis rather than a flap, and recovery time is **bounded by one window**: a
server that runs completely clean drains its window in at most `windowTicks` ticks.

**W3 — Shedding and aborting still latch; only admissions come back.** `NonessentialWorkShed` is the
floor for the rest of the match — re-enabling telemetry batching and replay recording mid-match
would produce a half-recorded replay, which is a larger design act than this policy owns.
`MatchAborted` is terminal and now also **freezes accounting**: after abort, the window stops
sliding and every later observation is idempotent, so no amount of subsequent quiet can talk a
terminated match back down the ladder.

**W4 — Sustained overload still walks the full ladder, deterministically.** The windowed count
moves by at most one per tick, up on an overrun and down only as an old overrun leaves the window,
so no observation can skip a rung and exactly one transition is emitted per completed tick. A window
that keeps refilling never drains, so a genuinely overloaded server shed → refuse → abort exactly as
E8 specified. For *consecutive* overruns, windowed and lifetime counting are identical — which is
why E8's ladder-ordering tests kept their shape.

**W5 — The live configuration.** Five constructor arguments, still operational policy in
`Tarsiege.Networking` and **not** `SimulationConfig` — the protocol surface stays frozen at v12 and
nothing under `Assets/Scripts/Simulation/` moves. `NetworkSessionController` supplies:

| Setting | Value | Reading |
|---|---|---|
| `OverrunWindowTicks` | 600 | 10 s at the 60 Hz authoritative tick |
| `ShedAtWindowedOverruns` | 6 | 1% of the window — more than a blip; drop telemetry/replay |
| `RefuseAdmissionAtWindowedOverruns` | 150 | 25% of the last 10 s ran late: add no load |
| `ReopenAdmissionAtWindowedOverruns` | 30 | 5%; reachable within one clean window |
| `AbortAtWindowedOverruns` | 300 | 50% ran late while already refusing: unservable |

The refuse threshold is 25× the D-9 startup burst and 25× E8's old live value, which is what makes
startup noise a non-event. From the onset of total overload the ladder still sheds within 0.1 s,
refuses within 2.5 s, and aborts 2.5 s after that.

**W6 — The window is O(1) per tick and allocation-free after construction.** Occupancy is a ring of
one slot per window tick, indexed by observation count rather than tick value, so it is exact across
the tick counter's wrap. The single allocation is that buffer, taken once in the constructor and
bounded by `MaxWindowTicks`. All arithmetic is `ulong`; there is no LINQ, no clock, and no float on
the observe path.

## Consequences

- A community server survives its own startup. The failure mode this record removes — "one hiccup
  and no one may ever join again" — is gone, and the D-9 matrix's AA case no longer depends on a
  client being accidentally slow.
- The state machine is no longer purely monotone, so "latched" is no longer a blanket property of
  the type. Two latches remain and are now individually justified (W3) rather than incidental to a
  single `TerminalPolicy` shape. A reader who assumed the old blanket latch will be wrong about
  admissions and right about shedding and abort.
- §C13 gains a fourth overrun code, and it is the first one that walks *down*. A reopen is as
  countable as a refusal; an operator can now distinguish "the server refused and recovered" from
  "the server never refused", which the lifetime latch made indistinguishable in aggregate.
- Detection of true overload is slower by construction: the old ladder refused on the second overrun
  ever, this one needs 150 inside 10 seconds. That is the intended trade — a server admitting a
  player into a briefly-late match is a far cheaper error than a healthy server refusing everyone.
- The `server_overrun_action` trace still carries `overrun_count` as the **lifetime** total, whose
  meaning is unchanged, so archived traces stay readable. The windowed count — the number the
  thresholds actually compare against — is on `ServerOverrunDecision.WindowedOverrunTicks` but is
  **not yet in the trace**: adding it means bumping that event's `schema_version` in
  `Tools/boundary/a2/trace-events.tsv`, which is an evidence-schema act and is deliberately left to
  the integration owner rather than bundled here.
- `SimDiagnosticCode` is frozen Simulation surface, so the reopen transition reports under the
  existing `ServerTickOverrun` diagnostic rather than a new member.
- Thresholds are per-build constants, not per-server operator settings. A community host cannot yet
  tune them for a 2-core VPS; making them operator-configurable is a later, separate decision.

## Evidence and falsification

Inputs: `docs/MULTIPLAYER_D9_NATIVE_MATRIX_RESULT.md` §"AA's pass was luck: the overrun ladder
latches on a lifetime count" (run `31896113150`), E8's landing record in `docs/POSTURE.md`, and
§C2's terminal-path contract.

Pinned by EditMode `OverrunPolicyTests` and `E8OverrunRuntimeTests` — a startup burst that never
closes admissions, a transient refusal that exits exactly one window later, the live thresholds
walking shed → refuse → abort on their named ticks under sustained overload, and a fixed overrun
tape replayed twice (and at a different starting tick) producing identical escalation ticks — plus
PlayMode `E8AuthoritativeOverrunPlayModeTests`, which drives the ladder through the real serial host
and the real `NetworkSessionController` wiring.

Falsified if: a native run shows a server refusing admissions while its last window was healthy; a
server that stays overloaded fails to reach abort; a reopen is observed on a match that already
aborted, or on one whose window never drained; two runs of the same completed-tick sequence escalate
on different ticks; the observe path allocates or reads a clock; or the ladder's order is ever
observed out of sequence. A death spiral surviving to abort would falsify the threshold choice, not
the windowed trigger, and calls for retuning W5 — but a return to lifetime counting requires a
superseding ADR.
