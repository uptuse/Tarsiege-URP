# D-3b — BUNDLE PLAN · ACTIVATION (owner prediction, live)

**Proposal space only.** Written 2026-08-09 against the landed tree at `3a14f8a` (branch
`claude/hud-playtest-fixes`). Nothing under `Assets/`, `Tools/`, `Artifacts/` or `.github/` was
modified to produce it. C5/D-3a-shaped per charter §3: pre-declared atom lists per milestone, a
`FINGERPRINT_LEDGER.md` seeded at the current all-green v10 state, declared refusals, and — unlike
every bundle before it — **no staged append at all**, because it pre-declares zero atoms.

**Authority.** `docs/MULTIPLAYER_DESIGN.md` is the contract; where this plan disagrees with it,
**this plan is wrong**. `docs/proposed/phase-d-pre/CHARTER.md` (R25 + coordinator correction + R26
+ R27 + annex + R27bis) is the D-phase charter. `docs/proposed/phase-d-prediction/BUNDLE_PLAN.md`
§7.1 defines this bundle's contents and its first test; §4.2 assigns OQ-7; §5 carries OQ-1's two
tripwires. `docs/POSTURE.md` is the authority on whether this lane is open.

> **THE ZERO-ATOM PLEDGE IS THIS BUNDLE'S DEFINING CONSTRAINT.** POSTURE states it as a stop
> condition, not a target: *"D-3b is activation and pre-declares ZERO atoms: a version spend
> appearing in it means the design is wrong — stop."* v10 is frozen with **nothing staged**, so any
> new `const`, `enum` member or governed-struct field under `Assets/Scripts/Simulation/` fails
> A2-006 on the next run — immediately, loudly, with no deferral available. Every milestone below
> declares **0**, and §2 enumerates the specific traps by name and by file:line.

---

## 0. What D-3a left, verified against the CURRENT tree

D-3a closed at protocol **v10** (history row 10, surface `c84c03cf571ad49e`, 414 lines, golden
`44dc8771…5671e7`, A2-006 zero with all six governed rules zero; A2-003/005 inherited user-WIP at
1/3, required unchanged). Every seam this plan builds on was re-verified by reading the file — the
D-3a documents' line numbers have drifted and are not reused.

| Landed mechanism | Where it is now | What D-3b does with it |
|---|---|---|
| `PredicateQuantizer` | `Assets/Scripts/Simulation/PredicateQuantizer.cs` | unchanged; the divergence measure already consumes it |
| `OwnerPredictionHistory` | `Assets/Scripts/Simulation/OwnerPredictionHistory.cs` — `Append` :205, `Rewrite` :247, `Acknowledge` :125, `UnackedTicks` :142, `UnackedOverflowCount` :149, `TryTakeOverflowReport` :169, `IsDegraded` :186, `CountTicksAfter` :343, `TryGetSlot` :298 | the controller owns one instance per predicted owner; `TryTakeOverflowReport` is the drain behind `prediction_history_overflow` |
| `ReconciliationPlan` + `ReconciliationPlanner` | `Assets/Scripts/Simulation/ReconciliationPlan.cs` — `RestoreTick` :30, `ReplayTicks` :36, `ShouldReplay` :39, `ShouldSnap` :45, `IsRefusal` :53, `Planner.Plan(…)` :173 (7 parameters, ending `hasAppliedCorrection` / `lastAppliedCorrectionTick`) | arithmetic only; the controller supplies every parameter and executes the plan |
| `CorrectionPolicy` | `Assets/Scripts/Simulation/CorrectionPolicy.cs` — `CorrectionKind` :12, `CorrectionThresholds` :66, `MovementDivergence.Measure` :257, `CorrectionDecision` :291, `Evaluate(…)` :417 (8 parameters), `Refuse` :477, `OwnerReconciliationCounters` :490 | the ladder is authoritative (C-D3-4/5); the controller never re-decides |
| `OwnerPredictionTuning` | `Assets/Scripts/Simulation/OwnerPredictionTuning.cs` — `CorrectionBudgets` :42 (three `const float`, :54/:62/:72), `CorrectionGates` :99 (**static properties**, :106/:124), `OwnerPredictionTuning` :141 | the budgets are the matrix's pass columns; `CorrectionGates.ExpectedHealthMismatchesPerDeath` is charter §5 precondition 4, already landed |
| `OwnerCorrection` + codec | `Assets/Scripts/Simulation/OwnerCorrection.cs` — struct :46, `CurrentSchemaVersion` :48, `AuthoritativeTick` :59, `LastAcceptedSequence` :67, `MovementState` :71, `OwnerCorrectionParseResult` :95, `OwnerCorrectionCodec` :170, `ByteSize = 85` **literal** :191, `Serialize` :193, `TryDeserialize` :235 | the server constructs it; the owner consumes it. **No field is added.** |
| `OwnerCorrectionMessage` + RPC | `Assets/Scripts/Networking/Players/OwnerCorrectionMessage.cs`; `NetworkPlayerOwnership.OwnerCorrectionRpc` at `NetworkPlayerOwnership.cs:1142-1158` (`[Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]`, message id 5, max 192) | the RPC body stops being a recorder and becomes an **enqueue** (§C16) — it still applies nothing |
| Rollback seams | `Assets/Scripts/Runtime/Movement/PlayerMotor.cs` — `CaptureSimulationState()` :466, `RestoreSimulationState(in PlayerMovementState)` :490 | these ARE the rollback seams. `RestoreSimulationState` **throws** `ArgumentException` on an invalid state (:492-496) — see §3.3's refusal rule |
| Eviction | `Assets/Scripts/Simulation/CommittedEventLog.cs:549` `EvictPendingAfter(SimTick restoreTick)` (order-preserving compaction + `ReleaseKey`, both halves) | D-3b is its **first and only caller** (`EVICTION_NOTE.md`: *"Nothing calls it yet… `ReconciliationPlan` (D-3) is the caller"*) |
| Client tombstone pin | `Assets/Scripts/Runtime/Core/HealthTombstones.cs:106` `RetentionTicks => CommittedEventProtocol.RollbackRetentionTicks` (= `SimulationProtocol.MaxRollbackTicks` = 16, `SimulationEventKeys.cs:121` / `SimulationPrimitives.cs:223`) | re-derived against the correction envelope — as a **static property in Runtime**, never by moving the const (§2) |
| Trace events registered-but-unemitted | `Tools/boundary/a2/trace-events.tsv:87` `correction_applied` (`blend,ev,magnitude,reason,t,tick`), `:88` `prediction_history_overflow` (`dropped,ev,newest_tick,reason,t,unacked_ticks`) | D-3b is the emitter both rows already name |
| MH | `Tools/divergence-two-process.sh`, `Tools/analyze-divergence.py`, `Assets/Scripts/Simulation/GoldenCourse.cs` | the evidence precondition, DISCHARGED (3600 ticks, zero divergence, no threshold claimed) |

### 0.1 The composition seams, and the gap nobody wrote down

The three seams §7.1 names are real and this plan cites them exactly:

- `Assets/Scripts/Networking/Simulation/SandboxSimulationSessionInstaller.cs:88-128` — `Start()`
  composes the session. **It refuses on `LaunchRole.Client`** (`:101-106`, `LastRefusal =
  "client_role"`) with the stated reason: *"a predicting client's session is `PredictingOwner`
  authority with rollback, which is B2/C5 work and must not be faked here as a second server"*
  (`:92-94`). It installs `SimulationAuthority.Server` and nothing else (`:126`).
- `Assets/Scripts/Runtime/Simulation/SimulationHostBootstrap.cs:255-401` — `BindSessionCore`. It
  takes `authority` and one `executionMode` for the session's lifetime, selects collider classes off
  authority (`:282-289`, `PredictingOwner => SimColliderClassMask.PredictorDefault` at `:285-286`),
  builds the `SimContextFactory` (`:342-355`) and registers the system set (`:357-396`). The tick is
  advanced from `Update` at `:1072`.
- `Assets/Scripts/Simulation/SimulationPrimitives.cs:172-177` — `SimulationAuthority { Server = 1,
  PredictingOwner = 2, Observer = 3 }`; `:179-185` — `SimulationExecutionMode { Live, Prediction,
  Replay, Shadow }`.

**The gap: there is no client-side simulation session at all, and today a networked client's motor
is switched off.** `NetworkPlayerOwnership.OnNetworkSpawn` reads
`SimulationHostBootstrap.Instance` at `:281`; when it is null — which is *every* pure client,
because the installer refused — it sets `_motor.enabled = false` and logs an error (`:284-288`).
The prefab is server-authoritative (`Assets/Scripts/Editor/Build/PrefabForge.cs:803` `const bool
OwnerAuthoritativeMovement = false`, applied at `:823-825`), so `simulatesMovement` is `IsServer`
(`NetworkPlayerOwnership.cs:198-202`) and the client is *unpredicted by construction* — which is
exactly what B1 was built to measure and exactly what D-3b must change.

`BUNDLE_PLAN` §7.1 lists D-3b's contents as three items (controller, stage hook, matrix). **It is
four**: the client session composition is a prerequisite of all three and is pre-declared as M2
below rather than discovered inside M3. This is the one place this plan adds scope to §7.1, and it
adds it as a milestone with its own row rather than as an unstated part of another.

### 0.2 Three of POSTURE's four instrument debts are already discharged — verified

