# Handoff — 2026-08-15, native Linux evidence

> **CORRECTED LATER THE SAME DAY — read this box before the findings below.** Two of the three
> findings were wrong, and both were wrong in the same way: a conclusion drawn without reading the
> run's own evidence artifact.
>
> 1. **The client crash is NOT an emulation artifact — it is the Null graphics device.** One
>    binary, one bare-metal AMD EPYC machine, one run (probe `31882588588`): `-nographics` exits
>    **139 with `-role` and 139 without**; the same client under Xvfb runs a full frame loop and
>    exits **64**. Finding 1 below is withdrawn. The matrix clients now run with a real GL context,
>    which unblocks the matrix — but the headless bug itself is still open, and E5's 64-client
>    fixture will need it fixed rather than worked around.
> 2. **`late_join_activated` was absent because no client ever connected — and D-7 is now PROVEN.**
>    The AA server emitted `server_started` then 3079 clean ticks alone, with no
>    `connection_approval_accepted`. Finding 3's handoff to D-7 is withdrawn. With surviving clients
>    (run `31882877373`) the whole chain appears twice, natively, for the first time.
> 3. **`content_hash_mismatch` was never observed.** It appears in the run log only as the
>    `expect_first` field of the echoed case plan. The run refused at case AA; AB/BA never ran.
>
> The harness that produced the misleading refusal is fixed: `wait_for_event_count` watched only the
> server, so a dead client read as a missing server event. It now watches the clients and names the
> signal.
>
> **Where the lane actually stands: CASE AA PASSES.** The same-tick baseline refusal was the
> harness comparing two different quantities — `baseline_received.tick` is the message
> `AuthoritativeTick`, `baseline_applied.tick` is the snapshot `LastStateTick`, which every delta
> merged before the apply advances. Eight deltas landed in 7 ms, so a full received at 1582 applied
> at 1598, carrying *more* current state. Fixed by identifying the apply by window, plus two new
> refusals the check never had.
>
> **AB's rejection works** — the real `content_hash_mismatch` fires natively — but the refused
> client then never exited: `End("session_shutdown")` sets `_ended`, and `Update()`'s
> `if (_ended) return;` sits above the `AutoQuitSeconds` branch, so auto-quit could never fire.
> **That is now FIXED in source** (`Application.Quit(0)` when
> `ShouldQuitAfterSessionShutdown(AutoQuitSeconds)`), pinned by three EditMode tests, with EditMode
> 1010 (971/39/0) and PlayMode 118 (111/7/0) both `SAME` and the ratchet clean.
>
> **NEXT STEP, and it is a deliberate one: rebuild and reseal all four Linux targets** under
> `V12_BUILD_ORCHESTRATION.md` with the editor lease held, then one dispatch. Editor-side green says
> nothing about a stripped player — this lane learned that the expensive way from
> `Process.MainModule`. Detail in
> `MULTIPLAYER_D9_NATIVE_MATRIX_RESULT.md`; current state is `docs/POSTURE.md`. The findings below
> are kept unedited for provenance.

Written at the end of an Opus session that ran out of weekly budget. **Read `docs/POSTURE.md`
first; this file only says what moved today and what the next agent should pick up.** Fable is
expected to take this next and choose its own high-impact focus — so this states findings and open
threads, not a prescribed order.

## The one-line state

The native Linux execution path **works end to end**. The D-9 matrix now refuses on real matrix
logic rather than on harness or platform problems, which is a completely different kind of refusal
from where the day started.

## Three findings, in order of how much they change the picture

**1. The Linux client segfault was an emulation artifact, not a bug.** This blocked every native
lane and was the single largest open question. On a real x86-64 GitHub runner the client loads, connects
and runs — no `SIGSEGV`. Docker on Apple Silicon is QEMU TCG (pure software interpretation) and that
is where it died. **Do not spend time chasing a headless-client crash. It does not exist off TCG.**

**2. `Process.MainModule` is unusable inside a Linux player — fixed, and now proven natively.** The
stripped dedicated server aborted on Mono's `w32process.c:48` assertion before emitting its first
trace line, so `candidate_bind` had never once been emitted natively despite being "green" on
editor-side tests. `RuntimeCandidateAttestation.ResolveLaunchExecutable` replaces it. The runner now
gets past server start and reaches `content_hash_mismatch` — i.e. the AB/BA rejection cases are
doing their job. **The general lesson is worth more than the fix: editor-side EditMode/PlayMode
green says nothing about a stripped player.**

