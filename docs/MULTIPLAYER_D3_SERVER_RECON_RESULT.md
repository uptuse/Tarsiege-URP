# Multiplayer D-3 Server-Half Recon Result — row 9: application-tick skew, characterized

**FROZEN on landing.** Read-only over the frozen R2 and R3 matrix artifacts; envelope bounded by
B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

**Why this row exists:** R3 (frozen, §4.4) refuted row 8b and pre-declared its successor's first
deliverable: *characterize the application-tick skew and the attach-edge phase sensitivity, from
existing traces, BEFORE any new fix is proposed.* Plan §16 pre-registered the readings; this
document is the read. **Formal verdict: `residue` (exit 1)** — S1 confirmed, S2 confirmed in the
storm direction and refuted in the quiet direction, S3 refuted as stated. Per §16 the refutations
are measurements, and they sharpen the mechanism rather than dissolve it. Nothing was re-tuned
after the numbers existed; the analyzer output stands as produced.

## 1. Provenance

- Tool: `Tools/analyze-d3-serverskew.py` (stdlib-only, self-test green — seven fixtures proving
  `characterized`/`residue`/`could-not-run` each reachable, red directions first). Full output:
  `Artifacts/d-3-prediction-matrix-r3/serverskew.json` (96 rows: 24 runs × 2 clients × 2 matrices).
- The join: `correction_received (tick, seq)` — seq is the sequence the applier ACTUALLY applied
  at that authoritative tick (the M4 seam, `NetworkPlayerOwnership.cs:1288-1310`) — against
  `command_sent (seq → stamp)`. **applied-skew(T) = T − stamp(seq applied at T)**. Zero unjoined
  events in all 96 rows. Admission margin from `command_accepted.delta` (schema 4); fills from
  `command_missing`; server attach state from `b1_authoritative_sample.attached`.
- No Unity, no lease, no rebuild, no matrix re-run, zero atoms trivially (`Tools/**` + `docs/**`).

## 2. THE HEADLINE — the margin cliff is exact, the storm needs one more ingredient

**(a) R2 is phase-locked absolutely; the due-now seam is quiescent in the standing tree.** Across
all 48 R2 rows: worst off-mode skew fraction **0.00031** (1 tick of 3,273), **zero holds**, 29
skips total, attachment corrections ≤ 2, admission margin p50 **+3…+10**. Commands arrive early,
wait in the ring, and apply at exactly their stamped tick — at every RTT including impaired-150.
The per-run skew mode (−20…−32) is the connection-time tick-space bridge, constant within a run.

**(b) In R3, thin margin ⟺ phase oscillation, exactly, 48/48 rows.** Every R3 row with admission
margin p50 ≤ +1 oscillates (17/17, off-mode 0.147–0.464); every row with p50 ≥ +3 is locked
(31/31); no row sits between. The oscillation is hold/skip beats in near-equal pairs (e.g. 405
holds / 398 skips), and the holds are server FILLS (`command_missing` `hold_last_input` ≈ hold
count in every oscillating row): the stamped command misses its tick's drain by a hair, the
applier holds last input (`SimCommandQueue.cs:377-443` retains only FUTURE commands; a due
command applies at the CURRENT tick), and next tick the newer command supersedes it — one
sequence never drives any tick, and the server's input phase jitters ±1 tick.

**(c) Oscillation is NECESSARY for the attachment storm but not SUFFICIENT.** All 14 storm rows
(attachment corrections 766–1,028) oscillate. But 3 oscillating rows have attachment corrections
**exactly 0** (clean-150-02/c1 at 0.446 off-mode, impaired-50-01/c1 at 0.426, impaired-50-02/c1
at 0.147) — with server attach exposure IDENTICAL to storm runs (attached fraction 0.227–0.254
everywhere, measured from `b1_authoritative_sample`). The distribution is bimodal — ~900 or 0,
no middle — so the second ingredient is a client-side branch state, not scenario exposure.

**(d) The storm is a regime, not per-tick blips.** In storm rows, attachment corrections land on
~20–35% of ALL ticks, at comparable conditional rates on off-phase and in-phase ticks — a
persistent predicted-vs-authoritative attach disagreement, matching R3 §2's "phase-disagrees
persistently past the 2-tick grace", not a per-deviation alignment.

## 3. Pre-registered readings, scored

| Reading | Pre-registered | Result |
|---|---|---|
| S1 (R2 baseline lock) | every R2 row: off-mode ≤ 0.01 AND att ≤ 10 | **CONFIRMED**, max 0.00031 / 2 |
| S2 storm direction | every STORM row: off-mode ≥ 0.05 | **CONFIRMED**, 14/14, min 0.162 |
| S2 quiet direction | every QUIET row: off-mode ≤ 0.01 | **REFUTED** — 3 quiet rows oscillate (up to 0.446) |
| S3 (margin) | STORM p50 ≤ 0; QUIET & R2 p50 ≥ +1 | **REFUTED as stated** — 2 storm rows at p50 +1; 5 quiet rows at p50 ≤ 0. The exact boundary is p50 ≤ +1 ⟺ oscillation (17/17 vs 0/31), which the pre-registration missed by one tick |

No GRAY rows (every R3 row is ≥ 100 or = 0 attachment corrections — the bimodality above).

## 4. Reading — what the successor fix ruling can now cite

1. **The server half is NAMED and BOUNDED.** Due-now application + hold-fills activate exactly
   when the client's stamp-arrival margin goes thin (p50 ≤ +1); with ≥ +3 of headroom the seam is
   provably quiescent at every measured RTT. The R2 tree's ~4/s soft stream therefore CANNOT be
   server skew — it is the client-side mint/predict cadence split, as §15 originally attributed.
2. **Row 8b's fix failed for a margin reason, not a cadence reason.** Mint-on-sim-tick made the
   stamp-arrival margin bimodal per run (locked rows p50 +3…+6 — R2-indistinguishable; oscillating
   rows −1…+1). A successor cadence fix must PRESERVE ARRIVAL HEADROOM (the estimator's lead vs
   the drain boundary), not merely unify clocks. Any change to the ingress schedule itself is
   §C16 surface-adjacent and needs its own ruling (R3 §4.4, restated).
3. **The named residue — the second storm ingredient.** Why do 3 oscillating rows hold attachment
   agreement while 14 storm? Same build, same scenario, same server attach exposure, same
   oscillation shape. The discriminator is client-side (candidates: the predicted branch's own
   phase relative to the server's, or the 2-tick grace window's interaction with beat length). It is
   NOT characterizable from the current traces — no client-side attach-state event exists. If a
   successor row needs it, that is an instrument question first (a trace event, not a protocol
   atom — D-2's precedent).

## 5. What this result does NOT claim

- No claim the fix shape is decided: this row proposes nothing, moves nothing, and the fix row
  waits on its own ruling citing this document.
- No claim about R3's build-config caveat (carried unresolved; this row read existing artifacts).
- No claim the 3-row storm/quiet discriminator is knowable from existing instruments (§4.3).
- Same envelope sentence as every D-3 result (§0).
