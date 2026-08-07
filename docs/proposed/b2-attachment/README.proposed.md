# B2-2 — attachment sensitivity grid · **proposed, not installed**

Candidate implementation of bundle **B2-2** from `docs/MULTIPLAYER_B2_D_EXECUTION_MAP.md` §3.
Nothing here is under `Assets/`, `Tools/`, `.github/` or `Artifacts/`; no existing file is
modified. The two `.cs` files are inert where they sit — `docs/` is not a compilation root — and
become the bundle only when copied to the paths below.

---

## 1 · Exact intended Asset paths

| This file | Copy to | Notes |
|---|---|---|
| `AttachmentQuantizationGridTests.cs` | `Assets/Tests/PlayMode/AttachmentQuantizationGridTests.cs` | the path the exec map names verbatim |
| `AttachmentPredicateGrid.cs` | `Assets/Tests/PlayMode/AttachmentPredicateGrid.cs` | **second file — a deviation, see §5** |

Unity generates the two `.meta` files on first import; do not hand-author them.

Written by the run, not by the copy:

```
Artifacts/multiplayer-b2-attachment-<yyyyMMdd>/grid.json
```

`<yyyyMMdd>` is UTC at run time. The directory is created by the test. It sits outside `Assets/`
deliberately — an artifact written under `Assets/` gets imported, gains a `.meta`, and shows up as
a working-tree change on a bundle that is supposed to modify nothing.

**Files NOT touched, and why it matters.** `Assets/Tests/PlayMode/AttachmentDeterminismTests.cs`
is left exactly as it is; it is the B1-era self-reproducibility probe and its meaning is a record.
No shipping file changes, so neither §C9 gate root (`Tools/boundary` over
`Assets/Scripts/Runtime` + `Assets/Scripts/Networking`; `Tools/check-simulation-boundary.sh` over
`Assets/Scripts/Simulation`) sees a diff, and the protocol lane is untouched — no Simulation
constant, no protocol-visible enum member, no `[Rpc]`, no `NetworkVariable`.

---

## 2 · What the experiment actually measures

B2-2 is lane-free and test-only, which has one hard consequence that shapes everything:
**the motor cannot be quantized here.** Quantizing `gapNow`/`gapAhead` means editing
`PlayerMotor.BallisticClearsSurface` (`PlayerMotor.cs:1034-1057`, decision at `:1057`), which is D-3's lane slot 3. So the
experiment is split along that seam, and the split is stated in the artifact rather than blurred:

**The epsilon axis is closed loop and real.** Two runs of the unmodified `PlayerMotor` from start
positions differing by ε, compared tick by tick. Attachment flips, max position delta and
ticks-to-2 m all come from the shipping code path. These columns depend on ε only — they are
identical across the q × h plane, and the artifact repeats them per cell rather than pretending a
quantum moved them.

**The quantum × hysteresis axis is open loop.** Each tick records the continuous inputs to the
discrete branch, re-derived through the same public static cast the motor uses
(`GroundProbe.SampleGroundAt`) and the same arithmetic (`PlayerMotor.cs:1003-1005` the caller, `:1034-1057` the branch).
`AttachmentPredicateGrid.ReplayBranch` then replays the branch state machine over those recordings
under each candidate. This is a **replica**, not the motor.

Two honesty controls exist because of that:

- **Site offset.** The motor evaluates its ballistic test partway through the tick, at the
  post-move / pre-snap transform; the recording is taken after `Tick` returns, so it carries the
  surface snap's `excess` as a vertical offset. Both runs are sampled at the identical site, so the
  baseline-vs-perturbed comparison is internally valid; the absolute margins carry that offset.
- **Replica fidelity.** `PredicateReplica_ReproducesTheMotorsOwnBranch` replays the unquantized
  replica over the unperturbed trace and compares against the motor's own `Attached` sequence tick
  for tick. That fraction is reported in the artifact and gates the recommendation. It is the
  answer to "is the open-loop half measuring `PlayerMotor`'s branch, or its own arithmetic?"

