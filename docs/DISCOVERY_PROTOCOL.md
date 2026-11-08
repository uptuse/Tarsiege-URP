# Let Gravity Wait — Discovery Protocol (G1)

**Status:** local-testable service core. **Not a deployment.**
**Owner:** `Tools/services/registry/`. **Bundle:** G1 in [`MULTIPLAYER_E_G_EXECUTION_MAP.md`](MULTIPLAYER_E_G_EXECUTION_MAP.md) §6, lane N3 in §14.

This document is the wire contract between a Tarsiege dedicated server, a Tarsiege client,
and a server registry. `Tools/services/registry/` is its executable half; where the two
disagree, the tests decide, and `DocumentContractTests` in
`Tools/services/registry/test_service.py` fails the build rather than letting them drift —
every bound and every reason code below is read out of this file and compared to the parser.

**What exists:** heartbeat ingest, TTL eviction, owner binding, §C8 protocol and content
compatibility filtering, deterministic ordering and pagination, strict input bounds, a
stable JSON contract, and a loopback HTTP daemon for manual local use.

TTL uses one clock observation per operation and a process-local monotonic floor. If the
host wall clock steps backwards, the service does not resurrect an expired advertisement,
reduce its age, or extend its visibility; it continues from the greatest millisecond value
already observed. A restart still starts empty because there is no persistence.

**What does not exist, and is labelled as such everywhere it matters:** transport security,
caller authentication, persistence, reachability verification, multi-region placement, and
any provider integration. §"Not implemented" enumerates them. None of them are stubs that
silently succeed; the daemon refuses to bind a non-loopback interface rather than pretend.

---

## 1. Why a registry at all, and what it does not replace

`Assets/Scripts/Runtime/Net/ServerBookmarkStore.cs` is the direct-connect recents list, and
its own comment is straight about what it is: "a recents list … every row is somewhere this
machine really connected." It stays. It is the fallback when the registry is down, and it is
the only thing that works with no service at all.

A registry adds one thing a recents list cannot: servers this machine has never joined. It
does **not** add reachability, and it does not add trust. See §9.

---

## 2. Transport and framing

| | |
|---|---|
| Transport | HTTP/1.1, `Content-Type: application/json`, UTF-8 |
| Request body limit | `MAX_REQUEST_BYTES` bytes, enforced before parsing |
| Response encoding | canonical JSON — keys sorted, no insignificant whitespace, ASCII-escaped, `NaN`/`Infinity` rejected |
| Idempotence | every endpoint is idempotent; a repeated heartbeat is a refresh, a repeated deregister is `DISCOVERY_UNKNOWN_SERVER` |

Canonical encoding is not cosmetic. It makes a response byte-comparable in a test and in a
capture, which is the same discipline `Tools/boundary/a2/golden/protocol-vectors.tsv`
applies to the gameplay wire format.

Every request body carries `schema`. A mismatch is `DISCOVERY_SCHEMA_UNSUPPORTED`, never a
best-effort parse. Current version: `DISCOVERY_SCHEMA_VERSION`.

---

## 3. Endpoints

### `POST /v1/heartbeat` — register or refresh

```json
{
  "schema": 1,
  "server_id": "tarsiege-eu-01",
  "address": "203.0.113.10",
  "port": 7979,
  "protocol_version": 1,
  "content_hash": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
  "name": "Ember Ridge",
  "region": "eu-west",
  "map_id": "sandbox.01",
  "build_id": "2026.08.01-1",
  "player_count": 3,
  "max_players": 64,
  "passworded": false,
  "dedicated": true
}
```

`name`, `region`, `passworded` and `dedicated` are optional and default to `""`,
`"unknown"`, `false` and `true`. Everything else is required. **Any field not in this list
is rejected**, not ignored — see §5.

```json
{
  "schema": 1, "ok": true, "server_id": "tarsiege-eu-01", "now_ms": 1700000000000,
  "expires_at_ms": 1700000090000, "ttl_ms": 90000,
  "heartbeat_interval_ms": 30000, "min_heartbeat_interval_ms": 5000
}
```

The server is told the TTL and the interval rather than hardcoding them, so a registry can
change its cadence without a client release.

### `POST /v1/deregister` — graceful shutdown

`{"schema": 1, "server_id": "tarsiege-eu-01"}`. Optional: the TTL is the backstop for a
server that dies without saying so. Requires the owner fingerprint that registered the id.

