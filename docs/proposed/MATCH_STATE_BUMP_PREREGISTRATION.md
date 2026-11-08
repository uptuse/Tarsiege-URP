# Match-state replication — bump preregistration

**Status: PROPOSAL. Not an opened bump, not an integrated phase.** Written 2026-08-17 against
`aa34e57a` on `claude/hud-playtest-fixes`. Authority: none. Loses to `MULTIPLAYER_DESIGN.md`,
`docs/adr/`, and `POSTURE.md` on every point.

**Audience: the session that executes this.** It is written so that session needs no other context
than the repo itself.

---

## 0. The defect, stated once

A client connected to a dedicated server **cannot play CTF**. It can fly, ski, shoot and be shot.
It cannot see the score, the clock, the match stage, the flag, a capture, a kill, or another
player's name.

Verified at `aa34e57a`, not inferred:

| Claim | Evidence |
|---|---|
| The complete wire surface is 8 messages, none carrying match state | `Tools/boundary/a2/protocol-messages.tsv` |
| Exactly one `NetworkVariable` exists in the tree, a clock epoch | `Networking/Players/NetworkPlayerOwnership.cs:180` |
| `MatchCore` / `MatchDirector` / `CarryableFlag` / `FlagStand` exist only in `Tarsiege.Runtime`; `Assets/Scripts/Networking` references them in comments only | grep |
| The flag never moves on a client | `Runtime/Match/CarryableFlag.cs:86` returns early unless `MatchAuthority.IsAuthority`, so `State` is never anything but `AtStand` |
| The kill feed is empty on a client | wave 2 gated `Health.ApplyDamage` on `IsFiringAuthority`; wave 3's `AnnounceReplicatedTransition` deliberately does not raise the `GameEvents` statics (`Runtime/Core/Health.cs:641`), and `RaiseObjectDestroyed` is the feed's publisher |
| Every other player is nameless | `Health.displayName` is a plain local field with no carrier |
| Clients sit at `Briefing` forever | recorded independently at `docs/MULTIPLAYER_STATE_HANDOFF.md` §6.2 item 4 |

`docs/proposed/V14_BUMP_PREREGISTRATION.md` §7 already checked this and deferred it:
*"Chat, voice, spectator, scoreboard, CTF flag state, kill feed. Checked: none is a scheduled
atom… If the community playtest surfaces one of these, it is added here before the bump opens —
not after."*

**This document is that addition.** Every individual deferral in that list is defensible. The sum
of them is a playtest in which nobody can score.

### 0.1 There is no zero-protocol path — do not go looking for one

A2-007 sweeps `Assets/Scripts/Networking` for `[Rpc]` methods **and** `NetworkVariable<T>` fields
and demands a `protocol-messages.tsv` row for each; that file's own header states that adding a
message "is a §C8 schema change and needs a `SimulationProtocol.Version` bump plus a golden update."
Every shape that moves match state to a client — RPC, NetworkVariable, extra baseline component —
is protocol surface. Budget for the bump ritual from the start.

### 0.2 What is already free

`HudScreen` **polls** `MatchDirector` rather than caching from events (`HudScreen.cs:1656`, and the
comment there says why). `CarryableFlag.Poll` already moves the transform to `Carrier` whenever
`State == Carried`, *before* the authority gate at line 86. `CarryableFlag` already exposes
`ApplyCarried` / `ApplyDropped` / `ApplyHome` as internal director-driven appliers.

**Consequence: feed a client's `MatchCore` and `CarryableFlag` the authoritative values and the
scoreboard, clock, objective text, stage banner and flag visuals light up with no UI work at all.**
The consumption side of this change is close to free. That is not luck — `MatchCore`'s class
comment anticipates exactly this adapter.

---

## 1. Owner decisions required before any code (blocking)

These cannot be decided in a lane.

