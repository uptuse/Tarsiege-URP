#!/usr/bin/env python3
"""Tests for the three registries and their fail-closed parsers.

Two halves. The first builds tiny in-memory TSVs and plants one defect each, in the
spirit of the `Tools/boundary/a2/fixtures/rule-*` overlays: a fixture that fails for two
reasons proves less than one that fails for the reason it names. The second asserts
against the real registries in `Tools/boundary/a2/`, because a registry that only its
own unit tests can read is not a registry the boundary gate will be able to use.
"""

from __future__ import annotations

import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
if str(HERE) not in sys.path:
    sys.path.insert(0, str(HERE))

import registry as reg  # noqa: E402

REPO_ROOT = HERE.parent.parent


def tsv(header, *rows, preamble="# a comment\n#\n\n") -> Path:
    body = preamble + "\t".join(header) + "\n\n"
    body += "".join("\t".join(row) + "\n" for row in rows)
    handle = tempfile.NamedTemporaryFile("w", suffix=".tsv", delete=False)
    handle.write(body)
    handle.close()
    return Path(handle.name)


def reason_row(code="server_tick_overrun", category="overrun", status="planned",
               event="server_overrun_action", severity="warning"):
    return (code, category, "test", severity, status, event, "note")


def event_row(event="server_overrun_action", version="1", emitter="server",
              carries="reason", fields="ev,reason,t", status="planned"):
    return (event, version, emitter, carries, fields, status, "note")


def full_reason_rows():
    """One code per §C13 category, so category-coverage never masks another defect."""
    events = {"state_hash": "state_hash_mismatch", "correction": "correction_applied",
              "command": "command_rejected", "compatibility": "approval_rejected",
              "predicted_artifact": "artifact_resolved", "event_dedup": "event_suppressed",
              "relevance": "relevance_transition", "overrun": "server_overrun_action",
              "bandwidth": "bandwidth_sample"}
    return [reason_row(code=f"{name}_code", category=name, event=events[name])
            for name in reg.C13_CATEGORIES]


def full_event_rows():
    return [event_row(event=row[5]) for row in full_reason_rows()]


class TsvDialect(unittest.TestCase):
    def test_comments_and_blank_lines_are_skipped_like_the_shell_gate(self):
        path = tsv(reg.REASON_CODES_HEADER, *full_reason_rows(),
                   preamble="# header comment\n\n#   indented-looking comment\n\n")
        self.assertEqual(len(reg.load_reason_codes(path)), len(reg.C13_CATEGORIES))

    def test_a_missing_file_fails_closed(self):
        with self.assertRaises(reg.RegistryError) as caught:
            reg.load_reason_codes(Path("/nonexistent/reason-codes.tsv"))
        self.assertIn("cannot read", str(caught.exception))

    def test_a_drifted_header_fails_and_prints_both(self):
        path = tsv(("code", "category"), ("a", "b"))
        with self.assertRaises(reg.RegistryError) as caught:
            reg.load_reason_codes(path)
        self.assertIn("header mismatch", str(caught.exception))
        self.assertIn("code|category", str(caught.exception))

    def test_a_short_row_fails_rather_than_being_padded(self):
        path = tsv(reg.REASON_CODES_HEADER, ("only", "three", "cells"))
        with self.assertRaises(reg.RegistryError) as caught:
            reg.load_reason_codes(path)
        self.assertIn("columns", str(caught.exception))

    def test_a_header_only_file_is_not_a_passing_registry(self):
        path = tsv(reg.REASON_CODES_HEADER)
        with self.assertRaises(reg.RegistryError) as caught:
            reg.load_reason_codes(path)
        self.assertIn("no data rows", str(caught.exception))

    def test_a_file_of_only_comments_fails(self):
        handle = tempfile.NamedTemporaryFile("w", suffix=".tsv", delete=False)
        handle.write("# nothing but commentary\n\n")
        handle.close()
        with self.assertRaises(reg.RegistryError):
            reg.load_reason_codes(Path(handle.name))


