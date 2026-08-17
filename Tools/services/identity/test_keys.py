"""Rotation, revocation and distribution — the properties, not the plumbing.

The tests worth having here are the ones about *time*: a key that stops signing before it
stops verifying, an overlap that must outlive the longest token, a revocation that must not
wait for either. Those are the failures that appear on a Tuesday during a routine rotation
and disconnect everybody.
"""

from __future__ import annotations

import base64
import json
import os
import tempfile
import unittest
from pathlib import Path

from identity import tokens as tokens_module
from identity.adapters import Ed25519SignatureAdapter, UnsafeAdapterError
from identity.clock import ManualClock
from identity.keys import (
    KEY_STATE_ACTIVE,
    KEY_STATE_RETIRED,
    KEY_STATE_REVOKED,
    MAX_KEYS_IN_RING,
    MIN_ROTATION_OVERLAP_MS,
    KeyManagementError,
    Keyring,
    KeyStore,
    derive_kid,
    verify_key_document,
)
from identity.reason_codes import IdentityError
from identity.tokens import TokenIssuer, TokenValidator


T0 = 1_700_000_000_000
AUDIENCE = "tarsiege-match"


def authority(clock: ManualClock) -> tuple[Keyring, TokenIssuer, Ed25519SignatureAdapter]:
    keyring = Keyring(clock)
    keyring.generate()
    adapter = Ed25519SignatureAdapter(keyring=keyring)
    return keyring, TokenIssuer(clock, adapter, issuer_id="tarsiege-identity"), adapter


class BoundAgreementTests(unittest.TestCase):
    def test_the_overlap_floor_equals_the_longest_a_token_can_live(self):
        # Duplicated rather than imported (`tokens` imports `adapters` imports `keys`), so
        # it is asserted equal here — the same pattern the package already uses for
        # MAX_TOKEN_ID_LEN. If these drifted apart, rotation would start invalidating
        # tokens that had not expired, and the damage would show up a day later.
        self.assertEqual(MIN_ROTATION_OVERLAP_MS, tokens_module.MAX_TOKEN_LIFETIME_MS)

    def test_a_signed_tag_fits_inside_the_token_format_s_tag_bound(self):
        clock = ManualClock(T0)
        _, issuer, adapter = authority(clock)
        tag = adapter.sign(b'{"probe":1}')

        self.assertLessEqual(len(tag), tokens_module.MAX_TAG_LEN)
        self.assertRegex(tag, tokens_module._TAG_RE)
        self.assertLessEqual(
            len(issuer.issue("steam:76561190000000000", AUDIENCE).encode()),
            tokens_module.MAX_TOKEN_BYTES,
        )


class KeyIdentityTests(unittest.TestCase):
    def test_the_key_id_is_derived_from_the_key_so_it_cannot_be_assigned(self):
        keyring = Keyring(ManualClock(T0))
        key = keyring.generate()

        self.assertEqual(key.kid, derive_kid(key.public_key))

    def test_a_signing_key_never_prints_its_secret(self):
        key = Keyring(ManualClock(T0)).generate()

        self.assertNotIn(key.seed.hex(), repr(key))
        self.assertIn("redacted", repr(key))


