"""The registry core: heartbeat ingest, owner binding, TTL eviction, §C8 filtering.

Everything here is pure state plus an injected clock. No sockets, no files, no threads,
no `time.time()` reached for at a call site. That is what makes the semantics testable —
TTL eviction is otherwise a property you can only observe by waiting, and a test that
waits is a test that is slow when it passes and flaky when it fails.

Two behaviours that look like details and are not:

  * **Expiry is enforced on read, not by a sweeper.** `list_servers` never returns an
    entry past its TTL even if `evict_expired` has never run. A registry whose
    correctness depends on a background task is a registry that lists dead servers for
    however long that task is wedged. `evict_expired` reclaims memory; it does not
    define visibility.
  * **A full registry rejects new servers rather than evicting live ones.** The opposite
    policy — make room by dropping the oldest live entry — turns capacity pressure into
    a delisting primitive that any caller can trigger.
"""

from __future__ import annotations

import time
from dataclasses import dataclass, replace
from typing import Any, Protocol

from .protocol import (
    DISCOVERY_SCHEMA_VERSION,
    LOOPBACK_ADDRESSES,
    DiscoveryError,
    ListQuery,
    ServerAdvertisement,
    parse_deregister,
    parse_heartbeat,
    parse_list_query,
    parse_owner_fingerprint,
)


class Clock(Protocol):
    """Integer milliseconds since the Unix epoch.

    Integer, not float: TTL arithmetic that drifts by a microsecond is arithmetic whose
    test needs a tolerance, and a tolerance is where a rounding bug hides.
    """

    def now_ms(self) -> int: ...


class SystemClock:
    """Wall clock. The only place in this package that reads the host's time."""

    def now_ms(self) -> int:
        return int(time.time() * 1000)


class ManualClock:
    """Test clock. Time moves only when a test says so."""

    def __init__(self, now_ms: int = 0) -> None:
        self._now = int(now_ms)

    def now_ms(self) -> int:
        return self._now

    def advance(self, delta_ms: int) -> int:
        if delta_ms < 0:
            raise ValueError("ManualClock.advance is forward-only; construct a new clock instead")
        self._now += int(delta_ms)
        return self._now

    def set(self, now_ms: int) -> int:
        """Deliberately allows going backwards, so tests can exercise a bad host clock."""
        self._now = int(now_ms)
        return self._now


@dataclass(frozen=True)
class RegistryPolicy:
    """Operator knobs. The defaults are the local-fleet defaults, not the public ones.

    `allow_loopback` and `allow_non_dedicated` both default to permissive because the
    first consumer of this service is a container fleet on one host. Both must be flipped
    for anything public, and `docs/DISCOVERY_PROTOCOL.md` §"Deployment posture" says so
    with the reason: §C11 makes listen-host mode test-only ("Host is test-only and never
    ships"), so a public registry that lists one is advertising a configuration the
    design says does not exist.
    """

    ttl_ms: int = 90_000
    heartbeat_interval_ms: int = 30_000
    min_heartbeat_interval_ms: int = 5_000
    max_entries: int = 4_096
    allow_non_dedicated: bool = True
    allow_loopback: bool = True

    def __post_init__(self) -> None:
        for name in ("ttl_ms", "heartbeat_interval_ms",
                     "min_heartbeat_interval_ms", "max_entries"):
            value = getattr(self, name)
            if isinstance(value, bool) or not isinstance(value, int):
                raise ValueError(f"{name} must be an integer")
        for name in ("allow_non_dedicated", "allow_loopback"):
            if not isinstance(getattr(self, name), bool):
                raise ValueError(f"{name} must be a bool")
        if self.ttl_ms <= 0:
            raise ValueError("ttl_ms must be positive")
        if self.heartbeat_interval_ms <= 0:
            raise ValueError("heartbeat_interval_ms must be positive")
        if self.min_heartbeat_interval_ms < 0:
            raise ValueError("min_heartbeat_interval_ms must not be negative")
        if self.max_entries <= 0:
            raise ValueError("max_entries must be positive")
        if self.heartbeat_interval_ms >= self.ttl_ms:
            # Otherwise a server that heartbeats exactly on schedule is delisted between
            # beats, and the registry blames the network for a policy error.
            raise ValueError("heartbeat_interval_ms must be shorter than ttl_ms")
        if self.min_heartbeat_interval_ms > self.heartbeat_interval_ms:
            raise ValueError("min_heartbeat_interval_ms must not exceed heartbeat_interval_ms")


@dataclass(frozen=True)
class RegistryEntry:
    advertisement: ServerAdvertisement
    owner_fingerprint: str
    first_seen_ms: int
    last_heartbeat_ms: int

    def expires_at_ms(self, ttl_ms: int) -> int:
        return self.last_heartbeat_ms + ttl_ms


