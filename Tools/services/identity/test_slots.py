"""The account-to-slot boundary — the invariant this whole lane exists to lock in.

If any test in this file starts failing, account identity has found a path toward
`SimState`, `SimulationContentHash` or a replay, and §C14's "what state is captured,
restored, hashed, replicated" has stopped having an answer.
"""

from __future__ import annotations

import unittest
from dataclasses import fields

from identity.clock import ManualClock
from identity.reason_codes import IdentityError
from identity.slots import (
    MAX_MATCH_ID_LEN,
    MAX_SCRUB_DEPTH,
    MIN_SCANNABLE_SUBJECT_LEN,
    IdentityBoundaryViolation,
    MatchSlotTable,
    SimulationJoinTicket,
    SlotId,
    assert_no_account_identity,
    assert_type_carries_no_identity,
)


T0 = 1_700_000_000_000
MATCH = "match.0001"

# Deliberately awkward subjects: a provider prefix, a raw numeric id of the shape Steam
# uses, and one containing characters that a naive substring scan would mishandle.
SUBJECT_A = "fake-local:9f2c8ab41e77"
SUBJECT_B = "76561197960287930"
SUBJECT_C = "eos|4a7d2f9c1b0e"


def table(capacity: int = 4, grace_ms: int = 60_000) -> tuple[MatchSlotTable, ManualClock]:
    clock = ManualClock(T0)
    return MatchSlotTable(MATCH, capacity, clock, grace_ms), clock


class SlotOpacityTests(unittest.TestCase):
    def test_a_slot_carries_no_trace_of_the_account_that_holds_it(self):
        slots, _ = table()

        for subject in (SUBJECT_A, SUBJECT_B, SUBJECT_C):
            with self.subTest(subject=subject):
                wire = slots.admit(subject).wire
                self.assertNotIn(subject, wire)
                # Not just the whole subject: no run of it either.
                for start in range(0, len(subject) - 4):
                    self.assertNotIn(subject[start:start + 5], wire)

    def test_slot_allocation_is_a_function_of_arrival_order_not_of_identity(self):
        # There is no derivation from the subject, so there is nothing to reverse. That is
        # a stronger claim than hashing the subject would give: a hash of a low-entropy
        # account id is brute-forceable by anyone holding the account list.
        forward, _ = table()
        reverse, _ = table()
        subjects = [SUBJECT_A, SUBJECT_B, SUBJECT_C]

        forward_indices = [forward.admit(s).index for s in subjects]
        reverse_indices = [reverse.admit(s).index for s in reversed(subjects)]

        self.assertEqual(forward_indices, [0, 1, 2])
        self.assertEqual(forward_indices, reverse_indices)

    def test_the_wire_form_is_stable_and_names_its_match(self):
        self.assertEqual(SlotId(MATCH, 7).wire, "slot.match.0001.7")
        self.assertEqual(str(SlotId(MATCH, 7)), "slot.match.0001.7")

    def test_slot_and_match_identifiers_are_bounded_canonical_values(self):
        for call in (
            lambda: SlotId("", 0),
            lambda: SlotId("match/account", 0),
            lambda: SlotId("x" * (MAX_MATCH_ID_LEN + 1), 0),
            lambda: SlotId(MATCH, True),
            lambda: SlotId(MATCH, 255),
        ):
            with self.subTest(call=call), self.assertRaises(ValueError):
                call()


