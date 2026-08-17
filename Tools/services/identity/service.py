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

from pathlib import Path

from .adapters import Ed25519SignatureAdapter, UnsafeLocalTagAdapter
from .authority import (
    GLOBAL_SCOPE,
    ROLE_SERVICE_AUTHORITY,
    BanStore,
    Principal,
    RevocationList,
)
from .clock import Clock, SystemClock
from .keys import MIN_ROTATION_OVERLAP_MS, KeyManagementError, Keyring, KeyStore
from .persistence import Journal, load_stores
from .reason_codes import IdentityError
from .tokens import MAX_CLOCK_SKEW_MS, FakeLocalIssuer, TokenIssuer, TokenValidator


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

    keyring = None
    """No keys at all. `/v1/keys` answers with a refusal rather than an empty document —
    an empty key list and "this authority has no keys" look identical to a poller, and one
    of them is a service worth retrying."""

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

    def readiness(self) -> dict[str, Any]:
        return {
            "authority": "fake-local",
            "production_ready": False,
            "signing": "none — keyless SHA-256 tag, forgeable by anyone",
            "verification": "none",
            "persistent": False,
        }


class TokenAuthority:
    """The real one: an Ed25519 keyring, a real issuer, and stores that survive a restart.

    Everything structural is shared with `FakeAuthority` — same stores, same validator,
    same endpoints — because the boundary was never the fake part. What changes is that
    the adapter holds keys, so a token it mints can be verified by a community server that
    holds only public halves and can never mint one back.

    **What is still missing, and is a deployment's job rather than this class's:** callers
    are unauthenticated (the principal is a header), and there is no transport security.
    Those are named in `docs/IDENTITY_BOUNDARY.md` §10 and the daemon still refuses to bind
    anything but loopback because of them.
    """

    def __init__(
        self,
        keyring: Keyring,
        audience: str = "tarsiege-match",
        clock: Clock | None = None,
        journal: Journal | None = None,
        require_production_signer: bool = True,
        issuer_id: str = "tarsiege-identity",
    ) -> None:
        self.clock = clock or SystemClock()
        self.keyring = keyring
        self.adapter = Ed25519SignatureAdapter(keyring=keyring)
        self.issuer = TokenIssuer(
            self.clock, self.adapter, issuer_id=issuer_id,
            require_production_signer=require_production_signer,
        )
        if journal is not None:
            self.revocations, self.bans = load_stores(journal, self.clock)
        else:
            self.revocations, self.bans = RevocationList(self.clock), BanStore(self.clock)
        self.journal = journal
        self.validator = TokenValidator(
            trusted_issuers={self.issuer.issuer_id: self.adapter},
            audience=audience,
            clock=self.clock,
        )
        self.audience = audience

    def readiness(self) -> dict[str, Any]:
        return {
            "authority": self.issuer.issuer_id,
            "production_ready": self.adapter.production_ready,
            "signing": self.adapter.backend.name,
            "production_signing": self.adapter.production_ready_signing,
            "verification": self.adapter.algorithm,
            "persistent": self.journal is not None,
            "rotation_overdue": self.keyring.is_rotation_overdue(),
        }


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
            return _ok(authority.readiness())
        if route == ("GET", "/v1/keys"):
            # Deliberately unauthenticated: this document is public by construction. It
            # contains only public keys, and every game server needs it before it can
            # verify anybody — gating it behind a credential would mean a server must
            # authenticate to learn how to authenticate.
            return _ok(_key_document(authority))

        handlers = {
            ("POST", "/v1/token/issue"): _issue,
            ("POST", "/v1/keys/rotate"): _keys_rotate,
            ("POST", "/v1/keys/revoke"): _keys_revoke,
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


def _require_service_authority(authority: Any, principal_id: str) -> Principal:
    """Key administration is a service-authority act, and only that.

    A server operator may not rotate or revoke the signing key: those keys sign for every
    server, and revoking one disconnects every player everywhere. It is the same argument
    that stops an operator issuing a global ban (`authority.py`), applied to the sharper
    instrument.
    """
    principal = authority.bans._principals.get(principal_id)  # noqa: SLF001 - same trust domain
    if principal is None:
        raise IdentityError("AUTHZ_PRINCIPAL_UNKNOWN", f"`{principal_id}` is not registered")
    if principal.role != ROLE_SERVICE_AUTHORITY:
        raise IdentityError(
            "AUTHZ_ROLE_INSUFFICIENT",
            "rotating or revoking a signing key affects every server and every live token; "
            "only a service authority may do it",
        )
    return principal


def _keyring_of(authority: Any) -> Any:
    keyring = getattr(authority, "keyring", None)
    if keyring is None:
        raise IdentityError(
            "IDENTITY_ADAPTER_NOT_PRODUCTION",
            "this authority holds no signing keys — it is the fake local one, whose tag is a "
            "keyless SHA-256. There is nothing to distribute or rotate.",
        )
    return keyring


def _key_document(authority: Any) -> dict[str, Any]:
    try:
        return {"document": _keyring_of(authority).public_document()}
    except KeyManagementError as exc:
        raise IdentityError("IDENTITY_ADAPTER_NOT_PRODUCTION", str(exc)) from None


def _keys_rotate(authority: Any, payload: dict[str, Any], principal_id: str) -> dict[str, Any]:
    _reject_unknown(payload, frozenset({"overlap_ms"}))
    _require_service_authority(authority, principal_id)
    keyring = _keyring_of(authority)
    try:
        key = keyring.rotate(_integer(payload, "overlap_ms", MIN_ROTATION_OVERLAP_MS))
    except KeyManagementError as exc:
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", str(exc)) from None
    return {"active_kid": key.kid, "keys": len(keyring.keys())}


def _keys_revoke(authority: Any, payload: dict[str, Any], principal_id: str) -> dict[str, Any]:
    """Kill a signing key now. Every token it signed dies — that is the intended cost."""
    _reject_unknown(payload, frozenset({"kid"}))
    _require_service_authority(authority, principal_id)
    keyring = _keyring_of(authority)
    try:
        revoked = keyring.revoke(_text(payload, "kid"))
    except KeyManagementError as exc:
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", str(exc)) from None
    return {
        "kid": revoked.kid,
        "revoked_at_ms": revoked.revoked_at_ms,
        "warning": "every token signed by this key is now invalid; holders must re-authenticate",
    }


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


def _open_real_authority(args: Any, journal: Journal | None) -> TokenAuthority:
    """Load or create the keyring, then build the authority around it.

    Generating a key on first run rather than refusing is deliberate: the alternative is a
    separate keygen command that everyone runs with the wrong umask once. `KeyStore` owns
    the permissions, and it re-checks them on every load.
    """
    store = KeyStore(Path(args.key_dir))
    clock = SystemClock()
    try:
        keyring = store.load(clock)
    except KeyManagementError as exc:
        if "no keyring at" not in str(exc):
            raise  # a permissions failure or a corrupt file must not be papered over
        keyring = Keyring(clock)
        keyring.generate()
        store.save(keyring)
        sys.stderr.write(f"[identity] generated a new signing key in {args.key_dir}\n")

    authority = TokenAuthority(
        keyring=keyring,
        audience=args.audience,
        clock=clock,
        journal=journal,
        require_production_signer=not args.allow_unvetted_signer,
    )
    if keyring.is_rotation_overdue():
        sys.stderr.write(
            "[identity] WARNING: the active signing key is past its intended lifetime. "
            "POST /v1/keys/rotate.\n"
        )
    return authority


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        prog="identity",
        description="Tarsiege FAKE local identity authority. Forgeable tokens, no authentication.",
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
        help="required in fake mode: acknowledges that tokens are forgeable by anyone",
    )
    parser.add_argument(
        "--key-dir", default=None, metavar="DIR",
        help="run a REAL Ed25519 authority keyed from DIR (created on first run, mode 0700). "
             "Without this the service runs the fake, forgeable local authority.",
    )
    parser.add_argument(
        "--journal", default=None, metavar="FILE",
        help="append-only journal so bans and revocations survive a restart. Without it they "
             "are in memory, and a restart forgets every ban.",
    )
    parser.add_argument(
        "--allow-unvetted-signer", action="store_true",
        help="permit signing with the pure-Python Ed25519 fallback when OpenSSL is absent. It "
             "cannot promise constant time, so this is a deliberate acceptance, not a default.",
    )
    args = parser.parse_args(argv)

    real_mode = args.key_dir is not None
    if not real_mode and not args.i_understand_this_is_a_fake_authority:
        sys.stderr.write(
            "[identity] refusing to start. This service issues forgeable tokens and authenticates\n"
            "[identity] nobody. Pass --i-understand-this-is-a-fake-authority to run it locally,\n"
            "[identity] or --key-dir DIR to run a real Ed25519 authority.\n"
        )
        return 2

    try:
        journal = Journal(Path(args.journal)) if args.journal else None
        if real_mode:
            authority = _open_real_authority(args, journal)
        else:
            authority = FakeAuthority(audience=args.audience, clock=SystemClock())
        authority.bans.register_principal(
            Principal(principal_id=args.authority_principal, role=ROLE_SERVICE_AUTHORITY)
        )
        httpd = serve(authority, args.host, args.port)
    except (ValueError, IdentityError, KeyManagementError, OSError) as exc:
        # Exit 2 for "could not run", matching Tools/check-simulation-boundary.sh.
        sys.stderr.write(f"[identity] {exc}\n")
        return 2

    readiness = authority.readiness()
    sys.stderr.write(
        f"[identity] listening on http://{args.host}:{args.port} audience={args.audience}\n"
        f"[identity] authority={readiness['authority']} signing={readiness['signing']} "
        f"persistent={readiness['persistent']}\n"
    )
    if not readiness["production_ready"]:
        sys.stderr.write(
            "[identity] FAKE AUTHORITY: signatures are forgeable, callers are unauthenticated,\n"
            f"[identity] and clock skew tolerance is {MAX_CLOCK_SKEW_MS} ms. NOT A DEPLOYMENT.\n"
        )
    else:
        # Said even in real mode, because these two gaps are what still stand between this
        # and a deployment, and a service that only warns when it is fake trains its
        # operator to read a quiet startup as "all clear".
        sys.stderr.write(
            "[identity] REAL signing keys. Still missing before this faces the internet:\n"
            "[identity]   * caller authentication — the principal is an X-Principal-Id header\n"
            "[identity]   * transport security — put TLS termination in front of it\n"
            "[identity] Loopback-only bind is what currently stands in for both.\n"
        )
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        httpd.server_close()
    return 0
