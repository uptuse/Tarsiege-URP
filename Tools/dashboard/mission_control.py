#!/usr/bin/env python3
"""mission_control.py — Let Gravity Wait Mission Control, a dashboard for the game's owner.

One local web page that answers, in plain English and with a recommendation attached
to every single answer:

    Is my game server up?  Can people play right now?  What is Claude working on?
    What is waiting on ME?  Did anything break?

Design rules this file is built to:
  * It NEVER crashes on a missing data source. Every collector is wrapped; a source
    that is absent, unreadable, malformed, slow or lying degrades to an "unknown"
    tile that explains itself and still recommends a next step. A dashboard that
    500s is worse than no dashboard, because the owner cannot tell "I broke it"
    from "the game broke".
  * It reads. It does not run forges, take the editor lease, touch Unity, or write
    anything except its own cache. The one exception is `Tools/session/state_of_world.sh`,
    which it invokes as documented (that script maintains its own cache and is
    explicitly cheap + read-only).
  * Stdlib only, per the repo's new-tooling rules, with `--self-test` and a planted
    failing fixture (`--plant-failure`) that proves the self-test can go red.

Usage:
  python3 Tools/dashboard/mission_control.py                # serve + open a browser
  python3 Tools/dashboard/mission_control.py --no-browser
  python3 Tools/dashboard/mission_control.py --once         # print /api/status JSON, exit
  python3 Tools/dashboard/mission_control.py --self-test    # must be green
  python3 Tools/dashboard/mission_control.py --self-test --plant-failure   # must be RED

Exit: 0 pass · 1 fail · 2 could-not-run · 64 bad usage.
"""

import argparse
import concurrent.futures
import json
import os
import re
import socket
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.request
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

SCHEMA = "tarsiege-mission-control/1"
STATUS_SCHEMA = "tarsiege-mission-control-status/1"
DEFAULT_PORT = 8137
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
INDEX_HTML = os.path.join(HERE, "index.html")
PLAN_FILE = os.path.expanduser(
    "~/.claude/plans/please-enable-fable-5-pure-jellyfish.md")

# How long a built payload is reused. Short enough to feel live, long enough that
# leaving the page open all day does not re-shell gcloud every second.
CACHE_TTL_S = 15.0
# gcloud is a network round trip; it gets its own, much longer cache.
COST_CACHE_TTL_S = 300.0
HTTP_TIMEOUT_S = 3.0
COLLECT_DEADLINE_S = 20.0

BILLING_CONSOLE = "https://console.cloud.google.com/billing"
FREE_CREDIT_POOL_USD = 300.0

# Rough US on-demand list prices, USD/hour. This is a sanity estimate for a
# "should I turn that off?" decision, NOT an invoice — labelled as such in the UI.
VM_HOURLY_USD = {
    "e2-micro": 0.0084, "e2-small": 0.0168, "e2-medium": 0.0335,
    "e2-standard-2": 0.0670, "e2-standard-4": 0.1341, "e2-standard-8": 0.2682,
    "n2-standard-2": 0.0970, "n2-standard-4": 0.1940, "n2-standard-8": 0.3880,
    "c2-standard-8": 0.3416, "c2-standard-16": 0.6832,
    "c2d-standard-2": 0.0940, "c2d-standard-4": 0.1881,
    "c2d-standard-8": 0.3762, "c2d-standard-16": 0.7524,
    "c2d-standard-32": 1.5048,
}
VM_FALLBACK_USD_PER_VCPU = 0.047


# ---------------------------------------------------------------------------
# tiny helpers — all of these swallow failure by design
# ---------------------------------------------------------------------------

def read_text(path):
    try:
        with open(path, encoding="utf-8", errors="replace") as fh:
            return fh.read()
    except Exception:
        return None


def read_json(path):
    raw = read_text(path)
    if raw is None:
        return None
    try:
        return json.loads(raw)
    except Exception:
        return None


def as_dict(value):
    """Defensive: callers want a mapping, sources sometimes hand back a list."""
    return value if isinstance(value, dict) else {}


def as_list(value):
    if isinstance(value, list):
        return value
    if value in (None, ""):
        return []
    return [value]


def parse_env_file(text):
    """KEY=VALUE with '#' comments and optional quoting — live.env's format."""
    out = {}
    if not text:
        return out
    for line in text.splitlines():
        line = line.strip()
        if not line or line.startswith("#") or "=" not in line:
            continue
        key, value = line.split("=", 1)
        value = value.split(" #")[0].strip().strip('"').strip("'")
        out[key.strip()] = value
    return out


def iso(epoch):
    try:
        return time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime(float(epoch)))
    except Exception:
        return None


def parse_iso(text):
    """Accepts the handful of shapes this repo's JSON actually uses."""
    if not isinstance(text, str):
        return None
    candidate = text.strip().replace("Z", "").replace("T", " ")
    for fmt in ("%Y-%m-%d %H:%M:%S", "%Y-%m-%d %H:%M", "%Y-%m-%d"):
        try:
            return time.mktime(time.strptime(candidate, fmt)) - time.timezone
        except Exception:
            continue
    return None


def human_age(seconds):
    """'4 minutes ago' — the owner reads time, not epochs."""
    try:
        seconds = float(seconds)
    except Exception:
        return "at an unknown time"
    if seconds < 0:
        seconds = 0
    if seconds < 90:
        return "just now"
    minutes = seconds / 60.0
    if minutes < 60:
        return "%d minutes ago" % round(minutes)
    hours = minutes / 60.0
    if hours < 36:
        return "%d hour%s ago" % (round(hours), "" if round(hours) == 1 else "s")
    return "%d days ago" % round(hours / 24.0)


def plural(count, word, suffix="s"):
    return "%d %s%s" % (count, word, "" if count == 1 else suffix)


def money(value):
    if value >= 100:
        return "$%.0f" % value
    if value >= 1:
        return "$%.2f" % value
    return "$%.3f" % value


# ---------------------------------------------------------------------------
# Env — every side effect goes through here so --self-test can fake all of it
# ---------------------------------------------------------------------------

class Env:
    def __init__(self, root=ROOT, plan_file=PLAN_FILE, http=None, runner=None,
                 which=None, now=None):
        self.root = root
        self.plan_file = plan_file
        self._http = http
        self._runner = runner
        self._which = which
        self._now = now

    def path(self, *parts):
        return os.path.join(self.root, *parts)

    def exists(self, *parts):
        return os.path.exists(self.path(*parts))

    def mtime(self, *parts):
        try:
            return os.path.getmtime(self.path(*parts))
        except Exception:
            return None

    def now(self):
        return self._now() if self._now else time.time()

    def which(self, binary):
        if self._which is not None:
            return self._which(binary)
        for directory in os.environ.get("PATH", "").split(os.pathsep):
            candidate = os.path.join(directory, binary)
            if os.path.isfile(candidate) and os.access(candidate, os.X_OK):
                return candidate
        return None

    def run(self, args, timeout=20):
        """-> (returncode, stdout, stderr). Never raises."""
        if self._runner is not None:
            return self._runner(args, timeout)
        try:
            done = subprocess.run(args, capture_output=True, text=True,
                                  timeout=timeout, cwd=self.root)
            return done.returncode, done.stdout, done.stderr
        except subprocess.TimeoutExpired:
            return 124, "", "timed out after %ss" % timeout
        except Exception as exc:  # missing binary, permissions, anything
            return 127, "", str(exc)

    def http(self, url, method="GET", payload=None, timeout=HTTP_TIMEOUT_S):
        """-> (status:int|None, body:str, error:str|None). Never raises."""
        if self._http is not None:
            return self._http(url, method, payload, timeout)
        data = None
        headers = {"Accept": "application/json",
                   "User-Agent": "TarsiegeMissionControl/1"}
        if payload is not None:
            data = json.dumps(payload).encode("utf-8")
            headers["Content-Type"] = "application/json"
        request = urllib.request.Request(url, data=data, headers=headers,
                                         method=method)
        try:
            with urllib.request.urlopen(request, timeout=timeout) as response:
                body = response.read(200000).decode("utf-8", "replace")
                return response.status, body, None
        except urllib.error.HTTPError as exc:
            try:
                body = exc.read(200000).decode("utf-8", "replace")
            except Exception:
                body = ""
            return exc.code, body, None
        except urllib.error.URLError as exc:
            return None, "", str(getattr(exc, "reason", exc))
        except socket.timeout:
            return None, "", "timed out after %ss" % timeout
        except Exception as exc:
            return None, "", str(exc)


