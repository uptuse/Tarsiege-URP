#!/usr/bin/env python3
"""Regenerate `fixtures/b1-mini/` — a miniature B1 matrix, deterministic and committed.

`Artifacts/multiplayer-b1-final-20260801-r7` is not tracked in git, so a fresh clone has
no archived matrix and the reproduction assertions in `test_b1_reproduction.py` would
silently skip. That is the failure mode where a suite reports OK while testing nothing.
This fixture is the same extraction path over a tiny synthetic matrix, so the logic runs
on every checkout and the r7 assertions become an *additional* proof rather than the
only one.

The fixture is synthetic and is legitimate as an EXTRACTION test and illegitimate as
evidence — the same rule the E→G map states for synthetic pcaps in E2. Nothing here
produces a gate verdict, and `run.json` marks the class `counted` only so the extraction
walks the same branch it walks for real runs.

Deterministic by construction: fixed seeds, integer arithmetic, no wall clock. Rerunning
this script must produce byte-identical files, and `test_b1_reproduction.py` asserts the
expected values it was generated with rather than recomputing them.

    python3 Tools/evidence/fixtures/make-b1-mini.py
"""

from __future__ import annotations

import json
import math
from pathlib import Path

HERE = Path(__file__).resolve().parent
OUT = HERE / "b1-mini"

TICK = 1.0 / 60.0
COURSE_START = 5.0
YAW_DEGREES = 41.18593
CONDITIONS = (("clean-20", 20, 10, 0), ("impaired-150", 150, 75, 15))
REPETITIONS = 2
COURSE_TICKS = 120
SHOTS_PER_CLIENT = 5

# Per (condition, repetition, client) input latency in ms, and per-shot confirm latency
# in ms. Chosen so the nearest-rank p95 of each condition's six-value/ten-value set is a
# distinct, hand-checkable number.
INPUT_LATENCY_MS = {
    ("clean-20", 1, 1): 12.0, ("clean-20", 1, 2): 14.0,
    ("clean-20", 2, 1): 16.0, ("clean-20", 2, 2): 18.0,
    ("impaired-150", 1, 1): 22.0, ("impaired-150", 1, 2): 24.0,
    ("impaired-150", 2, 1): 26.0, ("impaired-150", 2, 2): 28.0,
}
CONFIRM_BASE_MS = {"clean-20": 40.0, "impaired-150": 200.0}
OVERRUNS = {("impaired-150", 2): [3, 11, 7]}

# One authoritative jump the discontinuity check must catch, planted as a pure vertical
# offset so the excess does not depend on the course geometry: at this tick the sample's
# y leaves 0, and the horizontal step is unchanged.
Y_BUMP_AT_TICK = {("impaired-150", 2, 1): (90, 4.0)}


def write_ndjson(path: Path, events: list[dict]) -> None:
    path.write_text("".join(json.dumps(e, sort_keys=True) + "\n" for e in events),
                    encoding="utf-8")


def course_point(tick: int, lane: int) -> tuple[float, float]:
    yaw = math.radians(YAW_DEGREES)
    distance = tick * 0.32
    across = 8.0 * lane
    return (round(math.sin(yaw) * distance + across, 4),
            round(math.cos(yaw) * distance, 4))


