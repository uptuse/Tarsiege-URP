# Let Gravity Wait — Identity Boundary (G2)

**Status:** local-testable service core with a **deliberately fake authority**.
**Owner:** `Tools/services/identity/`. **Bundle:** G2 in [`MULTIPLAYER_E_G_EXECUTION_MAP.md`](MULTIPLAYER_E_G_EXECUTION_MAP.md) §6, lane N3 in §14.

Nothing about identity existed in this tree before this package: no auth package, no token,
no account concept anywhere. That makes it greenfield, and it makes one thing worth getting
right before anything is built on top of it.

`DocumentContractTests` in `Tools/services/identity/test_approval.py` reads this file and
compares every bound and every reason code against the code. They cannot drift.

---

## 1. The invariant

> **The simulation never sees an account.** Identity resolves to an opaque per-match player
> slot before `SimContext` exists.

Execution map §14/N3 states the cost of getting this wrong: if identity arrives after the
aggregate is built, account data leaks into `SimState`, into `SimulationContentHash` and
into replays, and §C14's question 4 — "what state is captured, restored, hashed,
replicated" — stops having an answer. Fixing it later is a schema change across all three
surfaces.

Three things make it structural rather than aspirational:

1. **A slot carries no account information by construction, not by obfuscation.** It is
   `match_id` plus an index allocated from arrival order. There is no derivation from the
   subject, so there is nothing to reverse. That is a *stronger* claim than hashing the
   subject would give: a hash of a low-entropy account id is brute-forceable by anyone
   holding the account list. `test_slots.py` proves the independence by permuting the
   subjects and asserting the same index sequence.
2. **The account-to-slot map dies with the match.** It has to exist at all because §C16's
   late-join rules and bundle G3's session resumption require a reconnecting player to
   resume *their own* slot. The requirement is not that no such map exists — it is that it
   lives on the session-authority side and never enters simulation state. `close()` scrubs
   it, so a replay or a state hash written afterwards has nothing to leak.
3. **`assert_no_account_identity` is the rule, executed.** Every approval runs it against
   the payload about to cross into simulation. It fails on account-shaped field names
   (`FORBIDDEN_KEYS`, `FORBIDDEN_KEY_SUBSTRINGS`) *and* on any live account subject
   appearing anywhere, at any depth, in a key or a value — because the realistic leak is
   not a field called `account_id`, it is the same string under a field called `owner`.

What crosses into the simulation is exactly this, and `test_slots.py` freezes the field set:

```json
{"slot": "slot.match.0001.3", "match_id": "match.0001", "admitted_at_ms": 1700000000000}
```

No subject. No token. No issuer. No provider. No display name. No address.

---

## 2. What is real here, and what is a labelled stub

Read this before using any of it.

| Real, tested, provider-independent | Stub, labelled, **unsafe for production** |
|---|---|
| Token format, canonical encoding, claim bounds | The signature itself — a keyless SHA-256 tag |
| Validation order and every rejection reason | Any asymmetric or keyed signature |
| Revocation, delta sync, bounded storage, fail-closed staleness | Steam / EOS / UGS account resolution |
| Ban model and its authorization rules | Caller authentication for the service endpoints |
| The slot boundary and the scrub | Transport security |
| Approval decision and the two reason vocabularies | Persistence |

`PRODUCTION_READY` is `False`, `PRODUCTION_READY_ADAPTERS` is empty, and a test asserts that
no adapter in the package claims otherwise. When a real one lands, that test is the thing
that must be edited on purpose.

### Why the fake signature is *visibly* fake

`UnsafeLocalTagAdapter` is a bare SHA-256 over the canonical claims with **no key**. Anyone
can compute a valid tag for any claims they like, and `test_identity.py` contains a test
that does exactly that and asserts the token is accepted — the weakness is demonstrated,
not glossed.

An HMAC would have looked more responsible and been worse. It needs a key; a key needs key
management; key management built as scaffolding is the kind of scaffolding that ships. A
fake authority that *looks* cryptographic invites exactly one mistake — deploying it — and
gives no signal at the moment the mistake is made. This one cannot be mistaken for real, and
`require_production` turns the mistake into an exception rather than a silently working
service that authenticates nobody.

---

## 3. Token format

```
tv1.<base64url(canonical claims JSON, unpadded)>.<tag>
```

```json
{"aud":"tarsiege-match","exp":1700003600000,"iat":1700000000000,"iss":"fake-local",
 "jti":"jti.42","nbf":1700000000000,"provider":"fake-local","sub":"fake-local:9f2c8ab41e77",
 "scopes":["play"]}
```