### `POST /v1/list` — the server browser query

```json
{"schema": 1, "protocol_version": 1, "content_hash": "0123…", "compatibility": "strict", "limit": 100, "cursor": null}
```

`protocol_version` and `content_hash` are **the client's own values**, not a filter
expression. The client asks "what can I actually join"; §C8 answers it.

```json
{
  "schema": 1, "ok": true, "now_ms": 1700000000000, "compatibility": "strict",
  "count": 1, "truncated": false, "next_cursor": null,
  "servers": [{
    "server_id": "tarsiege-eu-01", "address": "203.0.113.10", "port": 7979,
    "name": "Ember Ridge", "region": "eu-west", "map_id": "sandbox.01",
    "build_id": "2026.08.01-1", "protocol_version": 1, "content_hash": "0123…",
    "player_count": 3, "max_players": 64, "passworded": false, "dedicated": true,
    "compatible": true, "reachability": "unverified", "verified_at_ms": null,
    "last_heartbeat_ms": 1700000000000, "expires_at_ms": 1700000090000, "age_ms": 0
  }]
}
```

The listing field set is frozen and asserted by test. It carries **server** facts only —
no player names, no account identifiers, no tokens, and not even the owner fingerprint.
That is the discovery half of the identity boundary; see [`IDENTITY_BOUNDARY.md`](IDENTITY_BOUNDARY.md).

### `GET /v1/stats`, `GET /v1/health`

Operational only. `stats` reports `live` (visible) separately from `retained` (rows still
in memory, expired or not), because conflating them hides an eviction that never runs.

---

## 4. Field bounds

Machine-checked: every row is compared against the constant of the same name in
`Tools/services/registry/protocol.py`, in both directions. A bound changed in one place and
not the other fails the suite.

| Constant | Value | Applies to |
|---|---|---|
| `DISCOVERY_SCHEMA_VERSION` | 1 | the `schema` field of every request |
| `MAX_REQUEST_BYTES` | 4096 | request body, enforced before parsing |
| `MIN_SERVER_ID_LEN` | 8 | `server_id` |
| `MAX_SERVER_ID_LEN` | 64 | `server_id`, `cursor` |
| `MAX_ADDRESS_LEN` | 255 | `address` |
| `MAX_NAME_LEN` | 48 | `name` |
| `MAX_REGION_LEN` | 16 | `region` |
| `MAX_MAP_ID_LEN` | 32 | `map_id` |
| `MAX_BUILD_ID_LEN` | 32 | `build_id` |
| `MAX_OWNER_FINGERPRINT_LEN` | 128 | transport-supplied caller identity |
| `MAX_PLAYERS_CEILING` | 255 | `player_count`, `max_players` |
| `MIN_PORT` | 1 | `port` |
| `MAX_PORT` | 65535 | `port` |
| `MIN_PROTOCOL_VERSION` | 1 | `protocol_version` |
| `MAX_PROTOCOL_VERSION` | 65535 | `protocol_version` (ushort, per `SimulationProtocol.Version`) |
| `CONTENT_HASH_HEX_LEN` | 64 | `content_hash` |
| `DEFAULT_LIST_LIMIT` | 100 | `limit` when absent |
| `MAX_LIST_LIMIT` | 200 | `limit` |

Character classes, which are bounds too:

- **Identifiers** (`server_id`, `region`, `map_id`, `build_id`, `cursor`): `[A-Za-z0-9._-]`
  only. A slash does not parse, which is §C8's "identity is never a path, a name, or an
  incidental prefab hash" made structural — `map_id` cannot be
  `Assets/Scenes/TarsiegeSandbox.unity` even by accident.
- **Display text** (`name`): printable ASCII, `0x20`–`0x7E`. This costs non-Latin server
  names and buys a display surface that cannot carry control characters, terminal escapes
  or bidirectional overrides into a client's UI. Widening it is a protocol change and needs
  the client-side sanitizer to exist first.
- **`content_hash`**: exactly 64 **lowercase** hex digits, matching
  `ContentHash256.ToString()` (`$"{A:x16}{B:x16}{C:x16}{D:x16}"`). Accepting uppercase would
  make two spellings of one hash compare unequal, which reads as a compatibility bug.