class ServerRegistry:
    """In-memory server registry. One instance per registry process.

    Not thread-safe by construction. `service.py` serves requests on one thread for
    exactly this reason; a lock here would be a claim of concurrency safety that the rest
    of the code does not earn.
    """

    def __init__(self, policy: RegistryPolicy | None = None, clock: Clock | None = None) -> None:
        self.policy = policy or RegistryPolicy()
        self.clock = clock or SystemClock()
        self._entries: dict[str, RegistryEntry] = {}
        # Wall clocks can step backwards. Once this process has observed a time, a
        # later observation may never make an expired row live again or make age_ms
        # negative. This is a process-local monotonic floor, not a second clock.
        self._last_now_ms: int | None = None

    # -- ingest ---------------------------------------------------------------------

    def heartbeat(self, payload: Any, owner_fingerprint: Any) -> dict[str, Any]:
        """Register or refresh one server. Raises `DiscoveryError` on any rejection."""
        advertisement = parse_heartbeat(payload)
        fingerprint = parse_owner_fingerprint(owner_fingerprint)
        now = self._now()

        if not advertisement.dedicated and not self.policy.allow_non_dedicated:
            raise DiscoveryError(
                "DISCOVERY_NOT_DEDICATED",
                "§C11: host mode is test-only; this registry lists dedicated servers only",
            )
        if advertisement.address in LOOPBACK_ADDRESSES and not self.policy.allow_loopback:
            raise DiscoveryError(
                "DISCOVERY_ADDRESS_NOT_ROUTABLE",
                f"`{advertisement.address}` is reachable only from the server's own host",
            )

        existing = self._live_entry(advertisement.server_id, now)
        if existing is None:
            # Purge dead rows first so capacity is measured against live servers, and a
            # registry that has churned all day is not permanently "full".
            self.evict_expired(now)
            if len(self._entries) >= self.policy.max_entries:
                raise DiscoveryError(
                    "DISCOVERY_REGISTRY_FULL",
                    f"registry holds {len(self._entries)} of {self.policy.max_entries} entries",
                )
            entry = RegistryEntry(
                advertisement=advertisement,
                owner_fingerprint=fingerprint,
                first_seen_ms=now,
                last_heartbeat_ms=now,
            )
        else:
            if existing.owner_fingerprint != fingerprint:
                raise DiscoveryError(
                    "DISCOVERY_OWNER_MISMATCH",
                    f"`{advertisement.server_id}` is held by a different owner",
                )
            elapsed = now - existing.last_heartbeat_ms
            if elapsed < self.policy.min_heartbeat_interval_ms:
                # Rejected without refreshing: a rate-limited beat must not extend a TTL,
                # or the limiter becomes a keepalive.
                raise DiscoveryError(
                    "DISCOVERY_RATE_LIMITED",
                    f"next heartbeat accepted in {self.policy.min_heartbeat_interval_ms - elapsed} ms",
                )
            entry = replace(existing, advertisement=advertisement, last_heartbeat_ms=now)

        self._entries[advertisement.server_id] = entry
        return {
            "schema": DISCOVERY_SCHEMA_VERSION,
            "ok": True,
            "server_id": advertisement.server_id,
            "now_ms": now,
            "expires_at_ms": entry.expires_at_ms(self.policy.ttl_ms),
            "ttl_ms": self.policy.ttl_ms,
            "heartbeat_interval_ms": self.policy.heartbeat_interval_ms,
            "min_heartbeat_interval_ms": self.policy.min_heartbeat_interval_ms,
        }

    def deregister(self, payload: Any, owner_fingerprint: Any) -> dict[str, Any]:
        """Graceful shutdown. Optional — TTL is the backstop when a server dies hard."""
        server_id = parse_deregister(payload)
        fingerprint = parse_owner_fingerprint(owner_fingerprint)
        now = self._now()

        existing = self._live_entry(server_id, now)
        if existing is None:
            raise DiscoveryError("DISCOVERY_UNKNOWN_SERVER", f"no live entry for `{server_id}`")
        if existing.owner_fingerprint != fingerprint:
            raise DiscoveryError(
                "DISCOVERY_OWNER_MISMATCH", f"`{server_id}` is held by a different owner"
            )

        del self._entries[server_id]
        return {
            "schema": DISCOVERY_SCHEMA_VERSION,
            "ok": True,
            "server_id": server_id,
            "now_ms": now,
        }

    # -- query ----------------------------------------------------------------------

    def list_servers(self, payload: Any) -> dict[str, Any]:
        query = parse_list_query(payload)
        now = self._now()

        # Canonical order is `server_id` ascending. It is the only ordering that is
        # stable under player-count churn, which is what makes the cursor a cursor rather
        # than a suggestion. Presentation ordering — by ping, by players, by region — is
        # the client's job and needs the full page anyway.
        candidates = [
            entry
            for _, entry in sorted(self._entries.items())
            if not self._is_expired(entry, now)
            and (query.cursor is None or entry.advertisement.server_id > query.cursor)
        ]

        if query.compatibility == "strict":
            candidates = [e for e in candidates if self._is_compatible(e.advertisement, query)]

        page = candidates[: query.limit]
        truncated = len(candidates) > query.limit
        return {
            "schema": DISCOVERY_SCHEMA_VERSION,
            "ok": True,
            "now_ms": now,
            "compatibility": query.compatibility,
            "count": len(page),
            "truncated": truncated,
            "next_cursor": page[-1].advertisement.server_id if truncated and page else None,
            "servers": [self._listing(entry, query, now) for entry in page],
        }

    # -- maintenance ----------------------------------------------------------------

    def evict_expired(self, now_ms: int | None = None) -> int:
        """Reclaim memory for entries past their TTL. Returns how many were dropped.

        Visibility does not depend on this running — `list_servers` filters on read — so
        an operator may call it on any cadence, or never, and only pay in memory.
        """
        now = self._now() if now_ms is None else now_ms
        dead = [key for key, entry in self._entries.items() if self._is_expired(entry, now)]
        for key in dead:
            del self._entries[key]
        return len(dead)

    def stats(self) -> dict[str, Any]:
        now = self._now()
        live = sum(1 for entry in self._entries.values() if not self._is_expired(entry, now))
        return {
            "schema": DISCOVERY_SCHEMA_VERSION,
            "ok": True,
            "now_ms": now,
            "live": live,
            "retained": len(self._entries),
            "max_entries": self.policy.max_entries,
            "ttl_ms": self.policy.ttl_ms,
        }

    def __len__(self) -> int:
        """Retained rows, live or not. Use `stats()["live"]` for the visible count."""
        return len(self._entries)

    # -- internals ------------------------------------------------------------------

    def _now(self) -> int:
        observed = self.clock.now_ms()
        if isinstance(observed, bool) or not isinstance(observed, int):
            raise ValueError("clock.now_ms() must return an integer")
        if self._last_now_ms is None or observed > self._last_now_ms:
            self._last_now_ms = observed
        return self._last_now_ms

    def _is_expired(self, entry: RegistryEntry, now_ms: int) -> bool:
        # `>=`, not `>`: a server whose TTL elapses exactly at `now` has missed its
        # deadline. The boundary belongs to the delisted side so the tests have one
        # answer rather than two.
        return now_ms >= entry.expires_at_ms(self.policy.ttl_ms)

    def _live_entry(self, server_id: str, now_ms: int) -> RegistryEntry | None:
        """An expired entry is absent — including for owner binding.

        That is the honest reading of a TTL: the binding is a property of the entry, so
        it dies with it. The consequence is real and documented — an unauthenticated
        caller who waits out a dead server's TTL can take its `server_id` — and it is the
        same consequence as the registry having no caller authentication at all, which is
        the actual gap.
        """
        entry = self._entries.get(server_id)
        if entry is None or self._is_expired(entry, now_ms):
            return None
        return entry

    @staticmethod
    def _is_compatible(advertisement: ServerAdvertisement, query: ListQuery) -> bool:
        """§C8, applied at discovery instead of at the socket.

        Connection approval rejects a mismatched client anyway; filtering here is what
        stops a server browser from being a list of rows that all fail to join. The
        registry is not authority for compatibility — the server is — so this is a
        courtesy filter over advertised values, and the approval check still runs.
        """
        return (
            advertisement.protocol_version == query.protocol_version
            and advertisement.content_hash == query.content_hash
        )

    def _listing(self, entry: RegistryEntry, query: ListQuery, now_ms: int) -> dict[str, Any]:
        ad = entry.advertisement
        return {
            "server_id": ad.server_id,
            "address": ad.address,
            "port": ad.port,
            "name": ad.name,
            "region": ad.region,
            "map_id": ad.map_id,
            "build_id": ad.build_id,
            "protocol_version": ad.protocol_version,
            "content_hash": ad.content_hash,
            "player_count": ad.player_count,
            "max_players": ad.max_players,
            "passworded": ad.passworded,
            "dedicated": ad.dedicated,
            "compatible": self._is_compatible(ad, query),
            # Stated on every row, in both modes, because the alternative is a client
            # inferring reachability from presence. Nothing in this service has dialled
            # this address; NAT, firewall and PMTU behaviour need a real internet path
            # (execution map §9). A future prober fills `verified_at_ms`.
            "reachability": "unverified",
            "verified_at_ms": None,
            "last_heartbeat_ms": entry.last_heartbeat_ms,
            "expires_at_ms": entry.expires_at_ms(self.policy.ttl_ms),
            "age_ms": now_ms - entry.first_seen_ms,
        }