**3. The remaining refusal is `timed out waiting for late_join_activated count 1`.** This is D-7's
admission event not arriving inside the case window. **RESOLVED: it is not the window.** Two runs
refused with the identical message — `31881145475` at `seconds=12` and `31881381094` at
`seconds=30`. Tripling the budget changed nothing, so the event is not late, it is **absent**.

**This is the top of the next agent's list.** D-7's server chain
`connection_approval_accepted → baseline_full_sent → player_spawned → late_join_activated`
has never once been observed complete on a native server; the earlier "D-7 is wired" evidence is
editor-side only, which finding 2 above establishes proves nothing about a stripped player. Start
by pulling the run's evidence artifact (7-day retention) and reading the server `.ndjson` to see
**how far the chain actually gets** — whether `player_spawned` lands and activation never follows,
or the chain stops earlier. That single answer localises it.

Note the matrix is doing exactly what it was built to do: it accepted the candidate, exercised the
approval path, emitted `content_hash_mismatch` for the mismatched families, and then refused on a
missing D-7 activation. **This is the gate working, not the gate failing.**

## How to run it (one command)

```sh
Tools/session/v12-matrix-ci.sh full --run-id v12-5f172291-20260815t103247z
```

The sealed bundle is already uploaded to release `matrix-v12-5f172291-20260815t103247z`, so a retry
is a dispatch, not another 4.5 GB upload:

```sh
gh workflow run native-evidence.yml --ref claude/hud-playtest-fixes \
  -f mode=full -f release_tag=matrix-v12-5f172291-20260815t103247z \
  -f asset=v12-matrix-inputs.tar -f run_id=v12-5f172291-20260815t103247z -f seconds=30
```

`mode=plumbing` proves the runner in ~1 minute without a bundle. **Delete that release once the
evidence is filed** — Free-plan Actions storage is 500 MB and the bundle is gigabytes.

Full CI contract, including the two dispatch mechanics that cost this session an afternoon, is in
`.github/CLAUDE.md` — it auto-loads when you open a workflow file.

## Traps this session paid for, so the next one does not

- **MCP `manage_build` must not build the dedicated server.** It skips `ManagedStrippingLevel.High`
  and the fail-closed prune (179 managed assemblies against 86), and it does not restore the
  subtarget — leaving the editor stranded in Server mode, where ~40 Presentation types fail to
  compile and the *next* launch blocks on an unclickable Safe Mode modal. Build servers by
  reflecting `PlayerBuilder.Build(..., exitEditor: false)`.
- **`kill -TERM` on the editor leaves `Temp/__Backupscenes/0.backup`**, which blocks the next launch
  on a second unclickable modal. Move it aside before relaunching. Never recover it.
- **After any server build, `execute_code` breaks** until a successful recompile — MCP caches its
  compiler reference list per domain reload and keeps pointing at deleted Presentation DLLs.
  `refresh_unity` fixes it.
- **Peak disk, not total, is what kills a runner.** The first full run died mid-expand with no failed
  step. Reclaiming the unused toolchains and streaming the split parts through `tar` fixed it.

## Open, and not blocked on anything but effort

- **D-5** production merge/cancel wiring · **D-8** has no `DespawnOrderingViolation` emitter.
- **E** native bandwidth receipt · traversal NGO framing/type map · E4 target-build binding · E7
  relevance run · recorded fleet (holds 7 gates on its own).
- **F is the largest genuinely-open phase** and it is game work: weapons through §C14 DoD, vehicle
  driver prediction, ski route network, bot decision layer.

## Needs the user, not an agent

1. **URP:** a fresh checkout opened in Unity 6000.5.3f1 silently empties `m_RuntimeSettings.m_List`
   in `UniversalRenderPipelineGlobalSettings.asset`. It recurs per clone and blocks
   `version.contenthash`. **Must not be "fixed" by relaxing that gate's cleanliness check.**
2. **`ProjectSettings.asset` carries a 2-line drift** — `managedStrippingLevel: Server: 0` where the
   key was absent, written by `PlayerBuilder`'s own restore. Semantically identical, not byte-exact.
   Deny-listed, so it was reported rather than reverted.
3. **Seven Phase-G gates need provider accounts** (hosting, identity, signing). No code closes them.
4. **Self-hosted macOS runner is off** (`SELF_HOSTED_MAC` unset) and is *not* needed for the matrix.
   Enabling it would contend with the editor lease on the user's own workstation.

## Do not

- Do not claim a receipt, fleet record or scale result from the matrix runner alone.
- Do not relax the `version.contenthash` cleanliness predicate.
- Do not re-run a refused matrix hoping for green; the refusal text is the measurement.
