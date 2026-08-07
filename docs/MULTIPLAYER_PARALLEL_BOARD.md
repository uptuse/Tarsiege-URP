# Multiplayer Parallel Integration Board

**Coordinator and merge authority:** root Codex  
**Current worker model:** paused; all controlled workers are complete  
**Rule:** proposals and isolated tool roots may be parallel; `Assets/**`, scenes, prefabs, asmdefs,
protocol versions, and shared gates are integrated serially after review.

This board records ownership so parallel work cannot become accidental concurrent editing. A worker
result is evidence only after the coordinator reruns its tests and, for Unity work, imports through
Unity MCP, waits for compilation, checks the console, and runs the relevant EditMode/PlayMode gates.

## Paused integration state — updated 2026-08-02

The 16 Claude/Opus proposal processes were stopped at the user's request. A later twelve-Sol wave was
also closed after the user asked to conserve credits. Completed isolated outputs were reviewed and
integrated; interrupted output is still neither complete nor accepted. New work defaults to a
lower-cost model, with frontier Sol reserved for genuinely high-risk architecture or Unity failures.

There is no active Codex implementation lane and no subagent. Both controlled workers were rechecked
on 2026-08-02: they are complete and no worker is consuming credits. C2 and C3 are complete in the
dirty shared worktree. A C4 foundation is present and passes 12/12 focused EditMode tests, but remains
unbound and fails the boundary gate with one A2-001 finding, twelve A2-002 findings, and the expected
two A2-006 freeze findings. None of this Unity implementation is committed because the same worktree
contains extensive pre-existing user work. Resume serially from
`docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md`. Any outside worker must use an isolated
worktree and avoid all protected C1-C4 paths listed there.

Claude/Fable desktop sessions have also been observed using the primary worktree and shared Unity
Editor. They are external to Codex's agent pool and are not an active integration lane. Give them
`docs/FABLE_SAFE_WORK_PROMPT.md`; they must use an isolated worktree and must not use the Unity MCP
instance `Tarsiege-URP@47449e40`.

### Accepted in this wave

- C1: independently reproduced 12/12 EditMode and 3/3 PlayMode passes through Unity MCP, including
  the 480-frame host-vs-direct golden course. Shipping-scene binding remains blocked on the complete
  canonical manifest; no partial hash was accepted.
- C2: cleaned and integrated deterministic query ordering, fail-closed stable collider registration,
  explicit initial-overlap policy, server/predictor collider-class filtering, source/output overflow
  separation, and GroundProbe/PlayerMotor query migration. Final focused Unity evidence is 5/5 query
  ordering, 2/2 registry, 2/2 adapter, and 1/1 shared-scene PlayMode; C1 regressions remain 12/12 and
  3/3. The Unity console was empty after the final run.
- C3 accepted slice: seven sealed avatar state adapters, deterministic energy/health/ammo/weapon/pack
  state, stable ammo/pack/weapon IDs, an EntityId-sorted gameplay system, GroundProbe poison-restore
  coverage, complete field classification, ID-only ammo in the weapon tick, a fail-closed deployable
  restore boundary, aggregate poison/restore/replay coverage, and a captured tick-owned cloak break
  with presentation-only fading. C3 durability is complete. C4 must now supply deployable lifecycle identity;
  broader MissileLock/projectile migration remains C5 work.
- C4 checkpoint only: existing-key event routing, committed-event dedup/order, tick-scope guarding,
  idempotent lifecycle, predicted-artifact registry, commit adapter, and local-cue policy pass 12/12
  focused tests. Production session injection, lifecycle backend/handlers, pumps, deployable migration,
  PlayMode evidence, and boundary closure remain open; this is not accepted phase completion.
- Release tooling: independently reproduced 71/71 tests. Thirteen server-strip violations remain;
  the ratchet is not stripping evidence.
- Replay/observability cores: replay 22/22, observability 33/33, and the full services suite 242 tests
  with one unrelated skip. These are local cores, not production-provider or live-fidelity evidence.
