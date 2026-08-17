# Protocol v14 — predicted projectiles, vehicle control, and the laser spot. PREREGISTRATION.

Status: **proposed transaction, not applied. Not authored, not staged, not blessed.** This file is
written before the deny-listed half of the change exists, so the claims below can be checked against
what actually landed rather than narrated afterwards. Nothing in `docs/proposed/` is compiled or
shipped, and a proposal is not an integrated phase.

Author: Track 2 identity lane (`fable/track2-identity`) · Base commit `b1ddc0a9`
Predecessor: **v13, frozen** — history row 13, surface fingerprint `26a657a1d2156a84`,
golden `053eee324b3d3ad4e60b19d9e7c029d8f008021528fbee18573084ed3e5452bf`,
E1 registry-history row 13 `d362ef83e641d6c5`.

Transaction: an apply script that **does not yet exist**. When it is written it must carry the
freshness pin (`Tools/session/apply-v13-launch.sh` is the reference shape) and the **user runs it**.
Running it is the blessing. No agent may perform it.

> **Scope note, stated first because it is the most likely misreading.** This document enumerates
> and argues the atoms. It does not implement them, and it does not decide them. Two of the three
> sections below end in an open question the owner has to answer before anything is authored — §3's
> vehicle encoding choice and §4's spot-visibility policy. Preregistering the *question* is the
> point: v13's postmortem lesson was that the expensive discoveries were made after the bump.

---

## 0. Why these three, and why they are one bump

v13 is frozen. Every new const, enum member or struct field under `Assets/Scripts/Simulation/`
fails A2-006 on sight, so the cost of touching the protocol is a full ritual: preregistration,
adversarial review, a staged self-refusing apply script, and a user keystroke. That cost is why a
bump should carry everything that is ready and nothing that is not.

These three are one bump because they share a single property: **each is a feature that already
exists in the tree, runs correctly on the server, and is invisible or unreachable across a wire.**
That is the same defect class v13 closed for packs, grenades, mines and interaction — and the same
class the launch postmortem recorded as "nobody saw anyone shoot".

| Atom | The code that exists | What is missing | Cost |
|---|---|---|---|
| 1 — D-5 predicted projectiles | `PredictedArtifactRegistry`, `EntityLifecycleService`, `PooledEntityLifecycleBackend`, `ProjectileEventIdentity` | three messages (9, 10, 11); no replication producer or consumer exists at all | 3 message rows + types |
| 2 — vehicle control bits | `FlyerMotor`, `VehicleSeat`, `FlareDispenser` | `PlayerCommand` cannot express lift, boost or bomb-drop | **open question, §3** |
| 3 — targeting-laser spot | `BeamWeaponDef.BeamTickOutcome.PaintedSurface`, `WeaponController.BeamPaintPoint` | the spot is `SimFieldClass.Presentation` and has no wire representation | 1 atom, ~6 bytes |

Atom 1 is the largest and is the only one whose slot is already reserved: history row 11 (D-6)
states in terms — *"This transaction unlocks message ID 9 for D-5/F2-B."*

---

## 1. Message id budget, checked rather than assumed

Read from `Tools/boundary/a2/protocol-messages.tsv` at `b1ddc0a9`:

| id | member | state |
|---|---|---|
| 1 | `SubmitInputRpc` | live |
| 2 | `HitConfirmedRpc` | live |
| 3 | `_scenarioStartServerTime` | live |
| 4 | *(retired at v11 — `_replicatedHealth`)* | **must not be reused** |
| 5 | `OwnerCorrectionRpc` | live (D-3a mechanism; no live caller) |
| 6 | `BaselineFullRpc` | live |
| 7 | `StateDeltaRpc` | live |
| 8 | `BaselineControlRpc` | live |
| **9, 10, 11** | — | **free, and claimed by this proposal for D-5** |

Id 4 stays retired. A retired id whose meaning is reused is the one wire mistake that produces a
*plausible* misparse rather than a rejection, and the tree already carries the scar tissue for that
class in `BaselineMessageWireTests`.

---

