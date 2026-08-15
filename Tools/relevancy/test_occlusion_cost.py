import tempfile
import unittest
from pathlib import Path

import occlusion_cost as model


class OcclusionCostTests(unittest.TestCase):
    def test_loader_fails_closed_on_duplicate_identity(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "geometry.tsv"
            path.write_text(
                "# schema=1\n" + "\t".join(model.HEADER) + "\n"
                "1\tBoxCollider\t0\t0\t0\t1\t1\t1\n"
                "1\tBoxCollider\t2\t2\t2\t3\t3\t3\n", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "duplicate"):
                model.load_geometry(path)

    def test_segment_is_bounded_to_target(self):
        bounds = ((2.0, -1.0, -1.0), (3.0, 1.0, 1.0))
        self.assertTrue(model.segment_intersects((0, 0, 0), (4, 0, 0), *bounds))
        self.assertFalse(model.segment_intersects((0, 0, 0), (1, 0, 0), *bounds))

    def test_schedule_covers_every_ordered_relation_once(self):
        batches = model.relation_batches(64, 6)
        relations = [relation for batch in batches for relation in batch]
        self.assertEqual(4032, len(relations))
        self.assertEqual(4032, len(set(relations)))
        self.assertEqual({672}, {len(batch) for batch in batches})

    def test_bvh_candidate_walk_finds_crossed_boxes(self):
        boxes = [
            model.Box(1, "BoxCollider", (1, -1, -1), (2, 1, 1)),
            model.Box(2, "BoxCollider", (4, -1, -1), (5, 1, 1)),
            model.Box(3, "BoxCollider", (1, 4, 4), (2, 5, 5)),
        ]
        visits, candidates = model.query_candidates(
            model.build_bvh(boxes, leaf_size=1), (0, 0, 0), (6, 0, 0))
        self.assertGreater(visits, 0)
        self.assertEqual(2, candidates)


if __name__ == "__main__":
    unittest.main()
