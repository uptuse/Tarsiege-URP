from __future__ import annotations

import unittest
from unittest import mock

import traversal_capture
from contract import ContractError


class FakeLedger:
    def __init__(self, *, unattributed=0, message_types=None):
        self.message_types = message_types or {
            "Command": {"gross_bytes": 600000, "net_bytes": 540000,
                        "retransmitted_bytes": 60000, "count": 6000},
            "Delta": {"gross_bytes": 300000, "net_bytes": 300000,
                      "retransmitted_bytes": 0, "count": 1200},
        }
        self.unattributed = unattributed

    def as_dict(self):
        attributed = sum(row["gross_bytes"] for row in self.message_types.values())
        return {
            "findings": [], "packets": 12000,
            "rates": {"duration_seconds": 600.0},
            "directions": {"ingress": 500000, "egress": 500000, "unknown": 0},
            "by_message_type": self.message_types,
            "reconciliation": {
                "balanced": True, "attributed_bytes": attributed,
                "unattributed_bytes": self.unattributed, "overhead_bytes": 100000,
                "accounted_bytes": attributed + self.unattributed + 100000,
                "file_bytes": attributed + self.unattributed + 100000,
            },
        }


class TraversalCaptureTests(unittest.TestCase):
    PROVENANCE = {
        "synthetic": False,
        "collector": {
            "tool": "tcpdump", "interface": "any", "bpf": "udp port 9000",
            "capture_point": "dedicated-server-host",
        },
    }

    def measure(self, ledger):
        with mock.patch.object(traversal_capture.attribute, "verdict",
                               return_value=(True, "native")):
            return traversal_capture.measure_ledger(
                ledger, self.PROVENANCE, 600, server_port=9000)

    def test_reports_complete_per_type_rates(self):
        result = self.measure(FakeLedger())
        self.assertEqual(1000.0,
                         result["message_types"]["Command"]["gross_bytes_per_s"])
        self.assertEqual(500.0,
                         result["message_types"]["Delta"]["net_bytes_per_s"])
        self.assertEqual(900000, result["attributed_bytes"])

    def test_refuses_any_unattributed_or_unreconciled_type_bytes(self):
        with self.assertRaisesRegex(ContractError, "zero unattributed"):
            self.measure(FakeLedger(unattributed=1))
        broken = FakeLedger(message_types={
            "Command": {"gross_bytes": 10, "net_bytes": 8,
                        "retransmitted_bytes": 1, "count": 1}})
        with self.assertRaisesRegex(ContractError, "does not reconcile"):
            self.measure(broken)

    def test_summary_requires_three_identical_complete_type_sets(self):
        one = self.measure(FakeLedger())
        summary = traversal_capture.summarize_repetitions([one, one, one])
        self.assertEqual(1000.0, summary["Command"]["gross_bytes_per_s_mean"])
        self.assertEqual(1000.0, summary["Command"]["gross_bytes_per_s_peak"])
        different = self.measure(FakeLedger(message_types={
            "Command": {"gross_bytes": 600000, "net_bytes": 540000,
                        "retransmitted_bytes": 60000, "count": 6000}}))
        with self.assertRaisesRegex(ContractError, "same complete"):
            traversal_capture.summarize_repetitions([one, one, different])


if __name__ == "__main__":
    unittest.main()
