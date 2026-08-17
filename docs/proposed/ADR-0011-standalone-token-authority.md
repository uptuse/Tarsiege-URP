# ADR-0011 — The token authority signs Ed25519, and verification is the half that ships everywhere

**Status:** ⚠ **DRAFT — proposed, not decided.** Lives in `docs/proposed/` and is not indexed in
`docs/adr/README.md`. Promoting it to `docs/adr/0011-…md` and adding its index row is the owner's
act; until then nothing here is a decision. `docs/adr/` is immutable and this file is not in it.
**Decided by:** nobody yet. Proposed by the Track 2 identity lane (`fable/track2-identity`).
**Contract:** [§C8](../MULTIPLAYER_DESIGN.md) (compatibility rejection), §C13 (reason codes),
§C16 (approval ordering) · [`../IDENTITY_BOUNDARY.md`](../IDENTITY_BOUNDARY.md) is the detailed
specification and stays authoritative on bounds and reason codes.
**Relationship:** supersedes nothing. Extends [ADR-0009](../adr/0009-hybrid-relevancy-and-community-anticheat.md)'s
community-server posture into credentials, and implements the "Steam later via pluggable identity"
half of the launch decision. It does **not** touch ADR-0003's tick or ADR-0004's 64-player target.

---

## Context

`docs/IDENTITY_BOUNDARY.md` shipped the provider-independent half of identity — token format,
validation order, revocation with a fail-closed staleness bound, the ban authorization model, the
opaque per-match slot boundary, and the two reason vocabularies. It shipped with a **deliberately
fake authority**: `UnsafeLocalTagAdapter`, a keyless SHA-256 tag that anyone can forge, with a test
that demonstrates the forgery rather than glossing it.

That choice was right at the time and its reasoning is still right. §2 of the boundary document
argues it directly: an HMAC "would have looked more responsible and been worse. It needs a key; a
key needs key management; key management built as scaffolding is the kind of scaffolding that
ships." §10 then lists precisely what a real signature would require — a signing key, key storage
with an access model, a rotation policy with an overlap window, a public-key distribution path, a
revocation story for the signing key itself, and a constant-time verify.

The launch decision (owner-approved, 2026-08-15) made that list urgent in a specific way:
**community servers and direct download first, Steam later.** Community servers are the constraint
that decides the cryptography, and it is worth stating why before the decision.

## The constraint nobody can design around

**A symmetric scheme cannot work for community servers.** With an HMAC, every server that must
*verify* a token needs the same key that *mints* one. Handing that key to every community operator
means every community operator can forge a token for any account — including the accounts of
players on someone else's server. There is no configuration of an HMAC that avoids this; it is the
definition of symmetric.

So the choice was never "HMAC or Ed25519 for tidiness". It was: asymmetric, or no third-party
servers.

The blocker §10 named was real, though: Python's standard library has no asymmetric primitive, and
this package is stdlib-only by constraint (no `cryptography`, no `PyNaCl` on the target machines).

## Decision

**Ed25519, with the two capabilities judged separately.**

1. **Verification is production-grade in pure Python.** An RFC 8032 implementation lives in
   `Tools/services/identity/ed25519.py`, pinned to the official §7.1 test vectors. Verification
   reads only public data — public key, message, signature — so there is no secret for a timing
   side channel to leak, and a variable-time implementation is not a weakness, only slower
   (measured ~2.4 ms, on a path that runs once per joining player). This is the half that must ship
   to every community server, and it now depends on nothing.

2. **Signing demands a vetted constant-time backend.** The signing path touches the secret scalar,
   and pure Python cannot promise constant time — `int` arithmetic is variable-time and GC is
   invisible from inside. `crypto_backends.py` therefore prefers **OpenSSL's own Ed25519** driven
   through `pkeyutl` (one fork per signature, ~4.4 ms, irrelevant because tokens are minted at
   sign-in and not per tick), and `require_production_signing` refuses to fall back silently.
   The private key is passed on an anonymous pipe as `/dev/fd/N` and never touches the filesystem.

3. **`PRODUCTION_READY` becomes a per-capability fact, not a module-wide bool.** Adapters declare
   `production_ready` (verification) and `production_ready_signing` separately, because a single
   flag would have to answer the stricter question for both — and would then declare the
   pure-Python verifier unfit for the community servers it was written for.