- Scale/soak tooling: 15/15 owned tests. Fixture runs remain explicitly non-evidentiary.
- C2/C3/C4, StructureShatter, B2, server-strip, and canonical-manifest proposal packages were
  imported as review material. A proposal is not a Unity-integrated phase.

## Historical Opus proposal wave

| Lane | Session | Exclusive output | Purpose | Integration dependency |
|---:|---:|---|---|---|
| 1 | 84635 | `Tools/wire/**`, `docs/WIRE_SCHEMA.md` | Wire schema, decoder, attribution | A2 protocol surface review |
| 2 | 48563 | `Tools/evidence/**`, three new A2 registries, `docs/EVIDENCE_ENVELOPE.md` | Evidence envelope and scale reporting | Registry review; CI wiring later |
| 3 | 3751 | `Tools/services/{registry,identity}/**`, discovery/identity docs | Provider-independent discovery and identity cores | G integration |
| 4 | 39712 | `docs/proposed/StructureShatter*` | Presentation durability candidate/tests | A2 closure; Unity import |
| 5 | 83338 | A2-006 gate files and `MULTIPLAYER_A2_LINT.md` | `SimulationConfig` compatibility fingerprint | A2 closure |
| 6 | 42903 | `docs/proposed/phase-c1/**` | Host, command queue, production context | A2; serial first C bundle |
| 7 | 80298 | `docs/proposed/b2-attachment/**` | Attachment sensitivity grid | C1 test seams; blocks D-3 number |
| 8 | 17062 | `docs/proposed/restore-completeness/**` | Poison/replay restore candidate | Live review says visual normal is presentation; test must prove otherwise |
| 9 | 97155 | `docs/proposed/phase-c2/**` | Stable collider registry and world-query adapter | C1 |
| 10 | 96705 | `docs/proposed/phase-c3/**` | Avatar component adapters/aggregate | C1; schema review |
| 11 | 10372 | `docs/proposed/phase-c4/**` | Lifecycle, committed events, cue policy | C1; protocol review |
| 12 | 91074 | `docs/proposed/phase-c5/**` | Death/projectile deterministic migration | C3 + C4 |
| 13 | 78377 | `docs/proposed/phase-c6/**` | Analyzer graduation and divergence harness | C3 + C5 |
| 14 | 84446 | `docs/proposed/phase-d-ingress/**` | Command validation/abuse resistance | C1 + A2 config fingerprint |
| 15 | 1125 | `docs/proposed/phase-d-prediction/**` | History, prediction, correction, interpolation | B2-2 + C aggregate |
| 16 | 3182 | `docs/proposed/phase-efg-release/**` | Scale/security/operations/release gates | E-G prerequisites |

## Coordinator findings workers must not override

- `Tarsiege.Simulation.Unity` may reference Simulation only. Runtime composition may reference it;
  a `PlayerMotorSystem` inside Simulation.Unity would reverse the permitted dependency.
- One 60 Hz host tick runs `SimPipeline.Tick` once. Movement substeps are two distinct scheduled
  systems; running the whole pipeline twice would duplicate every stage.
- `GroundProbe._smoothedNormal`/`VisualNormal` is presentation-only in current live code. No protocol
  expansion is accepted without a poison restore-then-replay test proving gameplay divergence.
- A dedicated-server presentation component is inert only if it makes no renderer, hierarchy,
  collider, body, mesh, subscription, or per-frame mutation. Merely suppressing launch cues is not
  inertness.
- A configurable debris lifetime must fail closed to a bounded value. `<= 0` may not mean “unbounded.”
- C1 composition must fail closed: authority has no `Server` default; live simulation cannot start
  with an all-zero content hash; missing lifecycle/command/world capabilities may not report success
  while dropping work. Null capabilities are test scaffolding or explicit rejection paths, not a
  plausible production configuration.
