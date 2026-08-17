# Multiplayer launch build — state handoff for the next agent

**Audience: an AI session, not a human.** Written to stop four specific failures: (a) re-deriving or
contradicting a decision already made, (b) hand-editing forge output or protocol surface, (c) not
knowing a seam exists and rebuilding it, (d) trusting a false-green pattern this repo has already
burned on. Dense and pointer-heavy on purpose. Skim the headings, jump to the section, follow the
path.

**Authority: NONE.** This file is a *record*, not a contract. It loses to `MULTIPLAYER_DESIGN.md`
(cited by `§C` anchor) on every point, loses to `docs/adr/` on every decided decision, and loses to
`POSTURE.md` on "is this lane open?". Where it appears to disagree with DESIGN, that is a bug **in
this file** — §9 lists the ones found so far, unresolved by design.

**Volatility contract.** Every number here is stamped **as of 2026-08-17** unless it carries its own
date. Numbers drift; they are recorded so a future session can tell *drifted* from *never-true*. No
generated number is embedded — `docs/STATUS.generated.md` remains the only home for those, and it is
GENERATED (`Tools/generate-status.sh`). Do not "refresh" this file's numbers by hand-copying from
STATUS; re-derive from the named source or append a dated line.

**Base commit for every claim: `cf9fae3a` on `claude/hud-playtest-fixes`** (not `master`).

---

## 0. Thirty-second orientation

| Question | Answer (2026-08-17) | Where it lives |
|---|---|---|
| Protocol version | **v13, LIVE and FROZEN.** Surface fp `26a657a1d2156a84`, golden `053eee32…5452bf`, E1 `d362ef83e641d6c5`, history row 13 | `Tools/boundary/a2/protocol-history.tsv` (deny-listed, read-only) |
| Next bump | **v14**, preregistered, 7 atoms, NOT opened | `docs/proposed/V14_BUMP_PREREGISTRATION.md` |
| Networked prefabs | **18** (ids 7001–7018) | `Tools/boundary/a2/network-prefabs.tsv` |
| Track 1 (launch) | Content + 64-capacity work landed; **deploy + playtest remain** | plan file, §6 below |
| Track 2 (to 1.0) | waves 1–2 landed, wave 3 in flight (uncommitted) | §6 |
| Branch | `claude/hud-playtest-fixes` | — |
| Owner plan file | `~/.claude/plans/please-enable-fable-5-pure-jellyfish.md` — **includes the model-routing table for when Fable credits run out** | outside the repo |
| Adversarial review of that plan | `docs/proposed/PLAN_PRESSURE_TEST.md` (F1–F12) — **a proposal, not a verdict** | — |

The single most important correction a new session must absorb: **`POSTURE.md` was, until this
change, describing the D-9 / v12 lane and calling v12 frozen.** That is three protocol events stale.
If you are reading a POSTURE that says "v12 is FROZEN", you are reading a stale checkout.

---

## 1. WHAT SHIPPED — Track 1, the launch build

Twelve gated commits, `83d48988` → `cf9fae3a`, 2026-08-16/17. Commit **bodies** carry the evidence
(test counts, fingerprints, verdicts); `git log --format='%s%n%n%b'` them rather than trusting this
summary.

### 1.1 Protocol v13 — the action-pulse channel (`2952808f`, transaction `6da7a4a8`)

Two atoms, blessed by the owner running `Tools/session/apply-v13-launch.sh` (that run *is* the
blessing — see §8.3):

1. **`CommandButton` gains `Pack=8 / Grenade=16 / Mine=32 / Interact=64`.** `DefinedMask` 7→127.
   **Zero wire bytes** — these are bits of the existing `Buttons` byte. Bit 7 is left deliberately
   undefined so the fuzz gate stays non-vacuous. **Do not spend bit 7 casually**: v14 atom B wants
   vehicle bits and the spare-bit shortage is an *open owner question*, not an implementation
   detail.
2. **`short PitchUnits`** on `AvatarBaselineFull` + `AvatarStateDelta`. 1/256-degree units, +2
   bytes/snapshot, codec 667→669, delta max 652→654.

**Why it existed at all:** `PlayerCommand` carried no action-pulse bits and the repo has **zero
ServerRpcs**, so pack toggles, grenades, mines and station refits could never reach a dedicated
server from a real client. Host mode masked this completely for months. If you find yourself
reasoning "the client presses X, therefore the server knows" — check for the command bit first.

`InteractionProbe` now runs **server-side**. Consequence recorded honestly at `7015`: the loadout
screen does not work for a remote client, because `UIRouter.Instance` is null on the server. Closing
that needs a server→client interaction result, i.e. a v14 prerequisite.

### 1.2 Eighteen networked prefabs (`Tools/boundary/a2/network-prefabs.tsv`)

| ids | what | notes |
|---|---|---|
| 7001 | `Player.prefab` | the only one that predates this campaign |
| 7002–7003 | `Vehicle_R35`, `Vehicle_Sparrow` | Shrike/Havoc deliberately **excluded** (no rows) |
| 7004–7009 | `Proj_Disc` (exemplar), Blaster, Plasma, Mortar, Grenade, Bomb | Blaster shared by weapons 4001+4022; Grenade shared by GrenadeLauncher+HandGrenade |
| 7010–7012 | `Proj_TurretAA/Plasma/Mortar` | first rows whose **shooter is not a player** |
| 7013–7018 | `Dep_Turret`, `Dep_Mine`, `Dep_InvStation`, `Dep_PulseSensor`, `Dep_MotionSensor`, `Dep_Satchel` | |

**The row IS the mechanism.** `NetworkIdentityForge.EnsureDeclared` adds `NetworkObject` and the
`DefaultNetworkPrefabs` entry **only for prefabs listed in that TSV**. Adding a prefab to the fleet
is a row + a re-forge, *never* a hand-edit of the prefab. A2-003 holds the other end: a listed
prefab with no `NetworkObject` guid in the asset fails the gate — that rule was written *because*
7002/7003 were unspawnable while every table agreed they were fine.

The TSV's `note` column is a genuine design record, not filler. It carries the mine's asterisk, the
sensor's "a stand-down is required where replicating would run the same **mutation** on four peers,
not merely the same **code**" rule, and the satchel's resolution of the client-binding question.
**Read the note before re-deciding anything about a deployable.**

Scene-authored instances (base turrets, base inventory stations) stay **deliberately unregistered**:
an in-scene `NetworkObject` is a different NGO mechanism (scene migration + `GlobalObjectIdHash`) and
admitting one there would be a second lifecycle wearing the first one's costume.

### 1.3 Server-spawn weapons with remote cues — zero protocol bytes

The whole L1 content wave replicates through **plain NGO server-spawn + replicated state**, not new
atoms. Three cue classes derive presentation from state that was already on the wire:

- `ReplicatedWeaponFireCue` — derives remote muzzle/audio from `WeaponControllerState`; an advance
  of `NextFireTick` *is* the authoritative shot.
- `ReplicatedBeamCue` — beam presence rides the already-carried `FireHeld` level. Weapon-agnostic
  and test-pinned, so it covers new beam weapons automatically. **Excluded from server builds** —
  its `AudioSource` members made `Tarsiege.Runtime` retain `AudioModule` and the managed-closure
  prune correctly refused the server build.
- `ReplicatedImpactCue` (`Assets/Scripts/Networking/Presentation/`) — class exists in server builds,
  FX body client-gated; teardown guarded by three NGO-source-verified signals
  (`ShutdownInProgress`, scene `isLoaded`, `IsServer`). Classified presentation-side, so the D-9
  canonical digest is unmoved by it — **that is test-pinned; do not reclassify it.**

