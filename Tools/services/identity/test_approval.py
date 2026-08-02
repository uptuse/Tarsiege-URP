"""Connection approval, the two reason vocabularies, and the `IDENTITY_BOUNDARY.md` lock."""

from __future__ import annotations

import json
import re
import unittest
from pathlib import Path

from identity import approval as approval_module
from identity import authority as authority_module
from identity import slots as slots_module
from identity import tokens as tokens_module
from identity.adapters import UnsafeLocalTagAdapter
from identity.approval import (
    MAX_APPROVAL_PAYLOAD_BYTES,
    ApprovalPolicy,
    evaluate_approval,
    parse_approval_payload,
)
from identity.authority import GLOBAL_SCOPE, ROLE_SERVICE_AUTHORITY, BanStore, Principal, RevocationList
from identity.clock import ManualClock
from identity.reason_codes import (
    AUDIT_REASONS,
    CLIENT_REASON_BY_AUDIT,
    CLIENT_REASONS,
    SERVICE_ONLY_REASONS,
)
from identity.slots import MatchSlotTable
from identity.test_identity import claims_of
from identity.tokens import FakeLocalIssuer, TokenValidator


T0 = 1_700_000_000_000
AUDIENCE = "tarsiege-match"
SERVER_ID = "tarsiege-eu-01"
CONTENT_HASH = "0123456789abcdef" * 4
OTHER_HASH = "fedcba9876543210" * 4
SUBJECT = "fake-local:9f2c8ab41e77"

DOC_PATH = Path(__file__).resolve().parents[3] / "docs" / "IDENTITY_BOUNDARY.md"
BOUNDS_ROW = re.compile(r"^\|\s*`([A-Z][A-Z0-9_]*)`\s*\|\s*(\d+)\s*\|", re.MULTILINE)
BACKTICKED_NAME = re.compile(r"`([A-Z][A-Z0-9]*_[A-Z0-9_]*)`")

# The four modules that make up the contract. `service.py` is the local daemon and is
# deliberately outside the documented-bounds lock.
CONTRACT_MODULES = (tokens_module, slots_module, approval_module, authority_module)


_UNSET = object()


class Fixture:
    """One server's approval world: issuer, validator, slot table, bans, revocations."""

    def __init__(self, capacity: int = 4):
        self.clock = ManualClock(T0)
        adapter = UnsafeLocalTagAdapter()
        self.issuer = FakeLocalIssuer(self.clock, adapter)
        self.validator = TokenValidator({self.issuer.issuer_id: adapter}, AUDIENCE, self.clock)
        self.slots = MatchSlotTable("match.0001", capacity, self.clock)
        self.bans = BanStore(self.clock)
        self.bans.register_principal(Principal("hq", ROLE_SERVICE_AUTHORITY))
        self.revocations = RevocationList(self.clock)
        self.policy = ApprovalPolicy(
            server_id=SERVER_ID,
            audience=AUDIENCE,
            protocol_version=1,
            content_hash=CONTENT_HASH,
            max_revocation_staleness_ms=None,
        )

    def token(self, subject: str = SUBJECT, **kwargs) -> str:
        return self.issuer.issue(subject, AUDIENCE, **kwargs)

    def request(self, **overrides) -> dict:
        payload = {
            "schema": 1,
            "protocol_version": 1,
            "content_hash": CONTENT_HASH,
            "token": self.token(),
        }
        payload.update(overrides)
        return payload

    def evaluate(self, payload=_UNSET, **overrides):
        # A sentinel, not `None`: `None` is itself a payload the parser must reject, and a
        # default of `None` would quietly turn that test case into the happy path.
        return evaluate_approval(
            self.request(**overrides) if payload is _UNSET else payload,
            self.policy,
            self.validator,
            self.slots,
            self.bans,
            self.revocations.snapshot(),
            self.clock,
        )


