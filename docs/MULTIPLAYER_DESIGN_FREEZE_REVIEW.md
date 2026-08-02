# Multiplayer Design Freeze Review

**Reviewed:** 2026-08-01  
**Documents:** `MULTIPLAYER_DESIGN.md` and `MULTIPLAYER_PLAN.md` rev 5  
**Verdict:** **Approved as the implementation baseline.**

No remaining P0 or P1 architecture/durability finding makes implementation unsafe to begin. The
latest contract closes the blockers in `MULTIPLAYER_DESIGN_CONTRACT_REVIEW.md`: simulation ownership,
replication lifecycle, bounded command processing, prediction-world policy, canonical ordering,
hash taxonomy, fixed RNG, event confirmation, content identity, composable replication, and
compiler-enforced assembly direction are now normative contracts rather than deferred intentions.

## Freeze amendments applied during this review

Two contradictory phrases were corrected without changing the design:

1. §C1 no longer says replication "touches only State." It now acknowledges bounded command queues
   and lifecycle/event records while preserving the rule that networking does not own game rules or
   mutate live simulation asynchronously.
2. §C16 no longer calls an absent delta baseline unrecoverable immediately before defining baseline
   recovery. The delta is rejected and a bounded full-baseline recovery path is used.

## Durability verdict

The design is durable against ordinary game iteration because new gameplay must enter through the
simulation boundary, declare state classification, use the explicit tick/context/RNG contracts, and
cross replication through versioned commands, snapshots, lifecycle records, or committed events.
Presentation remains replaceable and dedicated-server stripping is enforced by assembly direction.
The §C9 negative tests and lint gate are essential: without them these boundaries remain prose and
will decay as features are added.

The plan ordering is coherent:

- A1 builds the evidence harness needed to measure networking at all.
- B1 is a deliberately cheap measurement of the existing unpredicted experience.
- A2 installs the durable architecture before shadow simulation, prediction, or gameplay breadth.
- B2 correctly consumes A2's permanent clock, state adapters, and hashes instead of creating a
  disposable parallel simulation.

The first implementation slice should be Phase A1's smallest end-to-end seam: deterministic
command-line role/config parsing, reproducible dedicated-server and development-client build entry
points, and a two-process smoke harness that emits machine-readable connection/tick traces. It must
not change gameplay authority or movement behavior.

## Live Unity baseline

Validated through Unity MCP against Unity 6000.5.3f1:

- Editor connected, idle, and not compiling.
- 135 tests discovered: 117 EditMode and 18 PlayMode.
- PlayMode: **18/18 passed**.
- EditMode: **116/117 passed**. The sole failure is the pre-existing intentional licence guard for
  the unverified `scifitrooper` asset; it is unrelated to multiplayer.
- No project compilation error was observed. Console messages after PlayMode were render-surface
  diagnostics, not C# compilation failures.
- `Tools/generate-status.sh --check` reports `STATUS.generated.md` current.

## Implementation condition

Treat `MULTIPLAYER_DESIGN.md` as frozen for the first slice. Any implementation pressure that would
violate it requires an ADR and contract change, not a local exception. After every script change,
wait for Unity compilation, inspect the Console, and rerun the relevant Unity tests before using the
new types.
