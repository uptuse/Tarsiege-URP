# phase-d-2 — clock sync, missing-command policy, and the two D-1 measurements

**Proposals-first, per charter §2 (`docs/proposed/phase-d-pre/CHARTER.md`). Review input, NOT an
implementation licence. Zero `Assets/` changes were made producing this package.**

Written 2026-08-07 against the landed tree at **`0576a5f`** — protocol **v8 FROZEN**, D-1's
command wire appended as history row 8, `surface_fingerprint d9a40d1cf64bea87`,
`golden_sha256 ec3e64fd…a137088`, A2 all eight rules ZERO.

| File | What it is |
|---|---|
| [`BUNDLE_PLAN.md`](BUNDLE_PLAN.md) | the plan, the atom enumeration, the version argument, and seven open questions |
| [`MissingCommandPolicy.cs.proposed`](MissingCommandPolicy.cs.proposed) | the enum + `MissingCommandResolver`, designed against the LANDED tick-keyed drain and the consumer-side zeroing bridge it replaces |
| [`SimClockSync.cs.proposed`](SimClockSync.cs.proposed) | `ClientTickEstimator`, re-anchored against D-1's rebase-once bridge and argued from D-1's measured 456 `command_future` |

## Read this before scoping D-2 from the execution map

`MULTIPLAYER_B2_D_EXECUTION_MAP.md` §D-2 (map:522-577) **predates D-1** and is wrong in three
places that matter. `BUNDLE_PLAN.md` §1 is the correction table. In short:

- `CommandAcceptanceWindow` and `TickWindow` **landed at D-1**. D-2 adds neither; it MEASURES the
  window's future half and re-tunes a constructor argument, which spends no atom.
- **"Lane-free by design" is dead.** Map §5's sixth annotation: `MissingCommandPolicy` is a
  protocol-visible enum in the Simulation assembly, so **D-2 spends a version**.
- The missing-command policy no longer replaces a **fabricator** (D-1 deleted it) — it replaces a
  **bridge**, and that bridge is already one of the policy's two arms.

## ⚠ THE TWO NUMBERS BELOW WERE RE-DERIVED AND BOTH REATTRIBUTED

**Read `BUNDLE_PLAN.md` §3 before citing either.** Discharging condition C-D2-1 (localize the
byte limit BY DATA) showed that **456 `command_future` and 786 `command_byte_limit` are the same
event**: the server's simulation host latched fatal on `commit.victim_unresolved` at t ≈ 48.71 s,
the authoritative tick stopped, the window froze (→ future) and `GrantThrough` stopped granting
(→ byte_limit, 1.119 s later, predicted to within 0.35 ticks). The client's stamp is flat to
±0.5 ticks across the whole run. **There is no drift in this evidence**, the byte budget was never
the constraint, and the numbers below are kept only as the input the package was designed against.

## The two numbers this package was built on (superseded — see above)

D-1's two-process evidence produced the first real measurements this design has ever had.
`Artifacts/d-1-b1-switch/runs/clean-20-01` — B1 course-combat, two clients, clean link, ~75 s:

```
456  command_future     0  command_stale     →  the error is ONE-SIDED AND ACCUMULATING,
                                                not jitter. Drift correction first.
786  command_byte_limit                      →  8192 B/s against a 3660 B/s steady state
                                                should never trip. Leading hypothesis: a
                                                DEFECT in the grant site, not a low ceiling.
```

**A bundle that responds to the second by raising 8192 should be refused.** See §3.2.

## What D-2 owes and nobody else can pay

Q7's `FutureTicks = 8` has been PROPOSED-UNMEASURED since it was written, for a stated reason: the
`(commandTick − serverTick)` distribution *did not exist in any archived trace, because commands
carried no tick*. **D-1 put the tick on the wire and made it measurable.** §4 is the measurement
plan, with a pre-registered acceptance rule and a refutation outcome that is a valid deliverable.

## The disposition of the old package

`phase-d-ingress/CommandAcceptance.cs.proposed` said of itself that it was one file for review and
two files on apply — `PlayerCommandValidator.cs` → D-1, `SimClockSync.cs` → D-2. **D-1 applied its
half.** That file is now **SUPERSEDED-IN-PART** and is kept, not deleted: it is the review input
D-1 was judged against, and deleting it destroys the record of what was proposed versus what
landed. Its D-2 half is re-homed here, modernized against the tree that half will actually meet.
The argument for a new directory rather than growing `phase-d-ingress` is in `BUNDLE_PLAN.md` §0.
