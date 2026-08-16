# Posture — what is live right now

Last-Reviewed: 2026-08-15 (**D-9's native AA/AB/BA/BB content-approval matrix PASSES** on rebuilt
targets — run `31901072483`, verdict `passed`, A/B/A negative control closed)

Hand-written and deliberately short. This is the ONLY hand-maintained volatile file in the repo:
it answers what is active, what is forbidden today, and what comes next. It states no background,
no rationale, and nothing already in `MULTIPLAYER_DESIGN.md`, `MULTIPLAYER_PLAN.md`, or `docs/adr/`.
If it starts growing sections, it has become a second handoff doc — cut it back.

## READ THIS FIRST — the v12 body is COMMITTED as of `453ea06c`

The tree had run ~5 hours ahead of git. That is closed: `453ea06c` (591 files) records protocol
**v12**, all 12 `protocol-history.tsv` rows, and the whole D-5…G8 body. `git log` is a current
indicator again for code, tools, docs and tests.

Still uncommitted and NOT this lane's to commit: the user's art/terrain WIP under
`Assets/{Materials,Meshes,Prefabs,Textures,Animations,Audio,Settings,Screenshots,Content,Resources}`
and `URP/`, plus `Tools/blender/**` (weapon lane). `Assets/Settings/TerrainSliceTiling.asset` is
staged by the user and was deliberately left staged.

Rescue copies outside the repo, both checksummed:
`~/Tarsiege-snapshots/2026-08-14-2015-codex-uncommitted/` (pre-crash) and
`…/2026-08-14-2100-codex-post-crash/` (+ `RESUME_BRIEF.md`, the 391 MB family-A server build, the
crash dump, and the pre-restore ProjectSettings). The D-3 R2–R9 matrices are archived compressed at
`~/Tarsiege-snapshots/artifacts-d3-matrices/`. The rest of `Artifacts/` is still unbacked.

## Active lane

**D-9 — protocol v12 content approval, native evidence tranche. THE MATRIX PASSES.**

> **Run `31901072483`, run id `v12-5f172291-20260815t181524z`, verdict `passed`.** All four cases
> green on a genuine bare-metal `ubuntu-24.04` x86-64 runner, against two independently built Linux
> families with four unique BuildReport GUIDs (`154f4f8e` / `163d5976` / `779228fa` / `03879da5`),
> manifest `b789ef4f…`. AA and BB approve with 0 rejections; **AB and BA each reject exactly once
> with `content_hash_mismatch` and then recover**, and every process in every case exits 0 —
> including the refused clients, which proves the `NetworkTraceRecorder` fix in a stripped player,
> not just in the editor. `server_settle` records **0 startup overruns** in all four. The A/B/A
> negative control closed: Heavy 130 → 131 → 130 with the restored SHA byte-equal to baseline.
> Evidence filed at `Artifacts/d9-native-matrix/` (gitignored; 7-day artifact retention upstream).
>
> This is the lane's deliverable. It is a content-approval result **only** — still not a bandwidth
> receipt, a recorded fleet, a scale result or a ship verdict.

v12 is LIVE and finalized under promotion token `dd180cfd…00c9bd`: history rows 11 (D-6
baseline/state channel, `ecd1edf1bf541ac5`) and 12 (D-9 content approval,
`1520346cb6c3708c`), golden `a7e27bdf…27fd98`, E1 fingerprint `18c56576ac53447d`.
NGO `ConnectionData` is exactly 34 bytes: little-endian protocol version followed by the four
`ContentHash256` lanes, each serialized little-endian. The display hash is not wire byte order.
The finalization transaction passed 92/92 Unity tests with clean compile/Console and all nine §C9
A2 rules at zero.

The lane's deliverable is the four-case native content-approval matrix (AA/AB/BA/BB) defined by
`Tools/session/V12_NATIVE_MATRIX.md` and `Tools/session/v12/matrix-cases.tsv`, run by
`Tools/session/v12-native-matrix.py` against two independently built Linux families A and B.

