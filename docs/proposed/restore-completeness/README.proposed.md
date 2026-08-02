# Phase C restore-completeness correction — proposal

**Status: proposal. Nothing here has been compiled or run.** No Unity Editor was available in
the session that produced it, so every candidate is source-reviewed against the working tree at
commit `32b2318` and nothing more. Treat compile errors as expected, not as surprises.

**Scope discipline.** Nothing under `Assets/`, `Tools/`, `.github/` or `docs/` outside this
directory was modified. Changes to owned production files are delivered as anchored hunks in
[`PATCH_NOTES.proposed.md`](PATCH_NOTES.proposed.md), not as edits.

Anchors: [`MULTIPLAYER_C_EXECUTION_MAP.md`](../../MULTIPLAYER_C_EXECUTION_MAP.md) §0.3 G6, §1.3,
§C3, §3, §4.1 · [`MULTIPLAYER_DESIGN.md`](../../MULTIPLAYER_DESIGN.md) §C4, §C6, §C7, §C8, §C10.

---

## 1. What the correction is

§0.3 **G6** says `RestoreSimulationState` calls `_probe.ResetNormal()` and destroys
`_smoothedNormal`, a temporally recursive value. That is true, and the fix is small. The reason
it needs a *correction* rather than a patch is the sentence after it:

> It is invisible today because the only restore test restores and hashes **without replaying**.

The map's own remedy — §4.1's T2 — restores and replays and compares `ExactStateHash` traces. On
this codebase **that is not sufficient**, for a reason specific to how the bug and the hash
interact:

`ExactStateHash` is built from the capture set. `_smoothedNormal` is not in the capture set. So a
T2 built only on `ExactStateHash` compares two traces that are both blind to the field that was
dropped, and passes. Worse, `ResetNormal()` makes the omission **symmetric in a second way**: if
both the reference run and the replay were restored, both would be forced to `Vector3.up` and
even a direct observation would agree.

The correction is therefore three things, and the third is the load-bearing one:

1. Capture / serialize / hash / restore the recursive value (a `GroundProbeState` record, a
   codec, a `ComponentTypeId 2` adapter, an avatar adapter set).
2. Remove the cross-component reset from the motor's restore path.
3. **Observe every replayed tick through two independent channels** — the capture-derived
   registry hash, and the live components read directly — and fail when they disagree about
   whether the two runs matched. A capture set cannot narrow the second channel, so an omission
   cannot buy silence in both.

Plus a negative control that runs the replay with the probe adapter deliberately absent and
**asserts the divergence appears**. Without it, item 3 could rot into a no-op and nothing would
say so.

---

## 2. Findings

G6 is real and is R1. R2–R6 were found while verifying it and are reported rather than fixed,
because each lands in a file this correction does not own.