# ---------------------------------------------------------------------------
# tile construction
# ---------------------------------------------------------------------------

def tile(tid, title, state, headline, recommendation, sub=None, metrics=None,
         details=None, extra=None):
    """One card. `state` drives colour; `headline` is a sentence, never a metric."""
    card = {
        "id": tid,
        "title": title,
        "state": state,               # ok | attention | bad | unknown | idle
        "headline": headline,
        "sub": sub,
        "recommendation": recommendation,
        "metrics": metrics or [],
        "details": [[str(k), "" if v is None else str(v)]
                    for k, v in (details or [])],
        "hidden": False,
    }
    if extra:
        card.update(extra)
    return card


def unknown_tile(tid, title, why, recommendation):
    return tile(tid, title, "unknown",
                "I can't tell you this right now.", recommendation,
                sub=why, details=[("Reason", why)])


# ---------------------------------------------------------------------------
# collector 1 — SERVER
# ---------------------------------------------------------------------------

def collect_server(env):
    live_env_path = env.path("Tools", "infra", "live.env")
    raw = read_text(live_env_path)

    if raw is None:
        return tile(
            "server", "Your Server", "idle",
            "No live server yet — nobody can play.",
            "Nothing is deployed, so nothing is costing you money. When you want "
            "to go live, ask Claude to run the live-server deploy. It needs your "
            "Google Cloud account and takes about half an hour.",
            sub="This is expected right now — the server gets deployed at the "
                "end of the launch track.",
            metrics=[{"label": "Playing now", "value": "—"},
                     {"label": "Status", "value": "Not deployed"}],
            details=[("Config file", "Tools/infra/live.env (does not exist yet)"),
                     ("Template", "Tools/infra/live.env.example"),
                     ("Deploy command", "Tools/infra/deploy-live.sh create")],
            extra={"invite": None})

    cfg = parse_env_file(raw)
    public = cfg.get("PUBLIC_ADDRESS", "").strip()
    game_port = cfg.get("GAME_PORT", "7979").strip() or "7979"
    registry_port = cfg.get("REGISTRY_PUBLIC_PORT", "8080").strip() or "8080"
    base = cfg.get("REGISTRY_URL", "").strip().rstrip("/")
    if not base and public:
        base = "http://%s:%s" % (public, registry_port)
    server_name = cfg.get("SERVER_NAME", "Let Gravity Wait").strip() or "Let Gravity Wait"
    region = cfg.get("SERVER_REGION", "").strip() or cfg.get("REGION", "").strip()
    invite = "%s:%s" % (public, game_port) if public else None

    common_details = [
        ("Server name", server_name),
        ("Address players dial", invite or "not set in live.env"),
        ("Region", region or "not set"),
        ("Health page", (base + "/health") if base else "not set"),
    ]

    if not base:
        return tile(
            "server", "Your Server", "attention",
            "Your server is half set up — it has no public address yet.",
            "Ask Claude to finish the deploy: the address only exists after the "
            "machine is created, and it has to be written back into the settings "
            "file before anyone can find the game.",
            sub="Tools/infra/live.env exists, but PUBLIC_ADDRESS and REGISTRY_URL "
                "are both blank.",
            metrics=[{"label": "Playing now", "value": "—"},
                     {"label": "Status", "value": "Half set up"}],
            details=common_details, extra={"invite": None})

    status, body, error = env.http(base + "/health")
    health = {}
    try:
        parsed = json.loads(body) if body else {}
        health = parsed if isinstance(parsed, dict) else {}
    except Exception:
        health = {}

    checked_at = None
    for key in ("checked_at", "checked_at_iso", "at", "timestamp"):
        if health.get(key):
            checked_at = str(health[key])
            break

    detail_rows = list(common_details) + [
        ("Health check answered", "%s" % (status if status is not None
                                          else "no answer")),
        ("Health check said", (body or "").strip()[:400] or "nothing"),
        ("Watchdog last looked", checked_at or "not reported"),
    ]

    if error is not None or status is None:
        return tile(
            "server", "Your Server", "unknown",
            "I can't reach your server from this Mac.",
            "This is usually your own internet or a laptop that woke from sleep — "
            "try again in a minute. If it keeps saying this, ask Claude to check "
            "whether the machine is still running.",
            sub="Tried %s/health and got no answer at all (%s)." % (base, error),
            metrics=[{"label": "Playing now", "value": "?"},
                     {"label": "Status", "value": "No answer"}],
            details=detail_rows, extra={"invite": invite})

    if status != 200:
        reason = (body or "").strip()[:180] or "the health page did not say why"
        return tile(
            "server", "Your Server", "bad",
            "Your server is down — nobody can join right now.",
            "Ask Claude to restart the live server and say what happened. Do not "
            "send anyone an invite until this tile is green again.",
            sub="The server's own health page answered %s: %s" % (status, reason),
            metrics=[{"label": "Playing now", "value": "0"},
                     {"label": "Status", "value": "DOWN"}],
            details=detail_rows, extra={"invite": invite})

    # Up. Now ask the registry who is actually on it.
    players, capacity, listing_note = _collect_players(env, base)
    if players is None:
        headline = "Your server is up and answering."
        sub = ("It's healthy, but the player list didn't answer, so I can't tell "
               "you how many people are on it. %s" % listing_note)
        players_metric = "?"
        state = "ok"
    elif players == 0:
        headline = "Your server is up and waiting — nobody is playing yet."
        sub = "Healthy, empty, and ready for people to join."
        players_metric = "0"
        state = "ok"
    else:
        headline = ("Your server is up — 1 person playing right now."
                    if players == 1 else
                    "Your server is up — %d people playing right now." % players)
        sub = "Healthy and in use%s." % (" (%d of %d slots)" % (players, capacity)
                                         if capacity else "")
        players_metric = str(players)
        state = "ok"

    if players:
        recommendation = ("Leave it alone — people are on it. If you want to join "
                          "them, connect to %s." % (invite or "your server address"))
    else:
        recommendation = ("Nothing to do. When you're ready for a playtest, send "
                          "friends this address: %s." % (invite or "(not set yet)"))

    detail_rows.append(("Registry listing", listing_note))
    return tile(
        "server", "Your Server", state, headline, recommendation, sub=sub,
        metrics=[{"label": "Playing now", "value": players_metric},
                 {"label": "Status", "value": "UP"},
                 {"label": "Region", "value": region or "—"}],
        details=detail_rows, extra={"invite": invite})


