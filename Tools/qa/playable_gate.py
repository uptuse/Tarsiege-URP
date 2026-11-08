#!/usr/bin/env python3
"""Playable State Gate — assert a real built client had a PLAYABLE session.

WHY THIS EXISTS
    A player joined the live dedicated server and spawned at the world origin, 0 m/s,
    outside the map. All 1,277 unit tests passed. The build launched, connected, spawned
    a player, and exchanged 1,178 baselines and 2,346 corrections. It was simply not
    PLAYABLE. The runtime degraded gracefully -- logged a warning, used a fallback
    position -- and nothing asserted that the resulting game state was sane.

    Every existing gate asks "did it run?". This one asks "was it a game?".

WHAT IT DOES
    Drives a real built player headlessly (local two-process pair, or a client against a
    remote host), then evaluates six independent predicate classes over the resulting
    NDJSON traces and stdout logs. Each predicate reports pass/fail/skipped WITH the
    evidence line that decided it.

HOUSE RULES
    stdlib only. JSON out with a top-level `verdict`. Exit 0 pass / 1 fail / 2
    could-not-run -- and 2 is a failure, never a skip. `--self-test` runs a golden
    fixture green and a planted-red fixture per predicate, and FAILS if any planted red
    comes back green.

HONESTY CONTRACT
    The gate reports `skipped` and refuses to go green rather than passing a predicate it
    could not really evaluate. Placement sanity in particular is a PROXY (see
    `predicate_placement_sanity`) and it is `skipped` -- not `pass` -- whenever the
    server log that carries the signal is not reachable. A proxy that can silently pass
    is worse than an honest "cannot assert".

See Tools/qa/README.md for what this gate cannot prove.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import signal
import subprocess
import sys
import tempfile
import time
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, Iterable, Sequence

HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parent.parent

FORBIDDEN_TSV = HERE / "forbidden-log-lines.tsv"
ALLOWLIST_TSV = HERE / "console-allowlist.tsv"
A2_EVIDENCE_BASELINE = REPO_ROOT / "Tools" / "boundary" / "a2" / "evidence-baseline.tsv"

DEFAULT_APP = REPO_ROOT / "Builds" / "Mac" / "Let Gravity Wait.app"
DEFAULT_PORT = 7979
DEFAULT_SECONDS = 20

# A shipped Unity player log carries no severity prefix on Debug.LogError, so a line is
# classified by signature. The first four come from Tools/boundary/a2/config.tsv
# (evidence_error_pattern) so the two gates agree on what an error looks like; the rest
# are player-log signatures that a compile-log-derived pattern set never needed.
ERROR_SIGNATURES = re.compile(
    r"(error CS[0-9]+"
    r"|Exception:"
    r"|Unhandled Exception"
    r"|\[Error\]"
    r"|EXCEPTION"
    r"|^\s+at .+ \[0x[0-9a-fA-F]+\] in "
    r"|Fatal error"
    r"|Segmentation fault"
    r"|Stack overflow"
    r"|Aborted \(core dumped\))"
)
WARNING_SIGNATURES = re.compile(r"(warning CS[0-9]+|\[Warning\]|\[Warn\]|WARNING:)")

# Placement: how far from the world origin a real spawn must be. SpawnAllocator's
# documented fallback is (0, 2, 0); any real flag-stand spawn on this map is hundreds of
# metres out. Only consulted when the trace actually carries a position (see
# `recommend a trace addition` in README.md) -- today it never does.
FALLBACK_ORIGIN_RADIUS_M = 50.0


class GateError(RuntimeError):
    """Something made the gate unable to run. Always exit 2, never a skip."""


# --------------------------------------------------------------------------- data


@dataclass
class ForbiddenRow:
    pattern: str
    regex: re.Pattern[str]
    severity: str
    predicate_class: str
    why: str
    owner: str


@dataclass
class AllowRow:
    severity: str
    max_count: int | None  # None == unbounded ("*")
    regex: re.Pattern[str]
    note: str
    source: str


@dataclass
class Predicate:
    id: str
    title: str
    status: str  # pass | fail | skipped
    evidence: str
    required: bool = True
    detail: dict[str, Any] = field(default_factory=dict)

    def as_json(self) -> dict[str, Any]:
        return {
            "id": self.id,
            "title": self.title,
            "status": self.status,
            "required": self.required,
            "evidence": self.evidence,
            "detail": self.detail,
        }


@dataclass
class Session:
    """Everything the predicates are allowed to look at."""

    client_trace: list[dict[str, Any]] | None
    client_log: list[str] | None
    server_trace: list[dict[str, Any]] | None
    server_log: list[str] | None
    client_exit: int | None = None
    server_exit: int | None = None
    mode: str = "unknown"
    paths: dict[str, str] = field(default_factory=dict)

    def counts(self, events: Iterable[dict[str, Any]] | None) -> dict[str, int]:
        tally: dict[str, int] = {}
        for event in events or ():
            name = str(event.get("ev", ""))
            tally[name] = tally.get(name, 0) + 1
        return tally


# --------------------------------------------------------------------------- tsv


def _read_tsv_rows(path: Path, expected_header: Sequence[str]) -> list[list[str]]:
    try:
        text = path.read_text(encoding="utf-8")
    except OSError as exc:
        raise GateError(f"cannot read {path}: {exc}") from exc
    rows: list[list[str]] = []
    header_seen = False
    for number, raw in enumerate(text.splitlines(), 1):
        if not raw.strip() or raw.lstrip().startswith("#"):
            continue
        cells = raw.split("\t")
        if not header_seen:
            if [c.strip() for c in cells] != list(expected_header):
                raise GateError(
                    f"{path}:{number}: header drifted; expected "
                    f"{list(expected_header)!r}, got {cells!r}"
                )
            header_seen = True
            continue
        if len(cells) != len(expected_header):
            raise GateError(
                f"{path}:{number}: expected {len(expected_header)} tab-separated "
                f"columns, got {len(cells)}"
            )
        rows.append(cells)
    if not header_seen:
        raise GateError(f"{path}: no header row found")
    return rows


def load_forbidden(path: Path = FORBIDDEN_TSV) -> list[ForbiddenRow]:
    rows = _read_tsv_rows(
        path, ("pattern", "severity", "predicate_class", "why_it_matters", "owner")
    )
    out: list[ForbiddenRow] = []
    for pattern, severity, klass, why, owner in rows:
        if severity not in ("fatal", "warn", "info"):
            raise GateError(f"{path}: severity must be fatal|warn|info, got {severity!r}")
        if klass not in ("placement", "degradation"):
            raise GateError(
                f"{path}: predicate_class must be placement|degradation, got {klass!r}"
            )
        if not why.strip() or not owner.strip():
            raise GateError(f"{path}: row {pattern!r} needs a why_it_matters and an owner")
        if severity != "fatal" and "owner reviewed" not in why:
            raise GateError(
                f"{path}: row {pattern!r} is downgraded to {severity!r} but its "
                "why_it_matters does not carry the '— owner reviewed' justification. "
                "The default for a swept phrase is fatal."
            )
        try:
            regex = re.compile(pattern, re.IGNORECASE)
        except re.error as exc:
            raise GateError(f"{path}: bad regex {pattern!r}: {exc}") from exc
        out.append(ForbiddenRow(pattern, regex, severity, klass, why, owner))
    if not out:
        raise GateError(f"{path}: no rows; an empty denylist would pass anything")
    return out


def load_allowlist(
    path: Path = ALLOWLIST_TSV, a2: Path = A2_EVIDENCE_BASELINE
) -> list[AllowRow]:
    out: list[AllowRow] = []
    for source, tsv in (("a2-evidence-baseline", a2), ("qa-console-allowlist", path)):
        if not tsv.is_file():
            if source == "a2-evidence-baseline":
                continue  # optional: the A2 baseline is deny-listed and may be absent
            raise GateError(f"missing allowlist: {tsv}")
        rows = _read_tsv_rows(tsv, ("severity", "max_count", "pattern", "note"))
        for severity, max_count, pattern, note in rows:
            if severity not in ("error", "warning"):
                raise GateError(f"{tsv}: severity must be error|warning, got {severity!r}")
            if max_count.strip() == "*":
                bound: int | None = None
            else:
                try:
                    bound = int(max_count)
                except ValueError as exc:
                    raise GateError(
                        f"{tsv}: max_count must be an integer or '*', got {max_count!r}"
                    ) from exc
            try:
                regex = re.compile(pattern)
            except re.error as exc:
                raise GateError(f"{tsv}: bad regex {pattern!r}: {exc}") from exc
            out.append(AllowRow(severity, bound, regex, note, source))
    return out


# --------------------------------------------------------------------------- io


def load_trace(path: Path | None) -> list[dict[str, Any]] | None:
    if path is None or not path.is_file():
        return None
    events: list[dict[str, Any]] = []
    raw = path.read_text(encoding="utf-8", errors="replace").splitlines()
    last = len(raw)
    for number, line in enumerate(raw, 1):
        line = line.strip()
        if not line:
            continue
        try:
            value = json.loads(line)
        except json.JSONDecodeError as exc:
            # A SIGKILLed writer can leave ONE torn final line, and only the final line.
            # Tolerating anything earlier would quietly shrink the event set, and a
            # predicate counting a shrunken set is a false green waiting to happen.
            if number == last:
                continue
            raise GateError(
                f"{path}:{number}: malformed NDJSON ({exc}). Only a torn FINAL line is "
                "tolerated; corruption earlier in the trace makes every count unsafe."
            ) from exc
        if isinstance(value, dict):
            events.append(value)
    return events


def load_log(path: Path | None) -> list[str] | None:
    if path is None or not path.is_file():
        return None
    return path.read_text(encoding="utf-8", errors="replace").splitlines()


def _first_match(lines: Iterable[str], regex: re.Pattern[str]) -> tuple[int, str] | None:
    for number, line in enumerate(lines, 1):
        if regex.search(line):
            return number, line.strip()
    return None


# --------------------------------------------------------------------- predicates


def predicate_connected_and_spawned(session: Session) -> Predicate:
    pid, title = "connected_and_spawned", "Connected & spawned"
    if session.client_trace is None:
        return Predicate(pid, title, "skipped", "no client trace was produced")

    counts = session.counts(session.client_trace)
    server_counts = session.counts(session.server_trace)
    detail: dict[str, Any] = {
        "session_start": counts.get("session_start", 0),
        "client_connected": counts.get("client_connected", 0),
        "session_state_connected": sum(
            1
            for e in session.client_trace
            if e.get("ev") == "session_state" and e.get("state") == "Connected"
        ),
        "baseline_received": counts.get("baseline_received", 0),
        "baseline_applied": counts.get("baseline_applied", 0),
        "player_spawned_server_side": server_counts.get("player_spawned", 0),
        "client_exit_code": session.client_exit,
    }

    if detail["session_start"] < 1:
        return Predicate(pid, title, "fail", "client trace has no session_start event", detail=detail)

    if session.client_exit not in (None, 0):
        end = [e for e in session.client_trace if e.get("ev") == "session_end"]
        reason = end[-1].get("reason") if end else "no session_end event"
        return Predicate(
            pid,
            title,
            "fail",
            f"client process exited {session.client_exit} (session_end reason: {reason})",
            detail=detail,
        )

    connected = detail["client_connected"] > 0 or detail["session_state_connected"] > 0
    if not connected:
        return Predicate(
            pid, title, "fail", "client never reached Connected (no client_connected "
            "event and no session_state=Connected)", detail=detail
        )

    if detail["baseline_received"] < 1:
        return Predicate(
            pid, title, "fail",
            "client connected but received 0 baselines — it is a spectator of nothing",
            detail=detail,
        )

    # player_spawned is emitted SERVER-side (NetworkSessionController.cs:731). A client
    # trace cannot carry it, so the client-visible proof of an owned entity is
    # baseline_applied. Both are reported; neither is invented.
    if session.server_trace is not None and detail["player_spawned_server_side"] < 1:
        return Predicate(
            pid, title, "fail",
            "server trace records no player_spawned event for this session",
            detail=detail,
        )
    if detail["baseline_applied"] < 1 and detail["player_spawned_server_side"] < 1:
        return Predicate(
            pid, title, "fail",
            "no baseline was ever APPLIED and no server-side player_spawned is visible — "
            "the client has no entity",
            detail=detail,
        )

    return Predicate(
        pid, title, "pass",
        f"connected; baseline_received={detail['baseline_received']} "
        f"baseline_applied={detail['baseline_applied']} "
        f"player_spawned(server)={detail['player_spawned_server_side']}",
        detail=detail,
    )


def predicate_placement_sanity(
    session: Session, forbidden: list[ForbiddenRow]
) -> Predicate:
    """THE predicate the launch blocker motivated.

    SIGNAL STRENGTH, stated plainly because it decides how much this is worth:

    * DIRECT (strong) -- only if the trace carries a position. It does not today:
      `player_spawned` carries {cid, entity} and nothing else, and `baseline_applied`
      carries {entity, tick, owner}. If a `spawn_placed` event with x/y/z (and an
      allocator-quality field) is ever added, this function uses it automatically and
      reports signal="direct". See README.md.

    * PROXY (weak) -- absence of the fallback-spawn warning in the SERVER log. It proves
      the code path that logs the fallback did not run. It does NOT prove the player
      landed somewhere playable: any placement bug that does not log is invisible to it.

    * UNASSERTABLE -- no server log. The RespawnManager warning is emitted server-side,
      so a client log cannot carry it. Reported `skipped`, never `pass`. This is the
      normal outcome of a remote run against a host whose log you cannot read.
    """
    pid, title = "placement_sanity", "Placement sanity (not at a fallback position)"

    # --- direct signal, if the trace ever grows one.
    positioned: list[dict[str, Any]] = []
    for events in (session.server_trace, session.client_trace):
        for event in events or ():
            if event.get("ev") in ("spawn_placed", "player_spawned") and "x" in event:
                positioned.append(event)
    if positioned:
        bad: list[dict[str, Any]] = []
        for event in positioned:
            try:
                x, y, z = float(event["x"]), float(event.get("y", 0.0)), float(event["z"])
            except (KeyError, TypeError, ValueError):
                continue
            quality = str(event.get("quality", "")).lower()
            distance = (x * x + y * y + z * z) ** 0.5
            if quality == "fallback" or distance < FALLBACK_ORIGIN_RADIUS_M:
                bad.append({"event": event, "distance_from_origin_m": round(distance, 2)})
        detail = {
            "signal": "direct",
            "strength": "strong",
            "placements": len(positioned),
            "rejected": bad,
        }
        if bad:
            return Predicate(
                pid, title, "fail",
                f"{len(bad)} spawn(s) placed at or near the fallback position: "
                f"{json.dumps(bad[0], sort_keys=True)}",
                detail=detail,
            )
        return Predicate(
            pid, title, "pass",
            f"{len(positioned)} spawn position(s) in the trace, all outside the "
            f"{FALLBACK_ORIGIN_RADIUS_M:.0f} m fallback radius and none flagged fallback",
            detail=detail,
        )

    # --- proxy signal.
    placement_rows = [r for r in forbidden if r.predicate_class == "placement"]
    if not placement_rows:
        raise GateError(
            "forbidden-log-lines.tsv has no predicate_class=placement rows; the "
            "placement predicate would pass vacuously"
        )

    if session.server_log is None:
        return Predicate(
            pid, title, "skipped",
            "no server log available. The fallback-spawn warning is emitted SERVER-side "
            "(RespawnManager.cs:83) and cannot appear in a client log, and the trace "
            "carries no spawn position — so placement cannot be asserted from this run. "
            "Supply --server-log, or run --local.",
            detail={"signal": "none", "strength": "unassertable"},
        )

    hits: list[dict[str, Any]] = []
    for row in placement_rows:
        for stream, lines in (("server", session.server_log), ("client", session.client_log)):
            found = _first_match(lines or (), row.regex)
            if found:
                hits.append(
                    {
                        "stream": stream,
                        "line_number": found[0],
                        "line": found[1],
                        "pattern": row.pattern,
                        "severity": row.severity,
                        "why": row.why,
                        "owner": row.owner,
                    }
                )
    fatal = [h for h in hits if h["severity"] == "fatal"]
    detail = {
        "signal": "proxy_absence_of_fallback_warning",
        "strength": "weak",
        "caveat": "proves the logging fallback path did not run; does NOT prove the "
                  "player landed inside the playable area",
        "placement_patterns_checked": len(placement_rows),
        "hits": hits,
    }
    if fatal:
        first = fatal[0]
        return Predicate(
            pid, title, "fail",
            f"{first['stream']} log line {first['line_number']}: {first['line']}",
            detail=detail,
        )
    return Predicate(
        pid, title, "pass",
        f"server log is clean of all {len(placement_rows)} placement-fallback patterns "
        "(PROXY — see detail.caveat)",
        detail=detail,
    )


def predicate_no_silent_degradation(
    session: Session, forbidden: list[ForbiddenRow]
) -> Predicate:
    pid, title = "no_silent_degradation", "No silent degradation"
    if session.client_log is None and session.server_log is None:
        return Predicate(pid, title, "skipped", "no logs available to scan")

    rows = [r for r in forbidden if r.predicate_class == "degradation"]
    hits: list[dict[str, Any]] = []
    for row in rows:
        for stream, lines in (("client", session.client_log), ("server", session.server_log)):
            if lines is None:
                continue
            matched = [
                (n, line.strip()) for n, line in enumerate(lines, 1) if row.regex.search(line)
            ]
            if matched:
                hits.append(
                    {
                        "stream": stream,
                        "count": len(matched),
                        "line_number": matched[0][0],
                        "line": matched[0][1],
                        "pattern": row.pattern,
                        "severity": row.severity,
                        "why": row.why,
                        "owner": row.owner,
                    }
                )
    fatal = [h for h in hits if h["severity"] == "fatal"]
    warned = [h for h in hits if h["severity"] == "warn"]
    detail = {
        "patterns_checked": len(rows),
        "streams_scanned": [
            s for s, l in (("client", session.client_log), ("server", session.server_log))
            if l is not None
        ],
        "fatal_hits": fatal,
        "warn_hits": warned,
        "note": "logs scanned only — several of these messages are log-once "
                "(_warnedNoStand, _prefabMissingLogged, ServerHeartbeat), so absence is "
                "weaker evidence than presence.",
    }
    if fatal:
        first = fatal[0]
        return Predicate(
            pid, title, "fail",
            f"{first['stream']} log line {first['line_number']} "
            f"(x{first['count']}, owner={first['owner']}): {first['line']}",
            detail=detail,
        )
    if session.server_log is None:
        return Predicate(
            pid, title, "pass",
            f"client log clean of all {len(rows)} fatal degradation patterns "
            f"({len(warned)} non-fatal hit(s)); SERVER LOG NOT SCANNED",
            detail=detail,
        )
    return Predicate(
        pid, title, "pass",
        f"client and server logs clean of all {len(rows)} fatal degradation patterns "
        f"({len(warned)} non-fatal hit(s))",
        detail=detail,
    )


def predicate_movement_works(session: Session) -> Predicate:
    pid, title = "movement_works", "Movement actually works"
    if session.client_trace is None:
        return Predicate(pid, title, "skipped", "no client trace was produced")

    counts = session.counts(session.client_trace)
    detail = {
        "command_sent": counts.get("command_sent", 0),
        "correction_received": counts.get("correction_received", 0),
        "correction_applied": counts.get("correction_applied", 0),
        "prediction_branch_sample": counts.get("prediction_branch_sample", 0),
        "tick": counts.get("tick", 0),
    }
    samples = [
        e.get("sample") for e in session.client_trace
        if e.get("ev") == "tick" and isinstance(e.get("sample"), (int, float))
    ]
    detail["tick_samples_monotonic"] = all(
        samples[i] > samples[i - 1] for i in range(1, len(samples))
    )

    missing = [k for k in ("command_sent", "correction_received") if detail[k] < 1]
    if missing:
        return Predicate(
            pid, title, "fail",
            "a frozen player: " + ", ".join(f"{k}={detail[k]}" for k in missing)
            + " (the client sent no input and/or the server never corrected it)",
            detail=detail,
        )
    if detail["prediction_branch_sample"] < 1:
        return Predicate(
            pid, title, "fail",
            "prediction never ran: prediction_branch_sample=0 while commands were sent",
            detail=detail,
        )
    if detail["tick"] < 30:
        return Predicate(
            pid, title, "fail",
            f"only {detail['tick']} tick events — the session never really got going",
            detail=detail,
        )
    if not detail["tick_samples_monotonic"]:
        return Predicate(
            pid, title, "fail", "tick samples are not strictly increasing", detail=detail
        )
    return Predicate(
        pid, title, "pass",
        f"command_sent={detail['command_sent']} "
        f"correction_received={detail['correction_received']} "
        f"prediction_branch_sample={detail['prediction_branch_sample']} "
        f"ticks={detail['tick']} (monotonic)",
        detail=detail,
    )


FRAME_LINE = re.compile(
    r"\[FrameBudget\]\s+tier=(?P<tier>\S+).*?dropped=(?P<dropped>\d+).*?gate=(?P<gate>\S+)"
)


def predicate_frame_health(session: Session) -> Predicate:
    """Weak by construction under -nographics. Says so instead of overclaiming."""
    pid, title = "frame_health", "Frame health"
    lines = [l for l in (session.client_log or []) if "[FrameBudget]" in l]
    if not lines:
        return Predicate(
            pid, title, "skipped",
            "no [FrameBudget] lines. Expected: FrameBudgetMonitor produces nothing under "
            "-nographics (NullGfxDevice, no FrameTimingManager samples) and is stripped "
            "from dedicated-server scenes entirely. A headless run CANNOT speak to frame "
            "health — this predicate only bites on a windowed run.",
            required=False,
            detail={"lines": 0},
        )
    parsed: list[dict[str, Any]] = []
    for line in lines:
        m = FRAME_LINE.search(line)
        if m:
            parsed.append(
                {"tier": m.group("tier"), "dropped": int(m.group("dropped")),
                 "gate": m.group("gate"), "line": line.strip()}
            )
    detail = {"lines": len(lines), "parsed": len(parsed), "samples": parsed[:5]}
    if not parsed:
        return Predicate(
            pid, title, "fail",
            f"{len(lines)} [FrameBudget] line(s) present but none matched the expected "
            f"shape — the parser and FrameBudgetMonitor have drifted apart: {lines[0].strip()}",
            required=False, detail=detail,
        )
    unmeasured = [l for l in (session.client_log or []) if "FrameTimingManager returned no samples" in l]
    detail["gpu_unmeasured"] = bool(unmeasured)
    failing = [p for p in parsed if p["gate"].startswith("FAIL")]
    catastrophic = [p for p in parsed if p["dropped"] > 0 and p["dropped"] >= 10]
    if failing:
        return Predicate(
            pid, title, "fail",
            f"FrameBudgetMonitor reports gate=FAIL: {failing[0]['line']}",
            required=False, detail=detail,
        )
    if catastrophic:
        return Predicate(
            pid, title, "fail",
            f"dropped-frame catastrophe: {catastrophic[0]['line']}",
            required=False, detail=detail,
        )
    if detail["gpu_unmeasured"]:
        return Predicate(
            pid, title, "skipped",
            "FrameTimingManager returned no samples, so GPU cost is unmeasured and the "
            "numbers in the [FrameBudget] lines are a vsync beat count, not frame cost. "
            "Refusing to call that a pass.",
            required=False, detail=detail,
        )
    # FrameBudgetMonitor itself reports UNKNOWN when it has no gpuFrameTime to settle the
    # budget with -- which is ALWAYS on Metal, and always in a 640x480 headless window.
    # Taking that as a pass would launder "we did not measure" into "we measured and it
    # was fine", which is the exact move this whole gate exists to stop.
    unknown = [p for p in parsed if p["gate"].startswith("UNKNOWN")]
    if unknown:
        return Predicate(
            pid, title, "skipped",
            "FrameBudgetMonitor reports gate=UNKNOWN — no GPU timer (Metal, and/or a "
            "headless NullGfxDevice), so the frame numbers are a vsync beat count and "
            f"cannot settle the budget: {unknown[-1]['line']}",
            required=False, detail=detail,
        )
    return Predicate(
        pid, title, "pass",
        f"{len(parsed)} [FrameBudget] sample(s), tier={parsed[-1]['tier']}, "
        f"gate={parsed[-1]['gate']}, dropped={parsed[-1]['dropped']}",
        required=False, detail=detail,
    )


def predicate_clean_console(session: Session, allow: list[AllowRow]) -> Predicate:
    pid, title = "clean_console", "Clean console"
    if session.client_log is None and session.server_log is None:
        return Predicate(pid, title, "skipped", "no logs available to scan")

    allowed_errors = [a for a in allow if a.severity == "error"]
    unexpected: list[dict[str, Any]] = []
    matched_counts: dict[int, int] = {}
    scanned = 0
    for stream, lines in (("client", session.client_log), ("server", session.server_log)):
        if lines is None:
            continue
        for number, line in enumerate(lines, 1):
            scanned += 1
            if not ERROR_SIGNATURES.search(line):
                continue
            hit = None
            for index, row in enumerate(allowed_errors):
                if row.regex.search(line):
                    hit = index
                    break
            if hit is None:
                unexpected.append(
                    {"stream": stream, "line_number": number, "line": line.strip()}
                )
            else:
                matched_counts[hit] = matched_counts.get(hit, 0) + 1

    over_budget: list[dict[str, Any]] = []
    for index, count in matched_counts.items():
        row = allowed_errors[index]
        if row.max_count is not None and count > row.max_count:
            over_budget.append(
                {"pattern": row.pattern, "count": count, "max_count": row.max_count,
                 "source": row.source}
            )

    detail = {
        "lines_scanned": scanned,
        "allowlist_rows": len(allow),
        "allowlist_sources": sorted({a.source for a in allow}),
        "unexpected_error_lines": len(unexpected),
        "first_unexpected": unexpected[:5],
        "over_budget": over_budget,
    }
    if unexpected:
        first = unexpected[0]
        return Predicate(
            pid, title, "fail",
            f"{len(unexpected)} unallowlisted error/exception line(s); first at "
            f"{first['stream']} log line {first['line_number']}: {first['line']}",
            detail=detail,
        )
    if over_budget:
        return Predicate(
            pid, title, "fail",
            f"allowlisted pattern over its count bound: {json.dumps(over_budget[0], sort_keys=True)}",
            detail=detail,
        )
    return Predicate(
        pid, title, "pass",
        f"0 unallowlisted error/exception lines across {scanned} log line(s)",
        detail=detail,
    )


# --------------------------------------------------------------------------- run


def evaluate(session: Session) -> dict[str, Any]:
    forbidden = load_forbidden()
    allow = load_allowlist()
    predicates = [
        predicate_connected_and_spawned(session),
        predicate_placement_sanity(session, forbidden),
        predicate_no_silent_degradation(session, forbidden),
        predicate_movement_works(session),
        predicate_frame_health(session),
        predicate_clean_console(session, allow),
    ]

    failed = [p for p in predicates if p.status == "fail"]
    skipped_required = [p for p in predicates if p.status == "skipped" and p.required]

    if failed:
        verdict, exit_code = "fail", 1
        summary = (
            f"NOT PLAYABLE: {len(failed)} predicate(s) failed — "
            + ", ".join(p.id for p in failed)
        )
    elif skipped_required:
        # 2 is a failure, never a skip. A required predicate that could not be evaluated
        # means the gate did not do its job, and saying "pass" here is exactly the false
        # green this whole tool exists to prevent.
        verdict, exit_code = "could-not-run", 2
        summary = (
            "INCOMPLETE: no predicate failed, but "
            + ", ".join(p.id for p in skipped_required)
            + " could not be evaluated. This is a failure, not a skip."
        )
    else:
        verdict, exit_code = "pass", 0
        summary = "PLAYABLE: every required predicate passed."

    return {
        "schema": 1,
        "tool": "Tools/qa/playable_gate.py",
        "verdict": verdict,
        "exit_code": exit_code,
        "summary": summary,
        "mode": session.mode,
        "paths": session.paths,
        "process_exit_codes": {"client": session.client_exit, "server": session.server_exit},
        "predicates": [p.as_json() for p in predicates],
    }


# ----------------------------------------------------------------------- driving
#
# Process launch and teardown follow Tools/scale/native_load_driver.py and
# Tools/smoke-two-process.sh rather than reinventing them: start_new_session so the
# whole tree can be signalled, SIGTERM the group then SIGKILL, poll the TRACE for a
# readiness event instead of sleeping, and pass -logFile as TWO space-separated
# arguments because a Unity player silently ignores the "=" form.


def resolve_player(app: Path) -> Path:
    if app.is_file() and os.access(app, os.X_OK):
        return app
    macos = app / "Contents" / "MacOS"
    if macos.is_dir():
        for candidate in sorted(macos.iterdir()):
            if candidate.is_file() and os.access(candidate, os.X_OK):
                return candidate
    raise GateError(f"no executable player found at {app}")


def child_env(role: str) -> dict[str, str]:
    # Same reason as native_load_driver.child_environment: a Linux player with no window
    # backend faults during startup; "dummy" needs no display and leaves -nographics in
    # force. Harmless on macOS.
    if role == "server":
        return dict(os.environ)
    return {**os.environ, "SDL_VIDEODRIVER": "dummy"}


def start(role: str, command: list[str]) -> subprocess.Popen[bytes]:
    return subprocess.Popen(
        command, cwd=str(REPO_ROOT), stdin=subprocess.DEVNULL,
        stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
        start_new_session=True, env=child_env(role),
    )


def stop(process: subprocess.Popen[bytes] | None, timeout: float = 10.0) -> None:
    if process is None or process.poll() is not None:
        return
    try:
        os.killpg(process.pid, signal.SIGTERM)
        process.wait(timeout=timeout)
    except (ProcessLookupError, subprocess.TimeoutExpired):
        if process.poll() is None:
            try:
                os.killpg(process.pid, signal.SIGKILL)
            except ProcessLookupError:
                pass
            process.wait(timeout=5)


def wait_for_event(process: subprocess.Popen[bytes], trace: Path, name: str,
                   timeout: float) -> None:
    needle = f'"ev":"{name}"'
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if trace.is_file():
            try:
                if needle in trace.read_text(encoding="utf-8", errors="replace"):
                    return
            except OSError:
                pass
        code = process.poll()
        if code is not None:
            raise GateError(f"process exited {code} before emitting {name}")
        time.sleep(0.2)
    raise GateError(f"{name} did not appear within {timeout:.0f}s")


def wait_exit(process: subprocess.Popen[bytes], timeout: float) -> int:
    try:
        return process.wait(timeout=timeout)
    except subprocess.TimeoutExpired:
        stop(process)
        return 124


def drive(args: argparse.Namespace) -> Session:
    app = Path(args.app)
    if not app.exists():
        raise GateError(
            f"build not found: {app}. Build one (Tools/build-multiplayer.sh) and re-run. "
            "A missing build is could-not-run, never a pass."
        )
    player = resolve_player(app)

    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    client_trace = out / "client.ndjson"
    client_log = out / "client.log"
    server_trace = out / "server.ndjson"
    server_log = out / "server.log"
    for path in (client_trace, client_log, server_trace, server_log):
        path.unlink(missing_ok=True)

    server_proc: subprocess.Popen[bytes] | None = None
    client_proc: subprocess.Popen[bytes] | None = None
    server_exit: int | None = None
    host = args.host
    try:
        if args.local:
            host = "127.0.0.1"
            server_bin = resolve_player(Path(args.server_app)) if args.server_app else player
            server_proc = start("server", [
                str(server_bin), "-batchmode", "-nographics",
                "-role=server", "-listen=0.0.0.0", f"-port={args.port}",
                f"-tracePath={server_trace}",
                f"-autoQuitSeconds={args.seconds + 25}",
                "-logFile", str(server_log),
            ])
            wait_for_event(server_proc, server_trace, "server_started", args.seconds + 40)

        client_proc = start("client", [
            str(player), "-batchmode", "-nographics",
            "-role=client", f"-address={host}", f"-port={args.port}",
            f"-tracePath={client_trace}", f"-autoQuitSeconds={args.seconds}",
            "-logFile", str(client_log),
        ])
        client_exit = wait_exit(client_proc, args.seconds + 60)
        client_proc = None
        if server_proc is not None:
            server_exit = wait_exit(server_proc, args.seconds + 60)
            server_proc = None
    finally:
        stop(client_proc)
        stop(server_proc)

    explicit_server_log = Path(args.server_log) if args.server_log else None
    return Session(
        client_trace=load_trace(client_trace),
        client_log=load_log(client_log),
        server_trace=load_trace(server_trace),
        server_log=load_log(explicit_server_log or server_log),
        client_exit=client_exit,
        server_exit=server_exit,
        mode="local-two-process" if args.local else f"remote:{host}:{args.port}",
        paths={
            "client_trace": str(client_trace), "client_log": str(client_log),
            "server_trace": str(server_trace) if args.local else "",
            "server_log": str(explicit_server_log or server_log),
        },
    )


def analyze_only(args: argparse.Namespace) -> Session:
    def need(value: str | None, label: str) -> Path | None:
        if value is None:
            return None
        path = Path(value)
        if not path.is_file():
            raise GateError(f"{label} not found: {path}")
        return path

    ct = need(args.client_trace, "--client-trace")
    cl = need(args.client_log, "--client-log")
    st = need(args.server_trace, "--server-trace")
    sl = need(args.server_log, "--server-log")
    if ct is None and cl is None:
        raise GateError("--analyze needs at least --client-trace or --client-log")
    return Session(
        client_trace=load_trace(ct), client_log=load_log(cl),
        server_trace=load_trace(st), server_log=load_log(sl),
        client_exit=args.client_exit, server_exit=None, mode="analyze",
        paths={k: str(v) for k, v in (
            ("client_trace", ct), ("client_log", cl),
            ("server_trace", st), ("server_log", sl)) if v is not None},
    )


# ------------------------------------------------------------------- self-test
#
# Fixtures are written to a temp tree and analyzed through the SAME evaluate() the real
# run uses. The golden must be green; every planted fixture must be red, AND red for the
# predicate it was planted against -- a fixture that fails for an unrelated reason proves
# nothing about the predicate it was meant to exercise.


def _golden_client_trace() -> str:
    rows = [
        {"t": 0.1, "ev": "session_start", "trace_schema": 1, "protocol_version": 13,
         "role": "client", "addr": "127.0.0.1", "port": 7979},
        {"t": 0.4, "ev": "candidate_bind", "build_guid": "fixture"},
        {"t": 1.2, "ev": "client_connected", "cid": 1},
        {"t": 1.3, "ev": "session_state", "state": "Connected", "role": "Client"},
    ]
    for i in range(1, 121):
        t = 1.5 + i * 0.05
        rows.append({"t": t, "ev": "tick", "sample": i, "n": i})
        rows.append({"t": t, "ev": "command_sent", "seq": i})
        rows.append({"t": t, "ev": "prediction_branch_sample", "seq": i})
        rows.append({"t": t, "ev": "correction_received", "seq": i})
        if i % 2 == 0:
            rows.append({"t": t, "ev": "baseline_received", "entity": 1, "tick": i})
            rows.append({"t": t, "ev": "baseline_applied", "entity": 1, "tick": i, "owner": 1})
    rows.append({"t": 20.0, "ev": "session_end", "reason": "auto_quit"})
    return "".join(json.dumps(r) + "\n" for r in rows)


def _golden_server_trace() -> str:
    rows: list[dict[str, Any]] = [
        {"t": 0.1, "ev": "session_start", "trace_schema": 1, "protocol_version": 13,
         "role": "server"},
        {"t": 0.3, "ev": "server_started", "port": 7979},
        {"t": 1.2, "ev": "client_connected", "cid": 1},
        {"t": 1.4, "ev": "player_spawned", "cid": 1, "entity": 1},
    ]
    for i in range(1, 200):
        rows.append({"t": 1.5 + i * 0.05, "ev": "tick", "sample": i, "n": i})
    rows.append({"t": 22.0, "ev": "session_end", "reason": "auto_quit"})
    return "".join(json.dumps(r) + "\n" for r in rows)


# Real lines from a PASSING run (Artifacts/d9-native-matrix/AA). The point of using real
# noise is that the golden proves the allowlist works, not merely that a clean file is clean.
_GOLDEN_LOG = """Processor: Intel(R) Xeon(R) 6973P-C, 2 core(s) @ 3677 MHz
Selected window backend: dummy
Mono path[0] = '/opt/tarsiege/TarsiegeClient_Data/Managed'
[Physics::Module] Initialized fallback backend.
[Physics::Module] Id: 0xdecafbad
Initialize engine version: 6000.5.3f1 (c2eb47b3a2a9)
Forcing GfxDevice: Null
ALSA lib confmisc.c:855:(parse_card) cannot find card '0'
ALSA lib conf.c:5208:(_snd_config_evaluate) function snd_func_card_inum returned error: No such file or directory
FMOD failed to initialize the output device.: "Error initializing output device. " (60)
FMOD initialized on nosound output
[Physics::Module] Selected backend.
[Physics::Module] Name: PhysX
AsyncResourceUpload failed.
AsyncResourceUpload failed.
UnloadTime: 0.687260 ms
HDR Render Texture not supported, disabling HDR on reflection probe.
HDR Render Texture not supported, disabling HDR on reflection probe.
[Netcode] NetworkPrefab "Vehicle_Sparrow" is missing a NetworkObject component (entry will be ignored).
[Netcode] NetworkPrefab "Vehicle_R35" is missing a NetworkObject component (entry will be ignored).
[Physics::Module] Cleanup current backend.
Input System module state changed to: Shutdown.
CodeReloadManager destroyed
"""


@dataclass
class Fixture:
    name: str
    expect_predicate: str | None  # None == expect a green run
    client_trace: str
    client_log: str
    server_trace: str
    server_log: str


def build_fixtures() -> list[Fixture]:
    ct, st, log = _golden_client_trace(), _golden_server_trace(), _GOLDEN_LOG

    def golden(**over: str) -> dict[str, str]:
        base = {"client_trace": ct, "client_log": log,
                "server_trace": st, "server_log": log}
        base.update(over)
        return base

    fixtures = [
        Fixture("golden", None, **golden()),

        # 1. Connected & spawned -- the client dials and never lands.
        Fixture(
            "planted-not-connected", "connected_and_spawned",
            **golden(client_trace="".join(
                line + "\n" for line in ct.splitlines()
                if '"client_connected"' not in line
                and '"session_state"' not in line
                and '"baseline_received"' not in line
                and '"baseline_applied"' not in line))),

        # 2. PLACEMENT -- the exact launch blocker, verbatim from RespawnManager.cs:83.
        Fixture(
            "planted-fallback-spawn", "placement_sanity",
            **golden(server_log=log + (
                "[RespawnManager] No Blue spawn points in the scene — spawning at the "
                "fallback position. Run Pipeline.ForgeScene (or Pipeline.PatchSpawnPoints) "
                "to author them.\n"))),

        # 2b. PLACEMENT via the DIRECT signal, proving the gate is already wired for the
        # recommended `spawn_placed` trace addition.
        Fixture(
            "planted-fallback-position-direct", "placement_sanity",
            **golden(server_trace=st + json.dumps(
                {"t": 1.4, "ev": "spawn_placed", "cid": 1, "entity": 1,
                 "x": 0.0, "y": 2.0, "z": 0.0, "quality": "fallback"}) + "\n")),

        # 3. Degradation -- the sim never binds, so nothing is authoritative.
        Fixture(
            "planted-degradation", "no_silent_degradation",
            **golden(server_log=log + (
                "[SandboxSimulationSessionInstaller] No NetworkManager in the scene; the "
                "simulation session is NOT bound and the sandbox falls back to its offline "
                "stepping.\n"))),

        # 4. Movement -- a frozen player. Connected, baselines flowing, no input, no
        #    corrections. This is precisely the shape the owner saw.
        Fixture(
            "planted-frozen-player", "movement_works",
            **golden(client_trace="".join(
                line + "\n" for line in ct.splitlines()
                if '"command_sent"' not in line
                and '"correction_received"' not in line))),

        # 5. Frame health -- FrameBudgetMonitor itself says the budget was blown.
        Fixture(
            "planted-frame-budget", "frame_health",
            **golden(client_log=log + (
                "[FrameBudget] tier=High 1920x1080 vblank=16.67ms | med=31.10 avg=33.20 "
                "p95=48.00 p99=61.00 | gpu=31.10ms cpuMain=12.00ms presentWait=1.00ms | "
                "atRefresh=12% beats[0,3,40,57] | dropped=42 | gate=FAIL(gpu 31.10ms)\n"))),

        # 6. Clean console -- an unallowlisted exception.
        Fixture(
            "planted-console-exception", "clean_console",
            **golden(client_log=log + (
                "NullReferenceException: Object reference not set to an instance of an object\n"
                "  at Tarsiege.Runtime.Sandbox.RespawnManager.Spawn () [0x00042] in <abc>:0 \n"))),

        # Honesty check: a remote run with no server log must NOT go green. It must come
        # back could-not-run because placement is unassertable.
        Fixture("planted-no-server-log", "placement_sanity",
                **golden(server_trace="", server_log="")),
    ]
    return fixtures


def _materialize(fixture: Fixture, root: Path) -> Session:
    directory = root / fixture.name
    directory.mkdir(parents=True, exist_ok=True)
    paths = {}
    for label, text in (
        ("client.ndjson", fixture.client_trace), ("client.log", fixture.client_log),
        ("server.ndjson", fixture.server_trace), ("server.log", fixture.server_log),
    ):
        path = directory / label
        if text:
            path.write_text(text, encoding="utf-8")
            paths[label] = str(path)
    return Session(
        client_trace=load_trace(directory / "client.ndjson"),
        client_log=load_log(directory / "client.log"),
        server_trace=load_trace(directory / "server.ndjson"),
        server_log=load_log(directory / "server.log"),
        client_exit=0, server_exit=0, mode=f"self-test:{fixture.name}", paths=paths,
    )


def run_self_test(only: str | None = None) -> dict[str, Any]:
    results: list[dict[str, Any]] = []
    ok = True
    with tempfile.TemporaryDirectory(prefix="playable-gate-selftest-") as tmp:
        root = Path(tmp)
        for fixture in build_fixtures():
            if only is not None and fixture.name != only:
                continue
            report = evaluate(_materialize(fixture, root))
            by_id = {p["id"]: p for p in report["predicates"]}
            if fixture.expect_predicate is None:
                good = report["verdict"] == "pass"
                why = ("golden fixture is green"
                       if good else
                       f"golden fixture is {report['verdict']}: {report['summary']}")
            else:
                target = by_id[fixture.expect_predicate]
                # Red for the RIGHT reason: the targeted predicate must not be a pass,
                # and the run as a whole must not be green.
                good = target["status"] != "pass" and report["verdict"] != "pass"
                why = (
                    f"{fixture.expect_predicate} = {target['status']} "
                    f"(verdict {report['verdict']}) :: {target['evidence'][:160]}"
                )
            ok = ok and good
            results.append({
                "fixture": fixture.name,
                "targets": fixture.expect_predicate,
                "ok": good,
                "verdict": report["verdict"],
                "why": why,
            })
    if only is not None and not results:
        raise GateError(f"no such fixture: {only}")
    return {
        "schema": 1,
        "tool": "Tools/qa/playable_gate.py --self-test",
        "verdict": "pass" if ok else "fail",
        "exit_code": 0 if ok else 1,
        "summary": (
            f"{sum(1 for r in results if r['ok'])}/{len(results)} fixtures behaved as "
            "declared (golden green, every planted fixture red for its own predicate)"
        ),
        "fixtures": results,
    }


def run_plant(name: str) -> dict[str, Any]:
    """Run ONE planted fixture through the real evaluator and report its real verdict.

    This is the switch that proves a green self-test is not self-congratulation: point it
    at a planted fixture and the gate must come back non-zero.
    """
    with tempfile.TemporaryDirectory(prefix="playable-gate-plant-") as tmp:
        for fixture in build_fixtures():
            if fixture.name == name:
                report = evaluate(_materialize(fixture, Path(tmp)))
                report["planted_fixture"] = name
                report["planted_targets"] = fixture.expect_predicate
                return report
    raise GateError(
        f"no such fixture: {name}. Available: "
        + ", ".join(f.name for f in build_fixtures())
    )


# --------------------------------------------------------------------------- cli


def build_parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(
        prog="playable_gate.py",
        description=__doc__,
        formatter_class=argparse.RawDescriptionHelpFormatter,
    )
    p.add_argument("--host", default="127.0.0.1", help="server address to dial")
    p.add_argument("--port", type=int, default=DEFAULT_PORT)
    p.add_argument("--seconds", type=int, default=DEFAULT_SECONDS,
                   help="client -autoQuitSeconds (default %(default)s)")
    p.add_argument("--app", default=str(DEFAULT_APP),
                   help="client build (.app bundle or executable)")
    p.add_argument("--server-app", default=None,
                   help="server build for --local; defaults to --app")
    p.add_argument("--local", action="store_true",
                   help="start a local dedicated server and dial it (implies --host 127.0.0.1)")
    p.add_argument("--out", default=str(REPO_ROOT / "Artifacts" / "playable-gate"),
                   help="where traces and logs land")
    p.add_argument("--json", default=None, help="also write the verdict JSON here")

    p.add_argument("--analyze", action="store_true",
                   help="evaluate existing artifacts instead of launching anything")
    p.add_argument("--client-trace", default=None)
    p.add_argument("--client-log", default=None)
    p.add_argument("--server-trace", default=None)
    p.add_argument("--server-log", default=None,
                   help="server log to scan. REQUIRED for placement sanity in remote "
                        "mode — without it that predicate is skipped and the gate exits 2.")
    p.add_argument("--client-exit", type=int, default=None)

    p.add_argument("--self-test", action="store_true",
                   help="run the golden and every planted-red fixture")
    p.add_argument("--plant", default=None, metavar="FIXTURE",
                   help="run ONE planted fixture and report its real verdict "
                        "(the planted-failure switch)")
    p.add_argument("--list-fixtures", action="store_true")
    return p


def emit(report: dict[str, Any], destination: str | None) -> int:
    text = json.dumps(report, indent=2, sort_keys=False)
    print(text)
    if destination:
        path = Path(destination)
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text + "\n", encoding="utf-8")
    return int(report.get("exit_code", 2))


def main(argv: list[str] | None = None) -> int:
    args = build_parser().parse_args(argv)
    try:
        if args.list_fixtures:
            print(json.dumps(
                {"verdict": "pass", "exit_code": 0,
                 "fixtures": [{"name": f.name, "targets": f.expect_predicate}
                              for f in build_fixtures()]}, indent=2))
            return 0
        if args.self_test:
            return emit(run_self_test(), args.json)
        if args.plant:
            return emit(run_plant(args.plant), args.json)
        session = analyze_only(args) if args.analyze else drive(args)
        return emit(evaluate(session), args.json)
    except GateError as exc:
        return emit({
            "schema": 1,
            "tool": "Tools/qa/playable_gate.py",
            "verdict": "could-not-run",
            "exit_code": 2,
            "summary": f"COULD NOT RUN: {exc}",
            "predicates": [],
        }, args.json)
    except KeyboardInterrupt:
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
