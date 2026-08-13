> Measured under this preregistration; envelope bounded by B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

# Multiplayer D-3 correction-anchor recon result — row 15 CHARACTERIZED, implementation not yet eligible

**FROZEN ON WRITING.** Written 2026-08-13 from the complete counted R5 and R8
matrices under BUNDLE_PLAN §22. The bounded, trace-conditioned read characterizes the
correction echo as a usable command-space authority bridge and selects `h = 4` as the
smallest terminal-eligibility headroom. It does not reconstruct packet attempts or the
closed-loop correction stream, and it does not authorize coding a frozen correction anchor.

## 1. Provenance

| | |
|---|---|
| Governing ruling | BUNDLE_PLAN §22; original preregistration commit `5fbfad3e`; methodology clarification `93cdd40`, committed before the governed analyzer read and without changing A1–A3 |
| Analyzer | `Tools/analyze-d3-correction-anchor.py`; SHA-256 `b77ad2abed7d4c651eb914985d314dbe7de02532ab583899823bbcbc8e0afe4a`; stdlib only; 13/13 red-first/green-last self-tests passed |
| Frozen output | `Artifacts/d-3-correction-anchor-recon-r5-r8.json`; SHA-256 `243dd0c90c05d7e9917a8f673f1d47d5e6d7f296780efbf4ae15eb187e2be8df`; verdict `characterized`, exit 0 |
| R5 input | 48 counted rows; tree `8ff926147138`; executable `0a4583ba…b068a` |
| R8 input | 48 counted rows; tree `234046e80967`; executable `a69c4b6…ceb90` |
| Shared contract | preregistration SHA-256 `9e5f0d04…b401`; protocol v10; surface `c84c03cf571ad49e` |

The methodology clarification fixed two invalid inferences identified in adversarial review.
The counterfactual prefix now remains identical through the first causal correction, preserving
ingress's rebase-once tick base, and the output is named eligibility at each recorded successful
server observation—not projected admission or retry behavior. An independent audit diagnostic
read occurred while those defects were being found; it did not move the committed A1–A3 gates.

## 2. Frozen readings

| Reading | Result |
|---|---|
| A1 — usable bridge | **PASS 96/96.** Post-10 s coverage `255,560/255,560`; decoded corrections causally joined `309,956/309,956`; zero unjoined; bridge-span histogram `{0:42, 1:54}`; maximum first-base shift `0`. `accepted=true` here means decoded at the owner RPC, not necessarily applied by the depth-1 controller slot. |
| A2 — raw anchor safe but under-headed | **PASS 96/96.** At `h=0`, every row has zero future/stale eligibility at the recorded acceptance observations; p50 histogram `{0:22, 1:74}`, below the fixed +4 floor in every row. |
| A3 — complete headroom family | **PASS.** `h=0,1,2` fail 96 rows; `h=3` fails 22; `h=4…11` pass all 96; `h=12` fails all 96. The selected smallest value is `h=4`, whose row p50 range is `+4…+5` with zero future/stale eligibility. |

The analyzer scored 310,680 actually accepted sequence observations. At `h=12`, the p50 range
is `+12…+13` and 199,932 of those observations are future-ineligible, confirming that the
inclusive +12 edge is active rather than decorative.

## 3. What `characterized` means—and does not mean

The correction pair is real authority evidence: its locally echoed command stamp stays within
one tick of a stable bridge in every row, and it covers every settled estimator sample. The
selected `h=4` is therefore a measured headroom candidate, not an eyeballed constant.

After counterfactual stamps diverge, however, later correction sequences and arrival times still
come from the actual run. The replay is open-loop. Accepted records are deferred to `LateUpdate`,
rejections have no packet identifier, and four-command redundancy means the archive cannot
recover first-attempt order. Row 15 consequently makes no claim about retry churn, first-accept
timing, command shutouts, or closed-loop correction behavior.

## 4. Disposition — no frozen-anchor implementation row

An independent smoothness diagnostic over the same causal replay exposes a decisive successor
constraint. With `h=4`, a repeated correction anchor makes the paired estimator undo its own
`AdvanceOneTick`; the next echo jump then skips. The replay contains **13,736 holds + 13,552
skips = 27,288 non-unit stamp increments**. Eighty-one of 96 rows exceed the already-established
`holds + skips <= 50/row` smoothness bar; the worst row has 746. This is row 12's refuted
stamp-jitter mechanism in a new observation source.

That diagnostic does not revise the pre-registered A1–A3 verdict. It controls routing: coding
`latestEchoedSentTick + 4` directly is ineligible. The next row must first pre-register and replay
an **authority-progressing, boundary-smoothed correction anchor**, preserve the tick-base prefix,
and score both terminal eligibility and stamp smoothness before any Unity behavior change.

## 5. Standing constraints

- Cadence unification remains ineligible.
- No RTT revival, validator-window change, Simulation edit, protocol atom, or correction-wire
  change is authorized.
- Row 15 changed only Tools/docs; protocol v10 and `c84c03cf571ad49e` remain untouched.
- A successor implementation, if a smoothing recon earns one, must use a real matrix to score
  per-attempt future/stale rates, shutouts, correction bars, and attribution before it can stand.
