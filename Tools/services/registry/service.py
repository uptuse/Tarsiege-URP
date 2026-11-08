"""HTTP surface for the registry: a pure dispatcher plus a loopback daemon.

The split is the point. `handle_request` is a function from (method, path, body bytes,
caller fingerprint) to (status, body text) with no socket anywhere in it, so the entire
wire contract — routes, status codes, rejection envelopes, size limits — is covered by
ordinary unit tests that neither bind nor dial. `serve()` is the thin adapter that turns
a real socket into arguments for it, and is the only part a deployment replaces.

THIS DAEMON IS NOT A DEPLOYMENT. No TLS, no caller authentication, no persistence, no
rate limiting beyond the per-server heartbeat interval, no request logging discipline.
It binds loopback and refuses to bind anything else. See `docs/DISCOVERY_PROTOCOL.md`
§"Not implemented".
"""

from __future__ import annotations

import argparse
import json
import pathlib
import sys
from dataclasses import dataclass
from http.server import BaseHTTPRequestHandler, HTTPServer
from typing import Any

from .protocol import (
    MAX_REQUEST_BYTES,
    DiscoveryError,
    canonical_json,
    rejection_envelope,
)
from .registry import RegistryPolicy, ServerRegistry, SystemClock


# One place where a reason code becomes a status code. Without this table each handler
# picks a status by feel, and a client cannot tell "you are wrong" from "try later" —
# which is the difference between a server that gives up and one that backs off.
STATUS_BY_REASON: dict[str, int] = {
    "DISCOVERY_TOO_LARGE": 413,
    "DISCOVERY_RATE_LIMITED": 429,
    "DISCOVERY_OWNER_MISMATCH": 403,
    "DISCOVERY_REGISTRY_FULL": 503,
    "DISCOVERY_UNKNOWN_SERVER": 404,
    "DISCOVERY_ENDPOINT_UNKNOWN": 404,
}
DEFAULT_REJECTION_STATUS = 400

LOOPBACK_HOSTS = frozenset({"127.0.0.1", "::1", "localhost"})


@dataclass(frozen=True)
class Response:
    status: int
    body: str

    @property
    def payload(self) -> Any:
        return json.loads(self.body)


def handle_request(
    registry: ServerRegistry,
    method: str,
    path: str,
    body: bytes,
    owner_fingerprint: str,
) -> Response:
    """Route one request. Never raises for input reasons — it answers with a code."""
    try:
        if len(body) > MAX_REQUEST_BYTES:
            raise DiscoveryError(
                "DISCOVERY_TOO_LARGE",
                f"body is {len(body)} bytes, limit is {MAX_REQUEST_BYTES}",
            )

        route = (method.upper(), path)
        if route == ("GET", "/v1/health"):
            return Response(200, canonical_json({"schema": 1, "ok": True}))
        if route == ("GET", "/v1/stats"):
            return Response(200, canonical_json(registry.stats()))

        if route not in {
            ("POST", "/v1/heartbeat"),
            ("POST", "/v1/deregister"),
            ("POST", "/v1/list"),
        }:
            raise DiscoveryError("DISCOVERY_ENDPOINT_UNKNOWN", f"{method.upper()} {path}")

        payload = _decode_json(body)
        if route == ("POST", "/v1/heartbeat"):
            return Response(200, canonical_json(registry.heartbeat(payload, owner_fingerprint)))
        if route == ("POST", "/v1/deregister"):
            return Response(200, canonical_json(registry.deregister(payload, owner_fingerprint)))
        return Response(200, canonical_json(registry.list_servers(payload)))

    except DiscoveryError as error:
        status = STATUS_BY_REASON.get(error.reason_code, DEFAULT_REJECTION_STATUS)
        return Response(status, canonical_json(rejection_envelope(error.reason_code, error.detail)))


def _decode_json(body: bytes) -> Any:
    try:
        return json.loads(body.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        raise DiscoveryError("DISCOVERY_MALFORMED", f"body is not UTF-8 JSON: {exc}") from None


class _Handler(BaseHTTPRequestHandler):
    """Adapter only. Every decision it makes is either a socket fact or delegated."""

    server_version = "TarsiegeRegistry/1"
    registry: ServerRegistry  # injected by serve()

    def do_GET(self) -> None:  # noqa: N802 - BaseHTTPRequestHandler's naming
        self._dispatch("GET", b"")

    def do_POST(self) -> None:  # noqa: N802
        try:
            length = int(self.headers.get("Content-Length", "0"))
        except ValueError:
            length = -1
        if length < 0 or length > MAX_REQUEST_BYTES:
            # Refused before reading, so an oversized declared length is never allocated.
            self._respond(Response(413, canonical_json(
                rejection_envelope("DISCOVERY_TOO_LARGE", "Content-Length missing, negative or over limit")
            )))
            return
        self._dispatch("POST", self.rfile.read(length))

    def _dispatch(self, method: str, body: bytes) -> None:
        self._respond(handle_request(self.registry, method, self.path, body, self._fingerprint()))

    def _fingerprint(self) -> str:
        """THIS IS NOT AUTHENTICATION.

        A source address is spoofable, shared behind NAT, and identical for every
        container on one host — so this fingerprint stops an accident, not an attacker.
        It exists so the owner-binding rule in the core has something to bind to during
        local testing. A deployment replaces it with an authenticated caller identity;
        see `docs/DISCOVERY_PROTOCOL.md` §"Owner binding".
        """
        return f"unauthenticated-peer:{self.client_address[0]}"

    def _respond(self, response: Response) -> None:
        encoded = response.body.encode("utf-8")
        self.send_response(response.status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(encoded)))
        self.end_headers()
        self.wfile.write(encoded)

    def log_message(self, fmt: str, *args: Any) -> None:
        sys.stderr.write("[registry] " + (fmt % args) + "\n")


