# Protocol v13 — the minimal launch bump. PREREGISTRATION.

Status: **proposed transaction, not applied.** This file is written before the deny-listed half of
the change exists, so the claims below can be checked against what actually landed rather than
narrated afterwards. Nothing in `docs/proposed/` is compiled or shipped.

Author: launch-track lane · Base commit `aefbf537` · Predecessor: **v12, frozen**
(`docs/POSTURE.md`, promotion token `dd180cfd…00c9bd`).

Transaction: `Tools/session/apply-v13-launch.sh` — a staged, freshness-pinned apply script the
**user runs**. Running it is the blessing. The agent authored it and cannot perform it.

---

## 1. Why a bump at all, and why exactly two atoms

v12 is frozen. Every new const, enum member or struct field under `Assets/Scripts/Simulation/`
fails A2-006 on sight, so the cost of touching the protocol is a full ritual. That cost is the
reason this bump carries **two atoms and no more**: each one is a thing the game cannot ship
without, and everything adjacent is deferred to a post-launch bump (§6).

### Atom 1 — the action-pulse channel (launch-critical)

`PlayerCommand.Buttons` carried `Jet | Ski | Fire` and nothing else. Those three are the whole
vocabulary a client had for telling a server what it wants to do. The consequence, on a **dedicated
server**, is not a rough edge — it is four features that do not exist:

| Action | The code that performs it | Reachable over the wire before v13 |
|---|---|---|
| Toggle a pack — cloak, jammer, repair, satchel detonate | `PackController.ToggleActive` | **no** |
| Throw a grenade | `WeaponController.ThrowGrenade` | **no** |
| Drop a mine | `WeaponController.DropMine` | **no** |
| Use a station / seat / deployable | `InteractionProbe.TryInteract` | **no** |

Every one of them is bound only to a local device pulse (`PlayerInputRelay.PackActivated`,
`GrenadeThrown`, `MineDropped`, `Interacted` → `PlayerAvatar.OnPack/OnGrenade/OnMine/OnInteract`).
In an offline sandbox or a host-mode editor that looks like it works, because the client and the
authority are the same process. Against a dedicated server it is silent: the key does something on
the presenting client and the authoritative avatar never hears about it. This is the pack-sweep
action-pulse finding, and it is the single largest gameplay gap between "the sandbox is fun" and
"the dedicated server runs the game".

Four bits close it, and they cost **zero bytes**: `CommandButton` is a `byte` with five spare bits.

### Atom 2 — quantized aim pitch in the replicated avatar state

`AvatarBaselineFull` and `AvatarStateDelta` carry `HeadingDegrees` and nothing else about where a
player is looking, so a remote proxy's transform is `Euler(0, heading, 0)` — **every other player
aims at the horizon.** Two files in the tree already record the gap in their own headers rather
than working around it:

- `Assets/Scripts/Runtime/Presentation/ReplicatedBeamCue.cs` — "…(`HeadingDegrees`) alone, so a
  remote proxy's transform is `Euler(0, heading, 0)`".
- `Assets/Scripts/Runtime/Presentation/ReplicatedWeaponFireCue.cs` — "…(`HeadingDegrees`) only, and
  `PlayerMovementState` carries no pitch at all".

That is the beam/tracer pitch finding. A tracer from a player shooting up a hill leaves their
muzzle horizontally; a beam fired at a flag stand below points at the horizon. No amount of
presentation work fixes it, because the number is not on the wire.

**This transaction puts the field on the wire and stops.** Consumption — remote rigs, tracers,
beams, spectator cameras — is explicitly out of scope (§6) and belongs to the presentation wave the
orchestrator runs afterwards.

---

## 2. Every surface line this bump moves

Measured, not estimated: `Tools/check-simulation-boundary.sh --print-surface`, diffed.
**451 → 457 lines. SIX added, NINE changed in place, NONE removed.**

### Added (6)

