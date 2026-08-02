# Owner prediction/reconciliation integration contract

## 1. One timeline and one integrator

The `SimulationHost` remains the only logical game-tick owner. Owner prediction does not create an
`Update` accumulator, detached motor, or alternate movement formula. On an owning client, only the
owner's actor is active for gameplay prediction; remote actors consume interpolation snapshots and
must remain inactive in movement systems. On a listen host, authority runs and prediction is off.

For each candidate game tick N, the host performs this outer sequence:

1. `ISimPreTickSource.Prepare(N)` outside the simulation pipeline.
2. On an owning client, sample current local intent, quantize it once, allocate the next 16-bit
   sequence, enqueue the command for N locally, and send the identical wire command with current +
   previous 3 redundancy. Never send a second new command for N.
3. Run the sealed pipeline once for N.
4. Capture post-tick owner state for N into the 128-tick fixed history.
5. Apply render interpolation/presentation offset; presentation never writes simulation state.

Step 2 is the zero-input-delay seam: network acknowledgement is not on the path from sample to local
movement. The observable gate is sample-to-first-predicted-motion ≤ one 60 Hz tick.

## 2. Tick and sequence domains

### Internal tick

`SimTick.Value` remains an unsigned 64-bit monotonic process tick. History, frontier, replay plans,
and effect keys use this full tick. No proposal narrows the C1 host clock.

### Wire tick

Commands and corrections carry the low 32 bits. The receiver expands them relative to a known
64-bit frontier with `PredictionSerialMath.TryUnwrapTick`. The signed delta is valid only inside the
half range and the caller additionally constrains it to its declared window. Ambiguous or out-of-
window values are coded rejections, never guesses.

### Sequence

Commands use 16-bit sequence numbers. `0` is a legal wrapped value; presence is represented by a
separate boolean. Newer/older comparison uses signed modular distance while all live windows are
well below 2^15. A raw half-range difference (`0x8000`) is ambiguous and rejected. Equality is a
duplicate. One shared `SequenceMath` implementation must replace the current `uint` predicates in
both transport and simulation code.

## 3. Bounded command lifecycle

The current newest-per-entity drain is replaced by two bounded concerns:

- **Ingress inbox:** thread-safe accepted commands from transport/local sampling. It is capacity
  bounded, stores target ticks, rejects duplicate `(entity, sequence)`, retains future commands, and
  never mutates avatar state.
- **Per-entity scheduled timeline:** at `AcceptAndValidateCommands`, move admissible inbox entries to
  target-tick slots, then apply exactly the command for the current tick. A missing slot invokes the
  D-2 policy: held values may repeat for at most the configured number of ticks; pressed edges are
  cleared on every synthesized repeat and are never synthesized.

Capacity is derived at composition from maximum peers, the inclusive future window, and four packet
copies; it is checked for overflow before multiplication. There is no global literal that silently
assumes two players. The client owner history has exactly
`SimulationProtocol.CommandHistoryTicks` slots (128). Replay is capped at
`SimulationProtocol.MaxRollbackTicks` (16).

Overflow policies:

- Local command inbox overflow is a local invariant failure: disable prediction and request a fresh
  baseline. Dropping the command would violate zero-input-delay/replay correspondence.
- Server ingress overflow drops the oldest replaceable command, emits `CommandQueueOverflow`, and
  lets the named missing-command policy decide the affected tick. It never applies the newest
  command early.
- History overwrite is normal only after 128 newer ticks. A requested rollback into an overwritten
  slot is `HistoryMiss` and follows hard-reset policy.

## 4. Correction ingress and reconciliation

An owner correction is unreliable replaceable state containing:

- 32-bit authoritative wire tick;
- 16-bit last accepted command sequence;
- authoritative movement schema version and `PlayerMovementState` payload;
- optional component digest only after the per-substep counter is removed from cross-peer digest
  equality.

