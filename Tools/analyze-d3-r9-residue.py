#!/usr/bin/env python3
"""D-3b row 18: frozen R9 residue causal census (BUNDLE_PLAN section 25).

This is a read-only, stdlib-only analyzer.  It reconstructs the row-17 receipt
projector in file order, reproduces the one failed J1 row, and joins the 15
frozen attribution residue events without using cross-process wall-clock time.

Usage:
  analyze-d3-r9-residue.py <r9-matrix-dir> [--json OUT]
  analyze-d3-r9-residue.py --self-test
"""

import argparse
import collections
import hashlib
import json
import os
import sys
import tempfile


FROZEN_HASHES = {
    "manifest.json": "1e9e1c5e95bc612487219f6609b726ae44e106a228263b95c15efa4e5eb6a7a8",
    "receipt-authority-j1.json": "73ec729f8d2c766e3db5e1f8714f5b7729318c92282f38f3f50162469d872130",
    "receipt-authority-j2.json": "bbe0720fc1e649d2c6690c0918dd3d3d4b73f041aec85e6642f55d2876180fa0",
    "attribution.json": "71706ad1242a8cb561f31466e679c703c41d32efc7509728281d5606b51f5012",
}
TARGET_RUN = "clean-20-03"
TARGET_CLIENT = "client-2"
EXPECTED_JOINED = 3186
EXPECTED_HOLDS = 32
EXPECTED_SKIPS = 17
EXPECTED_NONUNIT = 49
EXPECTED_HARDS = 15
RING_CAPACITY = 128


class CannotRun(Exception):
    pass


