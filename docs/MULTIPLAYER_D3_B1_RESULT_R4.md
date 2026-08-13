# Multiplayer D-3 Matrix Result R4 — Row 10 (Ship-at-Mint) REFUTED; the Margin Loss Is the Stamp's, Not the Ship's

> Measured under this preregistration; envelope bounded by B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

**FROZEN ON WRITING** (preregistration §12). Numbers, not narrative. Written 2026-08-13 from
`Artifacts/d-3-prediction-matrix-r4/` — the fourth run of this preregistration, pre-declared by
FINGERPRINT_LEDGER row 10 (BUNDLE_PLAN §17). Predecessors: R1 (frozen), R2 (frozen, the standing
tree's record), R3 (frozen, row 8b's refutation).

## 1. Provenance

| | |
|---|---|
| Preregistration | `docs/MULTIPLAYER_D3_PREREGISTRATION.md`, `prereg_sha256` `9e5f0d04c1a88a367f2949827657f5722ea91a9717ae58e05f77c8078869b401` — byte-identical to R1/R2/R3's, hashed before run 1 |
| Commit | `f7ec2554bc6d` (the row-10 code landing), branch `claude/hud-playtest-fixes`, dirty: true (873) — user-owned asset/presentation WIP, recorded not laundered |
| Executable | `84d27940…5a37d2` (built 2026-08-13, **batch `PlayerBuilder.BuildMacClient`** — the exact pinned options: single sandbox scene, Player subtarget, release `BuildOptions.None`; `boot.config` carries no development markers). **R3's manage_build build-config caveat is RESOLVED for this matrix** — R4 is PlayerBuilder-pinned provenance, same as R2 |
| Protocol version | **10**, read from `SimulationProtocol.Version` in source |
| Surface fingerprint | **`c84c03cf571ad49e` (414 lines)** — measured byte-identical **before run 1 and again after analysis** (`Artifacts/d3b-surface-r4/`, `cmp` clean); zero atoms held through row 10 |
| Window | 2026-08-13T04:01:00Z → ~04:29Z |
| Harness verdict | `passed`; analyzer verdict **`measured`** (exit 0); **27/27 runs `collected`** — zero `failed`, zero `shutout`; the R2-attempt-1 boot freeze did NOT recur (0 of 9 server boots… 0 of 27 process boots) |
| Census | 3 calibration + 8 conditions × 3 repetitions × 2 clients = 48 counted client-condition samples, all present |

**What was measured:** 8b's cadence seam (mint at the controller's pull, sim tick) with row 10's
one change — the pull's mint SHIPS in the same call (`TryMintPredictedCommand` → `MintCommand` →
`ShipCommandPacket`, mint→ship latency zero **by construction**), the network tick demoted to a
gated stall fallback (`CommandShipGate`).

## 2. THE HEADLINE — the bimodal margin collapse recurs WITH zero mint→ship latency; §17's δ-phase mechanism is REFUTED

**The margin cliff came back although the ship rides the mint.** Serverskew read
(`analyze-d3-serverskew.py`, R2 vs R4, 48 R4 rows, zero unjoined):

- **21 of 48 rows oscillate** (off-mode applied-skew fraction 0.024–0.467) and every one of them
  has admission margin p50 **0 or −1**; the 27 locked rows sit at p50 **+4…+7** (off-mode ≤ 0.01).
  The boundary is the recon's exact cliff (p50 ≤ +1 ⟺ oscillation), reproduced a third time, again
  bimodal per (run × client) — a per-connection draw, present at EVERY RTT including clean-20.
- §17 ruled that 8b's margin loss was the mint→ship deferral (the per-connection clock phase
  δ ∈ [0, 1) tick between sim mint and network-tick ship). Row 10 removed that deferral entirely —
  stamp and wire departure are one event, microseconds apart — **and the margins went bimodal
  anyway. The δ-phase mechanism is refuted: the arrival-headroom loss is a property of MINTING ON
  THE SIM CLOCK ITSELF, not of when the packet leaves.** The remaining candidate is the stamp
  path: `NextCommandTick()` folds NGO's `ServerTime.Tick` observation and slews; consulted on the
  sim-accumulator's phase rather than at the network tick, its answer settles ~4–6 ticks lower in
  the losing phase draws. That is an ESTIMATOR-PHASE interaction, and it is not instrumented — no
  trace event carries the estimator's observation, lead, or slew state at mint (an instrument
  question, D-2's precedent, before any third cadence variant).
- **Storms need oscillation, third corroboration:** all 9 storm rows (attachment corrections
  777–1,097 per row) oscillate; zero storm rows are phase-locked. 12 oscillating rows do NOT
  storm — the recon's §2(c) second ingredient (client-side branch state) stands unresolved and
  unchanged.

## 3. Per-condition table

