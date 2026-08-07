# Posture — what is live right now

Last-Reviewed: 2026-08-07 (D-1)

Hand-written and deliberately short. This is the ONLY hand-maintained volatile file in the repo:
it answers what is active, what is forbidden today, and what comes next. It states no background,
no rationale, and nothing already in `MULTIPLAYER_DESIGN.md`, `MULTIPLAYER_PLAN.md`, or `docs/adr/`.
If it starts growing sections, it has become a second handoff doc — cut it back.

## Active lane
**D-1 LANDED; v8 IS STAGED, NOT APPENDED.** `protocol-history.tsv` ends at row 7 while the tree is
already `Version = 8`, so A2-006 reports **exactly four** findings and the other seven rules are
ZERO — the expected staged shape (2 × "governed struct with no golden vector row" for
`PlayerCommand`/`PlayerCommandPacket`, 1 × "SubmitInputRpc … the message changed shape", 1 ×
"the surface changed and the version moved to 8"). Cleared by
`Tools/session/apply-v8-history.sh` (BASE_COMMIT is an unstamped sentinel until review).
Fingerprint `6690025b2c7d4058 → d9a40d1cf64bea87`; **the goldens DO move at v8** — four vectors
appended and the `SubmitInputRpc` schema row **replaced in place**, this project's first
CHANGED-member bump. Records: `docs/proposed/phase-d-1/BUNDLE_RECORD.md`, charter amendment **R26**
in `docs/proposed/phase-d-pre/CHARTER.md`. D-0 closed at v7 (`481cdfd`).

**Active work is D ingress + B2/D prediction**, demo-path ordering. **D-1's version was 7 → 8**
(map §5's FIFTH annotation — not the fourth's withdrawn 8 → 9, and not the table's own numbers).
**D-2 is NO LONGER LANE-FREE** — map §5's SIXTH annotation: `MissingCommandPolicy` stayed out of
D-1 deliberately and is a Simulation-assembly enum, so D-2 spends a slot. One Unity writer, lease
`claude-fable-multiplayer`; Fable coordinates and reviews, Opus-tier executors carry map-driven
steps. The deferred set is UNCHANGED: step 5 / full hash gating (items 7/8), the C6 analyzer,
StructureShatter, and phases E/F/G stay deferred.
Branch `claude/hud-playtest-fixes`, dirty with user-owned changes; every untracked file is
deliberate. Do not switch branches.

## Forbidden today
Protocol goldens/history move only via staged user-run scripts. **v8's slot is spent and its
append is pending** — no further const, enum member or struct field under
`Assets/Scripts/Simulation/` until row 8 lands, or it rides in on v8's open A2-006 findings.
`MissingCommandPolicy` in particular must NOT be added ahead of D-2 — the v8 apply script voids
if it reaches the surface. `duplicate_or_out_of_order` is **RETIRED**: writing it again is a hard
error in `registry.py`, not a warning. The content hash is still not §C8-complete (items 7/8 +
step 5 deferred): it must NOT gate a live connection — step-4-minimal compares protocol VERSION
only.

## Who holds what
One editor lease, checked with `Tools/session/lease.sh status` — never inferred from
`Library/EditorInstance.json`. No standing implementation subagent or Codex lane is active; if a
`.claude/worktrees/` checkout looks busy, it is a stale snapshot, not live work.
