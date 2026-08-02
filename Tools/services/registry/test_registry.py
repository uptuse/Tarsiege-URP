"""Registry core tests. No sockets, no wall clock, no network of any kind.

Run from `Tools/services`:

    python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'
"""

from __future__ import annotations

import unittest

from registry.protocol import (
    DiscoveryError,
    canonical_json,
    parse_heartbeat,
    parse_list_query,
)
from registry.registry import ManualClock, RegistryPolicy, ServerRegistry


# Both fixtures carry hex letters on purpose: an all-digit hash would make the
# "uppercase is rejected" case a no-op that passes for the wrong reason.
HASH_A = "0123456789abcdef" * 4
HASH_B = "fedcba9876543210" * 4
OWNER_A = "unauthenticated-peer:10.0.0.1"
OWNER_B = "unauthenticated-peer:10.0.0.2"


def heartbeat(server_id: str = "tarsiege-a", **overrides: object) -> dict:
    payload = {
        "schema": 1,
        "server_id": server_id,
        "address": "203.0.113.10",
        "port": 7979,
        "protocol_version": 1,
        "content_hash": HASH_A,
        "name": "Ember Ridge",
        "region": "eu-west",
        "map_id": "sandbox.01",
        "build_id": "2026.08.01-1",
        "player_count": 3,
        "max_players": 64,
        "passworded": False,
        "dedicated": True,
    }
    payload.update(overrides)
    return payload


def query(**overrides: object) -> dict:
    payload = {"schema": 1, "protocol_version": 1, "content_hash": HASH_A}
    payload.update(overrides)
    return payload


