# The >64 ceiling probe — where the build breaks past its design point

**This is an ENGINEERING probe. Nothing it produces is release evidence, ever.**

ADR-0004 designs for 64 players and ships what passes. This runbook answers a different,
owner-asked question: *given a build that passes at 64, what is the first thing that
breaks above it, and at what headcount?* The answer is a diagnostic used to plan work.
It is **not** "we support 96 players", it is not a scale gate result, it is not a soak,
and it must never be quoted in a release verdict, a `Tools/scale/orchestrate.py` matrix,
or `docs/POSTURE.md`'s evidence table as anything other than an engineering finding.

**Precondition: the 64 gate must pass first.** A c96 run against a build that has never
completed `rtt-50-c64` measures nothing — every failure is ambiguous between "the build
is broken" and "the build is over its ceiling". Do not run this before
`Tools/infra/loadtest.sh --rungs c08,c16,c64` is green on the same binaries.

---

## 1. What is quarantined, and why you cannot run this by accident

Four independent locks stand between an ordinary run and a >64 cell. All four must be
opened deliberately; opening three does nothing.

| Lock | Where | Refusal |
|---|---|---|
| Topology rows carry mode `ceiling`, not `scale` | `Tools/scale/topology.tsv` | `validate_matrix_coverage()` and every `orchestrate.py` release entry point filter on `mode == "scale"`; `orchestrate.py`'s `mode` argparse choices do not list `ceiling`, so the release orchestrator cannot name one |
| Only 96 and 128 are legal ceiling counts | `Tools/scale/contract.py` `CEILING_COUNTS` | a `ceiling` row at ≤64 is refused as "a <=64 cell belongs in a scale row"; a `scale` row above 64 is refused by `MAX_CLIENTS_BY_MODE` |
| The driver needs `--ceiling-probe` | `Tools/scale/native_load_driver.py` | the ceiling conditions are held **outside** `PROFILE_CONDITIONS`; without the flag they get the same hard "pair is not declared" refusal any invented name gets. With the flag but a release condition, or a count outside 65..128, it also refuses |
| The target build must declare the condition | `Assets/Scripts/Networking/Evidence/LoadDriverConfig.cs` | only `rtt-50-c96` and `rtt-50-c128` are added; `rtt-100-c96`, `rtt-50-c192`, `rtt-50-c256` and anything adjacent stay refused, and `ClientIndex` is a `byte` parsed 1..255 so nothing beyond c255 is expressible at all |

Every ceiling artifact self-labels: `native-evidence.json` carries top-level
`"engineering_evidence_only": true` and `"ceiling_probe": true`, and the ladder summary
stamps `ceiling_probe` per cell and at the top level.

`rtt-100` ceiling cells are deliberately **not** authored. The probe varies headcount and
nothing else, so a latency term cannot confound the answer.

---

## 2. VM sizing

The existing ladder runs **65 processes** (1 dedicated server + 64 clients) on
`c2d-standard-32` — 32 vCPU, 128 GB — i.e. **~2 processes per core**, which worked.
The ceiling rungs need:

| Rung | Processes | Ratio on 32 vCPU | Recommended shape |
|---|---|---|---|
| c96 | 97 | 3.0 / core — **too dense; do not trust a c96 result taken here** | `c2d-standard-56` (56 vCPU, 224 GB) → 1.7/core |
| c128 | 129 | 4.0 / core | `c2d-standard-56` → 2.3/core, or `n2d-standard-64` (64 vCPU, 256 GB) → exactly 2.0/core, or `c2d-standard-112` (112 vCPU, 448 GB) → 1.15/core |

**Recommendation: `n2d-standard-64` for the primary run.** It reproduces the *exact*
2-processes-per-core density that the 64-player ladder ran at, which is the whole point —
if c128 fails at the same density that c64 passed at, the failure is the game's, not the
host's. `c2d-standard-112` is the control: if a c128 failure disappears there, it was
CPU starvation, not a ceiling.

Set it in `Tools/infra/gcp.env`:

```
MACHINE_TYPE=n2d-standard-64
```

### ⚠ QUOTA IS THE FIRST BLOCKER, BEFORE ANY CODE

As recorded in `GCP_SETUP_RUNBOOK.md` (measured 2026-08-16), this account's
`CPUS_ALL_REGIONS` quota is **32** — exactly one `c2d-standard-32` and nothing else — with
a preference for **48** filed and reconciling. `PREEMPTIBLE_CPUS` in `us-central1` is
**0**, so `--spot` is unavailable and cannot be used to dodge the cap.

