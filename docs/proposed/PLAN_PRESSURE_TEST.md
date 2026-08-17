# Plan pressure-test — adversarial review of the minimal-to-64 launch plan

Status: **PROPOSAL.** Nothing here changes a contract, a gate, or POSTURE. It is a review of
`~/.claude/plans/please-enable-fable-5-pure-jellyfish.md` (Track 1 L0–L3, Track 2 waves 1–6) as
that plan stands on 2026-08-17, with Track 1 at "L2 CLOSED, deploy + playtest remaining".

Reviewed at `73f1765e` on `claude/hud-playtest-fixes`.

## Method — what this review actually did

The plan was not read against itself. It was read against the artifacts and the code that its
remaining steps depend on:

- `Artifacts/l2-final/l2-evidence.tar.gz` — the L2 ladder bundle: `summary.json`, the c64 run's
  `server.ndjson` (2,032,425 events, 306.2 s) and the pinned run's `server.ndjson` (316.2 s).
  Every count below is a full-file count, not a sample.
- `Tools/infra/loadtest_ladder.py`, `Tools/scale/native_load_driver.py` — what the ladder's
  "pass" is actually made of.
- `Tools/infra/deploy_live.py` + `Tools/infra/templates/**`, `Tools/services/registry/**` — the
  L3 go-live path.
- `Assets/Scripts/Networking/Bootstrap/LateJoinAdmission.cs`,
  `Assets/Scripts/Simulation/PlayerCommandValidator.cs`,
  `Assets/Scripts/Runtime/Match/MatchDirector.cs`, `Assets/Scripts/Runtime/UI/MultiplayerScreen.cs`.
- `Tools/release/release-gates.tsv` for the gates the launch runs ahead of.

No Unity editor was taken and no lease was acquired. Nothing was mutated.

## Findings, severity-ranked

| # | Sev | Finding | Evidence |
|---|---|---|---|
| F1 | **S1 blocking** | The c64 PASS does not mean 64 players played. 29 of 64 clients ever spawned (30 of 64 pinned); the other 35/34 connected, waited, and were disconnected `late_join_not_ready`. The ladder's verdict never asserts a spawn. | c64 `player_spawned` 29 vs `connection_approval_accepted` 64; `late_join_rejected` 207 (all `late_join_not_ready`); `loadtest_ladder.py:223` |
| F2 | **S1 blocking** | Player input collapsed in both runs, in opposite directions, and no gate looked. c64 accepted 1,287 commands against 1,936,089 rejected (0.066%); pinned accepted 38,291 against 2,049,458 (1.8%). 12 shots fired in 5 minutes at 64 clients (101 pinned). | c64 `command_future` 1,928,801; pinned `command_stale` 1,945,498; `b1_shot_fired` 12 / 101 |
| F3 | **S1 blocking** | The launch match will be the first time anyone renders 63 remote players. Every fleet client ever run was `SDL_VIDEODRIVER=dummy` with `GfxDevice: Null` — it renders nothing by design. | `scale.render` is `proposed`, blocker `no-render-metric-producer`, `release-gates.tsv:135`; `native_load_driver.py` `HEADLESS_VIDEO_DRIVER` |
| F4 | **S1 blocking** | The launch match ends at 3 captures and the dedicated server never starts another one. `OnMatchEnded` has no authoritative next-match path; the only callers of `StartMatch`/`RestartMatch` are `MenuScreen`, `PauseScreen` and the playtest bridge — none of which exist on a headless server. | `MatchDirector.cs:390-411`, `MatchRules.Default` = `capTarget 3`, no time limit |
| F5 | S2 | Client downloads are served by nginx on the **same VM and NIC as the game server**, and each zip is ~1.0 GB. 64 people pulling ~1 GB in the pre-match window competes directly with the UDP game traffic. | `templates/nginx-registry.conf` `location /downloads/`; `Artifacts/dist/<sha>/` 1,010,015,101 and 998,798,475 bytes |
| F6 | S2 | No moderation capability exists at launch. The ban/standing machinery is real but lives in the Track-2 identity lane (`fable/track2-identity`, `dd433e7f`), which is **a proposal, not cherry-picked**. Launch identity is anonymous. The only remedy for a griefer is restarting the unit, which drops all 64 — into F1's join path. | `IdentityApproval.cs:253,350`; plan L3.3 "open/anonymous at launch" |
| F7 | S2 | A server that exits cleanly is never resurrected, and a 5-crash burst latches `failed` with nobody watching. Correct policy, but the plan pairs it with no health check or alert. | `templates/tarsiege-server.service` `Restart=on-failure`, `StartLimitBurst=5/300s` |
| F8 | S3 | Bots cannot exist on a dedicated server — `OfflineBotDirector` destroys `NetworkPlayerOwnership` outright. The day after the scheduled playtest the server is empty and has no way to look otherwise. Shipping bots is Track 2 item 3. | `SimulationHostBootstrap.cs:1602` |
| F9 | S3 | Refusal reasons reach the player as raw machine tokens (`content_hash_mismatch`, `late_join_not_ready`) in an 11px error label, with no remedy text. Wrong-build refusal is the single most likely launch-day support event. | `NetworkSessionController.cs:592`, `MultiplayerScreen.cs:194-196` |
| F10 | S3 | The registry is unauthenticated plain HTTP with no persistence. Anyone can list arbitrary rows; anyone on the path can rewrite the advertised address. Deliberate and documented — but it becomes a public surface the moment the server link is shared. | `Tools/services/registry/service.py:9`; `templates/nginx-registry.conf` "Plain HTTP on purpose" |
| F11 | S4 | Track 2 item 1 is stale in a way that misroutes a driver: it says "D-5 + **v13** bump", but v13 was spent on launch content. The real next bump is v14, its preregistration already exists untracked, and it carries an **OPEN owner question** (`CommandButton` has exactly one spare bit; vehicle bits want more). | plan L55; `docs/proposed/V14_BUMP_PREREGISTRATION.md` (untracked) |
| F12 | S4 | L2 ran with `build-attestation.placeholder.json`. Correct for an engineering load test, but it means the "content freeze → attest → capture" ordering that all of Track 2 wave 4 stands on has never been exercised end to end, not once. | `summary.json` argv `--build-attestation …placeholder.json` |
| — | closed | The `EmitProtocolGoldenVectors` input-glob gap (a codec-only change silently skipping the step, a false pass) is **fixed**: `PlayerCommand.cs` and `OwnerCorrection.cs` are both in the declared inputs now. Recording it so it is not re-reported. | `Tools/forge-graph.tsv` |