def serve(registry: ServerRegistry, host: str, port: int) -> HTTPServer:
    """Bind a loopback HTTP server. The caller runs it; this returns it unstarted."""
    if host not in LOOPBACK_HOSTS:
        raise ValueError(
            f"refusing to bind {host}: this service has no authentication and no TLS, "
            "so it binds loopback only. See docs/DISCOVERY_PROTOCOL.md."
        )
    handler = type("_BoundHandler", (_Handler,), {"registry": registry})
    return HTTPServer((host, port), handler)


def _self_test() -> int:
    """Run the registry's own suite in-process.

    An operator who has just scp'd this directory to a VPS should be able to ask "did it
    survive the copy" without knowing what unittest is — and a deployment that answers
    that question with the SAME tests the repo gates on cannot drift from them. Exit 0
    pass, 1 fail, 2 could-not-run, matching every other tool here.
    """
    import unittest

    here = pathlib.Path(__file__).resolve().parent
    try:
        suite = unittest.defaultTestLoader.discover(
            start_dir=str(here), top_level_dir=str(here.parent), pattern="test_*.py")
    except Exception as exc:  # noqa: BLE001 - a discovery failure must not look like a pass
        sys.stderr.write(f"[registry] self-test could not run: {exc}\n")
        return 2

    if suite.countTestCases() == 0:
        # A suite that matched nothing reports "0 failures", which is the most seductive
        # false green there is.
        sys.stderr.write("[registry] self-test found no tests; refusing to report success\n")
        return 2

    result = unittest.TextTestRunner(verbosity=1, stream=sys.stderr).run(suite)
    return 0 if result.wasSuccessful() else 1


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        prog="registry",
        description="Let Gravity Wait discovery registry (local, unauthenticated, no TLS).",
    )
    parser.add_argument("--host", default="127.0.0.1", help="loopback only (default: 127.0.0.1)")
    parser.add_argument("--port", type=int, default=8477)
    parser.add_argument("--ttl-ms", type=int, default=RegistryPolicy.ttl_ms)
    parser.add_argument("--heartbeat-interval-ms", type=int, default=RegistryPolicy.heartbeat_interval_ms)
    parser.add_argument("--min-heartbeat-interval-ms", type=int, default=RegistryPolicy.min_heartbeat_interval_ms)
    parser.add_argument("--max-entries", type=int, default=RegistryPolicy.max_entries)
    parser.add_argument("--require-dedicated", action="store_true",
                        help="reject listen hosts (§C11 makes host mode test-only)")
    parser.add_argument("--reject-loopback", action="store_true",
                        help="reject servers advertising a loopback address")
    parser.add_argument("--self-test", action="store_true",
                        help="run the service's own test suite and exit 0/1")
    args = parser.parse_args(argv)

    if args.self_test:
        return _self_test()

    try:
        policy = RegistryPolicy(
            ttl_ms=args.ttl_ms,
            heartbeat_interval_ms=args.heartbeat_interval_ms,
            min_heartbeat_interval_ms=args.min_heartbeat_interval_ms,
            max_entries=args.max_entries,
            allow_non_dedicated=not args.require_dedicated,
            allow_loopback=not args.reject_loopback,
        )
        registry = ServerRegistry(policy, SystemClock())
        httpd = serve(registry, args.host, args.port)
    except ValueError as exc:
        # Exit 2 for "could not run", matching Tools/check-simulation-boundary.sh: a
        # service that could not start is never confused with one that started empty.
        sys.stderr.write(f"[registry] {exc}\n")
        return 2

    sys.stderr.write(
        f"[registry] listening on http://{args.host}:{args.port} "
        f"ttl={policy.ttl_ms}ms max_entries={policy.max_entries} "
        "(UNAUTHENTICATED, NO TLS, NOT A DEPLOYMENT)\n"
    )
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        httpd.server_close()
    return 0
