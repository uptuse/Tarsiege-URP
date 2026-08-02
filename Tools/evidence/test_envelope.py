#!/usr/bin/env python3
"""Tests for the measurement envelope.

The load-bearing one is `test_percentile_matches_the_frozen_analyzer_exactly`: it
imports `Tools/analyze-b1.py` read-only and differential-tests the two percentile
implementations. E3 migrates the analyzer onto this library, and a migration whose
arithmetic silently differs would restate the frozen B1 numbers while claiming to
reproduce them. That divergence is caught here, before the migration, rather than
noticed later while comparing two reports.
"""

from __future__ import annotations

import importlib.util
import math
import random
import sys
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
if str(HERE) not in sys.path:
    sys.path.insert(0, str(HERE))

import envelope as ev  # noqa: E402


def _load_frozen_analyzer():
    """Import Tools/analyze-b1.py without touching it. Its name has a dash."""
    module_path = HERE.parent / "analyze-b1.py"
    if not module_path.is_file():
        return None
    spec = importlib.util.spec_from_file_location("frozen_analyze_b1", module_path)
    if spec is None or spec.loader is None:
        return None
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


FROZEN = _load_frozen_analyzer()


def hardware(**overrides) -> ev.ReferenceHardware:
    fields = {name: f"test-{name}" for name in ev.HARDWARE_FIELDS}
    fields["co_tenanted"] = False
    fields.update(overrides)
    return ev.ReferenceHardware(**fields)


def make_envelope(**overrides) -> ev.Envelope:
    defaults = dict(
        method=ev.PERCENTILE_NEAREST_RANK,
        window=ev.Window("wall_seconds", 5.0, 55.0),
        warm_up=ev.WarmUp("wall_seconds", 0.0),
        outliers=ev.OutlierPolicy(ev.OUTLIER_NONE, "preregistered: no outlier removed"),
        hardware=hardware(),
        min_samples=1,
        source="fixture",
        preregistration_sha256="0" * 64,
    )
    defaults.update(overrides)
    return ev.Envelope(**defaults)


class PercentileArithmetic(unittest.TestCase):
    @unittest.skipIf(FROZEN is None, "Tools/analyze-b1.py is not present")
    def test_percentile_matches_the_frozen_analyzer_exactly(self):
        generator = random.Random(20260801)
        cases = [[], [1.0], [3.0, 1.0, 2.0], [5.0] * 7]
        for size in (2, 3, 6, 17, 48, 119, 1498):
            cases.append([generator.uniform(-500.0, 500.0) for _ in range(size)])
            cases.append([float(generator.randint(0, 9)) for _ in range(size)])

        for values in cases:
            for fraction in (0.01, 0.5, 0.9, 0.95, 0.99, 1.0):
                with self.subTest(n=len(values), fraction=fraction):
                    self.assertEqual(ev.percentile(values, fraction),
                                     FROZEN.percentile(values, fraction))

    def test_nearest_rank_p95_of_six_samples_is_the_maximum(self):
        # Not incidental: every input-to-motion p95 in MULTIPLAYER_B1_RESULT.md is a
        # p95 over exactly six per-client scalars, so nearest-rank makes each of those
        # numbers the worst client in the condition, not a blend.
        values = [1.0, 2.0, 3.0, 4.0, 5.0, 6.0]
        self.assertEqual(ev.percentile(values, 0.95), 6.0)

    def test_empty_input_is_none_not_zero(self):
        self.assertIsNone(ev.percentile([], 0.95))

    def test_rejects_unknown_method_and_out_of_range_fraction(self):
        with self.assertRaises(ev.EvidenceError):
            ev.percentile([1.0], 0.95, method="linear-interpolation")
        for fraction in (0.0, -0.1, 1.5):
            with self.assertRaises(ev.EvidenceError):
                ev.percentile([1.0], fraction)

    def test_rejects_non_finite_samples(self):
        for bad in (math.nan, math.inf, -math.inf):
            with self.assertRaises(ev.EvidenceError):
                ev.percentile([1.0, bad], 0.95)