class HappyPathTests(unittest.TestCase):
    def test_a_good_client_is_approved_and_given_a_slot(self):
        fixture = Fixture()

        decision = fixture.evaluate()

        self.assertTrue(decision.approved)
        self.assertEqual(decision.slot.index, 0)
        self.assertEqual(decision.ticket.slot, "slot.match.0001.0")

    def test_a_bytes_payload_is_the_supported_shape(self):
        # This is the Unity seam: NGO hands connection approval a byte[].
        fixture = Fixture()

        decision = fixture.evaluate(json.dumps(fixture.request()).encode("utf-8"))

        self.assertTrue(decision.approved)

    def test_the_client_payload_never_names_the_account_or_the_audit_reason(self):
        fixture = Fixture()

        payload = fixture.evaluate().to_client_payload()

        self.assertNotIn(SUBJECT, json.dumps(payload))
        self.assertEqual(set(payload), {"schema", "approved", "slot"})

    def test_the_audit_record_does_name_the_account_because_moderation_needs_it(self):
        fixture = Fixture()

        record = fixture.evaluate().to_audit_record()

        self.assertEqual(record["subject"], SUBJECT)

    def test_a_reconnecting_account_is_approved_back_into_its_own_slot(self):
        fixture = Fixture()
        first = fixture.evaluate()
        fixture.slots.release(first.slot)

        second = fixture.evaluate()

        self.assertEqual(second.slot, first.slot)


class CompatibilityTests(unittest.TestCase):
    def test_a_protocol_mismatch_is_precise_because_it_reveals_nothing(self):
        fixture = Fixture()

        decision = fixture.evaluate(protocol_version=2)

        self.assertEqual(decision.audit_reason, "COMPAT_PROTOCOL_MISMATCH")
        self.assertEqual(decision.client_reason, "REJECT_PROTOCOL_MISMATCH")

    def test_a_content_hash_mismatch_is_its_own_actionable_rejection(self):
        # §C8: a mismatch becomes an explicit rejection "instead of mysterious correction
        # spam". The client computed this hash itself, so precision costs nothing.
        fixture = Fixture()

        decision = fixture.evaluate(content_hash=OTHER_HASH)

        self.assertEqual(decision.audit_reason, "COMPAT_CONTENT_HASH_MISMATCH")
        self.assertEqual(decision.client_reason, "REJECT_CONTENT_MISMATCH")

    def test_compatibility_is_decided_before_identity(self):
        # A client on the wrong build never causes a signature verification, and gets the
        # actionable reason rather than a generic one.
        fixture = Fixture()

        decision = fixture.evaluate(protocol_version=2, token="tv1.garbage.garbage")

        self.assertEqual(decision.audit_reason, "COMPAT_PROTOCOL_MISMATCH")

    def test_malformed_requests_are_rejected_with_a_registered_code(self):
        fixture = Fixture()
        cases = [
            (None, "COMPAT_REQUEST_MALFORMED"),
            ([], "COMPAT_REQUEST_MALFORMED"),
            (b"not json", "COMPAT_REQUEST_MALFORMED"),
            (b"x" * (MAX_APPROVAL_PAYLOAD_BYTES + 1), "COMPAT_REQUEST_MALFORMED"),
            ({"schema": 2, "protocol_version": 1, "content_hash": CONTENT_HASH, "token": "t"},
             "COMPAT_SCHEMA_UNSUPPORTED"),
            ({"schema": 1, "protocol_version": 1, "content_hash": CONTENT_HASH}, "COMPAT_REQUEST_MALFORMED"),
            ({"schema": 1, "protocol_version": 1, "content_hash": CONTENT_HASH, "token": "t",
              "nickname": "x"}, "COMPAT_REQUEST_MALFORMED"),
            ({"schema": 1, "protocol_version": 1, "content_hash": "nope", "token": "t"},
             "COMPAT_REQUEST_MALFORMED"),
            ({"schema": 1, "protocol_version": True, "content_hash": CONTENT_HASH, "token": "t"},
             "COMPAT_REQUEST_MALFORMED"),
            ({"schema": 1, "protocol_version": 0, "content_hash": CONTENT_HASH, "token": "t"},
             "COMPAT_REQUEST_MALFORMED"),
        ]
        for payload, expected in cases:
            with self.subTest(payload=payload):
                self.assertEqual(fixture.evaluate(payload).audit_reason, expected)

    def test_an_uppercase_content_hash_does_not_parse(self):
        # ContentHash256.ToString() is lowercase; two spellings of one hash comparing
        # unequal would read as a compatibility bug.
        with self.assertRaises(Exception):
            parse_approval_payload(
                {"schema": 1, "protocol_version": 1, "content_hash": CONTENT_HASH.upper(), "token": "t"}
            )

    def test_a_policy_with_a_malformed_content_hash_is_a_configuration_error(self):
        for bad in ("nope", CONTENT_HASH.upper(), "0" * 63):
            with self.subTest(content_hash=bad):
                with self.assertRaises(ValueError):
                    ApprovalPolicy(SERVER_ID, AUDIENCE, 1, bad)

    def test_policy_scalar_types_and_revocation_bound_are_checked(self):
        for overrides in (
            {"protocol_version": True},
            {"max_revocation_staleness_ms": -1},
            {"max_revocation_staleness_ms": True},
            {"required_scope": ""},
        ):
            values = {
                "server_id": SERVER_ID, "audience": AUDIENCE,
                "protocol_version": 1, "content_hash": CONTENT_HASH,
            }
            values.update(overrides)
            with self.subTest(overrides=overrides), self.assertRaises(ValueError):
                ApprovalPolicy(**values)


