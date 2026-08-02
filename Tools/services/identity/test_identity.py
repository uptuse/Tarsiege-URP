"""Tokens, adapters, revocation, bans, and the service dispatcher.

No sockets, no wall clock, no network. Run from the repository root:

    python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'
"""

from __future__ import annotations

import base64
import hashlib
import json
import unittest

from identity import service as service_module
from identity.adapters import (
    ALL_PROVIDER_ADAPTERS,
    ALL_SIGNATURE_ADAPTERS,
    PRODUCTION_READY,
    PRODUCTION_READY_ADAPTERS,
    AdapterNotImplementedError,
    Ed25519SignatureAdapter,
    EpicOnlineServicesProviderAdapter,
    FakeLocalProviderAdapter,
    SteamworksProviderAdapter,
    UnityGamingServicesProviderAdapter,
    UnsafeAdapterError,
    UnsafeLocalTagAdapter,
    require_production,
)
from identity.authority import (
    GLOBAL_SCOPE,
    ROLE_READ_ONLY,
    ROLE_SERVER_OPERATOR,
    ROLE_SERVICE_AUTHORITY,
    BanStore,
    Principal,
    RevocationList,
    RevocationSnapshot,
    server_scope,
)
from identity.clock import ManualClock
from identity.reason_codes import AUDIT_REASONS, IdentityError
from identity.service import FakeAuthority, canonical_json, handle_request, serve
from identity.tokens import (
    MAX_CLOCK_SKEW_MS,
    MAX_TOKEN_BYTES,
    MAX_TOKEN_LIFETIME_MS,
    TOKEN_PREFIX,
    FakeLocalIssuer,
    TokenClaims,
    TokenValidator,
    decode_token,
)


AUDIENCE = "tarsiege-match"
T0 = 1_700_000_000_000


def build(clock: ManualClock | None = None) -> tuple[FakeLocalIssuer, TokenValidator, ManualClock]:
    the_clock = clock or ManualClock(T0)
    adapter = UnsafeLocalTagAdapter()
    issuer = FakeLocalIssuer(the_clock, adapter)
    validator = TokenValidator({issuer.issuer_id: adapter}, AUDIENCE, the_clock)
    return issuer, validator, the_clock


def claims_of(token: str) -> dict:
    return json.loads(base64.urlsafe_b64decode(token.split(".")[1] + "=="))


def retag(claims: dict, tag: str | None = None) -> str:
    """Re-encode a claim mapping canonically. An attacker's tool, used as one."""
    raw = json.dumps(claims, sort_keys=True, separators=(",", ":"), ensure_ascii=True).encode()
    segment = base64.urlsafe_b64encode(raw).rstrip(b"=").decode()
    return f"{TOKEN_PREFIX}.{segment}.{tag or hashlib.sha256(raw).hexdigest()[:32]}"


class AdapterLabellingTests(unittest.TestCase):
    """The labels are the safety feature, so they are asserted rather than trusted."""

    def test_no_adapter_anywhere_claims_to_be_production_ready(self):
        self.assertFalse(PRODUCTION_READY)
        self.assertEqual(PRODUCTION_READY_ADAPTERS, frozenset())
        for adapter_type in ALL_SIGNATURE_ADAPTERS + ALL_PROVIDER_ADAPTERS:
            with self.subTest(adapter=adapter_type.__name__):
                self.assertFalse(adapter_type.production_ready)

    def test_requiring_production_refuses_every_adapter_that_exists(self):
        for adapter_type in (UnsafeLocalTagAdapter, Ed25519SignatureAdapter, FakeLocalProviderAdapter):
            with self.subTest(adapter=adapter_type.__name__):
                with self.assertRaises(UnsafeAdapterError):
                    require_production(adapter_type())

    def test_the_local_tag_is_forgeable_by_anyone_and_this_test_proves_it(self):
        # Stated out loud rather than left implicit. The tag is a keyless SHA-256, so an
        # attacker holding nothing but the format mints a token for any subject they like
        # and the validator accepts it. If a future change makes this test fail, something
        # real happened and the "unsafe" labels need revisiting.
        _, validator, _ = build()
        forged = retag(
            {"iss": "fake-local", "sub": "somebody-elses-account", "aud": AUDIENCE,
             "jti": "jti.forged", "iat": T0, "nbf": T0, "exp": T0 + 60_000,
             "provider": "fake-local", "scopes": ["play"]}
        )

        validated = validator.validate(forged)

        self.assertEqual(validated.subject, "somebody-elses-account")

    def test_the_unimplemented_signature_adapter_raises_on_both_operations(self):
        adapter = Ed25519SignatureAdapter()
        for call in (lambda: adapter.sign(b"x"), lambda: adapter.verify(b"x", "y")):
            with self.assertRaises(AdapterNotImplementedError):
                call()

    def test_every_provider_adapter_names_its_blocker(self):
        for adapter_type in (
            SteamworksProviderAdapter,
            EpicOnlineServicesProviderAdapter,
            UnityGamingServicesProviderAdapter,
        ):
            with self.subTest(provider=adapter_type.provider):
                with self.assertRaises(AdapterNotImplementedError) as caught:
                    adapter_type().resolve("credential")
                self.assertIn("Blocker:", str(caught.exception))
                self.assertIn("IDENTITY_BOUNDARY.md", str(caught.exception))

    def test_the_fake_provider_is_stable_and_rejects_nothing_shaped_input(self):
        adapter = FakeLocalProviderAdapter()

        self.assertEqual(adapter.resolve("ada"), adapter.resolve(" ada "))
        self.assertNotEqual(adapter.resolve("ada"), adapter.resolve("grace"))
        for bad in ("", "   ", 7, None):
            with self.subTest(credential=bad):
                with self.assertRaises(ValueError):
                    adapter.resolve(bad)


