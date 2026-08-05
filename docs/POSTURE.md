# Posture — what is live right now

Last-Reviewed: 2026-08-05

Hand-written and deliberately short. This is the ONLY hand-maintained volatile file in the repo:
it answers what is active, what is forbidden today, and what comes next. It states no background,
no rationale, and nothing already in `MULTIPLAYER_DESIGN.md`, `MULTIPLAYER_PLAN.md`, or `docs/adr/`.
If it starts growing sections, it has become a second handoff doc — cut it back.

## Active lane
**Multiplayer lane RESUMED and RE-SEQUENCED to the demo fast path (user, 2026-08-05).** One Unity
writer, lease `claude-fable-multiplayer`; Fable coordinates and reviews, Opus-tier executors carry
map-driven steps. Priority order (board §"Demo-path re-sequencing" is the full record):
finish manifest step 3 → staged v4 bump (user keystroke) → step-4-minimal (version-only connect
check) → DEMO GATE (builds + real two-machine host/join playtest) → C5 → D/B2 prediction.
Step 5, full hash gating (items 7/8), C6 analyzer, StructureShatter, E/F/G are DEFERRED — recorded
on the board, do not advance them ahead of the demo path.
Branch `claude/hud-playtest-fixes`, dirty with user-owned changes; every untracked file is
deliberate. Do not switch branches.

## Forbidden today
Protocol goldens/history move only via staged user-run scripts. The content hash is not
§C8-complete (items 7/8 + step 5 deferred): it must NOT gate a live connection — step-4-minimal
compares protocol VERSION only.

## Who holds what
One editor lease, checked with `Tools/session/lease.sh status` — never inferred from
`Library/EditorInstance.json`. No standing implementation subagent or Codex lane is active; if a
`.claude/worktrees/` checkout looks busy, it is a stale snapshot, not live work.
