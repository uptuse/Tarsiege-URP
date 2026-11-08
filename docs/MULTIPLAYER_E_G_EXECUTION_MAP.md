# Let Gravity Wait — Phase E→G Execution Map

**Written:** 2026-08-01, against commit `32b2318` (working tree dirty).
**This document holds decomposition, lanes, bundle boundaries and blockers only.**

- Invariants and contracts → [`MULTIPLAYER_DESIGN.md`](MULTIPLAYER_DESIGN.md), cited by `§C` anchor.
- Phase sequence and budgets → [`MULTIPLAYER_PLAN.md`](MULTIPLAYER_PLAN.md).
- Bot sequence → [`BOT_PLAN.md`](BOT_PLAN.md). Decisions → [`adr/`](adr/).
- Volatile status → `STATUS.generated.md`.

**This document does not restate gates that `MULTIPLAYER_PLAN.md` already owns**, and it does not
invent phases. It answers one question the plan deliberately leaves open: *given that E, F and G are
each large, what is the smallest set of independently-shippable bundles, which of them need Unity,
and which can be built and fully tested before Phase D lands?*

**One structural claim, stated up front for pushback.** The plan reads as a serial chain — D, then E,
then F, then G. It is not one. Roughly **60% of the named E/F/G work is schema, tooling, service and
policy work that never opens the Editor**, and most of it is a *prerequisite* for the Unity work
rather than a consequence of it. The plan's own words say so: "Required before any bandwidth gate: a
bit-level wire schema, and packet captures for …". That schema is a table and a validator. Nothing
about it waits on prediction. Treating E/F/G as serial-after-D leaves the longest-lead items — the
identity boundary and the relevancy decision — to start last, which is exactly backwards.

**Section 14 is the operative recommendation.** Everything before it is the derivation.

---

## 0. Ground truth this map was built against

Recorded because a decomposition is only valid against a tree state, and this one rots like every
other current-state claim in this repository. Re-derive from `STATUS.generated.md` before acting.

| Fact | Evidence |
|---|---|
| A1 shipped: Linux headless server + Linux/Mac clients, NDJSON trace schema v1, pcap capture, container smoke, repeated-session soak | `Tools/build-multiplayer.sh`, `Tools/smoke-linux-server.sh`, `Tools/smoke-two-process.sh`, `Tools/soak-multiplayer.sh`, `Tools/docker/linux-player.Dockerfile` |
| B1 ran and **failed** — prediction stays required; `impaired-150` failed on server tick overruns (up to 38 ticks backlog) and 4.4–5.9 m authoritative discontinuities | `MULTIPLAYER_B1_RESULT.md`, `Artifacts/multiplayer-b1-final-20260801-r7` |
| A2 largely landed: `Tarsiege.Simulation` asmdef, `SimContext`, `SimPipeline`/`SimStage`, `EntityPolicy`, `SimulationContentManifestBuilder`, `ProtocolMessageRegistry`, `StableIdRegistry<T>`, `SimFieldAttribute`, `StateHashBuilder`, `IComponentStateAdapter`, deterministic RNG, `PlayerMovementStateCodec` (77 B) | `Assets/Scripts/Simulation/*.cs` |
| **Two non-overlapping §C9 gates**, by design: Roslyn over `Runtime`/`Networking` with a ratcheted baseline (SIM001–SIM007, 144 findings), and shell/awk over `Assets/Scripts/Simulation` + asset tables at zero tolerance (A2-001…A2-008) | `Tools/boundary/`, `Tools/check-simulation-boundary.sh`, `MULTIPLAYER_A2_LINT.md` |
| C, B2 and D have not started. No capture/restore aggregate, no shadow simulation, no prediction, no reconciliation | absence of any adapter registry population; `network-prefabs.tsv` records `simulation=ServerOnly` for `Player.prefab` |
| `origin` is configured and reachable; its default branch is `master`. The local release workflows are not present on that hosted default branch, recent hosted runs are red/cancelled, and `master` reports `protected=false` (detailed protection/ruleset APIs return 403 on the current private-repository plan). | `Tools/release/remote_truth.py`; `Tools/release/evidence/g8.remote-truth.json` |
| **No identity, auth, lobby, relay or matchmaking package is installed**, deliberately | `Packages/manifest.json`; `MULTIPLAYER_TEMPLATE_AUDIT.md` §Decision |
| ADR-0005 (relevancy ↔ anti-cheat) is **Proposed**, and self-declares that it **blocks Phase E** | `adr/0005-relevancy-anticheat-tradeoff.md` |
| The console-evidence CI job is `continue-on-error` against an uncalibrated baseline | `.github/workflows/multiplayer.yml`, job `a2-evidence` |

---

## 1. The decomposition principle — freeze the artifact contract, not the code

Non-Unity lanes can run ahead of Unity lanes **only** where a versioned artifact sits between them.
Where one exists, the tool is written and fully tested against golden fixtures, and works unchanged
the first time a real build emits the artifact. Where one does not, the tool is guesswork.

This project already proves the pattern twice. `Tools/analyze-b1.py` is 583 lines of gate logic with
`Tools/test-analyze-b1.py` exercising it against hand-built event dicts — no Unity, no build. And
`Tools/boundary/a2/golden/protocol-vectors.tsv` freezes the wire bytes of `PlayerMovementState` so
that a codec change is a reviewable diff rather than a mystery.

**Four artifact contracts carry all of Phase E→G.** Each is a file format, owned by a non-Unity
lane, consumed by Unity code that must conform:

| Contract | Format owner | Unity conforms by | Exists today |
|---|---|---|---|
| **Wire schema** — every message, field, bit width, delivery, budget | `Tools/wire/schema/*.tsv` | codecs round-trip the golden vectors | partial: `codec-sizes.tsv`, `protocol-messages.tsv`, `golden/protocol-vectors.tsv` |
| **Evidence envelope** — trace records, metric identity, percentile discipline, run manifest | `Tools/evidence/` | `NetworkTraceRecorder` emits conforming NDJSON | partial: NDJSON schema v1, `manifest.json` shape in `b1-latency-matrix.sh` |
| **Reason-code registry** — §C13 correction/rejection/relevance causes | `Tools/boundary/a2/reason-codes.tsv` | diagnostics emit registered codes only | **no** |
| **Feature record** — §C14 Definition of Done, per network-relevant system | `Tools/boundary/a2/feature-dod.tsv` | a system without a row fails the lint | **no** |

Everything in §14 is downstream of getting these four written before the code that fills them.

**Python convention for new lanes.** `Tools/analyze-b1.py` is hyphenated and therefore not
importable, so its test loads it through `importlib.util.spec_from_file_location`. New packages use
underscore module names (`Tools/wire/decode.py`, `Tools/wire/test_decode.py`) so ordinary imports
work. This is a deliberate deviation from the existing file, not an oversight; the existing file is
not renamed, because renaming it invalidates the frozen `b1-latency-matrix.sh` command line.

---

## 2. Lane taxonomy

| Lane | Meaning | Can an Opus lane start it before D lands? |
|---|---|---|
| **N** | No Unity. Shell, Python, C#-on-dotnet, tables, service code. Tested against fixtures. | Yes |
| **U** | Needs the Editor, a player build, or Unity APIs. | No |
| **H** | Split: an N half (format, validator, analysis) and a U half (the emitter or the runtime). | The N half, yes |

A second, independent axis — **where the work can be finished**:

| Class | Meaning |
|---|---|
| **Local** | Completable on one machine or a LAN with containers. No account, no cloud. |
| **Cloud-authority** | Cannot be faked. Needs a real internet path, a real account system, real money, or real players. |

The two axes are orthogonal, and conflating them is the usual way service work gets deferred: the
discovery service is **N + Local** to build and test, and **N + Cloud-authority** to validate.

---

## 3. Dependency DAG

Edges are *blocking* dependencies. Absence of an edge is a claim that the two can proceed
concurrently, and is the point of the exercise.

