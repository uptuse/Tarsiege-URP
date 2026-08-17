"""The Steam ticket slot, exercised with recorded Valve responses. No network.

Every test here passes a canned response through the injected transport, which is the
reason the transport is injected. The three tests that matter are not about parsing: they
are Family Sharing, the ban flags, and the distinction between "Valve said no" and "Valve
did not answer" — the three things a ticket integration gets wrong.
"""

from __future__ import annotations

import json
import unittest

from identity.adapters import SteamworksProviderAdapter, UnsafeAdapterError, require_production
from identity.slots import (
    IdentityBoundaryViolation,
    MatchSlotTable,
    SimulationJoinTicket,
    assert_no_account_identity,
)
from identity.steam import (
    MAX_TICKET_HEX_LEN,
    OWNER_POLICY_OWNER,
    OWNER_POLICY_PLAYER,
    STEAM_AUTH_URL,
    STEAM_END_SESSION_URL,
    SteamTicketError,
    SteamWebApiTicketVerifier,
    UnconfiguredSteamTicketVerifier,
)
from identity.tokens import MAX_SUBJECT_LEN


PLAYER_ID = "76561197960287930"
OWNER_ID = "76561197960287931"
TICKET = "14000000" + "ab" * 64
API_KEY = "0123456789ABCDEF0123456789ABCDEF"


class RecordedTransport:
    """Replays a canned body and records what it was asked. The whole test seam."""

    def __init__(self, body: object):
        self.body = body
        self.calls: list[tuple[str, dict[str, str]]] = []

    def __call__(self, url: str, params: dict[str, str]) -> bytes:
        self.calls.append((url, params))
        if isinstance(self.body, (bytes, bytearray)):
            return bytes(self.body)
        return json.dumps(self.body).encode("utf-8")


def ok_response(**overrides) -> dict:
    params = {
        "result": "OK", "steamid": PLAYER_ID, "ownersteamid": PLAYER_ID,
        "vacbanned": False, "publisherbanned": False,
    }
    params.update(overrides)
    return {"response": {"params": params}}


def verifier(body: object = None, **kwargs) -> tuple[SteamWebApiTicketVerifier, RecordedTransport]:
    transport = RecordedTransport(ok_response() if body is None else body)
    return SteamWebApiTicketVerifier(API_KEY, 480, transport, **kwargs), transport


class UnconfiguredSlotTests(unittest.TestCase):
    def test_an_unconfigured_slot_refuses_and_names_the_credential(self):
        # The dangerous alternative is a Steam path that silently trusts a client-asserted
        # id, which looks finished and authenticates nobody.
        with self.assertRaises(SteamTicketError) as caught:
            UnconfiguredSteamTicketVerifier().verify_ticket(TICKET)

        message = str(caught.exception)
        self.assertIn("publisher", message)
        self.assertIn("partner account", message)

    def test_the_adapter_defaults_to_the_unconfigured_slot(self):
        adapter = SteamworksProviderAdapter()

        self.assertFalse(adapter.production_ready)
        with self.assertRaises(SteamTicketError):
            adapter.resolve(TICKET)
        with self.assertRaises(UnsafeAdapterError):
            require_production(adapter)

    def test_a_user_level_api_key_is_refused_at_construction(self):
        # Discovered at construction rather than at the first player's sign-in.
        with self.assertRaises(SteamTicketError):
            SteamWebApiTicketVerifier("short", 480, RecordedTransport(ok_response()))
        with self.assertRaises(SteamTicketError):
            SteamWebApiTicketVerifier(API_KEY, 0, RecordedTransport(ok_response()))


class TicketVerificationTests(unittest.TestCase):
    def test_a_good_ticket_resolves_to_an_opaque_subject(self):
        steam, transport = verifier()

        result = steam.verify_ticket(TICKET, identity="tarsiege")

        self.assertEqual(result.subject(), f"steam:{PLAYER_ID}")
        url, params = transport.calls[0]
        self.assertEqual(url, STEAM_AUTH_URL)
        self.assertEqual(params["appid"], "480")
        self.assertEqual(params["ticket"], TICKET)

    def test_the_identity_string_is_forwarded_because_without_it_tickets_replay(self):
        # A ticket obtained by any other service on the same app id is otherwise replayable
        # here — the classic confused deputy against Steam auth.
        steam, transport = verifier()
        steam.verify_ticket(TICKET, identity="tarsiege")

        self.assertEqual(transport.calls[0][1]["identity"], "tarsiege")

    def test_a_steam_subject_fits_inside_the_token_s_subject_bound(self):
        steam, _ = verifier()
        subject = steam.verify_ticket(TICKET).subject()

        self.assertLessEqual(len(subject), MAX_SUBJECT_LEN)

    def test_valve_rejecting_the_ticket_is_the_player_s_problem_not_the_server_s(self):
        steam, _ = verifier({"response": {"error": {"errorcode": 101, "errordesc": "Invalid ticket"}}})

        with self.assertRaises(SteamTicketError) as caught:
            steam.verify_ticket(TICKET)
        self.assertFalse(caught.exception.transport_fault)
        self.assertIn("Invalid ticket", str(caught.exception))

    def test_valve_being_unreachable_is_the_server_s_problem_not_the_player_s(self):
        # Collapsing these two makes a Steam outage look like a wave of forged tickets in
        # telemetry, which is how an outage gets misdiagnosed for a day.
        steam, _ = verifier(b"<html>502 Bad Gateway</html>")

        with self.assertRaises(SteamTicketError) as caught:
            steam.verify_ticket(TICKET)
        self.assertTrue(caught.exception.transport_fault)

    def test_a_non_ok_result_is_refused(self):
        steam, _ = verifier(ok_response(result="Failure"))
        with self.assertRaises(SteamTicketError):
            steam.verify_ticket(TICKET)

    def test_an_oversized_or_non_hex_ticket_never_reaches_valve(self):
        # The ticket is attacker-supplied and feeds an outbound request; without the bound a
        # client chooses how large a request this service makes to Valve.
        steam, transport = verifier()
        for bad in ("z" * 32, "ab" * MAX_TICKET_HEX_LEN, ""):
            with self.subTest(ticket=bad[:12]):
                with self.assertRaises(SteamTicketError):
                    steam.verify_ticket(bad)
        self.assertEqual(transport.calls, [])