- C1 host/queue state must be classified honestly. Pending ingress persists between ticks and is not
  `TickScratch`; cumulative diagnostic counters are not scratch either. An unbound or zero-system
  host must fail loudly, invalid elapsed time must be rejected, and a pipeline exception must latch a
  fatal state rather than incrementing the tick and trying the partially-mutated tick again.
- C2 may not turn missing stable collider identity into a plausible query result. A sentinel that
  sorts last still lets gameplay ignore a physically nearer unknown collider and is cross-process
  order-dependent when two unknowns tie. Scene registration must prevent this; a runtime occurrence
  is a named fatal/query failure. Shape-hit distance must reject negatives, and no default-constructed
  config may silently substitute an unmeasured query quantum.
- No worker chooses an attachment quantum before the B2-2 artifact supports it.
  **DISCHARGED 2026-08-07 — and the artifact says the mitigation is UNNECESSARY.** B2-2 ran twice
  in Unity at `056c0af` (`Artifacts/b2-2-run1/grid.json`, `Artifacts/b2-2-run2/grid.json`;
  9/9 tests). `tape.ballistic_detaches` = 2 and **`replica_fidelity` = 1.0** against the 0.90
  floor, so both gates the acceptance rule names are passed and the decision is admissible.
  Verdict **`primary_supported`** — **with `quantum = 0`, `hysteresis = 0`**: every one of the 150
  cells (5 ε × 6 q × 5 h) reports `attached_flip_count` 0 from ε = 1e-6 to 1e-2, so the identity
  candidate wins the `min(quantum/2 + hysteresis)` objective. **The constraint is therefore
  satisfied by NOT quantizing.** D-3 skips the attachment mitigation on this measurement; applying
  a quantum of 0 to `SimulationConfig` would be a no-op dressed as a mitigation and is not what
  this artifact supports. Repeatability: two runs, same decision, every substantive field
  byte-identical (`utc_date` alone differs). Floors did not move.
- The interrupted B2-2 proposal remains test-only and deliberately produces one of five typed
  decisions, including `instrument_inadequate_replica_fidelity`; it contains no measured quantum.
  Its stale claim that Unity MCP targets another project is false for the live environment — the
  connected instance is `Tarsiege-URP@47449e40`. Integrate it only after C1, run it in Unity, and
  accept a quantum only from the emitted artifact after the transition and fidelity gates pass.
  **Superseded by the line above: it is integrated (`Assets/Tests/PlayMode/AttachmentQuantizationGridTests.cs`
  + `AttachmentPredicateGrid.cs`) and it has been run.** It did not compile as shipped — the landed
  `GroundProbe.SampleGroundAt` is a 6-arg injected-capability call — and `BuildCourse` was missing a
  `Physics.SyncTransforms()`, which made its geometry gate pass in isolation and fail after the
  sweep. Both fixed in the package and in `Assets/`.
- No local/transcoded run is promoted to native Linux performance evidence.
- The staged R1 release ledger is independently green (35/35 tests; 63 gates parsed), but R2 is a
  ratchet rather than proof of stripping: `--no-baseline` reports 13 current dedicated-server
  violations. All are in `Tarsiege.Networking`: a Cinemachine reference, camera/audio/renderer
  ownership code in `NetworkPlayerOwnership`, and transitive URP/InputSystem/AnimationRigging through
  Runtime. Phase G cannot call server stripping complete until those 13 reach zero; accepting their
  baseline only prevents regression.

- **C5/R23 — two entity-id allocators are deliberate, and unifying them is B2/D's question.**
  Networked avatars carry NGO's `NetworkObjectId` (low band); offline avatars get session-local
  bit-48 ids from `SimulationHostBootstrap.LocalEntityIdBase`. Both are landed and correct, and
  `SimColliderIdSpace.DeriveDynamic` is indifferent to which produced the entity. **Recorded as a
  D-prediction precondition:** a predicting client needs one answer about which namespace an avatar
  entity lives in before reconciliation can key on it. C5 does not answer it.
