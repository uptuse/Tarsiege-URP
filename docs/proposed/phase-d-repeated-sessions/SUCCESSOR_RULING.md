# D-10 successor ruling — emulated K5 is could-not-run; native CI decides

**Ruled:** 2026-08-14
**Base:** `8e30b23e0492d7dc8ede982fd680c08253cba92a`
**Authority:** `BUNDLE_PLAN.md` §§3–6 and the pre-existing translated-execution rule in
`docs/MULTIPLAYER_A1_RUNBOOK.md`

This ruling is prospective. It does not edit, reopen, or contradict the frozen historical result
`docs/MULTIPLAYER_D10_REPEATED_SESSION_RESULT.md`.

## 1. K5 environment ruling

The Apple M4 -> Colima x86-64 -> QEMU TCG run is **could-not-run**, not a D-10 product failure.

K5 says missing builds/platform/tooling are could-not-run. Here the required cadence-capable
platform was missing: an x86-64 guest existed, but every instruction ran through QEMU TCG software
translation. Before the failed run, the A1 runbook already limited Apple-Silicon x86-64 translation
to functional evidence and withheld native cadence authority. Reading “platform” as a kernel or
ISA label while ignoring that existing authority rule would let an environment the gate explicitly
disqualifies decide the gate.

Consequences:

- The archived run proves neither K5 pass nor K5 product failure.
- D-10 is open and K5 remains unmeasured.
- Nothing about this ruling makes D-10 fixed or unblocks D-11.
- K5 must not be rerun on this Mac. The deciding path is the workflow job
  `Native Linux smoke and short soak` on `ubuntu-24.04`.
- GitHub documents `ubuntu-24.04` as an x64 hosted VM. That is native x64 instruction execution
  under hardware virtualization, not bare metal; the checked-in CPU probes remain the fail-closed
  artifact-level check.

## 2. Section 6 disclosure ruling

The `8e30b23e` edit to `Tools/soak-multiplayer.sh` is **accepted and ratified** as a
measurement-harness amendment. Preserving a child exit 2 as `could_not_run` changes no acceptance
threshold, iteration count, duration, retry policy, trace rule, or zero-overrun requirement, and
cannot turn an unavailable measurement into a pass.

This ratification does **not** pretend the original §3 ordering was satisfied: that section required
a reviewed amendment before editing the consumer, while the edit was committed after the lane
closed and review was deferred to this successor. The procedural exception is disclosed here. It
does not amend the frozen result.

## 3. Harness completion amendment

Audit found that the new emulation path is correct but K5 outcome typing is incomplete. Before the
candidate can rely on native CI, the following harness-only corrections are authorized:

1. Missing builds and required tooling/runtime/classifier inputs return exit 2, not legacy 66/69.
   Invalid command syntax remains a tool error; a completed native product run that violates an
   integrity rule remains exit 1.
2. An early environment refusal writes a per-run summary with `result=could_not_run`,
   `execution_mode`, and `cpu_model` when the classifier evidence is available.
3. The multiplayer workflow retains the map-required ten soak iterations and includes
   `Tools/exec-environment.py` in its pull-request paths.
4. The A1 runbook is corrected from three to ten repeated sessions and describes the protocol
   version as read from the current source of truth rather than as version 1.
5. The classifier usage text names the implemented `--require` option.

The existing classifier and wiring planted fixtures must remain green, and a planted missing-build
case must prove exit 2. Functional-only emulated runs may still exist for their documented purpose,
but `execution_mode=emulated` is inadmissible as K5 evidence.

### Native measurement access amendment

**Approved before edit.** GitHub Actions was enabled, but the repository API reported zero
registered workflows. The default branch is `master`, while this workflow allowed pushes only to
`main`; `workflow_dispatch` returned 404, and draft PR #1 produced no run. To expose the existing
K5 measurement without merging, changing the default branch, or altering a gate, the workflow may
add exactly `claude/hud-playtest-fixes` beside `main` in `on.push.branches`. No path filter, event,
job, runner, dependency, command, iteration, duration, threshold, permission, concurrency rule, or
artifact setting may change. Remove the temporary branch entry only after terminal K5 evidence and
the run ID are secured and its disposition is recorded. Record both the measured commit SHA and
cleanup SHA. The frozen result remains untouched.

## 4. Candidate authorization and refusal

After the harness corrections above:

1. Recreate the four-test fixture from `BUNDLE_PLAN.md` §4 and demonstrate K1 red on current
   source for the synchronous-Offline cause.
2. Re-implement only the narrow session-shell repair in §5. No prior candidate exists to
   cherry-pick, and stale Unity cache is not source authority.
3. Re-prove K1–K4 and K6 through Unity MCP and the create-only command-line artifact.
4. Commit only governed D-10 files, push the current branch, and let native
   `ubuntu-24.04` settle K5 at ten of ten.

If native K5 or any other gate fails, the original refusal rule applies: D-10 is not fixed, D-11
remains blocked, and the candidate production repair plus dependent tests are removed without
threshold fitting. If every K1–K6 gate holds, a new successor result may record D-10 fixed while
leaving the historical frozen result byte-identical.

**Protocol atoms: 0.** No Simulation, wire, prefab, scene, trace-schema, golden, prediction,
correction, cadence, RTT, or acceptance-window change is authorized.
