# Posture — what is live right now

Last-Reviewed: 2026-08-14 (D-3b closed / D-4 skipped; D-10 fixed on native CI evidence; E4 seam landed and tested; two CI reds fixed — see "Measured 2026-08-14" below)

Hand-written and deliberately short. This is the ONLY hand-maintained volatile file in the repo:
it answers what is active, what is forbidden today, and what comes next. It states no background,
no rationale, and nothing already in `MULTIPLAYER_DESIGN.md`, `MULTIPLAYER_PLAN.md`, or `docs/adr/`.
If it starts growing sections, it has become a second handoff doc — cut it back.

## Measured 2026-08-14 — corrections to numbers stated below
Three claims in the D-3b narrative below no longer reproduce; the narrative is kept as the
historical record, and these are the current measurements.
- **Roslyn ratchet "+20" is stale.** `boundary check` reports NO regression against the
  144-finding baseline and 19 findings BELOW it. The jetpack/gun `Runtime/Movement/` files were
  reclassified presentation in `boundary.json`. Re-recording the baseline is a **deny-listed**
  blessing act, not a fix — it is not done here.
- **"A2-003 1 / A2-005 4 inherited" is stale.** All nine A2 rules run with zero findings.
  A2-005's last two findings were the retired `SpinfusorBE` manifest row, removed at `27d2a9ad`.
- **The Roslyn §C9 gate had never run in CI at all** — `.gitignore`'s blanket `*.csproj` excluded
  the hand-written analyzer project, so every run exited 2 before a rule fired. Fixed at
  `63dcfcac`. The gate now RUNS on the committed tree and reports 10 real findings there; nine
  clear with the uncommitted `boundary.json` roles and the `FirstPersonGunFineTunePanel.cs`
  deletion, and the tenth (`PlayerAvatar.cs` SIM001 2 vs 1 allowed, the free-look
  `Time.deltaTime`) is a genuine post-baseline regression owned by the camera lane.
