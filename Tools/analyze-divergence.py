#!/usr/bin/env python3
"""Compare two divergence-harness traces and report the envelope. C6 Part B / D-3 MH.

WHAT THIS IS. `Tools/divergence-two-process.sh` runs the golden course in two separate
processes from one build artifact and writes one NDJSON record per process. This reads
both and produces the §C10 contract-2 measurement: first differing tick, first differing
COMPONENT, `attached` disagreement rate per ski-minute, and the position / velocity delta
envelopes.

A NUMBER IS THE DELIVERABLE. There is NO pass threshold here, and adding one would be a
contract this design does not offer — thresholds belong to B2 and D. §C10 is explicit that
bit-identical cross-process replay is not a contract this design offers or needs: two
processes may well agree, and nothing may depend on it. The report's first line says so.

WHAT DOES FAIL. The envelope never fails; the harness's own integrity does. If the two
processes did not start from the same tick-0 aggregate, sealed different adapter layouts,
ran different tick counts, or never entered the ski state, then every number below
describes the harness rather than the motor, and reporting it would be worse than
reporting nothing.

Exit codes: 0 measured - 1 the run is void - 2 could not run.
"""

import argparse
import json
import os
import shutil
import subprocess
import sys
import tempfile

SCHEMA = 1


# ---------------------------------------------------------------- reading the record

class TraceError(Exception):
    """The trace cannot be read. Always a could-not-run, never a divergence of zero."""


def read_trace(path):
    """Parse one process's NDJSON record into {header, ticks, footer}."""
    if not os.path.isfile(path):
        raise TraceError("no such trace: %s" % path)

    header = None
    footer = None
    ticks = []
    with open(path, "r") as handle:
        for line_number, raw in enumerate(handle, start=1):
            raw = raw.strip()
            if not raw:
                continue
            try:
                record = json.loads(raw)
            except ValueError as error:
                raise TraceError("%s line %d is not JSON: %s" % (path, line_number, error))
            event = record.get("ev")
            if event == "div_run_start":
                header = record
            elif event == "div_run_end":
                footer = record
            elif event == "div_tick":
                ticks.append(record)

    if header is None:
        raise TraceError("%s has no div_run_start line, so the run never began" % path)
    if footer is None:
        raise TraceError(
            "%s has no div_run_end line: the process died mid-run and a truncated trace "
            "read as a short clean run would be the worst possible false green" % path)
    if not ticks:
        raise TraceError("%s has no div_tick lines" % path)

    expected = footer.get("ticks")
    if expected is not None and expected != len(ticks):
        raise TraceError(
            "%s declares %s ticks and holds %d" % (path, expected, len(ticks)))

    for index, tick in enumerate(ticks):
        if tick.get("tick") != index:
            raise TraceError(
                "%s tick %d is out of order (it says %s)" % (path, index, tick.get("tick")))

    return {"header": header, "ticks": ticks, "footer": footer, "path": path}


def split_digests(text):
    if not text:
        return []
    return text.split(",")


# ------------------------------------------------------------------ the harness gate

def check_integrity(a, b):
    """Reasons the measurement is void. Empty list means the numbers mean something."""
    problems = []
    ha, hb = a["header"], b["header"]

    if ha.get("state0_sha256") != hb.get("state0_sha256"):
        problems.append(
            "the two processes started from different tick-0 aggregates "
            "(%s vs %s) - every later difference is the start position, not the motor"
            % (ha.get("state0_sha256"), hb.get("state0_sha256")))

    if not hb.get("state0_restored") and not ha.get("state0_restored"):
        problems.append(
            "neither process restored the handoff blob, so both used their own spawn; "
            "the harness is measuring the allocator")

    if ha.get("layout_fingerprint") != hb.get("layout_fingerprint"):
        problems.append(
            "the processes sealed different adapter layouts (%s vs %s), so component "
            "indices are not comparable"
            % (ha.get("layout_fingerprint"), hb.get("layout_fingerprint")))

    if ha.get("protocol_version") != hb.get("protocol_version"):
        problems.append(
            "protocol version %s vs %s - these are not the same build"
            % (ha.get("protocol_version"), hb.get("protocol_version")))

    if len(a["ticks"]) != len(b["ticks"]):
        problems.append(
            "%d ticks vs %d - one process stopped early"
            % (len(a["ticks"]), len(b["ticks"])))

    ski_a = a["footer"].get("ski_ticks", 0)
    ski_b = b["footer"].get("ski_ticks", 0)
    if not ski_a or not ski_b:
        problems.append(
            "a run never entered the ski state (%s / %s ticks skiing). Two identical "
            "free-falls agree trivially, which reads exactly like robustness"
            % (ski_a, ski_b))

    return problems