```
enumv CommandButton.Pack=8
enumv CommandButton.Grenade=16
enumv CommandButton.Mine=32
enumv CommandButton.Interact=64
field AvatarBaselineFull[12] SimFieldClass.SimState short PitchUnits
field AvatarStateDelta[7]    SimFieldClass.SimState short PitchUnits
```

### Changed in place (9)

```
enumv CommandButton.DefinedMask            7 -> 127
const AvatarBaselineFullCodec.ByteSize   667 -> 669
const AvatarStateDeltaCodec.MaxByteSize  652 -> 654
const SimulationProtocol.Version           12 -> 13
field AvatarBaselineFull ComponentMask     [12] -> [13]      (index only)
field AvatarBaselineFull ComponentPayloads [13] -> [14]      (index only)
field AvatarStateDelta   ComponentMask      [7] -> [8]       (index only)
field AvatarStateDelta   PayloadLength      [8] -> [9]       (index only)
field AvatarStateDelta   ComponentPayloads  [9] -> [10]      (index only)
```

The five renumbered lines are the tail of the two structs the inserted field pushes down. Pitch is
placed **next to heading** rather than appended, because the trailing `ComponentPayloads` blob must
stay last in the codec and because the aim pair belongs together; the renumbering is the honest
price of that and is enumerated rather than hidden.

### Byte costs

| Shape | v12 | v13 | Δ | Why |
|---|---|---|---|---|
| `PlayerCommandCodec.ByteSize` | 14 | **14** | **0** | four action levels are bits of the existing `Buttons` byte |
| `PlayerCommandPacketCodec.ByteSize` | 61 | **61** | **0** | same |
| `AvatarBaselineFullCodec.ByteSize` | 667 | **669** | **+2** | `short PitchUnits` |
| `AvatarStateDeltaCodec.MaxByteSize` | 652 | **654** | **+2** | `short PitchUnits` |
| movement-only sparse delta | 114 | **116** | **+2** | same |
| declared RPC maxima (768 / 768 / 128) | — | **unchanged** | 0 | 669 + 48 framing = 717 < 768 |

**Atom 1 is free on the wire. Atom 2 costs two bytes per replicated avatar snapshot** — per full
baseline (rare: first relevance, config change, bounded recovery) and per state delta (the
relevance-tier rate, declared at 30 Hz per visible entity in `bandwidth-budget.tsv` and **not
measured**). At that declared tier, two bytes is 60 B/s per visible entity per observer before
framing. No bandwidth allocation is claimed here; the budget rows stay `not-allocated` /
`not-measured`, and this bump does not touch them.

`short` rather than a second `float`: it halves the cost and, more importantly, re-uses
`PlayerCommand.PitchDegreesPerUnit` (1/256°, exact in binary32) and `MaxPitchUnits` (±22784 = ±89°),
so the server writes the value it already validated through one quantizer instead of converting
through two conventions. Resolution is 0.0039° against a 178° band.

### `ConnectionData` / connection-approval implication

The NGO `ConnectionData` payload keeps its **exact 34-byte layout**: little-endian `ushort`
protocol version followed by the four `ContentHash256` lanes. Only the version **value** moves,
12 → 13. Consequences, stated so they are not discovered:

- **A v12 client cannot join a v13 server, and is refused at approval** with
  `ProtocolVersionMismatch` (`ConnectionApprovalGate.Decide`) rather than misparsing a packet. That
  is the designed behaviour, and it means **every player and every built server must be on the same
  side of this bump.** Any v12 Linux/macOS build in circulation is superseded.
- The `approval-version-content-sentinel` golden vector is a **layout** vector with a synthetic
  version field; it does not encode the live version and is byte-identical across this bump.
- `RuntimeCandidateAttestation`'s identity string is `v{Version}-{manifestHash}`, so it becomes
  `v13-…`. Its pin moves (§5).

---

## 3. What lands where

