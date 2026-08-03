---
description: Bootstrap a FABLE-compliant isolated work lane — worktree, branch, allowlist record, isolation contract printout.
argument-hint: <task-slug> <allowlist-glob> [more-globs...]
---

Bootstrap an isolated Tarsiege work lane per docs/FABLE_SAFE_WORK_PROMPT.md.
Arguments: $ARGUMENTS (first token = task slug, rest = exact path allowlist globs).

1. Refuse if no slug or no allowlist globs were given — rule: "if the task or
   allowlist is vague, stop and ask." Also load the `lease-and-lanes` skill.
2. Record the starting commit: `git -C /Users/koshy/Tarsiege-URP rev-parse HEAD`.
3. Create the lane worktree OUTSIDE the primary tree:
   `git worktree add /Users/koshy/Tarsiege-Fable-<slug> -b fable/<slug> <start-commit>`
4. Write the lane record to `/Users/koshy/Tarsiege-Fable-<slug>/.lane.json`:
   `{"task": "<slug>", "start_commit": "...", "allowlist": [...], "created_at": ...}`
   — `Tools/session/lane_check.py` consumes it for the rule-9 exit report.
5. Print the isolation contract summary: work ONLY in the lane worktree; write
   ONLY allowlisted paths; no Unity against the primary project without an
   explicit exclusive lease; commits are proposals; before finishing run
   `python3 Tools/session/lane_check.py --allowlist <globs...>` from the lane and
   include its report.
6. Remind: protected paths (gate baselines, goldens, ProjectSettings, Packages,
   protocol versions) stay off-limits even when a careless allowlist matches them.