`IAuthoritativeSpawnPlacement` places an instance **BEFORE** `NetworkObject.Spawn`. The
spawn-at-origin bug was systemic; the fix is at the seam, not per-call-site.
(`Assets/Scripts/Runtime/Simulation/IAuthoritativeSpawnPlacement.cs`,
`BoundProjectileSpawn.cs`, `PooledEntityLifecycleBackend.cs`.)

### 1.4 Aim pitch consumption (`b1ddc0a9`)

One seam feeds everything: `BaselineApplySystem` stages `PitchUnits` → `RemoteSnapshotBuffer`
interpolates it on the position clock → presenter routes to `PlayerAvatar.SetReplicatedAimPitch`,
posing the camera rig, which already drives 3P chest posture, weapon socket and beam origin.

Remote beams draw **real** lines (`RemoteReplicatedAim`); hitscan tracers draw for remotes AND the
shooting owner via shared `TracerPresentation` (server-only before). Impact spark is **refused** on
`SurfaceKind.Character` — a hit-confirm derived from a guess would lie.
`DirectionlessActivationCount` is now a regression detector, not a gap meter.

**v14 note:** three weapon DoD rows (`weapon.chaingun/laserrifle/shocklance`) still say "needs aim
pitch … belongs to the next version bump". That is **stale text describing a closed atom** — retire
the rows, do not implement them.

### 1.5 Authoritative teams — `TeamRoster` is the SSOT

`HealthState.Team` was always replicated; clients **ignored it and guessed `OwnerClientId & 1`**.
`TeamRoster` (`Assets/Scripts/Runtime/Match/TeamRoster.cs`, authority-owned, deterministic,
bot-id-safe) plus `Health.TeamChanged` propagation ends the guess. If you see `OwnerClientId & 1`
anywhere, it is a bug.

Same wave killed **13 more `Items[0]` first-registered-wins bugs** via `LocalPlayerContext` (ski
trails, pings, minimap, photo mode, drones…). `RegistryOf<T>.Items[0]` is *not* "the local player" —
use `LocalPlayerContext.Avatar`. Assume any remaining `Items[0]` is the 14th instance of this bug.

### 1.6 Unattended match loop + the match-2 respawn seam

- Authority-gated intermission → next match, **unattended**. Empty roster **waits** rather than
  looping; abort never reschedules; progression awards refuse when no local human (bot farming
  dead). This closes pressure-test **F4** (the launch match used to end permanently at capTarget 3).
- `IAuthoritativeMatchRespawn` / `NetworkMatchRespawn` — see §2.1. Zero protocol atoms.

### 1.7 Late join, refusals, capacity

- `LateJoinAdmission` (`Assets/Scripts/Networking/Bootstrap/`) gives a client **600 ticks (10 s)** to
  acknowledge its baseline. More than half a 64-client co-tenant fleet has missed that budget — see
  §5.2 before "fixing" the budget.
- `SessionRefusalText` (`Assets/Scripts/Runtime/UI/SessionRefusalText.cs`) maps machine tokens to
  human prose **with remedies**. 6 tokens plus prose/empty passthrough. Wrong-build refusal is the
  most likely launch-day support event, so this is load-bearing UX, not polish.
- **A 65th client** used to hang connected/bodiless/silent forever — capacity refusal was
  indistinguishable from not-started. Now `CapacityRefused` disconnects through the named late-join
  path, reusing existing reason/trace rows. **Zero new atoms.**

### 1.8 The two capacity constants that were silently eating players

Both are off the frozen protocol surface — they need no bump, and both were **defaults nobody had
questioned at the design point**:

| Constant | Was | Now | Symptom it caused |
|---|---|---|---|
| `UnityTransport.MaxPacketQueueSize` (`NetworkSessionController.ApplyEndpoint:446-455`) | 128 (UTP default) | **4096** (+ `MaxSendQueueSize = 4096*1400`) | c64 saturated ~9 s in, "send queue full", **51/64 accepted**, last 13 handshakes starved forever |
| `SimulationHostBootstrap.DefaultCommandQueueCapacity:40` | 32 | **512** (64 clients × 4× redundancy × 2 headroom) | one ring shared by ALL clients, 2× oversubscribed before redundancy, silently evicting the oldest players' inputs every tick |

### 1.9 Overrun ladder — ADR-0010, windowed decay

`docs/adr/0010-windowed-decay-overrun-ladder.md` — **DECIDED, do not re-litigate.**
`ServerOverrunTerminalPolicy` counts overruns in a **600-tick (10 s) sliding window that decays**;
admissions **reopen** on recovery at ≤30; shed(6) → refuse(150) → abort(300) still latch under
sustained overload. Live config 600/6/150/30/300 in `NetworkSessionController`. Fourth §C13 code
`server_overrun_admissions_reopened` is registered.

The superseded behaviour — cumulative for the server's whole life, never decays, refuses at 2 — is
what made a live server permanently un-joinable after two bad ticks. **Do not "simplify" it back.**

### 1.10 Ops and go-live tooling

- `Tools/infra/deploy-live.sh` + `deploy_live.py` + `templates/` — one reviewed command per step:
  `create → provision → push → install → status/health → update → logs → delete`. Everything takes
  `--dry-run`. **Forbidden-flag refusal: an `-autoQuitSeconds` smuggled anywhere fails closed.**
  Self-tests 73 + 19, planted-red proven.
- `tarsiege-watchdog.timer` — every 2 min checks the unit is active AND UDP 7979 is bound, writes
  the answer to `http://IP:8080/health`. **It deliberately never restarts anything**:
  `tarsiege.service` latches `failed` after 5 crashes in 5 min *on purpose*, and a watchdog that
  undid that would hide the crash.
- `Tools/infra/host-downloads.sh` — publishes the ~1 GB client zips to a **GCS bucket, off the game
  NIC** (pressure-test F5). `--on-server` exists and warns.
