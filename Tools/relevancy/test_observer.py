import json
import tempfile
import unittest
from pathlib import Path

import observer


def sample(tick, *, los=False, carrier=False, spotted=False, expected="hidden"):
    return observer.PathSample(tick, 1, 101, los, True, carrier, spotted,
                               observer.TIERS[expected])


def transition(tick, previous, current, reason):
    return observer.Transition(tick, 1, 101, observer.TIERS[previous],
                               observer.TIERS[current], reason)


class ObserverTests(unittest.TestCase):
    def test_visibility_exposure_and_carrier_floor_pass(self):
        samples = [sample(0), sample(1, los=True, expected="full"),
                   sample(2, carrier=True, expected="coarse"), sample(3)]
        transitions = [
            transition(1, "hidden", "full", "relevance_promoted"),
            transition(2, "full", "coarse", "relevance_demoted"),
            transition(3, "coarse", "hidden", "relevance_evicted"),
        ]
        result = observer.analyze(samples, transitions)
        self.assertEqual("pass", result["verdict"])

    def test_occluded_unspotted_received_entity_is_exposure(self):
        result = observer.analyze(
            [sample(1)],
            [transition(0, "hidden", "coarse", "relevance_promoted")])
        self.assertEqual("fail", result["verdict"])
        self.assertEqual("exposure", result["failures"][0]["kind"])

    def test_reason_must_match_transition_direction(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "trace.ndjson"
            path.write_text(json.dumps({
                "t": 0, "ev": "relevance_transition", "tick": 1,
                "cid": 1, "entity": 101, "from_tier": "hidden",
                "to_tier": "full", "reason": "relevance_evicted",
            }) + "\n", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "does not match"):
                observer.load_transitions(path)

    def test_path_expected_tier_cannot_contradict_policy(self):
        bad = observer.PathSample(0, 1, 101, True, True, False, False,
                                  observer.TIERS["hidden"])
        self.assertNotEqual(bad.expected_tier, observer.expected_tier(bad))


if __name__ == "__main__":
    unittest.main()
