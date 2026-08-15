from __future__ import annotations

import unittest
from unittest import mock

import quiet_capture
from contract import ContractError


class FakeLedger:
    def __init__(self, *, duration=600.0, unknown=0, findings=None):
        self.duration = duration
        self.unknown = unknown
        self.findings = [] if findings is None else findings

    def as_dict(self):
        return {
            "findings": self.findings, "packets": 1200,
            "rates": {"duration_seconds": self.duration},
            "directions": {"ingress": 120000, "egress": 480000,
                           "unknown": self.unknown},
            "reconciliation": {"balanced": True, "attributed_bytes": 400000,
                               "unattributed_bytes": 10000,
                               "accounted_bytes": 610000, "file_bytes": 610000},
        }


class QuietCaptureTests(unittest.TestCase):
    PROVENANCE = {
        "synthetic": False,
        "collector": {
            "tool": "tcpdump", "interface": "any", "bpf": "udp port 9000",
            "capture_point": "dedicated-server-host",
        },
    }

    def test_reports_exact_directional_bytes_per_second(self):
        with mock.patch.object(quiet_capture.attribute, "verdict",
                               return_value=(True, "native")):
            result = quiet_capture.measure_ledger(
                FakeLedger(), self.PROVENANCE, 600, server_port=9000)
        self.assertEqual(1000.0, result["bytes_per_s"])
        self.assertEqual(610000, result["accounted_bytes"])

    def test_refuses_short_or_unknown_direction_capture(self):
        with mock.patch.object(quiet_capture.attribute, "verdict",
                               return_value=(True, "native")):
            with self.assertRaisesRegex(ContractError, "interval"):
                quiet_capture.measure_ledger(
                    FakeLedger(duration=599.9), self.PROVENANCE, 600,
                    server_port=9000)
            with self.assertRaisesRegex(ContractError, "unknown direction"):
                quiet_capture.measure_ledger(
                    FakeLedger(unknown=1), self.PROVENANCE, 600,
                    server_port=9000)

    def test_refuses_missing_or_mismatched_tcpdump_contract(self):
        with mock.patch.object(quiet_capture.attribute, "verdict",
                               return_value=(True, "native")):
            with self.assertRaisesRegex(ContractError, "collector"):
                quiet_capture.measure_ledger(
                    FakeLedger(), {"synthetic": False}, 600, server_port=9000)
            wrong = dict(self.PROVENANCE)
            wrong["collector"] = dict(self.PROVENANCE["collector"],
                                      bpf="udp port 9001")
            with self.assertRaisesRegex(ContractError, "collector.bpf"):
                quiet_capture.measure_ledger(
                    FakeLedger(), wrong, 600, server_port=9000)

    def test_refuses_synthetic_or_unproven_capture(self):
        with mock.patch.object(quiet_capture.attribute, "verdict",
                               return_value=(False, "synthetic capture")):
            with self.assertRaisesRegex(ContractError, "synthetic"):
                quiet_capture.measure_ledger(
                    FakeLedger(), {"synthetic": True}, 600, server_port=9000)


if __name__ == "__main__":
    unittest.main()