class HardwareDeclaration(unittest.TestCase):
    def test_every_named_field_is_required(self):
        for name in ev.HARDWARE_FIELDS:
            with self.subTest(field=name), self.assertRaises(ev.EvidenceError):
                hardware(**{name: "  "})

    def test_co_tenancy_is_declared_not_inferred(self):
        with self.assertRaises(ev.EvidenceError):
            hardware(co_tenanted="false")

    def test_co_tenanted_host_cannot_back_a_client_render_percentile(self):
        shared = hardware(co_tenanted=True)
        permitted, why = shared.permits("client_render")
        self.assertFalse(permitted)
        self.assertIn("co-tenanted", why)

    def test_co_tenancy_does_not_block_server_or_bandwidth_metrics(self):
        shared = hardware(co_tenanted=True)
        for kind in ("server_cpu", "bandwidth", "generic"):
            with self.subTest(kind=kind):
                self.assertTrue(shared.permits(kind)[0])

    def test_identity_changes_with_any_field(self):
        base = hardware().identity
        self.assertNotEqual(base, hardware(gpu="other").identity)
        self.assertNotEqual(base, hardware(co_tenanted=True).identity)

    def test_round_trips_through_dict(self):
        original = hardware(power_mode="high-power")
        self.assertEqual(ev.ReferenceHardware.from_dict(original.to_dict()), original)

    def test_from_dict_names_what_is_missing(self):
        incomplete = hardware().to_dict()
        del incomplete["driver"]
        with self.assertRaises(ev.EvidenceError) as caught:
            ev.ReferenceHardware.from_dict(incomplete)
        self.assertIn("driver", str(caught.exception))


class Declarations(unittest.TestCase):
    def test_window_must_be_ordered_and_in_a_known_unit(self):
        with self.assertRaises(ev.EvidenceError):
            ev.Window("wall_seconds", 10.0, 10.0)
        with self.assertRaises(ev.EvidenceError):
            ev.Window("furlongs", 0.0, 1.0)

    def test_zero_warm_up_is_a_declaration_not_an_omission(self):
        self.assertEqual(ev.WarmUp("wall_seconds", 0.0).amount, 0.0)
        with self.assertRaises(ev.EvidenceError):
            ev.WarmUp("wall_seconds", -1.0)

    def test_warm_up_in_samples_must_be_whole(self):
        with self.assertRaises(ev.EvidenceError):
            ev.WarmUp("samples", 2.5)

    def test_a_new_outlier_rule_is_not_a_callers_choice(self):
        with self.assertRaises(ev.EvidenceError):
            ev.OutlierPolicy("drop-top-1-percent")

    def test_envelope_rejects_zero_minimum_samples(self):
        with self.assertRaises(ev.EvidenceError):
            make_envelope(min_samples=0)

    def test_envelope_requires_a_frozen_preregistration_hash(self):
        with self.assertRaises(ev.EvidenceError):
            make_envelope(preregistration_sha256="not-a-hash")

    def test_identity_changes_when_any_declaration_changes(self):
        base = make_envelope().identity
        self.assertNotEqual(base, make_envelope(min_samples=2).identity)
        self.assertNotEqual(base, make_envelope(
            warm_up=ev.WarmUp("wall_seconds", 5.0)).identity)
        self.assertNotEqual(base, make_envelope(
            window=ev.Window("wall_seconds", 5.0, 56.0)).identity)

    def test_round_trips_through_dict(self):
        original = make_envelope(note="round trip")
        self.assertEqual(ev.Envelope.from_dict(original.to_dict()).identity,
                         original.identity)

    def test_from_dict_names_what_is_missing(self):
        incomplete = make_envelope().to_dict()
        del incomplete["warm_up"]
        with self.assertRaises(ev.EvidenceError) as caught:
            ev.Envelope.from_dict(incomplete)
        self.assertIn("warm_up", str(caught.exception))


class Selection(unittest.TestCase):
    def test_warm_up_and_window_are_applied_and_counted(self):
        subject = make_envelope(window=ev.Window("wall_seconds", 0.0, 10.0),
                                warm_up=ev.WarmUp("wall_seconds", 5.0))
        samples = [(float(t), float(t)) for t in range(0, 15)]

        selected = subject.select(samples)

        self.assertEqual(selected.values, tuple(float(t) for t in range(5, 10)))
        self.assertEqual(selected.total, 15)
        self.assertEqual(selected.dropped_warm_up, 5)
        self.assertEqual(selected.dropped_out_of_window, 5)
        self.assertEqual(selected.mode, ev.SELECTION_APPLIED)

    def test_warm_up_in_samples_drops_leading_samples(self):
        subject = make_envelope(window=ev.Window("ticks", 0.0, 100.0),
                                warm_up=ev.WarmUp("samples", 3))
        samples = [(float(i), float(i * 10)) for i in range(6)]

        selected = subject.select(samples)

        self.assertEqual(selected.values, (30.0, 40.0, 50.0))
        self.assertEqual(selected.dropped_warm_up, 3)

    def test_mixed_units_are_rejected_rather_than_coerced(self):
        subject = make_envelope(window=ev.Window("ticks", 0.0, 100.0),
                                warm_up=ev.WarmUp("wall_seconds", 5.0))
        with self.assertRaises(ev.EvidenceError) as caught:
            subject.select([(1.0, 1.0)])
        self.assertIn("same unit", str(caught.exception))

    def test_preselected_requires_a_justification(self):
        with self.assertRaises(ev.EvidenceError):
            ev.Selection.preselected([1.0, 2.0], "")

    def test_preselected_records_that_selection_happened_elsewhere(self):
        selected = ev.Selection.preselected([1.0], "upstream analyzer applied the window")
        self.assertEqual(selected.mode, ev.SELECTION_PRESELECTED)
        self.assertIn("upstream", selected.justification)