**The geometry is not the B1 course.** `AttachmentDeterminismTests` skis one flat ramp, on which
the ballistic detach test never fires — every detach there is a *jetting* detach. A grid measured on
that course sweeps a branch that never executed and returns zeros that read as "the branch is
robust". This fixture builds a **crest**: two slabs meeting along a convex break at `z = -3`,
22° above it and 40° below, so the terrain genuinely outruns gravity.
`TapeExercisesEveryAttachmentTransition` refuses to let the sweep publish unless at least one
ballistic detach fired, and `CourseGeometryMatchesItsAnalyticSurface` raycasts the built colliders
against the analytic surface that `StartPosition()` is derived from.

---

## 3 · Pre-registration (fixed before the numbers exist)

Stated here so no threshold can be chosen to fit a result. All five constants live in
`AttachmentPredicateGrid` and are emitted into `grid.json` under `preregistration`.

| Constant | Value | Role |
|---|---|---|
| `TargetEpsilonMetres` | `1e-3` | the ε a candidate must survive (exec map Done 4) |
| `CoherenceRadiusMetres` | `0.25` | past this separation the two runs are different situations, not the same one with different noise; open-loop counts are reported over the coherent prefix **and** the whole tape |
| `ReplicaFidelityFloor` | `0.90` | below this, no quantum may be named |
| `ReplicaFidelityHardFloor` | `0.50` | below this the fidelity test fails outright |
| `HardCorrectionMetres` | `2.0` | §C2 hard-correction threshold |

**Admissibility** at the target ε — all three, no partial credit:

1. `predicate_disagreements == 0` over the coherent window;
2. `baseline_branch_mutations == 0` — the candidate provably does not change the *unperturbed*
   run's branch sequence, so it cannot move `MovementTests` or the `FixedStepEquivalenceTests`
   golden course;
3. `bin_edge_hazard_ticks == 0` — no operand sits inside the *measured* noise of a rounding
   boundary. Quantization absorbs noise everywhere except at its bin edges, where it manufactures a
   cliff; a tick sitting on one is *more* sensitive after quantization than before. This is the
   whole reason hysteresis is swept alongside the quantum.

**Objective:** minimise the absorbed-noise band `quantum/2 + hysteresis` — identically, the
systematic threshold error the candidate introduces. Ties break toward smaller hysteresis, then
smaller quantum.

---

## 4 · The five outcomes

`recommendation.verdict` in `grid.json` is one of:

| Verdict | Meaning | D-3 consequence |
|---|---|---|
| `primary_supported` | a candidate meets all three admissibility criteria and the closed-loop separation at that ε is under 2 m | build the primary mitigation with this quantum |
| `refuted_no_candidate` | no (q, h) in the grid reaches zero disagreement at ε = 1e-3 admissibly | **off-ramp, exec map Done 4** — server-confirmed transitions with a local grace window |
| `refuted_non_ballistic_flips` | under half the ε-induced flips are attributable to the ballistic gap comparison | quantizing `gapNow`/`gapAhead` is the wrong instrument at any quantum |
| `refuted_trajectory_dominates` | the branch can be held, but the runs already separate ≥ 2 m at that ε anyway | holding the branch does not buy D-3 its correction budget |
| `instrument_inadequate_replica_fidelity` | the replica tracks the motor below the 0.90 floor | neither supported nor refuted — D-3 must instrument the predicate in-motor behind the quantizer |

The last one is the reason this bundle does not collapse to pass/fail. "The instrument was not good
enough to decide" is a real result and is distinct from "the mitigation is refuted"; conflating them
would either build a mitigation on noise or abandon one that works.

`RecommendedCandidate_IsBelowTheHardCorrectionThreshold` **passes** on every refutation path,
after asserting the verdict and rationale were actually recorded, and logs a `Debug.LogWarning`
carrying the off-ramp. Per the exec map the bundle succeeds by producing a decision, not a green.

---

## 5 · Deviations from the exec map — every one, with its reason

1. **Two files, not one.** The map says B2-2 "adds one file under `Assets/Tests/PlayMode/`". The
   sweep is split into a pure, physics-free `AttachmentPredicateGrid` so the q × h plane costs two
   motor runs instead of sixty, and so the arithmetic that produces the recommendation can be
   checked without an Editor. Both files are test-only and land in the same directory, so the
   lane-free, gate-root and protocol arguments in §7 of the map hold unchanged. *If the single-file
   constraint is load-bearing, paste `AttachmentPredicateGrid` into the test file as a nested static
   class — nothing else changes.*

