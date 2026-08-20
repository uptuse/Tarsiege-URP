# Posture — what is live right now

Last-Reviewed: 2026-08-19 (**v13 LIVE; playtest defect ledger burned down 35→3 open (all
feel/balance). Deploy is CREATED but PARKED: VM `tarsiege-live` TERMINATED — restarting it is an
owner action (agent classifier blocks cloud spend). Matched client zips exist at
`Artifacts/dist/fb5e172e/`. Fresh zips blocked by 56 dirty `Assets/Scripts` WIP files.**)

Hand-written and deliberately short. This is the ONLY hand-maintained volatile file in the repo:
it answers what is active, what is forbidden today, and what comes next. It states no background,
no rationale, and nothing already in `MULTIPLAYER_DESIGN.md`, `MULTIPLAYER_PLAN.md`, or `docs/adr/`.
If it starts growing sections, it has become a second handoff doc — cut it back.

**Full state, seams, defect archaeology, evidence and false-green catalog:
`docs/MULTIPLAYER_STATE_HANDOFF.md`. Read it before planning any multiplayer work.**
Branch is `claude/hud-playtest-fixes`, not `master`.

## Active lane

**Track 1 launch — deploy the live server, then the playtest.** Track 2 wave 3 (replicated health
transitions, offline-bot match-start reposition) is gated and committed: EditMode 1268/17 SAME,
PlayMode 118/7 SAME, A2 0 findings, ratchet clean (2026-08-17).

v13 is LIVE and FROZEN: history row 13, surface fingerprint `26a657a1d2156a84`, golden
`053eee32…5452bf`, E1 `d362ef83e641d6c5`. 18 network prefabs (7001–7018). The next bump is **v14**,
preregistered at `docs/proposed/V14_BUMP_PREREGISTRATION.md` — 7 atoms; the 11 owner questions were
**answered 2026-08-20** (prereg §10, decision-complete). Still **NOT open**: it lands after the
community playtest, which may still revise the atom set.

## Forbidden today

- **v13 is FROZEN.** Any new const, enum member or struct field under `Assets/Scripts/Simulation/`
  fails A2-006 immediately. The next bump needs the full ritual — adversarial review, reviewed
  staged apply script with a freshness pin, run by the user. Never edit goldens,
  `protocol-history.tsv` or any `*-baseline.tsv` directly.
- **Do not report the L2 c64 result as "64 people played."** The archived ladder pass is
  connectivity-only (29/64 spawned, 0.066% command acceptance). The verdict has since been patched
  with play-level predicates and the archived bundle is its planted red; a re-run is owed.
- **Do not re-tune the overrun ladder** — ADR-0010 decided windowed decay (600/6/150/30/300).
- **Do not add client-side projectile prediction drive-by** — unpredicted projectiles are an
  owner-accepted labelled interim; D-5 is the post-launch upgrade and rides v14.
- **Do not raise `MaxBytesPerSecond`/`BurstBytes`; do not promote `MaxHeldRepeatTicks` to a const;
  do not retune `FutureTicks=8`; do not fit another D-3b cadence mechanism** (six were refuted).
- **`duplicate_or_out_of_order` and `command_timeout` are RETIRED** — writing either is a hard error
  in `registry.py`.
- **Host mode is never evidence**, and no ceiling-probe (>64) output may be quoted as a scale result.
  Unit/host evidence must not be relabelled as a fleet record, a bandwidth receipt or a ship verdict.

## Who holds what

The primary tree is shared and dirty with the user's art/terrain WIP (`Assets/{Materials,Meshes,…}`,
`Tools/blender/**`, `Concepts/`) — untracked is NOT disposable. Commit only by explicit pathspec on
the COMMIT. Confirm current activity and take the editor lease before any Unity work. This posture
update was editor-free.
