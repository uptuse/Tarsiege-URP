"""HTTP surface for the fake identity authority: a pure dispatcher plus a loopback daemon.

**THIS IS NOT AN IDENTITY PROVIDER.** `/v1/token/issue` mints a token for any subject
anyone names, with a signature anybody can forge (`adapters.py`). The daemon refuses to
bind anything but loopback and refuses to start at all without an explicit
acknowledgement flag, because the failure mode here is not "it breaks" — it is that it
works perfectly and authenticates nobody.

Note what is **not** here: connection approval. That lives in `approval.py` and runs on the
game server, where the slot table, the content hash and the protocol version already are.
This service issues, revokes, serves the revocation delta, and administers bans.

As in the registry, `handle_request` is a pure function of (method, path, body, principal),
so the entire wire contract is unit-tested without a socket.
"""

from __future__ import annotations

import argparse
import json
import sys
from dataclasses import dataclass
from http.server import BaseHTTPRequestHandler, HTTPServer
from typing import Any

from .adapters import UnsafeLocalTagAdapter
from .authority import (
    GLOBAL_SCOPE,
    ROLE_SERVICE_AUTHORITY,
    BanStore,
    Principal,
    RevocationList,
)
from .clock import Clock, SystemClock
from .reason_codes import IdentityError
from .tokens import MAX_CLOCK_SKEW_MS, FakeLocalIssuer, TokenValidator


MAX_REQUEST_BYTES = 4096
LOOPBACK_HOSTS = frozenset({"127.0.0.1", "::1", "localhost"})

# Reason code to HTTP status. As in the registry: without this table a caller cannot tell
# "you are wrong" from "the service is unwell", and retries the wrong one.
STATUS_BY_REASON: dict[str, int] = {
    "AUTHZ_PRINCIPAL_UNKNOWN": 401,
    "AUTHZ_ROLE_INSUFFICIENT": 403,
    "AUTHZ_SCOPE_NOT_OWNED": 403,
    "AUTHZ_SELF_ACTION_FORBIDDEN": 403,
    "AUTHZ_BAN_NOT_FOUND": 404,
    "AUTHZ_BAN_ALREADY_LIFTED": 409,
    "IDENTITY_REVOCATION_STALE": 503,
    "IDENTITY_ADAPTER_NOT_PRODUCTION": 503,
    "IDENTITY_SLOT_TABLE_CLOSED": 503,
    "IDENTITY_SLOTS_EXHAUSTED": 503,
    "IDENTITY_ENDPOINT_UNKNOWN": 404,
}
DEFAULT_REJECTION_STATUS = 400


def canonical_json(value: Any) -> str:
    return json.dumps(value, sort_keys=True, separators=(",", ":"), ensure_ascii=True, allow_nan=False)


@dataclass(frozen=True)
class Response:
    status: int
    body: str

    @property
    def payload(self) -> Any:
        return json.loads(self.body)


class FakeAuthority:
    """The three stores plus a validator, wired together. Local scaffolding only."""

    def __init__(self, audience: str = "tarsiege-match", clock: Clock | None = None) -> None:
        self.clock = clock or SystemClock()
        self.adapter = UnsafeLocalTagAdapter()
        self.issuer = FakeLocalIssuer(self.clock, self.adapter)
        self.revocations = RevocationList(self.clock)
        self.bans = BanStore(self.clock)
        self.validator = TokenValidator(
            trusted_issuers={self.issuer.issuer_id: self.adapter},
            audience=audience,
            clock=self.clock,
        )
        self.audience = audience


def handle_request(
    authority: FakeAuthority, method: str, path: str, body: bytes, principal_id: str
) -> Response:
    """Route one request. Never raises for input reasons — it answers with a code."""
    try:
        if len(body) > MAX_REQUEST_BYTES:
            raise IdentityError(
                "AUTHZ_FIELD_OUT_OF_BOUNDS", f"body is {len(body)} bytes, limit is {MAX_REQUEST_BYTES}"
            )

        route = (method.upper(), path)
        if route == ("GET", "/v1/health"):
            return _ok({"ok": True, "authority": "fake-local", "production_ready": False})

        handlers = {
            ("POST", "/v1/token/issue"): _issue,
            ("POST", "/v1/token/introspect"): _introspect,
            ("POST", "/v1/token/revoke"): _revoke,
            ("POST", "/v1/revocations"): _revocation_delta,
            ("POST", "/v1/bans/issue"): _ban_issue,
            ("POST", "/v1/bans/lift"): _ban_lift,
            ("POST", "/v1/bans/list"): _ban_list,
        }
        handler = handlers.get(route)
        if handler is None:
            raise IdentityError("IDENTITY_ENDPOINT_UNKNOWN", f"no endpoint {method.upper()} {path}")

        return _ok(handler(authority, _decode_json(body), principal_id))

    except IdentityError as error:
        status = STATUS_BY_REASON.get(error.reason_code, DEFAULT_REJECTION_STATUS)
        return Response(
            status,
            canonical_json(
                {"ok": False, "reason_code": error.reason_code, "detail": error.detail}
            ),
        )


