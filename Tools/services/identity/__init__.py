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

**Everything cryptographic and everything provider-specific in this package is a labelled
stub.** The only implemented signature is a keyless SHA-256 tag that anyone can forge, on
purpose (`adapters.py` explains why a visibly fake authority beats a plausible one). The
provider adapters raise, naming the account blocker that stands between them and working
code. `PRODUCTION_READY` is `False`, `PRODUCTION_READY_ADAPTERS` is empty, and a test
asserts both.

What *is* real: the token format and its validation order, revocation with a bounded
propagation rule that fails closed when stale, the ban authorization model, the slot
boundary and its scrub, and the approval decision with its two reason vocabularies.
"""

from .adapters import (
    PRODUCTION_READY,
    PRODUCTION_READY_ADAPTERS,
    FakeLocalProviderAdapter,
    UnsafeAdapterError,
    UnsafeLocalTagAdapter,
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
from .tokens import FakeLocalIssuer, TokenClaims, TokenValidator

__all__ = [
    "PRODUCTION_READY",
    "PRODUCTION_READY_ADAPTERS",
    "FakeLocalProviderAdapter",
    "UnsafeAdapterError",
    "UnsafeLocalTagAdapter",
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