def _collect_players(env, base):
    """POST /v1/list with compatibility 'any' so nothing is filtered out."""
    payload = {"schema": 1, "protocol_version": 1, "compatibility": "any",
               "content_hash": "0" * 64, "limit": 50}
    status, body, error = env.http(base + "/v1/list", method="POST",
                                   payload=payload)
    if error is not None or status is None:
        return None, None, "the server list did not answer (%s)" % error
    if status != 200:
        return None, None, ("the server list answered %s — it may be an older "
                            "registry build" % status)
    try:
        parsed = json.loads(body)
    except Exception:
        return None, None, "the server list sent something I could not read"
    servers = as_list(as_dict(parsed).get("servers"))
    total = 0
    capacity = 0
    for entry in servers:
        entry = as_dict(entry)
        try:
            total += int(entry.get("player_count") or 0)
            capacity += int(entry.get("max_players") or 0)
        except Exception:
            continue
    return total, capacity or None, "%s listed" % plural(len(servers), "server")


# ---------------------------------------------------------------------------
# collector 2 — CODE HEALTH
# ---------------------------------------------------------------------------

def collect_code_health(env, sow):
    verdicts = {}
    totals = {"total": 0, "passed": 0, "failed": 0}
    new_reds = []
    saw_any = False
    sources = []

    for mode in ("EditMode", "PlayMode"):
        result = _reddiff(env, mode)
        if result is None:
            # Fall back to whatever state_of_world already recorded.
            cached = as_dict(as_dict(sow.get("data")).get("tests")).get(mode)
            cached = as_dict(cached)
            if cached:
                summary = as_dict(cached.get("summary"))
                reddiff = as_dict(cached.get("reddiff"))
                result = {"verdict": reddiff.get("verdict"), "summary": summary,
                          "new_red": as_list(reddiff.get("new_red")),
                          "still_red_count": reddiff.get("still_red_count")}
                sources.append("%s: from the last recorded run" % mode)
            else:
                verdicts[mode] = None
                continue
        else:
            sources.append("%s: checked just now" % mode)

        saw_any = True
        verdicts[mode] = result.get("verdict")
        summary = as_dict(result.get("summary"))
        for key in totals:
            try:
                totals[key] += int(summary.get(key) or 0)
            except Exception:
                pass
        for item in as_list(result.get("new_red")):
            new_reds.append("%s — %s" % (mode, item))

    gates = as_dict(read_json(env.path(".claude", "session-state", "gates.json")))
    gate_rows = [(name, as_dict(value).get("verdict"))
                 for name, value in sorted(gates.items())]
    gate_age = env.mtime(".claude", "session-state", "gates.json")
    gate_note = ("last full check %s" % human_age(env.now() - gate_age)
                 if gate_age else "never recorded")

    detail_rows = [("Where these numbers come from", "; ".join(sources) or "nothing available"),
                   ("EditMode verdict", verdicts.get("EditMode") or "unknown"),
                   ("PlayMode verdict", verdicts.get("PlayMode") or "unknown"),
                   ("Known-issues ledger", "Tools/testledger/expected-failures.tsv"),
                   ("Gate results recorded", gate_note)]
    detail_rows += [("Gate: %s" % name, value or "—") for name, value in gate_rows]
    for item in new_reds:
        detail_rows.append(("NEW breakage", item))

    if not saw_any:
        return unknown_tile(
            "health", "Did Anything Break?",
            "No test results have been recorded yet, so there is nothing to compare.",
            "Ask Claude to run the tests once. Until then this tile is blind — "
            "which is not the same as everything being fine.")

    values = [v for v in verdicts.values() if v]
    regressed = any(str(v).upper() == "REGRESSED" for v in values)
    improved = any(str(v).upper() == "IMPROVED" for v in values)

    metrics = [{"label": "Checks run", "value": "{:,}".format(totals["total"])},
               {"label": "Passed", "value": "{:,}".format(totals["passed"])},
               {"label": "Known issues", "value": str(totals["failed"])}]

    if regressed:
        return tile(
            "health", "Did Anything Break?", "bad",
            "Yes — something that used to work is broken.",
            "Tell Claude: \"the tests say REGRESSED\". It should stop what it is "
            "doing and fix this before anything else ships. Don't run a playtest "
            "on a build in this state.",
            sub="%s newly broken: %s" % (plural(len(new_reds), "check"),
                                         "; ".join(new_reds[:3]) or "see details"),
            metrics=metrics, details=detail_rows)

    headline = "Nothing new is broken."
    sub = ("%s automated checks ran. %s pass. The %s that fail are old, known "
           "problems already written down and being tracked — none of them are "
           "new." % ("{:,}".format(totals["total"]), "{:,}".format(totals["passed"]),
                     totals["failed"]))
    if totals["failed"] == 0:
        sub = ("%s automated checks ran and every one of them passed."
               % "{:,}".format(totals["total"]))
    if improved:
        headline = "Nothing new is broken — and something got fixed."

    return tile(
        "health", "Did Anything Break?", "ok", headline,
        "Nothing for you to do. The number to watch is \"known issues\" — if it "
        "climbs and this tile turns red, that's when to ask about it.",
        sub=sub, metrics=metrics, details=detail_rows)


def _reddiff(env, mode):
    script = env.path("Tools", "testledger", "reddiff.py")
    if not os.path.exists(script):
        return None
    code, out, _err = env.run(["python3", script, "--mode", mode], timeout=25)
    if code not in (0, 1) or not out:
        return None
    try:
        parsed = json.loads(out)
    except Exception:
        return None
    return parsed if isinstance(parsed, dict) else None


# ---------------------------------------------------------------------------
# collector 3 — STATE OF WORLD (reused, never reimplemented)
# ---------------------------------------------------------------------------

def collect_state_of_world(env):
    """Prefer the script's own cache; only shell out when it has gone stale."""
    cache_path = env.path(".claude", "session-state", "state-of-world.json")
    cached = read_json(cache_path)
    age = env.now() - (env.mtime(".claude", "session-state",
                                 "state-of-world.json") or 0)
    if isinstance(cached, dict) and age < 300:
        return {"data": cached, "source": "cache", "age_s": age}

    script = env.path("Tools", "session", "state_of_world.sh")
    if os.path.exists(script):
        code, out, _err = env.run([script, "--cached"], timeout=45)
        if code == 0 and out:
            try:
                parsed = json.loads(out)
                if isinstance(parsed, dict):
                    return {"data": parsed, "source": "fresh", "age_s": 0}
            except Exception:
                pass
    if isinstance(cached, dict):
        return {"data": cached, "source": "stale-cache", "age_s": age}
    return {"data": {}, "source": "missing", "age_s": None}


def build_workshop(env, sow):
    data = as_dict(sow.get("data"))
    git = as_dict(data.get("git"))
    editor = as_dict(data.get("editor"))
    batch = as_dict(data.get("last_batch"))
    forge = as_dict(data.get("last_forge_run"))
    return {
        "branch": git.get("branch") or "unknown",
        "sha": git.get("sha") or "",
        "dirty_files": git.get("dirty_files"),
        "editor_open": bool(editor.get("open")),
        "last_step": batch.get("step"),
        "last_step_verdict": batch.get("verdict"),
        "last_forge_verdict": forge.get("verdict"),
        "source": sow.get("source"),
        "age": human_age(sow.get("age_s")) if sow.get("age_s") is not None else "unknown",
    }


# ---------------------------------------------------------------------------
# collector 4/5 — CLAUDE'S DESK + WAITING ON YOU (hand-maintained status.json)
# ---------------------------------------------------------------------------

def load_status_file(env):
    path = env.path("Tools", "dashboard", "status.json")
    raw = read_text(path)
    if raw is None:
        return None, "Tools/dashboard/status.json does not exist"
    try:
        parsed = json.loads(raw)
    except Exception as exc:
        return None, "Tools/dashboard/status.json is not valid JSON (%s)" % exc
    if not isinstance(parsed, dict):
        return None, "Tools/dashboard/status.json is not an object"
    return parsed, None