```
        ┌──────────────────────── non-Unity lanes (no D dependency) ─────────────────────┐
        │                                                                                │
   E1 wire schema ──► E2 capture decode ──┐                                              │
        │                                 ├──► E9 budget ledger + scale report           │
   E3 evidence envelope ──────────────────┘         │                                    │
        │         │                                 │                                    │
        │         └──► G4 observability ──► G7 soak │                                    │
        │                                     ▲     │                                    │
   E6 relevancy decision (ADR-0005) ──┬──► G9 anti-cheat posture                          │
        │                             │                                                  │
   F1 §C14 DoD validator              │     G1 discovery svc ──┐                          │
        │                             │     G2 identity svc ───┼──► G8 deploy ──► G10 cost│
        │                             │     G5a replay format ─┘         ▲               │
        └─────────────────────────────┴───────────────────────────────────┘               │
        └────────────────────────────────────────────────────────────────────────────────┘
                              │                    │              │
   ═══ Phase D (prediction, §C16 command lifecycle) ═══════════════════════════════
                              │                    │              │
                              ▼                    ▼              ▼
                     E4 load driver (U)      E8 overrun      G3 reconnect (U)
                              │              terminal path        │
              ┌───────────────┼────────────┐      (U)             │
              ▼               ▼            ▼                      │
       E5 scale orch    E7 relevancy   F2-A damage spine (U)      │
         (N, runs U)     impl (U)            │                    │
              │               │              ├── F2-B projectiles ┤
              │               │              ├── F2-C hitscan/beam┤
              │               │              ├── F2-D homing/lock ┤   all parallel
              │               │              ├── F2-E deployables ┤   after F2-A
              │               │              ├── F2-G base/objectiv┤
              │               ▼              │                    │
              │        F2-F packs (jammer/cloak needs E7)          │
              │               │              │                    │
              │               │              ├── F2-H CTF/match ───┤
              │               │              └── F2-I vehicles ────┤
              │               │                       │            │
              ▼               ▼                       ▼            ▼
        E-GATE (scale 8→64)  G6 spectating      F3 bot T1 ──► F6 bot decision
                                                   ▲
                                        F4 locomotion table (H) ──► F5 competence floors
```

Edge table, for the edges that are easy to get wrong:

| From | To | Why the edge exists |
|---|---|---|
| E1 | E2 | A decoder cannot attribute bytes to a message type that has no declared layout. |
| E3 | E9, G4, G7 | Every downstream report uses one percentile/window/warm-up definition, or the numbers are not comparable across runs. |
| E6 | E7, G6, G9, F2-F | Relevancy is one decision with four consumers. Deciding it late forces rework in three phases. |
| D | E4 | The load driver emits `PlayerCommand`. §C16 defines the type, widths, wrap rules and acceptance windows. |
| E4 | E5, E7, F2-* | Nothing is measurable at 8+ players without a synthetic producer, and no F wave can prove a bandwidth budget without load. |
| F2-A | F2-B…F2-I | §C5: committed-event and lifecycle paths precede death and projectile migration, because `Health.ApplyDamage` calls `Destroy`. |
| E7 | F2-F | Jammer and cloak *are* relevancy modifiers. Migrating them under an undecided visibility policy migrates them twice. |
| G1, G2 | G8 | A deployment that cannot register a server or accept an identity deploys nothing useful. |
| G5a | G6 | A spectator is a replay reader pointed at a live stream; sharing the format avoids two serializers. |
| **not** D → E1/E2/E3/E6/F1/G1/G2/G4/G5a/G8/G9 | — | These consume a *schema*, not a prediction loop. This is the parallelism the map exists to expose. |

---

## 4. Phase E bundles — synthetic scale and relevancy

### E1 · Wire schema registry — **N, Local**

The plan's hard precondition for every bandwidth gate. Today's tables cover the *sizes* of a codec
and the *declarations* of RPCs; they do not describe a wire format.

| | |
|---|---|
| **New** | `Tools/wire/schema/messages.tsv` · `Tools/wire/schema/fields.tsv` · `Tools/wire/schema/quantization.tsv` · `Tools/wire/schema.py` · `Tools/wire/test_schema.py` · `docs/WIRE_SCHEMA.md` |
| **Touched** | `Tools/boundary/a2/codec-sizes.tsv`, `protocol-messages.tsv` (become generated views of the registry, not independent tables) · `Tools/check-simulation-boundary.sh` (A2-006/A2-007 read the registry) |
| **Tests** | `test_schema.py`: every field has a bit width and a quantization rule; declared sizes are arithmetically consistent; a field added without a width fails; a quantization step change without a protocol bump fails. Fixture trees under `Tools/wire/fixtures/` mirroring the `Tools/boundary/a2/fixtures/rule-*` + `unable-*` convention, including negative fixtures asserting exit 2 for an unreadable registry. |
| **Gate** | The registry reproduces `golden/protocol-vectors.tsv` byte-for-byte from declarations alone. A hand-edited golden without a matching registry change fails. |
| **Risk it removes** | Bandwidth "measured" from a format nobody wrote down is bandwidth derived, which the plan forbids. |

### E2 · Capture decode and bandwidth attribution — **N, Local** · *dep E1*

Turns `server.pcap` into per-message-type and per-entity-type byte accounting. This is what makes
"track bandwidth and correction metrics **by type**" enforceable rather than aspirational.

| | |
|---|---|
| **New** | `Tools/wire/decode.py` · `Tools/wire/attribute.py` · `Tools/wire/test_decode.py` · `Tools/wire/test_attribute.py` · `Tools/wire/fixtures/pcap/*.pcap` (synthesized, not captured) |
| **Touched** | `Tools/smoke-linux-server.sh` (`--pcap` output feeds the decoder; capture stays as-is) |
| **Tests** | Round-trip: encode a frame from the E1 registry, write a synthetic pcap, decode, assert per-type totals. UDP fragmentation and MTU accounting. Retransmission double-counting. A frame whose declared size exceeds `message_max_size_ceiling_bytes` is an error, not a warning. |
| **Gate** | Decoded totals reconcile with the pcap's own byte count to within framing overhead, and the residual ("unattributed") bucket is reported, never silently absorbed. |
| **Note** | Synthetic pcaps are legitimate input for *decoder* tests and illegitimate as *bandwidth evidence*. The tool must refuse to emit a gate verdict from a fixture-tagged capture. |

### E3 · Evidence envelope and reason-code registry — **N, Local**

Generalizes the measurement hygiene currently hand-rolled inside `analyze-b1.py` and
`b1-latency-matrix.sh`, and creates the §C13 registry that does not exist.

| | |
|---|---|
| **New** | `Tools/evidence/envelope.py` (percentile with declared window/warm-up/outlier rule; run manifest schema; reference-hardware record) · `Tools/evidence/manifest.py` · `Tools/evidence/test_envelope.py` · `Tools/boundary/a2/reason-codes.tsv` · `Tools/boundary/a2/trace-events.tsv` |
| **Touched** | `Tools/check-simulation-boundary.sh` (new rule: a diagnostic emitting an unregistered reason code fails) · `Tools/analyze-b1.py` (migrates onto the library; its frozen B1 result must reproduce bit-identically as the migration test) |
| **Tests** | Percentile identity: the library reproduces every number in `MULTIPLAYER_B1_RESULT.md` from the archived `analysis.json`. Reason codes are unique, and every §C13 category has at least one. Trace-event schema versioning is **per event**, not one global integer. |
| **Gate** | Re-running the migrated analyzer over `Artifacts/multiplayer-b1-final-20260801-r7` reproduces the recorded verdict exactly, including the failure. |

### E4 · Synthetic load driver — **U** · *dep D*

Scripted command agents. Not shipping bots (ADR-0006), no decision layer, no navigation bar.

