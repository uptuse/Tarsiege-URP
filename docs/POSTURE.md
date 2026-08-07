# Posture — what is live right now

Last-Reviewed: 2026-08-07 (D-1)

Hand-written and deliberately short. This is the ONLY hand-maintained volatile file in the repo:
it answers what is active, what is forbidden today, and what comes next. It states no background,
no rationale, and nothing already in `MULTIPLAYER_DESIGN.md`, `MULTIPLAYER_PLAN.md`, or `docs/adr/`.
If it starts growing sections, it has become a second handoff doc — cut it back.

## Active lane
**D-1 CLOSED. PROTOCOL v8 IS FROZEN** — history row 8 at `0576a5f`, fingerprint
`d9a40d1cf64bea87`, `golden_sha256` **ec3e64fd…a137088** (it MOVED, as v8's apply script
asserted: four state-struct vectors appended and the `SubmitInputRpc` schema row **replaced in
place** — this project's first CHANGED-member bump). **A2 is all eight rules ZERO.** The command
wire exists: `PlayerCommand` 14 B, `PlayerCommandPacket` 61 B, tick-keyed drain, networked weapon
switching. Records: `docs/proposed/phase-d-1/BUNDLE_RECORD.md`, charter amendment **R26**.

**Next is D-2** (`docs/proposed/phase-d-2/` — proposals-first, review input, not a licence) **and
the B2-2 attachment-quantum modernization**, which D-3 cannot start without. **D-2 IS NO LONGER
LANE-FREE** (map §5, sixth annotation): `MissingCommandPolicy` is a Simulation-assembly enum, so
D-2 spends a slot — the proposal recommends **v9 as a single-append bundle** and flags the
alternative (its four atoms riding D-3) for the review seat. D ordering otherwise unchanged:
D-2 → D-3 (needs B2-2's number) → D-4 disposition → D-6.

One Unity writer, lease `claude-fable-multiplayer`; Fable coordinates and reviews, Opus-tier
executors carry map-driven steps. The deferred set is UNCHANGED: step 5 / full hash gating
(items 7/8), the C6 analyzer, StructureShatter, and phases E/F/G stay deferred.
Branch `claude/hud-playtest-fixes`, dirty with user-owned changes; every untracked file is
deliberate. Do not switch branches.

## Forbidden today
Protocol goldens/history move only via staged user-run scripts. **v8 is spent and appended**, so
the next const, enum member or struct field under `Assets/Scripts/Simulation/` opens v9 and needs
its own staged script — do not add one casually. `MissingCommandPolicy` in particular belongs to
**D-2** and must not be landed ahead of it. **`duplicate_or_out_of_order` is RETIRED**: writing it
again is a hard error in `registry.py`, not a warning. Two D-1 numbers are open and must not be
"fixed" by raising a constant: **456 `command_future`** (the rebase bridge has no slew — D-2's
estimator) and **786 `command_byte_limit`** (leading hypothesis is a DEFECT in the grant site, not
a low ceiling). The content hash is still not §C8-complete (items 7/8 + step 5 deferred): it must
NOT gate a live connection — step-4-minimal compares protocol VERSION only.

## Who holds what
One editor lease, checked with `Tools/session/lease.sh status` — never inferred from
`Library/EditorInstance.json`. No standing implementation subagent or Codex lane is active; if a
`.claude/worktrees/` checkout looks busy, it is a stale snapshot, not live work.