2. **A hysteresis axis, h ∈ {0, 1e-3, 5e-3, 1e-2, 2.5e-2}.** The map sweeps ε × q only. Quantizing
   both gap operands makes their difference a multiple of q, which is equivalent to snapping the
   effective threshold to the q grid — *and* leaves every operand near a bin edge maximally
   sensitive. Sweeping quantum alone cannot distinguish "the noise was absorbed" from "the noise was
   moved to a cliff". Hysteresis has no bin edges; its cost is lag rather than a cliff. ε and q are
   exactly the map's values, so the map's grid is a strict subset (the h = 0 plane) of this one.

3. **`GridCell` has eight extra fields.** The map's seven are the first seven, unrenamed. The
   additions — `CoherentTicks`, `PredicateDisagreements(_Full)`, `BinEdgeHazardTicks`,
   `BaselineBranchMutations`, `MaxAbsMarginMetres`, `MinAbsMarginMetres`, `BandWidthMetres` — each
   back a specific admissibility criterion or the objective above.

4. **`grid.json` adds `preregistration`, `replica_fidelity`, `flip_causes_at_target_epsilon`,
   and `verdict`/`rationale` inside `recommendation`.** The map's keys (`schema`, `commit`, `unity`,
   `tape.*`, `cells`, `recommendation.{quantum, survives_epsilon, residual_flips_per_ski_minute}`)
   are all present and unrenamed, so a consumer written against the map's schema still parses it.

5. **A crest, and a geometry gate.** Justified in §2. The map's hazard note anticipates the failure
   this prevents; it just does not name the geometry.

---

## 6 · Running it — Unity MCP

The MCP client registration is scoped to `/Users/koshy/Tarsiege`, **not**
`/Users/koshy/Tarsiege-URP` (`docs/MULTIPLAYER_C_EXECUTION_MAP.md` §3.1 "Prerequisite — met"). Register the `UnityMCP`
server for this project directory first, or none of the calls below resolve.

Copy both files to `Assets/Tests/PlayMode/`, then run the standard sequence
(`MULTIPLAYER_C_EXECUTION_MAP.md` §3.2) with the B2-2 filter:

| # | Call | Pass condition |
|---|---|---|
| 1 | `read_console {action: "clear"}` | clean slate, or step 3 measures the previous run |
| 2 | `refresh_unity` | compilation completes |
| 3 | `read_console {action: "get", types: ["error"], format: "detailed", includeStacktrace: true, count: 200}` | **zero entries.** A compile error here ends the gate |
| 4 | `run_tests {mode: "PlayMode", groupNames: ["Tarsiege.Tests.AttachmentQuantizationGridTests"], includeFailedTests: true, includeDetails: true}` → poll `get_test_job {job_id}` until `status != "running"` | zero failed, zero errored, and **assert the count is 9** — a filter that matches nothing also returns "0 failed" |
| 5 | `run_tests {mode: "PlayMode"}` unfiltered → poll | `MovementTests`, `ArmorTierTests`, `FixedStepEquivalenceTests`, `AttachmentDeterminismTests` unchanged. This bundle edits no shipping code, so any movement of those is a harness collision, not a result |
| 6 | `read_console {action: "get", types: ["error", "warning"], format: "json", count: 500}` | zero errors. Warnings compared against `Tools/boundary/a2/evidence-baseline.tsv` per §C9's allowlist-and-count rule |

**Expected new console output — do not file it as a regression.** The fixture emits four
`Debug.Log` blocks (`=== B2-2 TAPE ===`, `=== B2-2 REPLICA FIDELITY ===`,
`=== B2-2 — ATTACHMENT SENSITIVITY GRID ===`, `=== B2-2 RECOMMENDATION ===`). On any refutation
path it emits **one `Debug.LogWarning`** — `=== B2-2 OFF-RAMP …`. That warning is the bundle's
deliverable. Record it against the baseline as an expected new line; it is not a code defect.

There are also no EditMode tests in this bundle; the map's step 4/5 EditMode leg is empty here, and
the quantizer-equivalence tests are plain `[Test]` methods inside the PlayMode fixture so they ship
under the one filter the map names.

**Nine tests** in the fixture: `CourseGeometryMatchesItsAnalyticSurface`,
`TapeExercisesEveryAttachmentTransition`, `SelfReproducible_UnderTheGridTape`,
`PredicateReplica_ReproducesTheMotorsOwnBranch`, `AttachmentFlips_ByEpsilonAndCandidateQuantum`,
`RecommendedCandidate_IsBelowTheHardCorrectionThreshold`, `Quantize_MatchesStateHashBuilderRounding`,
`Quantize_IsIdempotentAndSymmetricAboutZero`, `Quantize_OffColumnIsTheIdentity`.

