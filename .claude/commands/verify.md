---
description: Tarsiege definition-of-done — state-of-world, compile settle, tests with red-set verdict, smoke, boundary gates; ends with a verdict table.
---

Run the Tarsiege verification stack and report a verdict table. Stop at the first
hard failure, but always print the table of what ran and what didn't.

1. **Orient**: `Tools/session/state_of_world.sh` — note editor/lease state and
   pre-existing red counts. Load the `gate-runbook` and `mcp-validation` skills.
2. **Scope**: `git status --porcelain` + `git diff --name-only` — decide which gate
   rows apply (gate-runbook table). Verify only what the diff touches, plus smoke.
3. **Compile + tests**:
   - Live editor + lease held → mcp-validation sequence (settle → console →
     EditMode → PlayMode → console), piping each finished job through
     `ledger.py --mcp-json` and `reddiff.py`.
   - No editor → `Tools/unity-batch.sh Tarsiege.EditorBuild.PipelineSteps.VerifyBundle --gpu`
     and batch `-runTests` → `ledger.py --nunit`.
   - Red-set verdict must be `SAME` or `IMPROVED`.
4. **Smoke**: in-editor `tarsiege_forge_run {step: "RunSmoke"}` **only if** the user
   isn't mid-session in the editor (it opens the sandbox scene); otherwise batch
   RunSmoke or note it deferred.
5. **Gates** per the runbook: boundary ratchet, A2 (self-test first), tsv lint,
   sync doctor, status drift as applicable.
6. **Cache + report**: write `.claude/session-state/gates.json`
   (`{"<gate>": {"verdict": ..., "exit": N, "at": <unix>}}`), then print:

| Check | Verdict | Evidence |
|---|---|---|
| compile | … | first_error or clean |
| EditMode | SAME/IMPROVED/REGRESSED | new_red list |
| PlayMode | … | … |
| smoke | … | failures |
| boundary | … | delta vs baseline |
| A2 | … | exit code |
| tsv/sync | … | findings |

Never claim green from a filter that matched zero tests, a cleared job, or a gate
that exited 2.
