# Multiplayer D-9 native content-approval matrix — first execution, refused

**FROZEN ON WRITING — 2026-08-14.** This is the binding record of the first attempt to execute the
four-case native content-approval matrix defined by `Tools/session/V12_NATIVE_MATRIX.md`. All four
Linux targets were built and sealed, the A/B/A content cycle closed exactly, and the runner reached
`matrix-ready`. **The matrix did not pass.** It refused on case AA, and the refusal was correct: the
dedicated server aborted before `server_started`.

Two distinct blockers were found. One is a real product bug and is **fixed in this change**. The
other is a client-side native crash that cannot be attributed from this machine. D-9's native
evidence therefore remains OPEN, and no receipt is claimed.

## Provenance

| Item | Frozen reading |
|---|---|
| Measured tree | `f9ca8513`, branch `claude/hud-playtest-fixes`; primary worktree dirty with the user's unrelated art WIP |
| Unity | `6000.5.3f1`; Unity MCP was the live-editor interface for every build, import, Heavy mutation, and test run |
| Run id | `v12-dd180cfd-20260815t004052z`, inputs at `~/Tarsiege-v12-inputs/`, results at `~/Tarsiege-v12-results/` |
| Candidate | protocol 12; A2 `1520346cb6c3708c`; E1 `18c56576ac53447d`; golden `a7e27bdf…27fd98` — all three derived live and matched the frozen candidate exactly |
| Execution host | `linux/amd64` container on an arm64 Mac. Docker host Ubuntu 24.04.4 LTS, kernel 6.8.0-117. **Container CPU reports `QEMU TCG` — pure software emulation, no hardware virtualisation.** |

## The four families were built and sealed

Family A = Heavy `mass: 130`, family B = `mass: 131`, mutated and restored **through Unity MCP
only**. The runner never performed or reversed the mutation.

| Target | Build GUID | Executable SHA-256 | Archive SHA-256 |
|---|---|---|---|
| A / server | `85906a6c0baa4963bbae3dfdcd5e5218` | `d823adf9…65c30` | `2d8ae22b…6d0d` |
| A / client | `06433d4177cd49b88f1f5db78ba0906b` | `78fd4776…4096` | `a552ba41…37a5` |
| B / server | `a790ae76508e4f94a947ac45956d5b32` | `d823adf9…65c30` | `4c7374d9…3134` |
| B / client | `5cb4dab188a443019e322f5544e3bd71` | `78fd4776…4096` | `73df6b1d…f34d` |

The launcher executables are content-independent, so A and B share them by construction; the
families differ where the contract requires — asset SHA, content hash, and payload:

| | Heavy SHA-256 | content hash | payload |
|---|---|---|---|
| A | `33a0b952…1e13b` | `5f172291…09f0` | `0c00d2ab…b8c6` |
| B | `d97f8dda…044bb` | `18b0d552…011f` | `0c005b7c…82d9` |
| restored | `33a0b952…1e13b` | `5f172291…09f0` | `0c00d2ab…b8c6` |

`verify-cycle` returned `pass` on all three required equalities. `assemble-manifest` delegated to the
production loader and accepted four unique BuildReport GUIDs, every digest, and the restored live v12.
Preflight in the container returned **`matrix-ready`**.

## Blocker 1 — the dedicated server could never emit `candidate_bind` (FIXED)

Case AA refused with `process exited before server_started count 1: -6`. The server log carries a
complete managed stack:

```
* Assertion at w32process.c:48, condition `field' not met
… System.Diagnostics.Process:GetModules_icall
… System.Diagnostics.Process:get_MainModule
… Tarsiege.Networking.RuntimeCandidateAttestation:CaptureCurrentProcess
… Tarsiege.Networking.NetworkTraceRecorder:RecordCandidateBind
… Tarsiege.Networking.NetworkSessionController:StartServer
```

`RuntimeCandidateAttestation.CaptureCurrentProcess` used `Process.MainModule` to name the launch
executable it hashes. Mono's module table is unusable inside a Linux player: the dedicated server
aborts on this assertion because `ManagedStrippingLevel.High` removes the managed fields the icall
binds to, and the standalone client faults in the same call. The death lands before the first trace
line, so **no native `candidate_bind` had ever been emitted** — the surface was green only on
editor-side EditMode/PlayMode evidence, which cannot exercise a stripped player.

**Fix:** `ResolveLaunchExecutable()` answers the same question without the module table — `argv[0]`,
then the `"<executable>_Data"` sibling, then `/proc/self/exe` — and fails closed if none resolve.

**Proof it works.** A probe server built from the fixed tree, run in the same container:

| Reading | Value |
|---|---|
| exit code | `0` (was `-6`) |
| trace | `session_start` · **`candidate_bind`** · `server_started` · 1163 × `tick` · 2 × `session_state` · `session_end` |
| `content_hash` | `5f1722914d7dabd265a5c18b18bf72bab1338674dfdc4b9bc6b864ecd8a109f0` — family A exactly |
| `payload_hex` | `0c00d2ab7d4d9122175fba72bf188bc1a5659b4bdcdf748633b1f009a1d8ec64b8c6` — family A exactly |
| `executable_sha256` | `d823adf98a2846b4ade9e027db1510cb8a4befad6773f2c64fe4fe396de65c30` |
| trace SHA-256 | `8d73523938d53be61fa0ea0c03e1d38fc146dc7e46499d7b4727ed4f6ea77f0e` |

A regression test pins the resolver and forbids `MainModule` and `System.Diagnostics` from returning
to that path on any executable line.

## Blocker 2 — the Linux client segfaults during scene load (OPEN, unattributed)

The standalone client dies with `SIGSEGV` (exit 139) in native code, five frames deep in
`PlayerMain`, with no managed frames. It is **not** a networking failure and **not** related to this
change:

- it reproduces with **no `-role` argument at all**, i.e. with networking never started;
- it reproduces on a client built from the fixed tree, whose `Tarsiege.Networking.dll` contains no
  `MainModule` reference and does contain `/proc/self/exe`;
- the log stops at the same point every time — after `NullGfxDevice` selection, `AsyncResourceUpload
  failed` ×3, six `HDR Render Texture not supported` lines, and Netcode prefab registration.

The container CPU is `QEMU TCG`, so every x86-64 instruction is interpreted.

**Controlled comparison — the same client code is healthy on native hardware.** A macOS standalone
player was built from the same tree and run with the same headless invocation
(`-batchmode -nographics -autoQuitSeconds=15`, no `-role`):

| | Linux client, `linux/amd64` under QEMU TCG | macOS client, arm64 native |
|---|---|---|
| `NullGfxDevice` selected | yes | yes |
| 6 × `HDR Render Texture not supported` | yes | yes |
| Netcode prefab registration | yes | yes |
| **next** | **`SIGSEGV`, exit 139, 5 native frames in `PlayerMain`** | ran a full Metal frame loop (~5 s of `[FrameBudget]` samples, `dropped=0`), then a clean Physics/Input shutdown, exit 64 |

Both logs are identical up to the Netcode prefab lines; one then faults and the other proceeds. This
is strong evidence that the crash is emulation-specific rather than a headless-client regression, but
the platforms and render backends differ (Vulkan/GL null path vs Metal), so it is not proof. Note the
D-10 soak ran Linux clients in a comparable container at protocol v10.

**This needs real `linux/amd64` hardware (or a hardware-virtualised VM) to settle.** Do not claim the
matrix, a receipt, or a scale result until a Linux client survives scene load there. Until then
**every native two-process lane that needs a Linux client is blocked on this machine** — the matrix,
the E1/E2 bandwidth receipt, the quiet/traversal captures, and E7's relevance run.

## Status of the sealed run

`v12-dd180cfd-20260815t004052z` is **VOID as matrix input**: all four of its targets predate the
attestation fix, so their servers abort at `candidate_bind` by construction and can never pass. Its
identity captures, `verify-cycle` result, and manifest remain valid records of the A/B/A cycle. A
successor must `init` a fresh run id and rebuild all four targets from a tree containing this fix.

## Two build-path corrections a successor needs

1. **`V12_BUILD_ORCHESTRATION.md` prescribes MCP `manage_build` for the server target. That is
   wrong.** Family A's server was built through `PlayerBuilder.Build`, which forces
   `ManagedStrippingLevel.High`, runs the fail-closed managed-closure prune, writes the report, and
   **restores the subtarget**. MCP `manage_build` does none of it. The B/server built that way shipped
   179 managed assemblies against A's 86 — structurally uncomparable — and its prune refused, correctly,
   with six retained references (`Unity.ProBuilder`, `Unity.Timeline`, `glTFast`, `UnityEngine.DSPGraphModule`,
   and both `UnityWebRequest` modules). It was discarded and rebuilt through `PlayerBuilder`; the managed
   sets are then byte-identical to A's and `Tools/release/parse-build-report.py` returns PASS.
2. **Because MCP `manage_build` does not restore the subtarget, it strands the editor in
   `StandaloneBuildSubtarget.Server`.** There, `!UNITY_SERVER` excludes `Tarsiege.Presentation`, ~40
   Presentation types referenced across `Tarsiege.Editor` fail to compile, and the *next* editor launch
   blocks on an unclickable Safe Mode modal. Recovery without a display: lift the `!UNITY_SERVER`
   constraint on the two Presentation asmdefs, boot, set the subtarget back to `Player` through MCP,
   restore the asmdefs byte-for-byte. Both asmdefs were verified byte-identical to their originals
   afterwards.

Separately, `v12-native-matrix.py` derives the A2 fingerprint by executing
`Tools/check-simulation-boundary.sh`, which is rg-based by design. There is no system `rg` on this Mac
and none in `python:3.13-bookworm`, so both the host and the container runs refuse with
`A2=2 E1=0` until ripgrep is present. The container used for this run was `python:3.13-bookworm` plus
Debian `ripgrep 13.0.0`; nothing else about the generated argv changed.

## Gates

| Gate | Verdict |
|---|---|
| Roslyn ratchet (`boundary check`) | **PASS** — no regression against the 144 baseline; 20 findings below it in 11 places |
| Focused `RuntimeCandidateAttestationTests` | **PASS 4/4** (nonzero count asserted) |
| EditMode full | 1007 total · 963 passed · 43 failed · 1 skipped; reddiff **SAME** |
| PlayMode full | 118 total · 109 passed · 9 failed · 0 skipped; reddiff **SAME** |
| §C9 A2 live derivation | protocol 12, surface `1520346cb6c3708c`, golden `a7e27bdf…27fd98` — exact |
| `verify-cycle` | **pass** |
| Matrix preflight | **`matrix-ready`** |
| Matrix execute | **REFUSED** at case AA — correct refusal, see Blocker 1 |

### Inherited reds, not from this lane

The first full runs after `453ea06c` reported **REGRESSED** in both modes — seven new reds. All seven
trace to that commit — the v12 body — and none touch the two files changed here.

EditMode (4):

- `D3bHostNeverPredictsTests.EveryCompositionEntryPointYieldsServerAuthority` — the §C11 composition
  pin moved 14 → 16 (`NetworkSessionController.OnAuthoritativeCompletedTick`,
  `ServerOverrunRuntime.OnAuthoritativeCompletedTick`);
- three `SimulationDiagnosticCodeTests` — `LateJoinNotReady` is both mapped and declared unmapped.

PlayMode (3):

- `C4ShippingSceneBindPlayModeTests` and `D3bClientSessionPlayModeTests` — the authoritative
  composition gained a 13th system (D-3 `DespawnExecutionSystem` / D-3b `OwnerCorrectionSendSystem`
  at stage 10), so both pins moved 12 → 13;
- `RepeatedSessionTests.DestroyConnectedRootFinalizesOnceAndAllowsDistinctNextSnapshot` — the D-10
  stale logical-session guard now throws in `SetUp`.

The ledger baseline predated `453ea06c`, so they surfaced on the first full runs after it. They are
blessed with owner `multiplayer-v12-body`, expiry 2026-09-30, and are **deliberate-update surfaces
for the D-3b/D-5/D-7/D-10 authors** — they were not fixed drive-by from this lane. Both modes then
return `SAME`.

## What this does not claim

No release receipt. No fleet record. No scale result. No bandwidth receipt. One passing probe server
in an emulated container is **strip-and-attestation evidence only** — it is not the A/B approval
matrix, and host-mode evidence remains inadmissible throughout.

---

## Appendix, 2026-08-15 — Blocker 2 is SETTLED, and the answer is "not the emulator"

Blocker 2 above set its own test: *"This needs real `linux/amd64` hardware (or a hardware-virtualised
VM) to settle. Do not claim the matrix, a receipt, or a scale result until a Linux client survives
scene load there."* That test has now been run. **The client did not survive.**

| | Linux client under QEMU TCG | Linux client, bare-metal x86-64 |
|---|---|---|
| Host | `linux/amd64` container on an arm64 Mac | hosted `ubuntu-24.04`, **AMD EPYC 9V74**, kernel 6.17 |
| Invocation | `-batchmode -nographics`, no `-role` | `-batchmode -nographics`, no `-role` |
| Netcode prefab registration | reached | reached |
| **next** | `SIGSEGV`, exit 139, 5 frames in `PlayerMain` | **`SIGSEGV`, exit 139, 5 frames in `PlayerMain`** |

Probe run `31882349588` (`mode=client-probe`). The crash is byte-identical in shape:
`Caught fatal signal - signo:11 code:1 errno:0 addr:(nil)`, then `#1 PlayerMain(int, char**)`.
The same crash is present in the matrix runs' own `incumbent-client.log` for `31881145475` and
`31881381094`, inside the evidence artifacts those runs uploaded.