**Prerequisite.** The forged `Assets/Resources/Data/Armors/Light.asset` must exist. Absent, the
fixture fails loudly on `Assert.IsNotNull` rather than skipping — the same pattern the existing
probe uses. Run `Tarsiege/Forge Game Assets` if it is missing.

**Runtime.** Six 1500-tick motor runs in `EnsureSweep` (memoized across the fixture), plus two more
in `SelfReproducible_UnderTheGridTape` — roughly 12 000 motor ticks against two box colliders.
Comparable to the existing `AttachmentDeterminismTests`.

---

## 7 · Reading the result

Read `Artifacts/multiplayer-b2-attachment-<date>/grid.json`; the console table is a convenience.

1. **`tape` first.** `ballistic_detaches ≥ 1` or nothing below means anything. If it is 0 the tape
   gate has already failed the run and no artifact was written.
2. **`replica_fidelity` second.** Below 0.90 the verdict is
   `instrument_inadequate_replica_fidelity` regardless of how clean the cells look.
3. **`flip_causes_at_target_epsilon` third.** If `ballistic` is under half of the total, no quantum
   can govern the observed instability — read `refuted_non_ballistic_flips` before reading any cell.
4. **Then the cells**, at `epsilon == 1e-3`:
   - `attached_flip_count == 0` across the whole ε sweep → the branch is robust and the mitigation
     may simply be unnecessary. Report that; it is the cheapest possible answer for D-3.
   - some (q, h) with `predicate_disagreements == 0`, `baseline_branch_mutations == 0`,
     `bin_edge_hazard_ticks == 0` → `primary_supported`, and `recommendation.quantum` is the number
     D-3 needs.
   - every (q, h) leaves `predicate_disagreements > 0` → off-ramp, exec map Done 4.
5. **`max_position_delta_m` at ε = 1e-3, against 2.0 m.** If the trajectory already exceeds the
   hard-correction threshold with the branch held, the branch was never the binding constraint.

**Before D-3 applies any quantum to shipping code**, the exec map's hazard note stands: quantizing
predicate inputs changes ski feel, and the recommendation must be sanity-checked against
`MovementTests` and `ArmorTierTests`. The `baseline_branch_mutations == 0` criterion is a
*necessary* condition for that, measured at the observation site — it is not a substitute for
running those suites against a real quantized motor in D-3.

---

## 8 · Compile verification already performed

Both files compile clean — zero errors, zero warnings — against the real assemblies, with no Editor
and no licence seat, using Unity's bundled .NET 8.0.318 SDK and Roslyn:

- `netstandard 2.1` ref + the `netfx` mscorlib shim (NUnit ships as `net472`)
- every `UnityEngine*.dll` from the 6000.5.3f1 module set
- `Library/ScriptAssemblies/{Tarsiege.Runtime, Tarsiege.Simulation, UnityEngine.TestRunner,
  UnityEditor.TestRunner, Unity.InputSystem, Unity.Cinemachine}.dll`
- `Library/PackageCache/com.unity.ext.nunit@*/net472/unity-custom/nunit.framework.dll`
- `-langversion:9.0 -define:UNITY_INCLUDE_TESTS`, matching
  `Assets/Tests/PlayMode/Tarsiege.Tests.PlayMode.asmdef`

They were also compiled **together with every existing `Assets/Tests/PlayMode/*.cs`** — the real
assembly composition — which is clean too, so there are no type-name collisions inside
`Tarsiege.Tests`.

That proves the syntax, the type graph and every API signature used. It does **not** prove the
runtime behaviour of §9 item 1.

---

## 9 · Compile and run risks

**Compile risks — one, and it is not in the C#.**

