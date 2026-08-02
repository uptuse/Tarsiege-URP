#!/usr/bin/env python3
"""Tests for run-manifest validation.

The archived B1 manifest is read here as a fixture in the strictest sense: it is opened
read-only, never written, and the assertions are about what it *says*. Its status is
`failed` because the frozen matrix propagated the analyzer's nonzero exit, and nothing
in this lane changes that.
"""

from __future__ import annotations

import json
import sys
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
if str(HERE) not in sys.path:
    sys.path.insert(0, str(HERE))

import envelope as ev  # noqa: E402
import manifest as mf  # noqa: E402

REPO_ROOT = HERE.parent.parent
R7 = REPO_ROOT / "Artifacts" / "multiplayer-b1-final-20260801-r7"


def hardware_dict() -> dict:
    record = {name: f"test-{name}" for name in ev.HARDWARE_FIELDS}
    record["co_tenanted"] = False
    return record


def schema1(**overrides) -> dict:
    """The exact shape Tools/b1-latency-matrix.sh writes."""
    record = {
        "schema": 1, "status": "failed", "started_at": "2026-08-02T00:16:51Z",
        "ended_at": "2026-08-02T00:42:34Z", "commit": "32b2318083c0", "dirty": True,
        "unity": "6000.5.3f1", "executable_sha256": "1e" + "0" * 62,
        "prereg_sha256": "8c" + "0" * 62,
        "hardware": "Apple Mac mini Mac16,10; Apple M4 10-core; 24 GB",
        "os": "macOS 26.5.2 (25F84)", "repetitions": 3, "debug": False,
        "calibration_repetitions": 3, "topology": "dedicated+2-standalone",
    }
    record.update(overrides)
    return record


def schema2(**overrides) -> dict:
    record = schema1(schema=2, dirty=False, status="passed")
    record["reference_hardware"] = hardware_dict()
    record["envelope"] = {
        "method": ev.PERCENTILE_NEAREST_RANK,
        "window": {"unit": "wall_seconds", "start": 5.0, "end": 55.0},
        "warm_up": {"unit": "wall_seconds", "amount": 5.0},
        "outliers": {"rule": "none", "note": "preregistered: no outlier removed"},
        "min_samples": 6, "source": "runs/**/server.ndjson",
        "preregistration_sha256": "8c" + "0" * 62,
    }
    record.update(overrides)
    return record


def write(payload) -> Path:
    handle = tempfile.NamedTemporaryFile("w", suffix=".json", delete=False)
    handle.write(payload if isinstance(payload, str) else json.dumps(payload))
    handle.close()
    return Path(handle.name)


class SchemaOne(unittest.TestCase):
    def test_the_shape_the_matrix_driver_writes_is_readable(self):
        subject = mf.RunManifest(schema1())
        self.assertEqual(subject.schema, 1)
        self.assertEqual(subject.status, "failed")
        self.assertEqual(subject.topology, "dedicated+2-standalone")
        self.assertTrue(subject.dirty)

    def test_no_envelope_is_invented_for_a_run_that_declared_none(self):
        subject = mf.RunManifest(schema1())
        self.assertFalse(subject.envelope_declared)
        with self.assertRaises(mf.ManifestError) as caught:
            _ = subject.envelope
        self.assertIn("declares no envelope", str(caught.exception))

    def test_every_field_the_driver_writes_is_required(self):
        for name in mf.REQUIRED_FIELDS:
            record = schema1()
            del record[name]
            with self.subTest(field=name), self.assertRaises(mf.ManifestError) as caught:
                mf.RunManifest(record)
            self.assertIn(name, str(caught.exception))

    def test_hashes_must_be_lowercase_64_hex(self):
        for name in ("executable_sha256", "prereg_sha256"):
            with self.subTest(field=name), self.assertRaises(mf.ManifestError):
                mf.RunManifest(schema1(**{name: "deadbeef"}))

    def test_timestamps_must_be_utc_iso_8601(self):
        for started, ended in (
            ("2026-08-02 00:16:51", "2026-08-02T00:42:34Z"),
            ("2026-99-99T00:16:51Z", "2026-08-02T00:42:34Z"),
            ("2026-08-02T00:16:51Z", "2026-08-01T00:42:34Z"),
        ):
            with self.subTest(started=started, ended=ended), self.assertRaises(mf.ManifestError):
                mf.RunManifest(schema1(started_at=started, ended_at=ended))

    def test_unknown_schema_is_refused(self):
        with self.assertRaises(mf.ManifestError):
            mf.RunManifest(schema1(schema=3))

    def test_flags_must_be_booleans(self):
        for name in ("dirty", "debug"):
            with self.subTest(field=name), self.assertRaises(mf.ManifestError):
                mf.RunManifest(schema1(**{name: "true"}))

    def test_status_must_be_known(self):
        with self.assertRaises(mf.ManifestError):
            mf.RunManifest(schema1(status="mostly-fine"))