| # | Question | Recommendation |
|---|---|---|
| **Q1** | **Does this ride v14, or is it its own bump?** `MULTIPLAYER_PLAN.md` says every Phase F protocol atom rides ONE bump and a second is "a process failure, not a schedule slip." v14 as preregistered is 7 atoms, 6 messages, two forced widenings and 11 unanswered questions — research-grade work. This is launch-grade and small. | **Its own bump, shipped first.** Match state is not a Phase F locomotion/vehicle/projectile atom; the one-bump rule exists to stop a single feature dribbling atoms across releases. **But do not reinterpret that rule silently** — amend `MULTIPLAYER_PLAN.md` with an explicit scope sentence in the same change, or the next session finds a contract contradiction and stops. Message ids 9–14 stay reserved for v14 regardless of which lands first (§3), so ordering carries no collision risk. |
| **Q2** | **Does the playtest wait?** | If it ships before this: tell invitees plainly it is a movement-and-gunplay test, not CTF. Skiing, jetpack, weapons and terrain all genuinely work and are most of what you want tested. Finding out live that captures do nothing is the expensive version. |
| **Q3** | Player names are unauthenticated until Steam identity lands (ADR-0011 is a draft). Anyone can claim any name. Acceptable for an invite-only playtest? | **Yes, with the limitation recorded in the DoD row.** The alternative is blocking the kill feed on identity. Names are cosmetic, never used for authority, never used as a key. |
| **Q4** | Kill feed via a dedicated reliable RPC (this plan) or routed through the existing §C5 `CommittedEventLog` layer-3 machinery? | **Dedicated RPC for v1.** The committed-event path is the architecturally purer home and a materially larger reach; the log exists in `Tarsiege.Simulation` with no transport at all today. Record the deferral rather than omitting it. |
| **Q5** | Does the client derive the match clock from server time (this plan, §2.3) or receive a ticking value? | **Derive.** A ticking clock in the snapshot turns a ~200 byte/match stream into ~42 kB/s at 64 players. This is the single decision that determines whether the feature is free or expensive. |

---

## 2. Design

### 2.1 Shape: one server-spawned singleton, not a per-player field

Match state is one fact shared by everyone. Every existing `[Rpc]` lives on
`NetworkPlayerOwnership`, which is per-player — putting match state there sends 64 copies of one
fact.

**Add `Assets/Resources/Prefabs/Net/Net_MatchState.prefab`, stable id 7019**, a server-spawned
`NetworkObject` carrying one `NetworkBehaviour`. Server spawns it once when the session becomes
authoritative; despawns on teardown.

Rationale, in the repo's own terms: "the row IS the mechanism"
(`Tools/boundary/a2/network-prefabs.tsv`). A scene-authored `NetworkObject` was correctly refused
elsewhere in this project as "a second lifecycle wearing the first one's costume" — do not
reintroduce one here. A server-spawned prefab reuses the lifecycle that already works.

**Late join is free.** NGO synchronizes a `NetworkVariable`'s current value to a client at spawn.
No catch-up message, no request/response, no `LateJoinAdmission` interaction.

### 2.2 The four atoms

| # | Atom | Carrier | New messages |
|---|---|---|---|
| **H1** | Match state — score, clock epoch, state machine, power, flag carry states | `NetworkVariable<MatchStateSnapshot>` on `Net_MatchState` | 15 |
| **H2** | Flag position on clients | **none** — rides H1's carrier id + dropped position | 0 |
| **H3** | Player display names | `NetworkVariable<FixedString32Bytes>` on `NetworkPlayerOwnership` + a client→server submit RPC | 17, 18 |
| **H4** | Kill feed and capture announcements | reliable broadcast RPC on `Net_MatchState` | 16 |

### 2.3 `MatchStateSnapshot` — the struct

`INetworkSerializable`, in `Assets/Scripts/Simulation/` (it is protocol surface, so it lives under
the frozen-surface rules and gets `[SimField]` treatment like its peers).

```
byte    State                  // MatchState
byte    Outcome                // MatchOutcome
byte    Flags                  // bit0 AlphaPowered, bit1 BetaPowered, bits 2-7 undefined & rejected
double  MatchStartServerTime   // NGO server time; client derives Elapsed
double  MatchEndServerTime     // -1 while running; freezes the clock without a stream
byte    CapTarget              // MatchRules, immutable per match, cheap to carry
ushort  TimeLimitSeconds       // 0 = no limit
  per team (Alpha, Beta):
byte    Captures
byte    GeneratorsDestroyed
byte    TurretsDestroyed
ushort  Deaths
ushort  PenaltyDeciseconds
  per flag (Alpha, Beta):
byte    CarryState             // FlagCarryState
ulong   CarrierEntityId        // 0 when not carried
int×3   DroppedPositionMm      // integer millimetres, matching every other position on this wire
```

