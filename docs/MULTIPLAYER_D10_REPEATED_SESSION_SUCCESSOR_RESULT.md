# Multiplayer D-10 successor result — fixed on native 10/10 evidence

**Recorded:** 2026-08-14

**Historical result:** `docs/MULTIPLAYER_D10_REPEATED_SESSION_RESULT.md` remains frozen and
byte-identical at SHA-256
`0c18c115e09849ae680694d8757169ab21fad88833b93769736935e4f3e33882`.

## Disposition

D-10 is **fixed** for the preregistered session-shell contract. K1–K6 all hold. D-11's D-10
prerequisite is satisfied. This successor result does not reopen or rewrite the historical residue
record; it records the later native measurement authorized by
`docs/proposed/phase-d-repeated-sessions/SUCCESSOR_RULING.md`.

The measured commit is `f8b1101f0e114f988b58c576e1d95aec79b74189`. GitHub Actions run
`31802640429` executed the decisive job `94778284619`, **Native Linux smoke and short soak**, on
`ubuntu-24.04`. The job passed both the packet-captured smoke and the unchanged ten-iteration,
30-second-per-iteration soak.

The temporary branch push trigger was removed in cleanup commit
`543362fe4e8e6959e78202fce411662fc898f6d2`; the draft measurement PR was closed without merge.

## Gate record

| Gate | Successor evidence | Result |
|---|---|---|
| K1 — planted discrimination | Before production repair, Unity MCP PlayMode job `d4e4ba1efc1c4389bbc2cc3da7e77305` ran the four exact tests and all four failed behaviorally because `Shutdown` published `Offline` while NGO still owned shutdown state. This was not a compile failure. | **PASS** |
| K2 — in-domain lifecycle | After the narrow repair and strengthened assertions, Unity MCP job `1dc58f7b7bc34bfda3ceb2b1a013146e` passed 4/4. It includes five real same-object host cycles, Starting and double-shutdown edges, exact transition order, baseline residue equality, truthful single terminal trace reason, recorder disable/re-enable, and scene cleanup. | **PASS** |
| K3 — Unity non-regression | Unity 6000.5.3f1 compiled with zero Console errors. Settings pin passed 1/1; retry policy passed 2/2. Full PlayMode completed 99 tests with the four D-10 tests green and the same six inherited failures. Full EditMode completed 839 tests; the capped MCP failure feed matched the inherited red-set prefix, while the D-10 settings/networking subsets were green. The clean CI Networking EditMode step also passed. | **PASS** |
| K4 — command-line evidence | Create-only artifact `Artifacts/d10-repeated-session-successor-20260814/` ran the exact four tests twice in distinct fresh Unity processes. Both runs were 4/4, Unity exit 0, PIDs `57229` and `57337`. Manifest SHA-256 is `51b6709c329c66414281fe5f3f26041ab725e6b53eb15c6a912f84d0128c32ca`. | **PASS** |
| K5 — native repetition | CI built the pinned Linux players, then native x64 smoke and soak passed. Aggregate soak summary: `requested=10`, `completed=10`, `result=passed`, `execution_mode=native`; SHA-256 `196ee3ce0d9520c8a45d4f661d2874f0984a3d2f2e7516678e087a8c472dc7b5`. Every run reported `AMD EPYC 7763 64-Core Processor`, three classifier sources in agreement, zero server overruns and zero client overruns. | **PASS** |
| K6 — invariants | Protocol v10; 414 lines; full surface SHA-256 `c84c03cf571ad49e98732bb414ad8edcd5c5b6e7a404a32b77a52edc060ee25a`; fingerprint `c84c03cf571ad49e`; golden SHA-256 `44dc8771a34bac67f18d1a7beeb5e4663227a120d122500e781d7350535671e7`. A2 remained exactly A2-003=1, A2-005=4, every other governed rule zero; the 50-case/46-assertion planted self-test passed. | **PASS** |

## Native artifact readings

- Server executable SHA-256:
  `d823adf98a2846b4ade9e027db1510cb8a4befad6773f2c64fe4fe396de65c30`.
- Client executable SHA-256:
  `78fd4776b65e70e3e0ac9e2daf7af26b8c94372247ceaf0dd4edf8b1bb4d4096`.
- Smoke summary SHA-256:
  `cd92b07952266217a02b95373f1a5acc543ab41cc50ff0a33e154eac5e33cbf9`.
- Ten soak runs all used `linux/amd64`, 30 seconds, native execution. Server tick samples ranged
  2092–2101; client tick samples ranged 1673–1707. Each server ended `client_completed`; each
  client ended `auto_quit`.
- Downloaded evidence is under `Artifacts/d10-ci-31802640429/`.

The overall workflow conclusion is red only because its independent inherited A2 lint and
reporting-only console-baseline jobs remain red. The D-10 build job and decisive native runtime job
both passed. Those inherited findings were not altered, re-baselined, or described as green.

## Non-claims

This fixes only the D-10 NGO/session shell. It does not claim complete match/world reconstruction,
D-3 behavior, D-11 parity, B2-3 separate-process simulation correctness, or shipping-duration
soak. No Simulation, wire, prefab, scene, trace schema, protocol history, golden, cadence,
prediction, correction, RTT, ingress-window, or acceptance-threshold change was made.

**Protocol atoms: 0.**
