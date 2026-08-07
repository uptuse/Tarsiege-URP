# D-1 — bundle record (single-append; no ledger by design)

R25 §3: *"D-0 and D-1 are single-append bundles: land + bump in one stretch, v5-pattern, no
deferral, no ledger beyond the bundle record."* This file is that record. There is no
FINGERPRINT_LEDGER here and there should not be one.

Landed 2026-08-06 against `f4e15d4`, editor lease `claude-fable-multiplayer`. Protocol **7 → 8**
per map §5's **FIFTH** annotation, corroborated by the ledger (history row 7 carries version 7).

**Verdict acted on:** frontier adversarial review, **APPROVE WITH CONDITIONS**. Conditions C1–C7
were folded into `BUNDLE_PLAN.md` §0 **before** any code was written; open question 1 was settled
by **R26**, the dated charter amendment.

---

## 1. What landed

| Thing | Where |
|---|---|
| `CommandButton`, `ButtonEdges`, `PlayerCommand` (14 B), `SequenceMath`, `TickMath`, `PlayerCommandCodec`, `PlayerCommandPacket` (61 B), `PlayerCommandPacketCodec` | `Assets/Scripts/Simulation/PlayerCommand.cs` (new) |
| `CommandAcceptanceWindow`, `CommandAcceptanceLimits`, `TickWindow`, `CommandRateBudget`, `CommandValidationResult`, `PlayerCommandValidator` | `Assets/Scripts/Simulation/PlayerCommandValidator.cs` (new) |
| `SimPlayerCommand` +`Tick` +`WeaponSlot`, `Sequence` uint→ushort; **tick-keyed drain**; typed `SimDiagnosticCode`; `ISimCommandDrainReport` | `Assets/Scripts/Simulation/SimCommandQueue.cs` |
| `PlayerCommandPacketMessage` (the `INetworkSerializable` adapter) | `Assets/Scripts/Networking/Players/PlayerCommandPacketMessage.cs` (new) |
| `PlayerCommandIngress` — the whole of what the RPC may do | `Assets/Scripts/Networking/Players/PlayerCommandIngress.cs` (new) |
| RPC signature → `(PlayerCommandPacketMessage, RpcParams)`; redundancy-4 send path; timeout bridge; the R26 mirror edit | `Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs` |
| `CurrentSimTickLow32`; weapon-slot application + counters | `Runtime/Simulation/SimulationHostBootstrap.cs`, `SimulationRuntimeBridges.cs` |
| Four command golden candidates, produced by the codecs | `Editor/Build/ProtocolGoldenVectors.cs` |
| **`ProtocolMessageSchema` duplicate-id guard** + `rule-6w` fixture | `Tools/check-simulation-boundary.sh`, `Tools/boundary/a2/fixtures/rule-6w-message-golden-row-duplicate/` |
| 3 `codec-sizes` rows · 2 `config.tsv` `state_struct` rows · message row 1 · bandwidth note · 7 reason-code status edits · 2 trace-event schema bumps | `Tools/boundary/a2/*.tsv` |
| 6 new EditMode fixtures + the protocol pin 7→8 | `Assets/Tests/EditMode/{Simulation,Networking}/` |
| v8 staged, **NOT appended** | `Tools/session/apply-v8-history.sh` |

---

## 2. The atoms, pre-declared then measured

**Thirty-six surface lines added, two removed** (359 → 393). Declared in `BUNDLE_PLAN.md` §4
before the files were written; measured afterwards with `--print-surface`; **the two agree
exactly.**