POSTURE (Last-Reviewed 2026-08-08) lists four debts owed to D-3's evidence. Commit **`056c0af`**
(*"Instruments live: commit_tolerated first emission, 8 fields restored, client-1 diagnosed to a
wall"*, an ancestor of the D-3a seed `ba08d4f`) discharged or advanced three of them:

| POSTURE's claim | The tree, at `3a14f8a` |
|---|---|
| `commit_tolerated` never emitted from `Assets/**` | **FALSE.** `Assets/Scripts/Networking/Bootstrap/NetworkTraceRecorder.cs:266-282` `DrainCommitTolerances()` writes it, server-gated, drain unconditional |
| `command_accepted` lost 8 fields in D-1 (input-latency evidence gone) | **RESTORED.** `NetworkPlayerOwnership.cs:811-844` emits all fourteen via the one-slot stash documented at `:726-749`; the commit records `input_motion_latency` and `scheduled_fire_acceptance` FAIL→PASS |
| stationary client-1 lands 0/48, **suspect: death-latch before `BindTargets`** | **SUSPECT REFUTED, cause named, fix NOT landed.** `056c0af` measured the dummy alive at 98140/100000 and identified `Wall_7` at 9.93 m in client 1's lane; the deferred-verification fix *correctly stopped at the two-attempt tripwire* |
| `impaired-150` reproducible shutout is the matrix's first target | **STANDS**, unchanged |

This is reported, not fixed: POSTURE is the user's file and this bundle does not edit it. §7 states
which residue D-3b owns.

---

## 1. Milestones, in dependency order

**No deferral declaration is needed, because there is nothing to defer.** D-3b holds no staged
append, writes no `apply-vN` script, and moves no golden. The ledger's fingerprint column is
therefore a single value repeated — `c84c03cf571ad49e`, 414 lines — and a row that fails to
reproduce it byte-identically is a stop, not a finding.

| # | Milestone | Atoms | Fingerprint after |
|---|---|--:|---|
| **M0** | **Seed the ledger + capture the baseline surface.** Record `c84c03cf571ad49e` / 414 lines / history row 10 / golden `44dc8771…5671e7`, and capture `--print-surface` to a file that every later milestone diffs against. | — | `c84c03cf571ad49e` |
| **M1** | **The §C11 host-never-predicts guard — the bundle's FIRST landed test.** A marker interface + the guard + a **planted red** proving the guard can fail. Lands before anything compiles against a controller. | **0** | unmoved |
| **M2** | **The client-side session composition** (`PredictingOwner` + a prediction execution mode), the gap §0.1 names. Composition only — it registers no prediction path, and M1's guard governs it from the first line. | **0** | unmoved |
| **M3** | **`OwnerPredictionController`** — the Runtime half (motor, history, policy, planner, rollback+replay) and the Networking half (the RPC becomes an enqueue, §C16). Emits `correction_applied` and `prediction_history_overflow`. | **0** | unmoved |
| **M4** | **The server send side** — what constructs `OwnerCorrection`, on what cadence, respecting §C15.2. Fills the `bandwidth-budget.tsv` message-5 row that D-3a left all-not-allocated. | **0** | unmoved |
| **M5** | **The eviction generalization** (OQ-7 / R27 §3): `ReconciliationPlan.RestoreTick` becomes `EvictPendingAfter`'s argument, computed once; the client tombstone window is re-derived against the correction envelope. | **0** | unmoved |
| **M6** | **The preregistered D-3 matrix** — `Tools/d3-prediction-matrix.sh` + `docs/MULTIPLAYER_D3_PREREGISTRATION.md` + the analyzer, to `b1-latency-matrix.sh`'s discipline. Carries OQ-1 tripwire 1. | **0** | unmoved |
| **M7** | **Instrument residue** — what §0.2 leaves owed, decided rather than inherited. | **0** | unmoved |

**Ordering rules, and two of them are not negotiable.**

1. **M1 precedes every other milestone.** Not "is in the bundle" — precedes. §7.1's argument is
   mechanical: *"the window between 'the controller compiles' and 'the role gate exists' is exactly
   the window in which a host build silently becomes its own client."* A guard authored after the
   controller is a guard authored against a tree that already had the hole.
2. **M2 precedes M3.** A controller with no session to tick in cannot be tested anywhere but in a
   fake, and a prediction path first exercised in a fake is a prediction path whose first real
   composition is unreviewed.
3. **M6 may be BUILT at any point after M3**, but its *verdict* is gated twice: by MH (discharged)
   and by OQ-1 tripwire 2 — **B2-3's separate-process envelope must exist before D-3's verdict
   claims its envelope.** B2-3 does not exist in the tree. See §6.4.
4. M4 and M5 are independent of each other and both depend on M3.
5. M7 may land at any point; it is ordered against the matrix's *evidence*, like MH was.

---

## 2. The atom budget — ZERO, and the traps that would break it

The A2-006 surface is `const NAME=VALUE` + protocol-visible `enumdecl`/`enumv` + governed-struct
`field` rows + `SimulationConfig` layout + message rows
(`Tools/check-simulation-boundary.sh:1586-1597` `protocol_surface()`), rooted at
`Assets/Scripts/Simulation/` (`SIM_ROOT`, `:273`).

```
D-3b pre-declared atoms, all milestones:   0
D-3b declared TSV deltas that are NOT atoms:
    bandwidth-budget.tsv   message_type 5 cells filled (M4)
    trace-events.tsv       command_accepted schema bump, IF OQ-B9 rules for it (M7)
```

**Named traps.** Each is a way a zero-atom milestone silently becomes a version spend.

1. **No `const` anywhere under `Assets/Scripts/Simulation/`.** The surface prints the const's
   **VALUE**, so even a private tuning number moves the fingerprint. Every literal this bundle needs
   goes in a **static property** — M2's landed precedent is `CommandAcceptanceWindow.Default`
   (`PlayerCommandValidator.cs`, ledger row 2: *"the values are literals in a static property, not
   `const` declarations"*), and MH's is `GoldenCourse`.
2. **Do not change the VALUE of `SimulationProtocol.MaxRollbackTicks`** (`SimulationPrimitives.cs:223`,
   = 16) **or `CommittedEventProtocol.RollbackRetentionTicks`** (`SimulationEventKeys.cs:121`).
   M5's re-derived client window is a Runtime static property that *composes with* these, never a
   retune of them. A retune is an atom AND a §C2 timebase change, which is a DESIGN act.
3. **No new `SimDiagnosticCode` member.** OQ-6 fixed the set at **N = 3** (ids 28/29/30) against a
   cap of 6, and the cap was a pre-declaration, not a budget to draw down. Every condition D-3b can
   reach already has a code: `RollbackHistoryExhausted`, `RollbackDepthExceeded`,
   `CorrectionSequenceMismatch`, `PredictionHistoryOverflow`, `AttachmentThreshold`,
   `PositionThreshold`, `VelocityThreshold`, `CommandRangeInvalid`,
   `StateHashMismatchByComponent`. **A condition with no code is a signal the design is wrong**, not
   a licence to append — the M5 precedent is `CorrectionPayloadInvalid`, refused at landing.
4. **No new enum and no new member of `CorrectionKind`.** A "Replay" or "NoOp" kind is the tempting
   fourth member; `ReconciliationPlan` already carries those as `readonly bool` fields, and its own
   header (`ReconciliationPlan.cs:19-26`) records that an enum for its four outcomes was refused
   precisely to avoid five atoms.
5. **No new field on `OwnerCorrection` or `PlayerMovementState`.** If the controller needs a datum
   the correction does not carry, the answer is to derive it locally or to stop — not to widen a
   governed struct. `OwnerCorrectionCodec.ByteSize` stays the literal `85` (`OwnerCorrection.cs:191`);
   the gate refuses a non-literal by name (`check-simulation-boundary.sh:1640-1650`).
6. **No new message row.** Message id 5 exists and is sufficient for M4. A second message —
   an ack, a request-full-state, anything — is a `protocol-messages.tsv` row, which is surface.
7. **Delivery and max-size on message 5 are surface.** OQ-B2 exists because "revisit Unreliable
   with measurement" cannot be executed inside a zero-atom bundle.
8. **A new evidence codec goes in `Networking/Evidence/`, not Simulation.** MH's landed precedent:
   `DivergenceState0`'s codec was placed there *because its five consts would have been five atoms*
   (ledger, MH row). M6's matrix artifacts follow it.
9. **An interface, a `sealed class`, a static method and a literal inside a static property are not
   surface** — ledger rule 3, verified rather than assumed at every D-3a milestone. M1's marker
   interface and M3's controller rest on this, and each proves it by measurement rather than by
   citing this sentence.

**The proof obligation, per ledger rule 2:** every milestone captures `--print-surface | shasum -a
256` before and after and asserts **byte-identical** output at 414 lines. *"Not 'no findings' —
identical."*

---

## 3. The milestones

### 3.1 M1 — the §C11 host-never-predicts guard

**What §C11 actually says**, and it is a table, not a sentence
(`docs/MULTIPLAYER_DESIGN.md` §C11):

| Role | Predicts |
|---|:-:|
| Offline | ❌ |
| Owning client | ✅ |
| **Listen host** | ❌ |
| Dedicated server | ❌ |
| Remote client | ❌ |

with the reason stated: *"A host has authority, so it must not also predict — predicting on top of
authority double-simulates and bypasses the correction path."* Note that **offline is also ❌** —
the sandbox is `SimulationAuthority.Server` (`SandboxSimulationSessionInstaller.cs:126`), so one
guard covers offline, host and dedicated server, and it covers them by *authority*, not by
`NetworkManager.IsHost`. Keying the guard off NGO role would leave the offline sandbox ungoverned
and would put a `Unity.Netcode` dependency into the assembly that must not have one.

**What the guard mechanically asserts.**

> **An authoritative session never constructs, registers, or ticks a prediction path.**

Made checkable by one marker, declared in Runtime (not Simulation — trap 1/9):

```
Assets/Scripts/Runtime/Simulation/IOwnerPredictionPath.cs
    interface IOwnerPredictionPath { }          // zero atoms: an interface in Runtime
```

`OwnerPredictionController` (M3) implements it. Nothing else does, ever — and that is itself
asserted, by reflection over the Runtime and Networking assemblies, so a second prediction path
cannot appear outside the guard's reach.

**The four assertions, and where each binds:**

| # | Assertion | Bound at | Kind |
|---|---|---|---|
| G1 | `BindSessionCore` with `authority == SimulationAuthority.Server` produces a registered system set containing **no** `IOwnerPredictionPath`. Asserted over the *actual* set, by the `SystemCount`/enumeration pattern `C4ProductionLifecycleTests` and `C4ShippingSceneBindTests` already use. | `SimulationHostBootstrap.cs:357-396` | EditMode |
| G2 | Registering an `IOwnerPredictionPath` into a `Server`-authority session **throws by name** (§C9 fail-closed, the `C1Unavailable*` precedent at `:350-354`). Not "is skipped" — a silently skipped system is indistinguishable from one that never existed. | `SimulationHostBootstrap.Register` path | EditMode |
| G3 | Every composition entry point that yields authority is enumerated and each is asserted `Server`: `SandboxSimulationSessionInstaller.Start` (`:88-128`), `SandboxSimulationSessionInstaller.Install` (`:163`), and both `BindSession` overloads (`:227`, `:240`). The enumeration is by reflection over call sites, so a **new** installer added later fails the guard rather than escaping it. | as cited | EditMode |
| G4 | **In a host process** (`NetworkManager.StartHost`), the owner avatar carries no enabled `IOwnerPredictionPath`, and `AdoptOfflineAvatars` (`SimulationHostBootstrap.cs:1065`) running alongside `RegisterAvatar` (`:700`) does not produce one either. | PlayMode | PlayMode |

**The planted red — the reason M1 is a milestone and not a paragraph.** A guard that asserts a
negative against a tree where the positive does not yet exist passes vacuously, and a vacuous guard
is the exact false green this repository's tooling convention exists to prevent (*"every new gate
ships a planted failing fixture — prove it red before trusting green"*). M1 therefore lands a test
double — a do-nothing `ISimSystem` implementing `IOwnerPredictionPath` — and asserts that
registering it into a `Server` session **fails G1 and G2**. The guard is proven red in the same
change that proves it green.

**What refuses honestly to where.** If G3's reflective enumeration cannot be written without
reaching across the asmdef ladder (`Tarsiege.Runtime` may not reference `Tarsiege.Networking`), G3
degrades to a **test-assembly** enumeration in `Assets/Tests/` — which can reference both — and the
degradation is recorded at the site. It does not degrade to "we checked the two we knew about."

**Pre-declared atoms: 0.** One interface and one test file, both outside `Assets/Scripts/Simulation/`.

**Named acceptance tests:** `D3bHostNeverPredictsTests.AnAuthoritativeSessionRegistersNoPredictionPath`
· `.RegisteringAPredictionPathIntoAServerSessionThrowsByName` ·
`.EveryCompositionEntryPointYieldsServerAuthority` ·
`.TheMarkerHasExactlyOneImplementorOutsideTests` ·
`D3bHostNeverPredictsPlayModeTests.AHostProcessCarriesNoEnabledPredictionPath` · and the planted red
`.ThePlantedPredictionPathIsRefused`.

### 3.2 M2 — the client-side session composition

**The problem, restated from §0.1:** a pure client composes nothing, and its motor is disabled at
`NetworkPlayerOwnership.cs:284`. Prediction cannot be "hooked into the §C3 pipeline" on a client
because there is no client pipeline instance.

**What M2 lands.** A composition path that binds `SimulationHostBootstrap` on a client with
`SimulationAuthority.PredictingOwner`, reusing the machinery that already anticipates it:

- collider classes: `SimColliderClassMask.PredictorDefault` (`SimulationHostBootstrap.cs:285-286`),
  already written and never exercised;
- lifecycle authority: `PooledEntityLifecycleBackend.cs:150` already has the `PredictingOwner` arm;
- the refusal at `SandboxSimulationSessionInstaller.cs:101-106` is replaced by a **client
  composition**, not deleted — the refusal's stated reason (*"must not be faked here as a second
  server"*) is honoured by composing `PredictingOwner`, which is the opposite of faking a server.

**What M2 does NOT land: the prediction path itself.** M2's session registers exactly the systems a
predicting client needs *without* prediction — command ingest, movement substeps, gameplay,
projectiles — and **M1's guard governs it from the first line**: G1 is extended to assert that a
`PredictingOwner` session at M2 also registers no `IOwnerPredictionPath`, so M2 cannot smuggle M3 in.

**The two hard questions M2 surfaces and does not answer** — both go to §8:

- the **execution mode** (OQ-B4): `BindSessionCore` takes one `SimulationExecutionMode` for the
  session's lifetime (`:255-260`, `:342-355`), but a predicting client's forward tick and its replay
  are different modes, and `DamageEgressSystems.cs:41/:113/:206` and `CommitAdapterSystem.cs:136/:174`
  gate on `Authority == Server` **and** `!IsReplay`;
- the **NetworkTransform conflict** (OQ-B3): with prediction live, a server-authoritative
  `NetworkTransform` and a predicted `PlayerMotor` are two writers of one transform
  (`PrefabForge.cs:803`, `NetworkPlayerOwnership.cs:198-213` and its "PHASE 1 ONLY" note at `:1168-1172`).

**Pre-declared atoms: 0.** `SimulationAuthority.PredictingOwner` and every
`SimulationExecutionMode` member already exist; M2 spends no enum member. If a *new* execution mode
turns out to be required, that is an `enumv` — **stop and escalate**, do not append.

**Named acceptance tests:** `D3bClientSessionCompositionTests.AClientRoleComposesAPredictingOwnerSession`
· `.APredictingOwnerSessionRegistersNoPredictionPathAtM2` ·
`.AClientSessionSelectsPredictorColliderClasses` ·
`.TheServerCompositionIsUnchangedByteForByteInItsSystemSet` ·
`D3bClientSessionPlayModeTests.AConnectedClientNoLongerLogsNoBoundCanonicalSimulationHost`.

**What refuses honestly to where.** If composing a client session cannot be done without moving
`DeathStateCommitSystem` or any other system across a stage, **M2 refuses** — R27bis already ruled a
cross-stage move determinism-visible and refused it, and that ruling is not D-3b's to reopen. A
refusal here defers the whole activation and is a valid deliverable.

### 3.3 M3 — `OwnerPredictionController`

**Placement is forced by the asmdef ladder, and it forces a split.** The ladder is
`Tarsiege.Simulation` → `Simulation.Unity` → `Runtime` → `Networking`. A `NetworkBehaviour` cannot
live in Runtime; `PlayerMotor` (`Runtime/Movement/`) and `SimulationHostBootstrap`
(`Runtime/Simulation/`) cannot be reached from Simulation. And `Runtime/Presentation/**` is
presentation-only — **forbidden for gameplay state or rules**, which prediction unambiguously is.

| Half | File | Owns |
|---|---|---|
| the simulation half | `Assets/Scripts/Runtime/Simulation/OwnerPredictionController.cs` | `PlayerMotor` capture/restore, one `OwnerPredictionHistory`, the bounded correction queue, the §C3 stage hook (`ISimSystem`), `IOwnerPredictionPath`. **No `Unity.Netcode` reference.** |
| the transport half | `Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs` (`OwnerCorrectionRpc`, `:1142-1158`) | parse → validate → **enqueue**. Nothing else. |

**This split is not a convenience; it is §C16 written down.** *"Network callbacks only validate,
parse, and enqueue bounded data. Simulation consumes it at named §C3 tick boundaries… An incoming
owner correction enters a reconciliation queue, consumed at `accept commands`."* The stage hook is
therefore **`SimStage.AcceptAndValidateCommands` = 1** (`SimulationPipeline.cs:9`), ordered before
`SimCommandIngestSystem` so the tick that consumes a correction replays *before* it ingests this
tick's command.

**The composition, per predicted tick:**

```
stage 1  AcceptAndValidateCommands
  ├─ drain at most one correction from the bounded queue          (§C16 ingress)
  │    ├─ OwnerCorrectionParseResult already rejected?  →  CorrectionPolicy.Refuse(CommandRangeInvalid, …)
  │    ├─ MovementDivergence.Measure(predicted, correction.MovementState, …)   CorrectionPolicy.cs:257
  │    ├─ history.Contains(tick) → historyHoldsAuthoritativeTick
  │    ├─ history.TryGetSequence(tick) vs correction.LastAcceptedSequence → sequenceMatchesHistory
  │    ├─ history.CountTicksAfter(tick) → replayTickCount
  │    ├─ CorrectionPolicy.Evaluate(…)                            CorrectionPolicy.cs:417   → CorrectionDecision
  │    ├─ counters.Observe(decision)                              CorrectionPolicy.cs:516
  │    ├─ ReconciliationPlanner.Plan(…)                           ReconciliationPlan.cs:173 → ReconciliationPlan
  │    │     (hasAppliedCorrection / lastAppliedCorrectionTick are the controller's own state — C-D3-5)
  │    ├─ plan.IsRefusal      → emit nothing, count the refusal, DO NOT touch the motor
  │    ├─ plan is NoOp (echo) → emit nothing; §C2 redundancy is not an event
  │    ├─ plan.ShouldSnap     → motor.RestoreSimulationState(correction.MovementState)
  │    └─ plan.ShouldReplay   → motor.RestoreSimulationState(history state at RestoreTick)
  │                             CommittedEventLog.EvictPendingAfter(RestoreTick)      ← M5, computed ONCE
  │                             for t in (RestoreTick, localTick]:
  │                                 re-apply history.TryGetSlot(t).command through the SAME motor path
  │                                 history.Rewrite(t, motor.CaptureSimulationState())
  │    └─ emit `correction_applied` (blend | snap, magnitude, reason, tick)
  ├─ history.Acknowledge(correction.AuthoritativeTick)
  └─ if history.TryTakeOverflowReport(out dropped) → emit `prediction_history_overflow`
                                                     (dropped, newest_tick, unacked_ticks, reason)
stages 3–4  MovementSubstep1/2   — the owner's forward prediction, the SAME PlayerMotor.Tick (§C15.1)
after the tick: history.Append(tick, command, motor.CaptureSimulationState())
```

**Five things this shape gets right on purpose.**

1. **The plan is executed, never re-decided.** C-D3-4's ruling is that `CorrectionPolicy`'s ladder is
   authoritative and `ReconciliationPlanner` is arithmetic; the controller is the third party and it
   *executes*. It contains no threshold, no ladder and no `if (magnitude > …)`.
2. **`RestoreTick` is computed once** and is the same value passed to `EvictPendingAfter` — OQ-7's
   whole content (`ReconciliationPlan.cs:125` and `D3ReconciliationPlannerTests.cs:42` both already
   say so in the tree).
3. **Replay re-applies commands, never states.** The history holds both (`Slot` at
   `OwnerPredictionHistory.cs:46-51`); replay reads the *command* and re-runs the motor, then
   `Rewrite`s the corrected state. Replaying stored states would make prediction a playback and
   would make §C15.1's "one integrator" a lie.
4. **`correction_applied` is emitted only when state MOVED.** An echo is a `NoOp` and a refusal is
   not a correction — the registry rows say so (`reason-codes.tsv:72-79`, and
   `CorrectionPolicy.cs:466-476`: *"folding it into the soft-correction rate would let a peer
   spamming garbage blow the '< 2/s' budget without ever moving the avatar"*). Getting this wrong
   inflates exactly the number the D-3 budgets measure.
5. **`prediction_history_overflow` is a separate event** carrying `dropped` *and* `unacked_ticks`,
   per `trace-events.tsv:88`; `unacked_ticks == Capacity` is the legible form of `IsDegraded`
   (`OwnerPredictionHistory.cs:186`), which the matrix reads (§6).

**The refusal rules, stated because each is a way to fail silently.**

- **`PlayerMotor.RestoreSimulationState` throws** on an invalid state (`PlayerMotor.cs:492-496`). A
  throw from the correction path would latch a fatal, and *never fix a latched fatal by catching* —
  so the controller **must not reach it with an unvalidated state**. The codec already validates
  (`OwnerCorrection.cs:235` → `OwnerCorrectionParseResult`), and the controller asserts the
  parse result before restore. If a validated state can still fail `Validate()`, that is a defect in
  the codec, reported, not caught here.
- **`RestoreSimulationState` resets `_accumulator = 0d`, `_appliedStepOffset`, `_walkableCos`,
  `_collisionNormalCount` and calls `_probe.ResetNormal()`** (`PlayerMotor.cs:526-532`). Whether a
  replay that restores mid-history reproduces the original trajectory *through those resets* is a
  measurable property, and M3 measures it (`ReplayFromHistoryReproducesThePredictionItReplaces`)
  rather than assuming it. **If it does not reproduce, M3 refuses** and the whole activation defers
  with findings — a replay that does not reproduce is a correction loop that corrects its own
  replay.
- **`RestoreSimulationState` also writes `_simulationTickCount = state.SimulationTick`**
  (`PlayerMotor.cs:514`) — the server's per-process motor counter, which OQ-2 ruled stays in both
  `AppendExact` and `AppendDiagnostic`. That is OQ-B5, and M3 does not decide it.
- **If a bounded queue is required and its overflow policy is not ruled, M3 lands the queue with
  drop-oldest-and-count** — OQ-4's shape, because the same argument applies — **and records that the
  choice is provisional pending OQ-B6.** It does not invent a second policy quietly.

**Pre-declared atoms: 0.** A `sealed class` in Runtime, an interface, a stage registration and a
trace emission are none of them surface. Every threshold it reads is `CorrectionThresholds`, already
landed; every literal it needs is a static property.

**Named acceptance tests:** `D3bOwnerPredictionControllerTests.` —
`.APredictedTickAppendsExactlyOneHistoryEntry` ·
`.AnEchoCorrectionEmitsNothingAndMovesNothing` ·
`.ARefusedCorrectionMovesNothingAndIsNotCountedAsACorrection` ·
`.ASnapEmitsCorrectionAppliedWithBlendFalse` ·
`.ABlendEmitsCorrectionAppliedWithBlendTrue` ·
`.ReplayFromHistoryReproducesThePredictionItReplaces` ·
`.ReplayReAppliesCommandsAndNotStates` ·
`.TheRestoreTickPassedToEvictionIsThePlansRestoreTickAndIsComputedOnce` ·
`.AnOverflowReportEmitsPredictionHistoryOverflowWithUnackedTicks` ·
`.TheControllerContainsNoThresholdOfItsOwn` (reflection over its fields — the C-D3-4 ownership
assertion) · `D3bCorrectionIngressTests.TheRpcEnqueuesAndAppliesNothingInsideTheCallback` (§C16).

### 3.4 M4 — the server send side

**What constructs the correction.** The server already holds every field:
`PlayerMotor.CaptureSimulationState()` (`:466`) for `MovementState`, its own tick for
`AuthoritativeTick`, and the last accepted sequence — `NetworkPlayerOwnership._lastServerCommandSequence`,
already used at `:1108`. Construction is `new OwnerCorrection(…)` (`OwnerCorrection.cs:73`) →
`OwnerCorrectionCodec.Serialize` (`:193`) → `OwnerCorrectionMessage` → `OwnerCorrectionRpc`
(`SendTo.Owner`, id 5). **No new type, no new message, no new field.**

**Where it fires, and this is the part that is a §C3 question rather than a scheduling one.** The
correction reports the *authoritative* state of a tick, so it is built after that tick's state is
final: **`SimStage.BuildSnapshots` = 10** is the declared stage, after `FinalizeStateHash` (9) and
before `CommitConfirmedEffects` (11). Building it in a Unity `Update` would sample a mid-tick
transform — the precise defect D-1's schema-2 note removed from `command_accepted` and the one
§C16's ingress discipline exists to forbid on the other side.

**§C15.2 compliance, stated as an assertion rather than an intention.** §C15.2 is
*"Commands carry input — never displacement, never hit results"*, i.e. the constraint is on the
**upstream** direction. `OwnerCorrection` is server→owner and carries a complete `PlayerMovementState`
by design, which is what makes "escalate, never strand" possible (C-D3-4). M4 therefore asserts the
*converse*: **`PlayerCommand`'s layout is unchanged and the client sends no position.** The test
reads the command codec's byte size and field list and fails on any growth
(`PlayerCommandCodec.ByteSize` = 14, D-1's pin, and `PlayerCommandCodecTests` is the worked
precedent).

**The cadence is OQ-B1 and M4 does not choose it.** §C2's table says *"Owner correction rate — 60
Hz, owner only"*; a divergence-gated send would spend less and would make silence ambiguous. Either
answer must fill the `bandwidth-budget.tsv` `message_type 5` row that D-3a landed with **all cells
not-allocated** (M5's ledger row: *"charged `per_client_downstream`, all cells not-allocated — D-3a
sends none"*), and filling that row with whatever the code happens to do is how a budget stops being
a budget. M4 lands the send path with the ruled cadence and the ledger row **in the same change**.

**Pre-declared atoms: 0.** The declared TSV delta is the `bandwidth-budget.tsv` message-5 cells,
which are a ledger row and not surface — the same class as D-3a's `trace-events.tsv` and
`config.tsv` deltas.

**Named acceptance tests:** `D3bOwnerCorrectionSendTests.TheServerBuildsACorrectionAtBuildSnapshots`
· `.ACorrectionIsSentOnlyToTheOwner` · `.NonOwningClientsReceiveNoCorrection` ·
`.TheCommandLayoutIsUnchangedAndCarriesNoDisplacement` (§C15.2) ·
`.TheDeclaredBandwidthRowMatchesTheMeasuredSendRate` · `.AHostSendsItselfNoCorrection` (the M1
guard's send-side twin).

**What refuses honestly to where.** If the ruled cadence cannot be met inside the declared
`per_client_downstream` budget at 16v16 (ADR-0004's working figure), **M4 reports the arithmetic and
refuses** rather than quietly sending less than it declared. A send rate that differs from its
ledger row is the `MaxBytesPerSecond` class of defect POSTURE already forbids reopening.

### 3.5 M5 — the eviction generalization (OQ-7, R27 §3)

**The server half is landed and has no caller.** `CommittedEventLog.EvictPendingAfter(SimTick)`
(`CommittedEventLog.cs:549`) drops pending events keyed strictly after the restore tick **and
releases their dedup keys** — both halves, because dropping the event and leaving the key would fix
the mispredicted kill feed by silencing the real one (`EVICTION_NOTE.md` §"The subtlety that makes
or breaks it"; the same argument is in the tree at `CommittedEventLog.cs:529-537`).

**What M5 lands.**

1. **The call.** In M3's replay arm, `EvictPendingAfter(plan.RestoreTick)` is invoked with the plan's
   own value. `RestoreTick` is a `uint` (`ReconciliationPlan.cs:30`) and `SimTick.Value` is a `ulong`
   (`SimulationPrimitives.cs:5-9`) — the widening is a named seam with a wrap rule, not an implicit
   cast, and it is tested at the wrap boundary. Two computations of the restore tick is the failure
   OQ-7 names; the test that pins it already exists in spirit at
   `D3ReconciliationPlannerTests.cs:42`.
2. **The client tombstone window, re-derived.** `HealthTombstones.RetentionTicks`
   (`Runtime/Core/HealthTombstones.cs:106`) is pinned to `RollbackRetentionTicks` = 16 because on a
   *server* "could an event still be in flight" and "how long must the identity survive" are the same
   question. On a predicting client the frontier lags by RTT, so they come apart. The re-derivation
   is a **Runtime static property** composing the existing consts with an RTT allowance — never a
   change to `RollbackRetentionTicks` itself (trap 2). **The number is OQ-B8**, and M5 lands the
   *shape* with the ruled value.
3. **Scope, unchanged from `EVICTION_NOTE.md`:** ready events are not evicted, the frontier is not
   moved, no new reason code, no new metric id, no new const.

**Pre-declared atoms: 0.**

**Named acceptance tests:** `D3bEvictionTests.AReplayEvictsPendingEventsAfterTheRestoreTick` ·
`.AMispredictedDeathNeverPromotes` (the phantom-kill-feed assertion) ·
`.ALegitimatelyReRecordedEventStillPromotes` (the assertion that fails against the naive
implementation) · `.EvictionUsesThePlansRestoreTickAndComputesItOnce` ·
`.EventsAtOrBeforeTheRestoreTickAreUntouched` · `.ReadyEventsAreUntouched` ·
`.TheClientRetentionWindowSpansTheCorrectionEnvelope` ·
`.TheServerRetentionWindowIsUnchanged`.

**What refuses honestly to where.** If the client's log turns out to be session-scoped in a way that
makes one owner's rollback evict another entity's pending events (OQ-B7), **M5 refuses the call and
reports** rather than scoping `CommittedEventLog` — the log is landed C4 structure and a scoping
change to it is a design act, not a D-3b edit.

### 3.6 M6 — the preregistered D-3 matrix

**The discipline is copied from `Tools/b1-latency-matrix.sh` (335 lines) verbatim in shape**, and
the copies are deliberate — `divergence-two-process.sh:16-22` already records why these helpers are
duplicated inline rather than factored.

| Requirement | B1's mechanism, cited | D-3's |
|---|---|---|
| Preregistration exists and is hashed **before run 1** | `b1-latency-matrix.sh:70-73` — refuses `exit 66` if absent, then `shasum -a 256` of both the prereg doc and the resolved player binary | `docs/MULTIPLAYER_D3_PREREGISTRATION.md`, same treatment |
| Output directory absent or empty | `:64-67`, **exit 73** | identical |
| Provenance in the manifest before any run | `:74-94` — commit, **dirty-tree flag** from worktree *and* index, Unity version, UTC start, `status:"collecting"` | identical, plus the **surface fingerprint** `c84c03cf571ad49e` (D-3b's zero-atom pledge is part of the run's provenance) |
| Protocol version read from source, never a literal | `:43-54` (the dead `==1` pin lesson, `:200-212`) | identical |
| Dirty application log refuses the run | `:242-245` — `rg` for `NullReferenceException\|InvalidOperationException\|ArgumentException\|Assertion failed`, `return 1` → manifest `failed` → **exit 1**. R27bis: *"it is NOT to be loosened; the fix makes the log clean, the gate stays"* | identical, **unloosened** |
| Exit codes | 0 pass · 1 measured failure · 2 cannot determine version · 64 usage · 66 missing input · 69 missing tool · 73 non-empty output dir | identical |
| A calibration condition gates the counted grid | `:292-302` — aborts before any counted condition launches | identical |
| Analyzer with planted fixtures | `Tools/analyze-b1.py` (no `--self-test`; fixtures in `Tools/test-analyze-b1.py`) — `analyze-divergence.py:437-520` is the **better** precedent (`--self-test`, six planted cases, both verdict directions) | `Tools/analyze-d3-prediction.py`, stdlib-only, `--self-test`, **proven red before trusted green** |

**The grid.** The same nine conditions B1 uses (`b1-latency-matrix.sh:261-274`:
`calibration-0 clean-20 impaired-20 clean-50 impaired-50 clean-100 impaired-100 clean-150
impaired-150`), because the comparison that matters is **predicted vs the unpredicted B1 baseline at
the same condition**, and a different grid makes that comparison unavailable. `impaired-150` is the
first target (POSTURE) and is expected to be the hardest.

**The measured columns, and every one of them has a landed source.**

| Column | Source | Budget |
|---|---|---|
| soft corrections / sec | `correction_applied` with `blend=true` (`trace-events.tsv:87`) | `CorrectionBudgets.SoftCorrectionsPerSecondCeiling` = 2.0 (`OwnerPredictionTuning.cs:62`) |
| hard snaps / 10 player-minutes | `correction_applied` with `blend=false` | `CorrectionBudgets.HardSnapsPerTenPlayerMinutesCeiling` = 1.0 (`:72`) |
| frozen-hard-correction metres | `correction_applied.magnitude` | `CorrectionBudgets.FrozenHardCorrectionMetres` = 2.0 (`:54`) |
| **OQ-4 degraded state** | `prediction_history_overflow.unacked_ticks` vs history `Capacity`; `dropped` integrates without differencing (`trace-events.tsv:88`) | none — **a number, not a threshold** |
| **OQ-1 tripwire 1: attach-edge correction clustering** | `correction_applied` whose `reason` is `correction_attachment_threshold` (`reason-codes.tsv:74`), bucketed against ski-attach/detach edges | none — clustering is the signal |
| input latency | `command_accepted.move_x/move_y` (restored, §0.2) — B1's `input_motion_latency` gate | the B1 bound, for comparability |
| health-mismatch allowance | `CorrectionGates.ExpectedHealthMismatchesPerDeath` = 1 (`OwnerPredictionTuning.cs:106`) — charter §5 precondition 4, landed | one per death, exactly |

**OQ-1 tripwire 1 is a *counter*, not a gate.** B2-2 measured attachment robustness in one physics
scene, same-process; the tripwire exists so that a bifurcation the grid could not see *"shows up as
clustering rather than as noise."* A clustering counter that also carried a pass/fail threshold
would convert an unmeasured risk into a measured-looking one.

**Tripwire 2 bounds the VERDICT, not the build.** The matrix may be authored, run and reported
without B2-3. **It may not claim its envelope without B2-3's separate-process contract-2 result**,
which does not exist in the tree. §6.4 records this as a declared non-deliverable; OQ-B10 asks the
review whether D-3b stops at "measured, scope-bounded" or waits.

**Pre-declared atoms: 0** — `Tools/**` and `docs/**` only.

**Named acceptance tests / self-tests:** `analyze-d3-prediction.py --self-test` with planted
fixtures proving **each verdict reachable in both directions** (measured / void / could-not-run, and
a planted real divergence that is still *measured*, per `analyze-divergence.py`'s pattern);
`d3-prediction-matrix.sh` refusal paths exercised and quoted in the hand-back (bad usage 64, missing
prereg 66, missing tool 69, non-empty output dir 73, dirty log 1, version unreadable 2).

### 3.7 M7 — the instrument residue

§0.2 measured that three of POSTURE's four debts are discharged or advanced. What remains, and who
owns it:

| Residue | D-3b's disposition | Reason |
|---|---|---|
| `command_accepted`'s restored fields are **not in its registry `required_fields`** (`trace-events.tsv:71` declares 7; the code emits 14 at `NetworkPlayerOwnership.cs:831-844`) | **D-3b OWNS it**, subject to OQ-B9 | The D-1 regression that killed `input_motion_latency` in all 16 matrix conditions can recur *silently* while the fields are optional, and M6's matrix depends on them. A trace-schema bump is zero protocol atoms (D-2's precedent, `trace-events.tsv:71`'s own note) |
| The restored `x/y/z` are `transform.position` read **inside the transport callback** (`:830`) — the exact read the row's SCHEMA 2 note says was removed to close the §C16 residue | **D-3b REPORTS it; the review decides** (OQ-B9) | A contradiction between a registry note and the tree. D-3b is the bundle that makes §C16's ingress discipline load-bearing, so it must not re-declare a §C16-questionable read as *required* without a ruling |
| stationary client-1 lands 0/48 — **suspect refuted**, cause is `Wall_7` at 9.93 m in client 1's lane; the fix stopped at the two-attempt tripwire (`056c0af`) | **DEFERRED, with the correction to POSTURE reported** | It is a B1 *scenario-geometry* defect, not a prediction defect; fixing it inside D-3b would be a drive-by in a harness whose preregistration D-3b's matrix compares against. The `combat_lane_blocked` instrument already names the blocker |
| `impaired-150` reproducible shutout | **MEASURED, not fixed** | OQ-4 already ruled the degradation product truth: *"sustained ~150 ms degrades toward server-authoritative feel by design."* A bundle that claimed to have fixed it *"should be read as having moved the cost somewhere the matrix is not looking"* |
| `Tools/forge-graph.tsv:39` — `EmitProtocolGoldenVectors` input globs omit `PlayerCommand.cs` and `OwnerCorrection.cs` | **DEFERRED, reported** (owed since M5) | One cell fixes it; it is outside D-3b's declared delta and D-3b moves no golden, so the false pass it enables cannot fire in this bundle |

**Pre-declared atoms: 0.**

**Named acceptance tests:** `D3bInstrumentTests.CommandAcceptedDeclaresEveryFieldTheAnalyzerReads`
(the pin that makes a second silent regression impossible) ·
`.TheCommitTolerantCarrierIsStillEmittedFromAssets` (a regression pin on `056c0af`'s first non-zero)
· `registry.py` closure re-verified green in the same change.

---

## 4. What must be true before the bundle starts

1. **POSTURE says D-3b is open.** It says so today (*"NEXT: open D-3b (activation) — proposals-first
   per charter §2: bundle plan + ledger seeded, frontier review, THEN executors"*), and this document
   is the first half of that.
2. **This plan has passed frontier review.** Charter §2: proposals-first; §7.1's split exists
   precisely so a mechanism bundle is not judged on behaviour it was never wired to produce, and the
   converse holds — an activation bundle is not started on a plan nobody reviewed.
3. **The editor lease is held** for any Unity-mutating step (`Tools/session/lease.sh`), and the
   primary worktree's user-owned WIP (A2-003/005 at 1/3) is **preserved and reported, never fixed
   drive-by**.
4. **The v10 surface is re-measured at M0** rather than trusted from this document.

---

## 5. Gates, per milestone

| Milestone | Gate class (root contract §Gates) |
|---|---|
| M1, M2, M3, M4, M5 | `Runtime/**` + `Networking/**` → Roslyn ratchet vs baseline + EditMode/PlayMode + **A2-006 fingerprint byte-identical** + reddiff `SAME`/`IMPROVED` |
| M3, M5 | additionally: no file under `Assets/Scripts/Simulation/**` is modified — asserted by `git diff --name-only`, not by recollection |
| M6 | `Tools/**` → tsv lint if the graph changed; the analyzer's `--self-test` **proven red** before green; no Unity gate (the matrix runs built players, not the editor) |
| M7 | trace-registry closure (`registry.py`) + status drift check if a generated number moves |
| every milestone | test counts asserted **nonzero** (a filter matching nothing reports "0 failed"), and never green off a `clear_stuck` job |

**Host-mode editor evidence is developer convenience and never evidence** for any claim in this
bundle — which is more than usually load-bearing here, since M1 exists because host mode is where
the defect lives.

---

## 6. What this bundle deliberately does NOT do

1. **No `RemoteSnapshotBuffer`.** Charter §2 assigns it to **D-6**; R25 §3's D-6 row is where it
   lives. Confirmed, not re-litigated.
2. **No interpolation or extrapolation of remote avatars.** §C15.3 forbids remote gameplay
   prediction outright and confines smoothing to presentation with a declared horizon; the
   interpolation buffer is D-6's with the snapshot channel. D-3b predicts **the owner's own avatar
   and nothing else.**
3. **No Unreliable-delivery revisit** unless it is *measured here* — and even measured, the change
   is a `protocol-messages.tsv` delivery column, which is surface. M5's ledger recorded *"Reliable
   stands; D-3b may revisit with measurement"*; §8's OQ-B2 asks the review to reconcile that with the
   zero-atom pledge rather than letting an executor resolve it by writing code.
4. **No new diagnostic code, no new enum member, no new governed field, no new message.** §2's traps.
5. **No version spend, no staged apply script, no golden movement.** D-3b has no M6-equivalent by
   construction. If one becomes necessary, that is the POSTURE stop condition, and the correct action
   is to **stop and hand back**, not to write the script.
6. **No `FutureTicks` retune.** D-3 M2 spent it (8 → 12, measured against an observed max of 11) and
   POSTURE forbids retuning it outside D-3.
7. **No raising `MaxBytesPerSecond` or `BurstBytes`** (POSTURE: *"the frozen-clock derivation says
   they were never the constraint"*).
8. **No loosening of the B1 dirty-log gate or the integrity predicate** (R27bis riding instruction;
   POSTURE).
9. **No B2-3.** The separate-process attachment envelope is OQ-1 tripwire 2's precondition for D-3's
   *verdict*. D-3b names it and does not build it. §8 OQ-B10.
10. **No vehicle or driver prediction.** §C11's per-role prediction table has a `driver` row and
    §C15.1 confines `PlayerMotor.Tick` to *infantry avatars*; a vehicle integrator is its own
    locomotion under the same rule and is not this bundle's.
11. **No content-hash gating of a live connection.** POSTURE: the content hash is still not
    §C8-complete.
12. **No fix for `impaired-150`, and no fix for client-1's 0/48.** §3.7.
13. **No promotion of any `docs/proposed/**` file into `Assets/`.** A proposal is not an integrated
    phase.
14. **No edit to POSTURE, to any contract document, to a decided ADR, or to any deny-listed path.**
    §0.2's finding is *reported*, not applied.

---

## 7. Ownership, stated once so two files cannot disagree

C-D3-4/5 established one owner per decision, and D-3b adds a third party without adding a third
decider:

| Decision | Owner | D-3b's role |
|---|---|---|
| Is this correction a soft blend, a hard snap, or nothing? | **`CorrectionPolicy.Evaluate`** (`CorrectionPolicy.cs:417`) — escalate, never strand | the controller calls it and obeys |
| What tick do we restore to, how many ticks replay, is it an echo? | **`ReconciliationPlanner.Plan`** (`ReconciliationPlan.cs:173`) — arithmetic, not judgement | the controller calls it and obeys |
| Does the owner keep predicting when acknowledgements stop? | **`OwnerPredictionHistory`** (OQ-4: drop-oldest + report + degraded, never refuse) | the controller reports it |
| When does state actually move, and what is written to the trace? | **`OwnerPredictionController`** | this bundle |
| What the numbers must be | **the review** (§8) | this bundle asks |

This paragraph is to be restated at the head of `OwnerPredictionController.cs` in the same words —
a contradiction between two files is only prevented by each file naming the other as the owner.

---

## 8. Open questions for the frontier review

Every row is a question an executor **must not** answer, with the reason it cannot.

| # | Question | Why an executor cannot settle it |
|---|---|---|
| **OQ-B1** | **Correction cadence.** §C2's table says *"Owner correction rate — 60 Hz, owner only"*. Does the server send every tick unconditionally, or only when `MovementDivergence` exceeds a soft threshold? Unconditional makes silence unambiguous and feeds the planner's echo rung (`ReconciliationPlan.cs:173` rung 1) by design; divergence-gated spends far less but makes "no correction" mean either "converged" or "not sent". | It is a §C2 contract number weighed against a bandwidth ledger. The `bandwidth-budget.tsv` `message_type 5` row is **all-not-allocated** today, and filling it from whatever the code does is how a budget stops being one. Also a 16v16 arithmetic question (ADR-0004) that outruns one milestone's scope. |
| **OQ-B2** | **Reliable vs Unreliable on message 5.** M5's ledger recorded *"Reliable stands; D-3b may revisit with measurement."* The delivery column is part of the message row, which is **protocol surface** — so "revisit" is a version spend inside a bundle that pre-declares zero. Does D-3b (a) measure and defer the change to a later bundle, (b) get an explicit carve-out from the zero-atom pledge, or (c) not measure at all? | It decides whether the bundle can keep its defining constraint. An executor choosing (b) would spend a version POSTURE says means the design is wrong. |
| **OQ-B3** | **The Phase-1 `NetworkTransform`.** With prediction live, a server-authoritative `NetworkTransform` and a predicted `PlayerMotor` are two writers of the owner's transform (`PrefabForge.cs:803`/`:823-825`; `NetworkPlayerOwnership.cs:198-213`, `:1168-1172` *"PHASE 1 ONLY. Delete together with the owner-authoritative NetworkTransform when Phase 2 lands"*). Does D-3b disable it for the owner, delete it, or keep it for remotes only? | It changes a **forge-generated prefab** — a serial-only surface — and it retires a scaffolding whose remote-side replacement (`RemoteSnapshotBuffer`, §C15.3 interpolation) is **D-6's** and does not exist. Deleting it for remotes too would leave remote avatars with no position source at all. |
| **OQ-B4** | **The client session's execution mode.** `BindSessionCore` takes ONE `SimulationExecutionMode` for the session's lifetime (`SimulationHostBootstrap.cs:255-260`, `:342-355`), yet a predicting client's forward tick is `Prediction` and its replay is `Replay`, and landed systems gate on `!context.IsReplay` (`DamageEgressSystems.cs:41`, `:113`, `:206`; `CommitAdapterSystem.cs:136`, `:174`). Per-tick mode, or one mode plus a separate replay flag? | `SimulationExecutionMode` is a protocol-visible enum (`SimulationPrimitives.cs:179-185`) and `SimContext` is §C4's **fixed** capability set. Both answers touch a contract; one of them may cost an atom, which is the stop condition. |
| **OQ-B5** | **OQ-2's residual, now live.** `PlayerMotor.RestoreSimulationState` writes `_simulationTickCount = state.SimulationTick` (`PlayerMotor.cs:514`) — the **server's** per-process motor counter — into the client's motor, and OQ-2 ruled that field stays inside both `AppendExact` and `AppendDiagnostic`. After a snap the client adopts the server's counter; after replaying N ticks it reads server+N while the client had predicted past it. Is the post-correction counter defined by the correction, or re-derived locally? | OQ-2 ruled the field stays and cross-peer digest comparison is forbidden; whether a **correction may overwrite it** is the half that ruling did not reach. Getting it wrong makes every post-correction `ExactStateHash` disagree *by design*, which is indistinguishable from the divergence MH exists to detect. |
| **OQ-B6** | **The reconciliation queue's bound and overflow policy.** §C16 requires a bounded queue. Under `impaired-150` a Reliable 60 Hz stream accumulates. Drop-oldest-and-count (OQ-4's shape) or keep-newest-only (§C16's *"replaceable state"* reading, since a later correction supersedes an earlier one)? | It is the client-side twin of OQ-4 and needs the same kind of ruling. Keep-newest-only also interacts with the planner's echo rung — a superseded correction never seen is not an echo — so the two cannot be decided separately. |
| **OQ-B7** | **The eviction call's scope.** `EvictPendingAfter` is on the **session's** `CommittedEventLog` (`SimulationSessionCapabilities.cs:51`). On a predicting client, does one owner's rollback evict pending events for *every* entity in the session, or must eviction be scoped to the owner's entity? | Scoping a landed C4 structure is a design change, and `EVICTION_NOTE.md` rejects a parallel ledger *on sight* — so "add a per-entity index" is not an executor's call. The unscoped answer may also be correct (one predicting client, one rollback, one log), and saying which is a review judgement. |
| **OQ-B8** | **The client tombstone window's value.** It is pinned at 16 (`HealthTombstones.cs:106` → `SimulationEventKeys.cs:121` → `SimulationPrimitives.cs:223`) on server-correct reasoning. On a client the frontier lags by RTT, so the derivation should be *rollback depth + an RTT allowance* — but the measurement that would pin the allowance is the D-3 matrix **this same bundle builds**. Measured-later pin, or bounded over-provision now? | A circularity the review must break. It is also a §C2-adjacent budget number, and §C2 says no other document may redefine a window. |
| **OQ-B9** | **`command_accepted`, both halves.** (a) Should its `required_fields` be bumped to schema 4 declaring all fourteen (`trace-events.tsv:71` declares 7; `NetworkPlayerOwnership.cs:831-844` emits 14), so the D-1 regression cannot recur silently? (b) The restored `x/y/z` are `transform.position` read **inside the transport callback** (`:830`) — the exact read the row's own SCHEMA 2 note says was removed *"part of closing the §C16 residue"*. | (a) and (b) point opposite ways: making the fields **required** makes a §C16-questionable read mandatory. It is a live contradiction between a registry note and the tree, and D-3b is the bundle that makes §C16 ingress discipline load-bearing — so it must not resolve it by preference. |
| **OQ-B10** | **The verdict's envelope.** OQ-1 tripwire 2: *"B2-3's separate-process envelope must exist before D-3's verdict claims its envelope."* B2-3 does not exist in the tree. Does D-3b (a) build and run the matrix and stop at "measured, scope-bounded to B2-2's one-scene same-process evidence, envelope unclaimed", or (b) hold the verdict until B2-3 runs, or (c) does the review widen B2-2's authority a second time? | OQ-1's own answer names the reason: *"scope of an experiment's authority is a review judgement, not an implementation choice."* An executor choosing (a) would be writing the scope bound it is not allowed to write. |
| **OQ-B11** | **Does M2's client composition belong to D-3b at all?** §7.1 lists three contents; §0.1 measures a fourth (there is no client session, and the client's motor is switched off at `NetworkPlayerOwnership.cs:284`). Is the composition D-3b's, or does it deserve its own bundle with its own review — given that it is the first time a second authority value is exercised anywhere in the tree? | It is a scope question about a bundle boundary, which is what §7.1's split was for. An executor discovering it mid-M3 and absorbing it is precisely the failure §7.1 exists to prevent. |

---

## 9. Reporting obligations

1. **The three POSTURE corrections in §0.2** are reported to the user with their commit
   (`056c0af`) and file:line, and POSTURE is **not edited by this bundle**.
2. **The `command_accepted` §C16 contradiction** (`trace-events.tsv:71` vs
   `NetworkPlayerOwnership.cs:830`) is reported with OQ-B9 whether or not the review rules on it.
3. Every milestone's hand-back carries the surface fingerprint measured before and after, the test
   counts (nonzero, asserted), the reddiff verdict, the Roslyn ratchet delta, and the standard
   **"deliberately NOT in this commit"** paragraph.
4. **A refusal is a deliverable.** M2, M3, M4 and M5 each name what they refuse to and where it goes.
   A forced milestone is not a deliverable, and partial credit is the failure mode — M4's four-item
   bar in D-3a is the precedent.

---

## 10. FRONTIER REVIEW — 2026-08-09 — **APPROVE WITH RULINGS**

Reviewed by the frontier seat against the current tree (HEAD `3a14f8a`), with the §8 table taken
verbatim. Every open question is now ruled; §8 stands as the record of what was asked and why an
executor could not answer it. The bundle's zero-atom pledge is CONFIRMED as a hard constraint:
every ruling below was checked against it, and none spends.

| # | Ruling |
|---|---|
| **OQ-B1** | **Unconditional 60 Hz, owner only — §C2's number is the contract, not a starting point.** Silence becomes unambiguous and the planner's echo rung is fed by design. The `message_type 5` ledger row is filled FROM THE CONTRACT (rate = 60/s per owner, size = 85 + framing) as *allocated-by-contract, not-measured*; M6 measures. Divergence-gating is a future §C2 amendment — a design act, not a tuning knob. |
| **OQ-B2** | **(a).** D-3b MEASURES retransmission cost under impairment and DEFERS any delivery change to a later bundle's version spend. The zero-atom pledge is inviolate; measurement without change costs nothing. |
| **OQ-B3** | **Owner-side runtime suppression, remotes untouched, deletion deferred to D-6.** While the owner predicts, the predicted motor is the transform's only writer and the Phase-1 `NetworkTransform` is suppressed AT RUNTIME keyed on (ownership ∧ prediction enabled), with a two-writers test. Remote proxies keep it — their replacement (`RemoteSnapshotBuffer`, §C15.3) is D-6's and does not exist. Prefer the runtime mechanism; if a forge/prefab edit proves unavoidable, it is DECLARED in the milestone row before landing, never discovered after. |
| **OQ-B4** | **Reuse the existing per-tick `IsReplay` seam; the session's `SimulationExecutionMode` stays fixed for its lifetime.** The landed replay path already expresses per-tick replay against a fixed session mode, and every D-3a system gates on `context.IsReplay` — the client's rollback+replay rides the same seam. Any change to the `SimulationExecutionMode` enum or to `SimContext`'s capability set is a **STOP and re-review**, not an atom to spend. |
| **OQ-B5** | **The correction defines the counter.** A restore is wholesale adoption of the server's `MovementState` — `SimulationTick` included — and replay advances it deterministically from there; that is what makes post-correction state self-reproducible. Condition attached: **`MovementDivergence.Measure` must not read `SimulationTick`** (verify; if it does, fixing it is a behavioural zero-atom change in M3). Cross-peer digest comparison stays forbidden, restated at the restore site. |
| **OQ-B6** | **Keep-newest-only — a depth-1 latest-wins slot, per §C16's replaceable-state reading.** A superseded correction is counted (instance state, the `UnackedOverflowCount` pattern — no new event, no new code) and never processed; it is not an echo, and the echo rung is anchored on the last-APPLIED tick, which supersession does not disturb. OQ-4's principle carries: report, never refuse, never strand. |
| **OQ-B7** | **Unscoped is CORRECT while exactly one entity predicts** — on a predicting client, every pending event in a rolled-back range is owner-sourced, so session-scope and owner-scope coincide. The single-predictor assumption is PINNED (a test + a doc line at the call site naming the re-review trigger: any second predicted entity — including predicted projectiles — reopens this question before it lands). No per-entity index; the parallel-ledger rejection stands. |
| **OQ-B8** | **Bounded over-provision now, measured re-pin later.** The client tombstone window = **2 × `RollbackRetentionTicks` = 32 ticks**, a Runtime static property, documented PROVISIONAL-OVERPROVISIONED with this derivation: rollback depth (16) + an RTT allowance the impaired-150 envelope bounds at ~9–10 ticks, rounded up to the doubling. M6 measures the true envelope; a later bundle re-pins from data. This is R27 §3's assigned generalization, not a §C2 window redefinition. |
| **OQ-B9** | **Fix the site, then make the fields required — in that order.** First establish where the emission actually runs (the staged-commit path vs the transport callback proper). If it is the sim-side staged-commit, the read is already legitimate: bump `command_accepted` to schema 4 with all fourteen fields REQUIRED and REWRITE the registry note to name the legitimate site (the current note describes a removal the tree undid — the contradiction dies either way). If it is genuinely inside the transport callback, MOVE the sampling to the staged-commit point, then bump. Making fields required is the recurrence guard the D-1 regression lacked; making them required while the read is illegitimate is forbidden. Owned by M7. |
| **OQ-B10** | **(a), and the scope sentence is written HERE so no executor writes it:** *"Measured under this preregistration; envelope bounded by B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3."* That sentence goes in the matrix result doc verbatim. B2-2's authority is not widened a second time; the verdict is not held hostage to B2-3's schedule. |
| **OQ-B11** | **M2 stays in D-3b** — an explicitly reviewed widening, the C-D3-3 precedent: the failure mode §7.1 guards against is *silent mid-milestone absorption*, and a pre-declared, reviewed, refusal-capable row is its opposite. Order pinned: M1's guard is green before M2 composes anything, and M2's acceptance includes the guard FIRING against a deliberately miscomposed client session. If M2 proves too big, it refuses honestly to its own bundle with findings — the M4 precedent. |

**Conditions:**
- **C-B1** — M1's planted red must fail for the RIGHT reason (the guard detecting a registered
  prediction path), and is removed only by the guard passing against a real miscomposition
  fixture. A vacuous pass is the failure mode M1 exists to prevent.
- **C-B2** — POSTURE's stale instrument rows (three of four, discharged at `056c0af`) are
  corrected by the COORDINATOR at bundle opening, and M7 is re-scoped to what actually remains:
  the `impaired-150` shutout as the matrix's first target, and OQ-B9's site-then-schema fix.

*Executors: Opus. Reviews: frontier seat. Milestones land serially, M0 first. A version spend
appearing anywhere in this bundle means the design is wrong — stop and hand back.*

---

## 11. FRONTIER REVIEW ADDENDUM — 2026-08-09 — OQ-B12, raised by M4's honest refusal

**The finding (M4 executor, verified against the tree, not relitigated here):** three independent
tick counters exist — (1) server sim tick, (2) the client's command stamp (the estimator's view of
NGO server time, rebased into (1) on the server by `PlayerCommandIngress._tickBase`, rebase-once),
and (3) the client's own sim tick, which keys M3's history. The correction carries (1); nothing
maps (1)→(3); the server cannot know (3). Wiring `BindOwner` live as-is would hard-snap every tick
at 60 Hz (rung 1, history never holds the tick) — server-authoritative movement with RTT input
latency, the momentum regression CLAUDE.md forbids quietly landing — with an occasional
*accidental* in-window match restoring the owner to an unrelated tick, which is silent corruption
rather than loud failure. The three candidates the executor named each carry a real defect:
(D) re-keying the history by command stamp breaks append-once-forward under estimator slew;
(C) sequence-keyed addressing is ambiguous under §C16 hold-last-input fills (sequences repeat);
(B) a client-side base estimator is new machinery D-3b does not have.

**RULED — composed (D′), as DIRECTION, gated on a premise-verification recon before any
implementation:**

1. **The wire value moves into the owner's command-tick space.** The server applies the ingress's
   existing per-client inverse rebase (the constant established at rebase-once) before publishing
   `AuthoritativeTick`. The LAYOUT is unchanged — same uint32, same codec, same blessed goldens —
   and the field's SEMANTIC anchor is re-documented at `OwnerCorrection.AuthoritativeTick` (a
   wire-interpretation act this review takes explicitly, per the charter's escalation rule; the
   field is consumed by the owner and no one else, so owner-space expression is coherent).
2. **The client RECORDS its own correspondence instead of deriving it**: at each predicted tick the
   history entry carries the (local tick, command stamp, sequence) triple actually applied —
   instance state, zero atoms. Slew makes the pairs non-affine; recorded pairs do not care.
3. **Addressing**: look up by stamp; cross-check the found entry's sequence against
   `LastAcceptedSequence`. `historyHoldsAuthoritativeTick` := stamp found; `sequenceMatchesHistory`
   := found entry's sequence equals the published one. Rung 3 (`CorrectionSequenceMismatch`)
   thereby regains its true meaning — a slew-boundary or accounting error surfaces as a DETECTED
   mismatch, never as silent mis-addressing — and not-found feeds rung 1 honestly.
4. **Premises the recon must verify against the tree before an implementation executor starts**:
   (a) the rebase really is once-per-client-per-session — nothing re-rebases on drift;
   (b) every client prediction consumes a recordable stamp, including under §C16 hold-last-input;
   (c) slew produces at most local repeat/skip of stamps, and the failure mode at a slew boundary
   is a rung-3 mismatch, not a plausible wrong entry;
   (d) the inverse mapping is available (or derivable) on the send path without touching
   `Assets/Scripts/Simulation/` surface.
   **If any premise fails, STOP — full (C)+(B) hybrid design review, no improvisation.**

**Side rulings, same review:** `OwnerCorrection.cs:62`'s doc line (which now understates the
per-tick pairing M4's send side implements) is corrected in the same change — doc-only, zero
atoms. The `trace-events.tsv` `correction_received` status flip `planned`→`emitted` is APPROVED as
a declared delta of the server-send commit — the send half makes it genuinely live, and its own
row note pre-stated the condition. **The send half lands LIVE, not dark**: ~60/s enqueued-but-
unapplied corrections per client (superseded count climbing, bounded) is the OQ-B2 measurement
surface and the truthful precondition for M6's matrix; darkening it would make the matrix measure
a configuration nothing ships.

**Row 4 splits**: the server half keeps row 4 (validation deferred until the editor frees); the
activation half becomes **row 4b**, gated on this ruling's premise recon — `BindOwner` live wiring,
`SubmitCommand`, owner motor re-enable, and OQ-B3's two-writers suppression land TOGETHER with the
(D′) addressing, because each without the others is the strictly-worse free-running state M4's
hand-back names.

---

## 12. FRONTIER REVIEW — 2026-08-09 — OQ-B12bis: (D′) is SUPERSEDED; the STOP gate fired and worked

The §11 ruling pre-registered four premises and a STOP condition. The recon **falsified premise
(c)**: §C16 hold-last-input produces consecutive history entries with the SAME stamp and the SAME
sequence (`OwnerPredictionController.cs:428` — the held tick reuses the previous `PlayerCommand`
struct, no restamping), so the sequence cross-check cannot discriminate between them and a
plausible wrong entry is silently addressable — the exact failure class §11 claimed to eliminate.
Worse, the recon found the dominant source of tick-space non-affinity is not the estimator at all:
`SimCommandQueue.cs:382` applies a late-but-in-window command at the CURRENT server tick, not its
stamped one, so the `T ↔ T−base` identity §11 leaned on breaks in routine operation. **(D′) is
dead. Recorded here, superseded, not edited away.**

**RULED — OQ-B12bis, pure sequence-keyed addressing with the ≤-newest resolution rule:**

1. **The wire changes NOT AT ALL.** `AuthoritativeTick` keeps its server-space meaning and serves
   exactly what M3 already uses it for: the opaque, monotonic echo anchor. No rebase, no inverse,
   no re-documentation of the field. `LastAcceptedSequence` (= Q, the per-tick APPLIED sequence
   M4's send side publishes) becomes the sole addressing key — which is §C15/§C16's own wording:
   *"the last accepted command sequence, so the client knows exactly what to replay from."* The
   design's text always said the sequence is the replay anchor; the tick never was.
2. **The resolution rule: L\* := the NEWEST local history entry whose applied sequence is ≤ Q**
   (SequenceMath ordering; entries already carry the whole `PlayerCommand`, so no new field —
   recon (f)). Restore the correction's `MovementState` at L\*, rewrite, replay `(L\*, newest]`
   through the landed M3 machinery, which stays tick-keyed beneath — it is simply FED a local
   tick found by sequence.
3. **Why ≤ and not =.** (i) Holds: entries repeating Q span consecutive local ticks; NEWEST-with-Q
   is the client's final Q-application state — the right comparison point, and any off-by-hold
   difference between how long each side held Q is GENUINE divergence, measured honestly and
   blended/snapped by the ladder, not an addressing error. (ii) The mirror hazard recon (b)
   found — a command SENT but never locally predicted because two sends beat one sim tick —
   dissolves: Q-not-recorded falls through to the nearest earlier entry, adopts the server's
   Q-state there, and replays the recorded > Q commands, which is exactly the correct
   convergence. What §11 would have answered with a rung-1 hard snap at the clock-beat frequency
   is normal operation under ≤.
4. **The ladder's rungs keep true meanings.** Not-found (even the oldest retained entry is > Q):
   rung 1, `rollback_history_exhausted`, honest — grow the history. Q AHEAD of the client's own
   newest authored sequence: rung 3, `correction_sequence_mismatch`, honest — the server claims a
   command the client never sent; fix command accounting. Echo: unchanged, anchored on
   `AuthoritativeTick` in server space.
5. **Standing preconditions from recon (a), named as row-4b items:** the ingress must REFUSE to
   latch `_tickBase` from an unbound tick source (`ServerSimTick()` returning 0 currently latches
   a garbage base forever — a latent production bug, zero atoms, Networking); and
   ownership-change remains a named tripwire (no such path exists today; if one ever lands, a
   fresh estimator against a latched base breaks the pairing — re-review before landing it).
6. **(B) is unnecessary.** No client-side base estimator; no new machinery. Zero atoms throughout;
   `Assets/Scripts/Simulation/` gains at most a read-only newest-≤ lookup method on the history
   (methods are not surface), or the scan lives on the controller — implementer's choice, argued
   at the site.

Row 4b's unit is restated under this ruling: the ≤-newest addressing + live `BindOwner`/
`ReleaseOwner` + `SubmitCommand` + owner motor re-enable + OQ-B3 two-writers suppression + the
tick-base latch guard, ONE unit, refusal seam intact. The §11 premise-gating pattern is retained:
this ruling's own load-bearing claims — the ≤ rule's convergence under holds/fills/mirror-beat —
must be pinned by EditMode tests BEFORE the live wiring lands, so a falsified claim stops the unit
rather than shipping inside it.

---

## 13. OQ-B13 — the absorbing exhausted-snap loop (M6's measured defect), RULED 2026-08-10

**The finding (result doc §2, quantified):** rung 1 is an absorbing state. The snap arm pairs
`RestoreAuthoritative` with `_history.Reset()` (§C5's pairing, `OwnerPredictionController.cs:695`);
post-reset the oldest retained sequence is the newest authored; Q trails authorship by the
wire+apply lag (measured 4–8 ticks, mode 7, never ≤ 0, n = 3,289 on clean-20 loopback); OQ-B1's
unconditional 60 Hz stream delivers the next correction after ONE tick of regrowth. `≤`-addressing
therefore finds nothing, rung 1 snaps, the snap resets — a 60 Hz exhausted-snap loop at ~0 m that
one hard snap engages permanently. Every M6 condition including clean-20 ran inside it
(applied/received 0.96–0.99, wholly `rollback_history_exhausted`); impairment *inverted* it
(impaired-20: 0.12 — loss opens regrow gaps ≥ lag), which is the mechanism's own signature. M4b's
connect burst was soft-only (no reset), so the latch was latent in the landed evidence, not absent.

**Candidates weighed, two rejected with the hazard named:**

- **(B) seed-only** — after reset, seed one entry at the adopted state carrying Q. REJECTED: the
  next corrections (Q+1 … Q+lag) all resolve to the seed, whose state is the server's tick-T
  state; at speed the comparison is stale by up to `lag` server ticks (~0.8 m/tick at ski speed),
  manufacturing threshold corrections out of the fix itself.
- **(C) post-reset addressing amnesty** — treat Q ≤ the adopted sequence as echo. REJECTED: it
  widens rung 1's echo semantics (§12(4) anchors echo on `AuthoritativeTick`, deliberately), and
  it answers None to corrections that may carry REAL divergence during the amnesty window —
  a false-echo is the planner lying about having measured something.
- **(A) anchored re-record — RULED.** The exhausted snap becomes a rollback anchored at the wire
  state, using the machinery the non-snap arm already lands: BEFORE `Reset`, harvest the retained
  in-flight `(command, sequence)` pairs with sequence > Q, newest-most `MaxRollbackTicks` of them
  (COMPOSED off the const — the value does not move); `RestoreAuthoritative`; `Reset` (the §C5
  pairing stands — branch grace resets, budget tallies survive); re-drive the harvested commands
  through the SAME seam `Replay` uses (`ApplyCommand` → `BeginExternalTick`/`Tick ×substeps`/
  `EndExternalTick`) and `Append` each re-record into the fresh history with its harvested
  sequence under synthetic contiguous tick keys ending at the current client tick. The next
  correction (Q+1) then resolves its own sequence EXACTLY, and the ladder answers rung 0 unless
  divergence is real. The loop dissolves by construction, not by tuning.

**Why (A) is expressible at zero atoms, and the refusal seam if it is not:** the harvest needs
only `OldestTick`/`NewestTick` + `TryGetSlot` (command carries its own sequence) and the
re-record needs only `Append` — all landed `OwnerPredictionHistory` API. The scratch buffer is a
Runtime instance field sized by the const it composes. **If any part cannot be expressed without
editing `Assets/Scripts/Simulation/**` or minting a const/enum/field, the executor STOPS and
hands back with the finding — that is a design gap, not an implementation detail.**

**Bounded honesty at depth:** when the gap Q→newest exceeds `MaxRollbackTicks`, only the newest
window is re-recorded; corrections naming older sequences still exhaust and re-anchor. Under
sustained ≥150 ms impairment that is OQ-4's ruled server-authoritative degradation, measured not
masked. The steady-state gap is the measured lag (4–8), well inside 16.

**Pre-pinned before wiring (the §11/§12 premise-gating pattern, retained):** the absorbing-state
regression pin must FAIL against the pre-fix controller (C-B1 discrimination discipline) before
the fix lands, in the same change.

**Measurement:** rebuild players, re-run the matrix under the SAME frozen preregistration
(`prereg_sha256` unchanged — the experiment is unchanged; the program is not) into
`Artifacts/d-3-prediction-matrix-r2/`, new manifest, executable hash recorded; result document
`docs/MULTIPLAYER_D3_B1_RESULT_R2.md`, §0's sentence verbatim first, with a header recording why
an R2 exists. R1 stays frozen as the defect's record. The §6 soft-position pin is NOT re-opened by
R2 (M6 recorded branch D3 with its caveat; a later bundle re-pins — unchanged).

**Pre-declared atoms: 0.** Ledger row 6b carries the milestone.

---

## 14. RESIDUAL-FINDINGS RULING — 2026-08-12 — row 8 opened: ATTRIBUTION BEFORE ANY FIX

**Standing.** R2 (frozen) closed row 6b and left three findings its own §10 assigns *"to the next
pre-declared row, with this table as its evidence"*: (1) all eight conditions breach
`hard_snaps_per_ten_player_minutes` (43–50/condition, p50 exactly 15.54 m everywhere, maxima
1,366–1,579 m); (2) all eight breach `soft_corrections_per_second` (3.75–3.97/s clean, velocity-
threshold majority 744–811/condition); (3) §6's D2 branch — RE-PIN INSUFFICIENT, 0.25 m stays
PROVISIONAL. The user delegated this ruling in chat (2026-08-12); it is exercised here by the
frontier seat, inside the lane's standing constraints — nothing below needs an atom, a golden, or
a deny-listed path.

**Coordinator recon (disclosed as recon, not attribution — one run, `clean-20-01`, read-only):**

- **Hard snaps decompose entirely into scenario mechanics in the sampled run.** Client-1's eight:
  a connect-burst `rollback_history_exhausted` cluster at t≈0.59–0.64 s (1,326.72 m — the B1 spawn
  placement — plus two zero-magnitude follow-ups); one course placement (478.44 m, coincident with
  `b1_course_setup`); one combat placement (1,528.74 m); two post-teleport settlement snaps
  (15.71 m and 15.54 m, 13 and 29 ticks after the combat placement); one attachment-hard at
  0.24 m. Client-2 matches the shape. **Zero candidates for genuine in-course misprediction in the
  sample.** The constant p50 = 15.54 m is the settlement class: a fixed scenario geometry, which is
  why it cannot move with RTT.
- **The soft velocity population is magnitude-locked at one tick of jet acceleration.** n=120
  velocity softs on client-1: p5 0.537 / p50 0.542 / p95 1.818, dominated by 0.536–0.542 — and
  0.5417 = 26 × √(1+0.75²) / 60 exactly: Light armor `jetThrust: 26` with
  `jetDirectionalFactor: 0.75` (`Assets/Resources/Data/Armors/Light.asset:24,26`) integrated for
  ONE 60 Hz tick. The soft-velocity threshold is 0.5 m/s
  (`SandboxSimulationSessionInstaller.cs:151`), 8% below it. The gravity-only analogue is
  9.81/60 = 0.163 m/s — sub-threshold, silent. Structure matches: a 95-consecutive-tick chain
  (ticks 989–1083) rides a sustained detached jetpack climb (speed 51→82 m/s, y monotone rising);
  singletons elsewhere pair with short jet taps. **Working hypothesis H-soft: the compared server
  and predicted states are systematically ONE TICK apart; the bias is invisible below threshold
  except under sustained thrust, where Δv/tick = 0.5417 > 0.5 fires every tick.** The position-soft
  stream (p50 0.278 vs 0.25 threshold) is plausibly the integral of the same bias at speed —
  correlated, not yet attributed.
- **Ambient observation, classified not chased:** `command_rejected` = 19,401 at clean-20-01,
  every one `command_duplicate`, ≈3× the accepted count — consistent with deliberate send-side
  redundancy, but no doc line was located naming it. Row 8 reports the ratio per condition and
  classifies it; it does not touch the send path.

**RULED — row 8 is ATTRIBUTION ONLY, formal, over ALL R2 artifacts:**

1. **A planted-fixture analyzer** — `Tools/analyze-d3-attribution.py`, stdlib-only, JSON out with
   top-level `verdict`, exit 0/1/2, `--self-test` proving every verdict reachable in BOTH
   directions before the real read (repo convention: prove it red first). It classifies every hard
   snap in every counted R2 run into: connect-burst / placement-coincident / post-placement
   settlement / attachment / **unexplained**, and measures the fraction of velocity softs within
   ±0.02 of the one-tick thrust bias 0.5417, per condition.
2. **Pre-registered readings, so the analyzer cannot be steered after the numbers exist:**
   `unexplained_hard == 0` across all runs ⇒ the hard-budget breach is **scenario-harness-driven**
   and the budget row is re-read against gameplay-shaped evidence in a later bundle;
   `unexplained_hard > 0` ⇒ genuine misprediction exists and the fix row inherits those events as
   its fixtures. Thrust-bias fraction ≥ 0.6 in every condition ⇒ H-soft **dominates** and the fix
   row targets the one-tick comparison offset; < 0.6 anywhere ⇒ H-soft is partial or wrong, and
   the residue is characterized before any fix is proposed. Either direction is a valid result;
   exit 1 (hypothesis refuted) is a measurement, not a failure to run.
3. **Deliverables:** the analyzer + self-test, `docs/MULTIPLAYER_D3_ATTRIBUTION_RESULT.md`
   (FROZEN on landing, same discipline as the R-docs), ledger row 8 measured, POSTURE updated.
4. **NOT in row 8, refused by pre-declaration:** any fix; any threshold, budget or tuning move
   (0.25 m stays PROVISIONAL; 0.5 m stays where it is); any Unity mutation (the row needs no
   editor, no lease, no rebuild); any scenario-geometry edit (the preregistration's harness stays
   comparable); any matrix re-run; the server-boot-freeze diagnosis (its own task, already filed).
   **The fix is row 8b, pre-declared only after row 8's result doc freezes, with the mechanism
   named at file:line.** A fix proposed from an unfrozen attribution is the exact
   plausible-but-unmeasured failure this lane exists to prevent.

**Pre-declared atoms: 0.** `Tools/**` and `docs/**` only; the surface cannot move because nothing
under `Assets/` is touched.

---

## 15. ROW 8b RULING — 2026-08-12 — the one-tick phantom is a CADENCE SPLIT; mint on the sim tick

**Standing.** Row 8 froze with verdict `attributed`
(`docs/MULTIPLAYER_D3_ATTRIBUTION_RESULT.md`): 72–77% of velocity softs sit within ±0.02 of
0.541667 m/s = one 60 Hz tick of Light jet acceleration. §14.4 permitted a fix row only after that
freeze, with the mechanism named at file:line. It is named here. Ruling exercised by the frontier
seat under the user's in-chat delegation (2026-08-12).

**The mechanism, at file:line.** Commands are MINTED on the transport clock and PREDICTED on the
sim clock, and those are different metronomes on the same machine:

- `NetworkPlayerOwnership.OnClientNetworkTick` (`:388-392`) rides `NetworkTickSystem.Tick` and
  calls `SendOneCommand` (`:424`), which mints `++_nextCommandSequence`, stamps via the estimator,
  pushes send history, AND feeds the controller (`:487-488`).
- The controller consumes at the SIM tick (`OwnerPredictionController.Tick` step 4, `:505-522`),
  driven by `SimulationHostBootstrap`'s own Update accumulator.
- Both clocks catch up in PER-FRAME BURSTS (measured, `clean-20-01` client-1: sim ticks 105-107
  inside 60 µs, then sends seq 4-6 inside 40 µs). A frame with more sends than sim ticks
  OVERWRITES the staged slot (`SubmitCommand` `:460`, latest-wins — the sequence is sent, never
  predicted); a frame with more sim ticks than sends HOLDS (`:505-515` — one sequence predicted
  twice). `SendOneCommand`'s own comment (`:483-486`) declares the fall-through "ordinary rather
  than a fault".
- Under ≤-addressing both beats pair the server's post-Q state with a client entry ONE SIM TICK
  away in integration time (§12(3)(ii) verified the restore/replay ARITHMETIC — each command
  composes exactly once — but the divergence MEASURE at `Reconcile` `:600-604` compares the
  time-skewed pair). The phantom |Δv| = accel × 1 tick: jet thrust 0.5417 > threshold 0.5 fires;
  gravity 0.163 stays silent. This reproduces every attribution number, including the 95-tick
  chain (a sustained beat stretch) and the position-soft population (integral, threshold 0.25).

**RULED — (A) mint on the sim tick, ship on the network tick.** §C15's "one command per tick" is
made structural instead of statistical:

1. The controller gains a **command-source seam** (a Runtime delegate, installed at `BindOwner` by
   `NetworkPlayerOwnership`): at Tick step 4, when no staged command exists, the controller PULLS
   a freshly minted command instead of holding — sampling input, consulting the estimator, minting
   the sequence, pushing send history — so **every minted sequence is predicted exactly once, by
   construction**. The hold arm remains as the fallback for a null/refusing source (harness,
   pre-bind, disconnect).
2. `OnClientNetworkTick` stops minting and only SHIPS the current send-history packet (the landed
   4-command redundancy already makes a repeated ship a no-op at the ingress dedup register —
   measured: `command_duplicate`/accepted = 2.998, the machinery is hot and gated).
3. **The wire changes NOT AT ALL**: same packet, same stamps' semantics, same estimator, same
   redundancy depth, same ingress. Zero atoms; `Assets/Scripts/Simulation/**` untouched except —
   if the delegate signature demands it — nothing: the seam lives in Runtime/Networking.

**Rejected with the hazard named:** (B) skip the ladder on non-exact pairing — makes the
controller re-decide what `CorrectionPolicy` owns (the §7 ownership table), and leaves genuine
divergence unanswered for the whole skew window; (C) integrate the skew out of the measure — new
arithmetic on the hot path whose failure mode is silent mis-measurement, the exact class §11's
STOP killed.

**Pre-pinned before the fix lands (the §11/12/13 premise-gating pattern, retained):** an EditMode
pin must reproduce the phantom AGAINST THE PRE-FIX CONTROLLER — drive a send-outruns-sim beat
under constant acceleration, assert the measured divergence equals one tick of that acceleration
(C-B1 discrimination: red for the right reason) — and the same pin must read ZERO phantom
post-fix, in the same change. A hold-beat twin covers the other direction.

**Measurement.** After the fix: EditMode/PlayMode + ratchet + byte-identical fingerprint, then
matrix **R3** under the SAME frozen preregistration into `Artifacts/d-3-prediction-matrix-r3/`,
result `MULTIPLAYER_D3_B1_RESULT_R3.md`. Pre-registered expectation: clean soft rates fall from
3.75–3.97/s to ≤ 2.0/s (the budget), the thrust-bias fraction collapses, hard-snap counts stay at
their scenario-driven values (this fix does not touch teleports). If the rate does NOT fall, the
attribution missed a second mechanism — the result reports it and row 8b does not claim the
budget.

**Pre-declared atoms: 0.** Runtime + Networking only. Ledger row 8b carries the milestone.

---

## 16. ROW 9 RULING — 2026-08-12 — SERVER-HALF RECON: application-tick skew, characterized before any fix

**Standing.** R3 (frozen) refuted row 8b and pre-declared its successor's first deliverable in §4.4:
*"characterize the application-tick skew (stamp vs applied tick distribution, per condition, from
existing traces …) and the attach-edge phase sensitivity, BEFORE any new fix is proposed."*
POSTURE's NEXT restates it. Row 9 is that recon, RECON ONLY, opened under the user's standing
continuation instruction — it exercises a mandate already frozen into R3, decides nothing new, and
any FIX row remains gated on its own ruling (R3 §4.4's warning stands: an ingress-schedule change is
§C16 surface-adjacent).

**Disclosed recon (read-only, six runs probed across R2/R3 before this section was written —
§14's precedent):** the join needed is not `command_accepted.delta` alone. The exact per-tick
applied sequence is already delivered to the client at 60 Hz: `correction_received` carries
`(tick, seq)` where `seq` is the sequence the applier ACTUALLY APPLIED at that authoritative tick
(the M4 seam move, `NetworkPlayerOwnership.cs:1288-1310`, emitted `:1391/:1401`), and
`command_sent` (`:490`) carries each sequence's client stamp tick. **applied-skew(T) = T −
stamp(seq applied at T)**, computable per tick with zero unjoined events in every probed run.
Findings the formal read must confirm or refute over ALL counted runs:

- **R2 is PHASE-LOCKED everywhere probed.** clean-100-01: off-mode skew 0 of 3,289 ticks;
  impaired-150-01/02: 0 of 3,287 / 3,272. The per-run mode (−20…−32) is the connection-time
  tick-space bridge, constant within a run. Applied sequence advances by exactly 1 per tick.
  The due-now seam (`SimCommandQueue.cs:377-443`: a due command applies at the CURRENT tick,
  never its stamped one) is QUIESCENT in R2 because commands arrive EARLY — admission margin
  `delta` p50 = +4 (clean-50-01: 3,226 of 3,278 at exactly +4).
- **R3 storm runs OSCILLATE; R3 quiet runs are R2-indistinguishable — same build.** clean-50-01
  (914 attachment corrections): 27% of ticks off-mode (dev −1: 64 / 0: 2,387 / +1: 821), applied-seq
  steps 0 (hold) ×405 / 2 (skip) ×391 — hold/skip beats; admission delta −1/−2: **every command
  arrived late, due-now application was in routine control.** clean-100-01 (0 attachment
  corrections): phase-locked, delta +3…+5. impaired-100-01 (867 att): 1,292 ticks off-mode, same
  hold/skip shape. The 8b mint change made the stamp's arrival margin bimodal per run; where the
  margin went negative, the input phase oscillated and attach edges phase-flipped — the storm.

**RULED — row 9 is a formal, planted-fixture characterization over ALL counted runs of BOTH
matrices (R2 and R3, 24 runs each, calibration excluded), per client:**

1. **`Tools/analyze-d3-serverskew.py`** — stdlib-only, JSON out with top-level `verdict`, exit
   0/1/2, `--self-test` proving every verdict reachable in BOTH directions before the real read.
   Per (run, client): applied-skew distribution (mode, off-mode fraction, deviation histogram),
   applied-seq step decomposition (holds / skips / never-applied sequences), admission `delta`
   distribution (p50, negative fraction) from `command_accepted` joined by cid, `command_missing`
   fill counts by arm, attachment-correction count (`correction_applied` reason
   `correction_attachment_threshold`, any blend), and the conditional attachment-correction rate
   on off-phase vs in-phase ticks (reported, no threshold).
2. **Pre-registered readings, fixed here before the full read:**
   - **S1 (R2 baseline lock):** every counted R2 (run × client) has off-mode applied-skew
     fraction ≤ 0.01 AND attachment-correction count ≤ 10. A counterexample means the oscillation
     is not 8b-specific and the standing tree is already exposed — reported, not fixed.
   - **S2 (oscillation ⇔ storm, run-level):** classify each R3 (run × client): STORM =
     attachment corrections ≥ 100, QUIET = ≤ 10, GRAY otherwise (reported, refutes nothing, but
     any GRAY is flagged). Every STORM has off-mode fraction ≥ 0.05; every QUIET ≤ 0.01.
   - **S3 (admission-margin mechanism):** every R3 STORM (run × client) has admission `delta`
     p50 ≤ 0; every R3 QUIET and every R2 (run × client) has `delta` p50 ≥ +1.
   - All three hold ⇒ verdict **`characterized`**, exit 0: the server half is NAMED — due-now
     application driven by negative stamp-arrival margin, phase oscillation as hold/skip beats,
     attachment storms as its attach-edge expression. Any counterexample ⇒ verdict **`residue`**,
     exit 1 — a measurement, not a failure to run. Missing inputs / zero events ⇒
     `could-not-run`, exit 2 (a zero-event read is never a pass).
3. **Deliverables:** the analyzer + self-test, `docs/MULTIPLAYER_D3_SERVER_RECON_RESULT.md`
   (FROZEN on landing), ledger row 9 measured, POSTURE updated.
4. **NOT in row 9, refused by pre-declaration:** any fix (the ingress schedule and the mint/ship
   cadence both wait on a ruling that cites this result); any threshold, budget, or tuning move;
   any Unity mutation (no editor, no lease, no rebuild); any matrix re-run; any edit to either
   frozen R-doc. The R3 build-config caveat is carried, not resolved: row 9 reads existing
   artifacts only.

**Pre-declared atoms: 0.** `Tools/**` and `docs/**` only; the surface cannot move because nothing
under `Assets/` is touched.

---

## 17. ROW 10 RULING — 2026-08-12 — mint-and-ship as ONE EVENT on the sim tick; the network tick becomes the stall fallback

**Standing.** Row 9 froze with verdict `residue`
(`docs/MULTIPLAYER_D3_SERVER_RECON_RESULT.md`) and its §4 names exactly what a successor fix may
cite: the margin cliff is **p50 ≤ +1 ⟺ phase oscillation, 48/48 R3 rows, zero overlap** (§4.2 —
locked rows p50 +3…+6, oscillating −1…+1); **8b failed for a MARGIN reason, not a cadence
reason**, and a successor cadence fix must **PRESERVE ARRIVAL HEADROOM** (the estimator's lead vs
the drain boundary), not merely unify clocks. R3 §4.4's warning is restated and OBEYED: this row
touches **no ingress schedule and no server file** — nothing §C16 surface-adjacent moves. Ruling
exercised under the user's standing in-chat delegation (2026-08-12, this session — all approval
authority delegated for the continuation).

**The margin mechanism, named at the seam.** 8b split the mint from the ship: `MintCommand` ran
inside the sim tick (the controller's pull) but `ShipCommandPacket` waited for the NEXT
`NetworkTickSystem.Tick`. Both clocks are 60 Hz, so their relative phase δ ∈ [0, 1) tick is a
per-connection constant — every command's wire departure was delayed by the SAME δ relative to its
stamp, run after run. That is R3's per-run bimodality (result §4.2: margins went bimodal PER RUN):
runs whose baseline margin sat near the cliff lost the δ and crossed it; fat-margin runs never
noticed. The standing (R2) tree never has this delay because `SendOneCommand`
(`NetworkPlayerOwnership.cs:424-514`) mints and ships in the SAME call — stamp and wire departure
are one event, microseconds apart. THAT is the preserved quantity the recon demands, and 8b's real
fix (every minted sequence predicted exactly once) never required giving it up.

**RULED — (A″) ship at the mint, hold the seam:**

1. **8b's seam returns verbatim** (it was reverted as a unit; its cadence half was never refuted):
   the `OwnerCommandSource` pull at Tick step 4, the `MintCommand`/`ShipCommandPacket` split, the
   staged-push-wins rule, the hold arm as the refusing-source fallback, and the
   `D3bCommandCadenceTests` pins including the phantom equation.
2. **THE CHANGE FROM 8b:** the pull's mint **ships in the same call** —
   `TryMintPredictedCommand` mints AND ships before returning. Mint→ship latency is zero **by
   construction**, restoring R2's stamp-to-departure relation exactly; the only remaining
   difference from R2 is which intra-frame moment the (mint+ship) pair occurs at, which shifts
   stamp and arrival TOGETHER and therefore cancels in the admission margin.
3. **The network tick becomes the stall fallback:** while prediction mints,
   `OnClientNetworkTick` ships the held history ONLY if no ship has occurred since the previous
   network tick (a sim stall — `timeScale` wedge, accumulator starvation — then reads on the
   server as held redundancy plus `command_missing` fills, the honest description; 8b's ship
   semantics, now gated). A healthy steady state sends exactly one packet per minted sequence —
   the R2 rate, no doubling. Non-predicting compositions keep the pre-8b mint-and-ship
   byte for byte (the 8b arm, unchanged).
4. **The wire changes NOT AT ALL:** same packet, same stamp semantics, same estimator, same
   4-command redundancy, same ingress. Zero atoms; `Assets/Scripts/Simulation/**` untouched;
   no server-side file in the diff.

**Rejected with the hazard named:** (B) compensate 8b's delay by widening the estimator's lead —
a stamp-semantics move, `FutureTicks`-adjacent (POSTURE forbids a retune outside a D-3 data case,
and the recon shows the loss was HEADROOM, not lead — adding lead would trade the deficit for
future-window rejections); (C) fix the server instead (apply late commands at their stamped tick /
widen the drain) — §C16 surface-adjacent, its own ruling, and the recon proves the seam QUIESCENT
at margin ≥ +3: restore the margin rather than re-engineer a seam that behaves; (D) leave the
revert standing — row 8's attributed defect (72–77% of every velocity-soft stream is the one-tick
phantom) stays measured and unfixed with the soft budget breached.

**Pre-pinned before the fix lands (the §15 pattern, retained):** the 8b pins return (the phantom
equation proven red against the pre-fix controller, mint-per-tick with zero holds/overwrites,
staged-wins-over-pull, refusing-source-falls-back), PLUS three ship-at-mint pins: **(a)** a pulled
mint ships in the same call (after N pulled ticks, ships == mints, zero deferred); **(b)** a
network tick arriving after a mint-ship does NOT double-ship (the gate reads shipped-since-last-
network-tick); **(c)** a network tick with NO intervening mint re-ships the held history exactly
once (the stall arm stays live). The pins live against the seam's own counters, not the transport.

**Measurement — matrix R4.** Build: in-editor `BuildPipeline.BuildPlayer` with PlayerBuilder's
exact pinned options (release, single sandbox scene, Player subtarget, `BuildOptions.None`) —
**resolving R3's carried build-config caveat** (R2's provenance, restored). Then the SAME frozen
preregistration into `Artifacts/d-3-prediction-matrix-r4/`, result
`MULTIPLAYER_D3_B1_RESULT_R4.md`, FROZEN on landing. Pre-registered readings, fixed here:

- **S-M (the row's own gate, from the recon):** `analyze-d3-serverskew.py` over R4 — EVERY
  counted (run × client) row is phase-locked: off-mode applied-skew fraction ≤ 0.01 AND admission
  `delta` p50 ≥ +3, zero oscillating rows. This is the headroom-preservation claim measured with
  the recon's own instrument.
- **S-C (8b's inherited expectation):** clean-condition soft rates fall from 3.75–3.97/s to
  ≤ 2.0/s AND the velocity-soft thrust-bias fraction collapses below 0.3 (baseline 0.719–0.770).
- **S-A (no storm):** attachment corrections ≤ 10 per condition (R2 levels: 0–2), at every RTT.
- **S-H (scenario hards unmoved):** the attribution re-run (`analyze-d3-attribution.py`) still
  reads `attributed` with `unexplained_hard == 0` — this fix touches no teleport and no scenario.

**Pre-registered refusal:** ANY of S-M / S-A failing, or S-C not reached, ⇒ the row does NOT
claim the budget and the code is REVERTED in the same change that lands the result doc (8b's
discipline); the pins and this ruling stand as knowledge. S-M failing specifically refutes the
δ-phase mechanism above and sends the lane back to instruments (the recon's §4.3 client-side
branch-state question) rather than to a third cadence variant.

**Pre-declared atoms: 0.** Runtime + Networking only. Ledger row 10 carries the milestone.

---

## 18. ROW 11 RULING — 2026-08-13 — INSTRUMENT ROW: the estimator at mint, the clock phase, the predicted branch

**Standing.** Row 10 (R4, frozen) executed its pre-registered refusal and left a mandate recorded
in the ledger and POSTURE: *INSTRUMENT FIRST — no third cadence variant without (a) the estimator
at mint and (b) the recon §4.3 client-side branch state.* Two independent measurements now
triangulate: BOTH cadence variants (8b defer-ship, row-10 ship-at-mint) produce the same bimodal
margin collapse at the same cliff (p50 ≤ +1 ⟺ oscillation), so the headroom loss lives in the
STAMP minted on the sim clock — the estimator's answer at that consult phase — and no trace event
carries the estimator's inputs or state. This row adds the instruments and measures the STANDING
tree (network-tick minting, R2's behaviour): instruments only, ZERO behaviour change, zero atoms
(a trace event is not a protocol atom — D-2's precedent, restated at M7). Ruling exercised under
the user's standing in-chat delegation (this session).

**RULED — three trace events, all client-side, all `Tools/boundary/a2/trace-events.tsv` rows:**

1. **`estimator_sample`** — emitted once per real mint (60 Hz), from the mint site
   (`NextCommandTick`'s values threaded to the `command_sent` emission point): `seq`, `stamp`,
   `observed` (NGO `ServerTime.Tick` at consult), `rtt_ms`, `lead` (= stamp − observed, signed),
   `slew` (`LastSlewTicks`), `slew_total`, `seeded`. This is the estimator's whole visible state
   at the moment a stamp is issued — R4's surviving hypothesis becomes measurable per mint.
2. **`clock_phase_sample`** — emitted once per frame from the owner component's `Update`:
   `server_time_tick` (NGO), `network_time_tick` (NGO local), `sim_tick`
   (`SimulationHostBootstrap.CurrentSimTickLow32`), `estimator_last` (`LastIssuedTick`),
   `sample` (a monotone per-component index — amended pre-landing from the drafted `frame`:
   `Time.frameCount` is a SIM001-classed API and the event needs only ordering, which the
   index gives without a ratchet finding). Per-frame reconstruction of the
   sim-clock / network-clock / server-view phase relation — the per-connection draw the margin
   bimodality keys on, finally measured directly.
3. **`prediction_branch_sample`** — the recon §4.3 instrument: the controller STAGES
   `(tick, attached, replayed)` at its history-append site (the state it just predicted —
   `CaptureSimulationState().Attached`), a bounded ring drained per frame by
   `NetworkPlayerOwnership` (the landed correction-report pattern) and emitted one event per
   tick: `tick`, `attached`, `replayed` (whether this tick's entry was rewritten by a replay
   this frame). Joined offline against `b1_authoritative_sample.attached`, this answers which
   client-side branch state separates the 12 oscillating-quiet rows from the 9 storm rows.

**Structure constraints, pinned:** the controller stages into a pre-allocated ring (no per-tick
allocation — the correction-report pattern verbatim); the drain lives beside
`ReportAcceptedCommands` (LateUpdate, after ingress commit — M7's site discipline); the
Networking assembly reads NGO clocks, the Runtime controller never does (ladder unchanged); no
`Assets/Scripts/Simulation/**` edit (the estimator's public surface already exposes everything
event 1 reads). Registry: three new rows, `status` `emitted`, all fields REQUIRED (M7's
exactness discipline); `registry.py` green in the same change.

**Pre-pinned:** `D3bInstrumentTests` additions — (a) each new event's registry row declares
exactly the fields its emitter writes (source pin, both directions); (b) the branch ring's
overflow drops OLDEST and counts (a counter, not a throw); (c) the drain site pin (no emission
in the staging arm, drain after commit). EditMode/PlayMode + reddiff SAME; ratchet ambient-only;
fingerprint byte-identical.

**Measurement — matrix R5 (the STANDING tree + instruments).** Same frozen preregistration into
`Artifacts/d-3-prediction-matrix-r5/`; PlayerBuilder-pinned batch build; result
`MULTIPLAYER_D3_ESTIMATOR_RECON_RESULT.md`, FROZEN on landing. Analyzer
`Tools/analyze-d3-estimator.py` (stdlib-only, JSON verdict, exit 0/1/2, `--self-test` proving
every verdict reachable both directions BEFORE the real read). Pre-registered readings:

- **E1 (the baseline the fix rulings assumed):** in every counted R5 (run × client) row, the
  estimator's issued `lead` at mint tracks the admission margin — per-row
  `median(command_accepted.delta) − median(estimator lead)` ∈ [−2, +2] ticks, and every row is
  phase-locked (serverskew off-mode ≤ 0.01 — R2's own S1, re-confirmed under instruments).
- **E2 (the phase relation is a per-connection constant):** per row, the per-frame
  `(sim_tick − network_time_tick)` offset from `clock_phase_sample` has ≤ 2 distinct values over
  the counted window (a constant with boundary jitter), and its drift over the window is
  ≤ 1 tick. A drifting phase refutes the per-connection-draw model outright.
- **E3 (the branch instrument joins):** every counted row joins `prediction_branch_sample`
  against `b1_authoritative_sample` with zero unjoined samples on the client side, and the
  standing tree's attach agreement holds (disagreement fraction ≤ 0.05 per row — R2 has no
  storm, so the instrument must show none).
- All three hold ⇒ verdict **`characterized`** (exit 0): the instruments are trustworthy and the
  standing-tree baseline is on record — the successor fix ruling gets its citations. Any
  counterexample ⇒ **`residue`** (exit 1), a measurement. Missing inputs / zero events ⇒
  `could-not-run` (exit 2) — a zero-event read is never a pass.

**NOT in row 11, refused by pre-declaration:** any cadence change, any estimator behaviour
change, any threshold/budget/tuning move, any edit to a frozen R-doc. If the instruments
themselves perturb the measured quantities (rates, margins) beyond R2's envelope, that is a
FINDING (instrument load), reported, and the row does not claim the baseline.

**Pre-declared atoms: 0.** Runtime + Networking + `Tools/**` + registry TSV only. Ledger row 11
carries the milestone.

---

## 19. ROW 12 RULING — 2026-08-13 — restore the estimator's convergence (D-11b); the RTT input stays dark by design

**Standing.** Row 11 froze (`MULTIPLAYER_D3_ESTIMATOR_RECON_RESULT.md`, verdict `residue`) with
two defects named from per-mint trace state: **D-11a** (the RTT probe asks `GetCurrentRtt` for
`LocalClientId`, which NGO answers 0 on a client — the D-2 lead term is runtime dead code) and
**D-11b** (permanent slew saturation: the ±1 budget is consumed tracking the target's own ~1
tick/send advance, `AdvanceOneTick` has no call site, zero net convergence capacity — the
connect-burst deficit freezes per connection, lead p50 −3). The admission margin (+3…+10) is
NGO's lagged-view lead minus that frozen deficit: an accident, and the physical carrier of rows
8b/10's per-connection draw. Ruling exercised under the user's standing in-chat delegation.

**The constraint web, stated before the decision** (this is why D-11a is NOT enabled here):

- Measured: `observed` (NGO `ServerTime.Tick` on the client) runs AHEAD of the server's tick at
  the command's arrival by ≈ margin − lead = +6…+13 ticks — NGO front-loads its own send lead.
  A CONVERGED estimator therefore stamps `observed + rttLead + 1`, and the margin becomes
  (NGO's lead) + rttLead + 1 − (frozen deficit → 0).
- Fixing D-11b alone moves every margin UP by (1 − lead_today) ≈ +4: p50 +3…+10 → ≈ +7…+14.
- Fixing D-11a TOO adds `ceil(rtt/2·60)` ≈ +1…+5 more on top — at impaired-150 that projects
  p50 ≈ +18, far through the acceptance window (`FutureTicks`, widened to 12 at M2), a
  `command_future` churn machine. The §C2 4× redundancy absorbs a few ticks of futureness (a
  too-future command re-arrives each packet until in-window) but not six.
- The window const is Simulation surface — **an atom, unspendable inside D-3b** ("a version
  spend means the design is wrong — stop"). So the RTT lead's re-enablement belongs to a
  margin-budget design that may also touch the window — a successor bundle's ruling, argued
  with R6's data. Enabling it here would be tuning-by-hope against a hard window.

**RULED — (A) D-11b only, at the call site, one paired call:**

1. `NextCommandTick` (`NetworkPlayerOwnership.cs`) calls `_tickEstimator.AdvanceOneTick()`
   immediately before `EstimateSendTick(observed, rtt)`. That is the API's own documented
   intent ("advances the estimate by one tick without an observation, for the ticks between
   samples") driven at the send cadence: "time passed" becomes free, and `EstimateSendTick`'s
   ±1 slew budget is spent ONLY on error. Convergence capacity is 1 net tick per call in both
   deficit directions; an authority discontinuity still ramps (≤ 2 ticks/call up, ≥ 0 down —
   SLEW-NEVER-JUMP survives, now with a nonzero convergence floor). Pre-seed calls are no-ops
   (`AdvanceOneTick` answers 0 unseeded).
2. **`SimClockSync.cs` is NOT edited. `MaxSlewTicksPerUpdate` does NOT move. The RTT argument
   keeps flowing (dead, measured 0)** — D-11a's fix is DEFERRED with the web above as the
   recorded reason, not forgotten: the estimator_sample instrument stays live, so rtt_ms > 0
   would be visible the day NGO's answer changes.
3. Wire unchanged; zero atoms; Networking-only diff (+ tests).

**Rejected with the hazard named:** (B) both defects at once — the projected +18 margin at
impaired-150 vs window 12 (above); (C) slew-the-offset redesign inside the estimator — passes
authority steps straight through to the stamp, the exact D-2 contract violation
(`SLEW, NEVER JUMP`), and edits Simulation for no capability (A) doesn't deliver; (D) leave it
— margins stay per-connection dice, and §18's bar blocks every cadence re-attempt forever.

**Pre-pinned before the fix lands:** (a) a paired-sequence EditMode pin on the REAL estimator —
seed, then N tracking calls with a planted deficit: the deficit closes at exactly 1 tick per
call in BOTH directions and steady-state slew is 0 (the saturation signature dead); (b) the
site pin — `NextCommandTick` calls `AdvanceOneTick` exactly once, before `EstimateSendTick`
(source pin, D3bInstrumentTests style); (c) every existing `ClientTickEstimatorTests` pin
stays green untouched (the type is not edited).

**Measurement — matrix R6** (PlayerBuilder-pinned rebuild, same frozen prereg,
`Artifacts/d-3-prediction-matrix-r6/`, result `MULTIPLAYER_D3_ESTIMATOR_FIX_RESULT.md`, FROZEN
on landing). Pre-registered readings over `analyze-d3-estimator.py` + `analyze-d3-serverskew.py`
(R5 as comparator) + the harness's own analyzer:

- **F1 (convergence, the row's own claim):** every counted (run × client) row has estimator
  lead p50 == **+1** (deficit converged to zero exactly: stamp = observed + 1) AND the
  saturation signature is DEAD: `slew == 0` on ≥ 80% of mints after the first 10 s.
- **F2 (margins deterministic and in-window):** every row phase-locked (serverskew off-mode
  ≤ 0.01, zero oscillation) with `delta` p50 ∈ [+4, +14]; `command_future` rejections ≤ 0.5%
  of accepted per row; zero command shutouts.
- **F3 (no behavioural regression):** attachment corrections ≤ 10 per condition; soft rates
  and hard counts within the INSTRUMENTED baseline's envelope (R5's, the like-for-like
  comparator: soft ≤ 6.5/s, hard ≤ 60 per condition, rhx non-absorbing).
- All hold ⇒ verdict `fixed` (exit 0): the margin's variance carrier is gone and §18's bar for
  a cadence re-attempt is MET. Any failure ⇒ the pre-registered refusal: the call-site line is
  REVERTED in the change that lands the result doc; the recon stands.

**Pre-declared atoms: 0.** Networking + tests + `Tools/**` + docs only. Ledger row 12 carries
the milestone.

---

## 20. ROW 13 RULING — 2026-08-13 — convergence WITH an observation deadband, its width measured before it was chosen

**Standing.** Row 12 (R6, frozen) proved the convergence half (lead +1 in 48/48, margins
deterministic +7…+10, zero churn) and refuted the un-deadbanded form: per-mint slewing on
observation jitter became stamp jitter (7.4k fills/skips grid-wide, soft rates +~1/s). Its §4
mandated a persistent-error deadband as the successor, atom-free. **The deadband's width is not
chosen here — it was MEASURED first** (the §16 discipline): the per-mint `observed` increment
process, reconstructed from R5's and R6's `estimator_sample` streams (12 row-halves, ~39k mints):
increments are `{0: 3–7%, +1: 86–94%, +2: 3–7%}` — nothing outside `[0, +2]` — and same-sign
deviation runs have length **exactly 1 in all 3,966 occurrences**: every excursion reverts on the
next mint. A genuine shift (drift, discontinuity, migration) is a same-sign run of length ≥ 2 or
a step ≥ 2 — **never observed in healthy runs**. The cumulative raw-vs-fed deviation under this
process stays in `{−1, 0, +1}`; a threshold of **±2 cumulative ticks** therefore separates the
two regimes with zero overlap in ~39k measured mints. Ruling exercised under the user's standing
in-chat delegation.

**RULED — (A) the paired call returns, behind an observation deadband at the call site:**

1. `NextCommandTick` maintains a FED observation stream: after seeding, `expected =
   lastFed + 1` per mint; `dev = TickMath.Distance(observed, expected)` (the cumulative
   raw-vs-fed deviation, wrap-safe). `|dev| < 2` ⇒ feed `expected` (measured boundary jitter —
   smoothed); `|dev| ≥ 2` ⇒ feed `observed` (a real shift — passed through, and the estimator's
   own slew ramps it, SLEW-NEVER-JUMP preserved). The residual steady-state error under a
   permanent exactly-1-tick offset is ≤ 1 tick, bounded and self-correcting the moment drift
   resumes.
2. `AdvanceOneTick()` before `EstimateSendTick(fed, rtt)` — row 12's paired call, unchanged.
3. All in Networking (`DeadbandTicks = 2` is a Networking const, NOT protocol surface;
   `SimClockSync.cs` untouched; `MaxSlewTicksPerUpdate` does not move; D-11a stays dark).
   Zero atoms; wire unchanged.

**Rejected:** a same-sign-run counter (equivalent discrimination, more state, and the cumulative
form IS the run detector under the measured process); an estimator-internal deadband (edits
Simulation for nothing the call site can't do); N-median filters (lag on genuine steps).

**Pre-pinned:** (a) a deadband unit pin — a pure fixture drives the filter with the MEASURED
process shape (isolated 0/+2 excursions → fed stream is perfectly smooth, zero slew) and with a
planted 3-tick step and a planted monotone drift (both pass through within 2 mints); (b) the
site pin returns (one `AdvanceOneTick`, before the estimate, fed not raw); (c) the type-level
paired-sequence pin stands (already in tree).

**Measurement — matrix R7** (PlayerBuilder-pinned rebuild, same frozen prereg,
`Artifacts/d-3-prediction-matrix-r7/`, result `MULTIPLAYER_D3_DEADBAND_RESULT.md`, FROZEN).
Pre-registered readings — G1's operationalization corrects R6's (which mis-scored symmetric
jitter-tracking as saturation):

- **G1 (converged AND quiescent):** every row: lead p50 == +1, AND post-10 s `slew == 0`
  fraction ≥ 0.95, AND |net slew| ≤ 1% of mints. (Deadbanded, the estimator should slew only on
  real shifts, which healthy runs do not contain.)
- **G2 (stamp smoothness — R6's defect dead):** serverskew (R5 comparator): every row off-mode
  ≤ 0.01, holds + skips ≤ 50 per row, `delta` p50 ∈ [+4, +14], `command_future` ≤ 0.5% of
  accepted, zero shutouts.
- **G3 (no regression):** att ≤ 10 per condition; soft ≤ 6.5/s per condition AND grid-total
  soft ≤ R5's grid-total × 1.10; hard ≤ 60 per condition; rhx non-absorbing.
- All hold ⇒ verdict `fixed` (exit 0): margins deterministic AND stamps smooth — §18's bar for
  a cadence re-attempt is met with both R6 defects dead. Any failure ⇒ the refusal: filter +
  paired call revert in the result-doc change.

**Pre-declared atoms: 0.** Networking + tests + docs. Ledger row 13 carries the milestone.

---

## 21. ROW 14 RULING — 2026-08-13 — authority-observation ceiling; asymmetric because admission risk is asymmetric

**Standing.** Row 13 (R7, frozen) refuted the symmetric observation deadband. Its fed stream
was quiescent, but because its reference was `lastFed + 1` it could preserve the connection's
seeded offset forever: lead p50 was +2 in 30/48 rows and those wrong-ahead modes produced
14,614 `command_future` rejections (11 rows above the 0.5% gate). Instantaneous lead +2 accounts
for 14,070/14,614 (96.3%) of those rejections; separately, the four row-halves at lead p50 0
had zero `command_future`, zero `command_stale`, and delta p50 +7…+10. This is not evidence for
a wider or persistence-tuned self-anchor; it is evidence that the filter needs an ABSOLUTE
reference on every mint and that the acceptance hazard is asymmetric. Ruling exercised under
the user's standing in-chat delegation.

**Factual erratum, recorded after code began but before any R8 build/run:** ruling commit
`d457b8b7` transcribed the R7 lead-0 count/range as five and +7…+12. The frozen R7 result is four
and +7…+10; five is the distinct row-14 mechanism-replay count below. This corrects only the R7
citation. The ruled algorithm and every H1/H2/H3 threshold are unchanged.

**Pre-ruling mechanism replay — discrimination only, NOT R8 evidence.** Replaying R7's 48 raw
`estimator_sample.observed` streams through the exact rule below and the existing paired
estimator produces lead-p50 `{+1: 43, 0: 5}`, post-10 s zero-slew fraction 0.99778…1.0,
absolute net slew ≤ 0.000741, and 307 non-unit stamp increments total (≤ 11/row). This replay
selects the mechanism and proves that it does not merely recreate R7's +2 lock; it does not
predict server admission or correction outcomes, which only R8 may decide. No persistence N
is selected from R7 — threshold-fitting the counted matrix is refused.

**RULED — (A) the paired call returns behind a one-sided authority-observation ceiling:**

1. After seeding, compute `expected = lastFed + 1` and wrap-safe `deviation =
   TickMath.Distance(observed, expected)` on every mint. If `deviation < 0`, feed RAW
   `observed` immediately: the fed stream is ahead of the current authority view, so the
   authority observation is a hard ceiling. If `deviation` is 0 or +1, feed `expected`: the
   measured one-tick boundary phase is smoothed on the safe (not-ahead) side. If `deviation >=
   2`, feed RAW `observed`: a forward discontinuity is passed to the estimator's bounded slew.
   Consequently the fed stream may trail the current observation by at most one tick under
   the measured jitter process, but it cannot remain ahead of it for even one mint.
2. Call `AdvanceOneTick()` immediately before `EstimateSendTick(fed, rtt)` — row 12's paired
   sequence. The estimator still owns discontinuity ramping; the ceiling only classifies the
   observation presented to it.
3. All state stays in Networking (`AuthorityObservationCeiling`, pure struct). There is no
   tunable persistence count, no new Simulation const/enum/field, no protocol or registry
   change, and D-11a's RTT input stays dark. `SimClockSync.cs` remains untouched.

**Rejected:** another symmetric or persistence-N self-anchor (R7 refuted the reference and N
would be chosen post-hoc); raw paired input (R6's stamp-jitter regression); median filters
(unbounded real-step lag); re-enabling RTT or moving `FutureTicks` (the §19 atom/window web is
unchanged).

**Pre-pinned before R8:** (a) the pure ceiling fixture proves seed, measured 0/+2 boundary
jitter, immediate removal of any fed-ahead state, a permanent one-tick safe-side lag bound,
wrap-safe behavior, and immediate pass-through of a planted forward step >= 2; (b) the site pin
requires exactly one `AdvanceOneTick`, ordered after `Feed(observed)` and before
`EstimateSendTick(fed, rtt)`, with no raw estimator call; (c) the existing type-level paired
estimator convergence pin remains untouched.

**Measurement — matrix R8** (PlayerBuilder-pinned release Mac rebuild, same frozen
preregistration, `Artifacts/d-3-prediction-matrix-r8/`, result
`MULTIPLAYER_D3_OBSERVATION_CEILING_RESULT.md`, FROZEN). Gates are fixed before code and before
the run:

- **H1 (safe absolute band AND quiescent):** every row has lead p50 in {0, +1} (no negative
  and no +2 mode), post-10 s `slew == 0` fraction >= 0.95, and |net slew| <= 1% of mints.
- **H2 (smooth, admitted stamps):** every row serverskew off-mode <= 0.01, holds + skips <= 50,
  delta p50 in [+4, +14], `command_future` <= 0.5% of accepted, `command_stale` <= 0.5% of
  accepted, and zero command shutouts. The stale gate is explicit because row 14 permits the
  safe-side lead-0 mode; the four R7 lead-0 rows are precedent, not a waiver.
- **H3 (no behavioral regression):** attachment corrections <= 10 per condition; soft <=
  6.5/s per condition AND grid-total soft <= 12,618 (R5 grid total x 1.10, the same fixed
  ceiling row 13 failed); hard <= 60 per condition; `rollback_history_exhausted`
  non-absorbing.
- All hold => verdict `fixed` (exit 0): convergence is authority-bounded, quiescent, and
  admission-safe, satisfying §18's prerequisite for a cadence re-attempt. ANY failure => the
  refusal: ceiling + paired call + row-14 pins are reverted in the result-doc change; the R8
  measurement remains frozen.

**Pre-declared atoms: 0.** Networking + tests + docs. Ledger row 14 carries the milestone.

---

## 22. ROW 15 RULING — 2026-08-13 — correction-echo authority-anchor recon; derive headroom before code

**Standing.** Row 14/R8 is frozen and reverted. H1 proved the one-sided filter can make stamps
converged and quiescent relative to NGO `ServerTime.Tick`; H2 proved that view is still not an
absolute server authority reference (12,337 future rejections, 12,289 carrying instantaneous
lead +1). Cadence therefore remains ineligible. The live 60 Hz `OwnerCorrection` stream already
carries an actual `AuthoritativeTick` paired with `LastAcceptedSequence`, and the client retains
the stamp it minted for that sequence. That pair can bridge authority tick space to command
stamp space without RTT, NGO clock quality, or a protocol change — but its arrival age and
required headroom have not been measured. This row is RECON ONLY, before any behavior choice.
Ruling exercised under the user's standing in-chat delegation.

**RULED — one offline analyzer, no Unity mutation.**
`Tools/analyze-d3-correction-anchor.py` reads every counted run × client in BOTH R5 (standing
instrumented tree) and R8 (quiescent/converged experiment), joining:

1. `command_sent(seq -> tick)` to accepted `correction_received(tick, seq)`; each pair defines
   a wrap-safe command-space bridge `sentTick(seq) - correction.AuthoritativeTick`. At each
   later `estimator_sample`, the newest joined correction's echoed sent tick is the authority
   anchor already expressed in the client's command-stamp space.
2. Counterfactual stamps remain BYTE-FOR-BYTE the recorded actual stamps through the first
   causal joined correction. This preserves both the estimator state already reached and, most
   importantly, `PlayerCommandIngress`'s rebase-once `_tickBase` established by the first
   packet. The analyzer processes client NDJSON in file order. A correction updates the anchor;
   at the NEXT estimator sample, seed the counterfactual state from the last actual issued stamp,
   then replay the existing algebra exactly: `AdvanceOneTick()`, then
   `EstimateSendTick(latestEchoedSentTick + h, rtt=0)`. A correction before any prior estimator
   sample is `could-not-run`, because the archive supplies no state from which to branch. A
   repeated correction anchor is deliberately repeated input: the replay must retain the
   landed estimator's resulting hold/slew behavior rather than age or interpolate authority
   evidence the trace does not carry.
3. For each eventually accepted sequence, compute COUNTERFACTUAL ELIGIBILITY AT THAT SAME
   ACTUAL ACCEPTANCE OBSERVATION as `actual command_accepted.delta +
   Distance(counterfactualStamp, actualStamp)`. Because item 2 preserves the first packet and
   its stamp, the rebase term cancels exactly; the analyzer records and asserts zero first-base
   shift rather than assuming it. The validator's frozen inclusive window is `[-12,+12]`.
   This is a bounded terminal-eligibility read, NOT a reconstruction of packet-attempt churn:
   accepted records are emitted at `LateUpdate`, immediate rejection records carry no packet
   id, and four-command redundancy can move the first successful attempt. Archived R5/R8
   therefore cannot causally replay attempt order. No row-15 verdict may claim projected
   rejection rates, retry counts, or first-accept timing; those belong to the successor matrix.

The replay is **trace-conditioned/open-loop** after its stamps diverge: later correction
sequences and arrival times are outcomes of the recorded actual run. The estimator algebra over
those recorded inputs is exact; the closed-loop response is not archived and must be measured
before an implementation can stand.

**Methodology amendment — recorded before the governed analyzer read.** The first draft of this ruling
would have replayed the paired estimator from sample one and called the resulting eventual-
accept deltas projected admission rates. Adversarial review caught two invalid inferences
before the governed analyzer touched either real matrix: changing the first stamp also changes
ingress's one-time `_tickBase`, and the trace cannot reconstruct packet-attempt order after accepted
records are deferred to `LateUpdate`. Items 2–3 above repair the first by holding the pre-anchor
prefix identical and narrow the second to what the archive actually proves. Independent
read-only audit diagnostics exercised the archive while finding these defects; they did not
move A1–A3, their thresholds, the two-matrix population, or the no-runtime scope.

**Pre-registered readings:**

- **A1 (bridge is usable authority):** here `accepted=true` means the correction payload decoded
  and reached the owner RPC; it does not claim the depth-1 ingress accepted rather than
  superseded it. Sequence zero is legal after ushort wrap and is not special-cased (the sender
  already suppresses corrections until an applied sequence exists). In all 96 R5+R8 rows, after
  trace time 10 s joined-anchor coverage is 100%; every decoded correction sequence has a
  CAUSALLY PRIOR `command_sent` mapping in file order; and
  the per-row bridge span is <= 1 tick. Any wider/drifting bridge refutes using the correction
  pair as a clock-space mapping.
- **A2 (anchor alone is safe but under-headed):** at `h=0`, every row projects zero future and
  zero stale ELIGIBILITY fraction above 0.5% at the actual acceptance observations, while
  eligible-delta p50 is below +4 in at least one row. This is the expected discriminator:
  window safety at the known observations supports the anchor; insufficient margin proves a
  raw anchor cannot be the fix because row 9 measured the storm cliff at p50 <= +1. It says
  nothing about earlier redundant attempts.
- **A3 (headroom derived, never eyeballed):** enumerate integer `h` in `[0,12]`. The selected
  headroom is the UNIQUE SMALLEST h for which every one of 96 rows has eligible-delta p50 in
  `[+4,+14]`, future eligibility <= 0.5%, and stale eligibility <= 0.5% at actual acceptance
  observations. Report the complete family table. If there is no unique smallest passing h,
  or a passing h relies on values outside the inclusive validator window, verdict is `residue`;
  no implementation row follows. A characterized h authorizes only an implementation EXPERIMENT
  whose real matrix re-scores per-attempt future/stale rates and command shutouts.
- A1+A2+A3 hold => verdict `characterized` (exit 0), freezing the measured integer for a
  separately ruled implementation row. Any counterexample => `residue` (exit 1). Missing rows,
  events, joins, or an incomplete 2-matrix grid => `could-not-run` (exit 2), never a pass.

**Self-test before the read:** red-first fixtures prove bridge drift, missing coverage,
causally unjoined correction including sequence zero, nonzero first-base shift, anchor-only false safety, no
passing h, non-unique/minimum selection error, and both residue/could-not-run exits; a repeated-
anchor fixture pins the landed hold/slew consequence; green fixture last. Stdlib only; JSON
output is frozen at
`Artifacts/d-3-correction-anchor-recon-r5-r8.json`; result doc
`MULTIPLAYER_D3_CORRECTION_ANCHOR_RECON_RESULT.md`, FROZEN.

**Refused in row 15:** runtime code; a new trace event; RTT revival; `FutureTicks`/`StaleTicks`
or any Simulation edit; selecting h by looking only at R8; cadence work; correction delivery or
wire changes. This row can authorize only a later ruling, never code by implication.

**Pre-declared atoms: 0.** `Tools/**` + docs only. Ledger row 15 carries the milestone.

---

## 23. ROW 16 RULING — 2026-08-13 — ack-aged, phase-locked authority projection recon

**Standing.** Row 15 is frozen `characterized`: every decoded correction joins causally to a
sent stamp, the bridge span is at most one tick in all 96 R5+R8 rows, and the bounded open-loop
eligibility family selects `h=4`. Directly freezing `sentStamp(Q)+4` is nevertheless ineligible:
a repeated Q makes the paired estimator undo `AdvanceOneTick`, recreating row 12's hold/skip
jitter. The missing operation is not another headroom fit. It is projecting the authority
evidence forward from the mint it acknowledges, then removing its measured one-tick boundary
phase. This row is RECON ONLY; it selects no family after looking.

**RULED — one exact candidate, two discriminating controls, no Unity mutation.**
`Tools/analyze-d3-authority-projection.py` reads the complete counted R5+R8 grids in client
NDJSON file order and retains `sequence -> (sentStamp, sentMintOrdinal)` from `command_sent`.
Mint ordinal increments only after validating exactly one paired same-sequence, same-stamp
`command_sent`/`estimator_sample`; it is an order index, never wall time. A correction arriving
between the two events is staged and takes effect at the next fully validated mint, strictly
after that pair. Conflicting mappings for one sequence are `could-not-run`; a future trace long
enough to wrap the 16-bit sequence must retain causal generations rather than overwrite a dict.

For each decoded correction Q, require a causally prior mapping and stage that pair. At each
later mint ordinal `n`, form the ack-aged authority sample
`S = sentStamp(Q) + (n - sentMintOrdinal(Q))` with uint wrap and a non-wrapping ordinal
difference. This advances the joined command-space echo by the exact number of local 60 Hz mint
beats since the acknowledged command was minted, including transit age; it does not infer
progress from correction receipt time or claim the server advanced on those beats.

Maintain a projected authority stream P:

1. Before the first causal correction, counterfactual stamps equal actual stamps byte-for-byte.
2. At the first later mint, seed `P = S` and seed the counterfactual estimator from the last
   actual issued stamp.
3. Thereafter set `prediction = P + 1` and `residual = TickMath.Distance(S, prediction)`.
   `residual >= 2` sets `P = prediction + 1`; `residual <= -2` sets
   `P = prediction - 1`; otherwise `P = prediction`. Thus P can advance only 0, 1, or 2 ticks
   per mint. The threshold is fixed at 2 because row 15 measured bridge phase span <=1 in every
   row; it is not swept.
4. Replay the landed estimator exactly as `AdvanceOneTick()` then
   `EstimateSendTick(P + 4, rtt=0)`. Headroom 4 is row 15's frozen minimum and is not re-fit.

The controls use the same prefix, estimator seed, h=4, and paired algebra: **C0 frozen** feeds
`sentStamp(Q)+4` (row 15's known-bad direct form); **C1 raw-aged** feeds `S+4` without the phase
lock. No other threshold, h, median, persistence count, or filter enters the governed read.

**Scoring.** Terminal eligibility remains trace-conditioned/open-loop and is scored at each
recorded `command_accepted` observation. Separately, every recorded per-command ingress attempt
(`command_accepted` plus `command_rejected` carrying a sequence and delta) gets a bounded
**attempt-window eligibility** classification from its actual delta plus candidate stamp shift,
with the unchanged first-packet base correction asserted zero. This does not claim candidate
acceptance order, duplicate classification, retry timing, or shutout behavior. Actual reason
labels—including `command_duplicate`—are ignored and each trace record is scored independently
at its recorded window observation. Changing an earlier stamp can change later dedup state, so
these records are not called “attempts the candidate would make”; only the real successor matrix
may establish that population.

**Pre-registered readings:**

- **P1 — causal/provenance completeness:** exactly 96 rows; post-10 s anchor coverage 100%;
  every decoded correction joins to a prior sent pair (sequence zero ordinary); no negative
  ordinal age; first-packet base shift 0; shared protocol v10 / `c84c03cf571ad49e`.
- **P2 — progressing and smooth:** P increments outside `{0,1,2}` are zero; candidate stamp
  increments are never negative or above 2; the SUM of holds (step 0) + skips (step 2) is <=50
  in every row; and total
  candidate non-unit increments are at most 10% of C0's total and strictly below C1's total.
  (`hold` = step 0; `skip` = step 2, one excess tick. Prefix stamps are excluded from the
  post-branch comparison equally for candidate and controls.)
- **P3 — margin remains eligible:** with fixed h=4, every row's terminal eligible-delta p50 is
  in `[+4,+14]`; terminal future and stale eligibility are each <=0.5%; attempt-window future
  and stale eligibility counts divided by that row's actual accepted-command count are each
  <=0.5%. No value outside the inclusive `[-12,+12]` window is called accepted.
- **P4 — controls discriminate:** over the identical post-branch population, C0 must reproduce
  the frozen-anchor metadata exactly: 27,288 total non-unit increments and 81/96 rows above 50.
  The ruled candidate must pass P2–P3. C1 is reported and must be noisier than the candidate;
  it need not fail an absolute bar.
- P1–P4 all hold => `characterized` (exit 0), authorizing a separately ruled implementation
  EXPERIMENT with a real matrix. Any failure => `residue` (exit 1), no runtime row. Missing
  inputs/events/rows or an incomplete attempt census => `could-not-run` (exit 2).

**Self-test before the governed read:** red-first fixtures pin causal Q=0 join, negative age,
base shift, illegal P/stamp step, C0 non-discrimination, insufficient 90% reduction, C1 not
beaten, terminal margin failure, attempt-window failure, incomplete grids and exits; wrap-safe
aging and the green candidate are last. Stdlib only. Frozen JSON:
`Artifacts/d-3-authority-projection-recon-r5-r8.json`; frozen result:
`docs/MULTIPLAYER_D3_AUTHORITY_PROJECTION_RECON_RESULT.md`.

**Refused:** runtime or trace changes; h or threshold sweep; RTT revival; cadence work;
`FutureTicks`/`StaleTicks`; Simulation, wire, correction delivery, or protocol edits. A pass is
implementation-experiment eligibility, never a fix verdict.

**Successor runtime-feasibility obligation.** The four-entry resend ring cannot by itself resolve
an acknowledged sequence after a correction round trip. Any later implementation ruling must
pre-pin a bounded sequence-to-(stamp,mint-ordinal) retention seam at least as deep as measured
correction lag (archived maximum 13 mints) and within the existing 128-command prediction-history
contract, including wrap/reset/despawn behavior. Row 16 proves no storage design by implication.

**Pre-declared atoms: 0.** `Tools/**` + docs only. Ledger row 16 carries the milestone.

---

## 24. ROW 17 RULING — 2026-08-13 — trained receipt-aged authority projection experiment

**Standing and evidence status.** Row 16 is frozen `residue`: mint-origin ordinal aging is
smooth but preserves the client's absolute phase. Independent family exploration on the same
R5+R8 archive found one distinct shape that clears offline smoothness and window eligibility:
receipt-aged correction echo, row-13's already-measured width-2 boundary filter, and h=6. This
is **training/model-selection evidence**, not validation and not an independent derivation of
h6. The exact candidate is frozen here before runtime code. Only fresh matrix R9 can validate
it. Ruling exercised under the user's standing delegation.

**RULED implementation experiment — exact trained candidate, Networking only.** Add a pure,
allocation-free `CorrectionAuthorityProjector` in the Networking assembly:

1. A 128-entry bounded ring (capacity read from `SimulationProtocol.CommandHistoryTicks`, never
   re-declared) records each actually minted `(sequence, stamp)` after sequence construction.
   Resolution scans newest-to-oldest for exact ushort sequence equality; within a 128-entry
   window a sequence cannot occur twice. It never uses the four-entry resend ring.
2. A decoded owner correction stages the resolved `sentStamp(Q)`; an evicted/unresolvable Q is
   a no-op on the projection, not a guessed anchor. The staged correction becomes active at the
   next mint. On activation set `anchor=sentStamp(Q)`, `age=0`.
3. At each active mint, form `raw=anchor+age`, then increment age. A newer staged correction
   replaces the anchor at its next mint and resets age to zero. This is receipt-aged: unlike
   row16 it does not preserve time between Q's original mint and correction receipt. The trained
   h6 below absorbs that lag; this is exactly why h6 is not called row15's frozen h4.
4. Filter raw through row13's exact measured boundary rule, now against real correction evidence:
   on first active sample `fed=raw`; thereafter `expected=lastFed+1`, `dev=Distance(raw,expected)`,
   `|dev|<2 => fed=expected`, otherwise `fed=raw`. Width 2 is the pre-existing measured boundary,
   not a new sweep result.
5. On the active arm only, execute `AdvanceOneTick()` then
   `EstimateSendTick(fed+6, rtt=0)`. `AuthorityHeadroomTicks=6` is a private Networking constant
   disclosed as trained on R5+R8. Before the first resolved correction, retain row11's standing
   `EstimateSendTick(NGO observed,rtt)` byte-for-byte. Record the minted `(sequence,stamp)` only
   after the command has both values.
6. Reset projector state on network spawn and despawn. Estimator lifecycle is also reset there,
   so a pooled NetworkBehaviour cannot carry a previous owner's clock state into a new session.

**Rejected:** ordinal aging; using the resend ring; correction `AuthoritativeTick` as a local
history key; h/filter sweeps after R9; RTT revival; server ingress/window changes; cadence work;
Simulation or wire edits; claiming the training replay as validation.

**Pins before build:**

- ring: resolve beyond four entries, exact 128 bound, eviction, ushort wrap, conflicting old
  generation cannot win, reset clears;
- staging: correction affects the next mint only, newer stage wins, unresolvable Q leaves the
  live anchor unchanged, receipt age emits anchor/anchor+1/anchor+2;
- filter: exact width-2 boundary, wrap, isolated 0/+2 jitter smooths, >=2 absolute deviation
  passes raw;
- composition/source: `NextCommandTick` has an unchanged pre-anchor standing arm; active arm
  calls one `AdvanceOneTick` before `EstimateSendTick(fed+AuthorityHeadroomTicks,0)`; RPC stages
  only decoded Q; `RecordSent` occurs after sequence+stamp construction; no direct correction
  tick use; no `_sendHistory` lookup for anchors; spawn/despawn reset both projector and estimator.
- red discrimination: the pre-implementation tree lacks the projector type and source sites;
  planted focused pins fail before implementation and pass after.

**Fresh validation — matrix R9.** PlayerBuilder-pinned release Mac build, unchanged frozen
preregistration, `Artifacts/d-3-prediction-matrix-r9/`; result
`docs/MULTIPLAYER_D3_RECEIPT_AUTHORITY_RESULT.md`, FROZEN. Protocol surface captured pre/post and
must stay v10 / `c84c03cf571ad49e`. Score with the existing audited analyzers plus a row17
serverskew comparison; no R5/R8 value can satisfy an R9 gate.

- **J1 — admitted smooth stamps:** every R9 row off-mode <=0.01, holds+skips <=50, delta p50
  `[+4,+14]`, actual `command_future` and `command_stale` each <=0.5% of accepted, zero command
  shutouts. Absolute grid future/stale counts and duplicate ratio are reported.
- **J2 — no correction regression (H3 verbatim):** attachment <=10/condition; soft <=6.5/s per
  condition and grid total <=12,618; hard <=60/condition; RHX non-absorbing.
- **J3 — attribution and invariants:** attribution analyzer returns `attributed`, unexplained hard=0; protocol
  surface byte-identical; focused pins and whole EditMode/PlayMode red sets do not regress.
- ALL J1–J3 hold => `fixed` for the receipt-aged stamp mechanism only; retain it and §18's
  prerequisite for a cadence re-attempt becomes satisfied. ANY failure => `refuted`: in the
  frozen-result change revert only row17 projector/wiring/constants/pins, restore row11's
  standing stamp path, reset behavior with it, and keep row15/16 analyzers/results. Never move
  h6, width2, validator windows, or thresholds after R9.

The clean `soft<=2.0/s` / thrust-bias `<0.3` target belongs to the subsequent cadence re-attempt,
not this stamp row: rows 8b/10 established that changing cadence is the causal operation for the
one-tick phantom, while §18 forbids attempting it until stamp margins are designed and admitted.

**Pre-declared atoms: 0.** Networking + tests + docs only; Runtime, Simulation, server ingress,
wire and goldens unchanged. Ledger row 17 carries the milestone.

---

## 25. ROW 18 RULING — 2026-08-14 — R9 residue causal census and route decision

**Standing and evidence status.** Row 17 is frozen `refuted` and its refusal has executed. R9 is
now exposed evidence: it may train or characterize a successor, but it cannot validate one and
cannot authorize runtime code. This ruling is written after independent audit reads identified
the exact J1 arithmetic and enumerated the J3 residue, but before the governed analyzer exists or
runs. Those audit reads do not move a threshold or choose a runtime value.

**Frozen inputs.** The governed read binds all of the following byte-for-byte:

- `Artifacts/d-3-prediction-matrix-r9/manifest.json`, SHA-256
  `1e9e1c5e95bc612487219f6609b726ae44e106a228263b95c15efa4e5eb6a7a8`;
- `receipt-authority-j1.json`, SHA-256
  `73ec729f8d2c766e3db5e1f8714f5b7729318c92282f38f3f50162469d872130`;
- `receipt-authority-j2.json`, SHA-256
  `bbe0720fc1e649d2c6690c0918dd3d3d4b73f041aec85e6642f55d2876180fa0`;
- `attribution.json`, SHA-256
  `71706ad1242a8cb561f31466e679c703c41d32efc7509728281d5606b51f5012`;
- the complete 24 counted runs / 48 client rows beneath
  `Artifacts/d-3-prediction-matrix-r9/runs/`, protocol v10, surface
  `c84c03cf571ad49e`.

**RULED recon — causal identity, not proximity.** A stdlib-only
`Tools/analyze-d3-r9-residue.py` must process NDJSON in file order and produce one frozen JSON.
It has two independent censuses:

1. **J1 cadence census.** Reproduce the sole failed row exactly as
   `clean-20-03/client-2`, 3,186 causally joined corrections, 32 holds, 17 skips, 49 non-unit
   increments and off-mode `32/3186 = 0.010043942247...`. Reconstruct the row-17 projector from
   recorded correction receipt, prior exact sequence-to-sent-stamp mappings and estimator
   samples. Every non-unit increment must have a unique trace-order cause: initial activation,
   a newly activated correction changing the raw anchor, the fixed width-2 filter response, or
   `unresolved`. Report the signed deviation and exact mint/correction event identities for every
   boundary response. No wall-clock duration is a causal join.
2. **J3 hard-event census.** Reproduce exactly 15 `unexplained` hard corrections from the frozen
   attribution result. Join each `correction_applied` to its exact same-client received correction
   and authoritative tick, then join its ordinary ushort sequence (including zero if present) to
   a causally prior `command_sent`/`estimator_sample` pair. Report scenario phase,
   correction/history status, stamp increment context, and server hold/fill/skip evidence where
   the trace carries it. Prediction-branch evidence may join only through an exact recorded
   Q-to-local-history mapping; equal numeric ticks are forbidden because
   `correction_applied.tick` is the server authoritative tick while
   `prediction_branch_sample.tick` is the client's local history tick. If the archive does not
   carry that mapping, the branch flag is unsupported and cannot classify the event. A class is
   assigned only by an exact identifier, tick within one declared tick space, sequence, or
   immediate file-order state transition—not by elapsed-time closeness or cross-process clock
   alignment.

**Pre-declared causal classes.** Each hard event must be exactly one of:

- `scenario_known`: the standing attribution classifier can place it in connect, placement,
  settlement, or attachment using its already-frozen rules (a control; none is expected among
  the 15 input events);
- `branch_disagreement`: an exact recorded Q-to-local-history mapping joins branch evidence whose
  attached or replayed state disagrees across the correction boundary; numeric equality between
  the server authoritative tick and client history tick is never such a mapping;
- `stamp_transition`: its causally joined command lies on an exactly reconstructed hold/skip or
  correction-activation boundary;
- `input_fill_transition`: exact server trace identity shows a hold/zero fill or applied-sequence
  jump governing that authoritative tick;
- `unresolved`: the archived trace cannot support one of the above identities.

Classes may overlap in raw evidence; the analyzer records all supported flags and selects the
first class in the order above. That deterministic precedence is bookkeeping, not a causal
claim. The result must distinguish an observed identity from an inferred mechanism.

**Pre-registered readings:**

- **R18-1 integrity:** all four frozen hashes match; manifest is measured; 24/24 counted runs and
  48/48 client rows are complete; all client/server NDJSON inputs parse; sequence joins are causal
  and wrap-safe. Any missing input, ambiguous same-generation mapping, or census mismatch is
  `could-not-run` (exit 2).
- **R18-2 J1 reconstruction:** exact counts above reproduce; all 49 non-unit intervals classify
  without `unresolved`; the analyzer reports exact `+2` and `-2` width-boundary episode counts and
  whether every one of the 32 off-mode applications is downstream of those identities. Failure is
  `residue` (exit 1), never permission to loosen `0.01`.
- **R18-3 J3 census:** 15/15 hard events join end-to-end. `unresolved=0` is required for a fully
  characterized hard residue; any unresolved event makes the overall verdict `residue` (exit 1).
- **R18-4 route:** `characterized` (exit 0) requires R18-1 through R18-3 and at least one distinct,
  parameter-free mechanism family that can be stated from source plus exact trace ordering. A
  family may describe **when already-decoded correction evidence becomes active**; it may not
  alter h6, width 2, validator windows, RTT, cadence, or any acceptance bar. Otherwise verdict is
  `residue`. A characterized family is eligible only for a separate preregistered implementation
  experiment and fresh R10 validation; it is not a fix.

**Required controls and self-test before the governed read.** Red-first fixtures cover frozen-hash
mismatch, incomplete grids, a correction whose Q appears only later, ordinary Q=0, ushort wrap,
ambiguous generation, fabricated cross-process time proximity, incorrect 32/17 arithmetic,
unclassified non-unit intervals, one unresolved hard event, and exit 2. Exact reconstruction and
the green characterized route come last. The analyzer must expose `--json` and `--self-test`.

**Frozen outputs.** JSON:
`Artifacts/d-3-r9-residue-recon.json`; result:
`docs/MULTIPLAYER_D3_R9_RESIDUE_RECON_RESULT.md`. The result begins with the standing one-scene,
same-process/B2-3-unclaimed envelope line and is frozen on writing.

**Disposition.** No outcome edits runtime, traces, Unity assets, wire, RTT, ingress windows,
cadence, Simulation, protocol or prior frozen results. If characterized, author a new ruling
before code and validate only on fresh R10. If residue, stop D-3b mechanism fitting from R9 and
write an explicit scope-bounded D-3b closure/route ruling: remaining clock/window work belongs to
a separately reviewed D-3 successor capable of owning atoms. Neither outcome makes the original
D-3 soft/hard gate green.

**Pre-declared atoms: 0.** `Tools/**` + docs only. Ledger row 18 carries the milestone.

**2026-08-14 source-domain erratum, before analyzer creation/governed read.** Commit `3d42572`
incorrectly invited prediction-branch reporting "at the authoritative tick." Source inspection
showed those two event fields occupy different documented tick spaces and the archive omits the
resolved local-history key L*. The wording above now forbids that invalid join. Frozen hashes,
event counts, causal classes, R18-1 through R18-4, exits and disposition are unchanged; the
erratum prevents a false characterization rather than fitting the result.

---

## 26. ROW 19 RULING — 2026-08-14 — close D-3b by scope and route its residual

**Standing.** Row 18 is frozen `residue` in
`MULTIPLAYER_D3_R9_RESIDUE_RECON_RESULT.md` (SHA-256
`a7116f9cb67c3009024ea8a169c31fb133c93a750c36fb4cda93c7f1ef540607`). It binds the route:
stop fitting D-3b mechanisms from R9 and write a scope-bounded closure. Row 17's frozen refusal
remains SHA-256 `044717380109c1e6f8906241ff919e57bc9bf9f0fb7716d142b5685b4303e9f6`.
This row is an administrative/source-census disposition, not another estimator experiment.

**Question.** Has D-3b delivered every behavior that can honestly live in its activation-only,
zero-protocol-atom charter, with remaining defects explicitly routed rather than hidden?

### C1 — landed activation census

The source/result census must establish all of the following without changing code:

1. predicting-owner client session composition, host-never-predicts guard, owner binding and
   two-writer suppression remain landed;
2. server corrections, client sequence-keyed history resolution, policy ladder and live prediction
   controller remain landed with protocol v10;
3. the row-6b exhausted-history absorbing hard-snap loop remains structurally dissolved and RHX
   non-absorbing in every later measured matrix;
4. rollback pending-event eviction uses the session's one `CommittedEventLog`, and the commit drain
   remains ordered before governed despawn execution;
5. row-11 instruments remain live, while every refuted row-12/13/14/17 experimental stamp seam and
   its experiment-only pins are absent after its frozen refusal;
6. surface remains v10 / `c84c03cf571ad49e` / 414 lines / golden `44dc8771…5671e7`, and D-3b
   spent no atom after the v10 activation append.

Any false statement makes the closure `could-not-run`; do not repair it inside this row.

### C2 — residual inventory, required verbatim in the closure

- D-11a remains real: the live client RTT lookup produced zero throughout R5; re-enabling RTT lead
  interacts with the inclusive admission window and may require a versioned Simulation contract.
- The standing estimator/call site after all refusals is the row-11 path; designed absolute stamp
  margin is not proven. Cadence remains ineligible.
- R9 J1 missed off-mode in one row; row 18 left 16 non-unit causal intervals unresolved.
- R9 J3 had 15 unexplained hards; row 18 identified 10 exact stamp transitions and left five
  velocity hards unresolved. The archive lacks Q-to-local-L* branch identity.
- The original clean `soft <= 2.0/s`, thrust-bias `<0.3`, hard/attribution acceptance and D-3 Done
  gate are not satisfied.
- B2-3's separate-process envelope remains unclaimed.

Omitting, weakening or renaming one of those as a pass makes the closure `residue`.

### C3 — ruled closure and route

If C1 and C2 hold, record exactly:

> **D-3b CLOSED — activation landed, absorbing failure fixed, residual routed.**

`CLOSED` is scope closure, not `fixed`, `accepted`, `D-3 PASS`, or shipping readiness. It ends
D-3b's zero-atom estimator/cadence row series. No row 20 may implement another D-3b clock filter,
headroom, deadband, activation delay or cadence variant.

The residual clock/admission contract is routed to a separately reviewed **D-3 successor**
(working name D-3c, not reserved as a version number here). Its scope review must own, together:

- the correct RTT carrier and convergence rule;
- the `FutureTicks`/`StaleTicks` admission-window interaction and any resulting protocol atom;
- exact correction Q -> resolved local L* / branch-state instrumentation if still required;
- a fresh preregistered matrix, attribution and refusal boundary;
- the clean soft/bias gate and the separate-process B2-3 limitation.

R9 is training only for that review. D-3c receives no implementation authority from this closure.

### C4 — plan routing after closure

R25 requires D-4's conditional scope review next. Row 19 therefore routes to a zero-code D-4
source census before any new versioned implementation. If D-4 has no surviving original-scope
defect, record its slot `SKIPPED — reserved and unspent`; D-6 then takes the next free version.
If anything survives, stop and write a reduced D-4 bundle before code. Lane-free D-10 may continue
in parallel and remains D-11's independent prerequisite.

**Gates and output.** Result: `docs/MULTIPLAYER_D3B_SCOPE_CLOSURE.md`, frozen on writing. It must
cite source/test/result evidence for every C1 item, reproduce C2 verbatim in substance, use the
exact C3 closure sentence, and name D-4 + lane-free D-10 routing. No Unity test or matrix is
required because this row changes no asset; current surface is re-read and recorded. C1–C4 all
hold => `closed-scope-bounded`. Any census failure => `could-not-run`; any claim inflation or
residual omission => `residue`.

**Pre-declared atoms: 0.** Docs/source census only. No code, tool, artifact, Unity asset, protocol,
wire, threshold, runtime or frozen-result edit. Ledger row 19 carries the disposition.
