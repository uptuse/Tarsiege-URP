# Phase D-10 bundle plan — repeated NGO session shell in one Unity domain

**Status:** PREREGISTERED, implementation not yet measured

**Date:** 2026-08-14

**Authority:** `MULTIPLAYER_B2_D_EXECUTION_MAP.md` D-10; CHARTER R25–R27bis

**Lane:** lane-free; unblocks D-11 only when every gate below passes
**Ruling exercised under:** the user's standing delegation

## 1. Standing and scope correction

D-10 asks whether five `start -> self-connect -> shutdown` cycles leave NGO/session residue in one
Unity domain while domain reload is disabled. The execution map's file list predates several live
session fields and is therefore a scope floor, not permission to ignore them.

This bundle owns the **session shell** named by the map: NGO listening/spawn state, session state,
authority and local-player bindings, process-static diagnostic/session flags, event subscription
growth, and trace-writer lifecycle. It does **not** claim that the sandbox's long-lived
`SimulationHost` or complete scene-world/match state is reconstructed between matches;
`SandboxSimulationSessionInstaller` currently composes that host once at scene start. No
Simulation/session-installer expansion may be smuggled into D-10. If the session-shell test proves
that world reset is required to satisfy even the listed channels, stop and rule a separate D-10b
instead of widening this row after evidence.

Domain reload is already disabled at `ProjectSettings/EditorSettings.asset`:
`m_EnterPlayModeOptionsEnabled: 1`, `m_EnterPlayModeOptions: 1`. The existing
`StaticResetTests` mutable-static ratchet remains authoritative and gains an exact settings pin.

## 2. Pre-implementation source findings

These are red hypotheses to test, not permission to edit around a failure:

1. `NetworkSessionController.Shutdown()` calls NGO's deferred shutdown and immediately publishes
   `Offline`; `CanStart` does not refuse `ShutdownInProgress`. A reported-offline session can still
   own transport state.
2. Explicit shutdown may also receive `OnClientDisconnected`, which currently publishes Offline
   immediately. A wait coroutine is insufficient unless both paths obey the same causal gate:
   `!IsListening && !ShutdownInProgress`.
3. Controller fields `_hasEverConnected`, `_initialClientRetryCount`, `EffectiveRole`,
   `LastRejectionReasonCode`, and error/explicit-shutdown state can survive cycles.
4. `SimulationDiagnostics` counters and `NetworkPlayerOwnership.s_WarnedOwnerAuthority` reset only
   at `SubsystemRegistration`, not between sessions in one domain.
5. `NetworkTraceRecorder` unsubscribes and disposes only on component disable/application quit.
   Its immutable path and `_ended` latch mean one trace writer is intentionally one process trace;
   D-10 must prove no writer/subscription growth, not claim five independent trace files.

## 3. Allowed files and refusal boundary

**New:**

- `Assets/Tests/PlayMode/RepeatedSessionTests.cs` + `.meta`
- `Tools/repeat-session-smoke.sh`
- frozen result `docs/MULTIPLAYER_D10_REPEATED_SESSION_RESULT.md`

**May be modified only when a planted test proves the named residue:**

- `Assets/Scripts/Networking/Bootstrap/NetworkSessionController.cs`
- `Assets/Scripts/Networking/Bootstrap/NetworkTraceRecorder.cs`
- `Assets/Scripts/Runtime/Net/SimulationDiagnostics.cs`
- `Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs`
- `Assets/Tests/EditMode/StaticResetTests.cs`
- `Assets/Tests/PlayMode/Tarsiege.Tests.PlayMode.asmdef` — add only direct
  `Unity.Netcode.Runtime`; another package reference requires a compile-proven amendment
- `.github/workflows/multiplayer.yml` — existing soak count 3 becomes the map-required 10
- `Tools/boundary/a2/reason-codes.tsv` — add exactly one emitted `session_end` reason,
  `session_shutdown`, because a normal terminal network shutdown is neither application quit nor
  component disable; this is a reason-code registry row, not a trace-schema or protocol atom