class TokenFormatTests(unittest.TestCase):
    def test_issue_and_validate_round_trip(self):
        issuer, validator, _ = build()

        validated = validator.validate(issuer.issue("fake-local:abc123", AUDIENCE))

        self.assertEqual(validated.subject, "fake-local:abc123")
        self.assertEqual(validated.issuer, "fake-local")
        self.assertEqual(validated.scopes, frozenset({"play"}))

    def test_the_token_never_names_its_own_algorithm(self):
        # JWT's `alg` header is chosen by the sender, which is how `alg: none` happened.
        # Here the validator picks the adapter from its own table and the token has no say.
        issuer, _, _ = build()

        self.assertNotIn("alg", claims_of(issuer.issue("sub.a", AUDIENCE)))

    def test_structural_garbage_is_rejected_with_a_registered_code(self):
        _, validator, _ = build()
        cases = {
            "": "IDENTITY_TOKEN_MISSING",
            "not-a-token": "IDENTITY_TOKEN_MALFORMED",
            "tv1.abc": "IDENTITY_TOKEN_MALFORMED",
            "tv1.abc.def.ghi": "IDENTITY_TOKEN_MALFORMED",
            "xx1.abc.def": "IDENTITY_TOKEN_MALFORMED",
            "tv9.abc.def": "IDENTITY_TOKEN_SCHEMA_UNSUPPORTED",
            "tv1.!!!!.def": "IDENTITY_TOKEN_MALFORMED",
            "tv1.YWJj.": "IDENTITY_TOKEN_MALFORMED",
        }
        for token, expected in cases.items():
            with self.subTest(token=token):
                with self.assertRaises(IdentityError) as caught:
                    validator.validate(token)
                self.assertEqual(caught.exception.reason_code, expected)

    def test_a_non_string_token_is_rejected(self):
        _, validator, _ = build()
        for bad in (None, 7, [], {}, b"tv1.a.b"):
            with self.subTest(token=bad):
                with self.assertRaises(IdentityError):
                    validator.validate(bad)

    def test_an_oversized_token_is_rejected_before_anything_is_parsed(self):
        _, validator, _ = build()

        with self.assertRaises(IdentityError) as caught:
            validator.validate("tv1." + "a" * MAX_TOKEN_BYTES + ".tag")

        self.assertEqual(caught.exception.reason_code, "IDENTITY_TOKEN_TOO_LARGE")

    def test_a_non_canonically_encoded_claims_segment_is_rejected(self):
        # One object, one legal encoding. Two spellings of the same claims is the gap
        # between "verify the bytes" and "parse the object", and the gap is the bug.
        mapping = {
            "sub": "sub.a", "iss": "fake-local", "aud": AUDIENCE, "jti": "jti.1",
            "iat": T0, "nbf": T0, "exp": T0 + 60_000, "provider": "fake-local",
            "scopes": ["play"],
        }
        spacious = json.dumps(mapping).encode()  # default separators, insertion order
        segment = base64.urlsafe_b64encode(spacious).rstrip(b"=").decode()
        token = f"tv1.{segment}.{hashlib.sha256(spacious).hexdigest()[:32]}"

        with self.assertRaises(IdentityError) as caught:
            decode_token(token)

        self.assertEqual(caught.exception.reason_code, "IDENTITY_TOKEN_MALFORMED")

    def test_unknown_and_missing_claims_are_rejected(self):
        base = {
            "iss": "fake-local", "sub": "sub.a", "aud": AUDIENCE, "jti": "jti.1",
            "iat": T0, "nbf": T0, "exp": T0 + 60_000, "provider": "fake-local", "scopes": ["play"],
        }

        with self.assertRaises(IdentityError) as extra:
            decode_token(retag({**base, "role": "admin"}))
        with self.assertRaises(IdentityError) as absent:
            decode_token(retag({k: v for k, v in base.items() if k != "exp"}))

        self.assertEqual(extra.exception.reason_code, "IDENTITY_TOKEN_CLAIM_UNKNOWN")
        self.assertEqual(absent.exception.reason_code, "IDENTITY_TOKEN_CLAIM_MISSING")

    def test_claim_bounds_are_enforced(self):
        base = {
            "iss": "fake-local", "sub": "sub.a", "aud": AUDIENCE, "jti": "jti.1",
            "iat": T0, "nbf": T0, "exp": T0 + 60_000, "provider": "fake-local", "scopes": ["play"],
        }
        for override in (
            {"sub": "x" * 200},
            {"sub": "has spaces"},
            {"sub": ""},
            {"exp": "later"},
            {"exp": True},
            {"exp": -1},
            {"scopes": ["play", "play"]},
            {"scopes": ["play", "admin"]},          # unsorted
            {"scopes": ["PLAY"]},                   # wrong charset
            {"scopes": ["a", "b", "c", "d", "e"]},  # over MAX_SCOPES
            {"scopes": "play"},
        ):
            with self.subTest(override=override):
                with self.assertRaises(IdentityError) as caught:
                    decode_token(retag({**base, **override}))
                self.assertIn(caught.exception.reason_code, AUDIT_REASONS)