| | |
|---|---|
| **New** | `Assets/Scripts/Networking/Evidence/LoadDriver.cs` · `LoadProfile.cs` (declarative: movement pattern, fire cadence, relevance-churn pattern) · `Assets/Tests/EditMode/Networking/LoadProfileTests.cs` |
| **Touched** | `Assets/Scripts/Networking/Evidence/B1ScenarioCoordinator.cs` — **retired into the load driver, not left beside it** |
| **Tests** | A profile produces identical command streams across two runs at the same seed. Commands respect §C16: one per tick, quantized, no synthesized pressed edges, defined behaviour when render frames straddle ticks. |
| **Gate** | A driver-produced session and a human-produced session are indistinguishable at the command-accept stage — same validation path, same rate limits, no bypass. |
| **Boundary hazard** | This is the *second* synthetic input path in the tree. If `B1ScenarioCoordinator` survives alongside it, both §C9 gates must police two producers forever, and the frozen B1 command line pins the old one. Retire it in the same change, and re-run the archived B1 matrix once against the replacement to prove equivalence before deleting. |

**Implementation update (2026-08-14):** `scale-v1` is bound inside
`NetworkPlayerOwnership` before the shared production `SubmitBuiltCommand` seam, and
`Tools/scale/native_load_driver.py` now supplies the separately executable target-build launcher.
It starts one dedicated server plus 1–64 standalone clients, selects the deterministic profile,
captures the real UDP stream with `tcpdump`, applies the A2-008 console baseline, and writes E5's
fail-closed `native-evidence.json`. It refuses remote-host topologies until a remote executor exists.
The remaining E4/E5 evidence blocker is an attested native Linux server/client build and host, not
an unwired command producer. The legacy B1 producer remains only because its frozen-archive
equivalence/retirement gate has not been rerun.

### E5 · Scale orchestration — **N (drives U builds), Local**

8 → 16 → 32 → 64 in target builds, on containers, following the existing smoke pattern.

| | |
|---|---|
| **New** | `Tools/scale/run-scale.sh` · `Tools/scale/topology.tsv` (client count, host distribution, impairment per client) · `Tools/scale/test_topology.py` · `Tools/docker/scale-compose.yml` |
| **Touched** | `Tools/docker/linux-player.Dockerfile` (unchanged image; referenced) |
| **Tests** | Dry-run mode against a stub binary that emits conforming NDJSON — the whole orchestrator is testable with no Unity artifact at all. Port allocation, container teardown, partial-failure reporting, and a hard refusal to report a run where any client failed to connect. |
| **Gate** | A 64-client dry run completes, produces 65 conforming traces and one pcap, and the aggregate report names every process. |
| **Local vs cloud** | Fully local. Client CPU contention on one host is a confound for the *client render* gate but not for the *server CPU* or *bandwidth* gates; the topology file must record which host each client ran on so the report can refuse to state a render percentile from a co-tenanted run. |

### E6 · Relevancy decision — **N, Local (threat model) + Cloud-authority (playtest)**

**Implemented 2026-08-14.** ADR-0009 supersedes ADR-0005 and binds the hybrid policy, the
community-server anti-cheat posture, delayed public spectators, and the 64-player query schedule.

| | |
|---|---|
| **Landed** | `docs/RELEVANCY_THREAT_MODEL.md` · `Tools/relevancy/occlusion_cost.py` · deterministic 685-collider Unity export · Unity Physics cost probe · `adr/0009-hybrid-relevancy-and-community-anticheat.md` |
| **Cost status** | 4,032 ordered relations refresh at 10 Hz in six batches of 672. The current Unity Editor probe is 1.1191 ms p99 with zero managed allocation against ADR-0009's provisional 2 ms slice. Native 64-player confirmation remains part of §7.2, not a local-editor release claim. |
| **Remaining falsification** | Real-player popping/readability and the scripted 900 m carrier shot remain release gates. They can supersede the decision; they no longer leave the implementation policy undefined. |

### E7 · Relevancy implementation and automated observer — **H** · *dep E6, E4*

| | |
|---|---|
| **New (U)** | `Assets/Scripts/Networking/Relevancy/RelevanceSolver.cs` · `SpottingModel.cs` · `RelevanceHysteresis.cs` · `Assets/Tests/PlayMode/RelevancyTests.cs` |
| **New (N)** | `Tools/relevancy/observer.py` — consumes traces and asserts the visibility invariant offline · `Tools/relevancy/paths/*.tsv` — the path dataset |
| **Tests** | Tier transitions are hysteretic and rate-bounded. Every relevance transition emits a registered E3 reason code. A carrier is never downgraded below the coarse tier. |
| **Gate** | See §7.2. |
| **Why the observer is N** | "No in-sight player disappears needs an automated observer and path dataset." Both are trace analysis over a declared path set. Writing them in Unity would make the assertion untestable without a build. |

**Implementation update (2026-08-14):** the bounded solver, server-owned spot leases, six-batch
schedule, presentation-only stale-pose hold, path observer, and focused PlayMode tests are landed.
The exact/coarse transport binding remains a protocol-v11 task: NGO object hiding can withhold exact
`NetworkTransform` state, but coarse carrier/spot data needs its own E1-declared schema and may not be
faked by leaving the exact object visible.

### E8 · Server overrun terminal path — **U** · *may be pulled into D*

The pure ordered policy and its production activation are landed. The serial host emits a typed
server/live-only completed-tick callback after backlog accounting; the shipping composition binds a
session-generation-scoped coordinator, explicitly records telemetry/replay as absent today, closes
connection approval after the shed receipt, obtains a reason-bearing authoritative match-abort
receipt, and only then shuts down transport. The zero-tolerance operational budget is the shortest
non-collapsed ladder: observation 1 sheds, 2 refuses, 3 aborts.

| | |
|---|---|
| **Touched** | `Assets/Scripts/SimulationUnity/SimulationHost.cs` · `Assets/Scripts/SimulationUnity/IAuthoritativeCompletedTickObserver.cs` · `Assets/Scripts/Networking/Bootstrap/ServerOverrunRuntime.cs` · `Assets/Scripts/Networking/Bootstrap/NetworkSessionController.cs` · `Assets/Scripts/Networking/Simulation/SandboxSimulationSessionInstaller.cs` · `Assets/Scripts/Runtime/Match/IAuthoritativeMatchTermination.cs` · `Assets/Scripts/Runtime/Match/MatchDirector.cs` |
| **Gate** | A server driven past its budget sheds telemetry batching and replay recording first, refuses new connections second, and aborts with a registered reason code third — in that order, provably, and never by dropping a logical tick. |
| **Standing** | Production path landed; focused evidence is 11/11 EditMode and 3/3 PlayMode. Native 64-player CPU evidence remains a separate E-GATE requirement. |

### E9 · Per-type budget ledger and scale report — **N, Local** · *dep E2, E3*

| | |
|---|---|
| **New** | `Tools/boundary/a2/bandwidth-budget.tsv` (per entity-type and message-type allocation, summing to the per-client total) · `Tools/evidence/scale_report.py` · `Tools/evidence/test_scale_report.py` |
| **Touched** | `Tools/check-simulation-boundary.sh` — a §C11 policy whose declared `Budget` has no ledger row fails; the ledger sum exceeding the per-client total fails |
| **Gate** | The report fills the `MULTIPLAYER_PLAN.md` budget table from artifacts, with a named source for each cell and an explicit `not measured` for each cell without one. No cell is ever computed by arithmetic from another cell. |
| **Why it matters most for F** | Nine migration waves against one unattributed shared budget is exactly the failure §C11 names. The ledger must exist *before* wave B, not after wave I. |

---

## 5. Phase F bundles — gameplay breadth and shipping bots

### F1 · §C14 Definition-of-Done record and validator — **N, Local**

§C14 is fifteen prose questions applied to "every game-affecting feature." Fifteen questions × nine
waves × review-by-reading is where migration throughput dies.