class FamilySharingTests(unittest.TestCase):
    """`steamid` is not `ownersteamid`, and which one identity keys on is a policy choice."""

    def test_the_player_and_the_owner_can_differ(self):
        steam, _ = verifier(ok_response(ownersteamid=OWNER_ID))
        result = steam.verify_ticket(TICKET)

        self.assertEqual(result.steam_id, PLAYER_ID)
        self.assertEqual(result.owner_steam_id, OWNER_ID)

    def test_the_subject_follows_the_configured_policy(self):
        steam, _ = verifier(ok_response(ownersteamid=OWNER_ID))
        result = steam.verify_ticket(TICKET)

        self.assertEqual(result.subject(OWNER_POLICY_PLAYER), f"steam:{PLAYER_ID}")
        self.assertEqual(result.subject(OWNER_POLICY_OWNER), f"steam:{OWNER_ID}")

    def test_the_adapter_carries_the_policy_so_it_is_a_decision_not_an_accident(self):
        transport = RecordedTransport(ok_response(ownersteamid=OWNER_ID))
        steam = SteamWebApiTicketVerifier(API_KEY, 480, transport)

        by_owner = SteamworksProviderAdapter(steam, owner_subject_policy=OWNER_POLICY_OWNER)
        self.assertEqual(by_owner.resolve(TICKET), f"steam:{OWNER_ID}")

    def test_an_unknown_policy_is_refused(self):
        with self.assertRaises(ValueError):
            SteamworksProviderAdapter(owner_subject_policy="whatever")


class BanFlagTests(unittest.TestCase):
    def test_a_vac_banned_account_is_refused_by_default(self):
        # Checked here rather than left to the caller, because the failure mode of leaving
        # it to the caller is that everyone forgets: the ticket verified, so it looks fine.
        steam, _ = verifier(ok_response(vacbanned=True))
        with self.assertRaises(SteamTicketError):
            steam.verify_ticket(TICKET)

    def test_a_publisher_banned_account_is_refused_by_default(self):
        steam, _ = verifier(ok_response(publisherbanned=True))
        with self.assertRaises(SteamTicketError):
            steam.verify_ticket(TICKET)

    def test_the_policy_can_be_relaxed_explicitly(self):
        steam, _ = verifier(ok_response(vacbanned=True), reject_vac_banned=False)
        self.assertTrue(steam.verify_ticket(TICKET).vac_banned)


class SessionLifecycleTests(unittest.TestCase):
    def test_ending_a_session_tells_valve(self):
        # A verifier that never ends sessions leaks them until it is rate-limited.
        steam, transport = verifier()
        steam.end_session(PLAYER_ID)

        self.assertEqual(transport.calls[0][0], STEAM_END_SESSION_URL)
        self.assertEqual(transport.calls[0][1]["steamid"], PLAYER_ID)


class BoundaryTests(unittest.TestCase):
    """A real provider must not weaken §1: the simulation still never sees an account."""

    def test_a_steam_subject_is_scrubbed_at_the_slot_boundary_like_any_other(self):
        steam, _ = verifier()
        subject = steam.verify_ticket(TICKET).subject()
        table = MatchSlotTable("match.0001", capacity=4)
        slot = table.admit(subject)
        ticket = SimulationJoinTicket(
            slot=slot.wire, match_id="match.0001", admitted_at_ms=1_700_000_000_000
        )

        payload = ticket.to_sim_payload()

        self.assertNotIn(PLAYER_ID, json.dumps(payload))
        assert_no_account_identity(payload, [subject])

    def test_a_steam_id_hidden_under_an_innocent_field_name_is_still_caught(self):
        # The realistic leak is not a field called `account_id`; it is the same string under
        # a field called `owner`, which is why the scrub scans values at depth.
        steam, _ = verifier()
        subject = steam.verify_ticket(TICKET).subject()

        with self.assertRaises(IdentityBoundaryViolation):
            assert_no_account_identity({"owner": {"tag": subject}}, [subject])


if __name__ == "__main__":
    unittest.main()
