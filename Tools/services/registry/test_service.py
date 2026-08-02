"""Dispatcher tests, plus the lock that keeps `docs/DISCOVERY_PROTOCOL.md` honest.

`handle_request` is a pure function, so the whole HTTP contract — routes, status codes,
size limits, rejection envelopes — is tested without binding a socket. One optional test
does bind loopback, to prove the adapter glue; it is opt-in because a port bind is the
only thing in this suite that can fail for a reason unrelated to the code.
"""

from __future__ import annotations

import json
import os
import re
import unittest
from pathlib import Path

from registry import protocol
from registry.protocol import REASON_CODES, canonical_json
from registry.registry import ServerRegistry
from registry.service import STATUS_BY_REASON, handle_request, serve
from registry.test_registry import OWNER_A, OWNER_B, heartbeat, new_registry, query


DOC_PATH = Path(__file__).resolve().parents[3] / "docs" / "DISCOVERY_PROTOCOL.md"

# `| `NAME` | 4096 |` — a constant row is one whose second cell is a bare integer.
BOUNDS_ROW = re.compile(r"^\|\s*`([A-Z][A-Z0-9_]*)`\s*\|\s*(\d+)\s*\|", re.MULTILINE)
# `| `DISCOVERY_RATE_LIMITED` | 429 Too Many Requests |` — the status cell carries its
# reason phrase, which is what keeps it out of BOUNDS_ROW's bare-integer match.
REASON_ROW = re.compile(r"^\|\s*`(DISCOVERY_[A-Z_]+)`\s*\|\s*(\d{3}) [A-Z]", re.MULTILINE)
# Backticked ALL_CAPS identifiers carrying an underscore. Deliberately narrow: it must
# not match `C11`, `TLS` or `JSON`, which are prose, not names this package owns.
BACKTICKED_NAME = re.compile(r"`([A-Z][A-Z0-9]*_[A-Z0-9_]*)`")


def post(registry: ServerRegistry, path: str, payload: object, owner: str = OWNER_A):
    return handle_request(registry, "POST", path, canonical_json(payload).encode("utf-8"), owner)


class RoutingTests(unittest.TestCase):
    def test_health_and_stats_answer_without_a_body(self):
        registry, _ = new_registry()

        health = handle_request(registry, "GET", "/v1/health", b"", OWNER_A)
        stats = handle_request(registry, "GET", "/v1/stats", b"", OWNER_A)

        self.assertEqual(health.status, 200)
        self.assertTrue(health.payload["ok"])
        self.assertEqual(stats.payload["live"], 0)

    def test_heartbeat_list_and_deregister_round_trip(self):
        registry, _ = new_registry()

        registered = post(registry, "/v1/heartbeat", heartbeat())
        listed = post(registry, "/v1/list", query())
        removed = post(registry, "/v1/deregister", {"schema": 1, "server_id": "tarsiege-a"})
        empty = post(registry, "/v1/list", query())

        self.assertEqual(registered.status, 200)
        self.assertEqual(listed.payload["count"], 1)
        self.assertEqual(removed.status, 200)
        self.assertEqual(empty.payload["count"], 0)

    def test_an_unknown_path_is_a_registered_rejection_not_a_crash(self):
        registry, _ = new_registry()

        response = handle_request(registry, "GET", "/v1/servers", b"", OWNER_A)

        self.assertEqual(response.status, 404)
        self.assertEqual(response.payload["reason_code"], "DISCOVERY_ENDPOINT_UNKNOWN")

    def test_the_method_is_part_of_the_route(self):
        registry, _ = new_registry()

        response = handle_request(registry, "GET", "/v1/heartbeat", b"", OWNER_A)

        self.assertEqual(response.status, 404)