```
13 consts    CurrentSchemaVersion=1 · MoveUnit=127 · YawDegreesPerUnit=0.0054931640625f
             PitchDegreesPerUnit=0.00390625f · MaxPitchUnits=22784 · MaxWeaponSlot=8
             PlayerCommandCodec.{ByteSize=14, ComponentName=} · PlayerCommandPacket.MaxCommands=4
             PlayerCommandPacketCodec.{ByteSize=61, FirstSlotOffset=5, ComponentName=}
             PlayerCommandValidator.DedupWindowBits=64
 1 const     SimulationProtocol.Version=8            (changed in place; the v4 lesson)
 6 enum      enumdecl CommandButton:byte + None=0, Jet=1, Ski=2, Fire=4, DefinedMask=7
 8 field     PlayerCommand[1..8]
 7 field     PlayerCommandPacket[1..7]
 1 msg       id=1 max=128 … params=PlayerCommandPacketMessage;RpcParams schema=248647f8e35ea5e6
```

`surface_fingerprint` **6690025b2c7d4058 → d9a40d1cf64bea87**.
`golden_sha256` **aa7a81e2…9b97ddb0, STAGED TO MOVE** — v8 is the first bump where invariance
would be a failure, and the apply script asserts the movement rather than assuming it.

**Two atom shapes a declaration would have got wrong, verified against the live surface rather
than assumed** (both are C2/C4 conditions):

- `ComponentName` prints **empty-valued** — `const PlayerCommandCodec.ComponentName=` — because
  `strip-cs.awk` blanks string literals before the scanner reads them. A declared line carrying
  `"PlayerCommand"` would have voided a correct transaction on `grep -qxF`.
- `CommandButton` members are **plain integers**. Written `1 << 0` / `Jet | Ski | Fire` the
  scanner prints the text unnormalised, and A2-004's duplicate-value check goes blind to a future
  `= 7` collision.

**`MissingCommandPolicy` is absent** (condition C5), and the apply script voids if it appears.

---

## 3. RETURN ITEM 1 — the rewritten trigger comment, verbatim

Per R26, `MirrorServerLoadoutForPresentation`'s trigger was a **disjunction** over two events;
weapon-switch intent fired one clause of it and falsified exactly one clause of the method. The
comment at `NetworkPlayerOwnership.cs` now reads (the trigger paragraph and the narrowing
paragraph; the full comment also keeps the four bullet points and the D-6 gap note):

> **R24 SCAFFOLDING — HALF SPENT AT D-1, WITH THE REMAINING TRIGGER NARROWED.** The owning client
> applies the server's kit locally for PRESENTATION ONLY. It is correct for exactly one reason:
> `NetworkSpawnLoadout` is a CONSTANT, so both ends derive the same kit from the same code with
> nothing on the wire. **The moment LOADOUT SELECTION rides the wire, this method and its call
> site are deleted in that same change** — a mirror of a value that can differ per player is a lie
> that looks like a feature.
>
> **THE TRIGGER WAS A DISJUNCTION AND IS NOW NOT.** It read "the moment loadout selection OR
> WEAPON-SWITCH INTENT rides the wire". Weapon-switch intent rode the wire at D-1, and it
> falsified exactly ONE clause of this method: the one-slot truncation. It falsified NOTHING ELSE,
> because a switch is a choice among an ALREADY-FIXED KIT — `SelectSlot` and `Cycle` only index
> the slot list, and only `SetLoadout` (reached solely through `PlayerAvatar.ApplyLoadout`) can
> change kit MEMBERSHIP, which no networked path calls. So the truncation died at D-1 and the
> derivation did not, and the surviving trigger names the one event that can still falsify it.
> Ruling: R26, `docs/proposed/phase-d-pre/CHARTER.md`.

**The bullet that changed**, from *"One weapon slot, not three"* to:

> **The FULL kit, no longer truncated.** D-1 removed `RemoveRange(1, ...)`. With switch intent on
> the wire the owner asks for slot 2 of a list a truncation had cut to one entry, so the
> truncation stopped being merely redundant and became WRONG. The active slot is now driven by
> the owner's own intent stream — the same absolute slot it stamps into every command — instead
> of by removing the choice.

**The named gap, kept in the comment and repeated here because it is D-6's inheritance:**

> **THE CLIENT LEARNS WHAT IT ASKED FOR, NOT WHAT THE SERVER GRANTED.** A switch refused for ammo,
> death or reload state has no return path until authoritative weapon state reaches the client —
> which is the baseline/state channel, i.e. **D-6**. `WeaponControllerState` already has a codec;
> carrying it is that bundle's.

