from __future__ import annotations

import tempfile
import unittest
from pathlib import Path

from contract import (ContractError, SCALE_COUNTS, load_topologies,
                      validate_load_profile_echo, validate_matrix_coverage)


HERE = Path(__file__).resolve().parent


class TopologyTests(unittest.TestCase):
    def test_checked_in_matrix_has_all_counts_and_latency_cells(self):
        rows = load_topologies(HERE / "topology.tsv")
        validate_matrix_coverage(rows)
        self.assertEqual(sorted({row.client_count for row in rows if row.mode == "scale"}),
                         list(SCALE_COUNTS))
        self.assertTrue(any(row.mode == "soak" and row.force_wrap for row in rows))
        quiet = [row for row in rows if row.mode == "capture"]
        self.assertEqual([(row.condition, row.client_count) for row in quiet],
                         [("quiet-c01", 1)])
        traversal = [row for row in rows if row.mode == "traversal"]
        self.assertEqual(
            [(row.condition, row.client_count, row.repetitions,
              row.duration_seconds) for row in traversal],
            [("traversal-c64", 64, 3, 600)])

    def test_host_expansion_is_explicit_and_render_is_refused_when_cotenanted(self):
        row = next(row for row in load_topologies(HERE / "topology.tsv")
                   if row.condition == "rtt-50-c08")
        self.assertEqual(row.client_hosts, ("local",) * 8)
        self.assertTrue(row.co_tenanted)
        self.assertFalse(row.render_eligible)

    def test_bad_header_and_short_gate_rows_fail_closed(self):
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary) / "topology.tsv"
            path.write_text("wrong\theader\n", encoding="utf-8")
            with self.assertRaises(ContractError):
                load_topologies(path)
            header = "\t".join((
                "mode", "condition", "client_count", "server_host", "client_hosts",
                "one_way_delay_ms", "jitter_ms", "loss_percent", "loss_interval",
                "repetitions", "duration_seconds", "force_wrap", "render_eligible"))
            path.write_text(header + "\nscale\tx\t8\th\th*8\t25\t0\t0\t0\t2\t599\tfalse\tfalse\n",
                            encoding="utf-8")
            with self.assertRaises(ContractError):
                load_topologies(path)

    def test_missing_matrix_cell_is_named(self):
        rows = load_topologies(HERE / "topology.tsv")
        rows = [row for row in rows if row.condition != "rtt-100-c64"]
        with self.assertRaises(ContractError) as caught:
            validate_matrix_coverage(rows)
        self.assertIn("64@100ms", str(caught.exception))

    def test_traversal_requires_one_matching_target_profile_echo(self):
        validate_load_profile_echo(
            [{"ev": "load_profile_active", "profile": "traversal-v1",
              "condition": "traversal-c64"}],
            profile="traversal-v1", condition="traversal-c64")
        with self.assertRaisesRegex(ContractError, "exactly one"):
            validate_load_profile_echo(
                [], profile="traversal-v1", condition="traversal-c64")
        with self.assertRaisesRegex(ContractError, "does not match"):
            validate_load_profile_echo(
                [{"ev": "load_profile_active", "profile": "scale-v1",
                  "condition": "traversal-c64"}],
                profile="traversal-v1", condition="traversal-c64")


if __name__ == "__main__":
    unittest.main()
