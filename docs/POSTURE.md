# Posture — what is live right now

Last-Reviewed: 2026-08-07 (D-2)

Hand-written and deliberately short. This is the ONLY hand-maintained volatile file in the repo:
it answers what is active, what is forbidden today, and what comes next. It states no background,
no rationale, and nothing already in `MULTIPLAYER_DESIGN.md`, `MULTIPLAYER_PLAN.md`, or `docs/adr/`.
If it starts growing sections, it has become a second handoff doc — cut it back.

## Active lane
**D-2 IMPLEMENTED; v9 STAGED, NOT APPENDED.** `Tools/session/apply-v9-history.sh --check` reports
`ready` and writes nothing; `BASE_COMMIT` is the unstamped sentinel. Surface
`d9a40d1cf64bea87 → 647e6a6d9e040bfd`, **393 → 397 lines, four D-2 atoms plus the version
change-in-place**. **The goldens DO NOT MOVE** — enum membership and a scalar const have no golden
representation (v3/v7 precedent), so the script writes no golden at all and asserts invariance by
`md5`. A2 is seven rules ZERO plus the single expected "version moved, vectors byte-identical"
finding. Record: `docs/proposed/phase-d-2/BUNDLE_RECORD.md`.

**READ `BUNDLE_RECORD.md` §0 BEFORE CITING D-1's TWO NUMBERS.** 456 `command_future` and 786
`command_byte_limit` are the SAME EVENT: the sim host latched fatal on `commit.victim_unresolved`
at t ≈ 48.71 s and the authoritative tick stopped (predicted vs observed bucket exhaustion agree to
0.35 ticks). **There is no clock drift in that evidence** and the byte budget was never the
constraint. Two clean control runs have zero of both.

**Next: D-3** (needs B2-2's attachment quantum) and **B2-2 itself**, which D-3 cannot start
without. D ordering unchanged: D-3 → D-4 disposition → D-6. The deferred set is UNCHANGED: step 5 /
full hash gating (items 7/8), the C6 analyzer, StructureShatter, and phases E/F/G stay deferred.
Branch `claude/hud-playtest-fixes`. Do not switch branches.

## Forbidden today
Protocol goldens/history move only via staged user-run scripts. **v9 is staged and unspent** — do
not add a const, enum member or struct field under `Assets/Scripts/Simulation/` until it is
appended, or the reviewed atom list stops matching the tree and the script voids.
**`duplicate_or_out_of_order` is RETIRED** (D-1) and **`command_timeout` is RETIRED** (D-2):
writing either again is a hard error in `registry.py`, not a warning. **Do not raise
`MaxBytesPerSecond` or `BurstBytes`** — the derivation says they were never the constraint, and a
ceiling raise without one is refused. **Do not promote `MaxHeldRepeatTicks` to a const** (Q4). The
content hash is still not §C8-complete (items 7/8 + step 5 deferred): it must NOT gate a live
connection.

**OWNER WANTED — `commit.victim_unresolved` latches the simulation host on a B1 combat kill**
(`Runtime/Presentation/CommittedEventHandlers.cs:96-102` → `CommitAdapterSystem.cs:124-128`). One
dummy dying kills the whole match's authoritative tick. It invalidated D-2's primary evidence
source and will invalidate D-3's. **Reported, not fixed** — its repair is a disposition question in
the same territory as R25 §5's phantom-kill-feed eviction mechanism.

## Who holds what
One editor lease, checked with `Tools/session/lease.sh status` — never inferred from
`Library/EditorInstance.json`. No standing implementation subagent or Codex lane is active; if a
`.claude/worktrees/` checkout looks busy, it is a stale snapshot, not live work.