- **A2-009 does not exist in CI.** The rule, `feature_dod_validator.py`, its test and
  `feature-dod.tsv` are all uncommitted, so the committed gate runs EIGHT rules. The continuation
  result and the `strip.localonly` ledger row both assume nine.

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
measurement stands as the evidence precondition. **D-3b IS OPEN**: plan + ledger authored
(`docs/proposed/phase-d-activation/`), frontier review returned **APPROVE WITH RULINGS**
(plan §10 — 11 rulings OQ-B1..B11 + conditions C-B1/C-B2, all folded). Eight milestones
M0–M7, ALL ZERO ATOMS (a version spend = the design is wrong, stop). Order: M0 baseline →
**M1 §C11 host-never-predicts guard with a planted red (C-B1)** → M2 client composition
(reviewed widening, OQ-B11) → M3 controller → M4 send side (60 Hz unconditional, OQ-B1) →
M5 eviction (window 32 provisional, OQ-B8) → M6 preregistered matrix (envelope UNCLAIMED
pending B2-3, OQ-B10) → M7 instrument residue (OQ-B9 site-then-schema). **M0+M1 LANDED
2026-08-09**: guard live at every registration seam (`RegisterGuarded`, fail-closed on
unbound authority), C-B1's planted red proven with discrimination, zero atoms measured.
**M2 + M3 LANDED 2026-08-09**: the first `PredictingOwner` session binds and ticks (M2, one
honest refusal en route — wedged editor, recovered); `OwnerPredictionController` is live in
composition (M3) — depth-1 latest-wins slot, restore = wholesale adoption both arms, replay
drives the motor directly (NO pipeline re-entry, no SimContext constructed — OQ-B4's stop
never fired), marker pin flipped to exactly-one-implementor, replay determinism ≤0.02 on the
22° ramp. `correction_applied`/`prediction_history_overflow` reachable from tests only;
their trace `status` stays `planned` until M4. **M4 SPLIT 2026-08-09 — the refusal seam fired, as designed.** Server half
implementation-complete in the WORKING TREE (uncommitted): `OwnerCorrectionSendSystem` at
stage 10, 60 Hz unconditional, `LastAcceptedSequence` corrected to the per-tick APPLIED
sequence (the plan's newest-accepted seam was measurably wrong — permanent rung-3 snap);
editor-free gates green; **Unity validation DEFERRED — lease held by a Codex lane**
(`codex-jetpack-throw-*`); the executor's deferred checklist expects EditMode 777 (+8),
PlayMode 83. **Activation half REFUSED → row 4b**: three unbridged tick spaces (server sim /
client command stamp / client sim) — live BindOwner today = 60 Hz hard snap, the forbidden
momentum regression. **OQ-B12 (D′) SUPERSEDED BY OQ-B12bis (plan §12)** — the premise recon FALSIFIED (c):
hold-last-input entries share stamp AND sequence (cross-check blind), and the queue's
due-now application of late commands breaks the tick identity in routine operation; the
pre-registered STOP fired as designed. **Ruled instead: pure sequence-keyed addressing,
L\* = newest entry with applied sequence ≤ Q — no wire change, no rebase; holds/fills
become honest divergence; the mirror-beat hazard dissolves under ≤.** **M4 + 4b LANDED AND VALIDATED 2026-08-09 — OWNER PREDICTION IS LIVE.** Two-process
evidence on a clean link: `correction_received` 59.9/s, `correction_applied` 0.205/s
(0.34%), exhaustion/mismatch/overflow all ZERO, zero hard snaps (four soft blends in the
63 ms connect burst, then quiescence — the ladder never left rung 0). En route: one CS0012
STOP (predicate relocated to `PredictedOwnerTransformPolicy`), one fixture rebuild (the
M3-era 0xBEEF forge is wrap-ambiguous under sequence addressing — rung-4 door now, with the
arithmetic in the fixture). Structural fact recorded: rung 3 and a replay are mutually
exclusive by construction. PROVISIONAL thresholds live in the composition root
(`SandboxSimulationSessionInstaller`) — **M6's preregistration must PIN soft-position
0.25 m as a measured decision**. **M5 LANDED 2026-08-09**: eviction wired from the replay arm (one-ledger STRUCTURAL — the
controller resolves the session's own log, no injection surface; wrap-safe widening; OQ-B7
pinned at the site; snap-arm eviction scoped out to D-6 — `Snap.RestoreTick=0` makes it a
second restore-point computation, OQ-7's named failure); tombstone retention split 16
server / 32 predicting-owner (composed off the const, selected at `BindSessionAuthority`).
**M6 LANDED AND MEASURED 2026-08-10** (`docs/MULTIPLAYER_D3_B1_RESULT.md`, FROZEN; matrix
`Artifacts/d-3-prediction-matrix/`, verdict `measured`, 27/27 collected, zero atoms pre+post):
**the exhausted-snap loop is an ABSORBING STATE** — snap-arm `_history.Reset()` + Q lag 4–8
ticks (measured) + unconditional 60 Hz ⇒ one hard snap latches server-follower mode at ~0 m
forever, EVERY condition incl. clean-20 (a/r 0.96–0.99, all `rollback_history_exhausted`);
impairment inverts it (impaired-20 a/r 0.12), corroborating; M4b's soft-only burst never
engaged the latch. **OQ-B13 RULED (plan §13,
`6d2d19d`) → ROW 6b LANDED (`a8b4e1e`) AND MEASURED DISSOLVED 2026-08-12** (matrix R2 27/27
`collected`, verdict `measured`, `MULTIPLAYER_D3_B1_RESULT_R2.md` FROZEN; attempt 1 failed on a
boot race, disclosed + preserved): clean-20 hard snaps 18,723→43, rhx 18,723→24 non-absorbing,
a/r 0.964→0.068, health condition-invariant across RTT 20→150, mismatch 0, OQ-4 never entered,
60 Hz delivered, zero atoms pre+post (`Artifacts/d3b-surface-r2/`). §6 re-read fired **D2
RE-PIN INSUFFICIENT** (n=1,908; 0.50/1.00 m counterfactuals still >2.0/s) — **0.25 m is back to
PROVISIONAL**; the ~4/s clean soft rate (velocity-majority, outside §6's ladder) and the 43–50
hard snaps/condition (p50 15.54 m constant) are reconciliation-path findings owed to a successor
pre-declared row. NEW AMBIENT FINDING: a **server-boot freeze at authoritative tick 1** (1 of 22
headless boots; D-1 frozen-authority storm signature; evidence `…-r2-attempt1/runs/clean-150-01/`,
task chip filed) plus a harness defect (failed rep writes no `run.json`, defeating DEVIATION 1's
partial analysis). **M7 LANDED 2026-08-12 — D-3b M0–M7 ALL LANDED, zero atoms across the lane.**
OQ-B9 resolved site-then-schema as ruled: the `command_accepted` emission STAGES in the transport
callback and emits at the LateUpdate drain AFTER ingress commit (`ReportAcceptedCommands`), THEN
schema 3→4 with all 15 fields REQUIRED; registry note rewritten true; registry.py 51/51. Three
pins green (field-set exactness, site pin, commit-tolerant carrier); EditMode 832/793/38/1 SAME,
PlayMode 95/91/4 SAME — the 16 new content reds BLESSED with root causes (jetpack/spinfusor/gun
passes, expiry 2026-09-30). Ambient reported not fixed: Roslyn ratchet +20 (all jetpack/gun
`Runtime/Movement/` files), A2-003 1 / A2-005 4 inherited. **RESIDUAL FINDINGS RULED AND
ATTRIBUTED 2026-08-12** (plan §14, ruling delegated by the user in chat; ledger row 8;
`MULTIPLAYER_D3_ATTRIBUTION_RESULT.md` FROZEN, verdict `attributed`): hard-snap breach is 100%
scenario-harness (connect-burst / placements / settlement 15.54 m fixed geometry; zero in-course
misprediction in 371 snaps); soft-velocity stream 72–77% locked at ONE 60 Hz tick of jet accel
(0.5417 vs threshold 0.5) — the compared states are one tick apart under thrust. Ambient: exact
4× command send redundancy (dup/accepted 2.998 all 24 runs), deliberate, doc pin owed. **ROW 8b
ATTEMPTED, MEASURED, REFUTED, REVERTED — 2026-08-12** (`MULTIPLAYER_D3_B1_RESULT_R3.md` FROZEN;
matrix `Artifacts/d-3-prediction-matrix-r3/`, verdict `measured`, 27/27): the §15-ruled fix
(mint on the sim tick, ship on the network tick — clean at the gates: zero atoms, all pins
green, EditMode/PlayMode SAME) is a **measured regression at RTT ≥ 50**: an attachment
branch-disagreement storm (868–3,708 HARD attachment snaps/condition, p50 0.0042 m —
trajectories agree, the ski-attach boolean phase-disagrees persistently past the 2-tick
grace) and clean soft rates RISING to 4.5–7.4/s. clean-20 alone improved (hard 43→23, rhx
24→0, settlement class gone). The pre-registered refusal fired: the budget is NOT claimed,
the code is REVERTED; the pins and the mechanism ruling stand as knowledge. §15's H-soft is
therefore INCOMPLETE: a second mechanism lives server-side (application-tick skew — the
queue's due-now late application + fills — plus attach-edge phase sensitivity to one-tick
input shifts). **ROW 9 LANDED AND MEASURED
2026-08-12 — the server half is CHARACTERIZED** (plan §16; `MULTIPLAYER_D3_SERVER_RECON_RESULT.md`
FROZEN; verdict `residue` exit 1, the refutations sharpening not dissolving; zero atoms trivially):
R2 is phase-locked absolutely (48/48 rows, max off-mode 0.00031, margin p50 +3…+10 — the due-now
seam is QUIESCENT in the standing tree, so R2's soft stream is the CLIENT cadence split, as §15
attributed); in R3 thin arrival margin p50 ≤ +1 ⟺ phase oscillation EXACTLY (17/17 vs 0/31, zero
overlap — 8b failed for a MARGIN reason, its per-run margins went bimodal); oscillation =
hold(fill)/skip beats; storms need oscillation (14/14) but 3 oscillating rows storm ZERO with
identical attach exposure — the second ingredient is client-side branch state, not instrumentable
from current traces (an instrument question first, if a successor needs it). **ROW 10 RULED, LANDED, MEASURED, REFUTED, REVERTED — 2026-08-12/13**
(plan §17; `MULTIPLAYER_D3_B1_RESULT_R4.md` FROZEN; matrix `Artifacts/d-3-prediction-matrix-r4/`
27/27 `measured`, PlayerBuilder-pinned build — R3's config caveat RESOLVED; zero atoms held):
ship-at-mint (mint→ship latency zero by construction) still produced the bimodal margin collapse —
21/48 rows oscillate at p50 ≤ +1, locked rows +4…+7, storms 977–2,885 att in four conditions incl.
clean-20 (NOT RTT-structured; all 9 storm rows oscillate — necessity's third corroboration; 12
oscillating rows quiet). **§17's δ-phase mechanism is REFUTED: the headroom loss is the STAMP
minted on the sim clock (estimator-phase interaction), not departure timing.** All four readings
(S-M/S-C/S-A/S-H) failed; the pre-registered refusal executed — budget not claimed, code + pins
reverted (tree = R2's measured behaviour, still the standing record). rhx 0 everywhere (6b holds
under both cadence variants); non-storm hards 23–25 < R2's 43–50 (observed, not claimed);
dup/accepted drifted 2.998 → 3.04–3.33 under the stall fallback (recorded). **ROW 11 LANDED AND
MEASURED 2026-08-13** (plan §18; instruments `8ff9261`; matrix R5 27/27; result
`MULTIPLAYER_D3_ESTIMATOR_RECON_RESULT.md` FROZEN, verdict `residue`; zero atoms held): three
trace events (estimator/clock-phase/branch) landed with pins; **TWO ESTIMATOR DEFECTS NAMED —
D-11a: `GetCurrentRtt(LocalClientId)` reads 0 on clients, D-2's RTT-lead term is runtime dead
code; D-11b: permanent slew saturation (slew +1 on 3,281/3,282 mints, `AdvanceOneTick` never
called) — zero convergence capacity, the connect-time deficit freezes (lead p50 −3), and the
+3…+10 admission margin is entirely NGO's lagged ServerTime view: an ACCIDENT, the physical
carrier of rows 8b/10's per-connection draw.** E3 branch instrument confirmed 48/48 (no storm,
standing tree). Instrument-load finding: soft rates at RTT ≥ 50 above R2's envelope — baseline
not claimed. **ROW 12 RULED, LANDED, MEASURED, REFUTED, REVERTED — 2026-08-13** (plan §19;
`MULTIPLAYER_D3_ESTIMATOR_FIX_RESULT.md` FROZEN; matrix R6 27/27 `12d3db13…`; zero atoms held):
the paired `AdvanceOneTick` call CONVERGES exactly (lead +1 in 48/48, margins deterministic
+7…+10 — the 8b/10 dice eliminated — zero future-churn) but un-deadbanded per-mint slewing turns
observation jitter into STAMP jitter (7.4k hold-fills + skips grid-wide with arrival still early
everywhere; soft rates 5.3–6.9/s vs R5's 3.6–5.9) — F1/F2/F3 fail as stated, refusal executed,
call-site line reverted (D-11a stays dark; D-11b stands as a defect; no attach storm at fat
margins — necessity corroborated a 4th time). **ROW 13 RULED + CODE LANDED 2026-08-13** (plan
§20): the deadband's ±2 width was MEASURED before chosen (R5/R6 estimator_sample, ~39k mints:
increments only {0,+1,+2}, same-sign deviation runs length exactly 1 in 3,966/3,966 — zero
overlap between jitter and real shifts at ±2 cumulative). `ObservationDeadband` (pure struct,
Networking) feeds the paired `AdvanceOneTick`+`EstimateSendTick(fed)`; three pins green incl.
the measured-process fixture + planted step/drift; EditMode 837/793/43/1 reddiff SAME (the +1
red is the TERRAIN-LOOK lane's own: untracked TerrainLookTests + code-default 2400 vs forged
asset 1400 — blessed with root cause, owner terrain-look); zero atoms (fingerprint editor-free).
**ROW 13 MEASURED, REFUTED, AND REVERTED 2026-08-13** (`MULTIPLAYER_D3_DEADBAND_RESULT.md`
FROZEN; R7 27/27 collected; zero atoms held): the deadband made stamps quiescent but could lock
the connection's seeded offset indefinitely — lead p50 +1 only 14/48 rows (+2 in 30, 0 in 4).
G2 future admission failed in 11 rows (14,614 `command_future`, worst 100.15% of accepted),
while quiet server-skew readings and zero shutouts showed packet-history redundancy masking the
wrong smooth offset. G3 grid soft total 13,300 > 12,618. The §20 refusal executed: filter + paired
call + site/unit pins reverted; the type-level estimator capability pin stays. **SUCCESSOR
CONSTRAINT:** establish an absolute authority reference without turning one-tick observation
noise into stamp noise; another self-anchored fed stream is forbidden by R7. **ROW 14 RULED +
CODE LANDED 2026-08-13** (plan §21; `0c585656`, R8 next): raw `observed` is a HARD CEILING every mint — any fed-ahead
state is removed immediately, measured 0/+2 boundary phase is smoothed only on the safe-side
lag, and a >=2 forward step passes to the estimator's bounded slew. R7 mechanism replay is
discrimination only (lead-p50 `{+1:43, 0:5}`, zero-slew min 0.99778, <=11 non-unit increments
per row); R8 alone decides H1/H2/H3, including explicit future AND stale admission gates and
the unchanged 12,618 grid-soft ceiling. Pins + independent 15-fixture analyzer are green;
PlayMode 95/89/6/0 SAME, EditMode 837/793/43/1 SAME, editor gates green, surface
v10/`c84c03cf571ad49e`. **ROW 14 MEASURED, REFUTED, AND REVERTED 2026-08-13**
(`MULTIPLAYER_D3_OBSERVATION_CEILING_RESULT.md` FROZEN; R8 27/27): H1 passes fully
(`{+1:47,0:1}`, quiescence min 0.99852) and H3 passes (att 0, grid soft 12,426, hard 44–51,
RHX non-absorbing), but H2 future admission fails 9 rows — 12,337 future rejections, worst
62.04%; 12,289 rejected stamps carry instantaneous lead +1. NGO's observed tick is not an
absolute server reference. Refusal executed: ceiling + paired call + row-14 pins removed.
**CADENCE REMAINS INELIGIBLE. SUCCESSOR CONSTRAINT:** characterize an authority-carried tick
(correction stream) and its arrival-age/margin budget, or route to the separately reviewed
RTT/window contract; no third NGO-observation filter and no R8 threshold fit. Zero atoms held.
**ROW 15 CHARACTERIZED 2026-08-13** (plan §22; frozen result): the causal correction-to-sent
bridge is complete and stable in 96/96 R5+R8 rows (309,956/309,956 joins, span ≤1, base shift
0); bounded eligibility selects smallest headroom `h=4` from the complete 0…12 family. The
replay is trace-conditioned/open-loop and makes no attempt/churn claim. **DIRECT IMPLEMENTATION
IS INELIGIBLE:** independent smoothness scoring at h4 finds 27,288 non-unit stamp increments,
with 81/96 rows above the standing ≤50 bar — the repeated frozen anchor recreates row12's
refuted hold/skip jitter. Next: pre-register an authority-progressing, boundary-smoothed anchor
recon before code. Runtime, traces, wire, Simulation, cadence, RTT, and windows remain untouched.
**ROW 16 RULED 2026-08-13** (plan §23, recon next): fixed h4; ack-age each correction from
the acknowledged command's mint ordinal, then phase-lock the projected authority stream with a
fixed ±1 correction outside row15's measured one-tick bridge span. Frozen-anchor and raw-aged
controls must discriminate; all 96 rows must retain margin/window eligibility and <=50 non-unit
stamp increments, with >=90% reduction from frozen. Tools/docs only; no runtime implication.
**ROW 16 MEASURED RESIDUE 2026-08-13** (frozen result): P1/P2 pass—complete bridge and smooth
stamps (605 non-unit, max 9/row)—but P3 fails 68/96 with terminal p50 +9…+16 and 357,073
future-window observations. Mint-origin ordinal aging preserves the client's wrong absolute
phase. No implementation. The separately explored receipt-aged h6/deadband candidate is
training evidence only and requires exact preregistration plus a fresh full matrix and refusal.
**ROW 17 RULED 2026-08-13** (plan §24): exact trained receipt-aged candidate—128-entry sent-stamp
ring, next-mint correction activation, receipt age, row13 width-2 boundary filter, paired h6—may
land only as an experiment. R5/R8 are training, never validation. Fresh PlayerBuilder R9 must
pass admitted/smooth stamps, H3, attribution, surface and tests; any failure reverts row17 alone
without tuning. The clean <=2.0/s + bias<.3 target remains on the later cadence re-attempt.
**ROW 17 MEASURED, REFUTED, AND REVERTED 2026-08-14**
(`MULTIPLAYER_D3_RECEIPT_AUTHORITY_RESULT.md` FROZEN; R9 27/27; Player SHA `663d9445…eccd`):
J1 fails one of 48 rows on the absolute off-mode bar (`0.01004394 > 0.01`) although
holds+skips max 49, delta p50 +6…+8, future/stale zero, and shutouts zero. J2 passes fully
(att 0, soft grid 10,966, hard max 57, RHX non-absorbing). J3 independently fails:
attribution is `residue` with 15 unexplained hard corrections. The §24 refusal executed with
no retune: projector, h6 wiring/lifecycle, and all 13 pins removed; `NetworkPlayerOwnership.cs`
is byte-identical to pre-row17 row 11. Post-refusal compile/console clean; surviving focused
set 17/17; EditMode 838 with the inherited red set unchanged; live PlayMode 95/89/6/0 SAME;
surface v10 / `c84c03cf571ad49e` / golden `44dc…` byte-identical. **Cadence remains
ineligible.** Clean <=2.0/s and bias<.3 remain outstanding. Next action is a new reviewed
ruling that explains the off-mode and unexplained-hard residue without fitting R9; do not code
row 18 by implication.
**ROW 18 RULED 2026-08-14** (plan §25; governed analyzer next): freeze the R9 manifest/J1/J2/J3
hashes, reproduce the sole J1 failure's exact 32 holds + 17 skips, and causally census all 15 J3
unexplained hard events using trace identities rather than time proximity. Tools/docs only. R9 is
characterization/training, never validation. A zero-unresolved, parameter-free mechanism family
may earn a separately ruled experiment and fresh R10; residue stops D-3b fitting and routes the
remaining clock/window contract to a separately reviewed successor. No gate or h6/width2 value
moves, and no Row 18 outcome makes D-3 behavior green.
**ROW 18 MEASURED RESIDUE 2026-08-14**
(`MULTIPLAYER_D3_R9_RESIDUE_RECON_RESULT.md` FROZEN; analyzer `b9ec12da…`; JSON `7dc50d5b…`):
integrity passes and the J1 failure reproduces exactly (3,186 joins, 32 holds, 17 skips,
`0.01004394` off-mode, +2/-2 boundaries 16/16), but 16 non-unit intervals remain causally
unresolved. All 15 J3 hard events join; 10 position hards are exact stamp transitions and five
velocity hards remain unresolved. Branch evidence is correctly unsupported because R9 lacks the
Q-to-local-L* mapping; exact server fills at the hard ticks are zero. Verdict `residue`: stop R9
mechanism fitting. No code or threshold change follows.
Resume from the CHARTER (R25–R27bis) + frozen row 18 result. Next: author the explicit
scope-bounded D-3b closure/route ruling; do not implement another D-3b mechanism.
**ROW 19 RULED 2026-08-14** (plan §26; source census/result next): D-3b may close only as
`activation landed, absorbing failure fixed, residual routed`. The RTT/window/absolute-margin,
five velocity hards, clean soft/bias gate and B2-3 envelope remain unresolved and route to a
separately reviewed D-3 successor capable of owning atoms. No more D-3b implementation rows.
After closure, D-4 scope review is next; D-10 continues lane-free in parallel. Executors: Opus;
reviews: frontier seat. Branch `claude/hud-playtest-fixes`. Do not switch branches.
**ROW 19 CLOSED / D-4 DISPOSED 2026-08-14**
(`MULTIPLAYER_D3B_CLOSURE_RESULT_2026-08-14.md`, `MULTIPLAYER_D4_SCOPE_RESULT.md`): D-3b
is closed only as `activation landed, absorbing failure fixed, residual routed`; no residual
behavior gate was promoted. D-4 is **SKIPPED with its reserved slot unspent** because C4/C5
already shipped event-key schema v2, the stream discriminator, global ordinal allocation,
bounded dedup/trim/reset, and commit-adapter wiring. Protocol remains v10. The protocol lane
moves to D-6; D-5 and D-8 consume the existing C4 machinery rather than creating a second ledger.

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
Instrument debts CORRECTED 2026-08-09 — three of four were STALE, discharged at `056c0af`
(ancestor of the D-3a seed): `commit_tolerated` EMITS (`NetworkTraceRecorder.cs:272`);
`command_accepted` emits 14 fields again; client-1 was diagnosed to `Wall_7` at 9.93 m, NOT a
death-latch (stopped at the two-attempt tripwire). Both former debts are now discharged: the
`impaired-150` shutout DID NOT RECUR in the M6 matrix, and OQ-B9's registry-note contradiction
died at M7 (site fixed first, then schema 4 with every field required).

## Who holds what
One editor lease, checked with `Tools/session/lease.sh status` — never inferred from
`Library/EditorInstance.json`. No standing implementation subagent or Codex lane is active; if a
`.claude/worktrees/` checkout looks busy, it is a stale snapshot, not live work.
