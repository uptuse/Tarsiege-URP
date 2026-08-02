"""The discovery wire contract: field bounds, parsing, reason codes, canonical JSON.

Every value that crosses the socket is parsed here and nowhere else, so the bounds are
one table rather than an assumption repeated at each call site. §C16 states the rule for
the gameplay transport — "network callbacks only validate, parse, and enqueue bounded
data" — and a discovery endpoint has no reason to be laxer than the thing it advertises.

Three parsing decisions worth stating, because each one is a hole if reversed:

  * **Unknown keys are rejected, never ignored.** A tolerant parser is how an
    `owner_account` field ends up in a server advertisement two years from now without
    anyone deciding to put it there. §C8's "identity is never a path, a name, or an
    incidental hash" has an analogue here: a discovery record carries server facts, and
    the parser is what makes that structural instead of cultural.
  * **`bool` is checked before `int`.** `isinstance(True, int)` is `True` in Python, so
    an unguarded integer check accepts `true` for `port` and stores 1.
  * **Sizes are bounded before content is examined.** An unbounded string is a memory
    bug wearing a validation error's clothes.
"""

from __future__ import annotations

import json
import re
from dataclasses import dataclass
from typing import Any


DISCOVERY_SCHEMA_VERSION = 1

# ---------------------------------------------------------------------------------
# Bounds. Mirrored in docs/DISCOVERY_PROTOCOL.md §"Field bounds"; the test suite asserts
# the two agree by construction, because a bounds table that drifts from its parser is
# worse than no table at all.
# ---------------------------------------------------------------------------------

MAX_REQUEST_BYTES = 4096
MAX_SERVER_ID_LEN = 64
MIN_SERVER_ID_LEN = 8
MAX_ADDRESS_LEN = 255
MAX_NAME_LEN = 48
MAX_REGION_LEN = 16
MAX_MAP_ID_LEN = 32
MAX_BUILD_ID_LEN = 32
MAX_OWNER_FINGERPRINT_LEN = 128
MAX_PLAYERS_CEILING = 255
MAX_LIST_LIMIT = 200
DEFAULT_LIST_LIMIT = 100
CONTENT_HASH_HEX_LEN = 64  # ContentHash256 is four ulongs, printed as 4 x 16 hex digits.
MIN_PROTOCOL_VERSION = 1
MAX_PROTOCOL_VERSION = 65535  # ushort, matching SimulationProtocol.Version's type.
MIN_PORT = 1
MAX_PORT = 65535

_TOKEN_RE = re.compile(r"\A[A-Za-z0-9._-]+\Z")
# IPv6 literals carry colons and IPv4 carries dots; neither carries a scheme, a path or a
# port, because the port is its own field. Nothing here resolves or dials the address.
_ADDRESS_RE = re.compile(r"\A[A-Za-z0-9._:\-\[\]]+\Z")
_HEX64_RE = re.compile(r"\A[0-9a-f]{64}\Z")
_PRINTABLE_ASCII_RE = re.compile(r"\A[ -~]*\Z")

# Addresses that are syntactically fine and can never be dialled by anyone else. A server
# advertising one of these has misread its own bind address for its public address, which
# is a common and silent misconfiguration.
UNROUTABLE_ADDRESSES = frozenset({"0.0.0.0", "::", "[::]", ""})
LOOPBACK_ADDRESSES = frozenset({"127.0.0.1", "localhost", "::1", "[::1]"})


# ---------------------------------------------------------------------------------
# Reason codes.
#
# §C13 requires every rejection to carry a machine-readable reason. The §C13 registry
# itself (`Tools/boundary/a2/reason-codes.tsv`) is bundle E3's to create and does not
# exist yet; this table is the discovery lane's contribution to it, kept importable so
# that E3 can generate rows from code rather than transcribing them.
# ---------------------------------------------------------------------------------

REASON_CODES: dict[str, str] = {
    "DISCOVERY_MALFORMED": "Payload was not a JSON object, or a field had the wrong type.",
    "DISCOVERY_TOO_LARGE": "Request body exceeded MAX_REQUEST_BYTES.",
    "DISCOVERY_SCHEMA_UNSUPPORTED": "Payload `schema` is not a version this registry speaks.",
    "DISCOVERY_FIELD_MISSING": "A required field was absent.",
    "DISCOVERY_FIELD_UNKNOWN": "Payload carried a field this schema does not define.",
    "DISCOVERY_FIELD_OUT_OF_BOUNDS": "A field was present and well typed but outside its declared bound.",
    "DISCOVERY_ADDRESS_NOT_ROUTABLE": "Advertised address can never be dialled by a remote client.",
    "DISCOVERY_NOT_DEDICATED": "Listen host advertised itself; §C11 makes host mode test-only.",
    "DISCOVERY_OWNER_MISMATCH": "server_id is already bound to a different owner fingerprint.",
    "DISCOVERY_RATE_LIMITED": "Heartbeat arrived sooner than min_heartbeat_interval_ms.",
    "DISCOVERY_REGISTRY_FULL": "Registry is at max_entries and the server_id is not already registered.",
    "DISCOVERY_UNKNOWN_SERVER": "Deregistration named a server_id the registry does not hold.",
    "DISCOVERY_ENDPOINT_UNKNOWN": "No such method/path pair in this schema version.",
}