- **`address`**: `[A-Za-z0-9._:-]` and brackets — no scheme, no path, no embedded port.
  `0.0.0.0`, `::` and `[::]` are rejected as `DISCOVERY_ADDRESS_NOT_ROUTABLE`: they are bind
  addresses, and a server advertising one has misread its own bind address for its public
  address.

Two parsing rules that are holes if reversed:

1. **Unknown fields are rejected.** A tolerant parser is how an account identifier ends up
   in a public server listing two years from now without anyone deciding to put it there.
2. **`bool` is checked before `int`.** `isinstance(True, int)` is `True` in Python, so an
   unguarded integer check accepts `true` for `port` and stores `1`.

---

## 5. Reason codes

§C13 requires every rejection to carry a machine-readable reason. The §C13 registry itself
(`Tools/boundary/a2/reason-codes.tsv`) is bundle **E3**'s to create and does not exist yet;
this table is the discovery lane's contribution to it, kept importable as
`registry.protocol.REASON_CODES` so E3 generates rows from code rather than transcribing
them.

| Reason code | HTTP | Meaning |
|---|---|---|
| `DISCOVERY_MALFORMED` | 400 Bad Request | Not a JSON object, or a field had the wrong type. |
| `DISCOVERY_SCHEMA_UNSUPPORTED` | 400 Bad Request | `schema` is not a version this registry speaks. |
| `DISCOVERY_FIELD_MISSING` | 400 Bad Request | A required field was absent. |
| `DISCOVERY_FIELD_UNKNOWN` | 400 Bad Request | Payload carried a field this schema does not define. |
| `DISCOVERY_FIELD_OUT_OF_BOUNDS` | 400 Bad Request | Well typed, outside its declared bound. |
| `DISCOVERY_ADDRESS_NOT_ROUTABLE` | 400 Bad Request | A bind address, or loopback under a policy that forbids it. |
| `DISCOVERY_NOT_DEDICATED` | 400 Bad Request | A listen host advertised itself; §C11 makes host mode test-only. |
| `DISCOVERY_TOO_LARGE` | 413 Payload Too Large | Body over `MAX_REQUEST_BYTES`. |
| `DISCOVERY_OWNER_MISMATCH` | 403 Forbidden | `server_id` is bound to a different owner fingerprint. |
| `DISCOVERY_RATE_LIMITED` | 429 Too Many Requests | Heartbeat sooner than `min_heartbeat_interval_ms`. |
| `DISCOVERY_REGISTRY_FULL` | 503 Service Unavailable | At capacity, and this `server_id` is not already registered. |
| `DISCOVERY_UNKNOWN_SERVER` | 404 Not Found | Deregistration named an id the registry does not hold. |
| `DISCOVERY_ENDPOINT_UNKNOWN` | 404 Not Found | No such method/path pair in this schema version. |

The status mapping is a table, not a feel. Without it a client cannot tell "you are wrong"
from "try later", which is the difference between a server that gives up and one that backs
off — 429 and 503 are retryable, 400 and 403 are not.

Rejection envelope, always these four fields:

```json
{"schema": 1, "ok": false, "reason_code": "DISCOVERY_RATE_LIMITED", "detail": "next heartbeat accepted in 4990 ms"}
```

---

## 6. TTL, eviction and the heartbeat cadence

An entry expires at `last_heartbeat_ms + ttl_ms`, and the boundary belongs to the delisted
side: at exactly `expires_at_ms` the server is gone.

**Expiry is enforced on read, not by a sweeper.** `/v1/list` never returns an expired entry
even if eviction has never run. A registry whose correctness depends on a background task
lists dead servers for as long as that task is wedged; eviction reclaims memory, it does not
define visibility.

Policy invariant, enforced at construction:
`min_heartbeat_interval_ms ≤ heartbeat_interval_ms < ttl_ms`. Without the right-hand half,
a server heartbeating exactly on the advertised schedule is delisted between beats and the
registry blames the network for a configuration error.

A rate-limited heartbeat is **rejected without refreshing**. Otherwise the limiter becomes a
keepalive — a rejected beat that extends a TTL means a server that has stopped functioning
correctly can still hold its listing.

**Capacity pressure never delists a live server.** At `max_entries`, a new `server_id` is
rejected with `DISCOVERY_REGISTRY_FULL`; the opposite policy (drop the oldest live entry to
make room) turns capacity pressure into a delisting primitive any caller can trigger.
Expired rows are reclaimed first, so a registry that has churned all day is not permanently
full, and an already-registered server can always refresh.