**The emulation reading is withdrawn.** The macOS comparison in the table above remains factually
correct and remains the reason the hypothesis was reasonable — but it varies platform, render
backend and CPU architecture at once, which this document already flagged as "not proof". A
same-platform, same-invocation control on real hardware is the discriminating experiment, and it
came out the other way.

### The cause: the Null graphics device

Probe `31882588588` varied one thing at a time on one machine, in one run, with one binary:

| variant | invocation | exit |
|---|---|---|
| `bare` | `-batchmode -nographics`, no `-role` | **139** (`SIGSEGV`) |
| `role` | `-batchmode -nographics -role=client` | **139** (`SIGSEGV`) |
| `xvfb` | `-batchmode` under Xvfb, **no** `-nographics` | **64** — clean |

The surviving run is unambiguous: `Selected window backend: x11`, `Renderer: llvmpipe (LLVM
20.1.2)`, `Mesa 25.2.8`, then the same Netcode prefab-registration lines the crashing variants
reach, then a full `[FrameBudget]` frame loop at `dropped=0`, a clean Physics/Input shutdown and
exit 64 — the same clean exit code the macOS control produced. Zero `fatal signal` lines.

**The variable is the graphics device.** Not the CPU, not emulation, not networking. `-role` makes
no difference in either direction.