def _entry_text(entry, key="item"):
    """Accepts a bare string or an object — the file is hand-maintained."""
    if isinstance(entry, str):
        return entry, None
    entry = as_dict(entry)
    text = entry.get(key) or entry.get("title") or entry.get("name")
    detail = entry.get("detail") or entry.get("note") or entry.get("when")
    return (str(text) if text else None), (str(detail) if detail else None)


def collect_desk(env, status, status_error, plan):
    if status is None:
        return unknown_tile(
            "desk", "Claude's Desk",
            status_error or "the status file is missing",
            "Ask Claude to write Tools/dashboard/status.json — that one small "
            "file is what makes this panel tell you what it's doing.")

    working = []
    for entry in as_list(status.get("now_working_on")):
        text, detail = _entry_text(entry)
        if text:
            working.append({"text": text, "detail": detail})
    done = []
    for entry in as_list(status.get("recently_done")):
        text, detail = _entry_text(entry)
        if text:
            done.append({"text": text, "detail": detail})

    updated = parse_iso(status.get("updated_at")) or env.mtime(
        "Tools", "dashboard", "status.json")
    age_s = (env.now() - updated) if updated else None
    stale = age_s is not None and age_s > 36 * 3600

    if working:
        headline = status.get("headline") or working[0]["text"]
        state = "ok"
        recommendation = ("Nothing for you here — this is just so you know where "
                          "the work is. The tile above is the one that needs you.")
    else:
        headline = status.get("headline") or "Claude isn't recording any work in progress."
        state = "idle"
        recommendation = ("If you expected work to be happening, ask Claude what "
                          "it's doing and to update this panel.")

    if stale:
        state = "attention"
        recommendation = ("This panel hasn't been updated in %s, so treat it as "
                          "history rather than news. Ask Claude to refresh it."
                          % human_age(age_s))

    return tile(
        "desk", "Claude's Desk", state, headline, recommendation,
        sub="Last updated %s." % human_age(age_s) if age_s is not None
            else "Last updated at an unknown time.",
        metrics=[{"label": "In progress", "value": str(len(working))},
                 {"label": "Shipped recently", "value": str(len(done))}],
        details=[("Status file", "Tools/dashboard/status.json"),
                 ("Updated at", status.get("updated_at") or "not stated"),
                 ("The plan", plan.get("goal") or "not found"),
                 ("Plan file", plan.get("path") or "not found")]
        + [("Track", track) for track in plan.get("tracks", [])],
        extra={"working": working, "done": done,
               "checkpoints": plan.get("checkpoints", [])})


def collect_waiting(env, status, status_error):
    if status is None:
        return unknown_tile(
            "waiting", "Waiting On You",
            status_error or "the status file is missing",
            "Ask Claude to write Tools/dashboard/status.json. Until it exists I "
            "cannot promise you that nothing is waiting on you.")

    items = []
    for entry in as_list(status.get("waiting_on_you")):
        if isinstance(entry, str):
            items.append({"item": entry, "why_it_matters": None,
                          "how_to_do_it": None, "urgency": "soon"})
            continue
        entry = as_dict(entry)
        text = entry.get("item") or entry.get("title")
        if not text:
            continue
        items.append({
            "item": str(text),
            "why_it_matters": str(entry["why_it_matters"]) if entry.get("why_it_matters") else None,
            "how_to_do_it": str(entry["how_to_do_it"]) if entry.get("how_to_do_it") else None,
            "urgency": str(entry.get("urgency") or "soon"),
        })

    if not items:
        return tile(
            "waiting", "Waiting On You", "ok",
            "Nothing is waiting on you right now.",
            "Enjoy it. When something needs your decision, your money or your "
            "keyboard, it appears here first and everything else goes quiet.",
            metrics=[{"label": "Your open items", "value": "0"}],
            details=[("Status file", "Tools/dashboard/status.json")],
            extra={"items": []})

    urgent = [i for i in items if i["urgency"].lower() == "now"]
    headline = ("%s waiting on you." % plural(len(items), "thing")
                if len(items) != 1 else "One thing is waiting on you.")
    first = items[0]
    return tile(
        "waiting", "Waiting On You", "bad" if urgent else "attention",
        headline,
        first["how_to_do_it"] or "Start with the first item below.",
        sub=first["item"],
        metrics=[{"label": "Your open items", "value": str(len(items))},
                 {"label": "Needs you today", "value": str(len(urgent))}],
        details=[("Status file", "Tools/dashboard/status.json")],
        extra={"items": items})


# ---------------------------------------------------------------------------
# collector 6 — PLAYTEST READINESS
# ---------------------------------------------------------------------------

def collect_readiness(env, server_tile, health_tile, status):
    status = as_dict(status)
    playtest = as_dict(status.get("playtest"))
    checks = []

    server_state = server_tile.get("state")
    checks.append({
        "label": "A server is running that people can join",
        "done": server_state == "ok",
        "unknown": server_state == "unknown",
        "action": ("Ask Claude to deploy the live server. It is the last step of "
                   "the launch track and needs your Google Cloud account."),
    })

    win = env.exists("Builds", "Windows64", "LetGravityWait.exe")
    mac = env.exists("Builds", "Mac", "Let Gravity Wait.app")
    checks.append({
        "label": "The game is built for your friends' computers (Windows + Mac)",
        "done": bool(win and mac),
        "unknown": False,
        "action": ("Ask Claude to build the player downloads for Windows and Mac. "
                   "%s" % ("Windows is missing." if not win else "Mac is missing.")),
    })

    # Freshness: a client older than the server build means players would be
    # turned away at the door for running the wrong version.
    client_mtime = max([m for m in (env.mtime("Builds", "Windows64", "LetGravityWait.exe"),
                                    env.mtime("Builds", "Mac", "Let Gravity Wait.app"))
                        if m] or [0])
    server_mtime = env.mtime("Builds", "Linux64", "LetGravityWaitServer") or 0
    fresh = bool(client_mtime) and (not server_mtime
                                    or client_mtime >= server_mtime - 86400)
    checks.append({
        "label": "Those downloads match the server (same version)",
        "done": fresh and bool(win and mac),
        "unknown": not client_mtime,
        "action": ("Ask Claude to rebuild the Windows and Mac downloads — they are "
                   "older than the server build, and mismatched versions get your "
                   "friends turned away at the door with no explanation."),
    })

    published = playtest.get("downloads_published")
    checks.append({
        "label": "Friends have somewhere to download it from",
        "done": published is True,
        "unknown": published is None,
        "action": ("Ask Claude to publish the download links. Right now there is "
                   "nowhere to send people."),
    })

    invites = playtest.get("invites_sent")
    checks.append({
        "label": "Invites are out",
        "done": invites is True,
        "unknown": invites is None,
        "action": ("This one is yours: message the people you want in the "
                   "playtest. Aim high — you need far more invites than players, "
                   "because most people won't show."),
    })

    checks.append({
        "label": "Nothing new is broken in the game",
        "done": health_tile.get("state") == "ok",
        "unknown": health_tile.get("state") == "unknown",
        "action": ("Ask Claude to fix the newly broken checks before you invite "
                   "anyone."),
    })

    done_count = sum(1 for c in checks if c["done"])
    total = len(checks)
    pending = [c for c in checks if not c["done"]]
    next_action = pending[0]["action"] if pending else None

    if not pending:
        headline = "You're ready — everything a playtest needs is in place."
        state = "ok"
        recommendation = ("Pick a time, tell people, and be on the server five "
                          "minutes early so you're the first one in.")
    else:
        headline = "%d of %d things are ready for a playtest." % (done_count, total)
        state = "attention" if done_count >= total // 2 else "idle"
        recommendation = next_action

    return tile(
        "readiness", "Can People Play?", state, headline, recommendation,
        sub="The next thing standing in the way: %s" % (pending[0]["label"]
                                                        if pending else "nothing"),
        metrics=[{"label": "Ready", "value": "%d / %d" % (done_count, total)}],
        details=[("Windows build", "present" if win else "missing"),
                 ("Mac build", "present" if mac else "missing"),
                 ("Newest client build", iso(client_mtime) if client_mtime else "none"),
                 ("Newest server build", iso(server_mtime) if server_mtime else "none")],
        extra={"checks": checks, "done_count": done_count, "total": total,
               "next_action": next_action})