class TokenValidationTests(unittest.TestCase):
    def test_a_tampered_tag_is_rejected(self):
        issuer, validator, _ = build()
        token = issuer.issue("sub.a", AUDIENCE)
        head, segment, tag = token.split(".")

        with self.assertRaises(IdentityError) as caught:
            validator.validate(f"{head}.{segment}.{'0' * len(tag)}")

        self.assertEqual(caught.exception.reason_code, "IDENTITY_TOKEN_TAG_INVALID")

    def test_altered_claims_under_the_original_tag_are_rejected(self):
        issuer, validator, _ = build()
        token = issuer.issue("sub.a", AUDIENCE)
        original_tag = token.split(".")[2]

        with self.assertRaises(IdentityError) as caught:
            validator.validate(retag({**claims_of(token), "sub": "sub.b"}, original_tag))

        self.assertEqual(caught.exception.reason_code, "IDENTITY_TOKEN_TAG_INVALID")

    def test_an_untrusted_issuer_is_rejected_before_its_claims_are_believed(self):
        issuer, validator, _ = build()
        token = retag({**claims_of(issuer.issue("sub.a", AUDIENCE)), "iss": "totally-legit"})

        with self.assertRaises(IdentityError) as caught:
            validator.validate(token)

        self.assertEqual(caught.exception.reason_code, "IDENTITY_TOKEN_ISSUER_UNKNOWN")

    def test_a_token_for_another_audience_is_rejected(self):
        issuer, validator, _ = build()

        with self.assertRaises(IdentityError) as caught:
            validator.validate(issuer.issue("sub.a", "some-other-service"))

        self.assertEqual(caught.exception.reason_code, "IDENTITY_TOKEN_AUDIENCE_MISMATCH")

    def test_expiry_is_enforced_with_a_declared_skew_allowance(self):
        issuer, validator, clock = build()
        token = issuer.issue("sub.a", AUDIENCE, lifetime_ms=60_000)

        clock.set(T0 + 60_000 + MAX_CLOCK_SKEW_MS - 1)
        validator.validate(token)  # inside the allowance

        clock.set(T0 + 60_000 + MAX_CLOCK_SKEW_MS)
        with self.assertRaises(IdentityError) as caught:
            validator.validate(token)
        self.assertEqual(caught.exception.reason_code, "IDENTITY_TOKEN_EXPIRED")

    def test_a_not_yet_valid_token_is_rejected_with_its_own_code(self):
        issuer, validator, clock = build()
        token = issuer.issue("sub.a", AUDIENCE, not_before_offset_ms=60_000)

        with self.assertRaises(IdentityError) as caught:
            validator.validate(token)
        self.assertEqual(caught.exception.reason_code, "IDENTITY_TOKEN_NOT_YET_VALID")

        clock.set(T0 + 60_000)
        self.assertEqual(validator.validate(token).subject, "sub.a")

    def test_an_excessive_lifetime_is_refused_at_issue_and_at_validate(self):
        issuer, validator, _ = build()

        with self.assertRaises(IdentityError) as at_issue:
            issuer.issue("sub.a", AUDIENCE, lifetime_ms=MAX_TOKEN_LIFETIME_MS + 1)
        with self.assertRaises(IdentityError) as at_validate:
            validator.validate(retag({
                "iss": "fake-local", "sub": "sub.a", "aud": AUDIENCE, "jti": "jti.1",
                "iat": T0, "nbf": T0, "exp": T0 + MAX_TOKEN_LIFETIME_MS + 1,
                "provider": "fake-local", "scopes": ["play"],
            }))

        self.assertEqual(at_issue.exception.reason_code, "IDENTITY_TOKEN_LIFETIME_EXCESSIVE")
        self.assertEqual(at_validate.exception.reason_code, "IDENTITY_TOKEN_LIFETIME_EXCESSIVE")

    def test_invalid_issue_arguments_do_not_consume_a_token_id(self):
        issuer, _, _ = build()
        with self.assertRaises(IdentityError):
            issuer.issue("sub.a", AUDIENCE, not_before_offset_ms=-1)
        token = issuer.issue("sub.a", AUDIENCE)
        self.assertEqual(claims_of(token)["jti"], "jti.1")

    def test_clock_skew_configuration_is_a_bounded_integer(self):
        adapter = UnsafeLocalTagAdapter()
        for bad in (True, 1.5, -1, MAX_CLOCK_SKEW_MS + 1):
            with self.subTest(value=bad), self.assertRaises(ValueError):
                TokenValidator({"fake-local": adapter}, AUDIENCE,
                               ManualClock(T0), max_clock_skew_ms=bad)

    def test_an_inverted_validity_window_is_rejected(self):
        _, validator, _ = build()

        with self.assertRaises(IdentityError) as caught:
            validator.validate(retag({
                "iss": "fake-local", "sub": "sub.a", "aud": AUDIENCE, "jti": "jti.1",
                "iat": T0, "nbf": T0 + 10_000, "exp": T0 + 5_000,
                "provider": "fake-local", "scopes": ["play"],
            }))

        self.assertEqual(caught.exception.reason_code, "IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS")

    def test_a_missing_scope_is_rejected(self):
        issuer, validator, _ = build()
        token = issuer.issue("sub.a", AUDIENCE, scopes=("spectate",))

        with self.assertRaises(IdentityError) as caught:
            validator.validate(token, required_scope="play")

        self.assertEqual(caught.exception.reason_code, "IDENTITY_TOKEN_SCOPE_MISSING")

    def test_demanding_production_from_a_fake_adapter_fails_loudly(self):
        adapter = UnsafeLocalTagAdapter()
        clock = ManualClock(T0)
        issuer = FakeLocalIssuer(clock, adapter)
        strict = TokenValidator(
            {issuer.issuer_id: adapter}, AUDIENCE, clock, require_production_adapters=True
        )

        with self.assertRaises(IdentityError) as caught:
            strict.validate(issuer.issue("sub.a", AUDIENCE))

        self.assertEqual(caught.exception.reason_code, "IDENTITY_ADAPTER_NOT_PRODUCTION")

    def test_a_validator_with_no_trusted_issuer_is_a_configuration_error(self):
        with self.assertRaises(ValueError):
            TokenValidator({}, AUDIENCE, ManualClock(T0))

    def test_issuing_is_deterministic_under_a_manual_clock(self):
        def run() -> str:
            issuer, _, _ = build(ManualClock(T0))
            return canonical_json([issuer.issue(f"sub.{i}", AUDIENCE) for i in range(3)])

        self.assertEqual(run(), run())