Two consequences, and they are different sizes:

1. **The matrix is unblocked.** Its clients no longer pass `-nographics` and the run executes under
   one Xvfb (one X server for the whole matrix, not `xvfb-run` per client, so every `Popen` stays
   pointed at the real player rather than a wrapper script). `--execute` refuses on unset `DISPLAY`.
2. **The underlying headless bug is NOT fixed and is still owed.** E5's 64-client fixture and any
   recorded fleet need a client that survives `-nographics`; 64 software renderers is not a
   substitute. Chasing it needs a `gdb` variant that passes Mono's GC signals through — this probe's
   gdb run halted at startup on `SIGPWR`, so it produced a GC worker's stack rather than the
   faulting thread's. `handle SIGPWR nostop noprint pass` and the same for `SIGXCPU`.

### With clients that survive: D-7's chain completes natively, and the refusal moves again

Run `31882877373` is the first native matrix execution in which clients actually connect. Case AA's
server records the **complete D-7 chain, twice** — once per client:

```
connection_approval_accepted → client_connected → player_spawned → late_join_activated → baseline_full_sent
```

with `late_join_activated {"cid":1,"completed_tick":1167}`. Both clients then ran a real session
against the dedicated server: 2915 server ticks, 2126 `command_accepted`, 4 `baseline_full_sent`,
and on the clients 1386/1097 `baseline_received` with 1361/1075 `baseline_applied`, plus corrections
and clock-phase samples throughout. **`connection_approval_accepted` and `late_join_activated` have
now been observed on a native dedicated Linux server for the first time.** One `tick_overrun`
(backlog 3) with `ShedNonessentialWork` — E8's ladder behaving as designed on a 2-core runner.

AA then refused, deeper in, on a genuinely different predicate:

```
AA: empty visible-source set or no same-tick received/applied current full remote baseline
```

