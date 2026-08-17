"""Surviving a restart, which is what makes a ban a ban.

The interesting tests here are the ones about *reload*, not about writing: an old journal
full of expired temporary bans must still load, ban ids must not be reused, and a journal
someone edited must be refused rather than believed.
"""

from __future__ import annotations

import json
import os
import tempfile
import unittest
from pathlib import Path

from identity.authority import GLOBAL_SCOPE, ROLE_SERVER_OPERATOR, ROLE_SERVICE_AUTHORITY, Principal
from identity.clock import ManualClock
from identity.persistence import Journal, JournalError, load_stores
from identity.reason_codes import IdentityError


T0 = 1_700_000_000_000
SUBJECT = "steam:76561197960287930"
AUTHORITY = "moderation-service"


class JournalTestCase(unittest.TestCase):
    def setUp(self):
        self._temp = tempfile.TemporaryDirectory()
        self.addCleanup(self._temp.cleanup)
        self.path = Path(self._temp.name) / "identity.jsonl"

    def stores(self, clock: ManualClock | None = None):
        """Open a fresh pair of stores over the same journal — i.e. restart the service."""
        journal = Journal(self.path)
        revocations, bans = load_stores(journal, clock or ManualClock(T0))
        self.addCleanup(journal.close)
        return revocations, bans

    def with_authority(self, clock: ManualClock | None = None):
        revocations, bans = self.stores(clock)
        bans.register_principal(Principal(principal_id=AUTHORITY, role=ROLE_SERVICE_AUTHORITY))
        return revocations, bans


class RestartTests(JournalTestCase):
    def test_a_revocation_survives_a_restart(self):
        # Without this, the credential you revoked comes back at the next deploy.
        revocations, _ = self.stores()
        revocations.revoke("jti.stolen", T0 + 3_600_000)

        restarted, _ = self.stores()

        self.assertTrue(restarted.snapshot().contains("jti.stolen"))
        self.assertEqual(restarted.epoch, 1)

    def test_a_ban_survives_a_restart(self):
        # "A restart forgets every ban" makes a ban a temporary inconvenience whose duration
        # is set by the deploy schedule — and the banned account notices before the operators.
        _, bans = self.with_authority()
        record = bans.issue(AUTHORITY, SUBJECT, GLOBAL_SCOPE, note="cheating")

        _, restarted = self.stores()

        self.assertEqual(
            [b.ban_id for b in restarted.active_bans(SUBJECT, [GLOBAL_SCOPE])], [record.ban_id]
        )
        self.assertEqual(restarted.get(record.ban_id).note, "cheating")

    def test_a_lift_survives_a_restart_and_the_ban_record_is_still_there(self):
        # Append-only is the property being persisted, not just the current state: "who
        # banned this account, and who let them back in" must stay answerable after a restart.
        _, bans = self.with_authority()
        record = bans.issue(AUTHORITY, SUBJECT, GLOBAL_SCOPE)
        bans.lift(AUTHORITY, record.ban_id, note="appeal upheld")

        _, restarted = self.stores()

        self.assertEqual(restarted.active_bans(SUBJECT, [GLOBAL_SCOPE]), ())
        self.assertIsNotNone(restarted.get(record.ban_id))
        self.assertEqual(restarted.lift_of(record.ban_id).note, "appeal upheld")

    def test_a_scope_owning_operator_and_its_bans_both_survive(self):
        revocations, bans = self.stores()
        bans.register_principal(Principal(
            principal_id="op.eu", role=ROLE_SERVER_OPERATOR,
            owned_scopes=frozenset({"server:tarsiege-eu-01"}),
        ))
        bans.issue("op.eu", SUBJECT, "server:tarsiege-eu-01")

        _, restarted = self.stores()

        self.assertEqual(len(restarted.active_bans(SUBJECT, ["server:tarsiege-eu-01"])), 1)
        self.assertEqual(restarted.active_bans(SUBJECT, [GLOBAL_SCOPE]), ())


class ReplayEdgeCaseTests(JournalTestCase):
    def test_an_expired_temporary_ban_does_not_stop_the_service_starting(self):
        # `issue()` refuses a ban whose expiry has already passed, which is right for a live
        # request and fatal on replay: an old journal is full of expired temporary bans, and
        # re-running that check would refuse to start rather than restore them.
        _, bans = self.with_authority()
        bans.issue(AUTHORITY, SUBJECT, GLOBAL_SCOPE, expires_at_ms=T0 + 60_000, note="24h")

        later = ManualClock(T0 + 86_400_000)
        _, restarted = self.stores(later)

        self.assertEqual(restarted.active_bans(SUBJECT, [GLOBAL_SCOPE], now_ms=later.now_ms()), ())
        self.assertEqual(len(restarted.audit_log()), 1, "the record must still be in the ledger")

    def test_ban_ids_are_not_reused_after_a_restart(self):
        # The counter restarts at zero; without restoring it, the next live ban takes an id
        # that already names a different one, and a lift aimed at the new ban hits the old.
        _, bans = self.with_authority()
        first = bans.issue(AUTHORITY, SUBJECT, GLOBAL_SCOPE)

        _, restarted = self.stores()
        restarted.register_principal(Principal(principal_id=AUTHORITY, role=ROLE_SERVICE_AUTHORITY))
        second = restarted.issue(AUTHORITY, "steam:76561197960287999", GLOBAL_SCOPE)

        self.assertNotEqual(first.ban_id, second.ban_id)
        self.assertIsNotNone(restarted.get(first.ban_id))

    def test_a_revocation_keeps_the_later_garbage_date_across_a_restart(self):
        revocations, _ = self.stores()
        revocations.revoke("jti.a", T0 + 10_000)
        revocations.revoke("jti.a", T0 + 90_000)

        restarted, _ = self.stores()

        self.assertEqual(restarted.delta(0)[-1].not_after_ms, T0 + 90_000)

    def test_replaying_does_not_re_append_what_it_just_read(self):
        # A journal that grew on every restart would double in size per deploy.
        revocations, _ = self.stores()
        revocations.revoke("jti.a", T0 + 10_000)
        lines_before = self.path.read_text().count("\n")

        self.stores()

        self.assertEqual(self.path.read_text().count("\n"), lines_before)