class RotationTests(unittest.TestCase):
    def setUp(self):
        self.clock = ManualClock(T0)
        self.keyring, self.issuer, self.adapter = authority(self.clock)
        self.validator = TokenValidator(
            {self.issuer.issuer_id: self.adapter}, AUDIENCE, self.clock
        )

    def test_a_token_minted_before_rotation_still_validates_after_it(self):
        # The whole reason the overlap window exists. Without it, a routine rotation
        # disconnects every player holding a token minted moments earlier.
        token = self.issuer.issue("steam:76561190000000000", AUDIENCE, lifetime_ms=3_600_000)
        old_kid = self.keyring.active().kid

        new_key = self.keyring.rotate()
        self.clock.advance(60_000)

        self.assertNotEqual(new_key.kid, old_kid)
        self.assertEqual(self.validator.validate(token).subject, "steam:76561190000000000")

    def test_the_retired_key_stops_signing_immediately(self):
        old_kid = self.keyring.active().kid
        self.keyring.rotate()

        self.assertNotEqual(self.keyring.active().kid, old_kid)
        self.assertEqual(self.keyring._public[old_kid].state, KEY_STATE_RETIRED)
        # Its secret is dropped: a key that may not sign is pure liability to keep.
        self.assertNotIn(old_kid, self.keyring._signing)

    def test_an_overlap_shorter_than_a_token_lifetime_is_refused(self):
        with self.assertRaises(KeyManagementError) as caught:
            self.keyring.rotate(overlap_ms=MIN_ROTATION_OVERLAP_MS - 1)
        self.assertIn("not expired", str(caught.exception))

    def test_once_the_overlap_lapses_the_old_key_stops_verifying(self):
        token = self.issuer.issue("steam:76561190000000000", AUDIENCE, lifetime_ms=3_600_000)
        self.keyring.rotate()

        self.clock.advance(MIN_ROTATION_OVERLAP_MS + 1)

        with self.assertRaises(IdentityError) as caught:
            self.validator.validate(token)
        # By this point the token is expired on its own terms too — which is exactly the
        # invariant: the overlap outlives every token the retired key could have signed.
        self.assertIn(caught.exception.reason_code,
                      {"IDENTITY_TOKEN_EXPIRED", "IDENTITY_TOKEN_ISSUER_UNKNOWN"})

    def test_rotation_cannot_grow_the_ring_without_bound(self):
        for _ in range(MAX_KEYS_IN_RING + 2):
            try:
                self.keyring.rotate()
            except KeyManagementError as exc:
                self.assertIn("rotating in a loop", str(exc))
                return
        self.fail("the ring grew past its bound")

    def test_an_overdue_key_is_reported_and_not_refused(self):
        self.assertFalse(self.keyring.is_rotation_overdue())
        self.clock.advance(30 * 86_400_000)

        self.assertTrue(self.keyring.is_rotation_overdue())
        # Still signs. A key store that hard-stops on a schedule is an outage booked in advance.
        self.assertIsNotNone(self.issuer.issue("steam:76561190000000000", AUDIENCE))


class KeyRevocationTests(unittest.TestCase):
    def setUp(self):
        self.clock = ManualClock(T0)
        self.keyring, self.issuer, self.adapter = authority(self.clock)
        self.validator = TokenValidator(
            {self.issuer.issuer_id: self.adapter}, AUDIENCE, self.clock
        )

    def test_revoking_a_key_kills_its_live_tokens_immediately(self):
        # The difference between rotation and revocation, as a test. Rotation is polite to
        # tokens in flight; revocation must not be, because the key is in someone else's
        # hands and honouring its signatures means honouring their forgeries.
        token = self.issuer.issue("steam:76561190000000000", AUDIENCE, lifetime_ms=3_600_000)
        self.assertTrue(self.validator.validate(token))

        self.keyring.revoke(self.keyring.active().kid)

        with self.assertRaises(IdentityError) as caught:
            self.validator.validate(token)
        self.assertEqual(caught.exception.reason_code, "IDENTITY_TOKEN_ISSUER_UNKNOWN")

    def test_revoking_the_active_key_leaves_no_signer_rather_than_promoting_one(self):
        self.keyring.revoke(self.keyring.active().kid)

        with self.assertRaises(KeyManagementError):
            self.keyring.active()
        # An operator chooses the successor. A compromise that silently resolved itself is
        # a compromise nobody investigated.
        self.assertIsNotNone(self.keyring.generate())

    def test_a_revoked_key_stays_in_the_document_as_a_tombstone(self):
        kid = self.keyring.active().kid
        self.keyring.revoke(kid)

        entry = next(k for k in self.keyring.keys() if k.kid == kid)
        self.assertEqual(entry.state, KEY_STATE_REVOKED)
        # "Revoked" and "never heard of it" must not look the same to a reader, because a
        # stale document produces the second and a compromise produces the first.

    def test_revocation_is_idempotent(self):
        kid = self.keyring.active().kid
        first = self.keyring.revoke(kid)
        self.assertEqual(self.keyring.revoke(kid).revoked_at_ms, first.revoked_at_ms)