Three decisions, each a footgun in the format this one resembles:

- **The claims segment must be canonically encoded, and a non-canonical one is rejected.**
  The tag covers bytes; the claims are an object. If two byte spellings of one object are
  both accepted, "verify then parse" and "parse then re-serialize then verify" disagree, and
  every ambiguity in that gap has been a real vulnerability somewhere. Here there is exactly
  one legal encoding, checked by re-encoding. `scopes` must be sorted and duplicate-free for
  the same reason.
- **The algorithm is not in the token.** JWT's `alg` header is chosen by the sender, which is
  how `alg: none` happened. Here `TOKEN_PREFIX` pins the format and the *validator* picks the
  adapter from its own trusted-issuer table. A token cannot nominate how it would like to be
  verified, and a test asserts no `alg` claim exists.
- **`iss` is read before the tag is verified, and that is unavoidable** — you cannot select a
  key without knowing who claims to have signed. It is why the trusted-issuer set is a closed
  allowlist: an unknown issuer dies before any other claim it carries is believed, and
  nothing but adapter selection depends on `iss`.

---

## 4. Validation order

The order is the contract. Cheap and structural first; anything reading a claim's *value*
only after the tag verifies.

| # | Check | Rejection |
|---|---|---|
| 1 | Size | `IDENTITY_TOKEN_TOO_LARGE` |
| 2 | Structure, prefix, base64url | `IDENTITY_TOKEN_MALFORMED` |
| 3 | Token schema version | `IDENTITY_TOKEN_SCHEMA_UNSUPPORTED` |
| 4 | Claim presence, bounds, canonicity | `IDENTITY_TOKEN_CLAIM_MISSING`, `IDENTITY_TOKEN_CLAIM_UNKNOWN`, `IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS` |
| 5 | Issuer is in the allowlist | `IDENTITY_TOKEN_ISSUER_UNKNOWN` |
| 6 | Adapter is production-ready, if demanded | `IDENTITY_ADAPTER_NOT_PRODUCTION` |
| 7 | **Tag verifies** | `IDENTITY_TOKEN_TAG_INVALID` |
| 8 | Audience | `IDENTITY_TOKEN_AUDIENCE_MISMATCH` |
| 9 | Window sanity and lifetime | `IDENTITY_TOKEN_LIFETIME_EXCESSIVE` |
| 10 | Not-before / expiry against the clock, ± skew | `IDENTITY_TOKEN_NOT_YET_VALID`, `IDENTITY_TOKEN_EXPIRED` |
| 11 | Scope | `IDENTITY_TOKEN_SCOPE_MISSING` |
| 12 | Revocation snapshot freshness, then membership | `IDENTITY_REVOCATION_STALE`, `IDENTITY_TOKEN_REVOKED` |

Clock skew is a declared allowance of `MAX_CLOCK_SKEW_MS`, applied symmetrically. It is a
bound, not a courtesy: without it, two hosts a few seconds apart reject each other's
perfectly good tokens, and the failure looks like a signature problem.

---

## 5. Revocation, and the propagation bound that makes it mean something

Revocation is about a **credential**; a ban is about an **account**. They are different
stores on purpose. Revoke a token to log somebody out; ban an account to keep them out. A
system with only the first lets a banned player rejoin with their next token.

- Every revocation records the revoked token's own expiry, so the list is **bounded**. A
  revocation store with no expiry grows forever, which for per-session tokens is a capacity
  bug with a multi-year fuse.
- Garbage collection requires an explicit skew margin. Dropping a revocation exactly at the
  token's expiry is only safe if no validator's clock is behind, and making the caller name
  the margin stops that from being an assumption nobody wrote down.
- A monotonic `epoch` lets a game server poll a **delta** rather than the whole list.
  Garbage collection deliberately does not move the epoch: a poller that missed an entry
  entirely also missed the token's whole lifetime.
- **A snapshot carries `as_of_ms` and validation fails closed when it is stale.** This is the
  important one. A server whose refresh loop has died accepts revoked tokens indefinitely and
  *cannot tell* — the list simply stops growing. Age is the only available signal, so age is
  the check, bounded by `DEFAULT_MAX_REVOCATION_STALENESS_MS`. Declaring a bound and then
  supplying no snapshot at all is also `IDENTITY_REVOCATION_STALE`.

Real revocation *semantics* — how fast a provider propagates, what it guarantees, what its
own staleness bound is — is a provider fact. A fake issuer proves the boundary, never the
provider's semantics (execution map §9).

