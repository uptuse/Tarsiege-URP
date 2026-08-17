# Proposed delta to `docs/IDENTITY_BOUNDARY.md` — the authority is no longer fake

Status: **proposed, not applied.** `docs/IDENTITY_BOUNDARY.md` is outside this lane's allowlist
(`Tools/services/**`, `docs/proposed/**`), so the code landed without it and this file is the
dependency report `FABLE_SAFE_WORK_PROMPT.md` rule 3 asks for: *"If the task requires any other
path, stop and report the dependency; do not expand scope yourself."*

**The code is green as it stands.** Every edit below is prose. `DocumentContractTests` in
`Tools/services/identity/test_approval.py` parses that document and passes at
`fable/track2-identity` — the constraint it enforces was honoured rather than worked around, which
is why nothing here is urgent and none of it is optional either. A document that says the signature
is fake, while the signature is real, is worse than one that is merely out of date.

---

## 0. What the contract test actually locks, and how the code stayed inside it

Worth stating precisely, because it shaped the implementation and will shape whoever applies this.

`DocumentContractTests` enforces four things, bidirectionally:

| Check | Consequence for the code |
|---|---|
| every uppercase `int` constant in **`tokens`, `slots`, `approval`, `authority`** appears in §9's bounds table with its real value | **no new int constant may be added to those four modules** |
| every row in §9's table exists as a constant in those modules | new modules' constants may **not** be added to §9 until `CONTRACT_MODULES` grows |
| every `AUDIT_REASONS` / `CLIENT_REASONS` member appears in the prose | **no new reason code** without a doc edit |
| every backticked `ALL_CAPS_WITH_UNDERSCORE` name in the doc is defined somewhere | a new name in the prose needs a definition or an entry in the test's explicit allowlist |

So the implementation deliberately:

- **added zero int constants** to those four modules (still exactly 28, all values unchanged);
- **added zero reason codes** — an unresolvable key id reuses `IDENTITY_TOKEN_ISSUER_UNKNOWN`, and
  the key-specific detail lives in the exception's `detail` string, which is not enumerated;
- **did not bump `TOKEN_SCHEMA_VERSION`** — the key id rides in the tag segment as
  `<kid>~<signature>` rather than as a new claim, so §3's wire form gains a sub-field and the
  version stays 1;
- put every new constant in **new modules** (`keys`, `crypto_backends`, `persistence`, `steam`,
  `ed25519`), which are outside the lock.

That last point is the one action item with a test attached: **§9's table cannot gain the new
modules' bounds until `CONTRACT_MODULES` in `test_approval.py` gains them too.** Adding rows first
turns the second check red.

---

## 1. §2 "What is real here, and what is a labelled stub" — the table inverts

Four rows move from right column to left. Replace the table with:

| Real, tested, provider-independent | Stub, labelled, **unsafe for production** |
|---|---|
| Token format, canonical encoding, claim bounds | `UnsafeLocalTagAdapter` — still a keyless SHA-256 tag, kept for boundary tests |
| Validation order and every rejection reason | Caller authentication for the service endpoints |
| Revocation, delta sync, bounded storage, fail-closed staleness | Transport security |
| Ban model and its authorization rules | Rate limiting on issuance and introspection |
| The slot boundary and the scrub | `FakeLocalProviderAdapter`, EOS and UGS adapters |
| Approval decision and the two reason vocabularies | — |
| **Ed25519 signature, RFC 8032 vectors pinned** | — |
| **Key rotation, retirement, revocation, signed distribution** | — |
| **Durable bans and revocations** | — |
| **Steam ticket verification (needs a credential, not code)** | — |

And the paragraph beneath it — *"`PRODUCTION_READY` is `False`, `PRODUCTION_READY_ADAPTERS` is
empty, and a test asserts that no adapter in the package claims otherwise"* — is now false in every
clause. Proposed replacement:

