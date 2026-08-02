# Multiplayer B1 Preregistration — Unpredicted Latency Assessment

**Revision 3 frozen before replacement B1 result collection:** 2026-08-01  
**Design authority:** `MULTIPLAYER_DESIGN.md` §C11  
**Topology:** one dedicated server plus two standalone clients; host mode is forbidden.

Revision 1 produced `Artifacts/multiplayer-b1-final-20260801-r3`. An independent post-run audit
proved that its impaired conditions combined percentage and interval loss and that its course
reference did not pass calibration repeatability. That artifact is retained as instrumentation
validation only; it is not B1 decision evidence. This revision changes the measurement before the
replacement matrix and records every change in `MULTIPLAYER_B1_R3_AUDIT.md`.

Revision 2 diagnostic calibration `Artifacts/multiplayer-b1-calibration-20260801-r6` proved that
exact-path comparison is not a valid B1 gate: after collision isolation, all six clients completed
the course without discontinuity, but nonlinear ski/contact branches still produced a 51 m p95
path difference. Revision 3 replaces exact path identity with fixed map-space checkpoints before
any replacement counted condition. r6 is diagnostic only and cannot be reused by the matrix.

This document fixes the sample, hardware, build identity rule, tasks, conditions, metrics, and
decision rule before any B1 measurement is collected. Implementation/debug runs are labelled and
cannot be promoted into the result set.

## Question

Can server-authoritative, unpredicted skiing and combat meet the interaction thresholds across the
full latency matrix? A result may deprioritize prediction only if every condition and both tasks
pass. This automated run contains no subjective human score, so it cannot by itself trigger the
subjective off-ramp in `MULTIPLAYER_PLAN.md`.

## Reference hardware and build

- Apple Mac mini `Mac16,10`; Apple M4, 10 CPU cores; 24 GB unified memory.
- macOS 26.5.2 (25F84), normal boot and default power mode.
- Unity 6000.5.3f1 development players.
- Server and both clients run as separate macOS executables on loopback.
- Each repetition starts the server and waits for `server_started`, then starts client 1 and waits
  for `client_connected` before starting client 2. This sequential launch avoids two local Unity
  Transport processes racing for endpoint setup; either client's failure to connect within the
  fixed 20-second readiness window still fails the repetition and is never silently rerun.

The result manifest must record the Git commit, dirty-tree flag, SHA-256 of the server/client
executable, Unity version, and this preregistration file's SHA-256 before the first counted run.
All counted runs must use identical executable hashes. Rebuilding invalidates the unfinished matrix
and starts it again under a new manifest.

## Conditions

`simDelayMs` is one-way delay, so it is set to half the target RTT on both standalone clients.
The dedicated server is not impaired independently.

| Condition | Target RTT | One-way delay | Jitter | Loss |
|---|---:|---:|---:|---:|
| clean-20 | 20 ms | 10 ms | 0 ms | 0% |
| impaired-20 | 20 ms | 10 ms | 2 ms | random 2%; interval disabled |
| clean-50 | 50 ms | 25 ms | 0 ms | 0% |
| impaired-50 | 50 ms | 25 ms | 5 ms | random 2%; interval disabled |
| clean-100 | 100 ms | 50 ms | 0 ms | 0% |
| impaired-100 | 100 ms | 50 ms | 10 ms | random 2%; interval disabled |
| clean-150 | 150 ms | 75 ms | 0 ms | 0% |
| impaired-150 | 150 ms | 75 ms | 15 ms | random 2%; interval disabled |

Run order is deterministic round-robin from lowest to highest RTT, clean then impaired. There are
three fresh-process repetitions per condition. Both clients perform both tasks, producing six
client samples per condition and 48 client-condition samples overall. A failed launch/connection
counts as a failed repetition; it is not silently rerun.

Before the eight counted conditions, three fresh-process **calibration-0** repetitions run with
zero delay, zero jitter, and zero loss using the same executable. Calibration is not a ninth pass
condition and cannot make a counted failure pass. Authoritative positions are aligned by explicit
scenario elapsed time at 60 Hz, never by list ordinal. Progress is projected along the fixed course
yaw from the first authoritative course sample. Every calibration client must cross the 100, 200,
300, 400, and 450 m map-space checkpoints in order, while all sessions pass normal setup and
integrity gates and provide at least 1,400 shared course samples per client. Exact horizontal path
difference is reported diagnostically but is not a B1 gate; B2 measures physics divergence after
the permanent simulation clock and state hash exist. Calibration failure stops the harness with
`calibration_failed`. The manifest labels these runs `calibration`; debug runs remain `debug` and
neither class can be promoted into the 48 counted client-condition samples.

