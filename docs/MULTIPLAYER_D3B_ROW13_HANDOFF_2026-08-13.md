# Codex handoff: D-3b row 13 — finish the estimator-deadband measurement (matrix R7)

Date: 2026-08-13
Project: `/Users/koshy/Tarsiege-URP`
Unity: `6000.5.3f1`
Branch: `claude/hud-playtest-fixes` — **do not switch branches**
HEAD at handoff: `6b5c38a3` (row 13's own commit is `2960364c`, six commits back — a
different lane, `claude-terrain-grass`, landed visual work on top since; see "What moved
since row 13" below)

## Read this first

- **Check the lease before touching Unity**: `Tools/session/lease.sh status`. At handoff it
  is held by `claude-terrain-grass` (expires `1786667970`). If it's free, `lease.sh ensure
  --owner <you> --ttl <secs>` before any editor launch or batch boot — re-run `ensure`
  before *every* launch this session, not once. A sibling session can and did take this
  lease mid-session on 2026-08-13; that's what stalled this task (see below).
- The worktree is dirty (866 files at handoff) with unrelated user/lane WIP — asset,
  animation, and material work. **Do not reset, clean, stash, or broadly regenerate.**
  This is normal for this repo; only touch what your task needs.
- `docs/POSTURE.md` is the single hand-written source of truth for "what's active right
  now" — read it before doing anything else. It already carries this handoff's content in
  condensed form (§ "Active lane"); this document is the expanded version with exact
  commands.
- Read `docs/proposed/phase-d-activation/BUNDLE_PLAN.md` §20 (row 13's full ruling) and
  `docs/proposed/phase-d-activation/FINGERPRINT_LEDGER.md` row 13 before running anything —
  they carry the pre-registered readings verbatim and the pre-registered refusal.

## What D-3b is, in one paragraph

D-3b is owner-side client prediction for the momentum-shooter simulation (ski + jetpack).
The lane has been running a chain of measure → rule → implement → matrix-measure → (confirm
or refute-and-revert) cycles, each one a numbered "row" in `FINGERPRINT_LEDGER.md`, each
pre-registering its own pass/fail readings *before* the matrix runs (never post-hoc). Rows
8b and 10 both looked right and both got refuted by real matrix data; row 11 instrumented
*why*; row 12 fixed one root cause and got partially refuted; row 13 (this handoff) is the
next attempt, code-complete, evidence-incomplete.

## The causal chain, rows 9 → 13 (skip if you've read POSTURE.md's Active-lane section)

- **Row 9** (frozen): characterized a server-side application-tick skew — quiescent in the
  standing tree, live only when the client's stamp-arrival margin goes thin.
- **Row 10** (`f7ec255` landed, `6373b2c` reverted): a cadence fix (ship at mint instead of
  at the next network tick) passed every gate, then **failed** its own matrix (R4): the
  margin-collapse cliff recurred anyway. Refuted, reverted, knowledge kept.
- **Row 11** (`8ff9261` landed, `a58b647` measured): added three trace events
  (`estimator_sample`, `clock_phase_sample`, `prediction_branch_sample`) and measured the
  *standing* tree. Found **two real defects**, not a cadence problem at all:
  - **D-11a**: `NetworkPlayerOwnership.NextCommandTick` reads
    `NetworkTransport.GetCurrentRtt(LocalClientId)`, which NGO answers `0` on a client (it
    only answers RTT for the *server's* client id) — D-2's RTT-lead term has been dead code
    at runtime since it landed.
  - **D-11b**: the estimator (`ClientTickEstimator`, `Assets/Scripts/Simulation/
    SimClockSync.cs`) is permanently slew-saturated — its ±1-tick-per-call budget is spent
    entirely tracking the target's own ~1-tick-per-send advance, so a connect-time deficit
    freezes for the whole session. `AdvanceOneTick()`, built for exactly this, had no call
    site.
  - Consequence: the admission margin every prior row measured (+3…+10 ticks) is **NGO's
    lag, not a designed quantity** — an accident, and the actual carrier of rows 8b/10's
    per-connection variance.
- **Row 12** (`3c642021` landed, `a6a0000` reverted): fixed D-11b by driving
  `AdvanceOneTick()` once per mint before `EstimateSendTick`. Matrix R6 proved the
  convergence claim **true** (lead locks to exactly `+1` in 48/48 rows, margins become
  deterministic `+7…+10`, zero `command_future` rejections) — but un-deadbanded per-mint
  slewing turned NGO's `ServerTime` observation *jitter* into *stamp* jitter, which the
  server's tick-keyed drain read as ~7,400 hold/skip events and a real soft-correction-rate
  regression. Refuted on that basis, reverted.
- **Row 13** (`2960364c`, **this row**): a persistent-error deadband in front of the row-12
  paired call. Not guessed — **the ±2-tick width was measured** from R5/R6's
  `estimator_sample` streams (~39,000 mints): NGO's per-mint observation increment is only
  ever `{0, +1, +2}`, and every `0`/`+2` excursion reverts on the very next mint in *all*
  3,966 occurrences measured. So a cumulative raw-vs-fed deviation of `±2` cleanly separates
  "boundary jitter" (never exceeds `±1`) from "a real shift" (a genuine drift or step), with
  zero overlap in the measured data. Code, pins, and doc citations are landed; **the matrix
  measurement (R7) that confirms or refutes it has not run.**

## Exactly what's landed for row 13

File: `Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs`

- `NetworkPlayerOwnership.ObservationDeadband` — a pure nested struct (search for it): feeds
  a smoothed `expected = lastFed + 1` when `|observed − expected| < DeadbandTicks`, else
  passes `observed` through raw. `DeadbandTicks = 2` is a plain Networking `const`, **not**
  protocol surface.
- `NextCommandTick()` calls `_observationDeadband.Feed(observed)`, then
  `_tickEstimator.AdvanceOneTick()`, then `EstimateSendTick(fed, rtt)` — in that order. Grep
  for `_observationDeadband` to find the exact call site; it's inside `NextCommandTick`.
- **`Assets/Scripts/Simulation/SimClockSync.cs` is untouched.** `MaxSlewTicksPerUpdate` has
  not moved. D-11a (the dead RTT read) is deliberately still dead — re-enabling it is out of
  scope for this row (see BUNDLE_PLAN §19's constraint web: it would push margins past the
  `FutureTicks` acceptance window at high RTT).

Tests, both green as of the row-13 commit:

- `Assets/Tests/EditMode/Networking/D3bInstrumentTests.cs`:
  `TheObservationDeadbandSmoothsMeasuredJitterAndPassesRealShifts` (drives the exact
  measured-process shape → asserts a perfectly smooth fed stream; plants a 3-tick step and a
  monotone +2/mint drift → both must pass through within 2 mints) and
  `TheMintSiteFeedsTheDeadbandedObservationToThePairedSequence` (site pin: exactly one
  `AdvanceOneTick()` call, ordered after the deadband feed and before the estimate; asserts
  no code path feeds the raw `observed` value to `EstimateSendTick`).
- `Assets/Tests/EditMode/Simulation/ClientTickEstimatorTests.cs`:
  `ThePairedAdvanceThenEstimateSequenceConvergesADeficitTheLoneCallCannot` — a type-level pin
  that predates row 13 (landed with row 12) and deliberately was **not** removed when row 12
  reverted, because it documents a true capability of the unchanged estimator type. Still
  green, still relevant.

Docs already updated and committed: `BUNDLE_PLAN.md` §20 (the full ruling, with the measured
increment histogram and the reverting-run-length count), `FINGERPRINT_LEDGER.md` row 13,
`POSTURE.md`.

## What's NOT done — this is your job

The **measurement half**. Everything from "boot an editor" onward. In order:

1. **Get the lease.** `Tools/session/lease.sh ensure --owner <you> --ttl <secs>`. If held by
   someone else, that's not an error to route around — stop and either wait or ask the user.
2. **PlayMode validation first**, in a live editor (MCP `run_tests` → `get_test_job`, per the
   `mcp-validation` skill). Compare against the current baseline via
   `python3 Tools/testledger/reddiff.py --mode PlayMode` — expect `SAME` against **95 total /
   89 passed / 6 failed / 0 skipped** (the inherited red set; nothing here should move it).
   Also re-run EditMode the same way and expect `SAME` against **837 total / 793 passed / 43
   failed / 1 skipped** (the 43rd red beyond the historical 42 is
   `TerrainLookTests.FogProfile_IsTheAuthoredRuntimeSourceOfTruth`, already blessed in
   `expected-failures.tsv` with owner `terrain-look` — not yours to fix, just confirm it's
   still the *only* extra red).
3. **Re-check zero atoms against current HEAD**, not against `2960364c`: `RG=Tools/session/
   rg-shim.sh Tools/check-simulation-boundary.sh --print-fingerprint` must still print
   `surface_fingerprint c84c03cf571ad49e`. A different lane (`claude-terrain-grass`) landed
   an unrelated additive change in the *same file* (`NetworkPlayerOwnership.cs`, a stopgap
   team-assignment block in `OnNetworkSpawn`, commit `a8ac39a9`) since row 13 landed — it
   doesn't touch anything row 13 owns, but confirm the fingerprint yourself rather than
   trusting this note.
4. **Quit the editor, then batch-build the pinned player**:
   `TARSIEGE_LEASE_OWNER=<you> Tools/unity-batch.sh Tarsiege.EditorBuild.PlayerBuilder.BuildMacClient --gpu --timeout 3000`
   (PlayerBuilder's exact pinned options — release, single sandbox scene, `Player`
   subtarget — is what every prior D-3 matrix used for evidence; do not substitute
   `manage_build` defaults, that was R3's caveat and it's already been resolved once).
5. **Capture the surface before and after**, same pattern as every prior row:
   `mkdir -p Artifacts/d3b-surface-r7 && RG=Tools/session/rg-shim.sh
   Tools/check-simulation-boundary.sh --print-surface > Artifacts/d3b-surface-r7/surface-pre-run.txt`
   (and again as `surface-post-analysis.txt` after the matrix, then `cmp` the two files).
6. **Run the matrix**: `RG=Tools/session/rg-shim.sh Tools/d3-prediction-matrix.sh --out
   Artifacts/d-3-prediction-matrix-r7` under the same frozen preregistration
   (`docs/MULTIPLAYER_D3_PREREGISTRATION.md`, `prereg_sha256`
   `9e5f0d04c1a88a367f2949827657f5722ea91a9717ae58e05f77c8078869b401` — it must come out
   byte-identical, the harness checks this itself). Takes ~30 minutes, 27 runs.
7. **Score the pre-registered readings** (verbatim from BUNDLE_PLAN §20 — do not
   re-interpret them looser or tighter than written):
   - **G1 (converged AND quiescent)**: every (run × client) row has estimator `lead` p50
     `== +1`, AND post-10s `slew == 0` on `≥ 95%` of mints, AND `|net slew|` ≤ `1%` of mints.
     Use `python3 Tools/analyze-d3-estimator.py Artifacts/d-3-prediction-matrix-r5
     Artifacts/d-3-prediction-matrix-r7 --json <out>` (R5 is the comparator slot; the R7
     numbers are what you score) plus a direct read of `estimator_sample.slew` from the raw
     `.ndjson` traces for the slew fractions (the analyzer's own `--self-test` must pass
     first, then trust it — see `Tools/analyze-d3-estimator.py`'s self-test for the six
     planted-fixture pattern).
   - **G2 (stamp smoothness — row 12's defect must be dead)**: run
     `python3 Tools/analyze-d3-serverskew.py Artifacts/d-3-prediction-matrix-r5
     Artifacts/d-3-prediction-matrix-r7 --json <out>` — every row: `off_mode_fraction ≤ 0.01`,
     `holds + skips ≤ 50` per row, `delta_p50 ∈ [+4, +14]`, `command_future` rejections
     `≤ 0.5%` of accepted (from server traces, `command_rejected` with `reason ==
     command_future`, divided by `command_accepted` count per cid), zero shutouts (every
     condition/repetition `collected`, none `failed`).
   - **G3 (no regression)**: per-condition attachment corrections `≤ 10`; per-condition soft
     rate `≤ 6.5/s`; **grid-total soft-correction count `≤ 12,618`** (R5's measured grid
     total was `11,471`; the ×1.10 ceiling is `12,618` — this number is precomputed for you,
     don't re-derive it from a different baseline); per-condition hard snaps `≤ 60`;
     `rollback_history_exhausted` non-absorbing (not saturating every tick — compare against
     R5's per-condition counts, which sat in the teens/twenties).
8. **Write the frozen result doc** either way:
   `docs/MULTIPLAYER_D3_DEADBAND_RESULT.md` (the name is fixed by the ledger row — use it
   exactly). Follow the format of the prior five result docs
   (`MULTIPLAYER_D3_B1_RESULT{,_R2,_R3,_R4}.md`, `MULTIPLAYER_D3_ESTIMATOR_RECON_RESULT.md`,
   `MULTIPLAYER_D3_ESTIMATOR_FIX_RESULT.md`) — provenance table, headline finding, the
   readings scored in a table with pre-registered-vs-result columns, disposition, "what this
   does NOT claim."
9. **Execute the pre-registered outcome, not your own judgment call**: if all of G1/G2/G3
   hold, the row is `fixed` — leave the code exactly as landed, update `FINGERPRINT_LEDGER.md`
   row 13's Verified column and `POSTURE.md`. **If any reading fails, the refusal is
   mandatory and pre-committed**: revert the deadband + paired-call code in the *same change*
   that lands the result doc (git-show `a6a0000c` and `6373b2c` for the exact shape two prior
   refusals took — revert to the tree as of `2960364c`'s parent for the touched region, keep
   the type-level estimator pin, remove the site pin that references reverted code). Do not
   negotiate the thresholds after seeing the numbers; if a threshold reads wrong in
   hindsight, that's a finding for the *next* row, not a reason to move it in this one.

## Standing rules this task must not violate

- Never spend a protocol atom. `SimulationProtocol.Version` stays `10`; the surface
  fingerprint must stay `c84c03cf571ad49e` before and after. Anything in
  `Assets/Scripts/Simulation/**` is off-limits for this row — the whole point of the
  deadband was living entirely in Networking.
- Never touch `docs/MULTIPLAYER_D3_PREREGISTRATION.md`, any already-frozen `*_RESULT*.md`,
  `Tools/boundary/baseline.json`, `Tools/boundary/a2/golden/**`, `Tools/boundary/a2/protocol-history.tsv`,
  or `Tools/release/*-baseline.tsv`.
- Never report a test run "green" from a zero-count filter, a `clear_stuck` job, or a run
  that exited 2. Assert the total count matches the numbers in step 2 above before trusting
  anything.
- Full gate/skill references: `gate-runbook`, `mcp-validation`, `red-set-policy`,
  `artifacts-and-evidence`, `lease-and-lanes` skills — load whichever you haven't already.

## If you get blocked again on the lease

Don't spin-wait silently. Report the blocker (who holds it, when it expires) the same way
this handoff itself was produced, update `POSTURE.md`'s Active-lane paragraph with the
current blocker, and stop. A prior session already lost editor time once this same day by
launching an editor without re-checking the lease first — don't repeat that; `lease.sh
ensure` is one cheap call before every single boot, not once per session.