So, in order:

1. **Raise the quota first.** A 56-vCPU shape needs ≥56 and a 64-vCPU shape needs ≥64;
   the pending 48 request covers neither. Filing it is a one-line request but Google can
   take up to two business days, so file it before doing anything else.
2. Until it lands, the only runnable probe is **c96 on `c2d-standard-32`** at 3.0
   processes per core. Treat that strictly as a smoke — "does it start, and what refuses
   first?" — and label every number from it host-starved. Do not compare its timings to
   the c64 control.
3. **c128 is not runnable at all at 32 vCPU.** 129 processes at 4 per core measures the
   host, not the game. Do not run it and then reason about the result.

⚠ `Tools/infra/gcp-vm.sh cost-estimate` knows prices for the three 32-vCPU shapes only
and **refuses an unknown machine type by name** (`no built-in price for machine type …`).
That refusal is correct and is deliberately left alone here — price a 64-vCPU shape by
hand (roughly 2× the 32-vCPU figure) rather than editing the tool as a side effect of a
probe. `create`, `provision`, `push`, `run`, `fetch` and `delete` all work fine with a
machine type the price table has never heard of.

`provision` already raises `nofile` to 1048576, `nproc` to 65536 and widens the ephemeral
port range to 1024–65535. Those are sized for "~70 processes" but are comfortable at 129;
no provisioning change is needed.

**Two-phase fallback if no 64-vCPU quota is granted.** Do **not** try to split clients
across two VMs: `native_load_driver.py` is local-hosts-only and refuses a remote host by
name until an explicit remote executor exists. Instead run the two rungs as two separate
campaigns on `c2d-standard-56`, c96 first, deleting and recreating between them so
neither run inherits the other's page cache or thermal state. A c96 result on
`c2d-standard-32` is worth recording as a *smoke* ("did it even start?") but must be
labelled host-starved and never compared against the c64 numbers.

---

## 3. The run sequence

```sh
# 0. On the Mac. The 64 gate must already be green on THESE binaries.
Tools/build-multiplayer.sh                      # Builds/Linux64 + Builds/Linux64Client
tar -czf /tmp/build.tar.gz -C Builds .

# 1. Provision. MACHINE_TYPE is already set to a 64-vCPU shape in gcp.env.
Tools/infra/gcp-vm.sh create
Tools/infra/gcp-vm.sh provision
Tools/infra/gcp-vm.sh push --build-tarball /tmp/build.tar.gz

# 2. THE CONTROL RUN, on the same VM, same boot. Without this the ceiling
#    result has no baseline and any regression is unattributable.
Tools/infra/gcp-vm.sh run --command \
  "cd ~/tarsiege-loadtest && Tools/infra/loadtest.sh \
     --build-dir ~/tarsiege-loadtest/build --rungs c64 --out ~/out/control"

# 3. The probe. --keep-going matters: the point is to learn what BOTH rungs do,
#    not to stop at the first one that breaks.
Tools/infra/gcp-vm.sh run --command \
  "cd ~/tarsiege-loadtest && Tools/infra/loadtest.sh \
     --build-dir ~/tarsiege-loadtest/build --rungs c96,c128 --keep-going \
     --out ~/out/ceiling"

# 4. Pull everything, then DELETE THE VM.
Tools/infra/gcp-vm.sh fetch
Tools/infra/gcp-vm.sh delete
```

A `--dry-run` of step 3 prints the exact `native_load_driver.py` argv, including
`--ceiling-probe`, and launches nothing. Run it once before spending VM minutes.

Cells are 300 s (vs 600 s for a release scale cell) with 1 repetition. That is
deliberate: a ceiling probe wants the failure point, not a stable mean, and a broken cell
usually breaks in the first 30 seconds. If a cell *passes*, that pass says only "it
survived 5 minutes", which is exactly as much as it should say.

---

## 4. What to record

Per rung, into the handoff (the run directory holds all of it):

1. **Verdict and the refusal string.** `summary.json` → `cells[].verdict` and
   `cells[].repetitions[].reason` / `stderr_tail`. The refusal *name* is the finding.
2. **Which of the expected refusal points below fired**, by grepping the server and
   client NDJSON traces for the events named in §5.
3. **Process survival**: `native-evidence.json` → `processes[].connected` and
   `processes[].exit_code`. A client that connected and then never spawned is the
   signature of the admission ceiling, not a crash.