class DistributionTests(unittest.TestCase):
    """The document a community server fetches, and the trust anchor that makes it worth reading."""

    def setUp(self):
        self.clock = ManualClock(T0)
        self.keyring, self.issuer, self.adapter = authority(self.clock)
        self.root = self.keyring.active()
        self.pinned = {self.root.kid: self.root.public_key}

    def document(self) -> dict:
        return self.keyring.public_document(sign_with=self.root.kid)

    def test_a_valid_signed_document_parses_into_usable_keys(self):
        keys = verify_key_document(self.document(), self.pinned, T0, max_age_ms=300_000)

        self.assertEqual([k.kid for k in keys], [self.root.kid])
        self.assertEqual(keys[0].state, KEY_STATE_ACTIVE)

    def test_a_document_signed_by_nobody_we_pinned_is_refused(self):
        # The attack this signature exists to stop: substitute the document, substitute the
        # keys, mint whatever you like. A verifier that trusted whatever kid the document
        # named would accept it.
        rogue = Keyring(ManualClock(T0 + 1))
        rogue_key = rogue.generate()
        forged = rogue.public_document(sign_with=rogue_key.kid)

        with self.assertRaises(KeyManagementError) as caught:
            verify_key_document(forged, self.pinned, T0, max_age_ms=300_000)
        self.assertIn("pinned key", str(caught.exception))

    def test_an_unsigned_document_is_refused(self):
        with self.assertRaises(KeyManagementError):
            verify_key_document(self.keyring.public_document(), self.pinned, T0, max_age_ms=300_000)

    def test_tampering_with_the_key_list_invalidates_the_signature(self):
        rogue = Keyring(ManualClock(T0 + 1)).generate()
        document = self.document()
        document["keys"].append({
            "kid": derive_kid(rogue.public_key),
            "public_key": base64.urlsafe_b64encode(rogue.public_key).rstrip(b"=").decode(),
            "state": KEY_STATE_ACTIVE, "created_at_ms": T0, "not_after_ms": None, "revoked_at_ms": None,
        })

        with self.assertRaises(KeyManagementError):
            verify_key_document(document, self.pinned, T0, max_age_ms=300_000)

    def test_a_stale_document_fails_closed(self):
        # Same argument as the revocation snapshot: a server whose refresh loop died keeps
        # honouring keys that were revoked hours ago and cannot tell, because a document
        # that stopped being published looks exactly like one that has not changed.
        with self.assertRaises(KeyManagementError) as caught:
            verify_key_document(self.document(), self.pinned, T0 + 400_000, max_age_ms=300_000)
        self.assertIn("stale", str(caught.exception))

    def test_a_key_entry_whose_id_does_not_match_its_key_is_refused(self):
        document = self.document()
        document["keys"][0]["kid"] = "0" * 16

        with self.assertRaises(KeyManagementError):
            verify_key_document(document, self.pinned, T0, max_age_ms=300_000)

    def test_verifying_against_an_empty_pin_set_is_refused_rather_than_trivially_passing(self):
        with self.assertRaises(KeyManagementError):
            verify_key_document(self.document(), {}, T0, max_age_ms=300_000)

    def test_the_document_carries_no_secret(self):
        blob = json.dumps(self.document())
        self.assertNotIn(self.root.seed.hex(), blob)
        self.assertNotIn(
            base64.urlsafe_b64encode(self.root.seed).rstrip(b"=").decode(), blob
        )