---

## 6. Bans and the authorization model

A ban record is `(subject, scope, issued_by, issued_at_ms, expires_at_ms, note)`. Scope is
`GLOBAL_SCOPE` or `server:<server_id>`. Global bans apply everywhere; a server ban applies
to one server and nowhere else.

**Roles.**

| Role | May do |
|---|---|
| `ROLE_SERVICE_AUTHORITY` | issue and lift in any scope |
| `ROLE_SERVER_OPERATOR` | issue and lift only in the `server:<id>` scopes it owns |
| `ROLE_READ_ONLY` | nothing that changes ban state |

**Rules, and why each exists.**

- An unregistered principal is not a principal — `AUTHZ_PRINCIPAL_UNKNOWN`.
- **A server operator may not issue or lift a global ban** (`AUTHZ_ROLE_INSUFFICIENT`). A
  global ban is a statement made on behalf of every server; one operator does not get to
  make it.
- An operator may act only in scopes it owns (`AUTHZ_SCOPE_NOT_OWNED`), so running a server
  confers no authority over someone else's.
- **Lifting takes exactly the authority that issuing takes.** An operator cannot lift a ban
  it could not have issued.
- **Nobody may issue or lift a ban whose subject is their own account**
  (`AUTHZ_SELF_ACTION_FORBIDDEN`) — the obvious self-unban, and the reason a principal
  carries an account subject at all.
- **The ledger is append-only.** A lift appends a lift record; it never deletes the ban.
  A store that forgets cannot answer "who banned this account, when, and who let them back
  in", which is the first question asked when a ban is disputed and the only defence against
  a compromised operator quietly unbanning their friends. Double lifts are
  `AUTHZ_BAN_ALREADY_LIFTED`; unknown ids are `AUTHZ_BAN_NOT_FOUND`.
- A ban whose expiry has already passed is not a ban — `AUTHZ_FIELD_OUT_OF_BOUNDS`.

---

## 7. Connection approval

**This runs on the game server, not on the identity service.** The slot table, the content
hash and the protocol version already live on the server; shipping them to an identity
service so it could answer would move authority to the wrong process and put a network round
trip in the join path. The identity service issues, revokes, serves the revocation delta and
administers bans. The server decides.

Request, delivered as the connection payload:

```json
{"schema": 1, "protocol_version": 1, "content_hash": "0123…", "token": "tv1.…"}
```

Order, and why each position is load-bearing:

1. **§C8 compatibility.** Cheapest, and it reveals nothing — the client computed its own
   content hash. A client on the wrong build never causes a signature verification, and gets
   the precise, actionable rejection §C8 asks for rather than a generic one.
2. **The token.**
3. **The ban.** Needs a *verified* subject. A ban check against an unverified token would
   answer "is this account banned" for any account anyone cares to name.
4. **Slot admission, last, because it is the only step with a side effect.** A rejection
   after admission leaks a slot per rejected join, and at 64 players that is a server that
   fills up with nobody on it. `test_approval.py` fires sixty rejections and asserts the
   table is still empty.

The decision has two faces. `to_client_payload()` crosses the socket and carries a coarse
reason and no subject. `to_audit_record()` stays on the server, names the account because
moderation needs it, and must never be forwarded to a client, written into `SimState`, or
included in a replay.

---

## 8. Two reason vocabularies, and the deliberate collapse

§C13 wants every rejection machine-readable. §C8 wants a compatibility mismatch to be an
explicit rejection. Those pull in opposite directions once identity is involved:

- A **compatibility** rejection should be precise. Telling an unauthenticated peer "your
  content hash differs" reveals nothing it did not already know.
- An **identity** rejection should not be. "That account is banned", "that token was
  revoked" and "that signature is forged" are three different pieces of intelligence, and
  handing them to whoever asks turns approval into an oracle — a probe answering "is this
  account banned" for any account, or "is this stolen token still live".

So `AUDIT_REASONS` is what the server logs and telemetry counts, `CLIENT_REASONS` is what
crosses the socket, and `CLIENT_REASON_BY_AUDIT` is the lossy mapping between them.
`test_approval.py` asserts the collapse actually collapses: forged, revoked, banned,
wrong-audience and missing-scope produce five distinct audit reasons and **one identical
client payload**.

The one identity failure kept distinct is `REJECT_REAUTHENTICATE`. An expired token is the
only one a well-behaved client can fix by itself, and its expiry is readable off the token
anyway.

