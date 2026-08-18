#!/usr/bin/env python3
"""Ski-glue feel harness: drive the live PlayBridge across the six gauntlet pieces.

Arms nothing by itself. The session must already be running with the gauntlet
installed — Tools/playtest/SKI_GLUE_ENABLE present, so SkiGlueGauntletDirector
places the course, turns `experimentalSkiGlue` on for the local player, and
publishes the piece anchors to Artifacts/skiglue/anchors.json.

For each piece this teleports the player onto its start pad WITH ENTRY SPEED
(the bridge's teleport carries a velocity, and glue refuses to engage below
glueMinSpeed — skiing up to speed first would make the run depend on the apron
rather than on the piece), sweeps the move intent to exercise the carve, polls
`observe`, and takes a screenshot for the owner's review reel.

WHAT IT SEES. The bridge publishes the REAL glue latch: `glued` and
`glueNormal` ride every observation (PlayObserver). A piece passes only if the
latch held for >= GLUE_HOLD_FLOOR of the run AND the glued surface tilted past
GLUE_TILT_FLOOR_DEG — a rider gliding along a flat deck never passes, whatever
their speed. (An earlier version judged by speed-retention proxies and once
called a fully frozen session a pass; the latch fields exist because of that.)

CAUTION — the six gauntlet pieces are RUNTIME SPAWNS on layer 16 and are NOT in
the simulation collider registry: arming SKI_GLUE_ENABLE latches the host fatal
the first time a ground probe hits a piece (docs/SKIGLUE_BASE_HANDOFF.md #2.1).
Until the gauntlet is forge-authored into the scene, use the BASE circuit
harness instead: Tools/playtest/baseglue-feel.py.

Usage:
  skiglue-feel.py                 # all six pieces
  skiglue-feel.py --piece halfpipe --piece dome
  skiglue-feel.py --speed 34 --seconds 3.5
  skiglue-feel.py --self-test     # verdict logic only, no bridge

Stdlib only. Port: --port or TARSIEGE_PLAY_PORT (default 47015).
Exit: 0 every piece passed · 1 a piece failed · 2 could not run.
"""

import argparse
import json
import math
import os
import socket
import sys
import time

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ANCHORS_PATH = os.path.join(REPO_ROOT, "Artifacts", "skiglue", "anchors.json")
SHOT_DIR = os.path.join(REPO_ROOT, "Artifacts", "skiglue", "shots")
DEFAULT_PORT = 47015
HOST = "127.0.0.1"
TIMEOUT_S = 12.0

# Order matters: it is the order the course is laid out in, so a transcript reads
# left to right along the gauntlet.
PIECES = ["quarterpipe", "halfpipe", "tube", "wallrun", "loop", "dome"]

# Per piece: how much of the entry speed must survive, and how far the rider may
# drop below the start pad before we call it a fall rather than a ride. The wall
# and the loop are the strict ones — there is nothing under them to stand on, so
# any real drop IS the failure.
# A run must hold the latch for at least this fraction of its samples, and the
# ridden surface must tilt at least this far off world-up. Both exist because a
# flat-deck slide passed the old proxy-only judge six times out of six.
GLUE_HOLD_FLOOR = 0.35
GLUE_TILT_FLOOR_DEG = 25.0

LIMITS = {
    "quarterpipe": (0.70, 12.0),
    "halfpipe": (0.70, 12.0),
    "tube": (0.65, 14.0),
    "wallrun": (0.75, 6.0),
    "loop": (0.65, 8.0),
    "dome": (0.60, 14.0),
}

# Move-intent sweep, one entry per fifth of the run: straight, then carve either
# way, so a piece is judged on more than a rail-straight pass.
MOVE_SWEEP = ["0,1", "1,1", "0,1", "-1,1", "0,1"]


def _play_module():
    """Reuse Tools/playtest/play.py when importable — it appends every exchange to
    the session transcript, which is the repro artifact a finding has to cite."""
    try:
        sys.path.insert(0, os.path.join(REPO_ROOT, "Tools", "playtest"))
        import play  # noqa: F401
        return play
    except Exception:
        return None


PLAY = _play_module()