class SchemaTwo(unittest.TestCase):
    def test_the_envelope_block_is_required(self):
        record = schema2()
        del record["envelope"]
        with self.assertRaises(mf.ManifestError) as caught:
            mf.RunManifest(record)
        self.assertIn("envelope", str(caught.exception))

    def test_reference_hardware_backs_the_envelope(self):
        subject = mf.RunManifest(schema2())
        self.assertTrue(subject.envelope_declared)
        self.assertEqual(subject.envelope.hardware.cpu, "test-cpu")
        self.assertEqual(subject.envelope.warm_up.amount, 5.0)

    def test_the_two_preregistration_and_hardware_declarations_cannot_disagree(self):
        record = schema2()
        record["envelope"]["preregistration_sha256"] = "aa" * 32
        with self.assertRaises(mf.ManifestError):
            mf.RunManifest(record)

        record = schema2()
        record["envelope"]["hardware"] = hardware_dict()
        record["envelope"]["hardware"]["cpu"] = "contradiction"
        with self.assertRaises(mf.ManifestError):
            mf.RunManifest(record)

    def test_normalized_schema_two_output_is_itself_a_valid_manifest(self):
        original = mf.RunManifest(schema2())
        normalized = original.to_dict()
        normalized.pop("envelope_declared")
        reparsed = mf.RunManifest(normalized)
        self.assertEqual(reparsed.envelope.identity, original.envelope.identity)

    def test_a_malformed_envelope_fails_the_whole_manifest(self):
        record = schema2()
        record["envelope"]["outliers"] = {"rule": "drop-worst"}
        with self.assertRaises(ev.EvidenceError):
            mf.RunManifest(record)

    def test_incomplete_reference_hardware_fails(self):
        record = schema2()
        del record["reference_hardware"]["driver"]
        with self.assertRaises(ev.EvidenceError) as caught:
            mf.RunManifest(record)
        self.assertIn("driver", str(caught.exception))


class Grading(unittest.TestCase):
    def test_a_complete_schema2_run_is_quotable(self):
        grade = mf.RunManifest(schema2()).grade()
        self.assertTrue(grade.quotable, grade.deficiencies)

    def test_an_envelope_less_run_is_not_quotable_here(self):
        grade = mf.RunManifest(schema1()).grade()
        self.assertFalse(grade.quotable)
        self.assertFalse(grade.envelope_declared)

    def test_every_deficiency_is_named_not_merely_counted(self):
        grade = mf.RunManifest(schema1(status="collecting", ended_at=None,
                                       debug=True)).grade()
        joined = " | ".join(grade.deficiencies)
        for expected in ("envelope", "terminal", "ended_at", "debug", "dirty"):
            with self.subTest(expected=expected):
                self.assertIn(expected, joined)

    def test_a_dirty_tree_can_be_tolerated_only_by_saying_so(self):
        record = schema2(dirty=True)
        self.assertFalse(mf.RunManifest(record).grade().quotable)
        self.assertTrue(mf.RunManifest(record).grade(require_clean_tree=False).quotable)

    def test_a_run_that_marks_itself_invalid_is_never_quotable(self):
        grade = mf.RunManifest(schema2(status="invalid")).grade()
        self.assertFalse(grade.quotable)
        self.assertIn("unusable", " | ".join(grade.deficiencies))


class Loading(unittest.TestCase):
    def test_unreadable_and_malformed_files_fail_closed(self):
        with self.assertRaises(mf.ManifestError):
            mf.load_manifest(Path("/nonexistent/manifest.json"))
        with self.assertRaises(mf.ManifestError):
            mf.load_manifest(write("{not json"))
        with self.assertRaises(mf.ManifestError):
            mf.load_manifest(write([1, 2, 3]))

    def test_the_error_names_the_file(self):
        path = write(schema1(status="nonsense"))
        with self.assertRaises(mf.ManifestError) as caught:
            mf.load_manifest(path)
        self.assertIn(str(path), str(caught.exception))


@unittest.skipUnless(R7.is_dir(),
                     f"archived B1 matrix not present at {R7} (untracked artifact)")
class ArchivedB1Manifest(unittest.TestCase):
    """Read-only assertions about the frozen artifact. Nothing here writes to it."""

    def setUp(self):
        self.subject = mf.load_manifest(R7 / "manifest.json")

    def test_it_validates_as_a_schema_1_manifest(self):
        self.assertEqual(self.subject.schema, 1)
        self.assertEqual(self.subject.status, "failed")
        self.assertEqual(self.subject.topology, "dedicated+2-standalone")
        self.assertEqual(self.subject.repetitions, 3)
        self.assertFalse(self.subject.debug)

    def test_it_records_the_identity_MULTIPLAYER_B1_RESULT_md_quotes(self):
        self.assertEqual(self.subject.commit, "32b2318083c0")
        self.assertEqual(self.subject.unity, "6000.5.3f1")
        self.assertEqual(
            self.subject.executable_sha256,
            "1e0a848dde7dcc7ddc0147fb81353804a14a436b77adf1944113ac7bebbb13b4")
        self.assertEqual(
            self.subject.prereg_sha256,
            "8c0ecfda1b56e6cea1ac13dde21dbd8a927ba0ce89bc7b8d5101510213d0435e")
        self.assertTrue(self.subject.dirty)

    def test_it_predates_this_envelope_and_says_so_rather_than_back_filling_one(self):
        grade = self.subject.grade()
        self.assertFalse(grade.envelope_declared)
        self.assertFalse(grade.quotable)
        # Not a re-judgement: the run's own preregistered verdict is `failed` and stands.
        # This says only that its numbers are not envelope-backed under E3's conventions,
        # which is a fact about the manifest, not an opinion about the experiment.
        self.assertIn("declares no measurement envelope", " | ".join(grade.deficiencies))


if __name__ == "__main__":
    unittest.main()
