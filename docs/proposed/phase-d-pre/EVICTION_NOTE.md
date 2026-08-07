# D-pre — the phantom-kill-feed eviction mechanism: the choice, argued

Owed by [`CHARTER.md`](CHARTER.md) §2 ("the redesign is precisely the phantom-kill-feed
eviction mechanism … composed WITH the landed log — a parallel ledger is rejected on sight")
and §5 precondition 1 (D-pre, blocks D-3). `ReplayEventGate.cs.proposed` is not recreated:
its premise is falsified, because C4's `CommittedEventLog` plus C5's frontier-gated `Promote`
**are** the layer × execution-mode emission rules, landed and load-bearing.

## The defect, restated from the tree rather than from memory

Board queue item 5 states it exactly, and the code agrees:

- `CommittedEventLog.Promote()` is **purely time-gated** — `_pending[i].Key.Tick > _frontier`
  and nothing else.
- The log is **not rolled back**. `SimFieldClass.Presentation` on every field is deliberate
  and correct (a captured-and-restored log would re-record a replayed event and double the
  kill feed), but it means a rollback moves simulation state and leaves the log untouched.
- **No eviction API exists.**

So a rollback that discards a predicted death does **not** discard the `ObjectDestroyed`
already recorded for it. The event sits pending, the frontier passes its tick, and it
promotes. The kill feed fires for a death that did not happen.

Latent today — the demo is server-authoritative, and on the server the frontier is the
executing tick, so nothing predicts and nothing rolls back. It stops being latent the moment
D-3 lands prediction, which is why the charter puts it in D-pre while the C5 context is fresh.

## The two candidates

### (A) Authority-only layer-3 recording

Refuse to `Record` at all unless `context.Authority == Server`. A predicting client never
holds a pending layer-3 event, so no mispredicted event can promote.

**Why it is not enough.** It does not solve the problem; it removes the feature. §C5 makes
death layer 1 *precisely so that a client can predict it* — "a client that must wait for
authority before showing a kill feels like a different game" (`DeathCommitment.cs` header).
Under (A) the local player's own kill feed waits a full RTT, and every local cue that rides
`ObjectDestroyed` waits with it. It also leaves the log's own contract asymmetric: the
structure would carry a frontier, a retention window and a dedup ring that only one peer role
ever exercises, and the untested branches on the client are where the next defect hides.

It is, however, the correct **fallback** if (B) is ever shown unsound, and it is one
condition at one call site. Recorded, not chosen.

### (B) Pending-event eviction over the rolled-back range — CHOSEN

`ReconciliationPlan` produces a restore tick and a replay range; the same call that rolls
simulation state back evicts every pending event whose key tick is **after** the restore
tick. The replay then re-records whatever the corrected history actually produces.

**Why this is the composed answer and not a parallel ledger.** It adds one method to the
landed `CommittedEventLog` and touches nothing else: no second structure, no shadow copy of
pending events, no second frontier. The log stays the only thing that knows what is pending.

## The subtlety that makes or breaks it: the dedup key must be released too

This is the part a naive implementation gets wrong, and the reason this note exists before
the code.

`Record` registers the event's `SimulationEventKey` in a tick bucket **before** queueing it,
and `TryRegisterKey` returns `DuplicateSuppressed` for any later event with the same key,
type and payload digest. That is exactly right for retransmission and replay — it is
at-most-once doing its job.

But if eviction drops the pending event and **leaves the key registered**, then the replay
that re-runs the corrected tick re-records the event, the log recognises the key, suppresses
it as a duplicate, and the event **never promotes at all**. The mispredicted kill feed is
fixed by silencing the real one. That failure is worse than the defect, and it is invisible:
no error, no counter, one missing line.

So eviction must do both: drop the pending entry **and** release its key entry, decrementing
`_retainedKeyCount` and compacting the bucket. The test below asserts both halves — that the
mispredicted event never promotes, and that a legitimately re-recorded one still does. A test
that asserted only the first would pass against the broken implementation.

## Scope boundaries, stated

- **Ready events are NOT evicted.** Once an event is promoted it is at or behind the
  frontier, and a rollback never targets a tick before the frontier (`DeathCommitment`'s
  safety argument, and the same reason `CanCommitDespawn` refuses ahead of it). Evicting
  ready events would mean un-committing history, which is `ResetToBaseline`'s job and says so
  in its name.
- **The frontier is not moved.** Eviction is about what is pending, not about what is
  acknowledged; a mechanism that touched both would be two changes wearing one name.
- **No new reason code, no new metric ID, no new const.** Eviction reuses
  `SimulationEventMetrics.KeysTrimmed` for the released keys — the same meaning the trim path
  already gives it — and returns a count rather than inventing a `CommittedEventDecision`
  member. `SimulationEventCodes` and `SimulationEventMetrics` are protocol-visible and
  append-only; D-pre spends **zero atoms** (charter §3), so anything that would have needed a
  new member is a signal the design is wrong.
- **Nothing calls it yet.** D-pre lands the mechanism and its proof; `ReconciliationPlan`
  (D-3) is the caller. A mechanism with no caller is the correct shape here — the charter
  puts this in D-pre *because* D-3 must be able to assume it, not because D-3 exists.

## The proof this note commits to

`C5CommittedEventEvictionTests`, EditMode, no Unity dependencies:

1. Record layer-3 events at ticks ahead of the frontier; assert they are `Pending` and that
   `PendingCount` is non-zero (a zero-count assertion proves nothing).
2. Evict over the rolled-back range; assert the returned count and that `RetainedKeyCount`
   dropped — the key half, not just the queue half.
3. Advance the frontier **past** their ticks and `Promote`; assert `ReadyCount == 0` and that
   a drain yields nothing. **This is the phantom-kill-feed assertion.**
4. Re-record one of them (the corrected replay's legitimate event) and advance the frontier;
   assert it **does** promote and drains exactly once. **This is the assertion that fails
   against the naive implementation.**
5. Assert eviction leaves events at or before the restore tick alone, and leaves already-ready
   events alone.