`require_full_baseline_truth` demands a `baseline_applied` with `full=true, owner=false,
remote_writer=true` whose `tick` **equals** the `tick` of the `baseline_received` that carried it.
What the traces actually contain:

| client | full `baseline_received` | matching full `baseline_applied` | skew |
|---|---|---|---|
| first (truth) | tick 1582 | tick **1598** (`owner=false`, `remote_writer=true`) | **+16** |
| first (truth) | tick 1608 | tick 1618 (`owner=true` — wrong role for this predicate) | +10 |
| incumbent | tick 1168 | tick **1194** (`owner=true`) | +26 |
| incumbent | tick 1608 | tick **1608** (`owner=false`, `remote_writer=true`) | **0** |

The pattern is consistent and worth stating precisely: **a full baseline received at join time is
applied at a later tick than it is stamped; a full baseline received once the client's clock has
converged is applied on exactly its own tick.** The incumbent lives long enough to receive a second
full — the one describing the truth client's entity when it spawns at t≈9.2 s — and that one is
same-tick and satisfies the predicate. The truth client only ever receives its remote full at join,
inside the convergence window, so it never produces a same-tick remote apply.

**Raising `--seconds` will not fix this**, and it should not be tried as one: full baselines are sent
on visibility events, not periodically, so a longer-lived truth client simply idles. The truth
client's remote full arrives at join by construction.

### SOLVED: the client was right and the check was wrong

Reading the emitting code settles it. The two events do not carry the same quantity:

| trace field | is | emitted by |
|---|---|---|
| `baseline_received.tick` | `message.Baseline.AuthoritativeTick` | `NetworkPlayerOwnership.BaselineFullRpc` |
| `baseline_applied.tick` | `snapshot.LastStateTick` | `BaselineApplySystem.Apply` |

`EntityBaselineStore.TryStageFull` stages a full with `LastStateTick = AuthoritativeTick`; every
`TryStageDelta` merged before the apply system next runs advances `LastStateTick` and leaves
`FullBaselineTick` alone. The trace shows the mechanism directly — between the truth client's full
and its apply sit **eight deltas inside 7 ms**:

```
t=1.8386  baseline_received  full=True   tick=1582
t=1.8429  baseline_received  full=False  tick=1584     <- eight deltas merge into the
   … 1586, 1588, 1590, 1592, 1594, 1596 …                 same staged snapshot, advancing
t=1.8453  baseline_received  full=False  tick=1598        LastStateTick to 1598
t=1.8945  baseline_applied   full=True   tick=1598
```

So the apply carried **more** current state than the full alone, correctly flagged `full`. Equality
held for the incumbent's 1608 only because no delta beat that apply. **Equality was never a property
of a healthy session, so demanding it measured the wrong quantity.**

The corrected predicate identifies the apply by *window* rather than equality: the first full apply
after the receive, at a tick at or ahead of it, bounded by the next full receive. This is **not a
loosening** — it adds two refusals the check never had: an apply *behind* its own baseline is now a
hard refusal, and a later full's apply can no longer be credited to an earlier unapplied full. Every
prior condition is unchanged. The verdict now records `applied_tick` and `merged_delta_ticks` so the
skew is visible evidence instead of a fatal mystery.

**Case AA then PASSED** — the first of the four cells to pass natively (run `31883724866`).

### The next blocker, precisely located: a refused client never exits

AB then refused, and its rejection worked perfectly. The server recorded
`connection_approval_rejected {"cid":2,"reason":"content_hash_mismatch"}` and the family-B client
recorded `client_disconnected {"reason":"content_hash_mismatch"}` — **the real
`content_hash_mismatch`, natively, for the first time.** The mismatched-content cell does its job.

What refused is what happens *after* the rejection. Compare the two clients' `session_end`:

| client | `session_end` reason | process |
|---|---|---|
| incumbent (approved) | `application_quit` | exits |
| first (refused) | `session_shutdown` | **never exits** |

`NetworkTraceRecorder.OnStateChanged` calls `End("session_shutdown")` when a refused session goes
Offline, which sets `_ended`. `Update()` opens with `if (_ended) return;` — **before** the
`AutoQuitSeconds` branch. So once the trace has ended, the auto-quit timer can never fire, and a
batch client whose session was refused idles until something kills it. The clean shutdown lines at
the end of its log are the harness's own `SIGTERM`, not a self-quit.