class IdentityRejectionTests(unittest.TestCase):
    def test_a_forged_or_broken_token_is_rejected(self):
        fixture = Fixture()
        token = fixture.token()
        head, segment, tag = token.split(".")

        decision = fixture.evaluate(token=f"{head}.{segment}.{'0' * len(tag)}")

        self.assertEqual(decision.audit_reason, "IDENTITY_TOKEN_TAG_INVALID")
        self.assertEqual(decision.client_reason, "REJECT_UNAUTHORIZED")

    def test_an_expired_token_is_the_one_identity_failure_a_client_can_fix(self):
        fixture = Fixture()
        token = fixture.token(lifetime_ms=60_000)
        fixture.clock.advance(120_000)

        decision = fixture.evaluate(token=token)

        self.assertEqual(decision.audit_reason, "IDENTITY_TOKEN_EXPIRED")
        self.assertEqual(decision.client_reason, "REJECT_REAUTHENTICATE")

    def test_a_revoked_token_is_rejected(self):
        fixture = Fixture()
        token = fixture.token()
        fixture.revocations.revoke(claims_of(token)["jti"], T0 + 3_600_000)

        decision = fixture.evaluate(token=token)

        self.assertEqual(decision.audit_reason, "IDENTITY_TOKEN_REVOKED")

    def test_a_banned_account_is_rejected_after_its_token_verifies(self):
        # The ban check needs a *verified* subject. Checking earlier would answer "is this
        # account banned" for any account anyone cares to name.
        fixture = Fixture()
        fixture.bans.issue("hq", SUBJECT, GLOBAL_SCOPE, note="aimbot")

        decision = fixture.evaluate()

        self.assertEqual(decision.audit_reason, "IDENTITY_ACCOUNT_BANNED")
        self.assertEqual(decision.client_reason, "REJECT_UNAUTHORIZED")

    def test_a_ban_on_another_server_does_not_block_this_one(self):
        fixture = Fixture()
        fixture.bans.issue("hq", SUBJECT, authority_module.server_scope("tarsiege-us-01"))

        self.assertTrue(fixture.evaluate().approved)

    def test_a_stale_revocation_snapshot_blames_the_server_not_the_player(self):
        fixture = Fixture()
        fixture.policy = ApprovalPolicy(
            SERVER_ID, AUDIENCE, 1, CONTENT_HASH, max_revocation_staleness_ms=60_000
        )
        snapshot = fixture.revocations.snapshot()
        fixture.clock.advance(60_001)

        decision = evaluate_approval(
            fixture.request(), fixture.policy, fixture.validator, fixture.slots,
            fixture.bans, snapshot, fixture.clock,
        )

        self.assertEqual(decision.audit_reason, "IDENTITY_REVOCATION_STALE")
        self.assertEqual(decision.client_reason, "REJECT_UNAVAILABLE")

    def test_a_full_match_is_a_distinct_and_honest_rejection(self):
        fixture = Fixture(capacity=1)
        fixture.evaluate(token=fixture.token("fake-local:aaaaaaaaaaaa"))

        decision = fixture.evaluate(token=fixture.token("fake-local:bbbbbbbbbbbb"))

        self.assertEqual(decision.audit_reason, "IDENTITY_SLOTS_EXHAUSTED")
        self.assertEqual(decision.client_reason, "REJECT_SERVER_FULL")