Server-side faults map to `REJECT_UNAVAILABLE`, never to unauthorized: saying "unauthorized"
would blame the player for the server's failure to refresh its revocation list, and would
make a stale-list outage look like a wave of bans in telemetry.

### Client vocabulary

| Client reason | Meaning |
|---|---|
| `REJECT_MALFORMED` | The approval request could not be read. |
| `REJECT_PROTOCOL_MISMATCH` | Different protocol version — update the game. |
| `REJECT_CONTENT_MISMATCH` | Different simulation content — update the game. |
| `REJECT_REAUTHENTICATE` | Sign in again and retry. |
| `REJECT_UNAUTHORIZED` | This account may not join this server. |
| `REJECT_SERVER_FULL` | No free player slot. |
| `REJECT_UNAVAILABLE` | The server cannot verify identities right now. |

### Audit vocabulary

Thirty-two codes. Eight of them (the ban-administration family plus
`IDENTITY_ENDPOINT_UNKNOWN`) are in `SERVICE_ONLY_REASONS` and never reach a game client; a
test asserts the partition, so a new code cannot be added without deciding which it is.

| Audit reason | Client reason |
|---|---|
| `COMPAT_REQUEST_MALFORMED` | `REJECT_MALFORMED` |
| `COMPAT_SCHEMA_UNSUPPORTED` | `REJECT_PROTOCOL_MISMATCH` |
| `COMPAT_PROTOCOL_MISMATCH` | `REJECT_PROTOCOL_MISMATCH` |
| `COMPAT_CONTENT_HASH_MISMATCH` | `REJECT_CONTENT_MISMATCH` |
| `IDENTITY_TOKEN_MISSING` | `REJECT_UNAUTHORIZED` |
| `IDENTITY_TOKEN_TOO_LARGE` | `REJECT_UNAUTHORIZED` |
| `IDENTITY_TOKEN_MALFORMED` | `REJECT_UNAUTHORIZED` |
| `IDENTITY_TOKEN_SCHEMA_UNSUPPORTED` | `REJECT_UNAUTHORIZED` |
| `IDENTITY_TOKEN_CLAIM_MISSING` | `REJECT_UNAUTHORIZED` |
| `IDENTITY_TOKEN_CLAIM_UNKNOWN` | `REJECT_UNAUTHORIZED` |
| `IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS` | `REJECT_UNAUTHORIZED` |
| `IDENTITY_TOKEN_ISSUER_UNKNOWN` | `REJECT_UNAUTHORIZED` |
| `IDENTITY_TOKEN_TAG_INVALID` | `REJECT_UNAUTHORIZED` |
| `IDENTITY_TOKEN_AUDIENCE_MISMATCH` | `REJECT_UNAUTHORIZED` |
| `IDENTITY_TOKEN_SCOPE_MISSING` | `REJECT_UNAUTHORIZED` |
| `IDENTITY_TOKEN_REVOKED` | `REJECT_UNAUTHORIZED` |
| `IDENTITY_ACCOUNT_BANNED` | `REJECT_UNAUTHORIZED` |
| `IDENTITY_TOKEN_NOT_YET_VALID` | `REJECT_REAUTHENTICATE` |
| `IDENTITY_TOKEN_EXPIRED` | `REJECT_REAUTHENTICATE` |
| `IDENTITY_TOKEN_LIFETIME_EXCESSIVE` | `REJECT_REAUTHENTICATE` |
| `IDENTITY_REVOCATION_STALE` | `REJECT_UNAVAILABLE` |
| `IDENTITY_ADAPTER_NOT_PRODUCTION` | `REJECT_UNAVAILABLE` |
| `IDENTITY_SLOT_TABLE_CLOSED` | `REJECT_UNAVAILABLE` |
| `IDENTITY_SLOTS_EXHAUSTED` | `REJECT_SERVER_FULL` |
| `AUTHZ_PRINCIPAL_UNKNOWN` | service-only |
| `AUTHZ_ROLE_INSUFFICIENT` | service-only |
| `AUTHZ_SCOPE_NOT_OWNED` | service-only |
| `AUTHZ_SELF_ACTION_FORBIDDEN` | service-only |
| `AUTHZ_BAN_NOT_FOUND` | service-only |
| `AUTHZ_BAN_ALREADY_LIFTED` | service-only |
| `AUTHZ_FIELD_OUT_OF_BOUNDS` | service-only |
| `IDENTITY_ENDPOINT_UNKNOWN` | service-only |