class DiscoveryError(ValueError):
    """A rejection carrying a registered §C13 reason code.

    Raised, never returned, so that a parse path cannot fall through to a success value
    by forgetting to check one. The transport turns it into a rejection envelope.
    """

    def __init__(self, reason_code: str, detail: str) -> None:
        if reason_code not in REASON_CODES:
            raise AssertionError(f"unregistered discovery reason code: {reason_code}")
        super().__init__(f"{reason_code}: {detail}")
        self.reason_code = reason_code
        self.detail = detail


def canonical_json(value: Any) -> str:
    """One JSON spelling, so responses are byte-comparable in tests and in captures.

    `allow_nan=False` matters: Python emits bare `NaN`/`Infinity` by default, which is
    not JSON and which no other language's parser accepts.
    """
    return json.dumps(
        value, sort_keys=True, separators=(",", ":"), ensure_ascii=True, allow_nan=False
    )


# ---------------------------------------------------------------------------------
# Field readers.
# ---------------------------------------------------------------------------------


def _require_object(payload: Any, label: str) -> dict[str, Any]:
    if not isinstance(payload, dict):
        raise DiscoveryError("DISCOVERY_MALFORMED", f"{label} must be a JSON object")
    for key in payload:
        if not isinstance(key, str):
            raise DiscoveryError("DISCOVERY_MALFORMED", f"{label} has a non-string key")
    return payload


def _reject_unknown(payload: dict[str, Any], allowed: frozenset[str], label: str) -> None:
    unknown = sorted(set(payload) - allowed)
    if unknown:
        raise DiscoveryError(
            "DISCOVERY_FIELD_UNKNOWN", f"{label} carries undefined field(s): {', '.join(unknown)}"
        )


def _read_present(payload: dict[str, Any], key: str) -> Any:
    if key not in payload:
        raise DiscoveryError("DISCOVERY_FIELD_MISSING", f"missing required field `{key}`")
    return payload[key]


def read_int(payload: dict[str, Any], key: str, low: int, high: int, default: int | None = None) -> int:
    if key not in payload:
        if default is None:
            raise DiscoveryError("DISCOVERY_FIELD_MISSING", f"missing required field `{key}`")
        return default
    value = payload[key]
    if isinstance(value, bool) or not isinstance(value, int):
        raise DiscoveryError("DISCOVERY_MALFORMED", f"`{key}` must be an integer")
    if value < low or value > high:
        raise DiscoveryError(
            "DISCOVERY_FIELD_OUT_OF_BOUNDS", f"`{key}` must be in [{low}, {high}], got {value}"
        )
    return value


def read_bool(payload: dict[str, Any], key: str, default: bool | None = None) -> bool:
    if key not in payload:
        if default is None:
            raise DiscoveryError("DISCOVERY_FIELD_MISSING", f"missing required field `{key}`")
        return default
    value = payload[key]
    if not isinstance(value, bool):
        raise DiscoveryError("DISCOVERY_MALFORMED", f"`{key}` must be a boolean")
    return value


def read_token(
    payload: dict[str, Any],
    key: str,
    max_len: int,
    min_len: int = 1,
    default: str | None = None,
) -> str:
    """A conservative identifier: ASCII alphanumerics plus `.`, `_` and `-`.

    §C8: "Identity is never a path, a name, or an incidental prefab hash." `map_id` and
    `build_id` are read with this reader precisely so a path cannot be advertised as an
    identity — a slash does not parse.
    """
    if key not in payload:
        if default is None:
            raise DiscoveryError("DISCOVERY_FIELD_MISSING", f"missing required field `{key}`")
        return default
    value = payload[key]
    if not isinstance(value, str):
        raise DiscoveryError("DISCOVERY_MALFORMED", f"`{key}` must be a string")
    if len(value) > max_len or len(value) < min_len:
        raise DiscoveryError(
            "DISCOVERY_FIELD_OUT_OF_BOUNDS",
            f"`{key}` length must be in [{min_len}, {max_len}], got {len(value)}",
        )
    if not _TOKEN_RE.match(value):
        raise DiscoveryError(
            "DISCOVERY_FIELD_OUT_OF_BOUNDS", f"`{key}` may only contain [A-Za-z0-9._-]"
        )
    return value