The method body is now two lines: `_avatar.ApplyLoadout(NetworkSpawnLoadout().Clone(), refill: false);`

**D-6's corrected inheritance** (R26): two supersessions (`_replicatedHealth`, the armour
derivation) plus **the residual half** of this method. D-1 spent the falsified half; D-6 spends
the rest, and all three are still pre-declared so the single-budgeted deletion cannot ship alone.

---

## 4. RETURN ITEM 2 — the tick-keyed drain, as implemented

`SimCommandQueue.DrainAtAcceptance`. **At most ONE command per entity is applied per acceptance
stage, selected by its stamped tick.**

**What it replaces.** The pre-D-1 drain collapsed every queued command for an entity to the LAST
ONE in arrival order (`_drainScratch[existing] = command`), counted the discards as applied
(`_applied += pendingCount` counts survivors), and reported **no code at all**. Defensible only
while commands carried no tick — with nothing to order by there was no other way to pick — and
invisible, which is the one outcome §C13 exists to prevent.

**Why the obvious repair is also wrong.** Applying all four redundant copies in tick order is
**batch replay**: it steps the same tick's input four times, so a held jet burns four ticks of
energy in one. §C2's redundancy exists so a LOST packet is recovered, not so a DELIVERED one
counts four times. **This is NOT batch replay.**

**The rule, in the order the code applies it:**

1. **Ahead of the server ⇒ RETAINED.** `TickMath.IsAhead(command.Tick, serverTick)` → the command
   is copied to `_retainScratch` and written back into the ring. It is neither applied early nor
   dropped; the ring keeps it until the server reaches its tick. The ring's clear-on-drain became
   a selective rewrite for exactly this.
2. **Due (at or behind) ⇒ at most one survives per entity.** First due command per entity claims
   the slot; later ones contest it.
3. **A contest decided by TICK ⇒ the newer tick wins**, and the loser is reported
   `SimDiagnosticCode.CommandStale` — it missed its tick, and saying so is the whole change.
   Counter: `SupersededStaleCount`.
4. **A contest decided at the SAME tick ⇒ keep-last by SEQUENCE**, and the loser is reported
   `SimDiagnosticCode.CommandDuplicate`. Sequence rather than arrival order because sequence is
   the client's own ordering and the only one reproducible from a trace. Counter:
   `SameTickDuplicateCount`. The landed behaviour was already keep-last; **what was missing was
   the code**.
5. **Application order is by entity id**, unchanged — arrival order is a transport artifact.

**Window bounding** is the validator's (`TickWindow.IsWithin` against `StaleTicks=12` /
`FutureTicks=8`), applied at ingress, so nothing outside the window is ever enqueued. The drain
does not re-derive the window; it acts on what survived it.

**Reporting** goes through `ISimCommandDrainReport` — an interface, not a settable `Action`,
because a mutable delegate field in the Simulation assembly is state that would need a §C6
classification it cannot honestly carry.

**Edges.** Commands carry LEVELS. `ButtonEdges.Pressed(current, previous)` is the sanctioned
arithmetic and is stated in the Simulation assembly; the landed deriver is
`WeaponController.SetFireHeld` (`if (held && !_fireHeld) _triggerQueued = true`), which derives
from CONSECUTIVE applications. **Nothing synthesizes an edge**, and the tick-keyed drain is what
keeps those applications consecutive: at most one command per entity per tick means a re-sent
command cannot re-arm a trigger. *"No synthesized edge"* and *"no batch replay"* are the same
property, which is why the removal of the timeout fabricator (C6) belongs to the same condition.

Tests: `SimCommandQueueTickDrainTests` — five behavioural claims plus
`AFireTapInsideABurstIsAppliedExactlyOnce`, which asserts one applied fire level AND exactly one
derived pressed edge over the applied sequence.

---

## 5. The other conditions, as implemented