---

## 7. Compatibility filtering (§C8)

§C8: "Connection approval **rejects** a client whose protocol or simulation-content hash
differs." Filtering at discovery does not replace that check — the server is authority for
its own compatibility, and approval still runs. It stops the server browser from being a
list of rows that all fail to join.

| `compatibility` | Behaviour |
|---|---|
| `"strict"` (default) | Only entries whose `protocol_version` **and** `content_hash` both equal the client's are returned. |
| `"any"` | Every entry is returned, each annotated `"compatible": true/false`. For operator dashboards. |

A client cannot ask the registry to relax its own compatibility, only to annotate instead of
filter. The filter is over *advertised* values: a server that lies about its content hash
gets a client that reaches approval and is rejected there, which is exactly the §C8 path.

---

## 8. Owner binding, ordering, pagination

**Owner binding.** The first heartbeat to claim a `server_id` binds it to an owner
fingerprint supplied **by the transport, never by the payload**. Later heartbeats and
deregistrations for that id require the same fingerprint. Without this, anyone can overwrite
anyone's listing by reusing their `server_id`.

The binding is a property of the entry, so it dies with the entry: once a listing expires,
the `server_id` is claimable again. That is the honest reading of a TTL, and the residual
exposure — waiting out a dead server's TTL to take its id — is dominated by the real gap,
which is that **the fingerprint is not authenticated at all**. The local daemon derives it
from the peer's source address, which is spoofable, shared behind NAT, and identical for
every container on one host. It stops an accident, not an attacker. See §11.

**Ordering** is canonical: `server_id` ascending. It is the only ordering stable under
player-count churn, which is what makes the cursor a cursor rather than a suggestion.
Presentation ordering — by ping, by players, by region — is the client's job.

**Pagination** is a cursor, not an offset: pass the previous page's `next_cursor` back.
`truncated` is true exactly when more rows matched than fit in `limit`. A full final page
reports `next_cursor: null`, so a client never makes one extra empty request.

---

## 9. Reachability — the local ceiling

Every listing carries `"reachability": "unverified"` in both compatibility modes, and a
`verified_at_ms` that is always `null`.

This is the single most important honesty in the document. **Nothing in this service has
dialled the address it is publishing.** Execution map §9 states the ceiling: everything
except real NAT/firewall reachability and multi-region placement is local-buildable, and
"a registry that lists servers a client cannot actually reach is the failure mode."
Loopback never reproduces NAT traversal, firewall behaviour or PMTU discovery.

Stating it on every row is deliberate. Omitting the field would let a client infer
reachability from presence, and that inference is exactly the bug. A future prober fills
`verified_at_ms`; until then the field's constant `null` is a claim of ignorance, made out
loud.

---

## 10. Deployment posture

The defaults in `RegistryPolicy` are **local-fleet** defaults. A public deployment must
change at least these:

| Setting | Local default | Public | Why |
|---|---|---|---|
| `allow_non_dedicated` | permissive | **reject** (`--require-dedicated`) | §C11: "Host is test-only and never ships." A public registry listing a listen host advertises a configuration the design says does not exist. |
| `allow_loopback` | permissive | **reject** (`--reject-loopback`) | A loopback row is reachable only from the server's own host. |
| bind interface | loopback, enforced | behind a reverse proxy terminating TLS | The daemon refuses a non-loopback bind because it has no authentication and no TLS. |
| owner fingerprint | source address | an authenticated caller identity | §11. |

---

## 11. Not implemented

Each of these is absent, not stubbed. Nothing here silently succeeds.