def read_text(payload: dict[str, Any], key: str, max_len: int, default: str | None = None) -> str:
    """Free-form display text: printable ASCII only, length bounded.

    Printable-ASCII-only is a deliberate narrowing of what a server browser can render.
    It costs non-Latin server names and it buys a display surface that cannot carry
    control characters, terminal escapes, or bidirectional overrides into a client's UI.
    Widening it is a protocol change and needs the client-side sanitizer to exist first.
    """
    if key not in payload:
        if default is None:
            raise DiscoveryError("DISCOVERY_FIELD_MISSING", f"missing required field `{key}`")
        return default
    value = payload[key]
    if not isinstance(value, str):
        raise DiscoveryError("DISCOVERY_MALFORMED", f"`{key}` must be a string")
    if len(value) > max_len:
        raise DiscoveryError(
            "DISCOVERY_FIELD_OUT_OF_BOUNDS", f"`{key}` length must be <= {max_len}, got {len(value)}"
        )
    if not _PRINTABLE_ASCII_RE.match(value):
        raise DiscoveryError(
            "DISCOVERY_FIELD_OUT_OF_BOUNDS", f"`{key}` must be printable ASCII (0x20-0x7E)"
        )
    return value


def read_content_hash(payload: dict[str, Any], key: str) -> str:
    """`SimulationContentHash` as text: exactly 64 lowercase hex digits.

    `ContentHash256.ToString()` is `$"{A:x16}{B:x16}{C:x16}{D:x16}"` — lowercase, fixed
    width, no separators. Accepting uppercase here would make two spellings of one hash
    compare unequal in a dictionary lookup, which reads as a compatibility bug on a
    client that happened to upper-case it.
    """
    value = _read_present(payload, key)
    if not isinstance(value, str):
        raise DiscoveryError("DISCOVERY_MALFORMED", f"`{key}` must be a string")
    if not _HEX64_RE.match(value):
        raise DiscoveryError(
            "DISCOVERY_FIELD_OUT_OF_BOUNDS",
            f"`{key}` must be {CONTENT_HASH_HEX_LEN} lowercase hex digits",
        )
    return value


def read_address(payload: dict[str, Any], key: str) -> str:
    value = _read_present(payload, key)
    if not isinstance(value, str):
        raise DiscoveryError("DISCOVERY_MALFORMED", f"`{key}` must be a string")
    if len(value) > MAX_ADDRESS_LEN:
        raise DiscoveryError(
            "DISCOVERY_FIELD_OUT_OF_BOUNDS", f"`{key}` length must be <= {MAX_ADDRESS_LEN}"
        )
    if value in UNROUTABLE_ADDRESSES:
        raise DiscoveryError(
            "DISCOVERY_ADDRESS_NOT_ROUTABLE",
            f"`{value}` is a bind address, not a dialable address",
        )
    if not _ADDRESS_RE.match(value):
        raise DiscoveryError(
            "DISCOVERY_FIELD_OUT_OF_BOUNDS",
            f"`{key}` may only contain [A-Za-z0-9._:-] and brackets; no scheme, no path, no port",
        )
    return value


def read_schema(payload: dict[str, Any]) -> int:
    value = read_int(payload, "schema", 1, 65535)
    if value != DISCOVERY_SCHEMA_VERSION:
        raise DiscoveryError(
            "DISCOVERY_SCHEMA_UNSUPPORTED",
            f"this registry speaks schema {DISCOVERY_SCHEMA_VERSION}, got {value}",
        )
    return value


# ---------------------------------------------------------------------------------
# Parsed shapes.
# ---------------------------------------------------------------------------------

HEARTBEAT_FIELDS = frozenset(
    {
        "schema",
        "server_id",
        "address",
        "port",
        "protocol_version",
        "content_hash",
        "name",
        "region",
        "map_id",
        "build_id",
        "player_count",
        "max_players",
        "passworded",
        "dedicated",
    }
)

LIST_FIELDS = frozenset(
    {"schema", "protocol_version", "content_hash", "compatibility", "limit", "cursor"}
)

DEREGISTER_FIELDS = frozenset({"schema", "server_id"})

COMPATIBILITY_MODES = frozenset({"strict", "any"})


@dataclass(frozen=True)
class ServerAdvertisement:
    """One parsed heartbeat. Every field is inside its declared bound by construction."""

    server_id: str
    address: str
    port: int
    protocol_version: int
    content_hash: str
    name: str
    region: str
    map_id: str
    build_id: str
    player_count: int
    max_players: int
    passworded: bool
    dedicated: bool


