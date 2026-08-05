# Posture — what is live right now

Last-Reviewed: 2026-08-05

Hand-written and deliberately short. This is the ONLY hand-maintained volatile file in the repo:
it answers what is active, what is forbidden today, and what comes next. It states no background,
no rationale, and nothing already in `MULTIPLAYER_DESIGN.md`, `MULTIPLAYER_PLAN.md`, or `docs/adr/`.
If it starts growing sections, it has become a second handoff doc — cut it back.

## Active lane
**The multiplayer implementation lane is RESUMED (user, 2026-08-05).** One Unity writer, lease
`claude-fable-multiplayer`; Fable coordinates, Opus-tier executors carry map-driven steps per the
handoff's ratified model routing. Current work: manifest closure part 2, step 2 (permanent
collider identity) onward, per `docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md`.
The worktree is on branch `claude/hud-playtest-fixes` and dirty with user-owned changes;
treat every untracked file as deliberate. Do not switch branches.

## Forbidden today
Protocol goldens/history move only via staged user-run scripts; no partial shipping-manifest
binding as a live gate (hash still not §C8-complete until step 2 + step 5 land).

## Who holds what
One editor lease, checked with `Tools/session/lease.sh status` — never inferred from
`Library/EditorInstance.json`. No standing implementation subagent or Codex lane is active; if a
`.claude/worktrees/` checkout looks busy, it is a stale snapshot, not live work.