## The four blockers in detail

### F1 — "64 connected" was measured; "64 played" was not

The ladder's verdict is exactly three predicates:

```python
ok = all_connected and all_exit_zero and console_clean   # loadtest_ladder.py:223
```

All three were true for c64. Underneath them: 64 clients completed connection approval at ~7.3 s,
29 of them spawned a player, and the remaining 35 sat without a body until ~32 s, were rejected
`late_join_not_ready`, and disconnected within 200 ms of the rejection. `LateJoinAdmission` gives a
client 600 ticks (10 s) to acknowledge its baseline; more than half the fleet missed that budget.

The honest reading has two candidate causes and the run cannot separate them: 64 co-tenant clients
on one 32-vCPU box is 2–3 processes per core, and a starved client misses acknowledgement deadlines
for reasons that have nothing to do with the server. But nothing in the plan resolves which it is
before 64 humans try to join, and one of the two answers is launch-blocking.

### F2 — the input path has never been observed working at scale

| Run | Spawned | Accepted | Rejected | Dominant reason | Shots fired |
|---|---|---|---|---|---|
| c64-r01 (306 s) | 29/64 | 1,287 | 1,936,089 | `command_future` 1,928,801 | 12 |
| pinned (316 s) | 30/64 | 38,291 | 2,049,458 | `command_stale` 1,945,498 | 101 |

A spawned client should land ~60 commands/s. c64 managed 0.14/s/client; the pinned run 4.0/s/client.
The acceptance window is ±12 ticks (±200 ms) in both directions, so these are not marginal misses —
clients were a fifth of a second or more out of step with the server, ahead in one run and behind in
the other. Twelve shots across 64 clients in five minutes means **L1's entire body of networked
weapon work is effectively unexercised by L2**: the load test that was supposed to de-risk the
content never fired it.

Same caveat as F1, and the same consequence: mechanism unresolved, no plan step resolves it.

### F3 — nobody has ever rendered the game at 64

`SDL_VIDEODRIVER=dummy` was the fix that made the fleet possible, and its own docstring is explicit
that the client "still reports `Forcing GfxDevice: Null` and renders nothing — which is what a scale
fleet requires." That is correct for measuring a server. It also means the client-side cost of 63
remote players, their weapons, tracers, beams and projectiles has never been measured once. The gate
that would measure it (`scale.render`, ≤16.67 ms p95 at 1080p High) is `proposed` with the blocker
`no-render-metric-producer`, and the plan schedules it in Track 2 wave 4 — *after* the launch.

If the client cannot hold frame rate at 64, the playtest fails for a reason that is not netcode, and
the failure lands on 64 recruited strangers' varied hardware simultaneously.

### F4 — the match ends and the server stops being a server

`MatchRules.Default` is `capTarget = 3`, no time limit. `OnMatchEnded` records a personal best,
raises `MatchEnded`, and calls into `PauseScreen` — which is null on a headless server. Nothing else
happens. The zero-human *start* problem was found and fixed (roster admission is the trigger, per
BOT_PLAN T1.6); the zero-human *restart* problem was not.