def sha256_file(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def read_json(path):
    try:
        with open(path, "r", encoding="utf-8") as stream:
            return json.load(stream)
    except (OSError, ValueError) as exc:
        raise CannotRun("cannot parse %s: %s" % (path, exc))


def read_ndjson(path):
    events = []
    try:
        with open(path, "r", encoding="utf-8") as stream:
            for line_number, line in enumerate(stream, 1):
                if not line.strip():
                    continue
                try:
                    event = json.loads(line)
                except ValueError as exc:
                    raise CannotRun("invalid NDJSON %s:%d: %s" %
                                    (path, line_number, exc))
                if not isinstance(event, dict):
                    raise CannotRun("non-object NDJSON %s:%d" % (path, line_number))
                event = dict(event)
                event["_ordinal"] = len(events)
                events.append(event)
    except OSError as exc:
        raise CannotRun("cannot read %s: %s" % (path, exc))
    return events


def seq_distance(newer, older):
    value = (int(newer) - int(older)) & 0xFFFF
    return value - 0x10000 if value >= 0x8000 else value


def tick_distance(newer, older):
    value = (int(newer) - int(older)) & 0xFFFFFFFF
    return value - 0x100000000 if value >= 0x80000000 else value


def compact_event(event):
    if event is None:
        return None
    return {key: event.get(key) for key in
            ("_ordinal", "ev", "tick", "seq", "stamp", "observed", "phase")
            if key in event}


class SentRing:
    def __init__(self, capacity=RING_CAPACITY):
        self.capacity = capacity
        self.items = []

    def add(self, record):
        self.items.append(record)
        if len(self.items) > self.capacity:
            self.items.pop(0)

    def resolve(self, sequence):
        matches = [item for item in self.items if item["seq"] == sequence]
        if len(matches) > 1:
            raise CannotRun("ambiguous same-generation mapping for Q=%d" % sequence)
        return matches[-1] if matches else None


def reconstruct_projector(events):
    """Reconstruct the landed row-17 projector in trace order."""
    ring = SentRing()
    pending = None
    active = False
    anchor = age = 0
    filter_seeded = False
    last_fed = 0
    pairs = []
    pair_by_command_ordinal = {}
    activations = []
    boundaries = []
    unresolved_corrections = []
    correction_records = []

    last_sequence = None
    generation = 0
    for event_index, event in enumerate(events):
        kind = event.get("ev")
        if kind == "correction_received" and event.get("accepted") is True:
            sequence = event.get("seq")
            if not isinstance(sequence, int) or not 0 <= sequence <= 0xFFFF:
                raise CannotRun("invalid correction sequence at ordinal %d" %
                                event["_ordinal"])
            mapped = ring.resolve(sequence)
            record = {"event": event, "mapping": mapped, "activated_by": None}
            correction_records.append(record)
            if mapped is None:
                unresolved_corrections.append(compact_event(event))
            else:
                pending = {"anchor": mapped["tick"], "correction": event,
                           "mapping": mapped, "record": record}

        elif kind == "command_sent":
            sequence = event.get("seq")
            stamp = event.get("tick")
            if not isinstance(sequence, int) or not isinstance(stamp, int):
                raise CannotRun("invalid command_sent at ordinal %d" % event["_ordinal"])
            if event_index + 1 >= len(events):
                raise CannotRun("command_sent lacks immediate estimator pair Q=%d" % sequence)
            estimator = events[event_index + 1]
            if (estimator.get("ev") != "estimator_sample" or
                    estimator.get("seq") != sequence or
                    estimator.get("stamp") != stamp):
                raise CannotRun("command_sent/estimator pair is not immediate Q=%d" % sequence)
            if last_sequence is not None:
                step = seq_distance(sequence, last_sequence)
                if step != 1:
                    raise CannotRun("authored sequence is not unit/wrap-safe at Q=%d" % sequence)
                if sequence < last_sequence:
                    generation += 1
            last_sequence = sequence

            activation = None
            if pending is not None:
                anchor = pending["anchor"]
                age = 0
                active = True
                activation = pending
                pending["record"]["activated_by"] = event
                activations.append({
                    "correction": compact_event(pending["correction"]),
                    "source_command": compact_event(pending["mapping"]),
                    "mint": compact_event(event),
                    "anchor": anchor,
                })
                pending = None

            projected = None
            if active:
                raw = anchor
                raw = (raw + age) & 0xFFFFFFFF
                age = (age + 1) & 0xFFFFFFFF
                if not filter_seeded:
                    fed = raw
                    deviation = None
                    filter_seeded = True
                else:
                    expected = (last_fed + 1) & 0xFFFFFFFF
                    deviation = tick_distance(raw, expected)
                    fed = expected if -2 < deviation < 2 else raw
                    if deviation in (-2, 2):
                        boundaries.append({
                            "sign": deviation,
                            "raw": raw,
                            "expected": expected,
                            "fed": fed,
                            "mint": compact_event(event),
                            "correction": (compact_event(activation["correction"])
                                           if activation else None),
                        })
                last_fed = fed
                projected = {"raw": raw, "fed": fed, "deviation": deviation,
                             "activation": activation}
            pair = {"command": event, "estimator": estimator,
                    "projected": projected, "generation": generation}
            pairs.append(pair)
            pair_by_command_ordinal[event["_ordinal"]] = pair
            mapped = dict(event)
            mapped["generation"] = generation
            mapped["pair"] = pair
            ring.add(mapped)

        elif kind == "estimator_sample":
            if event_index == 0 or events[event_index - 1].get("ev") != "command_sent":
                raise CannotRun("estimator_sample is not immediately paired at ordinal %d" %
                                event["_ordinal"])
            command = events[event_index - 1]
            projected = pair_by_command_ordinal[command["_ordinal"]]["projected"]
            if projected is not None:
                if event.get("observed") != projected["raw"]:
                    raise CannotRun("projector raw mismatch Q=%d: expected %d got %r" %
                                    (event.get("seq"), projected["raw"], event.get("observed")))
                if event.get("rtt_ms") != 0:
                    raise CannotRun("active projector estimator used nonzero RTT Q=%d" %
                                    event.get("seq"))

    return {
        "pairs": pairs,
        "pair_by_command_ordinal": pair_by_command_ordinal,
        "corrections": correction_records,
        "activations": activations,
        "boundaries": boundaries,
        "unresolved_corrections": unresolved_corrections,
    }


def j1_census(events, reconstruction):
    joined = []
    for record in reconstruction["corrections"]:
        event = record["event"]
        command = record["mapping"]
        if command is None:
            continue
        joined.append({"event": event, "command": command,
                       "skew": tick_distance(event["tick"], command["tick"])})
    if not joined:
        raise CannotRun("J1 target row has zero causal joins")

    histogram = collections.Counter(row["skew"] for row in joined)
    mode = histogram.most_common(1)[0][0]
    nonunit = []
    holds = skips = 0
    for previous, current in zip(joined, joined[1:]):
        step = seq_distance(current["event"]["seq"], previous["event"]["seq"])
        if step == 1:
            continue
        if step == 0:
            holds += 1
        elif step >= 2:
            skips += 1
        activation = next((item for item in reconstruction["activations"]
                           if item["correction"] and
                           item["correction"]["_ordinal"] ==
                           current["event"]["_ordinal"]), None)
        context = None
        cause = "unresolved"
        category_role = "unsupported_causal_claim"
        if activation is not None:
            mint_ordinal = activation["mint"]["_ordinal"]
            pair = reconstruction["pair_by_command_ordinal"][mint_ordinal]
            pair_index = reconstruction["pairs"].index(pair)
            prior_pair = reconstruction["pairs"][pair_index - 1] if pair_index else None
            projection = pair["projected"]
            prior_projection = prior_pair["projected"] if prior_pair else None
            prior_activation = None
            activation_index = reconstruction["activations"].index(activation)
            if activation_index:
                prior_activation = reconstruction["activations"][activation_index - 1]
            anchor_changed = (prior_activation is None or
                              activation["anchor"] != prior_activation["anchor"])
            raw_increment = (tick_distance(projection["raw"], prior_projection["raw"])
                             if prior_projection else None)
            fed_increment = (tick_distance(projection["fed"], prior_projection["fed"])
                             if prior_projection else None)
            deviation = projection["deviation"]
            if prior_activation is None:
                cause = "initial_activation"
                category_role = "trace_order_identity"
            elif anchor_changed:
                cause = "newly_activated_correction_changing_raw_anchor"
                category_role = "trace_order_identity_not_mechanism"
            elif deviation in (-2, 2):
                cause = "fixed_width_2_filter_response"
                category_role = "deterministic_response_not_cause"
            context = {
                "anchor": activation["anchor"],
                "previous_anchor": (prior_activation["anchor"]
                                    if prior_activation else None),
                "anchor_changed": anchor_changed,
                "raw": projection["raw"],
                "fed": projection["fed"],
                "deviation": deviation,
                "raw_increment": raw_increment,
                "fed_increment": fed_increment,
                "filter_response": (
                    "width_boundary_pass" if deviation in (-2, 2) else
                    "inside_width_expected" if deviation is not None and -2 < deviation < 2
                    else "initial_seed" if deviation is None else "outside_width_raw"),
            }
        nonunit.append({
            "previous_correction": compact_event(previous["event"]),
            "correction": compact_event(current["event"]),
            "sequence_increment": step,
            "skew_before": previous["skew"],
            "skew_after": current["skew"],
            "cause": cause,
            "category_role": category_role,
            "activation_mint": activation["mint"] if activation else None,
            "projector_response": context,
        })

    offmode = [row for row in joined if row["skew"] != mode]
    nonunit_ordinals = {row["correction"]["_ordinal"] for row in nonunit}
    all_offmode_downstream = all(
        row["event"]["_ordinal"] in nonunit_ordinals for row in offmode)
    unresolved = sum(row["cause"] == "unresolved" for row in nonunit)
    plus = sum(row["sign"] == 2 for row in reconstruction["boundaries"])
    minus = sum(row["sign"] == -2 for row in reconstruction["boundaries"])

    exact = (len(joined) == EXPECTED_JOINED and holds == EXPECTED_HOLDS and
             skips == EXPECTED_SKIPS and len(nonunit) == EXPECTED_NONUNIT and
             len(offmode) == EXPECTED_HOLDS)
    characterized = exact and unresolved == 0
    return {
        "row": "%s/%s" % (TARGET_RUN, TARGET_CLIENT),
        "joined_corrections": len(joined),
        "holds": holds,
        "skips": skips,
        "nonunit_intervals": len(nonunit),
        "skew_mode": mode,
        "skew_histogram": {str(key): histogram[key] for key in sorted(histogram)},
        "off_mode_applications": len(offmode),
        "off_mode_fraction_exact": "%d/%d" % (len(offmode), len(joined)),
        "off_mode_fraction": len(offmode) / float(len(joined)),
        "width_boundary_plus_2": plus,
        "width_boundary_minus_2": minus,
        "all_off_mode_are_nonunit_identities": all_offmode_downstream,
        "causal_label_caveat": "filter behavior is a deterministic response, not a mechanism cause",
        "unresolved_nonunit": unresolved,
        "nonunit_events": nonunit,
        "boundary_responses": reconstruction["boundaries"],
        "exact_frozen_counts": exact,
        "characterized": characterized,
    }


def known_scenario_flags(event, all_hards):
    t = event.get("t", 0.0)
    magnitude = event.get("magnitude", 0.0)
    reason = event.get("reason", "")
    placements = [item.get("t", 0.0) for item in all_hards
                  if item.get("magnitude", 0.0) > 100.0 and item.get("t", 0.0) >= 2.0]
    return {
        "connect_burst": t < 2.0,
        "placement": magnitude > 100.0 and t >= 2.0,
        "settlement": (2.0 < magnitude <= 50.0 and
                       any(0.0 <= t - placed <= 2.0 for placed in placements)),
        "attachment": reason == "correction_attachment_threshold",
    }


def select_hard_class(flags):
    for name in ("scenario_known", "branch_disagreement", "stamp_transition",
                 "input_fill_transition"):
        if flags.get(name):
            return name
    return "unresolved"


def latest_prior_receipt(events, hard):
    """Depth-1 ingress is latest-wins; time proximity is deliberately ignored."""
    receipts = [event for event in events[:hard["_ordinal"]]
                if event.get("ev") == "correction_received"
                and event.get("accepted") is True
                and event.get("tick") == hard.get("tick")]
    return receipts[-1] if receipts else None


def hard_census(matrix_dir, attribution, client_cache, server_cache, recon_cache):
    frozen = []
    for condition in attribution.get("conditions", {}).values():
        frozen.extend(condition.get("unexplained_events", []))
    if attribution.get("unexplained_hard_total") != EXPECTED_HARDS or len(frozen) != EXPECTED_HARDS:
        raise CannotRun("frozen attribution census is not exactly 15")

    results = []
    for ordinal, frozen_event in enumerate(frozen, 1):
        run = frozen_event.get("run")
        client_file = frozen_event.get("client")
        key = (run, client_file)
        events = client_cache[key]
        reconstruction = recon_cache[key]
        candidates = [event for event in events
                      if event.get("ev") == "correction_applied"
                      and event.get("blend") is False
                      and event.get("tick") == frozen_event.get("tick")
                      and event.get("reason") == frozen_event.get("reason")
                      and round(float(event.get("magnitude", 0.0)), 3) ==
                          float(frozen_event.get("magnitude"))
                      and round(float(event.get("t", 0.0)), 3) ==
                          float(frozen_event.get("t"))]
        if len(candidates) != 1:
            raise CannotRun("hard event %d does not identify exactly one application" % ordinal)
        hard = candidates[0]
        receipt = latest_prior_receipt(events, hard)
        if receipt is None:
            raise CannotRun("hard event %d has no exact prior receipt" % ordinal)
        sequence = receipt.get("seq")
        correction_record = next((record for record in reconstruction["corrections"]
                                  if record["event"]["_ordinal"] ==
                                  receipt["_ordinal"]), None)
        mapping = correction_record["mapping"] if correction_record else None
        pair = mapping.get("pair") if mapping else None
        if pair is None:
            raise CannotRun("hard event %d Q=%r lacks causal sent/estimator pair" %
                            (ordinal, sequence))
        command = pair["command"]
        estimator = pair["estimator"]
        if estimator["_ordinal"] >= hard["_ordinal"]:
            raise CannotRun("hard event %d estimator pair is not causally prior" % ordinal)

        commands_ordered = [item["command"] for item in reconstruction["pairs"]]
        command_index = commands_ordered.index(command)
        previous_command = commands_ordered[command_index - 1] if command_index else None
        stamp_increment = (tick_distance(command["tick"], previous_command["tick"])
                           if previous_command else None)
        projected = pair["projected"]
        stamp_transition = (stamp_increment is not None and stamp_increment != 1)
        if projected and projected.get("deviation") in (-2, 2):
            stamp_transition = True

        prior_receipts = [event for event in events[:receipt["_ordinal"] + 1]
                          if event.get("ev") == "correction_received"
                          and event.get("accepted") is True]
        previous_receipt = prior_receipts[-2] if len(prior_receipts) > 1 else None
        receipt_seq_step = (seq_distance(sequence, previous_receipt.get("seq"))
                            if previous_receipt else None)
        receipt_tick_step = (tick_distance(receipt["tick"], previous_receipt.get("tick"))
                             if previous_receipt else None)

        connection_events = [event for event in events
                             if event.get("ev") == "client_connected"]
        connection_ids = {event.get("cid") for event in connection_events}
        if len(connection_ids) != 1:
            raise CannotRun("hard event %d client connection identity is not unique" % ordinal)
        connection_id = next(iter(connection_ids))
        server_events = server_cache[run]
        server_fill = [event for event in server_events
                       if event.get("ev") == "command_missing"
                       and event.get("cid") == connection_id
                       and event.get("tick") == hard.get("tick")]
        input_fill = bool(server_fill)

        # Section 25 erratum (4989e18): correction_applied.tick is server T,
        # prediction_branch_sample.tick is client L*.  R9 does not record Q->L*,
        # so numeric tick equality is forbidden and branch evidence is unsupported.
        branches = []
        branch_disagreement = False

        all_client_hards = [event for event in events
                            if event.get("ev") == "correction_applied"
                            and event.get("blend") is False]
        scenario = known_scenario_flags(hard, all_client_hards)
        scenario_known = any(scenario.values())
        flags = {
            "scenario_known": scenario_known,
            "branch_disagreement": branch_disagreement,
            "stamp_transition": stamp_transition,
            "input_fill_transition": input_fill,
        }
        selected = select_hard_class(flags)

        results.append({
            "id": ordinal,
            "run": run,
            "client": client_file,
            "frozen_identity": {
                "authoritative_tick": frozen_event.get("tick"),
                "reason": frozen_event.get("reason"),
                "magnitude_rounded_3": frozen_event.get("magnitude"),
                "time_rounded_3": frozen_event.get("t"),
                "unique_application_matches": len(candidates),
            },
            "authoritative_tick": hard.get("tick"),
            "sequence": sequence,
            "reason": hard.get("reason"),
            "magnitude": hard.get("magnitude"),
            "scenario_phase": command.get("phase"),
            "correction": compact_event(receipt),
            "command": compact_event(command),
            "estimator": compact_event(estimator),
            "history_status": ("retained_magnitude_decision"
                               if not hard.get("reason", "").startswith("rollback_")
                               else hard.get("reason")),
            "stamp_increment": stamp_increment,
            "projector_deviation": projected.get("deviation") if projected else None,
            "previous_correction_sequence_increment": receipt_seq_step,
            "previous_correction_tick_increment": receipt_tick_step,
            "branch_evidence": {
                "supported": False,
                "reason": "R9 archive has no exact Q-to-local-history mapping; server T cannot join client L* by numeric equality",
                "samples": [],
            },
            "server_fill_evidence": [compact_event(event) | {
                "arm": event.get("arm"), "run_length": event.get("run")}
                for event in server_fill],
            "scenario_flags": scenario,
            "supported_flags": flags,
            "selected_class": selected,
            "observed_identity_not_inferred_mechanism": True,
        })

    counts = collections.Counter(item["selected_class"] for item in results)
    unresolved = counts.get("unresolved", 0)
    return {
        "input_events": len(frozen),
        "joined_end_to_end": len(results),
        "class_counts": {name: counts.get(name, 0) for name in
                         ("scenario_known", "branch_disagreement", "stamp_transition",
                          "input_fill_transition", "unresolved")},
        "unresolved": unresolved,
        "events": results,
        "fully_characterized": len(results) == EXPECTED_HARDS and unresolved == 0,
    }


def verify_grid(matrix_dir):
    runs_dir = os.path.join(matrix_dir, "runs")
    if not os.path.isdir(runs_dir):
        raise CannotRun("missing runs directory")
    conditions = ["clean-20", "clean-50", "clean-100", "clean-150",
                  "impaired-20", "impaired-50", "impaired-100", "impaired-150"]
    expected_names = sorted("%s-%02d" % (condition, repetition)
                            for condition in conditions for repetition in range(1, 4))
    run_names = sorted(name for name in os.listdir(runs_dir)
                       if os.path.isdir(os.path.join(runs_dir, name))
                       and not name.startswith("calibration-"))
    if run_names != expected_names:
        raise CannotRun("counted run grid is not the exact 8x3 name grid")
    clients = []
    servers = {}
    for run in run_names:
        directory = os.path.join(runs_dir, run)
        condition, repetition_text = run.rsplit("-", 1)
        repetition = int(repetition_text)
        run_record = read_json(os.path.join(directory, "run.json"))
        rtt = int(condition.rsplit("-", 1)[1])
        impaired = condition.startswith("impaired-")
        expected_run = {
            "schema": 1,
            "result": "collected",
            "class": "counted",
            "integrity": "collected",
            "condition": condition,
            "target_rtt_ms": rtt,
            "delay_ms": rtt // 2,
            "jitter_ms": rtt // 10 if impaired else 0,
            "loss_percent": 2 if impaired else 0,
            "loss_interval": 0,
            "repetition": repetition,
        }
        for field, expected in expected_run.items():
            if run_record.get(field) != expected:
                raise CannotRun("run.json mismatch %s field %s" % (run, field))
        names = sorted(name for name in os.listdir(directory)
                       if name.startswith("client-") and name.endswith(".ndjson"))
        if names != ["client-1.ndjson", "client-2.ndjson"]:
            raise CannotRun("run %s does not contain the exact two client rows" % run)
        server_path = os.path.join(directory, "server.ndjson")
        if not os.path.isfile(server_path):
            raise CannotRun("run %s lacks server.ndjson" % run)
        servers[run] = server_path
        clients.extend((run, name, os.path.join(directory, name)) for name in names)
    if len(clients) != 48:
        raise CannotRun("client row grid is %d/48" % len(clients))
    return run_names, clients, servers


def verify_frozen_inputs(matrix_dir):
    report = {}
    for name, expected in FROZEN_HASHES.items():
        path = os.path.join(matrix_dir, name)
        if not os.path.isfile(path):
            raise CannotRun("missing frozen input %s" % path)
        actual = sha256_file(path)
        report[name] = {"expected": expected, "actual": actual,
                        "match": actual == expected}
        if actual != expected:
            raise CannotRun("frozen hash mismatch for %s" % name)
    return report


def analyze(matrix_dir):
    hash_report = verify_frozen_inputs(matrix_dir)

    manifest = read_json(os.path.join(matrix_dir, "manifest.json"))
    if manifest.get("verdict") != "measured":
        raise CannotRun("manifest verdict is not measured")
    if manifest.get("protocol_version") != 10 or \
            manifest.get("surface_fingerprint") != "c84c03cf571ad49e":
        raise CannotRun("manifest protocol/surface mismatch")
    j1_frozen = read_json(os.path.join(matrix_dir, "receipt-authority-j1.json"))
    read_json(os.path.join(matrix_dir, "receipt-authority-j2.json"))
    attribution = read_json(os.path.join(matrix_dir, "attribution.json"))
    run_names, client_paths, server_paths = verify_grid(matrix_dir)

    client_cache = {}
    recon_cache = {}
    for run, client_name, path in client_paths:
        events = read_ndjson(path)
        client_cache[(run, client_name)] = events
        recon_cache[(run, client_name)] = reconstruct_projector(events)
    server_cache = {run: read_ndjson(path) for run, path in server_paths.items()}

    target_events = client_cache[(TARGET_RUN, TARGET_CLIENT + ".ndjson")]
    target_recon = recon_cache[(TARGET_RUN, TARGET_CLIENT + ".ndjson")]
    j1 = j1_census(target_events, target_recon)
    frozen_rows = [row for row in j1_frozen.get("per_row", [])
                   if row.get("run") == TARGET_RUN and row.get("client") == TARGET_CLIENT]
    if len(frozen_rows) != 1:
        raise CannotRun("frozen J1 target row is not unique")
    frozen_row = frozen_rows[0]
    if (frozen_row.get("holds"), frozen_row.get("skips"),
            frozen_row.get("holds_plus_skips")) != (
            EXPECTED_HOLDS, EXPECTED_SKIPS, EXPECTED_NONUNIT):
        raise CannotRun("frozen J1 arithmetic does not match section 25")

    hard = hard_census(matrix_dir, attribution, client_cache, server_cache, recon_cache)
    integrity = {
        "frozen_hashes": hash_report,
        "manifest_measured": True,
        "counted_runs": len(run_names),
        "client_rows": len(client_paths),
        "ndjson_parse": "complete",
        "protocol_version": manifest.get("protocol_version"),
        "surface_fingerprint": manifest.get("surface_fingerprint"),
        "causal_wrap_safe_joins": True,
        "pass": True,
    }
    distinct_families = []
    if hard["class_counts"]["stamp_transition"]:
        distinct_families.append(
            "correction evidence active at an exact non-unit command-stamp boundary")
    if hard["class_counts"]["input_fill_transition"]:
        distinct_families.append(
            "exact applied-sequence advance or server fill identity")

    characterized = (integrity["pass"] and j1["characterized"] and
                      hard["fully_characterized"] and bool(distinct_families))
    report = {
        "verdict": "characterized" if characterized else "residue",
        "matrix_dir": matrix_dir,
        "preregistration_commit": "3d425725",
        "tick_domain_erratum_commit": "4989e18a",
        "integrity": integrity,
        "j1_cadence_census": j1,
        "j3_hard_census": hard,
        "mechanism_families": distinct_families,
        "route": ("eligible-only-for-separate-preregistered-r10-experiment"
                  if characterized else
                  "stop-d3b-mechanism-fitting-and-author-scope-bounded-closure-route"),
        "limits": [
            "observed identities are not inferred mechanisms",
            "no wall-clock cross-process causal joins",
            "no runtime value, threshold, cadence, RTT, window, or acceptance bar is authorized",
        ],
    }
    return report, (0 if characterized else 1)


def route_gate(integrity, joined, holds, skips, nonunit, unresolved_nonunit,
               hard_joined, hard_unresolved, families):
    if not integrity:
        return "could-not-run", 2
    exact = (joined, holds, skips, nonunit) == (
        EXPECTED_JOINED, EXPECTED_HOLDS, EXPECTED_SKIPS, EXPECTED_NONUNIT)
    green = (exact and unresolved_nonunit == 0 and hard_joined == EXPECTED_HARDS
             and hard_unresolved == 0 and bool(families))
    return ("characterized", 0) if green else ("residue", 1)


def self_test():
    checks = []

    def check(name, condition):
        checks.append({"fixture": name, "pass": bool(condition)})

    def numbered(events):
        for ordinal, event in enumerate(events):
            event["_ordinal"] = ordinal
        return events

    def command_pair(sequence, stamp, observed=0, rtt=1):
        return [
            {"ev": "command_sent", "seq": sequence, "tick": stamp},
            {"ev": "estimator_sample", "seq": sequence, "stamp": stamp,
             "observed": observed, "rtt_ms": rtt},
        ]

    # Red controls first, through the same production helpers as a governed read.
    with tempfile.TemporaryDirectory() as root:
        malformed = os.path.join(root, "bad.ndjson")
        with open(malformed, "w", encoding="utf-8") as stream:
            stream.write("{not-json}\n")
        try:
            read_ndjson(malformed)
            malformed_rejected = False
        except CannotRun:
            malformed_rejected = True
        check("malformed-ndjson-red", malformed_rejected)

        for name in FROZEN_HASHES:
            with open(os.path.join(root, name), "wb") as stream:
                stream.write(b"wrong")
        try:
            verify_frozen_inputs(root)
            hash_rejected = False
        except CannotRun:
            hash_rejected = True
        check("frozen-hash-mismatch-red", hash_rejected)

    with tempfile.TemporaryDirectory() as root:
        runs = os.path.join(root, "runs")
        os.makedirs(runs)
        for condition in ("clean-20", "clean-50", "clean-100", "clean-150",
                          "impaired-20", "impaired-50", "impaired-100",
                          "impaired-150"):
            rtt = int(condition.rsplit("-", 1)[1])
            impaired = condition.startswith("impaired-")
            for repetition in range(1, 4):
                name = "%s-%02d" % (condition, repetition)
                directory = os.path.join(runs, name)
                os.makedirs(directory)
                record = {
                    "schema": 1, "result": "collected", "class": "counted",
                    "integrity": "collected", "condition": condition,
                    "target_rtt_ms": rtt, "delay_ms": rtt // 2,
                    "jitter_ms": rtt // 10 if impaired else 0,
                    "loss_percent": 2 if impaired else 0, "loss_interval": 0,
                    "repetition": repetition,
                }
                with open(os.path.join(directory, "run.json"), "w",
                          encoding="utf-8") as stream:
                    json.dump(record, stream)
                for leaf in ("client-1.ndjson", "client-2.ndjson",
                             "server.ndjson"):
                    with open(os.path.join(directory, leaf), "w",
                              encoding="utf-8") as stream:
                        stream.write("")
        complete_grid = verify_grid(root)
        bad_path = os.path.join(runs, "impaired-150-03", "run.json")
        bad_record = read_json(bad_path)
        bad_record["jitter_ms"] = 10
        with open(bad_path, "w", encoding="utf-8") as stream:
            json.dump(bad_record, stream)
        try:
            verify_grid(root)
            grid_rejected = False
        except CannotRun:
            grid_rejected = True
        check("exact-8x3-run-json-grid-red",
              len(complete_grid[0]) == 24 and len(complete_grid[1]) == 48 and
              grid_rejected)

    later_q = numbered([
        {"ev": "correction_received", "accepted": True, "tick": 5, "seq": 1},
    ] + command_pair(1, 100))
    later_recon = reconstruct_projector(later_q)
    check("future-Q-is-not-causal-red",
          len(later_recon["unresolved_corrections"]) == 1 and
          len(later_recon["activations"]) == 0)

    wrap_zero = numbered(command_pair(65535, 100) + [
        {"ev": "correction_received", "accepted": True, "tick": 50, "seq": 65535},
    ] + command_pair(0, 101, observed=100, rtt=0) + [
        {"ev": "correction_received", "accepted": True, "tick": 51, "seq": 0},
    ] + command_pair(1, 102, observed=101, rtt=0))
    wrap_recon = reconstruct_projector(wrap_zero)
    check("ordinary-Q-zero-and-ushort-wrap-green",
          seq_distance(0, 65535) == 1 and
          [item["correction"]["seq"] for item in wrap_recon["activations"]] ==
          [65535, 0])

    duplicate = numbered(command_pair(7, 10) + command_pair(8, 11) +
                         command_pair(7, 12) + [
        {"ev": "correction_received", "accepted": True, "tick": 1, "seq": 7}])
    try:
        reconstruct_projector(duplicate)
        duplicate_rejected = False
    except CannotRun:
        duplicate_rejected = True
    check("duplicate-same-generation-could-not-run-red", duplicate_rejected)

    latest = numbered(command_pair(1, 100) + command_pair(2, 101) + [
        {"ev": "correction_received", "accepted": True, "tick": 10, "seq": 1},
        {"ev": "correction_received", "accepted": True, "tick": 11, "seq": 2},
    ] + command_pair(3, 102, observed=101, rtt=0))
    latest_recon = reconstruct_projector(latest)
    check("multiple-receipts-latest-wins-green",
          len(latest_recon["activations"]) == 1 and
          latest_recon["activations"][0]["correction"]["seq"] == 2)

    projector = numbered(command_pair(1, 100) + [
        {"ev": "correction_received", "accepted": True, "tick": 1, "seq": 1},
    ] + command_pair(2, 101, observed=100, rtt=0) +
        command_pair(3, 104, observed=101, rtt=0) + [
        {"ev": "correction_received", "accepted": True, "tick": 2, "seq": 3},
    ] + command_pair(4, 105, observed=104, rtt=0))
    projector_recon = reconstruct_projector(projector)
    check("projector-width-boundary-green",
          len(projector_recon["boundaries"]) == 1 and
          projector_recon["boundaries"][0]["sign"] == 2 and
          projector_recon["boundaries"][0]["raw"] == 104)

    fake = numbered([
        {"ev": "correction_received", "tick": 10, "seq": 1, "t": 0.0,
         "accepted": True},
        {"ev": "correction_received", "tick": 11, "seq": 2, "t": 999.999,
         "accepted": True},
        {"ev": "correction_applied", "tick": 10, "t": 1000.0},
    ])
    check("wall-clock-proximity-does-not-join-red",
          latest_prior_receipt(fake, fake[-1])["seq"] == 1)

    latest_same_tick = numbered([
        {"ev": "correction_received", "tick": 10, "seq": 1, "accepted": True},
        {"ev": "correction_received", "tick": 10, "seq": 3, "accepted": True},
        {"ev": "correction_applied", "tick": 10},
    ])
    check("hard-receipt-latest-wins-green",
          latest_prior_receipt(latest_same_tick, latest_same_tick[-1])["seq"] == 3)
    check("hard-classifier-precedence-green",
          select_hard_class({"scenario_known": False,
                             "branch_disagreement": False,
                             "stamp_transition": True,
                             "input_fill_transition": True}) == "stamp_transition" and
          select_hard_class({}) == "unresolved")

    # A complete miniature hard census is read through the production NDJSON parser,
    # projector, exact frozen-identity matcher, and deterministic class selector.
    with tempfile.TemporaryDirectory() as root:
        hard_path = os.path.join(root, "client-1.ndjson")
        hard_events = [{"ev": "client_connected", "cid": "fixture-client"}]
        hard_events += command_pair(0, 100)
        hard_events += command_pair(1, 102)
        frozen_events = []
        for index in range(EXPECTED_HARDS):
            tick = 200 + index
            moment = 10.0 + index
            hard_events.extend([
                {"ev": "correction_received", "accepted": True,
                 "tick": tick, "seq": 1},
                {"ev": "correction_applied", "blend": False, "tick": tick,
                 "reason": "correction_position_threshold",
                 "magnitude": 2.1254, "t": moment},
            ])
            frozen_events.append({
                "run": "fixture-run", "client": "client-1.ndjson",
                "tick": tick, "reason": "correction_position_threshold",
                "magnitude": 2.125, "t": moment,
            })
        with open(hard_path, "w", encoding="utf-8") as stream:
            for event in hard_events:
                stream.write(json.dumps(event) + "\n")
        parsed_hards = read_ndjson(hard_path)
        hard_reconstruction = reconstruct_projector(parsed_hards)
        fixture_attribution = {
            "unexplained_hard_total": EXPECTED_HARDS,
            "conditions": {"fixture": {"unexplained_events": frozen_events}},
        }
        hard_result = hard_census(
            root, fixture_attribution,
            {("fixture-run", "client-1.ndjson"): parsed_hards},
            {"fixture-run": []},
            {("fixture-run", "client-1.ndjson"): hard_reconstruction})
        check("production-hard-census-classifier-green",
              hard_result["joined_end_to_end"] == EXPECTED_HARDS and
              hard_result["class_counts"]["stamp_transition"] == EXPECTED_HARDS and
              all(item["frozen_identity"]["unique_application_matches"] == 1
                  for item in hard_result["events"]))

        duplicate_events = list(parsed_hards)
        duplicate = dict(parsed_hards[-1])
        duplicate["_ordinal"] = len(duplicate_events)
        duplicate_events.append(duplicate)
        try:
            hard_census(
                root, fixture_attribution,
                {("fixture-run", "client-1.ndjson"): duplicate_events},
                {"fixture-run": []},
                {("fixture-run", "client-1.ndjson"): hard_reconstruction})
            duplicate_identity_rejected = False
        except CannotRun:
            duplicate_identity_rejected = True
        check("duplicate-frozen-hard-identity-red", duplicate_identity_rejected)

    verdict, code = route_gate(True, EXPECTED_JOINED, 31, 17, 48, 0,
                               EXPECTED_HARDS, 0, ["family"])
    check("incorrect-32-17-arithmetic-red", (verdict, code) == ("residue", 1))
    verdict, code = route_gate(True, EXPECTED_JOINED, 32, 17, 49, 1,
                               EXPECTED_HARDS, 0, ["family"])
    check("unclassified-nonunit-red", (verdict, code) == ("residue", 1))
    verdict, code = route_gate(True, EXPECTED_JOINED, 32, 17, 49, 0,
                               EXPECTED_HARDS, 1, ["family"])
    check("unresolved-hard-red", (verdict, code) == ("residue", 1))
    verdict, code = route_gate(False, 0, 0, 0, 0, 0, 0, 0, [])
    check("could-not-run-exit-2-red", (verdict, code) == ("could-not-run", 2))
    # Exact reconstruction and the characterized direction come last.
    verdict, code = route_gate(True, EXPECTED_JOINED, 32, 17, 49, 0,
                               EXPECTED_HARDS, 0, ["parameter-free-family"])
    check("exact-green-characterized-last", (verdict, code) == ("characterized", 0))

    passed = all(item["pass"] for item in checks)
    report = {"verdict": "self-test-pass" if passed else "self-test-fail",
              "checks": checks, "passed": sum(item["pass"] for item in checks),
              "total": len(checks)}
    return report, (0 if passed else 1)


def main(argv=None):
    parser = argparse.ArgumentParser()
    parser.add_argument("matrix_dir", nargs="?")
    parser.add_argument("--json", dest="json_path")
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args(argv)

    if args.self_test:
        report, code = self_test()
    elif not args.matrix_dir:
        report, code = {"verdict": "could-not-run",
                        "reason": "matrix-dir is required"}, 2
    else:
        try:
            report, code = analyze(args.matrix_dir)
        except CannotRun as exc:
            report, code = {"verdict": "could-not-run", "reason": str(exc),
                            "matrix_dir": args.matrix_dir}, 2
        except Exception as exc:  # no traceback-shaped false measurement
            report, code = {"verdict": "could-not-run",
                            "reason": "unexpected analyzer error: %s" % exc,
                            "matrix_dir": args.matrix_dir}, 2

    rendered = json.dumps(report, indent=2, sort_keys=False)
    print(rendered)
    if args.json_path:
        try:
            with open(args.json_path, "w", encoding="utf-8") as stream:
                stream.write(rendered + "\n")
        except OSError as exc:
            print("could not write --json output: %s" % exc, file=sys.stderr)
            return 2
    return code


if __name__ == "__main__":
    sys.exit(main())
