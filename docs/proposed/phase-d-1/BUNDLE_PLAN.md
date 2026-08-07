# D-1 — bundle plan and review input (PROPOSAL ONLY; nothing landed)

**Status: proposals-first, per charter §2. D-1 is a WIRE change, so this package is review
input and not an implementation licence.** Zero `Assets/` changes were made producing it.

Written 2026-08-06 against the landed tree at **`ae885a7`** (protocol **v7**, D-0's
`SimDiagnosticCode` registry appended as history row 7). Every line anchor in this package
was re-derived at that tree per `docs/proposed/phase-d-ingress/ANCHORS.md`; the 2026-08-01
anchors are gone, not adjusted.

**D-1's version is 7 → 8** — map §5's **FIFTH** annotation, which corrects the fourth's
double-count and is corroborated by the ledger (row 7 carries version 7). The fourth note's
"8 → 9" is withdrawn.

---

## 0. REVIEW VERDICT — APPROVE WITH CONDITIONS (2026-08-06), and the conditions folded

The frontier adversarial-review seat returned **APPROVE WITH CONDITIONS** on this package. The
conditions are folded into the sections below **before** implementation, and each is listed here
with where it landed. Nothing in this section is optional and nothing in it is the executor's
choice.

| # | Condition | Folded into |
|---|---|---|
| **C1** | **Tick-keyed drain**, not batch replay. At acceptance, apply **at most one command per entity per its stamped tick**, window-bounded by `StaleTicks`/`FutureTicks`; a future-tick command **stays queued** rather than being applied early or dropped; same-tick duplicates are **keep-last** and carry a named code. `ButtonEdges` is **server-derived from consecutive commands, never synthesized**. | §2.3 (the defect), §4.7 (the drain design) |
| **C2** | **Pitch requantized to 1/256°.** `MaxPitchUnits = 22784` (89 × 256, inside `short`). Both quantization consts become **exact decimal literals** — `PitchDegreesPerUnit = 0.00390625f`, `YawDegreesPerUnit = 0.0054931640625f` — with their derivations in adjacent comments. Open question 5 is settled by the second option. | §4.1 |
| **C3** | **The checker gains the `ProtocolMessageSchema` duplicate-id guard**, the `_nrow > 1` shape `SimulationConfigLayout` already has, with a **planted fixture proven RED first** at the next free rule letter. | §4.5 |
| **C4** | **`ComponentName` atom lines take the empty-valued form** — `const PlayerCommandCodec.ComponentName=` — because `strip-cs.awk` blanks string literals before the scanner reads them. Verified against the live surface (`const AmmoInventoryStateCodec.ComponentName=`), not assumed. | §4.1 |
| **C5** | **`MissingCommandPolicy` stays OUT of D-1** — it is D-2's, and D-2 therefore **acquires a protocol dependency**, recorded as a map annotation in the same change. D-2 stops being lane-free; that is the honest outcome and it is recorded rather than dodged. | §4.2, map §5 |
| **C6** | **The timeout bridge.** The landed fabricated-command synthesizer is **removed**, not wrapped: it reuses `_lastServerCommandSequence`, so under the new validator it would be rejected as a duplicate — a dead input path forever. Until D-2's policy exists, the timeout bridges with **consumer-side input zeroing**: no queue, no sequence, no transform read. | §4.6 |
| **C7** | **Evidence.** Full suites only — **no MCP filters** (the false-green filter is recorded) — with nonzero counts, the red set pulled by reflection, and reddiff against the inherited baseline; the fuzz suite runs against the **real codec**; and a **two-process** live half proves switch intent round-trips, that a fire TAP inside an induced burst fires exactly once, and that zero `duplicate_or_out_of_order` records are emitted with `command_duplicate`/`command_stale` in their place. Artifacts `d-1-*`. | §8 |

