#!/usr/bin/env python3
"""Local CLI and explicitly opt-in HTTP adapter for the observability core."""

from __future__ import annotations

import argparse
import ipaddress
import json
import os
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any, Iterable

from .core import (MAX_BATCH_BYTES, MAX_PATH_CHARS, Envelope, EvidenceError,
                   ObservabilityError, ObservabilityStore, RetentionPolicy)


DEFAULT_MAX_AGE_MS = 7 * 24 * 60 * 60 * 1000
DEFAULT_MAX_EVENTS = 1_000_000
DEFAULT_MAX_DISK_BYTES = 4 * 1024 * 1024 * 1024
MAX_JSON_FILE_BYTES = 256 * 1024


def _read_bounded(path: str, maximum: int) -> bytes:
    if not isinstance(path, str) or not path or "\x00" in path or len(path) > MAX_PATH_CHARS:
        raise ObservabilityError("input path is invalid or too long")
    location = Path(path)
    try:
        stat = location.stat()
    except OSError as exc:
        raise ObservabilityError(f"cannot stat {location}: {exc}") from exc
    if not location.is_file():
        raise ObservabilityError(f"input is not a regular file: {location}")
    if stat.st_size > maximum:
        raise ObservabilityError(f"input exceeds {maximum} bytes")
    try:
        return location.read_bytes()
    except OSError as exc:
        raise ObservabilityError(f"cannot read {location}: {exc}") from exc


def make_handler(store: ObservabilityStore) -> type[BaseHTTPRequestHandler]:
    class Handler(BaseHTTPRequestHandler):
        server_version = "TarsiegeLocalObservability/1"

        def _json(self, status: int, body: dict[str, Any]) -> None:
            encoded = json.dumps(body, sort_keys=True, separators=(",", ":")).encode("utf-8")
            self.send_response(status)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(encoded)))
            self.end_headers()
            self.wfile.write(encoded)

        def do_GET(self) -> None:  # noqa: N802 - BaseHTTPRequestHandler API
            if self.path != "/health":
                self._json(404, {"error": "not found"})
                return
            self._json(200, {"status": "local-only", "production_ready": False})

        def do_POST(self) -> None:  # noqa: N802 - BaseHTTPRequestHandler API
            if self.path != "/v1/ingest":
                self._json(404, {"error": "not found"})
                return
            raw_length = self.headers.get("Content-Length")
            try:
                length = int(raw_length) if raw_length is not None else -1
            except ValueError:
                length = -1
            if not 0 <= length <= MAX_BATCH_BYTES:
                self._json(413, {"error": f"Content-Length must be in [0, {MAX_BATCH_BYTES}]"})
                return
            body = self.rfile.read(length)
            try:
                result = store.ingest_ndjson(body)
            except ObservabilityError as exc:
                self._json(400, {"error": str(exc)})
                return
            self._json(200, result.to_dict())

        def log_message(self, fmt: str, *args: Any) -> None:
            return

    return Handler


def create_server(store: ObservabilityStore, bind: str, port: int, *,
                  enable_http: bool, allow_unsafe_public_bind: bool = False
                  ) -> ThreadingHTTPServer:
    if not enable_http:
        raise ObservabilityError(
            "HTTP is disabled by default; pass the explicit local-development acknowledgement")
    try:
        address = ipaddress.ip_address(bind)
    except ValueError as exc:
        raise ObservabilityError("bind must be an IP literal; hostnames are not resolved") from exc
    if address.version != 4:
        raise ObservabilityError("this local adapter supports IPv4 literals only")
    if not address.is_loopback and not allow_unsafe_public_bind:
        raise ObservabilityError(
            "refusing non-loopback bind without --allow-unsafe-public-bind; this adapter "
            "has no authentication or TLS")
    if isinstance(port, bool) or not isinstance(port, int) or not 0 <= port <= 65535:
        raise ObservabilityError("port must be an integer in [0, 65535]")
    return ThreadingHTTPServer((str(address), port), make_handler(store))


def _policy(args: argparse.Namespace) -> RetentionPolicy:
    return RetentionPolicy(args.max_age_ms, args.max_events, args.max_disk_bytes)


def _parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="local-only Let Gravity Wait observability ingest; not a production service")
    parser.add_argument("--store", required=True)
    parser.add_argument("--max-age-ms", type=int, default=DEFAULT_MAX_AGE_MS)
    parser.add_argument("--max-events", type=int, default=DEFAULT_MAX_EVENTS)
    parser.add_argument("--max-disk-bytes", type=int, default=DEFAULT_MAX_DISK_BYTES)
    sub = parser.add_subparsers(dest="command", required=True)
    ingest = sub.add_parser("ingest")
    ingest.add_argument("path")
    correlation = sub.add_parser("correlate")
    correlation.add_argument("match_id")
    correlation.add_argument("correlation_id")
    correlation.add_argument("--limit", type=int, default=1000)
    rollup = sub.add_parser("rollup")
    rollup.add_argument("match_id")
    rollup.add_argument("metric_name")
    rollup.add_argument("--envelope", required=True)
    rollup.add_argument("--fraction", type=float, default=0.95)
    sub.add_parser("retain")
    serve = sub.add_parser("serve")
    serve.add_argument("--bind", default="127.0.0.1")
    serve.add_argument("--port", type=int, default=0)
    serve.add_argument("--enable-http", action="store_true",
                       help="acknowledge the unauthenticated local development adapter")
    serve.add_argument("--allow-unsafe-public-bind", action="store_true")
    return parser


def main(argv: Iterable[str] | None = None) -> int:
    args = _parser().parse_args(argv)
    try:
        store = ObservabilityStore(args.store, retention=_policy(args))
        if args.command == "ingest":
            result: Any = store.ingest_ndjson(_read_bounded(args.path, MAX_BATCH_BYTES))
            output = result.to_dict()
        elif args.command == "correlate":
            output = {"events": store.correlate(args.match_id, args.correlation_id,
                                                limit=args.limit)}
        elif args.command == "rollup":
            try:
                envelope_raw = json.loads(_read_bounded(
                    args.envelope, MAX_JSON_FILE_BYTES).decode("utf-8"))
                envelope = Envelope.from_dict(envelope_raw)
            except (UnicodeDecodeError, json.JSONDecodeError, EvidenceError) as exc:
                raise ObservabilityError(f"invalid evidence envelope: {exc}") from exc
            output = store.rollup_metric(args.match_id, args.metric_name, envelope,
                                         fraction=args.fraction)
        elif args.command == "retain":
            output = store.enforce_retention()
        else:
            server = create_server(
                store, args.bind, args.port, enable_http=args.enable_http,
                allow_unsafe_public_bind=args.allow_unsafe_public_bind)
            host, port = server.server_address
            print(f"local observability listening on {host}:{port}; "
                  "production_ready=false", file=sys.stderr)
            server.serve_forever()
            return 0
        print(json.dumps(output, sort_keys=True, separators=(",", ":")))
        return 0
    except (ObservabilityError, OSError) as exc:
        print(f"observability: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