# ----------------------------------------------------------------- the measurement

def percentile(sorted_values, fraction):
    """Nearest-rank percentile. No interpolation: every reported number is a real sample."""
    if not sorted_values:
        return 0.0
    rank = int(round(fraction * (len(sorted_values) - 1)))
    return sorted_values[rank]


def distance(ax, ay, az, bx, by, bz):
    dx, dy, dz = ax - bx, ay - by, az - bz
    return (dx * dx + dy * dy + dz * dz) ** 0.5


def compare(a, b):
    ticks_a, ticks_b = a["ticks"], b["ticks"]
    count = min(len(ticks_a), len(ticks_b))
    dt = float(a["header"].get("course_dt") or 0.0) or (1.0 / 120.0)
    component_ids = [c for c in str(a["header"].get("component_ids", "")).split(",") if c]

    first_digest_tick = None
    first_component = None
    first_component_index = None
    first_component_view = None
    first_exact_tick = None
    exact_agreed_ticks = 0
    exact_agreed_prefix = 0
    prefix_still_running = True

    attached_disagreements = 0
    first_attached_flip = None
    ski_ticks_a = 0
    grounded_ticks_a = 0
    last_grounded_tick = None

    position_deltas = []
    velocity_deltas = []
    time_to_two_metres = None
    max_position = 0.0
    max_velocity = 0.0

    for i in range(count):
        ta, tb = ticks_a[i], ticks_b[i]

        if ta.get("exact") == tb.get("exact"):
            exact_agreed_ticks += 1
            if prefix_still_running:
                exact_agreed_prefix += 1
        else:
            prefix_still_running = False
            if first_exact_tick is None:
                first_exact_tick = i

        if ta.get("digest") != tb.get("digest") and first_digest_tick is None:
            first_digest_tick = i

        # Which component, in both views. The diagnostic view is the one §C10 contract 2
        # compares on; the exact view is reported alongside it because the common outcome
        # is "the exact hashes differ and no diagnostic digest does", and a report that
        # cannot say which component drifted in its low bits leaves that unexplained.
        if first_component is None:
            for view, key in (("diagnostic", "components"), ("exact", "components_exact")):
                da = split_digests(ta.get(key))
                db = split_digests(tb.get(key))
                if da == db:
                    continue
                for index in range(min(len(da), len(db))):
                    if da[index] != db[index]:
                        first_component_index = index
                        first_component = (component_ids[index]
                                           if index < len(component_ids) else "?")
                        first_component_view = view
                        break
                if first_component is not None:
                    break

        if ta.get("skiing"):
            ski_ticks_a += 1
        # GROUNDED IS THE CONTAMINATION METER. An avatar that has left the hill free-falls,
        # and two identical free-falls agree exactly - the most convincing false green this
        # harness can produce, because it looks like a perfect result rather than like no
        # result. The first run of this harness on the reference geometry carved off the
        # SIDE of the ramp at tick 1284 and spent the remaining 2315 ticks in the air. That
        # is why this is a reported number and not something a reader has to notice.
        if ta.get("grounded"):
            grounded_ticks_a += 1
            last_grounded_tick = i

        if bool(ta.get("attached")) != bool(tb.get("attached")):
            attached_disagreements += 1
            if first_attached_flip is None:
                first_attached_flip = i

        dp = distance(ta.get("px", 0.0), ta.get("py", 0.0), ta.get("pz", 0.0),
                      tb.get("px", 0.0), tb.get("py", 0.0), tb.get("pz", 0.0))
        dv = distance(ta.get("vx", 0.0), ta.get("vy", 0.0), ta.get("vz", 0.0),
                      tb.get("vx", 0.0), tb.get("vy", 0.0), tb.get("vz", 0.0))
        position_deltas.append(dp)
        velocity_deltas.append(dv)
        max_position = max(max_position, dp)
        max_velocity = max(max_velocity, dv)
        # 2 m is the hard-correction threshold the attachment probe already uses. It is a
        # reference point for reading the number, not a threshold this tool enforces.
        if time_to_two_metres is None and dp > 2.0:
            time_to_two_metres = i

    position_deltas.sort()
    velocity_deltas.sort()
    ski_minutes = (ski_ticks_a * dt) / 60.0

    return {
        "ticks_compared": count,
        "course_dt_seconds": dt,
        "ticks_skiing": ski_ticks_a,
        "ticks_grounded": grounded_ticks_a,
        "last_grounded_tick": last_grounded_tick,
        "airborne_tail_ticks": (count - 1 - last_grounded_tick) if last_grounded_tick is not None else count,
        "ski_minutes": ski_minutes,
        "first_differing_tick": first_digest_tick,
        "first_differing_component": first_component,
        "first_differing_component_index": first_component_index,
        "first_differing_component_view": first_component_view,
        "first_exact_hash_difference_tick": first_exact_tick,
        "exact_hash_agreed_ticks": exact_agreed_ticks,
        "exact_hash_agreed_leading_ticks": exact_agreed_prefix,
        "exact_hash_ever_agreed": exact_agreed_ticks > 0,
        "attached_disagreements": attached_disagreements,
        "first_attached_disagreement_tick": first_attached_flip,
        "attached_disagreements_per_ski_minute":
            (attached_disagreements / ski_minutes) if ski_minutes > 0 else 0.0,
        "position_delta_m": {
            "p50": percentile(position_deltas, 0.50),
            "p95": percentile(position_deltas, 0.95),
            "max": max_position,
        },
        "velocity_delta_mps": {
            "p50": percentile(velocity_deltas, 0.50),
            "p95": percentile(velocity_deltas, 0.95),
            "max": max_velocity,
        },
        "first_tick_past_two_metres": time_to_two_metres,
    }


