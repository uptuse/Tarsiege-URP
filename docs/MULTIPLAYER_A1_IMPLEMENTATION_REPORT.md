# Multiplayer A1 Implementation Report

**Implemented and revalidated:** 2026-08-01  
**Contract:** `MULTIPLAYER_DESIGN.md`  
**Runbook:** `MULTIPLAYER_A1_RUNBOOK.md`  
**Status:** **A1 complete locally; native Linux CI is the performance authority.**

## Delivered evidence seam

- Immutable, parse-once process configuration through `LaunchConfigProvider`, with explicit
  requested/effective roles and deterministic diagnostics.
- macOS development client, Linux development client, and Linux Dedicated Server build targets.
- Standalone `host`, `client`, and `server` startup through the existing session facade; evidence
  gates never use host mode.
- UTF-8/LF NDJSON traces written with create-new semantics. Records include schema/protocol versions,
  monotonic process time, an independent sample number, NGO tick number, session lifecycle, and
  simulation-overrun diagnostics.
- Positive, impaired, negative-control, all-Linux, packet-capture, and repeated-session harnesses
  with watchdogs and bounded cleanup.
- A native-Linux GitHub Actions gate that builds both Linux players, runs focused tests, captures
  packets, and performs a three-session soak.
- Generated volatile status via `Tools/generate-status.sh`.

## Durability work pulled into A1

A1 exposed two issues that would otherwise invalidate later measurements:

1. `PlayerMotor` silently discarded fixed-step backlog after its catch-up cap. It now retains the
   backlog and emits `tick_overrun`; native gates reject any occurrence. The accumulator is `double`.
2. Dedicated-server replication could sample an interpolated render transform. Server builds now
   disable render interpolation and expose the simulation position/tick explicitly.

`FixedStepEquivalenceTests` records a real 480-frame golden course at 60 Hz with two 120 Hz motor
ticks per frame, then replays the same 960 ticks directly from identical state. Its 2 cm position
and velocity tolerance, attachment-state equality, exact tick count, and zero-overrun assertions
form the §C2 golden gate.

Dedicated builds strip presentation roots and components from Unity's transient build scene via
`DedicatedServerSceneStripper`; source scenes and prefabs are never modified. Offline bootstrap no
longer races network-role startup, and server weapon logic no longer creates beam presentation.

## Unity validation

Validated through Unity MCP against Unity 6000.5.3f1:

- compilation completed with zero project errors;
- networking-focused EditMode suite: **59/59 passed**;
- complete PlayMode suite: **20/20 passed**;
- fixed-step equivalence gate: **1/1 passed**;
- full EditMode suite: **211 passed, 1 failed**; the sole failure is the existing intentional
  unverified-licence guard for `scifitrooper`, not multiplayer.

## Executable evidence

All three target players were rebuilt after the fixed-step and launch changes.

macOS standalone proofs:

| Run | Result | Artifact |
|---|---|---|
| Normal direct connect | passed, zero tick overruns | `Artifacts/multiplayer-smoke-final/` |
| 75 ms delay, 15 ms jitter, 2% periodic loss | passed, zero tick overruns | `Artifacts/multiplayer-smoke-impaired-final/` |
| No-server negative control | expected client exit 2 | `Artifacts/multiplayer-smoke-negative-final/` |

Final all-Linux functional proof in an isolated Docker network:

- x86-64 Linux Dedicated Server plus full Linux graphical client under Xvfb;
- both processes connected, completed, and emitted valid schema/protocol traces;
- 3,559 server trace samples and 1,317 client trace samples;
- 57,236-byte UDP packet capture;
- summary: `Artifacts/multiplayer-linux-smoke-clean-final/summary.json`.

Repeated-session proof then launched three fresh 30-second server/client pairs. All three passed;
the final iteration captured 42,523 bytes of UDP traffic. The aggregate result is
`Artifacts/multiplayer-soak-clean-final/summary.json`. This soak exposed and fixed a translated
Docker bind-mount visibility race in readiness polling: the harness now checks the flushed event
inside the container, then performs full host-side JSON validation only after process exit.

This Apple-Silicon host runs the Linux players through QEMU TCG. The summary therefore declares
`translated_functional_only: true` and reports overruns rather than accepting them as performance
evidence. The default/native harness rejects any overrun on either peer; CI does not set the waiver.

The dedicated log contains no application exception or presentation-stack error. Unity 6000 emits
three engine-level notices while loading serialized shader references into a shaderless Dedicated
Server player, plus first-run PlayerPrefs initialization. They have no gameplay stack or behavior
impact and are documented noise, not a relaxed trace gate.

## CI and remaining external evidence

Shell syntax, workflow YAML, and generated-status freshness validate locally. The CI workflow is
configured but its native Ubuntu result cannot be claimed until a self-hosted macOS builder and
GitHub runner execute it. Native CI is deliberately stricter than the translated local proof:
zero tick overruns, complete traces, protocol version 1, non-empty pcap, and all three soak sessions
are mandatory.

## Stable boundary

A1 owns process configuration, build entry points, orchestration, and observation. It does not own
authority, gameplay state, spawning, prediction, or rules. New gameplay should not change this seam
unless it deliberately versions the process or trace contract. Simulation concerns uncovered here
were moved behind explicit diagnostics rather than hidden in the harness.