## 2. Atom 1 — D-5 predicted projectiles: three channels, three ids

`docs/MULTIPLAYER_D5_SCOPE_RESULT.md` is the census and its verdict is unambiguous: *"D-5 is not
landed. Its generic C4 substrate is substantially present and tested, but no production projectile
uses the predicted-artifact path and no projectile replication channel exists."* Seven wiring gaps
are enumerated there. **Only gap 1 is a protocol atom**; the other six are ordinary code and must
not be smuggled into the bump's surface count.

The execution map (§D-5) fixes the channel decomposition, and it is three because §C11 requires
different delivery guarantees for different facts:

### Message 9 — `ProjectileSpawnRpc` · Reliable

Deterministic spawn-once. Carries the `ProjectileSpawnRecord` the scope result names as absent:
content id, origin tick, origin, velocity, and an optional prediction id.

**Reliable, and this is the load-bearing choice.** A spawn is not replaceable state — it is the
event that creates an entity. A dropped spawn leaves a client with an authoritative projectile it
never learned about and, worse, a *predicted* artifact with nothing to merge into, which then dies
by merge-timeout and produces a visible cancel for a shot the server accepted.

**Why the prediction id rides on the spawn rather than being derived.** `ProjectileEventIdentity`
already derives both `EntityId` and `PredictionId` from shooter, action sequence and pellet index,
so a client *could* recompute it. It must still be on the wire, because a client that recomputes a
prediction id is asserting agreement about shooter/sequence/pellet with the server — and the whole
point of a correction channel is that such agreement is exactly what fails. Deriving it would make
the merge silently wrong precisely when it matters.

### Message 10 — `ProjectileCorrectionRpc` · Unreliable

Sparse correction state. The execution map's budget section refutes per-tick projectile state at
200 concurrent, so this is *sparse* by construction, not by tuning.

**Unreliable, for the §C16 replaceable-state reason**: a dropped correction is superseded by the
next one, and a projectile whose correction is a tick late is a projectile a few centimetres off,
which the merge tolerance already covers. Making it reliable would put head-of-line blocking in
front of the one channel whose whole purpose is to be cheap.

### Message 11 — `ProjectileImpactRpc` · Reliable

The committed effect. §C5 layer 3: it must arrive **exactly once**, because it is what applies
damage, plays the impact and — critically — is what `PredictedDeath_NeverDestroysANetworkObject`
distinguishes from a predicted death. Predicted death is a state flag; despawn is a committed
effect owned by the server.

### What this atom must NOT carry

- **No `Destroy` on a network object from a predicted path.** Not a wire concern, but it is the
  D-5 done-condition most likely to be quietly violated while wiring the consumer.
- **No merge tolerance consts on `SimulationConfig`.** Merge timeout is already
  `PredictedArtifactRegistryConfig.TimeoutTicks` and tolerances belong in constructor arguments,
  where re-tuning costs zero atoms. This is the D-2 lesson (`MissingCommandResolver`), and it is
  the single easiest way to accidentally double this bump's surface.
- **No new `SimDiagnosticCode` members.** `PredictedArtifactMergeTimeout` and
  `PredictedArtifactCancelled` are **already planted** in `SimulationDiagnosticCodes.cs` and
  unemitted. D-5 flips them planted→emitted, which costs nothing. Gap 5 of the scope result —
  `Cancel(PredictionId)` not accepting a `SimDiagnosticCode` — is a signature change in
  `Assets/Scripts/SimulationUnity/`, so **check whether it is inside the A2 surface before
  assuming it is free.**

### Bandwidth, which must be measured and not derived