# ---------------------------------------------------------------------------
# collector 7 — COST (hidden entirely when gcloud is absent or unhappy)
# ---------------------------------------------------------------------------

def collect_cost(env):
    if not env.which("gcloud"):
        return None  # hidden — an owner without gcloud should not see an error

    project = ""
    for rel in (("Tools", "infra", "live.env"), ("Tools", "infra", "gcp.env")):
        cfg = parse_env_file(read_text(env.path(*rel)))
        if cfg.get("PROJECT_ID"):
            project = cfg["PROJECT_ID"]
            break

    args = ["gcloud", "compute", "instances", "list", "--format=json", "--quiet"]
    if project:
        args.append("--project=%s" % project)
    code, out, err = env.run(args, timeout=20)
    if code != 0 or not out:
        return None  # not signed in, no project, no network — say nothing
    try:
        instances = json.loads(out)
    except Exception:
        return None
    if not isinstance(instances, list):
        return None

    running = []
    stopped = []
    hourly = 0.0
    for entry in instances:
        entry = as_dict(entry)
        name = str(entry.get("name") or "?")
        machine = str(entry.get("machineType") or "").rsplit("/", 1)[-1]
        state = str(entry.get("status") or "").upper()
        rate = _hourly_usd(machine)
        row = {"name": name, "machine": machine, "status": state, "hourly": rate}
        if state == "RUNNING":
            running.append(row)
            hourly += rate
        else:
            stopped.append(row)

    details = [("Project", project or "(gcloud default)"),
               ("Prices", "rough US list prices, for a rule-of-thumb only — the "
                          "real number is on the Google billing page"),
               ("Billing page", BILLING_CONSOLE)]
    for row in running + stopped:
        details.append((row["name"], "%s · %s · about %s/hour"
                        % (row["machine"], row["status"].lower(),
                           money(row["hourly"]))))

    if not running:
        return tile(
            "cost", "What This Is Costing", "ok",
            "Nothing is running — you aren't spending anything right now.",
            "Nothing to do. Machines only cost money while they're switched on, "
            "and none are.",
            sub=("%s switched off and parked." % plural(len(stopped), "machine")
                 if stopped else "You have no cloud machines at all."),
            metrics=[{"label": "Running", "value": "0"},
                     {"label": "Burn rate", "value": "$0.00 / hr"},
                     {"label": "Free credits", "value": money(FREE_CREDIT_POOL_USD)}],
            details=details, extra={"billing_url": BILLING_CONSOLE})

    per_day = hourly * 24
    weekend = hourly * 48
    heavy = hourly >= 0.40
    return tile(
        "cost", "What This Is Costing", "attention" if heavy else "ok",
        "%s running — about %s an hour." % (plural(len(running), "machine"),
                                            money(hourly)),
        ("These are test machines, not your live game server. When the current "
         "test finishes, ask Claude to delete them — left running by accident "
         "over a weekend they'd eat about %s of your %s in free credits."
         % (money(weekend), money(FREE_CREDIT_POOL_USD)))
        if heavy else
        ("This is a small, cheap machine — roughly %s a day. Safe to leave on."
         % money(per_day)),
        sub="At this rate: %s a day, %s over a weekend." % (money(per_day),
                                                            money(weekend)),
        metrics=[{"label": "Running", "value": str(len(running))},
                 {"label": "Burn rate", "value": "%s / hr" % money(hourly)},
                 {"label": "A day at this rate", "value": money(per_day)}],
        details=details, extra={"billing_url": BILLING_CONSOLE})


def _hourly_usd(machine_type):
    if machine_type in VM_HOURLY_USD:
        return VM_HOURLY_USD[machine_type]
    match = re.search(r"-(\d+)$", machine_type or "")
    if match:
        try:
            return int(match.group(1)) * VM_FALLBACK_USD_PER_VCPU
        except Exception:
            pass
    return 0.05


# ---------------------------------------------------------------------------
# the plan file (read-only context for Claude's Desk)
# ---------------------------------------------------------------------------

def collect_plan(env):
    text = read_text(env.plan_file)
    if not text:
        return {"goal": None, "tracks": [], "checkpoints": [], "path": None}
    lines = text.splitlines()
    goal = None
    tracks = []
    checkpoints = []
    in_checkpoints = False
    for line in lines:
        stripped = line.strip()
        if goal is None and stripped.startswith("# "):
            goal = stripped[2:].strip()
        if stripped.startswith("## "):
            heading = stripped[3:].strip()
            in_checkpoints = heading.lower().startswith("user checkpoint")
            if heading.lower().startswith("track"):
                tracks.append(heading)
            continue
        if in_checkpoints and stripped:
            for part in re.split(r"(?:^|\s)\d+\.\s+", stripped):
                cleaned = re.sub(r"[*_`]", "", part).strip(" .")
                if len(cleaned) > 3:
                    checkpoints.append(cleaned)
    return {"goal": goal, "tracks": tracks, "checkpoints": checkpoints[:8],
            "path": env.plan_file}


# ---------------------------------------------------------------------------
# aggregation
# ---------------------------------------------------------------------------

def safe(name, func, *args, **kwargs):
    try:
        return func(*args, **kwargs)
    except Exception as exc:
        return unknown_tile(
            name, name.title(),
            "the check itself hit a problem: %s: %s" % (type(exc).__name__, exc),
            "This is a fault in the dashboard, not in your game. Tell Claude what "
            "this tile says and it can fix the dashboard.")


def build_payload(env, cost_tile=None, collect_cost_now=True):
    started = env.now()

    with concurrent.futures.ThreadPoolExecutor(max_workers=5) as pool:
        f_server = pool.submit(safe, "server", collect_server, env)
        f_sow = pool.submit(collect_state_of_world_safe, env)
        f_plan = pool.submit(collect_plan_safe, env)
        f_cost = pool.submit(safe_cost, env) if collect_cost_now else None

        server_tile = f_server.result(timeout=COLLECT_DEADLINE_S)
        sow = f_sow.result(timeout=COLLECT_DEADLINE_S)
        plan = f_plan.result(timeout=COLLECT_DEADLINE_S)
        if f_cost is not None:
            cost_tile = f_cost.result(timeout=COLLECT_DEADLINE_S)

    health_tile = safe("health", collect_code_health, env, sow)
    status, status_error = load_status_file(env)
    desk_tile = safe("desk", collect_desk, env, status, status_error, plan)
    waiting_tile = safe("waiting", collect_waiting, env, status, status_error)
    readiness_tile = safe("readiness", collect_readiness, env, server_tile,
                          health_tile, status)

    tiles = [waiting_tile, server_tile, readiness_tile, desk_tile, health_tile]
    if cost_tile is not None:
        tiles.append(cost_tile)

    verdict, headline, sub = _overall(waiting_tile, server_tile, health_tile,
                                      desk_tile)
    now = env.now()
    return {
        "schema": SCHEMA,
        "verdict": verdict,
        "headline": headline,
        "subhead": sub,
        "generated_at": now,
        "generated_at_iso": iso(now),
        "build_ms": int((now - started) * 1000),
        "tiles": tiles,
        "workshop": build_workshop(env, sow),
        "plan": plan,
    }


