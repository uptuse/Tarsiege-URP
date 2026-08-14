# Multiplayer A1 Evidence Runbook

This runbook builds and proves the first executable multiplayer evidence seam. Evidence runs use a
dedicated server and standalone client—never host mode.

## Build

Close the Unity Editor before a batch build. Unity 6000.5.3f1 needs its Linux Build Support
(IL2CPP) and Dedicated Server modules installed.

```bash
Tools/build-multiplayer.sh all
```

Outputs:

- `Builds/Mac/Tarsiege.app` — macOS development player.
- `Builds/Linux64Client/TarsiegeClient` — Linux x86-64 development player.
- `Builds/Linux64/TarsiegeServer` — Linux x86-64 Dedicated Server subtarget.
- `Builds/Logs/` — one Unity build log per target.

Build a single target with `client`, `linux-client`, or `server`. Pass `--unity PATH` or set
`UNITY_EDITOR` to override the Unity Hub path derived from `ProjectSettings/ProjectVersion.txt`.

## Process arguments

Options accept `-name value` and `-name=value`, case-insensitively. Unity/player flags are ignored.

| Option | Values/default |
|---|---|
| `-role` | `none`, `host`, `client`, `server`; default `none` |
| `-address` | client destination; default `127.0.0.1` |
| `-port` | `1..65535`; default `7979` |
| `-listen` | server bind address; default `0.0.0.0` |
| `-tracePath` | NDJSON output path; empty disables tracing |
| `-autoQuitSeconds` | non-negative integer; `0` disables automatic exit |
| `-simDelayMs` | client transport delay; default `0` |
| `-simJitterMs` | client transport jitter; default `0` |
| `-simLossPercent` | client simulated loss percentage; default `0` |
| `-simLossInterval` | deterministic loss interval; default `0` |

Recognized invalid values produce deterministic diagnostics and field-level defaults. A Server
subtarget with no role starts as a dedicated server. Launch configuration is parsed once and then
exposed immutably.

## macOS standalone smoke

```bash
Tools/smoke-two-process.sh \
  --app Builds/Mac/Tarsiege.app \
  --port 7979 \
  --seconds 10 \
  --out Artifacts/multiplayer-smoke
```

Impaired example:

```bash
Tools/smoke-two-process.sh \
  --delay-ms 75 --jitter-ms 15 --loss-percent 2 --loss-interval 5 \
  --out Artifacts/multiplayer-smoke-impaired
```

Negative control:

```bash
Tools/smoke-two-process.sh --no-server --seconds 5 \
  --out Artifacts/multiplayer-smoke-negative
```

The negative run passes only when the client exits `2`, records `client_never_connected`, and never
records `Connected`.

## all-Linux smoke and packet capture

The harness needs Docker, `jq`, an x86-64 Ubuntu image, and the provided Xvfb player image. It creates
an isolated Docker network and cleans all containers and the network on every exit.

```bash
Tools/smoke-linux-server.sh \
  --server Builds/Linux64/TarsiegeServer \
  --client Builds/Linux64Client/TarsiegeClient \
  --seconds 10 --pcap \
  --out Artifacts/multiplayer-linux-smoke
```

On native x86-64 Linux, this is a correctness and cadence gate: either peer emitting `tick_overrun`
fails the run. On Apple Silicon with an x86-64 translated VM, functional evidence must be labelled:

```bash
TARSIEGE_TRANSLATED_FUNCTIONAL_ONLY=true \
  Tools/smoke-linux-server.sh --seconds 60 --pcap \
  --out Artifacts/multiplayer-linux-smoke-translated
```

The translated flag never suppresses trace, connection, protocol, monotonicity, exit, or packet
capture checks. It only reports overruns instead of treating QEMU cadence as native performance.

**The flag is now checked against evidence, not trusted.** It used to be an honour system: the
cadence gate assumed "native" whenever the flag was unset, and the failure ran both ways — forget
it on an emulated host and emulation stalls are reported as a product cadence failure; set it on a
native host and a real cadence failure is laundered into "functional evidence only". The first of
those invalidated the D-10 K5 soak.

`Tools/smoke-linux-server.sh` now probes `/proc/cpuinfo` inside a `linux/amd64` container before the
timed server starts, and re-asserts the mode afterwards from the players' own logs (Unity writes the
guest CPU model as line 1, so an archived run carries its own proof of where it ran). Classification
is `Tools/exec-environment.py`; `execution_mode` and `cpu_model` are recorded in every `summary.json`.

| Situation | Outcome |
|---|---|
| Native x86-64, flag unset | cadence gate applies, unchanged: any `tick_overrun` fails (exit 1) |
| Emulated host, flag unset | **exit 2 could-not-run** — the environment cannot carry a cadence gate |
| Emulated host, flag set | functional-only evidence, as documented above |
| Native host, flag set | **exit 1** — a native cadence failure may not be relabelled functional-only |
| Mode undeterminable | **exit 2** — never silently assumed native |

Missing player builds, required tooling, the Docker runtime, and classifier inputs are likewise
`could-not-run` (exit 2). Invalid command syntax remains a tool error, while a completed native run
that violates an integrity rule remains a product failure (exit 1).

Note that a Colima VM configured `arch: x86_64` on Apple Silicon runs under QEMU **TCG** software
emulation. The guest kernel and dockerd inside it honestly report `x86_64`, so comparing host and
platform architecture does not detect it — only the CPU model does.

Prove the gate red before trusting it green:

```bash
Tools/smoke-linux-server.sh --self-test
```

## repeated-session soak

```bash
Tools/soak-multiplayer.sh \
  --iterations 10 --seconds 30 --pcap-last \
  --out Artifacts/multiplayer-soak
```

The soak launches a fresh isolated server/client pair for every iteration and writes an aggregate
`summary.json`. Environment flags accepted by the Linux smoke are inherited.

## Trace and gate contract

Each trace is create-new UTF-8 NDJSON with LF endings. Every record begins with monotonic process
time `t` and event `ev`. `session_start` carries trace schema 1, the current
`SimulationProtocol.Version` read from `Assets/Scripts/Simulation/SimulationPrimitives.cs`, and
requested and effective role. Tick records carry independent monotonic `sample` and NGO tick `n`;
only server NGO tick ordering is asserted because clients may observe tick adjustment.

Current events include `session_start`, `session_state`, `server_started`, `client_connected`,
`client_disconnected`, `tick`, `tick_overrun`, and `session_end`. Native positive runs require:

- successful bounded process exits and complete session traces;
- expected server/client connection lifecycle;
- at least 30 strictly increasing samples per process;
- strictly increasing server NGO ticks;
- schema/protocol compatibility;
- zero simulation overruns; and
- a non-empty pcap when requested.

The recorder is observational. It subscribes to session, NGO tick, and simulation-diagnostic events;
it does not mutate authority, simulation, or transport state.

## CI

`.github/workflows/multiplayer.yml` builds the Linux players on the licensed macOS Unity builder,
then runs the executable smoke and ten-session soak on native Ubuntu 24.04. Evidence artifacts
include test XML/logs, build logs, traces, player logs, summaries, and packet capture.