> `PRODUCTION_READY` is `True` and `PRODUCTION_READY_ADAPTERS` is `{"ed25519", "steam"}`. That is
> not a blanket claim: readiness is now **per capability and per instance**. Every adapter declares
> `production_ready` (verification) and `production_ready_signing` separately, and
> `test_identity.py` asserts the whole table against an explicit expectation, so a new adapter
> cannot claim readiness without a deliberate edit. A `SteamworksProviderAdapter` holding no
> publisher credential still reports `False`.

### §2's sub-heading "Why the fake signature is *visibly* fake" — keep, and add a sentence

The argument is still correct and still explains `UnsafeLocalTagAdapter`. It needs one sentence so
a reader does not conclude the whole package is still fake:

> This adapter is now one of two. `Ed25519SignatureAdapter` is the real one; this one survives
> because most of this package's tests are about the *boundary* rather than about cryptography, and
> those are better served by a signature that is fast and unmistakably fake.

---

## 2. §3 "Token format" — one sub-field in the tag

Wire form is unchanged at the top level. The tag segment gains structure:

```
tv1.<base64url(canonical claims JSON, unpadded)>.<kid>~<base64url(signature)>
```

Add as a fourth bullet under the three existing decisions:

> - **The key id lives in the tag, not in a claim.** A key hint belongs outside what it selects —
>   the same role `iss` plays, and for the same reason: it is unauthenticated by construction, and
>   naming the wrong key simply fails verification. `~` is outside the base64url alphabet, so the
>   split is unambiguous and no signature can contain one. It is also what keeps
>   `TOKEN_SCHEMA_VERSION` at 1: a claim would have been a schema change.

The §3 example claim set is unchanged — no claim was added or removed.

---

## 3. §4 "Validation order" — one row gains a second cause

Row 5's rejection now covers an unresolvable key id as well as an unknown issuer. Replace the row's
description:

| # | Check | Rejection |
|---|---|---|
| 5 | Issuer is in the allowlist, **and the tag's key id resolves to a usable key** | `IDENTITY_TOKEN_ISSUER_UNKNOWN` |

with a footnote:

> Reusing the issuer code rather than minting a new one is deliberate. §8's client-facing collapse
> is identical either way, and the distinction that matters to an operator — "your key document is
> stale, the authority rotated" versus "this is a forgery" — is not one this validator can make.
> It goes in the audit `detail`, which names the key id and points at `/v1/keys`.

---

## 4. §9 "Bounds" — new rows, blocked on a test edit

The 28 existing rows are **unchanged in name and value**. To add the rows below, first extend
`CONTRACT_MODULES` in `test_approval.py` to include `keys` (and `steam`, if its bounds are
documented too) — otherwise `test_every_documented_bound_exists_in_the_code` goes red.

| Constant | Value | Module |
|---|---|---|
| `KID_BYTES` | 8 | keys |
| `MIN_ROTATION_OVERLAP_MS` | 86400000 | keys |
| `DEFAULT_KEY_LIFETIME_MS` | 604800000 | keys |
| `MAX_KEYS_IN_RING` | 16 | keys |
| `KEY_DOCUMENT_SCHEMA` | 1 | keys |
| `MAX_TICKET_HEX_LEN` | 4096 | steam |
| `JOURNAL_SCHEMA` | 1 | persistence |
| `MAX_JOURNAL_LINE_BYTES` | 8192 | persistence |

Add to §9's notes:

> - `MIN_ROTATION_OVERLAP_MS` and `MAX_TOKEN_LIFETIME_MS` are defined in two modules and asserted
>   equal by `test_keys.py`, because `tokens` imports `adapters` imports `keys` and a direct import
>   would be circular. Same pattern as `MAX_TOKEN_ID_LEN`. If they drifted, a rotation would
>   silently invalidate tokens that had not expired.

---

## 5. §10 "Not implemented" — four rows close, three remain

**Remove** these four rows: *No real signature* · *No provider account resolution* (Steam only;
EOS/UGS stay) · *No persistence* · and the part of the daemon paragraph that makes
`--i-understand-this-is-a-fake-authority` unconditional.

