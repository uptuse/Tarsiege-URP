#!/usr/bin/env python3
"""Client for the in-game PlayBridge (Assets/Scripts/Runtime/Playtest/).

One request per line ("verb key=value ..."), one JSON object back per line.
Every exchange is appended to a session transcript (JSONL) so a play session
leaves a reviewable trace — the repro artifact for findings.

Usage:
  play.py observe [radius=200]          # any bridge verb, args passed through
  play.py intent move=1,0 jet=1
  play.py raw "moveto x=900 z=1000 ski=1"
  play.py lookat x=902 y=140 z=1011     # client-side: observe -> yaw/pitch intent
  play.py repl                          # interactive line loop

Stdlib only. Port: --port or TARSIEGE_PLAY_PORT (default 47015).
Session log: TARSIEGE_PLAY_SESSION or Tools/playtest/sessions/<utc-date>.jsonl.
"""

import json
import math
import os
import socket
import sys
import time

DEFAULT_PORT = 47015
HOST = "127.0.0.1"
TIMEOUT_S = 12.0


def repo_root():
    return os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))


def session_path():
    explicit = os.environ.get("TARSIEGE_PLAY_SESSION")
    if explicit:
        return explicit
    d = os.path.join(repo_root(), "Tools", "playtest", "sessions")
    os.makedirs(d, exist_ok=True)
    return os.path.join(d, time.strftime("%Y%m%d", time.gmtime()) + ".jsonl")


def log_exchange(request, response):
    entry = {
        "ts": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
        "req": request,
        "resp": response,
    }
    try:
        with open(session_path(), "a") as f:
            f.write(json.dumps(entry, separators=(",", ":")) + "\n")
    except OSError as e:
        print("warn: session log write failed: %s" % e, file=sys.stderr)


def send(line, port):
    with socket.create_connection((HOST, port), timeout=TIMEOUT_S) as s:
        s.settimeout(TIMEOUT_S)
        s.sendall(line.encode("utf-8") + b"\n")
        buf = b""
        while not buf.endswith(b"\n"):
            chunk = s.recv(65536)
            if not chunk:
                break
            buf += chunk
    resp = buf.decode("utf-8", "replace").strip()
    try:
        parsed = json.loads(resp)
    except ValueError:
        parsed = {"ok": False, "error": "unparseable response", "raw": resp}
    log_exchange(line, parsed)
    return parsed


def cmd_lookat(args, port):
    """Compute yaw/pitch from the avatar's eye to a world point, then send intent."""
    kv = dict(a.split("=", 1) for a in args if "=" in a)
    try:
        target = (float(kv["x"]), float(kv["y"]), float(kv["z"]))
    except (KeyError, ValueError):
        return {"ok": False, "error": "lookat: need x= y= z="}
    obs = send("observe radius=1", port)
    self_state = obs.get("self") or {}
    eye = self_state.get("eye")
    if not eye:
        return {"ok": False, "error": "lookat: no avatar eye in observation"}
    dx, dy, dz = (target[0] - eye[0], target[1] - eye[1], target[2] - eye[2])
    yaw = math.degrees(math.atan2(dx, dz))
    horiz = math.hypot(dx, dz)
    pitch = max(-89.0, min(89.0, -math.degrees(math.atan2(dy, horiz))))
    return send("intent yaw=%.2f pitch=%.2f" % (yaw, pitch), port)


def repl(port):
    print("PlayBridge REPL — bridge verbs, 'quit' to exit.", file=sys.stderr)
    while True:
        try:
            line = input("> ").strip()
        except (EOFError, KeyboardInterrupt):
            break
        if not line:
            continue
        if line in ("quit", "exit"):
            break
        print(json.dumps(send(line, port), indent=2))


def main(argv):
    port = int(os.environ.get("TARSIEGE_PLAY_PORT", DEFAULT_PORT))
    args = list(argv[1:])
    if args and args[0] == "--port":
        port = int(args[1])
        args = args[2:]
    if not args:
        print(__doc__, file=sys.stderr)
        return 2

    verb = args[0]
    if verb == "repl":
        repl(port)
        return 0
    if verb == "lookat":
        result = cmd_lookat(args[1:], port)
    elif verb == "raw":
        result = send(" ".join(args[1:]), port)
    else:
        result = send(" ".join(args), port)

    print(json.dumps(result, indent=2))
    return 0 if result.get("ok") else 1


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv))
    except (ConnectionRefusedError, socket.timeout) as e:
        print(json.dumps({
            "ok": False,
            "error": "bridge unreachable (%s) — is the game running with "
                     "TARSIEGE_PLAY_BRIDGE=1 or Tools/playtest/ENABLE present?" % e,
        }))
        sys.exit(1)