class ReasonCodes(unittest.TestCase):
    def test_every_C13_category_must_have_at_least_one_code(self):
        rows = [row for row in full_reason_rows() if row[1] != "relevance"]
        path = tsv(reg.REASON_CODES_HEADER, *rows)
        with self.assertRaises(reg.RegistryError) as caught:
            reg.load_reason_codes(path)
        self.assertIn("relevance", str(caught.exception))

    def test_duplicate_codes_fail(self):
        path = tsv(reg.REASON_CODES_HEADER, *full_reason_rows(),
                   reason_row(code="overrun_code", category="overrun"))
        with self.assertRaises(reg.RegistryError) as caught:
            reg.load_reason_codes(path)
        self.assertIn("duplicate", str(caught.exception))

    def test_an_unknown_category_fails(self):
        path = tsv(reg.REASON_CODES_HEADER, *full_reason_rows(),
                   reason_row(code="odd", category="vibes"))
        with self.assertRaises(reg.RegistryError):
            reg.load_reason_codes(path)

    def test_an_unknown_status_or_severity_fails(self):
        for row in (reason_row(code="odd", status="maybe"),
                    reason_row(code="odd", severity="catastrophic")):
            path = tsv(reg.REASON_CODES_HEADER, *full_reason_rows(), row)
            with self.subTest(row=row), self.assertRaises(reg.RegistryError):
                reg.load_reason_codes(path)

    def test_a_code_must_look_like_a_code(self):
        for bad in ("Server_Overrun", "server-overrun", "1_overrun", ""):
            path = tsv(reg.REASON_CODES_HEADER, *full_reason_rows(),
                       reason_row(code=bad))
            with self.subTest(code=bad), self.assertRaises(reg.RegistryError):
                reg.load_reason_codes(path)

    def test_an_empty_note_fails_because_an_unexplained_code_is_not_registered(self):
        rows = full_reason_rows()
        rows[0] = rows[0][:-1] + ("",)
        path = tsv(reg.REASON_CODES_HEADER, *rows)
        with self.assertRaises(reg.RegistryError):
            reg.load_reason_codes(path)

    def test_the_two_non_C13_categories_are_permitted_but_never_required(self):
        path = tsv(reg.REASON_CODES_HEADER, *full_reason_rows(),
                   reason_row(code="client_completed", category="session",
                              event="session_end", severity="info"))
        self.assertIn("client_completed", reg.load_reason_codes(path))


class TraceEvents(unittest.TestCase):
    def test_schema_version_is_per_event(self):
        path = tsv(reg.TRACE_EVENTS_HEADER,
                   event_row(event="alpha", version="1"),
                   event_row(event="beta", version="4"))
        events = reg.load_trace_events(path)
        self.assertEqual(events["alpha"].schema_version, 1)
        self.assertEqual(events["beta"].schema_version, 4)

    def test_a_non_positive_schema_version_fails(self):
        for bad in ("0", "-1", "1.0", "one", ""):
            path = tsv(reg.TRACE_EVENTS_HEADER, event_row(version=bad))
            with self.subTest(version=bad), self.assertRaises(reg.RegistryError):
                reg.load_trace_events(path)

    def test_an_unknown_emitter_fails(self):
        path = tsv(reg.TRACE_EVENTS_HEADER, event_row(emitter="observer"))
        with self.assertRaises(reg.RegistryError):
            reg.load_trace_events(path)

    def test_required_fields_must_be_named_and_unique(self):
        for bad in ("", ",", "ev,ev,t", "ev,Reason,t"):
            path = tsv(reg.TRACE_EVENTS_HEADER, event_row(fields=bad))
            with self.subTest(fields=bad), self.assertRaises(reg.RegistryError):
                reg.load_trace_events(path)

    def test_the_three_shapes_of_carries_reason(self):
        path = tsv(reg.TRACE_EVENTS_HEADER,
                   event_row(event="plain", carries="-", fields="ev,t"),
                   event_row(event="coded", carries="reason", fields="ev,reason,t"),
                   event_row(event="foreign", carries="opaque:reason",
                             fields="ev,reason,t"))
        events = reg.load_trace_events(path)
        self.assertIsNone(events["plain"].reason_field)
        self.assertEqual(events["coded"].reason_field, "reason")
        self.assertIsNone(events["foreign"].reason_field)
        self.assertEqual(events["foreign"].opaque_reason_field, "reason")

    def test_a_malformed_opaque_declaration_fails(self):
        path = tsv(reg.TRACE_EVENTS_HEADER,
                   event_row(carries="opaque:Reason", fields="ev,reason,t"))
        with self.assertRaises(reg.RegistryError):
            reg.load_trace_events(path)