| | |
|---|---|
| **New** | `Tools/boundary/a2/feature-dod.tsv` (one row per network-relevant system, fifteen answer columns plus the five extra local-only columns) · `Tools/boundary/a2/fixtures/rule-9-*` fixture trees |
| **Touched** | `Tools/check-simulation-boundary.sh` (new rule A2-009) |
| **Tests** | A prefab in `network-prefabs.tsv` with no DoD row fails. A `Local-only` row that has not answered the five extra items fails. A row citing a stable ID that no longer exists fails. An answer column left blank fails — deferred debt is a failing state, per §C14. |
| **Payoff** | Turns each migration wave's review from a reading exercise into a diff. This is the single largest throughput lever in F and it costs nothing but a table and a rule. |

### F2 · Gameplay migration waves — **U** · *dep C, D, F1, E9*

Sequenced from the code, not from a feature list. `F2-A` is serial and blocks everything; `F2-B`
through `F2-E` and `F2-G` are mutually independent; `F2-F` waits on relevancy; `F2-H` and `F2-I` are
late for stated reasons.

| Wave | Files | Why it sits here | Blocks |
|---|---|---|---|
| **F2-A · damage spine** | `Runtime/Core/Health.cs`, `DamageInfo.cs`, `TargetableEntity.cs`, `Team.cs`, `Runtime/Weapons/Explosion.cs` | §C5 is explicit: committed-event and lifecycle paths precede death and projectile migration, because `Health.ApplyDamage` fires three events, raises `GameEvents.RaiseObjectDestroyed`, then `Destroy`s the object — and no state restore undoes that. Predicted death becomes a state flag; despawn becomes a committed effect. | all |
| **F2-B · projectile weapons** | `Runtime/Weapons/Projectile.cs`, `ProjectileWeaponDef.cs`, `WeaponController.cs`, `FireContext.cs`, `AmmoInventory.cs`, `Runtime/Movement/SpinfusorDisc.cs` | Carries the ≥200 concurrent-projectile budget and the spawn-once-deterministic-trajectory protocol the plan says must be specified. Highest bandwidth risk in the game — go early, while the ledger still has room. | E-gate credibility |
| **F2-C · hitscan and beam** | `HitscanWeaponDef.cs`, `BeamWeaponDef.cs` | Needs lag-comp rewind (16 ticks history, 12 accepted) and one of the two `UnityEngine.Random` findings (spread) reassigned to a §C7 stream. | — |
| **F2-D · homing, lock, flares** | `HomingMissile.cs`, `MissileLock.cs`, `Flare.cs`, `Runtime/Vehicles/FlareDispenser.cs` | The other `UnityEngine.Random` finding (flare seduction) — a server-only decision whose *result* is replicated, per §C7. Lock state duplicates team, which F3 is fixing. | — |
| **F2-E · deployables** | `DeployableMine.cs`, `DeployableWeaponDef.cs` | First entity that must declare a §C6 dynamic-collider prediction class. Small, and a good proving ground for the policy before the base systems arrive. | — |
| **F2-F · packs** | `Runtime/Packs/PackController.cs`, `CloakState.cs`, `JammerField.cs` | **Waits on E7.** Jammer and cloak modify relevancy directly; migrating them under an undecided visibility policy migrates them twice. Also carries a §C8 hazard: `PackController` dispatches on substrings while §C8 says identity is never a name. | — |
| **F2-G · base and objective systems** | `Runtime/Base/*` (13 files: `Generator`, `PowerNetwork`, `PoweredObject`, `ForceField`, `InventoryStation`, `VehicleStation`, `RepairableSwitch`, `SensorNetwork`, `PulseSensor`, `BaseTurret`, `StructureShatter`, `TurretBarrelDef`, `BaseLabel`) + `Runtime/AI/TurretBrain.cs`, `TargetFilter.cs` | This is where "server-authoritative timers keep wall-clock until their Phase F slot" comes due — the bulk of the 76 SIM001 findings. Large, but internally parallel across subsystems once the clock migration pattern is set by the first one. | — |
| **F2-H · CTF and match** | `Runtime/Match/CarryableFlag.cs`, `FlagStand.cs`, `MatchCore.cs`, `MatchDirector.cs`, `MatchWorldReset.cs` | §C16 despawn ordering: an entity's last state and its committed death/score events have a specified order, "or kill feeds and scoring race each other." Needs F2-A's committed-effect path proven under load first. | F3 match start |
| **F2-I · vehicles** | `Runtime/Vehicles/VehicleRoot.cs`, `VehicleSeat.cs`, `FlyerMotor.cs`, `VehicleJetRig.cs`, `VehicleDefinition.cs` | The plan's labelled **known-unplayable interim**: server-authoritative and interpolated means the driver eats full RTT. Land it labelled, then follow *immediately* with driver prediction. §C15.1 applies — `FlyerMotor` is a second integrator under the same one-implementation-per-locomotion-type rule. `VehicleDefinition` carries no seats or weapons, so "new content works automatically" does not hold here. | F6 vehicle use |

**F2-A implementation update (2026-08-14):** the damage spine's mechanism was already landed by
the C5/D lifecycle work: predicted death is reversible state, damage/death events leave through the
committed-event path, `Health.TryExecuteCommittedDespawn` is the sole governed removal seam, and
tombstones preserve retired victim identity. Focused Unity tests for health death commitment,
despawn execution, and lifecycle ordering are green. This closes F2-A's code dependency for later
waves; it does not claim the per-wave native dedicated-server/load/bandwidth exit criteria below.

**Per-wave exit criteria, identical for all nine:** a filled `feature-dod.tsv` row; a passing entity
policy validation; a ledger row whose measured bandwidth is within its allocation under E5 load; zero
new findings above the §C9 baselines; and a dedicated-server test with remote clients — never host
(§C11).

### F3 · Bot T1 permanent infrastructure — **U** · *dep A2/C/D*

Per `BOT_PLAN.md` T1. Not a parallel bot track — it is ordinary correctness work that ADR-0006
reclassified out of the bot project.

| | |
|---|---|
| **Touched** | `Runtime/Core/SpawnAllocator.cs`, `SpawnPoints.cs`, `Registry.cs`, `LocalPlayerContext.cs` · `Runtime/Weapons/WeaponController.cs` (`Initialize` is the existing team seam) · `Runtime/Match/MatchDirector.cs` · `Assets/Tests/EditMode/SpawnAllocationTests.cs`, `StaticResetTests.cs` (both exist; extended) |
| **Content** | `InputSample`/`PlayerCommand` as two types with an explicit latching stage; authority-owned roster with one declared source of truth for team (currently duplicated across avatar, health, targetable entity, weapon controller, missile lock and jammer field); deterministic per-team spawn allocation with reservation and clearance (the current picker rescans the scene, uses `UnityEngine.Random`, and selects with replacement); match start from session lifecycle with an explicit zero-human policy; local-player identity off `RegistryOf<PlayerAvatar>.Items[0]`; static-reset audit; a policy preventing non-human runs from writing the human profile. |
| **Gate** | `BOT_PLAN.md` T1.2–3, T1.4–6, T1.7 gates, verbatim. |

### F4 · Locomotion transition table pipeline — **H** · *dep F3 partially; T2 is disposable*

| | |
|---|---|
| **New (U)** | `Assets/Tests/PlayMode/MotorSweepFixture.cs` — sweeps slope × entry speed × heading via the public `PlayerMotor.Tick` on the existing PlayMode fixture |
| **New (N)** | `Tools/bots/transition_table.py` (bake, re-derive, diff) · `Tools/bots/route_schema.tsv` · `Tools/bots/test_transition_table.py` |
| **Gate** | `BOT_PLAN.md` T2.9: the table reproduces measured motor behaviour within a stated tolerance, and re-running after a ski-constant change re-derives it without hand editing. |
| **Hazards to carry** | Traversal costs are **non-additive** — there is no scalar sustainable-speed-per-cell — so the search state must be lifted. Rollout surrogates share the physics scene: layer masks stop raycasts but **not** `CharacterController.Move` through the layer-collision matrix, so use a dedicated scene or a rollout layer admitting terrain only. Every ski figure states its heading assumption; the speed knee and turn-rate cap are on *horizontal* speed. |

### F5 · Competence floors — **H** · *dep F4*

