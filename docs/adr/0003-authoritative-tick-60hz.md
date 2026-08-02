# ADR-0003 — 60 Hz authoritative tick with two 120 Hz movement substeps

**Status:** Decided · 2026-08-01
**Contract:** [§C2](../MULTIPLAYER_DESIGN.md)

## Context

Earlier plan revisions used "tick" to mean three different things at once: a 120 Hz motor step, a
60 Hz command rate, and a 30 Hz snapshot interval. Derived windows became internally impossible —
"15 ticks of rewind history, 200 ms" is 125 ms at 120 Hz, not 200. The server CPU budget was also
stated against the 8.33 ms substep, where the p99 allowance already missed the deadline.

`PlayerMotor` runs a fixed 120 Hz accumulator, and the ski surface constraint is tuned against that
integration rate.

## Decision

One authoritative game tick at **60 Hz (16.67 ms)**. Movement integrates in **two 120 Hz substeps**
per game tick. Every history, window, and budget in the contract derives from the §C2 rate table,
and no other document may redefine "tick."

Held input applies to both substeps; a pressed edge is consumed once, at a named pipeline stage.

## Consequences

- Server CPU budgets are stated against 16.67 ms, so the p99 allowance is meaningful.
- Rollback of N game ticks re-simulates 2N movement steps. Budgeted, not free.
- The substep schedule differs from the render-rate accumulator the ski tuning was authored against,
  so it must be validated rather than assumed.

## Evidence that would falsify it

The golden ski course failing to reproduce within tolerance under two fixed substeps — travel time,
peak speed, or the attach/detach/reattach sequence. Validation is scheduled in Phase A1; until it
passes, this ADR is provisional in practice even though the timebase itself is settled.