**C2 — pitch requantized.** 1/364° has no exact decimal, so a literal would have been a
*different number* and an expression would have pinned arithmetic instead of an answer.
Redefining pitch to **1/256°** removes the dilemma: `PitchDegreesPerUnit = 0.00390625f` (2⁻⁸),
`YawDegreesPerUnit = 0.0054931640625f` (45·2⁻¹³), `MaxPitchUnits = 22784` (89 × 256, inside
`short`). Derivations live in adjacent comments and are asserted by
`QuantizationConstantsAreExactInBinary32`. Cost: resolution 0.0039°/step over a 178° band.

**C3 — the checker's duplicate-id guard, PROVEN RED FIRST.** Fixture
`rule-6w-message-golden-row-duplicate` duplicates a `ProtocolMessageSchema` row.

```
against the checker WITHOUT the guard:  A2-006 = 1 — and the ONLY finding is
    "the golden vectors changed but the protocol surface did not"
    (an artifact of editing the file at all; the duplicate itself produces NOTHING)
against the checker WITH the guard:     A2-006 = 2 — the duplicate is NAMED:
    "DemoOwnership.SubmitDemoRpc has 2 ProtocolMessageSchema golden rows … the lookup is
     first-match-wins, so every row after the first is unreadable"
```

The fixture is therefore planted at a real gap, not at a rule that already fired.
`--self-test`: **PASS rule-6w-message-golden-row-duplicate fired [A2-006]**, 46 assertions 0
failed. `test-boundary-fixtures.sh` (with `RG` set): 46 assertions 0 failed.

**C6 — the timeout bridge.** The landed `Update` did not "zero input after 250 ms": it
**fabricated a whole command** — zeroed move, all bits false, yaw from `transform.eulerAngles.y`,
**reusing `_lastServerCommandSequence`** — and enqueued it. Under the new validator that
fabrication is rejected as a duplicate, so the timeout path would have become a dead input path
reporting a rejection forever. **Removed, not wrapped.** The bridge is consumer-side input
zeroing (`_avatar.ClearExternalInput()`): no queue, no sequence, no transform read. The
`command_timeout` record is unchanged; its note now says what changed underneath it.

**Q3 — the lock stays, documented.** `SimCommandQueue`'s summary now names the two callers and
states that the thread-safety claim is **asserted by the type and unmeasured**, so a later bundle
that wants the lock gone has to measure rather than reason.

**Q4 — `CommandByteLimit` for a bad schema header stays**, and the decoder's comment names the
conflation so a trace reader is not surprised. The registry is append-only; a distinct code is
cheap to add later and impossible to remove.

**Q6 / Q7 — both PROPOSED-UNMEASURED and marked in the code.** `MaxWeaponSlot = 8` is headroom
against a three-weapon kit. `FutureTicks = 8` still cannot be settled from archived evidence
*because commands carried no tick before this bundle* — D-1 is what makes the
`(commandTick − serverTick)` distribution measurable, and **D-2 must produce it**.

**The D-1 TICK BRIDGE, recorded because it is the part a reviewer should look at hardest.** The
client stamps a monotonic 60 Hz counter advanced by ELAPSED PERIODS (not by sends — counting sends
lets a hitching client fall permanently behind and every later command reads stale). The server
rebases once, on the first accepted packet's newest command, and **never slews**:
`simTick = commandTick + (firstServerTick − firstCommandTick)`. Two accepted consequences: rate
drift between two wall clocks over a long match, and a base established one tick late if the
client hitches at connect. Both are what D-2's `ClientTickEstimator` slew exists to remove.

---

## 6. Gates