class StatusMappingTests(unittest.TestCase):
    def test_rate_limiting_is_429_so_a_server_backs_off_rather_than_gives_up(self):
        registry, clock = new_registry(min_heartbeat_interval_ms=5_000)
        post(registry, "/v1/heartbeat", heartbeat())
        clock.advance(10)

        response = post(registry, "/v1/heartbeat", heartbeat())

        self.assertEqual(response.status, 429)
        self.assertEqual(response.payload["reason_code"], "DISCOVERY_RATE_LIMITED")

    def test_owner_mismatch_is_403(self):
        registry, _ = new_registry()
        post(registry, "/v1/heartbeat", heartbeat())

        response = post(registry, "/v1/heartbeat", heartbeat(), owner=OWNER_B)

        self.assertEqual(response.status, 403)

    def test_a_full_registry_is_503_because_it_is_a_try_later(self):
        registry, _ = new_registry(max_entries=1)
        post(registry, "/v1/heartbeat", heartbeat("tarsiege-a"))

        response = post(registry, "/v1/heartbeat", heartbeat("tarsiege-b"), owner=OWNER_B)

        self.assertEqual(response.status, 503)

    def test_unknown_server_on_deregister_is_404(self):
        registry, _ = new_registry()

        response = post(registry, "/v1/deregister", {"schema": 1, "server_id": "tarsiege-a"})

        self.assertEqual(response.status, 404)

    def test_validation_failures_default_to_400(self):
        registry, _ = new_registry()

        response = post(registry, "/v1/heartbeat", heartbeat(port=0))

        self.assertEqual(response.status, 400)
        self.assertEqual(response.payload["reason_code"], "DISCOVERY_FIELD_OUT_OF_BOUNDS")

    def test_every_mapped_status_names_a_registered_reason_code(self):
        for reason in STATUS_BY_REASON:
            self.assertIn(reason, REASON_CODES)


class BoundsTests(unittest.TestCase):
    def test_an_oversized_body_is_413_and_is_never_parsed(self):
        registry, _ = new_registry()
        body = b"{" + b"a" * protocol.MAX_REQUEST_BYTES + b"}"

        response = handle_request(registry, "POST", "/v1/heartbeat", body, OWNER_A)

        self.assertEqual(response.status, 413)
        self.assertEqual(response.payload["reason_code"], "DISCOVERY_TOO_LARGE")

    def test_a_body_that_is_not_utf8_json_is_a_clean_rejection(self):
        registry, _ = new_registry()

        for body in (b"", b"not json", b"\xff\xfe", b"{", b"[1,2"):
            with self.subTest(body=body):
                response = handle_request(registry, "POST", "/v1/list", body, OWNER_A)
                self.assertEqual(response.status, 400)
                self.assertEqual(response.payload["reason_code"], "DISCOVERY_MALFORMED")

    def test_the_dispatcher_answers_rather_than_raises_for_any_input(self):
        registry, _ = new_registry()
        garbage = [
            b"null", b"[]", b"1", b'"heartbeat"', b"{}",
            b'{"schema":1}', b'{"schema":"1"}', b'{"schema":1,"server_id":null}',
            json.dumps({"schema": 1, "server_id": "x" * 5000}).encode(),
        ]

        for path in ("/v1/heartbeat", "/v1/list", "/v1/deregister"):
            for body in garbage:
                with self.subTest(path=path, body=body):
                    response = handle_request(registry, "POST", path, body, OWNER_A)
                    self.assertIn(response.status, {400, 413})
                    self.assertIn(response.payload["reason_code"], REASON_CODES)


class EnvelopeTests(unittest.TestCase):
    def test_every_response_is_canonical_json(self):
        registry, _ = new_registry()
        responses = [
            post(registry, "/v1/heartbeat", heartbeat()),
            post(registry, "/v1/list", query()),
            post(registry, "/v1/heartbeat", heartbeat(port=0)),
            handle_request(registry, "GET", "/v1/stats", b"", OWNER_A),
        ]

        for response in responses:
            with self.subTest(status=response.status):
                self.assertEqual(response.body, canonical_json(json.loads(response.body)))

    def test_a_rejection_envelope_always_carries_the_same_four_fields(self):
        registry, _ = new_registry()

        response = post(registry, "/v1/heartbeat", heartbeat(content_hash="nope"))

        self.assertEqual(set(response.payload), {"schema", "ok", "reason_code", "detail"})
        self.assertFalse(response.payload["ok"])
        self.assertEqual(response.payload["schema"], protocol.DISCOVERY_SCHEMA_VERSION)