### Simulation (`Assets/Scripts/Simulation/`)
- `PlayerCommand.cs` — four `CommandButton` members, `DefinedMask` 7 → 127. **Bit 7 (128) stays
  undefined on purpose**: it keeps `ValidateFields`'s undefined-bit branch reachable, which is what
  the codec fuzz gate asserts against. A mask of 255 would make the branch dead and the gate vacuous.
  Undefined bits are still **rejected, never masked**.
- `SimCommandQueue.cs` — `SimPlayerCommand` gains `PackHeld / GrenadeHeld / MineHeld / InteractHeld`;
  the canonical constructor grows from 11 to 15 parameters (no overload is left behind, so no call
  site can silently default a new level); `Buttons` re-assembles all seven.
- `MissingCommandPolicy.cs` — both §C16 arms handle the new levels: the **hold** arm repeats them
  (pressed edge = 0 by arithmetic), the **zero** arm releases them (a release is not a press).
  Neither arm can manufacture an action.
- `AvatarBaselineState.cs` — `short PitchUnits` on both replicated shapes, a `baseline.pitch_range`
  validation on the same symmetric band the command uses, both codecs, and the sizes.
- `SimulationPrimitives.cs` — `SimulationProtocol.Version = 13`.

### Networking (`Assets/Scripts/Networking/`)
- `PlayerCommandIngress.ToSimCommand` — the fan-out reaches the four new levels. **No new
  validation lives here**: the only `Buttons` values that reach the adapter are those
  `PlayerCommand.ValidateFields` already admitted, so a per-bit check would be a second, drifting
  copy of a rule the codec enforces on the bytes. The new bits add **no unbounded field, no new
  allocation and no new rejection path** — no new DoS surface.
- `NetworkPlayerOwnership` —
  - **client**: an action-pulse latch. The device gives an *edge* and the wire takes a *level*, so
    a pulse sets a countdown of `ActionPulseHoldCommands = 2` and each built command consumes one
    tick of it. Two, not one, so losing the newest command does not lose the press; it still yields
    exactly one server-side press edge because the second command repeats a level the first
    asserted. The constant lives in the Networking assembly deliberately — the same literal under
    `Assets/Scripts/Simulation` would be a surface atom, so re-tuning the client's pulse width
    would cost a protocol version (the reasoning that already keeps `MaxHeldRepeatTicks` out, Q4).
    A synthetic/harness command carries no action levels.
  - **server**: writes `QuantizePitch(_avatar.PitchDegrees)` into every full baseline and delta,
    exactly where `heading` is written, and adds pitch to the delta's change test — pitch rides
    *outside* the component mask like heading, so a pitch-only change must set the mask or a player
    looking up while standing still would stay frozen for every remote peer.
  - **server**: `InteractionProbe` is now enabled on the authority as well as the owner. The
    Interact bit arrives as an intent with no target attached (§C15.7 — a peer names its intent,
    never its result), and the probe is what resolves "what is this player looking at" from the
    authoritative transform and camera rig. Left disabled, every networked Interact would resolve
    to nothing while looking correct in a host-mode editor. Cost: one spherecast per player per
    frame on the server.

### Runtime (`Assets/Scripts/Runtime/`)
- `PlayerAvatar.ApplyExternalActionEdges(pack, grenade, mine, interact)` — the one new seam, routing
  into the **same four private handlers the local input path uses**, so the in-vehicle guard and the
  null checks are shared rather than duplicated.
- `PlayerAvatarCommandApplier` — the **action-edge latch**: one previous `CommandButton` level per
  registered entity, index-parallel with the existing per-entity lists. `ButtonEdges.Pressed`
  derives `current & ~previous`; only press edges are dispatched, and four counters
  (`PackEdgeCount`, `GrenadeEdgeCount`, `MineEdgeCount`, `InteractEdgeCount`) make the claim
  measurable. The latch is updated on **both** the applied path and the missing-command fill path,
  and edges are derived only on the applied path — provably sufficient, because both fill arms are
  monotone with respect to the previous level, so a fill can only ever produce a release.

