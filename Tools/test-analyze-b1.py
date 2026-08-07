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
            # `t` is not decoration: `load_trace` requires it on every event, and the hit
            # attribution below is a time-ordered matching. A fixture without it was
            # describing a trace that cannot exist.
            server.append(event("b1_shot_fired", client_index=index, seq=10, t=1.0))
            server.append(event("b1_target_hit", client_index=index, seq=10, t=1.0))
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


class HitAttributionTests(unittest.TestCase):
    """`client_N_hit_without_shot` — the projectile defect and the strength that survives it.

    Every GREEN case here fails against the pre-repair predicate (`hit.seq in {shot.seq}`),
    and every RED case must keep failing after it. Both directions are asserted, because a
    repair that only makes the green cases pass is indistinguishable from deleting the
    check.
    """

    def shot(self, sequence, time):
        return event("b1_shot_fired", client_index=1, seq=sequence, t=time)

    def hit(self, sequence, time):
        return event("b1_target_hit", client_index=1, seq=sequence, t=time)

    # ---------------------------------------------------------------- green (measured)

    def test_hitscan_hit_recorded_just_before_its_own_shot_is_attributed(self):
        """The measured ordering: damage is applied inside `Fire`, the fired-event after it,
        so `b1_target_hit` precedes `b1_shot_fired` by ~0.2 ms at the same sequence."""
        shots = [self.shot(2241, 40.6418)]
        hits = [self.hit(2241, 40.6402)]

        self.assertEqual(analyzer.unexplained_hits(shots, hits), [])

    def test_projectile_impact_twenty_one_ticks_after_its_launch_is_attributed(self):
        """The real orphan, verbatim from d-2-5-b1-matrix/runs/calibration-0-01."""
        shots = [self.shot(1938, 35.7009)]
        hits = [self.hit(1959, 36.0445)]

        self.assertEqual(analyzer.unexplained_hits(shots, hits), [])

    def test_four_projectiles_in_flight_are_matched_in_launch_order(self):
        shots = [self.shot(1938, 35.7009), self.shot(1998, 36.6947),
                 self.shot(2058, 37.6947), self.shot(2118, 38.6947)]
        hits = [self.hit(1959, 36.0445), self.hit(2019, 37.0444),
                self.hit(2079, 38.0444), self.hit(2139, 39.0447)]

        self.assertEqual(analyzer.unexplained_hits(shots, hits), [])

    def test_exact_matches_are_consumed_before_delayed_ones_claim_their_shots(self):
        """The pass ordering is load-bearing: a delayed hit that took the exactly-matching
        shot first would strand the hit that shot explains, and the run would fail."""
        shots = [self.shot(100, 1.0), self.shot(200, 2.0)]
        hits = [self.hit(221, 2.4), self.hit(200, 2.0)]

        self.assertEqual(analyzer.unexplained_hits(shots, hits), [])

    # ------------------------------------------------------------------- planted red

    def test_a_hit_from_a_client_that_never_fired_is_still_unexplained(self):
        self.assertEqual(len(analyzer.unexplained_hits([], [self.hit(10, 1.0)])), 1)

    def test_more_hits_than_shots_leaves_the_surplus_unexplained(self):
        shots = [self.shot(100, 1.0)]
        hits = [self.hit(100, 1.0), self.hit(121, 1.4)]

        self.assertEqual(len(analyzer.unexplained_hits(shots, hits)), 1)

    def test_a_hit_before_any_shot_is_unexplained(self):
        shots = [self.shot(100, 5.0)]
        hits = [self.hit(121, 4.0)]

        self.assertEqual(len(analyzer.unexplained_hits(shots, hits)), 1)

    def test_a_hit_below_every_unconsumed_shot_sequence_is_unexplained(self):
        """The strength the exact-match predicate bought, kept. A run with shots to spare
        does NOT excuse a hit whose sequence precedes all of them."""
        shots = [self.shot(500, 1.0), self.shot(600, 2.0), self.shot(700, 3.0)]
        hits = [self.hit(400, 4.0)]

        self.assertEqual(len(analyzer.unexplained_hits(shots, hits)), 1)

    def test_a_hit_with_a_non_integer_sequence_is_unexplained(self):
        shots = [self.shot(100, 1.0)]
        hits = [event("b1_target_hit", client_index=1, seq="100", t=1.0)]

        self.assertEqual(len(analyzer.unexplained_hits(shots, hits)), 1)

    def test_a_shot_with_no_integer_sequence_explains_nothing(self):
        """A malformed shot must not become a wildcard that absorbs arbitrary hits."""
        shots = [event("b1_shot_fired", client_index=1, seq=None, t=1.0)]
        hits = [self.hit(121, 1.4)]

        self.assertEqual(len(analyzer.unexplained_hits(shots, hits)), 1)

    def test_the_violation_is_still_raised_through_scenario_integrity(self):
        server = [
            event("b1_server_barrier_released", t=0.0),
            event("b1_player_collisions_disabled", collider_pairs=4, t=0.0),
        ]
        run = {"server": server}
        for index in (1, 2):
            server.extend(event("b1_server_phase", client_index=index, phase=phase, t=0.0)
                          for phase in (1, 2, 3))
            server.append(event("b1_course_setup", client_index=index, t=0.0))
            server.append(event("b1_combat_setup", client_index=index, spread_degrees=0,
                                aim_override=True, t=0.0))
            server.append(event("b1_shot_fired", client_index=index, seq=10, t=1.0))
            server.append(event("b1_target_hit", client_index=index, seq=10, t=1.0))
            run[f"client{index}"] = [
                event("b1_task_start", task="course", t=0.0),
                event("b1_task_end", task="course", t=0.0),
                event("b1_task_start", task="combat", t=0.0),
                event("b1_task_end", task="combat", t=0.0),
                event("hit_confirmed", seq=10, t=1.0),
                event("b1_run_complete", t=2.0),
            ]
        # Client 2 alone gains damage nobody fired, three seconds after its only shot.
        server.append(event("b1_target_hit", client_index=2, seq=9, t=4.0))
        run["client2"].append(event("hit_confirmed", seq=9, t=4.0))

        passed, violations = analyzer.scenario_integrity(run)

        self.assertFalse(passed)
        self.assertIn("client_2_hit_without_shot", violations)
        self.assertNotIn("client_1_hit_without_shot", violations)


if __name__ == "__main__":
    unittest.main()