| Gate | Verdict |
|---|---|
| A2 (`check-simulation-boundary.sh`) | **seven rules ZERO; A2-006 = 4** — the expected staged shape: 2 × "governed struct with no golden vector row" (PlayerCommand, PlayerCommandPacket), 1 × "SubmitInputRpc … the message changed shape", 1 × "the surface changed and the version moved to 8, but the golden vectors are byte-identical". Clears when the operator runs the apply script. |
| A2 `--self-test` | 46 assertions, 0 failed — including the new `rule-6w` |
| `test-boundary-fixtures.sh` | 46 assertions, 0 failed (`RG=Tools/session/rg-shim.sh`) |
| Roslyn ratchet (`boundary check`) | the same **2** pre-existing findings (`PlayerAvatar.cs`, `SkyDirector.cs`, SIM001) — **no third** |
| `Tools/evidence/registry.py` | exit 0; reason codes 46, trace events 44 |
| `Tools/content/tsv_lint.py` | `{"verdict":"clean","count":0}` |
| Compile (`unity-batch.sh EmitProtocolGoldenVectors`) | `{"verdict":"pass", …}` — four candidate vectors emitted at 14/14/61/61 bytes |
| EditMode / PlayMode | see §7 |

---

## 7. Evidence — and the filter that is NOT used

**Full suites only. No MCP filters.** A filtered `run_tests` matching nothing reports "0 failed",
and `get_test_job`'s shape yields `total 0` and a bogus reddiff `SAME`. The red set is pulled by
reflection off `job.Result` because the failure list is capped at 25 even in memory.

### Suites — full, unfiltered, nonzero

| Mode | Job | Total | Passed | Failed | Skipped |
|---|---|--:|--:|--:|--:|
| EditMode | `6da416dee58f4547bc25a0f05b1a030a` | **601** | 563 | 30 | 8 |
| PlayMode | `db560f60dbf84eb9bd7b2d1d9f01e926` | **56** | 53 | 3 | 0 |

D-1 added 60 EditMode tests (541 → 601). The 8 skips are `D1CommandGoldenVectorTests`, which
**ignores itself by name** while the v8 rows are staged rather than passing on an empty row set.

**Red sets pulled by REFLECTION off `job.Result`**, because the runner caps `failures_so_far` at
25 and the capped view showed 25 of 30 — a capped view is not a red set.

**Verdict against the pre-D-1 CONTROL runs** already in `Artifacts/test-ledger/`
(`20260807T021755Z-EditMode`, `20260807T021924Z-PlayMode`):

```
EditMode   control 30 red · now 30 red · NEW = []  · FIXED = []
PlayMode   control  5 red · now  3 red · NEW = []  · FIXED = [C4ShippingSceneBindPlayModeTests
                                                              .TheSceneAuthoredDynamicsAreAdoptedNotGuessed,
                                                              DemoLoopTests.MenuPlayDeathRespawnReturnReplay]
```

`reddiff.py` reports **REGRESSED against `expected-failures.tsv`** for 7 rows — 6 EditMode
(`JetpackVisualTests` ×2, `RibbonTrailTests` ×3, `StaticResetTests.EveryMutableStaticInThe…`) and
1 PlayMode (`MovementTests.Jetpack_GroundedHold_LiftsOffQuickly`). **Every one is already red in
the control run at the base tree** and belongs to the user's uncommitted jet-FX / ribbon work.
**Reported, not blessed** — blessing another lane's red is not this bundle's to do, and the ledger
row would carry a false owner.

### Fuzz — against the REAL codec

`PlayerCommandFuzzTests`: 100 000 seeded random payloads through
`PlayerCommandPacketCodec.TryDeserialize` (no test double), asserting zero exceptions, a non-`None`
code on every refusal, and that `CommandNonFinite` never appears; plus every length 0..122 refused
by `CommandByteLimit`, every one of the 256 slot bytes classified, and 25 000 structured payloads
whose ACCEPTED results all dequantize inside their declared ranges.

### The live half — TWO-PROCESS, never host mode

Fresh `Builds/Mac/Tarsiege.app` (build job `build-53365ed81c`).

**1. Acceptance arithmetic — `Artifacts/d-1-two-process` (clean, 62 s).**

```
client  command_sent      3694
server  command_accepted  3695
server  command_rejected 11079   ← ALL command_duplicate, and 11079 = 3693 x 3 EXACTLY
```