class CommunityServerTests(unittest.TestCase):
    """The deployment shape the whole asymmetric choice exists for."""

    def test_a_server_holding_only_public_keys_can_verify_but_never_mint(self):
        clock = ManualClock(T0)
        keyring, issuer, _ = authority(clock)
        root = keyring.active()
        document = keyring.public_document(sign_with=root.kid)
        token = issuer.issue("steam:76561190000000000", AUDIENCE)

        # What a community operator actually runs: no keyring, no secret, just the document.
        fetched = verify_key_document(document, {root.kid: root.public_key}, T0, max_age_ms=300_000)
        server_adapter = Ed25519SignatureAdapter(
            verification_keys={k.kid: k for k in fetched}, now_ms=T0
        )
        server_validator = TokenValidator({issuer.issuer_id: server_adapter}, AUDIENCE, clock)

        self.assertEqual(server_validator.validate(token).subject, "steam:76561190000000000")
        with self.assertRaises(UnsafeAdapterError):
            server_adapter.sign(b'{"mint":"me"}')

    def test_a_server_with_a_stale_document_rejects_tokens_from_a_key_it_never_learned(self):
        clock = ManualClock(T0)
        keyring, issuer, _ = authority(clock)
        stale = {k.kid: k for k in keyring.keys()}

        keyring.rotate()
        token_from_new_key = issuer.issue("steam:76561190000000000", AUDIENCE)

        server_adapter = Ed25519SignatureAdapter(verification_keys=stale, now_ms=T0)
        validator = TokenValidator({issuer.issuer_id: server_adapter}, AUDIENCE, clock)

        with self.assertRaises(IdentityError) as caught:
            validator.validate(token_from_new_key)
        self.assertEqual(caught.exception.reason_code, "IDENTITY_TOKEN_ISSUER_UNKNOWN")
        # The detail is what an operator debugs from, so it must say what to do.
        self.assertIn("/v1/keys", caught.exception.detail)


class KeyStoreTests(unittest.TestCase):
    def setUp(self):
        self._temp = tempfile.TemporaryDirectory()
        self.directory = Path(self._temp.name) / "keys"
        self.addCleanup(self._temp.cleanup)

    def test_a_saved_keyring_round_trips_with_its_secrets(self):
        clock = ManualClock(T0)
        keyring = Keyring(clock)
        key = keyring.generate()
        store = KeyStore(self.directory)
        store.save(keyring)

        loaded = store.load(clock)

        self.assertEqual(loaded.active().kid, key.kid)
        self.assertEqual(loaded.active().seed, key.seed)

    def test_the_key_file_is_written_private(self):
        keyring = Keyring(ManualClock(T0))
        keyring.generate()
        path = KeyStore(self.directory).save(keyring)

        self.assertEqual(os.stat(path).st_mode & 0o777, 0o600)
        self.assertEqual(os.stat(self.directory).st_mode & 0o777, 0o700)

    def test_loading_a_world_readable_keyring_is_refused(self):
        # The case worth catching is not the file this code wrote — it is the one whose mode
        # was widened afterwards by a backup, a container copy, or somebody debugging.
        keyring = Keyring(ManualClock(T0))
        keyring.generate()
        path = KeyStore(self.directory).save(keyring)
        os.chmod(path, 0o644)

        with self.assertRaises(KeyManagementError) as caught:
            KeyStore(self.directory).load(ManualClock(T0))
        self.assertIn("compromised", str(caught.exception))

    def test_a_secret_that_does_not_match_its_public_key_is_refused(self):
        keyring = Keyring(ManualClock(T0))
        keyring.generate()
        store = KeyStore(self.directory)
        path = store.save(keyring)
        payload = json.loads(path.read_text())
        wrong = base64.urlsafe_b64encode(bytes(32)).rstrip(b"=").decode()
        payload["secrets"] = {kid: wrong for kid in payload["secrets"]}
        path.write_text(json.dumps(payload))
        os.chmod(path, 0o600)

        with self.assertRaises(KeyManagementError):
            store.load(ManualClock(T0))

    def test_loading_from_an_empty_directory_says_so(self):
        with self.assertRaises(KeyManagementError) as caught:
            KeyStore(self.directory).load(ManualClock(T0))
        self.assertIn("no keyring at", str(caught.exception))


if __name__ == "__main__":
    unittest.main()
