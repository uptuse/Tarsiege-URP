# Posture — what is live right now

Last-Reviewed: 2026-08-08 (D-3 M1–M5 + MH)

Hand-written and deliberately short. This is the ONLY hand-maintained volatile file in the repo:
it answers what is active, what is forbidden today, and what comes next. It states no background,
no rationale, and nothing already in `MULTIPLAYER_DESIGN.md`, `MULTIPLAYER_PLAN.md`, or `docs/adr/`.
If it starts growing sections, it has become a second handoff doc — cut it back.

## Active lane
**D-3 IN FLIGHT — milestones M1–M5 LANDED AND MEASURED** (ledger:
`docs/proposed/phase-d-prediction/FINGERPRINT_LEDGER.md`). v9 is FROZEN (row 9, `d894a5c`);
B2-2 discharged the attachment mitigation (quantum ZERO). Surface now **`18c84e9edc19dcb7`
(414 lines)** after M5's 6 pre-declared atoms (OwnerCorrection + codec + message id 5,
Reliable, max 192). M4 landed the F17 pair + §2(c) ordering + frontier self-confirmation +
the vehicle registration door at zero atoms. **A2-006 red with exactly 3 findings, all M6's
to clear** (Version 9 unbumped; two golden rows unappended — the gate prints the exact rows,
schema `95faff30eb71c74f`); A2-007 CLEAN. Candidate goldens staged in
`Artifacts/protocol-goldens/` (12 rows); `D3CorrectionGoldenVectorTests` self-ignores until
M6 appends. **D-3a is CLOSED.** M6 BLESSED 2026-08-09 — the user delegated the keystroke explicitly in
chat; `apply-v10-history.sh` exited `frozen`. **v10 IS LIVE**: surface `c84c03cf571ad49e`
(414 lines), golden `44dc8771…5671e7`, history row 10, A2-006 ZERO with all six governed
rules zero (A2-003/005 unchanged, inherited user-WIP). `D3CorrectionGoldenVectorTests` 5/5
live green; EditMode 749/718/30/1, red set the same inherited 30. MH's zero-divergence
measurement stands as the evidence precondition. NEXT: **open D-3b (activation)** —
proposals-first per charter §2: bundle plan + ledger seeded, frontier review, THEN executors.
Contents per BUNDLE_PLAN §7.1: `OwnerPredictionController` + §C3 stage hook + the
preregistered live matrix (manifest first, output dir empty, hashes before run 1); **its
FIRST test is the §C11 host-never-predicts guard, before anything else compiles against the
controller.** Instrument debts owed to its evidence: `commit_tolerated` never emitted from
`Assets/**`; `command_accepted` lost 8 fields in D-1; stationary client-1 lands 0/48;
`impaired-150` is the first target.
Resume from the CHARTER (R25–R27bis) + BUNDLE_PLAN + ledger. Executors: Opus; reviews:
frontier seat. Branch `claude/hud-playtest-fixes`. Do not switch branches.

## Forbidden today
Protocol goldens/history move only via staged user-run scripts. **v10 is FROZEN (row 10,
blessed 2026-08-09); the gate is six-governed-rules-zero with nothing staged** (A2-003/005
inherited user-WIP, required unchanged) — the next bump starts from clean, so any new
const/enum/struct-field under `Assets/Scripts/Simulation/` fails A2-006 immediately. D-3b is
activation and pre-declares ZERO atoms: a version spend appearing in it means the design is
wrong — stop. **`duplicate_or_out_of_order` is RETIRED** (D-1) and **`command_timeout` is RETIRED**
(D-2): writing either again is a hard error in `registry.py`. **Do not raise `MaxBytesPerSecond`
or `BurstBytes`** — the frozen-clock derivation says they were never the constraint. **Do not
promote `MaxHeldRepeatTicks` to a const** (Q4). **Do not retune `FutureTicks=8` outside D-3** —
P3's uncensored tail refuted it under ≥100 ms impairment; the retune belongs to D-3 with that
data. The content hash is still not §C8-complete (items 7/8 + step 5): it must NOT gate a live
connection. The B1 dirty-log gate and the integrity predicate are NOT to be loosened.

**`commit.victim_unresolved` is FIXED (D-2.5, R27/R27bis, `71cdbd8`)**: tombstone tolerance
governs ungoverned removal paths; **§2(c) is LIVE as of M4** — governed removal is deferred,
drain-then-execute, pinned by a schedule test; frontier-0-is-unusable STAYS. B1 matrix
is VALID again (validator repair + injective hit attribution, `07c905c`); P3 delivered.
Instrument debts owed to D-3's evidence: `commit_tolerated` never emitted from `Assets/**`;
`command_accepted` lost 8 fields in D-1 (input-latency evidence gone); stationary client-1 lands
0/48 (suspect: death-latch before `BindTargets`). `impaired-150` is a reproducible client
shutout — D-3's first target.

## Who holds what
One editor lease, checked with `Tools/session/lease.sh status` — never inferred from
`Library/EditorInstance.json`. No standing implementation subagent or Codex lane is active; if a
`.claude/worktrees/` checkout looks busy, it is a stale snapshot, not live work.
