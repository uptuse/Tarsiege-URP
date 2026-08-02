# Tools/playtest — agent play-to-break harness

Lets an AI playtester *play the real game* — the offline sandbox match with bots,
real movement, weapons, vehicles and objectives — through a localhost control
channel, and log what breaks.

## Pieces

| Piece | What |
|---|---|
| `Assets/Scripts/Runtime/Playtest/PlayBridge.cs` | In-game TCP server (127.0.0.1:47015). Self-installs on sandbox scene load **only when armed**. Injects player intent through `PlayerAvatar.SetExternalInput` (the same seam bots and the netcode adapter use); executes discrete actions; drives piloted vehicles. |
| `Assets/Scripts/Runtime/Playtest/PlayObserver.cs` | Observations: JSON world snapshot (self, entities, match, flags, generators) + event ring (kills, flag/stage changes, power, **console warnings/errors/exceptions** — the break detector). |
| `play.py` | Client. Any bridge verb from the shell; every exchange appended to `sessions/<date>.jsonl` (the repro trace). |
| `findings.py` | Findings ledger (`findings.tsv`, append-only). The fix queue for a later pass. |

## Arming (never on by default)

The bridge installs only in a `TarsiegeSandbox` scene, offline role, **and** one of:

- env `TARSIEGE_PLAY_BRIDGE=1` on the Unity process, or
- marker file `Tools/playtest/ENABLE` exists (checked at scene load).

Normal play, soaks, smokes and tests never see it. Port: `TARSIEGE_PLAY_PORT`.
Note `OfflineBotDirector` bails in `-batchmode`, so a bots match needs a
graphical editor/player session (which screenshots want anyway).

## Protocol (one line in, one JSON line out)

Movement/aim state persists until changed; discrete verbs fire once.

```
ping · observe [radius=300] · events [max=100] · screenshot [path=]
intent [move=x,y] [yaw=°] [pitch=°] [jet=0|1] [ski=0|1] [fire=0|1]
aimat id=<entityId> | aimat off        # sticky aim at a live entity
moveto x= z= [r=4] [ski=1] [jet=1]     # straight-line steer, auto-clears
stop · jump · interact · grenade · mine · pack · slot i=N · cycle dir=±1
loadout armor=Heavy weapons=Mortar,Chaingun pack=AmmoPack [grenades=] [mines=]
respawn · teleport x= y= z= [vx= vy= vz=]
vmove v=x,y · vlift v=±1 · vboost v=0|1 · vlook v=dx,dy · vaim yaw= pitch= [off]
vfire v=0|1 · bomb · flare · vexit     # while seated (enter via `interact`)
bots alpha=N beta=N difficulty=Easy|Normal|Hard
match restart|end · timescale t=0.05..10
```

`play.py lookat x= y= z=` is client-side sugar (observe → yaw/pitch intent).

## Session workflow

1. Arm (`touch Tools/playtest/ENABLE` before launching Unity, or set the env var),
   open `TarsiegeSandbox`, enter play mode. Bridge logs its port to the console.
2. Play: `python3 Tools/playtest/play.py observe`, then intents/actions.
3. Anything wrong → `findings.py add` with `--session` pointing at the JSONL and
   `--evidence` at a screenshot/log. The offline sandbox is **not** deterministic;
   a finding's repro is its position + steps + evidence, not an input replay.

## Verification status (2026-08-02)

- Headless csc compile of all `Runtime` + these files: **clean** (0 diagnostics
  in new code).
- `Tools/boundary/boundary check`: `Playtest/**` classified `harness` in
  `boundary.json`. The gate currently exits 1 on **pre-existing** drift in
  `Runtime/AI/**` vs the blessed baseline (present with these files removed;
  see triage task).
- EditMode/PlayMode tests + live shakedown: **pending first editor session**.