def collect_state_of_world_safe(env):
    try:
        return collect_state_of_world(env)
    except Exception as exc:
        return {"data": {}, "source": "error: %s" % exc, "age_s": None}


def collect_plan_safe(env):
    try:
        return collect_plan(env)
    except Exception:
        return {"goal": None, "tracks": [], "checkpoints": [], "path": None}


def safe_cost(env):
    try:
        return collect_cost(env)
    except Exception:
        return None  # a broken cost check hides itself rather than shouting


def _overall(waiting, server, health, desk):
    """One sentence at the top of the page, chosen by what actually matters."""
    waiting_items = waiting.get("items") or []
    if waiting.get("state") in ("bad", "attention") and waiting_items:
        count = len(waiting_items)
        return ("attention",
                "One thing needs you." if count == 1
                else "%d things need you." % count,
                waiting_items[0].get("item"))
    if health.get("state") == "bad":
        return ("attention", "Something broke that used to work.",
                health.get("sub"))
    if server.get("state") == "bad":
        return ("attention", "Your server is down.", server.get("sub"))
    if server.get("state") == "ok":
        return ("ok", server.get("headline"), desk.get("headline"))
    return ("ok", "Nothing needs you — work is in progress.",
            desk.get("headline"))


class StatusCache:
    def __init__(self, env, ttl=CACHE_TTL_S, cost_ttl=COST_CACHE_TTL_S):
        self.env = env
        self.ttl = ttl
        self.cost_ttl = cost_ttl
        self._lock = threading.Lock()
        self._payload = None
        self._built_at = 0.0
        self._cost = None
        self._cost_at = 0.0

    def get(self, force=False):
        with self._lock:
            now = self.env.now()
            if not force and self._payload and (now - self._built_at) < self.ttl:
                payload = dict(self._payload)
                payload["cache_age_s"] = round(now - self._built_at, 1)
                return payload
            cost_due = force or (now - self._cost_at) >= self.cost_ttl
            try:
                payload = build_payload(self.env, cost_tile=self._cost,
                                        collect_cost_now=cost_due)
            except Exception as exc:
                return {"schema": SCHEMA, "verdict": "unknown",
                        "headline": "The dashboard hit a problem building this page.",
                        "subhead": "%s: %s" % (type(exc).__name__, exc),
                        "generated_at": now, "generated_at_iso": iso(now),
                        "tiles": [], "workshop": {}, "cache_age_s": 0}
            if cost_due:
                self._cost = next((t for t in payload["tiles"]
                                   if t.get("id") == "cost"), None)
                self._cost_at = now
            self._payload = payload
            self._built_at = now
            payload = dict(payload)
            payload["cache_age_s"] = 0
            return payload


# ---------------------------------------------------------------------------
# HTTP
# ---------------------------------------------------------------------------

class Handler(BaseHTTPRequestHandler):
    server_version = "TarsiegeMissionControl/1"
    cache = None      # injected
    verbose = False

    def log_message(self, fmt, *args):
        if Handler.verbose:
            sys.stderr.write("[mc] %s\n" % (fmt % args))

    def _send(self, code, body, content_type):
        if isinstance(body, str):
            body = body.encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        try:
            self.wfile.write(body)
        except Exception:
            pass

    def do_GET(self):  # noqa: N802 — BaseHTTPRequestHandler's naming
        path = self.path.split("?", 1)[0]
        query = self.path.split("?", 1)[1] if "?" in self.path else ""
        if path in ("/", "/index.html"):
            html = read_text(INDEX_HTML)
            if html is None:
                self._send(500, "<h1>index.html is missing next to "
                                "mission_control.py</h1>", "text/html; charset=utf-8")
                return
            self._send(200, html, "text/html; charset=utf-8")
            return
        if path == "/api/status":
            payload = Handler.cache.get(force="fresh=1" in query)
            self._send(200, json.dumps(payload), "application/json")
            return
        if path == "/healthz":
            self._send(200, json.dumps({"verdict": "ok"}), "application/json")
            return
        self._send(404, json.dumps({"verdict": "not-found", "path": path}),
                   "application/json")


def port_in_use(port):
    probe = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    try:
        probe.settimeout(0.4)
        return probe.connect_ex(("127.0.0.1", port)) == 0
    finally:
        probe.close()


def serve(env, port, open_browser=True, verbose=False):
    url = "http://127.0.0.1:%d/" % port
    if port_in_use(port):
        sys.stderr.write("Mission Control is already running on %s\n" % url)
        if open_browser:
            webbrowser.open(url)
        return 0

    Handler.cache = StatusCache(env)
    Handler.verbose = verbose
    try:
        httpd = ThreadingHTTPServer(("127.0.0.1", port), Handler)
    except OSError as exc:
        sys.stderr.write(json.dumps({"verdict": "could-not-run",
                                     "reason": str(exc)}) + "\n")
        return 2

    sys.stderr.write("\n  Let Gravity Wait Mission Control -> %s\n"
                     "  (leave this running; press Ctrl-C to stop)\n\n" % url)
    if open_browser:
        threading.Timer(0.6, lambda: webbrowser.open(url)).start()
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        sys.stderr.write("\n  stopped.\n")
    finally:
        httpd.server_close()
    return 0


# ---------------------------------------------------------------------------
# self-test
# ---------------------------------------------------------------------------