- **Bots-lane note (one line, no fix asked for).** A bot spawned while the simulation session is
  unbound is unregistered until the next post-bind adopt pass — benign today, and it becomes
  load-bearing the moment splash resolves avatars. *Superseded in urgency by the tenth-pass
  finding: `OfflineBotDirector.BindUnboundProbes` currently binds every offline avatar's probe —
  the local player's included — to its own `OfflineWorldQuery` every Update, which makes
  `SimulationHostBootstrap.AdoptOfflineAvatars` dead code. Its doc comment's premise ("nothing does
  [bind] offline") predates the C1 fix that made every non-client role bind a session. See the
  handoff's tenth pass; the fix is the bots lane's to make, not C5's.*
- **C5 splash keeps ONE path for every role (R23 §3).** Rejected, and why: bit-49 for offline
  avatars is contract abuse (they have no scene key); a new salt solves a problem that does not
  exist (a single process needs no cross-process derivation); and a networked-only deterministic
  splash forks exactly the path the divergence instruments measure.

## Acceptance queue

1. Close C4 boundary findings, required session-capability injection, production lifecycle/event
   wiring, pumps, PlayMode coverage, and deployable migration through one Unity-writer lane.
2. Canonical manifest closure: permanent collider IDs, content coverage, generated golden, common
   runtime binding, and mismatch rejection. This also closes C1's shipping-scene composition gate.
3. Freeze the C2/C3/C4 simulation surface, then consciously bump the protocol and regenerate A2-006
   goldens/history. Do not bless the current fingerprint early.
4. `StructureShatter` hardening through Unity MCP and focused tests.
5. **C6 analyzer graduation follows C5 on its own schedule; the divergence-harness half is a
   precondition for D-3's evidence, built with or immediately before D-3; B2-2 runs before and
   independently of D-3 per map §7; D-0/D-1 (diagnostics, ingress) are not gated on C6 at all —
   they contain no prediction.**
   *(Rewritten 2026-08-06 per R25 §1 — `docs/proposed/phase-d-pre/CHARTER.md`. The previous
   text read "C5 then C6; B2/D prediction only after the aggregate and experiment gates",
   which reads as "all B2/D waits for C6" and contradicted the demo-path re-sequencing —
   already the user's standing direction, and already carrying the divergence-harness half of
   C6 with prediction. The ruling: the demo-path text governs; this one edit reconciles the
   board, the map and the re-sequencing without touching the other two. B2-2 is an EXPERIMENT,
   not a prediction bundle — it produces the number line 107 forbids any worker to choose
   without, so it is an input to the experiment gate, not gated by it.)*
6. E/F/G runtime integration, real native/scale evidence, server-strip zero, and final adversarial audit.
7. **6101 shape completeness: hash collider shape params before the content hash gates connections.**
   Manifest row 6101 (landed 2026-08-05) pins which colliders exist, their class, and their
   quantized world transform — it does NOT hash collider SHAPE: `BoxCollider` center/size,
   `SphereCollider`/`CapsuleCollider` radius/height/direction, `MeshCollider` mesh geometry and
   convexity, or physics material. `MULTIPLAYER_DESIGN.md` §C8 (line 320) requires the validator to
   catch collider changes, so a resized box today moves no hash and two peers would disagree about
   the world while comparing equal. Must be closed before step 4's connection-approval comparison
   treats the manifest hash as authoritative.
8. **Map spawn seed row — decide after per-entity late-join policy, before step 4 gates
   connections.** ADR-0007 R1 ruled that scene-entity INSTANCE identity never enters the content
   hash: row 6101 stays `StaticLevel`-only with no sibling row. What is still open is whether the
   map needs a *spawn seed* row — the deterministic seed from which scene-authored entities and
   their initial state are derived — so that two peers can prove they agree about the world's
   starting population, not just its geometry. It cannot be answered before the per-entity late-join
   policy says what a joiner is told about entities that already exist, and it must be answered
   before step 4's connection-approval comparison treats the hash as authoritative.

## Demo-path re-sequencing — 2026-08-05 (user direction)