def new_registry(clock: ManualClock | None = None, **policy: int | bool) -> tuple[ServerRegistry, ManualClock]:
    """A registry with a manual clock and a self-consistent policy.

    `RegistryPolicy` requires `min_heartbeat_interval_ms <= heartbeat_interval_ms < ttl_ms`,
    so a test that shortens the TTL to make expiry observable has to move the other two
    with it. Deriving them here keeps that arithmetic out of every test body; the
    invariant itself is asserted directly in `PolicyTests`.
    """
    ttl = int(policy.get("ttl_ms", RegistryPolicy.ttl_ms))
    minimum = int(policy.get("min_heartbeat_interval_ms",
                             min(RegistryPolicy.min_heartbeat_interval_ms, max(1, ttl // 3))))
    policy["min_heartbeat_interval_ms"] = minimum
    policy.setdefault("heartbeat_interval_ms", max(minimum, ttl // 3, 1))
    the_clock = clock or ManualClock(1_000_000)
    return ServerRegistry(RegistryPolicy(**policy), the_clock), the_clock


class HeartbeatParsingTests(unittest.TestCase):
    def test_valid_heartbeat_parses_every_field(self):
        advertisement = parse_heartbeat(heartbeat())

        self.assertEqual(advertisement.server_id, "tarsiege-a")
        self.assertEqual(advertisement.port, 7979)
        self.assertEqual(advertisement.content_hash, HASH_A)
        self.assertTrue(advertisement.dedicated)

    def test_optional_fields_take_declared_defaults(self):
        payload = heartbeat()
        for optional in ("name", "region", "passworded", "dedicated"):
            del payload[optional]

        advertisement = parse_heartbeat(payload)

        self.assertEqual(advertisement.name, "")
        self.assertEqual(advertisement.region, "unknown")
        self.assertFalse(advertisement.passworded)
        self.assertTrue(advertisement.dedicated)

    def test_unknown_field_is_rejected_rather_than_ignored(self):
        # The reason this rule exists: a tolerant parser is how an account identifier
        # reaches a public server listing without anyone deciding to put it there.
        with self.assertRaises(DiscoveryError) as caught:
            parse_heartbeat(heartbeat(owner_account="76561197960287930"))

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_FIELD_UNKNOWN")

    def test_missing_required_field_is_rejected(self):
        payload = heartbeat()
        del payload["content_hash"]

        with self.assertRaises(DiscoveryError) as caught:
            parse_heartbeat(payload)

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_FIELD_MISSING")

    def test_boolean_is_not_accepted_where_an_integer_is_declared(self):
        # isinstance(True, int) is True in Python, so an unguarded check stores port 1.
        with self.assertRaises(DiscoveryError) as caught:
            parse_heartbeat(heartbeat(port=True))

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_MALFORMED")

    def test_out_of_range_scalars_are_rejected(self):
        for field, value in (
            ("port", 0),
            ("port", 65536),
            ("protocol_version", 0),
            ("protocol_version", 65536),
            ("max_players", 0),
            ("max_players", 256),
            ("player_count", -1),
        ):
            with self.subTest(field=field, value=value):
                with self.assertRaises(DiscoveryError) as caught:
                    parse_heartbeat(heartbeat(**{field: value}))
                self.assertIn(
                    caught.exception.reason_code,
                    {"DISCOVERY_FIELD_OUT_OF_BOUNDS", "DISCOVERY_MALFORMED"},
                )

    def test_player_count_may_not_exceed_max_players(self):
        with self.assertRaises(DiscoveryError) as caught:
            parse_heartbeat(heartbeat(player_count=65, max_players=64))

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_FIELD_OUT_OF_BOUNDS")

    def test_content_hash_must_be_exactly_64_lowercase_hex(self):
        for bad in (HASH_A.upper(), "abc", "g" * 64, HASH_A + "0", 1234):
            with self.subTest(value=bad):
                with self.assertRaises(DiscoveryError):
                    parse_heartbeat(heartbeat(content_hash=bad))

    def test_map_id_cannot_be_a_path(self):
        # §C8: "Identity is never a path, a name, or an incidental prefab hash."
        with self.assertRaises(DiscoveryError) as caught:
            parse_heartbeat(heartbeat(map_id="Assets/Scenes/TarsiegeSandbox.unity"))

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_FIELD_OUT_OF_BOUNDS")

    def test_display_name_rejects_control_characters_and_overlong_text(self):
        for bad in ("Ember\x1b[31m Ridge", "Ember\nRidge", "x" * 49, "Ember ‮Ridge"):
            with self.subTest(value=bad):
                with self.assertRaises(DiscoveryError) as caught:
                    parse_heartbeat(heartbeat(name=bad))
                self.assertEqual(caught.exception.reason_code, "DISCOVERY_FIELD_OUT_OF_BOUNDS")

    def test_server_id_has_a_minimum_length(self):
        with self.assertRaises(DiscoveryError):
            parse_heartbeat(heartbeat(server_id="short"))

    def test_bind_address_is_not_a_dialable_address(self):
        for bad in ("0.0.0.0", "::", "[::]"):
            with self.subTest(address=bad):
                with self.assertRaises(DiscoveryError) as caught:
                    parse_heartbeat(heartbeat(address=bad))
                self.assertEqual(caught.exception.reason_code, "DISCOVERY_ADDRESS_NOT_ROUTABLE")

    def test_address_may_not_carry_a_scheme_a_path_or_a_port(self):
        for bad in ("http://203.0.113.10", "203.0.113.10/join", "203.0.113.10 7979"):
            with self.subTest(address=bad):
                with self.assertRaises(DiscoveryError):
                    parse_heartbeat(heartbeat(address=bad))

    def test_schema_mismatch_is_its_own_reason_code(self):
        with self.assertRaises(DiscoveryError) as caught:
            parse_heartbeat(heartbeat(schema=2))

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_SCHEMA_UNSUPPORTED")

    def test_non_object_payload_is_rejected(self):
        for bad in ([], "heartbeat", 7, None):
            with self.subTest(payload=bad):
                with self.assertRaises(DiscoveryError) as caught:
                    parse_heartbeat(bad)
                self.assertEqual(caught.exception.reason_code, "DISCOVERY_MALFORMED")

    def test_an_unregistered_reason_code_cannot_be_raised(self):
        with self.assertRaises(AssertionError):
            raise DiscoveryError("DISCOVERY_NOT_A_REAL_CODE", "typo")


class TtlTests(unittest.TestCase):
    def test_entry_is_listed_until_its_ttl_and_not_after(self):
        registry, clock = new_registry(ttl_ms=90_000)
        registry.heartbeat(heartbeat(), OWNER_A)

        clock.advance(89_999)
        self.assertEqual(registry.list_servers(query())["count"], 1)

        clock.advance(1)  # exactly at the TTL; the boundary belongs to the delisted side
        self.assertEqual(registry.list_servers(query())["count"], 0)

    def test_expiry_is_enforced_on_read_even_if_eviction_never_runs(self):
        # A registry whose correctness depends on a sweeper lists dead servers for as
        # long as that sweeper is wedged.
        registry, clock = new_registry(ttl_ms=10_000)
        registry.heartbeat(heartbeat(), OWNER_A)
        clock.advance(10_000)

        listed = registry.list_servers(query())

        self.assertEqual(listed["count"], 0)
        self.assertEqual(len(registry), 1, "the row is still retained; only visibility expired")

    def test_eviction_reclaims_expired_rows(self):
        registry, clock = new_registry(ttl_ms=10_000)
        registry.heartbeat(heartbeat("tarsiege-a"), OWNER_A)
        registry.heartbeat(heartbeat("tarsiege-b"), OWNER_B)
        clock.advance(10_000)

        self.assertEqual(registry.evict_expired(), 2)
        self.assertEqual(len(registry), 0)

    def test_heartbeat_extends_expiry(self):
        registry, clock = new_registry(ttl_ms=10_000, min_heartbeat_interval_ms=0)
        first = registry.heartbeat(heartbeat(), OWNER_A)

        clock.advance(9_000)
        second = registry.heartbeat(heartbeat(), OWNER_A)

        self.assertEqual(second["expires_at_ms"] - first["expires_at_ms"], 9_000)
        clock.advance(9_999)
        self.assertEqual(registry.list_servers(query())["count"], 1)

    def test_stats_separates_live_from_retained(self):
        registry, clock = new_registry(ttl_ms=10_000)
        registry.heartbeat(heartbeat(), OWNER_A)
        clock.advance(10_000)

        stats = registry.stats()

        self.assertEqual(stats["live"], 0)
        self.assertEqual(stats["retained"], 1)

    def test_a_clock_rewind_never_resurrects_an_expired_entry(self):
        registry, clock = new_registry(ttl_ms=10_000)
        registry.heartbeat(heartbeat(), OWNER_A)
        clock.advance(10_000)
        self.assertEqual(registry.list_servers(query())["count"], 0)

        clock.set(clock.now_ms() - 20_000)
        listed = registry.list_servers(query())
        self.assertEqual(listed["count"], 0)
        self.assertEqual(listed["now_ms"], 1_010_000)


class RateLimitTests(unittest.TestCase):
    def test_heartbeat_sooner_than_the_minimum_interval_is_rejected(self):
        registry, clock = new_registry(min_heartbeat_interval_ms=5_000)
        registry.heartbeat(heartbeat(), OWNER_A)
        clock.advance(4_999)

        with self.assertRaises(DiscoveryError) as caught:
            registry.heartbeat(heartbeat(), OWNER_A)

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_RATE_LIMITED")

    def test_a_rate_limited_heartbeat_does_not_act_as_a_keepalive(self):
        registry, clock = new_registry(ttl_ms=10_000, min_heartbeat_interval_ms=9_000)
        registered = registry.heartbeat(heartbeat(), OWNER_A)

        for _ in range(8):
            clock.advance(1_000)
            with self.assertRaises(DiscoveryError):
                registry.heartbeat(heartbeat(), OWNER_A)

        # Eight seconds of rejected beats have bought no time at all: the expiry is
        # still the one the single accepted heartbeat set.
        self.assertEqual(
            registry.list_servers(query())["servers"][0]["expires_at_ms"],
            registered["expires_at_ms"],
        )
        clock.advance(2_000)
        self.assertEqual(registry.list_servers(query())["count"], 0)

    def test_first_heartbeat_is_never_rate_limited(self):
        registry, _ = new_registry(min_heartbeat_interval_ms=5_000)

        registry.heartbeat(heartbeat("tarsiege-a"), OWNER_A)
        registry.heartbeat(heartbeat("tarsiege-b"), OWNER_B)

        self.assertEqual(registry.list_servers(query())["count"], 2)

    def test_a_clock_that_moves_backwards_rate_limits_rather_than_admits(self):
        registry, clock = new_registry(min_heartbeat_interval_ms=5_000)
        registry.heartbeat(heartbeat(), OWNER_A)
        clock.set(clock.now_ms() - 60_000)

        with self.assertRaises(DiscoveryError) as caught:
            registry.heartbeat(heartbeat(), OWNER_A)

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_RATE_LIMITED")


class OwnerBindingTests(unittest.TestCase):
    def test_a_second_owner_cannot_overwrite_a_live_listing(self):
        registry, _ = new_registry()
        registry.heartbeat(heartbeat(), OWNER_A)

        with self.assertRaises(DiscoveryError) as caught:
            registry.heartbeat(heartbeat(address="198.51.100.5"), OWNER_B)

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_OWNER_MISMATCH")
        self.assertEqual(registry.list_servers(query())["servers"][0]["address"], "203.0.113.10")

    def test_the_binding_dies_with_the_entry(self):
        # Documented consequence, not an accident: the binding is a property of the
        # entry, so an expired server_id is claimable. The real gap is that the
        # fingerprint is unauthenticated at all.
        registry, clock = new_registry(ttl_ms=10_000)
        registry.heartbeat(heartbeat(), OWNER_A)
        clock.advance(10_000)

        registry.heartbeat(heartbeat(address="198.51.100.5"), OWNER_B)

        self.assertEqual(registry.list_servers(query())["servers"][0]["address"], "198.51.100.5")

    def test_owner_fingerprint_is_bounded_and_must_be_printable(self):
        registry, _ = new_registry()
        for bad in ("", "x" * 129, "peer\x00", 42, None):
            with self.subTest(fingerprint=bad):
                with self.assertRaises(DiscoveryError):
                    registry.heartbeat(heartbeat(), bad)


class CapacityTests(unittest.TestCase):
    def test_a_full_registry_rejects_new_servers(self):
        registry, _ = new_registry(max_entries=2)
        registry.heartbeat(heartbeat("tarsiege-a"), OWNER_A)
        registry.heartbeat(heartbeat("tarsiege-b"), OWNER_A)

        with self.assertRaises(DiscoveryError) as caught:
            registry.heartbeat(heartbeat("tarsiege-c"), OWNER_A)

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_REGISTRY_FULL")

    def test_a_full_registry_still_accepts_refreshes_from_registered_servers(self):
        # Otherwise capacity pressure silently delists the fleet it is already holding.
        registry, clock = new_registry(max_entries=1, min_heartbeat_interval_ms=0)
        registry.heartbeat(heartbeat("tarsiege-a"), OWNER_A)
        clock.advance(1_000)

        response = registry.heartbeat(heartbeat("tarsiege-a", player_count=9), OWNER_A)

        self.assertTrue(response["ok"])
        self.assertEqual(registry.list_servers(query())["servers"][0]["player_count"], 9)

    def test_capacity_is_measured_against_live_entries(self):
        registry, clock = new_registry(max_entries=1, ttl_ms=10_000)
        registry.heartbeat(heartbeat("tarsiege-a"), OWNER_A)
        clock.advance(10_000)

        registry.heartbeat(heartbeat("tarsiege-b"), OWNER_B)

        self.assertEqual(registry.list_servers(query())["count"], 1)

    def test_a_live_entry_is_never_evicted_to_admit_a_new_one(self):
        registry, clock = new_registry(max_entries=1, ttl_ms=10_000)
        registry.heartbeat(heartbeat("tarsiege-a"), OWNER_A)
        clock.advance(9_999)

        with self.assertRaises(DiscoveryError):
            registry.heartbeat(heartbeat("tarsiege-b"), OWNER_B)

        self.assertEqual(registry.list_servers(query())["servers"][0]["server_id"], "tarsiege-a")


class PolicyTests(unittest.TestCase):
    def test_listen_hosts_are_rejected_when_the_policy_requires_dedicated(self):
        # §C11: "Host is test-only and never ships."
        registry, _ = new_registry(allow_non_dedicated=False)

        with self.assertRaises(DiscoveryError) as caught:
            registry.heartbeat(heartbeat(dedicated=False), OWNER_A)

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_NOT_DEDICATED")

    def test_listen_hosts_are_accepted_by_the_local_fleet_default(self):
        registry, _ = new_registry()

        response = registry.heartbeat(heartbeat(dedicated=False), OWNER_A)

        self.assertTrue(response["ok"])

    def test_loopback_is_rejected_when_the_policy_says_so(self):
        registry, _ = new_registry(allow_loopback=False)

        with self.assertRaises(DiscoveryError) as caught:
            registry.heartbeat(heartbeat(address="127.0.0.1"), OWNER_A)

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_ADDRESS_NOT_ROUTABLE")

    def test_a_heartbeat_interval_at_or_above_the_ttl_is_a_configuration_error(self):
        for interval in (90_000, 120_000):
            with self.subTest(interval=interval):
                with self.assertRaises(ValueError):
                    RegistryPolicy(ttl_ms=90_000, heartbeat_interval_ms=interval)

    def test_policy_types_are_checked_instead_of_coerced(self):
        for field, value in (
            ("ttl_ms", True), ("max_entries", 1.5),
            ("allow_loopback", 1), ("allow_non_dedicated", "yes"),
        ):
            with self.subTest(field=field), self.assertRaises(ValueError):
                RegistryPolicy(**{field: value})


class CompatibilityFilterTests(unittest.TestCase):
    def setUp(self):
        self.registry, self.clock = new_registry()
        self.registry.heartbeat(heartbeat("tarsiege-a"), OWNER_A)
        self.registry.heartbeat(heartbeat("tarsiege-b", content_hash=HASH_B), OWNER_B)
        self.registry.heartbeat(heartbeat("tarsiege-c", protocol_version=2), "peer:3")

    def test_strict_mode_returns_only_joinable_servers(self):
        listed = self.registry.list_servers(query())

        self.assertEqual([s["server_id"] for s in listed["servers"]], ["tarsiege-a"])

    def test_content_hash_mismatch_alone_removes_a_server(self):
        listed = self.registry.list_servers(query(content_hash=HASH_B))

        self.assertEqual([s["server_id"] for s in listed["servers"]], ["tarsiege-b"])

    def test_any_mode_annotates_instead_of_filtering(self):
        listed = self.registry.list_servers(query(compatibility="any"))

        self.assertEqual(listed["count"], 3)
        self.assertEqual(
            {s["server_id"]: s["compatible"] for s in listed["servers"]},
            {"tarsiege-a": True, "tarsiege-b": False, "tarsiege-c": False},
        )

    def test_an_undefined_compatibility_mode_is_rejected(self):
        with self.assertRaises(DiscoveryError) as caught:
            parse_list_query(query(compatibility="loose"))

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_FIELD_OUT_OF_BOUNDS")


class ListingShapeTests(unittest.TestCase):
    def test_ordering_is_canonical_and_independent_of_insertion_order(self):
        forward, _ = new_registry()
        reverse, _ = new_registry()
        ids = ["tarsiege-a", "tarsiege-b", "tarsiege-c"]
        for server_id in ids:
            forward.heartbeat(heartbeat(server_id), OWNER_A)
        for server_id in reversed(ids):
            reverse.heartbeat(heartbeat(server_id), OWNER_A)

        self.assertEqual(
            [s["server_id"] for s in forward.list_servers(query())["servers"]],
            [s["server_id"] for s in reverse.list_servers(query())["servers"]],
        )

    def test_pagination_walks_the_whole_set_exactly_once(self):
        registry, _ = new_registry()
        expected = [f"tarsiege-{i:03d}" for i in range(7)]
        for server_id in expected:
            registry.heartbeat(heartbeat(server_id), OWNER_A)

        seen: list[str] = []
        cursor = None
        for _ in range(10):
            page = registry.list_servers(query(limit=2, cursor=cursor))
            seen.extend(s["server_id"] for s in page["servers"])
            cursor = page["next_cursor"]
            if cursor is None:
                break

        self.assertEqual(seen, expected)
        self.assertIsNone(cursor)

    def test_a_full_final_page_reports_no_cursor(self):
        registry, _ = new_registry()
        for i in range(4):
            registry.heartbeat(heartbeat(f"tarsiege-{i:03d}"), OWNER_A)

        page = registry.list_servers(query(limit=4))

        self.assertFalse(page["truncated"])
        self.assertIsNone(page["next_cursor"])

    def test_every_listing_states_that_reachability_is_unverified(self):
        # Nothing in this service has dialled the address. Presence must not be read as
        # reachability; NAT, firewall and PMTU behaviour need a real internet path.
        registry, _ = new_registry()
        registry.heartbeat(heartbeat(), OWNER_A)

        listing = registry.list_servers(query())["servers"][0]

        self.assertEqual(listing["reachability"], "unverified")
        self.assertIsNone(listing["verified_at_ms"])

    def test_the_listing_field_set_is_frozen_and_carries_no_identity(self):
        # This is the discovery half of the identity boundary: a server listing is a
        # server fact. Adding a player-, account- or token-shaped field here fails.
        registry, _ = new_registry()
        registry.heartbeat(heartbeat(), OWNER_A)

        listing = registry.list_servers(query())["servers"][0]

        self.assertEqual(
            set(listing),
            {
                "server_id", "address", "port", "name", "region", "map_id", "build_id",
                "protocol_version", "content_hash", "player_count", "max_players",
                "passworded", "dedicated", "compatible", "reachability", "verified_at_ms",
                "last_heartbeat_ms", "expires_at_ms", "age_ms",
            },
        )
        for forbidden in ("account", "sub", "token", "player_names", "owner_fingerprint"):
            self.assertNotIn(forbidden, listing)

    def test_owner_fingerprint_never_appears_in_a_response(self):
        registry, _ = new_registry()
        registry.heartbeat(heartbeat(), OWNER_A)

        body = canonical_json(registry.list_servers(query(compatibility="any")))

        self.assertNotIn(OWNER_A, body)


class DeregisterTests(unittest.TestCase):
    def test_owner_can_deregister(self):
        registry, _ = new_registry()
        registry.heartbeat(heartbeat(), OWNER_A)

        registry.deregister({"schema": 1, "server_id": "tarsiege-a"}, OWNER_A)

        self.assertEqual(registry.list_servers(query())["count"], 0)

    def test_a_stranger_cannot_deregister(self):
        registry, _ = new_registry()
        registry.heartbeat(heartbeat(), OWNER_A)

        with self.assertRaises(DiscoveryError) as caught:
            registry.deregister({"schema": 1, "server_id": "tarsiege-a"}, OWNER_B)

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_OWNER_MISMATCH")
        self.assertEqual(registry.list_servers(query())["count"], 1)

    def test_deregistering_an_unknown_server_is_its_own_reason_code(self):
        registry, _ = new_registry()

        with self.assertRaises(DiscoveryError) as caught:
            registry.deregister({"schema": 1, "server_id": "tarsiege-a"}, OWNER_A)

        self.assertEqual(caught.exception.reason_code, "DISCOVERY_UNKNOWN_SERVER")


class DeterminismTests(unittest.TestCase):
    def test_the_same_sequence_against_the_same_clock_produces_identical_bytes(self):
        # The injected clock is the whole reason this holds. Nothing in the core reaches
        # for wall time, so a registry run is a pure function of its inputs.
        def run() -> str:
            registry, clock = new_registry(clock=ManualClock(1_700_000_000_000), ttl_ms=30_000)
            transcript = []
            for index, server_id in enumerate(["tarsiege-b", "tarsiege-a", "tarsiege-c"]):
                transcript.append(registry.heartbeat(heartbeat(server_id, player_count=index), OWNER_A))
                clock.advance(6_000)
            transcript.append(registry.list_servers(query(compatibility="any")))
            transcript.append(registry.stats())
            return canonical_json(transcript)

        self.assertEqual(run(), run())


if __name__ == "__main__":
    unittest.main()