class RevocationTests(unittest.TestCase):
    def test_a_revoked_token_is_rejected(self):
        issuer, validator, clock = build()
        revocations = RevocationList(clock)
        token = issuer.issue("sub.a", AUDIENCE, lifetime_ms=60_000)
        revocations.revoke(claims_of(token)["jti"], T0 + 60_000)

        with self.assertRaises(IdentityError) as caught:
            validator.validate(token, revocations=revocations.snapshot())

        self.assertEqual(caught.exception.reason_code, "IDENTITY_TOKEN_REVOKED")

    def test_a_stale_snapshot_fails_closed_and_outranks_the_lookup(self):
        # A server whose refresh loop has died accepts revoked tokens forever and cannot
        # tell: the list simply stops growing. Age is the only signal, so it is the check.
        issuer, validator, clock = build()
        revocations = RevocationList(clock)
        token = issuer.issue("sub.a", AUDIENCE, lifetime_ms=MAX_TOKEN_LIFETIME_MS)
        snapshot = revocations.snapshot()

        clock.advance(300_001)
        with self.assertRaises(IdentityError) as caught:
            validator.validate(token, revocations=snapshot, max_revocation_staleness_ms=300_000)

        self.assertEqual(caught.exception.reason_code, "IDENTITY_REVOCATION_STALE")

    def test_declaring_a_staleness_bound_with_no_snapshot_at_all_fails_closed(self):
        issuer, validator, _ = build()

        with self.assertRaises(IdentityError) as caught:
            validator.validate(issuer.issue("sub.a", AUDIENCE), max_revocation_staleness_ms=1_000)

        self.assertEqual(caught.exception.reason_code, "IDENTITY_REVOCATION_STALE")

    def test_a_fresh_snapshot_within_the_bound_is_accepted(self):
        issuer, validator, clock = build()
        revocations = RevocationList(clock)
        token = issuer.issue("sub.a", AUDIENCE, lifetime_ms=600_000)

        clock.advance(299_999)
        validated = validator.validate(
            token, revocations=revocations.snapshot(), max_revocation_staleness_ms=300_000
        )

        self.assertEqual(validated.subject, "sub.a")

    def test_the_epoch_advances_once_per_new_revocation(self):
        clock = ManualClock(T0)
        revocations = RevocationList(clock)

        first = revocations.revoke("jti.1", T0 + 1_000)
        second = revocations.revoke("jti.2", T0 + 1_000)
        repeat = revocations.revoke("jti.1", T0 + 1_000)

        self.assertEqual((first.epoch, second.epoch), (1, 2))
        self.assertEqual(repeat.epoch, 1, "re-revoking is idempotent, not news")
        self.assertEqual(revocations.epoch, 2)

    def test_re_revoking_may_extend_the_garbage_date_but_never_shorten_it(self):
        revocations = RevocationList(ManualClock(T0))
        revocations.revoke("jti.1", T0 + 10_000)

        shortened = revocations.revoke("jti.1", T0 + 5_000)
        extended = revocations.revoke("jti.1", T0 + 20_000)

        self.assertEqual(shortened.not_after_ms, T0 + 10_000)
        self.assertEqual(extended.not_after_ms, T0 + 20_000)

    def test_delta_returns_only_what_a_poller_has_not_seen(self):
        revocations = RevocationList(ManualClock(T0))
        revocations.revoke("jti.1", T0 + 1_000)
        revocations.revoke("jti.2", T0 + 1_000)

        self.assertEqual([e.token_id for e in revocations.delta(0)], ["jti.1", "jti.2"])
        self.assertEqual([e.token_id for e in revocations.delta(1)], ["jti.2"])
        self.assertEqual(revocations.delta(2), ())

    def test_garbage_collection_waits_out_the_skew_margin(self):
        # Dropping a revocation exactly at the token's expiry is only safe if no
        # validator's clock is behind; the margin is why the parameter is required.
        clock = ManualClock(T0)
        revocations = RevocationList(clock)
        revocations.revoke("jti.1", T0 + 10_000)

        clock.set(T0 + 10_000)
        self.assertEqual(revocations.collect_garbage(MAX_CLOCK_SKEW_MS), 0)

        clock.set(T0 + 10_000 + MAX_CLOCK_SKEW_MS)
        self.assertEqual(revocations.collect_garbage(MAX_CLOCK_SKEW_MS), 1)
        self.assertEqual(len(revocations), 0)

    def test_garbage_collection_does_not_move_the_epoch(self):
        clock = ManualClock(T0)
        revocations = RevocationList(clock)
        revocations.revoke("jti.1", T0 + 1_000)
        clock.set(T0 + 100_000)

        revocations.collect_garbage(0)

        self.assertEqual(revocations.epoch, 1)

    def test_bad_revocation_input_is_rejected(self):
        revocations = RevocationList(ManualClock(T0))
        for call in (
            lambda: revocations.revoke("", T0),
            lambda: revocations.revoke("has spaces", T0),
            lambda: revocations.revoke("jti.1", "soon"),
            lambda: revocations.delta(-1),
            lambda: revocations.collect_garbage(-1),
        ):
            with self.assertRaises(IdentityError):
                call()

    def test_a_snapshot_from_the_future_is_not_stale(self):
        snapshot = RevocationSnapshot(as_of_ms=T0 + 5_000, epoch=0, token_ids=frozenset())

        self.assertFalse(snapshot.is_stale(T0, 1_000))


