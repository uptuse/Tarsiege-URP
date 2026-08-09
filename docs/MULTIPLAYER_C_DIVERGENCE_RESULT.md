# Divergence harness — the contract-2 measurement

**Cross-process agreement is not a guarantee.** §C10 is explicit: bit-identical cross-process
replay *is not a contract this design offers or needs* — `GroundProbe` casts and
`CharacterController.Move` run against PhysX, which does not guarantee it. **The two processes
agreed exactly in this run. Nothing may depend on that.** There is no pass threshold in this
phase; a number is the deliverable, and thresholds belong to B2 and D.

**FROZEN.** Written once from the run recorded below, per the C6 deliverable list. Do not
hand-edit it afterwards — a later measurement is a new run and a new document, not a revision of
this one. (`docs/CLAUDE.md`, frozen-doc class.)

---

## What was run

| | |
|---|---|
| Harness | `Tools/divergence-two-process.sh` → `Tools/analyze-divergence.py` |
| Contract | §C10 contract 2 — separate-process, same-build shadow simulation |
| Bundle | C6 Part B, ridden with D-3 as **MH** (`FINGERPRINT_LEDGER.md` row H, `[C-D3-6]`) |
| Date | 2026-08-08 |
| Tree | `69c67d0` (**working tree dirty** — user WIP present; recorded in the manifest, not hidden) |
| Protocol version | 9 |
| Build | one `Builds/mac/Tarsiege.app`, sha256 `3503cba2…` at first run, rebuilt for the final runs |
| Topology | two processes from that one binary, **no network between them**, run in sequence |
| Host | macOS 26.5.2, arm64 |

Both processes advance from a **byte-identical tick-0 aggregate**. The leader captures
`CaptureAll()` before its first tick and publishes it as `state0.bin`; the follower waits for that
file and `RestoreAll`s it before its own first tick. §4.2 calls identical initial state *"the part
that is usually wrong"* — without it the harness measures the spawn allocator instead of the
motor. Both runs below recorded the same `state0` sha256 on both sides, and the analyzer voids the
run if they ever differ.

Course: `Assets/Scripts/Simulation/GoldenCourse.cs`, the single source now also read by
`AttachmentDeterminismTests`. Avatar: the full seven-component `AvatarStateAdapterSet`
(`PlayerMotor`, `GroundProbe`, `EnergyPool`, `Health`, `WeaponController`, `AmmoInventory`,
`PackController`), layout fingerprint `6acae18cbb67f58c`.

---

## The numbers

### Run A — 3600 ticks (the C6 "Done" command)

`Tools/divergence-two-process.sh --ticks 3600 --out Artifacts/divergence`

| Metric | Value |
|---|---|
| ticks compared | 3600 (30.0 s at 120 Hz) |
| ticks skiing | 2672 (**0.371 ski-minutes**) |
| ticks grounded | 2787, last at tick 3208 (airborne tail 391 ticks, 10.9%) |
| **first tick where `DiagnosticStateDigest` differs** | **none within 3600 ticks** |
| **first differing component** | **none** |
| first tick where `ExactStateHash` differs | none |
| `ExactStateHash` agreed | 3600 of 3600 ticks; 3600 leading |
| **`attached` disagreements** | **0** |
| **`attached` disagreements per ski-minute** | **0.000** |
| **position delta p50 / p95 / max** | **0 / 0 / 0 m** |
| **velocity delta p50 / p95 / max** | **0 / 0 / 0 m/s** |
| first tick past 2 m apart | none |

### Run B — 960 ticks, one lap (the probe-comparable configuration)

`Tools/divergence-two-process.sh --ticks 960 --out Artifacts/divergence-lap1`

| Metric | Value |
|---|---|
| ticks compared | 960 (8.0 s) |
| ticks skiing | 771 (0.107 ski-minutes) |
| ticks grounded | 799, last at tick 959 (**airborne tail 0**) |
| first differing tick / component | none / none |
| `attached` disagreements | 0 (0.000 per ski-minute) |
| position / velocity delta p50, p95, max | 0 / 0 / 0 |