**Keep, unchanged:** no caller authentication · no transport security · no rate limiting ·
`/v1/token/introspect` is an oracle and must not be exposed in a real deployment.

**Add** three rows that are new consequences rather than old gaps:

| Gap | Consequence today | What closes it |
|---|---|---|
| **No key custody procedure.** The distribution document is signed by a key in the ring; a real deployment wants an **offline root key** whose public half ships in the build. | A document signed only by the key it distributes vouches for nothing an attacker who replaced both could not also produce. | A generated-offline root key, a custody procedure, and the pinned public half in the client/server build. |
| **No way to carry a token to a game server.** `ConnectionApprovalGate.PayloadBytes` is an *exact* 34-byte check frozen by a deny-listed golden. | Identity cannot gate a join at all yet. Every seam in §11 is otherwise ready. | A protocol transaction — see [`V14_BUMP_PREREGISTRATION.md`](V14_BUMP_PREREGISTRATION.md) §5.1. The layout question (fixed-size zero-filled, per D-1's ruling, versus length-prefixed) is unanswered. |
| **Signing depends on `openssl` on `PATH`.** | On a host without it, the authority refuses to start rather than signing with the pure-Python fallback. | Nothing — this is the intended behaviour. `--allow-unvetted-signer` accepts the fallback explicitly. |

**Rewrite the closing paragraph.** It currently says the daemon "refuses to start at all without
`--i-understand-this-is-a-fake-authority`":

> The daemon refuses to bind anything but loopback. Without `--key-dir` it runs the fake local
> authority and still refuses to start without `--i-understand-this-is-a-fake-authority`. With
> `--key-dir` it runs a real Ed25519 authority, generating a key on first use, and prints what is
> still missing before it could face the internet — caller authentication and transport security —
> because a service that only warns when it is fake trains its operator to read a quiet startup as
> "all clear".

---

## 6. §11 "Unity integration seams" — one row is now wrong, three gain detail

The seam table stands, with these corrections:

- **Approval callback / client payload.** Both rows assume the client payload has room for a token.
  It does not (§5 above). Add: *"The payload is exactly 34 bytes and the check is exact equality;
  making room is a protocol transaction, not a C# change."*
- **New row — key document.** The server needs `--identity-keys-url` and a **pinned root public
  key compiled into the build**, plus a refresh loop with the same fail-closed staleness rule as
  revocations. A verifier that trusted whatever key id the document named would accept any document
  any attacker produced.
- **Launch arguments.** `--identity-url`, `--server-id`, `--revocation-poll-ms` are joined by
  `--identity-keys-url` and `--key-document-max-age-ms`.
- **The C# rule at the end of §11 is unaffected** and still the right specification: nothing under
  `Assets/Scripts/Simulation/**` may name or hold an account. A real provider does not weaken it —
  `test_steam.py::BoundaryTests` asserts a Steam id is scrubbed at the slot boundary like any other
  subject, including when hidden under an innocent field name.

---

## 7. §12 "Running it" — add the real mode

```sh
# A real Ed25519 authority. Generates a key on first run; loopback only.
python3 Tools/services/identity --key-dir /var/lib/tarsiege/keys \
                                --journal /var/lib/tarsiege/identity.jsonl

# The fake authority, unchanged. Still will not start without the acknowledgement.
python3 Tools/services/identity --port 8478 --i-understand-this-is-a-fake-authority
```

The test commands are unchanged and still cover everything, including the new suites
(`test_crypto.py`, `test_keys.py`, `test_steam.py`, `test_persistence.py`) — they are picked up by
the existing `discover` pattern with no runner change.

---

## 8. Applying this

1. Edit `test_approval.py`'s `CONTRACT_MODULES` **first** if §4's rows are wanted; otherwise skip §4.
2. Apply §§1–3 and 5–7 as prose.
3. Run `python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'` — the
   document contract tests are in that run and are the check on this delta.

`docs/IDENTITY_BOUNDARY.md` is not deny-listed, so this needs no staged apply script; it is
ordinary work by whoever owns `docs/`. It was left undone here only because it is outside this
lane's allowlist.
