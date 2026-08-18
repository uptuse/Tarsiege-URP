#!/usr/bin/env python3
"""In-base ski-glue session: ride the Forge Complex C circuit features live.

The gauntlet harness's sibling, pointed at the real base. The six gauntlet
pieces are runtime spawns and (until they are forge-authored into the scene)
unattributable to the simulation registry — one probe hit latches the host.
The COMPLEX, by contrast, is forge-stamped scene content: every route surface
is in manifest 6101 and bound at session bind, so glue can be exercised on it
today. This drives the features the owner actually asked to see.

Verdicts read the REAL latch: the bridge publishes `glued` and `glueNormal`
per observation. A feature passes only if the latch held for >= its floor AND
the ridden surface tilted past its per-feature bar (the ceiling run must pass
150 deg — upside down or it didn't happen). Speed retention is reported but
not gated; interiors carry momentum, the latch is the claim under test.

Feature waypoints come from Artifacts/basecomplex/traversals.json (skiLoop,
complex-local). World transform (root position + yaw) is passed in by the
caller, read live off the placed "Forge Complex C" scene root.

Usage:
  baseglue-feel.py --root 3480,180,1830 --yaw 240 [--feature ceiling ...]

Stdlib only. Port: --port or TARSIEGE_PLAY_PORT (default 47015).
Exit: 0 every feature passed - 1 a feature failed - 2 could not run.
"""

import argparse
import json
import math
import os
import socket
import sys
import time

GLUE_HOLD_FLOOR = 0.35          # fraction of samples with the latch held
WAYPOINT_REACH_M = 10.0         # advance the autopilot inside this radius
                                # (generous: under captureFramerate recording,
                                # wall-clock sampling maps to ~3 Hz game time)
SAMPLE_HZ = 10.0

# (name, waypoint index range in skiLoop [start, end inclusive], entry speed,
#  max seconds, tilt bar in degrees, hold floor override or None)
#
# THE INDICES ARE COUPLED to BaseComplexForge.TraversalSkiLoopLocal (exported to
# Artifacts/basecomplex/traversals.json by ForgeBaseComplex). If you edit that
# chain, re-map these ranges in the same change — EXPECTED_CHAIN_LEN below is
# the tripwire that turns a silent skew into a loud refusal.
# Tilt bars are per-feature: a roller spine peaks ~34 deg, the ceiling run is
# a 180 deg claim. One shared bar would either fail honest floors or pass a
# flat deck as a stunt.
FEATURES = [
    ("entry_halfpipe", (0, 4), 32.0, 6.0, 10.0, None),
    ("roller_spine", (15, 27), 34.0, 8.0, 18.0, None),
    ("launch_gap", (28, 32), 44.0, 6.0, 10.0, 0.20),  # includes real airtime
    ("ceiling_run", (33, 44), 52.0, 12.0, 150.0, None),
    ("exit_tube", (47, 54), 34.0, 9.0, 15.0, None),
]

# The bowl is not on the smoke chain (the chain skirts the aperture), so it is
# staged by geometry: enter at the west rim with tangential velocity and let
# the curvature-follow carry the carve. Local frame: bowl centre (0, -20),
# radius 18, pan at -9.
BOWL = ("bowl_carve", [(-16.5, 0.5, -20.0)], (0.0, 0.0, 30.0), 6.0, 35.0, None)


def send(line, port):
    with socket.create_connection(("127.0.0.1", port), timeout=4.0) as sock:
        sock.sendall((line.strip() + "\n").encode("utf-8"))
        buf = b""
        while not buf.endswith(b"\n"):
            chunk = sock.recv(65536)
            if not chunk:
                break
            buf += chunk
    return json.loads(buf.decode("utf-8"))


def local_to_world(local, root, yaw_deg):
    rad = math.radians(yaw_deg)
    c, s = math.cos(rad), math.sin(rad)
    x, y, z = local
    # Unity yaw (about +Y, clockwise looking down): x' = x cos + z sin, z' = -x sin + z cos
    return (root[0] + x * c + z * s, root[1] + y, root[2] - x * s + z * c)


def world_yaw(dx, dz):
    return math.degrees(math.atan2(dx, dz))


def me_from(observation):
    return observation.get("self") or {}


def tilt_deg(normal):
    ny = max(-1.0, min(1.0, float(normal[1])))
    return math.degrees(math.acos(ny))