**Open question 1 (the R24 split) is settled by R26**, the dated charter amendment at the foot of
`docs/proposed/phase-d-pre/CHARTER.md`: trigger-scoped deletion replaces fire-together, D-1 EDITS
the method (truncation dies, `ApplyLoadout` stays, active slot from the owner's intent stream),
the trigger comment is rewritten to the narrowed trigger in the same change, and D-6's row is
corrected to two supersessions plus the residual half. §3 below is the argument R26 ruled on and
is left as written.

---

## 1. The six proposal files, and what each one now is

| File | Disposition |
|---|---|
| `PlayerCommand.cs.proposed` | **Rewritten.** Post-R19 codec discipline; `WeaponSlot` added; packet gains a schema header; atom list at the foot. |
| `PlayerCommandQueue.cs.proposed` | **Half withdrawn, half rewritten.** Its `PlayerCommandQueue` duplicated a landed type (§2.1). What remains is the wire adapter, the ingress facade, and the edits owed to the landed queue. |
| `CommandAcceptance.cs.proposed` | **Re-anchored.** Design intact; the `PROPOSED-UNMEASURED` markings stand and one more is added. |
| `CommandDiagnosticCodes.cs.proposed` | **Superseded — do not apply.** Its subject landed at v7. |
| `PlayerCommandCodecTests` / `ValidatorTests` / `FuzzTests` | **Re-anchored and re-scoped**, with the new reachable-code set and the namespace corrected. |

---

## 2. What the landed tree falsified

### 2.1 The ingress queue already exists, in Simulation

`SimCommandQueue` (`Assets/Scripts/Simulation/SimCommandQueue.cs:103`) is a bounded ring with
dedup (`:150-159`), a drop-oldest overflow rule (`:161-169`) and a single named drain point —
`SimCommandIngestSystem` (`:263`), fixed to `SimStage.AcceptAndValidateCommands` and throwing
if drained anywhere else (`:184-186`). The old draft proposed a second ring in Networking.
That is the `ReplayEventGate` mistake exactly (charter §2: *a parallel ledger is rejected on
sight*), and two queues would make "at most one command per game tick" a property of neither.
**D-1 re-shapes the landed queue.**

### 2.2 The §C16 violation is real but SMALLER than the map's scoping sentence

The map cites `_avatar.SetExternalInput(...)` "at NetworkPlayerOwnership.cs:261-264". That
call is no longer in the callback — it moved to `PlayerAvatarCommandApplier.ApplyCommand`
(`Assets/Scripts/Runtime/Simulation/SimulationRuntimeBridges.cs:277-291`), reached from the
drain at the acceptance stage. What the callback still writes, at `ae885a7`, is six fields of
ingress bookkeeping (`NetworkPlayerOwnership.cs:353-358`) plus three `transform.position`
reads for a trace record (`:369-371`). **Do not review D-1 against the larger claim.**

### 2.3 A defect the modernization found: the drain silently discards commands

`DrainAtAcceptance` (`SimCommandQueue.cs:192-207`) collapses every queued command for an
entity to the **last one** — three of four redundant copies are overwritten in the scratch
buffer and never applied. It is defensible today (the command carries no tick, so there is no
other way to order them) and it is **unsurvivable under §C2 redundancy**: it makes D-1's Done
item 4 false by construction, and it deletes exactly the input a player produced during a
server hitch — the `impaired-150` regression's subject. It is also **invisible**: `_applied`
counts survivors (`:233`) and no code is recorded, which is the one outcome §C13 exists to
prevent. Fixing it needs `SimPlayerCommand.Tick`, so it is D-1's, not a later tidy-up.

### 2.4 Three unregistered §C13 codes are live in the tree

`SimCommandQueue.cs:105-108` emits `"command.duplicate_or_out_of_order"`,
`"command.capacity_overflow"` and `"command.reserved_entity"`. **None is registered.**
`reason-codes.tsv` registers `duplicate_or_out_of_order` *without* the `command.` prefix and
does not register the other two at all; `NetworkPlayerOwnership.cs:409-413` writes
`CodeCapacityOverflow` into a `command_queue_overflow` evidence record whose event is not in
`trace-events.tsv` either. Two vocabularies that merely look alike. D-1 replaces all of them
with `SimDiagnosticCode`.

---

## 3. Which R24 scaffolding dies at D-1, and which does not

**The coordinator's suspicion is half right, and the half that is wrong matters.**

### 3.1 The trigger text

The ruling itself is not in the tree. The controlling statement is the code comment at
`Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs:607-613`:

> "…**The moment loadout selection or weapon-switch intent rides the wire, this method and
> its call site are deleted in that same change** — a mirror of a value that can differ per
> player is a lie that looks like a feature."

It is a **disjunction**: either event fires it. `Artifacts/r24-client-mirror/README.txt:15-18`
restates it the same way. The commit message for `4de5170` states it as loadout-selection-only
— *"(loadout selection on the wire deletes both)"* — and that is the single place in the repo
narrowing it. **The code comment controls**; a commit subject is not a contract.

So: on the literal trigger text, weapon-switch intent DOES fire it, and the coordinator's
"switch intent may not trigger it" reading is not supported by the controlling text.

### 3.2 But the trigger governs ONE METHOD that does TWO THINGS

`MirrorServerLoadoutForPresentation` (`NetworkPlayerOwnership.cs:637-643`) is four lines:

```
Loadout server = NetworkSpawnLoadout();
var mirror = server.Clone();
if (mirror.weapons.Count > 1) mirror.weapons.RemoveRange(1, mirror.weapons.Count - 1);
_avatar.ApplyLoadout(mirror, refill: false);
```

There is **no NetworkVariable and no replicated field** — the "mirror" is a *derivation from a
shared constant*, `NetworkSpawnLoadout() => new Loadout()` (`:605`), applied identically on
the server at `:162`/`:578`. The armour half is not separate code: it is the same
`ApplyLoadout` call reaching `PlayerAvatar.cs:247-252` → `PlayerMotor.ApplyArmor`.

The charter treats them as two deletable things (§3's D-6 row: *"the R24 weapon mirror, the
R24 armor derivation — all three triggers fire together"*). In code they are one method.

### 3.3 The argument, stated precisely

A weapon switch is a **choice among an already-fixed kit**. `SelectSlot(int index)`
(`WeaponController.cs:225-233`) and `Cycle(int dir)` (`:236-240`) only index `_slots`; only
`SetLoadout` (`:158`, reached solely through `PlayerAvatar.ApplyLoadout`) can change kit
MEMBERSHIP, and no networked path calls it — `InventoryStation.Refit` (`:127-133`) is
offline-only. **Switch intent cannot change `Loadout.armor` and cannot change which weapons
are in the kit.**

Therefore, at D-1:

- **What is falsified: the one-slot truncation.** Line `:641` throws away slots 1..n because
  with one slot `SelectSlot` early-returns and `Cycle` resolves to 0 — the deviation recorded
  in the handoff as *"one weapon slot, not a greyed three"*. The first switch packet makes
  that wrong: the owner is asking for slot 2 of a list the client truncated to one entry.
- **What is NOT falsified: the kit derivation or the armour application.** Both ends still
  derive the same three-weapon, `Medium` kit from the same constant, because loadout
  selection is still not on the wire. `PlayerAvatar.cs:251-252` remains true.
- **What D-1 cannot supply: the authoritative answer.** The client learns what it *asked
  for*, not what the server *granted* — a switch refused for ammo, death or reload state has
  no return path until an authoritative weapon state reaches the client. `WeaponControllerState`
  already has a codec, and carrying it is the baseline/state channel, i.e. **D-6**.

**Recommendation.** D-1 **edits** `MirrorServerLoadoutForPresentation`: drop the truncation
(`:641`), keep `ApplyLoadout`, and drive the active slot from the owner's own intent. D-6
deletes what remains, together with `_replicatedHealth` and the armour derivation. This is an
intermediate state **nothing in the repo currently authorizes**, and the charter's "all three
fire together" is in direct tension with its own D-1 row. **That contradiction is for the
review seat, not for an executor to resolve by choosing.** It is open question 1.

**Note the two trigger KINDS, because they are not the same thing.** `_replicatedHealth`'s
comment (`:66-83`) says "superseded by D-6's baseline/state channel; delete with it" — a
*supersession* trigger: the channel makes it redundant. R24's says "the moment … rides the
wire" — a *falsification* trigger: it stops being correct. A supersession can wait for its
successor. A falsification cannot, which is why the truncation must go in the same change as
the intent.

---

## 4. The v8 surface delta — complete enumeration

The C5 lesson is that a bundle enumerates its atoms before it writes them and the diff must
match exactly. Below is D-1's declared delta. **Every line is a `--print-surface` line**, so
the v8 apply script can `grep -qxF` it exactly as v7's did.

### 4.1 Consts (new)

```
const PlayerCommand.CurrentSchemaVersion=1
const PlayerCommand.MoveUnit=127
const PlayerCommand.YawDegreesPerUnit=0.0054931640625f
const PlayerCommand.PitchDegreesPerUnit=0.00390625f
const PlayerCommand.MaxPitchUnits=22784
const PlayerCommand.MaxWeaponSlot=8
const PlayerCommandCodec.ByteSize=14
const PlayerCommandCodec.ComponentName=
const PlayerCommandPacket.MaxCommands=4
const PlayerCommandPacketCodec.ByteSize=61
const PlayerCommandPacketCodec.FirstSlotOffset=5
const PlayerCommandPacketCodec.ComponentName=
const PlayerCommandValidator.DedupWindowBits=64
```

**C2 — the quantization consts are exact decimal literals, and pitch is redefined to make that
possible.** Open question 5 is settled by its second option. `1f / 364f` has no exact decimal
expansion, so a literal would have been a *different number* — which is why the draft kept an
expression, and why the expression was unacceptable: the A2-006 surface prints the const's TEXT,
so an expression pins the arithmetic and not the answer, the same defect this package criticises
in `WeaponControllerStateCodec.ByteSize`. Redefining pitch in units of **1/256°** removes the
dilemma instead of trading one defect for another:

```
PitchDegreesPerUnit = 0.00390625f     = 1/256, exact in binary32 (2^-8)
MaxPitchUnits       = 22784           = 89 × 256, inside short's ±32767
YawDegreesPerUnit   = 0.0054931640625f = 360/65536, exact in binary32 (45 × 2^-13)
```

Both derivations live in the adjacent code comments, where a reviewer checks them by eye and they
cannot disable the gate that checks them. Resolution loosens from 1/364° to 1/256° — 0.0039° per
step against a 178° band, which is two orders of magnitude below aim precision at any range and
buys an exactly-representable protocol constant.

**C4 — `ComponentName` is an EMPTY-VALUED atom line, and this was verified rather than assumed.**
The scanner reads files that `strip-cs.awk` has already blanked of comments *and string literals*,
so the value text after `=` is empty. The landed surface proves the shape:
`const AmmoInventoryStateCodec.ComponentName=`. The apply script's `grep -qxF` therefore matches
`const PlayerCommandCodec.ComponentName=` exactly, and a declared line carrying `"PlayerCommand"`
would have voided a correct transaction.

### 4.2 Enum (new)

```
enumdecl CommandButton:byte
enumv CommandButton.None=0
enumv CommandButton.Jet=1        ← plain integers, not `1 << 0`; see 4.6
enumv CommandButton.Ski=2
enumv CommandButton.Fire=4
enumv CommandButton.DefinedMask=7
```

**C5 — SETTLED: `MissingCommandPolicy` stays OUT of D-1, and D-2 acquires the dependency.** The
three atoms below are **not** in D-1's declared delta and the apply script voids if they appear.
`MissingCommandResolver` and `ClientTickEstimator` stay out with it — they are the policy's
consumers and have no caller in D-1. The consequence is recorded where an executor will meet it:
**D-2 is no longer lane-free**, and map §5 gains an annotation saying so in this same change. The
alternative — carrying the enum here — would spend three of D-1's atoms on a type D-1 does not
consume, which is exactly the "budget spent on a neighbour's type" the C5 ledger discipline exists
to catch.

⚠ **`MissingCommandPolicy` is D-2's and must NOT ride D-1's bump** — the split matters. It
lives in `CommandAcceptance.cs.proposed` because that file is one candidate for review and
two files on apply (`PlayerCommandValidator.cs` → D-1, `SimClockSync.cs` → D-2). If the enum
lands with D-1 it spends three atoms of D-1's budget on a type D-1 does not consume, and D-2
— which is **lane-free by design** — silently acquires a protocol dependency. Either it
lands with D-2 and D-2 stops being lane-free, or D-1 carries it deliberately and says so.
Recorded as part of open question 7's neighbourhood; the executor must not decide it by
where the code happened to be drafted.

```
(if D-1 carries it after all)
enumdecl MissingCommandPolicy:byte
enumv MissingCommandPolicy.HoldLastInput=1
enumv MissingCommandPolicy.ZeroInput=2
```

### 4.3 Governed-struct field lines (new `config.tsv` rows)

Three structs join the `state_struct` table, so their whole field lists enter the surface:

```
config.tsv:  state_struct  PlayerCommand        PlayerCommandCodec        ByteSize  none
config.tsv:  state_struct  PlayerCommandPacket  PlayerCommandPacketCodec  ByteSize  header
```

→ `field PlayerCommand[1..8]` and `field PlayerCommandPacket[1..7]`. **Two rows, not three.**

**Open question 2 is SETTLED: `SimPlayerCommand` does NOT join `config.tsv`, and the hole is
closed by a MANDATED TOTALITY TEST instead.** The clause requires a *codec* — a codec type and a
literal size const — and `SimPlayerCommand` has neither and should not grow one: it is the
in-process shape the applier consumes, not a wire shape, and giving it a codec would create a
second serialization of the same input with its own golden vector and its own drift. The coverage
argument survives the refusal, so it is discharged by a different mechanism:

> **`PlayerCommandTotalityTests`** asserts, by reflection, that the `PlayerCommand` →
> `SimPlayerCommand` mapping is total in BOTH directions: **every wire field of `PlayerCommand` is
> consumed** by the conversion, and **every field of `SimPlayerCommand` is sourced** from it.
> Adding a field to either struct and not wiring it FAILS, which is the property governance would
> have bought, without a second codec.

The test names the two fields that are deliberately not a 1:1 scalar mapping (`Buttons` fans out
to three bools; `Entity` is supplied by the ingress facade, not by the wire) so an exemption is a
line a reviewer reads rather than a silent gap.

### 4.4 `codec-sizes.tsv` — two new rows, and missing them is a HARD STOP

That table is keyed by TYPE and its header says *"an unknown type is an ERROR, not a zero"*.
`PlayerCommandPacket` has four fields of type `PlayerCommand`; `PlayerCommand` has one of
type `CommandButton`. Neither is among the eighteen rows, so A2-006 reports *"has a field of
type X with no declared size in codec-sizes.tsv"* (`check-simulation-boundary.sh:1687-1688`)
and the struct **stops being governed**.

```
CommandButton    1   0   one byte; a [Flags] enum over CommandButton.DefinedMask
PlayerCommand   14   0   one command slot; equals PlayerCommandCodec.ByteSize
```

The second declares a size in two places by necessity — the checker compares them — so
`PlayerCommandCodecTests` asserts they agree.

### 4.5 The message row — and why the golden step must REPLACE, not append

Message 1's signature changes from ten scalars to one struct:

```
before: msg id=1 max=96 rpc|NetworkPlayerOwnership.SubmitInputRpc|sendto=Server|
        delivery=Unreliable|params=uint;float;float;bool;bool;bool;float;float;byte;byte;RpcParams
        schema=94cd79c6278db95d
after:  msg id=1 max=<recomputed> rpc|NetworkPlayerOwnership.SubmitInputRpc|sendto=Server|
        delivery=Unreliable|params=PlayerCommandPacketMessage;RpcParams schema=<recomputed>
```

`schema_fingerprint` is **derived, never chosen** — the gate recomputes it and prints the
value to write (`check-simulation-boundary.sh:1004-1009`). Consequences:

1. `protocol-messages.tsv` row 1: `max_size_bytes` and `schema_fingerprint` both move, and
   the note's "25 bytes on the wire" becomes 61.
2. `bandwidth-budget.tsv` `message_type 1`'s note (25 B) moves with it.
3. **`golden/protocol-vectors.tsv`'s `ProtocolMessageSchema` row for `SubmitInputRpc` must be
   REPLACED IN PLACE — same `id`, new `hex`, new `inputs`.**

***THE APPEND-BLIND TRAP, STATED AS A MECHANISM BECAUSE IT IS SILENT.*** The golden lookup is
first-match-wins and stops: `awk '$1 == m { print; exit }'` (`:1736`). Appending a second
`SubmitInputRpc` row leaves the STALE first row as the one compared — the gate stays red and
the new row is never read. And unlike `SimulationConfigLayout`, which has an explicit
duplicate-row guard (`:1769-1775`), **`ProtocolMessageSchema` has no duplicate-id guard at
all**, so the duplicate is not reported either. Every prior apply script appended
(`apply-v5-history.sh:100`) and refused when the row already existed (`:76`) — that is the
NEW-member path, and D-1 is the first bundle to need the CHANGED-member path.

**The mechanism v8's script must implement**, and it must be written before the bundle, not
during the append:

- Refuse if the `SubmitInputRpc` row is **absent** (this is a replace, not an append) and
  refuse if it appears **more than once** (the guard the checker lacks — implement it here).

**C3 — and the checker gains that guard TOO, because a guard that lives only in one apply script
protects only one bump.** D-1 adds the `ProtocolMessageSchema` duplicate-id guard to
`check-simulation-boundary.sh`, in the `_nrow > 1` shape `SimulationConfigLayout` already has
(`:1769-1775`): count the golden rows per wire member, and emit A2-006 when a member has more than
one, naming that first-match-wins makes the second row unreadable and which row the version was
recorded against unrecoverable. **Planted fixture, proven RED before the guard is trusted**, at
the next free rule letter — `rule-6w-message-golden-row-duplicate`, since the fixture set runs to
`6v` today. The apply script's own refusal stays: the two are different defences at different
moments (the script refuses to *create* a duplicate; the gate refuses to *live with* one).
- Re-derive `hex` and `inputs` from the checker's own `--print-surface`, never transcribe.
  Both columns move together or the gate reports *"the inputs column must be the text that
  was hashed"* (`:1749`).
- Replace by rewriting the file with the row substituted **in place**, preserving row order
  and every other byte — then assert the file differs from its pre-state in exactly one line,
  and that `golden_sha256` moved (unlike v7, where invariance was the assertion).
- Round-trip obligation applies: `C5GoldenVectorRoundTripTests` must be extended to the new
  state-struct rows, and its re-encode loop **dispatches on `blessed.Length`** (`:258-264`),
  so a new codec whose `ByteSize` collides with 27 / 65 / 367 mis-dispatches silently. 14 and
  61 do not collide — verify at write time, because this is a live trap for D-3.

### 4.6 Two atoms to fix before writing, not after

- **`CommandButton` members as plain integers.** The scanner prints the TEXT after `=` and
  only computes a value when the text is a plain integer (`Tools/boundary/a2/lib/scan-cs.awk:110-125`).
  `1 << 0` and `Jet | Ski | Fire` are therefore **not normalised**, and A2-004's
  duplicate-value check cannot see a collision between `DefinedMask` and a future `= 7`
  member. Write `1, 2, 4, 7`. The shift form is a readability preference; the duplicate-value
  gate is a protocol guarantee.
- **`YawDegreesPerUnit` / `PitchDegreesPerUnit` are expression-valued**, which is the same
  defect this package criticises in `WeaponControllerStateCodec.ByteSize`. Open question 5.

---

### 4.7 C1 — the tick-keyed drain, and why it is NOT batch replay

§2.3 records the defect: `DrainAtAcceptance` collapses every queued command for an entity to the
**last** one, silently, uncounted. The obvious repair — apply all four in tick order in one drain
— is **rejected**, and the reason is the whole of C1. Applying four commands inside one tick is
batch replay: it steps the same tick's input four times, so a held jet burns four ticks of energy
in one, and §C2's redundancy (which exists so a LOST packet is recovered, not so a DELIVERED one
counts four times) becomes an input multiplier. The redundant copies are *the same three ticks
resent*, and the server has already simulated those ticks.

**The rule, stated so it can be checked:**

1. **At most one command per entity per its stamped tick.** The drain selects, for each entity,
   the queued command whose `Tick` equals the tick being accepted, and applies exactly that one.
   Redundant copies of already-simulated ticks are neither applied nor replayed.
2. **Window-bounded by `StaleTicks` / `FutureTicks`.** A command outside the acceptance window is
   already refused at ingress (`TickWindow.IsWithin`), so the drain never sees one; the drain's
   own bound is the same window, asserted rather than re-derived.
3. **A future-tick command STAYS QUEUED.** It is not applied early and it is not dropped — the
   ring keeps it until the server reaches its tick. This is the property the landed collapse
   cannot express, and it is why the ring's clear-on-drain becomes a selective removal.
4. **Same-tick duplicates are KEEP-LAST, and they carry a NAMED CODE.** Two commands for one
   entity at one tick is a client that stamped twice; the newer sequence wins and
   `SimDiagnosticCode.CommandDuplicate` is recorded. The landed behaviour was keep-last with **no
   code**, which is the one outcome §C13 exists to prevent — the fix is the code, not the choice.
5. **`ButtonEdges` is SERVER-DERIVED from consecutive commands, never synthesized.** The server
   holds the previous accepted level per entity and computes `Pressed(current, previous)` at the
   drain. Nothing anywhere fabricates an edge, and a repeated level yields `x & ~x == 0` by
   construction — §C16's "a re-sent edge fires a second shot" is discharged by the representation
   plus this one derivation site, not by a rule each call site remembers.

**The user-visible proof** is C7's live half: a fire TAP inside an induced burst fires **exactly
once**. Under the landed collapse the tap survives only if it happens to be the last copy; under
batch replay it fires up to four times; under the tick-keyed drain it fires once.

### 4.6bis C6 — the timeout bridge, and why the synthesizer is REMOVED rather than wrapped

`NetworkPlayerOwnership.Update` (`:231-248`) does not "zero input after 250 ms". It **fabricates a
whole command** — zeroed move, all three action bits false, yaw read from `transform.eulerAngles.y`,
and **reusing `_lastServerCommandSequence`** — and enqueues it. Every one of those is now wrong:

- reusing the last sequence means the new validator's dedup register **rejects it as a duplicate**,
  so the timeout path becomes a dead input path that reports a rejection forever;
- reading `transform.eulerAngles.y` samples a simulation value from a transport-adjacent `Update`,
  mid-tick;
- and it is an *ingress* event fabricated by the *server*, which is precisely what
  `MissingCommandPolicy` exists to replace — a synthesized fill is a simulation input, not an
  ingress event.

**So D-1 removes it.** The bridge until D-2's policy lands is **consumer-side input zeroing**: on
timeout the server clears the avatar's external input directly — **no queue, no sequence, no
transform read** — and the `command_timeout` evidence record is unchanged. That is strictly less
machinery than the landed path, it cannot collide with dedup, and it leaves exactly the shape
D-2's policy replaces. `MaxHeldRepeatTicks` and the hold arm are D-2's; D-1's bridge is the
`ZeroInput` behaviour without the enum that names it.

## 5. Registry changes, including the retirement

### 5.1 `duplicate_or_out_of_order` is retired HERE and nowhere else

`reason-codes.tsv` states the rule in the row's own note: *"command_duplicate and
command_stale below are the successors; this code is retired in the same change that splits
it, never before."* **D-1 is that change.** Retiring earlier leaves a real rejection with no
name; retiring later leaves the registry describing a code nothing writes.

Row edits — and note that this is a **status field edit on an existing row**, not an append,
which is the one legitimate case for touching a landed row:

| row | change |
|---|---|
| `duplicate_or_out_of_order` | `status` `emitted` → **`retired`** |
| `command_duplicate` | `status` `planned` → **`emitted`**; `emitted_by` → the ingress path |
| `command_stale` | `status` `planned` → **`emitted`**; `emitted_by` → the ingress path |
| `command_missing` | stays `planned` — D-2 owns the missing-command policy |
| `command_rate_excessive` | `planned` → **`emitted`** (the validator's rate budget lands here) |
| `command_byte_limit` | `planned` → **`emitted`** (registered by D-0 for exactly this) |
| `command_queue_overflow` | `planned` → **`emitted`** (registered by D-0 for exactly this) |
| `range`, `non_finite`, `sender_mismatch` | unchanged; `non_finite` becomes **unreachable but stays registered** |

**The registered-string-wins doctrine applies to the retirement mechanics too.** A retirement
does not rename anything: `duplicate_or_out_of_order` keeps its spelling forever and simply
stops being written. Archived B1 traces containing it stay readable, and `registry.py`'s
`status` semantics — *"retired: was emitted, must not be again; seeing it fails"* — turn the
old spelling into a hard error the day anything writes it again. That is the mechanism; the
successors are new codes, never a rename of the old one.

### 5.2 `trace-events.tsv`

`command_queue_overflow` is written today (`NetworkPlayerOwnership.cs:409-413`) and is **not
a registered event**. Either register it or fold it into `command_rejected`'s `reason` — the
latter is preferred, since it is a rejection with a code and `command_rejected` already
declares `carries_reason`. `command_timeout`'s note already anticipates this: *"A candidate
for a command_missing code once §C13's command split lands."*

---

## 6. Open questions — DISPOSITIONS (all seven returned by the review seat)

1. **The R24 split (§3).** **SETTLED by R26**, the dated charter amendment: trigger-scoped
   deletion replaces fire-together. D-1 EDITS the method — truncation dies, `ApplyLoadout(kit,
   armor)` stays, active slot driven by the owner's intent stream — and rewrites the trigger
   comment at `NetworkPlayerOwnership.cs:607-613` to the narrowed trigger (loadout selection
   deletes the remainder) in the same change. D-6's row becomes two supersessions plus the
   residual half. **The client-learns-what-it-asked-not-what-was-granted gap is D-6's** and is
   named in the bundle record and the HOWTO.
2. **Does `SimPlayerCommand` join `config.tsv`?** **NO — settled; §4.3.** The clause requires a
   codec and `SimPlayerCommand` should not grow one. The coverage argument is discharged by the
   **mandated totality test** instead.
3. **The lock in `SimCommandQueue`.** **LOCK STAYS, DOCUMENTED.** D-1 does not delete it. "Very
   likely unnecessary" remains not a basis for deleting a lock, and the ingress path is where a
   transport thread meets the drain. The `lock (_gate)` regions gain a comment naming the two
   callers (the RPC callback enqueues; the acceptance stage drains) and the fact that the claim
   of thread-safety is **asserted by the type and unmeasured**, so a later bundle removing it has
   to measure rather than reason. Retiring the lock is not D-1's and is not owed to any bundle
   yet.
4. **`CommandByteLimit` for a bad schema header.** **KEPT, no new code.** From the server's side a
   wrong length and a wrong schema version are the same peer disagreement, and the registry is
   append-only — a distinct code is cheap to add later and impossible to remove. The decoder's
   comment names the conflation so a trace reader is not surprised.
5. **Expression-valued quantization consts.** **SETTLED by C2 — the second option.** Pitch is
   redefined to 1/256°; both consts become exact decimal literals. See §4.1.
6. **`MaxWeaponSlot = 8` is PROPOSED-UNMEASURED** — **stands, and is MARKED as such in the code**
   and in the history note. The kit is three today; `WeaponController._slots` is an unbounded
   `List<>`; 8 is headroom, not a measurement, and a wire field cannot inherit an unbounded
   capacity.
7. **`FutureTicks = 8` remains PROPOSED-UNMEASURED** — **stands, and is MARKED as such**. It still
   cannot be settled from archived evidence, because commands carried no tick before this bundle,
   so the distribution of `(commandTick − serverTick)` does not exist in any trace. **D-1 is what
   makes that distribution measurable; D-2 must produce it.**

---

## 8. C7 — the evidence rule for this bundle

**Full suites only. No MCP filters.** A filtered `run_tests` that matches nothing reports "0
failed", and `get_test_job`'s shape yields `total 0` and a bogus reddiff `SAME` — a false green
this repository has already been burned by twice. So: run the whole EditMode suite and the whole
PlayMode suite, **assert a nonzero test count**, pull the full red set by reflection off
`job.Result` (the failure list is capped at 25 even in memory), and run `reddiff.py` against the
**inherited** `expected-failures.tsv` baseline — verdict `SAME` or `IMPROVED`, or a new row with
reason, owner and expiry in the same change.

**The fuzz suite runs against the REAL codec.** `PlayerCommandFuzzTests` constructs no test
double: it feeds `PlayerCommandPacketCodec.TryDeserialize` malformed payloads and asserts zero
exceptions and a named code on every refusal. A fuzzer against a stand-in proves the stand-in.

**The live half is TWO-PROCESS.** Host mode is developer convenience and is never evidence here.
Three claims, each with a named record in the trace:

1. **Switch intent round-trips.** The client asks for slot 2; the server fires **slot 2's
   weapon** — networked weapon switching working end to end, which is the demo residual R24
   recorded and this bundle closes.
2. **A fire TAP inside an induced burst fires EXACTLY ONCE.** C1's user-visible proof: the tick-
   keyed drain neither swallows the tap (the landed collapse) nor multiplies it (batch replay).
3. **Zero `duplicate_or_out_of_order` emissions**, with `command_duplicate` / `command_stale` in
   their place — the retirement observed rather than asserted.

Artifacts land under `Artifacts/d-1-*`.

## 7. What this package deliberately does NOT contain

- **No `Assets/` change of any kind.** Proposals-first; D-1 is a wire change and gets
  frontier review before implementation.
- **No `apply-v8-history.sh`.** The golden-REPLACE mechanism is designed in §4.5 and must be
  written against the tree the review approves, not against this one.
- **No D-2 content.** Clock sync, the acceptance window's runtime home and the
  missing-command policy stay in D-2; `CommandAcceptance.cs.proposed` carries both halves in
  one file for review and is split on apply.
- **No retirement of `_replicatedHealth`, the R24 mirror, or the armour derivation.** §3
  argues which part of that is D-1's and hands the disposition back.
