# Multiplayer B1 — Independent Opus Audit

**Audit date:** 2026-08-01  
**Scope:** Phase B1 implementation and evidence design before counted collection  
**Mode:** read-only Claude Opus review; Codex owns disposition and verification

No counted B1 result existed when this audit was performed. Debug runs are excluded by the
preregistration, so measurement definitions and instrumentation could still be corrected without
post-hoc threshold selection.

## Blocking findings and disposition

| Finding | Disposition |
|---|---|
| Network players had no guaranteed combat loadout, producing zero shots | Fixed: server applies and verifies the fixed loadout/weapon; missing content fails the run |
| Trace acquisition depended on component `Awake` order | Fixed: the coordinator reacquires and configures the recorder after listening starts |
| NGO client IDs were incorrectly used as scenario lane IDs | Fixed: the declared client index is validated, transmitted, and recorded |
| Client samples read speed/attachment from a disabled motor | Fixed: client samples are observation-only; speed, velocity, attachment, position, tick, and sequence come from the 60 Hz authoritative server sampler |
| No fixed-rate authoritative sampler existed | Fixed: B1 samples on the NGO authoritative network tick |
| Gameplay/network command rate was 30 Hz despite the 60 Hz design contract | Fixed: NGO tick and command emission are pinned to 60 Hz; motor integration remains two 120 Hz substeps |
| Server render interpolation remained enabled in a non-`UNITY_SERVER` Mac server process | Fixed: every runtime server disables motor render interpolation |
| Stale input could remain held indefinitely | Fixed: server neutralizes commands after 250 ms without a newer accepted command and records `command_timeout` |
| Command rejection reasons were silent | Fixed: sender, order, finite-value, range, and scenario-metadata failures emit typed rejection evidence |
| Hit confirmation used the latest command rather than the command present at a real shot | Fixed for B1 hitscan evidence: damage is queued until `WeaponController.Fired`, then the actual server firing sequence is recorded and confirmed |
| Per-frame scene-wide player/target scans | Fixed: server player/target discovery is throttled and cached; authoritative sampling iterates the cache |
| Setup fallbacks hid missing terrain, target, motor, loadout, or weapon | Fixed: setup is fail-closed with `b1_setup_failed` and nonzero process exit |
| Clients began independent tapes after their local spawn | Fixed: the server releases a two-client barrier with one shared server-time epoch |
| Server could exit success after an incomplete disconnect | Fixed: B1 configures an expected count of two distinct clients and requires both to reach Complete |
| Matrix harness was fail-open and referenced a missing analyzer | Fixed: shell execution, process status, trace validation, analyzer invocation, and manifest finalization are fail-closed |
| Several preregistered metrics were not computable | Fixed before counted data: a three-run zero-delay calibration freezes the trajectory reference; Phase-D correction claims were removed; scheduled windows, actual fired rounds, hits, confirmations, and authoritative discontinuities are explicit |

## Findings retained as measured outcomes

- Server tick overruns are never filtered or rewritten. A counted condition with any overrun fails.
- Unpredicted interaction thresholds may fail at higher RTT. That is a legitimate B1 result and
  keeps prediction/reconciliation in Phase D; it is not an instrumentation defect.
- B1 is an objective automated baseline. It cannot by itself exercise the subjective prediction
  off-ramp in `MULTIPLAYER_PLAN.md`.

## Remaining verification before counted collection

1. A non-counted debug run must show two synchronized clients, both task phases, actual fired
   rounds and hits, zero setup failures, complete traces, and analyzer output.
2. Networking EditMode and full PlayMode suites must pass on the exact build sources.
3. The executable and preregistration SHA-256 values must be frozen in a fresh matrix manifest.
4. Three calibration repetitions and all 24 counted repetitions must use that executable hash.