4. **Host headroom, so a host-starvation result is separable from a game result**:
   `uptime` load average, peak RSS per client process, total RSS vs VM RAM, and whether
   the kernel OOM-killed anything (`dmesg | grep -i oom`). **1 GB/client is the number to
   watch** — 128 clients on a 128 GB VM has no margin at all.
5. **Capture byte rate**: `summary.json` → `cells[].repetitions[].capture.bytes_per_second`,
   against the c64 control on the same boot. Per-avatar full baseline payload is 615 B, so
   bandwidth is expected to grow with players × observers; a *superlinear* jump is the
   interesting reading.
6. **Console cleanliness.** `native_load_driver.py` fails the cell on any error or
   unregistered warning. Record the first one verbatim.

Frame-time and byte-rate numbers compare **only within one session** — the c64 control in
step 2 exists for exactly this reason. Never compare a c128 number to a c64 number from a
different VM, boot, or day.

---

## 5. Expected refusal points, in the order they are predicted to fire

From the cap inventory. Each names the file that should produce the evidence.

| # | Predicted at | What you should see | Class |
|---|---|---|---|
| 1 | **any headcount ≥ ~33 concurrent commands** | `SimulationHostBootstrap.cs:33` — ONE shared 32-slot `SimCommandQueue` for the whole server. Overflow evicts the **oldest** command, counted at `_droppedOldest`, coded `CommandQueueOverflow`, arrival-order-biased. Look for a rising `command_queue_overflow`/ingress-code population in the server trace **and in the c64 control** | counted drop |
| 2 | **client 65** | `LateJoinAdmission` capacity 64 exhausted → `late_join_rejected` in the server trace with the registered `late_join_not_ready` reason, then a transport disconnect. Clients 65+ exit non-zero / never spawn. **This is the fixed behaviour**; before the fix they sat connected and bodiless with nothing emitted at all | named refusal |
| 3 | **player object 65 on the server** | `BaselineSnapshotSendSystem.Register` throws `"The baseline source table is full."` out of `OnNetworkSpawn`. Only reachable if #2 is somehow bypassed | throw |
| 4 | **remote avatar 65 on a client** | `BaselineApplySystem.Register` throws `"The baseline target table is full."` | throw |
| 5 | **>64 observers on one avatar** | `NetworkPlayerOwnership` observer scratch throws `"The baseline observer scratch table is full."` from inside the sim's BuildSnapshots stage, every other tick | throw |
| 6 | **>64 spawns/despawns in one tick** | `EntityLifecycleService` refuses `lifecycle.per_tick_capacity` (budget `MaxCommittedEventsPerTick = 64`). A mass respawn at 96+ hits this | coded refusal |
| 7 | **any mass respawn at all** | 4 spawn markers per team with 1.5 s reservations → `SpawnQuality.Occupied`, bodies interpenetrating. No refusal path exists; it degrades silently-but-labelled | quality collapse |
| 8 | **the overrun ladder, at any point** | E8 / ADR-0010's windowed ladder shedding → `RefuseAdmissions` → abort. At >64 this is the *expected* end state and is the honest answer to "what breaks" | named refusal |

**#8 is the one to read carefully.** If the run ends at the overrun ladder, the ceiling is
**the tick budget**, and the per-subsystem caps above were never reached. That is a
legitimate — arguably the most likely — answer, and it is a different finding from "a
fixed-capacity table refused".

**Do not expect the relevance budget to appear.** `RelevanceSolver` /
`RelevanceSchedule` (the 4032-relation, 672-query-per-tick, 64-player math) has **zero
production call sites**. It is a policy library with no consumer, so the probe cannot
exercise it and its absence from the results proves nothing about it.

---

## 6. Rules

- **Never raise a cap to make a cell pass.** The probe's output is a list of ceilings;
  choosing which to lift is an owner decision and belongs in an ADR, not in a probe run.
  This runbook and the harness that serves it deliberately lifted **no** gameplay or
  networking cap.
- **Never promote a ceiling result.** It does not go in `release-evidence.tsv`,
  `gate_ledger.py`, a schema-2 evidence manifest, or a ship audit. If a future reader
  needs to be told twice, tell them twice: every artifact already says
  `engineering_evidence_only`.
- **Host mode is never evidence** here either. The probe is a dedicated server plus N
  standalone clients or it is nothing.
- **Delete the VM.** A 64-vCPU shape left running is roughly 2× the cost mistake a
  32-vCPU one is.