Every packet's three redundant copies are recognised and refused; exactly one new command is
accepted per packet. Under the pre-D-1 collapsing drain three of four would have been discarded
*and counted as applied*; under batch replay four would have been applied.

**2. The impaired case — `Artifacts/d-1-two-process-impaired` (150 ms delay, 40 ms jitter, 8 %
loss, 45 s).** 2643 client ticks → **2634 accepted (99.7 %)** at 294 ms average RTT; 7160
`command_duplicate`, zero `command_stale`. §C2 redundancy recovering a lossy link — the
`impaired-150` regression's own subject.

**3. THE SWITCH ROUND TRIP — `Artifacts/d-1-b1-switch/runs/clean-20-01` (B1 course-combat, two
clients).**

```
client-1  b1_switch_intent   t=30.0 slot 1 · t=34.0 slot 2 · t=38.0 slot 3 · t=42.0 slot 1 · t=46.0 slot 2
client-1  command_sent slots  {1: 2498, 2: 541, 3: 240}
server    b1_shot_fired       {Spinfusor: 12, Chaingun: 40}
```

The default kit is Spinfusor / Chaingun / RepairTool. **The client asked for slot 2 and the
authority fired slot 2's weapon** — networked weapon switching working end to end, which is the
demo residual R24 recorded and R26 authorized closing. Slot 3 is RepairTool, a beam that raises no
shot record, and correctly produces none.

**4. THE RETIREMENT, OBSERVED.** `duplicate_or_out_of_order` occurs **ZERO** times across all five
trace files (`d-1-two-process` ×2, `d-1-two-process-impaired` ×2, `d-1-b1-switch` server +
2 clients). Every rejection carries a successor code: `command_duplicate`, and in the two-client
B1 run also `command_future` and `command_byte_limit`.

**5. The fire-tap claim.** Its deterministic form is
`SimCommandQueueTickDrainTests.AFireTapInsideABurstIsAppliedExactlyOnce`, which asserts one applied
fire LEVEL and exactly one DERIVED pressed edge over the applied sequence. Its live form is the
acceptance arithmetic in (1): a redundant copy is never applied, so a tap inside a burst cannot be
multiplied, and the 1:1 sent-to-accepted ratio over 3694 packets is that property measured.

### Two measured findings handed to D-2 — reported, not fixed

The B1 run produced **456 `command_future`** and **786 `command_byte_limit`** rejections.

- `command_future` is exactly what a rebase with **no slew** produces, and is the argument for
  D-2's `ClientTickEstimator` stated in data rather than in prose.
- `command_byte_limit` says the PROPOSED-UNMEASURED byte budget (8192 B/s against a 3660 B/s
  steady state) is being hit by real two-client traffic.

Both knobs are marked PROPOSED-UNMEASURED in the code. **D-1 is what makes the
`(commandTick − serverTick)` distribution measurable at all** — no archived trace contained it,
because commands carried no tick.

---

## 7bis. ARM VERIFICATION — the goldens are blessed and the fixture is live

Run 2026-08-07 at `0576a5f`, **v8 FROZEN** (history row 8, `golden_sha256` **ec3e64fd…a137088**,
A2 all eight rules **ZERO**). Full EditMode suite in batch
(`-runTests -testPlatform EditMode`, no filter), NUnit3 XML at `Artifacts/d-1-arm/editmode.xml`.

| | staged (pre-append) | armed (post-append) |
|---|--:|--:|
| total | 601 | **601** |
| passed | 563 | **570** |
| failed | 30 | **30** |
| skipped | 8 | **1** |

**The delta is exactly the arm and nothing else: +7 passed, −7 skipped.** All seven
`D1CommandGoldenVectorTests` now RUN and PASS against the blessed rows —
`EveryVectorIsExactlyItsCodecByteSize`, `TheDefaultCommandDecodesToTheZeroState`,
`TheExtremesCommandCarriesEveryBoundaryField`,
`ThePartiallyOccupiedPacketDecodesAndItsSpareSlotsAreZero`,
`TheFullPacketCarriesAStrictlyDecreasingBurstAndAChangingWeaponIntent`,
`TheNewCodecSizesDoNotCollideWithTheExistingOnes`, and
`ReEncodingEveryGoldenReproducesTheBlessedBytes`. The fixture's `Assert.Ignore` guard is
therefore discharged by measurement rather than by assumption: it ignored itself while the rows
were staged and went live the moment they landed.

