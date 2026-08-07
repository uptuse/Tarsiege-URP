# Posture — what is live right now

Last-Reviewed: 2026-08-06

Hand-written and deliberately short. This is the ONLY hand-maintained volatile file in the repo:
it answers what is active, what is forbidden today, and what comes next. It states no background,
no rationale, and nothing already in `MULTIPLAYER_DESIGN.md`, `MULTIPLAYER_PLAN.md`, or `docs/adr/`.
If it starts growing sections, it has become a second handoff doc — cut it back.

## Active lane
**C5 IS COMPLETE AND FROZEN AT PROTOCOL v6** (`cde210d`, 2026-08-06). Ruling R17's A2-006
deferral is closed: all eight A2 rules are ZERO, `protocol-history.tsv` row 6 is appended, and
`surface_fingerprint f6927221b994d563` / `golden_sha256 aa7a81e2…9b97ddb0` are the frozen pair.
The C5 record is `docs/proposed/phase-c5/FINGERPRINT_LEDGER.md` entries 0–11.

**Active work is now D ingress + B2/D prediction**, in the demo-path ordering. One Unity writer,
lease `claude-fable-multiplayer`; Fable coordinates and reviews, Opus-tier executors carry
map-driven steps. The deferred set is UNCHANGED: step 5 / full hash gating (items 7/8), the C6
analyzer, StructureShatter, and phases E/F/G stay deferred — recorded on the board, and not to
be advanced ahead of the demo path.
Branch `claude/hud-playtest-fixes`, dirty with user-owned changes; every untracked file is
deliberate. Do not switch branches.

## Forbidden today
Protocol goldens/history move only via staged user-run scripts — and the gate is CLEAN now, so
the next bump (v7) starts from all-eight-zero with no deferral to absorb an accident: any new
const, enum member or struct field under `Assets/Scripts/Simulation/` fails A2-006 immediately.
The content hash is still not §C8-complete (items 7/8 + step 5 deferred): it must NOT gate a
live connection — step-4-minimal compares protocol VERSION only.

## Who holds what
One editor lease, checked with `Tools/session/lease.sh status` — never inferred from
`Library/EditorInstance.json`. No standing implementation subagent or Codex lane is active; if a
`.claude/worktrees/` checkout looks busy, it is a stale snapshot, not live work.
