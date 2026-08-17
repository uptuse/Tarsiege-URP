"""Tarsiege identity boundary — the G2 provider-independent service core.

`docs/MULTIPLAYER_E_G_EXECUTION_MAP.md` §6/G2 and §14/N3. Nothing about identity existed in
this tree before this package: no auth package, no token, no account concept anywhere. That
makes it greenfield, and it makes one thing worth getting right before anything is built on
top of it —

    **The simulation never sees an account.** Identity resolves to an opaque per-match slot
    before `SimContext` exists. Otherwise account data leaks into `SimState`, into
    `SimulationContentHash` and into replays, and §C14's "what state is captured, restored,
    hashed, replicated" stops having an answer.

`slots.py` is where that invariant lives and `docs/IDENTITY_BOUNDARY.md` is its contract.

**There is now a real signature here, and a real key lifecycle behind it.**
`Ed25519SignatureAdapter` signs the canonical claims with a rotating Ed25519 key from
`keys.py`, performed by `crypto_backends.py` — OpenSSL's constant-time C where available,
and a pure-Python RFC 8032 implementation pinned to the official vectors where not.
Asymmetric rather than symmetric because Tarsiege ships **community servers**: a shared
secret would have to be handed to every operator, and an operator holding it could forge a
token for any account. A community server holds public keys only, and can verify everyone
while minting nothing.

Also real: rotation with an overlap window that must outlive the longest token, immediate
signing-key revocation, a signed key-distribution document with an out-of-band trust
anchor, bans and revocations that survive a restart (`persistence.py`), and the Steam
ticket path (`steam.py`) — complete code whose only missing piece is a publisher
credential.

**Still deliberately fake, and still labelled.** `UnsafeLocalTagAdapter` is a keyless
SHA-256 tag that anyone can forge, kept because most of this package's tests are about the
*boundary* rather than about cryptography. `FakeLocalProviderAdapter` invents accounts from
local names. EOS and UGS remain labels that raise, naming their blocker.

**Still missing before this faces the internet**, per `docs/IDENTITY_BOUNDARY.md` §10:
caller authentication on the service endpoints (the principal is a header), and transport
security. The daemon binds loopback only, which is what currently stands in for both.

What was real all along, and is unchanged: the token format and its validation order,
revocation with a bounded propagation rule that fails closed when stale, the ban
authorization model, the slot boundary and its scrub, and the approval decision with its
two reason vocabularies.
"""

from .adapters import (
    PRODUCTION_READY,
    PRODUCTION_READY_ADAPTERS,
    Ed25519SignatureAdapter,
    FakeLocalProviderAdapter,
    SteamworksProviderAdapter,
    UnsafeAdapterError,
    UnsafeLocalTagAdapter,
    require_production,
    require_production_signing,
)
from .crypto_backends import BackendUnavailableError, select_backend
from .keys import KeyManagementError, Keyring, KeyStore, verify_key_document
from .persistence import Journal, JournalError, load_stores
from .steam import (
    SteamTicketError,
    SteamWebApiTicketVerifier,
    UnconfiguredSteamTicketVerifier,
)
from .approval import ApprovalDecision, ApprovalPolicy, evaluate_approval
from .authority import BanStore, Principal, RevocationList, RevocationSnapshot, server_scope
from .clock import ManualClock, SystemClock
from .reason_codes import AUDIT_REASONS, CLIENT_REASONS, IdentityError
from .slots import (
    IdentityBoundaryViolation,
    MatchSlotTable,
    SimulationJoinTicket,
    SlotId,
    assert_no_account_identity,
)
from .tokens import FakeLocalIssuer, TokenClaims, TokenIssuer, TokenValidator

__all__ = [
    "PRODUCTION_READY",
    "PRODUCTION_READY_ADAPTERS",
    "BackendUnavailableError",
    "Ed25519SignatureAdapter",
    "FakeLocalProviderAdapter",
    "Journal",
    "JournalError",
    "KeyManagementError",
    "Keyring",
    "KeyStore",
    "SteamTicketError",
    "SteamWebApiTicketVerifier",
    "SteamworksProviderAdapter",
    "TokenIssuer",
    "UnconfiguredSteamTicketVerifier",
    "UnsafeAdapterError",
    "UnsafeLocalTagAdapter",
    "load_stores",
    "require_production",
    "require_production_signing",
    "select_backend",
    "verify_key_document",
    "ApprovalDecision",
    "ApprovalPolicy",
    "evaluate_approval",
    "BanStore",
    "Principal",
    "RevocationList",
    "RevocationSnapshot",
    "server_scope",
    "ManualClock",
    "SystemClock",
    "AUDIT_REASONS",
    "CLIENT_REASONS",
    "IdentityError",
    "IdentityBoundaryViolation",
    "MatchSlotTable",
    "SimulationJoinTicket",
    "SlotId",
    "assert_no_account_identity",
    "FakeLocalIssuer",
    "TokenClaims",
    "TokenValidator",
]
