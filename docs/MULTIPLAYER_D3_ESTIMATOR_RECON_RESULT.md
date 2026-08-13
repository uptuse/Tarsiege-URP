# Multiplayer D-3 Estimator Recon Result — row 11: the margin was an accident; two estimator defects named

> Measured under this preregistration; envelope bounded by B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

**FROZEN ON WRITING.** Written 2026-08-13 from `Artifacts/d-3-prediction-matrix-r5/` — the
matrix run of the row-11 instruments (BUNDLE_PLAN §18) over the STANDING tree (network-tick
minting, R2's behaviour). **Formal verdict: `residue` (exit 1)** — E1 refuted, E2 refuted as
stated (by exactly one tick of jitter), E3 confirmed everywhere. Per §18 the refutations are
measurements; what they measure is the finding of the row: **the standing tree's arrival margin
is not produced by the estimator's lead at all.**

## 1. Provenance

| | |
|---|---|
| Preregistration | `docs/MULTIPLAYER_D3_PREREGISTRATION.md`, `prereg_sha256` `9e5f0d04…69b401` — byte-identical to R1/R2/R3/R4's |
| Commit | `8ff926147138` (the row-11 instrument landing), branch `claude/hud-playtest-fixes` |
| Executable | `0a4583ba…3b068a` (batch `PlayerBuilder.BuildMacClient`, release pins — R4's provenance discipline) |
| Surface fingerprint | **`c84c03cf571ad49e` (414 lines)**, byte-identical before run 1 and after analysis (`Artifacts/d3b-surface-r5/`, `cmp` clean) — zero atoms held |
| Harness | `passed`; prediction analyzer `measured`; **27/27 collected**; instruments live in every client trace (~60/s mints, ~120/s phase samples, ~60/s branch samples) |
| Analyzer | `Tools/analyze-d3-estimator.py` (self-test green — six fixtures, red directions first; the first e3-red fixture was itself caught aliasing and rebuilt) |

## 2. THE HEADLINE — the estimator is slew-saturated with a dead RTT input; the margin is NGO's lag, not the design's lead

**(a) `rtt_ms` is ZERO at every mint of every client in every run.**
`NextCommandTick` (`NetworkPlayerOwnership.cs`) asks
`NetworkTransport.GetCurrentRtt(manager.LocalClientId)` — but on a CLIENT, NGO's transport
answers RTT only for the SERVER's client id; asking for one's own id returns 0. **D-2's entire
RTT-lead term (`ceil(rtt/2 · tickRate)`) has been dead code at runtime since it landed**: the
target is always `observed + 0 + 1`. No archived measurement caught it because no instrument
carried the estimator's inputs until this row. *(Defect D-11a.)*

**(b) The estimator is PERMANENTLY SLEW-SATURATED and cannot converge.**
`clean-100-01/client-1`, representative of all 48 rows: `slew = +1` on **3,281 of 3,282 mints**
(`slew_total == mints − 1`). The target advances ~1 tick per send (the server's own tick
advance), and `MaxSlewTicksPerUpdate = 1` per call — so the entire slew budget is consumed by
TRACKING, leaving **zero net convergence capacity**: whatever deficit exists after the connect
burst is frozen for the run. Measured: lead starts at +1 (the seed), decays through the connect
burst, then freezes at **−3** (2,644 of 3,282 mints; run-wide p50 −3 in 40 of 48 rows, −2 in
six, −4 in two). `AdvanceOneTick` — the API built to carry "time passed" between observations —
**has no call site outside tests**. *(Defect D-11b.)*

**(c) Therefore the admission margin is an ACCIDENT of NGO's lagged `ServerTime` view.** The
stamp is `observed − 3` on average, yet `command_accepted.delta` sits at **+3…+10** — the +6…+13
gap (E1's refutation, per-row) is exactly the amount by which the client's `ServerTime.Tick`
view LAGS the server's real tick (transit + snapshot buffering). The margin the D-3 lane has
been measuring, and the cliff at p50 ≤ +1 that decided rows 8b and 10, live entirely in that
third-party lag — per-connection, uncontracted, and never designed. This also gives rows 8b/10
their mechanism candidate: with zero convergence capacity, WHERE the estimate freezes is decided
by the connect-time regime; moving the mint clock re-rolled that per-connection draw, and rows
whose frozen deficit landed the margin at ≤ +1 oscillated.

## 3. Pre-registered readings, scored

| Reading | Pre-registered | Result |
|---|---|---|
| E1 (lead tracks margin) | per row, \|median(delta) − median(lead)\| ≤ 2 | **REFUTED, 48/48 rows** — gaps +6…+13; lead p50 −4…−2 vs delta p50 +3…+10. The margin is not the lead's. |
| E2 (phase constancy) | settled sim−network offset span ≤ 1 | **REFUTED AS STATED, sharpened** — span = 2 in 27 rows, ≤ 1 in 21, NEVER > 2: a per-connection constant with two-boundary jitter; the pre-registration was one tick too tight. No unbounded drift anywhere. |
| E3 (branch join) | zero-unjoined; attach disagreement ≤ 0.05 | **CONFIRMED, 48/48** — 3,174–3,185 joined ticks/row, disagreement 0.0006–0.028, best alignment consistently bridge+5 (≈ transit). The recon §4.3 instrument works, and the standing tree shows no storm (attachment corrections ≤ 4 per condition). |

## 4. Instrument load — reported, baseline NOT claimed

Soft-correction rates at RTT ≥ 50 exceed R2's envelope (clean-100 5.16/s, impaired-150 5.86/s vs
R2's 3.75–3.97/s; clean-20/50 match R2). Hard counts (32–47), rhx (10–28), a/r (0.063–0.099) are
R2-class; no storm. Per §18's pre-declaration this deviation is an INSTRUMENT-LOAD FINDING and
this row does not claim the standing-tree baseline numbers; the §2 defects are structural code
facts corroborated by per-mint trace state and stand regardless.

## 5. What the successor fix ruling can now cite

1. **Two named defects, one seam.** D-11a: the RTT probe asks for the wrong client id — the fix
   is `ServerClientId`, Networking-side, no wire change. D-11b: the estimator's slew semantics
   spend the whole budget tracking the target's own advance — restoring convergence capacity
   (slewing the OFFSET estimate−observed rather than the absolute estimate, or driving
   `AdvanceOneTick` for elapsed ticks so `EstimateSendTick` slews only ERROR) changes no const,
   no wire byte, no golden. Both are estimator-behaviour changes: **pre-declared OUT of row 11,
   requiring their own ruling** (§18's refusal).
2. **The margin must become designed before any cadence re-attempt.** Rows 8b and 10 failed
   against an accidental, uncontracted margin. After a fix row makes lead ≈ margin (E1's
   intended reading), the cadence unification can be re-ruled against a margin the client
   actually controls — and not before (§18's "no third cadence variant without both" stands
   until then).
3. **E2's sharpened constant** (span ≤ 2, no drift) supports the per-connection-draw model the
   R4 result proposed; the draw's physical carrier is now the frozen slew deficit of §2(b).

## 6. What this result does NOT claim

- No claim the standing tree misbehaves TODAY: margins +3…+10 keep the due-now seam quiescent
  (row 9's S1) — the finding is that nothing DESIGNED holds them there.
- No claim of the instrumented build's soft rates as baseline (§4).
- No fix shape is decided here; no threshold, budget, or tuning value moves.
- Same envelope sentence as every D-3 result (§0).