class SlotLifecycleTests(unittest.TestCase):
    def test_a_reconnecting_account_resumes_its_own_slot(self):
        # §C16 late-join/reconnect and bundle G3 session resumption both assume this. It is
        # also the reason the account-to-slot map has to exist at all.
        slots, _ = table()
        first = slots.admit(SUBJECT_A)
        slots.admit(SUBJECT_B)

        slots.release(first)
        resumed = slots.admit(SUBJECT_A)

        self.assertEqual(resumed, first)

    def test_a_released_slot_is_held_for_the_grace_window_and_then_freed(self):
        slots, clock = table(capacity=1, grace_ms=30_000)
        held = slots.admit(SUBJECT_A)
        slots.release(held)

        clock.advance(29_999)
        self.assertEqual(slots.expire_reservations(), 0)
        with self.assertRaises(IdentityError):
            slots.admit(SUBJECT_B)

        clock.advance(1)
        self.assertEqual(slots.expire_reservations(), 1)
        self.assertEqual(slots.admit(SUBJECT_B).index, 0)

    def test_an_active_slot_is_never_expired(self):
        slots, clock = table()
        slots.admit(SUBJECT_A)

        clock.advance(10_000_000)

        self.assertEqual(slots.expire_reservations(), 0)

    def test_capacity_is_enforced_with_a_registered_code(self):
        slots, _ = table(capacity=2)
        slots.admit(SUBJECT_A)
        slots.admit(SUBJECT_B)

        with self.assertRaises(IdentityError) as caught:
            slots.admit(SUBJECT_C)

        self.assertEqual(caught.exception.reason_code, "IDENTITY_SLOTS_EXHAUSTED")

    def test_a_freed_index_is_reused_deterministically(self):
        slots, clock = table(capacity=3, grace_ms=0)
        first = slots.admit(SUBJECT_A)
        slots.admit(SUBJECT_B)
        slots.release(first)
        slots.expire_reservations()

        self.assertEqual(slots.admit(SUBJECT_C).index, 0, "lowest free index, always")

    def test_a_duplicate_release_does_not_extend_the_reconnect_window(self):
        slots, clock = table(capacity=1, grace_ms=10_000)
        held = slots.admit(SUBJECT_A)
        slots.release(held)
        clock.advance(9_000)
        slots.release(held)
        clock.advance(1_000)
        self.assertEqual(slots.expire_reservations(), 1)

    def test_cross_match_and_unallocated_slot_operations_fail_closed(self):
        slots, _ = table()
        held = slots.admit(SUBJECT_A)
        for alien in (SlotId("match.else", held.index), SlotId(MATCH, 3)):
            with self.subTest(slot=alien), self.assertRaises(IdentityBoundaryViolation):
                slots.release(alien)
        with self.assertRaises(IdentityBoundaryViolation):
            slots.resolve_account(SlotId("match.else", held.index))

    def test_admitting_a_non_subject_is_rejected(self):
        slots, _ = table()
        for bad in ("", None, 7, []):
            with self.subTest(subject=bad):
                with self.assertRaises(IdentityError):
                    slots.admit(bad)

    def test_capacity_bounds_are_checked_at_construction(self):
        for bad in (0, -1, 256, True, "four"):
            with self.subTest(capacity=bad):
                with self.assertRaises(ValueError):
                    MatchSlotTable(MATCH, bad)


class MappingLifetimeTests(unittest.TestCase):
    def test_the_authority_can_resolve_an_account_while_the_match_is_live(self):
        slots, _ = table()
        slot = slots.admit(SUBJECT_A)

        self.assertEqual(slots.resolve_account(slot), SUBJECT_A)
        self.assertIsNone(slots.resolve_account(SlotId(MATCH, 3)))

    def test_closing_the_match_scrubs_the_mapping(self):
        # This is what keeps the mapping out of anything durable. A replay, a state hash or
        # a post-match report written after close() has nothing to leak.
        slots, _ = table()
        slot = slots.admit(SUBJECT_A)

        slots.close()

        self.assertEqual(len(slots), 0)
        self.assertEqual(slots.live_subjects(), frozenset())
        with self.assertRaises(IdentityError) as caught:
            slots.resolve_account(slot)
        self.assertEqual(caught.exception.reason_code, "IDENTITY_SLOT_TABLE_CLOSED")

    def test_every_operation_on_a_closed_table_fails_closed(self):
        slots, _ = table()
        slot = slots.admit(SUBJECT_A)
        slots.close()

        for call in (
            lambda: slots.admit(SUBJECT_B),
            lambda: slots.release(slot),
            lambda: slots.expire_reservations(),
            lambda: slots.resolve_account(slot),
        ):
            with self.assertRaises(IdentityError):
                call()


class SimulationTicketTests(unittest.TestCase):
    def test_the_ticket_field_set_is_frozen(self):
        # Note what is absent: no subject, no token, no issuer, no provider, no display
        # name, no address. Adding one is now a deliberate act with a failing test on it.
        self.assertEqual(
            {f.name for f in fields(SimulationJoinTicket)}, {"slot", "match_id", "admitted_at_ms"}
        )

    def test_the_ticket_type_carries_no_identity_shaped_field_name(self):
        assert_type_carries_no_identity(SimulationJoinTicket)

    def test_a_ticket_payload_passes_the_scrub(self):
        ticket = SimulationJoinTicket(SlotId(MATCH, 2).wire, MATCH, T0)

        assert_no_account_identity(ticket.to_sim_payload(), {SUBJECT_A, SUBJECT_B})

    def test_a_ticket_cannot_claim_a_slot_from_another_match_or_a_noncanonical_index(self):
        for slot in ("slot.match.other.2", f"slot.{MATCH}.02", SUBJECT_A):
            with self.subTest(slot=slot), self.assertRaises(ValueError):
                SimulationJoinTicket(slot, MATCH, T0)