class Reduction(unittest.TestCase):
    def test_a_bare_list_cannot_become_a_reported_percentile(self):
        subject = make_envelope()
        with self.assertRaises(ev.EvidenceError) as caught:
            subject.reduce([1.0, 2.0, 3.0], "latency", "ms", 0.95)  # type: ignore[arg-type]
        self.assertIn("Selection", str(caught.exception))

    def test_too_few_samples_is_an_error_not_a_smaller_number(self):
        subject = make_envelope(min_samples=10)
        selected = ev.Selection.preselected([1.0, 2.0], "fixture")
        with self.assertRaises(ev.EvidenceError) as caught:
            subject.reduce(selected, "latency", "ms", 0.95)
        self.assertIn("declared as the minimum", str(caught.exception))

    def test_the_number_carries_its_provenance(self):
        subject = make_envelope()
        selected = subject.select([(float(t), float(t)) for t in range(5, 55)])

        result = subject.reduce(selected, "hit_confirm_latency", "ms", 0.95)

        self.assertEqual(result.statistic, "p95")
        self.assertEqual(result.samples, 50)
        self.assertEqual(result.method, ev.PERCENTILE_NEAREST_RANK)
        self.assertEqual(result.envelope_id, subject.identity)
        self.assertEqual(result.unit, "ms")
        self.assertEqual(result.selection.mode, ev.SELECTION_APPLIED)
        self.assertIn("selection", result.to_dict())

    def test_a_client_render_percentile_is_refused_on_a_co_tenanted_host(self):
        subject = make_envelope(hardware=hardware(co_tenanted=True))
        selected = ev.Selection.preselected([1.0, 2.0], "fixture")
        with self.assertRaises(ev.EvidenceError):
            subject.reduce(selected, "client_render_ms", "ms", 0.95,
                           metric_kind="client_render")

    def test_percentile_labels_are_readable(self):
        subject = make_envelope()
        selected = ev.Selection.preselected([1.0, 2.0, 3.0, 4.0], "fixture")
        self.assertEqual(subject.reduce(selected, "m", "ms", 0.99).statistic, "p99")
        self.assertEqual(subject.reduce(selected, "m", "ms", 0.5).statistic, "p50")
        self.assertEqual(subject.reduce(selected, "m", "ms", 0.999).statistic, "p99.9")


class Cells(unittest.TestCase):
    def test_a_measured_cell_needs_a_value_a_unit_and_a_source(self):
        with self.assertRaises(ev.EvidenceError):
            ev.Cell(metric="m", state=ev.CELL_MEASURED, value=1.0, unit="ms", source="")
        with self.assertRaises(ev.EvidenceError):
            ev.Cell(metric="m", state=ev.CELL_MEASURED, value=None, unit="ms", source="s")

    def test_an_unmeasured_cell_cannot_smuggle_a_value(self):
        with self.assertRaises(ev.EvidenceError) as caught:
            ev.Cell(metric="m", state=ev.CELL_NOT_MEASURED, value=0.0, reason="none yet")
        self.assertIn("must not carry a value", str(caught.exception))

    def test_an_unmeasured_cell_must_say_why(self):
        with self.assertRaises(ev.EvidenceError):
            ev.Cell.not_measured("m", "")

    def test_unmeasured_cells_render_as_words_never_as_a_blank(self):
        self.assertEqual(ev.Cell.not_measured("m", "no capture").render(), "not measured")
        self.assertEqual(ev.Cell.unable("m", "co-tenanted").render(), "unable")
        self.assertEqual(ev.Cell.measured("m", 1.23456, "ms", "trace").render(), "1.235 ms")

    def test_the_cell_type_offers_no_arithmetic(self):
        # E9: "No cell is ever computed by arithmetic from another cell." The cheapest
        # way to hold that line is to give the type no way to do it.
        for operator in ("__add__", "__sub__", "__mul__", "__truediv__"):
            with self.subTest(operator=operator):
                self.assertFalse(hasattr(ev.Cell, operator))


if __name__ == "__main__":
    unittest.main()