def send(line, port):
    if PLAY is not None:
        return PLAY.send(line, port)
    with socket.create_connection((HOST, port), timeout=TIMEOUT_S) as s:
        s.settimeout(TIMEOUT_S)
        s.sendall(line.encode("utf-8") + b"\n")
        buf = b""
        while not buf.endswith(b"\n"):
            chunk = s.recv(65536)
            if not chunk:
                break
            buf += chunk
    try:
        return json.loads(buf.decode("utf-8", "replace").strip())
    except ValueError:
        return {"ok": False, "error": "unparseable response"}


def load_anchors():
    if not os.path.exists(ANCHORS_PATH):
        return None
    try:
        with open(ANCHORS_PATH) as f:
            return json.load(f).get("anchors") or None
    except (OSError, ValueError):
        return None


def judge(piece, samples, start_y):
    """Verdict for one piece from its observation samples.

    THE VERDICT IS THE GLUE LATCH. An earlier version of this file scored speed
    retention and fall distance as PROXIES, because the bridge did not publish
    glue state — and a player who slid across the flat approach deck without ever
    touching the piece satisfied both, so all six pieces reported "pass" for a
    session in which the mechanic never engaged. PlayObserver now publishes
    `glued` and `glueNormal`; a pass requires BOTH:

      * the latch was actually held for a meaningful stretch of the run, and
      * the glued surface left the horizontal — a floor is not a stunt. Riding
        a flat deck IS the failure this harness exists to catch, so a run that
        stays glued at normal (0,1,0) the whole way is a fail, not a pass.

    Speed retention is kept as a SECONDARY check (glue must not eat momentum)
    but it can no longer produce a green on its own.

    Pure, and separated from the socket work on purpose: --self-test exercises
    exactly this, so the thresholds can be proven to fail before any green from a
    live session is worth anything.
    """
    retention_floor, drop_budget = LIMITS.get(piece, (0.6, 15.0))
    speeds = [s["speed"] for s in samples]
    if not speeds:
        return {"piece": piece, "verdict": "no-data", "ok": False}

    entry = speeds[0]
    exit_speed = speeds[-1]
    retention = exit_speed / entry if entry > 0.01 else 0.0
    drop = start_y - min(s["y"] for s in samples)

    glued = [s for s in samples if s.get("glued")]
    glued_frac = len(glued) / float(len(samples))
    # How far the ridden surface tilted off world-up, in degrees.
    def tilt(sample):
        n = sample.get("glueNormal") or [0.0, 1.0, 0.0]
        y = max(-1.0, min(1.0, float(n[1])))
        return math.degrees(math.acos(y))
    max_tilt = max([tilt(s) for s in glued], default=0.0)

    failures = []
    if glued_frac < GLUE_HOLD_FLOOR:
        failures.append("glue held for only %.0f%% of the run (floor %.0f%%) — "
                        "the rider never latched to this piece"
                        % (glued_frac * 100, GLUE_HOLD_FLOOR * 100))
    if max_tilt < GLUE_TILT_FLOOR_DEG:
        failures.append("ridden surface never left the horizontal (max tilt %.1f deg, "
                        "floor %.1f deg) — this is a flat-deck run, not a %s"
                        % (max_tilt, GLUE_TILT_FLOOR_DEG, piece))
    if retention < retention_floor:
        failures.append("kept only %.0f%% of entry speed (floor %.0f%%)"
                        % (retention * 100, retention_floor * 100))
    if drop > drop_budget:
        failures.append("fell %.1f m below the start pad (budget %.1f m)"
                        % (drop, drop_budget))

    return {
        "piece": piece,
        "verdict": "pass" if not failures else "fail",
        "ok": not failures,
        "glued_fraction": round(glued_frac, 3),
        "max_surface_tilt_deg": round(max_tilt, 1),
        "entry_speed": round(entry, 2),
        "exit_speed": round(exit_speed, 2),
        "min_speed": round(min(speeds), 2),
        "retention": round(retention, 3),
        "max_drop_m": round(drop, 2),
        "samples": len(samples),
        "failures": failures,
    }