class BanAuthorizationTests(unittest.TestCase):
    def setUp(self):
        self.clock = ManualClock(T0)
        self.bans = BanStore(self.clock)
        self.bans.register_principal(Principal("hq", ROLE_SERVICE_AUTHORITY))
        self.bans.register_principal(
            Principal("op-eu", ROLE_SERVER_OPERATOR, frozenset({server_scope("tarsiege-eu-01")}))
        )
        self.bans.register_principal(Principal("viewer", ROLE_READ_ONLY))

    def test_the_service_authority_may_issue_a_global_ban(self):
        record = self.bans.issue("hq", "sub.cheater", GLOBAL_SCOPE, note="aimbot")

        self.assertEqual(record.scope, GLOBAL_SCOPE)
        self.assertEqual(record.issued_by, "hq")

    def test_a_server_operator_may_not_issue_a_global_ban(self):
        # A global ban is a statement on behalf of every server. One operator does not get
        # to make it.
        with self.assertRaises(IdentityError) as caught:
            self.bans.issue("op-eu", "sub.cheater", GLOBAL_SCOPE)

        self.assertEqual(caught.exception.reason_code, "AUTHZ_ROLE_INSUFFICIENT")

    def test_a_server_operator_may_ban_only_in_scopes_it_owns(self):
        self.bans.issue("op-eu", "sub.cheater", server_scope("tarsiege-eu-01"))

        with self.assertRaises(IdentityError) as caught:
            self.bans.issue("op-eu", "sub.cheater", server_scope("tarsiege-us-01"))

        self.assertEqual(caught.exception.reason_code, "AUTHZ_SCOPE_NOT_OWNED")

    def test_a_read_only_principal_may_not_change_bans(self):
        with self.assertRaises(IdentityError) as caught:
            self.bans.issue("viewer", "sub.cheater", GLOBAL_SCOPE)

        self.assertEqual(caught.exception.reason_code, "AUTHZ_ROLE_INSUFFICIENT")

    def test_an_unregistered_principal_is_not_a_principal(self):
        with self.assertRaises(IdentityError) as caught:
            self.bans.issue("nobody", "sub.cheater", GLOBAL_SCOPE)

        self.assertEqual(caught.exception.reason_code, "AUTHZ_PRINCIPAL_UNKNOWN")

    def test_nobody_may_act_on_a_ban_against_their_own_account(self):
        self.bans.register_principal(
            Principal("op-self", ROLE_SERVER_OPERATOR, frozenset({server_scope("s1")}), "sub.self")
        )

        with self.assertRaises(IdentityError) as caught:
            self.bans.issue("op-self", "sub.self", server_scope("s1"))

        self.assertEqual(caught.exception.reason_code, "AUTHZ_SELF_ACTION_FORBIDDEN")

    def test_lifting_takes_exactly_the_authority_that_issuing_takes(self):
        record = self.bans.issue("hq", "sub.cheater", GLOBAL_SCOPE)

        with self.assertRaises(IdentityError) as caught:
            self.bans.lift("op-eu", record.ban_id)

        self.assertEqual(caught.exception.reason_code, "AUTHZ_ROLE_INSUFFICIENT")
        self.assertEqual(len(self.bans.active_bans("sub.cheater", (GLOBAL_SCOPE,))), 1)

    def test_a_self_unban_is_refused_even_for_the_authority_role(self):
        self.bans.register_principal(Principal("hq-self", ROLE_SERVICE_AUTHORITY, account_subject="sub.hq"))
        record = self.bans.issue("hq", "sub.hq", GLOBAL_SCOPE)

        with self.assertRaises(IdentityError) as caught:
            self.bans.lift("hq-self", record.ban_id)

        self.assertEqual(caught.exception.reason_code, "AUTHZ_SELF_ACTION_FORBIDDEN")

    def test_lifting_is_append_only_and_leaves_the_record_behind(self):
        record = self.bans.issue("hq", "sub.cheater", GLOBAL_SCOPE, note="aimbot")

        self.bans.lift("hq", record.ban_id, note="appeal upheld")

        self.assertIsNotNone(self.bans.get(record.ban_id), "the ban record survives the lift")
        self.assertEqual(self.bans.lift_of(record.ban_id).lifted_by, "hq")
        self.assertEqual([kind for kind, _ in self.bans.audit_log()], ["issue", "lift"])
        self.assertEqual(self.bans.active_bans("sub.cheater", (GLOBAL_SCOPE,)), ())

    def test_a_ban_cannot_be_lifted_twice_or_lifted_if_it_does_not_exist(self):
        record = self.bans.issue("hq", "sub.cheater", GLOBAL_SCOPE)
        self.bans.lift("hq", record.ban_id)

        with self.assertRaises(IdentityError) as twice:
            self.bans.lift("hq", record.ban_id)
        with self.assertRaises(IdentityError) as missing:
            self.bans.lift("hq", "ban.999")

        self.assertEqual(twice.exception.reason_code, "AUTHZ_BAN_ALREADY_LIFTED")
        self.assertEqual(missing.exception.reason_code, "AUTHZ_BAN_NOT_FOUND")

    def test_an_already_expired_ban_is_not_a_ban(self):
        with self.assertRaises(IdentityError) as caught:
            self.bans.issue("hq", "sub.cheater", GLOBAL_SCOPE, expires_at_ms=T0 - 1)

        self.assertEqual(caught.exception.reason_code, "AUTHZ_FIELD_OUT_OF_BOUNDS")

    def test_a_temporary_ban_stops_applying_at_its_expiry(self):
        self.bans.issue("hq", "sub.cheater", GLOBAL_SCOPE, expires_at_ms=T0 + 60_000)

        self.clock.set(T0 + 59_999)
        self.assertIsNotNone(self.bans.find_blocking_ban("sub.cheater", "tarsiege-eu-01"))

        self.clock.set(T0 + 60_000)
        self.assertIsNone(self.bans.find_blocking_ban("sub.cheater", "tarsiege-eu-01"))

    def test_scope_decides_which_servers_a_ban_reaches(self):
        self.bans.issue("op-eu", "sub.rude", server_scope("tarsiege-eu-01"))

        self.assertIsNotNone(self.bans.find_blocking_ban("sub.rude", "tarsiege-eu-01"))
        self.assertIsNone(self.bans.find_blocking_ban("sub.rude", "tarsiege-us-01"))

    def test_a_global_ban_reaches_every_server(self):
        self.bans.issue("hq", "sub.cheater", GLOBAL_SCOPE)

        for server in ("tarsiege-eu-01", "tarsiege-us-01", "anything-at-all"):
            with self.subTest(server=server):
                self.assertIsNotNone(self.bans.find_blocking_ban("sub.cheater", server))

    def test_malformed_scopes_and_roles_are_rejected(self):
        for bad in ("server", "server:", "global:all", "SERVER:x", "server:has spaces", 7):
            with self.subTest(scope=bad):
                with self.assertRaises(IdentityError):
                    self.bans.issue("hq", "sub.a", bad)
        with self.assertRaises(IdentityError):
            Principal("p", "root")

    def test_a_note_is_bounded_and_printable(self):
        for bad in ("x" * 201, "line\nbreak", "\x1b[31m", 7):
            with self.subTest(note=bad):
                with self.assertRaises(IdentityError):
                    self.bans.issue("hq", "sub.a", GLOBAL_SCOPE, note=bad)


