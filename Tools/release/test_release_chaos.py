from __future__ import annotations

import errno
import json
import tempfile
import unittest
from pathlib import Path
from unittest import mock

import release_chaos as chaos


class ReleaseChaosTests(unittest.TestCase):
    def test_server_kill_uses_the_closed_one_client_quiet_profile(self):
        self.assertEqual("quiet-v1", chaos.SERVER_KILL_PROFILE)
        self.assertEqual("quiet-c01", chaos.SERVER_KILL_CONDITION)

    def test_real_replay_writer_survives_simulated_disk_full(self):
        chaos.disk_full()

    def test_fixture_proves_the_injection_actually_raises_enospc(self):
        replay = chaos.load_replay_module()
        with tempfile.TemporaryDirectory() as temporary:
            destination = Path(temporary) / "new.tsrp"
            writer = replay.ReplayWriter(1, "12" * 32)
            writer.add_wire(1, 1, b"x")
            with mock.patch.object(replay.os, "fsync",
                                   side_effect=OSError(errno.ENOSPC, "full")):
                with self.assertRaises(OSError) as caught:
                    writer.write(destination)
            self.assertEqual(caught.exception.errno, errno.ENOSPC)
            self.assertFalse(destination.exists())

    def test_server_kill_trace_must_be_refused_as_truncated(self):
        with tempfile.TemporaryDirectory() as temporary:
            trace = Path(temporary) / "server.ndjson"
            trace.write_text("\n".join((
                json.dumps({"ev": "session_start", "trace_schema": 1,
                            "protocol_version": 12, "t": 0.0}),
                json.dumps({"ev": "server_started", "t": 0.1}),
            )) + "\n", encoding="utf-8")
            self.assertIn("no session_end", chaos.require_analyzer_refusal(trace))

    def test_complete_trace_cannot_satisfy_server_kill_case(self):
        with tempfile.TemporaryDirectory() as temporary:
            trace = Path(temporary) / "server.ndjson"
            trace.write_text("\n".join((
                json.dumps({"ev": "session_start", "trace_schema": 1,
                            "protocol_version": 12, "t": 0.0}),
                json.dumps({"ev": "session_end", "t": 1.0}),
            )) + "\n", encoding="utf-8")
            with self.assertRaisesRegex(chaos.ChaosError, "accepted"):
                chaos.require_analyzer_refusal(trace)


if __name__ == "__main__":
    unittest.main()
