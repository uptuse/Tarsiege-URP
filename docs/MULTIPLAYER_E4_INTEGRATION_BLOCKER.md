# E4 load-driver production integration blocker

**Status (2026-08-14, superseding the original below): the seam LANDED at `ea4082da`; the five
required tests all hold; binding E4 as scale evidence remains blocked, for a different reason.**

What changed: the "smallest safe unblocking change" described in §"Smallest safe unblocking
change" was implemented — `SendOneCommand` selects a builder and both producers join one
`SubmitBuiltCommand`, which remains the sole owner of history, prediction submission,
`command_sent`, packet construction and the RPC. Requirements 1–5 below are met; 2, 3 and 5 were
added at landing. Two defects found while reviewing the seam were fixed in the same change: the
driver tick was read from whichever clock was reachable rather than the one that gated the send
(which could throw out of an NGO callback, including on NGO's own 200 ms hard reset), and the
duplicate-tick early return happened *after* the tick was minted, burning a `ClientTickEstimator`
slew step on a command that was never sent. `LoadDriverCadence` owns the translation and counts
every rebase.

**What is still blocked, and it is not the boundary.** E4 may not be reported as scale evidence:

1. The frozen B1 archive (`Artifacts/multiplayer-b1-final-20260801-r7`) is **absent from this
   workspace** and `Artifacts/` is gitignored, so the equivalence replay that would retire
   `B1ScenarioCoordinator` cannot be run at all. `LoadDriver.LegacyB1RetirementBlocked` is still
   `true` and its test still pins the coordinator's existence — see §"B1 retirement remains
   blocked", which stands unchanged.
2. No target-build executable and no two-process or native run exists. Host mode is not evidence
   (`Assets/Scripts/Networking/CLAUDE.md`), and nothing here licenses a bandwidth or scale claim.

Everything below this line is the original 2026-08-14 blocker record, kept as written.

---

**Status:** core landed; production binding blocked without changing the existing owner command
boundary. No adapter was added because every adapter possible from `Networking/Evidence` alone
would either bypass the human ingress path or cease to emit the driver's `PlayerCommand`.

## Existing human command path

`Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs` owns the whole client command mint in
one private method:

1. `OnClientNetworkTick` calls private `SendOneCommand` once per NGO network tick.
2. `SendOneCommand` privately obtains the stamped tick from `NextCommandTick` and increments private
   `_nextCommandSequence`.
3. It samples human input, or the legacy `_synthetic*` float/boolean fields, and constructs the
   quantized `PlayerCommand`.
4. It pushes that exact value through private `PushSendHistory`.
5. It submits the exact value to owner prediction.
6. It records `command_sent` and sends a `PlayerCommandPacketMessage` through private
   `SubmitInputRpc`. Server-side `PlayerCommandIngress.Submit` then performs the shared validation,
   budget, acceptance-window, deduplication and authoritative simulation enqueue.

There is no package-visible or evidence-visible method at step 4 that accepts an already-quantized
`PlayerCommand`. `PlayerCommandIngress.Submit` is a server receive seam, not a client send seam.

## Why the available hooks are not a valid adapter

- `SetSyntheticCommand(Vector2, bool, bool, bool, float, float, byte, byte)` is an intent override,
  not a command enqueue. It drops the driver's tick and sequence, dequantizes integer fields back to
  floats, and is sampled later by `SendOneCommand`. A render-frame call is therefore not evidence
  that one driver command entered one network tick.
- `SetSyntheticWeaponSlot(byte)` has the same deferred-sampling issue and does not carry the rest of
  the command.
- `OwnerPredictionController.SubmitCommand(in PlayerCommand)` reaches prediction only. Binding E4
  there would bypass packet history, the RPC, server validation, rate limits, deduplication and the
  authoritative queue.
- Constructing `PlayerCommandPacketMessage` in an evidence component cannot call the private RPC.
  Adding a second RPC would violate the E4 gate by creating a second validation/send path.
- Reflection against `SendOneCommand` would still sample the legacy fields rather than enqueue the
  driver's command, and is not an acceptable production boundary.

## Smallest safe unblocking change

Refactor `NetworkPlayerOwnership` so both human and evidence producers supply an already-quantized
command to one owner-side command-send method. That single method must remain the sole owner of:

- tick/sequence minting or exact validation of supplied tick/sequence;
- redundancy history;
- owner-prediction submission;
- `command_sent` evidence;
- `PlayerCommandPacketMessage` construction; and
- the existing `SubmitInputRpc` call.

The preferred shape is an internal command-builder seam invoked *inside* `SendOneCommand` after
`NextCommandTick` and sequence minting. It receives the canonical tick and sequence and returns one
`PlayerCommand`; human input and `LoadDriver` become alternative builders, while all post-build
behavior remains byte-for-byte common. The seam must be selected once per owner session, never
polled alongside the human producer.

Required tests before binding E4:

1. A human-built and load-built command both traverse the same post-build method and the same RPC.
2. One NGO network tick produces exactly one history insertion, one prediction submission and one
   packet send for either source.
3. The command entering history, prediction and packet slot C0 is value-identical.
4. Duplicate render frames do not mint commands; tick wrap and sequence wrap remain exact.
5. Server ingress reports identical validation/rate-limit outcomes for human and load sources.

This refactor is runtime composition work and cannot be truthfully implemented in
`Networking/Evidence` alone.

## B1 retirement remains blocked

`B1ScenarioCoordinator` must remain until the frozen B1 archive can be replayed against the common
builder seam and its recorded verdict reproduced. That archive reproduction is unavailable in this
workspace. Removing B1 now would erase the only runnable producer before replacement equivalence is
measured; keeping it does not authorize a native E4 scale claim.