class Closure(unittest.TestCase):
    def test_a_code_naming_an_unregistered_event_fails(self):
        codes = reg.load_reason_codes(tsv(reg.REASON_CODES_HEADER, *full_reason_rows()))
        events = reg.load_trace_events(tsv(reg.TRACE_EVENTS_HEADER,
                                           *full_event_rows()[:-1]))
        problems = reg.check_closure(codes, events)
        self.assertTrue(any("unregistered trace event" in p for p in problems), problems)

    def test_an_event_declaring_a_reason_with_no_codes_fails(self):
        codes = reg.load_reason_codes(tsv(reg.REASON_CODES_HEADER, *full_reason_rows()))
        events = reg.load_trace_events(tsv(
            reg.TRACE_EVENTS_HEADER, *full_event_rows(),
            event_row(event="orphan", carries="reason", fields="ev,reason,t")))
        problems = reg.check_closure(codes, events)
        self.assertTrue(any("orphan" in p for p in problems), problems)

    def test_a_code_pointing_at_an_event_that_carries_no_reason_fails(self):
        codes = reg.load_reason_codes(tsv(reg.REASON_CODES_HEADER, *full_reason_rows()))
        rows = full_event_rows()
        rows[0] = event_row(event=rows[0][0], carries="-", fields="ev,t")
        events = reg.load_trace_events(tsv(reg.TRACE_EVENTS_HEADER, *rows))
        problems = reg.check_closure(codes, events)
        self.assertTrue(any("carries_reason" in p for p in problems), problems)

    def test_the_reason_field_must_be_in_required_fields(self):
        codes = reg.load_reason_codes(tsv(reg.REASON_CODES_HEADER, *full_reason_rows()))
        rows = full_event_rows()
        rows[0] = event_row(event=rows[0][0], carries="reason", fields="ev,t")
        events = reg.load_trace_events(tsv(reg.TRACE_EVENTS_HEADER, *rows))
        problems = reg.check_closure(codes, events)
        self.assertTrue(any("required_fields" in p for p in problems), problems)

    def test_an_emitted_code_cannot_hang_off_a_planned_event(self):
        rows = full_reason_rows()
        rows[0] = reason_row(code=rows[0][0], category=rows[0][1], status="emitted",
                             event=rows[0][5])
        codes = reg.load_reason_codes(tsv(reg.REASON_CODES_HEADER, *rows))
        events = reg.load_trace_events(tsv(reg.TRACE_EVENTS_HEADER, *full_event_rows()))
        problems = reg.check_closure(codes, events)
        self.assertTrue(any("only planned" in p for p in problems), problems)


def budget_row(scope="entity_type", key="7001", name="Player",
               against="per_client_downstream", alloc="not-allocated",
               events="not-allocated", measured="not-measured",
               capture="traversal-64"):
    return (scope, key, name, against, alloc, events, measured, capture, "note")


def totals():
    return [budget_row(scope="total", key=name, name=name, against="-",
                       capture="traversal-64")
            for name in reg.REQUIRED_TOTAL_KEYS]