The callback validates sender/direction, exact byte size, schema, finiteness, ranges, and tick unwrap,
then enqueues into a fixed correction inbox of `2 * MaxRollbackTicks` slots. When full, discard the
oldest correction and retain the newest; emit a coded overflow diagnostic. The callback never calls
`RestoreSimulationState`, moves a transform, advances the frontier, or emits gameplay effects.

At `AcceptAndValidateCommands` order `short.MinValue`, before normal command ingest:

1. Drain all pending corrections, discard duplicates/stale entries, and select the newest valid
   authoritative tick.
2. Find the predicted post-tick state for authoritative tick K.
3. Measure typed position, velocity, and branch-latch disagreement. Do not use
   `ExactStateHash` cross-process. Do not let the motor's per-substep counter force a mismatch.
4. Advance the received-authority frontier monotonically to K even when the divergence is inside the
   no-correction band. Advance command acknowledgement independently to the supplied sequence.
5. If inside tolerance, keep prediction and trim only data made safe by both frontiers.
6. If correction is replayable, restore the authoritative post-K state, rewrite history K, and replay
   K+1 through the last completed predicted tick. The normal current tick has not run yet and is not
   replayed.
7. If unreplayable, hard-reset as in §8.

Replay applies each recorded command directly to the command frame, then calls the existing sealed
pipeline from `PreSimulationTransactions` through `FinalizeStateHash` with
`SimulationExecutionMode.Replay`. It skips `AcceptAndValidateCommands`, `BuildSnapshots`, and
`CommitConfirmedEffects`. The same two registered `SimMovementSubstepSystem` instances call the same
`PlayerMotor.Tick` twice. A capture system rewrites the corresponding post-tick history slot.

## 5. Tolerances and presentation correction

Typed decisions are:

- **None:** position and velocity are within their soft bands and all behavior-changing latches
  agree.
- **ReplaySoft:** at least one soft band/latch differs, hard bands are not crossed, K exists in
  history, and rollback depth is 1–16. Restore/replay simulation exactly. Carry only the pre-restore
  render displacement in a bounded presentation offset that decays for a preregistered number of
  ticks.
- **HardSnap:** position is at/above the hard ceiling, velocity is at/above its preregistered hard
  ceiling, correction is invalid for replay, history/sequence correspondence is lost, or rollback
  depth exceeds 16. Restore authority, clear presentation offset, reset prediction state, and request
  a fresh baseline if necessary.

Any attachment, skiing, grounded, reattach-latch, or ground-exempt-latch disagreement forces at least
`ReplaySoft` even when position is tiny, because it predicts a different branch next tick.

No soft number is selected in this package. Position/velocity soft bands, velocity hard ceiling, and
blend ticks must be frozen in the D3 preregistration after B2-2/B2-3 output exists. The hard position
ceiling may not exceed the already frozen 2.0 m B1 discontinuity allowance. A B2 predicate quantum is
gameplay configuration and must pass the unchanged golden course; widening course tolerance to make
it pass is forbidden.

## 6. Confirmation and effects

There are three independent monotonic notions:

- `ReceivedAuthorityTick`: newest validated authoritative state received locally.
- `LastAcceptedCommandSequence`: newest owner command the server reports accepted.
- `CommittedEffectFrontier`: highest authoritative tick whose reliable events this peer may expose.

Receiving a correction may advance the first and acknowledge commands, but committed effects become
eligible only when their authoritative event record/baseline is present and its tick is no newer than
the received-authority frontier. Resetting to a baseline sets all three explicitly; none is inferred
from array emptiness or zero values.

Effect behavior:

| Layer | Prediction | Replay | Authority/confirmation |
|---|---|---|---|
| deterministic mutation | execute | execute | authoritative state wins |
| reversible artifact | create once under stable key | rebuild expected-key set; no duplicate visual | merge or cancel by key; timeout coded |
| speculative local cue | play at most once | suppress | never repeat on confirmation |
| committed effect | record only | suppress delivery | emit once when authoritative and ≤ frontier |