| # | Finding | Evidence | Disposition |
|---|---|---|---|
| **R1** | **G6, confirmed.** `_smoothedNormal` is recursive; restore forces it to `Vector3.up`. | `GroundProbe.cs:82` (`Slerp(_smoothedNormal, _normal, …)`), `PlayerMotor.cs:335`. | Fixed by this proposal. |
| **R2** | **`_accumulator` is unrestorable recursive state.** Capture omits it; restore forces `0d`. A capture taken mid-frame and restored loses the sub-tick remainder, so the next tick fires at a different phase. | `PlayerMotor.cs:164`, `:329`, `:406-414`. | **C1** — §1.3 gives C1 the accumulator. Harmless while contract 1 is proved tick-by-tick (this proposal's tests drive `Tick` directly), which is why it is declared in the tests' omission list with that reason rather than papered over. |
| **R3** | **`EnergyPool` has no adapter, and `_jetting` depends on it.** `DrainUpTo` gates thrust (`PlayerMotor.cs:635`); `EnergyPool.Value` is recursive and uncaptured. Any replay whose course jets diverges for a reason unrelated to the probe. | `EnergyPool.cs:18,55-64`; §C3 adapter table, ComponentTypeId 3. | **C3, later in the same bundle.** The replay course here never presses space, and `RunSegment` asserts `EnergyPool.Value` did not move, so the omission cannot silently stop being true. Restore the jet leg when adapter 3 lands. |
| **R4** | **Captured payloads carry no schema version.** The version rides on the adapter and is mixed into the composed hash (`SimulationState.cs:164`, `:178`), never into the bytes. Length is the only structural guard on a restore. | `PlayerMovementStateCodec.Deserialize` (`PlayerMovementState.cs:128-131`) rejects on length alone. | **Not fixed here** — adding a version prefix changes every existing payload's byte layout and `ByteSize`, which is a protocol decision (see §5). Named, with a test that pins the current behaviour. |
| **R5** | **Restore does not sync transforms, and auto-sync is off.** `ProjectSettings/DynamicsManager.asset:22` has `m_AutoSyncTransforms: 0`. `RestoreSimulationState` writes `transform.position` (`PlayerMotor.cs:304`) and the next `Probe` spherecasts from it. Today the invariant rests on the `_controller.enabled` toggle re-registering the PhysX actor, which is undocumented behaviour rather than a guarantee. | `PlayerMotor.cs:302-305`; existing tests call `Physics.SyncTransforms()` after `Teleport` by hand (`AttachmentDeterminismTests.cs:181`). | **C1 or C2.** The proposed tests call `Physics.SyncTransforms()` after `RestoreAll` explicitly, so the measurement is not contaminated either way. A production restore should not depend on a test remembering. |
| **R6** | **`CaptureSimulationState` can capture a stale position.** It reads `_simInitialized ? _simPosition : transform.position`, and `_simPosition` is maintained only by `Update` — never by `Tick`. A host that drives `Tick` directly captures the last `Teleport`/`Restore` position while the body keeps moving. | `PlayerMotor.cs:271-272` vs `:404, :410, :422`. §C1's `SimulationHost` drives ticks; so does every existing PlayMode motor test. | **C1** — §1.3 gives C1 the drive-mode entry points. **This is arguably larger than G6**: it silently corrupts the position field of every capture the host takes. `RestoreCompletenessReplayTests.TickOnce` carries a labelled reflection shim so the replay measures the probe rather than this. |
| **R7** | **Avatar yaw is simulation input and nothing captures it.** `wishDir` is built in the yaw reference's frame, falling back to `transform` (`PlayerMotor.cs:459`); `PlayerAvatar.Update` writes `transform.rotation` from `_yaw`, which accumulates look input (`PlayerAvatar.cs:119-120`). Restore never touches rotation. | `PlayerAvatar.cs:98-123`, `PlayerMotor.cs:456-463`. | **Unassigned.** `PlayerAvatar.cs` appears in no §1.3 ownership row and in no §C3 adapter row, so today nothing in Phase C would capture it. Invisible in tests because they leave `_yawReference` null on an unrotated root. Needs an owner before contract 2 means anything. |

---

## 3. What ships

| Candidate | Target path | Owner | Notes |
|---|---|---|---|
| `GroundProbeState.cs.proposed` | `Assets/Scripts/Simulation/GroundProbeState.cs` | C3 | Record + codec. 12 bytes. Mirrors `PlayerMovementState`, which §C3 calls the template. |
| `GroundProbeStateAdapter.cs.proposed` | `Assets/Scripts/Runtime/Movement/GroundProbeStateAdapter.cs` | C3 | `ComponentTypeId 2`, per §C3's table. |
| `AvatarStateAdapterSet.cs.proposed` | `Assets/Scripts/Runtime/Movement/AvatarStateAdapterSet.cs` | C3 | Builds + seals; `ExpectedAdapterCount` is §C3 failure-mode (c)'s catch. |
| `RestoreCompletenessTests.cs.proposed` | `Assets/Tests/EditMode/RestoreCompletenessTests.cs` | C3 | T1, T3, T4. |
| `RestoreCompletenessReplayTests.cs.proposed` | `Assets/Tests/PlayMode/RestoreCompletenessReplayTests.cs` | C3 | T2, the derived-field proof, the negative control. |
| `PATCH_NOTES.proposed.md` | — | C1/C2 | Seven anchored hunks against `GroundProbe.cs` and `PlayerMotor.cs`. |

**Production surface added: three files, one 12-byte record, two methods on `GroundProbe`, six
`[SimField]` attributes, and one deleted line.** No change to `PlayerMovementState`, its codec,
or its `ByteSize`.

### Verified APIs

Everything the candidates call was read from the tree, not assumed:
`IComponentStateAdapter` (`SimulationState.cs:112-122`) · `ComposedStateAdapterRegistry`
`.Register/.Seal/.CaptureAll/.RestoreAll/.ExactStateHash/.DiagnosticStateDigest/.ValidateAll/.Count/.IsSealed`
(`:124-220`) · `StateHashBuilder.AppendSingle/AppendQuantized/AppendInt64/AppendByte/AppendUInt32/AppendUInt16`
(`:52-109`) · `SimVec3(float,float,float)` with readonly `X/Y/Z` (`SimulationPrimitives.cs:47-73`)
· `ComponentTypeId(uint)`, zero reserved (`:105-117`) · `StateValidationResult.Valid/.Invalid(code)`
(`:24-38`) · `SimFieldAttribute` is `AttributeTargets.Field` (`:15`) · `PlayerMotor.Tick(float)`,
`.Teleport`, `.CaptureSimulationState`, `.RestoreSimulationState`, `.Velocity`, `.Attached`,
`.Skiing`, `.enableRenderInterpolation` · `GroundProbe.Probe(float)`, `.Normal`, `.VisualNormal`,
`.Grounded`, `.GroundAngle`, `.GroundCollider`, `.ResetNormal()` · `EnergyPool.Value`, `.SetFull()`
· `GameLayers.Player/.Terrain`, `TarsiegePaths.ArmorDir`, `ArmorDefinition`.

Both test assemblies already reference `Tarsiege.Runtime` and `Tarsiege.Simulation`
(`Tarsiege.Tests.EditMode.asmdef`, `Tarsiege.Tests.PlayMode.asmdef`). **No asmdef edits.**

---

## 4. The classification decision, and how it is made

§C3's adapter table:

> `_smoothedNormal` is `SimState` **or** reclassified `Presentation` with physics proven never
> to read it. **Decide with a test, not a comment.**

**What the tree says today.** The only reader of `VisualNormal` outside `GroundProbe` is
`PlayerAnimationDriver.UpdateLeanTargets` (`PlayerAnimationDriver.cs:298`), which writes
`_spine`/`_leftLowerLeg`/`_rightLowerLeg` local rotations and never the root or the camera rig.
Nothing in `PlayerMotor` reads it. On the evidence, it is presentation-only.

**What ships is `SimState` anyway**, for a reason that is not timidity:

- §C6 `Presentation` means "never affects simulation" — a standing property, not a fact about one
  commit. The analyzer that would enforce it (SIM008/SIM009) is **C6**, and does not exist. Until
  it does, `Presentation` is a comment with better formatting, and §C3 explicitly refuses that.
- `SimState` is the classification under which the value is captured. Being wrong in that
  direction costs 12 bytes in a same-process capture that nothing replicates yet. Being wrong in
  the other direction is a silent divergence source that only shows up as correction spam.
- §C3's own table assigns `ComponentTypeId 2` to `GroundProbe` "carrying `_smoothedNormal`".

**The decision is nonetheless made by test, in both directions.**
`SmoothedNormalOmission_MovesOnlyThePresentationChannel` corrupts the field, replays, and
measures which observation channels move. It asserts the outcome against a recorded constant,
`PhysicsReadsSmoothedNormal = false`. If a physics read ever appears, the test fails and says
what the constant change implies. If the field is later reclassified `Presentation`, the same
test is the evidence — and §5 is the price.

`RestoreCompletenessTests.GroundProbe_SmoothedNormal_IsClassifiedSimState` is the declaration
side, and each test's failure message names the other, so neither can be flipped alone.

---

## 5. Version implications — identified, not taken

Per §C8 and §C7, none of the following is changed by this proposal. Each is a decision someone
must make explicitly.

| Version | Changed here? | Why, and when it *would* change |
|---|:-:|---|
| `PlayerMovementState.CurrentSchemaVersion` (1) | **No** | Deliberate. The recursive normal goes in a **new** record under a new `ComponentTypeId`, not into the movement struct. `PlayerMovementStateCodec.ByteSize` stays 77 and `MovementStateCodec_RoundTripsCanonicalBytes` stays valid. Putting it in `PlayerMovementState` would have been fewer files and a schema bump. |
| `GroundProbeState.CurrentSchemaVersion` | **New at 1** | Zero is reserved (`SimulationState.cs:140`). |
| **Composed avatar aggregate** | **Changes** | `ExactStateHash` mixes each adapter's `ComponentTypeId` and `SchemaVersion` (`SimulationState.cs:163-165`), so registering adapter 2 changes the avatar's composed hash and the shape of `CaptureAll()` (1 payload → 2). No golden vector pins this today — grep found none — which is itself a gap: **§C6 asks for "golden serialization vectors [that] stay stable unless the protocol version changes", and the composed aggregate has none.** Recommend adding one in the same PR, so the *next* adapter's effect on the aggregate is visible. |
| `SimulationProtocol.Version` / `TarsiegeProtocol.Version` (1) | **No** | Contract 1 is same-process (§C10). Nothing puts `CaptureAll()` bytes on a wire or on disk yet. **This stops being true at C6**, where §4.2 has process A write `state0.bin` for process B to `RestoreAll`. At that point the aggregate layout is cross-process and needs a version — and it will need one *retroactively* for any capture written before. Flag it in C6's bundle. |
| `TarsiegeProtocol.TraceSchemaVersion` (1) | **No** | Deliberately avoided: the proposed tests publish through `TestContext.WriteLine`, not `NdjsonTrace`. §4.2's per-tick record gains fields and **does** require the bump — that is C6's, and mixing it in here would spend a protocol version on a test's log format. |
| `SimulationContentHash` | **No — but conditionally implicated** | `probeDistance` and `normalSampleRadius` are gameplay-relevant and belong in the §C8 manifest whether or not this proposal lands; that inventory is C6's. **`normalSmoothing` is the conditional one.** It is presentation tuning today. Classifying `_smoothedNormal` as `SimState` makes the rate at which it evolves a simulation-relevant constant, so `normalSmoothing` becomes content-hash-relevant — **a content-version change, and a connection-approval rejection for any client on the old value** (§C8). This proposal does **not** add it to the manifest, because nothing hashes movement tuning yet and doing so unilaterally would change compatibility on a tree that cannot yet detect it. It is the sharpest argument for the `Presentation` alternative in §4 and must be settled before the manifest is built. |
| §C7 RNG algorithm/version | **No** | Nothing here touches `DeterministicRng`. |

### One deliberate deviation from §4.1's test list

§C3 names `SchemaVersionTests.DefaultConstructionIsValid`. For `GroundProbeState`,
`default(GroundProbeState)` is the **zero vector**, which is not a normal and which `Probe()` can
never produce; accepting it would let a restore install a state the simulation cannot reach. The
proposal keeps the §C6 requirement ("default construction behaviour is *defined*") and inverts
the answer: default is **rejected** with code `groundprobe.normal_not_unit`, and
`GroundProbeState.Identity` is the defined spawn value. The test is named
`GroundProbeState_DefaultIsRejected_AndIdentityIsValid`. **If the map's exact test name is a
requirement rather than a description, this needs a ruling** — but silently making a zero normal
"valid" to match a test name would be the wrong way to resolve it.

---

## 6. Why these tests cannot pass by symmetric omission

The four mechanisms, and what each one closes:

| Mechanism | Closes |
|---|---|
| **Two observation channels.** Every replayed tick records both `registry.ExactStateHash()` (capture-derived, blind where the capture set is) and the live components' public properties (not derived from any capture set). | The core symmetric omission: a dropped field is missing from both sides of a hash comparison and cancels out. It cannot cancel out of a direct read. |
| **Cross-channel assertion (A3).** If the direct channel diverged and the registry channel did not, fail — *"observed state diverged but `ExactStateHash` never did; the composed hash cannot see the field that moved."* | A hash built from an incomplete field set being mistaken for a completeness proof. |
| **T3 poisons from the component's `[SimField]` attributes, not from the record or the codec.** | A field classified `SimState` but forgotten in the codec. Deriving the poison set from `GroundProbeState` would omit it from both sides — the same trap one level down. Unhandled field types **throw** rather than skip. |
| **The negative control is a shipped test.** `SmoothedNormalOmission_MovesOnlyThePresentationChannel` runs the replay with the probe adapter absent and **asserts the divergence appears**. Its failure message names the exact way A1 could go quiet: `ResetNormal()` still being called on restore, making both runs reset to `Vector3.up`. | The whole apparatus silently ceasing to test anything. |

Three vacuity guards sit alongside them, because a course that never grounds produces two
matching sweeps of nothing that read exactly like success: `skiTicks > 0`, `groundedTicks > 0`,
and — the specific one — **the smoothed normal must be measurably lagging the raw normal at the
capture tick** (`Angle(VisualNormal, Normal) > MinTransientDegrees`), or the recursive value
carries no history and restoring it is indistinguishable from not restoring it. The capture tick
is *discovered* (first tick grounded for `SettleTicks` consecutive ticks) rather than hardcoded,
so movement tuning moves it instead of quietly relocating it into free fall.

**What these tests still cannot catch,** stated so it is not mistaken for coverage: a field that
is unclassified, uncaptured, *and* unobserved — one that affects nothing measured here. T4's
sweep is the backstop, and on `PlayerMotor` it is only a two-sided ratchet (§7) because this
correction does not own that file.

---

## 7. Before the first run — two numbers to confirm

1. **`PlayerMotorUnclassifiedBaseline = 83`** in the EditMode tests is counted by hand from
   `PlayerMotor.cs:144-205` — 54 public + 25 private fields, plus three auto-property backing
   fields and one field-like event, less the readonly `_collisionNormals` and the two `const`
   cast spans. It is a **two-sided** ratchet: above fails as a regression, below fails as
   staleness. The test prints the real list. Set the constant to the printed number in the same
   PR; do not widen it.
2. **`MinTransientDegrees`, `DropHeight`, `SettleTicks`** in the PlayMode tests are derived from
   `normalSmoothing = 12` at `dt = 1/120` (≈9.5 % per tick, ≈83 ms time constant) against a 22°
   ramp — the transient at the capture tick should be several degrees. The test prints
   `smoothedVsRawNormal`. If it is under 1°, raise `DropHeight` or lower `SettleTicks`; do not
   lower the threshold, which would restore the vacuity it exists to prevent.

---

## 8. Unity MCP integration

**Prerequisite, and it is currently unmet.** §3.1: the MCP client registration is scoped to
`/Users/koshy/Tarsiege`, not `/Users/koshy/Tarsiege-URP`. The tools are not reachable from a
session opened in this project, and **they were not reachable in the session that produced this
proposal** — which is why nothing here claims to have compiled. Register the `UnityMCP` server
for this directory first. Tool names below are §3.2's, for `com.coplaydev.unity-mcp` v10.0.0.

Run §3.2's six steps unchanged. The filter for both test steps is the **prefix**
`Tarsiege.Tests.RestoreCompleteness`, which matches both classes:

| # | Call | Pass condition |
|---|---|---|
| 1 | `read_console {action: "clear"}` | Clean slate, or step 3 measures the previous run. |
| 2 | `refresh_unity` | Compilation completes. |
| 3 | `read_console {action: "get", types: ["error"], format: "detailed", includeStacktrace: true, count: 200}` | **Zero.** A compile error ends the gate; no test result from a stale assembly counts. |
| 4 | `run_tests {mode: "EditMode", groupNames: ["Tarsiege.Tests.RestoreCompleteness"], includeFailedTests: true, includeDetails: true}` → poll `get_test_job {job_id}` | Zero failed, zero errored, and **assert the count is 9** — a filter that matches nothing also returns "0 failed". |
| 5 | `run_tests {mode: "PlayMode", groupNames: ["Tarsiege.Tests.RestoreCompleteness"], …}` → poll `get_test_job` | Same; **expected count 3**. |
| 6 | `read_console {action: "get", types: ["error", "warning"], format: "json", count: 500}` | Zero errors. Warnings against `Tools/boundary/a2/evidence-baseline.tsv`. Per **G9** this step is *recorded*, not gating — say which it was. |

If `run_tests` returns `tests_running`, retry after `retry_after_ms`; if a job wedges,
`run_tests {clear_stuck: true}` and restart. **Never report green off a cleared job.**

**§3.3's C3 row**, run after the above: `manage_scene {action: "load", name: "TarsiegeSandbox"}`,
`manage_editor {action: "play"}`, 10 s, `read_console`, `manage_editor {action: "stop"}`. Pass:
no `movement.*` or `groundprobe.*` validation codes. §3.3 words the second half as
*"`AvatarStateAdapterSet` reports 7 adapters"* — **it reports 2 here**, because this bundle lands
adapters 1 and 2 of the seven §C3 mandates. `ExpectedAdapterCount` is the constant that must read
7 when the bundle is complete; a play-mode session that reports 2 at that point is a failure.

**The §C10-mandated verification, which is a manual step and must be recorded in the PR** (§C3
"Done"): delete one field from one codec — `SmoothedNormal` from `GroundProbeStateCodec.Serialize`
and its `ByteSize` — re-run step 4, and confirm the failure text is
`GroundProbe._smoothedNormal was not restored (expected …, found …)`. Restore the field. A
restore-completeness failure that does not print `Type.Field` has not met §C10 contract 1,
regardless of whether the suite is green.

**Two things the MCP gate does not do** (§3.2, verbatim in intent): it is one Editor on one
machine, so it is not the dedicated-server evidence §C11 requires and it is not the Linux CI
gate. The real gate is CI plus `Tools/boundary/boundary check` and
`Tools/check-simulation-boundary.sh`.

---

## 9. Test order

Ordered so each step's failure has exactly one plausible cause.

| # | Test | Mode | Proves | If it fails |
|---|---|---|---|---|
| 1 | `GroundProbeStateCodec_RoundTripsCanonicalBytes` | Edit | The new codec is self-consistent. | Codec bug. Nothing below is interpretable. |
| 2 | `GroundProbeStateCodec_RejectsPayloadsOfTheWrongLength` | Edit | Length is the only structural guard (R4), and it works. | — |
| 3 | `GroundProbeState_DefaultIsRejected_AndIdentityIsValid` | Edit | §C6 default-construction behaviour is defined (§5 deviation). | — |
| 4 | `GroundProbe_SmoothedNormal_IsClassifiedSimState` | Edit | The classification is declared. | Hunk 3 not applied, or the field was renamed. |
| 5 | `GroundProbe_ClassifiesEveryMutableField` | Edit | T4 on the file this correction classifies. | Hunk 3 incomplete — likely `[SimField]` where `[field: SimField]` was needed. |
| 6 | `PlayerMotor_UnclassifiedFieldCount_MatchesTheRatchet` | Edit | T4 as a two-sided ratchet on the file it does not own. | See §7.1. |
| 7 | `MotorOmissionList_ResolvesAndDoesNotOverlapTheCaptureSet` | Edit | Every excused field still exists and is not also captured. | A rename made an omission stale — it is now hiding a real gap. |
| 8 | `AvatarRegistry_SealsExactlyTheDeclaredAdapters` | Edit | §C3 failure mode (c): the adapter is registered, not merely written. | — |
| 9 | `PoisonedSimStateFields_AreAllRestored` | Edit | **T3 — the test that names the field.** | Read the message; it names `Type.Field`. On an unpatched tree this is where G6 surfaces first. |
| 10 | `Probe_RewritesEveryDerivedOutput` | Play | The four `DerivedCache` outputs really are derived — the claim the capture set rests on. | One of them is SimState and must be captured too. |
| 11 | `SmoothedNormalOmission_MovesOnlyThePresentationChannel` | Play | **The negative control.** The apparatus has teeth, and the §C6 classification matches measured reality. | Either `ResetNormal()` is still in the restore path, or physics started reading `VisualNormal` (§4, §5). |
| 12 | `RestoreThenReplay_ReproducesBothChannels` | Play | **T2 — G6 itself**, plus the §C10 residual measurement. | A1 = the recursive normal was dropped. A3 = the hash is blind. The residual assert = read the published number before touching the tolerance. |

**Run 11 before 12.** A negative control that cannot fail makes 12 meaningless, and finding that
out after 12 has gone green is how a false-green ships. Within EditMode, 9 is last because 1–8
establish that everything it depends on is sound.

The published numbers from 11 and 12 — `firstPresentationDivergence`, `attachmentFlips`,
`maxPositionResidual`, `smoothedVsRawNormal` — go in the PR. §4.1 requires the
`CharacterController` residual be *measured and published*, not asserted away.

---

## 10. Risky assumptions

Ordered by how much of the proposal collapses if the assumption is wrong.

1. **Nothing was compiled or run.** No Unity Editor, no MCP, no test execution in this session.
   The candidates are source-reviewed against `32b2318` and nothing more. Expect compile errors.
2. **The two-channel design assumes the direct channel is genuinely independent.** It reads
   `PlayerMotor` and `GroundProbe` public properties. If a future adapter is *implemented* by
   those same properties the channels stop being independent and A3 quietly weakens. Nothing
   currently enforces the separation.
3. **`PlayerMotorUnclassifiedBaseline = 83` is a hand count**, from source, of a file I did not
   compile — including three auto-property backing fields and one field-like event whose exact
   reflection behaviour I did not verify on this toolchain, and an `IsInitOnly` exclusion I
   reasoned about rather than observed. It will likely be wrong on the first run; the test is
   two-sided so it fails rather than passes loosely.
4. **`DropHeight` / `SettleTicks` / `MinTransientDegrees` are analytic, not measured.** They come
   from `ExpDamp(12, 1/120) ≈ 0.095` per tick against a 22° ramp. The airborne fall is also
   affected by the dive ramp (`skiHeld` is held throughout, so gravity is between 1× and 2×),
   which I estimated rather than simulated. If the transient guard trips, §7.2 says what to move.
5. **T2 assumes same-process replay is reproducible enough for exact comparison.**
   `AttachmentDeterminismTests.SelfReproducible` supports that for a *fresh* run; this restores
   mid-run, and §C3 failure mode (b) says `CharacterController` internal state is not addressable.
   `PositionResidualTolerance = 0.02f` is borrowed from `FixedStepEquivalenceTests`, where it
   bounds a different quantity. **It may need to be larger, and if it does, the honest response is
   to publish the number, not to widen it quietly.**
6. **Edit Mode `Awake` behaviour.** The EditMode tests are written to need no `Awake` — every
   field is set by reflection and both production entry points are null-safe on the controller.
   If Unity *does* run `Awake` on `AddComponent` in Edit Mode, they should still pass; I did not
   verify which way it goes on this Editor version.
7. **`Presentation` may be the better classification, and §5 is the reason.** Making
   `_smoothedNormal` `SimState` drags `normalSmoothing` toward the §C8 content hash and the
   aggregate toward the wire. I chose `SimState` because the enforcing analyzer is C6 and does
   not exist yet. **That is a judgement call about an unbuilt guardrail, not a fact**, and the
   negative control exists so it can be revisited on evidence.
8. **R6 may be larger than G6 and is not fixed here.** If `_simPosition` is stale for every
   host-driven capture, contract 1 is unproven for position no matter what the probe does. I
   assumed C1's ownership of the drive-mode entry points makes this theirs; if C1 has already
   shipped and did not address it, this proposal's test shim is masking a live bug.
9. **The §1.3 ownership split may simply not be workable as written**, since C2 and C3 are the
   same wave and C3's proof depends on C2's hunks. I proposed two ways out and picked neither.
10. **`.meta` files.** The candidates are outside `Assets/`, so none exist. Moving them in
    requires an Editor import; `Assets/DefaultNetworkPrefabs.asset` and many other assets are
    already dirty in the working tree, so an import will produce a noisier diff than the source
    change alone suggests.