`Assets/Tests/PlayMode/BotCompetenceTests.cs` (new) with floors as data in
`Tools/bots/competence-floors.tsv`. Asserted as **inequalities against floors, never golden values**,
so a motor regression fails as "ski-line 22 m/s < floor 45" rather than as a subjective report.

### F6 · Bot decision layer — **U** · *dep F2 waves, F3, F4, F5*

Commander and coordination, team blackboard and perception, planner selection, combat and aim
solving, vehicle use, packs and deployables, the human command circuit, labelling and backfill
policy, player-count budget. `com.unity.behavior` is **dropped** (ADR-0006); planner choice sits
behind an interface with a hand-written fallback and is chosen here, not earlier.

**What does not survive T2 and must be rebuilt here:** the route schema and its annotations — stable
node/edge identity with a schema version, map and collider revision binding, traversal-mode and armor
compatibility, dynamic-blocker behaviour, multi-floor/door/force-field annotations, reservation
capacity for the full roster, and an invalidation policy for measured edge costs. Also the test
plumbing, which migrates from direct motor field writes to ticked command execution under
`SimContext`. Budget for this rebuild explicitly; ADR-0006 already accepted it.

---

## 6. Phase G bundles — production services and release hardening

### G1 · Discovery and server registry — **N to build (Local), Cloud-authority to validate**

| | |
|---|---|
| **New (N)** | `Tools/services/registry/` — heartbeat ingest, list endpoint, TTL eviction, protocol-version filtering · `Tools/services/registry/test_registry.py` · `docs/DISCOVERY_PROTOCOL.md` |
| **New (U)** | `Assets/Scripts/Networking/Discovery/RegistryClient.cs` — a thin shim; the server-side heartbeat emitter is a few lines in the dedicated-server boot path |
| **Existing** | `Runtime/Net/ServerBookmarkStore.cs` is the honest direct-connect fallback and stays. It is a recents list, not discovery, and its own comment says so. |
| **Local ceiling** | Everything except real NAT/firewall reachability and multi-region placement. A registry that lists servers a client cannot actually reach is the failure mode; **reachability verification requires a real internet path.** |

**Implementation update (2026-08-14):** the bounded loopback registry, TTL/filtering service tests,
Unity discovery protocol, launch configuration, and dedicated-server `ServerHeartbeat` are landed.
The heartbeat is installed on the session object, off by default, and never makes discovery
load-bearing for a running match. Real reachability, TLS, and multi-region operation remain external.

### G2 · Identity boundary — **N to specify and build (Local), Cloud-authority + external account to validate**

**Nothing exists today.** No auth package, no token, no account concept anywhere in the tree. That
makes this greenfield and therefore cheap to get right — and the longest-lead item in the map,
because every option has an account blocker (§11).

| | |
|---|---|
| **New (N)** | `docs/IDENTITY_BOUNDARY.md` · `Tools/services/identity/` — token issue/validate/revoke against a local fake authority · `Tools/services/identity/test_identity.py` |
| **New (U)** | `Assets/Scripts/Networking/Identity/ConnectionApproval.cs` — token validation joins the existing §C8 content-hash rejection at approval |
| **Invariant to fix now** | **The simulation never sees an account.** Identity resolves to an opaque, per-match player slot before `SimContext` exists. Otherwise account identity leaks into `SimState`, into the content hash, and into replays — and the §C14 answer to "what state is captured, restored, hashed, replicated" becomes unanswerable. |
| **Provider-independent half** | Token format, validation path, ban/authorization list, revocation propagation, and the approval-rejection reason codes are all provider-independent and buildable now against a fake issuer. Only the issuer swap is provider-specific. |

**Implementation update (2026-08-14):** `docs/IDENTITY_BOUNDARY.md`, the bounded local fake authority
under `Tools/services/identity/`, and `Assets/Scripts/Networking/Identity/IdentityApproval.cs`
implement and test token parsing, protocol-first validation order, revocation staleness, bans, coarse
client reasons, bounded reconnect reservations, and opaque per-match slot allocation. The
provider-independent Unity evaluator is green. Installing a provider token validator into the frozen
v10 NGO approval payload, live revocation polling, and a real provider adapter remain open; the content
hash is still incomplete and therefore must not become a live compatibility gate.

### G3 · Reconnect and session resumption — **U** · *dep D, §C16*

Confirmation-frontier reset and dedup-key discard on reconnect (§C5); late-join baseline with the
inactive-until-acknowledged rule (§C16); bounded full-baseline recovery so a pathological client
cannot force unlimited server work. Tests: `Assets/Tests/PlayMode/ReconnectTests.cs`. The **test
matrix** (drop patterns, timing, mid-flag-carry reconnect, content-hash change during absence) is a
non-Unity table and can be written now: `Tools/evidence/reconnect-matrix.tsv`.

### G4 · Observability backend — **N, Local to build; Cloud-authority to operate** · *dep E3*

NDJSON already exists per process. What does not exist is ingest, retention, correlation across
processes, or a query surface.

| | |
|---|---|
| **New** | `Tools/services/observability/` (ingest, roll-up, retention policy) · `Tools/services/observability/test_ingest.py` · `Tools/evidence/retention.tsv` |
| **Must specify** | Retention. `Artifacts/` already holds 30+ B1 run directories, is gitignored, and the repo's own `.gitignore` records that the disk is ~97% full. Scale and soak artifacts are an order of magnitude larger. A retention policy is not hygiene here, it is a capacity blocker. |
| **Sheddable** | §C2's terminal path sheds telemetry batching under overrun. The backend must treat gaps as expected and labelled, not as data loss. |

**Implementation update (2026-08-14):** the bounded local ingest/query/retention core and loopback
service are landed under `Tools/services/observability/`, including explicit telemetry-gap records
for shedding, restart, and truncation. Native Unity emission into this schema and hosted operation
remain open, so this is a local backend contract rather than production observability evidence.

### G5 · Replay — **H**

- **G5a (N)** — format spec, writer/reader, validator, golden replays: `Tools/replay/format.py`,
  `Tools/replay/test_format.py`, `docs/REPLAY_FORMAT.md`. Buildable now; it is the E1 wire schema
  plus a container and an index.
- **G5b (U)** — the recorder in the dedicated server, and playback in the client.

**G5a implementation update (2026-08-14):** the versioned bounded container, writer, reader,
validator, index, gap/shedding representation, format document, and 22-test suite are landed in
`Tools/replay/` and `docs/REPLAY_FORMAT.md`. G5b remains open; no shipping server records or client
plays this container yet.

Constraint: replay recording is **sheddable work** under §C2's overrun path, so the format must
tolerate a truncated or gapped stream and say so in its header, rather than being a stream that is
only valid when complete.

### G6 · Spectating — **U** · *dep E7, G5a*

A spectator is a maximum-relevance client, which walks straight back into ADR-0005: if spectators
receive everything, spectator credentials become the wallhack. Decide the spectator relevance class
**in E6**, not here. Delay policy (live-minus-N vs true live for casters) is a product decision with
a protocol consequence and belongs in the same ADR.

### G7 · Multi-hour soak — **N, Local** · *dep E5, G4*

`Tools/soak-multiplayer.sh` runs N *short repeated sessions* — a different thing from an unattended
multi-hour single session, and the plan is explicit that "ten minutes is a smoke test; a multi-hour
unattended soak gates shipping."

| | |
|---|---|
| **New** | `Tools/scale/soak-long.sh` · `Tools/evidence/drift.py` (leak, allocation growth, tick-time drift, ID exhaustion, sequence wrap, dedup-key growth) · `Tools/evidence/test_drift.py` |
| **Must exercise** | Sequence and tick **wrap** — §C16 requires defined widths and wrap-comparison rules, and a wrap that only occurs after hours is precisely what a short soak cannot find. Force it with a compressed-counter build rather than waiting for wall-clock. |

**Implementation update (2026-08-14):** `Tools/scale/soak-long.sh`, the uninterrupted-soak
orchestration path, durability schema, and `Tools/scale/drift.py` with its focused suite are landed.
No four-hour native 64-client run is claimed: the server/client builds, E4 executable driver, native
durability emitter, and Linux host remain prerequisites rather than modeled values.