| Gap | Consequence today | What closes it |
|---|---|---|
| **No transport security.** No TLS anywhere. | Listings and heartbeats are readable and modifiable in flight. | A reverse proxy with a real certificate. Blocker #7 in the execution map §10 (domain + TLS, lead time: days). |
| **No caller authentication.** The owner fingerprint is a source address. | Owner binding stops an accident, not an attacker. | A registration credential issued to each server operator, or mTLS. The core already takes the fingerprint as a parameter, so this is an adapter swap, not a redesign. |
| **No persistence.** State is in memory in one process. | A restart delists the fleet until every server's next heartbeat. Bounded by `ttl_ms`, and arguably correct — but it is not a decision, it is an absence. | A store, and a decision about whether a cold registry should be empty or stale. |
| **No reachability verification.** §9. | The failure mode of the whole feature is unmitigated. | A prober on a real internet path. Cloud-authority; cannot be faked (execution map §9). |
| **No multi-region placement.** `region` is a self-declared string nobody checks. | A client cannot pick a near server except by trying. | Server siting is a product decision with no local proxy. |
| **No cryptographic anything.** No signatures on heartbeats, no verification of advertised values. | A hostile server can advertise any name, map, player count or content hash. Approval catches the content hash; nothing catches the rest. | Signed advertisements, which need the identity lane's provider to exist first. |
| **Not concurrency-safe.** The core is single-threaded by construction and the daemon serves one request at a time. | Fine for a local fleet; not fine for load. | A concurrency model chosen deliberately, not a lock bolted onto this. |

---

## 12. Unity integration seams

Exact, so the U-lane half is a small change rather than an investigation. None of this
exists yet; all of it is `Assets/**` and therefore outside this bundle.

| Seam | File | What goes there |
|---|---|---|
| **Heartbeat emitter** | `Assets/Scripts/Networking/Discovery/ServerHeartbeat.cs` (new) | A component started from `NetworkSessionController.OnServerStarted` (`Assets/Scripts/Networking/Bootstrap/NetworkSessionController.cs:266`), posting `/v1/heartbeat` on `heartbeat_interval_ms` and `/v1/deregister` from `Shutdown` (:212). Backs off on 429/503; treats any failure as non-fatal — a server that cannot reach the registry must still serve the players already on it. |
| **Registry client** | `Assets/Scripts/Networking/Discovery/RegistryClient.cs` (new) | `/v1/list` with the client's own `protocol_version` and `content_hash`, cursor-paged. Merges with `ServerBookmarkStore.Current.entries` for the browser; registry rows are marked unverified, bookmark rows are marked "you have joined this". |
| **Protocol version** | `Assets/Scripts/Runtime/Net/TarsiegeProtocol.cs:12` | `TarsiegeProtocol.Version` — already `SimulationProtocol.Version`, already assigned to `NetworkConfig.ProtocolVersion` at `NetworkSessionController.cs:100`. The heartbeat sends this value; no new source of truth. |
| **Content hash** | `Assets/Scripts/Simulation/SimulationContent.cs:53` | `SimulationContentManifest.Hash.ToString()` — the 64 lowercase hex digits this protocol requires, unmodified. If the manifest is not built on the dedicated server, the heartbeat has nothing to send, and that is a §C8 gap in the server boot path, not a discovery gap. |
| **Launch arguments** | `Assets/Scripts/Runtime/Net/LaunchArgs.cs` | `--registry-url`, `--server-id`, `--server-name`, `--region`. `LaunchConfig` is a pure value type with no `UnityEngine` dependency by design, so the parse stays testable in EditMode. Absent `--registry-url` means "do not advertise" — the same shape as `DefaultTracePath` meaning "do not write a trace". |
| **Bookmarks** | `Assets/Scripts/Runtime/Net/ServerBookmarkStore.cs` | Unchanged. It is the fallback and the honest recents list; the registry does not replace it. |

Client-side rules the C# must honour, because the service cannot enforce them:

- **Never render `name` unsanitized.** It is printable ASCII by contract, which bounds the
  damage but does not make it trusted text.
- **Never treat a listing as reachable.** Show the `reachability` field; a join attempt is
  the only proof.
- **Never send an account identifier, a token, or a player name in a heartbeat.** The parser
  rejects unknown fields, so an attempt fails loudly — which is the point.

---

## 13. Running it

```sh
# The service core's tests: no Unity, no sockets, no network egress.
python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'

# Optional: also exercise the loopback HTTP adapter (binds an ephemeral local port).
TARSIEGE_SERVICE_SOCKET_TESTS=1 python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'

# The local daemon. Loopback only; it refuses any other bind.
python3 Tools/services/registry --port 8477
python3 Tools/services/registry --port 8477 --require-dedicated --reject-loopback
```

Exit code 2 means the service could not start, matching the fail-closed convention in
`Tools/check-simulation-boundary.sh`: a service that could not start is never confused with
one that started empty.