### Governance tables (not deny-listed, so they ride the patch)
`Tools/boundary/a2/codec-sizes.tsv` · `Tools/boundary/a2/protocol-messages.tsv` ·
`Tools/wire/schema/{fields,types,quantization,messages,vectors,registry-history}.tsv`.
The E1 registry is a **second, independent declaration** of the same bytes: it reproduces all five
moved golden vectors from a declarative table with no Tarsiege codec in the loop, which is what
makes the quantization claim checkable instead of asserted.

### Deny-listed, performed only by the apply script
`Tools/boundary/a2/golden/protocol-vectors.tsv` (install) ·
`Tools/boundary/a2/protocol-history.tsv` (append row 13).

---

## 4. Fingerprints

| Quantity | Pre (v12) | Post (v13) |
|---|---|---|
| `SimulationProtocol.Version` | 12 | **13** |
| A2 surface fingerprint | `1520346cb6c3708c` | **`26a657a1d2156a84`** |
| A2 surface line count | 451 | **457** |
| Golden `protocol-vectors.tsv` sha256 | `a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98` | **`053eee324b3d3ad4e60b19d9e7c029d8f008021528fbee18573084ed3e5452bf`** |
| E1 registry fingerprint | `18c56576ac53447d` | **`d362ef83e641d6c5`** |

Goldens: **five rows change** — `command-extremes` (buttons 0x07 → 0x7f) and the four
baseline/delta vectors (+2 bytes each). The two `PlayerMovementState` rows, seven
`ProtocolMessageSchema` rows, the `SimulationConfigLayout` row and the `ConnectionApprovalPayload`
row are **byte-identical**. The state vectors are produced by the codecs themselves
(`Pipeline.EmitProtocolGoldenVectors` → `Artifacts/protocol-goldens/state-vectors.tsv`), never
transcribed.

---

## 5. Test plan, and every pin this moves

New: `Assets/Tests/EditMode/Networking/V13LaunchBumpTests.cs` — 10 tests.

| Test | Proves |
|---|---|
| `TheWidenedButtonMaskAdmits…AndStillRejectsTheUndefinedOne` | every bit 0..6 validates; 0x80 and 0xFF are `CommandRangeInvalid` |
| `TheActionChannelCostsZeroWireBytes…` | codec still 14/61 bytes; the seven levels are one byte at offset 12 |
| `TheIngressConversionFansTheFourActionLevelsOutIndependently` | no crossed wires in the fan-out; re-assembly is its exact inverse |
| `AHeldActionLevelProducesExactlyOnePressEdge` | 30 held ticks = 1 press; release ≠ press; re-press works |
| `NeitherMissingCommandArmCanManufactureAnActionPress` | hold arm repeats, zero arm releases, both give 0 presses |
| `AHeldPackLevelTogglesTheAuthoritativePackExactlyOnce` | **end to end**: applier → avatar → `PackController.ToggleActive`, once per press |
| `AHeldPackLevelSurvivingMissingTicksStillTogglesOnce` | the latch survives §C16 fills — the case a fill-blind latch gets wrong |
| `TheAimPitchFieldCostsExactlyTwoBytes…` | 669 / 654, so "two bytes" is falsifiable |
| `AimPitchRoundTripsThroughBothCodecsAtItsExtremes` | ±MaxPitchUnits, ±1, ±256; 256 units == 1.0° |
| `AnOutOfBandAimPitchIsRejectedRatherThanClamped` | `baseline.pitch_range`, and the decoder refuses the bytes |

**Pins moved, each with its reason:**