## Fixed tasks

Every repetition has a 5-second connected warm-up, then:

1. **Course (25 seconds):** the clients follow the same time-indexed command tape—forward run,
   jet climb, dive, ski/carve left, ski/carve right, release. Client 2 uses the mirrored lane so
   the paths are distinct, and the server explicitly ignores every cross-player collider pair so
   player collision cannot contaminate the sample. The tape, spawn pose, and collision-isolation
   event are fixed and recorded.
2. **Combat (20 seconds):** each client aims at its own stationary server-owned target and fires a
   fixed cadence tape. The normal server hitscan, damage, and reliable confirmation paths are used,
   with an evidence-only zero-spread override so authored random bloom cannot masquerade as network
   loss. Targets, lanes, weapon/loadout, shot times, aim points, and configured spread are fixed and
   recorded. No AI, navigation, or human input participates.

The server is the only gameplay authority. Client commands contain input intent and sequence/time;
they never contain position, velocity, damage, or a hit result.

## Recorded metrics

Raw NDJSON remains the source of truth. The analyzer reports per client and condition:

- connection success and premature disconnect;
- command count, duplicate/gap/rejection count, and observed command RTT;
- input-to-first-authoritative-motion latency;
- fixed map-space checkpoint crossing times, terminal forward progress, and a capped 0–1 course
  completion ratio; scenario-time-aligned horizontal path difference remains diagnostic only;
- unexpected authoritative position discontinuities within a task (phase setup teleports are
  excluded explicitly);
- shot attempts accepted by server, target hits, hit-confirm latency, and damage total;
- server/client tick samples and every `tick_overrun`;
- server frame/tick cadence, process exit, log exceptions, and trace completeness.

Percentiles use all post-warm-up samples from the six client samples in a condition; no outlier is
removed. Session-level task outcomes are also reported separately so one long run cannot hide a
failed peer. Debug runs and translated Linux runs are excluded.

## Pass/fail and decision rule

A condition passes only if all of the following hold:

- 3/3 sessions launch and 6/6 clients connect, complete both tasks, and exit cleanly;
- zero server tick overruns, protocol mismatches, command range violations, or dirty-console
  application exceptions;
- every client crosses the fixed 100, 200, 300, 400, and 450 m forward checkpoints;
- no unexpected authoritative discontinuity exceeds 2.0 m beyond the distance permitted by the
  preceding sampled velocity;
- at least 90% of scheduled fire windows have an accepted server command, and at least 80% of
  actual server-fired rounds hit the stationary target;
- p95 hit-confirm latency is at most target RTT + 100 ms; and
- p95 input-to-authoritative-motion latency is at most target RTT + 50 ms.

Unpredicted play passes B1 only if all eight conditions pass. Any failed condition keeps owner
prediction/reconciliation in Phase D. Because this run has no human subjective score, even an
eight-condition pass means “objective baseline acceptable,” not “prediction cancelled.”

## Invalid-run rules

A run is invalid—not failed—only for external interference recorded before analysis: executable
hash changed, machine slept/rebooted, another Unity player used the port, or trace storage failed.
The reason remains in the aggregate manifest. Gameplay crashes, timeouts, disconnects, missed
commands, and assertion failures are counted failures. A session also fails if its impairment
trace differs from `run.json`, if player-collision isolation is absent, if a client has other than
one course/combat setup, if phase order regresses, if combat spread is nonzero, or if a confirmed
hit cannot be tied to an actual server-fired command.

The sequential-client rule and bounded command-line transport reinitialization were added after
the excluded diagnostic matrix `Artifacts/multiplayer-b1-final-20260801-r2` failed at
`clean-150` repetition 3 when client 2 exhausted all transport connection attempts despite a
healthy server and client 1. No gameplay threshold, latency bound, percentile method, repetition
count, or pass/fail rule changed. The analyzer explicitly counts a pre-completion disconnect or
`MaxConnectionAttempts` event as a failure even if a later transport reinitialization connects.