≈ 66 bytes. Declared max **192** (66 + the 48-byte framing allowance the other rows use, plus
headroom — row 5's note records why an over-tight declared max had to be corrected once already).

**The clock is an epoch, not a value.** `Elapsed = ServerTime.Time − MatchStartServerTime`,
clamped, frozen at `MatchEndServerTime` when set. Precedent already in the tree:
`NetworkPlayerOwnership._scenarioStartServerTime` (message 3) does exactly this. The snapshot then
changes only on real events — a handful of sends per match instead of 10/s.

**Carried flags cost zero bytes of streaming.** The client binds the flag transform to the carrier's
avatar by `CarrierEntityId`; the existing `CarryableFlag.Poll` transform-follow then moves it on the
interpolated remote every frame. A dropped flag's position is written once, at the drop.

### 2.4 The client apply path — the part most likely to be got wrong

**Follow the wave-3 `Health` precedent exactly. It is documented at `Runtime/Core/Health.cs:641`
and in `docs/MULTIPLAYER_STATE_HANDOFF.md` §2.2. Read both before writing a line.**

1. **`MatchCore.RestoreReplicatedState(in MatchStateSnapshot)` — silent.** It raises nothing. It
   must **not** route through the `Notify*` methods: those contain rules. `NotifyCaptured` checks
   the cap target and can **end the match** (`MatchCore.cs:325`). A client must never *decide* the
   match ended; it must be *told*. Restores are rewinds and a rewind that announces is the exact
   bug the C5 health tests forbid.
2. **`MatchCore.AnnounceReplicatedTransition(in MatchStateSnapshot previous)` — separate, called by
   the one caller that knows the state is an arrival**, after a fully successful apply and outside
   any try/catch rollback scope. Capture the "before" at the **top** of the apply, before anything
   mutates — a transition is a comparison and the before-side stops existing once the restore runs.
   Raises: capture announcements, flag taken/dropped/returned beats, match ended.
3. **`MatchDirector.ApplyReplicatedState(...)`** — the ingest, gated on **`!MatchAuthority.IsAuthority`**,
   the mirror of the guard on every existing mutator.
4. **`CarryableFlag.ApplyReplicated(state, carrier, position)`** — reuses the existing internal
   `ApplyCarried` / `ApplyDropped` / `ApplyHome` appliers. Presentation only.

**The listen-host trap.** On a listen host the server *is* a client: `OnValueChanged` fires locally
and every announcement doubles. The `!IsAuthority` gate is what prevents it. **Pin it with a test
before anything else** — this project's precedent is the §C11 host-never-predicts guard being the
*first* test of its bundle.

### 2.5 Names (H3)

The connection payload is machine-locked at exactly 34 bytes by `docs/IDENTITY_BOUNDARY.md`, and
that file is parsed by its own test suite. **Do not touch it.** The client submits its name after
spawn instead: `SubmitDisplayNameRpc(FixedString32Bytes)` (SendTo.Server, Reliable, sent once),
server sanitizes and writes `NetworkVariable<FixedString32Bytes>` (server-write, everyone-read).

Sanitize server-side, never trust the client string: cap 24 glyphs, strip control and
bidi-override characters, collapse whitespace, reject empty → `"Player N"`, de-duplicate with a
numeric suffix. `HudScreen.cs:1127` already falls back to `"Something"` for an empty name, so the
degraded path exists.

### 2.6 Kill feed (H4)

Server emits on the same event the local feed uses (`GameEvents.RaiseObjectDestroyed`), broadcast
reliable to non-server peers. Payload: killer `EntityId`, victim `EntityId`, weapon type id (byte),
flags byte (suicide / teamkill / objective). Names resolve client-side from H3. Exactly-once holds
by construction: one authority, one reliable send, no local duplicate because clients no longer
raise the event themselves.

---

## 3. Message id allocation

Existing: 1, 2, 3, 5, 6, 7, 8. **v14 has claimed 9–14** in its own preregistration.

**This bump takes 15, 16, 17, 18** — leaving 9–14 reserved for v14 whichever lands first. Ids are
stable identities, not a sequence; a gap is not a defect. This removes every ordering hazard between
the two bumps.

| id | member | max bytes | delivery |
|---|---|---|---|
| 15 | `NetworkMatchState._matchState` | 192 | ReliableSequenced |
| 16 | `NetworkMatchState.KillFeedRpc` | 96 | Reliable |
| 17 | `NetworkPlayerOwnership._displayName` | 96 | ReliableSequenced |
| 18 | `NetworkPlayerOwnership.SubmitDisplayNameRpc` | 96 | Reliable |

`schema_fingerprint` is **derived, not chosen** — run
`Tools/check-simulation-boundary.sh --print-surface` and write what it reports.

---

## 4. Execution sequence

Each phase ends at a gate. Do not start the next phase red. Exact commands: **load the
`gate-runbook` skill** — do not improvise them, and never hand-write a batchmode incantation.

### Phase 0 — decisions and preregistration (no code)
- [ ] Owner answers Q1–Q5 (§1). **Q1 is blocking**: it decides whether this file becomes its own
      preregistration or a section appended to `V14_BUMP_PREREGISTRATION.md`.
- [ ] If Q1 = own bump: amend `MULTIPLAYER_PLAN.md`'s one-bump rule with an explicit scope
      sentence **in the same change**. A silent reinterpretation of a contract rule is the thing
      this repo stops for.
- [ ] Promote this file to a preregistration proper: fill in exact surface-line counts, byte costs
      and the pins that will move.

### Phase 1 — Runtime, no wire (fully testable, zero protocol surface)
- [ ] `MatchStateSnapshot` struct in `Assets/Scripts/Simulation/`.
      ⚠ **v13 is FROZEN — a new struct under `Simulation/` fails A2-006 immediately.** Either land
      this phase behind the version bump, or author it and expect A2 red until Phase 4. Decide
      which, and say so in the commit body; do not discover it mid-gate.
- [ ] `MatchCore.CaptureReplicatedState()` / `.RestoreReplicatedState()` / `.AnnounceReplicatedTransition()`.
- [ ] `MatchDirector.ApplyReplicatedState()` gated on `!IsAuthority`.
- [ ] `CarryableFlag.ApplyReplicated()`.
- [ ] Tests: `MatchStateReplicationTests` (EditMode) — round-trip identity, a repeated snapshot
      announces nothing, restore is silent, transitions fire on crossings only, **a listen host
      applies nothing**, cap-target arrival does not re-run the win rule.
- **Gate:** EditMode + reddiff `SAME`/`IMPROVED`, Roslyn ratchet, A2 (expect the A2-006 red above).

### Phase 2 — the networked half
- [ ] `Assets/Scripts/Networking/World/NetworkMatchState.cs` — the name `MatchCore`'s own class
      comment predicts.
- [ ] `NetworkVariable<MatchStateSnapshot>` + `OnValueChanged` → `MatchDirector.ApplyReplicatedState`.
- [ ] Server-side publish: on every `MatchCore` mutation, not on a timer.
- [ ] `KillFeedRpc`; `_displayName` + `SubmitDisplayNameRpc` on `NetworkPlayerOwnership`.
- [ ] Spawn/despawn `Net_MatchState` from the session-authority install site
      (`NetworkSessionBridge.OnSessionStateChanged` — **not** the UI menu path; that mistake already
      cost this project a defect, handoff §3.2).
- **Gate:** compile settle + console clean; EditMode/PlayMode + reddiff.

### Phase 3 — content and forge
- [ ] Emit `Net_MatchState.prefab` **from `PrefabForge`, chained inside `PrefabForge.Run`** — never
      `Pipeline.cs`, or the next re-forge silently eats it and reports OK.
- [ ] Row 7019 in `network-prefabs.tsv` (`Server` / `ServerOnly` / `StateSnapshots` / `MatchScoped` /
      `Public` / `ServerSpawned` / `Always`), with a real note.
- [ ] `feature-dod.tsv` rows via `python3 Tools/content/id_alloc.py` — **append-only, never renumber**.
      Record the name-impersonation limitation (Q3) and the committed-event deferral (Q4) here.
- [ ] `bandwidth-budget.tsv` rows for 7019 and the two new streams, `not-allocated` / `not-measured`.
- [ ] `reason-codes.tsv` / `trace-events.tsv` for any new named degradation
      (`match_state_apply_failed` at minimum — §C13 wants every degradation named).
- [ ] `Tools/forge.sh ForgePrefabs ForgeNetworkPrefabContent --force` — `--force` is not optional:
      dirty-tracking keys off declared input globs and will silently skip, reporting OK.
- [ ] **Grep the emitted asset, not the log:** `NetworkObject` present on 7019,
      `DefaultNetworkPrefabs` entry count 18 → 19, revision table row count.
- **Gate:** tsv_lint, registry, feature-dod, sync doctor, smoke, scene-durability.

### Phase 4 — the bump transaction (owner's hand only)
- [ ] `SimulationProtocol.Version` 13 → 14 at `Assets/Scripts/Simulation/SimulationPrimitives.cs:219`.
- [ ] Four rows in `protocol-messages.tsv` with fingerprints from `--print-surface`.
- [ ] Golden vectors: `EmitProtocolGoldenVectors`. ⚠ Its declared input globs list six specific
      files — **add the new struct to the glob list or the step silently skips**. This exact trap
      has already fired once in this repo.
- [ ] Author `Tools/session/apply-v14-match-state.sh`, modelled line-for-line on
      `Tools/session/apply-v13-launch.sh`: the **freshness pin** re-derives HEAD, the v13 surface
      fingerprint, the protocol version, the frozen golden digest, the last row of both histories,
      and a sha-256 on every file it touches — and exits `2 "void"` **without writing** if any moved.
      A script without the pin launders an unreviewed tree through a reviewed-looking wrapper and is
      worse than none.
- [ ] **The owner runs it. That run is the blessing.** Never edit `golden/**`,
      `protocol-history.tsv` or any `*-baseline.tsv` directly — a hook blocks it, and arguing with
      the hook means you are wrong.
- **Gate:** A2 all nine rules 0 findings **at v14**; full EditMode + PlayMode + reddiff; smoke.

### Phase 5 — the only evidence that counts
- [ ] **Dedicated server + two native clients, different machines.** One client takes the flag; the
      other must see the flag leave the stand, see the carrier holding it, see the score increment
      on capture, and see a kill feed line with a real name.
- [ ] **Host mode is never evidence.** A listen host cannot distinguish "replicated correctly" from
      "read the local object" — it is the one topology in which this entire feature passes while
      being completely broken.
- [ ] Re-run the c64 ladder under the play-level predicates (owed independently — handoff §5.2) and
      confirm the new streams did not move `command_acceptance`.
- [ ] Repackage dist zips (`Tools/release/package-clients.sh`); the current bundle is stale.

---

## 5. Deliberately NOT in this bump

Each is real; naming it makes the omission a decision.

- **Chat and voice.** Chat is a genuine gap and a separate atom. Voice is a different problem class.
- **Spectator mode.** Needs a camera authority model that does not exist.
- **Reconnect-and-rejoin UX.** The sim has reconnect handling; a client-side rejoin flow was not
  found in this review and is not scoped here. **Verify before assuming either way.**
- **Kick / vote / report.** The Track-2 identity lane carries ban machinery — as a proposal.
- **Routing the kill feed through `CommittedEventLog`** (Q4). Named, deferred, not omitted.
- **Turret / generator / sensor state** — that is v14 atom D, not this.
- **Any threshold retune.** `MaxHeldRepeatTicks`, `FutureTicks`, `MaxBytesPerSecond`, the overrun
  ladder (ADR-0010). Forbidden by `POSTURE.md`; none is touched.
- **Bandwidth allocation.** New rows land `not-allocated` / `not-measured`. No figure in §2.3 is a
  measurement.

---

## 6. Risk register

| Risk | Consequence | Mitigation |
|---|---|---|
| Announcements double on a listen host | every capture and kill appears twice for the person hosting | `!IsAuthority` gate, pinned by the bundle's **first** test |
| A capture arrives and the client re-runs the win rule | a client ends its own match early and desyncs the whole HUD | `RestoreReplicatedState` never routes through `Notify*` |
| `Died`/capture raised on a rejected-baseline rollback | phantom kills, undone a line later | announce outside the rollback scope; capture "before" at the top of apply |
| Clock drift between peers | scores and timers disagree | derive from NGO server time, never a locally ticked value |
| Golden emitter skips the new struct | protocol bump ships with stale goldens and green gates | add it to the declared input globs; `--force` |
| v14 and this bump collide on message ids | a permanent identity clash | 15–18 here, 9–14 reserved there (§3) |
| Name impersonation | a player poses as another in the kill feed | accepted for invite-only playtest (Q3); recorded in the DoD row; closed by ADR-0011 identity |

---

## 7. Effort, honestly

Phases 1–3 are two to three focused sessions; the code is small and the consumption side is nearly
free (§0.2). Phase 4 is a bounded ritual whose length is set by review, not typing. Phase 5 needs
two machines and an hour.

**The long pole is Q1**, and it is a decision, not work.

---

*Not a schedule. Not a contract. A proposal — it becomes real when the owner answers §1 and a bump
is opened.*