@dataclass(frozen=True)
class ListQuery:
    """One parsed list request.

    `protocol_version` and `content_hash` are the client's own, not a filter expression.
    A client asks "what can I actually join", and §C8 answers it; a client cannot ask the
    registry to relax its own compatibility, only to annotate rather than filter
    (`compatibility: "any"`, which exists for operator dashboards).
    """

    protocol_version: int
    content_hash: str
    compatibility: str
    limit: int
    cursor: str | None


def parse_heartbeat(payload: Any) -> ServerAdvertisement:
    body = _require_object(payload, "heartbeat")
    read_schema(body)
    _reject_unknown(body, HEARTBEAT_FIELDS, "heartbeat")

    player_count = read_int(body, "player_count", 0, MAX_PLAYERS_CEILING)
    max_players = read_int(body, "max_players", 1, MAX_PLAYERS_CEILING)
    if player_count > max_players:
        raise DiscoveryError(
            "DISCOVERY_FIELD_OUT_OF_BOUNDS",
            f"player_count {player_count} exceeds max_players {max_players}",
        )

    return ServerAdvertisement(
        server_id=read_token(body, "server_id", MAX_SERVER_ID_LEN, MIN_SERVER_ID_LEN),
        address=read_address(body, "address"),
        port=read_int(body, "port", MIN_PORT, MAX_PORT),
        protocol_version=read_int(
            body, "protocol_version", MIN_PROTOCOL_VERSION, MAX_PROTOCOL_VERSION
        ),
        content_hash=read_content_hash(body, "content_hash"),
        name=read_text(body, "name", MAX_NAME_LEN, default=""),
        region=read_token(body, "region", MAX_REGION_LEN, default="unknown"),
        map_id=read_token(body, "map_id", MAX_MAP_ID_LEN),
        build_id=read_token(body, "build_id", MAX_BUILD_ID_LEN),
        player_count=player_count,
        max_players=max_players,
        passworded=read_bool(body, "passworded", default=False),
        dedicated=read_bool(body, "dedicated", default=True),
    )


def parse_list_query(payload: Any) -> ListQuery:
    body = _require_object(payload, "list query")
    read_schema(body)
    _reject_unknown(body, LIST_FIELDS, "list query")

    compatibility = read_token(body, "compatibility", 8, default="strict")
    if compatibility not in COMPATIBILITY_MODES:
        raise DiscoveryError(
            "DISCOVERY_FIELD_OUT_OF_BOUNDS",
            f"`compatibility` must be one of {sorted(COMPATIBILITY_MODES)}",
        )

    cursor: str | None = None
    if body.get("cursor") is not None:
        cursor = read_token(body, "cursor", MAX_SERVER_ID_LEN)

    return ListQuery(
        protocol_version=read_int(
            body, "protocol_version", MIN_PROTOCOL_VERSION, MAX_PROTOCOL_VERSION
        ),
        content_hash=read_content_hash(body, "content_hash"),
        compatibility=compatibility,
        limit=read_int(body, "limit", 1, MAX_LIST_LIMIT, default=DEFAULT_LIST_LIMIT),
        cursor=cursor,
    )


def parse_deregister(payload: Any) -> str:
    body = _require_object(payload, "deregister")
    read_schema(body)
    _reject_unknown(body, DEREGISTER_FIELDS, "deregister")
    return read_token(body, "server_id", MAX_SERVER_ID_LEN, MIN_SERVER_ID_LEN)


def parse_owner_fingerprint(value: Any) -> str:
    """The caller identity the transport supplies, never the payload.

    A registry with no caller authentication lets anyone overwrite anyone's listing by
    reusing their `server_id`. Binding a `server_id` to the first fingerprint that
    claimed it closes that at the core, and leaves exactly one thing for the deployment
    to supply: a fingerprint that is actually hard to forge. See
    `docs/DISCOVERY_PROTOCOL.md` §"Owner binding" — the binding is implemented, the
    authentication of the fingerprint is not.
    """
    if not isinstance(value, str) or not value:
        raise DiscoveryError("DISCOVERY_MALFORMED", "owner fingerprint must be a non-empty string")
    if len(value) > MAX_OWNER_FINGERPRINT_LEN:
        raise DiscoveryError(
            "DISCOVERY_FIELD_OUT_OF_BOUNDS",
            f"owner fingerprint length must be <= {MAX_OWNER_FINGERPRINT_LEN}",
        )
    if not _PRINTABLE_ASCII_RE.match(value):
        raise DiscoveryError(
            "DISCOVERY_FIELD_OUT_OF_BOUNDS", "owner fingerprint must be printable ASCII"
        )
    return value


def rejection_envelope(reason_code: str, detail: str) -> dict[str, Any]:
    if reason_code not in REASON_CODES:
        raise AssertionError(f"unregistered discovery reason code: {reason_code}")
    return {"schema": DISCOVERY_SCHEMA_VERSION, "ok": False, "reason_code": reason_code, "detail": detail}