def run_piece(piece, anchor, port, speed, seconds, sample_hz):
    x, y, z = anchor
    send("intent move=0,0 ski=0 jet=0 yaw=0.00 pitch=0.00", port)
    send("teleport x=%.2f y=%.2f z=%.2f vz=%.2f" % (x, y + 1.0, z, speed), port)
    send("intent ski=1 move=0,1", port)

    total = max(1, int(seconds * sample_hz))
    period = 1.0 / sample_hz
    shot_at = total // 2
    samples = []
    for i in range(total):
        leg = min(len(MOVE_SWEEP) - 1, i * len(MOVE_SWEEP) // total)
        send("intent ski=1 move=%s" % MOVE_SWEEP[leg], port)
        obs = send("observe radius=1", port)
        me = (obs or {}).get("self") or {}
        pos = me.get("pos")
        if pos and "speed" in me:
            samples.append({
                "t": round(i * period, 2),
                "x": pos[0], "y": pos[1], "z": pos[2],
                "speed": me["speed"],
                "grounded": me.get("grounded"),
                "skiing": me.get("skiing"),
                "glued": bool(me.get("glued")),
                "glueNormal": me.get("glueNormal") or [0.0, 1.0, 0.0],
            })
        if i == shot_at:
            os.makedirs(SHOT_DIR, exist_ok=True)
            send("screenshot path=%s" % os.path.join(SHOT_DIR, piece + ".png"), port)
        time.sleep(period)

    send("intent move=0,0 ski=0", port)
    result = judge(piece, samples, y + 1.0)
    result["shot"] = os.path.join("Artifacts", "skiglue", "shots", piece + ".png")
    return result


def self_test():
    """Planted red before any green is trusted: a clean wall ride passes, a rider
    who lost the wall and fell must not."""
    held = [{"y": 100.0, "speed": 30.0 - i * 0.05} for i in range(30)]
    fell = [{"y": 100.0 - i * 1.5, "speed": 30.0 - i * 0.8} for i in range(30)]
    good = judge("wallrun", held, 100.0)
    bad = judge("wallrun", fell, 100.0)
    ok = good["ok"] and not bad["ok"] and len(bad["failures"]) == 2
    print(json.dumps({
        "verdict": "self-test-pass" if ok else "self-test-FAIL",
        "held": good, "fell": bad,
    }, indent=2))
    return 0 if ok else 1


def main(argv):
    ap = argparse.ArgumentParser(add_help=True)
    ap.add_argument("--port", type=int,
                    default=int(os.environ.get("TARSIEGE_PLAY_PORT", DEFAULT_PORT)))
    ap.add_argument("--piece", action="append", choices=PIECES)
    ap.add_argument("--speed", type=float, default=32.0)
    ap.add_argument("--seconds", type=float, default=3.0)
    ap.add_argument("--sample-hz", type=float, default=10.0)
    ap.add_argument("--self-test", action="store_true")
    args = ap.parse_args(argv[1:])

    if args.self_test:
        return self_test()

    anchors = load_anchors()
    if not anchors:
        print(json.dumps({
            "verdict": "could-not-run",
            "error": "no %s — start the game with Tools/playtest/SKI_GLUE_ENABLE "
                     "present so SkiGlueGauntletDirector publishes the course."
                     % os.path.relpath(ANCHORS_PATH, REPO_ROOT),
        }, indent=2))
        return 2

    ping = send("ping", args.port)
    if not ping.get("ok"):
        print(json.dumps({
            "verdict": "could-not-run",
            "error": "bridge unreachable — is the game running with "
                     "TARSIEGE_PLAY_BRIDGE=1 or Tools/playtest/ENABLE present?",
            "ping": ping,
        }, indent=2))
        return 2

    wanted = args.piece or PIECES
    results = []
    for piece in wanted:
        anchor = anchors.get(piece)
        if not anchor:
            results.append({"piece": piece, "verdict": "missing-anchor", "ok": False})
            continue
        results.append(run_piece(piece, anchor, args.port,
                                 args.speed, args.seconds, args.sample_hz))

    failed = [r for r in results if not r.get("ok")]
    print(json.dumps({
        "verdict": "pass" if not failed else "fail",
        "entry_speed_requested": args.speed,
        "pieces": results,
        "shots": os.path.relpath(SHOT_DIR, REPO_ROOT),
        "note": "speed retention and fall distance are PROXIES for the glue latch, "
                "which the bridge does not publish; the screenshots are the "
                "owner-facing evidence.",
    }, indent=2))
    return 1 if failed else 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv))
    except (ConnectionRefusedError, socket.timeout, OSError) as e:
        print(json.dumps({"verdict": "could-not-run", "error": str(e)}, indent=2))
        sys.exit(2)