def _write(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as fh:
        fh.write(text)


def _fixture_root(tmp, name):
    return os.path.join(tmp, name)


def _make_healthy_fixture(tmp):
    root = _fixture_root(tmp, "healthy")
    _write(os.path.join(root, "Tools", "infra", "live.env"),
           "PROJECT_ID=fixture-project\nSERVER_NAME=Let Gravity Wait\n"
           "SERVER_REGION=us-east\nPUBLIC_ADDRESS=198.51.100.10\n"
           "GAME_PORT=7979\nREGISTRY_PUBLIC_PORT=8080\n"
           "REGISTRY_URL=http://198.51.100.10:8080\n")
    _write(os.path.join(root, "Builds", "Windows64", "LetGravityWait.exe"), "x")
    os.makedirs(os.path.join(root, "Builds", "Mac", "Let Gravity Wait.app"), exist_ok=True)
    _write(os.path.join(root, "Builds", "Linux64", "LetGravityWaitServer"), "x")
    _write(os.path.join(root, "Tools", "dashboard", "status.json"), json.dumps({
        "schema": STATUS_SCHEMA,
        "updated_at": iso(time.time()),
        "headline": "Wave-3 fixes landing.",
        "now_working_on": [{"item": "Two-VM rehearsal"}, "A bare string item"],
        "waiting_on_you": [],
        "recently_done": [{"item": "64-player pass", "when": "2026-08-16"}],
        "playtest": {"invites_sent": True, "downloads_published": True},
    }))
    _write(os.path.join(root, ".claude", "session-state", "gates.json"),
           json.dumps({"smoke": {"verdict": "pass", "at": "2026-08-16T11:42Z"}}))
    # The collector only shells out to a checker that exists — the fake runner
    # answers for it, but the file has to be there for the real code path.
    _write(os.path.join(root, "Tools", "testledger", "reddiff.py"), "# fixture\n")
    return root


def _make_broken_fixture(tmp):
    """PLANTED FAILURE: a world where the server is down, tests regressed and
    the owner is blocking. If the dashboard shows this as fine, it is useless."""
    root = _fixture_root(tmp, "broken")
    _write(os.path.join(root, "Tools", "infra", "live.env"),
           "PUBLIC_ADDRESS=198.51.100.11\nREGISTRY_URL=http://198.51.100.11:8080\n")
    _write(os.path.join(root, "Tools", "dashboard", "status.json"), json.dumps({
        "updated_at": iso(time.time()),
        "now_working_on": ["Fixing the thing"],
        "waiting_on_you": [{"item": "Send the playtest invites",
                            "why_it_matters": "No players, no playtest.",
                            "how_to_do_it": "Message 30 people.",
                            "urgency": "now"}],
        "recently_done": [],
        "playtest": {"invites_sent": False, "downloads_published": False},
    }))
    _write(os.path.join(root, "Tools", "testledger", "reddiff.py"), "# fixture\n")
    return root


def _make_empty_fixture(tmp):
    root = _fixture_root(tmp, "empty")
    os.makedirs(root, exist_ok=True)
    return root


def _make_garbage_fixture(tmp):
    """Every file exists and every file is wrong."""
    root = _fixture_root(tmp, "garbage")
    _write(os.path.join(root, "Tools", "infra", "live.env"),
           "\x00\x01 not really = = = env\nREGISTRY_URL\n"
           "PUBLIC_ADDRESS=198.51.100.12\n")
    _write(os.path.join(root, "Tools", "dashboard", "status.json"), "{ this is not json")
    _write(os.path.join(root, ".claude", "session-state", "gates.json"), "[1, 2, 3]")
    _write(os.path.join(root, ".claude", "session-state", "state-of-world.json"),
           json.dumps({"tests": "not-an-object", "git": 12}))
    return root


def _fake_http(script):
    def http(url, method="GET", payload=None, timeout=None):
        for pattern, response in script:
            if pattern in url and (method == "GET" or pattern.endswith("list")
                                   or "list" not in url):
                return response
        return None, "", "fixture has no route for %s" % url
    return http


def _fake_runner(reddiff_verdict=None, new_red=None, summary=None):
    def runner(args, timeout=None):
        joined = " ".join(str(a) for a in args)
        if "reddiff.py" in joined:
            if reddiff_verdict is None:
                return 127, "", "no reddiff in this fixture"
            return (0 if reddiff_verdict != "REGRESSED" else 1), json.dumps({
                "verdict": reddiff_verdict,
                "summary": summary or {"total": 600, "passed": 590,
                                       "failed": 10, "skipped": 0},
                "new_red": new_red or [],
                "still_red_count": 10,
            }), ""
        if "state_of_world.sh" in joined:
            return 127, "", "no state_of_world in this fixture"
        if "gcloud" in joined:
            return 127, "", "no gcloud in this fixture"
        return 127, "", "unknown command in fixture"
    return runner


def self_test(plant_failure=False):
    import tempfile

    results = []

    def check(name, passed, detail=""):
        results.append({"check": name, "pass": bool(passed), "detail": detail})

    tmp = tempfile.mkdtemp(prefix="mission-control-selftest-")
    try:
        # ---- fixture 1: a healthy world -------------------------------------
        healthy_root = _make_healthy_fixture(tmp)
        healthy_env = Env(
            root=healthy_root, plan_file=os.path.join(tmp, "no-plan.md"),
            http=_fake_http([
                ("/health", (200, json.dumps({"ok": True,
                                              "checked_at": "2026-08-17T11:00:00Z"}), None)),
                ("/v1/list", (200, json.dumps({"servers": [
                    {"player_count": 3, "max_players": 64, "name": "Let Gravity Wait"}]}), None)),
            ]),
            runner=_fake_runner("SAME"),
            which=lambda b: None,  # no gcloud -> cost tile must vanish
        )
        payload = build_payload(healthy_env)
        by_id = {t["id"]: t for t in payload["tiles"]}

        check("healthy: payload carries a top-level verdict",
              payload.get("verdict") in ("ok", "attention", "unknown"),
              str(payload.get("verdict")))
        check("healthy: payload is JSON-serialisable",
              _is_json(payload))
        check("healthy: server tile is green",
              by_id["server"]["state"] == "ok", by_id["server"]["headline"])
        check("healthy: server headline states the live player count in words",
              "3 people playing" in by_id["server"]["headline"],
              by_id["server"]["headline"])
        check("healthy: code health says nothing new is broken",
              by_id["health"]["state"] == "ok", by_id["health"]["headline"])
        check("healthy: nothing is waiting on the owner",
              by_id["waiting"]["state"] == "ok", by_id["waiting"]["headline"])
        check("healthy: readiness counts every check as ready",
              by_id["readiness"]["state"] == "ok"
              and by_id["readiness"]["done_count"] == by_id["readiness"]["total"],
              by_id["readiness"]["headline"])
        check("healthy: cost tile is hidden when gcloud is absent",
              "cost" not in by_id, ",".join(sorted(by_id)))
        check("healthy: every tile carries a recommendation",
              all(t.get("recommendation") for t in payload["tiles"]),
              ",".join(t["id"] for t in payload["tiles"]
                       if not t.get("recommendation")))
        check("healthy: no tile headline leaks jargon at the owner",
              _no_jargon(payload["tiles"]), _jargon_hits(payload["tiles"]))

        # ---- fixture 2: PLANTED FAILURE -------------------------------------
        broken_root = _make_broken_fixture(tmp)
        broken_env = Env(
            root=broken_root, plan_file=os.path.join(tmp, "no-plan.md"),
            http=_fake_http([
                ("/health", (503, json.dumps({"ok": False,
                                              "reason": "unit inactive"}), None)),
                ("/v1/list", (503, "", None)),
            ]),
            runner=_fake_runner("REGRESSED", new_red=["Tarsiege.Tests.SkiSpeedTest"]),
            which=lambda b: None,
        )
        broken = build_payload(broken_env)
        broken_by_id = {t["id"]: t for t in broken["tiles"]}

        if plant_failure:
            # Prove the harness can fail: pretend the collector always says
            # "fine" and confirm the checks below go red.
            broken_by_id["health"] = dict(broken_by_id["health"])
            broken_by_id["health"]["state"] = "ok"
            broken_by_id["health"]["headline"] = "Nothing new is broken."
            broken_by_id["server"] = dict(broken_by_id["server"])
            broken_by_id["server"]["state"] = "ok"
            broken["verdict"] = "ok"

        check("planted: a downed server is reported as down",
              broken_by_id["server"]["state"] == "bad",
              broken_by_id["server"]["headline"])
        check("planted: a regression is reported as something breaking",
              broken_by_id["health"]["state"] == "bad",
              broken_by_id["health"]["headline"])
        check("planted: an urgent owner item raises the waiting tile",
              broken_by_id["waiting"]["state"] == "bad"
              and len(broken_by_id["waiting"]["items"]) == 1,
              broken_by_id["waiting"]["headline"])
        check("planted: the owner item keeps its why + how",
              all(broken_by_id["waiting"]["items"][0].get(k)
                  for k in ("why_it_matters", "how_to_do_it")))
        check("planted: readiness refuses to say the playtest is ready",
              broken_by_id["readiness"]["state"] != "ok",
              broken_by_id["readiness"]["headline"])
        check("planted: the page-level verdict is not 'ok'",
              broken["verdict"] != "ok", str(broken["verdict"]))

        # ---- fixture 3: nothing exists at all --------------------------------
        empty_env = Env(root=_make_empty_fixture(tmp),
                        plan_file=os.path.join(tmp, "no-plan.md"),
                        http=lambda *a, **k: (None, "", "no network in fixture"),
                        runner=_fake_runner(None), which=lambda b: None)
        empty = build_payload(empty_env)
        empty_by_id = {t["id"]: t for t in empty["tiles"]}
        check("empty world: still produces every tile",
              {"server", "readiness", "desk", "waiting", "health"} <= set(empty_by_id),
              ",".join(sorted(empty_by_id)))
        check("empty world: no tile pretends to be green",
              all(t["state"] in ("unknown", "idle", "attention")
                  for t in empty["tiles"]),
              ",".join("%s=%s" % (t["id"], t["state"]) for t in empty["tiles"]))
        check("empty world: 'no server yet' is explained, not errored",
              empty_by_id["server"]["state"] == "idle"
              and "No live server yet" in empty_by_id["server"]["headline"],
              empty_by_id["server"]["headline"])
        check("empty world: every tile still recommends something",
              all(t.get("recommendation") for t in empty["tiles"]))
        check("empty world: health tile admits it is blind rather than green",
              empty_by_id["health"]["state"] == "unknown",
              empty_by_id["health"]["headline"])

        # ---- fixture 4: every source exists and every source is malformed ----
        garbage_env = Env(root=_make_garbage_fixture(tmp),
                          plan_file=os.path.join(tmp, "no-plan.md"),
                          http=lambda *a, **k: (200, "<html>not json</html>", None),
                          runner=_fake_runner(None), which=lambda b: None)
        garbage = build_payload(garbage_env)
        garbage_by_id = {t["id"]: t for t in garbage["tiles"]}
        check("garbage in: nothing raises, a full payload still comes out",
              _is_json(garbage) and len(garbage["tiles"]) >= 5,
              str(len(garbage["tiles"])))
        check("garbage in: unreadable status.json degrades to 'unknown'",
              garbage_by_id["desk"]["state"] == "unknown"
              and garbage_by_id["waiting"]["state"] == "unknown",
              "%s/%s" % (garbage_by_id["desk"]["state"],
                         garbage_by_id["waiting"]["state"]))
        check("garbage in: a health page that answers junk never invents a "
              "player count",
              "playing right now" not in garbage_by_id["server"]["headline"]
              and garbage_by_id["server"]["state"] in ("ok", "attention", "unknown"),
              garbage_by_id["server"]["headline"])

        # ---- fixture 5: cost collector, with a fake gcloud --------------------
        cost_env = Env(root=_make_healthy_fixture(tmp),
                       plan_file=os.path.join(tmp, "no-plan.md"),
                       http=lambda *a, **k: (None, "", "offline"),
                       which=lambda b: "/usr/bin/gcloud" if b == "gcloud" else None,
                       runner=lambda args, timeout=None: (
                           (0, json.dumps([
                               {"name": "tarsiege-reh-server", "status": "RUNNING",
                                "machineType": "http://x/machineTypes/c2d-standard-8"},
                               {"name": "tarsiege-reh-clients", "status": "RUNNING",
                                "machineType": "http://x/machineTypes/c2d-standard-16"},
                               {"name": "old-box", "status": "TERMINATED",
                                "machineType": "http://x/machineTypes/e2-medium"}]), "")
                           if "gcloud" in " ".join(args) else (127, "", "n/a")))
        cost = collect_cost(cost_env)
        check("cost: two running machines are priced and flagged",
              cost is not None and cost["state"] == "attention"
              and "2 machines running" in cost["headline"],
              (cost or {}).get("headline", "hidden"))
        check("cost: the recommendation names deleting them",
              cost is not None and "delete" in cost["recommendation"].lower())

        idle_cost_env = Env(root=_make_healthy_fixture(tmp),
                            which=lambda b: "/usr/bin/gcloud",
                            runner=lambda args, timeout=None: (0, "[]", ""))
        idle_cost = collect_cost(idle_cost_env)
        check("cost: no machines means an explicit 'you are not spending' line",
              idle_cost is not None and idle_cost["state"] == "ok"
              and "aren't spending" in idle_cost["headline"],
              (idle_cost or {}).get("headline", "hidden"))

        broken_cost_env = Env(root=_make_healthy_fixture(tmp),
                              which=lambda b: "/usr/bin/gcloud",
                              runner=lambda args, timeout=None: (
                                  1, "", "ERROR: (gcloud) not logged in"))
        check("cost: an angry gcloud hides the tile instead of scaring the owner",
              collect_cost(broken_cost_env) is None)

        # ---- fixture 6: the real repo, if we are in it ------------------------
        if os.path.exists(os.path.join(ROOT, "CLAUDE.md")):
            live = build_payload(Env(root=ROOT), collect_cost_now=False)
            check("real repo: a payload builds without raising",
                  _is_json(live) and len(live["tiles"]) >= 5)
            check("real repo: every tile has a headline and a recommendation",
                  all(t.get("headline") and t.get("recommendation")
                      for t in live["tiles"]),
                  ",".join(t["id"] for t in live["tiles"]
                           if not (t.get("headline") and t.get("recommendation"))))

        # ---- the page itself --------------------------------------------------
        html = read_text(INDEX_HTML)
        check("page: index.html exists next to this script", html is not None)
        if html:
            external = [m for m in re.findall(r"https?://[^\s\"'<>)]+", html)
                        if not m.startswith("http://www.w3.org/")]
            check("page: no external requests are referenced in the page",
                  not external, ",".join(external[:5]))
            check("page: nothing is loaded from a CDN",
                  "src=\"http" not in html and "href=\"http" not in html)
            check("page: the page asks this server for its data",
                  "/api/status" in html)

    finally:
        import shutil
        shutil.rmtree(tmp, ignore_errors=True)

    failed = [r for r in results if not r["pass"]]
    report = {"verdict": "pass" if not failed else "fail",
              "tool": "mission_control.py",
              "planted_failure_mode": bool(plant_failure),
              "checks": len(results), "failed": len(failed),
              "failures": failed}
    print(json.dumps(report, indent=1))
    return 0 if not failed else 1


def _is_json(value):
    try:
        json.dumps(value)
        return True
    except Exception:
        return False


JARGON = ("reddiff", "asmdef", "NGO", "batchmode", "stdout", "traceback",
          "exit code", "asyncio", "systemd", "nginx", "subprocess")


def _no_jargon(tiles):
    return not _jargon_hits(tiles)


def _jargon_hits(tiles):
    hits = []
    for card in tiles:
        text = " ".join(str(card.get(k) or "") for k in
                        ("headline", "sub", "recommendation"))
        for word in JARGON:
            if word.lower() in text.lower():
                hits.append("%s:%s" % (card["id"], word))
    return ",".join(hits)


# ---------------------------------------------------------------------------
# main
# ---------------------------------------------------------------------------

def main(argv=None):
    parser = argparse.ArgumentParser(
        description="Let Gravity Wait Mission Control — a plain-English dashboard.",
        add_help=True)
    parser.add_argument("--port", type=int, default=DEFAULT_PORT)
    parser.add_argument("--no-browser", action="store_true",
                        help="don't open a browser window")
    parser.add_argument("--once", action="store_true",
                        help="print the /api/status JSON once and exit")
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--plant-failure", action="store_true",
                        help="with --self-test: break a collector on purpose; "
                             "the self-test MUST then report fail (exit 1)")
    parser.add_argument("--verbose", action="store_true")
    try:
        args = parser.parse_args(argv)
    except SystemExit as exc:
        return 64 if exc.code not in (0, None) else 0

    if args.plant_failure and not args.self_test:
        sys.stderr.write("--plant-failure only means anything with --self-test\n")
        return 64

    if args.self_test:
        try:
            return self_test(plant_failure=args.plant_failure)
        except Exception as exc:
            print(json.dumps({"verdict": "could-not-run",
                              "reason": "%s: %s" % (type(exc).__name__, exc)}))
            return 2

    env = Env()
    if args.once:
        try:
            print(json.dumps(StatusCache(env).get(force=True), indent=1))
            return 0
        except Exception as exc:
            print(json.dumps({"verdict": "could-not-run", "reason": str(exc)}))
            return 2

    return serve(env, args.port, open_browser=not args.no_browser,
                 verbose=args.verbose)


if __name__ == "__main__":
    sys.exit(main())
