from __future__ import annotations

import json
import math
import os
import tempfile
import unittest
from pathlib import Path

from observability.core import (MAX_BATCH_BYTES, Envelope, Event, ObservabilityError,
                                ObservabilityStore, RetentionPolicy, event_to_ndjson,
                                parse_event)


def raw_event(*, process: str = "server-1", sequence: int = 1,
              observed: int = 1_000, correlation: str = "shot-7",
              metric: bool = True, coordinate: float = 1.0,
              value: float = 10.0, unit: str = "ms") -> dict:
    event = {
        "schema": 1,
        "observed_at_ms": observed,
        "process_id": process,
        "match_id": "match-1",
        "event_type": "net.correction",
        "correlation_id": correlation,
        "sequence": sequence,
        "status": "observed",
        "labels": {"component": "motor"},
    }
    if metric:
        event["metric"] = {
            "name": "correction.latency",
            "value": value,
            "unit": unit,
            "coordinate": coordinate,
            "coordinate_unit": "wall_seconds",
            "kind": "generic",
        }
    return event


def raw_gap(*, sequence: int = 90, start: float = 2.0, end: float = 3.0,
            unit: str = "wall_seconds", reason: str = "batch-shed") -> dict:
    return {
        "schema": 1,
        "observed_at_ms": 2_000,
        "process_id": "server-1",
        "match_id": "match-1",
        "event_type": "telemetry.gap",
        "correlation_id": "telemetry-stream",
        "sequence": sequence,
        "status": "gap",
        "labels": {"subsystem": "telemetry"},
        "gap": {
            "reason": reason,
            "start_coordinate": start,
            "end_coordinate": end,
            "coordinate_unit": unit,
            "dropped_events": None,
        },
    }


def envelope(*, start: float = 0.0, end: float = 10.0,
             min_samples: int = 1) -> Envelope:
    return Envelope.from_dict({
        "method": "nearest-rank",
        "window": {"unit": "wall_seconds", "start": start, "end": end},
        "warm_up": {"unit": "wall_seconds", "amount": 0},
        "outliers": {"rule": "none"},
        "hardware": {
            "cpu": "test cpu", "gpu": "test gpu", "memory": "16 GiB",
            "os": "test os", "driver": "test driver", "power_mode": "fixed",
            "build_type": "release", "scene": "arena", "quality_settings": "test",
            "host_id": "host-1", "co_tenanted": False,
        },
        "min_samples": min_samples, "source": "synthetic unit test",
        "preregistration_sha256": "ab" * 32,
    })


class EventValidationTests(unittest.TestCase):
    def test_observed_metric_round_trip(self) -> None:
        event = parse_event(raw_event())
        self.assertIsInstance(event, Event)
        self.assertEqual(raw_event(), event.to_dict())

    def test_unknown_and_missing_fields_refused(self) -> None:
        unknown = raw_event()
        unknown["surprise"] = True
        with self.assertRaisesRegex(ObservabilityError, "unknown"):
            parse_event(unknown)
        missing = raw_event()
        del missing["process_id"]
        with self.assertRaisesRegex(ObservabilityError, "missing"):
            parse_event(missing)

    def test_bool_numeric_fields_refused(self) -> None:
        for field in ("observed_at_ms", "sequence"):
            raw = raw_event()
            raw[field] = True
            with self.subTest(field=field), self.assertRaises(ObservabilityError):
                parse_event(raw)
        raw = raw_event()
        raw["metric"]["value"] = False
        with self.assertRaises(ObservabilityError):
            parse_event(raw)

    def test_nonfinite_metric_refused(self) -> None:
        for value in (math.nan, math.inf, -math.inf):
            raw = raw_event()
            raw["metric"]["value"] = value
            with self.subTest(value=value), self.assertRaises(ObservabilityError):
                parse_event(raw)

    def test_gap_is_labelled_and_bounded(self) -> None:
        gap = parse_event(raw_gap()).gap
        self.assertIsNotNone(gap)
        self.assertEqual("batch-shed", gap.reason)
        self.assertIsNone(gap.dropped_events)

    def test_gap_requires_gap_type_and_payload(self) -> None:
        wrong = raw_gap()
        wrong["event_type"] = "net.correction"
        with self.assertRaises(ObservabilityError):
            parse_event(wrong)
        missing = raw_gap()
        del missing["gap"]
        with self.assertRaises(ObservabilityError):
            parse_event(missing)

    def test_gap_may_not_smuggle_metric(self) -> None:
        raw = raw_gap()
        raw["metric"] = raw_event()["metric"]
        with self.assertRaises(ObservabilityError):
            parse_event(raw)

    def test_gap_range_and_reason_are_strict(self) -> None:
        reversed_gap = raw_gap(start=3, end=2)
        with self.assertRaises(ObservabilityError):
            parse_event(reversed_gap)
        unknown = raw_gap(reason="maybe")
        with self.assertRaises(ObservabilityError):
            parse_event(unknown)

    def test_label_count_and_identifiers_bounded(self) -> None:
        raw = raw_event()
        raw["labels"] = {f"key{i}": "v" for i in range(17)}
        with self.assertRaises(ObservabilityError):
            parse_event(raw)
        raw = raw_event()
        raw["process_id"] = "../escape"
        with self.assertRaises(ObservabilityError):
            parse_event(raw)


class IngestTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory()
        self.now = 10_000
        self.store = ObservabilityStore(
            Path(self.temporary.name) / "store",
            retention=RetentionPolicy(100_000, 100, 1024 * 1024),
            clock=lambda: self.now)

    def tearDown(self) -> None:
        self.temporary.cleanup()

    def ingest(self, *raws: dict):
        return self.store.ingest_ndjson(
            "".join(json.dumps(raw, separators=(",", ":")) + "\n" for raw in raws))

    def test_ingest_and_idempotent_duplicate(self) -> None:
        result = self.ingest(raw_event())
        self.assertEqual((1, 0, 1), (result.accepted, result.duplicates, result.stored))
        duplicate = self.ingest(raw_event())
        self.assertEqual((0, 1, 1),
                         (duplicate.accepted, duplicate.duplicates, duplicate.stored))

    def test_sequence_collision_rolls_back_batch(self) -> None:
        self.ingest(raw_event())
        changed = raw_event(value=99)
        fresh = raw_event(process="client-1", sequence=2)
        with self.assertRaisesRegex(ObservabilityError, "sequence collision"):
            self.ingest(fresh, changed)
        self.assertEqual([], self.store.correlate("match-1", "unused"))
        self.assertEqual(1, len(self.store.correlate("match-1", "shot-7")))

    def test_duplicate_json_field_refused(self) -> None:
        line = json.dumps(raw_event())
        line = line.replace('"schema": 1', '"schema": 1, "schema": 1', 1)
        with self.assertRaisesRegex(ObservabilityError, "duplicate"):
            self.store.ingest_ndjson(line)

    def test_invalid_utf8_blank_and_oversized_batches_refused(self) -> None:
        for data in (b"\xff", "\n", b"x" * (MAX_BATCH_BYTES + 1)):
            with self.subTest(size=len(data)), self.assertRaises(ObservabilityError):
                self.store.ingest_ndjson(data)

    def test_future_record_refused_with_injected_clock(self) -> None:
        raw = raw_event(observed=self.now + 5 * 60 * 1000 + 1)
        with self.assertRaisesRegex(ObservabilityError, "future"):
            self.ingest(raw)

    def test_correlation_orders_across_processes(self) -> None:
        a = raw_event(process="server-1", sequence=4, observed=3000)
        b = raw_event(process="client-1", sequence=2, observed=1000)
        c = raw_event(process="server-1", sequence=3, observed=2000)
        self.ingest(a, b, c)
        result = self.store.correlate("match-1", "shot-7")
        self.assertEqual([1000, 2000, 3000], [item["observed_at_ms"] for item in result])

    def test_correlation_limit_bounded(self) -> None:
        with self.assertRaises(ObservabilityError):
            self.store.correlate("match-1", "shot-7", limit=1001)

    def test_age_retention_uses_injected_clock(self) -> None:
        store = ObservabilityStore(
            Path(self.temporary.name) / "age",
            retention=RetentionPolicy(100, 100, 1024 * 1024),
            clock=lambda: self.now)
        event = raw_event(observed=self.now - 101)
        result = store.ingest_ndjson(json.dumps(event))
        self.assertEqual((1, 1, 0), (result.accepted, result.purged, result.stored))

    def test_count_retention_evicts_oldest(self) -> None:
        store = ObservabilityStore(
            Path(self.temporary.name) / "count",
            retention=RetentionPolicy(100_000, 2, 1024 * 1024),
            clock=lambda: self.now)
        raws = [raw_event(process="p", sequence=i, observed=i, correlation="c")
                for i in range(1, 4)]
        result = store.ingest_ndjson("\n".join(json.dumps(raw) for raw in raws))
        self.assertEqual((1, 2), (result.purged, result.stored))
        self.assertEqual([2, 3], [item["sequence"] for item in store.correlate("match-1", "c")])

    def test_retention_policy_types_are_not_coerced(self) -> None:
        for args in ((True, 1, 65536), (1, False, 65536), (1, 1, True)):
            with self.subTest(args=args), self.assertRaises(ObservabilityError):
                RetentionPolicy(*args)

    def test_store_root_symlink_refused(self) -> None:
        if not hasattr(os, "symlink"):
            self.skipTest("symlink unavailable")
        target = Path(self.temporary.name) / "target"
        target.mkdir()
        link = Path(self.temporary.name) / "link"
        link.symlink_to(target, target_is_directory=True)
        with self.assertRaisesRegex(ObservabilityError, "symlink"):
            ObservabilityStore(link, retention=RetentionPolicy(1, 1, 65536),
                               clock=lambda: 1)


class RollupTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory()
        self.store = ObservabilityStore(
            Path(self.temporary.name) / "store",
            retention=RetentionPolicy(1_000_000, 100, 1024 * 1024),
            clock=lambda: 20_000)

    def tearDown(self) -> None:
        self.temporary.cleanup()

    def ingest(self, *raws: dict) -> None:
        self.store.ingest_ndjson("\n".join(json.dumps(raw) for raw in raws))

    def test_no_envelope_is_not_measured(self) -> None:
        self.ingest(raw_event())
        result = self.store.rollup_metric("match-1", "correction.latency", None)
        self.assertEqual("not-measured", result["status"])

    def test_envelope_backed_percentile(self) -> None:
        raws = [raw_event(process=f"p{i}", sequence=i, coordinate=i, value=i * 10)
                for i in range(1, 5)]
        self.ingest(*raws)
        result = self.store.rollup_metric(
            "match-1", "correction.latency", envelope(), fraction=0.75)
        self.assertEqual("measured", result["status"])
        self.assertEqual(30.0, result["reduction"]["value"])
        self.assertEqual("p75", result["reduction"]["statistic"])
        self.assertIn("envelope_id", result["reduction"])

    def test_intersecting_labelled_gap_makes_rollup_unable(self) -> None:
        self.ingest(raw_event(), raw_gap(start=0.5, end=1.5))
        result = self.store.rollup_metric("match-1", "correction.latency", envelope())
        self.assertEqual("unable", result["status"])
        self.assertEqual("batch-shed", result["gaps"][0]["reason"])

    def test_gap_outside_window_does_not_contaminate(self) -> None:
        self.ingest(raw_event(coordinate=1), raw_gap(start=20, end=21))
        result = self.store.rollup_metric("match-1", "correction.latency", envelope())
        self.assertEqual("measured", result["status"])
        self.assertEqual("batch-shed", result["gaps"][0]["reason"])

    def test_unreconciled_gap_unit_makes_rollup_unable(self) -> None:
        self.ingest(raw_event(), raw_gap(unit="ticks"))
        result = self.store.rollup_metric("match-1", "correction.latency", envelope())
        self.assertEqual("unable", result["status"])
        self.assertIn("cannot be reconciled", result["reason"])

    def test_mixed_metric_units_make_rollup_unable(self) -> None:
        self.ingest(raw_event(process="a", sequence=1, unit="ms"),
                    raw_event(process="b", sequence=2, unit="ticks"))
        result = self.store.rollup_metric("match-1", "correction.latency", envelope())
        self.assertEqual("unable", result["status"])

    def test_minimum_samples_is_enforced_by_shared_envelope(self) -> None:
        self.ingest(raw_event())
        result = self.store.rollup_metric(
            "match-1", "correction.latency", envelope(min_samples=2))
        self.assertEqual("unable", result["status"])
        self.assertIn("2 declared", result["reason"])

    def test_event_to_ndjson_is_canonical(self) -> None:
        event = parse_event(raw_event())
        encoded = event_to_ndjson([event])
        self.assertTrue(encoded.endswith("\n"))
        self.assertEqual(event.to_dict(), json.loads(encoded))


if __name__ == "__main__":
    unittest.main()