These tables are the identity lane's contribution to the §C13 registry
(`Tools/boundary/a2/reason-codes.tsv`), which is bundle E3's to create and does not exist
yet. They are importable from `identity.reason_codes` so E3 generates rows from code rather
than transcribing them.

---

## 9. Bounds

Machine-checked against `tokens.py`, `slots.py`, `approval.py` and `authority.py`, in both
directions. `service.py` is the local daemon and is deliberately outside this lock.

| Constant | Value | Module |
|---|---|---|
| `TOKEN_SCHEMA_VERSION` | 1 | tokens |
| `MAX_TOKEN_BYTES` | 1024 | tokens |
| `MAX_ISSUER_LEN` | 32 | tokens |
| `MAX_SUBJECT_LEN` | 72 | tokens |
| `MAX_AUDIENCE_LEN` | 64 | tokens |
| `MAX_TOKEN_ID_LEN` | 32 | tokens |
| `MAX_PROVIDER_LEN` | 16 | tokens |
| `MAX_SCOPES` | 4 | tokens |
| `MAX_SCOPE_LEN` | 16 | tokens |
| `MAX_TAG_LEN` | 128 | tokens |
| `MAX_TOKEN_LIFETIME_MS` | 86400000 | tokens |
| `MAX_CLOCK_SKEW_MS` | 5000 | tokens |
| `MAX_TIMESTAMP_MS` | 4102444800000 | tokens |
| `MAX_SLOT_CAPACITY` | 255 | slots |
| `MAX_MATCH_ID_LEN` | 64 | slots |
| `DEFAULT_RESERVATION_GRACE_MS` | 60000 | slots |
| `MAX_SCRUB_DEPTH` | 8 | slots |
| `MIN_SCANNABLE_SUBJECT_LEN` | 4 | slots |
| `APPROVAL_SCHEMA_VERSION` | 1 | approval |
| `MAX_APPROVAL_PAYLOAD_BYTES` | 2048 | approval |
| `MIN_PROTOCOL_VERSION` | 1 | approval |
| `MAX_PROTOCOL_VERSION` | 65535 | approval |
| `CONTENT_HASH_HEX_LEN` | 64 | approval |
| `DEFAULT_MAX_REVOCATION_STALENESS_MS` | 300000 | approval |
| `MAX_PRINCIPAL_ID_LEN` | 64 | authority |
| `MAX_BAN_SCOPE_LEN` | 80 | authority |
| `MAX_BAN_NOTE_LEN` | 200 | authority |
| `MAX_BANS_PER_SUBJECT` | 64 | authority |

Notes:

- `MAX_TOKEN_ID_LEN` and `MAX_SUBJECT_LEN` are defined in two modules and asserted equal. If
  they drifted, a token id valid at issue would be rejected at revoke, and a subject valid
  in a token would be unbannable.
- `MIN_SCANNABLE_SUBJECT_LEN` is why the scrub *refuses* a two-character subject rather than
  scanning for it: it would match half the strings in any payload, and a scrub that cries
  wolf gets switched off.
- `CONTENT_HASH_HEX_LEN` is 64 **lowercase** hex digits, matching
  `ContentHash256.ToString()`. Same rule as [`DISCOVERY_PROTOCOL.md`](DISCOVERY_PROTOCOL.md) §4.

---

## 10. Not implemented

Absent, not stubbed. Nothing here silently succeeds.

| Gap | Consequence today | What closes it |
|---|---|---|
| **No real signature.** The only implemented adapter is keyless. | Any token is forgeable by anyone who has read the format. Proved by a test. | A signing key, key storage with an access model, a rotation policy with an overlap window, a public-key distribution path, a revocation story for the signing key, and a constant-time verify. Python's standard library has no asymmetric primitive, and this package is stdlib-only by constraint. |
| **No provider account resolution.** Steam, EOS and UGS adapters raise, naming their blocker. | No real account exists to be identified. | Execution map §10 row 5: a Steamworks partner account (company entity, US $100 app fee, bank and tax details) is **weeks to months**; EOS or UGS is days. The provider-independent half is everything else on this page, and it did not wait. |
| **No caller authentication on the service.** The ban principal is an `X-Principal-Id` header. | Anyone who reaches the port is any principal they name. | An authenticated admin path. The authorization model already takes a principal as a parameter, so this is an adapter swap. |
| **No transport security.** | Tokens are readable in flight. | TLS termination. Blocker #7 in execution map §10 — days. |
| **No persistence.** Bans and revocations are in memory. | A restart forgets every ban. | A store, and a decision about what a cold authority should believe. |
| **No rate limiting on issuance or introspection.** | Trivially abusable. | Real once there is a real issuer. |
| **`/v1/token/introspect` returns the precise audit reason.** | An oracle, by the argument in §8. | A real deployment must not expose it. It exists for local debugging and the daemon is loopback-only. |

