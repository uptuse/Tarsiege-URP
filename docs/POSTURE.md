# Posture — what is live right now

Last-Reviewed: 2026-08-07 (D-3 M1–M3)

Hand-written and deliberately short. This is the ONLY hand-maintained volatile file in the repo:
it answers what is active, what is forbidden today, and what comes next. It states no background,
no rationale, and nothing already in `MULTIPLAYER_DESIGN.md`, `MULTIPLAYER_PLAN.md`, or `docs/adr/`.
If it starts growing sections, it has become a second handoff doc — cut it back.

## Active lane
**D-3 IN FLIGHT — milestones M1–M3 LANDED AND MEASURED** (ledger:
`docs/proposed/phase-d-prediction/FINGERPRINT_LEDGER.md`). v9 is FROZEN (row 9, `d894a5c`);
D-2.5 fixed the victim latch; B2-2 returned `primary_supported` with QUANTUM ZERO (the
attachment mitigation is skipped by measurement — board constraint DISCHARGED). The D-3 bundle
runs under its declared deferral: surface now `0b9cc29343fbc932` (408 lines) after M3's 11
pre-declared atoms; A2-006 red in the expected deferral shape until M6 stages v10.
NEXT: **M4** (F17 pair + R27 §2(c) ordering + frontier self-confirmation + vehicle-lifecycle
respawn, ONE unit, zero atoms, highest risk — refuse-honestly→D-8 is a designed outcome), then
M5 (OwnerCorrection + message id 5, the golden-moving milestone), MH (divergence harness,
before any evidence claim), M6 (staged v10 → delegated keystroke). Resume from the CHARTER
(R25–R27bis) + the D-3 BUNDLE_PLAN + the ledger. Executors: Opus; reviews: frontier seat.
Branch `claude/hud-playtest-fixes`. Do not switch branches.

## Forbidden today
Protocol goldens/history move only via staged user-run scripts. **v9 is FROZEN (row 9,
`d894a5c`); the gate is all-eight-zero with nothing staged** — the next bump (v10, D-3's) starts
from clean, so any new const/enum/struct-field under `Assets/Scripts/Simulation/` fails A2-006
immediately. **`duplicate_or_out_of_order` is RETIRED** (D-1) and **`command_timeout` is RETIRED**
(D-2): writing either again is a hard error in `registry.py`. **Do not raise `MaxBytesPerSecond`
or `BurstBytes`** — the frozen-clock derivation says they were never the constraint. **Do not
promote `MaxHeldRepeatTicks` to a const** (Q4). **Do not retune `FutureTicks=8` outside D-3** —
P3's uncensored tail refuted it under ≥100 ms impairment; the retune belongs to D-3 with that
data. The content hash is still not §C8-complete (items 7/8 + step 5): it must NOT gate a live
connection. The B1 dirty-log gate and the integrity predicate are NOT to be loosened.

**`commit.victim_unresolved` is FIXED (D-2.5, R27/R27bis, `71cdbd8`)**: tombstone tolerance
governs all removal paths today; the dormant §2(c) ordering lands with D-3's F17 pair. B1 matrix
is VALID again (validator repair + injective hit attribution, `07c905c`); P3 delivered.
Instrument debts owed to D-3's evidence: `commit_tolerated` never emitted from `Assets/**`;
`command_accepted` lost 8 fields in D-1 (input-latency evidence gone); stationary client-1 lands
0/48 (suspect: death-latch before `BindTargets`). `impaired-150` is a reproducible client
shutout — D-3's first target.

## Who holds what
One editor lease, checked with `Tools/session/lease.sh status` — never inferred from
`Library/EditorInstance.json`. No standing implementation subagent or Codex lane is active; if a
`.claude/worktrees/` checkout looks busy, it is a stale snapshot, not live work.