The user re-prioritized: **fastest path to a playable demo with friends**; the remaining phases
continue afterwards at lower priority. Nothing is cancelled — deferred items keep their queue
rows and their preconditions; they are re-ordered, not weakened. Coordinator: Claude Fable
(session lease `claude-fable-multiplayer`); Opus-tier executors; frontier tier reserved for
adversarial review seats and D-3/D-4 per the handoff's ratified routing.

**Demo path, in order:**

1. Finish manifest step 3 (in flight 2026-08-05: fixture-hygiene fix + canonical batch
   ForgeScene/RunSmoke evidence), then the staged v3→4 bump (`apply-v4-history.sh`, user
   keystroke — frontier-reviewed R5/R6, identity constants joined the locked surface).
2. **Step-4-minimal:** connection approval compares `SimulationProtocol.Version` ONLY. The
   content-hash comparison is deferred with items 7/8 + step 5 — the hash is not §C8-complete
   and MUST NOT gate a live connection yet. [AR] required only if the approval payload/wire
   surface moves.
3. **DEMO GATE — PARTIALLY MET (2026-08-05).** Produce builds (mac/ per convention), run a
   real two-instance playtest of the bound sandbox, fix what breaks.
   **MET:** two OS processes (`-role=server` + `-role=client`, never host mode) run the bound
   sandbox for 180 s and 90 s with zero rejected commands, zero exceptions and zero latched
   fatals — `Artifacts/multiplayer-demo-long/`, `multiplayer-demo-final/`,
   `multiplayer-demo-gate/`. Three real blockers found and fixed (launched server bound
   nothing; a disconnecting player latched the host fatal; bots/respawns had no world query)
   plus a stale `protocol_version == 1` assertion in both smoke gates. The version-approval
   gate is live: `"protocol_version":4` in every `session_start`, zero
   `connection_approval_rejected`.
   **ALSO MET (2026-08-05):** the PlayBridge now drives a *networked* client — armed client
   + dedicated server, avatar steered 2.3 km under server authority, 28 553 commands
   accepted, zero rejected, zero fatals (`Artifacts/ctf-loop/`, `Artifacts/ctf-attempt/`).
   **NOT MET:** the flag grab. Two named reasons — the runner dies ~40 m short at ground
   level while the stand sits 14 m up inside a four-turret ring (`moveto` steers XZ only,
   so a jet-vertical approach or killing the Beta generator first is the play), and
   **death is terminal in a networked match** (see the handoff: nothing server-side
   respawns a dead networked player; `RespawnManager` is the offline `ISpawnHandler` and a
   network role skips local spawning by design). That respawn gap is a demo blocker on its
   own and is the recommended next item.
   **2026-08-06 — BOTH BLOCKERS CLOSED. The demo gate's death loop is met.**
   (a) *Networked respawn* — complete. The server half, the v5 owner half, and now the
   movement half: the revived avatar was never broken. One instrumented two-process run
   (`Artifacts/multiplayer-demo-respawn-2/`) shows 120 movement ticks/s and ~48
   applier-delivered commands/s immediately after `Repair`, and four commanded legs of
   +35.1 m, +38.3 m, +38.3 m and +24.6 m (server transform, `command_accepted`), including
   a jet climb. The frozen readings were a straight-line `moveto` runner wedged against
   Alpha-base geometry (`ccflags=Sides`, `Col_056`, ≈`953.5,180.5,987.5`) — the same
   coordinates in all three earlier sessions. 26 937 commands accepted, zero rejected,
   zero exceptions in both logs. No code fix was needed; what landed is the applier's own
   delivery counter, which is what the queue's acceptance counter could never tell you.
   (b) *Weapon-placed deployables* — fixed per frontier ruling R12–R16. Catalog merge on
   `WeaponTypeIds` protocol ids (Mine 4009, pack band untouched, zero manifest movement),
   a narrow `PackController` spawn seam sharing the owner's existing deploy sequence, and
   `TryPlace` routing that refuses by name rather than ever `Instantiate`-ing into a bound
   session. Inverted repro live in `Artifacts/deployable-identity-proof-2/`: two mines,
   two distinct bit-31 collider ids and bit-50 entity ids, ZERO `SimWorldQueryException`
   against 2 326 before. A2 surface fingerprint byte-identical (`8f8bd817ce0cd718`).
   **Still open on the gate:** the CTF grab over the network, and a real two-MACHINE
   playtest (everything so far is two processes on one box).
   **2026-08-06 — SELF-HOSTED SERVER LAUNCHER (shipping feature, alpha form).**
   `Builds/Dist/Tarsiege Server.command`: double-click and you are hosting a REAL
   dedicated server on your own machine — same process, same flags, same architecture as
   the VPS path, just local. Explicitly NOT the design-forbidden listen host (§C11): a
   player's frame rate must never become everyone's tick rate. The terminal window is the
   server and closing it stops the server; that lifecycle is the feature, not a
   limitation. Resolves the .app relative to itself (a double-clicked .command runs from
   `$HOME`), refuses clearly when moved away from the app, `exec`s so Ctrl-C reaches the
   game rather than orphaning it, and passes `-registryUrl/-serverId/-publicAddress`
   through from `TARSIEGE_*` env vars — refusing to start if a registry URL is set without
   a public address, since the process cannot invent one. The dist zip now carries a
   folder with the app AND the launcher (`Tarsiege-989cc19.zip`, 1.0 GB, 810 files).
   **FUTURE (D-era or later): a 'HOST GAME' button in the client UI** that spawns the
   dedicated server as a child process and connects to it — same architecture, no
   terminal. The `.command` is the alpha form of exactly that feature and exists to prove
   the shape works before it gets a button.
   **2026-08-06 — SERVER BROWSER: landed and live-verified.** Hosts advertise, friends
   click names. No second protocol was built: `Tools/services/registry/` already covered
   listing/heartbeat more strictly than the brief asked, so it grew a `--self-test`
   (proven red with a planted fixture) and a `DEPLOY.md` (nginx `proxy_pass`, because the
   daemon's non-loopback bind refusal is a machine-enforced safety property and stays).
   Game side: `DiscoveryProtocol` + `DiscoveryLaunchArgs` + `RegistryBrowserClient`
   (Runtime) and `ServerHeartbeat` (Networking), a SERVERS section on `MultiplayerScreen`
   clicking through to the same `SessionControl.StartClient` path recents uses. Code-driven
   UI, so **no forge ran and no scene/prefab changed**. Off by default — no `-registryUrl`,
   no advertising, and that absence is the private-server mechanism; only `-role=server`
   advertises (§C11). Live: `Artifacts/server-browser-live/` — `live:0` → `live:1` at the
   first beat, the row carried the REAL manifest hash `b50f3e1b…`, and the same live
   response parsed in-editor to `browser_joinable: true` while the registry annotated it
   `compatible: false` (zeroed query hash) — the concrete proof that `"any"` + client-side
   version filtering was right and `"strict"` would have hidden a joinable server.
   Wire unmoved: `--print-surface` sha `8f8bd817ce0cd718…`, identical. EditMode
   **482/451/30/1**, PlayMode **54/51/3**, both the inherited red set. The live check also
   caught and fixed a real defect: a deregister coroutine started from `OnDisable` cannot
   run at process exit — delisting is the TTL's job (90 s), as §3 already said.
   **Pre-existing, not fixed:** `Tools/evidence/registry.py` FAILs on the v5
   `_replicatedHealth` message having no `bandwidth-budget.tsv` row; it should ride with
   the v5 keystroke.
   **2026-08-06 — INTERNET CONNECTIVITY: the pieces are in place.** Linux dedicated
   server BUILT (`Builds/Linux64/TarsiegeServer`, 229.3 MB, ELF x86-64; both Hub modules
   were already installed, nothing for the user to add) but NOT boot-verified — it is a
   Linux binary and `docker info` still fails on this Mac, re-checked. Two documented
   ways off-LAN in `HOWTO_PLAY_WITH_FRIENDS.md`: port-forward UDP 7979 (with the CGNAT
   tell spelled out) and a provider-neutral VPS runbook. **Relay/Lobby remain FUTURE**
   and the blocker is now purely mechanical, not design: the audit's "defer until direct
   flows work" condition IS met, but adding those packages edits the deny-listed
   `Packages/manifest.json` and needs the user's own UGS project — both user acts.
   **CTF grab: NOT MET after two attempts** (`Artifacts/ctf-loop-3/`), and the reason is
   a game RULE rather than a networking gap: `MatchCore.CanTakeFlagOf` returns
   `!IsPowered(flagTeam)` for a flag on its stand, so the Beta flag cannot be lifted until
   the Beta generator (300 hp, inside the base) is destroyed. A lone bridge-driven runner
   died to the four-turret ring in 7–8 s at Medium (133 hp on arrival) and at Heavy
   (220 hp), landing no shot on the generator. Needs a second attacker, standoff turret
   suppression, or a human — not protocol work. The run itself was clean: 45 450 commands
   accepted, zero rejected, zero exceptions, two more working respawns.
   **2026-08-05 update — two blockers now have names, both handed back:**
   (a) *networked respawn* — **2026-08-06: the owner half is staged as protocol v5.** A
   server-write `NetworkVariable<float> _replicatedHealth` plus `Health.ApplyReplicated`
   means the owner now sees real damage values, sees its revive (`alive:true hp:150` ~3 s
   after death), and a late joiner sees true health rather than a default. Staged for one
   keystroke via `apply-v5-history.sh` (this bump MOVES the goldens — a message has golden
   representation). **Still open: the revived avatar does not respond to movement** even
   though commands keep being accepted — a separate downstream bug, first suspects being the
   applier's retired-entity route or a server component the death path disabled.
   (b) *WEAPON-placed deployables are unregistered colliders* — one bridge `mine` reproduces
   `SimWorldQueryException: unknown collider … Dep_Mine(Clone)` ×2 326 and a latched fatal
   (`Artifacts/deployable-collider-fatal/`). **CORRECTED 2026-08-05:** this is NOT the pack
   path. `PackController.Deploy` is migrated and provably registers
   (`Artifacts/deployable-identity-proof/`, collider id with bit 31 set, entity id in the
   bit-50 spawned namespace, zero exceptions). The unmigrated path is
   `WeaponController.DropMine` → `DeployableWeaponDef.TryPlace` → raw `Instantiate` — the
   "direct `ObjectPool` lifecycle callers" half of C4 item 6. Completing it needs a ruling on
   which content-id space a weapon-placed deployable occupies (the backend catalog is keyed
   by pack ids), so it is an identity decision before it is a code change.
   **R7 item 4 — CLOSED POSITIVE (2026-08-05):** a live ground query resolved a
   lifecycle-registered dynamic collider on a pack-deployed turret —
   `[SimQuery] dynamic ground contact: collider 4188951985 entity 1836194011978237` — with
   bit 31 set on the collider id, bit 50 (spawned namespace) on the entity id, and zero
   `unknown collider` exceptions (`Artifacts/deployable-identity-proof/`). The superseded
   note below recorded the earlier negative reading.
   **R7 item 4 (superseded):** instrumentation landed (`[SimQuery] dynamic ground contact`
   in `GroundProbe`, trace-side, no ratchet finding) but the line has NOT fired. A
   networked session cannot produce it: the only stand-on-able adopted dynamics are the six
   target dummies (Deployable layer) and a launched session reports none, while the two
   adopted Flyers sit on the Vehicle layer which `GroundMask` excludes. Closing it needs one
   OFFLINE single-process run with a `moveto` onto a dummy.
   The soak lane is blocked on this machine: it needs the Linux server under Docker, and
   Docker is not running.
   This gate outranks C5 polish: server-authoritative play without prediction
   is acceptable demo quality at LAN/low ping.
4. **C5** (projectile/death deterministic migration, `docs/proposed/phase-c5/MIGRATION_PLAN.md`).
   **2026-08-06 (later) — UNBLOCKED by frontier rulings R17–R21; proposal set written.**
   **A2-006 is now DESIGNED-NON-ZERO for the C5 bundle** (R17), with ONE staged v6 ritual at
   the end and `docs/proposed/phase-c5/FINGERPRINT_LEDGER.md` as its price — every milestone
   appends fingerprint + surface diff + a licensing citation per line, and one unexplained
   line is a STOP. Seeded at entry 0 (`951fec9`, `8f8bd817ce0cd718`, all eight zero). The
   other seven rules stay ZERO throughout. F21 resolved by MERGE (R18): HealthState schema 2
   appends C5's death pair after C3's three fields, ByteSize 11→27, and the adapter needs
   ZERO edits. **`ReplaySuppression` is cancelled** — landed C4 code already enforces all four
   layers. Nine proposal files written against the LANDED tree; `DamageResolution` and
   `ProjectileState` remain unwritten. R19's layout-clause widening lands FIRST, before any
   struct change. New hole found: the `ISimWorldQuery` overlap extension may move the
   fingerprint by ZERO lines — the riskiest change in C5 passing the protocol gate silently.
   **2026-08-06 — STARTED AND STOPPED AT THE FIRST GATE, deliberately.** C5's own step 1
   (`simulation/` helpers) cannot be built while A2 stays all-eight-zero: adding ONE const to
   `Assets/Scripts/Simulation/` moves the fingerprint (measured: `8f8bd817ce0cd718` →
   `d807ecfd0f949d54`, reverted clean), and `PROTOCOL_AND_CONTENT_VERSIONS.md` §0 forbids the
   milestone-by-milestone bump that would keep it green ("one version bump, taken once, at the
   end of the bundle" — `protocol-history.tsv` is append-only). Needs a coordinator/reviewer
   ruling before any code. Three findings recorded in the handoff: **F21** `HealthState`
   already landed in C3 with a DIFFERENT shape than C5 designs (rewrite of a frozen codec, not
   an addition); **F22** the constraint conflict itself; **F4** still open (`ISimWorldQuery`
   has no overlap query — the plan's own "single largest schedule risk"). Also: the
   `.cs.proposed` files the C5 README tables **do not exist** — writing them against the
   LANDED tree is the next move and costs no protocol version.
5. **D ingress + B2/D prediction** (net feel; frontier escalation for D-3/D-4).
   **ACCEPTANCE-QUEUE ROW — D-PREDICTION PRECONDITION (raised by the C5 review, condition
   C5, 2026-08-06).** *Mispredicted layer-3 events promote anyway.* `CommittedEventLog.
   Promote()` is purely time-gated (`Key.Tick > _frontier` and nothing else), the log is
   not rolled back, and no eviction API exists — so a rollback discards a predicted DEATH
   but not its recorded `ObjectDestroyed`, and the kill feed fires for a death that did not
   happen once the frontier passes. Latent today (server-authoritative demo, nothing
   mispredicts) and **must be closed before client prediction ships**. Two candidate
   mechanisms: (a) pending-event eviction over the rolled-back tick range — the log gains
   the API it lacks; or (b) authority-only layer-3 recording — a predicting client records
   nothing at layer 3 and receives committed events instead. (b) is smaller and matches
   §C5's reading of who owns a committed effect; (a) keeps client kill feeds responsive.
   C5 changes no code for this by design.

**Deferred (recorded, not cancelled):** step 5 player-field audit; full hash gating at
connection approval (items 7/8 are its preconditions and travel with it); C6 analyzer
graduation (the divergence harness half rides with B2/D when prediction starts);
StructureShatter hardening (queue row 4); E/F/G scale/strip/release evidence (queue row 6).
