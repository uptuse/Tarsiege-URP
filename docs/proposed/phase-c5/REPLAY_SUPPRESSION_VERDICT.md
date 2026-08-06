# `ReplaySuppression.cs.proposed` — the file dies. Here is the evidence.

Frontier ruling **R20(1)**: *"ReplaySuppression must state what it adds beyond
CommittedEventLog — if nothing, it dies as a file."*

**It adds nothing. It is not written.** All four §C5 layers are already enforced by landed
C4 code, in the place each decision belongs, and a second table asserting the same rules
would be a competing authority over one decision — the shape of bug where two mechanisms
agree in every test and disagree in production.

## What the plan asked for

MIGRATION_PLAN §4.4: one pure function over `(layer, executionMode, authority,
alreadyEmitted)` → `Admit | Suppress(code)`, because "the four layers have four *different*
rules, and three of them are not 'skip on replay'".

The reasoning is right. The implementation already exists.

## Where each layer is actually enforced today

| Layer | §C5 rule | Landed enforcement | Verdict |
|---|---|---|---|
| **1** `DeterministicMutation` | must **always** run | `SimulationEventRouter.Emit` **rejects** it: *"Layer 1 is a mutation, not an event. Something recorded state change as a message; that is a design error at the call site."* Counted as `EventsRejected` with `WrongLayer`. | Stronger than a table. A table would say "admit"; the router says "you are in the wrong place", which is the actual bug. |
| **2a** `ReversiblePredictedArtifact` | run, be **cancellable** | Queued to the router's `_artifacts` ring; cancellation is `PredictedArtifactRegistry` (`MaxPredictedArtifacts`, `PredictedArtifactTimeoutTicks`, `CancelPredicted` / `MergePredicted` lifecycle kinds). | Covered, with a timeout the table never had. |
| **2b** `SpeculativeLocalCue` | run **once ever**, never again, including on confirmation | Router suppresses on `SimulationExecutionMode.Replay` with reason `event.cue_suppressed_on_replay` and a `CuesSuppressed` counter; at-most-once is the cue-key ledger (`MaxLocalCueKeys`, `LocalCueRetentionTicks`), proven by `C4LocalCuePumpTests.ADuplicateKeyCueIsSuppressedNotPlayedTwice` and `.ReplayedTickDrainsNothingAndTheCueSurvivesForTheNextLiveTick`. | Covered, and the second test is precisely the "never again including on confirmation" case. |
| **3** `CommittedEffect` | **only** after confirmation, once under replay **and** retransmission | `CommittedEventLog.Record` + `Promote`. Its own comment: *"a rollback replays from the last confirmed state forward, so every replayed tick is strictly AHEAD of the confirmation frontier … So 'never during replay' falls out of the frontier gate rather than needing a mode flag to enforce it."* | **Structurally** covered — and the structural version cannot be forgotten at a call site, which a mode flag can. |

## The §C13 reason codes the plan wanted

Already registered as `SimulationEventCodes`: `WrongLayer`, `DuplicateSuppressed`,
`KeyTypeConflict`, `StaleBeforeBaseline`, `OutsideRetentionWindow`, `BeyondFutureWindow`,
`ZeroActionSequence`, `UnknownStream`, `ZeroStreamSequence`, `ZeroEventType` — plus the
router's `event.cue_suppressed_on_replay`. The plan's "three are new" is stale.

## Why writing it anyway would be worse than not

1. **Two authorities, one decision.** The router already branches on `Layer`. A
   `ReplaySuppression.Admit(...)` consulted *before* that branch means every layer rule is
   stated twice, and the day they disagree the symptom is a missing kill-feed line.
2. **It would move the fingerprint for nothing.** Under R17's deferral that cost is
   deferred, not free — every atom it added would need a licensing line in
   `FINGERPRINT_LEDGER.md` justifying a constant that duplicates an existing rule.
3. **The one thing a table would add — an `authority` axis — is not a suppression
   question.** Whether a peer may *commit* is `DeathCommitment.CanCommitDespawn` and the
   log's frontier; whether it may *emit* is the layer. Folding authority into a
   suppression table would put the C5 reversibility argument in two files.

## What survives from §4.4

One sentence, which belongs in the plan rather than in code: **"emitted once" is
at-most-once locally under replay AND retransmission — two mechanisms, one predicate** —
and the landed split honours it exactly (cue ledger for local, frontier + key retention for
committed). Recorded here so the insight is not lost with the file.

## Pre-declared fingerprint atoms

**NONE.** This file is not written; nothing moves.
