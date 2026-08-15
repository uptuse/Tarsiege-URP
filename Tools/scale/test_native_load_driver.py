from __future__ import annotations

import argparse
import tempfile
import unittest
from pathlib import Path

import native_load_driver as driver


class NativeLoadDriverTests(unittest.TestCase):
    def args(self, root: Path) -> argparse.Namespace:
        return argparse.Namespace(
            server=root / "server", client=root / "client", port=9000,
            seconds=600, delay_ms=25, jitter_ms=0, loss_percent=0,
            loss_interval=0, condition="rtt-50-c08",
            load_profile="scale-v1",
            prereg_sha256="11" * 32, topology_sha256="22" * 32,
        )

    def test_client_uses_production_role_and_e4_profile(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            command = driver.client_command(
                self.args(root), 7, root / "client.ndjson", root / "client.log")
            self.assertIn("-role=client", command)
            self.assertIn("-loadProfile=scale-v1", command)
            self.assertIn("-loadClientIndex=7", command)
            self.assertIn("-loadCondition=rtt-50-c08", command)
            self.assertFalse(any("b1Scenario" in item for item in command))

    def test_quiet_profile_is_an_explicit_distinct_selector(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            args = self.args(root)
            args.load_profile = "quiet-v1"
            args.condition = "quiet-c01"
            command = driver.client_command(
                args, 1, root / "client.ndjson", root / "client.log")
            self.assertIn("-loadProfile=quiet-v1", command)
            self.assertNotIn("-loadProfile=scale-v1", command)

    def test_traversal_profile_is_an_explicit_distinct_selector(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            args = self.args(root)
            args.load_profile = "traversal-v1"
            args.condition = "traversal-c64"
            command = driver.client_command(
                args, 64, root / "client.ndjson", root / "client.log")
            self.assertIn("-loadProfile=traversal-v1", command)
            self.assertIn("-loadClientIndex=64", command)
            self.assertIn("-loadCondition=traversal-c64", command)

    def test_profile_condition_pairs_are_closed(self):
        for profile, condition in (
                ("scale-v1", "rtt-100-c64"),
                ("scale-v1", "soak-64-wrap"),
                ("quiet-v1", "quiet-c01"),
                ("traversal-v1", "traversal-c64")):
            driver.validate_profile_condition(profile, condition)
        for profile, condition in (
                ("scale-v1", "quiet-c01"),
                ("quiet-v1", "chaos-server-kill"),
                ("traversal-v1", "rtt-50-c64"),
                ("unknown", "quiet-c01")):
            with self.subTest(profile=profile, condition=condition):
                with self.assertRaises(driver.DriverError):
                    driver.validate_profile_condition(profile, condition)

    def test_seed_is_repeatable_and_separates_clients(self):
        first = driver.deterministic_seed("c", "11" * 32, "22" * 32, 1)
        again = driver.deterministic_seed("c", "11" * 32, "22" * 32, 1)
        second = driver.deterministic_seed("c", "11" * 32, "22" * 32, 2)
        self.assertEqual(first, again)
        self.assertNotEqual(first, second)
        self.assertGreaterEqual(first, 0)
        self.assertLessEqual(first, (1 << 64) - 1)

    def test_remote_host_is_a_hard_refusal(self):
        with self.assertRaises(driver.DriverError):
            driver.validate_local_hosts("local", ("scale-worker-2",))

    def test_wrap_detection_requires_observed_events(self):
        self.assertEqual(driver.wrap_observations([
            {"ev": "tick", "tick_wrap_count": 1},
            {"ev": "sequence_wrap"},
        ]), (True, True))
        self.assertEqual(driver.wrap_observations([{"ev": "tick"}]), (False, False))

    def test_console_scanner_fails_closed_on_exception(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            clean = root / "clean.log"
            bad = root / "bad.log"
            clean.write_text("Player started\nPlayer stopped\n", encoding="utf-8")
            bad.write_text("InvalidOperationException: boom\n", encoding="utf-8")
            self.assertTrue(driver.console_counts([clean])["clean"])
            counts = driver.console_counts([bad])
            self.assertFalse(counts["clean"])
            self.assertEqual(counts["unexpected_exceptions"], 1)

    def test_console_scanner_refuses_unregistered_warning(self):
        with tempfile.TemporaryDirectory() as temporary:
            log = Path(temporary) / "warning.log"
            log.write_text("[Warning] new native warning\n", encoding="utf-8")
            counts = driver.console_counts([log])
            self.assertFalse(counts["clean"])
            self.assertEqual(counts["warning_baseline_exceeded"], 1)


if __name__ == "__main__":
    unittest.main()