1. **The replica restates two private constant pairs.** `NearCastUp`/`NearCastDown`
   (`PlayerMotor.cs:123-124`) and the look-ahead cast spans (`aheadCastUp`/`aheadCastDown`, `:1038-1039`) are `private const`, so the
   recording restates them. That is a source-coupling, not a compile-time reference: if the motor
   changes them, this file still compiles and starts measuring a slightly different predicate. The
   failure surfaces as `replica_fidelity` falling through the gate, which is the intended
   behaviour — loud, not silent — but the coupling is real and D-3 removes it by instrumenting
   inside the motor. Everything else the fixture touches is public API, verified by compilation:
   `PlayerMotor.{Tick, Teleport, ApplyArmor, CaptureSimulationState, Attached, Skiing, Jetting,
   Grounded, Velocity, moveInput, spaceHeld, skiHeld, detachClearance, detachLookahead, gravity}`,
   `GroundProbe.{SampleGroundAt, Normal}`, `EnergyPool.SetFull`, `StateHashBuilder.{AppendQuantized,
   AppendInt64, Value}`, `TarsiegePaths.ArmorDir`, `GameLayers.{Player, Terrain}`.

**Run risks — three, all of which fail loudly rather than producing a false green.**

2. **The tape may not reach the crest.** `StartZ`, `FinalSkiTicks` and the phase lengths were tuned
   analytically (22° slope, `g·sin22 ≈ 7.5 m/s²`), **not against a live Editor** — no Unity run was
   possible in the session that wrote this. If the run detaches early, spends the ski leg airborne,
   or simply runs out of tape, `TapeExercisesEveryAttachmentTransition` fails and prints the z it
   reached against the crest's z. That failure is the gate working. Retune `FinalSkiTicks` upward or
   move `StartZ` toward the crest and re-run; do not relax the gate.

3. **Replica fidelity is unknown until first run.** The 0.90 floor is pre-registered, not measured.
   If the site offset costs more than expected, the first run's honest output is
   `instrument_inadequate_replica_fidelity`. That is a real answer about the instrument, and the
   correct response is to move the recording inside the motor under D-3's lane slot — **not** to
   lower the floor.

4. **Two static colliders, one shared physics scene.** `GroundProbe` issues *static*
   `Physics.SphereCast`/`Raycast` against the default physics scene, so runs are sequential in one
   scene, exactly as `AttachmentDeterminismTests.RunTrace` already does. Per §C10 that makes this
   unit-test scaffolding: it cannot see ordering, avatar-vs-avatar collision or projectile
   interaction. **B2-3 is the real contract-2 measurement.** This bundle's number is an input to
   D-3's design, not a substitute for B2-3's envelope.

---

## 10 · What blocks and unblocks D-3

D-3 is blocked by **B2-1, B2-2, B2-3, D-0, D-1 and D-2**. B2-2 is one of six edges, and it gates
exactly one thing: the **attachment mitigation**, not the prediction work. D-3's rollback,
reconciliation, command history, correction messages and zero-input-delay proof depend on D-0/D-1/D-2
and can proceed on their own schedule regardless of what this grid says.

**What unblocks the primary mitigation.** `verdict == "primary_supported"`. `recommendation.quantum`
becomes the value D-3 puts on `SimulationConfig` (never a literal) and applies at
`PlayerMotor.cs:1057` (the `gapAhead - gapNow > detachClearance` decision) and at its
operands `:1055-1056`; `AttachmentPredicateGrid.QuantizeToStep` becomes
`Assets/Scripts/Simulation/PredicateQuantizer.cs`, and D-3's
`PredicateQuantizerTests.MatchesStateHashBuilderRounding` is the same assertion already passing
here. `QuantizedPredicates_HoldAttachmentAcrossTheB2Epsilon` consumes
`recommendation.survives_epsilon` as its ε.

**What blocks it.** `refuted_no_candidate` or `refuted_non_ballistic_flips` — D-3 must build the
fallback instead: server-confirmed attachment transitions with a local grace window, which is a
different message shape and a different lane cost, so it needs to be known *before* lane slot 3 is
scheduled. That is the entire reason the exec map puts B2-2 first (§7): it is the cheapest
high-information experiment available, and it can refute the mitigation before anyone builds it.

**What blocks D-3's premise, not just its mitigation.** `refuted_trajectory_dominates` — if the
runs separate past 2 m at ε = 1e-3 with the branch held, the divergence is not the attachment
branch's doing, and D-3's correction budget (soft < 2/s, hard snaps < 1 per 10 player-minutes) needs
re-derivation against B2-1's and B2-3's envelopes before the prediction design is fixed.