4. **Key lifecycle is built, not deferred** (`keys.py`). Key ids derived from the public key;
   rotation with an overlap window **floored at one maximum token lifetime**, because a shorter one
   invalidates tokens that have not expired and disconnects everyone holding one; immediate
   signing-key revocation that is deliberately *not* gentle to tokens in flight; a signed
   distribution document with an out-of-band trust anchor; and a key store that refuses to load a
   world-readable key.

5. **Bans and revocations become durable** (`persistence.py`). An append-only, fsynced JSONL
   journal, replayed through the store's own authorization rules. A ban a restart forgets is a ban
   whose duration is set by the deploy schedule.

6. **Steam is a credential blocker, not a code blocker** (`steam.py`). The full
   `ISteamUserAuth/AuthenticateUserTicket` path is implemented behind an injected HTTP transport,
   including the three things ticket integrations get wrong: `steamid` vs `ownersteamid` under
   Family Sharing (surfaced as an explicit policy rather than a buried default), the `vacbanned` /
   `publisherbanned` flags, and session cancellation. What is missing is a publisher Web API key
   and an app id.

## Consequences

**Good.**

- A community server verifies every joining player while holding only public keys, and can never
  mint a token. That property is the whole reason for the asymmetric choice and it is now testable
  (`test_keys.py::CommunityServerTests`).
- The §10 gap list shrinks from seven rows to three: caller authentication on the service
  endpoints, transport security, and rate limiting.
- Steam becomes a configuration change rather than a project.
- Signatures are non-malleable (non-canonical `S` rejected), which matters for anything that treats
  a signature as a unique identifier.

**Costs, accepted.**

- **A hand-written curve implementation is a liability**, and the mitigation is that it is checked
  against published vectors rather than against itself — `test_crypto.py` contains a test whose
  only job is to demonstrate that a completely wrong scheme would still pass a sign-then-verify
  test. It is used for **verification** on the trusted path and for signing only in tests.
- **A fork per signature** couples the authority to `openssl` on `PATH`. Probed by signing a known
  vector at startup rather than trusting a version string, and refused loudly rather than
  downgraded.
- **Rotating keys means servers must refresh a key document**, and a stale document now produces a
  rejection where none existed before. It fails closed by design, and the rejection detail names
  `/v1/keys` so the remedy is in the error.
- **Revoking a signing key disconnects everyone holding a token it signed.** That is the intended,
  unavoidable cost of a compromise.

**Not decided here, and deliberately left open.**

- **How a token reaches the server.** `ConnectionApprovalGate.PayloadBytes` is an *exact* 34-byte
  check frozen by a deny-listed golden, so carrying a token is a protocol transaction with an
  unanswered layout question (fixed-size with zero-fill, per D-1's ruling, versus length-prefixed).
  Written up in [`V14_BUMP_PREREGISTRATION.md`](V14_BUMP_PREREGISTRATION.md) §5.1.
- **Caller authentication on the service** — still an `X-Principal-Id` header. The authorization
  model already takes a principal as a parameter, so this is an adapter swap, but it is a real one.
- **Where the authority runs, and its key custody.** GCP is set up
  (`Tools/infra/GCP_SETUP_RUNBOOK.md`); an offline root key for signing the distribution document
  has a shape here and no custody procedure.
- **Whether identity is required at launch at all.** Community servers with direct download can
  ship without accounts. This ADR makes accounts *possible* and does not argue that they are
  *necessary* for the first release.

## Alternatives considered

**HMAC-SHA-256.** Rejected on the community-server argument above — fatal, not merely inelegant.
It remains the right answer for a future *service-to-service* admin path, where both ends are the
same operator.

**Keep the fake authority until a C library is available.** Rejected: it makes identity's landing
date depend on a dependency decision nobody has scheduled, and the fake authority's own docstring
warns that the failure mode is "it works perfectly and authenticates nobody."

**Vendor a pure-Python Ed25519 and declare it production for both halves.** Rejected. This is the
tempting one, and it is exactly the "looks responsible, is worse" trap §2 of the boundary document
warned about — with the twist that here it would be *half* true. The split in this decision exists
so that the true half can be used and the false half cannot.

**Adopt a JWT library.** Rejected. No dependency is available, and the boundary document's §3
already argues against the format's specific footguns — sender-chosen `alg`, and two byte spellings
of one claim object. The existing token format pins both, and it did not need replacing.

---

*Draft. Promote to `docs/adr/0011-…md` with an index row in `docs/adr/README.md` only by owner
decision; a decided ADR is immutable, so the edits belong here, before promotion, not after.*