class NoOracleTests(unittest.TestCase):
    def test_every_identity_failure_looks_identical_to_the_client(self):
        # Banned, revoked, forged and wrong-audience are four different pieces of
        # intelligence. Handing them to whoever asks turns approval into a probe that
        # answers "is this account banned" or "is this stolen token still live".
        payloads = []
        audit = []

        forged = Fixture()
        token = forged.token()
        head, segment, tag = token.split(".")
        payloads.append(forged.evaluate(token=f"{head}.{segment}.{'0' * len(tag)}"))

        revoked = Fixture()
        revoked_token = revoked.token()
        revoked.revocations.revoke(claims_of(revoked_token)["jti"], T0 + 3_600_000)
        payloads.append(revoked.evaluate(token=revoked_token))

        banned = Fixture()
        banned.bans.issue("hq", SUBJECT, GLOBAL_SCOPE)
        payloads.append(banned.evaluate())

        wrong_audience = Fixture()
        payloads.append(
            wrong_audience.evaluate(token=wrong_audience.issuer.issue(SUBJECT, "other-service"))
        )

        missing_scope = Fixture()
        payloads.append(
            missing_scope.evaluate(token=missing_scope.token(scopes=("spectate",)))
        )

        rendered = {json.dumps(d.to_client_payload(), sort_keys=True) for d in payloads}
        audit = {d.audit_reason for d in payloads}

        self.assertEqual(len(rendered), 1, f"client can distinguish these: {rendered}")
        self.assertEqual(len(audit), 5, "the server still records exactly which one it was")

    def test_a_rejected_join_never_consumes_a_slot(self):
        # A rejection after admission leaks a slot per rejected join, and at 64 players
        # that is a server that fills up with nobody on it.
        fixture = Fixture(capacity=2)
        fixture.bans.issue("hq", SUBJECT, GLOBAL_SCOPE)

        for _ in range(20):
            fixture.evaluate()
        for _ in range(20):
            fixture.evaluate(protocol_version=99)
            fixture.evaluate(token="tv1.nope.nope")

        self.assertEqual(len(fixture.slots), 0)