| File | Pin | v12 → v13 | Reason |
|---|---|---|---|
| `TarsiegeProtocolTests` | `TarsiegeProtocol.Version` | 12 → 13 | the version const |
| `RuntimeCandidateAttestationTests` | identity prefix `"v12-"` | → `"v13-"` | identity embeds the version |
| `D6BaselineCodecTests` | full envelope parts sum | `+4+1+sum` → `+4+2+1+sum` | the 2-byte pitch field |
| `D6BaselineCodecTests` | sparse delta length | `37 +` → `39 +` | same |
| `D6GoldenVectorRoundTripTests` | frozen sparse length | `37 +` → `39 +` | same |
| `D6GoldenVectorRoundTripTests` | *(added)* `PitchUnits` values | — | the new field is pinned in the blessed vectors, not merely present |
| `PlayerCommandCodecTests` | undefined bit `0x08` → `0x80` | | 0x08 **became** `CommandButton.Pack`; the pin follows the mask, not the bit |
| `PlayerCommandCodecTests` | round-trip buttons | `+ Interact` | exercises a new bit through the codec |
| `PlayerCommandTotalityTests` | fan-out 3 → 7 bools | | Q2's totality mandate; the vector sets 2 new bits and clears 2 |
| `MissingCommandResolverTests` | `Mask()` helper, fixture | + 4 levels | the resolver must preserve them |
| 5 test files | `SimPlayerCommand` ctor arity | 11 → 15 | mechanical; no overload left behind on purpose |

**Golden-blocked by design.** Six tests are RED while the patch is applied and the goldens are not,
and go green when the script installs them:
`D1CommandGoldenVectorTests.TheExtremesCommandCarriesEveryBoundaryField` and the five
`D6GoldenVectorRoundTripTests`. They read the frozen golden file, which still describes v12 bytes.
**This is the gate working, not a regression** — and it is the observable difference between "the
goldens were regenerated" and "the goldens were blessed".

---

## 6. Deliberately NOT in this bump

Each of these is a real gap. None of them is needed to run a launch match, and each would widen the
surface this ritual exists to protect.

- **D-5 messages 9–11** (production merge/cancel wiring). Message ID 9 is unlocked and unused.
- **Turret and deployable type tables** on the wire — a turret's type, barrel and target have no
  replicated schema.
- **Vehicle seat schema** — seat occupancy, driver/gunner roles and exit intent are unrepresented.
- **The targeting-laser spot point** — a designated world point has no message.
- **Loadout selection at an inventory station.** The Interact bit carries the *intent* and drives
  `InteractionProbe.TryInteract`; **which loadout** a station refits to needs a message this bump
  does not add, so `InventoryStation.Refit` is reachable only through the existing UI path on the
  presenting client. Station *interaction* is wired; station *refit selection* is not.
- **Consumption of the pitch field.** Nothing reads `PitchUnits` yet:
  `BaselineApplySystem`/`RemoteSnapshotBuffer` still carry heading alone. The field is on the wire
  and costs its two bytes from the first v13 packet; the presentation wave spends it.
- **Suppressing the owner client's local actuation.** Pressing F on a client still toggles that
  client's own `PackController` locally *and* now toggles the authoritative one. That double
  actuation is pre-existing behaviour for every action (fire included), it is a presentation-gate
  concern (`INetworkOwnerPresentationGate`), and fixing it inside a protocol bump would hide a
  behaviour change inside a schema change.
- **Bandwidth allocation.** `bandwidth-budget.tsv` is untouched; rows stay `not-allocated` /
  `not-measured`. No byte claim in §2 is a measurement.
- **Any threshold retune** — `MaxHeldRepeatTicks`, `FutureTicks`, `MaxBytesPerSecond`, the overrun
  ladder. All are forbidden today by `docs/POSTURE.md` and none is touched.

---

## 7. What the user does, and what it proves

```bash
bash Tools/session/apply-v13-launch.sh --check     # writes nothing; prints every pin
bash Tools/session/apply-v13-launch.sh             # the blessing
```

The script refuses (exit 2, `"verdict":"void"`, no writes) unless the tree is byte-for-byte what
this document describes: the recorded `HEAD`, the v12 surface fingerprint, protocol version 12, the
frozen golden sha, the last history rows, and a sha-256 pin on **every file it touches or reads**.
A moved pin is not a warning — it voids the transaction and the review has to be redone.

**Running it is the human act.** The agent could not, and did not, write a golden or a history row.