class ScrubTests(unittest.TestCase):
    subjects = (SUBJECT_A, SUBJECT_B, SUBJECT_C)

    def test_an_ordinary_simulation_payload_passes(self):
        payload = {
            "slot": "slot.match.0001.3",
            "match_id": MATCH,
            "team": 1,
            "spawn": {"point_id": 4, "position": [12.5, 0.0, -88.25]},
            "armor_id": "medium",
            "tick": 1200,
            "ready": False,
            "loadout": ["spinfusor", "grenade"],
            "note": None,
        }

        assert_no_account_identity(payload, self.subjects)

    def test_an_account_shaped_field_name_fails_whatever_it_holds(self):
        # This is the one that catches the field somebody adds next year without knowing
        # the rule existed.
        for key in ("account", "account_id", "sub", "jti", "token", "steam_id", "persona",
                    "email", "credential", "auth", "provider", "session_ticket"):
            with self.subTest(key=key):
                with self.assertRaises(IdentityBoundaryViolation):
                    assert_no_account_identity({"slot": "slot.a.1", key: "harmless"}, ())

    def test_field_name_matching_is_case_insensitive(self):
        with self.assertRaises(IdentityBoundaryViolation):
            assert_no_account_identity({"AccountId": "x"}, ())

    def test_a_live_subject_fails_however_innocent_the_key_is(self):
        # The realistic way it happens: `owner`, `handle`, `player_tag`.
        for key in ("owner", "handle", "player_tag", "label"):
            with self.subTest(key=key):
                with self.assertRaises(IdentityBoundaryViolation):
                    assert_no_account_identity({key: SUBJECT_A}, self.subjects)

    def test_a_subject_hidden_inside_a_longer_string_fails(self):
        with self.assertRaises(IdentityBoundaryViolation):
            assert_no_account_identity({"tag": f"player[{SUBJECT_A}] joined"}, self.subjects)

    def test_a_subject_nested_in_a_list_fails(self):
        with self.assertRaises(IdentityBoundaryViolation):
            assert_no_account_identity({"roster": [{"who": [SUBJECT_C]}]}, self.subjects)

    def test_a_subject_used_as_a_key_fails(self):
        with self.assertRaises(IdentityBoundaryViolation):
            assert_no_account_identity({"scores": {SUBJECT_B: 12}}, self.subjects)

    def test_a_numeric_subject_matches_exactly_and_not_by_digit_overlap(self):
        with self.assertRaises(IdentityBoundaryViolation):
            assert_no_account_identity({"value": int(SUBJECT_B)}, (SUBJECT_B,))

        # Containment on numbers would flag every integer sharing a digit run with a
        # numeric account id, which is most of them.
        assert_no_account_identity({"tick": 7695, "score": 1197}, (SUBJECT_B,))

    def test_excessive_nesting_fails_closed(self):
        payload: object = "leaf"
        for _ in range(MAX_SCRUB_DEPTH + 2):
            payload = {"next": payload}

        with self.assertRaises(IdentityBoundaryViolation) as caught:
            assert_no_account_identity(payload, ())

        self.assertIn("nests deeper", str(caught.exception))

    def test_a_type_that_is_not_json_shaped_fails_closed(self):
        for bad in ({"x": {1, 2}}, {"x": object()}, {"x": b"bytes"}):
            with self.subTest(payload=bad):
                with self.assertRaises(IdentityBoundaryViolation):
                    assert_no_account_identity(bad, ())

    def test_a_non_string_key_fails(self):
        with self.assertRaises(IdentityBoundaryViolation):
            assert_no_account_identity({7: "x"}, ())

    def test_the_scrub_refuses_to_run_on_a_subject_too_short_to_scan(self):
        # A two-character subject would match half the strings in any payload, and a scrub
        # that cries wolf gets switched off. Refuse rather than degrade.
        with self.assertRaises(IdentityBoundaryViolation) as caught:
            assert_no_account_identity({"slot": "slot.a.1"}, ("ab",))

        self.assertIn(str(MIN_SCANNABLE_SUBJECT_LEN), str(caught.exception))

    def test_a_non_string_subject_is_refused(self):
        with self.assertRaises(IdentityBoundaryViolation):
            assert_no_account_identity({"slot": "slot.a.1"}, (12345,))


if __name__ == "__main__":
    unittest.main()
