# Posture — what is live right now

Last-Reviewed: 2026-08-06 (D-0)

Hand-written and deliberately short. This is the ONLY hand-maintained volatile file in the repo:
it answers what is active, what is forbidden today, and what comes next. It states no background,
no rationale, and nothing already in `MULTIPLAYER_DESIGN.md`, `MULTIPLAYER_PLAN.md`, or `docs/adr/`.
If it starts growing sections, it has become a second handoff doc — cut it back.

## Active lane
**D-0 LANDED; v7 IS STAGED, NOT APPENDED.** `protocol-history.tsv` ends at row 6 while the tree
is already `Version = 7`, so A2-006 reports **exactly one** finding and the other seven are ZERO
— the expected staged shape, cleared by `Tools/session/apply-v7-history.sh` (BASE_COMMIT is an
unstamped sentinel until review). Fingerprint `6690025b2c7d4058`; the goldens do NOT move at v7.
Record: `docs/proposed/phase-d-0/BUNDLE_RECORD.md`. C5 closed at v6 (`cde210d`).

**Active work is D ingress + B2/D prediction**, demo-path ordering; D-1's TRUE version is
**8 → 9** (R25 §6.2's fourth annotation — not the map table's own numbers). One Unity writer,
lease `claude-fable-multiplayer`; Fable coordinates and reviews, Opus-tier executors carry
map-driven steps. The deferred set is UNCHANGED: step 5 / full hash gating (items 7/8), the C6
analyzer, StructureShatter, and phases E/F/G stay deferred.
Branch `claude/hud-playtest-fixes`, dirty with user-owned changes; every untracked file is
deliberate. Do not switch branches.

## Forbidden today
Protocol goldens/history move only via staged user-run scripts. **v7's slot is spent and its
append is pending** — no further const, enum member or struct field under
`Assets/Scripts/Simulation/` until row 7 lands, or it rides in on v7's open A2-006 finding.
The content hash is still not §C8-complete (items 7/8 + step 5 deferred): it must NOT gate a
live connection — step-4-minimal compares protocol VERSION only.

## Who holds what
One editor lease, checked with `Tools/session/lease.sh status` — never inferred from
`Library/EditorInstance.json`. No standing implementation subagent or Codex lane is active; if a
`.claude/worktrees/` checkout looks busy, it is a stale snapshot, not live work.
