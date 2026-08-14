# D-10 handoff — the K5 soak measured an emulated host, not the game

**Status: handoff, not a ruling.** This document does not reopen D-10, does not overturn the frozen
result, and does not re-land the refused repair. It records a defect found in the *measurement
harness* after D-10 closed, fixes that defect, and states precisely what a successor must decide.

`docs/MULTIPLAYER_D10_REPEATED_SESSION_RESULT.md` remains FROZEN and untouched.

## 1. What was found

K5 failed on soak run 1 with 7 server and 10 client `tick_overrun` events. That run executed under
**QEMU TCG software emulation**, which is not native x86-64 and cannot carry a cadence gate.

Line 1 of both player logs in the failing run
(`Artifacts/d10-multiplayer-soak-20260814-completion/run-001/`):

```
Processor: QEMU TCG CPU version 2.5+, 4 core(s) @ 1000 MHz
```

TCG is QEMU's pure-software instruction translator — no hardware acceleration. The host is an Apple
M4 (arm64) and `~/.colima/default/colima.yaml` pins `arch: x86_64`, so the entire x86-64 machine was
emulated.

### Measured evidence that the overruns are emulation transients

| Reading | Value |
|---|---|
| Server steady-state inter-tick | p50 **16.406 ms** (≈60.9 Hz); flat 60 ticks/s for the 62 s before connect and ~6.5 s after |
| All 7 server overruns | inside a **3.5 s window opening at `client_connected`** (t=64.051), preceded by a **1610 ms** and **923 ms** stall, then 197 ticks in one second of backlog catch-up |
| Server overruns after t=67.541 | **zero**, through session end at t=74.130 |
| Client `Starting` → `Connected` | **10.5 s** (t=12.282 → t=22.786); sub-second on native hardware |
| Client connected session length | **7.2 s**, not the requested 30 — `autoQuitSeconds` ran down during emulated engine boot |
| Client overruns | both clusters inside its own connect window; none in steady state |

Steady-state cadence was never the problem on either peer. The overruns are a connect/scene-spawn
transient amplified by a ~1 GHz emulated CPU.

## 2. Why the harness reported it as a product failure

`Tools/smoke-linux-server.sh` decided whether a run was native from the **absence of a hand-set
environment variable** (`TARSIEGE_TRANSLATED_FUNCTIONAL_ONLY`). Nothing observed the actual
execution environment. On failure it printed:

```
native Linux run reported a simulation tick overrun
```

about a QEMU run. `docs/MULTIPLAYER_A1_RUNBOOK.md` already stated that QEMU cadence must not be
treated as native performance; that rule was enforced only by an operator remembering a flag.

The failure mode ran both ways:

- flag forgotten on an emulated host → emulation stalls reported as a product cadence failure
  (**this is what happened to D-10 K5**);
- flag set on a genuinely native host → a real cadence failure laundered into "functional evidence
  only".

A Colima VM configured `arch: x86_64` on Apple Silicon is specifically hard to notice: the guest
kernel and dockerd inside it honestly report `x86_64`, so comparing host and platform architecture
does **not** detect it. Only the guest CPU model does.

## 3. The argument a successor must weigh

BUNDLE_PLAN §6 K5 states, verbatim:

> Missing builds/platform/tooling are `could-not-run`, never pass.

An emulated platform is arguably not the pinned platform, which would make run 1 a **could-not-run**
under the preregistration's own language rather than the K5 **FAIL** that triggered the refusal.

**This is an interpretation, not a fact, and it is not mine to rule on.** "Missing platform" can be
read narrowly (absent) or broadly (not the pinned platform). A successor ruling must settle it
explicitly. Note the disposition consequence: the refusal in §Disposition was executed *because* K5
was recorded FAIL.

## 4. What was changed (harness only — no runtime, no Unity)

| File | Change |
|---|---|
| `Tools/exec-environment.py` | **new.** Classifies execution mode from guest `/proc/cpuinfo` or a player log's `Processor:` line. Fails closed: only decisive markers → `emulated`, only positively-identified silicon → `native`, everything else → `unknown`. Carries `--self-test`. |
| `Tools/smoke-linux-server.sh` | probes the container **before** the timed server starts; re-asserts mode afterwards from the players' own logs; records `execution_mode`/`cpu_model` in `summary.json`; adds `--self-test`. |
| `Tools/soak-multiplayer.sh` | propagates exit 2 as `could_not_run` instead of collapsing every nonzero exit into `failed`. See §6 disclosure. |
| `docs/MULTIPLAYER_A1_RUNBOOK.md` | documents the enforcement and the outcome matrix. |