# --------------------------------------------------------------------- the report

DISCLAIMER = (
    "**Cross-process agreement is not a guarantee.** §C10: bit-identical cross-process "
    "replay is not a contract this design offers or needs - `GroundProbe` casts and "
    "`CharacterController.Move` run against PhysX, which does not guarantee it. Two "
    "processes may well agree; nothing here may be depended on, and there is no pass "
    "threshold in this phase."
)


def fmt(value, digits=6):
    if value is None:
        return "none"
    if isinstance(value, float):
        return ("%." + str(digits) + "f") % value
    return str(value)


def render_report(result, a, b):
    m = result["measurement"]
    ha = a["header"]
    lines = [DISCLAIMER, "", "# Divergence harness - contract 2 measurement", ""]

    lines += [
        "| | |",
        "|---|---|",
        "| verdict | `%s` |" % result["verdict"],
        "| protocol version | %s |" % ha.get("protocol_version"),
        "| course | %s ticks at %s s (%s-tick lap, repeated) |"
        % (ha.get("course_ticks"), fmt(m["course_dt_seconds"], 8), ha.get("course_lap_ticks")),
        "| adapter layout | `%s`, %s components |"
        % (ha.get("layout_fingerprint"), ha.get("component_count")),
        "| tick-0 aggregate | `%s` (identical on both sides) |" % ha.get("state0_sha256"),
        "| ticks compared | %d |" % m["ticks_compared"],
        "| ticks skiing | %d (%s ski-minutes) |" % (m["ticks_skiing"], fmt(m["ski_minutes"], 4)),
        "| ticks grounded | %d (last at %s) |" % (m["ticks_grounded"], fmt(m["last_grounded_tick"])),
        "| airborne tail | %d ticks |" % m["airborne_tail_ticks"],
        "",
        "## The numbers",
        "",
        "| Metric | Value |",
        "|---|---|",
        "| first tick where `DiagnosticStateDigest` differs | %s |"
        % fmt(m["first_differing_tick"]),
        "| first differing **component** (`ComponentTypeId`) | %s |"
        % fmt(m["first_differing_component"]),
        "| ... in which view | %s |" % fmt(m["first_differing_component_view"]),
        "| first tick where `ExactStateHash` differs | %s |"
        % fmt(m["first_exact_hash_difference_tick"]),
        "| `ExactStateHash` ever agreed | %s (%d ticks; %d leading) |"
        % (m["exact_hash_ever_agreed"], m["exact_hash_agreed_ticks"],
           m["exact_hash_agreed_leading_ticks"]),
        "| `attached` disagreements | %d |" % m["attached_disagreements"],
        "| first `attached` disagreement tick | %s |"
        % fmt(m["first_attached_disagreement_tick"]),
        "| `attached` disagreements per ski-minute | %s |"
        % fmt(m["attached_disagreements_per_ski_minute"], 3),
        "| position delta p50 / p95 / max (m) | %s / %s / %s |"
        % (fmt(m["position_delta_m"]["p50"]), fmt(m["position_delta_m"]["p95"]),
           fmt(m["position_delta_m"]["max"])),
        "| velocity delta p50 / p95 / max (m/s) | %s / %s / %s |"
        % (fmt(m["velocity_delta_mps"]["p50"]), fmt(m["velocity_delta_mps"]["p95"]),
           fmt(m["velocity_delta_mps"]["max"])),
        "| first tick past 2 m apart | %s |" % fmt(m["first_tick_past_two_metres"]),
        "",
    ]

    if result["problems"]:
        lines += ["## The run is VOID", ""]
        lines += ["- %s" % problem for problem in result["problems"]]
        lines += ["", "The numbers above describe the harness, not the simulation.", ""]

    tail = m["airborne_tail_ticks"]
    if tail > 0 and m["ticks_compared"] > 0 and tail * 4 >= m["ticks_compared"]:
        lines += [
            "## Contamination warning - the tail is free-fall",
            "",
            "The avatar last touched ground at tick %s and spent the final **%d of %d ticks "
            "(%.0f%%) airborne**. Two identical free-falls agree exactly, so every number "
            "above is dominated by ticks in which nothing was being tested. Read the "
            "on-ramp prefix, not the totals, and re-run on geometry that holds the whole "
            "course."
            % (fmt(m["last_grounded_tick"]), tail, m["ticks_compared"],
               100.0 * tail / m["ticks_compared"]),
            "",
        ]

    lines += [
        "## How to read this",
        "",
        "- `exact_hash_ever_agreed` is **reported as an observation, never asserted**. It "
        "agreeing does not make bit identity a property of this system.",
        "- `ticks skiing` is the false-green guard: a course that never attaches produces a "
        "clean sweep of zeroes that reads exactly like robustness.",
        "- `airborne tail` is the second false-green guard, and the one that actually fired "
        "the first time this harness ran: an avatar off the hill free-falls, and two "
        "free-falls agree exactly.",
        "- 2 m is the hard-correction threshold the attachment sensitivity probe already "
        "uses, quoted so the two measurements can be read against each other. It is not a "
        "threshold this tool enforces.",
        "",
        "Sources: `%s`, `%s`." % (a["path"], b["path"]),
        "",
    ]
    return "\n".join(lines)


