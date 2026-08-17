# Tools/qa — the Playable State Gate

## The bug this exists for

A player joined the live dedicated server and spawned **outside the map, at a fallback
position (world origin), 0 m/s, unplayable.**

Every one of 1,277 unit tests passed. The build "worked": it launched, connected, spawned
a player, and exchanged 1,178 baselines and 2,346 corrections. Every existing gate was
green. The runtime had **degraded gracefully** — it logged a warning and used a fallback
position — and nothing anywhere asserted that the resulting game state was *sane*.

Every other gate in this repo asks **"did it run?"**. This one asks **"was it a game?"**.

## Running it

```sh
Tools/qa/playable-gate.sh self-test            # prove the gate before trusting it
Tools/qa/playable-gate.sh local                # local two-process pair, full check
Tools/qa/playable-gate.sh remote 35.196.50.186 7979   # pre-deploy check vs a live host
```

Or the tool directly, which has the rest of the switches:

```sh
python3 Tools/qa/playable_gate.py --local --seconds 20
python3 Tools/qa/playable_gate.py --host HOST --port 7979 --server-log /path/from/the/host.log
python3 Tools/qa/playable_gate.py --analyze \
    --client-trace Artifacts/.../client.ndjson --client-log Artifacts/.../client.log \
    --server-trace .../server.ndjson --server-log .../server.log
python3 Tools/qa/playable_gate.py --list-fixtures
python3 Tools/qa/playable_gate.py --plant planted-fallback-spawn   # the planted-red switch
```

`--analyze` evaluates artifacts you already have and launches nothing — it is how you
point the gate at an archived soak, and it is how the self-test runs the real evaluator.

**Exit codes.** `0` pass · `1` fail · `2` could-not-run · `64` bad usage (wrapper).
**2 is a failure, never a skip.** Local mode is designed to finish well under two minutes
(20 s of session plus process startup), so it is cheap enough to be routine.

## What it proves

Six predicate classes, each independently reported with **the evidence line that decided
it**, so a human reading the JSON can see *why* and not just *what*.

| # | Predicate | Fails when |
|---|---|---|
| 1 | `connected_and_spawned` | no `session_start`; nonzero client exit; never reached Connected; zero baselines received; zero baselines applied and no server-side `player_spawned` |
| 2 | `placement_sanity` | a spawn landed at a fallback position — **the bug above** |
| 3 | `no_silent_degradation` | either log printed a `fatal` phrase from `forbidden-log-lines.tsv` |
| 4 | `movement_works` | `command_sent`=0 or `correction_received`=0 (a frozen player), prediction never ran, fewer than 30 ticks, or non-monotonic tick samples |
| 5 | `frame_health` | `[FrameBudget]` lines report `gate=FAIL` or a dropped-frame catastrophe (**not required** — see below) |
| 6 | `clean_console` | an error/exception line matched no allowlist row, or an allowlisted pattern ran over its count bound |

A **required** predicate that ends `skipped` makes the whole run `could-not-run` (exit 2),
never `pass`. That is deliberate: a gate that reports green for a check it did not perform
is the precise failure mode that let the original bug ship.

### Predicate 2 is a proxy, and says so

This is the important caveat in the whole tool. The gate reports its own signal strength
in `detail.signal` / `detail.strength`:

- **`direct` / strong** — only when the trace carries a spawn position. **It does not
  today.** `player_spawned` carries `{cid, entity}`; `baseline_applied` carries
  `{entity, tick, owner}`. No event in the trace has an x/y/z. The code path is already
  written and tested (fixture `planted-fallback-position-direct`), so it starts working
  the moment the trace gains the event — see *Recommended trace addition* below.
- **`proxy_absence_of_fallback_warning` / weak** — the fallback-spawn warning is absent
  from the **server** log. This proves the code path that logs a fallback did not run. It
  does **not** prove the player landed anywhere playable: a placement bug that does not
  log is invisible to it.
- **`none` / unassertable** — no server log. The warning is emitted server-side
  (`RespawnManager.cs:83`) and *cannot* appear in a client log, so a remote run against a
  host whose log you cannot read gets `skipped` and exit 2. Pass `--server-log` with a
  copy fetched from the host to complete the check.

### Recommended trace addition (a proposal, not shipped)

The smallest change that would make placement **directly** assertable, in
`NetworkSessionController` beside the existing `player_spawned` emit:

```
spawn_placed  { cid, entity, x, y, z, quality, team }
```