The daemon refuses to bind anything but loopback, and **refuses to start at all** without
`--i-understand-this-is-a-fake-authority`. The failure mode here is not that it breaks — it
is that it works perfectly and authenticates nobody, so starting it has to be an act rather
than a default.

---

## 11. Unity integration seams

Exact, so the U-lane half is a small change rather than an investigation. None of this
exists yet; all of it is `Assets/**` and outside this bundle.

| Seam | File | What goes there |
|---|---|---|
| **Approval callback** | `Assets/Scripts/Networking/Identity/ConnectionApproval.cs` (new) | The port of `approval.py`. Wired where the rest of `NetworkConfig` is configured — `Assets/Scripts/Networking/Bootstrap/NetworkSessionController.cs:96-100`, alongside the existing `NetworkConfig.ProtocolVersion` assignment — by setting `NetworkConfig.ConnectionApproval = true` and installing `NetworkManager.ConnectionApprovalCallback`. Same order as §7, same reason codes. |
| **Client payload** | `NetworkSessionController.StartClient` (`:195`) | Set `NetworkConfig.ConnectionData` to the UTF-8 JSON of the §7 request *before* `_manager.StartClient()`. It is already the method that applies client-only connection policy, so the seam exists. |
| **Rejection reason** | the same callback | `ConnectionApprovalResponse.Reason` carries the **client** code only. Never the audit reason, never the subject. |
| **Slot delivery** | first server→client message | NGO's `ConnectionApprovalResponse` has no arbitrary payload channel (`Approved`, `CreatePlayerObject`, `PlayerPrefabHash`, `Position`, `Rotation`, `Pending`, `Reason`), so the slot cannot ride on it. It goes in the first server→client message, which §C16 already requires to precede any delta: "spawn and full baseline precede any reference, delta, or event for an entity." |
| **Protocol version** | `Assets/Scripts/Runtime/Net/TarsiegeProtocol.cs:12` | `TarsiegeProtocol.Version`, already `SimulationProtocol.Version` and already assigned to `NetworkConfig.ProtocolVersion`. The approval request sends this value; no new source of truth. |
| **Content hash** | `Assets/Scripts/Simulation/SimulationContent.cs:53` | `SimulationContentManifest.Hash.ToString()` — the 64 lowercase hex digits, unmodified. §C8's existing check and the token check are the *same* approval, evaluated in the §7 order. |
| **Slot table** | server session lifetime | One `MatchSlotTable` per match, created before `SimContext` and closed at match end. Its lifetime is the invariant: created before, closed after, never referenced from inside. |
| **Launch arguments** | `Assets/Scripts/Runtime/Net/LaunchArgs.cs` | `--identity-url`, `--server-id`, `--revocation-poll-ms`. `LaunchConfig` is a pure value type with no `UnityEngine` dependency by design, so the parse stays testable in EditMode. |
| **Revocation poll** | dedicated-server boot path | Poll `/v1/revocations` with `since_epoch`; hold the snapshot with its `as_of_ms`; **fail closed** past `DEFAULT_MAX_REVOCATION_STALENESS_MS`. §C2's overrun path sheds telemetry, never this. |

**The rule the C# must honour that this package cannot enforce:** nothing under
`Assets/Scripts/Simulation/**` may name or hold an account. The natural enforcement is a new
zero-tolerance rule in `Tools/check-simulation-boundary.sh` — which already owns that tree —
asserting that no field or parameter there matches the `FORBIDDEN_KEYS` /
`FORBIDDEN_KEY_SUBSTRINGS` sets. That rule belongs to the boundary-gate lane and is
deliberately not written here; this document is its specification.

---

## 12. Running it

```sh
# Both service cores. No Unity, no sockets, no network egress.
python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'

# Also exercise the loopback HTTP adapter (binds an ephemeral local port).
TARSIEGE_SERVICE_SOCKET_TESTS=1 python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'

# The fake authority. Loopback only, and it will not start without the acknowledgement.
python3 Tools/services/identity --port 8478 --i-understand-this-is-a-fake-authority
```

Exit code 2 means the service could not start, matching the fail-closed convention in
`Tools/check-simulation-boundary.sh`.