The 960-tick run is the one directly comparable to
`AttachmentDeterminismTests.AttachmentSensitivityToEpsilon`: same command stream, same ramp
(120 × 1 × 900 at 22°), same start, same 2 m reference threshold.

Beyond the two-process traces, the whole run is diffable: the two NDJSON records are
**byte-identical apart from the single `state0_restored` field** in the header line.

---

## What this does and does not say

**It says** the machinery §C10 contract 2 asks for now exists, runs on a shipped build, and
produced a number. It says that on this host, this build and this course, two processes took
identical branches for 3600 ticks including 2672 ticks of skiing and every attach/detach
transition the course contains.

**It does not say** the two sides will agree. §C10 already answers that: *"Two processes may well
agree; the point is that nothing promises it, so nothing may depend on it."* A single host, a
single CPU, a single build. Cross-platform, cross-CPU and impaired-network readings are B2's,
across the latency matrix.

**Scope, stated plainly.** One avatar on static geometry. §C10 says shared-scene scenarios with
multiple avatars and projectiles are required for a determinism argument, and this is not that:
it is the contract-2 *machinery* and its first measurement, which is what the C6 mandate asks
for. It is also not an isolated `PhysicsScene` — those are scaffolding per §C10, and `GroundProbe`
issues static `Physics` casts that only ever hit the default scene, so the harness uses that scene
in a shipped player with the boot scene unloaded.

---

## Two false greens this run actually hit

Recorded because both looked like clean results, and one of them shipped a number before it was
caught.

1. **The avatar carved off the side of its own hill.** The first 3600-tick run agreed perfectly —
   and 2315 of its 3600 ticks were free-fall. The course carves; the reference ramp is 120 m
   wide; the avatar crossed |x| = 60 m at **tick 1284** and never touched ground again. Two
   identical free-falls agree exactly, so the contaminated run and a good run are indistinguishable
   from the envelope alone. The fix is `GoldenCourse.RampWidthFor` (a long run gets a wide hill as
   well as a long one) and, more importantly, `ticks_grounded` / `airborne_tail_ticks` are now
   **reported numbers** with an automatic contamination warning past 25%. The run above has a
   10.9% tail.
   *Adjacent finding worth keeping:* the course reaches **|x| = 57.94 m** within its first lap —
   the attachment sensitivity probe's own ski run comes within **two metres** of leaving the side
   of its own ramp.

2. **A `const` health ceiling ate a one-bit perturbation.** `ComponentDiagnosticTests` originally
   injected its one-bit difference at full health; `Health.SetHealth` clamps to `[0, maxHealth]`,
   so the perturbed value was clamped straight back and "one bit" was no bits. The test failed
   loudly rather than passing vacuously only because it asserts the injection took effect.

## Measured aside — PhysX is sensitive to collider scale

Lengthening the ramp does not move its surface plane, and the avatar is nowhere near either end,
so a longer ramp "should" be the same hill. It is not, bit-exactly: a one-lap run on the 900 m
ramp and the first lap of a 3600 m ramp **first differ at tick 208**. The size of that
sensitivity, over the full lap: **max position delta 0.0001 m, zero attachment flips, identical
ski-tick count (771 both), and the trajectories re-converge to exactly zero by tick 959.**

Same experiment for every practical purpose; not the same bits. It is recorded here because the
opposite assumption — "the plane is identical, therefore the run is identical" — is exactly the
reasoning §C10 exists to refuse, and because 0.0001 m is a useful scale for how much geometry
perturbation this motor tolerates without flipping a branch.

---

## Artifacts

| Path | What |
|---|---|
| `Artifacts/divergence/` | run A: both traces, both logs, `report.md`, `analysis.json`, `manifest.json`, `state0.bin` |
| `Artifacts/divergence-lap1/` | run B, the one-lap configuration |
| `Artifacts/divergence-narrow-ramp-firstrun/` | the contaminated first run, kept as the evidence for false green 1 |

Reproduce: `Tools/divergence-two-process.sh --ticks 3600 --out <dir>` against a
`Builds/mac/Tarsiege.app` built from the same tree. The script refuses a non-empty output
directory, refuses a binary whose protocol version disagrees with the source, and fails on a dirty
application log.