where `quality` is the `SpawnQuality` the allocator returned (`Fallback` is already a
documented member — `SpawnAllocator.cs:30`). The gate consumes this automatically: any
event named `spawn_placed` (or a `player_spawned` that grows an `x`) with
`quality == "fallback"` or within 50 m of the origin fails predicate 2 as a **strong**
signal. This is a protocol-surface change and needs the A2-006 version-bump ritual.

## What it CANNOT prove

Be honest about this or the gate becomes a rubber stamp.

- **Nothing visual.** `-batchmode -nographics` uses the Null graphics device. A black
  screen, an inverted camera, invisible terrain, a HUD rendered off-screen or in
  unreadable contrast, missing textures, a first-person weapon clipping through the view
  — **all of these pass this gate.**
- **No input device.** The client's commands come from the code path, not from a mouse or
  keyboard. Broken keybinds, inverted look, a dead jetpack key: all pass.
- **No audio.** FMOD initialises to `nosound` headless.
- **Frame health is near-worthless headless** and the gate says so rather than
  overclaiming. `FrameBudgetMonitor` reports `gate=UNKNOWN` whenever it has no GPU timer,
  which is *always* on Metal and always under a Null device — the gate returns `skipped`
  for `UNKNOWN`, not `pass`. Predicate 5 only bites on a windowed run.
- **It does not know the game is fun**, that the map is reachable, that spawn points face
  a sane direction, or that a placed player is not inside a rock. It knows the player was
  not placed at a *known* fallback.
- **Absence is weaker than presence.** Several forbidden messages are log-once by
  construction (`_warnedNoStand`, `_prefabMissingLogged`, ServerHeartbeat's explicit
  "retrying … without logging again"), so a clean log undercounts.
- **One client, one short session.** It is not a soak, not a scale test, and not a
  latency matrix — those lanes already exist (`Tools/soak-multiplayer.sh`,
  `Tools/scale/`, `Tools/b1-latency-matrix.sh`).

## Adding a predicate

1. Write `predicate_<name>(session) -> Predicate` in `playable_gate.py`. It gets a
   `Session` (client/server traces already parsed, client/server logs as line lists,
   process exit codes) and must return `pass`, `fail` or `skipped` **with an
   `evidence` string quoting the line or count that decided it**. Never return `pass` for
   something you could not evaluate — return `skipped`.
2. Set `required=False` only if the predicate genuinely cannot run in the gate's normal
   headless mode (predicate 5 is the only one).
3. Add it to the list in `evaluate()`.
4. **Add a planted-red fixture in `build_fixtures()`** targeting it. The self-test asserts
   the golden fixture is green *and* that each planted fixture comes back non-pass **for
   its own predicate** — a fixture that goes red for an unrelated reason proves nothing.
   An unproven predicate is not a gate.
5. `python3 Tools/qa/playable_gate.py --self-test` must stay green.

## Adding a forbidden phrase

Append a row to `forbidden-log-lines.tsv` — **do not add regexes to the Python.** The list
is data so it can grow without a code review, and the file header carries the full rules.
Columns: `pattern · severity · predicate_class · why_it_matters · owner`.

**The default for a newly swept phrase is `fatal`.** Downgrading to `warn` or `info`
requires the string `— owner reviewed` in `why_it_matters` explaining why the game is
still playable when it prints; the loader **refuses to start** without it, so a silent
downgrade is impossible. `predicate_class` routes the row to predicate 2 (`placement`) or
predicate 3 (`degradation`).

To find new candidates, sweep `Assets/Scripts` for `LogWarning`/`LogError` text containing
*fallback, missing, not found, defaulting, could not, no … in the scene, skipping*.

## The other file: `console-allowlist.tsv`

The opposite job — text that looks alarming in a headless player log and is not
(`[Physics::Module] Initialized fallback backend.`, ALSA/FMOD headless audio, Null-device
`AsyncResourceUpload failed.`). Same four columns and same allowlist-plus-count-bound
philosophy as `Tools/boundary/a2/evidence-baseline.tsv` (A2-008), deliberately: the gate
reads **both**, and this is not a competing format. It exists as a separate file only
because the A2 baseline is deny-listed and was calibrated off a compile log, which shares
almost no vocabulary with a shipped player's stdout. `max_count` accepts `*` for engine
noise whose repeat count is decided by the host rather than the build — use it sparingly,
and never for a line Tarsiege's own code emits.

Every row's justification is that it was observed in a run recorded as **passing**
(`Artifacts/d9-native-matrix/AA/`).