class BandwidthLedger(unittest.TestCase):
    def test_the_required_total_rows_must_exist(self):
        path = tsv(reg.BANDWIDTH_BUDGET_HEADER, budget_row())
        with self.assertRaises(reg.RegistryError) as caught:
            reg.load_bandwidth_budget(path)
        self.assertIn("total rows", str(caught.exception))

    def test_an_entity_key_must_be_the_stable_id_integer(self):
        path = tsv(reg.BANDWIDTH_BUDGET_HEADER, *totals(),
                   budget_row(key="Assets/Resources/Prefabs/Player/Player.prefab"))
        with self.assertRaises(reg.RegistryError) as caught:
            reg.load_bandwidth_budget(path)
        self.assertIn("stable_id", str(caught.exception))

    def test_duplicate_rows_fail(self):
        path = tsv(reg.BANDWIDTH_BUDGET_HEADER, *totals(), budget_row(), budget_row())
        with self.assertRaises(reg.RegistryError) as caught:
            reg.load_bandwidth_budget(path)
        self.assertIn("duplicate", str(caught.exception))

    def test_the_wrong_sentinel_in_the_wrong_column_fails(self):
        path = tsv(reg.BANDWIDTH_BUDGET_HEADER, *totals(),
                   budget_row(alloc="not-measured"))
        with self.assertRaises(reg.RegistryError):
            reg.load_bandwidth_budget(path)
        path = tsv(reg.BANDWIDTH_BUDGET_HEADER, *totals(),
                   budget_row(measured="not-allocated"))
        with self.assertRaises(reg.RegistryError):
            reg.load_bandwidth_budget(path)

    def test_a_measured_rate_must_name_its_capture(self):
        path = tsv(reg.BANDWIDTH_BUDGET_HEADER, *totals(),
                   budget_row(measured="1200", capture="-"))
        with self.assertRaises(reg.RegistryError) as caught:
            reg.load_bandwidth_budget(path)
        self.assertIn("capture", str(caught.exception))

    def test_a_negative_allocation_fails(self):
        path = tsv(reg.BANDWIDTH_BUDGET_HEADER, *totals(), budget_row(alloc="-1"))
        with self.assertRaises(reg.RegistryError):
            reg.load_bandwidth_budget(path)

    def test_an_undeclared_total_makes_the_sum_unable_never_pass(self):
        ledger = reg.load_bandwidth_budget(
            tsv(reg.BANDWIDTH_BUDGET_HEADER, *totals(), budget_row(alloc="500")))
        check = ledger.sum_check("per_client_downstream")
        self.assertEqual(check.verdict, "unable")
        self.assertIn("nothing to count against", check.detail)

    def test_a_partly_allocated_ledger_is_unable_not_a_smaller_sum(self):
        rows = [budget_row(scope="total", key="per_client_downstream",
                           name="total", against="-", alloc="32000"),
                budget_row(scope="total", key="server_egress", name="egress",
                           against="-"),
                budget_row(key="7001", alloc="500"),
                budget_row(scope="message_type", key="1", name="cmd")]
        ledger = reg.load_bandwidth_budget(tsv(reg.BANDWIDTH_BUDGET_HEADER, *rows))
        check = ledger.sum_check("per_client_downstream")
        self.assertEqual(check.verdict, "unable")
        self.assertEqual(check.undeclared, ("1",))

    def test_a_fully_allocated_ledger_passes_and_an_over_allocated_one_fails(self):
        def ledger_with(entity_alloc):
            rows = [budget_row(scope="total", key="per_client_downstream",
                               name="total", against="-", alloc="1000"),
                    budget_row(scope="total", key="server_egress", name="egress",
                               against="-"),
                    budget_row(key="7001", alloc=entity_alloc)]
            return reg.load_bandwidth_budget(tsv(reg.BANDWIDTH_BUDGET_HEADER, *rows))

        self.assertEqual(ledger_with("999").sum_check("per_client_downstream").verdict,
                         "pass")
        over = ledger_with("1001").sum_check("per_client_downstream")
        self.assertEqual(over.verdict, "fail")
        self.assertIn("1001", over.detail)

    def test_upstream_allocations_are_not_summed_against_a_downstream_total(self):
        # A client command is upstream and a snapshot is downstream. Adding them into
        # one figure would report a budget no link ever carries — and would fail a
        # downstream total that the downstream rows alone fit inside.
        rows = [budget_row(scope="total", key="per_client_downstream", name="down",
                           against="-", alloc="1000"),
                budget_row(scope="total", key="per_client_upstream", name="up",
                           against="-", alloc="200"),
                budget_row(scope="total", key="server_egress", name="egress",
                           against="-"),
                budget_row(key="7001", against="per_client_downstream", alloc="900"),
                budget_row(scope="message_type", key="1", name="cmd",
                           against="per_client_upstream", alloc="150")]
        ledger = reg.load_bandwidth_budget(tsv(reg.BANDWIDTH_BUDGET_HEADER, *rows))
        self.assertEqual(ledger.sum_check("per_client_downstream").verdict, "pass")
        self.assertEqual(ledger.sum_check("per_client_upstream").verdict, "pass")
        # 900 + 150 would have exceeded the 1000 downstream total had they been pooled.
        self.assertEqual(ledger.sum_check("per_client_downstream").subtotal, 900.0)

    def test_an_allocation_charged_to_nothing_fails(self):
        path = tsv(reg.BANDWIDTH_BUDGET_HEADER, *totals(), budget_row(against="-"))
        with self.assertRaises(reg.RegistryError) as caught:
            reg.load_bandwidth_budget(path)
        self.assertIn("uncharged", str(caught.exception))

    def test_an_allocation_charged_to_an_unknown_total_fails(self):
        path = tsv(reg.BANDWIDTH_BUDGET_HEADER, *totals(),
                   budget_row(against="per_client_sideways"))
        with self.assertRaises(reg.RegistryError) as caught:
            reg.load_bandwidth_budget(path)
        self.assertIn("names no total row", str(caught.exception))

    def test_a_total_that_charges_itself_to_another_total_fails(self):
        path = tsv(reg.BANDWIDTH_BUDGET_HEADER,
                   budget_row(scope="total", key="per_client_downstream", name="down",
                              against="server_egress"),
                   budget_row(scope="total", key="server_egress", name="egress",
                              against="-"),
                   budget_row())
        with self.assertRaises(reg.RegistryError) as caught:
            reg.load_bandwidth_budget(path)
        self.assertIn("counts against nothing", str(caught.exception))