The execution map's done-condition is explicit and this proposal does not soften it: *"≥200
concurrent projectiles sustained with bandwidth **measured from a wire capture**, never derived
(the plan's budget section refutes arithmetic explicitly)."* A `max_size_bytes` figure computed
from struct arithmetic satisfies A2-007 and answers a different question. Both are required.

---

## 3. Atom 2 — vehicle control bits · **OPEN QUESTION, owner's call**

### The gap

`FlyerMotor` takes `liftInput` (+1 up / −1 down), `boostHeld`, and look input. `VehicleSeat` fires
seat weapons and drops bombs on a separate key. Every one of these is bound to a local
`PlayerInputRelay` pulse — **precisely the shape v13 found for packs, grenades, mines and
interaction, and precisely the shape that works in the editor and does nothing on a dedicated
server.** In host mode the client and the authority are the same process, which is why this has
never shown up in a sandbox session.

### The constraint that makes this hard

v13 set `CommandButton.DefinedMask = 127` and **deliberately left bit 7 undefined** so that
`ValidateFields`' reject-not-mask branch stays reachable and the codec fuzz gate stays
non-vacuous. That reasoning is recorded in history row 13 and is still correct.

So there is **exactly one spare bit**, and vehicles need more than one signal: lift up, lift down,
boost, bomb-drop. One bit cannot carry four, and spending the last bit would also retire a live
gate branch.

### Three encodings, with their real costs

**Option A — contextual reuse. Zero bytes, zero new fields.**
While the avatar is seated, the server reinterprets existing bits: `Jet`→lift up, `Ski`→lift down,
`Pack`→boost, `Grenade`→bomb. The server already knows authoritatively whether an avatar is seated,
so no mode bit is needed and no byte moves.

*Real cost, stated plainly:* the command stops being self-describing. A wire trace no longer says
what a player did without joining against avatar state, which directly degrades `Tools/wire/
attribute.py` and every post-hoc attribution question §C14 asks. It also creates a one-tick
ambiguity window at the seat boundary — the tick a player enters or exits, an in-flight redundant
command from §C2's previous-3 slots is reinterpreted under the new mode. That window is real and
the mitigation (interpret each command under the seat state at *its stamped tick*, not at apply
time) is more subtle than the alternative encodings.

**Option B — a new `VehicleButtons` byte on `PlayerCommand`. +4 bytes per packet.**
`PlayerCommandCodec.ByteSize` 14 → 15, `PlayerCommandPacketCodec.ByteSize` 61 → 65 (four slots).
Self-describing, no ambiguity window, one new enum and one new field. Costs real bandwidth on the
one message every client sends every tick — the exact budget v13 was pleased to leave at zero.

**Option C — the spare bit plus the `WeaponSlot` high nibble. Zero bytes, but dishonest.**
`MaxWeaponSlot = 8` leaves four unused bits in an existing byte. It fits, and it makes `WeaponSlot`
mean two things, which is how a field acquires a second meaning nobody documents.

### Recommendation

**Option B**, and the reasoning is that this project has been burned twice by the cheap encoding.
Four bytes per command packet at 60 Hz × 64 players is ~15 KB/s across the whole server, against a
steady state D-2 measured at 3660 B/s per client. That is affordable. What is not affordable is
another class of defect that only appears on a dedicated server and is invisible in a wire trace —
which is what Option A's non-self-describing commands would produce, and it is the same reasoning
that made D-1 reject a length field a hostile client could inflate.

**This is the owner's decision, not the lane's.** It changes the per-tick client message, which is
the most conservative surface in the protocol.

### Prerequisite that is not a protocol atom

Memory and the launch-track record both note that `ForgeVehicles` never calls `AddNetworkComponents`,
so `Vehicle_R35`/`Sparrow` prefabs lack a `NetworkObject`. **Verify this is still true at the base
commit before authoring.** If it is, it is a forge fix and must land *before* the bump — a protocol
channel for vehicles nobody can spawn is untestable, and an untestable atom is exactly what a
preregistration is supposed to catch.

---

## 4. Atom 3 — the targeting-laser spot

### The gap, read from the source

`BeamWeaponDef` is server-only by construction — its own header says *"Only the server registers
`AvatarGameplaySystem`, so `WeaponController.StepWeaponsAndActions` — and therefore everything in
this file — runs on the server alone."* It produces `BeamTickOutcome.PaintedSurface`, documented as
*"A targeting laser landed on solid geometry this tick (the SpotSystem signal)."*

`WeaponController` then stores the result under a header that states the problem exactly:

```csharp
// spot layer — never authoritative, never replicated. Same class as _beamLine.
[SimField(SimFieldClass.Presentation)] bool _beamPainting;
[SimField(SimFieldClass.Presentation)] Vector3 _beamPaintPoint;
```

So the designation is computed on the server, classified as presentation, and has no wire
representation. A targeting laser whose spot no teammate can see is a weapon with no effect — the
same "server-only presentation" finding that made explosions invisible and weapon fire silent
before the launch wave.

### The atom

One replicated spot per painter: the designated world point, plus enough to know whose it is and
whether it is current.

Sketch, deliberately not a design:

- quantized spot position (the tree's precedent is v13's aim pitch — reuse an existing quantization
  convention rather than introducing a second one);
- the painting avatar's entity id, which the receiver needs for team filtering;
- validity — a spot must expire. A latched spot is the failure `WeaponController` already guards
  against internally (*"a designation left latched here would have SpotSystem refresh a spot
  forever"*), and the wire form must not reintroduce it.

**Carried on the existing avatar state channel, not a new message.** A spot is replaceable state
that changes while a beam is held, which is `StateDeltaRpc`'s exact job (message 7, Unreliable). A
new reliable message for a value that is superseded 60 times a second would be the wrong shape, and
it would spend a message id this bump has better uses for.

### The open question: who sees a spot?

This is a **design decision with an anti-cheat consequence**, and it belongs to the owner and
ADR-0009's community-server posture, not to this lane:

- **Team-only** is the Tribes-lineage answer and the likely intent.
- But relevancy is the §C9/ADR-0009 surface. A spot delivered to a client that would not otherwise
  have the target in relevancy hands that client positional information about an enemy — which is
  *the intended effect of spotting* and simultaneously the wallhack exposure ADR-0005/0009 exists
  to bound.

The atom's shape does not change with the answer. Its relevancy rule does. **Do not author this
atom before that question is answered**, because the relevancy rule is not something a later change
can retrofit without touching the same frozen surface again.

---

## 5. What this bump deliberately does NOT carry

Named here so that a later reader can tell "deferred" from "forgotten" — the discipline history
rows 8, 9 and 10 all follow.

- **Identity / connection-approval fields — deferred, and NOT free. Corrected finding, §5.1.**
- **The slot id on the wire.** §11 of the identity boundary places it in the first server→client
  message, which §C16 already requires to precede any delta. That is a payload question inside an
  existing message, and it is D-6's channel, not a new atom.
- **D-9 / D-8 remainders**, ladder tuning (constructor args, off the frozen surface), and anything
  in `docs/proposed/**` that has not been through review.
- **Bit 7 of `CommandButton`.** Left undefined on purpose. If Option A is chosen in §3 it stays
  undefined; if Option B is chosen it also stays undefined. It is not spare capacity — it is a live
  test branch.

### 5.1 Carrying a token to the server is a protocol transaction. Corrected here on purpose.

An earlier draft of this section asserted that the identity work needs no protocol atom, because a
token could ride in the existing NGO connection payload. **That is wrong, and the correction is
worth more than the original claim**, because it is the kind of thing that would otherwise have been
discovered while authoring.

Read at `b1ddc0a9`:

```csharp
// Assets/Scripts/Networking/Bootstrap/ConnectionApprovalGate.cs
public const int VersionOffset = 0;
public const int HashOffset    = 2;
public const int PayloadBytes  = HashOffset + 32;   // 34
...
if (payload == null || payload.Length != PayloadBytes)   // EXACT, not minimum
```

and the golden that freezes it:

```
approval-version-content-sentinel  ConnectionApprovalPayload  3412...20
  "Proves exact 34-byte layout and little-endian word order."
```

The length check is **exact equality**, and a deny-listed golden pins the layout. So a client that
appends a token to its connection payload is rejected as `approval_payload_malformed` by every
current server — which is the *correct* behaviour and exactly why it cannot be slipped in.

Three consequences, all of which belong to whoever authors the identity integration:

1. **It is a version bump, and v12 is the precedent.** History row 12 records a bump whose "A2
   surface changes only `SimulationProtocol.Version` 11→12" — no message id, no bandwidth row. The
   handshake layout is a compatibility surface even though it is not a Tarsiege message. An
   identity payload is the same shape of transaction.
2. **It moves a deny-listed golden.** `Tools/boundary/a2/golden/**` is deny-listed, so this needs
   the staged, freshness-pinned, self-refusing apply script and a user keystroke. It cannot be done
   as part of ordinary work.
3. **The layout must be decided before it is frozen, because a token is variable-length.** The
   34-byte payload is fixed-size, and a token is not (`MAX_TOKEN_BYTES = 1024`, and an Ed25519
   token with a key id runs ~300–400 bytes). Whoever authors it must choose between an exact
   fixed-size payload with a bounded token field and a length-prefixed one — and D-1's ruling on
   `PlayerCommandPacket` is directly on point: it chose **fixed slots with required zero-fill so
   there is no length field a hostile client can inflate**, and so that a partially-occupied packet
   has exactly one canonical encoding. That reasoning applies with more force here, since the
   approval payload is the *first* bytes an unauthenticated peer sends.

**Not proposed for v14.** It is a fourth atom, it has an unanswered layout question, and bundling it
would put an unauthenticated-peer wire format into a bump whose other three atoms are ready. It is
recorded here so the next preregistration starts from the finding rather than rediscovering it.

---

## 6. Preconditions before a line of this is authored

1. **v13 frozen and green.** A2 nine-zero, EditMode/PlayMode reddiff `SAME` or `IMPROVED`, smoke
   passing, at the base commit the apply script will pin.
2. **§3 answered** — the vehicle encoding is the owner's choice, and it changes the per-tick client
   message.
3. **§4 answered** — spot visibility and its relevancy rule.
4. **The `ForgeVehicles` `NetworkObject` gap verified and fixed** if still present (§3).
5. **Adversarial review by a frontier-tier reviewer.** `CLAUDE.md` requires it for wire format and
   protocol enums, and all three atoms are both.
6. **A staged, self-refusing apply script with a freshness pin**, re-baked to `HEAD` on every
   commit while it is pending — and a commit freeze while it is pending, per the v13 procedure.

## 7. How this document will be checked against what landed

The v13 row's shape is the standard, and it is the reason this file exists before the change: on
landing, the history row must enumerate **lines added, changed in place, and removed**, and each
number must be reconcilable against §§2–4 above. Specifically —

- Message ids 9, 10, 11 appear, id 4 stays retired, and no live id is reused.
- Every `max_size_bytes` covers its payload **plus the 48-byte `rpc_framing_allowance_bytes`** and
  fits under the 1200-byte ceiling. (v10's row records that a pre-declared 128 could not hold
  85 + 48 = 133 — arithmetic corrected *before* landing, which is the standard.)
- Goldens move only where a codec's bytes actually moved, and every moved vector is emitted by the
  codec via `Pipeline.EmitProtocolGoldenVectors` and then **decoded independently** — never
  transcribed, never round-tripped only through the codec that wrote it.
- The E1 declarative registry reproduces every changed row independently.
- If Option A is chosen in §3, `PlayerCommandCodec.ByteSize` stays 14 and the row says so
  explicitly. If Option B, it is 15 / 65 and the row states the measured per-client cost.
- ⚠ `Tools/forge-graph.tsv` line 39: `EmitProtocolGoldenVectors`' input globs already omit
  `PlayerCommand.cs` and `OwnerCorrection.cs` (recorded as owed in history row 10). A D-5 codec
  change that does not touch `ProtocolGoldenVectors.cs` will **silently skip the step and report a
  false pass.** Fix the globs in the same change, or the golden evidence for this bump is worthless.

---

*Written by the Track 2 lane, which does not own the protocol and cannot bless this. It is a
proposal for the integration owner: an enumeration of what a v14 would have to contain, two
questions that must be answered before it is authored, and one gate defect that would otherwise
make its evidence a false pass.*
