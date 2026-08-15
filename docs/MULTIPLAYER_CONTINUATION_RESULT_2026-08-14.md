# Multiplayer continuation result — 2026-08-14

## Disposition

This continuation closes the repository-local tranche that could be completed without inventing
provider credentials, real-player evidence, native-Linux measurements, or protocol data that the
current aggregate cannot encode honestly. It is **not a shipping verdict**.

The current tree is compile-clean in Unity 6000.5.3f1 and has no new Unity test failures. The
fresh-process PlayMode discrepancy that had exposed seven additional reds is closed rather than
blessed: the final CLI ledger is 99 total / 93 passed / 6 inherited failed / 0 skipped, `SAME`.

## Landed in this continuation

- D-3b received a scope-bounded closure record. Activation remains landed; residual convergence
  debt is routed instead of hidden behind another mechanism.
- D-4 was source-censused and closed as already superseded by the C4/C5 event-key machinery; no
  protocol slot was spent.
- D-6 has bounded atomic full/delta baseline storage, recovery admission limiting, a remote
  interpolation buffer, focused tests, and an implementation-ready three-message design. The
  production protocol/RPC transaction remains blocked by the incomplete authoritative loadout
  prefix and restore preflight described in `MULTIPLAYER_D6_BASELINE_DESIGN.md`.
- D-7 has a fixed-capacity, tick-deadlined, coded late-join admission policy wired through the
  production controller hold and `NetworkPlayerOwnership` current-full-baseline truth seam. Unity
  evidence is green, including tick-zero and recovery invalidation. Full activation remains blocked
  only on D-9's unapproved v12 content-approval transaction and the native mid-course artifact.
- D-8 has a fixed-capacity generation-aware final-state → committed-effects → despawn ordering
  policy and tests. Production lifecycle wiring remains open.
- D-5 and D-9 now have exact source-census/gap records. Neither is falsely marked complete.
- E1/E2 wire registry support now covers protocol v10 movement/command/correction layouts,
  recursive message codecs, mixed A2 configuration parsing, current registry history, and
  synthetic packet generation.
- E4 has a deterministic, integer-quantized command-agent core. It emits at most one command per
  contiguous simulation tick and derives pressed edges from prior levels. Its target-build binding
  to the human command enqueue seam and frozen-B1 equivalence run remain open.
- E5 gained fail-closed build attestation and a tested 64-client fixture orchestrator contract.
  Fixture output is explicitly not scale evidence.
- E8 has a deterministic terminal-overrun policy that latches shed → refuse → abort in that order
  without skipping logical ticks. `NetworkSessionController` wiring remains open.
- F1 has a closed `feature-dod.tsv` schema, initial exact coverage for network prefab IDs
  7001–7003, and an 11-test fail-closed validator enforced by aggregate rule A2-009. The A2
  self-test covers ordinary findings, missing prefab coverage, and unreadable authority tables.
- CI path coverage, full EditMode/PlayMode ledgers, non-Unity tooling jobs, build locking, evidence
  registry hygiene, release-ledger accuracy, and generated status were repaired.
- The Player prefab now has stable policy ID 7001 and the A2 content/source classifications are
  current. Both §C9 gates are green.

## Fresh-process lifecycle defect closed

Batch mode intentionally bypasses the menu and spawns an offline avatar. Several fixtures assumed
the editor menu state, while session teardown left `GroundProbe` bound to a dead world. The fix:

1. `GroundProbe.UnbindWorldQuery(expectedWorld)` releases only its owner's query.
2. `SimulationHostBootstrap.OnDestroy` stops motors owned by the ending session before releasing
   their queries, preventing a local-update tick during handoff.
3. D3b, C4 and DemoLoop fixtures explicitly normalize batch-only scene state.
4. Transform-only PlayMode tests no longer yield `WaitForEndOfFrame`, which Unity does not evoke in
   batch mode.

The defect progressed from five rebind exceptions, to five unbound-update exceptions, to one
double-registration exception; each was fixed at its owning lifecycle seam. The final fresh CLI
ledger has no D3b, C4, or DemoLoop red.

## Verification ledger

| Gate | Result |
|---|---|
| Unity MCP compile/console | clean; zero compiler errors after final script refresh |
| Unity MCP EditMode | 895 total; all 15 newly added E4/E8 tests green; inherited failures only |
| CLI EditMode | 895 / 855 / 39 / 1; `SAME`; no new red |
| Unity MCP PlayMode | 99 / 93 / 6 / 0; inherited failures only |
| CLI PlayMode | 99 / 93 / 6 / 0; `SAME`; no new red |
| Wire | 68 passed |
| Evidence | 170 passed, 19 archive-dependent skips |
| Scale tooling | 17 passed; fixture-only, verdict `not measured` |
| Services | 242 passed, 2 skipped |
| Replay | 22 passed |
| Release | 71 passed |
| F1 validator | live 3-row table valid; 11 tests passed |
| A2 simulation boundary | all nine rules ran; zero findings (A2-008 evidence absent/skip) |
| Roslyn boundary | no regression; 19 findings below the recorded baseline |
| Server-strip ratchet | pass with 13 accepted violations |
| Server-strip zero-debt | fail with 13 live violations |

Final CLI artifacts:

- `Artifacts/testresults/EditMode-20260814-123912.xml`
- `Artifacts/logs/tests-EditMode-20260814-123912.log`
- `Artifacts/testresults/PlayMode-20260814-122701.xml`
- `Artifacts/logs/tests-PlayMode-20260814-122701.log`

## Remaining blockers — no local substitute

1. **D-6/D-9 protocol transaction.** The aggregate still lacks authoritative armour and ordered
   weapon content IDs; the content hash still omits network prefab rows, gameplay query shape, and
   the complete motor/query configuration. Shipping a baseline or approval payload before those
   facts are canonical would encode an incomplete contract.
2. **Production wiring.** D-5 projectile merge/cancel, D-6 baseline transport,
   D-8 ordering, E4 load injection, and E8 overrun actions have tested cores but are not all wired
   through the production controller/lifecycle seams. The exact E4 and E8 blockers are frozen in
   `MULTIPLAYER_E4_INTEGRATION_BLOCKER.md` and `MULTIPLAYER_E8_PRODUCTION_WIRING_BLOCKER.md`.
3. **B2-3 and scale evidence.** A native separate-process impaired envelope and 8/16/32/64 target
   build runs require a production E4 executable, native Linux hosts, clean build attestation, and
   a real capture. Fixture runs cannot satisfy this.
4. **Release artifact boundary.** The zero-debt server-strip gate remains red with 13 violations;
   no native Linux ELF closure has been checked.
5. **External authority.** Real hosting/registry reachability, identity issuance/revocation,
   signing/notarization, anti-cheat policy/integration, provider cost, and real-player/public soak
   require accounts, infrastructure, hardware, and people not present in this workspace.
6. **Existing product reds.** The six PlayMode and 39 EditMode inherited failures remain owned by
   their existing content/presentation/gameplay lanes; none was added to the expected-failure
   baseline during this continuation.

The release ledger now distinguishes landed-but-unwired E4/E8 work from absent work. It reports
63 gates: 20 ready, 42 proposed, 1 reporting; 28 blocked; 17 runnable and claim-capable. Those
counts describe gate capability, not a release pass.
