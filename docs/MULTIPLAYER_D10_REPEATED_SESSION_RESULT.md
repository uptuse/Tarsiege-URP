# Multiplayer D-10 repeated-session result — lifecycle repair refused after native soak residue

**FROZEN ON WRITING — 2026-08-14.** This is the binding result for
`docs/proposed/phase-d-repeated-sessions/BUNDLE_PLAN.md`. The in-domain NGO lifecycle repair
passed its focused and full Unity gates, but K5 failed on the first native Linux repetition with
simulation tick overruns on both peers. K1–K6 therefore do not all hold. D-10 remains
`residue`, does not unblock D-11, and the pre-registered refusal was executed without tuning.

## Provenance

| Item | Frozen reading |
|---|---|
| Preregistration | `docs/proposed/phase-d-repeated-sessions/BUNDLE_PLAN.md`; preregistration commit `5f7bf984`; source amendment committed before repair validation |
| Measured tree | `2ebd88f9e273186c4a84de149a8f56f18da2a49f`, branch `claude/hud-playtest-fixes`; the manifest honestly records `dirty=true` |
| Unity | `6000.5.3f1`; Unity MCP was the live-editor interface for compile, console, focused tests, and full suites |
| Focused command-line artifact | `Artifacts/d10-repeated-session-20260814-completion/`; manifest SHA-256 `5995629ea82ed6ef2aca42d5e27c38e1174dc6f526e99ed533eb5c1b0af4b2c0`; NUnit XML SHA-256 `447de7423c66f30cb63fce4e0a4df0e83a881c3a4a60efe4d6105897bba2680d` |
| Linux builds | Dedicated server SHA-256 `d823adf98a2846b4ade9e027db1510cb8a4befad6773f2c64fe4fe396de65c30`; client SHA-256 `78fd4776b65e70e3e0ac9e2daf7af26b8c94372247ceaf0dd4edf8b1bb4d4096`; both x86-64 ELF players built by the pinned `PlayerBuilder` methods |
| Native soak artifact | `Artifacts/d10-multiplayer-soak-20260814-completion/`; summary SHA-256 `e96cb25a3e2c108e0b8a711a6e8eaec3ed8dcfbeedf3f2a92e4f9355e7f78b97`; Docker 29.5.2 on Ubuntu 24.04.4 x86-64 under Colima |
| Surface | Protocol v10; 414 lines; fingerprint `c84c03cf571ad49e`; golden SHA-256 `44dc8771a34bac67f18d1a7beeb5e4663227a120d122500e781d7350535671e7` |

## Frozen readings

| Gate | Pre-registered requirement | Result |
|---|---|---|
| K1 — planted discrimination | A real lifecycle assertion fails for the predicted synchronous-Offline residue before repair | **PASS.** The planted five-cycle fixture failed at the causal assertion that `Shutdown` must remain `ShuttingDown` while NGO still owns transport; this was not a compile-shaped red. |
| K2 — in-domain lifecycle | Five host cycles plus both shutdown edge cases satisfy exact state order and return every listed channel to baseline | **PASS under the candidate repair.** Unity MCP focused PlayMode was 4/4. The command-line fresh-process rerun was also 4/4: five same-object host cycles, shutdown during Starting, double-shutdown idempotence, and exact recorder disposal all passed. |
| K3 — Unity non-regression | Compile clean; focused green; complete EditMode and PlayMode red sets SAME or IMPROVED | **PASS under the candidate repair.** Compile settled with zero compiler errors. Candidate PlayMode was 99 total with all four D-10 tests green and the same six inherited failures. Post-refusal PlayMode returned to **95/89/6/0** with the same six failures. Post-refusal EditMode completed **839** tests; the retained settings pin passed 1/1 and the inherited red set was unchanged. |
| K4 — command-line evidence | Exact four-test NUnit XML + manifest in a fresh Unity process | **PASS.** Unity exit 0; exact expected/found count 4/4; no missing, extra, skipped, or failed named test. |
| K5 — native repetition | Pinned Linux builds hashed; `Tools/soak-multiplayer.sh --iterations 10` completes 10/10 | **FAIL.** Both builds succeeded and were hashed, but soak run 1 failed the existing integrity gate. The server emitted 7 `tick_overrun` events (backlog 1…25, sum 81); the client emitted 10 (backlog 3…20, sum 101). The summary is `requested=10`, `completed=0`, `result=failed`. There was no retry and no threshold change. |
| K6 — invariants | Frozen protocol surface/golden; A2-003=1, A2-005=4, all other governed rules zero | **PASS.** Protocol v10, fingerprint and golden are unchanged. The dirty-tree boundary result is exactly A2-003=1 and A2-005=4, with all other governed rules zero. |

The failed run nevertheless reached a real connection and terminal evidence on both peers:
the server reached `Connected`, accepted client 1, and ended `client_completed`; the client
reached `Connected` and ended `auto_quit`. The failure is specifically the pre-existing
integrity rule that any native simulation tick overrun refuses the run, not missing tooling,
an absent build, a connect shutout, or an incomplete trace.

## Disposition — pre-registered refusal executed

D-10 is **RESIDUE** because K5 failed. The candidate production repair and everything that
required it were removed in the same closeout:

1. `NetworkSessionController` returned byte-for-byte to the pre-D-10 synchronous shutdown and
   pre-existing retry/session-field lifecycle.
2. The recorder's terminal `session_shutdown` path, owner-warning/session-diagnostic reset
   seams, direct Netcode PlayMode assembly reference, four-test fixture, fixture meta, reason-code
   row, and command-line fixture runner were removed.
3. The independent `EnterPlayModeOptionsRemainDisabled` EditMode pin remains: it proves the
   already-authored editor setting and requires no refused production behavior.
4. The CI short-soak count remains strengthened from 3 to the execution-map-required 10. This
   changes no runtime behavior or acceptance threshold; the first integrity failure still fails
   the job.

After refusal, Unity MCP compilation settled with zero compiler errors. The retained settings pin
passed, full PlayMode returned to 95 total / 89 passed / 6 inherited failed / 0 skipped, and the
protocol surface and A2 findings remained unchanged. No Simulation, wire, prefab, scene,
prediction, correction, cadence, RTT, window, trace schema, golden, or protocol-history file was
changed by the retained closeout.

## What this result does not claim

- It does not claim five repeated NGO sessions are safe in one Unity domain; the passing
  candidate evidence was refused with the candidate.
- It does not attribute the native tick overruns to the D-10 lifecycle repair. The failed traces
  establish residue at K5, not mechanism.
- It does not claim complete match/world reset, B2-3 separate-process simulation correctness,
  D-3 behavior, D-11 parity, or shipping-duration soak.
- It does not relax the zero-overrun integrity rule, shorten the 30-second sessions, silently
  rerun the failed repetition, or spend a protocol atom.

The successor must be separately ruled from this residue. D-11 remains blocked on D-10.