# ---------------------------------------------------------------------- self-test

def _fixture_line(tick, exact, digest, components, components_exact,
                  px, attached, skiing):
    return json.dumps({
        "t": tick / 120.0, "ev": "div_tick", "tick": tick,
        "exact": exact, "digest": digest,
        "components": components, "components_exact": components_exact,
        "px": px, "py": 0.0, "pz": 0.0,
        "vx": 0.0, "vy": 0.0, "vz": 0.0,
        "attached": attached, "skiing": skiing, "jetting": False,
        "grounded": True, "ground_angle": 22.0,
    })


def _write_fixture(path, label, ticks, restored, drift_from=None, flip_at=None,
                   state0="deadbeef", layout="1234abcd"):
    """One planted trace. drift_from makes it diverge; None makes it the twin."""
    lines = [json.dumps({
        "t": 0.0, "ev": "div_run_start", "format": 1, "process": label,
        "protocol_version": 9, "course_ticks": ticks, "course_lap_ticks": 960,
        "course_dt": 1.0 / 120.0, "layout_fingerprint": layout,
        "component_count": 3, "component_ids": "1,2,4",
        "state0_sha256": state0, "state0_restored": restored,
    })]
    for tick in range(ticks):
        diverged = drift_from is not None and tick >= drift_from
        components = "aaaa,bbbb,cccc" if not diverged else "aaaa,bbbb,dddd"
        components_exact = "1111,2222,3333" if not diverged else "1111,2222,4444"
        lines.append(_fixture_line(
            tick,
            exact="e0" if not diverged else "e1",
            digest="d0" if not diverged else "d1",
            components=components, components_exact=components_exact,
            px=0.0 if not diverged else float(tick - drift_from) * 0.5,
            attached=not (flip_at is not None and tick >= flip_at),
            skiing=True))
    lines.append(json.dumps({
        "t": ticks / 120.0, "ev": "div_run_end", "process": label,
        "ticks": ticks, "ski_ticks": ticks, "dt": 1.0 / 120.0,
    }))
    with open(path, "w") as handle:
        handle.write("\n".join(lines) + "\n")