class TamperingTests(JournalTestCase):
    def test_a_corrupt_line_refuses_the_load_rather_than_being_skipped(self):
        # Skipping is the tempting choice: the line most likely to be corrupt is the last one
        # written, and starting with *some* of the bans gives nobody a signal that any are
        # missing.
        _, bans = self.with_authority()
        bans.issue(AUTHORITY, SUBJECT, GLOBAL_SCOPE)
        with self.path.open("a", encoding="utf-8") as handle:
            handle.write('{"schema": 1, "kind": "ban.iss\n')

        with self.assertRaises(JournalError) as caught:
            self.stores()
        self.assertIn("Refusing to start", str(caught.exception))

    def test_a_ban_inserted_by_an_unregistered_principal_is_refused_at_load(self):
        # Replay re-runs authorization rather than trusting the file.
        _, bans = self.with_authority()
        bans.issue(AUTHORITY, SUBJECT, GLOBAL_SCOPE)
        self._append({
            "kind": "ban.issue", "ban_id": "ban.99", "subject": "steam:76561197960287999",
            "scope": GLOBAL_SCOPE, "issued_by": "nobody-registered", "issued_at_ms": T0,
            "expires_at_ms": None, "note": "inserted by hand",
        })

        with self.assertRaises(JournalError) as caught:
            self.stores()
        self.assertIn("refused by the store's own rules", str(caught.exception))

    def test_an_operator_cannot_be_forged_into_lifting_a_global_ban(self):
        _, bans = self.stores()
        bans.register_principal(Principal(principal_id=AUTHORITY, role=ROLE_SERVICE_AUTHORITY))
        bans.register_principal(Principal(
            principal_id="op.eu", role=ROLE_SERVER_OPERATOR,
            owned_scopes=frozenset({"server:tarsiege-eu-01"}),
        ))
        record = bans.issue(AUTHORITY, SUBJECT, GLOBAL_SCOPE)
        self._append({
            "kind": "ban.lift", "ban_id": record.ban_id, "lifted_by": "op.eu",
            "lifted_at_ms": T0 + 1, "note": "quietly unbanning a friend",
        })

        with self.assertRaises(JournalError):
            self.stores()

    def test_a_lift_of_a_ban_that_was_never_issued_is_refused(self):
        self.with_authority()
        self._append({
            "kind": "ban.lift", "ban_id": "ban.404", "lifted_by": AUTHORITY,
            "lifted_at_ms": T0, "note": "",
        })

        with self.assertRaises(JournalError) as caught:
            self.stores()
        self.assertIn("never issued", str(caught.exception))

    def test_an_unknown_record_kind_is_refused(self):
        self.with_authority()
        self._append({"kind": "ban.unban_everyone"})

        with self.assertRaises(JournalError):
            self.stores()

    def test_a_record_from_a_future_schema_is_refused(self):
        self.with_authority()
        with self.path.open("a", encoding="utf-8") as handle:
            handle.write(json.dumps({"schema": 99, "kind": "revoke", "token_id": "jti.x"}) + "\n")

        with self.assertRaises(JournalError):
            self.stores()

    def _append(self, record: dict) -> None:
        with self.path.open("a", encoding="utf-8") as handle:
            handle.write(json.dumps({"schema": 1, **record}) + "\n")


class JournalFileTests(JournalTestCase):
    def test_the_journal_is_written_private(self):
        # It maps credentials to accounts over time — the one file here that does.
        revocations, _ = self.stores()
        revocations.revoke("jti.a", T0 + 1_000)

        self.assertEqual(os.stat(self.path).st_mode & 0o777, 0o600)

    def test_a_loosened_journal_is_tightened_again_on_open(self):
        revocations, _ = self.stores()
        revocations.revoke("jti.a", T0 + 1_000)
        os.chmod(self.path, 0o644)

        self.stores()

        self.assertEqual(os.stat(self.path).st_mode & 0o777, 0o600)

    def test_an_oversized_record_is_refused_rather_than_written(self):
        journal = Journal(self.path).open()
        self.addCleanup(journal.close)

        with self.assertRaises(JournalError):
            journal.append("revoke", {"token_id": "x" * 9000, "not_after_ms": T0})

    def test_an_absent_journal_loads_as_an_empty_pair_of_stores(self):
        revocations, bans = self.stores()

        self.assertEqual(len(revocations), 0)
        self.assertEqual(bans.audit_log(), ())


class DurabilityOrderTests(JournalTestCase):
    def test_a_rejected_ban_is_not_journaled(self):
        # The store's own rules run first; only what succeeded is written down.
        _, bans = self.with_authority()
        with self.assertRaises(IdentityError):
            bans.issue(AUTHORITY, SUBJECT, GLOBAL_SCOPE, expires_at_ms=T0 - 1)

        self.assertEqual(self.path.read_text().count("ban.issue"), 0)


if __name__ == "__main__":
    unittest.main()
