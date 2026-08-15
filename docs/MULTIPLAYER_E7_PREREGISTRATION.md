# Phase E7 relevancy preregistration

This freezes the questions and pass rules before a native relevance run. Fixture traces exercise the
observer but are never release evidence. A run manifest records the SHA-256 of this file, the path
dataset, build, content hash, topology, and trace registry.

## Fixed policy and schedule

- Authoritative clock: 60 Hz.
- LOS refresh: every ordered observer-target relation at 10 Hz.
- 64-player schedule: 4,032 relations, six batches, exactly 672 scheduled queries per tick.
- Wire tiers: `hidden < coarse < full`.
- Full: owner or server-confirmed LOS not suppressed by cloak.
- Coarse floor: objective carrier or server-validated spot; cloak/jammer may reduce a spot but never
  promote it.
- Hidden: unspotted occluded target. Exact updates stop on the first authoritative negative LOS
  result.
- Presentation hold: at most 15 ticks (250 ms) of the already-received last pose. It authorizes no
  snapshot and does not count as membership in the received set.

## Conditions

Run the declared path set against 8, 16, 32, and 64 standalone clients with one dedicated server,
never a host. At minimum use the scale matrix's 50 ms and 100 ms RTT conditions with its declared
jitter/loss; add 150 ms only after E8 is present in the target build. The 64-player condition runs at
least ten minutes after warm-up and has three fresh-process repetitions.

The engagement path set must include: open kilometre sightline; terrain crest enter/exit; base-wall
occlusion; rapid boundary crossing; objective carrier at 900 m; server-validated spot expiry; cloak
break; jammer enter/exit; public delayed spectator; and a forged player attempt to request
maximum-relevance spectator state.

## Pass rules

1. **Visibility:** zero path samples in which an in-engagement, server-confirmed LOS target is below
   `full`.
2. **Exposure:** zero path samples in which an unspotted occluded ordinary player is above `hidden`.
3. **Coarse floor:** zero carrier or valid-spot samples below `coarse`.
4. **Reason closure:** every transition carries exactly one registered reason matching its direction;
   every trace transition chain is contiguous.
5. **Transition rate:** changed wire-tier transitions are at most **12 per relation per minute** over
   a window of at least 3,600 ticks. `relevance_hysteresis_held` does not count because it changes no
   wire tier. This ceiling means a target may cross a relevance boundary once every five seconds on
   average before the path is considered visually unstable.
6. **Presentation:** stale-pose hold is at most 15 ticks and never causes another exact snapshot.
7. **Cost:** relevance work is at most 2.0 ms p99 while the same native run also satisfies the whole
   server frame gates (8 ms p95, 12 ms p99) and records zero tick overruns.
8. **Genre invariant:** the scripted 900 m objective-carrier shot lands in every latency condition.
9. **Credential boundary:** an ordinary player credential never receives true-live maximum
   relevance; public spectator output is at least 30 seconds delayed.

Any nonzero violation fails. Missing processes, missing path rows, malformed/discontinuous
transitions, a fixture-tagged trace, content/protocol mismatch, co-tenanted render claims, or a run
shorter than the required rate window is invalid rather than passing with fewer observations.