The ledgers are fixed-capacity. They never evict an unconfirmed committed key because eviction could
turn retransmission into a duplicate. Capacity exhaustion disables prediction/requests a baseline
and reports `EffectLedgerCapacityExceeded`. On hard snap/reconnect, reversible artifacts older than
the baseline are cancelled, speculative-cue keys older than retention are dropped, pending committed
events older than the new baseline are discarded according to the received baseline, and the
frontier is explicitly reset.

## 7. Diagnostics

Every correction attempt produces one structured record, including no-op and rejection paths:

- diagnostic code and correction kind;
- entity, authoritative tick, local completed tick, and last accepted sequence;
- correction-inbox depth/overflow count and history oldest/newest/count;
- rollback depth and replayed tick count;
- position error, velocity error, and branch-disagreement bit mask;
- received-authority and committed-effect frontiers;
- predicted exact hash (same-process diagnostic only), component type/schema, and typed field errors;
- presentation offset before/after and hard-reset reason;
- replay CPU time measured outside pure simulation plus prediction+network frame cost.

Required counters include: commands sampled/sent/applied/missing/repeated/rejected by reason; duplicate,
stale, future, rate, byte and queue rejects; corrections received/no-op/soft/hard/rejected by reason;
ticks replayed; max rollback; baseline requests; artifact merge/cancel/timeout; cue suppression; event
duplicate suppression; ledger capacity; and server tick overrun.

`PlayerMovementState.SimulationTick` must not appear as a cross-peer mismatch until its semantics are
fixed. Reports call it `integrator_step_count` if retained.

## 8. Failure policies

| Failure | Required response |
|---|---|
| malformed/non-finite correction | reject before queue; coded counter; bounded abuse policy may disconnect |
| correction from wrong sender/direction | reject and count as protocol violation |
| stale/duplicate correction | idempotent discard; frontier never regresses |
| future or ambiguous wire tick | reject; repeated violations trigger bounded resync/disconnect policy |
| correction inbox overflow | discard oldest replaceable correction, keep newest, code overflow |
| history miss or rollback >16 | hard snap/reset; request baseline; count against hard-snap budget |
| local command queue overflow/gap | disable prediction, zero pressed edges, request baseline |
| restore validation failure | do not mutate; disable prediction and request baseline; disconnect if recovery budget expires |
| exception after restore/replay begins | restore the validated authoritative snapshot, clear history/effects, disable prediction; never continue from partial replay |
| effect ledger capacity | never evict unconfirmed key; disable prediction/resync and report |
| repeated server overrun | §C2 terminal path: metrics, shed non-gameplay work, stop admissions, bounded match abort |
| baseline recovery exhausted | disconnect with a defined reason; never loop unbounded requests |

Hard reset is not hidden inside smoothing. It resets command/history/correction queues, presentation
offset, reversible artifacts, and frontiers to the supplied baseline; pressed actions are cleared.

## 9. Golden and latency validation

Before target-build evidence:

1. Pure EditMode serial/wrap, fixed-ring, history, tolerance, frontier, effect, and failure tests.
2. Same-process capture → mutate → restore with field-naming failure diagnostics.
3. Golden tape restore at grounded, airborne, carve, and post-detach K values; replay to N reproduces
   the uninterrupted exact hash sequence in the same process.
4. `FixedStepEquivalenceTests`, `MovementTests`, `ArmorTierTests`, and attachment tests remain green.
5. Owner sample for N is applied before movement substep 1 of N; pressed edges execute once even when
   the packet carries four redundant commands and replay crosses the action tick.
6. Correction callback mutation guard proves no transform/state/effect changes before acceptance.

Target evidence uses one dedicated server and two standalone clients, never host. It repeats the B1
eight-condition matrix and names `impaired-150` as a regression. A later owner must freeze and hash
the D3 preregistration before the first counted run. Manifests record commit, dirty flag, executable
hash, Unity version, preregistration hash, topology, impairment, and fresh-process repetition
identity.