The runtime/build prerequisites are landed and focused-green. Runtime `candidate_bind` binds the
frozen manifest, exact payload, target BuildReport GUID and launch-executable SHA-256; the registered
server chain is `connection_approval_accepted` → non-empty `baseline_full_sent` →
`player_spawned` → `late_join_activated`. The Linux client BuildReport producer is also present
(`tarsiege.client-build-report.v1`). Focused evidence: EditMode 13/13, PlayMode 10/10, clean
compile/Console. Quiet/traversal target support is also live: closed `quiet-v1` and
`traversal-v1` profiles emit `load_profile_active`; focused EditMode passed 30/30.

One finalized-v12 **server** build is green: BuildReport `760927c4d80a490ebd2d129153981703`,
0 errors / 40 build warnings, parser-clean with zero forbidden live managed payload, zero payload
roots, and a green Ubuntu linux/amd64 ELF/launch receipt. It is strip evidence, not an A/B family
or matrix result; its 110 non-fatal presentation serialization warnings are preserved.

**The matrix has now been run once and correctly REFUSED.** Full record:
`MULTIPLAYER_D9_NATIVE_MATRIX_RESULT.md`. All four Linux targets were built and sealed, the A/B/A
Heavy cycle closed on all three equalities (`verify-cycle: pass`), and container preflight reached
`matrix-ready`. Case AA then refused: the dedicated server aborted before `server_started`.

- **Blocker 1 — FIXED here.** `RuntimeCandidateAttestation` used `Process.MainModule`; Mono's module
  table is unusable in a Linux player (stripped server aborts on `w32process.c:48`, client faults in
  the same icall), so **no native `candidate_bind` had ever been emitted** — green only editor-side.
  `ResolveLaunchExecutable` now uses `argv[0]` → `"<exe>_Data"` sibling → `/proc/self/exe`,
  fail-closed, pinned by a regression test. A probe server from the fixed tree emits `candidate_bind`
  with family A's exact hash and payload, then `server_started`, 1163 ticks, exit 0.
