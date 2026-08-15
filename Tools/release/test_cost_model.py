#!/usr/bin/env python3

from __future__ import annotations

import json
import math
import tempfile
import unittest
from pathlib import Path

import cost_model as cm


def scale(**overrides):
    record = {
        "schema": 1,
        "run": "scale-64-r1",
        "players": 64,
        "native_evidence": True,
        "cells": {
            "server_frame_ms_p99": {
                "value": 9.5, "unit": "ms", "source": "run/server.ndjson"},
            "server_egress_bytes_per_s": {
                "value": 6_400_000, "unit": "B/s", "source": "run/wire.json"},
        },
    }
    record.update(overrides)
    return record


def provider(**overrides):
    record = {
        "schema": 1,
        "provider": "fixture-cloud",
        "region": "fixture-east",
        "currency": "USD",
        "pricing_as_of": "2026-08-14",
        "source": "fixture-price-sheet",
        "authoritative": True,
        "compute_per_instance_hour": 1.25,
        "egress_per_gib": 0.09,
        "certified_players_per_instance": 64,
        "target_average_players_per_instance": 48,
        "join_churn_headroom_fraction": 0.25,
    }
    record.update(overrides)
    return record


class CostArithmeticTests(unittest.TestCase):
    def test_model_uses_measured_egress_and_explicit_occupancy(self):
        built = cm.build(
            cm.MeasuredScale("r", 64, 9.5, 6_400_000, "frame", "wire", True),
            cm.ProviderCosts("p", "r", "USD", "today", "sheet", True,
                             1.25, 0.09, 64, 48, 0.25),
            100,
        )
        self.assertEqual(built["target"]["instances"], 3)
        self.assertEqual(
            built["model"]["measured_egress_bytes_per_player_second"], 100_000)
        expected_gib = 100_000 * 100 * 3600 / cm.BYTES_PER_GIB
        self.assertTrue(math.isclose(
            built["model"]["fleet_egress_gib_per_hour"], expected_gib))
        self.assertTrue(math.isclose(
            built["model"]["compute_cost_per_hour"], 3.75))

    def test_output_never_claims_the_external_gate(self):
        built = cm.build(
            cm.MeasuredScale("r", 64, 9.5, 1, "frame", "wire", True),
            cm.ProviderCosts("p", "r", "USD", "today", "sheet", True,
                             1, 0, 64, 64, 0),
            64,
        )
        self.assertEqual(built["kind"], "cost-model-not-release-evidence")
        self.assertFalse(built["release_gate_satisfied"])
        self.assertTrue(built["evidence_ready_inputs"])

    def test_fixture_or_illustrative_input_is_labelled(self):
        built = cm.build(
            cm.MeasuredScale("r", 8, 9.5, 1, "frame", "wire", False),
            cm.ProviderCosts("p", "r", "USD", "today", "sheet", False,
                             1, 0, 8, 8, 0),
            8,
        )
        self.assertFalse(built["evidence_ready_inputs"])
        self.assertEqual(len(built["limitations"]), 5)

    def test_measured_run_cannot_exceed_certified_capacity(self):
        with self.assertRaisesRegex(cm.CostModelError, "exceeds"):
            cm.build(
                cm.MeasuredScale("r", 64, 9.5, 1, "frame", "wire", True),
                cm.ProviderCosts("p", "r", "USD", "today", "sheet", True,
                                 1, 0, 32, 32, 0),
                64,
            )


class InputContractTests(unittest.TestCase):
    def write(self, root: Path, name: str, record) -> Path:
        path = root / name
        path.write_text(json.dumps(record), encoding="utf-8")
        return path

    def test_complete_contract_loads(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            loaded_scale = cm.load_scale(self.write(root, "scale.json", scale()))
            loaded_provider = cm.load_provider(self.write(root, "provider.json", provider()))
        self.assertEqual(loaded_scale.players, 64)
        self.assertEqual(loaded_provider.certified_players_per_instance, 64)

    def test_missing_measurement_is_unable_not_zero(self):
        record = scale()
        del record["cells"]["server_egress_bytes_per_s"]
        with tempfile.TemporaryDirectory() as tmp:
            path = self.write(Path(tmp), "scale.json", record)
            with self.assertRaisesRegex(cm.CostModelError, "missing measured"):
                cm.load_scale(path)

    def test_wrong_units_are_rejected(self):
        record = scale()
        record["cells"]["server_egress_bytes_per_s"]["unit"] = "KiB/s"
        with tempfile.TemporaryDirectory() as tmp:
            path = self.write(Path(tmp), "scale.json", record)
            with self.assertRaisesRegex(cm.CostModelError, "unit"):
                cm.load_scale(path)

    def test_unknown_fields_are_rejected(self):
        record = provider(surprise=True)
        with tempfile.TemporaryDirectory() as tmp:
            path = self.write(Path(tmp), "provider.json", record)
            with self.assertRaisesRegex(cm.CostModelError, "unknown"):
                cm.load_provider(path)

    def test_target_occupancy_cannot_exceed_certified_capacity(self):
        record = provider(target_average_players_per_instance=65)
        with tempfile.TemporaryDirectory() as tmp:
            path = self.write(Path(tmp), "provider.json", record)
            with self.assertRaisesRegex(cm.CostModelError, "exceeds"):
                cm.load_provider(path)

    def test_authority_labels_are_boolean_not_truthy(self):
        record = provider(authoritative="yes")
        with tempfile.TemporaryDirectory() as tmp:
            path = self.write(Path(tmp), "provider.json", record)
            with self.assertRaisesRegex(cm.CostModelError, "boolean"):
                cm.load_provider(path)


if __name__ == "__main__":
    unittest.main()