`NetworkSessionBridge`, `GameEvents`, `LocalPlayerContext`, `MatchAuthority`, and
`Tools/soak-multiplayer.sh` are test consumers and remain byte-identical unless red evidence forces
a reviewed amendment before their edit. No file under `Assets/Scripts/Simulation/**` or
`Assets/Scripts/SimulationUnity/**`; no prefab, scene, wire message, trace schema, protocol history,
golden, RTT, ingress window, prediction, correction, cadence, or gameplay change.

## 4. Tests land red first

The focused PlayMode fixture uses a test-owned real `NetworkManager` + `UnityTransport` +
`NetworkSessionController` + `NetworkSessionBridge` on one GameObject and a free loopback UDP port.
No fake session state satisfies the gate. Each cycle waits for causal `Connected`, calls shutdown,
then waits for both NGO conditions `!IsListening && !ShutdownInProgress` before inspecting Offline.
Timeouts are harness caps only and never a behavioral acceptance threshold.

### 4.1 Named tests

- `FiveSessionCycles_LeaveNoSessionShellResidue`
  - exactly five host self-connect cycles in the same object/domain;
  - exact state transition sequence per cycle: Offline -> Starting -> Connected -> ShuttingDown ->
    Offline, with no early Offline;
  - at every Offline checkpoint: spawned `NetworkObject` count equals the pre-start baseline;
    `LocalPlayerContext.Avatar == null`; `MatchAuthority.Current` is a `LocalMatchAuthority`;
    GameEvents delegate counts equal the pre-start baseline and contain no destroyed target;
    `SimulationDiagnostics.TickOverrun` handler count equals baseline and its observation counters
    obey the ruled per-session reset; trace writer/tick subscription counts equal baseline;
    warning/retry/role/rejection fields are reset.
- `ShutdownDuringStarting_IsSafe` — start a real loopback client toward an unused port, call
  shutdown while Starting, wait for NGO completion, require one ShuttingDown/Offline terminal path,
  no retry resurrection and no transport/listener residue.
- `ShutdownTwice_IsIdempotent` — a second shutdown adds no transition, exception, callback,
  object, handler or writer.
- `TraceRecorder_DisposesExactlyOnceWithoutSubscriptionGrowth` — exercise a temporary trace path
  if the existing launch seam can be scoped safely; otherwise reflect the writer/subscription state
  and require it to remain at the fixture baseline. It may not invent five independent traces.
- EditMode `EnterPlayModeOptionsRemainDisabled` — read the serialized settings and assert both
  exact values `1`; no comment-only check.

### 4.2 Static policy

Do not clear process-wide delegates at each network start: live scene subscribers survive within
the same play session. The permitted repair is to unsubscribe exactly what the session installed
and reset per-session counters/flags without erasing unrelated subscribers. In particular,
`SimulationDiagnostics` may gain a counter-reset seam that preserves the `TickOverrun` delegate;
the test proves both halves.

The broad `StaticResetTests.RuntimeTypes()` scanner remains explicitly Runtime-assembly-only in
this row; D-10 does not pretend it already audits Networking. The mutable Networking fields named
above are instead governed by direct five-cycle residue pins. Extending the reflection ratchet to
the whole Networking assembly is a separate scope decision because it would create a new inventory
and allowlist beyond the map's named session channels. `s_WarnedOwnerAuthority` is not allowlisted:
its real session-boundary reset must be proven.

## 5. Implementation ruling

If the red hypotheses reproduce, the narrow repair is:

1. `Shutdown` enters ShuttingDown once and finalizes Offline only after NGO reports both not
   listening and not shutting down. `OnClientDisconnected` cannot bypass this gate during explicit
   shutdown. Starting is refused while shutdown remains in progress.