- **Blocker 2 — DIAGNOSED 2026-08-15. It is the Null graphics device, and it was never the
  emulator.** Probe `31882588588` ran one binary on one bare-metal AMD EPYC machine in one run:
  `-batchmode -nographics` exits **139 with `-role` and 139 without it**; the same client under
  Xvfb with Mesa llvmpipe runs a full frame loop at `dropped=0`, shuts down cleanly and exits
  **64**. The variable is the graphics device — not the CPU, not emulation, not networking. The
  crash point is identical to the QEMU one: after Netcode prefab registration,
  `signo:11 code:1 addr:(nil)`, five frames in `PlayerMain`. The earlier closure rested on a macOS
  control that varies platform, render backend and architecture at once; that reading is withdrawn.
  **SOLVED, and it unblocks every native client lane — not just the matrix.** `-nographics` was
  never the problem; having no *named* window backend is. `SDL_VIDEODRIVER=dummy` names one, needs
  no display server, and leaves `-nographics` in force, so the client still reports
  `Forcing GfxDevice: Null` and renders nothing. That is a genuinely headless client, which is what
  E5's fleet needs — the earlier Xvfb workaround bought a real llvmpipe context per client and could
  never have scaled to 64. Applied in **both** launchers: `v12-native-matrix.py` and
  `Tools/scale/native_load_driver.py`. The latter had the same latent crash, so **quiet, traversal
  and scale captures would all have died in client startup for a reason unrelated to load** — none
  had been run far enough to find out.
  ⚠ A `gdb` probe must pass Mono's GC signals through (`handle SIGPWR nostop noprint pass`, likewise
  `SIGXCPU`) or it halts at startup and reports an idle GC worker, as `31882588588` did.
  **The execution host is real and VERIFIED:** `.github/workflows/native-evidence.yml`, a dispatch-only
  `ubuntu-24.04` job on genuine x86-64. Registered on `master` (the default branch is what raises
  `workflow_dispatch`); real runs dispatch with `--ref` so they execute against this branch's
  tooling. Plumbing run `31879527619` passed in 62 s: `uname -m` = **x86_64**, runner suite 18/18,
  and the live A2 fingerprint derived on the runner to `1520346cb6c3708c` with golden
  `a7e27bdf…27fd98` — the frozen candidate exactly. It needs no self-hosted runner and no Unity:
  MCP keeps sole ownership of every build, import and Heavy mutation, and the runner never
  performed the mutation anyway. One command: `Tools/session/v12-matrix-ci.sh full --run-id ID`.
  Runbook: `Tools/session/V12_NATIVE_MATRIX.md`.

  **Rebuilt and shipped.** Run `v12-5f172291-20260815t103247z` — four unique build GUIDs, cycle
  `130→131→130` pass — is uploaded to release `matrix-v12-5f172291-20260815t103247z`. On the runner
  it clears download, expand, dependency audit and **preflight `matrix-ready`**, then refuses at
  **`timed out waiting for late_join_activated count 1`**.

  **D-7 IS NOT THE CAUSE — that reading is withdrawn, and D-7 is now positively PROVEN.** Reading
  the refused run's own artifact settled it: the server emitted `session_start → candidate_bind →
  server_started`, then **3079 clean ticks alone** and `session_end`, with no
  `connection_approval_accepted`, because the incumbent client had segfaulted ~3 s in. Nothing in
  that run tested D-7. With clients that survive (`31882877373`) the full chain
  `connection_approval_accepted → client_connected → player_spawned → late_join_activated →
  baseline_full_sent` appears **twice**, natively, for the first time.

  **CASE AA PASSES** (run `31883724866`) — the first of the four cells to pass natively. The
  same-tick baseline refusal was the harness comparing two different quantities:
  `baseline_received.tick` is the message `AuthoritativeTick`, `baseline_applied.tick` is the
  snapshot `LastStateTick`, which every delta merged before the apply advances. Eight deltas landed
  in 7 ms, so the apply reported 1598 for a full received at 1582 — carrying *more* current state,
  correctly. The predicate now identifies the apply by window, and gained two refusals it never had
  (an apply behind its own baseline; a later full's apply credited to an earlier one).

  **AB's rejection also works: `connection_approval_rejected` with `content_hash_mismatch` fired
  natively for the first time.** AB then refused because the refused client never exits:
  `NetworkTraceRecorder.End("session_shutdown")` sets `_ended`, and `Update()`'s
  `if (_ended) return;` sits *above* the `AutoQuitSeconds` branch, so the auto-quit can never fire.
  `validate_case` requires a refused client to exit zero, so it is a product defect.

  **⚠ AA's pass was LUCK, and a truer client proved it.** The headless crash is an engine bug —
  Unity's Linux player `strcasecmp`s a window-backend name it never received (gdb:
  `__strcasecmp_l_avx2` under `PlayerMain`); naming any backend avoids it, and
  `SDL_VIDEODRIVER=dummy` gives a genuinely headless client with no display server, which is what
  E5's fleet needs. The matrix now uses it instead of Xvfb. With a client that boots fast rather
  than crawling through llvmpipe, AA immediately refused: the server escalated E8's ladder to
  `RefuseAdmissions` at `overrun_count 2` on a **2-tick** backlog 2.4 s after start, and refused a
  client 5.8 s later. `ServerOverrunTerminalPolicy` counts overrun ticks **cumulatively for the
  server's whole life, never decays, and only escalates**; the live config refuses at 2. The
  earlier AA pass recorded only one overrun and kept admissions open by coincidence.
  **Design call for the owner, not a lane fix — do not retune the thresholds to make AA pass.**
  Full record in the result doc.

  **DECIDED 2026-08-15 by the owner: `docs/adr/0010-windowed-decay-overrun-ladder.md`.** The ladder
  now escalates on overruns inside a 600-tick (10 s) sliding window that decays, admissions reopen
  on recovery, and shed/abort still latch; live config 600/6/150/30/300. Code, tests and the fourth
  §C13 code (`server_overrun_admissions_reopened`) landed from an author-only lane and are
  **NOT YET GATED** — no editor ran. Compile, EditMode/PlayMode + reddiff, and the ratchet are owed.

  **FIXED IN SOURCE, NOT YET IN A PLAYER.** The refused-session branch now calls
  `Application.Quit(0)` when `ShouldQuitAfterSessionShutdown(AutoQuitSeconds)` — an evidence run,
  and only an evidence run, so an interactive session is never quit out from under a player. Pinned
  by three EditMode tests including one that asserts the `_ended` latch still precedes auto-quit.
  Editor-side: EditMode 1010 (971/39/0), PlayMode 118 (111/7/0), both reddiff SAME, ratchet clean.
  **Editor-side green says nothing about a stripped player** — this lane learned that from
  `Process.MainModule`. **Next step: rebuild and reseal all four Linux targets under
  `V12_BUILD_ORCHESTRATION.md` with the lease held, then one dispatch.**
  Two further corrections to the same reading: `content_hash_mismatch` was **never observed** — it
  appears in the run log only as the `expect_first` field of the echoed case plan, and the run
  refused at case AA, so AB/BA never executed. And the refusal named D-7's event only because
  `wait_for_event_count` watched the server process alone; it now watches the clients and refuses by
  the corpse, with the signal named (`Tools/session/v12-native-matrix.py`, 21/21, planted red).
  Full handoff: `HANDOFF_2026-08-15_LINUX_EVIDENCE.md`.

Run `v12-dd180cfd-20260815t004052z` is **VOID as matrix input** — all four targets predate the fix,
so their servers abort by construction. A successor must `init` a fresh run id and rebuild all four.
Two build-path corrections are recorded in the result doc: the server target must be built through
`PlayerBuilder.Build` (MCP `manage_build` skips `ManagedStrippingLevel.High` and the prune, and
strands the editor in Server subtarget behind an unclickable Safe Mode modal), and the matrix runner
needs `rg` present on both host and container.

Quiet has no native capture; traversal has neither a native capture nor the required live NGO
framing/message-type map. Candidate/fleet rows are still examples, so G8 staging and the native
scale/chaos/capture gates must continue to refuse.

**But the reason they were unrunnable is now gone.** `native_load_driver.py` launched its clients
`-nographics` with no named window backend, so every capture would have segfaulted during client
startup — quiet, traversal and scale alike, for a reason having nothing to do with load. Fixed with
the same `SDL_VIDEODRIVER=dummy` the matrix uses. **`quiet-v1` is the tractable next capture:** its
only condition is `quiet-c01`, a single client, which a 2-core hosted runner can host — unlike
`traversal-v1`'s `traversal-c64`. Nothing about the refusals above is relaxed by this; they refuse
for want of a *capture*, and a capture is now possible to attempt.

**Needs an owner decision (not a lane):** a fresh checkout of this repo opened in Unity 6000.5.3f1
silently **empties `m_RuntimeSettings.m_List`** in `Assets/UniversalRenderPipelineGlobalSettings.asset`
(15 `rid` entries → `[]`, `m_AssetVersion` unchanged). One-time per checkout, so it recurs on every
clone. It blocks `version.contenthash` — the only `ready` local-unity gate that needed no Linux —
and it must not be "fixed" by relaxing that gate's cleanliness check. Detail:
`MULTIPLAYER_RELEASE_GATES.md`. The second cause found alongside it, an uncommitted
`Assets/Settings/LUTs.meta` giving every clone a different folder GUID, is fixed.

## Where each phase actually stands

| | State |
|---|---|
| D-1, D-2, D-2.5 | landed; `duplicate_or_out_of_order` and `command_timeout` RETIRED |
| D-3 / D-3a | landed; v10 blessed 2026-08-09 |
| D-3b | **CLOSED** as `activation landed, absorbing failure fixed, residual routed`. Owner prediction is live. Rows 8b/10/12/13/14/17 were each measured, refuted and reverted — cadence remains INELIGIBLE. Residual (RTT/window/absolute-margin, five velocity hards, clean-soft/bias gate, B2-3 envelope) is routed to a separately reviewed successor. No residual behaviour gate was promoted. Frozen record: `MULTIPLAYER_D3B_CLOSURE_RESULT_2026-08-14.md` |
| D-4 | **SKIPPED, slot unspent** — C4/C5 already shipped its machinery (`MULTIPLAYER_D4_SCOPE_RESULT.md`) |
| D-5 | exact source-census/scope record exists; production merge/cancel wiring remains open |
| D-6 | v11 baseline/state-channel transaction is live: bounded full/delta/recovery/ack machinery and production transport are landed |
| D-9 | v12 content approval and canonical manifest are live. **Case AA PASSES natively**; AB's `content_hash_mismatch` rejection fires correctly and the case then refuses because a refused client never exits (`NetworkTraceRecorder`). BA/BB unreached. The client segfault was the Null graphics device — matrix clients now run under Xvfb |
| D-7 | **its chain is now PROVEN NATIVE.** Run `31882877373` case AA records `connection_approval_accepted → client_connected → player_spawned → late_join_activated → baseline_full_sent` twice on a dedicated Linux server, `completed_tick 1167`. The earlier suspicion of D-7 was an artifact of a crashed client and is withdrawn |
| D-8 | generation-aware final-state → committed-effects → despawn ordering policy + tests. **Production wiring is further along than this table said:** `LifecycleCommittedEffectsSystem` (id 35) is live in the authoritative schedule at stage 11 order 1, between `CommitAdapterSystem` and `DespawnExecutionSystem`, and is now pinned. `DespawnOrderingViolation` still has no emitter, so the rest of the wiring is OPEN |
| D-10 | landed on native CI evidence |
| E1/E2 | v12 registry/goldens are finalized; decoder/capture tooling plus quiet/traversal runtime selectors are landed. No native bandwidth receipt exists; traversal still lacks the live NGO framing/type map |
| E4 | deterministic integer-quantized command-agent core, one command per contiguous tick. Target-build binding + frozen-B1 equivalence run OPEN |
| E5 | fail-closed build attestation + 64-client fixture orchestrator. **Fixture output is explicitly NOT scale evidence** |
| E7 | preregistered (`MULTIPLAYER_E7_PREREGISTRATION.md`); the native relevance run has NOT been done |
| E8 | terminal overrun ladder shed → refuse → abort landed, 11/11 EditMode + 3/3 PlayMode focused |
| F1 | `feature-dod.tsv` schema closed, prefabs 7001–7003 covered, 11-test validator enforced by A2-009 |
| G | 70-gate ledger: 48 ready, 21 blocked. Ship audit still names 23 locally actionable and 7 external gaps; `no-recorded-fleet` is the largest direct blocker |

## Forbidden today

- **v12 is FROZEN.** The gate is nine-A2-rules-zero with nothing staged. Any new const, enum member
  or struct field under `Assets/Scripts/Simulation/` fails A2-006 immediately. The next bump starts
  from clean and needs the full ritual — reviewed staged apply script with a freshness pin, run by
  the user. Never edit goldens, `protocol-history.tsv` or any `*-baseline.tsv` directly.
- **`duplicate_or_out_of_order` and `command_timeout` are RETIRED** — writing either is a hard
  error in `registry.py`.
- **Do not raise `MaxBytesPerSecond` or `BurstBytes`** — the frozen-clock derivation says they were
  never the constraint. **Do not promote `MaxHeldRepeatTicks` to a const** (Q4). **Do not retune
  `FutureTicks=8`** outside a D-3 successor holding P3's uncensored-tail data.
- **Do not fit another D-3b cadence mechanism.** Six were refuted and reverted; the successor
  constraint is an authority-carried tick with a stated arrival-age/margin budget, or the
  separately reviewed RTT/window contract. No third NGO-observation filter, no R8 threshold fit.
- The B1 dirty-log gate and the integrity predicate are NOT to be loosened. Content approval is live,
  but unit/host evidence and one strip-clean server build must not be relabelled as the native A/B
  approval matrix, a fleet record, a scale result, or a ship verdict.
- **Host mode is never evidence.** `Tools/scale` fixture output says so itself; do not launder it
  into a scale claim.

## Who holds what

The primary tree is shared and dirty; current writers coordinate explicit file and Unity-editor
leases. This file is not a lease oracle: obtain an explicit handoff and confirm current activity
before touching shared Assets, governed TSVs, release evidence, or build outputs. This posture
update did not take or call Unity.

## Current recorded evidence (this posture edit itself was editor-free)

| Gate | Verdict |
|---|---|
| §C9 A2, all nine rules | 0 findings (A2-008 SKIPPED — no evidence log presented; skip is not a pass) |
| Roslyn ratchet | no regression; 20 findings below the 144 baseline in 11 places |
| `tsv_lint.py` | clean, 0 findings |
| `registry.py` | OK — 56 reason codes, 64 trace events, 14 ledger rows |
| Tools suites | wire 70 · services 242 · replay 22 · scale 41 · release 187 · relevancy 8 · evidence 170 — all OK |
| v12 finalization | token `dd180cfd…00c9bd`; 92/92 Unity tests; compile/Console clean; A2/E1 receipts bound |
| Runtime candidate/baseline chain | focused EditMode 13/13 + PlayMode 10/10; registered events and client report producer compiled clean |
| Quiet/traversal target support | focused EditMode 30/30 (`127376d560d34a9690408c86a4544a9d`); no native capture |
| D-9 matrix/prep tooling | lane-little-endian approval-payload contract and raw-display-hash refusal green 25/25; no builds/runs |
| Finalized-v12 server | BuildReport `760927c4d80a490ebd2d129153981703` succeeded; managed/payload-root/ELF/launch receipts green |
| `gate_ledger.py` | every rule ran and passed; 70 gates, 21 blocked; ship audit remains non-pass with 23 local + 7 external gaps |
| EditMode / PlayMode full | **2026-08-15: 1010 (971/39/0) and 118 (111/7/0), both reddiff `SAME`**, +3 for `NetworkTraceRecorderQuitTests`. ⚠ The EditMode red set was assembled from four **uncapped** slice runs totalling exactly 1010 — MCP `get_test_job` caps `failures_so_far` at 25 and returns a null `result` at that size, so one full run cannot be trusted for a verdict. Prior record: 1007 (967/**39**/1) and 118 (111/**7**/0); both reddiff **SAME** after **IMPROVED**. Six of the seven reds inherited from `453ea06c` are retired by making the decisions their pins were waiting for (D-7 `LateJoinNotReady` leaves `DeclaredUnmapped`; E8/D-6 authority members + literals reviewed against §C11; D-8's `LifecycleCommittedEffectsSystem` pinned at stage 11 order 1). Only production code was read, none changed |
| Native D-9 matrix | **PASSED — AA/AB/BA/BB, run `31901072483`.** Four unique build GUIDs, both rejection cells firing `content_hash_mismatch` and recovering, every process exit 0, A/B/A closed. Still NOT: a bandwidth receipt, a recorded fleet, a quiet/traversal receipt, a scale result, or a ship verdict. Traversal type map still absent |

Local host-mode editor evidence is developer convenience, never evidence for server-authority,
latency or scale claims.