class ServiceDispatcherTests(unittest.TestCase):
    def setUp(self):
        self.clock = ManualClock(T0)
        self.authority = FakeAuthority(AUDIENCE, self.clock)
        self.authority.bans.register_principal(Principal("hq", ROLE_SERVICE_AUTHORITY))

    def post(self, path: str, payload: object, principal: str = "hq"):
        return handle_request(
            self.authority, "POST", path, canonical_json(payload).encode(), principal
        )

    def test_health_states_that_it_is_not_production_ready(self):
        response = handle_request(self.authority, "GET", "/v1/health", b"{}", "hq")

        self.assertEqual(response.status, 200)
        self.assertFalse(response.payload["production_ready"])

    def test_issue_then_introspect(self):
        issued = self.post("/v1/token/issue", {"subject": "sub.a", "audience": AUDIENCE})
        introspected = self.post("/v1/token/introspect", {"token": issued.payload["token"]})

        self.assertIn("UNVERIFIED FAKE AUTHORITY", issued.payload["warning"])
        self.assertTrue(introspected.payload["valid"])

    def test_introspection_never_returns_the_account_subject(self):
        # An introspection endpoint that maps any token to its account turns a stolen
        # token into an account lookup.
        issued = self.post("/v1/token/issue", {"subject": "sub.secret", "audience": AUDIENCE})

        introspected = self.post("/v1/token/introspect", {"token": issued.payload["token"]})

        self.assertNotIn("sub.secret", introspected.body)
        self.assertNotIn("subject", introspected.payload)

    def test_revoke_then_introspect_reports_the_revocation(self):
        issued = self.post("/v1/token/issue", {"subject": "sub.a", "audience": AUDIENCE})
        token_id = claims_of(issued.payload["token"])["jti"]

        self.post("/v1/token/revoke", {"token_id": token_id, "not_after_ms": T0 + 3_600_000})
        introspected = self.post("/v1/token/introspect", {"token": issued.payload["token"]})

        self.assertFalse(introspected.payload["valid"])
        self.assertEqual(introspected.payload["audit_reason"], "IDENTITY_TOKEN_REVOKED")

    def test_the_revocation_delta_carries_an_age_a_server_can_fail_closed_on(self):
        self.post("/v1/token/revoke", {"token_id": "jti.1", "not_after_ms": T0 + 1_000})

        delta = self.post("/v1/revocations", {"since_epoch": 0})

        self.assertEqual(delta.payload["as_of_ms"], T0)
        self.assertEqual(delta.payload["count"], 1)

    def test_ban_endpoints_take_the_principal_from_the_transport_not_the_payload(self):
        issued = self.post("/v1/bans/issue", {"subject": "sub.cheater", "scope": GLOBAL_SCOPE})
        listed = self.post("/v1/bans/list", {"subject": "sub.cheater", "scopes": [GLOBAL_SCOPE]})
        lifted = self.post("/v1/bans/lift", {"ban_id": issued.payload["ban_id"]})

        self.assertEqual(listed.payload["count"], 1)
        self.assertEqual(lifted.status, 200)

    def test_an_unregistered_principal_is_401_and_a_forbidden_one_is_403(self):
        self.authority.bans.register_principal(Principal("viewer", ROLE_READ_ONLY))

        stranger = self.post("/v1/bans/issue", {"subject": "sub.a"}, principal="nobody")
        viewer = self.post("/v1/bans/issue", {"subject": "sub.a"}, principal="viewer")

        self.assertEqual(stranger.status, 401)
        self.assertEqual(viewer.status, 403)

    def test_a_double_lift_is_409(self):
        issued = self.post("/v1/bans/issue", {"subject": "sub.a"})
        self.post("/v1/bans/lift", {"ban_id": issued.payload["ban_id"]})

        again = self.post("/v1/bans/lift", {"ban_id": issued.payload["ban_id"]})

        self.assertEqual(again.status, 409)

    def test_an_unknown_endpoint_is_404_with_a_registered_code(self):
        response = handle_request(self.authority, "GET", "/v1/accounts", b"{}", "hq")

        self.assertEqual(response.status, 404)
        self.assertEqual(response.payload["reason_code"], "IDENTITY_ENDPOINT_UNKNOWN")

    def test_the_dispatcher_answers_rather_than_raises_for_any_input(self):
        garbage = [b"", b"[]", b"null", b"not json", b"\xff", b'{"subject":null}', b"{}"]
        paths = [
            "/v1/token/issue", "/v1/token/introspect", "/v1/token/revoke",
            "/v1/revocations", "/v1/bans/issue", "/v1/bans/lift", "/v1/bans/list",
        ]
        for path in paths:
            for body in garbage:
                with self.subTest(path=path, body=body):
                    response = handle_request(self.authority, "POST", path, body, "hq")
                    self.assertIn(response.status, {200, 400, 401, 403, 404, 409, 503})
                    if not response.payload["ok"]:
                        self.assertIn(response.payload["reason_code"], AUDIT_REASONS)

    def test_unknown_endpoint_fields_are_rejected_not_ignored(self):
        response = self.post(
            "/v1/token/issue",
            {"subject": "sub.a", "audience": AUDIENCE, "admin": True})
        self.assertEqual(response.status, 400)
        self.assertEqual(response.payload["reason_code"], "AUTHZ_FIELD_OUT_OF_BOUNDS")

    def test_a_non_string_ban_note_is_rejected_rather_than_coerced(self):
        # A silently dropped note is a ban with no stated reason, which is the one thing a
        # ban record exists to carry.
        response = self.post("/v1/bans/issue", {"subject": "sub.a", "note": 7})

        self.assertEqual(response.status, 400)
        self.assertEqual(response.payload["reason_code"], "AUTHZ_FIELD_OUT_OF_BOUNDS")

    def test_an_oversized_body_is_rejected(self):
        response = handle_request(
            self.authority, "POST", "/v1/token/issue", b"x" * 5000, "hq"
        )

        self.assertEqual(response.status, 400)

    def test_every_response_is_canonical_json(self):
        responses = [
            self.post("/v1/token/issue", {"subject": "sub.a"}),
            self.post("/v1/bans/issue", {"subject": "sub.a"}),
            self.post("/v1/bans/lift", {"ban_id": "ban.404"}),
        ]
        for response in responses:
            with self.subTest(status=response.status):
                self.assertEqual(response.body, canonical_json(json.loads(response.body)))

    def test_every_mapped_status_names_a_registered_reason_code(self):
        for reason in service_module.STATUS_BY_REASON:
            self.assertIn(reason, AUDIT_REASONS)


class DaemonRefusalTests(unittest.TestCase):
    def test_the_daemon_refuses_to_bind_a_non_loopback_interface(self):
        authority = FakeAuthority(AUDIENCE, ManualClock(T0))

        for host in ("0.0.0.0", "203.0.113.10", "::"):
            with self.subTest(host=host):
                with self.assertRaises(ValueError):
                    serve(authority, host, 0)

    def test_the_daemon_refuses_to_start_without_an_explicit_acknowledgement(self):
        # The failure mode here is not that it breaks. It is that it works perfectly and
        # authenticates nobody, so starting it has to be an act, not a default.
        self.assertEqual(service_module.main(["--port", "0"]), 2)


if __name__ == "__main__":
    unittest.main()