Aggregates over 6 client samples per condition. `a/r` = applied over received-accepted. `rhx` =
`rollback_history_exhausted` (zero everywhere — row 6b's fix holds through both cadence variants).
`att` = `correction_attachment_threshold` count.

| Condition | recv | a/r | soft | hard | rhx | pos/vel/att thr | soft rate /s | bias frac | hard p50 (m) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| clean-20 | 19374 | 0.251 | 1956 | **2906** | 0 | 1074/903/**2885** | 6.05 | 0.426 | 0.0042 |
| impaired-20 | 19375 | 0.091 | 1732 | 25 | 0 | 1000/757/0 | 5.36 | 0.603 | 478.4 |
| clean-50 | 19377 | 0.283 | 2674 | **2816** | 0 | 1824/875/**2791** | 8.27 | 0.361 | 0.0042 |
| impaired-50 | 19371 | 0.076 | 1445 | 25 | 0 | 709/761/0 | 4.47 | 0.642 | 478.4 |
| clean-100 | 19367 | 0.096 | 1831 | 23 | 0 | 1119/735/0 | 5.67 | 0.625 | 1061.3 |
| impaired-100 | 19374 | 0.156 | 2027 | **999** | 0 | 1320/729/**977** | 6.27 | 0.543 | 0.0042 |
| clean-150 | 19373 | 0.082 | 1560 | 23 | 0 | 860/723/0 | 4.90 | 0.637 | 1326.7 |
| impaired-150 | 19376 | 0.203 | 2036 | **1905** | 0 | 1214/844/**1883** | 6.30 | 0.425 | 0.0042 |

Receive rate 59.93/s everywhere (OQ-B1's 60 Hz delivered). Storm-condition hard p50 = **0.0042 m**
— R3's attachment boolean-disagreement signature exactly (trajectories agree, the ski-attach
boolean phase-disagrees past the 2-tick grace). Non-storm conditions' hard counts (23–25) sit
BELOW R2's 43–50 (the settlement class thins under unified minting — observed, not claimed).
`command_duplicate`/accepted drifted from R2's exact 2.998 to 3.04–3.33 — the stall-fallback
re-ships, visible and small.

## 4. Pre-registered readings (BUNDLE_PLAN §17), scored

| Reading | Pre-registered | Result |
|---|---|---|
| **S-M** (headroom preserved) | every R4 row locked: off-mode ≤ 0.01 AND `delta` p50 ≥ +3 | **FAIL** — 21/48 rows oscillate at p50 ≤ +1 (locked rows +4…+7) |
| **S-C** (soft collapse) | clean soft ≤ 2.0/s AND bias fraction < 0.3 | **FAIL** — clean rates 4.90–8.27/s; bias 0.361–0.642 (down from R2's 0.719–0.770, NOT collapsed) |
| **S-A** (no storm) | attachment ≤ 10 per condition | **FAIL** — 977–2,885 in four conditions (0 in the other four; bimodal per run × client, not RTT-structured) |
| **S-H** (scenario hards unmoved) | attribution `attributed`, unexplained 0 | **FAIL** — verdict `residue`, 8 unexplained hard (7 clean-50, 1 impaired-20), hard breach no longer scenario-driven in storm conditions |

## 5. Disposition — the pre-registered refusal, executed

§17 pre-registered: *"ANY of S-M / S-A failing, or S-C not reached, ⇒ the row does NOT claim the
budget and the code is REVERTED in the same change that lands the result doc… S-M failing
specifically refutes the δ-phase mechanism and sends the lane back to instruments… rather than to
a third cadence variant."* All four readings failed. Therefore:

1. **The row-10 code is REVERTED** in the change that lands this document (tree returns to R2's
   measured behaviour, which remains the standing record). The `D3bCommandCadenceTests` pins go
   with it (the same-call pin is a site pin on code that no longer exists — 8b's precedent).
2. **The knowledge stands:** both cadence variants are now measured — 8b (mint at sim tick, ship
   deferred to network tick) and row 10 (mint and ship as one event at the sim tick) — and BOTH
   produce the same bimodal margin collapse at the same cliff. The loss is therefore in the
   STAMP minted on the sim clock (the estimator's answer at that phase), not in departure timing.
   Any successor must first INSTRUMENT the estimator at mint (observation, lead, slew state — a
   trace event, not a protocol atom) and answer the recon's client-side branch-state question
   before proposing any third cadence variant.
3. **No threshold, budget, or tuning value moves.**
4. R3's build-config caveat is resolved for R4 (PlayerBuilder-pinned batch build): the regression
   signal reproduces under pinned provenance, so R3's caveat cannot explain R3's storm either.

## 6. What this result does NOT claim

- No claim the standing (reverted-to) tree is healthy: R2's findings stand exactly as frozen —
  ~3.9/s clean soft rate (the one-tick phantom), 43–50 scenario-driven hards per condition.
- No claim the estimator-phase candidate is CONFIRMED — it is the surviving candidate after the
  ship-latency mechanism was measured away; confirming it requires the instrument row.
- No claim about the 12 oscillating-but-quiet rows beyond their census (the second storm
  ingredient remains uninstrumented).
- Same envelope sentence as every D-3 result (§0).