class CrossReferences(unittest.TestCase):
    def test_a_C11_policy_with_no_ledger_row_fails(self):
        prefabs = tsv(("prefab_path", "stable_id"),
                      ("Assets/Resources/Prefabs/Player/Player.prefab", "7001"),
                      ("Assets/Resources/Prefabs/Flag.prefab", "7002"))
        ledger = reg.load_bandwidth_budget(
            tsv(reg.BANDWIDTH_BUDGET_HEADER, *totals(), budget_row(key="7001")))
        problems = reg.check_ledger_covers_policies(ledger, prefabs)
        self.assertEqual(len(problems), 1)
        self.assertIn("7002", problems[0])

    def test_a_declared_message_with_no_ledger_row_fails(self):
        messages = tsv(("message_id", "member"), ("1", "A.Rpc"), ("2", "B.Rpc"))
        ledger = reg.load_bandwidth_budget(tsv(
            reg.BANDWIDTH_BUDGET_HEADER, *totals(),
            budget_row(scope="message_type", key="1", name="A")))
        problems = reg.check_ledger_covers_messages(ledger, messages)
        self.assertEqual(len(problems), 1)
        self.assertIn("2", problems[0])

    def test_a_prefab_table_without_the_columns_fails_closed(self):
        prefabs = tsv(("prefab_path", "note"), ("x", "y"))
        ledger = reg.load_bandwidth_budget(
            tsv(reg.BANDWIDTH_BUDGET_HEADER, *totals(), budget_row()))
        with self.assertRaises(reg.RegistryError):
            reg.check_ledger_covers_policies(ledger, prefabs)