- `Tools/infra/README.md` refuses to let the load-test machine type into `live.env`: `e2-medium`
  ~$24/mo vs `c2d-standard-32` ~$1.19/**hour**, and the failure is silent for a month.
- `Tools/infra/CEILING_PROBE.md` — the >64 probe, quarantined behind **four independent locks**
  (topology mode rows, contract caps, `--ceiling-probe` flag, `LoadDriverConfig` declarations).
  Every output stamped `engineering_evidence_only`. **Never quote a ceiling number as a scale
  result.**
- `docs/HOWTO_PLAY_WITH_FRIENDS.md` was rewritten — the old one documented launchers that never
  existed. `docs/SERVER_OPS_RUNBOOK.md` is the ops authority; `deploy-live.sh` automates it.

---

## 2. SEAM CATALOG — what exists, so you do not rebuild it

**The pattern, universally.** `Tarsiege.Runtime` may not reference `Tarsiege.Networking` (asmdef
ladder). So: an **interface declared in Runtime**, a **`Null*` refusing default**, a **process-wide
static holder** with `Set`/`Clear`, a **`[RuntimeInitializeOnLoadMethod(SubsystemRegistration)]`
`ResetStatics`** (domain reload is disabled — an implementation installed by one play session would
otherwise be handed a dead `NetworkManager` by the next), and a **receipt struct** so the caller one
assembly below can observe the result. A refusing default rather than a null holder, so that
"nothing is installed" can never be mistaken for "performed, moved nobody".

**If you need Runtime to ask the session layer for something, you are about to build this seam
again. Copy an existing one; do not invent a variant.**

| Seam | Interface / holder | Implementation | Notes |
|---|---|---|---|
| Match authority | `Runtime/Match/IMatchAuthority.cs` (`MatchAuthority.Set`) | `Networking/Match/NetworkMatchAuthority.cs`, installed by `NetworkSessionBridge.OnSessionStateChanged` | see §3.2 — the install site was the defect |
| Session control | `SessionControl` / `NullSessionControl` | `Networking/Bootstrap/NetworkSessionBridge.cs` (`Set` in `OnEnable`, `Clear` in `OnDisable`) | the shape all others copy |
| Match-start respawn | `Runtime/Match/IAuthoritativeMatchRespawn.cs` + `MatchRespawnReceipt` + `NullAuthoritativeMatchRespawn` + `AuthoritativeMatchRespawn.MatchStartReason = "match_start"` | `Networking/Bootstrap/NetworkMatchRespawn.cs` | **zero protocol atoms.** Rides the *existing* server-auth respawn path (place → re-loadout → `Health.Repair` raising `Revived` → clear external input), because a teleport without revive leaves corpses standing on spawn points. Hard-snap reconcile is free. Tests: `Assets/Tests/EditMode/MatchRespawnSeamTests.cs` |
| Match termination | `Runtime/Match/IAuthoritativeMatchTermination.cs` + `MatchAbortReceipt` | — | the receipt shape the respawn seam was modelled on |
| Spawn placement | `Runtime/Simulation/IAuthoritativeSpawnPlacement.cs` | `PooledEntityLifecycleBackend`, `BoundProjectileSpawn`, `PackController` | place **before** `NetworkObject.Spawn` |
| Firing/damage authority | `TurretBrain.IsFiringAuthority` (read by `Health.ApplyDamage`, `DeployableMine`, `InventoryStation`) | — | **fail-open offline**; impulse paths untouched so momentum is preserved. A rename is deferred (D3b pin owner) — the name is bad, the semantics are "is this peer the session authority" |
| Sim diagnostics | `ISimDiagnostics.Trace` | `SimulationDamageEgress.OrderingFailure` (first caller) | reports **then still throws** — fail-closed preserved |
| Local player identity | `LocalPlayerContext.Avatar` | — | replaces 14 `RegistryOf<T>.Items[0]` bugs |
| Replicated health transition | `Health.AnnounceReplicatedTransition(in HealthState previous)` | called by `BaselineApplySystem.Apply` via `NetworkPlayerOwnership.PublishReplicatedHealthTransition` | **wave 3, uncommitted as of 2026-08-17.** See §2.2 — this one has a recorded contradiction |

### 2.1 The match-2 respawn seam, in one paragraph

`MatchWorldReset` heals the base, clears the minefield and reseeds the spawn epoch — then used to
stop, because §C11 forbids presentation from teleporting a networked avatar. So match two began with
a healed map and everyone standing where the horn caught them. The seam lets Runtime **ask** and the
session layer **perform**. `MatchRespawnReceipt` carries a **count**, not a bool, because in a
session the interesting failure is a *partial* one: "16 in the roster, 3 moved" says something
"true" cannot. `Skipped` is carried separately because "nobody was repositioned" and "there was
nobody to reposition" are different facts and §C13 wants every degradation named.

### 2.2 Wave 3: replicated health transitions — **a recorded contradiction and its resolution**

**Read this before touching `Health` or `BaselineApplySystem`. It is the single most re-derivable
mistake in the tree.**

The facts, in tension:

1. `C5HealthDeathTests.ADeathSurvivesCaptureAndRestoreWithNoPresentationNotification` pins that
   `Health.RestoreSimulationState` **notifies nothing**. Restores are silent rewinds. Correct: the
   restore primitive is reached from the wire apply, from that apply's **rollback when it faults**,
   and from tick-0 divergence seeding, and it cannot tell those three apart.
2. Wave 2 (`4d5c19c3`) gated `Health.ApplyDamage` on `IsFiringAuthority`. On a client, nothing local
   decides health any more — **`RestoreSimulationState` became the only writer**. Which announces
   nothing. So remote deaths and revives went invisible on every peer but the server. `HudScreen`
   survived only because it *polls* `Fraction`.
3. Naively "fixing" this by raising `Died`/`Revived` inside `RestoreSimulationState` would fire them
   on the **rollback of a rejected baseline** — a kill the authority never sent, undone one line
   later. That is exactly what the C5 test forbids.

**The resolution, and it is the only correct one:** the restore stays silent. A separate
`Health.AnnounceReplicatedTransition(in HealthState previous)` is called by the **one caller that
knows this is an arrival** — `BaselineApplySystem.Apply` — **after a fully successful apply and
OUTSIDE the try/catch rollback scope**. The "before" health is captured at the **top** of `Apply`,
before anything mutates it, because a transition is a comparison and the before-side stops existing
once the restore loop runs.

What it raises and refuses, deliberately:
- `Changed` on any change (bit comparison, NaN-safe — a repeated baseline must announce nothing).
- `Died` / `Revived` on the crossing, on the **same `IsAlive` predicate the local paths use**, so a
  client and the authority cannot disagree about what a death is. The revive does **not** re-apply
  `Repair`'s 0.2 threshold — the authority already applied its policy; a client re-deciding is a
  second opinion about the authority's answer.
- **NOT `Damaged`** — a replicated value has no attacker, hit point or damage type, and
  `HudScreen.OnLocalDamaged` reads `info.hitPoint`, so an empty `DamageInfo` would be an arrow
  confidently pointing at the world origin, not "no information". The honest fix is a replicated
  damage cue beside the existing beam/tracer ones.
- **NOT the `GameEvents` statics** — `RaiseObjectDestroyed` is the kill feed's publisher and carries
  attribution this has none of.

The safety audit is written into the XML doc on the method itself (three `Died` subscribers, none of
which can act on a non-authority peer; a listen host reaches none of it because only non-server
player objects register with the baseline applier). **It is recorded there so it is not
re-litigated.** Read it before arguing.

Also in wave 3: `MatchWorldReset.RepositionLivingOfflineBots()` — the offline arm of the same defect,
one assembly lower and with nobody to ask, so it is a direct call rather than a seam (both types live
in `Tarsiege.Runtime`; a seam only one composition would install is ceremony). Notable decisions
already recorded in-file: human repositioned **first** (`SpawnAllocator` hands out markers without
replacement and reserves them — the person at the keyboard gets the better pick); bots repositioned
even if there is no spawn handler at all; **living bots only** (a dead bot is mid-timer with its
motor disabled); identified by the `AiControlled` marker, not by asking `OfflineBotDirector` for its
private roster; `const float NoClock = 0f` so reservations taken in the pass are permanent *for the
pass* and the human's real-clock reservation does not prune; `motor.Teleport` rather than a bare
transform write, or a bot arrives at match two carrying match-one momentum at 90 m/s; and
deliberately **not** healed/re-armed, because that would be a second partial copy of
`OfflineBotDirector.Respawn`.

---

## 3. DEFECT ARCHAEOLOGY — bugs whose *class* will recur

### 3.1 The v13 delta wire seam — two stale `37` literals (`b1ddc0a9`)

**The defect that would have shipped a broken launch.** v13's 2-byte header growth left **two** stale
`37` literals in `StateDeltaMessage.NetworkSerialize` (`BaselineMessages.cs`): the header loop
(found and fixed first) and — the survivor — **the payload loop's destination index**. It wrote
payload two bytes left, clobbered `PayloadLength`, and **100 % of live deltas were rejected as
`baseline_invalid`** (30/s/client). Remotes moved on periodic fulls only, which looks like "netcode
feels laggy", not "everything is broken".

Three lessons, in descending order of how much they will cost you:

1. **Fixing one literal is not fixing the bug.** Grep the whole method for the magic number; both
   sites now derive `headerSize = MaxByteSize - FullPayloadSize`. **No header size may be a
   literal.**
2. **This defect class is structurally invisible to codec golden tests** — encode and decode were
   both perfect; the hand-rolled RPC reader duplicated the codec layout and got it wrong. Only a
   **message-level round-trip through `FastBufferWriter` / `ReadNetworkSerializable`** catches it.
   `BaselineMessageWireTests` (5 tests) now pins all three baseline messages at that level. **If you
   add a baseline message, add its wire test — the golden vectors will not save you.**
3. **The diagnosis pattern that worked**, reusable: python over the golden vector bytes to verify
   layout claims, then a `UNITY_INCLUDE_TESTS` `DebugReceivedBytes` capture to get sent-vs-received
   `firstDiff`. NGO itself was exonerated by reading the package source (byte-aligned
   `SerializeValue`, no packing) — **read the package source before blaming the engine.**

Wire bytes were unchanged by the fix; A2 fp `26a657a1d2156a84` stayed byte-identical.

### 3.2 `MatchAuthority` never installed on command-line sessions (`4d5c19c3`)

`MatchAuthority` and `SessionControl` were installed **only by the UI menu path**. Every command-line
server therefore ran as `LocalMatchAuthority`: it **conjured a local player rig at match 2** and
**never scheduled match 3**. Now installed from `NetworkSessionBridge.OnSessionStateChanged` for all
session paths.

**The generalisable trap:** a seam installed on one composition path is a seam that does not exist on
the others, and the headless path is the one nobody looks at. Side effect worth knowing: command-line
clients no longer write networked XP/PBs into the profile.

### 3.3 `PowerNetwork` team strand, and the jammer pinned at first activation

`PowerNetwork.Unregister` removed from the wrong team's list, leaving an unreachable strand *even
with no events firing*; `Generator` now refiles on `TeamChanged`. `PackController`'s jammer team was
**pinned at first activation** — a player who switched teams jammed for the old one. Both are the
same shape: **team was read once and cached** instead of being followed. Four team fields on
`MissileLock` / `JammerField` / `FlagStand` / `SpotMarker` are now `[SimField]`-classified.

### 3.4 EditMode fixture disease — **OnEnable never runs on `AddComponent`**

The highest-yield trap in this repo's test suite.

In EditMode, `AddComponent` does **not** run `Awake`/`OnEnable`. Any component that registers itself
in `OnEnable` is therefore invisible to the fixture. Consequences actually observed:

- **14 blessed `SpawnAllocation` reds were a fixture misdiagnosis** — spawn points never registered.
  Helper fixed, tests green, an obsolete ledger row retired (`5d1cdf0e`).
- **`MatchWorldReset.Run` had ZERO real coverage** for a period; 7 `MatchWorldResetTests` + 2
  `StaticResetTests` were red for fixture reasons and **5 more tests passed vacuously** (`4d5c19c3`).

**The cure is the `EnableInEditMode` / Lifecycle reflection pattern** — two helpers now exist for
future fixtures. Before blessing any red as a real defect, or trusting any green in an EditMode
fixture that constructs `MonoBehaviour`s, check whether lifecycle ran.

**Corollary for the red set:** a blessed expected-failure row can be *wrong*. 9 reds were cured in
`4d5c19c3` and 14 in `5d1cdf0e` by fixing fixtures, not production code. `Tools/testledger/expected-failures.tsv`
carried **24 non-comment rows** as of 2026-08-17 — treat old rows as suspects, and retire a row in
the same change that cures it.

### 3.5 The staged-index commit sweep — **three recurrences**

`git add -- <paths>` followed by a **bare `git commit`** commits the whole index, sweeping the user's
staged WIP (`Assets/Settings/TerrainSliceTiling.asset`, three times: 2026-08-15 ×2, 2026-08-17).
`cf9fae3a` is the un-sweep of the third.

**The only safe form:** put the **full pathspec on the COMMIT** —
`git commit -m … -- <every path>` — which commits only those paths regardless of the index. A
pathspec on `add` protects nothing. New files genuinely need `git add`, and having typed `add` the
bare `commit` follows by habit — **that habit is the bug.** Check `git diff --cached --name-only`
against your list first.

Recovery once pushed (history rewriting is forbidden): `git rm --cached <paths>` → commit → re-add.
Note `git commit -- <paths>` **cannot** commit that removal (a pathspec commits the working tree at
those paths, re-adding the file); the removal must go through the index via a bare commit, safe only
after verifying `git diff --cached --name-status` holds nothing else. Verify md5 before and after.

### 3.6 Smaller ones, each with a recurring class

- **`BaseObject` layer stamped entity 0** — five of seven base objects had `Health` permanently
  unbound from the damage egress; the ForceFields only worked by layer accident.
  `BindSceneAuthoredBaseObjects` closes it server-side.
- **Replicated mine detonated once per client**, replicated station healed on every peer, turret FSM
  ran on every peer firing local copies. All the same class: **replicating a prefab whose behaviour
  had no authority stand-down.** The ledger's rule: a stand-down is required where replication would
  run the same **mutation** on four peers, not merely the same **code** (`PulseSensor` correctly
  needs none — it mutates nothing).
- **Repair tool healed enemies**, and a beam held on a committed corpse raised `Revived` 60×/sec.
- **`TargetingLaser.fireSound` was authored null** — combined with no aim pitch, a remotely-held
  designation laser was *entirely imperceptible*. Fixed by a synthesized `targeting_loop.wav` in
  `AudioForge` + `AssetForge`.
- **`Data/Weapons` outputs were STALE** against forge source committed on Aug 14 and never re-forged
  (Plasma `muzzleSpeed` 45→35 finally landed; RepairTool/TargetingLaser beam colours completed their
  deliberate swap). **A committed forge edit that was never run is not a shipped change.**
- **`SetExternalInput` did not fully clear replicated body motion** — stale latched values were
  readable. Found by its own new test.

---

## 4. GOTCHAS THAT ARE NOT DEFECTS — decisions already made

Listed so a future session does not "fix" them.

- **Projectiles are unpredicted at launch.** Momentum flag raised **and accepted by the owner**: your
  disc leaves ~one ping late at 20–60 ms. D-5 predicted projectiles is the post-launch feel upgrade
  (v14 atom A). Do **not** add client-side projectile prediction as a drive-by.
- **Vehicles are labelled known-unplayable-interim for drivers.** Driver prediction is Track 2.
- **`Player.prefab` row says `simulation=ServerOnly`** — that records what ships (no client
  prediction of the *avatar body* in the entity-policy sense). Moving it to `OwnerPredicted` is a
  policy change and belongs in that diff.
- **`relevance=Always` on every row** — no distance tiering exists to declare. 7004 is the cell the
  E9 bandwidth work must revisit first.
- **`NetworkTransform` interpolation rounds bounces and arc tails** on remote clients (mortar,
  grenade, bomb). Cosmetic rounding, recorded in the ledger notes, **not** a simulation change.
- **The registry is unauthenticated plain HTTP with no persistence** — deliberate and documented
  (pressure-test F10).
- **Host mode is never evidence.** Local host-mode editor runs are developer convenience only.
- **`ReplicatedImpactCue` is presentation-classified**, so the D-9 canonical digest does not move for
  it. Test-pinned.
- **`docs/proposed/**` is not code.** `.cs.proposed` files are not compiled and greps hit them.
  A proposal is not an integrated phase — the Track-2 identity lane (`fable/track2-identity`,
  `dd433e7f`) is **a proposal until cherry-picked**, ban machinery included.

---

## 5. EVIDENCE LEDGER — what was actually measured, and what it does not prove

### 5.1 The L2 capacity campaign (GCP, `c2d-standard-32`, `us-east1-b`)

Bundle: **`Artifacts/l2-final/l2-evidence.tar.gz`** (verified present 2026-08-17, ~40 MB, gitignored).

| Result | Number | As of | Caveat |
|---|---|---|---|
| Ladder c08 / c16 | PASS natively (first ever) | 2026-08-16 | all processes connected, exit 0, console clean, **0 baseline rejects**; 69,693 deltas applied in the c08 control |
| Ladder c64 | PASS **under connectivity predicates** | 2026-08-16 ~23:00 EDT | 64/64 connected, exit-zero, console clean, 0 baseline rejects — **see §5.2, this is not "64 people played"** |
| Server endurance | 4 h, full 14,406 s, 64 joins/leaves, 0 rejects | 2026-08-17 | session-reported; bundle is the artifact |
| **Pinned-CPU discriminator** | **39 overruns / 250 s pinned (taskset, 8 dedicated cores) vs ~1,600 unpinned** | 2026-08-17 | ~40× collapse. **This is the load-bearing result of the whole campaign:** the overruns were **co-tenancy, not the game.** Client drops in fixture runs = client starvation (2–3 procs/core), not server fault |
| Bandwidth eyeball (pcap totals) | c08 761 kB/s · c16 2.48 MB/s · c64 4.25 MB/s at the server | 2026-08-17 | **an eyeball, not a bandwidth receipt**, measured while ~30 players simulated and most input was discarded — a floor, not a budget |
| Soak trace volume | 102 GB | 2026-08-17 | disk hit 61 % used. **The live server must never co-tenant or trace.** |
| GCP spend | ~$17 of ~$300 credits | 2026-08-17 | *session-reported, not verified against a billing export* |

**What none of it is:** not a bandwidth receipt, not a recorded fleet, not a scale gate result, not a
ship verdict. `Tools/scale` fixture output says so itself. Do not launder it.

### 5.2 The ladder verdict was patched — and the old bundle is the planted red

`docs/proposed/PLAN_PRESSURE_TEST.md` (F1/F2) re-read the bundle's own traces and found the ladder's
PASS was **connectivity-only**:

```python
ok = all_connected and all_exit_zero and console_clean   # loadtest_ladder.py, pre-patch
```

Underneath it, in c64: **29 of 64 clients ever spawned** (35 connected, waited, and were disconnected
`late_join_not_ready` after missing the 600-tick baseline-ack budget); **1,287 commands accepted vs
1,936,089 rejected `command_future`** (0.066 %); **12 shots fired in 5 minutes across 64 clients**.
The pinned run flipped direction — 30/64 spawned, 38,291 accepted vs 1,945,498 rejected
`command_stale`, 101 shots. So **L1's entire body of networked weapon work is effectively unexercised
by L2.**

`Tools/infra/loadtest_ladder.py` now carries `summarize_play_level()` (line ~218, with the comment
*"The 29/64-spawned 'PASS' of 2026-08-17 is why these exist"*), computing `players_spawned`,
`all_players_spawned`, `command_acceptance`, `command_acceptance_ok` (≥0.5), and `play_level_ok`; a
cell whose `verdict == "pass"` but whose `play_level_ok` is false is downgraded (line ~308).

⚠ **THE CLAIM TO NOT MAKE.** "c08/c16/c64 PASS **with** play-level predicates" is **not established
by anything in the tree as of 2026-08-17.** What is established: (i) c08/c16/c64 passed under the
*old* connectivity predicates; (ii) the verdict has since been patched to assert play-level
predicates; (iii) the archived bundle **fails all three** and is the repo's planted red for the new
rule. A c64 re-run under the new predicates is **owed**. Anyone reporting a play-level c64 pass must
cite a run id and a fresh `summary.json`, not this document.

The cause of the collapse is **unresolved**: 64 co-tenant clients on one 32-vCPU box is 2–3 processes
per core, and a starved client misses ack deadlines for reasons that have nothing to do with the
server. The one cheap experiment that separates co-tenancy from a real input defect is **8 clients on
a second VM** against the pinned server (~5 min). That is the two-VM rehearsal — see §6.3.

### 5.3 Gate evidence carried by the commits

Every launch commit body carries its own gate block. The recurring shape, and the last recorded
values (as of `4d5c19c3`, 2026-08-17):

- A2 **all nine rules 0 findings** at v13 fp `26a657a1d2156a84`
- Roslyn ratchet **no regression** (20 findings below the 144 baseline)
- `tsv_lint` clean · `registry.py` OK · `feature-dod` OK (32 rows at `5d1cdf0e`)
- **EditMode 1249 tests, 17 failed, reddiff `SAME`** (red set 26 → 17; +34 new tests) — XML
  `EditMode-20260817-104609`
- **PlayMode 118 (111/7/0), reddiff `SAME`** — XML `PlayMode-20260817-104821`
- `RunSmoke` pass · scale suite 47/47 · ladder self-test 32/32 · deploy self-tests 73+19

The EditMode total climbed 1027 → 1055 → 1075 → 1113 → 1148 → 1215 → 1249 across the campaign. A
number materially below the previous run is a **filter/slice bug, not an improvement** — assert a
nonzero and non-shrinking count.

---

## 6. OPEN WORK

### 6.1 Track 1 remainder (launch)

1. **Deploy.** `Tools/infra/deploy-live.sh create → … → status`. Owner answers as stated in session
   2026-08-17: **region US East**, server name **"Tarsiege Playtest"**, **invite-only** (i.e.
   `REGISTRY_URL` unset / not listed), and **commit `ScreenshotTool.cs` as-is** then repackage the
   zips. ⚠ *These four are recorded from the session, not verified in the repo — `Tools/infra/live.env`
   did not exist as of 2026-08-17 (only `live.env.example`). Write them there and re-verify.*
2. **Repackage the dist zips** (`Tools/release/package-clients.sh`) — the only bundle present is
   `Artifacts/dist/2952808f1ec6/`, i.e. **five commits stale**.
3. **Playtest invites** — owner-gated, still open.
4. **F3 render probe** — still open. **Nobody has ever rendered 63 remotes.** Every fleet client ever
   run was `SDL_VIDEODRIVER=dummy` with `GfxDevice: Null` and renders nothing *by design*. The gate
   that would measure it (`scale.render`, ≤16.67 ms p95 @1080p High) is `proposed` with blocker
   `no-render-metric-producer`. The cheap producer: **one Mac GPU client + 63 headless on the VM,
   capturing `FrameBudgetMonitor` p95.**

### 6.2 Track 2 remainder

1. **v14 bump** — `docs/proposed/V14_BUMP_PREREGISTRATION.md`, base `73f1765e`. **Seven atoms**
   (A D-5 predicted projectiles, messages 9/10/11 · B vehicle command channel, message 12 · C
   targeting-laser spot point · D scene-entity state, message 13 · E loadout refit, message 14 ·
   F `ComponentMask` `byte`→`ushort` · G `CommandButton` `byte`→`ushort`). F and G are **forced**, not
   chosen: the mask byte is full at 8 components and only bit 7 of the button byte is spare.
   **11 owner questions** are embedded in that doc; the spare-bit/vehicle-bits question gates the
   atom list. **`MULTIPLAYER_PLAN.md`'s rule stands: every Phase F protocol atom rides ONE bump — a
   second Phase F bump is a process failure, not a schedule slip.** Track 2 item 1 is misnamed "v13"
   in the plan file; **it is v14** (pressure-test F11).
   Corrections already recorded in the preregistration, so they are not rediscovered mid-transaction:
   `TurretBrainState` **does not exist** (atom D is *create the struct*); `BOT_PLAN.md` has no "T1.8"
   label (the real citation is BOT_PLAN T1 item 8); the D-5 scope doc is three bumps stale but its
   ID allocation 9/10/11 is still correct and unclaimed.
2. **D-8 emitter** — no bump needed (enum exists since v7). The *reporter* half closed in `2952808f`;
   `DespawnOrderingViolation` still has no emitter.
3. **Vehicle driver prediction** + seat schema / SimTick adapters — kills the labelled interim.
4. **Bots on a dedicated server** — `OfflineBotDirector` **destroys `NetworkPlayerOwnership`
   outright** (`SimulationHostBootstrap.cs:1602`), so bots cannot exist on a dedicated server. The
   day after the playtest the server is empty and has no way to look otherwise (pressure-test F8).
   Also known-visible: **offline bots still scatter at match-2 start** was the wave-3 fix (§2.2), and
   **command-line clients now sit at `Briefing`** because match state (clock/score/stage) has **no
   wire carrier** — a Track-2 item.
5. **Evidence campaign for 1.0** — content freeze → attested build + recorded fleet (closes
   `no-recorded-fleet`'s 7 gates) → GCP native captures (quiet/traversal — traversal still lacks the
   live NGO framing/message-type map) → the `UniversalRenderPipelineGlobalSettings.asset`
   contenthash issue (**never relax that gate**) → E4 B1 equivalence → public fleet day.
   ⚠ **F12: L2 ran with `build-attestation.placeholder.json`.** The "content freeze → attest →
   capture" ordering the whole campaign stands on **has never been exercised end to end, not once.**
6. **Steam / identity — ADR-0011 is a DRAFT in `docs/proposed/`, not promoted.** The lane
   (`fable/track2-identity`, `dd433e7f`) is real work: Ed25519 with verify and sign judged separately
   (pure-Python RFC 8032 verify is production-grade — no secret, so no timing channel, and it is the
   half every community server must run without a C extension; signing demands OpenSSL). Asymmetric
   is **forced by the community-server model**, not chosen for taste: a symmetric tag hands the
   minting key to every operator. 336 tests. **A proposal until cherry-picked.**
   ⚠ `docs/IDENTITY_BOUNDARY.md` and `docs/DISCOVERY_PROTOCOL.md` are **parsed by their own test
   suites** — editing their prose breaks tests.
7. **1.0 ship audit** — `phase_g_audit.py --ship` and `gate_ledger.py` both exit 0.

### 6.3 In flight as this was written — **status unknown**

A **two-VM rehearsal** task (dedicated server + healthy c16 clients on a *separate* VM + the user's
real Mac client for the render probe) was dispatched on 2026-08-17 to validate the `MatchAuthority`
fix and to separate co-tenancy from a real input defect (§5.2). **Its outcome is not recorded here.
Do not assume it passed or failed — find its artifact or re-run it.**

Also uncommitted on `cf9fae3a` as of 2026-08-17 (wave 3, author-complete, **not yet gated**):
`Assets/Scripts/Networking/Simulation/BaselineApplySystem.cs`,
`Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs`,
`Assets/Scripts/Runtime/Core/Health.cs`, `Assets/Scripts/Runtime/Match/MatchWorldReset.cs`,
`Tools/scale/native_load_driver.py`, plus untracked `Tools/scale/remote_client_fleet.py`.
Tests `Assets/Tests/EditMode/MatchWorldResetOfflineBotsTests.cs` and `MatchRespawnSeamTests.cs` exist.
**No editor ran on wave 3.** Compile, EditMode/PlayMode + reddiff, A2 and the ratchet are owed.

⚠ The rest of the dirty tree is the **user's art/terrain WIP** under `Assets/{Materials,Meshes,…}`
plus `Tools/blender/**` and `Concepts/`. **Untracked ≠ disposable.** Never commit it, never
`git reset|clean|stash`.

---

## 7. FALSE-GREEN CATALOG + OPS TRAPS

The consolidated list. Each of these has already produced a wrong "green" or a wrong "it's running"
in this project at least once. This is the section to re-read before claiming anything done.

### 7.1 Tests

| Trap | What happens | Countermeasure |
|---|---|---|
| **MCP failure cap** | `get_test_job` truncates `failures_so_far` at 25, and the in-memory list is **insertion**-capped too. At full-suite size it *also* returns `result: null`. So a full run yields neither a red list nor a failed count | **Prefer headless `Tools/run-tests.sh`.** If you must use MCP, **slice** by namespace/class until each slice is uncapped and prove the slice totals sum to the full-suite total |
| **`test_names` / `group_names` silently ignored** | MCP accepts them and runs the whole suite anyway; only `category_names` is honoured | see above |
| **Zero-count green** | A filter matching nothing reports "0 failed"; `ledger.py` fed a raw MCP payload records `total: 0` and `reddiff` prints **`SAME` and exits 0** — and that bogus record **overwrites `latest-<mode>.json`**, destroying the next run's comparison point | **Assert a nonzero total before trusting any verdict.** If a bogus record landed, restore `latest-<mode>.json` from the newest good timestamped record |
| **PascalCase reshape** | Newtonsoft reflection emits `Summary/Results/FullName/State`; `ledger.py` silently records 0/0 off that shape | reshape to lowercase-first `summary/results/fullName/state` |
| **`clear_stuck` job** | never green | never report from one |
| **A test that passes while throwing** | is not a pass | check the console |
| **`reddiff REGRESSED`** | means "failure with no ledger row", **not** "your change broke it" | prove authorship with a control run (revert, re-run, compare ids) before blessing or claiming innocence |
| **Blessed reds that are fixture bugs** | 23 reds across two commits were cured by fixing fixtures | §3.4 |
| **`read_console` returns 0 entries for `types: ["log"]`** | a forge's or `RunSmoke`'s `Debug.Log` output is invisible; `Ok=true` is the only signal | wrap the call: subscribe `Application.logMessageReceived`, run `PipelineSteps.RunOne` in try/finally, count captured lines. (`StepResult` is internal — assign `JsonUtility.ToJson(...)` to a `string`, never `var r = …RunOne(…)`) |

### 7.2 Forges, gates, editor

- **Forge dirty-tracking false skip.** `Library/ForgeStamps.json` keys off *declared input globs*.
  Change a forge's **behaviour** without touching a declared input and the step **silently skips and
  reports OK**. Use `--force`. Real instances: `ForgeNetworkPrefabContent`'s globs were pinned to 4
  files; `EmitProtocolGoldenVectors` omitted `PlayerCommand.cs`/`OwnerCorrection.cs` so a codec-only
  change silently skipped (**that one is FIXED** — recorded so it is not re-reported).
- **`Table → Tools/forge-graph.tsv` drift is ungated.** `ValidateStepTable` catches Pipeline→Table,
  `tsv_lint.py` catches graph→Table; **nothing catches Table→graph**, so a step missing its TSV row
  goes green and fails at invocation.
- **A chained forge must be chained inside `*Forge.Run`, not in `Pipeline.cs`** — `PipelineSteps`
  bypasses `Pipeline.cs`, so a re-forge silently eats scene/prefab work and reports OK.
- **Verify the emitted artifact, not the log.** `forge.sh` refuses when an editor holds the project
  and then prints a *misleading pass line*.
- **Editor lease: re-check before EVERY launch, not once per session.** Sibling sessions (Codex,
  terrain-look) take it mid-session. `Tools/session/lease.sh ensure --owner <me> --ttl <s>` plus a
  `ps aux | grep Unity.app` check for a foreign main editor (`-projectPath` = live sibling; workers
  carry `-adb2 -batchMode`). `Library/EditorInstance.json` goes stale — trust `lease.sh status`.
- **`Tools/run-tests.sh` acquires the lease itself** as `${TARSIEGE_LEASE_OWNER:-$USER-tests}`. If
  you already hold it under a different name it refuses **your own lease**, which reads like a bug
  and is not. Pass `TARSIEGE_LEASE_OWNER=<your owner>`. It also needs the **GUI editor closed**.
- **`execute_code` bulk calls wedge the editor** (reload lock latched). TERM recovers. Prefer
  `ledger.py` / headless batch.
- **MCP `manage_build` for a server target** skips `ManagedStrippingLevel.High` and the prune and
  **strands the editor in Server subtarget behind an unclickable Safe Mode modal.** Build servers via
  `PlayerBuilder.Build`.
- **`STATUS.generated.md` self-invalidates** — it embeds HEAD, so committing it makes `--check` red.
  Leave it regenerated-and-dirty.
- **Batch headless beat the MCP bridge decisively** in this campaign. The bridge wedged and burned a
  night. `run-tests.sh` / `forge.sh` are the reliable path.

### 7.3 Remote runs, VMs, CI

- **Stale binaries on the VM.** Two runs were burned by stale-binary illusions. **Hash-verify the
  exact dll/binary on the VM before every run.**
- **`-logFile=path` is silently ignored by Unity PLAYERS** — only the **space-separated** form works.
  No process log ever existed, and the driver's own log reader failed a run *after a perfect 300 s
  session*.
- **`pkill -f X` matches its own command line** and murders its own ssh shell mid-command, leaving
  earlier kills unrun. Use the bracket trick `pgrep -f "[l]oadtest"`. **Never put a `pkill` and a
  path containing the same name in one ssh command.** After any remote kill, re-verify with a
  self-safe pattern **and** check the port is free (`ss -ulnp`) — a survivor holding the port makes
  the next run fail in seconds with a misleading "never connected".
- **`unattended-upgrades` is the soak killer.** It stopped `rsyslog`; the serial log went silent and
  the box wedged for ssh — **while the server kept running perfectly.** VM reset recovered, data
  intact. It is disabled at provision in the deploy templates. **Do not read "log went quiet" as
  "run died".**
- **Verify liveness by artifact freshness (`find -newermt`) + load average, never by `pgrep` alone.**
  Background Bash watchers cap at ~10 min and can time out silently; use the persistent Monitor tool
  polling every ~3 min, and make it emit **every** terminal state (done / failed / wedge = process
  alive + zero file writes in 10 min / ssh-unreachable). *Silence must be impossible.* The user has
  explicitly asked for this: *"Be durable please and trustworthy. Every time I need to prompt you, I
  lose valuable context."*
- **`set -o pipefail` always** — a piped exit code lies.
- **Unquoted `$VAR cmd` does not word-split in zsh** (harness shell is zsh) — wrap ssh in a function.
- **`native_load_driver.py` gotchas:** requires `--capture` (fail-closed evidence tool); `--out` dir
  must **pre-exist**; `--server` accepts a wrapper script but needs an **absolute** path (that is how
  the `taskset` pinning trick works).
- **`SDL_VIDEODRIVER=dummy` is mandatory for headless Linux clients.** Unity's Linux player
  `strcasecmp`s a window-backend name it never received; naming any backend avoids it, with
  `-nographics` still in force. Applied in both `v12-native-matrix.py` and `native_load_driver.py`.
  A `gdb` probe must pass Mono's GC signals through (`handle SIGPWR nostop noprint pass`, likewise
  `SIGXCPU`) or it halts at startup and reports an idle GC worker.
- **`Process.MainModule` aborts in a Linux player** (Mono's module table is unusable). Editor-side
  green says nothing about a stripped player — this project learned that the expensive way.
- **`gcp-vm.sh push` has a quoted-tilde extract bug** — extract manually.
- **`rg` on this Mac is a shell function** invisible to bash scripts. Boundary scripts need
  `RG=Tools/session/rg-shim.sh`.

---

## 8. HOW TO RESUME

### 8.1 Orient (cheap, sub-second, no lease)

```sh
Tools/session/state_of_world.sh          # git, editor/lease, last batch, test-ledger, soak, tools
cat docs/POSTURE.md                      # which lane is open — outranks every roadmap doc
git log --format='%s%n%n%b' -12          # the evidence is in the BODIES
```
Then this file, then `docs/proposed/PLAN_PRESSURE_TEST.md`, then the plan file
`~/.claude/plans/please-enable-fable-5-pure-jellyfish.md` (**model-routing table at the end** — read
it if you are not the model that wrote this).

### 8.2 The verification batch — the exact recipe the launch campaign used

Run 3–5 items per lease session; authoring can fan out, verification is serial behind the lease.

```sh
# 0. lease — EVERY time, not once per session; GUI editor must be closed
Tools/session/lease.sh ensure --owner <me> --ttl 7200
ps aux | grep '[U]nity.app'            # a second -projectPath process is a live sibling: STOP

# 1. forges affected by the change (dependency-aware, one boot, N steps)
Tools/forge.sh ForgePrefabs ForgeNetworkPrefabContent --force
#    then GREP THE EMITTED ASSET, not the log:
#    NetworkObject count, DefaultNetworkPrefabs entry count, revision table row count

# 2. governance gates (offline, fast; also run by .git/hooks/pre-commit)
python3 Tools/content/tsv_lint.py
python3 Tools/evidence/registry.py
python3 Tools/boundary/a2/feature_dod_validator.py
python3 Tools/content/content_invariants.py   # shipped-content invariants (spawn markers, singletons, flags)

# 3. boundary — all nine A2 rules must be 0; Roslyn ratchet must not regress vs the 144 baseline
RG=Tools/session/rg-shim.sh Tools/check-simulation-boundary.sh      # exact form: gate-runbook skill

# 4. tests — headless, NOT the MCP bridge
TARSIEGE_LEASE_OWNER=<me> Tools/run-tests.sh EditMode
TARSIEGE_LEASE_OWNER=<me> Tools/run-tests.sh PlayMode
#    verdict must be SAME or IMPROVED; assert the total is NONZERO and not materially below
#    the previous run (see §5.3 for the running totals)

# 5. smoke
Tools/unity-batch.sh RunSmoke

# 6. commit — PATHSPEC ON THE COMMIT, always (§3.5)
git commit -m "…" -- <every path>
```

Exit codes everywhere: **0 pass · 1 fail · 2 could-not-run (a failure, never a skip)**;
`unity-batch.sh` exits **64** on bad usage.

**Exact commands are in the `gate-runbook` skill — load it before claiming anything done.** Related
skills: `mcp-validation`, `red-set-policy`, `artifacts-and-evidence`, `lease-and-lanes`. Commands:
`/verify`, `/lane-start`.

### 8.3 If you must bump the protocol

**You cannot perform a bump. You author a transaction; the user runs it.** The pattern is
user-ratified and has held for v3…v13:

1. Prepare the exact transaction.
2. **Spawn an adversarial review agent mandated to REFUTE.** Both reviews to date caught real
   defects — always run it.
3. Apply all agent-writable edits (version const, enum, `TarsiegeProtocolTests` pin, TSVs).
4. Stage the deny-listed writes (`Tools/boundary/a2/golden/**`, `protocol-history.tsv`) as a
   **self-verifying script in `Tools/session/`** whose defining property is a **freshness pin**: it
   re-checks HEAD, surface fingerprint, golden sha, history tails, E1 fingerprint, patch digest and
   sha-256 of every file it touches, and exits **`2 "void"` without writing** if anything moved.
   Prove the void path with planted refusals. Shape to copy: `Tools/session/apply-v13-launch.sh`
   (33 files pinned, 3 planted refusals proven).
5. **The user runs it. That keystroke is the blessing.** `"verdict":"frozen"`.

**A script without the freshness pin launders an unreviewed tree through a reviewed-looking wrapper
and is worse than none.** Freshness pins void on ANY unreviewed tree change — hold tree-mutating
stretches while a keystroke is pending, or re-point `BASE_COMMIT` after each accepted stretch;
never widen `ALLOWED_PATHS`. The permission classifier also blocks agent-side `--print-fingerprint`
right after a version bump (anti-self-blessing) — never work around it.

While a bump is pending, **any new const, enum member or struct field under
`Assets/Scripts/Simulation/` fails A2-006 immediately.** That is the gate working.

### 8.4 Where everything else lives

| | |
|---|---|
| Posture (what lane is open) | `docs/POSTURE.md` |
| Contract | `docs/MULTIPLAYER_DESIGN.md` (`§C` anchors) |
| Sequence/gates/budgets | `docs/MULTIPLAYER_PLAN.md` (**holds no current-state, by design**) |
| Decided decisions | `docs/adr/` + `docs/adr/README.md` (0010 = overrun ladder; 0011 = identity, DRAFT in `proposed/`) |
| Parallel-lane board | `docs/MULTIPLAYER_PARALLEL_BOARD.md` · isolated-lane rules `docs/FABLE_SAFE_WORK_PROMPT.md` |
| Ops | `docs/SERVER_OPS_RUNBOOK.md` · `docs/HOWTO_PLAY_WITH_FRIENDS.md` · `Tools/infra/README.md` |
| GCP | `Tools/infra/GCP_SETUP_RUNBOOK.md` (**status block at the top is the source of truth**) |
| Prior lane handoff | `docs/HANDOFF_2026-08-15_LINUX_EVIDENCE.md` (D-9 / v12 native evidence) |
| Ideas the owner drops in passing | `docs/IDEAS_LOG.md` — append-only, capture on sight |

Carried forward from the superseded D-9 posture so it is not lost with it:
- **Owner decision still open:** a fresh checkout opened in Unity 6000.5.3f1 silently **empties
  `m_RuntimeSettings.m_List`** in `Assets/UniversalRenderPipelineGlobalSettings.asset` (15 `rid`
  entries → `[]`, `m_AssetVersion` unchanged). One-time per checkout, so it recurs on every clone.
  It blocks `version.contenthash` and **must not be "fixed" by relaxing that gate's cleanliness
  check.** Detail: `docs/MULTIPLAYER_RELEASE_GATES.md`.
- **Rescue copies outside the repo, checksummed:**
  `~/Tarsiege-snapshots/2026-08-14-2015-codex-uncommitted/`,
  `~/Tarsiege-snapshots/2026-08-14-2100-codex-post-crash/` (+ `RESUME_BRIEF.md`), and the D-3 R2–R9
  matrices at `~/Tarsiege-snapshots/artifacts-d3-matrices/`. The rest of `Artifacts/` is unbacked.
- **`Assets/Settings/TerrainSliceTiling.asset` is staged by the user on purpose** — leave it staged
  (§3.5).

---

## 9. FLAGGED CONFLICTS AND UNVERIFIED CLAIMS

Recorded, **not resolved** — a contradiction between contract documents is a stop-and-escalate
tripwire, and this file has no authority to settle one.

### 9.1 Apparent conflicts

1. **`C5HealthDeathTests` "restores are silent" vs. wave 3's replicated transition announcement.**
   Resolved *in code* by announcing outside `RestoreSimulationState` and outside the rollback scope
   (§2.2), so the pin still holds literally. Flagged anyway because the resolution is subtle, the
   code is **uncommitted and ungated**, and the obvious "simplification" (fold the announcement into
   the restore) breaks the pin and ships kills the authority never sent. **No contract text was
   changed; no §C anchor is contradicted.**
2. **DESIGN §C11 "Host is test-only and never ships" / "Host mode is developer convenience, never
   evidence" vs. §5.1's local two-process smoke evidence.** No conflict in substance — the launch
   evidence that matters is native/dedicated — but a future session must not upgrade a host-mode
   result into a server-authority claim. Recorded because the temptation is structural.
3. **Plan file Track 2 item 1 says "D-5 + v13 bump"; v13 was spent on launch content.** The real next
   bump is **v14**. The plan file is outside the repo and was not edited by this change.
   (Pressure-test F11.)
4. **Three weapon DoD rows still say aim pitch "belongs to the next version bump"** — stale text
   describing an atom that landed in `b1ddc0a9`. Retire the rows; do not implement them.
5. **POSTURE.md was three protocol events stale** (described v12 as frozen and D-9 as the active
   lane) and ran 266 lines against its own declared ~25-line budget. Rewritten in this change; the
   D-9/v12 detail it carried is preserved in `docs/HANDOFF_2026-08-15_LINUX_EVIDENCE.md`,
   `docs/MULTIPLAYER_D9_NATIVE_MATRIX_RESULT.md` and this file's §8.4.

### 9.2 Claims recorded but **not** verified against the repo

Treat each as session-reported. Cite a fresh artifact before repeating any of them.

- **"c08/c16/c64 PASS with play-level predicates."** Not established — §5.2. A c64 re-run under the
  patched verdict is owed.
- **4-hour endurance** (14,406 s, 64 joins/leaves, 0 rejects) and the **pinned-vs-unpinned overrun
  discriminator** (39 vs ~1,600). The bundle `Artifacts/l2-final/l2-evidence.tar.gz` exists and was
  not opened by this doc pass.
- **GCP spend ~$17 of ~$300.** No billing export was read.
- **Deploy answers** (US East · "Tarsiege Playtest" · invite-only · commit `ScreenshotTool.cs`
  as-is). `Tools/infra/live.env` did not exist as of 2026-08-17 — only `live.env.example`.
- **The two-VM rehearsal's outcome.** In flight; status unknown (§6.3).
- **Identity lane test count (336) and the ADR-0011 draft's content.** Read from session memory, not
  from the lane worktree.
- **`SimulationHostBootstrap.cs:1602`** as the exact line where `OfflineBotDirector` destroys
  `NetworkPlayerOwnership` — line number is from the pressure-test doc, not re-checked.

---

*Written author-only: no Unity, no editor lease, no builds, no test runs, no commits. Every claim is
from committed source, from a commit body, from a `docs/proposed/` file, or is explicitly flagged
above as session-reported. Base commit `cf9fae3a`.*