**What blocks nothing but must be recorded.** `instrument_inadequate_replica_fidelity` — D-3
proceeds, and folds the measurement into its own lane by instrumenting the predicate inside the
motor behind the quantizer, where the site offset disappears.

In every case B2-2 discharges its edge by producing a **decision with the evidence attached**.
`attached_flip_count == 0` across the entire ε sweep would be the cheapest outcome of all: the
branch is robust, and D-3 skips the mitigation with a measurement behind the decision rather than an
assumption.

---

## Line anchors — REGENERATED PER-FILE AT MODERNIZATION TIME (R25 §6.6, 2026-08-06)

Every `file.cs:NN` anchor in this package is **stale** and must be re-derived against the
landed tree by the executor who modernizes that file — **not** by a standalone anchor sweep.

This is a ruling, not a preference. The C5 lesson is that a sweep goes stale again before it
is used: anchors drift on every unrelated edit to the file they point into, so a batch
regeneration is accurate only until the next commit and then quietly wrong in a way that reads
as authoritative. Regenerating at landing costs the same total effort and is correct at the
one moment it is consumed.

Charter: `docs/proposed/phase-d-pre/CHARTER.md` §6.6.

---

## 11 · MODERNIZATION — 2026-08-07, against the landed tree at `45a31e4`

Charter §4 (`docs/proposed/phase-d-pre/CHARTER.md`), proposals-first. **The experiment was NOT
run**; this pass makes it runnable and pre-registers it. Nothing was copied under `Assets/`.

### 11.1 Anchors regenerated (§6.6 ruling: at modernization time, per file, never a sweep)

`PlayerMotor.cs` is now **1271 lines**; every anchor in this package pointed into the pre-C5 file
and has been corrected in place above.

| Was | Is | What it names |
|---|---|---|
| `:780-782` | **`:1034-1057`**, decision at **`:1057`** | `BallisticClearsSurface`, `gapAhead - gapNow > detachClearance` |
| `:759-782` | **`:1003-1005`** | the caller — the single shared downward cast feeding both detach test and snap |
| `:86-87` | **`:123-124`** | `NearCastUp = 1.5f`, `NearCastDown = 4f` |
| `:764-765` | **`:1038-1039`** | `aheadCastUp = 2f`, `aheadCastDown = 400f` (now method-local consts) |
| `:806-813` | **`:1055-1056`** | the two operands `gapNow` / `gapAhead` — the quantization site D-3 applies to |
| `MULTIPLAYER_C_EXECUTION_MAP.md:565` | §3.1 by heading | the MCP prerequisite note |

The §9 item-1 coupling **stands and is now worse-named than before**: `NearCastUp`/`NearCastDown`
are still `private const`, and the look-ahead spans moved from fields into method-local `const`s
inside `BallisticClearsSurface`, so they are now unreachable from any test at all. The replica must
restate them, the coupling is source-only, and it still surfaces as `replica_fidelity` falling
through the gate rather than as a silent wrong measurement.

### 11.2 THE COMPILE BREAK, and it is not a "test double" problem

The charter anticipated "update the grid's test doubles to the CURRENT `ISimWorldQuery`". Contact
with the tree says something sharper: **the package declares no `ISimWorldQuery` double at all, and
does not compile.** `AttachmentQuantizationGridTests.cs:306-307` and `:456` call

```csharp
GroundProbe.SampleGroundAt(here, NearCastUp, NearCastDown, out RaycastHit nowHit);   // 4 args
```

against a signature that no longer exists. The landed one (`GroundProbe.cs:220-226`) is

```csharp
public static bool SampleGroundAt(
    ISimWorldQuery world, SimQueryHit[] results, Vector3 worldPosition,
    float up, float down, out SimQueryHit hit)
```

So three things change together, and `RaycastHit` disappears from the file:

1. the world query is now an **injected capability**, not the static physics scene;
2. a caller-owned `SimQueryHit[]` results buffer is required;
3. the out parameter is `SimQueryHit` (`.Point.Y`), not `RaycastHit` (`.point.y`).

**Do not write a new double.** The sibling probe already binds the production offline implementor —
`AttachmentDeterminismTests.cs:117`: `_player.AddComponent<GroundProbe>().BindWorldQuery(new OfflineWorldQuery())`
— and the grid must bind the same one, because a hand-written double would measure the double's
arithmetic rather than the motor's. `_probe.World` is then the query to pass at `:306-307`.