class TheRealRegistries(unittest.TestCase):
    """The shipped tables, checked the way the boundary gate will check them."""

    def setUp(self):
        self.report = reg.check_registries(REPO_ROOT)

    def test_they_load_and_close_over_each_other(self):
        self.assertTrue(self.report.ok, self.report.problems)

    def test_every_C13_category_is_populated(self):
        codes = reg.load_reason_codes(REPO_ROOT / reg.REASON_CODES_TSV)
        populated = {code.category for code in codes.values()}
        for category in reg.C13_CATEGORIES:
            with self.subTest(category=category):
                self.assertIn(category, populated)

    def test_every_reason_string_the_tree_emits_today_is_registered(self):
        # Grounding: these are the string literals in NetworkPlayerOwnership.cs,
        # NetworkTraceRecorder.cs and B1ScenarioCoordinator.cs. A2-010 will fail a
        # diagnostic emitting an unregistered code, so the registry has to cover what
        # already exists or the rule is unshippable on the day it lands.
        codes = reg.load_reason_codes(REPO_ROOT / reg.REASON_CODES_TSV)
        emitted_today = {
            # NetworkPlayerOwnership.RejectCommand
            "sender_mismatch", "non_finite", "range",
            "scenario_metadata", "scenario_client_changed", "scenario_phase_regression",
            # NetworkTraceRecorder session-end reasons
            "client_completed", "client_incomplete", "application_quit",
            "component_disabled",
            # B1ScenarioCoordinator.FailEvidenceRun
            "course_player_components", "course_terrain_missing", "combat_target_missing",
            "combat_player_components", "combat_loadout_missing_chaingun",
            "combat_weapon_selection_failed", "combat_terrain_missing",
        }
        for code in sorted(emitted_today):
            with self.subTest(code=code):
                self.assertIn(code, codes)
                self.assertEqual(codes[code].status, "emitted")

        retired_code = "duplicate_or_out_of_order"
        self.assertIn(retired_code, codes)
        self.assertEqual(codes[retired_code].status, "retired")
        self.assertNotIn(retired_code, emitted_today)

    def test_every_event_in_the_archived_traces_is_registered(self):
        events = reg.load_trace_events(REPO_ROOT / reg.TRACE_EVENTS_TSV)
        observed = {
            "session_start", "session_state", "session_end", "server_started",
            "expected_clients_configured", "client_connected", "client_disconnected",
            "client_scenario_completed", "tick", "tick_overrun", "net_metric",
            "command_sent", "command_accepted", "command_rejected", "command_timeout",
            "hit_confirmed", "b1_authoritative_sample", "b1_client_observation",
            "b1_client_ready", "b1_combat_setup", "b1_course_setup",
            "b1_external_damage_ignored", "b1_player_collisions_disabled",
            "b1_run_complete", "b1_run_start", "b1_scenario_armed",
            "b1_server_barrier_released", "b1_server_phase", "b1_shot_fired",
            "b1_shot_window_end", "b1_shot_window_start", "b1_target_hit",
            "b1_task_end", "b1_task_start", "b1_setup_failed",
            "b1_phase_regression_rejected",
        }
        missing = sorted(observed - set(events))
        self.assertEqual(missing, [])

    def test_the_transport_disconnect_string_is_declared_opaque_not_registered(self):
        events = reg.load_trace_events(REPO_ROOT / reg.TRACE_EVENTS_TSV)
        disconnect = events["client_disconnected"]
        self.assertIsNone(disconnect.reason_field)
        self.assertEqual(disconnect.opaque_reason_field, "reason")

    def test_the_ledger_covers_every_policy_and_every_message(self):
        ledger = reg.load_bandwidth_budget(REPO_ROOT / reg.BANDWIDTH_BUDGET_TSV)
        self.assertEqual(
            reg.check_ledger_covers_policies(ledger, REPO_ROOT / reg.NETWORK_PREFABS_TSV),
            [])
        self.assertEqual(
            reg.check_ledger_covers_messages(ledger, REPO_ROOT / reg.PROTOCOL_MESSAGES_TSV),
            [])

    def test_the_shipped_ledger_charges_each_row_to_the_right_direction(self):
        ledger = reg.load_bandwidth_budget(REPO_ROOT / reg.BANDWIDTH_BUDGET_TSV)
        charged = {row.key: row.counts_against for row in ledger.rows
                   if row.scope != "total"}
        # SubmitInputRpc is the client's command stream — §C15.2 input, upstream.
        self.assertEqual(charged["1"], "per_client_upstream")
        # Player state, and the server's confirmation and epoch, go the other way.
        self.assertEqual(charged["7001"], "per_client_downstream")
        self.assertEqual(charged["2"], "per_client_downstream")
        self.assertEqual(charged["3"], "per_client_downstream")

    def test_the_sum_check_is_unable_because_no_total_has_been_decided(self):
        # Not a defect. MULTIPLAYER_PLAN.md never states a per-client total, so
        # splitting one into shares would be deriving the total from the shares. The
        # E preregistration sets it; until then the ledger reports UNABLE and never PASS.
        self.assertEqual(self.report.per_client_sum.verdict, "unable")

    def test_the_cli_exits_zero_and_reports_the_unable_sum(self):
        result = subprocess.run(
            [sys.executable, str(HERE / "registry.py"), "--root", str(REPO_ROOT),
             "--format", "json"],
            capture_output=True, text=True, check=False)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn('"verdict": "unable"', result.stdout)

    def test_the_cli_exits_two_on_a_broken_tree(self):
        with tempfile.TemporaryDirectory() as empty:
            result = subprocess.run(
                [sys.executable, str(HERE / "registry.py"), "--root", empty],
                capture_output=True, text=True, check=False)
        self.assertEqual(result.returncode, 2)


if __name__ == "__main__":
    unittest.main()