### G8 · Deployment and release — **N, Local to build; Cloud-authority to run** · *dep G1, G2*

| | |
|---|---|
| **New** | `Tools/release/server-image.Dockerfile` (the *shipping* server image; `Tools/docker/linux-player.Dockerfile` is a test harness image and stays separate) · `Tools/release/stage.sh` · `Tools/release/version-gate.sh` (refuses to deploy a build whose protocol version or content hash disagrees with the fleet, per §C8) · `.github/workflows/release.yml` |
| **Blocked by** | The reachable `origin` does not yet contain the local release workflows on its default branch, recent hosted runs are not green, and `master` is not protected. A self-hosted licensed macOS runner, LFS-capable hosted workflow, registry credentials, TLS endpoint, and reachable fleet are still required for enforced deployment evidence. |

**Implementation update (2026-08-14):** the local staging half is landed:
`Tools/release/server-image.Dockerfile` is a non-root headless shipping image distinct from the Xvfb
test harness; `Tools/release/stage.sh` validates a recorded candidate against the fleet before writing
a deterministic server archive and non-deployment attestation. Staging now also runs the
provider-independent G1/G2 service contracts and requires a hashed green Unity report containing
both `DiscoveryProtocolTests` and `IdentityApprovalTests`; matching version numbers alone can no
longer stage a candidate whose discovery/identity boundary is red. `.github/workflows/release.yml`
builds that image context but deliberately has no push/deploy job. Real registry, hosting,
credentials, signing, and a recorded fleet remain external G8 release gates.

### G9 · Anti-cheat posture — **N (decision), Cloud-authority (validation)** · *paired with E6*

ADR-0009 resolves the paired decision: authoritative community-hosted servers and administrators are
the default launch posture. EAC/BattlEye is not a dependency until distribution, commercial,
platform, privacy, and operational ownership exist, and client anti-tamper never relaxes the hybrid
server-side withholding rule.

### G10 · Load and cost validation — **N to model, Cloud-authority to prove** · *dep G7, G8*