So the launch event ends the first time either team caps three flags — likely well inside the
session — and the only remedy is `systemctl restart`, which disconnects all 64 players and sends
them back through the join handshake that F1 says half of them lose.

## Per-track sufficiency verdicts

| Track / phase | Verdict | Why |
|---|---|---|
| L0 unblockers | **Sufficient — complete** | ladder, vehicle identity, GCP, plan docs all landed and gated |
| L1 content | **Sufficient as authored, unverified under load** | per-item recipe and gates were followed; F2 means no evidence any of it fires at 64 |
| L2 prove-64 | **INSUFFICIENT** | its exit criteria are connectivity, not playability (F1, F2). The 40× overrun discriminator is genuinely good work and stands; it answered a different question than "can 64 people play" |
| L3 go-live | **INSUFFICIENT** | F4 ends the match permanently; F5 puts the download on the game NIC; F6 leaves no moderation; F7 no health check; F9 no player-readable refusal. The deploy tooling itself is sound |
| T2.1 D-5 + bump | **Sufficient in substance, stale in naming, blocked on one owner question** | F11 — it is v14, the preregistration exists, and the `CommandButton` spare-bit question gates the atom list |
| T2.2 vehicle prediction | Sufficient | unchanged by this review |
| T2.3 remaining breadth | Sufficient, but F8 argues bots are launch-adjacent, not wave-3 | an empty server after launch day is a community problem, not a feature gap |
| T2.4 evidence campaign | **Sufficient but critically path-dependent** | F12 (attestation never exercised) and F3 (missing render producer) are both on its critical path and both are cheaper to discover now |
| T2.5 identity + Steam | Sufficient — but pull a slice forward | F6: the ban half already exists in the lane; launch needs the minimum, not the whole boundary |
| T2.6 ship audit | Sufficient | unchanged |

## Top-5 plan insertions

1. **L2.4 — teach the ladder what "played" means.** Add three assertions to the ladder verdict:
   `players_spawned == client_count`, an accepted-command ratio floor, and `shots_fired > 0`. Ship
   the planted failing fixture the repo requires, then re-run c64. This is the single change that
   converts F1 and F2 from invisible to gated, and the current bundle is the planted red — it
   already fails all three.

2. **L2.5 — one cheap experiment that separates co-tenancy from a real defect.** 8 clients on a
   *second* VM against the pinned server, ~5 minutes. If acceptance and spawn rates are healthy,
   F1/F2 are fixture artifacts, L2 can be honestly re-declared, and the launch proceeds. If they are
   not, a launch-blocking input defect has been found for the price of one small VM-hour — before
   64 people meet it.

3. **L3.0 — produce the missing render number before the playtest, not after.** One Mac GPU client
   plus 63 headless clients on the VM, capturing `FrameBudgetMonitor` p95. It is the `scale.render`
   producer that Track 2 wave 4 owes anyway, it costs one run, and it turns F3 from an unknown into
   a number the owner can make a go/no-go call on.

4. **L3.1 — the operator kit, as a named L3 item.** Four small things the plan currently assumes:
   an authoritative next-match path on the server (F4 — an intermission timer and auto-restart, no
   protocol atoms needed); downloads moved off the game VM to object storage or a release asset
   (F5); a minimum kick capability (F6 — the lane's standing check is written, the launch needs only
   its narrowest slice); and a refusal-reason → player-text map plus a health check (F9, F7).
   F4 is the one that must not slip: without it the launch event has a hard stop built in.

5. **Track 2 renumber and the one owner question.** Rename wave 1 to **v14**, promote
   `docs/proposed/V14_BUMP_PREREGISTRATION.md` into the tracked tree, and add the `CommandButton`
   spare-bit / vehicle-bits decision to the user-checkpoint list (F11). The atom list is the thing a
   bump freezes; getting it wrong costs a second full ritual, and the ritual is the most expensive
   procedure in this repo.

## What this review did not test

Stated so nothing here is over-read:

- No Unity editor, no lease, no build, no test run. Every claim is from committed source or from the
  archived L2 bundle.
- The bundle contains `server.ndjson` for the c64 and pinned runs only. c08 and c16 traces are not
  in it, so **whether the F1/F2 collapse is load-dependent is unknown** — which is exactly what
  insertion 2 buys.
- Bandwidth was read off the pcap totals (c08 761 kB/s, c16 2.48 MB/s, c64 4.25 MB/s at the server).
  That is an eyeball, not a bandwidth receipt, and it was measured while only ~30 players were
  simulating and most input was being discarded — so it is a floor, not a budget.
- Cross-platform content approval (Mac/Windows client against a Linux server) was reasoned about
  from the hash's source data, not observed. It looks source-derived and therefore
  platform-independent; it has not been run.
- No claim here relaxes anything in `POSTURE.md`'s Forbidden list. In particular, none of this makes
  L2 a scale result or a ship verdict, and insertion 3 produces a metric, not a passed gate.