def _ok(payload: dict[str, Any]) -> Response:
    return Response(200, canonical_json({"ok": True, **payload}))


def _decode_json(body: bytes) -> dict[str, Any]:
    try:
        value = json.loads(body.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", f"body is not UTF-8 JSON: {exc}") from None
    if not isinstance(value, dict) or any(not isinstance(k, str) for k in value):
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", "body must be a JSON object")
    return value


def _text(payload: dict[str, Any], key: str, default: str | None = None) -> str:
    value = payload.get(key, default)
    if not isinstance(value, str) or not value:
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", f"`{key}` must be a non-empty string")
    return value


def _integer(payload: dict[str, Any], key: str, default: int | None = None) -> int:
    value = payload.get(key, default)
    if isinstance(value, bool) or not isinstance(value, int):
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", f"`{key}` must be an integer")
    return value


def _reject_unknown(payload: dict[str, Any], allowed: frozenset[str]) -> None:
    unknown = sorted(set(payload) - allowed)
    if unknown:
        raise IdentityError(
            "AUTHZ_FIELD_OUT_OF_BOUNDS",
            f"undefined field(s): {', '.join(unknown)}")


# ---------------------------------------------------------------------------------
# Endpoints.
# ---------------------------------------------------------------------------------


def _issue(authority: FakeAuthority, payload: dict[str, Any], principal_id: str) -> dict[str, Any]:
    """Mints a token for whoever is named. No verification. See the module docstring."""
    _reject_unknown(payload, frozenset({"subject", "audience", "lifetime_ms", "scopes"}))
    scopes = payload.get("scopes", ["play"])
    if not isinstance(scopes, list) or any(not isinstance(s, str) for s in scopes):
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", "`scopes` must be a list of strings")
    token = authority.issuer.issue(
        subject=_text(payload, "subject"),
        audience=_text(payload, "audience", authority.audience),
        lifetime_ms=_integer(payload, "lifetime_ms", 3_600_000),
        scopes=tuple(sorted(scopes)),
    )
    return {"token": token, "warning": "UNVERIFIED FAKE AUTHORITY — the tag is forgeable by anyone"}


def _introspect(authority: FakeAuthority, payload: dict[str, Any], principal_id: str) -> dict[str, Any]:
    """Debugging aid. A real deployment must not expose this: the precise reason is an oracle."""
    _reject_unknown(payload, frozenset({"token"}))
    try:
        validated = authority.validator.validate(
            payload.get("token"), required_scope=None, revocations=authority.revocations.snapshot()
        )
    except IdentityError as error:
        return {"valid": False, "audit_reason": error.reason_code, "detail": error.detail}
    return {
        "valid": True,
        "issuer": validated.issuer,
        "token_id": validated.token_id,
        "expires_at_ms": validated.expires_at_ms,
        "scopes": sorted(validated.scopes),
        # `subject` deliberately omitted: an introspection endpoint that returns the account
        # for any token turns a stolen token into an account lookup.
    }


def _revoke(authority: FakeAuthority, payload: dict[str, Any], principal_id: str) -> dict[str, Any]:
    _reject_unknown(payload, frozenset({"token_id", "not_after_ms"}))
    entry = authority.revocations.revoke(
        _text(payload, "token_id"), _integer(payload, "not_after_ms")
    )
    return {"token_id": entry.token_id, "epoch": entry.epoch, "not_after_ms": entry.not_after_ms}


def _revocation_delta(authority: FakeAuthority, payload: dict[str, Any], principal_id: str) -> dict[str, Any]:
    """What a game server polls. `as_of_ms` is what lets the server fail closed when stale."""
    _reject_unknown(payload, frozenset({"since_epoch"}))
    since = _integer(payload, "since_epoch", 0)
    entries = authority.revocations.delta(since)
    return {
        "as_of_ms": authority.clock.now_ms(),
        "epoch": authority.revocations.epoch,
        "count": len(entries),
        "revocations": [
            {"token_id": e.token_id, "epoch": e.epoch, "not_after_ms": e.not_after_ms} for e in entries
        ],
    }


def _note(payload: dict[str, Any]) -> str:
    """Rejected rather than coerced. A silently dropped note is a ban with no stated reason."""
    note = payload.get("note", "")
    if not isinstance(note, str):
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", "`note` must be a string")
    return note


def _ban_issue(authority: FakeAuthority, payload: dict[str, Any], principal_id: str) -> dict[str, Any]:
    _reject_unknown(payload, frozenset({"subject", "scope", "expires_at_ms", "note"}))
    expires = payload.get("expires_at_ms")
    if expires is not None and (isinstance(expires, bool) or not isinstance(expires, int)):
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", "`expires_at_ms` must be an integer or null")
    record = authority.bans.issue(
        principal_id=principal_id,
        subject=_text(payload, "subject"),
        scope=_text(payload, "scope", GLOBAL_SCOPE),
        expires_at_ms=expires,
        note=_note(payload),
    )
    return {"ban_id": record.ban_id, "scope": record.scope, "expires_at_ms": record.expires_at_ms}


def _ban_lift(authority: FakeAuthority, payload: dict[str, Any], principal_id: str) -> dict[str, Any]:
    _reject_unknown(payload, frozenset({"ban_id", "note"}))
    lift = authority.bans.lift(
        principal_id=principal_id,
        ban_id=_text(payload, "ban_id"),
        note=_note(payload),
    )
    return {"ban_id": lift.ban_id, "lifted_at_ms": lift.lifted_at_ms}


def _ban_list(authority: FakeAuthority, payload: dict[str, Any], principal_id: str) -> dict[str, Any]:
    _reject_unknown(payload, frozenset({"subject", "scopes"}))
    subject = _text(payload, "subject")
    scopes = payload.get("scopes", [GLOBAL_SCOPE])
    if not isinstance(scopes, list) or any(not isinstance(s, str) for s in scopes):
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", "`scopes` must be a list of strings")
    records = authority.bans.active_bans(subject, scopes)
    return {
        "count": len(records),
        "bans": [
            {
                "ban_id": r.ban_id, "scope": r.scope, "issued_by": r.issued_by,
                "issued_at_ms": r.issued_at_ms, "expires_at_ms": r.expires_at_ms, "note": r.note,
            }
            for r in records
        ],
    }


# ---------------------------------------------------------------------------------
# The loopback daemon.
# ---------------------------------------------------------------------------------


class _Handler(BaseHTTPRequestHandler):
    server_version = "TarsiegeFakeIdentity/1"
    authority: FakeAuthority

    def do_GET(self) -> None:  # noqa: N802
        self._dispatch("GET", b"{}")

    def do_POST(self) -> None:  # noqa: N802
        try:
            length = int(self.headers.get("Content-Length", "0"))
        except ValueError:
            length = -1
        if length < 0 or length > MAX_REQUEST_BYTES:
            self._respond(Response(400, canonical_json(
                {"ok": False, "reason_code": "AUTHZ_FIELD_OUT_OF_BOUNDS",
                 "detail": "Content-Length missing, negative or over limit"}
            )))
            return
        self._dispatch("POST", self.rfile.read(length))

    def _dispatch(self, method: str, body: bytes) -> None:
        # THIS IS NOT AUTHENTICATION. The principal is whatever the caller says it is, and
        # the header is trivially set by anyone who can reach the port. It exists so the
        # authorization model in `authority.py` has a principal to authorize; supplying a
        # principal that is actually authenticated is the deployment's job.
        principal = self.headers.get("X-Principal-Id", "") or "unauthenticated"
        self._respond(handle_request(self.authority, method, self.path, body, principal))

    def _respond(self, response: Response) -> None:
        encoded = response.body.encode("utf-8")
        self.send_response(response.status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(encoded)))
        self.end_headers()
        self.wfile.write(encoded)

    def log_message(self, fmt: str, *args: Any) -> None:
        sys.stderr.write("[identity] " + (fmt % args) + "\n")