This is a genuine product defect, not a harness expectation: `validate_case` requires
`first_status == 0`, i.e. a refused client is *supposed* to exit zero.

**FIXED in source 2026-08-15**, in `Assets/Scripts/Networking/Bootstrap/NetworkTraceRecorder.cs`.
The refused-session branch now decides whether to quit instead of falling into the latch:

```csharp
if (ShouldQuitAfterSessionShutdown(_config.AutoQuitSeconds))
    Application.Quit(0);
```

`ShouldQuitAfterSessionShutdown` is `autoQuitSeconds > 0` — an evidence run, and only an evidence
run. An interactive session must never be quit out from under a player because a connection
dropped, which is why the rule is a named predicate rather than an inline condition, and why it is
pinned by a test rather than left to be re-derived. Exit code 0 because `validate_case` requires
`first_status == 0`: a refused client did its job.

Three EditMode tests pin it (`NetworkTraceRecorderQuitTests`): the predicate itself, that the
shutdown path quits rather than idles, and — the load-bearing one — that the `_ended` latch still
sits *above* the `AutoQuitSeconds` branch. If that ordering ever changes, the timer could fire on
its own and this rule would deserve rewriting rather than silently doubling up.

Editor-side verification: compile clean, console clean, EditMode **1010 (971/39/0)** and PlayMode
**118 (111/7/0)**, both `reddiff` **SAME**, Roslyn ratchet no regression against the 144 baseline.
The full EditMode red set had to be assembled from four *uncapped* slice runs totalling exactly
1010, because MCP's `get_test_job` caps `failures_so_far` at 25 and returns a null `result` for a
run that size — the cap is a false-green trap, and a single full run cannot be trusted for a
red-set verdict.

**Still owed: a player rebuild.** Editor-side green says nothing about a stripped player — that is
this lane's own hard-won lesson from the `Process.MainModule` bug. Closing AB natively needs all
four Linux targets rebuilt and resealed under `V12_BUILD_ORCHESTRATION.md` with the editor lease
held, then one dispatch. That is a deliberate operation, and it is the next step.

The harness no longer hides it: `wait_for_exit` refuses with which player failed to exit and what
was expected of it, instead of the previous `AB: process timed out`, which named neither.

## ✅ RESULT — the matrix PASSES (2026-08-15, run `31901072483`)

Run id `v12-5f172291-20260815t181524z`, verdict **`passed`**, manifest `b789ef4f…`, on a bare-metal
`ubuntu-24.04` x86-64 runner.

| case | result | rejections | activation tick | settle (quiet/overruns) | exits |
|---|---|---|---|---|---|
| AA | passed | 0 | 781 | 143 / **0** | all 0 |
| AB | passed | **1** | 1103 | 132 / **0** | all 0, incl. recovery |
| BA | passed | **1** | 722 | 134 / **0** | all 0, incl. recovery |
| BB | passed | 0 | 431 | 134 / **0** | all 0 |

Four unique BuildReport GUIDs — `154f4f8e` / `163d5976` (A server/client), `779228fa` / `03879da5`
(B server/client). The A/B/A negative control closed: Heavy 130 → 131 → 130 with the restored asset
SHA byte-equal to baseline (`33a0b952…`), so the mutation that distinguishes the families was real
and was fully reversed.

**What each cell proves.** AA and BB are the matching-content cells and approve cleanly. **AB and BA
each reject exactly once with `content_hash_mismatch` and then admit a matching recovery client** —
the mismatched-content rejection path, exercised natively, in both directions. Every process in
every case exits 0, **including the refused clients**, which is the `NetworkTraceRecorder`
refused-session fix working in a stripped player rather than only in the editor.

**What it is not.** A content-approval result. Not a bandwidth receipt, not a recorded fleet, not a
scale result, not a ship verdict. Host-mode evidence remains inadmissible.

Evidence filed at `Artifacts/d9-native-matrix/` (gitignored; upstream artifact retention is 7 days).

---

### The engine bug behind the headless crash, and what a real headless client then exposed

With Mono's GC signals passed through (`handle SIGPWR/SIGXCPU nostop noprint pass` — without
them gdb halts at startup and reports an idle GC worker), gdb named the fault:

```
#0  __strcasecmp_l_avx2 () at ../sysdeps/x86_64/multiarch/strcmp-avx2.S:283
#1  ?? () from UnityPlayer.so
#2  PlayerMain(int, char**) () from UnityPlayer.so
```

A case-insensitive compare on the main thread, straight out of `PlayerMain`, at a null address.
One log line separates every variant across probes `31895559409` and `31895796527`:

| `Selected window backend:` | variants | exit |
|---|---|---|
| `(null)` | bare · `-role=client` · `SDL_VIDEODRIVER=offscreen` | **139 SIGSEGV** |
| `dummy` | `SDL_VIDEODRIVER=dummy` | 64 clean |
| `x11` | under Xvfb | 64 clean |

**Unity 6000.5.3f1's Linux player strcasecmps a window-backend name it never received.** It is an
engine defect; no project C# reaches that path, and `-role` changes nothing either way.

`SDL_VIDEODRIVER=dummy` is the fix worth having: the client keeps `-nographics`, still reports
`Forcing GfxDevice: Null`, renders nothing, needs no display server, and runs a full session. Xvfb
also worked but bought a real llvmpipe context per client, which cannot scale to E5's 64-client
fleet. The matrix now uses `dummy`.

### ⚠ AA's pass was luck: the overrun ladder latches on a lifetime count

Switching to a genuinely fast headless client immediately changed the AA result, and the reason is
a real finding rather than a driver problem. Run `31896113150`, server side:

```
t=0.302  server_started
t=2.447  tick_overrun backlog_ticks=10  ->  ShedNonessentialWork   (overrun_count 1)
t=2.448  tick_overrun backlog_ticks=2   ->  RefuseAdmissions       (overrun_count 2)
t=8.297  connection_approval_rejected   reason server_overrun_refused_admission
```

The server refused a client **5.8 seconds after** a 2-tick backlog that lasted about a millisecond.

`ServerOverrunTerminalPolicy.ObserveCompletedLogicalTick` increments `_observedOverrunTicks`, a
**cumulative lifetime counter with no decay**, and the state machine only ever escalates —
`Healthy → NonessentialWorkShed → AdmissionsRefused → MatchAborted`, with no path back. The live
configuration refuses admissions at **2 overrun ticks, ever**. So two transient blips during server
startup close the server to all new players permanently, and a third threshold aborts the match.

**Why this was invisible until now, and why it matters more than the AA result:** in the earlier
passing run the client rendered through llvmpipe and took ~20 s to reach the server, and that run
happened to record only *one* overrun. Admissions stayed open by coincidence. **AA passed because
its client was accidentally slow, not because the system admits clients reliably.** A gate that
depends on a coin flip was never green in the way it appeared.

The one-way shape is deliberate — the type is named `TerminalPolicy` and E8 landed with tests. The
part worth a design decision is the **trigger**: a never-decaying lifetime count means overruns,
which are ordinary over a 16v16 match, accumulate until every server eventually refuses all joins
and then aborts. A sustained-rate or windowed trigger would say something different. **This is a
design call for the owner, not a lane fix** — do not retune the thresholds to make AA pass.

Also noticed and not fixed (unrelated, reported per contract): the `[FrameBudget]` line prints
`gpu=n/a(Metal)` on Linux, so that backend string is hardcoded; and the client logs two invalid
network prefabs, `Vehicle_Sparrow` and `Vehicle_R35`, each missing a `NetworkObject` component.
Neither is implicated in the crash — the surviving xvfb run prints both and is healthy.

Two consequences for how the earlier refusals should be read:

- **`content_hash_mismatch` was never observed.** It occurs in run `31881381094`'s log only as the
  `expect_first` field of the four-case plan, which `--execute` echoes before running anything. The
  run refused at case AA, so AB/BA never executed. No rejection path has yet been exercised natively.
- **D-7 was never exercised.** The AA server emitted `session_start → candidate_bind →
  server_started`, then 3079 ticks alone and `session_end`. No `connection_approval_accepted`, no
  client. `late_join_activated` is absent because there was nothing to admit.

The harness contributed to the misreading and is fixed: `wait_for_event_count` watched only the
server process, so a client that died in the first seconds surfaced, a full timeout later, as
"timed out waiting for `late_join_activated`". It now watches the client processes and refuses by
the true cause with the signal named.
</content>