2. One session-boundary method resets controller retry/role/rejection/error state at the ruled
   boundary. It must not change launch configuration or silently reconnect.
3. Session-local diagnostic counters and owner warning state reset exactly once per new session;
   delegate lists remain stable.
4. Recorder end/unsubscribe/dispose is idempotent and tied to the true terminal lifecycle where a
   writer exists. A true terminal Offline writes `session_end.reason=session_shutdown`, whose
   registry row lands in the same change. Re-enabling or double shutdown cannot duplicate
   subscriptions or writers.

Any repair outside those mechanisms stops for a plan amendment. No threshold or sleep duration may
be tuned from the five-cycle result.

## 6. Validation gates

**K1 — planted discrimination.** Before production repair, at least one focused assertion fails for
the predicted causal reason. After repair, all focused tests pass. A compile failure is not the red.

**K2 — in-domain lifecycle.** All five cycles and both shutdown edge cases pass with exact state
ordering and equality-to-baseline on every listed residue channel. Zero exception/error console
messages attributable to D-10.

**K3 — Unity non-regression.** Unity MCP is primary: compile settled, console inspected, focused
PlayMode filter green, then whole EditMode and PlayMode red sets SAME or IMPROVED. The static-reset
fixture and existing networking lifecycle tests remain green.

**K4 — command-line in-process evidence.** `Tools/repeat-session-smoke.sh` runs the focused fixture
in a fresh Unity process, writes NUnit XML + manifest under a new create-only artifact directory,
requires exact named-test count/pass, records Unity/tree/dirty state, and refuses a live editor or
non-empty output.

**K5 — fresh-process repetition.** PlayerBuilder-pinned Linux server/client builds are hashed, then
`Tools/soak-multiplayer.sh --iterations 10` completes 10/10 with the existing integrity gates.
Missing builds/platform/tooling are `could-not-run`, never pass. The workflow soak is likewise 10.

**K6 — invariants.** Simulation boundary remains exactly 414 lines, full SHA-256
`c84c03cf571ad49e98732bb414ad8edcd5c5b6e7a404a32b77a52edc060ee25a`, protocol v10,
golden SHA-256 `44dc8771a34bac67f18d1a7beeb5e4663227a120d122500e781d7350535671e7`.
Dirty-tree boundary controls remain A2-003=1, A2-005=4 and every other governed rule zero; the
inherited counts must be SAME, not described as green.

ALL K1–K6 => `fixed` for the D-10 session shell and D-11's D-10 prerequisite is satisfied. Any
failure => `residue` or `could-not-run`; do not call D-10 done. Revert only D-10 production repair
and tests that require it in the frozen-result change unless a source-supported safety fix is
separately ruled for retention. Never weaken exact state ordering or baseline equality.

## 7. Result and non-claims

Frozen result: `docs/MULTIPLAYER_D10_REPEATED_SESSION_RESULT.md`. It records planted red, exact
focused/full counts, red sets, state sequences, residue-channel readings, console, surface, script
hash, build hashes, soak 10/10 or exact inability, and implementation/refusal disposition.

Even a pass does not claim complete match/world reset, D-3 behavior, D-11 parity, B2-3
separate-process simulation correctness, or shipping soak duration. It satisfies only the D-10
session-shell contract and unblocks the next parity ruling.

**Pre-declared protocol atoms: 0.**

## 8. Source-driven scope amendment — 2026-08-14, after planted red and before repair validation

The planted lifecycle red proved the recorder now observes a terminal state while its component
remains enabled. The only registered normal-end reasons were `application_quit` and
`component_disabled`; emitting either for an in-process network shutdown would make the trace
factually false. `session_shutdown` is therefore added to the allowed file list above and to the
reason-code registry in the repair change. The carrier remains the existing `session_end` event,
so its schema, required fields and status do not move. No gate, timeout, lifecycle condition,
protocol surface or acceptance threshold changes. The reason registry/trace registry validator
must pass before K3.