def serve(authority: FakeAuthority, host: str, port: int) -> HTTPServer:
    if host not in LOOPBACK_HOSTS:
        raise ValueError(
            f"refusing to bind {host}: this is a FAKE authority with a forgeable signature and no "
            "caller authentication. Loopback only. See docs/IDENTITY_BOUNDARY.md."
        )
    handler = type("_BoundHandler", (_Handler,), {"authority": authority})
    return HTTPServer((host, port), handler)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        prog="identity",
        description="Let Gravity Wait FAKE local identity authority. Forgeable tokens, no authentication.",
    )
    parser.add_argument("--host", default="127.0.0.1", help="loopback only (default: 127.0.0.1)")
    parser.add_argument("--port", type=int, default=8478)
    parser.add_argument("--audience", default="tarsiege-match")
    parser.add_argument(
        "--authority-principal", default="local-authority",
        help="principal registered with the service-authority role at startup",
    )
    parser.add_argument(
        "--i-understand-this-is-a-fake-authority", action="store_true",
        help="required: acknowledges that tokens from this service are forgeable by anyone",
    )
    args = parser.parse_args(argv)

    if not args.i_understand_this_is_a_fake_authority:
        sys.stderr.write(
            "[identity] refusing to start. This service issues forgeable tokens and authenticates\n"
            "[identity] nobody. Pass --i-understand-this-is-a-fake-authority to run it locally.\n"
        )
        return 2

    try:
        authority = FakeAuthority(audience=args.audience, clock=SystemClock())
        authority.bans.register_principal(
            Principal(principal_id=args.authority_principal, role=ROLE_SERVICE_AUTHORITY)
        )
        httpd = serve(authority, args.host, args.port)
    except (ValueError, IdentityError) as exc:
        # Exit 2 for "could not run", matching Tools/check-simulation-boundary.sh.
        sys.stderr.write(f"[identity] {exc}\n")
        return 2

    sys.stderr.write(
        f"[identity] listening on http://{args.host}:{args.port} audience={args.audience}\n"
        "[identity] FAKE AUTHORITY: signatures are forgeable, callers are unauthenticated,\n"
        "[identity] and clock skew tolerance is "
        f"{MAX_CLOCK_SKEW_MS} ms. NOT A DEPLOYMENT.\n"
    )
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        httpd.server_close()
    return 0
