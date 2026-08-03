# Posture — what is live right now

Last-Reviewed: 2026-08-03

Hand-written and deliberately short. This is the ONLY hand-maintained volatile file in the repo:
it answers what is active, what is forbidden today, and what comes next. It states no background,
no rationale, and nothing already in `MULTIPLAYER_DESIGN.md`, `MULTIPLAYER_PLAN.md`, or `docs/adr/`.
If it starts growing sections, it has become a second handoff doc — cut it back.

## Active lane
Local gameplay / vertical-slice and tooling work on `master`. The primary worktree is dirty with
user-owned changes; treat every untracked file as deliberate.

## Paused — do not advance without the user
**The multiplayer implementation lane is paused.** Do not continue C4 integration, update protocol
goldens, bind a partial shipping manifest, or claim C4 or any later roadmap phase complete.

`docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md` contains a `Resume record — 2026-08-02`
block; that resume has since ended and the record is spent. Its `Resume order` section is the
instruction that applies *when the user resumes*, not now. **This file supersedes that document on
the question of whether the lane is open.**

## Next step when the lane resumes
Re-read the handoff plus `MULTIPLAYER_PARALLEL_BOARD.md`, reproduce the recorded C1–C4 test jobs,
then close the numbered C4 checkpoint items serially through one Unity writer.

## Who holds what
One editor lease, checked with `Tools/session/lease.sh status` — never inferred from
`Library/EditorInstance.json`. No standing implementation subagent or Codex lane is active; if a
`.claude/worktrees/` checkout looks busy, it is a stale snapshot, not live work.