def run_feature(name, world_points, entry_vel, seconds, tilt_bar, hold_floor,
                port, shots_dir):
    hold_floor = GLUE_HOLD_FLOOR if hold_floor is None else hold_floor
    start = world_points[0]
    send("teleport x=%.2f y=%.2f z=%.2f vx=%.2f vy=%.2f vz=%.2f"
         % (start[0], start[1] + 1.2, start[2],
            entry_vel[0], entry_vel[1], entry_vel[2]), port)
    send("intent move=0,1 ski=1 jet=0", port)

    samples = []
    target_index = 1
    deadline = time.time() + seconds
    shot_taken = False
    while time.time() < deadline:
        obs = send("observe", port)
        me = me_from(obs)
        pos = me.get("pos") or me.get("position")
        if pos is None:
            return {"feature": name, "verdict": "fail", "ok": False,
                    "failures": ["observe returned no avatar position"]}
        samples.append({
            "pos": pos,
            "speed": float(me.get("speed", 0.0)),
            "glued": bool(me.get("glued")),
            "normal": me.get("glueNormal") or [0.0, 1.0, 0.0],
        })

        # Autopilot: steer at the current waypoint, advance inside the radius.
        if target_index < len(world_points):
            tx, ty, tz = world_points[target_index]
            dx, dz = tx - pos[0], tz - pos[2]
            if math.sqrt(dx * dx + dz * dz) < WAYPOINT_REACH_M:
                target_index += 1
            else:
                send("intent yaw=%.2f move=0,1 ski=1" % world_yaw(dx, dz), port)
        elif len(world_points) > 1:
            break  # chain complete

        # One mid-run shot, once the latch has been seen held.
        if not shot_taken and samples[-1]["glued"] and len(samples) >= 3:
            send("screenshot name=baseglue_%s" % name, port)
            shot_taken = True
        time.sleep(1.0 / SAMPLE_HZ)

    send("intent move=0,0 ski=0", port)
    glued = [s for s in samples if s["glued"]]
    glued_frac = (len(glued) / float(len(samples))) if samples else 0.0
    max_tilt = max([tilt_deg(s["normal"]) for s in glued], default=0.0)
    speeds = [s["speed"] for s in samples] or [0.0]

    failures = []
    if glued_frac < hold_floor:
        failures.append("glue held for only %.0f%% of the run (floor %.0f%%)"
                        % (glued_frac * 100, hold_floor * 100))
    if max_tilt < tilt_bar:
        failures.append("max surface tilt %.1f deg under the %.1f deg bar"
                        % (max_tilt, tilt_bar))
    return {
        "feature": name,
        "verdict": "fail" if failures else "pass",
        "ok": not failures,
        "glued_fraction": round(glued_frac, 3),
        "max_surface_tilt_deg": round(max_tilt, 1),
        "chain_reached": "%d/%d" % (target_index, len(world_points)),
        "entry_speed": round(speeds[0], 1),
        "exit_speed": round(speeds[-1], 1),
        "min_speed": round(min(speeds), 1),
        "samples": len(samples),
        "failures": failures,
    }


def main(argv):
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", required=True,
                        help="complex root world position x,y,z")
    parser.add_argument("--yaw", type=float, default=240.0)
    parser.add_argument("--feature", action="append", default=None)
    parser.add_argument("--port", type=int,
                        default=int(os.environ.get("TARSIEGE_PLAY_PORT", "47015")))
    parser.add_argument("--wall-scale", type=float, default=1.0,
                        help="multiply feature durations: under reel recording "
                             "(captureFramerate) game time runs slower than "
                             "wall time, so rides need more wall seconds")
    args = parser.parse_args(argv)
    root = tuple(float(v) for v in args.root.split(","))

    chain = json.load(open(os.path.join(
        os.path.dirname(__file__), "..", "..",
        "Artifacts", "basecomplex", "traversals.json")))["skiLoop"]
    EXPECTED_CHAIN_LEN = 60
    if len(chain) != EXPECTED_CHAIN_LEN:
        print(json.dumps({
            "verdict": "could-not-run",
            "error": "skiLoop chain has %d points, this harness expects %d - "
                     "the chain changed; re-map FEATURES index ranges and update "
                     "EXPECTED_CHAIN_LEN together" % (len(chain), EXPECTED_CHAIN_LEN),
        }))
        return 2

    try:
        send("ping", args.port)
    except OSError as error:
        print(json.dumps({"verdict": "could-not-run", "error": str(error)}))
        return 2

    results = []
    for name, (i0, i1), speed, seconds, bar, floor in FEATURES:
        if args.feature and name not in args.feature:
            continue
        pts = [local_to_world(p, root, args.yaw) for p in chain[i0:i1 + 1]]
        d = (pts[1][0] - pts[0][0], pts[1][2] - pts[0][2])
        mag = math.sqrt(d[0] * d[0] + d[1] * d[1]) or 1.0
        vel = (d[0] / mag * speed, 0.0, d[1] / mag * speed)
        results.append(run_feature(name, pts, vel, seconds * args.wall_scale,
                                   bar, floor, args.port, None))

    if not args.feature or BOWL[0] in args.feature:
        name, locals_, lvel, seconds, bar, floor = BOWL
        pts = [local_to_world(p, root, args.yaw) for p in locals_]
        rad = math.radians(args.yaw)
        c, s = math.cos(rad), math.sin(rad)
        vel = (lvel[0] * c + lvel[2] * s, lvel[1], -lvel[0] * s + lvel[2] * c)
        results.append(run_feature(name, pts, vel, seconds * args.wall_scale,
                                   bar, floor, args.port, None))

    all_ok = all(r["ok"] for r in results)
    print(json.dumps({
        "verdict": "pass" if all_ok else "fail",
        "features": results,
        "note": "verdicts read the live glue latch (glued/glueNormal) from "
                "the bridge; screenshots land in the bridge's shot folder",
    }, indent=2))
    return 0 if all_ok else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