def self_test():
    """Planted fixtures. Red before green is trusted, per the repo's tooling convention."""
    failures = []
    workdir = tempfile.mkdtemp(prefix="divergence-selftest-")
    try:
        def case(name, condition, detail=""):
            if not condition:
                failures.append("%s: %s" % (name, detail or "failed"))

        # 1. Identical pair - must be CLEARED.
        clean_a = os.path.join(workdir, "clean-a.ndjson")
        clean_b = os.path.join(workdir, "clean-b.ndjson")
        _write_fixture(clean_a, "a", 240, restored=False)
        _write_fixture(clean_b, "b", 240, restored=True)
        clean = analyse(clean_a, clean_b)
        case("identical-pair-verdict", clean["verdict"] == "measured", clean["verdict"])
        case("identical-pair-no-tick",
             clean["measurement"]["first_differing_tick"] is None,
             str(clean["measurement"]["first_differing_tick"]))
        case("identical-pair-no-component",
             clean["measurement"]["first_differing_component"] is None)
        case("identical-pair-zero-envelope",
             clean["measurement"]["position_delta_m"]["max"] == 0.0)
        case("identical-pair-exit", clean["exit_code"] == 0, str(clean["exit_code"]))

        # 2. PLANTED DIVERGENCE - must be FLAGGED, with the right tick and component.
        dirty_a = os.path.join(workdir, "dirty-a.ndjson")
        dirty_b = os.path.join(workdir, "dirty-b.ndjson")
        _write_fixture(dirty_a, "a", 240, restored=False)
        _write_fixture(dirty_b, "b", 240, restored=True, drift_from=100, flip_at=150)
        dirty = analyse(dirty_a, dirty_b)
        m = dirty["measurement"]
        case("planted-tick", m["first_differing_tick"] == 100, str(m["first_differing_tick"]))
        case("planted-component", m["first_differing_component"] == "4",
             str(m["first_differing_component"]))
        case("planted-component-index", m["first_differing_component_index"] == 2,
             str(m["first_differing_component_index"]))
        case("planted-attached", m["attached_disagreements"] == 90,
             str(m["attached_disagreements"]))
        case("planted-attached-first", m["first_attached_disagreement_tick"] == 150,
             str(m["first_attached_disagreement_tick"]))
        case("planted-envelope-max", abs(m["position_delta_m"]["max"] - 69.5) < 1e-9,
             str(m["position_delta_m"]["max"]))
        case("planted-two-metres", m["first_tick_past_two_metres"] == 105,
             str(m["first_tick_past_two_metres"]))
        case("planted-exact-prefix", m["exact_hash_agreed_leading_ticks"] == 100,
             str(m["exact_hash_agreed_leading_ticks"]))
        case("planted-still-measured", dirty["verdict"] == "measured", dirty["verdict"])
        case("planted-exit-zero", dirty["exit_code"] == 0,
             "a divergence is a measurement, not a failure - there is no threshold")

        # 3. VOID: different tick-0 aggregates.
        void_b = os.path.join(workdir, "void-b.ndjson")
        _write_fixture(void_b, "b", 240, restored=True, state0="cafe")
        void = analyse(clean_a, void_b)
        case("void-verdict", void["verdict"] == "void", void["verdict"])
        case("void-exit", void["exit_code"] == 1, str(void["exit_code"]))

        # 4. VOID: nobody skied.
        noski_a = os.path.join(workdir, "noski-a.ndjson")
        noski_b = os.path.join(workdir, "noski-b.ndjson")
        for path, label, restored in ((noski_a, "a", False), (noski_b, "b", True)):
            _write_fixture(path, label, 10, restored=restored)
            with open(path) as handle:
                text = handle.read().replace('"ski_ticks": 10', '"ski_ticks": 0')
            with open(path, "w") as handle:
                handle.write(text)
        noski = analyse(noski_a, noski_b)
        case("void-noski", noski["verdict"] == "void", noski["verdict"])

        # 5. COULD NOT RUN: truncated trace (no footer).
        cut = os.path.join(workdir, "cut.ndjson")
        with open(clean_b) as handle:
            body = [l for l in handle.read().splitlines() if "div_run_end" not in l]
        with open(cut, "w") as handle:
            handle.write("\n".join(body) + "\n")
        cut_result = analyse(clean_a, cut)
        case("truncated-could-not-run", cut_result["verdict"] == "could_not_run",
             cut_result["verdict"])
        case("truncated-exit", cut_result["exit_code"] == 2, str(cut_result["exit_code"]))

        # 6. COULD NOT RUN: missing file.
        missing = analyse(clean_a, os.path.join(workdir, "nope.ndjson"))
        case("missing-could-not-run", missing["verdict"] == "could_not_run", missing["verdict"])
    finally:
        shutil.rmtree(workdir, ignore_errors=True)

    return failures