def build_run(condition: str, target_rtt: int, delay: int, jitter: int,
              repetition: int) -> None:
    directory = OUT / "runs" / f"{condition}-{repetition:02d}"
    directory.mkdir(parents=True, exist_ok=True)
    directory.joinpath("run.json").write_text(json.dumps({
        "schema": 1, "result": "collected", "class": "counted", "condition": condition,
        "target_rtt_ms": target_rtt, "delay_ms": delay, "jitter_ms": jitter,
        "loss_percent": 0, "loss_interval": 0, "repetition": repetition,
        "port": 8100 + repetition,
    }, indent=2) + "\n", encoding="utf-8")

    server: list[dict] = [
        {"ev": "session_start", "t": 0.0, "trace_schema": 1, "protocol_version": 1,
         "role": "Server", "role_requested": "Server", "role_effective": "Server",
         "addr": "127.0.0.1", "port": 8100 + repetition, "listen": True,
         "sim_delay_ms": delay, "sim_jitter_ms": jitter,
         "sim_loss_percent": 0, "sim_loss_interval": 0},
        {"ev": "server_started", "t": 0.1},
        {"ev": "expected_clients_configured", "t": 0.2, "count": 2},
        {"ev": "b1_player_collisions_disabled", "t": 0.3, "collider_pairs": 4},
        {"ev": "b1_server_barrier_released", "t": 1.0, "connected_clients": 2,
         "expected_clients": 2, "start_server_time": COURSE_START},
    ]
    clients: dict[int, list[dict]] = {}

    for index in (1, 2):
        cid = index
        latency_s = INPUT_LATENCY_MS[(condition, repetition, index)] / 1000.0
        start_x, start_z = course_point(0, index - 1)
        server.append({"ev": "client_connected", "t": 0.4 + index * 0.01, "cid": cid})
        server.append({"ev": "b1_scenario_armed", "t": 0.5, "cid": cid,
                       "client_index": index, "start_server_time": COURSE_START})
        server.append({"ev": "b1_course_setup", "t": 0.6, "cid": cid,
                       "client_index": index, "x": start_x, "y": 0.0, "z": start_z,
                       "yaw": YAW_DEGREES})
        server.append({"ev": "b1_server_phase", "t": 0.7, "cid": cid,
                       "client_index": index, "phase": 1})

        client: list[dict] = [
            {"ev": "session_start", "t": 0.0, "trace_schema": 1, "protocol_version": 1,
             "role": "Client", "role_requested": "Client", "role_effective": "Client",
             "addr": "127.0.0.1", "port": 8100 + repetition, "listen": False,
             "sim_delay_ms": delay, "sim_jitter_ms": jitter,
             "sim_loss_percent": 0, "sim_loss_interval": 0},
            {"ev": "client_connected", "t": 0.4, "cid": cid},
            {"ev": "b1_client_ready", "t": 0.5, "client_index": index,
             "scenario": "b1"},
            {"ev": "b1_run_start", "t": 1.0, "client_index": index, "scenario": "b1",
             "start_server_time": COURSE_START},
            {"ev": "b1_task_start", "t": COURSE_START, "elapsed": 0.0,
             "task": "course"},
        ]

        # The first moving command, and the first authoritative sample that shows it.
        first_input_t = COURSE_START
        server.append({"ev": "command_accepted", "t": first_input_t, "cid": cid,
                       "client_index": index, "seq": 1, "phase": 1,
                       "move_x": 0.0, "move_y": 1.0, "fire": False, "ski": False,
                       "space": False, "x": start_x, "y": 0.0, "z": start_z})

        for tick in range(COURSE_TICKS):
            elapsed = COURSE_START + tick * TICK
            x, z = course_point(tick, index - 1)
            speed = 0.0 if tick == 0 else 19.2
            bump = Y_BUMP_AT_TICK.get((condition, repetition, index))
            y = bump[1] if bump is not None and tick == bump[0] else 0.0
            moving_time = first_input_t + latency_s if tick == 1 else elapsed
            server.append({
                "ev": "b1_authoritative_sample", "t": round(moving_time, 6), "cid": cid,
                "client_index": index, "phase": 1, "seq": tick + 1, "tick": tick,
                "scenario_elapsed": round(elapsed, 6),
                "server_time": round(elapsed, 6),
                "x": x, "y": y, "z": z, "vx": 0.0, "vy": 0.0, "vz": 0.0,
                "speed": speed, "attached": False})

        server.append({"ev": "b1_server_phase", "t": 30.0, "cid": cid,
                       "client_index": index, "phase": 2})
        server.append({"ev": "b1_combat_setup", "t": 30.1, "cid": cid,
                       "client_index": index, "weapon": "chaingun", "target": "T1",
                       "spread_degrees": 0, "aim_override": True,
                       "x": start_x, "y": 0.0, "z": start_z,
                       "target_x": start_x, "target_y": 0.0, "target_z": start_z + 50})
        client.append({"ev": "b1_task_end", "t": 30.0, "elapsed": 25.0,
                       "task": "course"})
        client.append({"ev": "b1_task_start", "t": 30.0, "elapsed": 25.0,
                       "task": "combat"})

        for shot in range(SHOTS_PER_CLIENT):
            seq = 1000 + shot
            sent_t = 31.0 + shot
            confirm_ms = CONFIRM_BASE_MS[condition] + shot * 2.0 + index
            client.append({"ev": "command_sent", "t": sent_t, "client_index": index,
                           "seq": seq, "phase": 2, "move_x": 0.0, "move_y": 0.0,
                           "fire": True, "ski": False, "space": False,
                           "x": start_x, "y": 0.0, "z": start_z})
            server.append({"ev": "command_accepted", "t": sent_t + 0.01, "cid": cid,
                           "client_index": index, "seq": seq, "phase": 2,
                           "move_x": 0.0, "move_y": 0.0, "fire": True, "ski": False,
                           "space": False, "x": start_x, "y": 0.0, "z": start_z})
            server.append({"ev": "b1_shot_fired", "t": sent_t + 0.02, "cid": cid,
                           "client_index": index, "seq": seq, "weapon": "chaingun"})
            server.append({"ev": "b1_target_hit", "t": sent_t + 0.03, "cid": cid,
                           "client_index": index, "seq": seq, "hits": 1,
                           "damage": 11.0})
            client.append({"ev": "hit_confirmed",
                           "t": round(sent_t + confirm_ms / 1000.0, 6), "seq": seq,
                           "damage": 11.0})

        server.append({"ev": "b1_server_phase", "t": 55.0, "cid": cid,
                       "client_index": index, "phase": 3})
        server.append({"ev": "client_scenario_completed", "t": 55.1, "cid": cid,
                       "completed": 2, "expected": 2})
        client.extend([
            {"ev": "b1_task_end", "t": 55.0, "elapsed": 50.0, "task": "combat"},
            {"ev": "b1_run_complete", "t": 55.2, "client_index": index,
             "elapsed": 50.2},
            {"ev": "client_disconnected", "t": 55.3, "cid": cid,
             "reason": "[Disconnect Event][Client-1][ClosedByRemote] fixture."},
            {"ev": "session_end", "t": 55.4, "reason": "client_completed"},
        ])
        clients[index] = client

    for offset, backlog in enumerate(OVERRUNS.get((condition, repetition), [])):
        server.append({"ev": "tick_overrun", "t": 40.0 + offset, "backlog_ticks": backlog,
                       "reporter_instance_id": 101, "reporter_name": "Fixture"})

    server.append({"ev": "session_end", "t": 56.0, "reason": "client_completed"})
    server.sort(key=lambda event: event["t"])
    write_ndjson(directory / "server.ndjson", server)
    for index in (1, 2):
        clients[index].sort(key=lambda event: event["t"])
        write_ndjson(directory / f"client-{index}.ndjson", clients[index])


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    for condition, target_rtt, delay, jitter in CONDITIONS:
        for repetition in range(1, REPETITIONS + 1):
            build_run(condition, target_rtt, delay, jitter, repetition)
    OUT.joinpath("manifest.json").write_text(json.dumps({
        "schema": 1, "status": "failed", "started_at": "2026-08-02T00:00:00Z",
        "ended_at": "2026-08-02T00:10:00Z", "commit": "000000000000", "dirty": False,
        "unity": "6000.5.3f1", "executable_sha256": "ab" * 32,
        "prereg_sha256": "cd" * 32,
        "hardware": "synthetic fixture; not a machine",
        "os": "synthetic fixture", "repetitions": REPETITIONS, "debug": False,
        "calibration_repetitions": 0, "topology": "dedicated+2-standalone",
        "fixture": True,
    }, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    print(f"wrote {OUT}")


if __name__ == "__main__":
    main()