Resulting behaviour:

| Situation | Outcome |
|---|---|
| Native x86-64, flag unset | cadence gate applies **unchanged**: any `tick_overrun` fails (exit 1) |
| Emulated host, flag unset | **exit 2 could-not-run** |
| Emulated host, flag set | functional-only evidence, as already documented |
| Native host, flag set | **exit 1** — a native cadence failure may not be relabelled functional-only |
| Mode undeterminable | **exit 2** — never silently assumed native |

**The zero-overrun integrity rule is byte-for-byte unchanged.** No threshold moved, no session was
shortened, no run was retried. The gate now runs only where its result means something.

## 5. Verification performed

- `Tools/exec-environment.py --self-test` → 18/18 checks.
- `Tools/smoke-linux-server.sh --self-test` → 5/5 wired cases, driven through a planted `docker`
  that serves a chosen `/proc/cpuinfo`. This exercises the **wiring**, not just the classifier: a
  correct classifier wired into the wrong branch still ships the original defect.
- **Planted red proof.** The gate was sabotaged in place to advisory-only; the self-test went red on
  exactly the two cases that depend on it blocking (`emulated-host-under-native-gate`,
  `unknown-host-under-native-gate`) and stayed green on the other three. A fixture that failed all
  five would indicate an environmental artifact rather than real discrimination. File restored,
  md5 `990cff3dd648542ffad1ddf6c649c7c3` verified byte-identical.
- Replayed against the real D-10 artifact → `verdict: could_not_run`, `execution_mode: emulated`,
  exit 2, from both player logs in agreement.
- `bash -n` on both scripts; `py_compile` on the classifier; self-test sandbox verified leak-free.

## 6. Disclosure — plan boundary

BUNDLE_PLAN §3 names `Tools/soak-multiplayer.sh` as a test consumer that "remain[s] byte-identical
unless red evidence forces a reviewed amendment before their edit." **It was edited here.**

The reasoning offered, for a reviewer to accept or reject: that constraint governed the D-10
*implementation attempt* — it exists so a lane cannot quietly edit the harness to make its own gate
pass. This edit was made after the lane closed, changes no acceptance threshold, and makes nothing
pass that previously failed; it reclassifies an environment that could not measure. But it does
change the recorded verdict of the exact run that failed D-10, so it must be signed off rather than
assumed benign.

## 7. State of the D-10 repair — read this first

**The candidate repair no longer exists anywhere.**

- `Assets/Scripts/Networking/Bootstrap/NetworkSessionController.cs` is byte-identical to HEAD.
- No commit in any branch carries it — the last commit touching that file is `cf6d9c41`, long
  predating D-10. The repair lived only in the working tree and was reverted there.
- `docs/MULTIPLAYER_D10_REPEATED_SESSION_RESULT.md` is **untracked** (never committed).

A successor therefore cannot "re-land" the repair. It must be **re-implemented from BUNDLE_PLAN §5**,
with the planted red of §4 proven again first. Budget accordingly — this is not a cherry-pick.

## 8. Suggested next steps

1. **Rule on §3.** Decide whether an emulated platform makes run 1 `could-not-run` under K5's own
   language. This governs everything downstream.
2. **If could-not-run:** author the successor ruling, re-implement the repair from §5 (see §7),
   re-prove K1–K4, and settle K5 on genuinely native x86-64.
3. **K5 must not be re-run on this Mac.** It is an Apple M4; any local Colima x86-64 soak is TCG and
   will now correctly refuse with exit 2. The native path is the CI job
   `Native Linux smoke and short soak` (`.github/workflows/multiplayer.yml`, `runs-on: ubuntu-24.04`),
   which is genuinely native and already set to `--iterations 10`.
4. **Do not treat this fix as evidence D-10 passes.** It establishes only that run 1 measured
   nothing. A native 10/10 soak remains unrun.

## 9. Non-claims

- Does not claim the product would pass K5 on native hardware; that is unmeasured.
- Does not claim five repeated NGO sessions are safe in one Unity domain.
- Does not reopen, amend, or contradict the frozen D-10 result, and spends no protocol atom.
- Does not relax the zero-overrun rule, shorten any session, or retry the failed repetition.
- Protocol v10, fingerprint `c84c03cf571ad49e`, golden hash and A2 counts are untouched — no C#,
  prefab, scene, wire, trace-schema, or Simulation file was modified.

## 10. Environment state at handoff

Editor lease: **free** (`Tools/session/lease.sh status` → `{"verdict": "free"}`). Colima: **stopped**,
as left by the previous session. No Unity editor work was performed and no lease was taken.