# ------------------------------------------------------------------------- driver

def analyse(path_a, path_b):
    try:
        a = read_trace(path_a)
        b = read_trace(path_b)
    except TraceError as error:
        return {
            "schema": SCHEMA, "verdict": "could_not_run", "exit_code": 2,
            "problems": [str(error)], "measurement": None,
        }

    problems = check_integrity(a, b)
    measurement = compare(a, b)
    void = bool(problems)
    return {
        "schema": SCHEMA,
        "verdict": "void" if void else "measured",
        "exit_code": 1 if void else 0,
        "problems": problems,
        "measurement": measurement,
        "_a": a,
        "_b": b,
    }


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("trace_a", nargs="?", help="process A's NDJSON record")
    parser.add_argument("trace_b", nargs="?", help="process B's NDJSON record")
    parser.add_argument("--report", help="write the markdown report here")
    parser.add_argument("--json", help="write the machine-readable result here")
    parser.add_argument("--self-test", action="store_true",
                        help="run the planted fixtures and exit")
    args = parser.parse_args(argv)

    if args.self_test:
        failures = self_test()
        print(json.dumps({
            "schema": SCHEMA,
            "verdict": "self_test_passed" if not failures else "self_test_failed",
            "failures": failures,
        }, indent=2))
        return 0 if not failures else 1

    if not args.trace_a or not args.trace_b:
        print(json.dumps({
            "schema": SCHEMA, "verdict": "could_not_run",
            "problems": ["two trace paths are required (or --self-test)"],
        }, indent=2))
        return 2

    result = analyse(args.trace_a, args.trace_b)
    a = result.pop("_a", None)
    b = result.pop("_b", None)

    if args.report and a is not None and b is not None:
        directory = os.path.dirname(os.path.abspath(args.report))
        if directory:
            os.makedirs(directory, exist_ok=True)
        with open(args.report, "w") as handle:
            handle.write(render_report(result, a, b))

    payload = json.dumps(result, indent=2, sort_keys=True)
    if args.json:
        directory = os.path.dirname(os.path.abspath(args.json))
        if directory:
            os.makedirs(directory, exist_ok=True)
        with open(args.json, "w") as handle:
            handle.write(payload + "\n")
    print(payload)
    return result["exit_code"]


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