**Red set BYTE-IDENTICAL to the staged run — 30 = 30, NEW = [], FIXED = [].**

**The one remaining skip is NOT ours.** It is
`UiSkinTests.SkinLibrary_WhenManifestUnavailable_LeavesElementBackgroundUnset`, a pre-existing
`Ignored` that predates this bundle. The expectation of "skips 8 → 0" was one high: the arm
retires exactly the seven ignores this bundle created, and 8 − 7 = 1.

`reddiff` still reports `REGRESSED` against `expected-failures.tsv` for the same **6 inherited
EditMode rows** (jet visuals, ribbon trails, runtime statics) — unchanged from the staged run,
already red at the base tree, belonging to the user's jet-FX work. **Reported, not blessed.**

## 8. For the operator

`bash Tools/session/apply-v8-history.sh --check` reports `ready` and **writes nothing** — proven:
`md5` of `protocol-vectors.tsv` and `protocol-history.tsv` identical before and after
(`68d383d78f74acc9692e02657b330450`, `b1684825cf0f29874267094b05c2ddde`).

`BASE_COMMIT` is the sentinel `__SET_AT_REVIEW__` and must be stamped at review time — either by
editing the constant or by exporting `TARSIEGE_V8_BASE`. Unstamped, it **voids**:
`{"verdict":"void","message":"BASE_COMMIT is not a hex commit id …"}`, exit 2. The guard never
mentions the sentinel (it tests the value's SHAPE), so a global
`sed s/__SET_AT_REVIEW__/<sha>/g` cannot destroy the check it protects — the v6 stamping lesson,
kept structural.

**The note is written via a QUOTED HEREDOC** (`<<'EOF_NOTE'`). At v7 the note was a
double-quoted string containing a backtick pair, the shell ran it as command substitution, and
history row 7 landed with a word missing. Inside a quoted heredoc nothing expands at all, so what
a reviewer approved is what lands.

**What the script does that no previous one did:** it REPLACES a golden row in place. Refuses if
the `SubmitInputRpc` row is absent (this is not an append) or appears more than once; re-derives
`hex` and `inputs` from `--print-surface` rather than transcribing them; substitutes in place
preserving row order; asserts **exactly one line differs** and **five are written** (1 replacement
+ 4 appends); and asserts `golden_sha256` **MOVED**, inverting v7's invariance assertion. It also
refuses if `MissingCommandPolicy` reaches the surface.

---

## 9. What D-1 deliberately did NOT do

- **No `MissingCommandPolicy`, `MissingCommandResolver` or `ClientTickEstimator`.** D-2's. Map §5
  gains a **sixth annotation** recording that D-2 therefore acquires a protocol dependency and
  **stops being lane-free** — the second time a "lane-free by design" claim has died to the rule
  that a compile-time constant in the Simulation assembly IS a surface atom.
- **No `SimPlayerCommand` in `config.tsv`.** Q2 settled the other way: the clause needs a codec,
  and a second serialization of the same input would carry its own golden and its own drift. The
  coverage is bought by `PlayerCommandTotalityTests` instead — total in both directions, with the
  two non-1:1 mappings (`Buttons` fan-out, server-supplied `Entity`) named as exemptions.
- **No deletion of `_replicatedHealth`, the armour derivation, or the rest of the R24 mirror.**
  D-6's, per R26.
- **No lock removal in `SimCommandQueue`.** Q3: not on the strength of "very likely unnecessary".
- **No new §C13 code for a bad schema header.** Q4: append-only registry, so a guess is permanent.
- **No prediction, no correction payload, no divergence harness.** D-3's.
