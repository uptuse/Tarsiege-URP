#!/usr/bin/env python3

import importlib.util
import math
import unittest
from pathlib import Path


MODULE_PATH = Path(__file__).with_name("analyze-b1.py")
SPEC = importlib.util.spec_from_file_location("analyze_b1", MODULE_PATH)
analyzer = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(analyzer)


def event(name, **fields):
    return {"ev": name, **fields}


class AnalyzeB1Tests(unittest.TestCase):
    def test_course_samples_align_by_scenario_time_not_ordinal(self):
        samples = [
            event("b1_authoritative_sample", scenario_elapsed=5.0, x=0.0, z=0.0),
            event("b1_authoritative_sample", scenario_elapsed=5.0 + 2 / 60, x=2.0, z=0.0),
        ]

        indexed = analyzer.course_sample_map(samples)

        self.assertEqual(set(indexed), {0, 2})

    def test_course_progress_is_bounded_forward_displacement_not_path_length(self):
        yaw = math.radians(analyzer.COURSE_YAW_DEGREES)
        forward = (math.sin(yaw), math.cos(yaw))
        reference = {0: (0.0, 0.0), 1: (forward[0] * 450, forward[1] * 450)}
        samples = [
            event("b1_authoritative_sample", scenario_elapsed=5.0, x=0.0, z=0.0,
                  server_time=5.0, speed=0.0, y=0.0),
            event("b1_authoritative_sample", scenario_elapsed=5.0 + 1 / 60,
                  x=forward[0] * 495, z=forward[1] * 495,
                  server_time=5.0 + 1 / 60, speed=1000.0, y=0.0),
        ]

        metrics = analyzer.course_metrics(samples, reference)

        self.assertEqual(metrics["course_completion_ratio"], 1.0)
        self.assertIsNotNone(metrics["checkpoint_times_s"]["450"])

    def test_course_completion_fails_closed_when_final_checkpoint_is_not_crossed(self):
        yaw = math.radians(analyzer.COURSE_YAW_DEGREES)
        forward = (math.sin(yaw), math.cos(yaw))
        samples = [
            event("b1_authoritative_sample", scenario_elapsed=5.0, x=0.0, z=0.0,
                  server_time=5.0, speed=0.0, y=0.0),
            event("b1_authoritative_sample", scenario_elapsed=6.0,
                  x=forward[0] * 400, z=forward[1] * 400,
                  server_time=6.0, speed=1000.0, y=0.0),
        ]

        metrics = analyzer.course_metrics(samples, None)

        self.assertLess(metrics["course_completion_ratio"], 1.0)
        self.assertIsNone(metrics["checkpoint_times_s"]["450"])

    def test_impairment_config_rejects_combined_loss_modes(self):
        start = event("session_start", sim_delay_ms=10, sim_jitter_ms=2,
                      sim_loss_percent=2, sim_loss_interval=5)
        run = {
            "metadata": {"delay_ms": 10, "jitter_ms": 2,
                         "loss_percent": 2, "loss_interval": 5},
            "client1": [start], "client2": [dict(start)],
        }

        self.assertFalse(analyzer.impairment_config_matches(run))

    def test_scenario_integrity_accepts_one_monotonic_setup_per_client(self):
        server = [
            event("b1_server_barrier_released"),
            event("b1_player_collisions_disabled", collider_pairs=4),
        ]
        run = {"server": server}
        for index in (1, 2):
            server.extend(event("b1_server_phase", client_index=index, phase=phase)
                          for phase in (1, 2, 3))
            server.append(event("b1_course_setup", client_index=index))
            server.append(event("b1_combat_setup", client_index=index, spread_degrees=0,
                                aim_override=True))
            server.append(event("b1_shot_fired", client_index=index, seq=10))
            server.append(event("b1_target_hit", client_index=index, seq=10))
            run[f"client{index}"] = [
                event("b1_task_start", task="course"),
                event("b1_task_end", task="course"),
                event("b1_task_start", task="combat"),
                event("b1_task_end", task="combat"),
                event("hit_confirmed", seq=10),
                event("b1_run_complete"),
            ]

        passed, violations = analyzer.scenario_integrity(run)

        self.assertTrue(passed, violations)

    def test_scenario_integrity_rejects_phase_regression_and_duplicate_setup(self):
        server = [
            event("b1_server_barrier_released"),
            event("b1_player_collisions_disabled", collider_pairs=4),
        ]
        run = {"server": server}
        for index in (1, 2):
            phases = (1, 0, 1, 2, 3) if index == 1 else (1, 2, 3)
            server.extend(event("b1_server_phase", client_index=index, phase=phase)
                          for phase in phases)
            server.append(event("b1_course_setup", client_index=index))
            if index == 1:
                server.append(event("b1_course_setup", client_index=index))
            server.append(event("b1_combat_setup", client_index=index, spread_degrees=0,
                                aim_override=True))
            run[f"client{index}"] = [
                event("b1_task_start", task="course"), event("b1_task_end", task="course"),
                event("b1_task_start", task="combat"), event("b1_task_end", task="combat"),
                event("b1_run_complete"),
            ]

        passed, violations = analyzer.scenario_integrity(run)

        self.assertFalse(passed)
        self.assertIn("client_1_phase_order", violations)
        self.assertIn("client_1_course_setup_count", violations)


if __name__ == "__main__":
    unittest.main()
