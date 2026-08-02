from __future__ import annotations

import http.client
import json
import os
import subprocess
import sys
import tempfile
import threading
import unittest
from pathlib import Path

from observability.core import ObservabilityError, ObservabilityStore, RetentionPolicy
from observability.service import create_server


def event_line() -> bytes:
    return (json.dumps({
        "schema": 1, "observed_at_ms": 1000, "process_id": "server-1",
        "match_id": "match-1", "event_type": "server.overrun",
        "correlation_id": "tick-4", "sequence": 1, "status": "observed",
        "labels": {"reason": "tick-budget"},
    }, separators=(",", ":")) + "\n").encode("utf-8")


class ServiceBoundaryTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory()
        self.store = ObservabilityStore(
            Path(self.temporary.name) / "store",
            retention=RetentionPolicy(100_000, 100, 1024 * 1024),
            clock=lambda: 10_000)

    def tearDown(self) -> None:
        self.temporary.cleanup()

    def test_http_is_disabled_without_explicit_ack(self) -> None:
        with self.assertRaisesRegex(ObservabilityError, "disabled by default"):
            create_server(self.store, "127.0.0.1", 0, enable_http=False)

    def test_public_bind_refused_without_second_ack(self) -> None:
        with self.assertRaisesRegex(ObservabilityError, "non-loopback"):
            create_server(self.store, "0.0.0.0", 0, enable_http=True)

    def test_hostname_resolution_is_refused(self) -> None:
        with self.assertRaisesRegex(ObservabilityError, "IP literal"):
            create_server(self.store, "localhost", 0, enable_http=True)

    def test_cli_refuses_unsafe_serve(self) -> None:
        result = subprocess.run(
            [sys.executable, "-m", "observability", "--store",
             str(Path(self.temporary.name) / "cli"), "serve", "--bind", "0.0.0.0",
             "--enable-http"],
            cwd=str(Path(__file__).resolve().parent.parent), check=False, text=True,
            stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        self.assertEqual(2, result.returncode)
        self.assertIn("refusing non-loopback", result.stderr)

    @unittest.skipUnless(os.environ.get("TARSIEGE_OBSERVABILITY_SOCKET_TESTS") == "1",
                         "opt-in loopback socket test")
    def test_opt_in_loopback_ingest(self) -> None:
        server = create_server(self.store, "127.0.0.1", 0, enable_http=True)
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            connection = http.client.HTTPConnection("127.0.0.1", server.server_port, timeout=2)
            connection.request("POST", "/v1/ingest", body=event_line(),
                               headers={"Content-Type": "application/x-ndjson"})
            response = connection.getresponse()
            body = json.loads(response.read())
            self.assertEqual(200, response.status)
            self.assertEqual(1, body["accepted"])
            connection.close()
        finally:
            server.shutdown()
            server.server_close()
            thread.join(timeout=2)


if __name__ == "__main__":
    unittest.main()