class ReasonVocabularyTests(unittest.TestCase):
    def test_every_audit_reason_is_either_client_mapped_or_service_only_and_never_both(self):
        mapped = set(CLIENT_REASON_BY_AUDIT)
        service_only = set(SERVICE_ONLY_REASONS)

        self.assertEqual(mapped | service_only, set(AUDIT_REASONS))
        self.assertEqual(mapped & service_only, set())

    def test_every_mapped_client_reason_exists(self):
        for audit, client in CLIENT_REASON_BY_AUDIT.items():
            with self.subTest(audit=audit):
                self.assertIn(client, CLIENT_REASONS)

    def test_every_client_reason_is_actually_reachable(self):
        # A vocabulary entry nothing can produce is a promise to a client that never
        # arrives, and it rots without anyone noticing.
        self.assertEqual(set(CLIENT_REASON_BY_AUDIT.values()), set(CLIENT_REASONS))

    def test_the_identity_family_collapses_to_a_single_client_reason(self):
        identity_family = [
            "IDENTITY_TOKEN_TAG_INVALID", "IDENTITY_TOKEN_REVOKED", "IDENTITY_ACCOUNT_BANNED",
            "IDENTITY_TOKEN_AUDIENCE_MISMATCH", "IDENTITY_TOKEN_ISSUER_UNKNOWN",
            "IDENTITY_TOKEN_SCOPE_MISSING", "IDENTITY_TOKEN_MALFORMED",
        ]

        self.assertEqual({CLIENT_REASON_BY_AUDIT[r] for r in identity_family}, {"REJECT_UNAUTHORIZED"})


class CrossModuleBoundTests(unittest.TestCase):
    def test_token_id_and_subject_bounds_agree_across_the_modules_that_use_them(self):
        # If these drifted, a token id valid at issue would be rejected at revoke, and a
        # subject valid in a token would be unbannable.
        self.assertEqual(tokens_module.MAX_TOKEN_ID_LEN, authority_module.MAX_TOKEN_ID_LEN)
        self.assertEqual(tokens_module.MAX_SUBJECT_LEN, authority_module.MAX_SUBJECT_LEN)


class DocumentContractTests(unittest.TestCase):
    """`docs/IDENTITY_BOUNDARY.md` is checked against the code, not trusted."""

    @classmethod
    def setUpClass(cls):
        cls.text = DOC_PATH.read_text(encoding="utf-8")
        cls.rows = {name: int(value) for name, value in BOUNDS_ROW.findall(cls.text)}
        cls.constants: dict[str, int] = {}
        for module in CONTRACT_MODULES:
            for name, value in vars(module).items():
                if name.isupper() and isinstance(value, int) and not isinstance(value, bool):
                    cls.constants[name] = value

    def test_every_bound_in_the_contract_modules_is_documented_with_its_real_value(self):
        for name, value in self.constants.items():
            with self.subTest(constant=name):
                self.assertIn(name, self.rows, f"{name} is not in the doc's bounds table")
                self.assertEqual(self.rows[name], value)

    def test_every_documented_bound_exists_in_the_code(self):
        for name in self.rows:
            self.assertIn(name, self.constants, f"{name} is documented but not defined")

    def test_every_audit_and_client_reason_is_documented(self):
        for reason in list(AUDIT_REASONS) + list(CLIENT_REASONS):
            with self.subTest(reason=reason):
                self.assertIn(f"`{reason}`", self.text, f"{reason} is not documented")

    def test_the_doc_names_nothing_that_does_not_exist(self):
        known = set(AUDIT_REASONS) | set(CLIENT_REASONS) | set(self.constants) | {
            # Names defined elsewhere in the tree, each deliberately listed.
            "PRODUCTION_READY", "PRODUCTION_READY_ADAPTERS", "GLOBAL_SCOPE", "SCOPE_PLAY",
            "TOKEN_PREFIX", "FORBIDDEN_KEYS", "FORBIDDEN_KEY_SUBSTRINGS", "ROLE_SERVICE_AUTHORITY",
            "ROLE_SERVER_OPERATOR", "ROLE_READ_ONLY", "TARSIEGE_SERVICE_SOCKET_TESTS",
            "CLIENT_REASON_BY_AUDIT", "SERVICE_ONLY_REASONS", "AUDIT_REASONS", "CLIENT_REASONS",
        }
        for name in set(BACKTICKED_NAME.findall(self.text)):
            self.assertIn(name, known, f"doc names `{name}`, which nothing defines")


if __name__ == "__main__":
    unittest.main()