**§8 IS RETRACTED.** "Both files compile clean … zero errors" was true against the pre-C5 tree and
is false now. It must not be cited as evidence at the next run; the compile proof has to be redone
after this change.

### 11.3 `ISimWorldQuery` implementor census — REGENERATED, not copied

Three members today: `Raycast`, `SphereCast`, **`OverlapSphere`** (`SimulationCapabilities.cs:192-206`).
Every implementor in the landed tree, so the next executor knows which to reuse and which are
inert doubles:

| Implementor | Where | Use here |
|---|---|---|
| `OfflineWorldQuery` | `Runtime/AI/OfflineWorldQuery.cs:18` | **the one to bind** — production, offline, no NGO |
| `UnityPhysicsWorldQuery` | `SimulationUnity/UnityPhysicsWorldQuery.cs:20` | live session path |
| `C1UnavailableWorldQuery` | `SimulationUnity/FailClosedSimCapabilities.cs:12` | fail-closed sentinel |
| `NoopWorld` ×5 | `Tests/EditMode/{SimulationDurabilityTests:250, Simulation/PhaseC1SimulationHostTests:20, Simulation/SimCommandQueueTickDrainTests:44, Simulation/D2SlewCompositionTests:70, Simulation/D25TombstoneToleranceTests:542}` | inert doubles — **not** reusable, they answer nothing |
| `NoopWorld` / `FlatWorld` / `EmptyWorldQuery` | `Tests/PlayMode/{PhaseC1SimulationHostPlayModeTests:20, GroundProbeDerivedCachePlayModeTests:13, C3AvatarAggregateReplayPlayModeTests:20}` | inert doubles |

Regenerate this census at landing, never copy it — C5's lesson, same as the anchors.

### 11.4 The `AttachmentDeterminismTests` anchor — RESOLVED, not retired

It is **live**: `Assets/Tests/PlayMode/AttachmentDeterminismTests.cs` exists, and `RunTrace` is at
**`:177`** (callers `:243-244`, `:277`, `:303`). §1's "files NOT touched" claim stands, and §9
item 4's citation of `AttachmentDeterminismTests.RunTrace` resolves. **No retirement is recorded**
— the charter's third disposition ("or record its retirement") does not apply.

### 11.5 Pre-registration — UNCHANGED, and that is the point

§3's five constants and §4's five verdicts are re-affirmed **verbatim and before any run**, per
charter §4 and `MULTIPLAYER_E_PREREGISTRATION.md`'s discipline:

- **Hypothesis.** A quantum `q` applied to `gapNow`/`gapAhead` at `PlayerMotor.cs:1055-1057`, with
  hysteresis `h`, holds the attachment branch identical across a start-position perturbation of
  ε = `TargetEpsilonMetres` = 1e-3 m, admissibly (§3's three criteria, no partial credit).
- **The five typed decisions, verbatim:** `primary_supported` · `refuted_no_candidate` ·
  `refuted_non_ballistic_flips` · `refuted_trajectory_dominates` ·
  **`instrument_inadequate_replica_fidelity`**.
- **Acceptance rule.** The quantum is taken **only** from `grid.json` after the tape gate
  (`ballistic_detaches ≥ 1`) and the fidelity gate (`replica_fidelity ≥ 0.90`) pass. No worker —
  executor or reviewer — chooses it any other way, and a refutation is a valid deliverable.
- **Repeatability.** Two runs, **same decision**; a split decision is not a result.
- **Floors are pre-registered and may not move to fit a number.** If the first run lands
  `instrument_inadequate_replica_fidelity`, the response is to instrument inside the motor under
  D-3's lane slot — **not** to lower `ReplicaFidelityFloor`.

### 11.6 Run recipe — for the stretch that runs it, which is NOT this one

In-Unity through MCP with the editor lease held; artifact under
`Artifacts/multiplayer-b2-attachment-<yyyyMMdd>/grid.json`. §6's six-step sequence stands with two
corrections: **assert the filtered count is 9** (a filter matching nothing also reports "0 failed"),
and take the red-set verdict through `Tools/testledger/reddiff.py` rather than by eye. The MCP
registration note in §6 is obsolete — this project directory is registered and `tarsiege_*` tools
resolve.

**Blocking order unchanged:** modernization (this section) → compile proof redone → two runs →
decision. D-3 does not start on a quantum that has not come out of `grid.json`.