class BindPolicyTests(unittest.TestCase):
    def test_the_daemon_refuses_to_bind_a_non_loopback_interface(self):
        # It has no authentication and no TLS. Refusing the bind is the only honest
        # default; the check runs before any socket is created.
        registry, _ = new_registry()

        for host in ("0.0.0.0", "203.0.113.10", "::"):
            with self.subTest(host=host):
                with self.assertRaises(ValueError):
                    serve(registry, host, 0)


@unittest.skipUnless(
    os.environ.get("TARSIEGE_SERVICE_SOCKET_TESTS") == "1",
    "opt-in: binds a loopback port. TARSIEGE_SERVICE_SOCKET_TESTS=1 to run.",
)
class LoopbackAdapterTests(unittest.TestCase):
    """Proves the socket glue. Loopback only — nothing leaves the host."""

    def test_a_real_request_reaches_the_dispatcher(self):
        import http.client
        import threading

        registry, _ = new_registry()
        httpd = serve(registry, "127.0.0.1", 0)
        thread = threading.Thread(target=httpd.serve_forever, daemon=True)
        thread.start()
        try:
            connection = http.client.HTTPConnection("127.0.0.1", httpd.server_address[1], timeout=5)
            connection.request(
                "POST", "/v1/heartbeat", canonical_json(heartbeat()),
                {"Content-Type": "application/json"},
            )
            response = connection.getresponse()
            payload = json.loads(response.read())
        finally:
            httpd.shutdown()
            httpd.server_close()
            thread.join(timeout=5)

        self.assertEqual(response.status, 200)
        self.assertTrue(payload["ok"])


class DocumentContractTests(unittest.TestCase):
    """The bounds table and the reason-code table in the doc are checked, not trusted.

    A documented bound that drifts from its parser is worse than an undocumented one: it
    is a contract a client implementer will code against and lose.
    """

    @classmethod
    def setUpClass(cls):
        cls.text = DOC_PATH.read_text(encoding="utf-8")
        cls.rows = {name: int(value) for name, value in BOUNDS_ROW.findall(cls.text)}
        cls.constants = {
            name: value
            for name, value in vars(protocol).items()
            if name.isupper() and isinstance(value, int) and not isinstance(value, bool)
        }

    def test_every_bound_in_the_parser_is_documented_with_its_real_value(self):
        for name, value in self.constants.items():
            with self.subTest(constant=name):
                self.assertIn(name, self.rows, f"{name} is not in the doc's bounds table")
                self.assertEqual(self.rows[name], value)

    def test_every_documented_bound_exists_in_the_parser(self):
        for name in self.rows:
            self.assertIn(name, self.constants, f"{name} is documented but not defined")

    def test_every_reason_code_is_documented(self):
        for reason in REASON_CODES:
            self.assertIn(f"`{reason}`", self.text, f"{reason} is not documented")

    def test_the_documented_status_for_each_reason_is_the_status_the_service_sends(self):
        # The status column is a client contract: 429 and 503 are retryable, 400 and 403
        # are not. A doc that promises the wrong one teaches a server to give up.
        documented = {name: int(status) for name, status in REASON_ROW.findall(self.text)}

        self.assertEqual(set(documented), set(REASON_CODES), "reason table is incomplete")
        for name, status in documented.items():
            with self.subTest(reason=name):
                self.assertEqual(status, STATUS_BY_REASON.get(name, 400))

    def test_the_doc_names_no_reason_code_or_constant_that_does_not_exist(self):
        known = set(REASON_CODES) | set(self.constants) | {
            # Names the doc references from elsewhere in the tree or from the identity
            # lane. Each one must exist there; this list is what makes that deliberate.
            "TARSIEGE_SERVICE_SOCKET_TESTS",
            "MAX_PLAYERS_CEILING",
        }
        for name in set(BACKTICKED_NAME.findall(self.text)):
            self.assertIn(name, known, f"doc names `{name}`, which nothing defines")


if __name__ == "__main__":
    unittest.main()