`Tools/release/cost_model.py` from measured server CPU and egress (E9's ledger is the input). The
model is buildable now and wrong until a real host prices it: egress pricing, instance ceilings, and
join-churn autoscaling behaviour are all provider facts.

**Implementation update (2026-08-14):** the fail-closed model and its input contract are landed in
`Tools/release/cost_model.py` and `docs/COST_MODEL.md`. It requires separately sourced native scale
cells plus explicit provider pricing/capacity facts, rejects missing measurements and unknown fields,
and always emits `cost-model-not-release-evidence`. The external `audit.cost` gate remains unfilled
until a real autoscaling deployment supplies authoritative prices, capacity, and join-churn behavior.

---

## 7. Gates — synthetic load, relevancy, wire capture

All three follow the project's established method: **preregister the question, the conditions, the
metrics and the pass/fail rule before the run** (`MULTIPLAYER_B1_PREREGISTRATION.md`), freeze the
preregistration by SHA-256 into the run manifest, and let the analyzer's exit code decide.

### 7.1 Synthetic load / scale gate

**Preregistration:** `docs/MULTIPLAYER_E_PREREGISTRATION.md` (new).

| Condition | Value |
|---|---|
| Counts | 8, 16, 32, 64 |
| Topology | one dedicated server, N standalone clients, **never host** (§C11) |
| Build | target builds, not Editor |
| Impairment | at minimum the B1 matrix's 50 ms and 100 ms conditions; 150 ms only after E8 lands |
| Duration | ≥ 10 min per condition; the shipping gate is the multi-hour soak (G7) |
| Repetitions | ≥ 3 fresh processes per condition, per the B1 rule that caught `impaired-150` |

**Pass requires all of:** server frame ≤ 8 ms p95 / ≤ 12 ms p99 at 64 · **zero** tick overruns
(§C2 — a metric, never absorbed) · client prediction + net ≤ 3 ms p95 · client render 63 remotes
1080p High ≤ 16.67 ms p95 on named hardware · soft corrections < 2/sec · hard snaps < 1 per 10
player-minutes · ≥ 200 concurrent projectiles sustained · every measured byte attributed to a ledger
row, with the unattributed residual reported · clean console per §C9's allowlist-and-count rule.

**Invalid-run rules (borrowed from B1, and they earned their keep):** any client that failed to
connect; any impairment config not matching the manifest; any run on a co-tenanted host when a client
render percentile is claimed; any run against a fixture-tagged capture.

### 7.2 Relevancy gate

**Preregistration:** `docs/MULTIPLAYER_E7_PREREGISTRATION.md`. ADR-0009 decides the policy; the
native run can falsify it but no longer has to infer it.

- **Visibility invariant:** across the declared path dataset, no player who is in line of sight and
  within the engagement envelope is ever absent from a client's received set — asserted offline by
  `Tools/relevancy/observer.py` over traces, not by watching.
- **Exposure bound:** for the hybrid policy, an unspotted occluded player appears in **no** client's
  received set. The gate is the threat model's own claim, tested.
- **No popping:** tier transitions are hysteretic; the transition rate per player per minute is under
  a preregistered ceiling; every transition carries a registered reason code.
- **Cost:** server-side occlusion/spotting queries at 64 fit inside the 16.67 ms tick budget with the
  rest of the frame, measured in the same run as 7.1 — not benchmarked in isolation.
- **The kilometre shot survives:** a scripted 900 m engagement against a flag carrier lands, at every
  latency condition.

### 7.3 Wire-capture gate

Required before any bandwidth number is quoted anywhere. Six captures, named by the plan:

| Capture | What it must show |
|---|---|
| quiet movement | floor cost per client |
| 64-player traversal | the traversal peak, per type |
| worst-credible 200-projectile combat | the projectile protocol's real cost — the case that refuted rev 3's arithmetic |
| late join and relevance churn | baseline burst size and recovery bound |
| reliable event bursts | ordering and retransmission cost |
| loss-induced retransmission | the retransmission multiplier under the B1 loss conditions |

**Pass requires:** per-client downstream **and** upstream reported · **total server ingress/egress**
reported (owner correction is one stream *per client*, so it scales) · packets/sec, MTU fragmentation
rate, serialization CPU · every byte attributed by E2 to an E1-declared message type, and the
unattributed residual stated as a number, never as zero-by-omission.

---

## 8. Bot boundaries — what is and is not a bot task

Restated here because ADR-0006's carve-outs are easy to re-litigate under schedule pressure.

| Work | Owner | Why |
|---|---|---|
| `InputSample` / `PlayerCommand` as two types, latching stage | **A2/D command work** | It happens to admit non-human producers. It is not bot scaffolding. |
| Team roster, spawn allocation, match start, static reset, identity | **F3, ordinary correctness** | ADR-0006 reclassified these out of the bot project. They are broken for humans too. |
| Synthetic load driver (E4) | **test harness** | No decision layer, no navigation quality bar. Explicitly not a shipping bot. |
| Locomotion transition table, authored route experiments (F4) | **disposable research** | Measurements and route *intent* survive; schema, annotations and plumbing do not. |
| Everything else — commander, blackboard, perception, planner, aim, vehicles, packs, human command circuit, labelling, backfill, player-count budget | **F6** | Enters through the A2/C command, `SimContext` and lifecycle boundaries. No production bot code ahead of them. |

**The forbidden off-ramp:** lowering `motor.tickRate` for distant bots. §C2 fixes two 120 Hz substeps
per authoritative tick and §C15.1 fixes one integrator per locomotion type. Distance LOD may reduce
planning, sensing and presentation only. If bot CPU fails, the answer is fewer bots, not cheaper
physics — and that is a product decision, not a tuning knob.

---

## 9. Local versus live cloud authority

The distinction the plan needs and does not currently draw. Getting it wrong in the optimistic
direction ships untested; getting it wrong in the pessimistic direction defers work that never needed
a cloud account.

### Completable locally — no account, no cloud, no money

Scale runs at 8/16/32/64 on one host or a LAN with containers · all wire captures and bandwidth
attribution · relevancy correctness and its cost · correction magnitude and rate · server CPU budget
· reconnect, late join, baseline recovery, despawn ordering · protocol and content-hash rejection ·
replay record and playback · spectator correctness · sequence/tick wrap (with a compressed-counter
build) · multi-hour soak and drift detection · the discovery service, the identity service and the
observability backend, all as local daemons against a local fleet · the deployment pipeline against a
local registry · the cost *model*.

**That is most of Phase G.** The services are local-buildable and local-testable; only their
*operation* needs a provider.

### Needs live cloud authority — cannot be faked

| Thing | Why the local version does not count |
|---|---|
| Real RTT/jitter/loss distributions, route asymmetry, reordering | The Multiplayer Tools simulator is a model. B1's `impaired-150` failure was a *local CPU* artifact confounded with an impairment condition — the exact hazard. |
| NAT traversal, firewall reachability, PMTU discovery | A registry listing unreachable servers is the failure mode, and loopback never reproduces it. |
| Multi-region placement and latency | Server siting is a product decision with no local proxy. |
| Real account identity, revocation, ban propagation | A fake issuer proves the *boundary*, never the provider's semantics. |
| Anti-cheat integration behaviour and false-positive rate | Kernel/driver-level components behave differently on real player machines. |
| Cost per concurrent player-hour, autoscaling under join churn | Provider pricing and instance ceilings are facts, not parameters. |
| Sustained public soak | Hardware, driver and locale diversity finds what one machine cannot. |
| Store or platform certification | External by definition. |

**Rule:** every gate in §7 is local. Every gate that requires the right column is a **release** gate,
recorded separately, and is never a precondition for the engineering work below it.

---

## 10. External account and credential blockers

Ordered by lead time, because that is what determines when to start them, not by importance.

| # | Blocker | Blocks | Lead time | Note |
|---|---|---|---|---|
| 1 | **Hosted enforcement is absent.** `origin` is reachable, but the local release workflows are absent from hosted `master`; recent runs are red/cancelled and `master` reports `protected=false`. | Every §C9 gate as an *enforced* gate; G8 | hours | Publish the reviewed workflows, configure LFS (`multiplayer.yml` checks out with `lfs: true`), make required checks green, and enable branch protection. The current plan denies detailed protection/ruleset inspection (HTTP 403), so the final control must be verified independently. |
| 2 | **Self-hosted macOS runner** with a licensed Unity 6000.5.3f1 | Every Unity artifact in CI, hence the `smoke` job that depends on it | days | Registration + a Unity licence usable in batchmode. Single point of failure (§11.11). |
| 3 | **Docker Hub pull limits** — `ubuntu:24.04`, `nicolaka/netshoot:latest` | Smoke, scale, soak in CI | hours | Mirror to a registry the runner owns, or the gates fail intermittently for reasons unrelated to the code. |
| 4 | **Cloud hosting for dedicated servers** — bare metal, a hyperscaler, Hetzner, Multiplay/GSH, or Edgegap | G8 real deploy, G10 cost, all live-authority gates | weeks (procurement + billing) | Needs a billing entity. Start the account before the code needs it. |
| 5 | **Identity provider** — Steamworks partner (company entity, US $100 app fee, bank/tax details), Epic Online Services dev account, or Unity Gaming Services project | G2 real issuance | **weeks to months** for Steamworks; days for EOS/UGS | The longest lead in the project. The provider-independent half of G2 is buildable immediately and should not wait. |
| 6 | **Anti-cheat** — EAC (needs an EOS product and agreement) or BattlEye (commercial contract) | G9 real enforcement | weeks | The trusted-server/community-admin option has **no** blocker and is the correct default until distribution forces otherwise. |
| 7 | **Domain + TLS** for discovery and identity endpoints | G1/G2 operation | days | Trivial, and trivially forgotten until the week it blocks a demo. |
| 8 | **Code signing** — Apple Developer ID + notarization for macOS; a Windows signing certificate | Client distribution | weeks | Only bites at release; start with #4. |
| 9 | **Observability hosting** — self-hosted or SaaS, with retention | G4 operation | days | Interacts with the disk-capacity risk (§11.9). |

**None of #4–#9 blocks any engineering bundle in this map.** They block *validation*. Say that out
loud each time one is raised as a reason to defer.

---

## 11. Durability risks

The specific ways this decomposition decays. Each is stated with the thing that would falsify it.

1. **The two §C9 gates can drift apart, and Phase F drives them apart nine times.** The Roslyn gate
   owns `Runtime`/`Networking` with a ratcheted baseline; the shell gate owns
   `Assets/Scripts/Simulation` at zero tolerance. Every migration wave moves files across that line —
   which *lowers* the Roslyn baseline legitimately, and also lowers it if someone deletes a file, and
   the two are indistinguishable in the diff. **Mitigation:** a partition assertion that every `.cs`
   under `Assets/Scripts` is claimed by exactly one gate, plus a rule that any `baseline.json`
   decrease must be accompanied by the moved-file accounting.

2. **The console-evidence gate is not a gate.** `a2-evidence` carries `continue-on-error` against an
   uncalibrated baseline read off a developer's accumulated `Logs/Editor.log`. §C9 says no build
   counts as evidence with a dirty console. **Every Phase E number therefore rests on an unenforced
   prerequisite** until that baseline is set from a green CI build and the flag is removed. The job's
   own comment says exactly this; it is a known, dated debt, not a discovery.

3. **Nothing is enforced anywhere, because there is no remote.** Both workflows are dead letters
   today. This makes the ratchets advisory, and a ratchet nobody runs is a baseline that only moves up.

4. **The bandwidth budget has no allocator.** §C11 requires an aggregate per-entity budget counting
   against the per-client total "so that later content cannot silently consume an unattributed shared
   budget." Nine waves against one unowned pool is exactly that failure. **E9 must precede wave B.**

5. **ADR-0005 is Proposed and blocks three phases, not one.** Relevancy reaches E7, F2-F (jammer,
   cloak), G6 (spectating) and G9 (anti-cheat). Deciding it late means migrating packs twice and
   designing spectating against an unknown.

6. **Two synthetic input paths.** `B1ScenarioCoordinator` exists and E4 adds a second. The frozen B1
   command line pins the first. If both survive, the boundary lints police two producers indefinitely
   and each new §C16 rule has to be implemented twice.

7. **The 64-player CPU gate is measured against a server with no overrun policy.** B1 recorded 38-tick
   backlogs at *two* clients. §C2's shed-then-abort path is unimplemented. A scale run today would
   report a number that the design says must never be absorbed.

8. **The trace schema is one global integer.** `TraceSchemaVersion = 1` covers every event. E/F/G add
   many event types; a monolithic version means either every additive event invalidates prior
   analysis, or nothing versions at all and old analyzers silently misread new traces. Per-event
   versioning (E3) is cheap now and expensive after the first hundred archived runs.

9. **Artifact capacity.** 30+ B1 run directories already exist under a gitignored `Artifacts/`, on a
   disk the repo's own `.gitignore` documents as ~97% full. Scale and soak artifacts are an order of
   magnitude larger, and evidence you deleted to make room is evidence you cannot re-examine.

10. **Name-based identity contradicts §C8 in two live places.** `PackController` dispatches on
    substrings, and `VehicleDefinition` carries no seats or weapons. §C8 says identity is never a path
    or a name. F2-F and F2-I inherit both, and `BOT_PLAN.md` already bounds any
    "new content works automatically" claim on exactly these.

11. **One macOS runner is a single point of failure** for every Unity artifact, and the `smoke` job
    depends on its output. A second builder, or a documented manual path, is the difference between a
    bad week and a stopped project.

12. **This document rots.** It is a decomposition against commit `32b2318`. Bundle boundaries survive;
    the ground-truth table in §0 does not. Re-derive from `STATUS.generated.md`.

---

## 12. Critical path and what the parallelism buys

**Serial spine (unavoidable):**

```
C → D → E4 load driver → E7 relevancy impl → F2-A damage spine
  → F2-B…F2-I (6 waves parallel, 2 late) → F6 bots → G6 spectating → G7 soak → G10 cost
```

**What comes off that spine entirely** — buildable and fully testable in parallel, none of it
dependent on prediction: E1, E2, E3, E6, E9, F1, F4(N half), F5(N half), G1, G2, G4, G5a, G7(tooling),
G8, G9, G10(model). That is **most of Phase E's measurement apparatus and most of Phase G**.

**Three concrete shortenings:**

1. **F1 collapses nine review cycles into nine diffs.** Fifteen §C14 questions per wave, reviewed by
   reading, is the throughput ceiling in F. A table plus a lint rule removes it, and costs a day.
2. **F2-B…F2-E and F2-G are mutually independent** once F2-A lands. F is one serial wave plus up to
   six concurrent ones plus two late — not nine in a row.
3. **E6 decided early removes a rework loop through three phases.** Its blocking half is a threat
   model and an offline cost benchmark; only the playtest needs a build.

**What must not be parallelized**, whatever the pressure: F2-A before any other wave (§C5 is explicit
about why); E9 before wave B (or the budget has no owner when it matters); E8 before any 64-player CPU
claim (or the number means nothing); and E4 replacing rather than joining `B1ScenarioCoordinator`.

---

## 13. Bundle index

| ID | Bundle | Lane | Local / Cloud | Blocked by |
|---|---|---|---|---|
| E1 | Wire schema registry | N | Local | — |
| E2 | Capture decode + attribution | N | Local | E1 |
| E3 | Evidence envelope + reason codes | N | Local | — |
| E4 | Synthetic load driver | U | Local | D |
| E5 | Scale orchestration | N | Local | E3 |
| E6 | Relevancy decision (ADR-0007) | N | Local + playtest | — |
| E7 | Relevancy impl + observer | H | Local | E6, E4 |
| E8 | Overrun terminal path | U | Local | — (pull into D) |
| E9 | Budget ledger + scale report | N | Local | E2, E3 |
| F1 | §C14 DoD validator | N | Local | — |
| F2 | Migration waves A–I | U | Local | C, D, F1, E9 |
| F3 | Bot T1 infrastructure | U | Local | A2/C/D |
| F4 | Locomotion table pipeline | H | Local | — (N half) |
| F5 | Competence floors | H | Local | F4 |
| F6 | Bot decision layer | U | Local | F2, F3, F4, F5 |
| G1 | Discovery / registry | N | Local build, Cloud validate | — |
| G2 | Identity boundary | N | Local build, Cloud validate | — (provider: §10.5) |
| G3 | Reconnect | U | Local | D |
| G4 | Observability backend | N | Local build, Cloud operate | E3 |
| G5a | Replay format + tooling | N | Local | E1 |
| G5b | Replay recorder | U | Local | G5a, D |
| G6 | Spectating | U | Local | E7, G5a |
| G7 | Multi-hour soak | N | Local | E5, G4 |
| G8 | Deployment + release | N | Local build, Cloud run | G1, G2, §10.1 |
| G9 | Anti-cheat posture | N | Local decide, Cloud validate | E6 |
| G10 | Load and cost validation | N | Cloud | G7, G8 |

---

## 14. The three non-Unity bundles that start before Phase D finishes

Selected against three criteria: zero Unity dependency, zero external-account dependency, and
**something downstream is blocked without them**. Each is fully testable against fixtures today, each
is independent of the other two, and each removes work from the critical path rather than adding to it.

### N1 · The wire lane — E1 + E2

**Build:** `Tools/wire/` — the schema registry (`schema/messages.tsv`, `schema/fields.tsv`,
`schema/quantization.tsv`), `schema.py`, `decode.py`, `attribute.py`, and the fixture trees. Fold
`Tools/boundary/a2/codec-sizes.tsv` and `protocol-messages.tsv` into generated views so there is one
authority for wire layout, and wire A2-006/A2-007 to read it.

**Why first.** The plan states it as a hard precondition: *"Required before any bandwidth gate: a
bit-level wire schema, and packet captures for …"*. Every Phase E number, the §C11 per-entity budgets,
the G5a replay container and the G8 version gate are all downstream of it. It is tables, a validator
and a decoder — no Editor, no build, no account.

**Second-order benefit:** writing the schema *before* D designs the snapshot and correction messages
means D implements against a declared format instead of the format being reverse-engineered from
whatever D happened to write. That inverts the usual order in the project's favour.

**Done when:** the registry reproduces `golden/protocol-vectors.tsv` byte-for-byte from declarations
alone; a synthetic pcap decodes to per-type totals that reconcile to within framing overhead; and a
field added without a declared width fails the gate.

### N2 · The evidence lane — E3 + E9 (+ F1 folded in if capacity allows)

**Build:** `Tools/evidence/` — `envelope.py` (one definition of percentile, window, warm-up, outlier
allowance and reference-hardware identity), `manifest.py`, `scale_report.py`; plus
`Tools/boundary/a2/reason-codes.tsv`, `trace-events.tsv` and `bandwidth-budget.tsv`. Migrate
`Tools/analyze-b1.py` onto the library, with reproduction of the archived B1 verdict as the test.

**Why first.** Every gate in E, F and G reports through this, and today the conventions live inline in
one 583-line analyzer written for one experiment. The §C13 reason-code registry does not exist at all,
and §C13's whole argument is that without component-level reasons, future features manifest only as
"netcode feels bad." Building the registry before there are diagnostics to register is an hour;
retrofitting it across nine migration waves is not.

**The ledger is the sharp end.** `bandwidth-budget.tsv` is what stops nine Phase F waves from
consuming one unattributed pool — the failure §C11 names explicitly. It must exist before wave B.

**Done when:** the migrated analyzer reproduces `MULTIPLAYER_B1_RESULT.md` exactly from the archived
artifact, including the `impaired-150` failure; every §C13 category has a registered code; and the
scale report emits `not measured` for every unfilled cell rather than a derived one.

### N3 · The services lane — G1 + G2 (provider-independent half) + G8 scaffolding

**Build:** `Tools/services/registry/` and `Tools/services/identity/` as local daemons with test
suites, `docs/DISCOVERY_PROTOCOL.md`, `docs/IDENTITY_BOUNDARY.md`, and
`Tools/release/server-image.Dockerfile` + `version-gate.sh`.

**Why first, despite being "Phase G."** It is the longest-lead work in the project and the only lane
whose blockers are *other organizations*. A Steamworks partner account is weeks-to-months of
paperwork; discovering that in the week Phase G starts is a schedule crisis, and discovering it now
costs nothing. Meanwhile the provider-independent half — token format, validation path, revocation,
ban list, approval-rejection reason codes, heartbeat protocol, TTL eviction, protocol-version
filtering — is a large majority of the work and needs no provider at all.

**The invariant this lane locks in, and the reason it should not wait:** *the simulation never sees an
account.* Identity resolves to an opaque per-match slot before `SimContext` exists. If identity
arrives after the aggregate is built, account data leaks into `SimState`, into `SimulationContentHash`
and into replays, and §C14's "what state is captured, restored, hashed, replicated" stops having an
answer. Fixing that later is a schema change across every one of those three surfaces.

**Done when:** a local dedicated server heartbeats to the registry and a client lists it; a fake
issuer's token is accepted, revoked and rejected at connection approval alongside the existing §C8
content-hash check; the version gate refuses a build whose protocol version disagrees with the fleet;
and both service test suites pass with no Unity and no network egress.

**Runner-up, deliberately not in the top three:** F1, the §C14 DoD validator. It is cheap, it is the
largest throughput lever in Phase F, and it has no dependencies — but it is small enough to ride
inside the N2 lane, and its column set is easier to get right once D has answered a few of the fifteen
questions concretely. Start it the moment N2 lands, not after F begins.
