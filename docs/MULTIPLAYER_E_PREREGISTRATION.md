# Phase E scale and Phase G7 soak preregistration

**Status:** preregistered infrastructure contract; no Phase E/G native measurement has
been run.  This file is hashed byte-for-byte into every run manifest. Any edit creates
a different experiment and must not be pooled with earlier runs.

**Authority:** `MULTIPLAYER_DESIGN.md` §C2, §C9, §C13 and §C16;
`MULTIPLAYER_E_G_EXECUTION_MAP.md` E4, E5, G7 and §7.1–7.3. Where this document and an
implementation disagree, the run is invalid; the implementation does not silently
reinterpret this preregistration.

## 1. Questions and non-claims

The Phase E question is whether one native dedicated server can sustain 8, 16, 32 and
64 native standalone clients under the declared impairment matrix without violating
the server, prediction, correction, projectile, bandwidth or console gates below.

The G7 question is whether one uninterrupted four-hour, 64-client native session stays
bounded in memory, allocation rate, tick cost, identifier occupancy and duplicate-key
occupancy, while forced tick and command-sequence wraps preserve integrity.

Successful orchestration answers neither question. It proves only that the required
processes and artifacts were collected and hashed. A missing metric is **not measured**,
never zero, inferred from a sibling cell, or converted into a pass. Synthetic fixtures
exercise parsers and teardown only and can never support scale, bandwidth, soak or
shipping evidence.

## 2. Preconditions

A native run may start only when all of the following exist and their SHA-256 values
match one immutable build attestation:

- an executable native target-build dedicated server;
- an executable native target-build standalone client;
- the E4 load driver, using the same `PlayerCommand` acceptance path, validation and
  rate limits as a human client;
- passing build and test reports and a §C9 clean-console report (zero unexpected errors
  or exceptions; warning text and counts within the allowlist baseline);
- content-manifest and `Tools/wire` registry hashes;
- this preregistration, `Tools/scale/topology.tsv`, reference-hardware record, and the
  build attestation itself;
- for forced wrap, a separately identified compressed-counter build.

The attestation must state `fixture:false`, `native:true`, `dirty:false`, successful
build/test exit codes and `console_clean:true`. Editor play mode, host mode, translated
functional-only execution, synthetic captures and fixture-tagged records are invalid.

The E4 runtime and Phase D `PlayerCommand` contract do not exist in the supplied
snapshot. The current wire registry accurately says that `SubmitInputRpc` still carries
raw floats, not §C16 quantized input. No native run is authorized until Phase D/E4
closes that gap and the wire registry is version-bumped. Likewise, no G7 result is
authorized until the native emitter supplies the durability sidecar and G4/native
evidence described here. These are blockers, not values to estimate.

## 3. Phase E matrix

The machine-readable matrix is `Tools/scale/topology.tsv`. The minimum cells are:

| Standalone clients | Expected RTT | One-way injected delay | Repetitions | Duration |
|---:|---:|---:|---:|---:|
| 8 | 50 ms | 25 ms | 3 | 600 s |
| 8 | 100 ms | 50 ms | 3 | 600 s |
| 16 | 50 ms | 25 ms | 3 | 600 s |
| 16 | 100 ms | 50 ms | 3 | 600 s |
| 32 | 50 ms | 25 ms | 3 | 600 s |
| 32 | 100 ms | 50 ms | 3 | 600 s |
| 64 | 50 ms | 25 ms | 3 | 600 s |
| 64 | 100 ms | 50 ms | 3 | 600 s |

Every repetition starts fresh processes: exactly one dedicated server and N standalone
clients, never a host. Ports are unique within a collection. The load driver records
the server host and every client host individually. The checked-in local topology is
co-tenanted, so **client-render p95 is not measured** there; server CPU and bandwidth
remain eligible if every other prerequisite passes. A render claim needs a separate
topology and reference-hardware record with `render_eligible:true` and no co-tenancy.

The 150 ms B1 condition is excluded until E8 implements §C2's shed/refuse/abort terminal
path. Adding it later changes the topology hash and is a new matrix.

### Load profile

E4 must declare a seed and produce the same command stream for the same seed: at most
one quantized command per game tick, held values repeated only under the bounded §C16
rule, and no synthesized or repeated pressed edge. The run must sustain at least 200
concurrent projectiles and include deterministic movement, fire and relevance-churn
segments. Until the native evidence names that profile and confirms the sustained
projectile census, the projectile and correction cells are not measured.

## 4. Measurement envelope and scale rules

- Build: native target builds, not Editor.
- Window: wall seconds `[0, 600)` with the first 60 seconds discarded as warm-up.
- Samples: at least 300 after selection for a percentile.
- Percentile method: nearest-rank, from `Tools/evidence/envelope.py`.
- Outliers: none removed.
- Repetitions: three fresh-process repetitions per matrix cell. Each repetition is
  reported independently before any cross-run summary.
- Reference identity: CPU, GPU, memory, OS, driver, power mode, build type, scene,
  quality setting, host ID and declared co-tenancy.

Pass requires all of the following in their named native artifacts:

| Cell | Rule | Required source |
|---|---|---|
| Server full frame at 64 | p95 ≤ 8 ms; p99 ≤ 12 ms | server trace |
| Server tick overruns | exactly 0 | `tick_overrun` events |
| Client prediction + net | p95 ≤ 3 ms | client trace |
| Client render, 63 remotes, 1080p High | p95 ≤ 16.67 ms | named, non-co-tenanted hardware only |
| Soft corrections | < 2/s | reason-coded `correction_applied` events |
| Hard snaps | < 1 per 10 player-minutes | hard-snap correction events |
| Concurrent projectiles | ≥ 200 sustained | native entity census |
| Downstream/upstream and server ingress/egress | reported, not derived | E2 native capture attribution |
| Packets/s, MTU fragmentation, serialization CPU | reported | E2 decode + native trace |
| Unattributed residual | reported as its own number | E2 attribution |
| Console | §C9 clean | hashed native console report |

Every bandwidth byte must resolve to an E1 message type and ledger row. A real capture
has a `Tools/wire` provenance sidecar with `synthetic:false`, its own capture filename
and matching SHA-256. The required capture classes remain quiet movement, 64-player
traversal, 200-projectile combat, late join/relevance churn, reliable-event burst, and
loss-induced retransmission. A fixture pcap may test the decoder and may not fill any
cell above.

## 5. Invalid and failed runs

A run is **invalid** (no numeric conclusion) for a missing/mismatched artifact or hash;
a missing or non-executable build/driver; any process count other than one dedicated
server plus N standalone clients; any client that does not connect or exits nonzero;
an incomplete/invalid trace; missing packet data or capture provenance; mismatched
impairment; synthetic data in native mode; a fixture/native flag contradiction;
co-tenancy paired with a render claim; missing native console evidence; a dirty build;
or a load-driver timeout.

A complete native run **fails** when a preregistered numeric threshold is crossed. It
is not relabelled invalid to hide a bad number. Any one failed repetition fails that
matrix cell; repetitions are not averaged to erase a failure. §C2 tick overruns fail
even if every percentile passes.

## 6. G7 uninterrupted soak and drift

The checked-in `soak-64-wrap` condition is one uninterrupted 14,400-second session with
one dedicated server, 64 standalone clients, the 50 ms RTT impairment and one
repetition. This is deliberately different from `Tools/soak-multiplayer.sh`, which runs
many short, fresh sessions. The shipping conclusion still needs environment/hardware
diversity outside this local preregistration.

The compressed-counter build must force **both** tick wrap and command-sequence wrap.
The native evidence and the durability stream must observe at least one of each. The
normal-width build is not used to wait hours for an incidental wrap.

The hashed `durability.ndjson` sidecar is sampled at gaps no greater than 60 seconds and
contains monotonically timed records for RSS bytes, allocation bytes/s, full tick ms,
live-ID count/capacity, dedup-key count/capacity, tick/sequence counters, cumulative
tick/sequence wrap counts and integrity-error count. Capacity changes, counter-wrap
count regressions, values above capacities, blank records, schema drift or a missing
field make analysis unable. The first 600 seconds are warm-up; at least 120 samples must
remain; no outlier is removed. First/last comparisons use the first and last 20% of
selected samples, with at least three in each window.

The preregistered drift rules are:

| Cell | Rule |
|---|---|
| RSS least-squares slope | ≤ 1 MiB/min |
| RSS last-window median vs first | ≤ 10% growth |
| Allocation-rate last median vs first | ≤ 10% growth |
| Tick p95 last window vs first | ≤ 10% growth |
| Full tick p95 over selected soak | ≤ 16.67 ms |
| Live-ID high water | < 80% of declared capacity |
| Dedup-key high water | < 80% of declared capacity |
| Dedup last median minus first | ≤ 1% of declared capacity |
| Tick wraps | ≥ 1 |
| Sequence wraps | ≥ 1 |
| Integrity errors | exactly 0 |

`Tools/scale/drift.py` decides these rules. A fixture can produce measured parser cells
but its report is always `fixture-only` with `evidence_claim:false`. Missing native
durability evidence makes the soak unable, never passed.

## 7. Manifests, reporting and retention

Every repetition writes a schema-2 `Tools/evidence` `manifest.json`. Its aggregate
`executable_sha256` is the build-attestation hash; `artifact_hashes` separately binds
the server, client, load driver, topology, native-evidence and durability identities.
The manifest also records the condition, repetition count, commit, Unity version,
reference hardware and this document's hash. The matrix records each run-manifest hash.

The orchestrator writes an empty schema-1 `scale-inputs.json` and explicit
`not-measured` cells. Only the named metric analyzer may replace one with a measured
cell carrying its source. No arithmetic from another cell is allowed.

Retention is bounded to five scale/soak session directories by default. Cleanup may
remove only sibling directories carrying the exact `.tarsiege-scale-session` v1
sentinel, oldest first, and records removed names in `retention.json`. Unmarked paths
are never eligible. Changing the bound uses `--keep-sessions` and must be recorded with
the collection; evidence needed beyond the bound must be archived externally before
collection, not silently deleted and later cited.
